namespace Stupidit.Agent;

public sealed class SettingsForm : Form
{
    readonly TextBox _server = new() { Width = 280 };
    readonly TextBox _username = new() { Width = 280 };
    readonly TextBox _password = new() { Width = 280, UseSystemPasswordChar = true };
    readonly TextBox _companyCode = new() { Width = 280, MaxLength = 32 };
    readonly NumericUpDown _interval = new() { Minimum = 5, Maximum = 1440, Width = 80 };
    readonly CheckBox _startup = new() { Text = "登录 Windows 后自动启动", AutoSize = true };
    readonly Label _hint = new() { AutoSize = true, ForeColor = Color.FromArgb(82, 96, 109) };
    readonly Button _save = new() { Text = "保存", Width = 88, Height = 32 };
    readonly Button _cancel = new() { Text = "取消", Width = 88, Height = 32, DialogResult = DialogResult.Cancel };

    public AgentConfig Config { get; private set; }

    public SettingsForm(AgentConfig config)
    {
        Config = config;
        Text = "客户端设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(430, 320);
        Font = new Font("Microsoft YaHei UI", 9F);
        Icon = AppIcon.Create();
        CancelButton = _cancel;

        _server.Text = config.ServerUrl;
        _username.Text = config.Username;
        _companyCode.Text = config.CompanyCode;
        _interval.Value = Math.Clamp(config.IntervalMinutes, 5, 1440);
        _startup.Checked = config.StartWithWindows;
        _hint.Text = string.IsNullOrWhiteSpace(config.Token)
            ? "使用后台账号登录。密码只用于本次登录，不会保存。"
            : "已登录。密码留空则继续使用当前登录。";

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 2,
            RowCount = 8,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < 8; row++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        AddRow(layout, 0, "服务器", _server);
        AddRow(layout, 1, "用户名", _username);
        AddRow(layout, 2, "密码", _password);
        AddRow(layout, 3, "公司代码", _companyCode);
        AddRow(layout, 4, "间隔(分钟)", _interval);
        layout.Controls.Add(_startup, 1, 5);
        layout.SetColumnSpan(_hint, 2);
        layout.Controls.Add(_hint, 0, 6);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Fill,
            WrapContents = false,
        };
        _save.Click += async (_, _) => await SaveAsync();
        _save.BackColor = Color.FromArgb(100, 150, 126);
        _save.ForeColor = Color.White;
        _save.FlatStyle = FlatStyle.Flat;
        _save.FlatAppearance.BorderSize = 0;
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_save);
        layout.Controls.Add(buttons, 0, 7);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        AcceptButton = _save;
    }

    static void AddRow(TableLayoutPanel layout, int row, string label, Control input)
    {
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 0, 0) }, 0, row);
        input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        layout.Controls.Add(input, 1, row);
    }

    async Task SaveAsync()
    {
        var server = _server.Text.Trim();
        if (!server.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !server.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "服务器地址需要以 http:// 或 https:// 开头。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var companyCode = AgentConfig.NormalizeCode(_companyCode.Text);
        if (string.IsNullOrWhiteSpace(companyCode))
        {
            MessageBox.Show(this, "请填写公司代码。代码在网页的用户视图里登记。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _save.Enabled = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(_password.Text))
            {
                var login = await AgentClient.LoginAsync(server, _username.Text.Trim(), _password.Text);
                if (!login.Ok)
                {
                    MessageBox.Show(this, login.Message, "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                Config.Token = login.Token;
                Config.Username = login.Username;
            }
            else if (string.IsNullOrWhiteSpace(Config.Token))
            {
                MessageBox.Show(this, "请填写密码以登录后台。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            else
            {
                Config.Username = _username.Text.Trim();
            }

            Config.ServerUrl = server;
            Config.CompanyCode = companyCode;
            Config.IntervalMinutes = (int)_interval.Value;
            Config.StartWithWindows = _startup.Checked;
            Config.Save();
            StartupRegistration.Apply(Config.StartWithWindows);
            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            if (!IsDisposed) _save.Enabled = true;
        }
    }
}
