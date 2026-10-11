using System.Runtime.InteropServices;

namespace Stupidit.Agent;

static class DesktopInput
{
    public static void Pointer(int screenX, int screenY, byte buttons, ref byte previous)
    {
        var virtualX = GetSystemMetrics(76);
        var virtualY = GetSystemMetrics(77);
        var virtualWidth = Math.Max(GetSystemMetrics(78), 1);
        var virtualHeight = Math.Max(GetSystemMetrics(79), 1);
        var absoluteX = (screenX - virtualX) * 65535 / virtualWidth;
        var absoluteY = (screenY - virtualY) * 65535 / virtualHeight;
        SendMouse(absoluteX, absoluteY, MouseMove | MouseAbsolute | MouseVirtualDesk, 0);
        Edge(buttons, previous, 1, MouseLeftDown, MouseLeftUp, absoluteX, absoluteY);
        Edge(buttons, previous, 4, MouseRightDown, MouseRightUp, absoluteX, absoluteY);
        Edge(buttons, previous, 2, MouseMiddleDown, MouseMiddleUp, absoluteX, absoluteY);
        if ((buttons & 8) != 0) SendMouse(absoluteX, absoluteY, MouseWheel, 120);
        if ((buttons & 16) != 0) SendMouse(absoluteX, absoluteY, MouseWheel, unchecked((uint)-120));
        previous = buttons;
    }

    public static void PressVirtual(ushort virtualKey, bool down) => SendVirtualKey(virtualKey, down);

    public static void Type(string text)
    {
        foreach (var character in text)
        {
            if (character < ' ') continue;
            Key(character, true);
            Key(character, false);
        }
    }

    public static void Key(uint keysym, bool down)
    {
        if (keysym >= 32 && keysym < 0xF000)
        {
            SendUnicode((ushort)keysym, down);
            return;
        }
        if (!KeyMap.TryGetValue(keysym, out var virtualKey)) return;
        SendVirtualKey(virtualKey, down);
    }

    static void Edge(byte buttons, byte previous, byte mask, uint down, uint up, int x, int y)
    {
        var now = (buttons & mask) != 0;
        var was = (previous & mask) != 0;
        if (now == was) return;
        SendMouse(x, y, (now ? down : up) | MouseAbsolute | MouseVirtualDesk, 0);
    }

    static void SendUnicode(ushort character, bool down)
    {
        var input = new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wScan = character,
                    dwFlags = KeyUnicode | (down ? 0u : KeyUp),
                },
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    static void SendVirtualKey(ushort virtualKey, bool down)
    {
        var input = new INPUT
        {
            type = 1,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = virtualKey,
                    dwFlags = down ? 0u : KeyUp,
                },
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    static void SendMouse(int x, int y, uint flags, uint data)
    {
        var input = new INPUT
        {
            type = 0,
            U = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = x,
                    dy = y,
                    mouseData = data,
                    dwFlags = flags,
                },
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    const uint MouseMove = 0x0001;
    const uint MouseLeftDown = 0x0002;
    const uint MouseLeftUp = 0x0004;
    const uint MouseRightDown = 0x0008;
    const uint MouseRightUp = 0x0010;
    const uint MouseMiddleDown = 0x0020;
    const uint MouseMiddleUp = 0x0040;
    const uint MouseWheel = 0x0800;
    const uint MouseAbsolute = 0x8000;
    const uint MouseVirtualDesk = 0x4000;
    const uint KeyUp = 0x0002;
    const uint KeyUnicode = 0x0004;

    static readonly Dictionary<uint, ushort> KeyMap = new()
    {
        [0xff08] = 0x08,
        [0xff09] = 0x09,
        [0xff0d] = 0x0D,
        [0xff1b] = 0x1B,
        [0xffff] = 0x2E,
        [0xff50] = 0x24,
        [0xff51] = 0x25,
        [0xff52] = 0x26,
        [0xff53] = 0x27,
        [0xff54] = 0x28,
        [0xff55] = 0x21,
        [0xff56] = 0x22,
        [0xff57] = 0x23,
        [0xffe1] = 0x10,
        [0xffe2] = 0x10,
        [0xffe3] = 0x11,
        [0xffe4] = 0x11,
        [0xffe9] = 0x12,
        [0xffea] = 0x12,
        [0xffbe] = 0x70,
        [0xffbf] = 0x71,
        [0xffc0] = 0x72,
        [0xffc1] = 0x73,
        [0xffc2] = 0x74,
        [0xffc3] = 0x75,
        [0xffc4] = 0x76,
        [0xffc5] = 0x77,
        [0xffc6] = 0x78,
        [0xffc7] = 0x79,
        [0xffc8] = 0x7A,
        [0xffc9] = 0x7B,
    };

    [DllImport("user32.dll")]
    static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }
}
