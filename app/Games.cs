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
    /// The player picked the settings file by hand.
    public bool SettingsChosen { get; set; }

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
    /// Graphics settings of the two ports that no profile sets. Screen, HDR, sound and controls are not here.
    private static readonly string[] OtherGraphicsKeys = (
        "upscaler_sharpening upscaler_sharpener ray_reconstruction raw_reflections neural_rendering frame_generation " +
        "frame_generator reflex anti_lag frame_warp texture_sharpness anisotropic_filtering shadow_smoothing " +
        "full_reflections scaling_mode taa sync_interval desired_fps graphics_quality_preset directional_shadow_quality " +
        "global_illumination_quality lighting_quality local_shadow_quality mirror_quality particle_quality " +
        "reflection_quality subsurface_scatter_quality tessellation texture_quality volumetrics_quality water_quality " +
        "async_compute_enabled alpha_transmission bvh_quality damage_models_enabled decal_quality " +
        "decoration_resolution_shift decoration_texture_shift deepsurface_quality " +
        "directional_screen_space_shadow_quality fur_display_quality grass_lod hair_gpu_memory_budget " +
        "hair_simulation_quality lod_scale object_detail_distance small_cull_threshold texture_streaming_quality " +
        "max_tex_upgrades_per_frame texture_upgrades_a_frame manual_mip_bias texture_level_bias pom_quality " +
        "ped_max_texture_quality people_texture_limit ped_prop_max_texture_quality people_props_texture_limit " +
        "vehicle_max_texture_quality vehicle_texture_limit weapon_max_texture_quality weapon_texture_limit " +
        "rt_directional_shadows rt_local_shadows rt_lod_light_shadows rt_dynamic_shadows shadow_alpha_shadow_quality " +
        "shadow_alpha_tinted_shadows shadow_grass_shadows shadow_long_shadows shadow_particle_shadows " +
        "shadow_soft_shadows ssro_sample_count transfer_queues_enabled tree_quality tree_tessellation_enabled " +
        "imposter_quality vehicle_lod_bias vehicle_hd_count volumetrics_lighting_quality " +
        "volumetrics_raymarch_resolution_unclamped water_lighting_quality water_reflection_res_x " +
        "water_reflection_res_y water_reflection_ssr water_simulation_quality water_surface_wave_sim_quality " +
        "water_tessellation_quality world_height_shadow_quality map_msaa vrs_enabled timecycle_quality").Split(' ');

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
            // Evenly spaced frames matter most at console frame rates. Only Vodka has the switch.
            if (game.Kind == GameKind.Vodka)
                edits.Add(new IniEdit(file, null, "frame_pacing", p.Fps <= 40 ? "on" : "default"));
            // Every other graphics choice goes back to the game's own, so that only the profile counts.
            if (File.Exists(file))
            {
                var ini = IniFile.Load(file);
                edits.AddRange(OtherGraphicsKeys
                    .Where(key => ini.Get(null, key) is { } value && !value.Equals("default", StringComparison.OrdinalIgnoreCase))
                    .Select(key => new IniEdit(file, null, key, "default")));
            }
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
