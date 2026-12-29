namespace NetSurfer.Core;

/// <summary>Who asked for an internal command. Web pages get far less than the user does.</summary>
public enum NicSource { User, InternalPage, WebPage }

/// <summary>A NetSurfer Internal Command: nic:command(target).</summary>
public sealed record Nic(string Command, string Target)
{
    static readonly HashSet<string> WebPageCommands =
    [
        "nav.main", "nav.main2", "nav.search", "nav.home", "nav.back.main", "surf.to", "do.websearch", "bookmarks.addnew",
        "winfo.activate", "nav.side", "hide.side", "reload.main", "reload2.main", "refresh.main", "msg.display",
        "translate.page", "version", "list", "test",
    ];

    public static bool IsNic(string url) =>
        url.StartsWith("nic:", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("nicwebinfo:", StringComparison.OrdinalIgnoreCase) ||
        url.StartsWith("nicsurfto:", StringComparison.OrdinalIgnoreCase);

    public static Nic? Parse(string url)
    {
        if (!IsNic(url)) return null;
        int colon = url.IndexOf(':');
        var rest = url[(colon + 1)..].Trim();
        // The 1998 forms, kept because 3.x still understood them.
        if (colon != 3) return new Nic("nav.side", Uri.UnescapeDataString(rest));
        int open = rest.IndexOf('(');
        if (open < 0) return new Nic(rest.TrimEnd('/').ToLowerInvariant(), "");
        int close = rest.LastIndexOf(')');
        if (close < open) close = rest.Length;
        // 3.x lower-cased the target too, which broke case-sensitive addresses.
        return new Nic(rest[..open].Trim().ToLowerInvariant(), Uri.UnescapeDataString(rest[(open + 1)..close].Trim()));
    }

    /// <summary>
    /// surf.shell is not offered to anyone: in 3.x any web page could start a program with it, and the
    /// confirmation box ran the program whichever button was pressed.
    /// </summary>
    public bool AllowedFor(NicSource source)
    {
        if (Command.StartsWith("surf.shell", StringComparison.Ordinal)) return false;
        if (source != NicSource.WebPage) return true;
        if (!WebPageCommands.Contains(Command)) return false;
        return Command is not ("nav.main" or "nav.main2" or "nav.side" or "surf.to") || AddressResolver.IsWeb(Target);
    }
}
