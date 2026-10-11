namespace Stupidit.NetTest;

sealed class MainForm : Form
{
    readonly Label _intro = new() { AutoSize = false, Dock = DockStyle.Top, Height = 72 };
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
    bool _running;

    public MainForm()
    {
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

    async Task LoadConfigAsync()
    {
        try
        {
            var config = TestConfig.Load();
            var target = await ApiClient.LoadTargetsAsync(config);
            Tag = (config, target);
            var shares = target.Shares.Count == 0
                ? "没有配置共享文件"
                : string.Join("；", target.Shares.Select(item => Path.Combine(item.Unc, item.Filename)));
            _intro.Text = $"{target.FirmName}\r\nPing：{target.PingHost}    路由：{target.TracertHost}\r\n共享：{shares}";
            _start.Enabled = true;
        }
        catch (Exception ex)
        {
            _intro.Text = ex.Message;
        }
    }

    async Task RunAsync()
    {
        if (_running || Tag is not (TestConfig config, TargetConfig target)) return;
        _running = true;
        _start.Enabled = false;
        _result.Text = "";
        _log.Clear();
        try
        {
            var progress = new Progress<string>(line => _log.AppendText(line + Environment.NewLine));
            var records = await NetworkTester.RunAsync(target, progress, CancellationToken.None);
            var domain = Environment.UserDomainName;
            var user = Environment.UserName;
            if (!string.IsNullOrWhiteSpace(domain) && !domain.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                user = domain + "\\" + user;
            var count = await ApiClient.UploadAsync(config, Environment.MachineName, user, records);
            _result.ForeColor = Color.FromArgb(23, 122, 98);
            _result.Text = $"已上传 {count} 条记录";
            _log.AppendText(_result.Text + Environment.NewLine);
        }
        catch (Exception ex)
        {
            _result.ForeColor = Color.FromArgb(180, 35, 24);
            _result.Text = ex.Message;
            _log.AppendText(ex.Message + Environment.NewLine);
        }
        finally
        {
            _running = false;
            _start.Enabled = Tag != null;
        }
    }
}
