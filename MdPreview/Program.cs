using Microsoft.VisualBasic.ApplicationServices;

namespace MdPreview;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--register")
        {
            ApplicationConfiguration.Initialize();
            FileAssociation.Register();
            MessageBox.Show(
                "已登記到 .md 檔的「開啟檔案」清單。\n\n" +
                "要設成雙擊就開：在任一個 .md 檔按右鍵 →「開啟檔案」→「選擇其他應用程式」→ 選 MdPreview → 按「一律」。",
                "MdPreview");
            return;
        }

        // 相對路徑以啟動這次指令的工作目錄為準。
        new PreviewApplication().Run(args.Select(NormalizeArgument).ToArray());
    }

    static string NormalizeArgument(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return path; }
    }

    sealed class PreviewApplication : WindowsFormsApplicationBase
    {
        public PreviewApplication() : base(AuthenticationMode.ApplicationDefined)
        {
            EnableVisualStyles = true;
            IsSingleInstance = true;
        }

        protected override void OnCreateMainForm()
        {
            var form = new MainForm();
            form.Shown += (_, _) =>
            {
                if (CommandLineArgs.Count > 0) RaiseWindowIfInactive(form);
                form.OpenStartupFiles(CommandLineArgs);
            };
            MainForm = form;
        }

        protected override void OnStartupNextInstance(StartupNextInstanceEventArgs e)
        {
            if (MainForm is not MainForm { IsDisposed: false, Disposing: false } form) return;
            base.OnStartupNextInstance(e);
            if (e.CommandLine.Count > 0 && e.BringToForeground) RaiseWindowIfInactive(form);
            form.OpenFiles(e.CommandLine);
        }

        static void RaiseWindowIfInactive(MainForm form)
        {
            if (Form.ActiveForm == form || form.TopMost) return;

            // Windows 可能拒絕背景視窗取得焦點，短暫置頂仍能將視窗移到前面。
            form.TopMost = true;
            form.TopMost = false;
        }
    }
}
