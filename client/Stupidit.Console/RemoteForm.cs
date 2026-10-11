using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class RemoteForm : Form
{
    readonly DeskApi _api;
    readonly int _computerId;
    readonly Label _status = new() { AutoSize = true, ForeColor = Ui.Ink, Margin = new Padding(0, 8, 12, 0) };
    readonly Button _screen = Ui.Ghost("切换屏幕");
    readonly Button _fullscreen = Ui.Ghost("全屏");
    readonly TextBox _adminUser = Ui.Box();
    readonly TextBox _adminPassword = Ui.Box(password: true);
    readonly Button _uac = Ui.Ghost("填入用户账户控制");
    readonly ComboBox _folder = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 88 };
    readonly Button _send = Ui.Ghost("传到对方");
    readonly Button _fetch = Ui.Ghost("取回文件");
    bool _fileBusy;
    readonly RemoteView _view = new();
    readonly System.Windows.Forms.Timer _paint = new() { Interval = 40 };
    readonly CancellationTokenSource _cancel = new();
    RfbClient? _client;
    int _sessionId;
    bool _closed;
    bool _filling;
    Rectangle _restore;
    FormBorderStyle _restoreBorder;
    int _screenCurrent = 1;
    int _screenCount = 1;

    public RemoteForm(DeskApi api, int computerId, string hostname)
    {
        _api = api;
        _computerId = computerId;
        Text = hostname;
        Font = Ui.Font;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1100, 760);
        MinimumSize = new Size(800, 520);
        BackColor = Color.Black;
        KeyPreview = true;
        var title = new Label
        {
            Text = hostname,
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 6, 12, 0),
        };
        _screen.Visible = false;
        _screen.Click += (_, _) => _client?.Cut("STUPIDIT SCREEN");
        _fullscreen.Click += (_, _) => ToggleFullscreen();
        var close = Ui.Primary("断开");
        close.Click += (_, _) => Close();
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0, 8, 8, 0),
            BackColor = Ui.Paper,
        };
        actions.Controls.Add(_screen);
        actions.Controls.Add(_fullscreen);
        actions.Controls.Add(close);
        var names = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = Ui.Paper,
            Padding = new Padding(12, 8, 0, 0),
        };
        names.Controls.Add(title);
        names.Controls.Add(_status);
        var bar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Ui.Paper };
        bar.Controls.Add(names);
        bar.Controls.Add(actions);
        _adminUser.PlaceholderText = "管理员账户";
        _adminPassword.PlaceholderText = "密码";
        _adminUser.Width = 180;
        _adminPassword.Width = 180;
        _uac.Enabled = false;
        _adminUser.TextChanged += (_, _) => SyncUac();
        _adminPassword.TextChanged += (_, _) => SyncUac();
        _uac.Click += (_, _) => SubmitUac();
        var credentials = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            WrapContents = false,
            BackColor = Ui.Paper,
            Padding = new Padding(12, 4, 0, 4),
        };
        _folder.Items.AddRange(new object[] { "桌面", "文档", "下载" });
        _folder.SelectedIndex = 0;
        _send.Enabled = false;
        _fetch.Enabled = false;
        _send.Click += async (_, _) => await SendFile();
        _fetch.Click += (_, _) => OpenFetch();
        credentials.Controls.Add(_adminUser);
        credentials.Controls.Add(_adminPassword);
        credentials.Controls.Add(_uac);
        credentials.Controls.Add(_folder);
        credentials.Controls.Add(_send);
        credentials.Controls.Add(_fetch);
        _view.Dock = DockStyle.Fill;
        _view.MouseDown += (_, e) => Pointer(e, true);
        _view.MouseUp += (_, e) => Pointer(e, false);
        _view.MouseMove += (_, e) => Pointer(e, false);
        _view.MouseWheel += (_, e) => Wheel(e);
        _paint.Tick += (_, _) => { if (_client != null) _view.RefreshFrom(_client); };
        Controls.Add(_view);
        Controls.Add(credentials);
        Controls.Add(bar);
        _status.Text = "正在等待对方允许…";
        Shown += async (_, _) => await Start();
        FormClosed += (_, _) => Shutdown();
    }

    async Task Start()
    {
        try
        {
            var session = await _api.Send("POST", "/api/remote/sessions/", new System.Text.Json.Nodes.JsonObject
            {
                ["computer"] = _computerId,
            });
            _sessionId = JsonText.Num(session, "id");
            while (!_cancel.IsCancellationRequested)
            {
                var detail = await _api.Get($"/api/remote/sessions/{_sessionId}/");
                var state = JsonText.Str(detail, "state");
                if (state is "accepted" or "active")
                {
                    await Connect();
                    return;
                }
                if (state == "rejected")
                {
                    _status.Text = "对方拒绝了远程控制";
                    return;
                }
                if (state is "expired" or "ended")
                {
                    _status.Text = "远程控制已结束";
                    return;
                }
                await Task.Delay(1000, _cancel.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // 窗口已关闭
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    async Task Connect()
    {
        var relay = _api.Settings.RelayUri();
        var token = Uri.EscapeDataString(_api.Token);
        var uri = new Uri($"{relay.AbsoluteUri.TrimEnd('/')}/remote/view/{_sessionId}?token={token}");
        var client = new RfbClient();
        _client = client;
        SyncUac();
        SyncFiles();
        client.Named += name =>
        {
            if (IsDisposed) return;
            BeginInvoke(() => ApplyName(name));
        };
        client.Closed += () =>
        {
            if (IsDisposed) return;
            BeginInvoke(() =>
            {
                if (!_closed) _status.Text = "远程控制已结束";
            });
        };
        _paint.Start();
        try
        {
            await client.Run(uri, _cancel.Token);
        }
        catch (OperationCanceledException)
        {
            // 断开
        }
    }

    void ApplyName(string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(name, @"^Stupidit (\d+)/(\d+)$");
        if (match.Success)
        {
            _screenCurrent = int.Parse(match.Groups[1].Value);
            _screenCount = int.Parse(match.Groups[2].Value);
            _screen.Text = $"切换屏幕 {_screenCurrent}/{_screenCount}";
            _screen.Visible = _screenCount > 1;
            _status.Text = "已连上，可以查看和操作";
            SyncFiles();
            return;
        }
        if (name == "Stupidit uac-live") _status.Text = "对方正在显示用户账户控制，可以直接输入管理员账户和密码";
        else if (name == "Stupidit uac") _status.Text = "对方正在显示用户账户控制。请先在那台电脑的托盘菜单里选择「启用 UAC 输入」，并允许一次管理员权限";
        else if (name == "Stupidit uac-sent") _status.Text = "已把管理员账户和密码填进用户账户控制";
        else if (name == "Stupidit uac-none") _status.Text = "现在没有用户账户控制窗口";
    }

    void SyncUac()
    {
        _uac.Enabled = _adminUser.Text.Trim().Length > 0 && _adminPassword.Text.Length > 0 && _client != null;
    }

    void SyncFiles()
    {
        var ready = _client != null && !_fileBusy;
        _send.Enabled = ready;
        _fetch.Enabled = ready;
        _folder.Enabled = ready;
    }

    string FolderKey()
    {
        return _folder.SelectedIndex switch
        {
            1 => "documents",
            2 => "downloads",
            _ => "desktop",
        };
    }

    async Task SendFile()
    {
        if (_client == null || _fileBusy || _sessionId == 0) return;
        using var dialog = new OpenFileDialog { Filter = "所有文件|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _fileBusy = true;
        SyncFiles();
        _status.Text = "正在传输文件…";
        try
        {
            var created = await _api.PostFile($"/api/remote/sessions/{_sessionId}/transfers/", dialog.FileName, FolderKey());
            var id = JsonText.Num(created, "id");
            _client.Cut("STUPIDIT FILE " + id);
            var done = await WaitTransfer(id);
            var state = JsonText.Str(done, "state");
            var message = JsonText.Str(done, "message");
            _status.Text = state == "done" ? (message.Length == 0 ? "已保存到对方电脑" : message) : (message.Length == 0 ? "文件传输失败" : message);
        }
        catch (DeskException ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _fileBusy = false;
            SyncFiles();
        }
    }

    void OpenFetch()
    {
        if (_client == null || _sessionId == 0) return;
        var labels = new[] { "桌面", "文档", "下载" };
        var form = new RemoteFileForm(_api, _sessionId, FolderKey(), labels[_folder.SelectedIndex], id => _client?.Cut("STUPIDIT FILE " + id));
        form.Show(this);
    }

    async Task<JsonNode?> WaitTransfer(int id)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            var row = await _api.Get($"/api/remote/sessions/{_sessionId}/transfers/{id}/");
            var state = JsonText.Str(row, "state");
            if (state is "done" or "ready" or "failed") return row;
            await Task.Delay(500);
        }
        throw new DeskException("文件传输失败");
    }

    void SubmitUac()
    {
        var user = _adminUser.Text.Trim();
        var password = _adminPassword.Text;
        if (user.Length == 0 || password.Length == 0 || _client == null) return;
        var json = JsonSerializer.Serialize(new Dictionary<string, string> { ["user"] = user, ["password"] = password });
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        _adminPassword.Clear();
        _client.Cut("STUPIDIT UAC " + payload);
    }

    void Pointer(MouseEventArgs e, bool focus)
    {
        if (focus) _view.Focus();
        if (_client == null || !_view.Map(e.Location, out var x, out var y)) return;
        _client.Pointer(x, y, Mask());
    }

    void Wheel(MouseEventArgs e)
    {
        if (_client == null || !_view.Map(e.Location, out var x, out var y)) return;
        var bit = (byte)(e.Delta > 0 ? 8 : 16);
        _client.Pointer(x, y, (byte)(Mask() | bit));
    }

    static byte Mask()
    {
        byte mask = 0;
        if ((Control.MouseButtons & MouseButtons.Left) != 0) mask |= 1;
        if ((Control.MouseButtons & MouseButtons.Middle) != 0) mask |= 2;
        if ((Control.MouseButtons & MouseButtons.Right) != 0) mask |= 4;
        return mask;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Typing()) return;
        if (e.KeyCode == Keys.Escape && _filling)
        {
            LeaveFullscreen();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        if (!Special(e, out var keysym) || _client == null) return;
        _client.Key(keysym, true);
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (Typing() || _client == null) return;
        if (!Special(e, out var keysym)) return;
        _client.Key(keysym, false);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (Typing() || _client == null || e.KeyChar < ' ') return;
        _client.Key(e.KeyChar, true);
        _client.Key(e.KeyChar, false);
        e.Handled = true;
    }

    bool Typing() => ActiveControl is TextBox;

    static bool Special(KeyEventArgs e, out uint keysym)
    {
        keysym = e.KeyCode switch
        {
            Keys.Back => 0xff08,
            Keys.Tab => 0xff09,
            Keys.Enter => 0xff0d,
            Keys.Escape => 0xff1b,
            Keys.Delete => 0xffff,
            Keys.Home => 0xff50,
            Keys.Left => 0xff51,
            Keys.Up => 0xff52,
            Keys.Right => 0xff53,
            Keys.Down => 0xff54,
            Keys.PageUp => 0xff55,
            Keys.PageDown => 0xff56,
            Keys.End => 0xff57,
            Keys.ShiftKey or Keys.LShiftKey => 0xffe1,
            Keys.RShiftKey => 0xffe2,
            Keys.ControlKey or Keys.LControlKey => 0xffe3,
            Keys.RControlKey => 0xffe4,
            Keys.Menu or Keys.LMenu => 0xffe9,
            Keys.RMenu => 0xffea,
            >= Keys.F1 and <= Keys.F12 => (uint)(0xffbe + (e.KeyCode - Keys.F1)),
            _ => 0,
        };
        return keysym != 0;
    }

    void ToggleFullscreen()
    {
        if (_filling) LeaveFullscreen();
        else
        {
            _restore = Bounds;
            _restoreBorder = FormBorderStyle;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            _filling = true;
            _fullscreen.Text = "退出全屏";
        }
    }

    void LeaveFullscreen()
    {
        WindowState = FormWindowState.Normal;
        FormBorderStyle = _restoreBorder;
        Bounds = _restore;
        _filling = false;
        _fullscreen.Text = "全屏";
    }

    void Shutdown()
    {
        if (_closed) return;
        _closed = true;
        _paint.Stop();
        _cancel.Cancel();
        var id = _sessionId;
        _sessionId = 0;
        if (id != 0) _ = _api.Send("POST", $"/api/remote/sessions/{id}/end/");
        _view.DisposeFrame();
    }
}

sealed class RemoteView : Control
{
    Bitmap? _bitmap;
    RectangleF _dest;

    public RemoteView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        BackColor = Color.Black;
    }

    public void RefreshFrom(RfbClient client)
    {
        var size = client.Size;
        if (size.Width < 1 || size.Height < 1) return;
        if (_bitmap == null || _bitmap.Width != size.Width || _bitmap.Height != size.Height)
        {
            _bitmap?.Dispose();
            _bitmap = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        }
        if (!client.CopyInto(_bitmap)) return;
        Invalidate();
    }

    public bool Map(Point point, out int x, out int y)
    {
        x = 0;
        y = 0;
        if (_bitmap == null || _dest.Width < 1 || _dest.Height < 1) return false;
        var fx = (point.X - _dest.X) / _dest.Width * _bitmap.Width;
        var fy = (point.Y - _dest.Y) / _dest.Height * _bitmap.Height;
        if (fx < 0 || fy < 0 || fx >= _bitmap.Width || fy >= _bitmap.Height) return false;
        x = (int)fx;
        y = (int)fy;
        return true;
    }

    public void DisposeFrame()
    {
        _bitmap?.Dispose();
        _bitmap = null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.Black);
        if (_bitmap == null) return;
        var scale = Math.Min((float)Width / _bitmap.Width, (float)Height / _bitmap.Height);
        var width = _bitmap.Width * scale;
        var height = _bitmap.Height * scale;
        _dest = new RectangleF((Width - width) / 2f, (Height - height) / 2f, width, height);
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
        e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        e.Graphics.DrawImage(_bitmap, _dest);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
    }
}
