using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;

namespace ModeConsole;

/// What the player saw during one game: average rate, the slowest 1 % and how often the target was held.
public sealed record FrameStats(double Average, double Low, double Held)
{
    /// Reads PresentMon's CSV. Returns null for less than a minute of pictures.
    public static FrameStats? Read(IEnumerable<string> lines, int target)
    {
        var chains = new Dictionary<string, List<double>>();
        int time = -1, chain = -1;
        foreach (var line in lines)
        {
            var cells = line.Split(',');
            if (time < 0)
            {
                time = Array.FindIndex(cells, c => c is "MsBetweenPresents" or "FrameTime");
                chain = Array.IndexOf(cells, "SwapChainAddress");
                if (time < 0) return null;
                continue;
            }
            // Longer stalls are loading screens, not the frame rate.
            if (cells.Length <= time || !double.TryParse(cells[time], CultureInfo.InvariantCulture, out var ms) || ms is <= 0 or > 500)
                continue;
            var key = chain >= 0 && chain < cells.Length ? cells[chain] : "";
            if (!chains.TryGetValue(key, out var list)) chains[key] = list = new List<double>();
            list.Add(ms);
        }

        // Overlays present too; the game is the one with the most pictures.
        var frames = chains.Values.MaxBy(f => f.Count);
        if (frames is null || frames.Sum() < 60_000) return null;
        var slowest = frames.OrderDescending().Take(Math.Max(1, frames.Count / 100)).Average();
        return new FrameStats(
            1000 * frames.Count / frames.Sum(),
            1000 / slowest,
            frames.Count(ms => ms <= 1000.0 / target * 1.15) / (double)frames.Count);
    }

    public bool Holds(int target) => Held >= 0.9 && Average >= target * 0.95;
}

/// Records the game's frames with Intel's PresentMon (MIT licence, carried inside this exe).
/// Windows only lets an administrator watch another program's frames, hence the prompt.
public sealed class FpsRecorder
{
    private const string Hash = "809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";

    private readonly Process _process;
    public string File { get; }

    private FpsRecorder(Process process, string file) => (_process, File) = (process, file);

    /// Returns null when the player refuses the Windows prompt.
    public static FpsRecorder? Start(string folder, IEnumerable<string> processNames)
    {
        var exe = Path.Combine(folder, "PresentMon.exe");
        var output = Path.Combine(folder, "images.csv");
        Directory.CreateDirectory(folder);
        System.IO.File.Delete(output);
        if (!System.IO.File.Exists(exe) || Sha256(exe) != Hash)
        {
            using var resource = typeof(FpsRecorder).Assembly.GetManifestResourceStream("PresentMon.exe")!;
            using var file = System.IO.File.Create(exe);
            resource.CopyTo(file);
        }

        // It runs as administrator: hold the file so it cannot be swapped between the check and the start.
        using var held = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(held)) != Hash)
            throw new InvalidOperationException("PresentMon.exe a été modifié.");
        var names = string.Join(" ", processNames.Select(n => $"--process_name \"{n}.exe\""));
        var start = new ProcessStartInfo(exe)
        {
            Arguments = $"{names} --output_file \"{output}\" --session_name ModeConsole --stop_existing_session " +
                        "--terminate_on_proc_exit --no_console_stats",
            UseShellExecute = true,
            // Not the folder this app runs from: a launcher could not replace it while PresentMon is open.
            WorkingDirectory = folder,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try { return new FpsRecorder(Process.Start(start)!, output); }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return null; }
    }

    private static string Sha256(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// Call once the game has closed; PresentMon then ends by itself.
    public FrameStats? Finish(int target)
    {
        try { _process.WaitForExit(8000); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { Thread.Sleep(3000); }
        _process.Dispose();
        if (!System.IO.File.Exists(File)) return null;
        using var reader = new StreamReader(new FileStream(File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return FrameStats.Read(Lines(reader), target);
    }

    private static IEnumerable<string> Lines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line) yield return line;
    }
}
