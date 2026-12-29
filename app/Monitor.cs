using System.Runtime.InteropServices;

namespace ModeConsole;

/// One reading taken while a game runs.
public sealed record Sample(double Gpu, double BusiestCore, double CpuTotal, double VramGb, int RamPercent);

/// Reads the same Windows performance counters as the Task Manager; no administrator rights needed.
public sealed class Monitor : IDisposable
{
    private readonly IntPtr _query;
    private readonly IntPtr _engines, _memory, _cores;

    public Monitor()
    {
        if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0)
            throw new InvalidOperationException("Les compteurs de performance de Windows sont indisponibles.");
        // The English names work whatever the language of Windows is.
        PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _engines);
        PdhAddEnglishCounter(_query, @"\GPU Process Memory(*)\Dedicated Usage", IntPtr.Zero, out _memory);
        PdhAddEnglishCounter(_query, @"\Processor Information(*)\% Processor Time", IntPtr.Zero, out _cores);
        PdhCollectQueryData(_query);
    }

    /// Loads since the previous call, for the processes of the game.
    public Sample Read(IReadOnlyCollection<int> processIds)
    {
        PdhCollectQueryData(_query);
        var prefixes = processIds.Select(id => $"pid_{id}_").ToList();
        bool OfGame(string instance) => prefixes.Any(p => instance.StartsWith(p, StringComparison.Ordinal));

        // An engine type ("3D", "Compute"…) is as loaded as the game keeps it; take the most loaded one.
        var gpu = Values(_engines).Where(v => OfGame(v.Instance))
            .GroupBy(v => v.Instance[(v.Instance.LastIndexOf('_') + 1)..])
            .Select(g => g.Sum(v => v.Value))
            .DefaultIfEmpty(0).Max();
        var vram = Values(_memory).Where(v => OfGame(v.Instance)).Sum(v => v.Value) / 1073741824.0;
        var cores = Values(_cores).ToList();

        return new Sample(
            Math.Min(gpu, 100),
            cores.Where(c => !c.Instance.EndsWith("_Total")).Select(c => c.Value).DefaultIfEmpty(0).Max(),
            cores.Where(c => c.Instance == "_Total").Select(c => c.Value).DefaultIfEmpty(0).First(),
            vram,
            Hardware.RamPercent());
    }

    private static IEnumerable<(string Instance, double Value)> Values(IntPtr counter)
    {
        const uint format = 0x200 | 0x8000; // double, not capped at 100
        uint size = 0;
        if (PdhGetFormattedCounterArray(counter, format, ref size, out _, IntPtr.Zero) != 0x800007D2) yield break;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(counter, format, ref size, out var count, buffer) != 0) yield break;
            // PDH_FMT_COUNTERVALUE_ITEM_W on x64: name, status, value.
            for (var i = 0; i < count; i++)
            {
                var item = buffer + i * 24;
                if ((uint)Marshal.ReadInt32(item, 8) > 1) continue;
                yield return (Marshal.PtrToStringUni(Marshal.ReadIntPtr(item))!,
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16)));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public void Dispose() => PdhCloseQuery(_query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}

public sealed record Diagnosis(Tuning Change, string Text)
{
    /// Readings are 3 seconds apart: two minutes of play.
    public const int MinimumSamples = 40;

    /// Finds what held the game back. Returns null when it did not run long enough.
    /// With the measured frames, quality only goes down when the target rate is not held.
    public static Diagnosis? Analyze(IEnumerable<Sample> samples, Hardware pc, FrameStats? frames = null, int target = 0)
    {
        // Menus, loading screens and a minimised game load the card very little.
        var played = samples.Where(s => s.Gpu >= 10).ToList();
        if (played.Count < MinimumSamples) return null;

        static double Median(IEnumerable<double> values)
        {
            var sorted = values.Order().ToList();
            return sorted[sorted.Count / 2];
        }

        var gpu = Median(played.Select(s => s.Gpu));
        var core = Median(played.Select(s => s.BusiestCore));
        var cpu = Median(played.Select(s => s.CpuTotal));
        var vram = played.Select(s => s.VramGb).Order().ElementAt(played.Count * 9 / 10);
        var ram = Median(played.Select(s => (double)s.RamPercent));

        var change = new Tuning();
        var held = frames?.Holds(target);
        var measured = frames is null ? "" : $"{frames.Average:0} FPS en moyenne, {frames.Low:0} dans les pires moments (objectif {target}). ";
        string text;
        if (pc.Gpu.VramGb >= 2 && vram >= pc.Gpu.VramGb * 0.92)
        {
            change.Texture = -1;
            text = $"La mémoire vidéo est pleine ({vram:0.0} Go sur {pc.Gpu.VramGb} Go) : textures allégées.";
        }
        else if (held == false && gpu >= 90 || held is null && gpu >= 95)
        {
            change.Resolution = -1;
            text = $"La carte graphique est à fond ({gpu:0} %) : résolution de rendu abaissée.";
        }
        else if (held == false || held is null && gpu < 75 && (core >= 90 || cpu >= 85))
        {
            change.Cpu = -1;
            text = $"Le processeur freine la carte graphique ({gpu:0} % seulement) : moins de monde et de distance.";
        }
        else if (gpu < (held == true ? 70 : 65))
        {
            change.Resolution = 1;
            text = $"La carte graphique a de la marge ({gpu:0} %) : image rendue plus nette.";
        }
        else
            text = $"Bien réglé : carte graphique à {gpu:0} %.";

        if (ram >= 90) text += $" La mémoire vive est presque pleine ({ram:0} %) : fermez des applications.";
        return new Diagnosis(change, measured + text);
    }
}
