using System.Text;
using System.Text.Json;

namespace NetSurfer.Core;

public sealed class HistoryEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime FirstVisit { get; set; }
    public DateTime LastVisit { get; set; }
    public int Count { get; set; }
}

/// <summary>Visited pages, one entry per address, newest last. Can import the original nsh_*.dat files.</summary>
public sealed class History
{
    const int MaxEntries = 20000;
    const string LegacyHeader = "NetSurfer Browser History File version";
    const int LegacyRecord = 255 + 96 + 8 + 8 + 4;

    readonly string? _path;
    readonly Dictionary<string, HistoryEntry> _byUrl = new(StringComparer.Ordinal);

    public History(string? path) { _path = path; Load(); }

    public IEnumerable<HistoryEntry> Newest => _byUrl.Values.OrderByDescending(e => e.LastVisit);
    public int Count => _byUrl.Count;
    public HistoryEntry? Find(string url) => _byUrl.GetValueOrDefault(Key(url));

    static string Key(string url) { int i = url.IndexOf('#'); return i > 0 ? url[..i] : url; }

    public void Visit(string url, string title, DateTime now)
    {
        if (!AddressResolver.IsWeb(url) || AddressResolver.IsInternal(url)) return;
        url = Key(url);
        if (!_byUrl.TryGetValue(url, out var e))
            _byUrl[url] = e = new HistoryEntry { Url = url, FirstVisit = now };
        e.LastVisit = now;
        e.Count++;
        if (title.Length > 0) e.Title = title;
    }

    /// <summary>Adds entries from another file without changing pages that are already here.</summary>
    public void Merge(IEnumerable<HistoryEntry> items)
    {
        foreach (var e in items) _byUrl.TryAdd(Key(e.Url), e);
    }

    public void SetTitle(string url, string title)
    {
        if (title.Length > 0 && Find(url) is { } e) e.Title = title;
    }

    public void Remove(string url) => _byUrl.Remove(Key(url));
    public void Clear() => _byUrl.Clear();

    /// <summary>Drops entries older than the number of days to keep. Zero keeps nothing.</summary>
    public void Expire(int days, DateTime now)
    {
        if (days <= 0) { Clear(); return; }
        var limit = now.AddDays(-days);
        foreach (var old in _byUrl.Values.Where(e => e.LastVisit < limit).ToList()) _byUrl.Remove(old.Url);
        foreach (var old in Newest.Skip(MaxEntries).ToList()) _byUrl.Remove(old.Url);
    }

    public IEnumerable<HistoryEntry> Search(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Newest.Where(e => words.All(w =>
            e.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || e.Url.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    void Load()
    {
        if (_path == null || !File.Exists(_path)) return;
        try
        {
            foreach (var e in JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(_path)) ?? [])
                if (e.Url.Length > 0) _byUrl[e.Url] = e;
        }
        catch (JsonException) { SafeFile.KeepBad(_path); }
    }

    public void Save()
    {
        if (_path != null) SafeFile.Write(_path, JsonSerializer.Serialize(_byUrl.Values));
    }

    /// <summary>Reads the fixed 371-byte records of the 2003 format: url, title, two OLE dates, visit count.</summary>
    public static List<HistoryEntry> ParseLegacy(byte[] data)
    {
        var enc = CodePagesEncodingProvider.Instance.GetEncoding(1253)!;
        if (data.Length < LegacyRecord || !enc.GetString(data, 0, 255).StartsWith(LegacyHeader, StringComparison.Ordinal))
            throw new FormatException("This is not a NetSurfer history file.");
        var list = new List<HistoryEntry>();
        for (int p = LegacyRecord; p + LegacyRecord <= data.Length; p += LegacyRecord)
        {
            var url = enc.GetString(data, p, 255).Trim(' ', '\0');
            if (url.Length == 0) continue;
            var last = Date(BitConverter.ToDouble(data, p + 359));
            var first = Date(BitConverter.ToDouble(data, p + 351));
            list.Add(new HistoryEntry
            {
                Url = url,
                Title = enc.GetString(data, p + 255, 96).Trim(' ', '\0'),
                FirstVisit = first.Year < 1990 ? last : first, // 3.x never stored the first visit of a new page
                LastVisit = last,
                Count = Math.Max(1, BitConverter.ToInt32(data, p + 367)),
            });
        }
        return list;

        static DateTime Date(double d) => d is > -600000 and < 2900000 ? DateTime.FromOADate(d) : DateTime.MinValue;
    }
}

public static class SafeFile
{
    /// <summary>Writes through a temporary file, so a crash can't leave a half-written file.</summary>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    public static void KeepBad(string path) => File.Copy(path, path + ".bad", true);
}
