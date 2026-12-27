using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Ridge.Profiles;

namespace Ridge.Profiles.Live;

/// <summary>Made-up values, different for every session and every kind of storage, so each can be searched for.</summary>
internal sealed record Marks(string Who, string CookieName, string Cookie, string Local, string Indexed)
{
    public static Marks For(string who) => new(who, "c" + Random(), Random(), Random(), Random());

    private static string Random() => Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    /// <summary>What a page that sees these values, and no others, reports.</summary>
    public string Seen => $"{CookieName}={Cookie}|ridge|{Local}|{Indexed}";
}

/// <summary>One WebView2 environment on one session's folder, with one view that has no window.</summary>
internal sealed class Engine
{
    /// <summary>The same address in every profile: with different ones, separate storage would prove nothing.</summary>
    private const string Page = "https://ridge-profile-check.example/";

    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan StepLimit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(10);

    private static readonly IntPtr MessageOnly = -3;

    private readonly CoreWebView2Environment environment;
    private readonly CoreWebView2Controller controller;
    private readonly TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool closing;

    private Engine(CoreWebView2Environment environment, CoreWebView2Controller controller)
    {
        (this.environment, this.controller) = (environment, controller);
        ProcessId = (int)controller.CoreWebView2.BrowserProcessId;
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
    }

    public int ProcessId { get; }

    public bool Running
    {
        get
        {
            try { using var process = Process.GetProcessById(ProcessId); return !process.HasExited; }
            catch (ArgumentException) { return false; }
        }
    }

    public static async Task<Engine> Open(BrowserSession session)
    {
        var environment = await CoreWebView2Environment.CreateAsync(null, session.BrowserData, new CoreWebView2EnvironmentOptions
        {
            AllowSingleSignOnUsingOSPrimaryAccount = false,
            AreBrowserExtensionsEnabled = false,
            ExclusiveUserDataFolderAccess = true,
        }).WaitAsync(StartLimit);
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(environment.UserDataFolder));
        var expected = Path.GetFullPath(session.BrowserData);
        if (!new[] { expected, Path.Combine(expected, "EBWebView") }.Contains(folder, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("the engine chose another data folder");

        var controller = await environment.CreateCoreWebView2ControllerAsync(MessageOnly).WaitAsync(StartLimit);
        var engine = new Engine(environment, controller);
        var view = controller.CoreWebView2;
        view.Settings.AreDevToolsEnabled = false;
        view.Settings.AreHostObjectsAllowed = false;
        view.Settings.IsWebMessageEnabled = false;
        view.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
        view.NewWindowRequested += (_, e) => e.Handled = true;
        view.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
        view.PermissionRequested += (_, e) => { e.State = CoreWebView2PermissionState.Deny; e.Handled = true; };
        // Every request is answered here, so none needs a network or a listening port.
        view.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        view.WebResourceRequested += (_, e) => e.Response = e.Request.Uri == Page
            ? environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes("<!doctype html><title>check</title>")), 200, "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'")
            : environment.CreateWebResourceResponse(null, 403, "Blocked", "");

        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        view.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
        view.Navigate(Page);
        if (!await loaded.Task.WaitAsync(StartLimit) || view.Source != Page) throw new InvalidOperationException("the page did not load");
        return engine;
    }

    /// <summary>Starts closing and does not wait. Safe to call again.</summary>
    public void BeginClose()
    {
        if (closing) return;
        closing = true;
        controller.Close();
    }

    /// <summary>What a shell gives as closeViews: true only when the browser process has gone.</summary>
    public async Task<bool> Stop()
    {
        BeginClose();
        await Task.WhenAny(exited.Task, Task.Delay(ExitLimit));
        return exited.Task.IsCompleted;
    }

    private const string Database = """
        const db = await new Promise((yes, no) => {
          const r = indexedDB.open('ridge', 1);
          r.onupgradeneeded = () => r.result.createObjectStore('s');
          r.onsuccess = () => yes(r.result); r.onerror = () => no(r.error);
        });
        """;

    public Task Write(Marks m) => Run($$"""
        (async () => {
          document.cookie = '{{m.CookieName}}={{m.Cookie}}; max-age=86400; path=/; secure; samesite=strict';
          localStorage.setItem('ridge', '{{m.Local}}');
          {{Database}}
          await new Promise((yes, no) => {
            const t = db.transaction('s', 'readwrite', { durability: 'strict' });
            t.objectStore('s').put('{{m.Indexed}}', 'ridge');
            t.oncomplete = yes; t.onerror = () => no(t.error);
          });
          db.close();
          return 'written';
        })()
        """);

    /// <summary>All cookies, all of localStorage and every IndexedDB row of the page. Empty when there is nothing.</summary>
    public Task<string> Read() => Run($$"""
        (async () => {
          {{Database}}
          const rows = await new Promise((yes, no) => {
            const r = db.transaction('s').objectStore('s').getAll();
            r.onsuccess = () => yes(r.result); r.onerror = () => no(r.error);
          });
          db.close();
          return [document.cookie, ...Object.entries(localStorage).flat(), ...rows].join('|');
        })()
        """);

    private async Task<string> Run(string script)
    {
        var answer = await controller.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
            JsonSerializer.Serialize(new { expression = script, awaitPromise = true, returnByValue = true })).WaitAsync(StepLimit);
        using var json = JsonDocument.Parse(answer);
        if (json.RootElement.TryGetProperty("exceptionDetails", out _)
            || !json.RootElement.GetProperty("result").TryGetProperty("value", out var value) || value.GetString() is not { } text)
            throw new InvalidOperationException("the page's script failed");
        return text;
    }
}
