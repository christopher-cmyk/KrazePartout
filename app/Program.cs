namespace ModeConsole;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // American Launcher treats what it starts as the running game until it exits. Explorer starts
        // an independent copy, which leaves the launcher free to start the real game.
        if (Environment.GetEnvironmentVariable("AL_EXE") is { Length: > 0 } launched
            && string.Equals(Path.GetFullPath(launched), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            System.Diagnostics.Process.Start("explorer.exe", $"\"{Environment.ProcessPath}\"");
            return;
        }

        using var mutex = new Mutex(true, @"Local\ModeConsole", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ModeConsole.Show");
        if (!first)
        {
            show.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        try
        {
            using var form = new MainForm(startHidden: args.Contains("--tray"));
            // A second start of the exe brings the window of the running one forward.
            var wait = ThreadPool.RegisterWaitForSingleObject(
                show, (_, _) => form.BeginInvoke(form.ShowWindow), null, Timeout.Infinite, false);
            Application.Run();
            wait.Unregister(null);
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "Mode Console", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
