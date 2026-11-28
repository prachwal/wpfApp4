using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Atari800;

internal sealed class Atari810DriveCpu
{
    private const int MaxInstructionsPerCall = 100_000;
    private readonly DriveBus _bus;
    private readonly Cpu6502 _cpu;

    public Atari810DriveCpu()
    {
        _bus = new DriveBus();
        _cpu = new Cpu6502(_bus);
    }

    public void Insert(AtariAtrDiskImage image) => _bus.Insert(image);
    public void Eject() => _bus.Eject();
    public void Advance(long cycles) => _bus.Advance(cycles);

    public bool Execute(ushort address, long instructionBudget, out long cycles)
    {
        _cpu.Reset();
        _cpu.SetRegister("PC", address);
        _cpu.SetRegister("SP", 0xFD);
        _bus.Write(0x01FE, (byte)(address - 1));
        _bus.Write(0x01FF, (byte)((address - 1) >> 8));

        cycles = 0;
        for (var instruction = 0; instruction < MaxInstructionsPerCall && cycles < instructionBudget; instruction++)
        {
            var step = _cpu.Step();
            if (step.Halted) return false;
            cycles += step.Cycles;
            _bus.Advance(step.Cycles);
            if (_cpu.ProgramCounter == address && _cpu.GetRegister("SP") == 0xFF)
                return true;
        }

        return false;
    }

    public byte Read(ushort address) => _bus.Read(address);
    public void Write(ushort address, byte value) => _bus.Write(address, value);

    private sealed class DriveBus : IBus
    {
        private readonly byte[] _temporaryRam = new byte[0x80];
        private readonly byte[] _riotRam = new byte[0x80];
        private readonly byte[] _riotRegisters = new byte[0x20];
        private readonly Wd1793 _fdc = new(commandCycles: 4, byteCycles: 32, cpuClockHz: 500_000,
            indexCyclesPerRevolution: 104_167, indexPulseCycles: 8);
        private AtariAtrDiskImage? _image;
        private byte _portA, _portB, _ddrA, _ddrB;

        public void Insert(AtariAtrDiskImage image)
        {
            _image = image;
            _fdc.Insert(0, image);
            _fdc.SelectedDrive = 0;
        }

        public void Eject()
        {
            _image = null;
            _fdc.Eject(0);
        }

        public void Advance(long cycles) => _fdc.Advance(cycles);

        public byte Read(uint address)
        {
            var decoded = (ushort)(address & 0x1FFF);
            if (IsFdcAddress(decoded)) return (byte)~_fdc.In((ushort)(decoded & 3));
            if (IsRiotRegisterAddress(decoded)) return ReadRiotRegister(decoded & 0x1F);
            if (decoded is >= 0x0080 and <= 0x00FF) return _temporaryRam[decoded & 0x7F];
            if (decoded is >= 0x0100 and <= 0x01FF) return _riotRam[decoded & 0x7F];
            if (decoded is >= 0x0280 and <= 0x02FF) return _temporaryRam[decoded & 0x7F];
            if (decoded is >= 0x0800 and <= 0x0FFF or >= 0x1800) return 0xFF;
            return 0xFF;
        }

        public void Write(uint address, byte value)
        {
            var decoded = (ushort)(address & 0x1FFF);
            if (IsFdcAddress(decoded))
            {
                _fdc.Out((ushort)(decoded & 3), (byte)~value);
                return;
            }
            if (IsRiotRegisterAddress(decoded))
            {
                WriteRiotRegister(decoded & 0x1F, value);
                return;
            }
            if (decoded is >= 0x0080 and <= 0x00FF) _temporaryRam[decoded & 0x7F] = value;
            else if (decoded is >= 0x0100 and <= 0x01FF) _riotRam[decoded & 0x7F] = value;
            else if (decoded is >= 0x0280 and <= 0x02FF) _temporaryRam[decoded & 0x7F] = value;
        }

        private static bool IsFdcAddress(ushort address) => address < 0x0800 && (address & 0x0180) == 0;
        private static bool IsRiotRegisterAddress(ushort address) => address is >= 0x0300 and <= 0x03FF;

        private byte ReadRiotRegister(int register) => (register & 0x1F) switch
        {
            0x00 => (byte)((_portA & _ddrA) | (ReadPortAInputs() & ~_ddrA)),
            0x01 => _ddrA,
            0x02 => (byte)((_portB & _ddrB) | (0xFF & ~_ddrB)),
            0x03 => _ddrB,
            _ => _riotRegisters[register & 0x1F]
        };

        private void WriteRiotRegister(int register, byte value)
        {
            switch (register & 0x1F)
            {
                case 0x00: _portA = value; UpdateDriveControl(); break;
                case 0x01: _ddrA = value; UpdateDriveControl(); break;
                case 0x02: _portB = value; break;
                case 0x03: _ddrB = value; break;
                default: _riotRegisters[register & 0x1F] = value; break;
            }
        }

        private byte ReadPortAInputs()
        {
            byte value = 0xFF;
            if (_fdc.Drq) value |= 0x80;
            else value &= 0x7F;
            if (_fdc.InterruptRequest) value |= 0x40;
            else value &= 0xBF;
            if (_image?.IsWritable == true) value &= 0xEF;
            else value |= 0x10;
            return value;
        }

        private void UpdateDriveControl()
        {
            _fdc.MotorOn = (_portA & 0x02) != 0;
            _fdc.SelectedDrive = ((_portA & 0x04) != 0 ? 1 : 0) | ((_portA & 0x01) != 0 ? 2 : 0);
        }
    }
}
