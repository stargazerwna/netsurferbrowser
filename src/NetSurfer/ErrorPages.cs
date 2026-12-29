using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using NetSurfer.Core;

namespace NetSurfer;

/// <summary>
/// Puts NetSurfer's own page in place of the engine's page for failed addresses, in one view. The address stays that of the page that failed,
/// so Reload and Back work. Warnings about dangerous sites and bad certificates are other pages, and those stay as the engine made them.
/// </summary>
sealed class ErrorPages
{
    /// <summary>The engine's page for a failed address has an element "content"; its warnings have an id on the body. Holds with scripts turned off too.</summary>
    const string IsPlainError = "(document.getElementById('content') && !document.body.id)";

    /// <summary>
    /// Runs before the engine's page is drawn, so that it does not flash by. Anything but a plain error shows itself at once.
    /// The page has no elements yet at that time, so only a style sheet on the document can hide it.
    /// </summary>
    const string HideScript = $$"""
        if (location.protocol === 'chrome-error:' && window === top) {
            const show = () => { document.adoptedStyleSheets = []; };
            const hidden = new CSSStyleSheet();
            hidden.replaceSync('html { visibility: hidden !important; }');
            document.adoptedStyleSheets = [hidden];
            document.addEventListener('DOMContentLoaded', () => { if (!{{IsPlainError}}) show(); });
            setTimeout(show, 10000); // only if NetSurfer never answers
        }
        """;

    readonly NsApp _app;
    readonly CoreWebView2 _core;
    ulong _failed, _latest;
    /// <summary>The page to show if a second try is stopped, while the waiting page stands there.</summary>
    string? _ifStopped;

    ErrorPages(NsApp app, CoreWebView2 core)
    {
        (_app, _core) = (app, core);
        core.NavigationStarting += (_, e) => _latest = e.NavigationId;
        core.ContentLoading += (_, e) =>
        {
            _ifStopped = null;
            Showing = e.IsErrorPage;
            if (e.IsErrorPage) _failed = e.NavigationId;
        };
    }

    public static async Task<ErrorPages> StartAsync(NsApp app, CoreWebView2 core)
    {
        await core.AddScriptToExecuteOnDocumentCreatedAsync(HideScript);
        return new ErrorPages(app, core);
    }

    /// <summary>True while the view shows an error page.</summary>
    public bool Showing { get; private set; }

    /// <summary>Call when a navigation has completed.</summary>
    public void Handle(CoreWebView2NavigationCompletedEventArgs e)
    {
        // A download or a stopped page also ends without success, but leaves the old page where it is.
        if (e.IsSuccess || !Showing) return;
        if (e.NavigationId == _failed) _ = Show(PageFor(e));
        else if (_ifStopped is { } page && e.NavigationId == _latest) { _ifStopped = null; _ = Show(page); }
    }

    /// <summary>
    /// Call in place of Handle when another address is tried next, which can take long. Shows that NetSurfer is still trying.
    /// False when something else was opened meanwhile.
    /// </summary>
    public async Task<bool> WaitAsync(CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!Showing || e.NavigationId != _failed) return true;
        _ifStopped = PageFor(e);
        await Show(Inline(_app.Pages.WaitingPage(_core.Source)));
        return _latest == e.NavigationId;
    }

    string PageFor(CoreWebView2NavigationCompletedEventArgs e)
    {
        var error = e.WebErrorStatus switch
        {
            CoreWebView2WebErrorStatus.HostNameNotResolved => LoadError.NoSuchSite,
            CoreWebView2WebErrorStatus.Disconnected => LoadError.Offline,
            CoreWebView2WebErrorStatus.Timeout => LoadError.Timeout,
            CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ServerUnreachable
                or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset => LoadError.NoConnection,
            _ => LoadError.Other,
        };
        return Inline(_app.Pages.ErrorPage(_core.Source, error, e.HttpStatusCode));
    }

    async Task Show(string html)
    {
        try { await _core.ExecuteScriptAsync($$"""
            if (location.protocol === 'chrome-error:') {
                const plain = {{IsPlainError}};
                if (plain) { document.open(); document.write({{JsonSerializer.Serialize(html)}}); document.close(); }
                document.adoptedStyleSheets = [];
            }
            """); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { } // the view was closed
    }

    /// <summary>An error page has no right to NetSurfer's pictures, so they go inside it.</summary>
    string Inline(string html)
    {
        foreach (var name in new[] { "netsurfer.webp", "marble-light.png" })
            if (html.Contains("/asset/" + name) && _app.Skin.PageAsset(name) is { } bytes)
                html = html.Replace("/asset/" + name, $"data:image/{Path.GetExtension(name)[1..]};base64,{Convert.ToBase64String(bytes)}");
        return html;
    }
}
