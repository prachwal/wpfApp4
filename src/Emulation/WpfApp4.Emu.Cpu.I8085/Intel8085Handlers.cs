using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>Handlery opkodów 8085 wpisywane do tabeli: RIM, SIM oraz EI/DI, które kończą pamięć IE sprzed TRAP (RIM czyta potem bieżące IE).</summary>
internal static class Intel8085Handlers
{
    // RIM tuż po EI czyta IE=0: EI włącza przerwania dopiero po następnej instrukcji (jak w 8080), a RIM jest właśnie tą instrukcją.
    // Że przerzutnik IE ustawia się wtedy tak późno także w układzie 8085, przyjęto za specyfikacją projektu; manual MCS-85 opisuje to jako
    // "przerwania włączone po następnej instrukcji" i nie rozstrzyga, co RIM odczyta w tym oknie.
    public static int Rim(Intel8080Cpu c)
    {
        var s = Unsafe.As<Intel8085Cpu>(c);
        c.R.A = s._int.Rim(s.InterruptsEnabled, s.SidInput);
        return 0;
    }

    // SIM zmienia maski i może zdjąć żądanie 7.5 (bit 4): bramka żądań obsługiwalnych wymaga przeliczenia w obu przypadkach.
    public static int Sim(Intel8080Cpu c)
    {
        var s = Unsafe.As<Intel8085Cpu>(c);
        s._int.Sim(c.R.A);
        s.Gate();
        return 0;
    }

    public static int Ei(Intel8080Cpu c)
    {
        var s = Unsafe.As<Intel8085Cpu>(c);
        s._int.TrapSaved = false;
        var cycles = Intel8080Cpu.Ei(c);
        s.Gate(); // poziomy RST x.5 stają się obsługiwalne w oknie opóźnienia EI
        return cycles;
    }

    public static int Di(Intel8080Cpu c)
    {
        var s = Unsafe.As<Intel8085Cpu>(c);
        s._int.TrapSaved = false;
        var cycles = Intel8080Cpu.Di(c);
        s.Gate();
        return cycles;
    }
}
