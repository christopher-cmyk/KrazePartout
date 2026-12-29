namespace ModeConsole;

/// What the measurements taught about one game on this PC, in steps from -3 to 3.
/// Negative values take load off.
public sealed class Tuning
{
    public int Resolution { get; set; }
    public int Cpu { get; set; }
    public int Texture { get; set; }
    /// The sharpness that already failed to hold the frame rate is not tried again.
    public int ResolutionCeiling { get; set; } = 3;

    public bool IsEmpty => Resolution == 0 && Cpu == 0 && Texture == 0;

    public Tuning Plus(Tuning other)
    {
        var resolution = Math.Clamp(Resolution + other.Resolution, -3, 3);
        var ceiling = other.Resolution < 0 ? Math.Min(ResolutionCeiling, resolution) : ResolutionCeiling;
        return new Tuning
        {
            Resolution = Math.Min(resolution, ceiling),
            Cpu = Math.Clamp(Cpu + other.Cpu, -3, 3),
            Texture = Math.Clamp(Texture + other.Texture, -3, 3),
            ResolutionCeiling = ceiling,
        };
    }
}

/// A profile computed for one PC and one kind of game. Each frame has a budget: the graphics
/// power sets how many pixels fit in it, the processor how busy the world may be, and the video
/// memory how fine the textures are.
public sealed record Profile(
    string Name, string Hint, string Upscaler, string UpscalerMode, double RenderScale, int Fps,
    int DrawPercent, int DensityPercent, string TextureDetail, string Console,
    int UnrealQuality, bool BoostPower)
{
    public static readonly string[] Names =
        { "1. Réflexe", "2. Fluide", "3. Équilibre", "4. Comme la console", "5. Calme" };

    private static readonly string[] Hints =
    {
        "Le plus d'images possible : pour les jeux où la réaction compte.",
        "60 images par seconde avant tout.",
        "60 images par seconde avec une image plus riche.",
        "Image soignée à cadence basse et régulière, comme sur console.",
        "30 images par seconde sans forcer : moins de chaleur et de bruit.",
    };

    private static readonly (string Name, double Scale)[] Modes =
    {
        ("native", 1.0), ("ultra quality", 0.77), ("quality", 2.0 / 3.0),
        ("balanced", 0.58), ("performance", 0.5), ("ultra performance", 1.0 / 3.0),
    };

    private static readonly int[] DrawSteps = { 20, 30, 40, 50, 60, 70, 80, 90, 100, 125, 150 };
    private static readonly int[] DensitySteps = { 10, 25, 40, 50, 65, 75, 85, 100, 125, 150 };

    public static IReadOnlyList<Profile> For(Hardware pc, GameKind kind, Tuning? tuning = null) =>
        Enumerable.Range(0, 5).Select(i => Build(pc, kind, i, tuning ?? new Tuning())).ToList();

    private static Profile Build(Hardware pc, GameKind kind, int i, Tuning tuning)
    {
        var port = kind is GameKind.Vodka or GameKind.Darner;
        if (port && i == 3) return LikeConsole(pc, tuning);

        var fps = i switch
        {
            0 => pc.Hz >= 115 ? 120 : 60,
            1 or 2 => 60,
            3 => pc.Hz >= 115 ? 40 : 30,
            _ => 30,
        };
        // How costly each pixel is allowed to be.
        var detail = new[] { 0.6, 0.8, 1.1, 1.4, 0.9 }[i];

        // Pixels a console-class card draws 60 times a second. A translated console game costs far
        // more: Vodka Continued measured 42 FPS from a 960p render on an RTX 4070 SUPER.
        var budget = port ? 700_000.0 : 2_000_000.0;
        var screen = (double)pc.Width * pc.Height;
        var power = pc.GpuPower;

        // A card that cannot hold the target even at a third of the resolution aims lower.
        while (fps > 30 && budget * power * 60 / fps / detail < screen / 9)
            fps = fps > 60 ? 60 : 30;

        var scale = Math.Sqrt(budget * power * (60.0 / fps) / detail / screen);
        if (i == 4) scale *= 0.85;
        scale = Math.Clamp(scale * Math.Pow(1.15, tuning.Resolution), 1.0 / 3.0, 1.0);
        var mode = Closest(scale);

        var world = pc.CpuPower * (fps > 60 ? 0.65 : fps == 60 ? 0.85 : 1.0) * Math.Pow(1.2, tuning.Cpu);
        var draw = Nearest(DrawSteps, world * Math.Min(detail, 1.25) * 100);
        var density = Nearest(DensitySteps, world * 100);

        var coarser = pc.Gpu.VramGb < 6 ? 2 : pc.Gpu.VramGb < 9 ? 1 : 0;
        if (i == 0 && pc.Gpu.VramGb < 11) coarser++;

        var richness = power * detail * 60 / fps * Math.Pow(1.25, tuning.Resolution);
        var unreal = richness < 0.35 ? 0 : richness < 0.8 ? 1 : richness < 1.5 ? 2 : 3;

        return new Profile(
            Names[i], Hints[i],
            pc.IsRtx ? "dlss" : "fsr",
            mode.Name,
            scale,
            fps,
            draw,
            density,
            Textures(coarser - tuning.Texture),
            power >= 1.6 && pc.Gpu.VramGb >= 9.5 && fps <= 60 && detail >= 1 ? "series-x" : "series-s",
            unreal,
            BoostPower: i != 4);
    }

    /// GTA VI on consoles (Digital Foundry, November 2026): 30 FPS everywhere, rendered at 1440p on
    /// PS5, PS5 Pro and Series X, and at 720p enlarged to 1080p on Series S.
    private static Profile LikeConsole(Hardware pc, Tuning tuning)
    {
        // The translation to PC costs performance, so matching a console takes a faster card.
        var height = pc.GpuPower >= 2.0 ? 1440 : pc.GpuPower >= 1.0 ? 1080 : 720;
        var scale = Math.Clamp((double)height / pc.Height * Math.Pow(1.15, tuning.Resolution), 1.0 / 3.0, 1.0);
        var world = pc.CpuPower * Math.Pow(1.2, tuning.Cpu);
        var coarser = pc.Gpu.VramGb < 6 ? 2 : pc.Gpu.VramGb < 9 ? 1 : 0;
        var seriesX = pc.GpuPower >= 1.0 && pc.Gpu.VramGb >= 9.5;

        return new Profile(
            Names[3],
            $"Comme sur {(seriesX ? "PS5 / Series X" : "Series S")} : 30 images par seconde régulières.",
            pc.IsRtx ? "dlss" : "fsr",
            Closest(scale).Name,
            scale,
            Fps: 30,
            Nearest(DrawSteps, world * 100),
            Nearest(DensitySteps, world * 100),
            Textures(coarser - tuning.Texture),
            seriesX ? "series-x" : "series-s",
            UnrealQuality: 3,
            BoostPower: true);
    }

    private static (string Name, double Scale) Closest(double scale) => Modes.OrderBy(m => Math.Abs(m.Scale - scale)).First();

    private static string Textures(int coarser) => new[] { "full", "1 level down", "2 levels down" }[Math.Clamp(coarser, 0, 2)];

    private static int Nearest(int[] steps, double value) => steps.MinBy(s => Math.Abs(s - value));

    public string Advice(Hardware pc) =>
        $"Résolution de l'écran : {pc.Width}x{pc.Height}\r\n" +
        $"Échelle de rendu : {Math.Round(RenderScale * 100)} % ({Upscaler.ToUpperInvariant()} « {UpscalerMode} » si le jeu le propose)\r\n" +
        $"Limite d'images : {Fps} FPS\r\n" +
        $"Qualité générale : {new[] { "Basse", "Moyenne", "Haute", "Très haute" }[UnrealQuality]}\r\n" +
        $"Distance d'affichage : {DrawPercent} %\r\n" +
        $"Textures : {(TextureDetail == "full" ? "au maximum" : "en dessous du maximum")}";
}
