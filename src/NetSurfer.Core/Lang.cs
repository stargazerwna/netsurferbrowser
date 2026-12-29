using System.Reflection;

namespace NetSurfer.Core;

/// <summary>
/// The original language files, plus an "extra" file per language for text that is new in version 4.
/// "\*" is a line break and "\?" is a space, as in 1.00.00 of the format.
/// </summary>
public sealed class Lang
{
    public static readonly (string Code, string Name)[] Available = [("en", "English"), ("el", "Ελληνικά")];

    static readonly Dictionary<string, string> English = Load("en");
    readonly Dictionary<string, string> _text;

    public Lang(string code)
    {
        Code = Available.Any(a => a.Code == code) ? code : "en";
        _text = Code == "en" ? English : Load(Code);
    }

    public string Code { get; }
    public string this[string key] => _text.GetValueOrDefault(key) ?? English.GetValueOrDefault(key) ?? key;
    /// <summary>The text without its menu accelerator.</summary>
    public string Plain(string key) => this[key].Replace("&", "");
    public IEnumerable<string> Keys => _text.Keys;

    static Dictionary<string, string> Load(string code)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { $"lang.{code}.txt", $"lang.{code}-extra.txt" })
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
            using var r = new StreamReader(s);
            while (r.ReadLine() is { } line)
            {
                int eq = line.IndexOf('=');
                if (eq < 1 || line.StartsWith("//", StringComparison.Ordinal)) continue;
                d[line[..eq].Trim()] = line[(eq + 1)..].Replace(@"\*", "\n").Replace(@"\?", " ");
            }
        }
        return d;
    }
}
