using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>AutoUpdate, as NetSurfer III had it in the CyberStar menu: looks on the web site for a newer version and runs its installer.</summary>
sealed class Updates(NsApp app)
{
    public static readonly Version Current = Assembly.GetExecutingAssembly().GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new();
    // NetSurfer's own text would tell the site nothing that a visit doesn't, but the check needs no more than the name.
    static readonly HttpClient Http = MakeClient();
    static HttpClient MakeClient()
    {
        var c = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(20), MaxResponseContentBufferSize = 64 * 1024 }; // the limit is for the small files, not for the installer
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"NSBR/{NsApp.Version}");
        return c;
    }

    internal string Address = UpdateInfo.Address, LinksAddress = StartLinks.Address;
    /// <summary>For tests: answers the question and takes the installer.</summary>
    internal Func<UpdateInfo, bool>? Answer;
    internal Action<string>? Run;
    bool _busy;

    /// <summary>Called once after the start. Looks at most once a day, and once a week after "Later".</summary>
    public async void StartAutomatic()
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (app.Settings.CheckForUpdates && DateTime.UtcNow >= app.Settings.NextUpdateCheck) await CheckAsync(false);
    }

    /// <summary>Speaks only when there is something new, unless the user asked.</summary>
    public async Task CheckAsync(bool asked)
    {
        if (_busy) return;
        _busy = true;
        var l = app.Lang;
        try
        {
            app.Settings.NextUpdateCheck = DateTime.UtcNow.AddDays(1);
            if (app.Settings.CheckForUpdates) await ReadLinksAsync();
            UpdateInfo info;
            using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20))) info = UpdateInfo.Parse(await Http.GetStringAsync(Address, stop.Token), Address);
            if (info.Version <= Current)
            {
                if (asked) Say(string.Format(l["x.upd.none"], Current), MessageBoxIcon.Information);
                return;
            }
            if (!Ask(info)) { app.Settings.NextUpdateCheck = DateTime.UtcNow.AddDays(7); return; }
            if (await DownloadAsync(info) is not { } file) return;
            if (Run != null) { Run(file); return; }
            Process.Start(new ProcessStartInfo(file, "/update") { UseShellExecute = true });
            app.ExitAll();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or FormatException or OperationCanceledException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (asked) Say($"{l["x.upd.failed"]}\n\n{e.Message}", MessageBoxIcon.Warning);
        }
        finally { _busy = false; }
    }

    /// <summary>The links of the start page come along with the daily check, so that opening the start page itself asks the site for nothing.</summary>
    async Task ReadLinksAsync()
    {
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            app.SetOwnLinks(await Http.GetStringAsync(LinksAddress, stop.Token));
        }
        catch (Exception e) when (e is HttpRequestException or IOException or FormatException or OperationCanceledException or UnauthorizedAccessException) { }
    }

    IWin32Window? Owner => app.LastWindow ?? app.Windows.LastOrDefault();
    void Say(string text, MessageBoxIcon icon) => MessageBox.Show(Owner, text, "NetSurfer - AutoUpdate", MessageBoxButtons.OK, icon);

    bool Ask(UpdateInfo info)
    {
        if (Answer != null) return Answer(info);
        if (app.Windows.Count == 0) return false;
        var yes = new TaskDialogButton(app.Lang["x.upd.now"]);
        var page = new TaskDialogPage
        {
            Caption = "NetSurfer - AutoUpdate", Icon = TaskDialogIcon.Information, AllowCancel = true,
            Heading = string.Format(app.Lang["x.upd.new"], info.Version), Text = string.Format(app.Lang["x.upd.ask"], Current),
            Buttons = { yes, new TaskDialogButton(app.Lang["x.upd.later"]) },
        };
        return TaskDialog.ShowDialog(Owner!, page) == yes;
    }

    /// <summary>Returns null when the user cancels.</summary>
    async Task<string?> DownloadAsync(UpdateInfo info)
    {
        using var stop = new CancellationTokenSource();
        var cancel = new TaskDialogButton(app.Lang["x.cancel"]);
        var page = new TaskDialogPage { Caption = "NetSurfer - AutoUpdate", Heading = app.Lang["x.upd.loading"], ProgressBar = new TaskDialogProgressBar(0), Buttons = { cancel }, AllowCancel = true };
        var shown = new TaskCompletionSource();
        page.Created += (_, _) => shown.TrySetResult();
        bool finished = false;
        page.Destroyed += (_, _) => { if (!finished) stop.Cancel(); };
        if (Answer == null) { app.UiPost(() => TaskDialog.ShowDialog(Owner!, page)); await shown.Task; }
        var folder = Directory.CreateTempSubdirectory("NetSurfer").FullName;
        try
        {
            var file = Path.Combine(folder, "netsurfer4setup.exe");
            using (var r = await Http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, stop.Token))
            {
                r.EnsureSuccessStatusCode();
                long size = r.Content.Headers.ContentLength ?? 0, done = 0;
                using var from = await r.Content.ReadAsStreamAsync(stop.Token);
                using var to = File.Create(file);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[1 << 17];
                for (int n; (n = await from.ReadAsync(buffer, stop.Token)) > 0;)
                {
                    hash.AppendData(buffer, 0, n);
                    await to.WriteAsync(buffer.AsMemory(0, n), stop.Token);
                    done += n;
                    if (size > 0 && page.BoundDialog != null) page.ProgressBar!.Value = (int)Math.Min(100, 100 * done / size);
                }
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(info.Sha256, StringComparison.OrdinalIgnoreCase)) throw new FormatException(app.Lang["x.upd.damaged"]);
            }
            return file;
        }
        catch (Exception e)
        {
            try { Directory.Delete(folder, true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            if (e is OperationCanceledException && stop.IsCancellationRequested) return null;
            throw;
        }
        finally { finished = true; page.BoundDialog?.Close(); }
    }
}
