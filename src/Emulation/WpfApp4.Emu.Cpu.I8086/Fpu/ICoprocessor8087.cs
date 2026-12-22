namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>Koprocesor arytmetyczny podłączany do procesora: dostaje każdą instrukcję ESC (D8–DF) razem z już zdekodowanym operandem ModR/M.</summary>
public interface ICoprocessor8087
{
    event Action? UnmaskedErrorRaised;

    /// <summary>Current external interrupt output.</summary>
    bool InterruptRequested => false;

    /// <summary>CPU WAIT is observing the coprocessor.</summary>
    void OnWait() { }

    void Reset();

    /// <summary>Wykonuje jedną instrukcję ESC; <paramref name="modrm"/> jest już pobrany ze strumienia, <paramref name="operand"/> to wynik DecodeRm procesora.</summary>
    void Execute(byte esc, byte modrm, RmOperand operand);

    /// <summary>Czy koprocesor jeszcze liczy poprzednią instrukcję (bramkuje WAIT).</summary>
    bool Busy { get; }

    /// <summary>Procesor czeka na koniec obliczeń (WAIT albo kolejny ESC): zwraca, ile taktów jeszcze zostało, i zeruje licznik zajętości.</summary>
    int DrainBusyCycles();

    /// <summary>Upływ czasu: procesor wykonał instrukcję trwającą <paramref name="cycles"/> taktów, w tym czasie koprocesor liczył równolegle.</summary>
    void Elapse(int cycles);
}

/// <summary>Rejestry i adresowanie procesora potrzebne koprocesorowi (FSTSW AX zapisuje słowo stanu do AX; FSTENV/FSAVE potrzebują adresu rozkazu ESC i operandu).</summary>
public interface ICoprocessorHost
{
    ushort AX { get; set; }

    /// <summary>Segment (CS) pierwszego bajtu bieżącego rozkazu ESC.</summary>
    ushort CodeSegment { get; }

    /// <summary>Offset (IP) pierwszego bajtu bieżącego rozkazu ESC.</summary>
    ushort InstructionOffset { get; }

    /// <summary>Pełny offset EIP pierwszego bajtu bieżącego ESC; 16-bitowe hosty dziedziczą wartość IP.</summary>
    uint InstructionOffset32 => InstructionOffset;

    /// <summary>Domyślny rozmiar operandów bieżącej instrukcji FPU.</summary>
    bool OperandSize32 => false;

    /// <summary>Adres liniowy segment:offset – tryb rzeczywisty seg&lt;&lt;4+off, w chronionym przez deskryptor procesora.</summary>
    int LinearAddress(ushort segment, ushort offset);

    /// <summary>Adresowanie FPU z offsetem 32-bitowym; stare hosty zachowują semantykę segment:offset 16-bit.</summary>
    int LinearAddress(ushort segment, uint offset) => LinearAddress(segment, (ushort)offset);
}
