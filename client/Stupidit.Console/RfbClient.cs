using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;

namespace Stupidit.Console;

sealed class RfbClient : IAsyncDisposable
{
    readonly object _gate = new();
    readonly Queue<byte[]> _chunks = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    int _chunkOffset;
    TaskCompletionSource<bool> _ready = NewWait();
    bool _receiveEnded;
    ClientWebSocket? _socket;
    byte[]? _pixels;
    int _width;
    int _height;
    bool _dirty;
    CancellationToken _cancel;

    public event Action<string>? Named;
    public event Action? Closed;

    public async Task Run(Uri uri, CancellationToken cancel)
    {
        _cancel = cancel;
        var socket = new ClientWebSocket();
        _socket = socket;
        var receive = Task.CompletedTask;
        try
        {
            await socket.ConnectAsync(uri, cancel);
            receive = ReceiveLoop(socket, cancel);
            var version = await ReadExact(12);
            if (!Encoding.ASCII.GetString(version).StartsWith("RFB ", StringComparison.Ordinal))
                return;
            await WriteAscii("RFB 003.008\n");
            var count = (await ReadExact(1))[0];
            var types = count == 0 ? Array.Empty<byte>() : await ReadExact(count);
            if (!types.Contains((byte)1)) return;
            await Write(new byte[] { 1 });
            var result = await ReadExact(4);
            if (result[0] != 0 || result[1] != 0 || result[2] != 0 || result[3] != 0) return;
            await Write(new byte[] { 1 });
            var header = await ReadExact(24);
            var width = U16(header, 0);
            var height = U16(header, 2);
            var nameLength = I32(header, 20);
            if (nameLength < 0 || nameLength > 1024) return;
            var name = nameLength == 0 ? "" : Encoding.ASCII.GetString(await ReadExact(nameLength));
            Resize(width, height);
            Named?.Invoke(name);
            await Write(Encodings());
            await Request(full: true);
            while (!cancel.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var type = (await ReadExact(1))[0];
                if (type == 0) await Framebuffer();
                else if (type == 2) continue;
                else if (type == 3) await ServerCut();
                else return;
            }
        }
        catch (OperationCanceledException)
        {
            // 窗口已关闭
        }
        catch (Exception)
        {
            // 会话中断
        }
        finally
        {
            try { socket.Abort(); } catch (Exception) { /* 连接已经断开 */ }
            try { await receive; } catch (Exception) { /* 接收循环已结束 */ }
            Closed?.Invoke();
            socket.Dispose();
        }
    }

