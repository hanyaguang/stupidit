using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;

namespace Stupidit.Agent;

sealed class SecureFrame
{
    public int Width { get; init; }
    public int Height { get; init; }
    public int PhysicalWidth { get; init; }
    public int PhysicalHeight { get; init; }
    public byte[] Pixels { get; init; } = Array.Empty<byte>();
}

static class DesktopBridge
{
    const string PipeName = "Stupidit.DesktopBroker";
    static readonly object Gate = new();
    static NamedPipeClientStream? _pipe;

    public static bool InputDesktopBlocked()
    {
        var desk = OpenInputDesktop(0, false, 0x0001);
        if (desk != IntPtr.Zero)
        {
            CloseDesktop(desk);
            return false;
        }
        return Marshal.GetLastWin32Error() == 5;
    }

    public static SecureFrame? TryCapture()
    {
        lock (Gate)
        {
            try
            {
                var pipe = Ensure();
                pipe.WriteByte(2);
                pipe.Flush();
                var kind = pipe.ReadByte();
                if (kind != 1) return null;
                var width = ReadInt(pipe);
                var height = ReadInt(pipe);
                var physicalWidth = ReadInt(pipe);
                var physicalHeight = ReadInt(pipe);
                if (width < 1 || height < 1 || width > 8192 || height > 8192) return null;
                var pixels = new byte[width * height * 4];
                ReadFull(pipe, pixels);
                return new SecureFrame
                {
                    Width = width,
                    Height = height,
                    PhysicalWidth = physicalWidth,
                    PhysicalHeight = physicalHeight,
                    Pixels = pixels,
                };
            }
            catch (Exception)
            {
                Drop();
                return null;
            }
        }
    }

    public static bool Pointer(int x, int y, byte buttons)
    {
        lock (Gate)
        {
            try
            {
                var pipe = Ensure();
                pipe.WriteByte(3);
                WriteInt(pipe, x);
                WriteInt(pipe, y);
                pipe.WriteByte(buttons);
                pipe.Flush();
                return pipe.ReadByte() == 1;
            }
            catch (Exception)
            {
                Drop();
                return false;
            }
        }
    }

    public static bool Key(bool down, uint keysym)
    {
        lock (Gate)
        {
            try
            {
                var pipe = Ensure();
                pipe.WriteByte(4);
                pipe.WriteByte(down ? (byte)1 : (byte)0);
                WriteInt(pipe, unchecked((int)keysym));
                pipe.Flush();
                return pipe.ReadByte() == 1;
            }
            catch (Exception)
            {
                Drop();
                return false;
            }
        }
    }

    public static string Submit(string user, string password)
    {
        lock (Gate)
        {
            try
            {
                var pipe = Ensure();
                var userBytes = System.Text.Encoding.UTF8.GetBytes(user);
                var passBytes = System.Text.Encoding.UTF8.GetBytes(password);
                if (userBytes.Length > 512 || passBytes.Length > 512) return "none";
                pipe.WriteByte(5);
                WriteInt(pipe, userBytes.Length);
                pipe.Write(userBytes);
                WriteInt(pipe, passBytes.Length);
                pipe.Write(passBytes);
                pipe.Flush();
                return pipe.ReadByte() switch
                {
                    1 => "sent",
                    0 => "none",
                    _ => "missing",
                };
            }
            catch (Exception)
            {
                Drop();
                return "missing";
            }
        }
    }

    static NamedPipeClientStream Ensure()
    {
        if (_pipe is { IsConnected: true }) return _pipe;
        Drop();
        var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
        pipe.Connect(700);
        _pipe = pipe;
        return pipe;
    }

    static void Drop()
    {
        try
        {
            _pipe?.Dispose();
        }
        catch (IOException)
        {
            // 管道已经断开
        }
        _pipe = null;
    }

