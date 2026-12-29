using System.Text;

namespace ModeConsole;

/// Edits single values of an ini file and keeps everything else as it was: comments, order, encoding.
public sealed class IniFile
{
    private readonly List<string> _lines;
    private readonly Encoding _encoding;
    private readonly string _newline;
    private readonly bool _trailingNewline;
    private readonly string _path;

    private IniFile(string path, string text, Encoding encoding)
    {
        _path = path;
        _encoding = encoding;
        _newline = text.Contains("\r\n") || text.Length == 0 ? "\r\n" : "\n";
        _trailingNewline = text.Length == 0 || text.EndsWith('\n');
        _lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (_trailingNewline) _lines.RemoveAt(_lines.Count - 1);
    }

    public static IniFile Load(string path)
    {
        if (!File.Exists(path)) return new IniFile(path, "", new UTF8Encoding(false));
        using var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        return new IniFile(path, text, reader.CurrentEncoding);
    }

    /// Index of the last line that sets `key`; a null section means any section.
    private int Find(string? section, string key)
    {
        var current = "";
        var found = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i].Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
                current = line[1..^1];
            else if ((section is null || current == section) && KeyOf(line) == key)
                found = i;
        }
        return found;
    }

    private static string? KeyOf(string line)
    {
        line = line.Trim();
        var equals = line.IndexOf('=');
        if (equals <= 0 || line[0] is ';' or '#' or '[') return null;
        return line[..equals].Trim();
    }

    public IReadOnlyList<string> SectionsWith(string key)
    {
        var current = "";
        var sections = new List<string>();
        foreach (var raw in _lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) current = line[1..^1];
            else if (KeyOf(line) == key && !sections.Contains(current)) sections.Add(current);
        }
        return sections;
    }

    public string? Get(string? section, string key)
    {
        var i = Find(section, key);
        if (i < 0) return null;
        var value = _lines[i][(_lines[i].IndexOf('=') + 1)..];
        var comment = CommentStart(value);
        return (comment < 0 ? value : value[..comment]).Trim();
    }

    private static int CommentStart(string value)
    {
        for (var i = 1; i < value.Length; i++)
            if (value[i] is ';' or '#' && char.IsWhiteSpace(value[i - 1]))
                return i;
        return -1;
    }

    /// A null value removes the line. A missing key is added at the end (flat files only).
    public void Set(string? section, string key, string? value)
    {
        var i = Find(section, key);
        if (value is null)
        {
            if (i >= 0) _lines.RemoveAt(i);
            return;
        }
        if (i < 0)
        {
            _lines.Add($"{key} = {value}");
            return;
        }
        var line = _lines[i];
        var start = line.IndexOf('=') + 1;
        var rest = line[start..];
        var spaced = rest.StartsWith(' ');
        var comment = CommentStart(rest);
        _lines[i] = line[..start] + (spaced ? " " : "") + value + (comment < 0 ? "" : " " + rest[comment..]);
    }

    public void Save()
    {
        var text = string.Join(_newline, _lines) + (_trailingNewline && _lines.Count > 0 ? _newline : "");
        AtomicFile.Write(_path, text, _encoding);
    }
}

public static class AtomicFile
{
    public static void Write(string path, string text, Encoding? encoding = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".modeconsole.tmp";
        File.WriteAllText(temporary, text, encoding ?? new UTF8Encoding(false));
        File.Move(temporary, path, overwrite: true);
    }
}
