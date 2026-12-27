// The event table of docs/native-prototype-v011.md, applied to one view before it loads anything.
// Everything is refused. There is no allow path for popups, permissions, downloads or the host.
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Ridge.Shell.Policy;

namespace Ridge.Shell;

internal static class BrowserRules
{
    // Added to every page the host serves. No script may open a connection: request interception
    // does not see a WebSocket, so refusing requests alone leaves that way out.
    private const string HostPolicy = "connect-src 'none'";

    /// <summary>
    /// The WPF control answers a page's window.close() by disposing itself and closing the window that
    /// holds it. That handler is private, so it is removed by name. A runtime package that no longer
    /// has it stops the start instead of running with the protection silently missing.
    /// </summary>
    public static void KeepOpenOnPageClose(WebView2 control)
    {
        // The handler belongs to a helper object that the control holds in a private field.
        const BindingFlags own = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var core = control.CoreWebView2;
        foreach (var field in control.GetType().GetFields(own))
        {
            var handler = field.FieldType.GetMethod("CoreWebView2_WindowCloseRequested", own);
            if (handler is null || field.GetValue(control) is not { } holder) continue;
            var before = Subscribers(core).Length;
            core.WindowCloseRequested -= handler.CreateDelegate<EventHandler<object>>(holder);
            // Removing a delegate that was never added does nothing and raises nothing. So check the
            // result: exactly one listener went, and nothing from the WPF assembly is left. A wrapper
            // or a capturing lambda compiles to a class in that assembly, so it is caught too.
            var wpf = typeof(WebView2).Assembly;
            var after = Subscribers(core);
            if (after.Length != before - 1 || after.Any(d => d.Target?.GetType().Assembly == wpf || d.Method.DeclaringType?.Assembly == wpf))
                throw new InvalidOperationException("The control's window.close() handler could not be removed.");
            return;
        }
        throw new InvalidOperationException("The control's window.close() handler was not found.");
    }

    /// <summary>
    /// Who listens for a page's window.close(). The engine wrapper keeps them in a private field; if it
    /// is not there, nothing can be confirmed and the start stops.
    /// </summary>
    private static Delegate[] Subscribers(CoreWebView2 core)
    {
        var list = typeof(CoreWebView2).GetField("privateWindowCloseRequested", BindingFlags.Instance | BindingFlags.NonPublic);
        if (list is null || !typeof(Delegate).IsAssignableFrom(list.FieldType))
            throw new InvalidOperationException("The engine's window.close() listeners cannot be inspected.");
        return (list.GetValue(core) as Delegate)?.GetInvocationList() ?? [];
    }

    public static void Apply(
        CoreWebView2 view, TabGate gate, string fixtureRoot, bool loopbackForTests, Action<Denied> denied,
        Action<Denied> repeated, Action changed, Action<CoreWebView2ProcessFailedKind> failed)
    {
        var settings = view.Settings;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        // SmartScreen (IsReputationCheckingRequired) stays at its default, which is on.

        var refusedNavigation = new RefusedNavigation();
        view.NavigationStarting += (_, e) =>
        {
            if (!gate.Starting(e.NavigationId, e.Uri))
            {
                e.Cancel = true;
                refusedNavigation.Refused(e.Uri);
                denied(Denied.Navigation);
            }
            changed();
        };
        view.NavigationCompleted += (_, e) =>
        {
            gate.Completed(e.NavigationId, e.IsSuccess, view.Source);
            changed();
        };
        view.SourceChanged += (_, _) =>
        {
            gate.SourceChanged(view.Source);
            changed();
        };
        // The fixtures have no frames, so no frame may go anywhere.
        view.FrameNavigationStarting += (_, e) => { e.Cancel = true; denied(Denied.FrameNavigation); };
        view.NewWindowRequested += (_, e) => { e.Handled = true; denied(Denied.Popup); };
        view.PermissionRequested += (_, e) =>
        {
            e.State = CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false;
            e.Handled = true;
            denied(Denied.Permission);
        };
        view.ServerCertificateErrorDetected += (_, e) =>
        {
            e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
            denied(Denied.Certificate);
        };
        view.LaunchingExternalUriScheme += (_, e) => { e.Cancel = true; denied(Denied.ExternalScheme); };
        view.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; denied(Denied.Download); };
        view.BasicAuthenticationRequested += (_, e) => { e.Cancel = true; denied(Denied.BasicAuthentication); };
        view.ClientCertificateRequested += (_, e) =>
        {
            e.Cancel = true;
            e.Handled = true;
            denied(Denied.ClientCertificate);
        };
        // With default dialogs off, not accepting the dialog dismisses it.
        view.ScriptDialogOpening += (_, _) => denied(Denied.ScriptDialog);
        // The window is never resized for a page, so the origin line cannot be covered.
        view.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (view.ContainsFullScreenElement) denied(Denied.Fullscreen);
        };
        view.ScreenCaptureStarting += (_, e) => { e.Cancel = true; e.Handled = true; denied(Denied.ScreenCapture); };
        view.SaveAsUIShowing += (_, e) => { e.Cancel = true; denied(Denied.SaveAs); };
        view.WindowCloseRequested += (_, _) => denied(Denied.WindowClose);
        view.ProcessFailed += (_, e) => failed(e.ProcessFailedKind);

        // Every request passes here. Fixture files are answered from disk; nothing else is allowed.
        view.AddWebResourceRequestedFilter(
            "*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        view.WebResourceRequested += (_, e) =>
        {
            var uri = e.Request.Uri;
            switch (Serving.Decide(gate.Tab, uri, loopbackForTests))
            {
                case Serve.Packaged:
                    e.Response = Packaged(view.Environment, gate.Tab, fixtureRoot, uri);
                    break;
                case Serve.PassThrough:
                    break; // the live harness's own loopback servers only
                default:
                    e.Response = view.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                    if (refusedNavigation.IsOwnRequest(uri)) repeated(Denied.Resource);
                    else denied(Denied.Resource);
                    break;
            }
        };
    }

    private static CoreWebView2WebResourceResponse Packaged(
        CoreWebView2Environment environment, FixtureTab tab, string fixtureRoot, string uri)
    {
        // `uri` is one of the tab's exact destinations, so its last segment is a fixed file name.
        var name = uri[(uri.LastIndexOf('/') + 1)..];
        var type = name.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "text/html";
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(fixtureRoot, Fixtures.Folder(tab), name));
            var headers = new StringBuilder($"Content-Type: {type}; charset=utf-8\r\n")
                .Append("Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n")
                .Append("Content-Security-Policy: ").Append(HostPolicy);
            return environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK", headers.ToString());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return environment.CreateWebResourceResponse(null, 404, "Missing", "");
        }
    }
}
