using System.Threading;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Runtime.Debugging;

namespace WpfApp4.Emu.Runtime;

public sealed class Machine
{
    private readonly IDevice[] _devices;
    private uint[] _registersBefore = [];
    private uint[] _registersAfter = [];
    private IMachineObserver? _observer;
    private long _totalCpuCycles;
    private readonly bool _continueWhenHalted;
    private long _deviceClockRemainder;
    private readonly ICpuStallSource? _stallSource;
    private readonly ICpuShutdownState? _shutdownState;
    private readonly ICpuInstructionSlice? _instructionSlice;
    // perf-reviewed 2026-12-15: Machine + 6502, Release best of five, 78.68 -> 78.80 M cycles/s without a synchronizer.
    private readonly ICpuInputSynchronizer? _inputSynchronizer;
    private readonly ICpuBatchRunner? _batchRunner;
    // Szybka ścieżka (RunFast): takty CPU zbierane są i przekazywane urządzeniom partiami zamiast przy każdym kroku.
    // 0 = wyłączone (każdy krok od razu idzie do urządzeń). Włączone tylko, gdy magistrala synchronizuje dostępy (IDeviceAccessSync).
    private readonly int _deviceBatchCycles;
    private long _pendingDeviceCpuCycles;
    // Tylko przy partiach: PIC z żądaniem i CPU gotowe przyjąć przerwanie wymuszają wysunięcie partii przed krokiem (patrz IPendingInterruptSource).
    private readonly IPendingInterruptSource? _pendingInterrupts;
    private readonly IPicInterruptTarget? _interruptTarget;

