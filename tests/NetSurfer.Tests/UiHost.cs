using System.Drawing;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;

namespace NetSurfer.Tests;

/// <summary>One window thread, one profile in a temporary folder and a small web server, shared by the window tests.</summary>
public class UiHost : IDisposable
{
    readonly Thread _thread;
    readonly HttpListener _http = new();
    readonly string _shots = Environment.GetEnvironmentVariable("NETSURFER_SHOTS") ?? "";
    SynchronizationContext _ui = null!;
    Exception? _error;
    internal NsApp App = null!;
    public string Folder { get; } = Directory.CreateTempSubdirectory("nsui").FullName;
    public string Site { get; }
    public string? LastAgent { get; private set; }
    public List<(string Path, string Agent)> Agents { get; } = [];
    public List<string> Requests { get; } = [];

    /// <summary>The first tests were written for the bars of version 3.</summary>
    public UiHost() : this("Grey NS marble") { }

    protected UiHost(string theme)
    {
        File.WriteAllText(Path.Combine(Folder, "settings.json"), JsonSerializer.Serialize(new Settings { Theme = theme }));
        int port = FreePort();
        Site = $"http://localhost:{port}/";
        _http.Prefixes.Add(Site);
        _http.Start();
        _ = ServeAsync();
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.ThreadException += (_, e) => _error ??= e.Exception;
            SynchronizationContext.SetSynchronizationContext(_ui = new WindowsFormsSynchronizationContext());
            App = new NsApp(Folder, "Test");
            _ui.Post(_ => ready.Set(), null);
            Application.Run();
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    public static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; } finally { l.Stop(); }
    }

    internal static readonly Dictionary<string, string> Site_ = new()
    {
        ["/one"] = "<title>Page One</title><h1>One</h1><img id=i src=/pic.png><p><a id=a href=/two>two</a>",
        ["/two"] = "<title>Page Two</title><h1>Two</h1>",
        ["/nic"] = "<title>Nic</title><a id=to href='nic:surf.to(SITEtwo)'>go</a> <a id=shell href='nic:surf.shell(calc.exe)'>shell</a>",
        ["/nicauto"] = "<title>NicAuto</title><script>onload=()=>{location.href='nic:surf.to(SITEtwo)'}</script>",
        ["/popup"] = "<title>Popup</title><a id=p href=# onclick=\"w=window.open('/child');return false\">open</a><script>open('/two')</script>",
        ["/child"] = "<title>Child</title><script>opener.document.title='Child was here'</script>",
        ["/edit"] = "<title>Edit</title><input id=t value='some text'>",
        ["/workers"] = "<title>Workers</title><script>new SharedWorker('/shared.js');navigator.serviceWorker.register('/sw.js')</script>",
        ["/shared.js"] = "fetch('/seen-shared?'+encodeURIComponent(navigator.userAgent))",
        ["/sw.js"] = "self.oninstall=e=>e.waitUntil(fetch('/seen-sw?'+encodeURIComponent(navigator.userAgent)))",
        ["/together"] = "<title>wait</title><script>const w=new SharedWorker('/together.js');w.port.onmessage=e=>document.title=e.data</script>",
        ["/together.js"] = "let n=0;onconnect=e=>e.ports[0].postMessage('page '+ ++n)",
        ["/script"] = "<title>Off</title><script>document.title='On'</script>",
    };

    async Task ServeAsync()
    {
        while (_http.IsListening)
        {
            HttpListenerContext c;
            try { c = await _http.GetContextAsync().ConfigureAwait(false); } catch (Exception) { return; }
            var path = c.Request.Url!.AbsolutePath;
            lock (Requests) Requests.Add(path.StartsWith("/seen-") ? path + Uri.UnescapeDataString(c.Request.Url.Query) : path);
            LastAgent = c.Request.UserAgent;
            lock (Agents) Agents.Add((path, LastAgent ?? ""));
            byte[] body = [];
            if (path == "/file") { c.Response.Headers["Content-Disposition"] = "attachment; filename=nstest.bin"; body = [1, 2, 3]; }
            else if (path is "/pic.png" or "/favicon.ico")
            {
                using var b = new Bitmap(16, 16);
                using (var g = Graphics.FromImage(b)) g.Clear(Color.Red);
                using var m = new MemoryStream();
                b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
                body = m.ToArray();
                c.Response.ContentType = "image/png";
            }
            else if (Site_.TryGetValue(path, out var html))
            {
                bool js = path.EndsWith(".js");
                body = Encoding.UTF8.GetBytes((js ? "" : "<!doctype html>") + html.Replace("SITE", Site));
                c.Response.ContentType = js ? "text/javascript" : "text/html; charset=utf-8";
            }
            else c.Response.StatusCode = 404;
            c.Response.Headers["Cache-Control"] = "no-store";
            try { await c.Response.OutputStream.WriteAsync(body).ConfigureAwait(false); c.Response.Close(); } catch (Exception) { }
        }
    }

    /// <summary>Runs on the window thread and gives errors back to the test.</summary>
    public Task Run(Func<Task> work)
    {
        var done = new TaskCompletionSource();
        _ui.Post(async _ =>
        {
            _error = null;
            Exception? failure = null;
            try { await work().WaitAsync(TimeSpan.FromSeconds(80)); }
            catch (Exception e) { failure = e; }
            // An error in an event handler explains more than the wait that failed because of it.
            if ((_error ?? failure) is { } x) done.SetException(new Exception(x.Message, x)); else done.SetResult();
            _error = null;
            foreach (var w in App.Windows.ToList()) w.Close();
        }, null);
        return done.Task;
    }

    public static async Task Until(Func<bool> ok, string what, int ms = 12000)
    {
        for (var t = Environment.TickCount64; !ok();)
        {
            if (Environment.TickCount64 - t > ms) throw new TimeoutException("Waited too long for: " + what);
            await Task.Delay(30);
        }
    }

    internal async Task<MainForm> Open(string url, bool isPrivate = false)
    {
        var w = App.NewWindow(isPrivate, url);
        await Loaded(w);
        return w;
    }

    internal static async Task Loaded(MainForm w, string? urlEnd = null)
    {
        await Until(() => w.ActiveTab is { Busy: false, Core: not null } t && t.Core.Source != "about:blank" && (urlEnd == null || t.Url.EndsWith(urlEnd)),
            $"{urlEnd ?? "page"} to load (is at {w.ActiveTab?.Url}, busy {w.ActiveTab?.Busy})");
    }

    internal static async Task<string> Js(CoreWebView2 core, string code) =>
        JsonDocument.Parse(await core.ExecuteScriptAsync(code)).RootElement.ToString();

    /// <summary>A real mouse click through the engine, so that it counts as the user's.</summary>
    internal static async Task Click(CoreWebView2 core, string selector)
    {
        var p = JsonDocument.Parse(await core.ExecuteScriptAsync(
            $"(()=>{{const r=document.querySelector({JsonSerializer.Serialize(selector)}).getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]}})()")).RootElement;
        foreach (var type in new[] { "mousePressed", "mouseReleased" })
            await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                $$"""{"type":"{{type}}","x":{{p[0].GetRawText()}},"y":{{p[1].GetRawText()}},"button":"left","clickCount":1}""");
    }

    public async Task Shot(Form f, string name)
    {
        if (_shots.Length == 0) return;
        await Task.Delay(500);
        f.Refresh();
        using var b = new Bitmap(f.Width, f.Height);
        using (var g = Graphics.FromImage(b))
        {
            var dc = g.GetHdc();
            PrintWindow(f.Handle, dc, 2);
            g.ReleaseHdc(dc);
        }
        b.Save(Path.Combine(_shots, name + ".png"));
    }

    /// <summary>Finds an open message box of this process, returns its text and closes it.</summary>
    public static async Task<string> AnswerBox(int button = 0)
    {
        nint box = 0;
        await Until(() => (box = FindBox()) != 0, "a message box");
        var text = new StringBuilder(1000);
        GetWindowText(GetDlgItem(box, 0xFFFF), text, 1000);
        if (button == 0) PostMessage(box, 0x10, 0, 0); else PostMessage(box, 0x111, button, 0);
        await Until(() => FindBox() == 0, "the message box to close");
        return text.ToString();
    }

    /// <summary>The visible popup windows that belong to a program, for example the menu that the engine draws itself.</summary>
    public static List<string> PopupsOf(uint process)
    {
        var found = new List<string>();
        nint h = 0;
        while ((h = FindWindowEx(0, h, null, null)) != 0)
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid != process || !IsWindowVisible(h)) continue;
            GetWindowRect(h, out var r);
            if (r.Right - r.Left > 40 && r.Bottom - r.Top > 40) found.Add($"{r.Right - r.Left}x{r.Bottom - r.Top}");
        }
        return found;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool GetWindowRect(nint h, out Rect r);

    /// <summary>Gives a window the same messages as a right-click of the mouse. The real mouse does not move.</summary>
    public static void RightClick(nint window, int x, int y)
    {
        nint at = (y << 16) | (x & 0xFFFF);
        PostMessage(window, 0x200, 0, at);
        PostMessage(window, 0x204, 2, at);
        PostMessage(window, 0x205, 0, at);
    }

    public static void AskForMenu(nint window) => PostMessage(window, 0x7B, window, -1);

    /// <summary>Raises the MouseDown event only.</summary>
    public static void RightButtonDown(Control c, int x, int y) =>
        typeof(Control).GetMethod("OnMouseDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(c, [new MouseEventArgs(MouseButtons.Right, 1, x, y, 0)]);

    public static void MiddleClick(nint window, int x, int y)
    {
        nint at = (y << 16) | (x & 0xFFFF);
        PostMessage(window, 0x200, 0, at);
        PostMessage(window, 0x207, 0x10, at);
        PostMessage(window, 0x208, 0, at);
    }

    public static nint EditBoxOf(ComboBox box) => FindWindowEx(box.Handle, 0, "Edit", null);
    static nint SystemMenu()
    {
        nint h = 0;
        while ((h = FindWindowEx(0, h, "#32768", null)) != 0)
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid == Environment.ProcessId && IsWindowVisible(h)) return h;
        }
        return 0;
    }
    public static bool SystemMenuOpen() => SystemMenu() != 0;
    [DllImport("user32")] static extern bool EndMenu();
    public static void CloseSystemMenu() => EndMenu();

    static readonly string ShotFolder = Environment.GetEnvironmentVariable("NETSURFER_SHOTS") ?? "";
    public static async Task PictureOf(Control c, string name)
    {
        if (ShotFolder.Length == 0) return;
        await Task.Delay(300);
        using var b = new Bitmap(c.Width, c.Height);
        c.DrawToBitmap(b, new Rectangle(Point.Empty, c.Size));
        b.Save(Path.Combine(ShotFolder, name + ".png"));
    }

    /// <summary>The window inside a page view that gets the mouse.</summary>
    public static nint PageWindow(Control view)
    {
        nint result = 0;
        EnumChildWindows(view.Handle, (h, _) =>
        {
            var name = new StringBuilder(100);
            GetClassName(h, name, 100);
            if (name.ToString() == "Chrome_RenderWidgetHostHWND") result = h;
            return result == 0;
        }, 0);
        return result;
    }

    delegate bool EnumProc(nint h, nint l);
    [DllImport("user32")] static extern bool EnumChildWindows(nint h, EnumProc f, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(nint h, StringBuilder s, int max);

    static nint FindBox()
    {
        nint h = 0;
        while ((h = FindWindowEx(0, h, "#32770", null)) != 0)
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid == Environment.ProcessId && IsWindowVisible(h)) return h;
        }
        return 0;
    }

    [DllImport("user32")] static extern bool PrintWindow(nint h, nint dc, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string? cls, string? title);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern nint GetDlgItem(nint h, int id);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder s, int max);
    [DllImport("user32")] static extern bool PostMessage(nint h, uint m, nint w, nint l);

    public void Dispose()
    {
        _ui.Post(_ => Application.ExitThread(), null);
        _thread.Join(5000);
        _http.Stop();
        for (int i = 0; i < 20; i++)
        {
            try { Directory.Delete(Folder, true); break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(250); }
        }
    }
}
