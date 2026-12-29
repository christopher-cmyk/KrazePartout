using System.Text.Json;

namespace ModeConsole;

/// What the player chose in this app, and what it learned about each game.
public sealed class Settings
{
    public List<Game> Games { get; set; } = new();
    public Dictionary<string, Tuning> Tunings { get; set; } = new();
    public List<string> Suspend { get; set; } = new();
    /// GTA VI's own program (game_scarlett_master.exe), when the player chose it.
    public string GameExe { get; set; } = "";
    public bool ChangeGame { get; set; } = true;
    public bool ChangeWindows { get; set; } = true;
    public bool MeasureFps { get; set; } = true;

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModeConsole");

    private static string FilePath => Path.Combine(Folder, "options.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                settings.Repair();
                return settings;
            }
        }
        catch (JsonException) { }
        return new Settings();
    }

    /// Earlier versions let GTA VI's program be chosen as the program to start. Remember it as the game instead.
    public void Repair()
    {
        foreach (var game in Games.Where(g => Runner.IsGameProgram(g.Exe)))
        {
            if (GameExe.Length == 0) GameExe = game.Exe;
            game.Exe = "";
        }
        // An entry added for that program alone has nothing left to start.
        Games.RemoveAll(g => g.Kind == GameKind.Other && g.Exe.Length == 0);
    }

    public void Save() => AtomicFile.Write(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

    /// The games found on this PC, with the player's own additions and choices on top.
    public List<Game> AllGames()
    {
        var found = ModeConsole.Games.Detect(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        foreach (var saved in Games)
        {
            var index = found.FindIndex(g => g.Name == saved.Name);
            if (index < 0) found.Add(saved);
            else
            {
                if (saved.Exe.Length > 0) found[index].Exe = saved.Exe;
                if (saved.SettingsFile.Length > 0 && (saved.SettingsChosen || found[index].SettingsFile.Length == 0))
                {
                    found[index].SettingsFile = saved.SettingsFile;
                    found[index].SettingsChosen = saved.SettingsChosen;
                }
            }
        }
        return found;
    }

    public void Remember(Game game)
    {
        Games.RemoveAll(g => g.Name == game.Name);
        Games.Add(game);
        Save();
    }

    public Tuning TuningOf(Game game) => Tunings.GetValueOrDefault(game.Name) ?? new Tuning();
}
