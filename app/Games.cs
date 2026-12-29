using System.Text.Json.Nodes;

namespace ModeConsole;

public enum GameKind { Vodka, Darner, Unreal, Other }

public sealed class Game
{
    public string Name { get; set; } = "";
    public GameKind Kind { get; set; }
    /// The settings file the profiles write; empty when the app knows none.
    public string SettingsFile { get; set; } = "";
    /// Full path of the program, when the player chose it.
    public string Exe { get; set; } = "";

    public override string ToString() => Name;

    public IEnumerable<string> ProcessNames
    {
        get
        {
            var chosen = Exe.Length > 0 ? Path.GetFileNameWithoutExtension(Exe) : null;
            if (chosen is not null) yield return chosen;
            var own = Kind switch { GameKind.Vodka => "vodka-continued", GameKind.Darner => "darner", _ => null };
            if (own is not null && !own.Equals(chosen, StringComparison.OrdinalIgnoreCase)) yield return own;
        }
    }
}

public static class Games
{
    private const string TitleFolder = "7952987A";

    public static List<Game> Detect(string localAppData, string roamingAppData)
    {
        var games = new List<Game>
        {
            new() { Name = "GTA VI (Vodka Continued)", Kind = GameKind.Vodka, SettingsFile = VodkaSettings(roamingAppData) },
            new()
            {
                Name = "GTA VI (Darner)", Kind = GameKind.Darner,
                SettingsFile = Existing(Path.Combine(localAppData, "darner", "data"), Path.Combine(TitleFolder, "settings.ini")),
            },
        };

        foreach (var folder in SafeDirectories(localAppData))
            foreach (var platform in new[] { "Windows", "WindowsNoEditor", "WinGDK" })
            {
                var file = Path.Combine(folder, "Saved", "Config", platform, "GameUserSettings.ini");
                if (File.Exists(file))
                {
                    games.Add(new Game { Name = Path.GetFileName(folder), Kind = GameKind.Unreal, SettingsFile = file });
                    break;
                }
            }
        return games;
    }

    public static string VodkaConfig(string roamingAppData) =>
        Path.Combine(roamingAppData, "app.skuza.vodka", "launcher-config.json");

    private static string VodkaSettings(string roamingAppData)
    {
        var config = VodkaConfig(roamingAppData);
        var data = Path.Combine(Path.GetDirectoryName(config)!, "data");
        try
        {
            if (File.Exists(config)
                && JsonNode.Parse(File.ReadAllText(config))?["paths"]?["dataDir"]?.GetValue<string>() is { Length: > 0 } chosen)
                data = chosen;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or InvalidOperationException) { }
        return Existing(data, Path.Combine(TitleFolder, "settings.ini"));
    }

    /// The path of `file` under `folder`, or nothing when the game never made that folder.
    private static string Existing(string folder, string file) =>
        Directory.Exists(folder) ? Path.Combine(folder, file) : "";

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try { return Directory.GetDirectories(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }
}

public static class Planner
{
    public static List<IniEdit> IniEdits(Game game, Profile p)
    {
        var edits = new List<IniEdit>();
        var file = game.SettingsFile;
        if (file.Length == 0) return edits;

        if (game.Kind is GameKind.Vodka or GameKind.Darner)
        {
            // Both ports read the same keys; only the draw distance is spelled differently.
            var drawKey = game.Kind == GameKind.Vodka ? "draw_scale" : "draw_distance";
            foreach (var (key, value) in new[]
                     {
                         ("upscaler", p.Upscaler), ("upscaler_mode", p.UpscalerMode), ("frame_rate", $"{p.Fps}"),
                         ("texture_detail", p.TextureDetail), (drawKey, $"{p.DrawPercent}%"),
                         ("crowd_density", $"{p.DensityPercent}%"), ("traffic_density", $"{p.DensityPercent}%"),
                     })
                edits.Add(new IniEdit(file, null, key, value));
        }
        else if (game.Kind == GameKind.Unreal && File.Exists(file))
        {
            var ini = IniFile.Load(file);
            void Set(string key, string value)
            {
                foreach (var section in ini.SectionsWith(key)) edits.Add(new IniEdit(file, section, key, value));
            }

            Set("sg.ResolutionQuality", $"{Math.Clamp((int)Math.Round(p.RenderScale * 100), 50, 100)}");
            Set("FrameRateLimit", $"{p.Fps}.000000");
            foreach (var group in new[]
                     {
                         "ViewDistance", "AntiAliasing", "Shadow", "GlobalIllumination", "Reflection",
                         "PostProcess", "Effects", "Foliage", "Shading",
                     })
                Set($"sg.{group}Quality", $"{p.UnrealQuality}");
            Set("sg.TextureQuality", $"{(p.TextureDetail == "full" ? 3 : p.TextureDetail == "1 level down" ? 2 : 1)}");
        }
        return edits;
    }

    public static string Preview(Game game, Profile p, Hardware pc)
    {
        var edits = IniEdits(game, p);
        if (edits.Count == 0)
        {
            var why = game.Kind switch
            {
                GameKind.Vodka or GameKind.Darner => "Jeu pas encore trouvé sur ce PC : lancez-le une fois, ou cliquez « Réglages… ».",
                _ => "Cette appli ne sait pas écrire les réglages de ce jeu.",
            };
            return $"{why}\r\n\r\nÀ régler vous-même dans le jeu :\r\n{p.Advice(pc)}";
        }

        var ini = IniFile.Load(game.SettingsFile);
        var lines = edits.Select(e => $"{e.Key} : {ini.Get(e.Section, e.Key) ?? "défaut"}  →  {e.Value}").Distinct().ToList();
        if (game.Kind == GameKind.Vodka) lines.Add($"console (lanceur) : {p.Console}");
        return $"Fichier : {game.SettingsFile}\r\n\r\n{string.Join("\r\n", lines)}";
    }
}
