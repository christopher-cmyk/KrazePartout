using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ModeConsole;

public static class WindowsTweaks
{
    private static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid BestPerformanceOverlay = new("ded574b5-45a0-4f42-8737-46345c09c238");

    public static void Apply(Backup backup, string gameExe, bool boostPower)
    {
        // Game Mode on, background recording off.
        backup.Apply(new RegistryEdit(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1));
        backup.Apply(new RegistryEdit(@"System\GameConfigStore", "GameDVR_Enabled", 0));
        backup.Apply(new RegistryEdit(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0));
        if (gameExe.Length > 0)
            backup.Apply(new RegistryEdit(@"Software\Microsoft\DirectX\UserGpuPreferences", gameExe, "GpuPreference=2;"));
        if (boostPower) BoostPower(backup);
        else RestorePower(backup);
    }

    private static void BoostPower(Backup backup)
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0) return;
        var active = Marshal.PtrToStructure<Guid>(pointer);
        LocalFree(pointer);
        if (active == HighPerformance) return;

        var scheme = HighPerformance;
        if (PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0)
        {
            backup.Data.PowerScheme ??= active;
        }
        else if (PowerGetEffectiveOverlayScheme(out var overlay) == 0
                 && PowerSetActiveOverlayScheme(BestPerformanceOverlay) == 0)
        {
            // Many Windows 11 PCs only have the "Balanced" plan and its power mode slider.
            backup.Data.PowerOverlay ??= overlay;
        }
        backup.Save();
    }

    public static void RestorePower(Backup backup)
    {
        if (backup.Data.PowerScheme is { } scheme && PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0)
            backup.Data.PowerScheme = null;
        if (backup.Data.PowerOverlay is { } overlay && PowerSetActiveOverlayScheme(overlay) == 0)
            backup.Data.PowerOverlay = null;
        backup.Save();
    }

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(Guid scheme);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
}

/// Freezes the applications the player ticked while a game runs. The list of frozen processes is
/// written down first, so that the next start of this app wakes them after a crash or a power cut.
public sealed class Suspender
{
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "ModeConsole", "explorer", "dwm", "csrss", "winlogon", "wininit", "services", "lsass", "svchost", "smss",
        "fontdrvhost", "sihost", "ctfmon", "taskhostw", "RuntimeBroker", "ShellExperienceHost", "StartMenuExperienceHost",
        "SearchHost", "TextInputHost", "audiodg", "conhost", "dllhost", "ApplicationFrameHost", "Idle", "System",
        "darner", "vodka-continued", "vodka-continued-launcher",
    };

    private readonly string _path;

    public Suspender(string folder) => _path = Path.Combine(folder, "suspendus.txt");

    public static bool CanSuspend(string processName) => !Protected.Contains(processName);

    public static List<string> Candidates()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process)
            {
                try
                {
                    if (process.SessionId != session || !CanSuspend(process.ProcessName)) continue;
                    if (process.MainModule!.FileName.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) continue;
                    names.Add(process.ProcessName);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        return names.ToList();
    }

    public void Suspend(IEnumerable<string> names)
    {
        Resume();
        var session = Process.GetCurrentProcess().SessionId;
        var targets = names.Where(CanSuspend).SelectMany(Process.GetProcessesByName)
            .Where(p => p.SessionId == session).ToList();
        var lines = new List<string>();
        foreach (var process in targets)
            using (process)
            {
                try
                {
                    lines.Add($"{process.Id}|{process.StartTime.Ticks}");
                    AtomicFile.Write(_path, string.Join('\n', lines));
                    NtSuspendProcess(process.Handle);
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
    }

    public void Resume()
    {
        if (!File.Exists(_path)) return;
        foreach (var line in File.ReadAllLines(_path))
        {
            var parts = line.Split('|');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var id) || !long.TryParse(parts[1], out var started)) continue;
            try
            {
                using var process = Process.GetProcessById(id);
                // The number of an ended process can be given to another one.
                if (process.StartTime.Ticks == started) NtResumeProcess(process.Handle);
            }
            catch (Exception e) when (e is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        File.Delete(_path);
    }

    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);
}
