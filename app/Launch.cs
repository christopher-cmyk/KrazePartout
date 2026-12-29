using System.Diagnostics;
using System.Text.Json;

namespace ModeConsole;

/// What American Launcher passes to a custom runner: run "game.exe" --execute [--console series-x].
public sealed record LaunchRequest(string GameExe, string? Console)
{
    public static LaunchRequest? Parse(string[] args)
    {
        if (args.Length < 2 || args[0] != "run") return null;
        var console = Array.IndexOf(args, "--console");
        return new LaunchRequest(args[1], console >= 0 && console + 1 < args.Length ? args[console + 1] : null);
    }
}

/// The folders chosen in American Launcher, when it is installed.
public sealed record LauncherPaths(string GameExe, string DarnerFolder, string VodkaFolder)
{
    public static LauncherPaths Read(string localAppData)
    {
        string game = "", darner = "", vodka = "";
        try
        {
            var config = Path.Combine(localAppData, "AmericasLauncher", "config.json");
            if (File.Exists(config))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(config));
                string Value(string name) =>
                    json.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                (game, darner, vodka) = (Value("GameExe"), Value("DarnerFolder"), Value("VodkaContinuedDir"));
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { }
        return new LauncherPaths(game, darner, vodka.Length > 0 ? vodka : Path.Combine(localAppData, "vodka-continued"));
    }
}

/// Starts a game: GTA VI goes through Darner or Vodka Continued, any other game through its own program.
public static class Runner
{
    public const string GameProgram = "game_scarlett_master.exe";

    /// Windows cannot open the console's program by itself (it asks for xmem.dll): it is never what gets started.
    public static bool IsGameProgram(string path) =>
        Path.GetFileName(path).Equals(GameProgram, StringComparison.OrdinalIgnoreCase);

    public static bool IsPort(Game game) => game.Kind is GameKind.Vodka or GameKind.Darner;

    public static string? Find(Game game, string? gameExe, LauncherPaths launcher)
    {
        var name = game.Kind switch { GameKind.Darner => "darner.exe", GameKind.Vodka => "vodka-continued.exe", _ => null };
        var candidates = new List<string> { game.Exe };
        if (name is not null)
        {
            var folder = game.Kind == GameKind.Darner ? launcher.DarnerFolder : launcher.VodkaFolder;
            if (folder.Length > 0) candidates.Add(Path.Combine(folder, name));
            if (Path.GetDirectoryName(gameExe) is { Length: > 0 } beside) candidates.Add(Path.Combine(beside, name));
        }
        return candidates.FirstOrDefault(c => File.Exists(c) && !IsGameProgram(c));
    }

    /// American Launcher keeps Vodka Continued's saves and settings beside it; the profile must go there.
    public static void UseRunnerData(Game game, string? runner, LauncherPaths launcher)
    {
        if (game.Kind != GameKind.Vodka || game.SettingsChosen || runner is null) return;
        var folder = Path.GetDirectoryName(runner)!;
        var data = Path.Combine(folder, "data");
        if (Directory.Exists(data) || folder.Equals(launcher.VodkaFolder, StringComparison.OrdinalIgnoreCase))
            game.SettingsFile = Path.Combine(data, "7952987A", "settings.ini");
    }

    /// The port's own messages go to `log`: without them a crash says nothing but a number.
    public static ProcessStartInfo StartInfo(Game game, string runner, string? gameExe, string console, string log)
    {
        var folder = Path.GetDirectoryName(runner)!;
        var start = new ProcessStartInfo(runner) { WorkingDirectory = folder, UseShellExecute = false };
        if (!IsPort(game)) return start;

        // cmd writes the file, so the game keeps running and logging even if this app is closed.
        start.FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        start.Arguments = "/d /s /c \"\"%MC_EXE%\" run \"%MC_GAME%\" --execute --console " +
                          (console == "series-x" ? "series-x" : "series-s") + " >\"%MC_LOG%\" 2>&1\"";
        start.CreateNoWindow = true;
        start.Environment["MC_EXE"] = runner;
        start.Environment["MC_GAME"] = gameExe!;
        start.Environment["MC_LOG"] = log;
        if (game.Kind == GameKind.Vodka)
        {
            if (game.SettingsFile.Length > 0)
                start.Environment["LARP_DATA_DIR"] = Path.GetDirectoryName(Path.GetDirectoryName(game.SettingsFile))!;
            // Where American Launcher tells Vodka Continued to find its files.
            foreach (var (variable, sub) in new[]
                     {
                         ("LARP_CACHE_DIR", "cache"), ("LARP_MODS_DIR", "mods"), ("LARP_DLSS_PATH", "dlss"),
                         ("LARP_STREAMLINE_DIR", "streamline"), ("LARP_FSR_PATH", "fsr"), ("LARP_XESS_PATH", "xess"),
                         ("LARP_MFG_UNLOCKER", @"mfg\MFGUnlocker.dll"),
                     })
                if (Path.Exists(Path.Combine(folder, sub))) start.Environment[variable] = Path.Combine(folder, sub);
        }
        return start;
    }
}
