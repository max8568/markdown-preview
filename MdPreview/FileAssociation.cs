using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MdPreview;

// 只寫目前使用者的登錄（HKCU），不需要系統管理員權限。
// Windows 10/11 不允許程式自己把自己設成預設程式，最後一步要使用者在「開啟檔案」裡選。
static class FileAssociation
{
    const string ProgId = "MdPreview.md";

    public static void Register()
    {
        string exe = Environment.ProcessPath!;
        using (var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            key.SetValue("", "Markdown 文件");
            using var icon = key.CreateSubKey("DefaultIcon");
            icon.SetValue("", $"\"{exe}\",0");
            using var cmd = key.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        foreach (var ext in new[] { ".md", ".markdown" })
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            key.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
    }

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
}
