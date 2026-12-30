using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace NetSurfer;

/// <summary>NetSurfer Mail, a program of its own. Each time it starts it writes where it is, because it may have no installer.</summary>
static class MailApp
{
    /// <summary>Under HKEY_CURRENT_USER, with the full path of the program in the value ExePath. Tests use another key.</summary>
    internal static string Key { get; set; } = @"Software\NetSurfer Mail";

    /// <summary>The program, or null when it is not on this computer, or not any more.</summary>
    public static string? Find()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue("ExePath") is string s && Path.IsPathFullyQualified(s) && !s.StartsWith(@"\\", StringComparison.Ordinal)
                && Path.GetExtension(s).Equals(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(s) ? s : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    public static void Open(string program)
    {
        try { Process.Start(new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(program) })?.Dispose(); }
        catch (Win32Exception) { } // deleted since the menu opened, or Windows asked and the user said no
    }
}
