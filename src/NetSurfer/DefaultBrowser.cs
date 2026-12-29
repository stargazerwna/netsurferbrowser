using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace NetSurfer;

/// <summary>The installer tells Windows that NetSurfer is a browser. Only the user can make it the default one, in Windows Settings.</summary>
static class DefaultBrowser
{
    // As in installer/Setup.cs.
    const string Name = "NetSurfer Browser 4", ProgId = "NetSurfer4HTML";

    /// <summary>False for a copy that was not installed: Windows does not know it.</summary>
    public static bool IsRegistered
    {
        get
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\RegisteredApplications");
            return k?.GetValue(Name) != null;
        }
    }

    public static bool IsDefault => IdOf("http") == ProgId && IdOf("https") == ProgId;

    static string IdOf(string scheme)
    {
        var s = new StringBuilder(260);
        int size = s.Capacity;
        return AssocQueryString(0, 20, scheme, null, s, ref size) == 0 ? s.ToString() : ""; // 20: the ProgID
    }

    /// <summary>Opens the page of NetSurfer in Windows Settings. Windows 10 opens the list of default apps instead.</summary>
    public static void OpenSettings() => Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppMachine=" + Uri.EscapeDataString(Name)) { UseShellExecute = true });

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int AssocQueryString(int flags, int what, string of, string? extra, StringBuilder result, ref int size);
}
