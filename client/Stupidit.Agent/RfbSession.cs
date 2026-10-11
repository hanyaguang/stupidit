using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;

namespace Stupidit.Agent;

sealed class RfbSession
{
    const int Tile = 64;
    readonly ClientWebSocket _socket;
    readonly CancellationToken _cancel;
    readonly AgentConfig _config;
    readonly SemaphoreSlim _send = new(1, 1);
    readonly object _inboxGate = new();
    readonly Queue<byte> _inbox = new();
    TaskCompletionSource<bool> _inboxReady = NewWait();
    volatile bool _updateRequested;
    volatile bool _ready;
    byte _buttons;
    byte[]? _previous;
    int _width;
    int _height;
    int _scale = 1;
    int _screenIndex;
    int _screenCount = 1;
    int _screenSteps;
    bool _announce;
    bool _secureLive;
    bool _uacNoted;
    string? _labelOverride;
    Rectangle _bounds;

    public RfbSession(ClientWebSocket socket, CancellationToken cancel, AgentConfig config)
    {
        _socket = socket;
        _cancel = cancel;
        _config = config;
    }

    public async Task Run()
    {
        var receive = ReceiveLoop();
        try
        {
            await Write(System.Text.Encoding.ASCII.GetBytes("RFB 003.008\n"));
            var version = await ReadExact(12);
            if (!System.Text.Encoding.ASCII.GetString(version).StartsWith("RFB ", StringComparison.Ordinal))
                return;
            await Write(new byte[] { 1, 1 });
            var chosen = await ReadExact(1);
            if (chosen[0] != 1)
                return;
            await Write(new byte[] { 0, 0, 0, 0 });
            await ReadExact(1);
            var screens = Screens();
            if (screens.Count == 0)
                return;
            _screenCount = screens.Count;
            ApplyScreen(screens[0].Bounds);
            if (_width < 1 || _height < 1)
                return;
            await Write(ServerInit(_width, _height, DesktopLabel()));
            _ready = true;
            await DrainClientMessages();
            await CaptureLoop();
        }
        catch (OperationCanceledException)
        {
            // 会话结束
        }
        catch (WebSocketException)
        {
            // 网页端已经断开
        }
        catch (Exception)
        {
            // 这一次会话失败后回到轮询
        }
        finally
        {
            try
            {
                _socket.Abort();
            }
            catch (WebSocketException)
            {
                // 连接已经断开
            }
            try
            {
                await receive;
            }
            catch (Exception)
            {
                // 接收循环会因连接关闭而结束
            }
        }
    }

    volatile bool _receiveEnded;

    async Task ReceiveLoop()
    {
        var buffer = new byte[65536];
        try
        {
            while (_socket.State == WebSocketState.Open && !_cancel.IsCancellationRequested)
            {
                var message = await _socket.ReceiveAsync(buffer, _cancel);
                if (message.MessageType == WebSocketMessageType.Close) return;
                if (message.MessageType != WebSocketMessageType.Binary || message.Count == 0) continue;
                lock (_inboxGate)
                {
                    for (var i = 0; i < message.Count; i++) _inbox.Enqueue(buffer[i]);
                    _inboxReady.TrySetResult(true);
                }
                if (_ready) await DrainClientMessages();
            }
        }
        finally
        {
            _receiveEnded = true;
            lock (_inboxGate)
                _inboxReady.TrySetResult(true);
        }
    }

    async Task DrainClientMessages()
    {
        while (true)
        {
            byte type;
            lock (_inboxGate)
            {
                if (_inbox.Count == 0) return;
                type = _inbox.Peek();
            }
            var size = type switch
            {
                0 => 20,
                2 => 4,
                3 => 10,
                4 => 8,
                5 => 6,
                6 => 8,
                _ => 0,
            };
            if (size == 0) return;
            if (type == 2)
            {
                if (!await Available(4)) return;
                var count = ReadU16At(2);
                var total = 4 + count * 4;
                if (!await Available(total)) return;
                await ReadExact(total);
                continue;
            }
            if (type == 6)
            {
                if (!await Available(8)) return;
                var length = ReadS32At(4);
                var total = 8 + Math.Abs(length);
                if (!await Available(total)) return;
                var cut = await ReadExact(total);
                if (length > 0)
                {
                    var text = System.Text.Encoding.ASCII.GetString(cut, 8, length);
                    if (text == "STUPIDIT SCREEN")
                        Interlocked.Increment(ref _screenSteps);
                    else if (text.StartsWith("STUPIDIT UAC ", StringComparison.Ordinal))
                        await SubmitUac(text["STUPIDIT UAC ".Length..]);
                    else if (text.StartsWith("STUPIDIT FILE ", StringComparison.Ordinal)
                        && int.TryParse(text["STUPIDIT FILE ".Length..], out var fileId)
                        && fileId > 0)
                        RemoteFiles.Enqueue(_config, fileId);
                }
                continue;
            }
            if (!await Available(size)) return;
            var message = await ReadExact(size);
            if (type == 3) _updateRequested = true;
            else if (type == 5) MovePointer(message);
            else if (type == 4) PressKey(message);
        }
    }

