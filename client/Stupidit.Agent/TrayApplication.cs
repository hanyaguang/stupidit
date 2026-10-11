namespace Stupidit.Agent;

public sealed class TrayApplication : ApplicationContext
{
    readonly NotifyIcon _icon;
    readonly System.Windows.Forms.Timer _timer = new();
    readonly CancellationTokenSource _remoteStop = new();
    AgentConfig _config;
    bool _reporting;
    bool _checkingUpdate;

    public TrayApplication()
    {
        _config = AgentConfig.Load();
        _icon = new NotifyIcon
        {
            Icon = AppIcon.Create(),
            Visible = true,
            Text = TipText(),
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("更新", null, (_, _) => _ = ReportAsync());
        menu.Items.Add("本机信息", null, (_, _) => ShowStatus());
        menu.Items.Add("网络测试", null, (_, _) => ShowNetTest());
        menu.Items.Add("设置", null, (_, _) => ShowSettings());
        menu.Items.Add("升级客户端", null, (_, _) => _ = CheckUpdateAsync(interactive: true));
        menu.Items.Add("启用 UAC 输入", null, (_, _) => DesktopServiceHost.PromptInstall());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitThread());
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => ShowStatus();

        _timer.Tick += (_, _) => _ = ReportAsync();
        ApplyInterval();
        _timer.Start();

        var startup = new System.Windows.Forms.Timer { Interval = 2500 };
        startup.Tick += (_, _) =>
        {
            startup.Stop();
            startup.Dispose();
            _config.EnsureDeviceKey();
            RemoteWorker.Start(SynchronizationContext.Current!, _remoteStop.Token, () => _config);
            if (string.IsNullOrWhiteSpace(_config.Token))
            {
                _icon.ShowBalloonTip(4000, "信息系统", "尚未登录，请先打开设置并登录后台账号。", ToolTipIcon.Info);
                return;
            }
            _ = ReportAsync();
            _ = CheckUpdateAsync(interactive: false);
        };
        startup.Start();
    }

    void ApplyInterval()
    {
        _timer.Interval = Math.Clamp(_config.IntervalMinutes, 5, 1440) * 60 * 1000;
    }

    string TipText()
    {
        var text = string.IsNullOrWhiteSpace(_config.LastReportMessage)
            ? "信息系统客户端"
            : "信息系统 " + _config.LastReportMessage;
        return text.Length <= 63 ? text : text[..63];
    }

    void ShowSettings()
    {
        using var form = new SettingsForm(_config);
        if (form.ShowDialog() != DialogResult.OK) return;
        _config = form.Config;
        ApplyInterval();
        _icon.Text = TipText();
    }

    void ShowNetTest()
    {
        using var form = new NetTestForm(_config);
        form.ShowDialog();
    }

    void ShowStatus()
    {
        using var form = new StatusForm();
        form.ShowResult(_config);
        form.ReportRequested += async () =>
        {
            await ReportAsync();
            if (!form.IsDisposed) form.ShowResult(_config);
        };
        form.ShowDialog();
    }

    async Task CheckUpdateAsync(bool interactive)
    {
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        try
        {
            var result = await AgentClient.CheckUpdateAsync(_config);
            if (!result.Ok)
            {
                if (interactive)
                    MessageBox.Show(result.Message, "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!result.Available)
            {
                if (interactive)
                    MessageBox.Show(result.Message, "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!interactive)
            {
                _icon.ShowBalloonTip(6000, "信息系统", result.Message + "，可在托盘菜单里升级客户端。", ToolTipIcon.Info);
                return;
            }
            var answer = MessageBox.Show(
                result.Message + "，是否现在升级？升级时客户端会退出，安装完成后自动重新打开。",
                "信息系统",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            using var form = new UpdateDownloadForm(_config);
            if (form.ShowDialog() != DialogResult.OK || string.IsNullOrWhiteSpace(form.InstallerPath)) return;
            AgentUpdate.LaunchInstaller(form.InstallerPath);
            ExitThread();
        }
        catch (Exception ex)
        {
            if (interactive)
                MessageBox.Show(ex.Message, "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _checkingUpdate = false;
        }
    }

    async Task ReportAsync()
    {
        if (_reporting) return;
        _reporting = true;
        try
        {
            var result = await AgentClient.ReportAsync(_config);
            _config.LastReportAt = DateTimeOffset.Now;
            _config.LastReportOk = result.Ok;
            _config.LastReportMessage = result.Message;
            _config.Save();
            _icon.Text = TipText();
            _icon.ShowBalloonTip(3000, "信息系统", result.Message, result.Ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }
        finally
        {
            _reporting = false;
        }
    }

    protected override void ExitThreadCore()
    {
        _remoteStop.Cancel();
        _timer.Stop();
        _icon.Visible = false;
        _icon.Dispose();
        base.ExitThreadCore();
    }
}
