namespace Stupidit.Console;

sealed class LoginForm : Form
{
    readonly DeskApi _api;
    readonly TextBox _server = Ui.Box();
    readonly TextBox _username = Ui.Box(150);
    readonly TextBox _password = Ui.Box(password: true);
    readonly Label _error = Ui.ErrorLabel();
    readonly Button _submit = Ui.Primary("登录");

    public LoginForm(DeskApi api)
    {
        _api = api;
        Text = "信息系统";
        Font = Ui.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(440, 390);
        BackColor = Ui.Paper;
        AcceptButton = _submit;

        var title = new Label
        {
            Text = "信息系统",
            Font = new Font(Ui.Font.FontFamily, 18f, FontStyle.Bold),
            AutoSize = true,
            ForeColor = Ui.Ink,
        };
        var intro = Ui.TextLabel("使用后台账号进入资产管理。", muted: true);
        _server.Text = api.Settings.ApiBase;
        _server.Width = 360;
        _username.Width = 360;
        _password.Width = 360;
        _submit.Click += async (_, _) => await Submit();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(28),
            ColumnCount = 1,
            RowCount = 10,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(intro, 0, 1);
        layout.Controls.Add(Ui.TextLabel("服务器"), 0, 2);
        layout.Controls.Add(_server, 0, 3);
        layout.Controls.Add(Ui.TextLabel("用户名"), 0, 4);
        layout.Controls.Add(_username, 0, 5);
        layout.Controls.Add(Ui.TextLabel("密码"), 0, 6);
        layout.Controls.Add(_password, 0, 7);
        layout.Controls.Add(_error, 0, 8);
        layout.Controls.Add(_submit, 0, 9);
        Controls.Add(layout);
    }

    async Task Submit()
    {
        _error.Text = "";
        var server = _server.Text.Trim().TrimEnd('/');
        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            _error.Text = "请填写服务器地址，例如 http://127.0.0.1:8000";
            return;
        }
        if (_username.Text.Trim().Length == 0 || _password.Text.Length == 0)
        {
            _error.Text = "请填写用户名和密码";
            return;
        }
        _submit.Enabled = false;
        _submit.Text = "登录中…";
        try
        {
            _api.Settings.ApiBase = server;
            await _api.Login(_username.Text.Trim(), _password.Text);
            _password.Clear();
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
            _submit.Enabled = true;
            _submit.Text = "登录";
        }
    }
}

sealed class PasswordForm : Form
{
    readonly DeskApi _api;
    readonly TextBox _old = Ui.Box(password: true);
    readonly TextBox _next = Ui.Box(password: true);
    readonly TextBox _confirm = Ui.Box(password: true);
    readonly Label _error = Ui.ErrorLabel();
    readonly Button _save = Ui.Primary("保存");

    public PasswordForm(DeskApi api)
    {
        _api = api;
        Text = "修改密码";
        Font = Ui.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(420, 340);
        BackColor = Ui.Paper;
        var cancel = Ui.Ghost("取消");
        cancel.Click += (_, _) => Close();
        CancelButton = cancel;
        AcceptButton = _save;
        _old.Width = _next.Width = _confirm.Width = 340;
        _save.Click += async (_, _) => await Submit();

        var hint = Ui.TextLabel("新密码至少 8 位，不能与用户名过于相似，也不能是常见密码或纯数字。", muted: true);
        hint.MaximumSize = new Size(360, 0);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        buttons.Controls.Add(_save);
        buttons.Controls.Add(cancel);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.Controls.Add(hint, 0, 0);
        layout.Controls.Add(Ui.TextLabel("当前密码"), 0, 1);
        layout.Controls.Add(_old, 0, 2);
        layout.Controls.Add(Ui.TextLabel("新密码"), 0, 3);
        layout.Controls.Add(_next, 0, 4);
        layout.Controls.Add(Ui.TextLabel("确认新密码"), 0, 5);
        layout.Controls.Add(_confirm, 0, 6);
        layout.Controls.Add(_error, 0, 7);
        layout.Controls.Add(buttons, 0, 8);
        Controls.Add(layout);
    }

    async Task Submit()
    {
        _error.Text = "";
        _save.Enabled = false;
        try
        {
            await _api.Send("POST", "/api/auth/password/", new System.Text.Json.Nodes.JsonObject
            {
                ["old_password"] = _old.Text,
                ["new_password"] = _next.Text,
                ["confirm_password"] = _confirm.Text,
            });
            _old.Clear();
            _next.Clear();
            _confirm.Clear();
            MessageBox.Show(this, "密码已更新，当前登录仍然有效。", "信息系统", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
            _save.Enabled = true;
        }
    }
}