    async Task<bool> Available(int size)
    {
        while (true)
        {
            Task wait;
            lock (_inboxGate)
            {
                if (_inbox.Count >= size) return true;
                wait = _inboxReady.Task;
            }
            var finished = await Task.WhenAny(wait, Task.Delay(2000, _cancel));
            if (finished != wait) return false;
        }
    }

    int ReadU16At(int offset)
    {
        lock (_inboxGate)
        {
            var data = _inbox.ToArray();
            return (data[offset] << 8) | data[offset + 1];
        }
    }

    int ReadS32At(int offset)
    {
        lock (_inboxGate)
        {
            var data = _inbox.ToArray();
            return (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
        }
    }

    async Task CaptureLoop()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
        while (_socket.State == WebSocketState.Open && await timer.WaitForNextTickAsync(_cancel))
        {
            if (DesktopBridge.InputDesktopBlocked())
            {
                var secure = DesktopBridge.TryCapture();
                if (secure == null)
                {
                    if (!_uacNoted)
                    {
                        _uacNoted = true;
                        _secureLive = false;
                        _labelOverride = null;
                        await Write(NameOnly("Stupidit uac"));
                    }
                    continue;
                }
                var resized = !_secureLive || secure.Width != _width || secure.Height != _height;
                _uacNoted = false;
                _secureLive = true;
                _labelOverride = "Stupidit uac-live";
                _bounds = new Rectangle(0, 0, Math.Max(secure.PhysicalWidth, 1), Math.Max(secure.PhysicalHeight, 1));
                _width = secure.Width;
                _height = secure.Height;
                if (resized)
                {
                    _previous = null;
                    _announce = true;
                }
                if (_updateRequested || resized) await SendTiles(secure.Pixels);
                continue;
            }
            if (_secureLive || _uacNoted)
            {
                _secureLive = false;
                _uacNoted = false;
                _labelOverride = null;
                var screens = Screens();
                if (_screenIndex >= screens.Count) _screenIndex = 0;
                if (screens.Count > 0)
                {
                    _screenCount = screens.Count;
                    ApplyScreen(screens[_screenIndex].Bounds);
                }
                _previous = null;
                _announce = true;
            }
            var switched = ApplyPendingScreen();
            if (switched) _updateRequested = true;
            if (!_updateRequested) continue;
            byte[] pixels;
            try
            {
                pixels = Capture();
            }
            catch (Exception)
            {
                continue;
            }
            await SendTiles(pixels);
        }
    }

    async Task SendTiles(byte[] pixels)
    {
        {
            var rectangles = ChangedTiles(pixels);
            var announce = _announce;
            if (rectangles.Count == 0 && !announce) return;
            _announce = false;
            _updateRequested = false;
            var batch = new List<Rectangle>();
            var bytes = 0;
            var first = true;
            foreach (var rect in rectangles)
            {
                var cost = rect.Width * rect.Height * 4;
                if (batch.Count > 0 && bytes + cost > 48 * 1024)
                {
                    await Write(BuildUpdate(batch, pixels, first && announce));
                    first = false;
                    batch.Clear();
                    bytes = 0;
                }
                batch.Add(rect);
                bytes += cost;
            }
            if (batch.Count > 0 || (first && announce)) await Write(BuildUpdate(batch, pixels, first && announce));
        }
    }

    async Task SubmitUac(string payload)
    {
        string result;
        try
        {
            var json = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var user = document.RootElement.GetProperty("user").GetString() ?? "";
            var password = document.RootElement.GetProperty("password").GetString() ?? "";
            if (user.Length == 0 || password.Length == 0)
                return;
            result = DesktopBridge.InputDesktopBlocked()
                ? DesktopBridge.Submit(user, password)
                : UacPrompt.TrySubmit(user, password) ? "sent" : "none";
        }
        catch (FormatException)
        {
            return;
        }
        catch (System.Text.Json.JsonException)
        {
            return;
        }
        var name = result switch
        {
            "sent" => "Stupidit uac-sent",
            "missing" => "Stupidit uac",
            _ => "Stupidit uac-none",
        };
        await Write(NameOnly(name));
    }

