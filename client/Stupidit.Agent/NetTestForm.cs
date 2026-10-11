using System.Text.Json;

using Stupidit.NetTest;

namespace Stupidit.Agent;

public sealed class NetTestForm : Form
{
    readonly AgentConfig _config;
    readonly Label _intro = new() { AutoSize = false, Dock = DockStyle.Top, Height = 72, Padding = new Padding(12, 12, 12, 0) };
    readonly TextBox _log = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9F),
    };
    readonly Button _start = new() { Text = "开始测试", Width = 108, Height = 32 };
    readonly Label _result = new() { AutoSize = true, Padding = new Padding(12, 8, 0, 0) };
    TargetConfig? _target;
    bool _running;
    CancellationTokenSource? _cancel;

    public NetTestForm(AgentConfig config)
    {
        _config = config;
        Text = "网络测试";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 460);
        Font = new Font("Microsoft YaHei UI", 9F);
        Icon = AppIcon.Create();
        _intro.Text = "正在读取测试配置…";
        _start.Enabled = false;
        _start.Click += async (_, _) => await RunAsync();
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            Padding = new Padding(12, 8, 12, 8),
        };
        buttons.Controls.Add(_start);
        buttons.Controls.Add(_result);
        Controls.Add(_log);
        Controls.Add(buttons);
        Controls.Add(_intro);
        Load += async (_, _) => await LoadConfigAsync();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cancel?.Cancel();
        base.OnFormClosing(e);
    }

    async Task LoadConfigAsync()
    {
        try
        {
            _target = await AgentClient.LoadNetTestAsync(_config);
            var shares = _target.Shares.Count == 0
                ? "没有配置共享文件"
                : string.Join("；", _target.Shares.Select(item => Path.Combine(item.Unc, item.Filename)));
            _intro.Text = $"{_target.FirmName}\r\nPing：{_target.PingHost}    路由：{_target.TracertHost}\r\n共享：{shares}";
            _start.Enabled = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException or JsonException)
        {
            _intro.Text = ex.Message;
        }
    }

    async Task RunAsync()
    {
        if (_running || _target == null) return;
        _running = true;
        _start.Enabled = false;
        _result.Text = "";
        _log.Clear();
        _cancel = new CancellationTokenSource();
        try
        {
            var progress = new Progress<string>(line =>
            {
                if (!IsDisposed) _log.AppendText(line + Environment.NewLine);
            });
            var records = await NetworkTester.RunAsync(_target, progress, _cancel.Token);
            if (IsDisposed || _cancel.IsCancellationRequested) return;
            var domain = Environment.UserDomainName;
            var user = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(domain) && !domain.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                user = domain + "\\" + user;
            var count = await AgentClient.UploadNetTestAsync(_config, Environment.MachineName, user, records);
            if (IsDisposed) return;
            _result.ForeColor = Color.FromArgb(23, 122, 98);
            _result.Text = $"已上传 {count} 条记录";
            _log.AppendText(_result.Text + Environment.NewLine);
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) _log.AppendText("已取消" + Environment.NewLine);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _result.ForeColor = Color.FromArgb(180, 35, 24);
            _result.Text = ex.Message;
            _log.AppendText(ex.Message + Environment.NewLine);
        }
        finally
        {
            _running = false;
            if (!IsDisposed) _start.Enabled = _target != null;
        }
    }
}
