using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace NetSurfer;

/// <summary>
/// Closes the "Welcome to Microsoft Edge DevTools" tab, with which the engine's developer tools open the first time and after an update.
/// The tools remember that it is closed. Watches for the tools themselves, because "Inspect" in the menu of a page opens them without NetSurfer.
/// </summary>
static class DevTools
{
    static readonly HashSet<string> Seen = [];

    /// <summary>Waits until the tools have drawn their tabs, and gives the Welcome tab a moment to appear.</summary>
    const string CloseWelcome = """
        (async () => {
            const find = (root, id) => {
                for (const n of root.querySelectorAll('*')) {
                    if (n.id === id) return n;
                    const inside = n.shadowRoot && find(n.shadowRoot, id);
                    if (inside) return inside;
                }
            };
            for (let i = 0, ready = 0; i < 300 && ready < 40; i++) {
                const button = find(document, 'tab-welcome')?.querySelector('.close-button');
                if (button) { button.click(); return 'closed'; }
                if (find(document, 'tab-elements')) ready++;
                await new Promise(r => setTimeout(r, 50));
            }
            return 'none';
        })()
        """;

    public static async Task WatchAsync(CoreWebView2 core)
    {
        foreach (var name in new[] { "Target.targetCreated", "Target.targetInfoChanged" })
            core.GetDevToolsProtocolEventReceiver(name).DevToolsProtocolEventReceived += (_, e) => _ = LookAsync(core, e.ParameterObjectAsJson);
        await core.CallDevToolsProtocolMethodAsync("Target.setDiscoverTargets", """{"discover":true,"filter":[{}]}""");
    }

    static async Task LookAsync(CoreWebView2 core, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var info = doc.RootElement.GetProperty("targetInfo");
        var id = info.GetProperty("targetId").GetString()!;
        // Every tab gets the same news; the first one does the work.
        if (info.GetProperty("url").GetString()?.StartsWith("devtools://", StringComparison.Ordinal) != true || !Seen.Add(id)) return;
        try
        {
            using var attached = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Target.attachToTarget", JsonSerializer.Serialize(new { targetId = id, flatten = true })));
            var session = attached.RootElement.GetProperty("sessionId").GetString()!;
            await core.CallDevToolsProtocolMethodForSessionAsync(session, "Runtime.evaluate", JsonSerializer.Serialize(new { expression = CloseWelcome, awaitPromise = true }));
            await core.CallDevToolsProtocolMethodAsync("Target.detachFromTarget", JsonSerializer.Serialize(new { sessionId = session }));
        }
        // The tools or the tab were closed meanwhile.
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException) { }
    }
}