    static void WriteInt(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    static int ReadInt(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[4];
        ReadFull(stream, bytes);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    static void ReadFull(Stream stream, Span<byte> buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = stream.Read(buffer[offset..]);
            if (read == 0) throw new EndOfStreamException();
            offset += read;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool CloseDesktop(IntPtr desktop);
}

static class DesktopBroker
{
    const string PipeName = "Stupidit.DesktopBroker";

    public static int Run()
    {
        if (!WindowsIdentity.GetCurrent().IsSystem) return 1;
        using var mutex = new Mutex(false, @"Global\Stupidit.DesktopBroker");
        try
        {
            if (!mutex.WaitOne(0)) return 0;
        }
        catch (AbandonedMutexException)
        {
            // 上一次协助进程退出时没有释放互斥量。
        }
        var desktop = new SecureDesktop();
        try
        {
            Serve(desktop);
            return 0;
        }
        finally
        {
            desktop.Dispose();
        }
    }

    static void Serve(SecureDesktop desktop)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        while (true)
        {
            using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 64 * 1024, 64 * 1024, security);
            pipe.WaitForConnection();
            if (!CallerIsAgent(pipe))
            {
                pipe.Disconnect();
                continue;
            }
            try
            {
                while (Handle(pipe, desktop)) { }
            }
            catch (IOException)
            {
                // 客户端断开后等待下一次远程会话
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            finally
            {
                if (pipe.IsConnected) pipe.Disconnect();
            }
        }
    }

    static bool Handle(NamedPipeServerStream pipe, SecureDesktop desktop)
    {
        var command = pipe.ReadByte();
        if (command < 0) return false;
        if (command == 2)
        {
            var frame = desktop.Capture();
            if (frame == null)
            {
                pipe.WriteByte(0);
                pipe.Flush();
                return true;
            }
            pipe.WriteByte(1);
            WriteInt(pipe, frame.Width);
            WriteInt(pipe, frame.Height);
            WriteInt(pipe, frame.PhysicalWidth);
            WriteInt(pipe, frame.PhysicalHeight);
            pipe.Write(frame.Pixels);
            pipe.Flush();
            return true;
        }
        if (command == 3)
        {
            var x = ReadInt(pipe);
            var y = ReadInt(pipe);
            var buttons = pipe.ReadByte();
            var ok = buttons >= 0 && desktop.Pointer(x, y, (byte)buttons);
            pipe.WriteByte(ok ? (byte)1 : (byte)0);
            pipe.Flush();
            return true;
        }
        if (command == 4)
        {
            var down = pipe.ReadByte();
            var keysym = unchecked((uint)ReadInt(pipe));
            var ok = down >= 0 && desktop.Key(down == 1, keysym);
            pipe.WriteByte(ok ? (byte)1 : (byte)0);
            pipe.Flush();
            return true;
        }
        if (command == 5)
        {
            var user = ReadText(pipe);
            var password = ReadText(pipe);
            var ok = user.Length > 0 && password.Length > 0 && desktop.Submit(user, password);
            pipe.WriteByte(ok ? (byte)1 : (byte)0);
            pipe.Flush();
            return true;
        }
        return false;
    }

    static string ReadText(Stream stream)
    {
        var length = ReadInt(stream);
        if (length <= 0 || length > 512) throw new InvalidDataException();
        var bytes = new byte[length];
        var offset = 0;
        while (offset < bytes.Length)
        {
            var read = stream.Read(bytes, offset, bytes.Length - offset);
            if (read == 0) throw new EndOfStreamException();
            offset += read;
        }
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    static bool CallerIsAgent(NamedPipeServerStream pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid)) return false;
        try
        {
            var path = Process.GetProcessById((int)pid).MainModule?.FileName;
            return string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    static void WriteInt(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    static int ReadInt(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[4];
        var offset = 0;
        while (offset < bytes.Length)
        {
            var read = stream.Read(bytes[offset..]);
            if (read == 0) throw new EndOfStreamException();
            offset += read;
        }
        return BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);
}

sealed class SecureDesktop : IDisposable
{
    readonly object _gate = new();
    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new(false);
    BlockingCollection<Action>? _jobs = new();
    IntPtr _desktop;
    byte _buttons;

    public SecureDesktop()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Stupidit.SecureDesktop" };
        _thread.Start();
        _ready.Wait();
    }

    public SecureFrame? Capture()
    {
        SecureFrame? frame = null;
        Invoke(() => frame = CaptureOnDesktop());
        return frame;
    }

    public bool Pointer(int x, int y, byte buttons)
    {
        var ok = false;
        Invoke(() => ok = PointerOnDesktop(x, y, buttons));
        return ok;
    }

    public bool Key(bool down, uint keysym)
    {
        var ok = false;
        Invoke(() => ok = KeyOnDesktop(down, keysym));
        return ok;
    }

    public bool Submit(string user, string password)
    {
        var ok = false;
        Invoke(() => ok = SubmitOnDesktop(user, password));
        return ok;
    }

    public void Dispose()
    {
        _jobs?.CompleteAdding();
        _thread.Join(1000);
        _jobs?.Dispose();
        _jobs = null;
        _ready.Dispose();
    }

    void Loop()
    {
        _ready.Set();
        foreach (var job in _jobs!)
        {
            try
            {
                job();
            }
            catch (Exception)
            {
                // 单次抓屏或按键失败后继续处理下一次请求
            }
        }
        if (_desktop != IntPtr.Zero) CloseDesktop(_desktop);
    }

    void Invoke(Action action)
    {
        var jobs = _jobs;
        if (jobs == null) return;
        using var done = new ManualResetEventSlim(false);
        jobs.Add(() =>
        {
            try
            {
                action();
            }
            finally
            {
                done.Set();
            }
        });
        done.Wait();
    }

    bool UseInputDesktop()
    {
        var opened = OpenInputDesktop(0, false, 0x000F01FF);
        if (opened == IntPtr.Zero) return false;
        if (!SetThreadDesktop(opened))
        {
            CloseDesktop(opened);
            return false;
        }
        if (_desktop != IntPtr.Zero) CloseDesktop(_desktop);
        _desktop = opened;
        return true;
    }

    bool SecureName()
    {
        var name = DesktopName(_desktop);
        return name.Length > 0 && !name.Equals("Default", StringComparison.OrdinalIgnoreCase);
    }

    SecureFrame? CaptureOnDesktop()
    {
        lock (_gate)
        {
            if (!UseInputDesktop() || !SecureName()) return null;
            var physicalWidth = GetSystemMetrics(0);
            var physicalHeight = GetSystemMetrics(1);
            if (physicalWidth < 1 || physicalHeight < 1) return null;
            using var source = new Bitmap(physicalWidth, physicalHeight, PixelFormat.Format32bppRgb);
            using (var graphics = Graphics.FromImage(source))
            {
                var dest = graphics.GetHdc();
                var screen = GetDC(IntPtr.Zero);
                try
                {
                    BitBlt(dest, 0, 0, physicalWidth, physicalHeight, screen, 0, 0, 0x00CC0020);
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, screen);
                    graphics.ReleaseHdc(dest);
                }
            }
            var scale = 1;
            var width = physicalWidth;
            var height = physicalHeight;
            while (width / scale * (height / scale) > 1920 * 1080) scale++;
            width /= scale;
            height /= scale;
            if (width < 1 || height < 1) return null;
            using var frame = scale == 1 ? null : new Bitmap(source, width, height);
            var bitmap = frame ?? source;
            return new SecureFrame
            {
                Width = width,
                Height = height,
                PhysicalWidth = physicalWidth,
                PhysicalHeight = physicalHeight,
                Pixels = ReadPixels(bitmap, width, height),
            };
        }
    }

    static byte[] ReadPixels(Bitmap bitmap, int width, int height)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new byte[width * height * 4];
            var row = new byte[Math.Abs(data.Stride)];
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, Math.Abs(data.Stride));
                for (var x = 0; x < width; x++)
                {
                    var offset = x * 4;
                    var target = (y * width + x) * 4;
                    pixels[target] = row[offset + 2];
                    pixels[target + 1] = row[offset + 1];
                    pixels[target + 2] = row[offset];
                    pixels[target + 3] = 255;
                }
            }
            return pixels;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    bool PointerOnDesktop(int x, int y, byte buttons)
    {
        lock (_gate)
        {
            if (!UseInputDesktop() || !SecureName()) return false;
            DesktopInput.Pointer(x, y, buttons, ref _buttons);
            return true;
        }
    }

