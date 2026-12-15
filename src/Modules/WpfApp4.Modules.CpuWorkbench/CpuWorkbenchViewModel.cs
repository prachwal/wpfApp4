using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.CpuWorkbench;

public sealed partial class CpuWorkbenchViewModel : ViewModelBase, ICpuWorkbenchController
{
    private readonly CpuWorkbenchSession _session = new();
    private readonly DispatcherTimer _timer;
    public ILocalizationService Loc { get; }
    public override string Title => Loc.GetString("Nav_CpuWorkbench");
    public IReadOnlyList<string> Profiles { get; } = CpuWorkbenchSession.Profiles;
    public CpuMonitorViewModel Monitor { get; }
    [ObservableProperty] public partial string SelectedProfile { get; set; } = "6502";
    [ObservableProperty] public partial string LoadAddress { get; set; } = "0200";
    [ObservableProperty] public partial string EntryAddress { get; set; } = "0200";
    [ObservableProperty] public partial string HexData { get; set; } = string.Empty;
    [ObservableProperty] public partial string Status { get; set; } = string.Empty;
    private bool _running;
    private int _steps;
    public CpuWorkbenchViewModel(ILocalizationService loc)
    {
        Loc = loc;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _timer.Tick += (_, _) => Tick();
        Monitor = new CpuMonitorViewModel("CPU", loc, () => true, _session.ReadRegisters,
            _session.ReadMemory, _session.DisassembleAt, Step, Step, _session.ToggleBreakpoint,
            _session.ClearBreakpoints, _session.GetBreakpoints, () => _session.MonitorDefinition, uint.MaxValue,
            isRunning: () => _running, toggleRunPause: ToggleRun,
            canWriteMemory: () => true, writeMemory: _session.WriteMemory,
            canWriteRegisters: () => true, setRegister: _session.SetRegister, hasStepFrame: false);
        Monitor.IsWideLayout = true;
        Monitor.Refresh();
    }
    partial void OnSelectedProfileChanged(string value)
    {
        Stop();
        _session.Select(value);
        Monitor.Refresh();
    }
    private void Stop()
    {
        _running = false;
        _timer.Stop();
    }
    private void ToggleRun()
    {
        if (_running) { Stop(); Status = Loc.GetString("CpuWorkbench_Paused"); return; }
        _steps = 0;
        _running = true;
        _timer.Start();
    }
    private void Tick()
    {
        try
        {
            for (int i = 0; i < 500 && _running; i++)
            {
                if (_session.AtBreakpoint && _steps > 0) { Stop(); Status = Loc.GetString("CpuWorkbench_Breakpoint"); break; }
                var result = _session.Step();
                _steps++;
                if (result.Halted || _session.Halted || result.Cycles <= 0) { Stop(); Status = Loc.GetString("CpuWorkbench_Halted"); }
                else if (_steps >= 100000) { Stop(); Status = Loc.GetString("CpuWorkbench_Limit"); }
            }
        }
        catch (Exception ex) { Stop(); Status = ex.Message; }
        Monitor.Refresh();
    }
    private void Step()
    {
        Stop();
        var result = _session.Step();
        Status = result.Halted || _session.Halted ? Loc.GetString("CpuWorkbench_Halted") : string.Empty;
    }
    [RelayCommand] private void Reset() { Stop(); _session.Reset(); Status = string.Empty; Monitor.Refresh(); }
    private static uint ParseAddress(string value) => uint.Parse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    private void Load(byte[] data)
    {
        uint address = ParseAddress(LoadAddress);
        uint entry = ParseAddress(EntryAddress);
        Stop();
        _session.Load(address, data, entry);
        Status = string.Empty;
        Monitor.Refresh();
    }
    [RelayCommand] private void LoadHex()
    {
        try { Load(Convert.FromHexString(string.Concat(HexData.Where(c => !char.IsWhiteSpace(c))))); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException) { Status = ex.Message; }
    }
    [RelayCommand] private void Open()
    {
        OpenFileDialog dialog = new();
        if (!FileDialogs.Show(dialog)) return;
        try { Load(System.IO.File.ReadAllBytes(dialog.FileName)); }
        catch (Exception ex) when (ex is System.IO.IOException or FormatException or ArgumentException or OverflowException) { Status = ex.Message; }
    }
    public override void OnNavigatedFrom() { Stop(); Monitor.Refresh(); }

    CpuWorkbenchStatus ICpuWorkbenchController.GetStatus() =>
        new(_session.Profile, _running, Status, _session.Pc, _session.ReadRegisters(), _session.GetBreakpoints());
    void ICpuWorkbenchController.SelectProfile(string profile)
    {
        if (!Profiles.Contains(profile)) throw new ArgumentException("Unknown CPU profile.", nameof(profile));
        SelectedProfile = profile;
    }
    void ICpuWorkbenchController.Load(uint address, byte[] bytes, uint entry)
    {
        Stop();
        _session.Load(address, bytes, entry);
        Status = string.Empty;
        Monitor.Refresh();
    }
    void ICpuWorkbenchController.Reset() => Reset();
    void ICpuWorkbenchController.StepInstruction() { Step(); Monitor.Refresh(); }
    void ICpuWorkbenchController.Run()
    {
        if (!_running) ToggleRun();
        Monitor.Refresh();
    }
    void ICpuWorkbenchController.Pause()
    {
        if (_running) ToggleRun();
        Monitor.Refresh();
    }
    bool ICpuWorkbenchController.ToggleBreakpoint(uint address)
    {
        bool added = _session.ToggleBreakpoint(address);
        Monitor.Refresh();
        return added;
    }
    byte[] ICpuWorkbenchController.ReadMemory(uint address, int length) => _session.ReadMemory(address, length);
}

