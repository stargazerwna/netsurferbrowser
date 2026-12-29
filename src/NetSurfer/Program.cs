using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;

namespace NetSurfer;

static class Program
{
    const string RuntimeUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var cmd = CommandLine.Parse(args);
        var root = Path.GetFullPath(cmd.DataFolder
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetSurfer"));

        var profile = cmd.Profile ?? "Default";
        if (cmd.ChooseProfile)
        {
            if (ProfileForm.Choose(Path.Combine(root, "Profiles")) is not { } chosen) return;
            profile = chosen;
        }
        var folder = Path.Combine(root, "Profiles", profile);

        // One process per profile, so two processes never write the same files.
        var id = "NetSurfer-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..24];
        using var mutex = new Mutex(true, @"Local\" + id, out bool first);
        if (!first)
        {
            Forward(id, cmd);
            return;
        }

        if (!EngineInstalled())
        {
            var lang = new Lang(Settings.Load(Path.Combine(folder, "settings.json")).Language);
            if (MessageBox.Show(lang["x.engineMissing"], "NetSurfer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RuntimeUrl) { UseShellExecute = true });
            return;
        }

        var app = new NsApp(folder, profile);
        app.OpenFirstWindow(cmd);
        app.Updates.StartAutomatic();
        using var stop = new CancellationTokenSource();
        _ = Listen(id, app, SynchronizationContext.Current!, stop.Token);
        Application.Run(app);
        stop.Cancel();
        app.SaveAll();
        app.Extensions.Dispose();
    }

    static bool EngineInstalled()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch (WebView2RuntimeNotFoundException) { return false; }
    }

    static void Forward(string id, CommandLine cmd)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", id, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            using var w = new StreamWriter(pipe);
            w.WriteLine(cmd.Private ? "private" : "normal");
            w.WriteLine((cmd.Url ?? "").ReplaceLineEndings(""));
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(e.Message, "NetSurfer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    static async Task Listen(string id, NsApp app, SynchronizationContext ui, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(id, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var r = new StreamReader(pipe);
                bool priv = await r.ReadLineAsync(stop).ConfigureAwait(false) == "private";
                var url = await r.ReadLineAsync(stop).ConfigureAwait(false);
                ui.Post(_ => app.OpenFromOutside(url, priv), null);
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { await Task.Delay(200, CancellationToken.None).ConfigureAwait(false); }
        }
    }
}
