namespace NetSurfer.Core;

/// <summary>The tabs and tab groups of the last window, so that they can come back.</summary>
public sealed class Session
{
    public const int Colours = 8, MostTabs = 500;

    public sealed class Group
    {
        public string Name { get; set; } = "";
        public int Colour { get; set; }
        public bool Collapsed { get; set; }
    }

    public sealed class Tab
    {
        public string Url { get; set; } = "";
        public string Title { get; set; } = "";
        /// <summary>Its place in Groups, or -1.</summary>
        public int Group { get; set; } = -1;
    }

    public List<Group> Groups { get; set; } = [];
    public List<Tab> Tabs { get; set; } = [];
    /// <summary>The place of the active tab in Tabs, or -1.</summary>
    public int Active { get; set; } = -1;

    /// <summary>The tabs as version 4.2 and older saved them, with the active one last.</summary>
    public static Session From(List<string> urls) => new() { Tabs = urls.Select(u => new Tab { Url = u }).ToList(), Active = urls.Count - 1 };

    /// <summary>Adds the groups of another window behind the tabs of this one.</summary>
    public void AddGroupsOf(Session other)
    {
        for (int g = 0; g < other.Groups.Count; g++)
        {
            var tabs = other.Tabs.Where(t => t.Group == g).ToList();
            if (tabs.Count == 0) continue;
            foreach (var t in tabs) Tabs.Add(new() { Url = t.Url, Title = t.Title, Group = Groups.Count });
            Groups.Add(other.Groups[g]);
        }
    }

    /// <summary>The file may have been changed by hand.</summary>
    public Session Fix()
    {
        Groups = (Groups ?? []).Select(g => g ?? new()).ToList();
        foreach (var g in Groups) (g.Name, g.Colour) = (g.Name ?? "", Math.Clamp(g.Colour, 0, Colours - 1));
        var active = Active >= 0 && Active < (Tabs?.Count ?? 0) ? Tabs![Active] : null;
        Tabs = (Tabs ?? []).Where(t => t is { Url.Length: > 0 }).Take(MostTabs).ToList();
        foreach (var t in Tabs)
        {
            t.Title ??= "";
            if (t.Group < 0 || t.Group >= Groups.Count) t.Group = -1;
        }
        // The tabs of a group stand together, at the place of its first one.
        Tabs = Tabs.Select((t, i) => (Tab: t, At: t.Group < 0 ? i : Tabs.FindIndex(x => x.Group == t.Group))).OrderBy(x => x.At).Select(x => x.Tab).ToList();
        Active = active == null ? -1 : Tabs.IndexOf(active);
        return this;
    }
}