    public bool CopyInto(Bitmap bitmap)
    {
        lock (_gate)
        {
            if (!_dirty || _pixels == null || bitmap.Width != _width || bitmap.Height != _height) return false;
            var data = bitmap.LockBits(new Rectangle(0, 0, _width, _height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < _height; y++)
                    Marshal.Copy(_pixels, y * _width * 4, data.Scan0 + y * data.Stride, _width * 4);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
            _dirty = false;
            return true;
        }
    }

    public (int Width, int Height) Size
    {
        get { lock (_gate) return (_width, _height); }
    }

    public void Pointer(int x, int y, byte buttons)
    {
        var message = new byte[6];
        message[0] = 5;
        message[1] = buttons;
        U16(message, 2, x);
        U16(message, 4, y);
        Send(message);
    }

    public void Key(uint keysym, bool down)
    {
        var message = new byte[8];
        message[0] = 4;
        message[1] = down ? (byte)1 : (byte)0;
        I32(message, 4, unchecked((int)keysym));
        Send(message);
    }

    public void Cut(string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        var message = new byte[8 + bytes.Length];
        message[0] = 6;
        I32(message, 4, bytes.Length);
        Buffer.BlockCopy(bytes, 0, message, 8, bytes.Length);
        Send(message);
    }

    async Task ReceiveLoop(ClientWebSocket socket, CancellationToken cancel)
    {
        var buffer = new byte[65536];
        try
        {
            while (socket.State == WebSocketState.Open && !cancel.IsCancellationRequested)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(buffer, cancel);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    if (result.Count > 0 && result.MessageType == WebSocketMessageType.Binary)
                        message.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);
                if (message.Length == 0) continue;
                lock (_gate)
                {
                    _chunks.Enqueue(message.ToArray());
                    _ready.TrySetResult(true);
                }
            }
        }
        catch (Exception)
        {
            // 接收结束
        }
        finally
        {
            _receiveEnded = true;
            lock (_gate) _ready.TrySetResult(true);
        }
    }

    async Task Framebuffer()
    {
        await ReadExact(1);
        var count = U16(await ReadExact(2), 0);
        for (var i = 0; i < count; i++)
        {
            var rect = await ReadExact(12);
            var x = U16(rect, 0);
            var y = U16(rect, 2);
            var width = U16(rect, 4);
            var height = U16(rect, 6);
            var encoding = I32(rect, 8);
            if (encoding == 0)
            {
                var bytes = width * height * 4;
                if (bytes < 0 || bytes > 16 * 1024 * 1024) throw new InvalidDataException();
                var raw = bytes == 0 ? Array.Empty<byte>() : await ReadExact(bytes);
                Blit(x, y, width, height, raw);
            }
            else if (encoding == -223)
            {
                Resize(width, height);
            }
            else if (encoding == -307)
            {
                var length = I32(await ReadExact(4), 0);
                if (length < 0 || length > 1024) throw new InvalidDataException();
                var text = length == 0 ? "" : Encoding.ASCII.GetString(await ReadExact(length));
                Named?.Invoke(text);
            }
            else throw new InvalidDataException();
        }
        await Request(full: false);
    }

    async Task ServerCut()
    {
        await ReadExact(3);
        var length = Math.Abs(I32(await ReadExact(4), 0));
        if (length > 1024 * 1024) throw new InvalidDataException();
        if (length > 0) await ReadExact(length);
    }

    void Blit(int x, int y, int width, int height, byte[] raw)
    {
        lock (_gate)
        {
            if (_pixels == null || width < 1 || height < 1) return;
            for (var row = 0; row < height; row++)
            {
                var targetY = y + row;
                if ((uint)targetY >= (uint)_height) continue;
                var copy = Math.Min(width, _width - x);
                if (x < 0 || copy < 1) continue;
                var source = (row * width) * 4;
                var dest = (targetY * _width + x) * 4;
                for (var col = 0; col < copy; col++)
                {
                    var s = source + col * 4;
                    var d = dest + col * 4;
                    if (s + 3 >= raw.Length) break;
                    _pixels[d] = raw[s + 2];
                    _pixels[d + 1] = raw[s + 1];
                    _pixels[d + 2] = raw[s];
                    _pixels[d + 3] = 255;
                }
            }
            _dirty = true;
        }
    }

    void Resize(int width, int height)
    {
        if (width < 1 || height < 1 || width > 8192 || height > 8192) return;
        lock (_gate)
        {
            if (width == _width && height == _height && _pixels != null) return;
            _width = width;
            _height = height;
            _pixels = new byte[width * height * 4];
            _dirty = true;
        }
    }

    async Task Request(bool full)
    {
        int width;
        int height;
        lock (_gate)
        {
            width = Math.Max(_width, 1);
            height = Math.Max(_height, 1);
        }
        var message = new byte[10];
        message[0] = 3;
        message[1] = full ? (byte)0 : (byte)1;
        U16(message, 6, width);
        U16(message, 8, height);
        await Write(message);
    }

    static byte[] Encodings()
    {
        var message = new byte[4 + 12];
        message[0] = 2;
        U16(message, 2, 3);
        I32(message, 4, 0);
        I32(message, 8, -223);
        I32(message, 12, -307);
        return message;
    }

    async Task<byte[]> ReadExact(int size)
    {
        var data = new byte[size];
        var offset = 0;
        while (offset < size)
        {
            Task wait;
            lock (_gate)
            {
                while (offset < size && _chunks.Count > 0)
                {
                    var chunk = _chunks.Peek();
                    var count = Math.Min(size - offset, chunk.Length - _chunkOffset);
                    Buffer.BlockCopy(chunk, _chunkOffset, data, offset, count);
                    offset += count;
                    _chunkOffset += count;
                    if (_chunkOffset >= chunk.Length)
                    {
                        _chunks.Dequeue();
                        _chunkOffset = 0;
                    }
                }
                if (offset >= size) break;
                if (_receiveEnded) throw new EndOfStreamException();
                if (_ready.Task.IsCompleted) _ready = NewWait();
                wait = _ready.Task;
            }
            await wait.WaitAsync(_cancel);
        }
        return data;
    }

    void Send(byte[] data)
    {
        _ = Write(data);
    }

    async Task WriteAscii(string text) => await Write(Encoding.ASCII.GetBytes(text));

    async Task Write(byte[] data)
    {
        var socket = _socket;
        if (socket == null || socket.State != WebSocketState.Open) return;
        await _sendLock.WaitAsync(_cancel);
        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.SendAsync(data, WebSocketMessageType.Binary, true, _cancel);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    static TaskCompletionSource<bool> NewWait() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    static int U16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

    static void U16(byte[] data, int offset, int value)
    {
        data[offset] = (byte)(value >> 8);
        data[offset + 1] = (byte)value;
    }

    static int I32(byte[] data, int offset) =>
        (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

    static void I32(byte[] data, int offset, int value)
    {
        data[offset] = (byte)(value >> 24);
        data[offset + 1] = (byte)(value >> 16);
        data[offset + 2] = (byte)(value >> 8);
        data[offset + 3] = (byte)value;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket != null) _socket.Abort();
        }
        catch (Exception)
        {
            // 连接已经断开
        }
        await Task.CompletedTask;
    }
}
