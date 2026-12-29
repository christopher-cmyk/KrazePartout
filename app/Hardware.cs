using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ModeConsole;

public sealed record Gpu(string Name, double VramGb);

public sealed record Hardware(
    string Cpu, int Threads, int Mhz, double RamGb, Gpu Gpu, int Width, int Height, int Hz, string Disk, bool OnBattery)
{
    public bool IsRtx => Gpu.Name.Contains("RTX", StringComparison.OrdinalIgnoreCase);

    /// Minimum published by Vodka Continued: NVIDIA RTX or Radeon RX 6000+, 8 GB of video memory.
    public bool MeetsPortMinimum =>
        (IsRtx || Regex.IsMatch(Gpu.Name, @"\bRX\s*[679]\d{3}", RegexOptions.IgnoreCase)) && Gpu.VramGb >= 7.5;

    public double GpuPower => Power(Gpu);

    /// Share of a current console's processor, from 0.5 to 1.
    public double CpuPower
    {
        get
        {
            var power = Threads <= 4 ? 0.5 : Threads <= 8 ? 0.75 : Threads < 12 ? 0.85 : Threads == 12 ? 0.95 : 1.0;
            if (Mhz is > 0 and < 3000) power -= 0.1;
            return Math.Max(0.4, power);
        }
    }

    /// Rough graphics speed compared with a current console (1.0). These are estimates from the
    /// model name; the measurements taken while playing correct what they get wrong.
    public static double Power(Gpu gpu)
    {
        var name = gpu.Name.ToUpperInvariant();
        double power = 0;
        Match m;
        if ((m = Regex.Match(name, @"(RTX|GTX|RX)\s*(\d{3,4})\s*(TI|SUPER|XTX|XT)?")).Success)
        {
            var model = m.Groups[2].Value;
            power = (m.Groups[1].Value, model) switch
            {
                ("RTX", "2060") => 0.8, ("RTX", "2070") => 1.0, ("RTX", "2080") => 1.2,
                ("RTX", "3050") => 0.65, ("RTX", "3060") => 0.95, ("RTX", "3070") => 1.4, ("RTX", "3080") => 1.9, ("RTX", "3090") => 2.2,
                ("RTX", "4050") => 0.9, ("RTX", "4060") => 1.15, ("RTX", "4070") => 1.75, ("RTX", "4080") => 2.7, ("RTX", "4090") => 3.5,
                ("RTX", "5050") => 1.0, ("RTX", "5060") => 1.35, ("RTX", "5070") => 1.95, ("RTX", "5080") => 3.0, ("RTX", "5090") => 4.3,
                ("GTX", "1050") => 0.25, ("GTX", "1060") => 0.45, ("GTX", "1070") => 0.65, ("GTX", "1080") => 0.8,
                ("GTX", "1650") => 0.35, ("GTX", "1660") => 0.55,
                ("RX", "6500") => 0.45, ("RX", "6600") => 0.85, ("RX", "6650") => 0.9, ("RX", "6700") => 1.1, ("RX", "6750") => 1.2,
                ("RX", "6800") => 1.6, ("RX", "6900") => 1.95, ("RX", "6950") => 2.1,
                ("RX", "7600") => 0.95, ("RX", "7700") => 1.45, ("RX", "7800") => 1.7, ("RX", "7900") => 2.4,
                ("RX", "9060") => 1.35, ("RX", "9070") => 2.1,
                ("RX", { Length: 3 }) => 0.4,
                _ => 0,
            };
            if (power > 0 && m.Groups[3].Value is "TI" or "SUPER" or "XT" or "XTX") power *= 1.15;
        }
        else if (Regex.IsMatch(name, @"ARC.*\bB5\d\d")) power = 1.05;
        else if (Regex.IsMatch(name, @"ARC.*\bA7\d\d")) power = 0.95;
        else if (Regex.IsMatch(name, @"ARC.*\bA3\d\d")) power = 0.3;
        else if (name.Contains("IRIS") || name.Contains("ARC")) power = 0.18;
        else if (name.Contains("UHD") || name.Contains("HD GRAPHICS")) power = 0.07;
        else if (name.Contains("RADEON") && name.Contains("GRAPHICS")) power = 0.2;

        if (power == 0) power = Math.Clamp(gpu.VramGb * 0.1, 0.1, 1.5);
        else if (name.Contains("LAPTOP")) power *= 0.75;
        return Math.Round(power, 2);
    }

    public static Hardware Detect()
    {
        using var cpuKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        var cpu = (cpuKey?.GetValue("ProcessorNameString") as string)?.Trim() ?? "Processeur inconnu";
        var mhz = cpuKey?.GetValue("~MHz") as int? ?? 0;

        var memory = Memory();

        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        EnumDisplaySettings(null, -1, ref mode);

        return new Hardware(
            cpu,
            Environment.ProcessorCount,
            mhz,
            Math.Round(memory.TotalPhys / 1073741824.0, 1),
            DetectGpus().OrderByDescending(Power).ThenByDescending(g => g.VramGb).FirstOrDefault()
                ?? new Gpu("Carte graphique inconnue", 0),
            (int)mode.PelsWidth,
            (int)mode.PelsHeight,
            (int)mode.DisplayFrequency,
            DetectDisk(),
            SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline);
    }

    public static int RamPercent() => (int)Memory().MemoryLoad;

    private static MemoryStatus Memory()
    {
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        GlobalMemoryStatusEx(ref memory);
        return memory;
    }

    private static IEnumerable<Gpu> DetectGpus()
    {
        const string path = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        using var root = Registry.LocalMachine.OpenSubKey(path);
        if (root is null) yield break;
        foreach (var sub in root.GetSubKeyNames().Where(n => Regex.IsMatch(n, @"^\d{4}$")))
        {
            using var key = root.OpenSubKey(sub);
            if (key?.GetValue("DriverDesc") is not string name) continue;
            if (Regex.IsMatch(name, "Basic|Remote|Virtual|Parsec|Meta|DisplayLink", RegexOptions.IgnoreCase)) continue;
            var raw = key.GetValue("HardwareInformation.qwMemorySize") ?? key.GetValue("HardwareInformation.MemorySize");
            var bytes = raw switch
            {
                long l => l,
                int i => (uint)i,
                byte[] b when b.Length >= 8 => BitConverter.ToInt64(b),
                byte[] b when b.Length >= 4 => BitConverter.ToUInt32(b),
                _ => 0L,
            };
            yield return new Gpu(name, Math.Round(bytes / 1073741824.0, 1));
        }
    }

    private static string DetectDisk()
    {
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        using var handle = CreateFile($@"\\.\{drive}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid) return "type inconnu";
        // StorageDeviceSeekPenaltyProperty: only spinning disks have a seek penalty.
        var query = new StoragePropertyQuery { PropertyId = 7 };
        if (!DeviceIoControl(handle, 0x002D1400, ref query, Marshal.SizeOf<StoragePropertyQuery>(),
                out var result, Marshal.SizeOf<SeekPenalty>(), out _, IntPtr.Zero))
            return "type inconnu";
        return result.IncursSeekPenalty ? "disque dur (HDD)" : "SSD";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency;
        public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StoragePropertyQuery
    {
        public int PropertyId, QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SeekPenalty
    {
        public uint Version, Size;
        [MarshalAs(UnmanagedType.U1)] public bool IncursSeekPenalty;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? device, int modeNumber, ref DevMode mode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    private static extern bool DeviceIoControl(
        Microsoft.Win32.SafeHandles.SafeFileHandle handle, uint code, ref StoragePropertyQuery input, int inputSize,
        out SeekPenalty output, int outputSize, out int returned, IntPtr overlapped);
}
