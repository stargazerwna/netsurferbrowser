using System.Text.Json;

namespace NetSurfer.Core;

/// <summary>A place of an online bookmark: a collection that belongs to the user, with the names above it.</summary>
public sealed record OnlinePlace(string CollectionId, string Path);

public sealed record OnlineBookmark(long Id, string Url, string Title, string Note, IReadOnlyList<OnlinePlace> Places)
{
    public OnlinePlace? Place => Places.OrderBy(p => p.Path, StringComparer.Ordinal).FirstOrDefault();
}

/// <summary>What both sides looked like after the last sync. A difference from it tells which side has changed.</summary>
public sealed class SyncState
{
    public sealed record Side(string Title, string Note, string Path);
    public sealed record Entry(Side Here, Side Online);

    public string Account { get; set; } = "";
    public Dictionary<string, Entry> Items { get; set; } = [];

    public static SyncState Load(string path)
    {
        try { return File.Exists(path) && JsonSerializer.Deserialize<SyncState>(File.ReadAllText(path)) is { Items: not null, Account: not null } s && s.Items.Values.All(e => e is { Here: not null, Online: not null }) ? s : new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); } // then the lists are only joined
    }

    public void Save(string path) => SafeFile.Write(path, JsonSerializer.Serialize(this));
}

/// <summary>
/// Works out how the bookmarks here and the online ones become the same. Bookmarks are matched by their address, folders by their names.
/// Nothing is deleted unless both sides had it at the last sync and one of them has it no more.
/// </summary>
public sealed class SyncPlan
{
    public const string Separator = " / ";
    /// <summary>Gets what would otherwise land in a collection that other people can see.</summary>
    public const string PrivateRoot = "NetSurfer Browser";

    public sealed record Upload(string Url, string Title, string Note, string Path);
    public sealed record Edit(long Id, string Url, string Title, string Note);
    public sealed record Move(long Id, string Url, string? FromCollection, string Path, string Title);

    public List<Bookmark> Local { get; private set; } = [];
    public bool LocalChanged { get; private set; }
    public List<Upload> Uploads { get; } = [];
    public List<Edit> Edits { get; } = [];
    public List<Move> Moves { get; } = [];
    public List<(string Url, IReadOnlyList<long> Ids)> OnlineDeletes { get; } = [];
    public int LocalAdds { get; private set; }
    public int LocalDeletes { get; private set; }
    /// <summary>Correct as soon as Local is saved. The things to send are not in it yet.</summary>
    public SyncState State { get; } = new();
    /// <summary>The bookmarks here, by address, after this sync.</summary>
    public IReadOnlyDictionary<string, SyncState.Side> Here { get; private set; } = new Dictionary<string, SyncState.Side>();
    int _known;

    /// <summary>So much would go that it is more likely a mistake, for example an emptied list, than a wish.</summary>
    public bool DeletesMuch => LocalDeletes + OnlineDeletes.Count is var n && n >= 3 && n * 2 >= _known;
    public bool SendsSomething => Uploads.Count + Edits.Count + Moves.Count + OnlineDeletes.Count > 0;

    /// <summary>As the .csr file keeps it, so that a restart does not look like a change.</summary>
    static string Flat(string? s) => (s ?? "").ReplaceLineEndings(" ").Trim();

    public static string FolderName(string? name) => Flat(name).Replace(Separator, "/") is { Length: > 0 } n ? n : "?";

    /// <summary>Only web pages. Internal commands, files and scripts stay where they are.</summary>
    public static bool Syncs(string url) =>
        url.Length <= 4000 && url == url.Trim() && AddressResolver.IsWeb(url) && !AddressResolver.IsInternal(url) && Uri.TryCreate(url, UriKind.Absolute, out _);

