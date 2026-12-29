using System.Buffers.Binary;
using System.Text;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaWd33c93ScsiSnapshot(
    byte[] Registers,
    byte Sasr,
    byte AuxStatus,
    uint Wtc,
    uint Acr,
    ushort Cntr,
    byte Dawr,
    bool DmaActive,
    bool DmacIntPending,
    byte SenseKey,
    byte SenseAsc,
    byte SenseAscq,
    byte[] PioBuffer,
    int PioRead,
    int PioWrite);

/// <summary>
/// Amiga 3000 onboard SuperDMAC (SDMAC-02) + WD33C93A SCSI controller at $DD0000-$DDFFFF.
/// Supports both SELECT_AND_XFER ($08/$09) and full phase-by-phase SELECT ($06/$07) + TRANSFER_INFO ($20/$A0)
/// with async PIO-In/PIO-Out and streaming DMA, matching Kickstart 3.1 A3000 scsidisk 40.12.
/// </summary>
public sealed class AmigaWd33c93Scsi
{
    public const uint StartAddress = 0xDD0000;
    public const uint EndAddress = 0xDE0000;

    private const int RegOwnId = 0x00;
    private const int RegControl = 0x01;
    private const int RegCdbStart = 0x03;
    private const int RegTargetLun = 0x0F;
    private const int RegCommandPhase = 0x10;
    private const int RegTransferCountHi = 0x12;
    private const int RegTransferCountMid = 0x13;
    private const int RegTransferCountLo = 0x14;
    private const int RegDestinationId = 0x15;
    private const int RegScsiStatus = 0x17;
    private const int RegCommand = 0x18;
    private const int RegData = 0x19;
    private const int RegAuxStatus = 0x1F;

    private const byte AuxInt = 0x80;
    private const byte AuxDbr = 0x01;
    private const byte CtrlDma = 0x80;

    private const ushort CntrIntEn = 0x04;
    private const ushort CntrDdir = 0x02; // 0 = SCSI -> RAM (read), 1 = RAM -> SCSI (write)
    private const ushort CntrPrest = 0x10;

    private const ushort IstrInts = 0x40;
    private const ushort IstrIntP = 0x10;
    private const ushort IstrFeFlg = 0x01;

    private const byte StatusGood = 0x00;
    private const byte StatusCheckCondition = 0x02;

    private const int PioNone = 0;
    private const int PioOut = 1;
    private const int PioIn = 2;

    private const int PhaseIdle = 0;
    private const int PhaseMsgOut = 1;
    private const int PhaseCommand = 2;
    private const int PhaseDataIn = 3;
    private const int PhaseDataOut = 4;
    private const int PhaseStatus = 5;
    private const int PhaseMsgIn = 6;

    private const int PioCapacity = 4096;

    private readonly byte[] _regs = new byte[32];
    private readonly byte[] _pioBuffer = new byte[PioCapacity];
    private readonly byte[] _sectorBuffer = new byte[AmigaHardDisk.SectorBytes];
    private byte _sasr;
    private byte _auxStatus;
    private uint _wtc;
    private uint _acr;
    private ushort _cntr;
    private byte _dawr;
    private bool _dmaActive;
    private bool _dmacIntPending;
    private byte _senseKey;
    private byte _senseAsc;
    private byte _senseAscq;
    private int _pioRead;
    private int _pioWrite;
    private int _pioDir;
    private uint _pioRemaining;
    private bool _pioSingleByte;
    private byte? _queuedStatus;
    private int _phase;
    private int _cdbIndex;
    private int _cdbLength;
    private int _lun;
    private byte _pendingStatusByte;
    private bool _streamingRead;
    private uint _pendingReadLba;
    private int _pendingReadCount;
    private int _pendingReadOffset;
    private uint _pendingWriteLba;
    private int _pendingWriteCount;
    private int _pendingWriteOffset;
    private Func<uint, byte>? _readMemory;
    private Action<uint, byte>? _writeMemory;

    public AmigaWd33c93Scsi() => Reset();

    public AmigaHardDisk Disk { get; } = new();
    public Action<bool>? IrqChanged { get; set; }

    public bool IrqAsserted =>
        (_cntr & CntrIntEn) != 0 && ((_auxStatus & AuxInt) != 0 || _dmacIntPending);

    public uint Acr => _acr;
    public uint Wtc => _wtc;
    public ushort Cntr => _cntr;

    public void AttachDmaBus(Func<uint, byte> readMemory, Action<uint, byte> writeMemory)
    {
        _readMemory = readMemory ?? throw new ArgumentNullException(nameof(readMemory));
        _writeMemory = writeMemory ?? throw new ArgumentNullException(nameof(writeMemory));
    }

