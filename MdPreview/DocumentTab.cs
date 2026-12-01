using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MdPreview;

sealed class DocumentTab : TabPage
{
    const string EditorUrl = "https://app.local/index.html";
    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    DocumentText? document;
    string label;
    string? imageUrl;
    string? pendingAnchor;
    bool ready;
    int editRevision;
    int savedRevision;

    public string FilePath { get; }
    public bool InitializationStarted { get; private set; }
    public bool Dirty => editRevision > savedRevision;
    public event Action<string, string?>? OpenFileRequested;
    public event Action? OpenDialogRequested;
    public event Action? CloseRequested;

    public DocumentTab(string path) : base(Path.GetFileName(path))
    {
        FilePath = path;
        label = Path.GetFileName(path);
        ToolTipText = path;
        Controls.Add(web);
    }

    public async Task InitializeAsync(Task<CoreWebView2Environment> environment)
    {
        InitializationStarted = true;
        document = await DocumentText.ReadAsync(FilePath);
        var env = await environment;
        if (IsDisposed) return;
        await web.EnsureCoreWebView2Async(env);
        if (IsDisposed) return;
        var core = web.CoreWebView2;

        string appDir = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        core.SetVirtualHostNameToFolderMapping("app.local", appDir, CoreWebView2HostResourceAccessKind.Deny);
        imageUrl = DocumentImages.Register(core, FilePath);

        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
        core.Settings.IsStatusBarEnabled = false;
        bool navigated = false;
        core.NavigationStarting += (_, e) =>
        {
            e.Cancel = navigated || e.Uri != EditorUrl;
            if (!e.Cancel) navigated = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += OnWebMessage;
        core.Navigate(EditorUrl);
    }

    public void SetLabel(string text)
    {
        label = text;
        UpdateTabText();
    }

    public void NavigateToAnchor(string? anchor)
    {
        if (string.IsNullOrEmpty(anchor)) return;
        if (!ready)
        {
            pendingAnchor = anchor;
            return;
        }
        PostMessage(new { type = "anchor", anchor });
    }

    void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != EditorUrl) return;
        using var message = JsonDocument.Parse(e.WebMessageAsJson);
        var msg = message.RootElement;
        if (msg.ValueKind != JsonValueKind.Object ||
            !msg.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) return;

        switch (type.GetString())
        {
            case "ready" when !ready && document != null:
                ready = true;
                PostMessage(new { type = "load", document.Text, imageUrl, anchor = pendingAnchor });
                pendingAnchor = null;
                break;
            case "edit" when ready:
                if (msg.TryGetProperty("revision", out var revision) &&
                    revision.ValueKind == JsonValueKind.Number && revision.TryGetInt32(out int value))
                    UpdateRevision(value);
                break;
            case "save" when ready:
                BeginInvoke((Action)(async () => await SaveLatestAsync()));
                break;
            case "link" when ready:
                if (msg.TryGetProperty("href", out var href) && href.ValueKind == JsonValueKind.String && href.GetString() is string link)
                    BeginInvoke(() => OpenLink(link));
                break;
            case "open":
                BeginInvoke(() => OpenDialogRequested?.Invoke());
                break;
            case "close":
                BeginInvoke(() => CloseRequested?.Invoke());
                break;
        }
    }

    void PostMessage<T>(T message) => web.CoreWebView2.PostWebMessageAsJson(
        JsonSerializer.Serialize(message, JsonSerializerOptions.Web));

    public async Task<bool> SaveLatestAsync()
    {
        return ready && !IsDisposed && await ReadEditorAsync() is EditorState state && Save(state);
    }

    async Task<EditorState?> ReadEditorAsync()
    {
        try
        {
            var json = await web.CoreWebView2.ExecuteScriptAsync("window.getEditorState()");
            // 存檔或關閉的對話框要等 WebView2 的回呼結束才開啟。
            await Task.Yield();
            if (IsDisposed) return null;
            var state = JsonSerializer.Deserialize<EditorState>(json, JsonSerializerOptions.Web)
                ?? throw new InvalidOperationException("目前無法讀取編輯器內容。");
            UpdateRevision(state.Revision);
            return state;
        }
        catch (Exception ex)
        {
            if (!IsDisposed) ShowError("無法讀取編輯器", ex);
            return null;
        }
    }

    bool Save(EditorState state)
    {
        if (state.Revision <= savedRevision) return true;
        try
        {
            document!.Save(state.Text);
        }
        catch (Exception ex)
        {
            ShowError("存檔失敗", ex);
            return false;
        }
        savedRevision = state.Revision;
        UpdateTabText();
        return true;
    }

    void OpenLink(string href)
    {
        if (IsDisposed) return;
        try
        {
            if (Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
                return;
            }

            string? target = DocumentPaths.ResolveMarkdownLink(FilePath, href);
            if (target == null || !File.Exists(target)) return;
            int fragment = href.IndexOf('#');
            OpenFileRequested?.Invoke(target, fragment >= 0 ? href[(fragment + 1)..] : null);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or Win32Exception or InvalidOperationException)
        {
            ShowError("無法開啟連結", ex);
        }
    }

    public async Task<bool> ConfirmCloseAsync(bool restoreSelection)
    {
        if (!ready || IsDisposed) return true;
        var state = await ReadEditorAsync();
        if (IsDisposed) return true;
        if (state == null) return false;
        if (!Dirty) return true;

        var tabs = Parent as TabControl;
        var previousTab = tabs?.SelectedTab;
        if (tabs != null) tabs.SelectedTab = this;
        try
        {
            var answer = MessageBox.Show(FindForm(), $"檔案尚未儲存，要存檔嗎？\n\n{FilePath}", "MdPreview",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            return answer == DialogResult.No || (answer == DialogResult.Yes && Save(state) && !Dirty);
        }
        finally
        {
            if (restoreSelection && tabs is { IsDisposed: false } && previousTab != null &&
                previousTab != this && tabs.TabPages.Contains(previousTab))
                tabs.SelectedTab = previousTab;
        }
    }

    void UpdateRevision(int revision)
    {
        if (revision <= editRevision) return;
        editRevision = revision;
        UpdateTabText();
    }

    void UpdateTabText() => Text = $"{(Dirty ? "* " : "")}{label}";

    void ShowError(string action, Exception ex) => MessageBox.Show(FindForm(),
        $"{action}：\n{FilePath}\n\n{ex.Message}", "MdPreview", MessageBoxButtons.OK, MessageBoxIcon.Error);

    sealed record EditorState(string Text, int Revision);
}
