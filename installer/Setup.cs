// The installer and the uninstaller of NetSurfer 4. Built by build.ps1 with the C# compiler that is part of Windows,
// which knows C# 5 only. The same program is made three times: with NetSurfer.exe inside it is the installer, with "online"
// inside it is the small installer that downloads the big one, and with neither it is the uninstaller.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("NetSurfer Browser Setup")]
[assembly: AssemblyProduct("NetSurfer Browser")]
[assembly: AssemblyCompany("CyberStar Development Team")]
[assembly: AssemblyCopyright("Copyright \u00a9 1999-2027 Leonidas Papadopoulos")]
[assembly: AssemblyVersion("@VERSION@")]
[assembly: AssemblyFileVersion("@VERSION@")]

/// <summary>Where everything goes. A test puts all of it under one folder and one registry key of the current user.</summary>
sealed class Places
{
    public const string Name = "NetSurfer Browser 4";
    public readonly string Folder, StartMenu, Desktop, Key;
    readonly RegistryKey _root;
    readonly bool _test;

    public Places(string test)
    {
        _test = test != null;
        if (test != null)
        {
            Folder = Path.Combine(test, "Program");
            StartMenu = Path.Combine(test, "StartMenu", Name);
            Desktop = Path.Combine(test, "Desktop");
            _root = Registry.CurrentUser;
            Key = @"Software\NetSurferSetupTest";
            return;
        }
        Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name);
        StartMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Name);
        Desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        _root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\NetSurfer4";
    }

    public string Program { get { return Path.Combine(Folder, "NetSurfer.exe"); } }
    public string Uninstaller { get { return Path.Combine(Folder, "uninstall.exe"); } }
    public string License { get { return Path.Combine(Folder, "License.txt"); } }
    public string DesktopLink { get { return Path.Combine(Desktop, Name + ".lnk"); } }
    public string BrowserLink { get { return Path.Combine(StartMenu, Name + ".lnk"); } }
    public string ProfileLink { get { return Path.Combine(StartMenu, "Profile editor.lnk"); } }
    // What makes NetSurfer a browser for Windows. NetSurfer itself looks for these names in DefaultBrowser.cs.
    public const string ProgId = "NetSurfer4HTML";
    string Software { get { return _test ? Key + @"\Software\" : @"SOFTWARE\"; } }
    public string Client { get { return Software + @"Clients\StartMenuInternet\NetSurfer4"; } }
    public string Class { get { return Software + @"Classes\" + ProgId; } }
    public string Registered { get { return Software + "RegisteredApplications"; } }
    public RegistryKey CreateKey(string key) { return _root.CreateSubKey(key); }
    public void Forget()
    {
        _root.DeleteSubKeyTree(Client, false);
        _root.DeleteSubKeyTree(Class, false);
        using (var k = _root.OpenSubKey(Registered, true)) if (k != null) k.DeleteValue(Name, false);
    }
    public RegistryKey CreateKey() { return _root.CreateSubKey(Key); }
    public void DeleteKey() { _root.DeleteSubKeyTree(Key, false); }
}

static class Text
{
    static readonly bool Greek = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "el";
    static string T(string en, string el) { return Greek ? el : en; }

    public static readonly string
        Title = T("NetSurfer Browser Setup", "Εγκατάσταση NetSurfer Browser"),
        Welcome = T("Welcome to NetSurfer 4", "Καλώς ήρθατε στον NetSurfer 4"),
        Intro = T("Setup will install NetSurfer Browser {0} on this computer.\n\nAn older NetSurfer stays as it is. You can remove it later in Windows Settings.",
                  "Θα εγκατασταθεί ο NetSurfer Browser {0} σε αυτόν τον υπολογιστή.\n\nΈνας παλιότερος NetSurfer μένει όπως είναι. Μπορείτε να τον αφαιρέσετε αργότερα από τις Ρυθμίσεις των Windows."),
        Shortcut = T("Put a shortcut on the desktop", "Συντόμευση στην επιφάνεια εργασίας"),
        Install = T("Install", "Εγκατάσταση"), Cancel = T("Cancel", "Άκυρο"), Close = T("Close", "Κλείσιμο"),
        Working = T("Installing NetSurfer...", "Εγκατάσταση του NetSurfer..."),
        Loading = T("Downloading NetSurfer...", "Λήψη του NetSurfer..."),
        BadDownload = T("The download is not complete. Please try again later, or get NetSurfer from netsurferbrowser.com.", "Η λήψη δεν ολοκληρώθηκε. Δοκιμάστε ξανά αργότερα ή κατεβάστε τον NetSurfer από το netsurferbrowser.com."),
        Done = T("NetSurfer is ready", "Ο NetSurfer είναι έτοιμος"),
        DoneText = T("NetSurfer Browser {0} is installed. You will find it in the Start menu.", "Ο NetSurfer Browser {0} εγκαταστάθηκε. Θα τον βρείτε στο μενού Έναρξη."),
        Start = T("Start NetSurfer", "Άνοιγμα του NetSurfer"),
        Running = T("NetSurfer 4 is open. Setup has to close it first.\n\nClose it now?", "Ο NetSurfer 4 είναι ανοιχτός και πρέπει πρώτα να κλείσει.\n\nΝα κλείσει τώρα;"),
        StillRunning = T("NetSurfer 4 is still open. Please close it and try again.", "Ο NetSurfer 4 είναι ακόμη ανοιχτός. Κλείστε τον και δοκιμάστε ξανά."),
        Failed = T("NetSurfer could not be installed", "Ο NetSurfer δεν εγκαταστάθηκε"),
        OldWindows = T("NetSurfer 4 needs Windows 10 or 11, 64-bit. Your older NetSurfer has not been changed.", "Ο NetSurfer 4 χρειάζεται Windows 10 ή 11, 64-bit. Ο παλιότερος NetSurfer σας δεν άλλαξε."),
        RemoveTitle = T("Remove NetSurfer Browser", "Αφαίρεση του NetSurfer Browser"),
        RemoveAsk = T("Remove NetSurfer Browser 4 from this computer?\n\nYour bookmarks, history and settings are kept in\n{0}", "Να αφαιρεθεί ο NetSurfer Browser 4 από αυτόν τον υπολογιστή;\n\nΟι σελιδοδείκτες, το ιστορικό και οι ρυθμίσεις σας μένουν στον φάκελο\n{0}"),
        Removed = T("NetSurfer Browser 4 has been removed.", "Ο NetSurfer Browser 4 αφαιρέθηκε.");
}

static class Program
{
    /// <summary>The program with the files inside: this one, or the one that the small installer has downloaded.</summary>
    public static Assembly Source = Assembly.GetExecutingAssembly();
    public static string Version { get { return Source.GetName().Version.ToString(3); } }
    public static bool Online { get { return Packed("online") != null; } }
    public static string UpdateFile = "https://netsurferbrowser.com/browser/netsurfer4.json";

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string test = null;
        bool update = false, quiet = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "/update") update = true;
            else if (args[i] == "/quiet") quiet = true;
            else if (args[i] == "/test" && i + 1 < args.Length) test = Path.GetFullPath(args[++i]);
            else if (args[i] == "/from" && test != null && i + 1 < args.Length) UpdateFile = args[++i]; // tests only
        }
        var places = new Places(test);
        bool remove = Packed("NetSurfer.exe") == null && !Online;
        if (!remove && (Environment.OSVersion.Version.Major < 10 || !Environment.Is64BitOperatingSystem))
        {
            MessageBox.Show(Text.OldWindows, Text.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }
        if (test == null && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return Elevate(args, update, places);
        if (remove) return Remove(places, quiet);
        if (quiet)
        {
            try { if (Online) Work.Download(delegate { }); if (!Work.CloseRunning(places)) return 1; Work.Install(places, false, delegate { }); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
        using (var f = new SetupForm(places, update)) { Application.Run(f); return f.Succeeded ? 0 : 1; }
    }

    /// <summary>Starts the same program again with administrator rights, which Program Files needs.</summary>
    static int Elevate(string[] args, bool update, Places places)
    {
        try
        {
            using (var p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", args.Select(a => "\"" + a + "\"").ToArray())) { Verb = "runas", UseShellExecute = true }))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The user said no. After an update NetSurfer is closed by now, so bring it back.
            if (update && File.Exists(places.Program)) Process.Start(places.Program);
            return 1;
        }
    }

    public static Stream Packed(string name) { return Source.GetManifestResourceStream(name); }

    static int Remove(Places places, bool quiet)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetSurfer");
        if (!quiet && MessageBox.Show(string.Format(Text.RemoveAsk, data), Text.RemoveTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;
        try
        {
            while (!Work.CloseRunning(places))
                if (quiet || MessageBox.Show(Text.StillRunning, Text.RemoveTitle, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning) != DialogResult.Retry) return 1;
            Work.Remove(places);
        }
        catch (Exception e)
        {
            if (!quiet) MessageBox.Show(e.Message, Text.RemoveTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        if (!quiet) MessageBox.Show(Text.Removed, Text.RemoveTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        Work.RemoveMyself(places);
        return 0;
    }
}

static class Work
{
    /// <summary>The processes of the installed copy only. Another copy of NetSurfer elsewhere is left alone.</summary>
    public static List<Process> Running(Places places)
    {
        return Process.GetProcessesByName("NetSurfer").Where(p =>
        {
            try { return string.Equals(p.MainModule.FileName, places.Program, StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) { if (e is System.ComponentModel.Win32Exception || e is InvalidOperationException) return false; throw; }
        }).ToList();
    }

    /// <summary>Asks its windows to close, as the X does, so that NetSurfer saves everything.</summary>
    public static bool CloseRunning(Places places)
    {
        for (int i = 0; i < 60; i++)
        {
            var running = Running(places);
            if (running.Count == 0) return true;
            if (i % 8 == 0) foreach (var p in running) p.CloseMainWindow();
            Thread.Sleep(250);
        }
        return false;
    }

    static string UpdateText(int protocols)
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)protocols;
        using (var c = new WebClient()) { c.Headers["User-Agent"] = "NSBR/4.0"; return c.DownloadString(Program.UpdateFile); }
    }

    /// <summary>Gets the big installer into memory, checks it, and takes the files from it. Nothing is run from a folder that others can write to.</summary>
    public static void Download(Action<int> progress)
    {
        string json;
        // TLS 1.2 and 1.3: the site may take nothing older than 1.3. Windows 10 has no 1.3, so there 1.2 alone is the second try.
        try { json = UpdateText(3072 | 12288); }
        catch (NotSupportedException) { json = UpdateText(3072); }
        catch (WebException) { json = UpdateText(3072); }
        Func<string, string> get = name => { var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"([^\"]*)\""); if (!m.Success) throw new IOException(Text.BadDownload); return m.Groups[1].Value; };
        Uri url, from = new Uri(Program.UpdateFile);
        if (!Uri.TryCreate(get("url"), UriKind.Absolute, out url) || url.Scheme != from.Scheme || url.Authority != from.Authority) throw new IOException(Text.BadDownload);
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.AllowAutoRedirect = false;
        request.UserAgent = "NSBR/4.0";
        using (var answer = (HttpWebResponse)request.GetResponse())
        using (var s = answer.GetResponseStream())
        using (var all = new MemoryStream())
        using (var sha = SHA256.Create())
        {
            var buffer = new byte[1 << 16];
            int n;
            while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
            {
                all.Write(buffer, 0, n);
                if (all.Length > 500 << 20) throw new IOException(Text.BadDownload);
                if (answer.ContentLength > 0) progress((int)Math.Min(100, 100 * all.Length / answer.ContentLength));
            }
            var bytes = all.ToArray();
            if (!BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").Equals(get("sha256"), StringComparison.OrdinalIgnoreCase)) throw new IOException(Text.BadDownload);
            Program.Source = Assembly.Load(bytes);
        }
        if (Program.Packed("NetSurfer.exe") == null) throw new IOException(Text.BadDownload);
    }

    public static void Install(Places places, bool desktop, Action<int> progress)
    {
        Directory.CreateDirectory(places.Folder);
        Unpack("NetSurfer.exe", places.Program, progress);
        Unpack("uninstall.exe", places.Uninstaller, delegate { });
        Unpack("License.txt", places.License, delegate { });
        Directory.CreateDirectory(places.StartMenu);
        Shortcut(places.BrowserLink, places.Program, "");
        Shortcut(places.ProfileLink, places.Program, "-NetSurferProfiles");
        if (desktop) { Directory.CreateDirectory(places.Desktop); Shortcut(places.DesktopLink, places.Program, ""); }
        using (var k = places.CreateKey())
        {
            k.SetValue("DisplayName", Places.Name);
            k.SetValue("DisplayVersion", Program.Version);
            k.SetValue("DisplayIcon", places.Program);
            k.SetValue("Publisher", "CyberStar Development Team");
            k.SetValue("URLInfoAbout", "https://netsurferbrowser.com/");
            k.SetValue("InstallLocation", places.Folder);
            k.SetValue("UninstallString", "\"" + places.Uninstaller + "\"");
            k.SetValue("QuietUninstallString", "\"" + places.Uninstaller + "\" /quiet");
            k.SetValue("EstimatedSize", (int)(new FileInfo(places.Program).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        Register(places);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // Explorer keeps old icons until it is told
    }

    /// <summary>Tells Windows that NetSurfer opens web pages, so that it can be chosen as the default browser. Nothing is changed for the user.</summary>
    static void Register(Places places)
    {
        string icon = places.Program + ",0", open = "\"" + places.Program + "\"";
        Action<string, string, string> set = (key, name, value) => { using (var k = places.CreateKey(key)) k.SetValue(name, value); };
        set(places.Class, "", "NetSurfer Browser Document");
        set(places.Class, "FriendlyTypeName", "NetSurfer Browser Document");
        set(places.Class, "URL Protocol", "");
        set(places.Class + @"\DefaultIcon", "", icon);
        set(places.Class + @"\Application", "ApplicationName", Places.Name);
        set(places.Class + @"\Application", "ApplicationIcon", icon);
        set(places.Class + @"\Application", "ApplicationCompany", "CyberStar Development Team");
        set(places.Class + @"\shell\open\command", "", open + " -link \"%1\"");
        set(places.Client, "", Places.Name);
        set(places.Client + @"\DefaultIcon", "", icon);
        set(places.Client + @"\shell\open\command", "", open);
        var can = places.Client + @"\Capabilities";
        set(can, "ApplicationName", Places.Name);
        set(can, "ApplicationDescription", "NetSurfer Browser, the Greek browser of 1999, rebuilt on Chromium.");
        set(can, "ApplicationIcon", icon);
        set(can + @"\StartMenu", "StartMenuInternet", "NetSurfer4");
        foreach (var s in new[] { "http", "https" }) set(can + @"\URLAssociations", s, Places.ProgId);
        foreach (var s in new[] { ".htm", ".html", ".shtml", ".xht", ".xhtml" }) set(can + @"\FileAssociations", s, Places.ProgId);
        set(places.Registered, Places.Name, can);
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    static extern void SHChangeNotify(int what, uint flags, IntPtr one, IntPtr two);

    /// <summary>Writes beside the old file first, so that a full disk leaves the old one working.</summary>
    static void Unpack(string name, string to, Action<int> progress)
    {
        var part = to + ".new";
        try
        {
            using (var from = Program.Packed(name))
            using (var file = File.Create(part))
            {
                var buffer = new byte[1 << 20];
                int n;
                while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                {
                    file.Write(buffer, 0, n);
                    progress((int)(100 * from.Position / from.Length));
                }
            }
            if (File.Exists(to)) File.Replace(part, to, null); else File.Move(part, to);
        }
        finally { File.Delete(part); }
    }

    public static void Remove(Places places)
    {
        foreach (var f in new[] { places.Program, places.License, places.BrowserLink, places.ProfileLink, places.DesktopLink }) if (File.Exists(f)) File.Delete(f);
        // Only if it is empty: a folder with anything of the user in it stays.
        if (Directory.Exists(places.StartMenu) && !Directory.EnumerateFileSystemEntries(places.StartMenu).Any()) Directory.Delete(places.StartMenu);
        places.Forget();
        places.DeleteKey();
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>A running program can't delete itself, so the command processor of Windows does it a moment later.</summary>
    public static void RemoveMyself(Places places)
    {
        if (!string.Equals(Application.ExecutablePath, places.Uninstaller, StringComparison.OrdinalIgnoreCase)) return;
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /c \"\"" + Path.Combine(Environment.SystemDirectory, "ping.exe") + "\" 127.0.0.1 -n 3 >nul & del \"" + places.Uninstaller + "\" & rd \"" + places.Folder + "\"\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory });
    }

    static void Shortcut(string link, string target, string arguments)
    {
        var s = (IShellLinkW)new ShellLink();
        s.SetPath(target);
        s.SetArguments(arguments);
        s.SetWorkingDirectory(Path.GetDirectoryName(target));
        s.SetIconLocation(target, 0);
        ((IPersistFile)s).Save(link, true);
        Marshal.ReleaseComObject(s);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}

sealed class SetupForm : Form
{
    readonly Places _places;
    readonly bool _update;
    readonly Label _title = new Label(), _text = new Label();
    readonly CheckBox _check = new CheckBox { Checked = true, AutoSize = true };
    readonly ProgressBar _bar = new ProgressBar { Visible = false };
    readonly Button _go = new Button(), _cancel = new Button();
    bool _busy;
    public bool Succeeded;

    public SetupForm(Places places, bool update)
    {
        _places = places;
        _update = update;
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None; // U does it
        Font = new Font("Segoe UI", 9.75f);
        Text = global::Text.Title;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        ClientSize = new Size(U(560), U(320));

        var logo = new PictureBox { Image = Image.FromStream(Program.Packed("logo.png")), SizeMode = PictureBoxSizeMode.Zoom, Bounds = Box(20, 40, 150, 170) };
        _title.Bounds = Box(190, 28, 360, 34);
        _title.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
        _title.ForeColor = Color.FromArgb(26, 58, 170);
        _text.Bounds = Box(192, 70, 348, 130);
        _check.Location = new Point(U(196), U(212));
        _bar.Bounds = Box(194, 100, 340, 20);
        var foot = new Panel { Bounds = Box(0, 262, 560, 58), BackColor = SystemColors.Control };
        _go.Bounds = Box(246, 13, 190, 32);
        _cancel.Bounds = Box(444, 13, 100, 32);
        foreach (var b in new[] { _go, _cancel }) b.UseVisualStyleBackColor = true;
        foot.Controls.AddRange(new Control[] { _go, _cancel });
        Controls.AddRange(new Control[] { _title, _text, _check, _bar, logo, foot });
        ResumeLayout(true);

        _title.Text = global::Text.Welcome;
        _text.Text = string.Format(global::Text.Intro, Program.Version);
        _check.Text = global::Text.Shortcut;
        _go.Text = global::Text.Install;
        _cancel.Text = global::Text.Cancel;
        _go.Click += delegate { if (Succeeded) Finish(); else Begin(); };
        _cancel.Click += delegate { Close(); };
        AcceptButton = _go;
        CancelButton = _cancel;
        FormClosing += (s, e) => e.Cancel = _busy;
        Shown += delegate { Activate(); if (_update) Begin(); };
    }

    static readonly float Scale96 = MeasureScale();
    static float MeasureScale() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96; }
    static int U(int n) { return (int)Math.Round(n * Scale96); }
    static Rectangle Box(int x, int y, int w, int h) { return new Rectangle(U(x), U(y), U(w), U(h)); }

    void Begin()
    {
        // An update was agreed to in NetSurfer, which is closing now.
        if (!_update && Work.Running(_places).Count > 0 && MessageBox.Show(this, global::Text.Running, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        // An update does not bring back a desktop shortcut that the user has deleted.
        bool desktop = _update ? File.Exists(_places.DesktopLink) : _check.Checked;
        _busy = true;
        _title.Text = Program.Online ? global::Text.Loading : global::Text.Working;
        _text.Text = "";
        _check.Visible = _go.Enabled = _cancel.Enabled = false;
        _bar.Visible = true;
        new Thread(delegate()
        {
            string problem = null;
            try
            {
                if (Program.Online)
                {
                    Work.Download(n => BeginInvoke((Action)delegate { _bar.Value = n; }));
                    BeginInvoke((Action)delegate { _title.Text = global::Text.Working; });
                }
                if (!Work.CloseRunning(_places)) throw new IOException(global::Text.StillRunning);
                Work.Install(_places, desktop, n => BeginInvoke((Action)delegate { _bar.Value = n; }));
            }
            catch (Exception e) { problem = e.Message; }
            BeginInvoke((Action)delegate { End(problem); });
        }) { IsBackground = true }.Start();
    }

    void End(string problem)
    {
        _busy = false;
        _bar.Visible = false;
        _bar.Value = 0;
        _go.Enabled = _cancel.Enabled = true;
        Succeeded = problem == null;
        _title.Text = Succeeded ? global::Text.Done : global::Text.Failed;
        _text.Text = Succeeded ? string.Format(global::Text.DoneText, Program.Version) : problem;
        if (Succeeded) { _go.Text = global::Text.Start; _cancel.Text = global::Text.Close; }
        else _check.Visible = !_update;
        if (Succeeded && _update) Finish();
    }

    /// <summary>Starts NetSurfer through Explorer, so that the browser does not run with the administrator rights of Setup.</summary>
    void Finish()
    {
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + _places.Program + "\"") { UseShellExecute = false });
        Close();
    }
}
