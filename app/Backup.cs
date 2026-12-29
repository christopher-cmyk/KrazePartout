using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace ModeConsole;

public sealed record IniEdit(string File, string? Section, string Key, string Value);

/// A string property of a JSON file, such as launch.console; only an existing one is changed.
public sealed record JsonEdit(string File, string Parent, string Name, string Value);

/// A value under HKEY_CURRENT_USER.
public sealed record RegistryEdit(string Key, string Name, object Value);

public sealed class BackupData
{
    public List<IniOriginal> Ini { get; set; } = new();
    public List<JsonOriginal> Json { get; set; } = new();
    public List<RegistryOriginal> Registry { get; set; } = new();
    public List<string> CreatedFiles { get; set; } = new();
    public Guid? PowerScheme { get; set; }
    public Guid? PowerOverlay { get; set; }
    public string? ActiveGame { get; set; }
    public string? ActiveProfile { get; set; }
    public int ActiveFps { get; set; }
    /// A correction was already drawn from the applied profile; the next one needs a new "Appliquer".
    public bool Learned { get; set; }
}

public sealed record IniOriginal(string File, string? Section, string Key, string? Value);
public sealed record JsonOriginal(string File, string Parent, string Name, string Value);
public sealed record RegistryOriginal(string Key, string Name, int? Number, string? Text);

/// Keeps the value every setting had before the first change, so that "Défaut" puts it back.
/// Only the values this app changed are restored; the rest of each file stays as the player left it.
public sealed class Backup
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly string _path;

    public BackupData Data { get; }

    public Backup(string folder)
    {
        _path = Path.Combine(folder, "sauvegarde.json");
        // A damaged backup must not be replaced by an empty one: that would lose the original values.
        Data = File.Exists(_path)
            ? JsonSerializer.Deserialize<BackupData>(File.ReadAllText(_path)) ?? new BackupData()
            : new BackupData();
    }

    public void Save() => AtomicFile.Write(_path, JsonSerializer.Serialize(Data, Indented));

    public void Apply(IEnumerable<IniEdit> edits)
    {
        foreach (var group in edits.GroupBy(e => e.File, StringComparer.OrdinalIgnoreCase))
        {
            var ini = IniFile.Load(group.Key);
            if (!File.Exists(group.Key) && !Data.CreatedFiles.Contains(group.Key)) Data.CreatedFiles.Add(group.Key);
            foreach (var edit in group)
            {
                if (!Data.Ini.Any(o => Same(o.File, edit.File) && o.Section == edit.Section && o.Key == edit.Key))
                    Data.Ini.Add(new IniOriginal(edit.File, edit.Section, edit.Key, ini.Get(edit.Section, edit.Key)));
                ini.Set(edit.Section, edit.Key, edit.Value);
            }
            Save();
            ini.Save();
        }
    }

    public void Apply(JsonEdit edit)
    {
        if (!File.Exists(edit.File)) return;
        var root = JsonNode.Parse(File.ReadAllText(edit.File));
        if (root?[edit.Parent] is not JsonObject parent || parent[edit.Name]?.GetValueKind() != JsonValueKind.String) return;
        if (!Data.Json.Any(o => Same(o.File, edit.File) && o.Parent == edit.Parent && o.Name == edit.Name))
            Data.Json.Add(new JsonOriginal(edit.File, edit.Parent, edit.Name, parent[edit.Name]!.GetValue<string>()));
        parent[edit.Name] = edit.Value;
        Save();
        AtomicFile.Write(edit.File, root.ToJsonString(Indented));
    }

    public void Apply(RegistryEdit edit)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(edit.Key);
        if (!Data.Registry.Any(o => Same(o.Key, edit.Key) && Same(o.Name, edit.Name)))
        {
            var old = key.GetValue(edit.Name);
            Data.Registry.Add(new RegistryOriginal(edit.Key, edit.Name, old as int?, old as string));
            Save();
        }
        key.SetValue(edit.Name, edit.Value, edit.Value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    /// Restores what it can; what fails stays in the backup for another try.
    public List<string> Restore()
    {
        var errors = new List<string>();

        foreach (var group in Data.Ini.GroupBy(o => o.File, StringComparer.OrdinalIgnoreCase).ToList())
            Try(group.Key, () =>
            {
                if (File.Exists(group.Key))
                {
                    var ini = IniFile.Load(group.Key);
                    foreach (var original in group) ini.Set(original.Section, original.Key, original.Value);
                    ini.Save();
                    if (Data.CreatedFiles.Contains(group.Key) && string.IsNullOrWhiteSpace(File.ReadAllText(group.Key)))
                        File.Delete(group.Key);
                }
                Data.Ini.RemoveAll(o => Same(o.File, group.Key));
                Data.CreatedFiles.Remove(group.Key);
            });

        foreach (var original in Data.Json.ToList())
            Try(original.File, () =>
            {
                if (File.Exists(original.File)
                    && JsonNode.Parse(File.ReadAllText(original.File)) is { } root
                    && root[original.Parent] is JsonObject parent)
                {
                    parent[original.Name] = original.Value;
                    AtomicFile.Write(original.File, root.ToJsonString(Indented));
                }
                Data.Json.Remove(original);
            });

        foreach (var original in Data.Registry.ToList())
            Try(original.Name, () =>
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(original.Key);
                if (original.Number is { } number) key.SetValue(original.Name, number, RegistryValueKind.DWord);
                else if (original.Text is { } text) key.SetValue(original.Name, text, RegistryValueKind.String);
                else key.DeleteValue(original.Name, throwOnMissingValue: false);
                Data.Registry.Remove(original);
            });

        Data.ActiveGame = Data.ActiveProfile = null;
        Save();
        return errors;

        void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { errors.Add($"{what} : {e.Message}"); }
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
