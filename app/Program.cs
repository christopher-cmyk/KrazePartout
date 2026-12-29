using System.Text.Json;

namespace ModeConsole;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var request = LaunchRequest.Parse(args);
        var handOver = Path.Combine(Settings.Folder, "lancement.json");
        using var mutex = new Mutex(true, @"Local\ModeConsole", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ModeConsole.Show");
        if (!first)
        {
            if (request is not null) AtomicFile.Write(handOver, JsonSerializer.Serialize(request));
            show.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        try
        {
            using var form = new MainForm(startHidden: args.Contains("--tray"), request);
            // A second start of the exe brings the window of the running one forward.
            var wait = ThreadPool.RegisterWaitForSingleObject(
                show, (_, _) => form.BeginInvoke(() => form.SecondStart(handOver)), null, Timeout.Infinite, false);
            Application.Run();
            wait.Unregister(null);
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "Mode Console", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
