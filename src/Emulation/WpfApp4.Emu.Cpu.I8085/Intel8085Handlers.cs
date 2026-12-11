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

    // SIM może tylko zdjąć żądanie (bit 4); bramka NmiPending opada przy najbliższym TryServiceInterrupt.
    public static int Sim(Intel8080Cpu c)
    {
        Unsafe.As<Intel8085Cpu>(c)._int.Sim(c.R.A);
        return 0;
    }

    public static int Ei(Intel8080Cpu c)
    {
        Unsafe.As<Intel8085Cpu>(c)._int.TrapSaved = false;
        return Intel8080Cpu.Ei(c);
    }

    public static int Di(Intel8080Cpu c)
    {
        Unsafe.As<Intel8085Cpu>(c)._int.TrapSaved = false;
        return Intel8080Cpu.Di(c);
    }
}
