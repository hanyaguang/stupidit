using System.Runtime.InteropServices;
using System.Text;

namespace Stupidit.Agent;

static class UacPrompt
{
    public static bool TrySubmit(string user, string password)
    {
        user = user.Replace("\r", "").Replace("\n", "").Replace("\t", "");
        password = password.Replace("\r", "").Replace("\n", "").Replace("\t", "");
        if (user.Length == 0 || password.Length == 0 || user.Length > 128 || password.Length > 128)
            return false;
        var window = Find();
        if (window == IntPtr.Zero) return false;
        SetForegroundWindow(window);
        Thread.Sleep(80);
        if (!GetWindowRect(window, out var rect)) return false;
        var width = rect.right - rect.left;
        var height = rect.bottom - rect.top;
        if (width < 40 || height < 40) return false;
        var x = rect.left + width / 2;
        int userY;
        int passwordY;
        if (height > 700)
        {
            userY = rect.top + height / 2 - 36;
            passwordY = rect.top + height / 2 + 28;
        }
        else
        {
            userY = rect.top + height * 62 / 100;
            passwordY = rect.top + height * 76 / 100;
        }
        Click(x, userY);
        SelectAll();
        DesktopInput.Type(user);
        Click(x, passwordY);
        SelectAll();
        DesktopInput.Type(password);
        DesktopInput.PressVirtual(0x0D, true);
        DesktopInput.PressVirtual(0x0D, false);
        return true;
    }

    static void Click(int x, int y)
    {
        byte buttons = 0;
        DesktopInput.Pointer(x, y, 0, ref buttons);
        DesktopInput.Pointer(x, y, 1, ref buttons);
        DesktopInput.Pointer(x, y, 0, ref buttons);
        Thread.Sleep(40);
    }

    static void SelectAll()
    {
        DesktopInput.PressVirtual(0x11, true);
        DesktopInput.PressVirtual(0x41, true);
        DesktopInput.PressVirtual(0x41, false);
        DesktopInput.PressVirtual(0x11, false);
        Thread.Sleep(20);
    }

    static IntPtr Find()
    {
        IntPtr found = IntPtr.Zero;
        EnumProc proc = (IntPtr window, IntPtr data) =>
        {
            if (!IsWindowVisible(window)) return true;
            var title = new StringBuilder(256);
            var cls = new StringBuilder(256);
            GetWindowText(window, title, title.Capacity);
            GetClassName(window, cls, cls.Capacity);
            var titleText = title.ToString();
            var classText = cls.ToString();
            if (titleText.Contains("用户账户控制", StringComparison.Ordinal) ||
                titleText.Contains("User Account Control", StringComparison.OrdinalIgnoreCase) ||
                classText.Contains("Credential Dialog", StringComparison.Ordinal))
            {
                found = window;
                return false;
            }
            return true;
        };
        EnumWindows(proc, IntPtr.Zero);
        GC.KeepAlive(proc);
        return found;
    }

    delegate bool EnumProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumProc proc, IntPtr data);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowText(IntPtr window, StringBuilder text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, StringBuilder text, int max);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }
}
