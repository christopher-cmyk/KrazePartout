using System.Diagnostics;
using System.Text;
using ModeConsole;
using Xunit;
using Monitor = ModeConsole.Monitor;

public sealed class Tests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("modeconsole-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Write(string name, string text, Encoding? encoding = null)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    private static Hardware Pc(string gpu, double vram, int threads = 16, int hz = 144) =>
        new("cpu", threads, 3600, 32, new Gpu(gpu, vram), 2560, 1440, hz, "SSD", false);

    [Fact]
    public void Default_restores_only_the_changed_keys_to_their_first_value()
    {
        var file = Write("settings.ini", "; note\r\nupscaler_mode = quality ; mine\r\nmenu_key = f10\r\n");
        var backup = new Backup(_folder);
        backup.Apply(new[] { new IniEdit(file, null, "upscaler_mode", "performance"), new IniEdit(file, null, "frame_rate", "60") });
        backup.Apply(new[] { new IniEdit(file, null, "upscaler_mode", "native") });
        Assert.Equal("; note\r\nupscaler_mode = native ; mine\r\nmenu_key = f10\r\nframe_rate = 60\r\n", File.ReadAllText(file));

        // A change the player makes afterwards must survive "Défaut".
        File.WriteAllText(file, File.ReadAllText(file).Replace("menu_key = f10", "menu_key = f11"));
        var errors = new Backup(_folder).Restore();

        Assert.Empty(errors);
        Assert.Equal("; note\r\nupscaler_mode = quality ; mine\r\nmenu_key = f11\r\n", File.ReadAllText(file));
    }

    [Fact]
    public void Default_deletes_a_settings_file_the_app_created()
    {
        var file = Path.Combine(_folder, "7952987A", "settings.ini");
        var backup = new Backup(_folder);
        backup.Apply(new[] { new IniEdit(file, null, "frame_rate", "30") });
        Assert.True(File.Exists(file));

        backup.Restore();

        Assert.False(File.Exists(file));
    }

    [Fact]
    public void Default_restores_registry_values_and_removes_new_ones()
    {
        var path = $@"Software\ModeConsole.Tests\{Guid.NewGuid():N}";
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path);
        try
        {
            key.SetValue("old", 7);
            var backup = new Backup(_folder);
            backup.Apply(new RegistryEdit(path, "old", 1));
            backup.Apply(new RegistryEdit(path, "new", "x"));

            new Backup(_folder).Restore();

            Assert.Equal(7, key.GetValue("old"));
            Assert.Null(key.GetValue("new"));
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\ModeConsole.Tests"); }
    }

    [Fact]
    public void Launcher_console_is_changed_and_restored_without_losing_other_fields()
    {
        var file = Write("launcher-config.json", """{"launch":{"console":"series-s","resolution":"x"},"other":1}""");
        var backup = new Backup(_folder);
        backup.Apply(new JsonEdit(file, "launch", "console", "series-x"));
        Assert.Contains("series-x", File.ReadAllText(file));

        backup.Restore();

        var text = File.ReadAllText(file);
        Assert.Contains("series-s", text);
        Assert.Contains("\"resolution\": \"x\"", text);
        Assert.Contains("\"other\": 1", text);
    }

    [Fact]
    public void Unreal_settings_keep_their_encoding_and_get_no_new_keys()
    {
        var file = Write("GameUserSettings.ini",
            "[ScalabilityGroups]\r\nsg.ShadowQuality=1\r\n[/Script/Engine.GameUserSettings]\r\nFrameRateLimit=0.000000\r\n",
            Encoding.Unicode);
        var game = new Game { Kind = GameKind.Unreal, SettingsFile = file };
        var profile = Profile.For(Pc("NVIDIA GeForce RTX 4090", 24), GameKind.Unreal)[1];

        new Backup(_folder).Apply(Planner.IniEdits(game, profile));

        Assert.Equal(new byte[] { 0xFF, 0xFE }, File.ReadAllBytes(file)[..2]);
        Assert.Equal(
            "[ScalabilityGroups]\r\nsg.ShadowQuality=3\r\n[/Script/Engine.GameUserSettings]\r\nFrameRateLimit=60.000000\r\n",
            File.ReadAllText(file));
    }

    [Fact]
    public void A_faster_card_renders_more_and_every_value_is_one_the_ports_accept()
    {
        int[] draw = { 20, 30, 40, 50, 60, 70, 80, 90, 100, 125, 150 };
        int[] density = { 10, 25, 40, 50, 65, 75, 85, 100, 125, 150 };
        var cards = new[]
        {
            Pc("Intel(R) UHD Graphics 630", 1, 4, 60), Pc("NVIDIA GeForce RTX 3060", 12, 12),
            Pc("NVIDIA GeForce RTX 4090", 24),
        };
        foreach (var kind in new[] { GameKind.Vodka, GameKind.Unreal })
        {
            var all = cards.Select(pc => Profile.For(pc, kind)).ToList();
            for (var i = 0; i < 5; i++)
                Assert.True(all[0][i].RenderScale <= all[1][i].RenderScale && all[1][i].RenderScale <= all[2][i].RenderScale);
            Assert.All(all.SelectMany(p => p), p =>
            {
                Assert.Contains(p.Fps, new[] { 30, 40, 60, 120 });
                Assert.Contains(p.DrawPercent, draw);
                Assert.Contains(p.DensityPercent, density);
            });
        }
    }

    [Fact]
    public void The_console_profile_follows_what_GTA_VI_does_on_consoles()
    {
        var strong = Profile.For(Pc("NVIDIA GeForce RTX 4080", 16) with { Height = 2160 }, GameKind.Darner)[3];
        var weak = Profile.For(Pc("NVIDIA GeForce RTX 2060", 6) with { Height = 1080 }, GameKind.Darner)[3];

        // 1440p of a 2160p screen, and 720p of a 1080p screen: both are "quality".
        Assert.Equal((30, "quality", "series-x"), (strong.Fps, strong.UpscalerMode, strong.Console));
        Assert.Equal((30, "quality", "series-s"), (weak.Fps, weak.UpscalerMode, weak.Console));
    }

    [Fact]
    public void Measured_frames_decide_whether_quality_goes_down()
    {
        var header = "Application,SwapChainAddress,MsBetweenPresents";
        IEnumerable<string> Frames(double ms, int count) => Enumerable.Repeat($"darner.exe,0x1,{ms.ToString(System.Globalization.CultureInfo.InvariantCulture)}", count);

        var held = FrameStats.Read(new[] { header }.Concat(Frames(33.3, 3000)).Append("darner.exe,0x2,5").Append("darner.exe,0x1,9000"), 30)!;
        var missed = FrameStats.Read(new[] { header }.Concat(Frames(45, 2000)), 30)!;
        Assert.InRange(held.Average, 29.9, 30.1);
        Assert.True(held.Holds(30));
        Assert.False(missed.Holds(30));
        Assert.Null(FrameStats.Read(new[] { header }.Concat(Frames(33, 100)), 30));

        var busy = Enumerable.Repeat(new Sample(97, 50, 40, 4, 60), Diagnosis.MinimumSamples);
        var pc = Pc("NVIDIA GeForce RTX 2070", 8);
        // A card at its limit is fine while the target holds.
        Assert.True(Diagnosis.Analyze(busy, pc, held, 30)!.Change.IsEmpty);
        Assert.Equal(-1, Diagnosis.Analyze(busy, pc, missed, 30)!.Change.Resolution);
    }

    [Fact]
    public void A_sharpness_that_failed_is_not_tried_again() =>
        Assert.Equal(-1, new Tuning().Plus(new Tuning { Resolution = -1 }).Plus(new Tuning { Resolution = 1 }).Resolution);

    [Fact]
    public void Other_graphics_settings_go_back_to_default_and_controls_stay()
    {
        var file = Write(@"port\settings.ini", "bvh_quality = ultra ; mine\r\nframe_generation = 4x\r\nlanguage = fr\r\nwater_quality = default\r\n");
        var game = new Game { Kind = GameKind.Darner, SettingsFile = file };

        new Backup(_folder).Apply(Planner.IniEdits(game, Profile.For(Pc("NVIDIA GeForce RTX 2070", 8), GameKind.Darner)[3]));

        var text = File.ReadAllText(file);
        Assert.Contains("bvh_quality = default ; mine", text);
        Assert.Contains("frame_generation = default", text);
        Assert.Contains("language = fr", text);
        new Backup(_folder).Restore();
        Assert.Equal("bvh_quality = ultra ; mine\r\nframe_generation = 4x\r\nlanguage = fr\r\nwater_quality = default\r\n", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(99, 50, 4, -1, 0, 0)]   // graphics card at its limit
    [InlineData(55, 98, 4, 0, -1, 0)]   // one processor core at its limit
    [InlineData(50, 40, 4, 1, 0, 0)]    // room to spare
    [InlineData(85, 60, 4, 0, 0, 0)]    // well set
    [InlineData(99, 50, 7.8, 0, 0, -1)] // video memory full comes first
    public void Measurements_find_what_limits_the_game(
        double gpu, double core, double vram, int resolution, int cpu, int texture)
    {
        var samples = Enumerable.Repeat(new Sample(gpu, core, 40, vram, 60), Diagnosis.MinimumSamples);

        var change = Diagnosis.Analyze(samples, Pc("NVIDIA GeForce RTX 3070", 8))!.Change;

        Assert.Equal((resolution, cpu, texture), (change.Resolution, change.Cpu, change.Texture));
    }

    [Fact]
    public void Too_short_a_session_teaches_nothing() =>
        Assert.Null(Diagnosis.Analyze(new[] { new Sample(99, 50, 50, 1, 50) }, Pc("NVIDIA GeForce RTX 3070", 8)));

    [Fact]
    public void Windows_counters_are_read()
    {
        using var monitor = new Monitor();
        var until = Stopwatch.StartNew();
        while (until.ElapsedMilliseconds < 1200) { }

        var sample = monitor.Read(new[] { Environment.ProcessId });

        Assert.InRange(sample.BusiestCore, 20, 200);
        Assert.InRange(sample.RamPercent, 1, 100);
    }

    [Fact]
    public void The_launcher_command_line_is_passed_on_and_the_game_s_messages_are_kept()
    {
        var request = LaunchRequest.Parse(new[] { "run", @"N:\GTA VI\game_scarlett_master.exe", "--execute", "--console", "series-x" })!;
        Assert.Equal("series-x", request.Console);
        Assert.Null(LaunchRequest.Parse(new[] { "--tray" }));

        var game = Write(@"game folder\game_scarlett_master.exe", "");
        var darner = Write(@"game folder\darner.exe", "");
        var port = new Game { Kind = GameKind.Darner };
        Assert.Equal(darner, Runner.Find(port, game, new LauncherPaths("", "", _folder)));

        // A stand-in port that says what it was given, complains and fails.
        var stub = Write(@"game folder\stub.cmd", "@echo %*\r\n@echo broken 1>&2\r\n@exit 3\r\n");
        var log = Path.Combine(_folder, "jeu.log");
        using var process = Process.Start(Runner.StartInfo(port, stub, game, "series-s", log))!;
        Assert.True(process.WaitForExit(30_000));

        Assert.Equal(3, process.ExitCode);
        var written = File.ReadAllText(log);
        Assert.Contains($"run \"{game}\" --execute --console series-s", written);
        Assert.Contains("broken", written);
    }

    [Fact]
    public void The_console_program_is_never_started_by_itself()
    {
        var game = Write(@"g\game_scarlett_master.exe", "");
        var darner = Write(@"g\darner.exe", "");
        var launcher = new LauncherPaths("", "", _folder);
        // What an earlier version saved when the player picked the game with "Programme…" or "Ajouter…".
        var settings = new Settings
        {
            Games =
            {
                new Game { Name = "GTA VI (Darner)", Kind = GameKind.Darner, Exe = game },
                new Game { Name = "game_scarlett_master", Kind = GameKind.Other, Exe = game },
            },
        };

        Assert.Equal(darner, Runner.Find(settings.Games[0], game, launcher));
        Assert.Null(Runner.Find(settings.Games[1], game, launcher));

        settings.Repair();

        Assert.Equal(game, settings.GameExe);
        Assert.Equal("", Assert.Single(settings.Games).Exe);
    }

    [Fact]
    public void Vodka_from_American_Launcher_keeps_its_saves_beside_it()
    {
        var folder = Path.Combine(_folder, "vodka");
        var exe = Write(@"vodka\vodka-continued.exe", "");
        Write(@"AmericasLauncher\config.json",
            System.Text.Json.JsonSerializer.Serialize(new { GameExe = "g.exe", VodkaContinuedDir = folder }));
        var launcher = LauncherPaths.Read(_folder);
        var port = new Game { Kind = GameKind.Vodka, SettingsFile = @"C:\elsewhere\data\7952987A\settings.ini" };

        Runner.UseRunnerData(port, Runner.Find(port, null, launcher), launcher);

        Assert.Equal(Path.Combine(folder, "data", "7952987A", "settings.ini"), port.SettingsFile);
        Assert.Equal(Path.Combine(folder, "data"), Runner.StartInfo(port, exe, "g.exe", "series-s", "jeu.log").Environment["LARP_DATA_DIR"]);
    }

    [Fact]
    public void Ports_are_found_and_use_their_own_draw_distance_key()
    {
        var local = Path.Combine(_folder, "local");
        var roaming = Path.Combine(_folder, "roaming");
        var vodkaData = Path.Combine(_folder, "elsewhere");
        Directory.CreateDirectory(vodkaData);
        Directory.CreateDirectory(Path.Combine(local, "darner", "data"));
        Write(@"roaming\app.skuza.vodka\launcher-config.json",
            System.Text.Json.JsonSerializer.Serialize(new { paths = new { dataDir = vodkaData } }));

        var games = Games.Detect(local, roaming);
        var profile = Profile.For(Pc("NVIDIA GeForce RTX 3070", 8), GameKind.Vodka)[2];

        Assert.StartsWith(vodkaData, games[0].SettingsFile);
        Assert.Contains(Planner.IniEdits(games[0], profile), e => e.Key == "draw_scale");
        Assert.Contains(Planner.IniEdits(games[1], profile), e => e.Key == "draw_distance");
    }
}
