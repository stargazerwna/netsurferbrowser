using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetSurfer.Core;

public enum StartWith { HomePage, LastPage, BlankPage, LastTabs }
public enum Skin { GreyMarble, BlueSeaMarble, Plain }
public enum ButtonStyle { IconsAndText, Icons, Text }

public sealed class Settings
{
    public string Language { get; set; } = "en";
    public string HomePage { get; set; } = AddressResolver.Start;
    public StartWith StartWith { get; set; } = StartWith.HomePage;
    public List<string> LastTabs { get; set; } = [];
    /// <summary>The same tabs with their titles and groups.</summary>
    public Session Session { get; set; } = new();
    /// <summary>The tabs in a list at the side.</summary>
    public bool VerticalTabs { get; set; }
    public int VerticalTabsWidth { get; set; } = 220;
    public int HistoryDays { get; set; } = 30;
    public string SearchEngine { get; set; } = "Startpage";
    /// <summary>False in settings from before Startpage became the default, where "Google" was the default and not a choice.</summary>
    public bool SearchChosen { get; set; }

    public string Theme { get; set; } = Core.Theme.Automatic;
    public List<Theme> OwnThemes { get; set; } = [];
    public bool AnimateLogo { get; set; } = true;
    public bool AnimateBusy { get; set; } = true;
    /// <summary>For the classic themes. The name in the file is new, because the default was icons with text before.</summary>
    [JsonPropertyName("ClassicButtonStyle")]
    public ButtonStyle ButtonStyle { get; set; } = ButtonStyle.Text;
    public List<string> ToolbarButtons { get; set; } = [.. DefaultButtons];

    /// <summary>The modern layout has buttons and bars of its own, so that each look keeps its arrangement.</summary>
    public List<string> ModernButtons { get; set; } = [.. DefaultModernButtons];
    public bool ShowModernMenuBar { get; set; }
    public bool ShowPanelBar { get; set; } = true;
    /// <summary>Pages that the user has put in the side panel.</summary>
    public List<string> WebPanels { get; set; } = [];

    public bool ShowMenuBar { get; set; } = true;
    public bool ShowNavigation { get; set; } = true;
    public bool ShowLogo { get; set; } = true;
    public bool ShowLocation { get; set; } = true;
    public bool ShowLinks { get; set; } = true;
    public bool ShowStatusBar { get; set; } = true;
    public bool ShowWebInfo { get; set; }
    public int WebInfoWidth { get; set; } = 320;
    public bool ShowMiniBrowser { get; set; }

    public bool AllowPopups { get; set; }
    public bool PlaySounds { get; set; } = true;
    public bool ShowPictures { get; set; } = true;
    public bool RunScripts { get; set; } = true;
    public bool AutoComplete { get; set; } = true;
    /// <summary>The name in the file is new, because the default was off before version 4.4 and everybody has that saved.</summary>
    [JsonPropertyName("StrictProtection")]
    public bool StrictTracking { get; set; } = true;
    /// <summary>Read when the engine starts.</summary>
    public bool BlockThirdPartyCookies { get; set; } = true;
    /// <summary>Sites that the user has turned the protection off for.</summary>
    public List<string> OpenSites { get; set; } = [];
    /// <summary>Open web addresses over https, and ask before opening a site without it.</summary>
    public bool HttpsFirst { get; set; } = true;
    /// <summary>Hosts that the user has allowed to be opened without https.</summary>
    public List<string> HttpSites { get; set; } = [];
    /// <summary>Microsoft Defender SmartScreen, which warns about dangerous sites and downloads.</summary>
    public bool SmartScreen { get; set; } = true;
    /// <summary>Take tracking codes out of addresses, and go past addresses that only count clicks.</summary>
    public bool CleanLinks { get; set; } = true;
    /// <summary>Tell sites not to sell or share the visitor's data: Global Privacy Control.</summary>
    public bool PrivacySignal { get; set; } = true;
    /// <summary>The user has closed the notice about these on the start page.</summary>
    public bool ProtectionSeen { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public DateTime NextUpdateCheck { get; set; }
    /// <summary>Keep the bookmarks the same as those on bookmarks.netsurferbrowser.com. Only the user turns it on.</summary>
    public bool SyncBookmarks { get; set; }
    public string UserAgent { get; set; } = "";

    public int[] Window { get; set; } = [];
    public bool Maximized { get; set; }

    public static readonly string[] AllButtons =
        ["Back", "Forward", "Stop", "Reload", "Home", "|", "Search", "Print", "FullScreen", "History", "Translate!", "MiniBrowser", "WebInfo"];
    public static readonly string[] DefaultButtons =
        ["Back", "Forward", "Stop", "Reload", "Home", "Search", "|", "Print", "FullScreen", "History", "Translate!", "MiniBrowser", "WebInfo"];
    /// <summary>The default before the classic themes were arranged like NetSurfer2000.</summary>
    static readonly string[] OldDefaultButtons =
        ["Back", "Forward", "Stop", "Reload", "Home", "|", "Search", "Print", "FullScreen", "|", "History", "Translate!", "MiniBrowser", "WebInfo"];

    public static readonly string[] DefaultModernButtons = ["Back", "Forward", "Reload", "Home"];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static Settings Load(string path)
    {
        if (!File.Exists(path)) return new();
        try { return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new()).Fix(); }
        catch (JsonException) { SafeFile.KeepBad(path); return new(); }
    }

    public void Save(string path)
    {
        SearchChosen = true;
        SafeFile.Write(path, JsonSerializer.Serialize(this, Json));
    }

    static List<string> Hosts(List<string>? names) => (names ?? []).Where(h => h != null && Uri.CheckHostName(h) != UriHostNameType.Unknown).Distinct().ToList();

    Settings Fix()
    {
        if (!SearchChosen && SearchEngine == "Google") SearchEngine = "Startpage";
        LastTabs = (LastTabs ?? []).Where(u => !string.IsNullOrEmpty(u)).ToList();
        Session = (Session is { Tabs.Count: > 0 } ? Session : Session.From(LastTabs)).Fix();
        VerticalTabsWidth = Math.Clamp(VerticalTabsWidth, 44, 800);
        Window ??= [];
        ToolbarButtons = (ToolbarButtons ?? []).Where(AllButtons.Contains).ToList();
        if (ToolbarButtons.Count == 0 || ToolbarButtons.SequenceEqual(OldDefaultButtons)) ToolbarButtons = [.. DefaultButtons];
        ModernButtons = (ModernButtons ?? []).Where(AllButtons.Contains).ToList();
        if (ModernButtons.Count == 0) ModernButtons = [.. DefaultModernButtons];
        Theme ??= Core.Theme.Automatic;
        OwnThemes = (OwnThemes ?? []).Where(t => t != null).Select(t => t.Fix()).ToList();
        OpenSites = Hosts(OpenSites);
        HttpSites = Hosts(HttpSites);
        WebPanels = (WebPanels ?? []).Where(u => u != null && AddressResolver.IsWeb(u)).Distinct().ToList();
        HistoryDays = Math.Clamp(HistoryDays, 0, 3650);
        WebInfoWidth = Math.Clamp(WebInfoWidth, 160, 2000);
        if (string.IsNullOrWhiteSpace(HomePage)) HomePage = AddressResolver.Start;
        return this;
    }
}