    public void Reset()
    {
        Array.Clear(_regs);
        _sasr = 0;
        _auxStatus = AuxInt; // Hardware reset asserts INT with status $00 so scsidisk detects WD33C93A.
        _wtc = 0;
        _acr = 0;
        _cntr = 0;
        _dawr = 0;
        _dmaActive = false;
        _dmacIntPending = false;
        _senseKey = _senseAsc = _senseAscq = 0;
        _pioRead = _pioWrite = 0;
        _pioDir = PioNone;
        _pioRemaining = 0;
        _pioSingleByte = false;
        _queuedStatus = null;
        _phase = PhaseIdle;
        _cdbIndex = _cdbLength = _lun = 0;
        _pendingStatusByte = 0;
        _streamingRead = false;
        _pendingReadLba = _pendingWriteLba = 0;
        _pendingReadCount = _pendingReadOffset = _pendingWriteCount = _pendingWriteOffset = 0;
        NotifyIrq();
    }

    public byte ReadByte(uint address) => PeekOrReadByte(address, sideEffects: true);
    public byte PeekByte(uint address) => PeekOrReadByte(address, sideEffects: false);

    private byte PeekOrReadByte(uint address, bool sideEffects)
    {
        uint offset = address & 0xFFFF;
        if (offset >= 0x40 && offset < 0x50)
        {
            if ((offset & 3) == 1) return _auxStatus;
            if ((offset & 3) == 3) return sideEffects ? ReadScmd() : _regs[_sasr & 0x1F];
            return 0xFF;
        }

        return offset switch
        {
            0x02 or 0x03 => _dawr,
            0x04 => (byte)(_wtc >> 24),
            0x05 => (byte)(_wtc >> 16),
            0x06 => (byte)(_wtc >> 8),
            0x07 => (byte)_wtc,
            0x0A => (byte)(_cntr >> 8),
            0x0B => (byte)_cntr,
            0x0C => (byte)(_acr >> 24),
            0x0D => (byte)(_acr >> 16),
            0x0E => (byte)(_acr >> 8),
            0x0F => (byte)_acr,
            0x12 or 0x13 => StrobeReturn(sideEffects, StartDma),
            0x16 or 0x17 => StrobeReturn(sideEffects, FlushDma),
            0x1A or 0x1B => StrobeReturn(sideEffects, ClearInt),
            0x1E => (byte)(BuildIstr() >> 8),
            0x1F => (byte)BuildIstr(),
            0x3E or 0x3F => StrobeReturn(sideEffects, StopDma),
            _ => 0x00
        };
    }

    public void WriteByte(uint address, byte value)
    {
        uint offset = address & 0xFFFF;
        if (offset >= 0x40 && offset < 0x50)
        {
            if ((offset & 3) == 1) { _sasr = (byte)(value & 0x1F); return; }
            if ((offset & 3) == 3) { WriteScmd(value); return; }
            return;
        }

        switch (offset)
        {
            case 0x02 or 0x03: _dawr = value; break;
            case 0x04: _wtc = (_wtc & 0x00FF_FFFFu) | ((uint)value << 24); break;
            case 0x05: _wtc = (_wtc & 0xFF00_FFFFu) | ((uint)value << 16); break;
            case 0x06: _wtc = (_wtc & 0xFFFF_00FFu) | ((uint)value << 8); break;
            case 0x07: _wtc = (_wtc & 0xFFFF_FF00u) | value; break;
            case 0x0A: _cntr = (ushort)((_cntr & 0x00FF) | (value << 8)); NotifyIrq(); break;
            case 0x0B:
                _cntr = (ushort)((_cntr & 0xFF00) | value);
                if ((_cntr & CntrPrest) != 0) ResetWd33c93();
                NotifyIrq();
                break;
            case 0x0C: _acr = (_acr & 0x00FF_FFFFu) | ((uint)value << 24); break;
            case 0x0D: _acr = (_acr & 0xFF00_FFFFu) | ((uint)value << 16); break;
            case 0x0E: _acr = (_acr & 0xFFFF_00FFu) | ((uint)value << 8); break;
            case 0x0F: _acr = (_acr & 0xFFFF_FF00u) | value; break;
            case 0x12 or 0x13: StartDma(); break;
            case 0x16 or 0x17: FlushDma(); break;
            case 0x1A or 0x1B: ClearInt(); break;
            case 0x3E or 0x3F: StopDma(); break;
        }
    }