    public Machine(ICpuCore cpu, IBus bus, IReadOnlyList<IDevice> devices, MachineTiming timing, bool continueWhenHalted = false, int deviceBatchCycles = 0, bool useBusStalls = true)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(devices);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timing.CpuClockHz);
        ArgumentOutOfRangeException.ThrowIfNegative(deviceBatchCycles);

        Cpu = cpu;
        Bus = bus;
        Timing = timing;
        _continueWhenHalted = continueWhenHalted;
        _stallSource = useBusStalls ? bus as ICpuStallSource : null;
        _shutdownState = cpu as ICpuShutdownState;
        _instructionSlice = cpu as ICpuInstructionSlice;
        _inputSynchronizer = cpu as ICpuInputSynchronizer;
        _batchRunner = cpu as ICpuBatchRunner;
        // Partię włączamy tylko, gdy magistrala potrafi dosynchronizować urządzenia przed dostępem CPU.
        if (deviceBatchCycles > 0 && bus is IDeviceAccessSync sync)
        {
            _deviceBatchCycles = deviceBatchCycles;
            _pendingInterrupts = bus as IPendingInterruptSource;
            _interruptTarget = cpu as IPicInterruptTarget;
            sync.BeforeDeviceAccess = FlushDeviceCycles;
        }
        _devices = devices.ToArray();
        if (_devices.Any(static device => device is null))
        {
            throw new ArgumentException("Lista urządzeń nie może zawierać null.", nameof(devices));
        }
    }

    public ICpuCore Cpu { get; }

    public IBus Bus { get; }

    public MachineTiming Timing { get; }

    public IAudioStreamSource? AudioStreamSource => _devices.OfType<IAudioStreamSource>().FirstOrDefault();

    public long TotalCpuCycles => _totalCpuCycles;

    public IMachineObserver? Observer
    {
        get => Volatile.Read(ref _observer);
        set => Volatile.Write(ref _observer, value);
    }

    public TrapTable Traps { get; } = new();

    public void Reset()
    {
        Cpu.Reset();
        foreach (var device in _devices)
        {
            device.Reset();
        }
        _totalCpuCycles = 0;
        _pendingDeviceCpuCycles = 0;
    }

    /// <summary>
    /// Runs exactly one instruction. A cycle-sliced core returns from <see cref="Run"/> mid-instruction,
    /// so debuggers call this to always stop on an instruction boundary.
    /// </summary>
    public long RunInstruction()
    {
        long cycles = 0;
        long executed;
        do
        {
            executed = Run(1, CancellationToken.None).CyclesExecuted;
            cycles += executed;
        }
        while (executed > 0 && _instructionSlice is { IsInstructionSliceContinuation: true });

        return cycles;
    }

    /// <summary>Lets time pass with the processor held (an external WAIT): the clock and the devices go on.</summary>
    public void Idle(int cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cycles);
        long executed = 0;
        Advance(cycles, ref executed);
    }

    public RunResult Run(long cpuCycleBudget, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cpuCycleBudget);

        var observer = Observer;
        if (observer is null && Traps.Count == 0)
        {
            return RunFast(cpuCycleBudget, cancellationToken);
        }

        return RunObserved(cpuCycleBudget, observer, cancellationToken);
    }

    private RunResult RunFast(long cpuCycleBudget, CancellationToken cancellationToken)
    {
        try
        {
            return RunFastCore(cpuCycleBudget, cancellationToken);
        }
        finally
        {
            // Na wyjściu z Run urządzenia mają zawsze dokładnie tyle taktów, ile CPU wykonało.
            FlushDeviceCycles();
        }
    }

    private RunResult RunFastCore(long cpuCycleBudget, CancellationToken cancellationToken)
    {
        long cyclesExecuted = 0;
        var batchDevices = _deviceBatchCycles > 0;
        while (cyclesExecuted < cpuCycleBudget)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new RunResult(cyclesExecuted, StopReason.Cancelled);
            }

            _inputSynchronizer?.SynchronizeInputs();
            if (ResetAfterCpuShutdown()) continue;

            if (Cpu.Halted && !_continueWhenHalted)
            {
                return new RunResult(cyclesExecuted, StopReason.Halted);
            }

            // perf-reviewed 2026-12-03: tani test PIC (bit maski, bez priorytetów) tylko przy partiach; 300 klatek AT BASIC, Release: 485-508 ms przed, 487-559 ms po (wzrost mieści się w szumie).
            // Przerwanie z PIC w oknie STI: wysuń partię teraz, zanim CPU wykona kolejny krok (AtBus.Advance przyjmie je przy IF=1).
            if (batchDevices && _pendingDeviceCpuCycles > 0 && _pendingInterrupts is { InterruptPending: true }
                && _interruptTarget is { CanAcceptMaskableInterrupt: true })
            {
                FlushDeviceCycles();
            }

            CpuStepResult step;
            if (batchDevices && _batchRunner is not null)
            {
                var remaining = Math.Min(cpuCycleBudget - cyclesExecuted, _deviceBatchCycles - _pendingDeviceCpuCycles);
                var batchCycles = _batchRunner.StepBatch((int)Math.Max(1, remaining), out var halted);
                if (batchCycles <= 0)
                {
                    throw new InvalidOperationException("Krok CPU musi zużyć co najmniej jeden cykl.");
                }
                AdvanceBatched(batchCycles, ref cyclesExecuted);
                _inputSynchronizer?.SynchronizeInputs();
                if (ResetAfterCpuShutdown()) continue;
                if ((halted || Cpu.Halted) && !_continueWhenHalted)
                {
                    return new RunResult(cyclesExecuted, StopReason.Halted);
                }
                continue;
            }

            if (_instructionSlice is not null)
            {
                var maxCycles = 0;
                if (batchDevices)
                {
                    var remaining = Math.Min(cpuCycleBudget - cyclesExecuted, _deviceBatchCycles - _pendingDeviceCpuCycles);
                    maxCycles = (int)Math.Max(1, remaining);
                }
                step = _instructionSlice.StepSlice(maxCycles);
            }
            else
            {
                step = Cpu.Step();
            }

            if (step.Cycles <= 0)
            {
                throw new InvalidOperationException("Krok CPU musi zużyć co najmniej jeden cykl.");
            }

            if (batchDevices) AdvanceBatched(step.Cycles, ref cyclesExecuted);
            else Advance(step.Cycles, ref cyclesExecuted);

            _inputSynchronizer?.SynchronizeInputs();
            if (ResetAfterCpuShutdown()) continue;
            if ((step.Halted || Cpu.Halted) && !_continueWhenHalted)
            {
                return new RunResult(cyclesExecuted, StopReason.Halted);
            }
        }

        return new RunResult(cyclesExecuted, StopReason.BudgetReached);
    }

    private RunResult RunObserved(long cpuCycleBudget, IMachineObserver? observer, CancellationToken cancellationToken)
    {
        long cyclesExecuted = 0;
        while (cyclesExecuted < cpuCycleBudget)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new RunResult(cyclesExecuted, StopReason.Cancelled);
            }

            _inputSynchronizer?.SynchronizeInputs();
            if (ResetAfterCpuShutdown()) continue;

            if (Cpu.Halted && !_continueWhenHalted)
            {
                return new RunResult(cyclesExecuted, StopReason.Halted);
            }

            var pc = Cpu.ProgramCounter;
            if (Cpu.Halted && _continueWhenHalted)
            {
                var haltedCycleBefore = _totalCpuCycles;
                if (observer is not null)
                {
                    CaptureRegistersBefore();
                }

                var haltedStep = StepAndAdvance(ref cyclesExecuted);
                EmitTrace(observer, pc, haltedCycleBefore, haltedStep.Cycles);
                _inputSynchronizer?.SynchronizeInputs();
                if (ResetAfterCpuShutdown()) continue;
                continue;
            }

            var continuingInstruction = _instructionSlice is { IsInstructionSliceContinuation: true };
            if (!continuingInstruction && observer is not null && ShouldBreak(observer, pc))
            {
                return new RunResult(cyclesExecuted, StopReason.BreakpointHit);
            }

            var cycleBefore = _totalCpuCycles;
            if (observer is not null)
            {
                CaptureRegistersBefore();
            }
            if (!continuingInstruction && Traps.TryGet(pc, out var handler))
            {
                if (Cpu is not IDebuggableCpu debugCpu)
                {
                    throw new InvalidOperationException("Pułapka wymaga rdzenia implementującego IDebuggableCpu.");
                }

                var trapResult = handler!(debugCpu, Bus);
                if (trapResult.Cycles < 1)
                {
                    throw new InvalidOperationException("Handler pułapki musi zużyć co najmniej jeden cykl.");
                }

                Advance(trapResult.Cycles, ref cyclesExecuted);
                EmitTrace(observer, pc, cycleBefore, trapResult.Cycles);
                if (trapResult.StopMachine)
                {
                    return new RunResult(cyclesExecuted, StopReason.StoppedByTrap);
                }
                continue;
            }

            var step = StepAndAdvance(ref cyclesExecuted);
            EmitTrace(observer, pc, cycleBefore, step.Cycles);
            _inputSynchronizer?.SynchronizeInputs();
            if (ResetAfterCpuShutdown()) continue;
            if ((step.Halted || Cpu.Halted) && !_continueWhenHalted)
            {
                return new RunResult(cyclesExecuted, StopReason.Halted);
            }
        }

        return new RunResult(cyclesExecuted, StopReason.BudgetReached);
    }

    private bool ResetAfterCpuShutdown()
    {
        if (_shutdownState is not { Shutdown: true }) return false;
        Cpu.Reset();
        return true;
    }

    private void Advance(int cycles, ref long cyclesExecuted)
    {
        cycles = CountCpuCycles(cycles, ref cyclesExecuted);
        AdvanceDevices(cycles);
    }

    /// <summary>Szybka ścieżka: takty zbierane i przekazywane urządzeniom, gdy zbierze się partia (<see cref="_deviceBatchCycles"/>).</summary>
    private void AdvanceBatched(int cycles, ref long cyclesExecuted)
    {
        _pendingDeviceCpuCycles += CountCpuCycles(cycles, ref cyclesExecuted);
        if (_pendingDeviceCpuCycles >= _deviceBatchCycles) FlushDeviceCycles();
    }

    private void FlushDeviceCycles()
    {
        if (_pendingDeviceCpuCycles == 0) return;
        var cycles = _pendingDeviceCpuCycles;
        _pendingDeviceCpuCycles = 0;
        AdvanceDevices(cycles);
    }

    /// <summary>Liczy takty rozkazu (wraz z taktami stania) w czasie CPU i zwraca liczbę taktów do przekazania urządzeniom.</summary>
    private int CountCpuCycles(int cycles, ref long cyclesExecuted)
    {
        // Takty stania (odświeżanie DRAM, wait states wideo) liczą się jak takty rozkazu: idą do czasu i do urządzeń.
        if (_stallSource is not null) cycles = checked(cycles + (int)_stallSource.TakeStallCycles(cycles));
        cyclesExecuted = checked(cyclesExecuted + cycles);
        _totalCpuCycles = checked(_totalCpuCycles + cycles);
        return cycles;
    }

    private void AdvanceDevices(long cycles)
    {
        var deviceCycles = cycles;
        if (Timing.DeviceClockHz != Timing.CpuClockHz && Timing.DeviceClockHz != 0)
        {
            // Urządzenia liczą od własnego zegara: takty CPU przeliczamy z resztą, żeby nic nie ginęło.
            var scaled = cycles * Timing.DeviceClockHz + _deviceClockRemainder;
            deviceCycles = scaled / Timing.CpuClockHz;
            _deviceClockRemainder = scaled % Timing.CpuClockHz;
            if (deviceCycles == 0) return;
        }
        foreach (var device in _devices)
        {
            device.Advance(deviceCycles);
        }
    }

    private CpuStepResult StepAndAdvance(ref long cyclesExecuted, bool batchDevices = false)
    {
        var step = StepCpu();
        if (step.Cycles <= 0)
        {
            throw new InvalidOperationException("Krok CPU musi zużyć co najmniej jeden cykl.");
        }

        if (batchDevices) AdvanceBatched(step.Cycles, ref cyclesExecuted);
        else Advance(step.Cycles, ref cyclesExecuted);
        return step;
    }

    private CpuStepResult StepCpu() => _instructionSlice is not null ? _instructionSlice.StepSlice() : Cpu.Step();

    private static bool ShouldBreak(IMachineObserver observer, uint pc)
    {
        try
        {
            return observer.ShouldBreak(pc);
        }
        catch (Exception exception)
        {
            ObserverExceptionReporter.Report(exception);
            return false;
        }
    }

    private void CaptureRegistersBefore()
    {
        if (Cpu is not IDebuggableCpu debugCpu)
        {
            _registersBefore = [];
            _registersAfter = [];
            return;
        }

        var registers = debugCpu.Registers;
        EnsureRegisterBuffers(registers.Count);
        CopyRegisters(registers, _registersBefore);
    }

    private void EmitTrace(IMachineObserver? observer, uint pc, long cycleBefore, int cycles)
    {
        if (observer is null)
        {
            return;
        }

        if (Cpu is IDebuggableCpu debugCpu)
        {
            var registers = debugCpu.Registers;
            EnsureRegisterBuffers(registers.Count);
            CopyRegisters(registers, _registersAfter);
        }

        var trace = new StepTrace(pc, cycleBefore, cycles, _registersBefore, _registersAfter);
        try
        {
            observer.OnStep(in trace);
        }
        catch (Exception exception)
        {
            ObserverExceptionReporter.Report(exception);
        }
    }

    private void EnsureRegisterBuffers(int count)
    {
        if (_registersBefore.Length != count)
        {
            _registersBefore = new uint[count];
            _registersAfter = new uint[count];
        }
    }

    private static void CopyRegisters(IReadOnlyList<RegisterValue> registers, uint[] destination)
    {
        for (var index = 0; index < registers.Count; index++)
        {
            destination[index] = unchecked((uint)registers[index].Value);
        }
    }
}