    byte[] NameOnly(string text)
    {
        var name = System.Text.Encoding.ASCII.GetBytes(text);
        var body = new MemoryStream();
        body.WriteByte(0);
        body.WriteByte(0);
        WriteU16(body, 1);
        WriteU16(body, 0);
        WriteU16(body, 0);
        WriteU16(body, 0);
        WriteU16(body, 0);
        WriteS32(body, -307);
        WriteU32(body, (uint)name.Length);
        body.Write(name);
        return body.ToArray();
    }

    bool ApplyPendingScreen()
    {
        var steps = Interlocked.Exchange(ref _screenSteps, 0);
        if (steps <= 0) return false;
        var screens = Screens();
        if (screens.Count < 2) return false;
        _screenCount = screens.Count;
        _screenIndex = (_screenIndex + steps) % screens.Count;
        ApplyScreen(screens[_screenIndex].Bounds);
        _previous = null;
        _announce = _width > 0 && _height > 0;
        return _announce;
    }

    void ApplyScreen(Rectangle bounds)
    {
        _bounds = bounds;
        _width = bounds.Width;
        _height = bounds.Height;
        _scale = 1;
        while (_width / _scale * (_height / _scale) > 1920 * 1080) _scale++;
        _width /= _scale;
        _height /= _scale;
    }

