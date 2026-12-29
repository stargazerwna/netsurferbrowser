namespace NetSurfer.Core;

/// <summary>The original switches (-u "url", -p "profile", -NetSurferProfiles), plus -private, -data, and -link for what Windows passes on to its default browser.</summary>
public sealed record CommandLine(string? Url, string? Profile, bool ChooseProfile, bool Private, string? DataFolder)
{
    public static CommandLine Parse(string[] args)
    {
        string? url = null, profile = null, data = null;
        bool choose = false, priv = false;
        for (int i = 0; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i].ToLowerInvariant())
            {
                case "-u": url = Next(); break;
                case "-p": profile = Next(); break;
                case "-data": data = Next(); break;
                case "-t": Next(); break; // toolbar state string of 3.x, no longer used
                case "-netsurferprofiles": choose = true; break;
                // Written by the installer into the registry. A web page decides what the address is, so all that follows is
                // the address: it can't bring switches of its own.
                case "-link": url = FromWindows(string.Join(' ', args[(i + 1)..])); i = args.Length; break;
                case "-private": priv = true; break;
                default: if (!args[i].StartsWith('-')) url ??= args[i]; break;
            }
        }
        return new(url, IsProfileName(profile) ? profile : null, choose, priv, data);
    }

    /// <summary>Web addresses and pages on this computer. Nothing else is opened for other programs.</summary>
    static string? FromWindows(string address)
    {
        if (AddressResolver.IsWeb(address)) return AddressResolver.IsInternal(address) ? null : address;
        return Uri.TryCreate(address, UriKind.Absolute, out var u) && u.IsFile && Path.GetExtension(u.LocalPath).ToLowerInvariant() is ".htm" or ".html" or ".shtml" or ".xhtml" or ".xht" ? u.AbsoluteUri : null;
    }

    /// <summary>Profile names become folder names, so they must be plain.</summary>
    public static bool IsProfileName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 40 && name == name.Trim() &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_');
}
