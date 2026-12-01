using Microsoft.Web.WebView2.Core;

namespace MdPreview;

class MainForm : Form
{
    readonly TabControl tabs = new()
    {
        Dock = DockStyle.Fill,
        ShowToolTips = true,
        DrawMode = TabDrawMode.OwnerDrawFixed
    };
    readonly ToolStripMenuItem saveItem = new("存檔") { ShortcutKeys = Keys.Control | Keys.S };
    readonly ToolStripMenuItem closeItem = new("關閉分頁")
    {
        ShortcutKeys = Keys.Control | Keys.W,
        Enabled = false
    };
    readonly List<(string Path, string? Anchor)> pendingFiles = [];
    Task<CoreWebView2Environment>? environment;
    DocumentTab? middleClickTab;
    bool openingDialog;
    bool confirmingClose;
    bool closingConfirmed;

    public MainForm()
    {
        Width = 1400;
        Height = 900;
        StartPosition = FormStartPosition.CenterScreen;
        using (var stream = typeof(MainForm).Assembly.GetManifestResourceStream("MdPreview.app.ico")!)
            Icon = new Icon(stream);

        var menu = new MenuStrip();
        var fileMenu = new ToolStripMenuItem("檔案");
        var openItem = new ToolStripMenuItem("開啟檔案…") { ShortcutKeys = Keys.Control | Keys.O };
        openItem.Click += (_, _) => ShowOpenDialog();
        saveItem.Click += async (_, _) =>
        {
            if (!confirmingClose && tabs.SelectedTab is DocumentTab tab)
                await tab.SaveLatestAsync();
        };
        closeItem.Click += async (_, _) =>
        {
            if (tabs.SelectedTab is DocumentTab tab) await CloseTabAsync(tab);
        };
        fileMenu.DropDownItems.AddRange([openItem, saveItem, closeItem]);
        menu.Items.Add(fileMenu);
        MainMenuStrip = menu;
        Controls.Add(tabs);
        Controls.Add(menu);

        tabs.DrawItem += OnDrawTab;
        tabs.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Middle) middleClickTab = GetTabAt(e.Location);
        };
        tabs.MouseClick += OnTabsMouseClick;
        tabs.MouseCaptureChanged += (_, _) => middleClickTab = null;
        tabs.SelectedIndexChanged += (_, _) =>
        {
            UpdateTitle();
            QueueTabInitialization();
        };
        UpdateTitle();
    }

    public void OpenStartupFiles(IReadOnlyCollection<string> paths)
    {
        if (paths.Count > 0)
        {
            OpenFiles(paths);
            if (tabs.TabCount == 0) Close();
        }
        else if (tabs.TabCount == 0)
        {
            ShowOpenDialog();
            if (tabs.TabCount == 0) Close();
        }
    }

    public void OpenFiles(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            OpenFile(path, null);
    }

    void ShowOpenDialog()
    {
        if (openingDialog || confirmingClose) return;
        openingDialog = true;
        try
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "Markdown (*.md;*.markdown)|*.md;*.markdown|所有檔案 (*.*)|*.*",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                OpenFiles(dialog.FileNames);
        }
        finally
        {
            openingDialog = false;
        }
    }

    void OpenFile(string path, string? anchor)
    {
        if (confirmingClose)
        {
            pendingFiles.Add((path, anchor));
            return;
        }

        try
        {
            path = DocumentPaths.ResolveFilePath(path);
        }
        catch (Exception ex)
        {
            ReportOpenError(path, ex);
            return;
        }

        foreach (DocumentTab open in tabs.TabPages)
        {
            if (!string.Equals(open.FilePath, path, StringComparison.Ordinal)) continue;
            tabs.SelectedTab = open;
            open.NavigateToAnchor(anchor);
            return;
        }

        var tab = new DocumentTab(path);
        tab.TextChanged += (_, _) => UpdateTitle();
        tab.OpenFileRequested += OpenFile;
        tab.OpenDialogRequested += ShowOpenDialog;
        tab.CloseRequested += async () =>
        {
            if (tabs.SelectedTab == tab) await CloseTabAsync(tab);
        };
        tabs.TabPages.Add(tab);
        tabs.SelectedTab = tab;
        tab.NavigateToAnchor(anchor);
        UpdateTabLabels();
        QueueTabInitialization();
    }

    void QueueTabInitialization()
    {
        if (IsHandleCreated && !Disposing) BeginInvoke(InitializeSelectedTab);
    }

    async void InitializeSelectedTab()
    {
        if (IsDisposed || confirmingClose || tabs.SelectedTab is not DocumentTab { InitializationStarted: false } tab) return;
        try
        {
            if (environment == null || environment.IsFaulted)
            {
                string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MdPreview");
                environment = CoreWebView2Environment.CreateAsync(null, dataDir);
            }
            await tab.InitializeAsync(environment);
        }
        catch (Exception ex)
        {
            if (tab.IsDisposed) return;
            ReportOpenError(tab.FilePath, ex);
            RemoveTab(tab);
            if (!confirmingClose && tabs.TabCount == 0) Close();
        }
    }

    void ReportOpenError(string path, Exception ex) => MessageBox.Show(this,
        $"無法開啟檔案：\n{path}\n\n{ex.Message}", "MdPreview", MessageBoxButtons.OK, MessageBoxIcon.Error);

    void OnDrawTab(object? sender, DrawItemEventArgs e)
    {
        if (e.Index != tabs.SelectedIndex && !SystemInformation.HighContrast)
        {
            using var shade = new SolidBrush(Color.FromArgb(24, Color.Black));
            e.Graphics.FillRectangle(shade, e.Bounds);
        }

        var textColor = tabs.Enabled ? tabs.ForeColor : SystemColors.GrayText;
        TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, e.Font, e.Bounds, textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        e.DrawFocusRectangle();
    }

    async void OnTabsMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Middle) return;

        var tab = middleClickTab;
        middleClickTab = null;
        if (tab != null && tab == GetTabAt(e.Location)) await CloseTabAsync(tab);
    }

    DocumentTab? GetTabAt(Point location)
    {
        for (int index = 0; index < tabs.TabCount; index++)
        {
            if (tabs.GetTabRect(index).Contains(location))
                return (DocumentTab)tabs.TabPages[index];
        }
        return null;
    }

    async Task CloseTabAsync(DocumentTab tab)
    {
        if (confirmingClose) return;
        if (tabs.TabCount == 1)
        {
            Close();
            return;
        }

        await ConfirmCloseAsync([tab], closeWindow: false);
    }

    void RemoveTab(DocumentTab tab)
    {
        int index = tabs.TabPages.IndexOf(tab);
        if (index < 0) return;
        bool selected = tabs.SelectedTab == tab;
        tabs.TabPages.Remove(tab);
        tab.Dispose();
        if (selected && tabs.TabCount > 0)
            tabs.SelectedIndex = Math.Min(index, tabs.TabCount - 1);
        UpdateTabLabels();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || closingConfirmed) return;
        if (confirmingClose)
        {
            e.Cancel = true;
            return;
        }

        if (tabs.TabCount == 0) return;
        e.Cancel = true;
        confirmingClose = true;
        var documents = tabs.TabPages.Cast<DocumentTab>().ToArray();
        BeginInvoke((Action)(async () => await ConfirmCloseAsync(documents, closeWindow: true)));
    }

    async Task ConfirmCloseAsync(DocumentTab[] documents, bool closeWindow)
    {
        confirmingClose = true;
        tabs.Enabled = false;
        try
        {
            foreach (var tab in documents)
            {
                if (!await tab.ConfirmCloseAsync(restoreSelection: !closeWindow)) return;
            }

            if (closeWindow && pendingFiles.Count == 0)
            {
                closingConfirmed = true;
                Close();
                return;
            }

            foreach (var tab in documents)
                RemoveTab(tab);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show(this, $"無法關閉分頁：\n{ex.Message}", "MdPreview", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            confirmingClose = false;
            if (!IsDisposed)
            {
                tabs.Enabled = true;
                var requests = pendingFiles.ToArray();
                pendingFiles.Clear();
                foreach (var (path, anchor) in requests)
                    OpenFile(path, anchor);
                if (tabs.TabCount == 0) Close();
                else InitializeSelectedTab();
            }
        }
    }

    void UpdateTabLabels()
    {
        foreach (var group in tabs.TabPages.Cast<DocumentTab>()
            .GroupBy(tab => Path.GetFileName(tab.FilePath), StringComparer.OrdinalIgnoreCase))
        {
            bool sameName = group.Count() > 1;
            foreach (var tab in group)
                tab.SetLabel(sameName ? $"{Path.GetFileName(tab.FilePath)} ({Path.GetDirectoryName(tab.FilePath)})" : group.Key);
        }
        UpdateTitle();
    }

    void UpdateTitle()
    {
        closeItem.Enabled = tabs.SelectedTab != null;
        saveItem.Enabled = closeItem.Enabled;
        Text = tabs.SelectedTab is DocumentTab tab ? $"{tab.Text} — MdPreview" : "MdPreview";
    }
}
