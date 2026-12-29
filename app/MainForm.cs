using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace ModeConsole;

public sealed class MainForm : Form
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly Settings _settings = Settings.Load();
    private readonly Backup _backup = new(Settings.Folder);
    private readonly Suspender _suspender = new(Settings.Folder);
    private readonly Hardware _pc = Hardware.Detect();

    private readonly ComboBox _games = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340 };
    private readonly RadioButton[] _choices = new RadioButton[5];
    private readonly ToolTip _tips = new();
    private readonly TextBox _preview = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly CheckBox _changeGame = new() { Text = "Modifier les réglages du jeu", AutoSize = true };
    private readonly CheckBox _changeWindows = new() { Text = "Optimiser Windows (alimentation, mode Jeu, priorité)", AutoSize = true };
    private readonly CheckedListBox _apps = new() { CheckOnClick = true, Width = 340, Height = 100, IntegralHeight = false };
    private readonly CheckBox _autoStart = new() { Text = "Démarrer avec Windows", AutoSize = true };
    private readonly CheckBox _measureFps = new() { Text = "Mesurer les FPS (Windows demande une autorisation)", AutoSize = true };
    private FpsRecorder? _recorder;
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(900, 0) };

    private readonly NotifyIcon _tray = new() { Icon = SystemIcons.Shield, Text = "Mode Console", Visible = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };
    private readonly List<Sample> _samples = new();
    private Monitor? _monitor;
    private Game? _watched;
    private bool _running;
    private bool _quitting;

    private readonly LauncherPaths _launcher = LauncherPaths.Read(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    private LaunchRequest? _request;
    private Process? _child;
    private DateTime _started;

    public MainForm(bool startHidden, LaunchRequest? request)
    {
        _request = request;
        _suspender.Resume();

        Text = "Mode Console";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(960, 700);
        MinimumSize = new Size(900, 660);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = SystemIcons.Shield;

        BuildLayout();
        BuildTray();
        LoadGames(_backup.Data.ActiveGame);
        UpdateWatched();

        _changeGame.Checked = _settings.ChangeGame;
        _changeWindows.Checked = _settings.ChangeWindows;
        _measureFps.Checked = _settings.MeasureFps;
        _measureFps.CheckedChanged += (_, _) => { _settings.MeasureFps = _measureFps.Checked; _settings.Save(); };
        _changeGame.CheckedChanged += (_, _) => { _settings.ChangeGame = _changeGame.Checked; _settings.Save(); };
        _changeWindows.CheckedChanged += (_, _) => { _settings.ChangeWindows = _changeWindows.Checked; _settings.Save(); };

        using (var run = Registry.CurrentUser.OpenSubKey(RunKey))
            _autoStart.Checked = run?.GetValue("ModeConsole") is not null;
        _autoStart.CheckedChanged += (_, _) => SetAutoStart(_autoStart.Checked);

        _timer.Tick += (_, _) => Watch();
        _timer.Start();

        _ = Handle;
        ShowStatus(_backup.Data.ActiveProfile is { } name ? $"Profil actif : {name}" : "Aucun profil appliqué.");
        if (!startHidden) Show();
    }

    private Game SelectedGame => (Game)_games.SelectedItem!;

    private int SelectedIndex => Array.FindIndex(_choices, c => c.Checked);

    private Profile SelectedProfile => Profile.For(_pc, SelectedGame.Kind, _settings.TuningOf(SelectedGame))[SelectedIndex];

    private void BuildLayout()
    {
        var hardware = new Label
        {
            AutoSize = true,
            Text = $"Processeur : {_pc.Cpu} ({_pc.Threads} threads)\n" +
                   $"Carte graphique : {_pc.Gpu.Name} ({_pc.Gpu.VramGb} Go) — environ {_pc.GpuPower * 100:0} % d'une console actuelle\n" +
                   $"Mémoire : {_pc.RamGb} Go  •  Disque système : {_pc.Disk}\n" +
                   $"Écran : {_pc.Width}x{_pc.Height} à {_pc.Hz} Hz",
        };

        var warnings = new List<string>();
        if (!_pc.MeetsPortMinimum)
            warnings.Add("Ce PC est sous le minimum de Vodka/Darner (RTX ou RX 6000+, 8 Go) : GTA VI risque de ne pas se lancer.");
        if (_pc.OnBattery) warnings.Add("PC sur batterie : branchez-le pour jouer.");
        if (_pc.Disk.Contains("HDD")) warnings.Add("Disque dur détecté : installez les jeux sur un SSD si possible.");
        var warning = new Label { AutoSize = true, MaximumSize = new Size(920, 0), ForeColor = Color.Firebrick, Text = string.Join("\n", warnings) };

        var left = Column();
        left.Controls.Add(Title("Jeu"));
        left.Controls.Add(_games);
        left.Controls.Add(Row(
            Button("Ajouter…", AddGame),
            Button("Programme…", ChooseExe),
            Button("Réglages…", ChooseSettingsFile)));
        left.Controls.Add(Title("Profil"));
        for (var i = 0; i < _choices.Length; i++)
        {
            _choices[i] = new RadioButton { AutoSize = true, Text = Profile.Names[i] };
            _choices[i].CheckedChanged += (_, _) => UpdatePreview();
            left.Controls.Add(_choices[i]);
        }
        _choices[2].Checked = true;
        left.Controls.Add(Title("Options"));
        left.Controls.Add(_changeGame);
        left.Controls.Add(_changeWindows);
        left.Controls.Add(_measureFps);
        left.Controls.Add(new Label { AutoSize = true, Text = "Mettre en pause pendant le jeu (à vos risques) :" });
        left.Controls.Add(_apps);
        left.Controls.Add(_autoStart);

        var play = Button("▶ Appliquer et jouer", Play);
        var apply = Button("Appliquer", () => ApplyProfile());
        var reset = Button("Défaut (remettre à zéro)", Reset);
        var forget = Button("Oublier les mesures", Forget);
        play.Font = apply.Font = reset.Font = new Font(Font, FontStyle.Bold);
        AcceptButton = play;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(12) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var header = Column();
        header.Controls.Add(hardware);
        header.Controls.Add(warning);
        root.Controls.Add(header, 0, 0);
        root.SetColumnSpan(header, 2);
        left.Dock = DockStyle.Fill;
        left.AutoScroll = true;
        root.Controls.Add(left, 0, 1);
        root.Controls.Add(_preview, 1, 1);
        var footer = Column();
        footer.Controls.Add(Row(play, apply, reset, forget));
        footer.Controls.Add(_status);
        root.Controls.Add(footer, 0, 2);
        root.SetColumnSpan(footer, 2);
        Controls.Add(root);

        _games.SelectedIndexChanged += (_, _) => UpdatePreview();
    }

    private static FlowLayoutPanel Column() =>
        new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }

    private Label Title(string text) =>
        new() { AutoSize = true, Text = text, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(3, 8, 3, 3) };

    private static Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
        button.Click += (_, _) => Guard(action);
        return button;
    }

    private static void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { MessageBox.Show(e.Message, "Mode Console", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void BuildTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Ouvrir", null, (_, _) => ShowWindow());
        menu.Items.Add("Défaut (remettre à zéro)", null, (_, _) => Guard(Reset));
        menu.Items.Add("Quitter", null, (_, _) => Quit());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowWindow();

        foreach (var name in _settings.Suspend.Union(Suspender.Candidates(), StringComparer.OrdinalIgnoreCase).Order())
            _apps.Items.Add(name, _settings.Suspend.Contains(name, StringComparer.OrdinalIgnoreCase));
        _apps.ItemCheck += (_, e) =>
        {
            var name = (string)_apps.Items[e.Index];
            _settings.Suspend.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (e.NewValue == CheckState.Checked) _settings.Suspend.Add(name);
            _settings.Save();
        };
    }

    public void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        // Comes in front of the launcher, then behaves like any window again.
        TopMost = true;
        TopMost = false;
        Activate();
        UpdatePreview();
    }

    /// The exe was started again, possibly by a launcher that wants a game run.
    public void SecondStart(string handOver)
    {
        if (File.Exists(handOver))
        {
            _request = JsonSerializer.Deserialize<LaunchRequest>(File.ReadAllText(handOver));
            File.Delete(handOver);
            LoadGames(_backup.Data.ActiveGame);
        }
        ShowWindow();
    }

    private void Quit()
    {
        _quitting = true;
        _timer.Stop();
        _suspender.Resume();
        _monitor?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        Close();
        Application.ExitThread();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Opened by a launcher and no game running: closing ends the launcher's session.
        if (!_quitting && e.CloseReason == CloseReason.UserClosing && _request is not null && !_running && _child is null)
        {
            _quitting = true;
            _timer.Stop();
            _suspender.Resume();
            _tray.Visible = false;
            _tray.Dispose();
            Application.ExitThread();
        }
        else if (!_quitting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloonTip(3000, "Mode Console", "L'appli reste active près de l'horloge.", ToolTipIcon.Info);
        }
        else
        {
            _suspender.Resume();
            if (!_quitting) Application.ExitThread();
        }
        base.OnFormClosing(e);
    }

    private void LoadGames(string? select)
    {
        var games = AllGames();
        _games.Items.Clear();
        foreach (var game in games) _games.Items.Add(game);
        var index = games.FindIndex(g => g.Name == select);
        // Started for a game by a launcher: prefer one that can run it here.
        if (_request is not null && (index < 0 || FindRunner(games[index]) is null))
            index = games.FindIndex(g => Runner.IsPort(g) && FindRunner(g) is not null);
        if (index < 0) index = games.FindIndex(g => FindRunner(g) is not null);
        _games.SelectedIndex = Math.Max(index, 0);
    }

    private List<Game> AllGames()
    {
        var games = _settings.AllGames();
        foreach (var game in games) Runner.UseRunnerData(game, FindRunner(game), _launcher);
        return games;
    }

    private string? GameExe(Game game)
    {
        if (!Runner.IsPort(game)) return null;
        var candidates = new[]
        {
            _request?.GameExe, _settings.GameExe, _launcher.GameExe,
            Path.GetDirectoryName(game.Exe) is { Length: > 0 } beside ? Path.Combine(beside, Runner.GameProgram) : null,
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private string? FindRunner(Game game) => Runner.Find(game, GameExe(game), _launcher);

    private void Play()
    {
        var game = SelectedGame;
        var runner = FindRunner(game);
        var gameExe = GameExe(game);
        if (runner is null || (Runner.IsPort(game) && gameExe is null))
        {
            var what = runner is null
                ? game.Kind == GameKind.Darner ? "darner.exe" : game.Kind == GameKind.Vodka ? "vodka-continued.exe" : "le programme du jeu"
                : Runner.GameProgram;
            ShowStatus($"Introuvable : cliquez « Programme… » et choisissez {what}.");
            return;
        }
        if (!ApplyProfile()) return;

        var console = _changeGame.Checked ? SelectedProfile.Console : _request?.Console ?? SelectedProfile.Console;
        _child?.Dispose();
        // Asked before the game opens, so that the Windows prompt does not end up behind it.
        StartRecorder(game);
        Directory.CreateDirectory(Settings.Folder);
        _started = DateTime.UtcNow;
        _child = Process.Start(Runner.StartInfo(game, runner, gameExe, console, GameLog));
        ShowStatus($"Jeu lancé : {_backup.Data.ActiveProfile}");
        Hide();
    }

    private void UpdatePreview()
    {
        if (_games.SelectedItem is null || _choices.Any(c => c is null) || SelectedIndex < 0) return;
        try
        {
            var tuning = _settings.TuningOf(SelectedGame);
            var profiles = Profile.For(_pc, SelectedGame.Kind, tuning);
            for (var i = 0; i < _choices.Length; i++)
            {
                _choices[i].Text = $"{profiles[i].Name}  —  {profiles[i].Fps} FPS";
                _tips.SetToolTip(_choices[i], profiles[i].Hint);
            }
            var profile = profiles[SelectedIndex];
            var learned = tuning.IsEmpty
                ? "Profil calculé d'après le matériel. Jouez au moins 2 minutes pour que l'appli mesure et corrige."
                : $"Corrigé d'après vos parties (image {tuning.Resolution:+0;-0;0}, processeur {tuning.Cpu:+0;-0;0}, textures {tuning.Texture:+0;-0;0}).";
            _preview.Text = $"{profile.Name}\r\n{profile.Hint}\r\n{learned}\r\n\r\n" +
                            Planner.Preview(SelectedGame, profile, _pc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _preview.Text = e.Message;
        }
    }

    private void AddGame()
    {
        using var dialog = new OpenFileDialog { Title = "Programme du jeu", Filter = "Programmes (*.exe)|*.exe" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (Runner.IsGameProgram(dialog.FileName))
        {
            RememberGameProgram(dialog.FileName);
            return;
        }
        var game = new Game
        {
            Name = Path.GetFileNameWithoutExtension(dialog.FileName),
            Kind = GameKind.Other,
            Exe = dialog.FileName,
        };
        _settings.Remember(game);
        LoadGames(game.Name);
    }

    private void ChooseExe()
    {
        using var dialog = new OpenFileDialog { Title = $"Programme de {SelectedGame.Name}", Filter = "Programmes (*.exe)|*.exe" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var game = SelectedGame;
        if (Runner.IsGameProgram(dialog.FileName))
        {
            RememberGameProgram(dialog.FileName);
            return;
        }
        game.Exe = dialog.FileName;
        _settings.Remember(game);
        LoadGames(game.Name);
        UpdateWatched();
    }

    private void RememberGameProgram(string path)
    {
        _settings.GameExe = path;
        _settings.Save();
        LoadGames((_games.SelectedItem as Game)?.Name);
        UpdateWatched();
        ShowStatus("C'est le jeu lui-même : il passe par Darner ou Vodka. Choisissez GTA VI dans la liste, puis « Appliquer et jouer ».");
    }

    private void ChooseSettingsFile()
    {
        var game = SelectedGame;
        using var dialog = new OpenFileDialog
        {
            Title = "settings.ini (Vodka, Darner) ou GameUserSettings.ini (jeux Unreal Engine)",
            Filter = "Réglages|settings.ini;GameUserSettings.ini",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        game.SettingsFile = dialog.FileName;
        game.SettingsChosen = true;
        if (game.Kind == GameKind.Other
            && Path.GetFileName(dialog.FileName).Equals("GameUserSettings.ini", StringComparison.OrdinalIgnoreCase))
            game.Kind = GameKind.Unreal;
        _settings.Remember(game);
        LoadGames(game.Name);
    }

    private bool ApplyProfile()
    {
        var (game, profile) = (SelectedGame, SelectedProfile);
        var mustBeClosed = game.ProcessNames.ToList();
        // The launcher writes its own settings back over ours.
        if (game.Kind == GameKind.Vodka) mustBeClosed.Add("vodka-continued-launcher");
        if (mustBeClosed.Any(IsRunning))
        {
            ShowStatus("Fermez d'abord le jeu et son lanceur, puis cliquez à nouveau sur Appliquer.");
            return false;
        }

        var done = new List<string>();
        if (_changeGame.Checked)
        {
            var edits = Planner.IniEdits(game, profile);
            _backup.Apply(edits);
            if (edits.Count > 0) done.Add("réglages du jeu");
            if (game.Kind == GameKind.Vodka)
                _backup.Apply(new JsonEdit(
                    Games.VodkaConfig(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)),
                    "launch", "console", profile.Console));
        }
        if (_changeWindows.Checked)
        {
            WindowsTweaks.Apply(_backup, FindRunner(game) ?? game.Exe, profile.BoostPower);
            done.Add("Windows");
        }
        _backup.Data.ActiveGame = game.Name;
        _backup.Data.ActiveProfile = $"{profile.Name} — {game.Name}";
        _backup.Data.ActiveFps = profile.Fps;
        _backup.Data.Learned = false;
        _backup.Save();
        UpdateWatched();

        var advice = done.Contains("réglages du jeu") ? "" : " Réglez le jeu à la main d'après le panneau de droite.";
        ShowStatus($"Profil actif : {_backup.Data.ActiveProfile}" +
                   (done.Count > 0 ? $" (modifié : {string.Join(" + ", done)})." : ".") + advice);
        UpdatePreview();
        return true;
    }

    private void Reset()
    {
        _suspender.Resume();
        WindowsTweaks.RestorePower(_backup);
        var errors = _backup.Restore();
        UpdateWatched();
        ShowStatus(errors.Count == 0
            ? "Réglages d'origine remis."
            : "Certains réglages n'ont pas pu être remis : " + string.Join(" ; ", errors));
        UpdatePreview();
    }

    private void Forget()
    {
        _settings.Tunings.Remove(SelectedGame.Name);
        _settings.Save();
        UpdatePreview();
    }

    private void UpdateWatched()
    {
        _watched = AllGames().Find(g => g.Name == _backup.Data.ActiveGame);
        _samples.Clear();
        _running = false;
        _monitor?.Dispose();
        _monitor = null;
        _recorder = null;
        _suspender.Resume();
    }

    /// While a profile is active: raise the game's priority, pause the ticked applications,
    /// measure the loads, and learn from them when the game closes.
    private void Watch()
    {
        if (_watched is null) return;
        var processes = _watched.ProcessNames.SelectMany(Process.GetProcessesByName).ToList();
        var ids = processes.Select(p => p.Id).ToList();

        if (_settings.ChangeWindows)
            foreach (var process in processes)
            {
                try
                {
                    if (process.PriorityClass == ProcessPriorityClass.Normal)
                        process.PriorityClass = ProcessPriorityClass.AboveNormal;
                }
                // Anti-cheat software can refuse this.
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        processes.ForEach(p => p.Dispose());

        if (ids.Count > 0)
        {
            if (!_running)
            {
                _running = true;
                _samples.Clear();
                _suspender.Suspend(_settings.Suspend);
                if (_recorder is null) StartRecorder(_watched);
                try { _monitor = new Monitor(); }
                catch (InvalidOperationException e) { ShowStatus(e.Message); }
                return;
            }
            if (_monitor is not null) _samples.Add(_monitor.Read(ids));
        }
        else if (_running)
        {
            _running = false;
            _suspender.Resume();
            _monitor?.Dispose();
            _monitor = null;
            Learn(_watched);
        }

        if (ids.Count == 0 && _child is { HasExited: true })
        {
            var code = _child.ExitCode;
            _child.Dispose();
            _child = null;
            ShowWindow();
            // Also show the journal when the game gave up at once without an error code.
            if (code != 0 || DateTime.UtcNow - _started < TimeSpan.FromMinutes(1.5)) ShowFailure(code);
        }
    }

    private static string GameLog => Path.Combine(Settings.Folder, "jeu.log");

    private void ShowFailure(int code)
    {
        var number = $"0x{code:X8}";
        var lines = Array.Empty<string>();
        if (File.Exists(GameLog))
        {
            using var reader = new StreamReader(new FileStream(GameLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            lines = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).TakeLast(40).ToArray();
        }
        var report = $"Le jeu s'est arrêté, code {number}.\r\nJournal complet : {GameLog}\r\n\r\n" +
                     (lines.Length > 0 ? string.Join("\r\n", lines) : "Le jeu n'a rien écrit.");
        _preview.Text = report;
        Clipboard.SetText(report);
        ShowStatus($"Code {number} : le jeu s'est arrêté. L'erreur est à droite et déjà copiée (Ctrl+V).");
    }

    private void StartRecorder(Game game)
    {
        if (!_settings.MeasureFps || !game.ProcessNames.Any()) return;
        try { _recorder = FpsRecorder.Start(Settings.Folder, game.ProcessNames); }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowStatus($"FPS non mesurés : {e.Message}");
        }
    }

    private void Learn(Game game)
    {
        var target = _backup.Data.ActiveFps;
        var frames = target > 0 ? _recorder?.Finish(target) : null;
        _recorder = null;
        var diagnosis = Diagnosis.Analyze(_samples, _pc, frames, target);
        _samples.Clear();
        if (diagnosis is null || _backup.Data.Learned) return;

        var changed = !diagnosis.Change.IsEmpty;
        if (changed)
        {
            _settings.Tunings[game.Name] = _settings.TuningOf(game).Plus(diagnosis.Change);
            _settings.Save();
            _backup.Data.Learned = true;
            _backup.Save();
        }
        var text = diagnosis.Text + (changed ? " Cliquez sur Appliquer pour utiliser la correction." : "");
        ShowStatus($"{game.Name} : {text}");
        _tray.ShowBalloonTip(10000, $"Mode Console — {game.Name}", text, ToolTipIcon.Info);
        UpdatePreview();
    }

    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static void SetAutoStart(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) run.SetValue("ModeConsole", $"\"{Environment.ProcessPath}\" --tray");
        else run.DeleteValue("ModeConsole", throwOnMissingValue: false);
    }

    private void ShowStatus(string text) => _status.Text = text;
}