    public ushort ReadWordBigEndian(uint address)
    {
        uint offset = address & 0xFFFF;
        if (offset == 0x1E) return BuildIstr();
        if (offset == 0x0A) return _cntr;
        if (offset == 0x12) { StartDma(); return 0; }
        if (offset == 0x16) { FlushDma(); return 0; }
        if (offset == 0x1A) { ClearInt(); return 0; }
        if (offset == 0x3E) { StopDma(); return 0; }
        return (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
    }

    public void WriteWordBigEndian(uint address, ushort value)
    {
        uint offset = address & 0xFFFF;
        if (offset == 0x0A)
        {
            _cntr = value;
            if ((_cntr & CntrPrest) != 0) ResetWd33c93();
            NotifyIrq();
            return;
        }
        if (offset == 0x12) { StartDma(); return; }
        if (offset == 0x16) { FlushDma(); return; }
        if (offset == 0x1A) { ClearInt(); return; }
        if (offset == 0x3E) { StopDma(); return; }
        WriteByte(address, (byte)(value >> 8));
        WriteByte(address + 1, (byte)value);
    }

    public uint ReadLongBigEndian(uint address)
    {
        uint offset = address & 0xFFFF;
        if (offset == 0x04) return _wtc;
        if (offset == 0x0C) return _acr;
        return ((uint)ReadWordBigEndian(address) << 16) | ReadWordBigEndian(address + 2);
    }

    public void WriteLongBigEndian(uint address, uint value)
    {
        uint offset = address & 0xFFFF;
        if (offset == 0x04) { _wtc = value; return; }
        if (offset == 0x0C) { _acr = value; return; }
        WriteWordBigEndian(address, (ushort)(value >> 16));
        WriteWordBigEndian(address + 2, (ushort)value);
    }

    private static byte StrobeReturn(bool sideEffects, Action action)
    {
        if (sideEffects) action();
        return 0;
    }

    private ushort BuildIstr()
    {
        ushort istr = IstrFeFlg;
        bool intSource = (_auxStatus & AuxInt) != 0;
        if (intSource) istr |= IstrInts;
        if ((_cntr & CntrIntEn) != 0 && (intSource || _dmacIntPending)) istr |= IstrIntP;
        return istr;
    }

    private void StartDma() => _dmaActive = true;
    private void FlushDma() { }
    private void StopDma() => _dmaActive = false;
    private void ClearInt() { _dmacIntPending = false; NotifyIrq(); }

    private void ResetWd33c93()
    {
        byte ownId = _regs[RegOwnId];
        Array.Clear(_regs);
        _regs[RegOwnId] = ownId;
        _pioRead = _pioWrite = 0;
        _pioDir = PioNone;
        _pioRemaining = 0;
        _pioSingleByte = false;
        _queuedStatus = null;
        _phase = PhaseIdle;
        _streamingRead = false;
        _auxStatus = AuxInt;
        _regs[RegScsiStatus] = (ownId & 0x08) != 0 ? (byte)0x01 : (byte)0x00;
        NotifyIrq();
    }

    private byte ReadScmd()
    {
        int reg = _sasr & 0x1F;
        byte value;
        if (reg == RegAuxStatus)
        {
            value = _auxStatus;
        }
        else if (reg == RegData)
        {
            value = ReadPioDataByte();
        }
        else
        {
            value = _regs[reg];
            if (reg == RegScsiStatus)
            {
                if (_queuedStatus is { } next)
                {
                    _queuedStatus = null;
                    _regs[RegScsiStatus] = next;
                    _auxStatus |= AuxInt;
                }
                else
                {
                    _auxStatus &= unchecked((byte)~AuxInt);
                }
                NotifyIrq();
            }
        }

        if (reg is not (RegCommand or RegData or RegAuxStatus))
            _sasr = (byte)((reg + 1) & 0x1F);
        return value;
    }

    private void WriteScmd(byte value)
    {
        int reg = _sasr & 0x1F;
        if (reg == RegData)
        {
            WritePioDataByte(value);
            return;
        }
        if (reg == RegCommand)
        {
            _regs[RegCommand] = value;
            ExecuteCommand(value);
            return;
        }
        if (reg != RegAuxStatus)
        {
            _regs[reg] = value;
            _sasr = (byte)((reg + 1) & 0x1F);
        }
    }

    private void ExecuteCommand(byte cmd)
    {
        switch (cmd & 0x7F)
        {
            case 0x00: // RESET
                ResetWd33c93();
                break;
            case 0x01: // ABORT
                _pioDir = PioNone;
                _auxStatus &= unchecked((byte)~AuxDbr);
                RaiseStatus(0x80);
                break;
            case 0x02: // ASSERT ATN
            case 0x04: // DISCONNECT
                _pioDir = PioNone;
                _auxStatus &= unchecked((byte)~AuxDbr);
                _phase = PhaseIdle;
                RaiseStatus(0x85);
                break;
            case 0x03: // NEGATE ACK
                _pioDir = PioNone;
                _auxStatus &= unchecked((byte)~AuxDbr);
                _phase = PhaseIdle;
                RaiseStatus(0x85);
                break;
            case 0x06: // SELECT WITH ATN
            case 0x07: // SELECT WITHOUT ATN
                ExecuteSelectOnly((cmd & 0x7F) == 0x06);
                break;
            case 0x08: // SELECT WITH ATN AND TRANSFER
            case 0x09: // SELECT WITHOUT ATN AND TRANSFER
                ExecuteSelectAndTransfer();
                break;
            case 0x20: // TRANSFER INFO
                ExecuteTransferInfo((cmd & 0x80) != 0);
                break;
            default:
                RaiseStatus(0x42);
                break;
        }
    }

    private void ExecuteSelectOnly(bool withAtn)
    {
        int targetId = _regs[RegDestinationId] & 0x07;
        _lun = _regs[RegTargetLun] & 0x07;
        _queuedStatus = null;
        _pioDir = PioNone;
        _auxStatus &= unchecked((byte)~AuxDbr);
        _streamingRead = false;
        if (targetId != 0 || !Disk.HasImage)
        {
            _phase = PhaseIdle;
            RaiseStatus(0x42);
            return;
        }
        _cdbIndex = 0;
        _cdbLength = 6;
        _regs[RegCommandPhase] = 0;
        _phase = withAtn ? PhaseMsgOut : PhaseCommand;
        RaiseStatus(0x11, withAtn ? (byte)0x8E : (byte)0x8A);
    }

    private void ExecuteSelectAndTransfer()
    {
        // Status-phase resume used by scsidisk 40.12 (COMMAND_PHASE=$46 + CMD $09).
        if (_phase == PhaseStatus && _regs[RegCommandPhase] == 0x46)
        {
            _regs[RegTargetLun] = _pendingStatusByte;
            _regs[RegCommandPhase] = 0x60;
            _phase = PhaseIdle;
            SetTransferCount(0);
            RaiseStatus(0x16, 0x85);
            return;
        }

        int targetId = _regs[RegDestinationId] & 0x07;
        int lun = _regs[RegTargetLun] & 0x07;
        if (targetId != 0 || !Disk.HasImage)
        {
            _phase = PhaseIdle;
            RaiseStatus(0x42);
            return;
        }

        byte scsiStatus = ExecuteScsiCommand(lun, phaseMode: false);
        _regs[RegTargetLun] = scsiStatus;
        _regs[RegCommandPhase] = 0x60;
        _phase = PhaseIdle;
        SetTransferCount(0);
        RaiseStatus(0x16, 0x85);
    }

    private void ExecuteTransferInfo(bool singleByte)
    {
        uint tc = singleByte ? 1u : GetTransferCount();
        if (tc == 0) tc = 1;
        bool useDma = !singleByte && (_regs[RegControl] & CtrlDma) != 0 && _dmaActive && _readMemory is not null && _writeMemory is not null;

        if (!useDma)
        {
            _pioSingleByte = singleByte;
            _pioRemaining = tc;
            _pioDir = _phase is PhaseMsgOut or PhaseCommand or PhaseDataOut ? PioOut : PioIn;
            _auxStatus |= AuxDbr;
            if (_phase == PhaseStatus)
            {
                _pioBuffer[0] = _pendingStatusByte;
                _pioRead = 0;
                _pioWrite = 1;
            }
            else if (_phase == PhaseMsgIn)
            {
                _pioBuffer[0] = 0x00; // Command Complete
                _pioRead = 0;
                _pioWrite = 1;
            }
            return;
        }

        // DMA path
        switch (_phase)
        {
            case PhaseDataIn:
            {
                uint sent = 0;
                if (_streamingRead)
                {
                    int totalBytes = _pendingReadCount * AmigaHardDisk.SectorBytes;
                    while (sent < tc && _pendingReadOffset < totalBytes)
                    {
                        int secOff = _pendingReadOffset % AmigaHardDisk.SectorBytes;
                        if (secOff == 0)
                            Disk.ReadSector(_pendingReadLba + (uint)(_pendingReadOffset / AmigaHardDisk.SectorBytes), _sectorBuffer);
                        _writeMemory!(_acr++, _sectorBuffer[secOff]);
                        _pendingReadOffset++;
                        sent++;
                    }
                    uint residual = tc - sent;
                    SetTransferCount(residual);
                    if (_pendingReadOffset >= totalBytes)
                    {
                        _streamingRead = false;
                        _phase = PhaseStatus;
                        RaiseStatus(residual > 0 ? (byte)0x4B : (byte)0x1B);
                    }
                    else
                    {
                        RaiseStatus(0x19);
                    }
                }
                else
                {
                    while (sent < tc && _pioRead < _pioWrite)
                    {
                        _writeMemory!(_acr++, _pioBuffer[_pioRead++]);
                        sent++;
                    }
                    uint residual = tc - sent;
                    SetTransferCount(residual);
                    if (_pioRead >= _pioWrite)
                    {
                        _phase = PhaseStatus;
                        RaiseStatus(residual > 0 ? (byte)0x4B : (byte)0x1B);
                    }
                    else
                    {
                        RaiseStatus(0x19);
                    }
                }
                break;
            }
            case PhaseDataOut:
            {
                int totalBytes = _pendingWriteCount * AmigaHardDisk.SectorBytes;
                uint received = 0;
                while (received < tc && _pendingWriteOffset < totalBytes)
                {
                    byte b = _readMemory!(_acr++);
                    int secOff = _pendingWriteOffset % AmigaHardDisk.SectorBytes;
                    _sectorBuffer[secOff] = b;
                    _pendingWriteOffset++;
                    received++;
                    if (secOff == AmigaHardDisk.SectorBytes - 1)
                        Disk.WriteSector(_pendingWriteLba + (uint)(_pendingWriteOffset / AmigaHardDisk.SectorBytes - 1), _sectorBuffer);
                }
                uint residual = tc - received;
                SetTransferCount(residual);
                if (_pendingWriteOffset >= totalBytes)
                {
                    _pendingStatusByte = Disk.IsWriteProtected ? StatusCheckCondition : StatusGood;
                    _phase = PhaseStatus;
                    RaiseStatus(residual > 0 ? (byte)0x4B : (byte)0x1B);
                }
                else
                {
                    RaiseStatus(0x18);
                }
                break;
            }
            default:
                SetTransferCount(0);
                RaiseStatus(0x85);
                break;
        }
    }

    private void WritePioDataByte(byte value)
    {
        if (_pioDir != PioOut)
        {
            if (_pioWrite < PioCapacity) _pioBuffer[_pioWrite++] = value;
            return;
        }

        if (_pioRemaining > 0) _pioRemaining--;
        if (!_pioSingleByte) DecrementTransferCount();

        switch (_phase)
        {
            case PhaseMsgOut:
                if ((value & 0x80) != 0) _lun = value & 7;
                if (_pioRemaining == 0) FinishPio(PhaseCommand, 0x1A);
                break;

            case PhaseCommand:
                if (_cdbIndex < 12)
                {
                    _regs[RegCdbStart + _cdbIndex++] = value;
                    if (_cdbIndex == 1)
                        _cdbLength = (value >> 5) switch { 0 => 6, 1 or 2 => 10, 5 => 12, _ => 6 };
                }
                if (_cdbIndex >= _cdbLength)
                    FinishCommandPhase();
                else if (_pioRemaining == 0)
                    FinishPio(PhaseCommand, 0x1A);
                break;

            case PhaseDataOut:
            {
                int totalBytes = _pendingWriteCount * AmigaHardDisk.SectorBytes;
                if (_pendingWriteOffset < totalBytes)
                {
                    int secOff = _pendingWriteOffset % AmigaHardDisk.SectorBytes;
                    _sectorBuffer[secOff] = value;
                    _pendingWriteOffset++;
                    if (secOff == AmigaHardDisk.SectorBytes - 1)
                        Disk.WriteSector(_pendingWriteLba + (uint)(_pendingWriteOffset / AmigaHardDisk.SectorBytes - 1), _sectorBuffer);
                }
                if (_pendingWriteOffset >= totalBytes)
                {
                    _pendingStatusByte = Disk.IsWriteProtected ? StatusCheckCondition : StatusGood;
                    FinishPio(PhaseStatus, HasResidualTc() ? (byte)0x4B : (byte)0x1B);
                }
                else if (_pioRemaining == 0)
                {
                    FinishPio(PhaseDataOut, 0x18);
                }
                break;
            }
        }
    }

    private byte ReadPioDataByte()
    {
        if (_pioDir != PioIn)
        {
            byte v = _pioRead < _pioWrite ? _pioBuffer[_pioRead++] : (byte)0;
            if (_pioRead >= _pioWrite) _auxStatus &= unchecked((byte)~AuxDbr);
            return v;
        }

        byte value = 0;
        bool dataEnded = false;

        if (_phase == PhaseDataIn && _streamingRead)
        {
            int totalBytes = _pendingReadCount * AmigaHardDisk.SectorBytes;
            if (_pendingReadOffset < totalBytes)
            {
                int secOff = _pendingReadOffset % AmigaHardDisk.SectorBytes;
                if (secOff == 0)
                    Disk.ReadSector(_pendingReadLba + (uint)(_pendingReadOffset / AmigaHardDisk.SectorBytes), _sectorBuffer);
                value = _sectorBuffer[secOff];
                _pendingReadOffset++;
            }
            dataEnded = _pendingReadOffset >= totalBytes;
            if (dataEnded) _streamingRead = false;
        }
        else
        {
            value = _pioRead < _pioWrite ? _pioBuffer[_pioRead++] : (byte)0;
            dataEnded = _pioRead >= _pioWrite;
        }

        if (_pioRemaining > 0) _pioRemaining--;
        if (!_pioSingleByte) DecrementTransferCount();

        if (_phase == PhaseDataIn && dataEnded)
            FinishPio(PhaseStatus, HasResidualTc() ? (byte)0x4B : (byte)0x1B);
        else if (_phase == PhaseStatus && (dataEnded || _pioRemaining == 0))
            FinishPio(PhaseMsgIn, 0x1F);
        else if (_phase == PhaseMsgIn && (dataEnded || _pioRemaining == 0))
            FinishPio(PhaseMsgIn, 0x20);
        else if (_pioRemaining == 0)
            FinishPio(_phase, _phase == PhaseDataIn ? (byte)0x19 : (byte)0x20);

        return value;
    }

    private void FinishCommandPhase()
    {
        _pioDir = PioNone;
        _auxStatus &= unchecked((byte)~AuxDbr);
        byte op = _regs[RegCdbStart];
        if (op is 0x0A or 0x2A)
        {
            _pendingWriteLba = op == 0x0A
                ? ((uint)(_regs[RegCdbStart + 1] & 0x1F) << 16) | ((uint)_regs[RegCdbStart + 2] << 8) | _regs[RegCdbStart + 3]
                : ((uint)_regs[RegCdbStart + 2] << 24) | ((uint)_regs[RegCdbStart + 3] << 16) | ((uint)_regs[RegCdbStart + 4] << 8) | _regs[RegCdbStart + 5];
            _pendingWriteCount = op == 0x0A
                ? (_regs[RegCdbStart + 4] == 0 ? 256 : _regs[RegCdbStart + 4])
                : ((_regs[RegCdbStart + 7] << 8) | _regs[RegCdbStart + 8]);
            _pendingWriteOffset = 0;
            _phase = PhaseDataOut;
            RaiseStatus(0x18);
            return;
        }

        _pendingStatusByte = ExecuteScsiCommand(_lun, phaseMode: true);
        if (_streamingRead || _pioWrite > _pioRead)
        {
            _phase = PhaseDataIn;
            RaiseStatus(0x19);
        }
        else
        {
            _phase = PhaseStatus;
            RaiseStatus(0x1B);
        }
    }

    private void FinishPio(int nextPhase, byte status)
    {
        _pioDir = PioNone;
        _pioRemaining = 0;
        _auxStatus &= unchecked((byte)~AuxDbr);
        _phase = nextPhase;
        RaiseStatus(status);
    }

    private bool HasResidualTc() => !_pioSingleByte && GetTransferCount() > 0;

    private void DecrementTransferCount()
    {
        uint tc = GetTransferCount();
        if (tc > 0) SetTransferCount(tc - 1);
    }

    private byte ExecuteScsiCommand(int lun, bool phaseMode)
    {
        byte opcode = _regs[RegCdbStart];
        uint requested = phaseMode ? 0u : GetTransferCount();
        bool useDma = !phaseMode && (_regs[RegControl] & CtrlDma) != 0 && _dmaActive && _readMemory is not null && _writeMemory is not null;

        switch (opcode)
        {
            case 0x00: // TEST UNIT READY
                if (!Disk.HasImage) { SetSense(0x02, 0x3A, 0x00); return StatusCheckCondition; }
                return StatusGood;

            case 0x03: // REQUEST SENSE
            {
                Span<byte> sense = stackalloc byte[18];
                sense.Clear();
                sense[0] = 0x70;
                sense[2] = _senseKey;
                sense[7] = 0x0A;
                sense[12] = _senseAsc;
                sense[13] = _senseAscq;
                _senseKey = _senseAsc = _senseAscq = 0;
                int len = (int)Math.Min(requested > 0 ? requested : _regs[RegCdbStart + 4], 18u);
                StageOrSendDataIn(sense[..len], useDma, phaseMode);
                return StatusGood;
            }

            case 0x12: // INQUIRY
            {
                Span<byte> inq = stackalloc byte[36];
                inq.Clear();
                if (lun != 0)
                {
                    inq[0] = 0x7F;
                }
                else
                {
                    inq[0] = 0x00;
                    inq[2] = 0x02;
                    inq[3] = 0x02;
                    inq[4] = 31;
                    Encoding.ASCII.GetBytes("WPFAPP4 ").CopyTo(inq[8..16]);
                    Encoding.ASCII.GetBytes("AMIGA SCSI HDF  ").CopyTo(inq[16..32]);
                    Encoding.ASCII.GetBytes("1.0 ").CopyTo(inq[32..36]);
                }
                int allocLen = _regs[RegCdbStart + 4];
                int len = (int)Math.Min(requested > 0 ? requested : (uint)allocLen, (uint)inq.Length);
                StageOrSendDataIn(inq[..len], useDma, phaseMode);
                return StatusGood;
            }

            case 0x1A: // MODE SENSE(6)
            {
                byte pageCode = (byte)(_regs[RegCdbStart + 2] & 0x3F);
                Span<byte> mode = stackalloc byte[64];
                mode.Clear();
                int pos = 4;
                BinaryPrimitives.WriteUInt32BigEndian(mode[pos..], Disk.TotalSectors);
                BinaryPrimitives.WriteUInt32BigEndian(mode[(pos + 4)..], AmigaHardDisk.SectorBytes);
                pos += 8;
                if (pageCode is 0x03 or 0x3F)
                {
                    mode[pos] = 0x03;
                    mode[pos + 1] = 0x16;
                    BinaryPrimitives.WriteUInt16BigEndian(mode[(pos + 10)..], AmigaHardDisk.DefaultSectorsPerTrack);
                    BinaryPrimitives.WriteUInt16BigEndian(mode[(pos + 12)..], AmigaHardDisk.SectorBytes);
                    pos += 24;
                }
                if (pageCode is 0x04 or 0x3F)
                {
                    mode[pos] = 0x04;
                    mode[pos + 1] = 0x16;
                    uint cyl = Disk.Cylinders;
                    mode[pos + 2] = (byte)(cyl >> 16);
                    mode[pos + 3] = (byte)(cyl >> 8);
                    mode[pos + 4] = (byte)cyl;
                    mode[pos + 5] = (byte)AmigaHardDisk.DefaultHeads;
                    pos += 24;
                }
                mode[0] = (byte)(pos - 1);
                mode[2] = Disk.IsWriteProtected ? (byte)0x80 : (byte)0x00;
                mode[3] = 8;
                int allocLen = _regs[RegCdbStart + 4];
                int len = (int)Math.Min(requested > 0 ? requested : (uint)allocLen, (uint)pos);
                StageOrSendDataIn(mode[..len], useDma, phaseMode);
                return StatusGood;
            }

            case 0x1B: // START/STOP UNIT
                return StatusGood;

            case 0x25: // READ CAPACITY(10)
            {
                Span<byte> cap = stackalloc byte[8];
                uint lastLba = Disk.TotalSectors > 0 ? Disk.TotalSectors - 1 : 0;
                BinaryPrimitives.WriteUInt32BigEndian(cap[0..4], lastLba);
                BinaryPrimitives.WriteUInt32BigEndian(cap[4..8], AmigaHardDisk.SectorBytes);
                StageOrSendDataIn(cap, useDma, phaseMode);
                return StatusGood;
            }

            case 0x08: // READ(6)
            {
                uint lba = ((uint)(_regs[RegCdbStart + 1] & 0x1F) << 16)
                         | ((uint)_regs[RegCdbStart + 2] << 8)
                         | _regs[RegCdbStart + 3];
                int count = _regs[RegCdbStart + 4] == 0 ? 256 : _regs[RegCdbStart + 4];
                return ExecuteRead(lba, count, useDma, phaseMode);
            }

            case 0x0A: // WRITE(6)
            {
                uint lba = ((uint)(_regs[RegCdbStart + 1] & 0x1F) << 16)
                         | ((uint)_regs[RegCdbStart + 2] << 8)
                         | _regs[RegCdbStart + 3];
                int count = _regs[RegCdbStart + 4] == 0 ? 256 : _regs[RegCdbStart + 4];
                return ExecuteWrite(lba, count, useDma);
            }

            case 0x28: // READ(10)
            {
                uint lba = ((uint)_regs[RegCdbStart + 2] << 24)
                         | ((uint)_regs[RegCdbStart + 3] << 16)
                         | ((uint)_regs[RegCdbStart + 4] << 8)
                         | _regs[RegCdbStart + 5];
                int count = (_regs[RegCdbStart + 7] << 8) | _regs[RegCdbStart + 8];
                return ExecuteRead(lba, count, useDma, phaseMode);
            }

            case 0x2A: // WRITE(10)
            {
                uint lba = ((uint)_regs[RegCdbStart + 2] << 24)
                         | ((uint)_regs[RegCdbStart + 3] << 16)
                         | ((uint)_regs[RegCdbStart + 4] << 8)
                         | _regs[RegCdbStart + 5];
                int count = (_regs[RegCdbStart + 7] << 8) | _regs[RegCdbStart + 8];
                return ExecuteWrite(lba, count, useDma);
            }

            default:
                SetSense(0x05, 0x20, 0x00);
                return StatusCheckCondition;
        }
    }

    private byte ExecuteRead(uint lba, int count, bool useDma, bool phaseMode)
    {
        if (count == 0) return StatusGood;
        if (lba + (uint)count > Disk.TotalSectors)
        {
            SetSense(0x05, 0x21, 0x00);
            return StatusCheckCondition;
        }

        if (phaseMode)
        {
            _streamingRead = true;
            _pendingReadLba = lba;
            _pendingReadCount = count;
            _pendingReadOffset = 0;
            return StatusGood;
        }

        _pioRead = _pioWrite = 0;
        for (int i = 0; i < count; i++)
        {
            Disk.ReadSector(lba + (uint)i, _sectorBuffer);
            if (useDma && (_cntr & CntrDdir) == 0)
            {
                for (int b = 0; b < AmigaHardDisk.SectorBytes; b++)
                    _writeMemory!(_acr++, _sectorBuffer[b]);
            }
            else
            {
                int copy = Math.Min(AmigaHardDisk.SectorBytes, PioCapacity - _pioWrite);
                _sectorBuffer.AsSpan(0, copy).CopyTo(_pioBuffer.AsSpan(_pioWrite));
                _pioWrite += copy;
            }
        }
        if (_pioWrite > _pioRead) _auxStatus |= AuxDbr;
        return StatusGood;
    }

    private byte ExecuteWrite(uint lba, int count, bool useDma)
    {
        if (count == 0) return StatusGood;
        if (Disk.IsWriteProtected)
        {
            SetSense(0x07, 0x27, 0x00);
            return StatusCheckCondition;
        }
        if (lba + (uint)count > Disk.TotalSectors)
        {
            SetSense(0x05, 0x21, 0x00);
            return StatusCheckCondition;
        }

        for (int i = 0; i < count; i++)
        {
            if (useDma && (_cntr & CntrDdir) != 0)
            {
                for (int b = 0; b < AmigaHardDisk.SectorBytes; b++)
                    _sectorBuffer[b] = _readMemory!(_acr++);
            }
            else
            {
                for (int b = 0; b < AmigaHardDisk.SectorBytes; b++)
                    _sectorBuffer[b] = _pioRead < _pioWrite ? _pioBuffer[_pioRead++] : (byte)0;
            }
            Disk.WriteSector(lba + (uint)i, _sectorBuffer);
        }
        return StatusGood;
    }

    private void StageOrSendDataIn(ReadOnlySpan<byte> data, bool useDma, bool phaseMode)
    {
        if (useDma && (_cntr & CntrDdir) == 0)
        {
            for (int i = 0; i < data.Length; i++)
                _writeMemory!(_acr++, data[i]);
            return;
        }
        _pioRead = 0;
        int copy = Math.Min(data.Length, PioCapacity);
        data[..copy].CopyTo(_pioBuffer);
        _pioWrite = copy;
        if (!phaseMode && copy > 0) _auxStatus |= AuxDbr;
    }

    private uint GetTransferCount() =>
        ((uint)_regs[RegTransferCountHi] << 16) | ((uint)_regs[RegTransferCountMid] << 8) | _regs[RegTransferCountLo];

    private void SetTransferCount(uint value)
    {
        _regs[RegTransferCountHi] = (byte)(value >> 16);
        _regs[RegTransferCountMid] = (byte)(value >> 8);
        _regs[RegTransferCountLo] = (byte)value;
    }

    private void SetSense(byte key, byte asc, byte ascq)
    {
        _senseKey = key;
        _senseAsc = asc;
        _senseAscq = ascq;
    }

    private void RaiseStatus(byte status, byte? followUp = null)
    {
        _regs[RegScsiStatus] = status;
        _queuedStatus = followUp;
        _auxStatus |= AuxInt;
        NotifyIrq();
    }

    private void NotifyIrq() => IrqChanged?.Invoke(IrqAsserted);

    public AmigaWd33c93ScsiSnapshot Capture() => new(
        (byte[])_regs.Clone(), _sasr, _auxStatus, _wtc, _acr, _cntr, _dawr,
        _dmaActive, _dmacIntPending, _senseKey, _senseAsc, _senseAscq,
        (byte[])_pioBuffer.Clone(), _pioRead, _pioWrite);

    public void Restore(AmigaWd33c93ScsiSnapshot? snapshot)
    {
        if (snapshot is null) { Reset(); return; }
        Array.Copy(snapshot.Registers, _regs, Math.Min(snapshot.Registers.Length, _regs.Length));
        _sasr = snapshot.Sasr;
        _auxStatus = snapshot.AuxStatus;
        _wtc = snapshot.Wtc;
        _acr = snapshot.Acr;
        _cntr = snapshot.Cntr;
        _dawr = snapshot.Dawr;
        _dmaActive = snapshot.DmaActive;
        _dmacIntPending = snapshot.DmacIntPending;
        _senseKey = snapshot.SenseKey;
        _senseAsc = snapshot.SenseAsc;
        _senseAscq = snapshot.SenseAscq;
        Array.Copy(snapshot.PioBuffer, _pioBuffer, Math.Min(snapshot.PioBuffer.Length, _pioBuffer.Length));
        _pioRead = snapshot.PioRead;
        _pioWrite = snapshot.PioWrite;
        NotifyIrq();
    }
}