    bool KeyOnDesktop(bool down, uint keysym)
    {
        lock (_gate)
        {
            if (!UseInputDesktop() || !SecureName()) return false;
            DesktopInput.Key(keysym, down);
            return true;
        }
    }

    bool SubmitOnDesktop(string user, string password)
    {
        lock (_gate)
        {
            if (!UseInputDesktop() || !SecureName()) return false;
            return UacPrompt.TrySubmit(user, password);
        }
    }

    static string DesktopName(IntPtr desktop)
    {
        GetUserObjectInformation(desktop, 2, IntPtr.Zero, 0, out var needed);
        if (needed == 0) return "";
        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!GetUserObjectInformation(desktop, 2, buffer, needed, out _)) return "";
            return Marshal.PtrToStringUni(buffer) ?? "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetThreadDesktop(IntPtr desktop);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool GetUserObjectInformation(IntPtr obj, int index, IntPtr info, uint length, out uint needed);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint rop);
}

static class DesktopServiceHost
{
    const string ServiceName = "StupiditDesktop";

    public static int RunService()
    {
        ServiceBase.Run(new DesktopService());
        return 0;
    }

    public static void PromptInstall()
    {
        if (Installed() && Running())
        {
            MessageBox.Show("UAC 输入已经启用。远程控制遇到用户账户控制时，可以直接输入管理员账户和密码。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var answer = MessageBox.Show(
            "启用后，远程控制可以在用户账户控制窗口里输入管理员账户和密码。系统会询问一次管理员权限。",
            "信息系统",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        try
        {
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--install-desktop-service",
                UseShellExecute = true,
                Verb = "runas",
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // 用户取消了管理员权限提示
        }
    }

    public static int InstallAndStart()
    {
        try
        {
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                MessageBox.Show("需要管理员权限才能启用 UAC 输入。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var bin = $"\"{exe}\" --service";
            if (!Installed()) Create(bin);
            Start();
            MessageBox.Show("已启用。远程控制遇到用户账户控制时，可以直接输入管理员账户和密码。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    static bool Installed()
    {
        return ServiceController.GetServices().Any(service => service.ServiceName == ServiceName);
    }

    static bool Running()
    {
        try
        {
            return new ServiceController(ServiceName).Status == ServiceControllerStatus.Running;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    static void Create(string binPath)
    {
        var manager = OpenSCManager(null, null, 0x0002);
        if (manager == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        try
        {
            var service = CreateService(manager, ServiceName, "信息系统 UAC 输入", 0xF01FF, 0x10, 2, 1, binPath, null, IntPtr.Zero, null, null, null);
            if (service == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
            CloseServiceHandle(service);
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    static void Start()
    {
        using var controller = new ServiceController(ServiceName);
        if (controller.Status == ServiceControllerStatus.Running) return;
        controller.Start();
        controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateService(IntPtr manager, string name, string display, uint access, uint type, uint start, uint error, string bin, string? group, IntPtr tag, string? dependencies, string? account, string? password);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CloseServiceHandle(IntPtr handle);
}

sealed class DesktopService : ServiceBase
{
    Thread? _thread;
    volatile bool _run;
    int _brokerId;

    public DesktopService()
    {
        ServiceName = "StupiditDesktop";
        AutoLog = true;
    }

    protected override void OnStart(string[] args)
    {
        _run = true;
        _thread = new Thread(Watch) { IsBackground = true, Name = "Stupidit.DesktopService" };
        _thread.Start();
    }

    protected override void OnStop()
    {
        _run = false;
        _thread?.Join(4000);
        StopBroker();
    }

    void Watch()
    {
        while (_run)
        {
            try
            {
                if (!BrokerAlive()) LaunchBroker();
            }
            catch (Exception)
            {
                // 当前没有可交互的登录会话时，下一轮再试
            }
            for (var i = 0; i < 20 && _run; i++) Thread.Sleep(100);
        }
    }

    bool BrokerAlive()
    {
        if (_brokerId == 0) return false;
        try
        {
            var process = Process.GetProcessById(_brokerId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    void LaunchBroker()
    {
        var session = WTSGetActiveConsoleSessionId();
        if (session == 0xFFFFFFFF || session == 0) return;
        var exe = Environment.ProcessPath ?? Application.ExecutablePath;
        if (!DuplicateTokenEx(WindowsIdentity.GetCurrent().Token, 0xF01FF, IntPtr.Zero, 2, 1, out var token))
            throw new System.ComponentModel.Win32Exception();
        try
        {
            if (!SetTokenInformation(token, 12, ref session, 4))
                throw new System.ComponentModel.Win32Exception();
            var info = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = "winsta0\\default",
            };
            var command = $"\"{exe}\" --desktop-broker";
            if (!CreateProcessAsUser(token, exe, command, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, Path.GetDirectoryName(exe), ref info, out var process))
                throw new System.ComponentModel.Win32Exception();
            _brokerId = process.dwProcessId;
            CloseHandle(process.hThread);
            CloseHandle(process.hProcess);
        }
        finally
        {
            CloseHandle(token);
        }
    }

    void StopBroker()
    {
        if (_brokerId == 0) return;
        try
        {
            var process = Process.GetProcessById(_brokerId);
            if (!process.HasExited) process.Kill();
        }
        catch (Exception)
        {
            // 协助进程可能已经退出
        }
        _brokerId = 0;
    }

    [DllImport("kernel32.dll")]
    static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attributes, int level, int type, out IntPtr duplicate);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool SetTokenInformation(IntPtr token, int information, ref uint sessionId, uint length);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessAsUser(IntPtr token, string application, string command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string? directory, ref STARTUPINFO info, out PROCESS_INFORMATION process);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }
}