    byte[] Capture()
    {
        var bounds = _bounds;
        using var source = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(source))
        {
            graphics.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }
        using var frame = _scale == 1 ? null : new Bitmap(source, _width, _height);
        var bitmap = frame ?? source;
        var data = bitmap.LockBits(new Rectangle(0, 0, _width, _height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new byte[_width * _height * 4];
            var row = new byte[Math.Abs(data.Stride)];
            for (var y = 0; y < _height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, Math.Abs(data.Stride));
                for (var x = 0; x < _width; x++)
                {
                    var offset = x * 4;
                    var target = (y * _width + x) * 4;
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

    List<Rectangle> ChangedTiles(byte[] pixels)
    {
        var changed = new List<Rectangle>();
        var fresh = _previous == null || _previous.Length != pixels.Length;
        for (var y = 0; y < _height; y += Tile)
        {
            var height = Math.Min(Tile, _height - y);
            for (var x = 0; x < _width; x += Tile)
            {
                var width = Math.Min(Tile, _width - x);
                if (fresh || !SameTile(_previous!, pixels, x, y, width, height))
                    changed.Add(new Rectangle(x, y, width, height));
            }
        }
        _previous = pixels;
        return changed;
    }

    bool SameTile(byte[] previous, byte[] pixels, int x, int y, int width, int height)
    {
        for (var row = 0; row < height; row++)
        {
            var offset = ((y + row) * _width + x) * 4;
            if (!pixels.AsSpan(offset, width * 4).SequenceEqual(previous.AsSpan(offset, width * 4)))
                return false;
        }
        return true;
    }

    byte[] BuildUpdate(List<Rectangle> rectangles, byte[] pixels, bool announce)
    {
        var body = new MemoryStream();
        body.WriteByte(0);
        body.WriteByte(0);
        WriteU16(body, rectangles.Count + (announce ? 2 : 0));
        if (announce)
        {
            var name = DesktopLabel();
            WriteU16(body, 0);
            WriteU16(body, 0);
            WriteU16(body, _width);
            WriteU16(body, _height);
            WriteS32(body, -223);
            WriteU16(body, 0);
            WriteU16(body, 0);
            WriteU16(body, 0);
            WriteU16(body, 0);
            WriteS32(body, -307);
            WriteU32(body, (uint)name.Length);
            body.Write(name);
        }
        foreach (var rect in rectangles)
        {
            WriteU16(body, rect.X);
            WriteU16(body, rect.Y);
            WriteU16(body, rect.Width);
            WriteU16(body, rect.Height);
            WriteS32(body, 0);
            for (var row = 0; row < rect.Height; row++)
            {
                var offset = ((rect.Y + row) * _width + rect.X) * 4;
                body.Write(pixels, offset, rect.Width * 4);
            }
        }
        return body.ToArray();
    }

    byte[] DesktopLabel()
    {
        var text = _labelOverride ?? $"Stupidit {_screenIndex + 1}/{_screenCount}";
        return System.Text.Encoding.ASCII.GetBytes(text);
    }

    static byte[] ServerInit(int width, int height, byte[] name)
    {
        var body = new MemoryStream();
        WriteU16(body, width);
        WriteU16(body, height);
        body.WriteByte(32);
        body.WriteByte(24);
        body.WriteByte(0);
        body.WriteByte(1);
        WriteU16(body, 255);
        WriteU16(body, 255);
        WriteU16(body, 255);
        body.WriteByte(0);
        body.WriteByte(8);
        body.WriteByte(16);
        body.WriteByte(0);
        body.WriteByte(0);
        body.WriteByte(0);
        WriteU32(body, (uint)name.Length);
        body.Write(name);
        return body.ToArray();
    }

    void MovePointer(byte[] message)
    {
        var buttons = message[1];
        var x = (message[2] << 8) | message[3];
        var y = (message[4] << 8) | message[5];
        var screenX = _bounds.X + x * Math.Max(_bounds.Width, 1) / Math.Max(_width, 1);
        var screenY = _bounds.Y + y * Math.Max(_bounds.Height, 1) / Math.Max(_height, 1);
        if (DesktopBridge.InputDesktopBlocked())
        {
            DesktopBridge.Pointer(screenX, screenY, buttons);
            _buttons = buttons;
            return;
        }
        DesktopInput.Pointer(screenX, screenY, buttons, ref _buttons);
    }

    void PressKey(byte[] message)
    {
        var down = message[1] != 0;
        var keysym = (uint)((message[4] << 24) | (message[5] << 16) | (message[6] << 8) | message[7]);
        if (DesktopBridge.InputDesktopBlocked())
        {
            DesktopBridge.Key(down, keysym);
            return;
        }
        DesktopInput.Key(keysym, down);
    }

    async Task<byte[]> ReadExact(int size)
    {
        var data = new byte[size];
        var offset = 0;
        while (offset < size)
        {
            Task wait;
            lock (_inboxGate)
            {
                while (offset < size && _inbox.Count > 0)
                    data[offset++] = _inbox.Dequeue();
                if (offset >= size) break;
                if (_receiveEnded) throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
                if (_inboxReady.Task.IsCompleted) _inboxReady = NewWait();
                wait = _inboxReady.Task;
            }
            await wait.WaitAsync(_cancel);
            if (_receiveEnded && offset < size)
            {
                lock (_inboxGate)
                {
                    while (offset < size && _inbox.Count > 0)
                        data[offset++] = _inbox.Dequeue();
                }
                if (offset < size) throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
            }
        }
        return data;
    }

    async Task Write(byte[] data)
    {
        await _send.WaitAsync(_cancel);
        try
        {
            await _socket.SendAsync(data, WebSocketMessageType.Binary, true, _cancel);
        }
        finally
        {
            _send.Release();
        }
    }

    static TaskCompletionSource<bool> NewWait() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    static void WriteU16(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    static void WriteS32(Stream stream, int value)
    {
        WriteU32(stream, unchecked((uint)value));
    }

    static void WriteU32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    readonly struct ScreenArea
    {
        public Rectangle Bounds { get; init; }
        public bool Primary { get; init; }
    }

    static List<ScreenArea> Screens()
    {
        var found = new List<ScreenArea>();
        MonitorProc proc = (IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return true;
            found.Add(new ScreenArea
            {
                Bounds = Rectangle.FromLTRB(info.rcMonitor.left, info.rcMonitor.top, info.rcMonitor.right, info.rcMonitor.bottom),
                Primary = (info.dwFlags & 1) != 0,
            });
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
        GC.KeepAlive(proc);
        found.RemoveAll(screen => screen.Bounds.Width < 1 || screen.Bounds.Height < 1);
        found.Sort((a, b) =>
        {
            if (a.Primary != b.Primary) return a.Primary ? -1 : 1;
            var byX = a.Bounds.X.CompareTo(b.Bounds.X);
            return byX != 0 ? byX : a.Bounds.Y.CompareTo(b.Bounds.Y);
        });
        if (found.Count > 0) return found;
        var width = GetSystemMetrics(0);
        var height = GetSystemMetrics(1);
        if (width < 1 || height < 1) return found;
        found.Add(new ScreenArea { Bounds = new Rectangle(0, 0, width, height), Primary = true });
        return found;
    }

    delegate bool MonitorProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorProc proc, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
