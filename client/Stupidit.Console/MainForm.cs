namespace Stupidit.Console;

sealed class MainForm : Form
{
    readonly DeskApi _api;
    readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Ui.Paper, Padding = new Padding(18) };
    readonly Label _who = new() { ForeColor = Ui.Gold, AutoSize = true };
    readonly Dictionary<string, Button> _nav = new();
    Button? _accounts;
    readonly Dictionary<string, Func<UserControl>> _pages = new();
    UserControl? _current;

    public bool SwitchUser { get; private set; }

    public MainForm(DeskApi api)
    {
        _api = api;
        Text = "信息系统";
        Font = Ui.Font;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1280, 800);
        MinimumSize = new Size(960, 640);
        BackColor = Ui.Paper;
        api.SessionEnded += () =>
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(ForceLogin);
                return;
            }
            ForceLogin();
        };

        var side = new Panel { Dock = DockStyle.Left, Width = 210, BackColor = Ui.Side, Padding = new Padding(14) };
        var brand = new Label
        {
            Text = "信息系统\n资产管理",
            ForeColor = Color.White,
            Font = new Font(Ui.Font.FontFamily, 14f, FontStyle.Bold),
            AutoSize = true,
            Dock = DockStyle.Top,
            Height = 64,
            Padding = new Padding(8, 8, 8, 18),
        };
        var links = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Ui.Side,
            Padding = new Padding(0, 12, 0, 0),
        };
        links.Controls.Add(Nav("电脑", () => new ComputersPage(api)));
        links.Controls.Add(Nav("人员", () => new PeoplePage(api)));
        links.Controls.Add(Nav("分配", () => new AssignmentsPage(api)));
        links.Controls.Add(Nav("网测", () => new NetTestPage(api)));
        _accounts = Nav("账号", () => new AccountsPage(api));
        _accounts.Visible = false;
        links.Controls.Add(_accounts);

        var foot = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            WrapContents = false,
            BackColor = Ui.Side,
            Padding = new Padding(8, 12, 8, 8),
        };
        _who.Margin = new Padding(0, 0, 0, 8);
        var password = SideButton("修改密码");
        var logout = SideButton("退出");
        password.Click += (_, _) => new PasswordForm(api).ShowDialog(this);
        logout.Click += async (_, _) =>
        {
            await api.Logout();
            SwitchUser = true;
            Close();
        };
        foot.Controls.Add(_who);
        foot.Controls.Add(password);
        foot.Controls.Add(logout);
        side.Controls.Add(links);
        side.Controls.Add(foot);
        side.Controls.Add(brand);
        Controls.Add(_content);
        Controls.Add(side);
        Shown += async (_, _) =>
        {
            try { await api.LoadMe(); }
            catch (Exception) { /* 名称留空，页面仍可使用 */ }
            _who.Text = api.Username;
            if (_accounts != null) _accounts.Visible = api.Staff;
            ShowPage("电脑");
        };
    }

    Button Nav(string name, Func<UserControl> create)
    {
        var button = SideButton(name);
        button.Width = 168;
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Click += (_, _) => ShowPage(name);
        _nav[name] = button;
        _pages[name] = create;
        return button;
    }

    static Button SideButton(string text)
    {
        var button = new Button
        {
            Text = text,
            Width = 168,
            Height = 38,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.FromArgb(236, 230, 220),
            BackColor = Ui.Side,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 2, 0, 2),
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    void ShowPage(string name)
    {
        foreach (var pair in _nav)
        {
            var active = pair.Key == name;
            pair.Value.BackColor = active ? Ui.Gold : Ui.Side;
            pair.Value.ForeColor = active ? Ui.Ink : Color.FromArgb(236, 230, 220);
        }
        if (_current != null && _current.Tag as string == name) return;
        _content.Controls.Clear();
        _current?.Dispose();
        var page = _pages[name]();
        page.Tag = name;
        page.Dock = DockStyle.Fill;
        _content.Controls.Add(page);
        _current = page;
    }

    void ForceLogin()
    {
        if (SwitchUser) return;
        SwitchUser = true;
        Close();
    }
}