    /// <param name="shared">The paths of collections that other people can see.</param>
    public static SyncPlan Make(IReadOnlyList<Bookmark> local, IReadOnlyList<OnlineBookmark> online, SyncState last, string account, IReadOnlySet<string> shared)
    {
        var plan = new SyncPlan { Local = local.Select(b => b.Clone()).ToList() };
        // Another account has other bookmarks, which says nothing about deletions.
        var before = last.Account == account ? last.Items : [];
        plan._known = before.Count;
        plan.State.Account = account;
        var here = Read(plan.Local);
        var there = online.Where(b => Syncs(b.Url)).GroupBy(b => b.Url).ToDictionary(g => g.Key, g => g.OrderBy(b => b.Id).ToList());

        bool Seen(string path) => path.Length > 0 && shared.Any(s => path == s || path.StartsWith(s + Separator, StringComparison.Ordinal));
        string Target(string path) => !Seen(path) ? path : Seen(PrivateRoot + Separator + path) ? "" : PrivateRoot + Separator + path;

        foreach (var url in here.Keys.Union(there.Keys).ToList())
        {
            here.TryGetValue(url, out var h);
            var o = there.TryGetValue(url, out var copies) ? copies[0] : null;
            before.TryGetValue(url, out var was);
            if (h != null && o == null)
            {
                if (was == null) { plan.Uploads.Add(new(url, h.Title, h.Note, Target(h.Path))); continue; }
                plan.Local.RemoveAll(b => b.Url == url);
                plan.LocalDeletes++;
                plan.LocalChanged = true;
            }
            else if (h == null && o != null)
            {
                if (was != null)
                {
                    plan.OnlineDeletes.Add((url, copies!.Select(c => c.Id).ToList()));
                    plan.State.Items[url] = was; // until it is really gone
                    continue;
                }
                var side = SideOf(o);
                var added = side with { Path = Insert(plan.Local, side.Path, new Bookmark { Title = side.Title, Url = url, Comment = side.Note }) };
                plan.LocalAdds++;
                plan.LocalChanged = true;
                plan.State.Items[url] = new(added, side);
            }
            else if (h != null && o != null)
            {
                var side = SideOf(o);
                if (was == null) { plan.State.Items[url] = new(h, side); continue; } // joined; each side keeps its own name and folder
                bool send = false;
                var now = h;
                if (h.Title != was.Here.Title || h.Note != was.Here.Note)
                {
                    if (h.Title != side.Title || h.Note != side.Note) { plan.Edits.Add(new(o.Id, url, h.Title, h.Note)); send = true; }
                }
                else if (side.Title != was.Online.Title || side.Note != was.Online.Note)
                {
                    foreach (var b in plan.Local.Where(b => b.Url == url)) (b.Title, b.Comment) = (side.Title, side.Note);
                    now = now with { Title = side.Title, Note = side.Note };
                    plan.LocalChanged = true;
                }
                if (h.Path != was.Here.Path)
                {
                    if (Target(h.Path) != side.Path) { plan.Moves.Add(new(o.Id, url, o.Place?.CollectionId, Target(h.Path), h.Title)); send = true; }
                }
                else if (side.Path != was.Online.Path && side.Path != h.Path)
                {
                    var b = plan.Local.First(b => b.Url == url);
                    plan.Local.Remove(b);
                    now = now with { Path = Insert(plan.Local, side.Path, b) };
                    plan.LocalChanged = true;
                }
                // What is still to be sent keeps the old record, so that it is tried again after an error.
                plan.State.Items[url] = send ? was : new(now, side);
            }
        }
        CsrFile.Normalize(plan.Local);
        plan.Here = Read(plan.Local);
        return plan;
    }

    /// <summary>Records what has arrived. Call it with the online list as it is after sending.</summary>
    public void Sent(IReadOnlyList<OnlineBookmark> online, IReadOnlySet<string> done)
    {
        var there = online.GroupBy(b => b.Url).ToDictionary(g => g.Key, g => g.OrderBy(b => b.Id).First());
        foreach (var url in done)
        {
            if (there.TryGetValue(url, out var o) && Here.TryGetValue(url, out var h)) State.Items[url] = new(h, SideOf(o));
            else if (!there.ContainsKey(url) && !Here.ContainsKey(url)) State.Items.Remove(url);
        }
    }

    static SyncState.Side SideOf(OnlineBookmark b) => new(Flat(b.Title) is { Length: > 0 } t ? t : b.Url, Flat(b.Note), b.Place?.Path ?? "");

    /// <summary>The first bookmark of every address, with the names of its folders.</summary>
    static Dictionary<string, SyncState.Side> Read(List<Bookmark> items)
    {
        var found = new Dictionary<string, SyncState.Side>();
        var folders = new List<string>();
        foreach (var b in items)
        {
            if (folders.Count > b.Level - 1) folders.RemoveRange(b.Level - 1, folders.Count - (b.Level - 1));
            if (b.IsFolder) folders.Add(FolderName(b.Title));
            else if (!b.IsSeparator && Syncs(b.Url)) found.TryAdd(b.Url, new(Flat(b.Title) is { Length: > 0 } t ? t : b.Url, Flat(b.Comment), string.Join(Separator, folders)));
        }
        return found;
    }

    /// <summary>Puts a bookmark at the end of a folder, makes the folders that are missing, and returns where it really is.</summary>
    static string Insert(List<Bookmark> items, string path, Bookmark b)
    {
        var names = path.Length == 0 ? [] : path.Split(Separator).Take(CsrFile.MaxLevel - 1).Select(FolderName).ToArray();
        int start = 0, end = items.Count, level = 1;
        foreach (var name in names)
        {
            int at = items.FindIndex(start, end - start, x => x.IsFolder && x.Level == level && FolderName(x.Title) == name);
            if (at < 0)
            {
                items.Insert(end, new Bookmark { Title = name, Url = Bookmark.FolderUrl, Level = level });
                start = ++end;
            }
            else
            {
                int next = items.FindIndex(at + 1, end - at - 1, x => x.Level <= level);
                (start, end) = (at + 1, next < 0 ? end : next);
            }
            level++;
        }
        b.Level = level;
        items.Insert(end, b);
        return string.Join(Separator, names);
    }
}
