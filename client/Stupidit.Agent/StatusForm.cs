namespace Stupidit.Agent;

public sealed class StatusForm : Form
{
    readonly Label _body = new()
    {
        AutoSize = false,
        Dock = DockStyle.Fill,
        Padding = new Padding(4),
    };
    readonly Button _report = new() { Text = "更新", Width = 88, Height = 32 };
    readonly Label _result = new() { AutoSize = true, Padding = new Padding(0, 8, 0, 0) };

    public event Func<Task>? ReportRequested;

    public StatusForm()
    {
        Text = "本机信息";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 360);
        Font = new Font("Microsoft YaHei UI", 9F);
        Icon = AppIcon.Create();

        _body.Text = "正在读取本机信息…";
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 72,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(12, 8, 12, 12),
        };
        _report.BackColor = Color.FromArgb(100, 150, 126);
        _report.ForeColor = Color.White;
        _report.FlatStyle = FlatStyle.Flat;
        _report.FlatAppearance.BorderSize = 0;
        _report.Click += async (_, _) =>
        {
            if (ReportRequested == null) return;
            _report.Enabled = false;
            try
            {
                await ReportRequested();
            }
            finally
            {
                if (!IsDisposed) _report.Enabled = true;
            }
        };
        var close = new Button { Text = "关闭", Width = 88, Height = 32, DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(_report);
        buttons.Controls.Add(close);
        buttons.Controls.Add(_result);
        Controls.Add(_body);
        Controls.Add(buttons);
        CancelButton = close;
        Load += async (_, _) => await LoadMachineAsync();
    }

    public void ShowResult(AgentConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.LastReportMessage))
        {
            _result.Text = "";
            return;
        }
        var when = config.LastReportAt?.LocalDateTime.ToString("MM-dd HH:mm") ?? "";
        _result.ForeColor = config.LastReportOk ? Color.FromArgb(15, 123, 58) : Color.FromArgb(180, 35, 24);
        _result.Text = $"{when} {config.LastReportMessage}";
    }

    async Task LoadMachineAsync()
    {
        try
        {
            var info = await Task.Run(MachineInfo.Read);
            var code = AgentConfig.NormalizeCode(AgentConfig.Load().CompanyCode);
            var company = string.IsNullOrWhiteSpace(code) ? "尚未填写，请先打开设置" : code;
            _body.Text =
                $"客户端版本：{AgentClient.VersionText}\r\n" +
                $"公司代码：{company}\r\n" +
                $"计算机名：{info.Hostname}\r\n" +
                $"SN：{info.Sn}\r\n" +
                $"IP：{info.Ip}\r\n" +
                $"系统用户名：{info.ComputerUsernames}\r\n" +
                $"CPU：{info.Cpu}\r\n" +
                $"内存：{info.Ram}\r\n" +
                $"显卡：{info.GraphicCard}\r\n" +
                $"主板：{info.Motherboard}\r\n" +
                $"型号：{info.Model}\r\n\r\n" +
                "更新时按公司代码归入对应公司，并按 SN 更新已有电脑。购买日期、使用者和备注仍在网页里维护。";
        }
        catch (Exception ex)
        {
            _body.Text = ex.Message;
        }
    }
}
