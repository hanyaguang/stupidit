using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class ComputersPage : UserControl
{
    readonly DeskApi _api;
    readonly ComboBox _firms = Ui.ListBox();
    readonly TextBox _search = Ui.Box();
    readonly DataGridView _grid = Ui.Grid();
    readonly Label _error = Ui.ErrorLabel();
    readonly Label _empty = Ui.TextLabel("", muted: true);
    readonly Button _remote = Ui.Primary("远程控制");
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 8000 };
    JsonArray _rows = new();
    bool _busy;

    public ComputersPage(DeskApi api)
    {
        _api = api;
        Dock = DockStyle.Fill;
        BackColor = Ui.Paper;
        _search.PlaceholderText = "搜索计算机名、SN、IP、公司、使用者或型号";
        _search.Width = 360;
        _firms.Width = 180;
        _search.TextChanged += (_, _) => Bind();
        _firms.SelectedIndexChanged += (_, _) => Bind();
        _remote.Click += (_, _) => OpenRemote();
        var edit = Ui.Ghost("编辑");
        var remove = Ui.DangerButton("删除");
        var add = Ui.Primary("新增电脑");
        edit.Click += (_, _) => EditSelected();
        remove.Click += async (_, _) => await RemoveSelected();
        add.Click += async (_, _) => await Edit(null);
        _grid.CellDoubleClick += (_, _) => EditSelected();
        _grid.SelectionChanged += (_, _) => SyncRemote();
        foreach (var header in new[] { "计算机名", "在线", "所属公司", "SN", "IP", "系统用户名", "当前使用者", "CPU", "内存", "显卡", "主板", "型号", "购买日期", "报废日期", "备注" })
            _grid.Columns.Add(Ui.Column(header, header is "备注" or "CPU" or "显卡" or "主板" ? 140 : 90));
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        foreach (DataGridViewColumn column in _grid.Columns) column.Width = column.HeaderText is "备注" or "CPU" ? 160 : 110;

        var head = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 0, 8) };
        var title = new Label { Text = "电脑视图", AutoSize = true, Font = new Font(Font.FontFamily, 16f, FontStyle.Bold), Margin = new Padding(0, 4, 16, 0) };
        head.Controls.Add(title);
        head.Controls.Add(add);
        var intro = Ui.TextLabel("登记电脑配置、序列号、购买和报废日期。报废日期留空表示仍在使用。客户端更新后显示在线，超过两个上报间隔没有更新则显示离线；从未更新过的电脑显示未上报。", muted: true);
        intro.Dock = DockStyle.Top;
        intro.AutoSize = false;
        intro.Height = 42;
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 8, 0, 8) };
        tools.Controls.Add(_firms);
        tools.Controls.Add(_search);
        tools.Controls.Add(_remote);
        tools.Controls.Add(edit);
        tools.Controls.Add(remove);
        var note = new Panel { Dock = DockStyle.Top, Height = 28 };
        note.Controls.Add(_error);
        note.Controls.Add(_empty);
        Controls.Add(_grid);
        Controls.Add(note);
        Controls.Add(tools);
        Controls.Add(intro);
        Controls.Add(head);
        _timer.Tick += async (_, _) =>
        {
            if (_busy) return;
            await Reload(silent: true);
        };
        _timer.Start();
        _ = Reload(silent: false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }

    async Task Reload(bool silent)
    {
        try
        {
            if (!silent) _error.Text = "";
            var computers = await _api.GetArray("/api/computers/");
            var firms = await _api.GetArray("/api/firms/");
            var selected = (_firms.SelectedItem as Pick)?.Id;
            _firms.SelectedIndexChanged -= OnFirm;
            _firms.Items.Clear();
            _firms.Items.Add(new Pick(0, "全部公司"));
            foreach (var firm in firms)
                _firms.Items.Add(new Pick(JsonText.Num(firm, "id"), JsonText.Str(firm, "name")));
            var index = 0;
            for (var i = 0; i < _firms.Items.Count; i++)
            {
                if (_firms.Items[i] is Pick pick && pick.Id == selected) index = i;
            }
            _firms.SelectedIndex = index;
            _firms.SelectedIndexChanged += OnFirm;
            _rows = computers;
            Bind();
        }
        catch (Exception ex)
        {
            if (!silent) _error.Text = ex.Message;
        }
    }

    void OnFirm(object? sender, EventArgs e) => Bind();

    void Bind()
    {
        var selected = SelectedId();
        var firm = (_firms.SelectedItem as Pick)?.Id ?? 0;
        var keyword = _search.Text.Trim();
        _grid.Rows.Clear();
        var shown = 0;
        foreach (var item in _rows)
        {
            if (item is not JsonObject row) continue;
            if (firm != 0 && JsonText.Num(row, "firm") != firm) continue;
            if (keyword.Length > 0 && !Hay(row).Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
            var online = Online(row);
            var index = _grid.Rows.Add(
                JsonText.Str(row, "hostname"),
                online,
                OrDash(JsonText.Str(row, "firm_name")),
                OrDash(JsonText.Str(row, "sn")),
                JsonText.Str(row, "ip"),
                JsonText.Str(row, "computerusernames"),
                Owner(row),
                JsonText.Str(row, "cpu"),
                JsonText.Str(row, "ram"),
                JsonText.Str(row, "graphiccard"),
                JsonText.Str(row, "motherboard"),
                JsonText.Str(row, "model"),
                OrDash(JsonText.Str(row, "purchasedate")),
                OrDash(JsonText.Str(row, "scrapdate")),
                OrDash(JsonText.Str(row, "remark")));
            _grid.Rows[index].Tag = row;
            _grid.Rows[index].Cells[1].ToolTipText = Seen(row);
            shown++;
            if (JsonText.Num(row, "id") == selected) _grid.Rows[index].Selected = true;
        }
        _empty.Text = _rows.Count == 0 ? "还没有电脑记录。" : shown == 0 ? "没有匹配的电脑。" : "";
        SyncRemote();
    }

    void SyncRemote()
    {
        var row = Current();
        _remote.Enabled = row != null && JsonText.Flag(row, "remote_ready");
    }

    void OpenRemote()
    {
        var row = Current();
        if (row == null || !JsonText.Flag(row, "remote_ready"))
        {
            _error.Text = "客户端还没有连上远程控制";
            return;
        }
        _busy = true;
        using var remote = new RemoteForm(_api, JsonText.Num(row, "id"), JsonText.Str(row, "hostname"));
        remote.ShowDialog(FindForm());
        _busy = false;
    }

    void EditSelected()
    {
        var row = Current();
        if (row != null) _ = Edit(row);
    }

    async Task Edit(JsonObject? row)
    {
        _busy = true;
        try
        {
            var employees = await _api.GetArray("/api/employees/");
            var firms = await _api.GetArray("/api/firms/");
            using var dialog = new ComputerDialog(row, firms, employees);
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK || dialog.Payload == null) return;
            if (row == null) await _api.Send("POST", "/api/computers/", dialog.Payload);
            else await _api.Send("PATCH", $"/api/computers/{JsonText.Num(row, "id")}/", dialog.Payload);
            await Reload(silent: false);
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    async Task RemoveSelected()
    {
        var row = Current();
        if (row == null) return;
        var name = JsonText.Str(row, "hostname");
        if (!Ui.Confirm(FindForm()!, $"确定删除电脑「{name}」？")) return;
        try
        {
            await _api.Send("DELETE", $"/api/computers/{JsonText.Num(row, "id")}/");
            await Reload(silent: false);
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }

    JsonObject? Current() => _grid.CurrentRow?.Tag as JsonObject;

    int SelectedId() => Current() == null ? 0 : JsonText.Num(Current(), "id");

    static string Hay(JsonObject row)
    {
        return string.Join(" ",
            JsonText.Str(row, "hostname"), JsonText.Str(row, "sn"), JsonText.Str(row, "ip"),
            JsonText.Str(row, "owner_name"), JsonText.Str(row, "firm_name"), JsonText.Str(row, "firm_code"),
            JsonText.Str(row, "model"), JsonText.Str(row, "remark"), JsonText.Str(row, "computerusernames"),
            JsonText.Str(row, "cpu"), Online(row));
    }

    static string Online(JsonObject row) => JsonText.Str(row, "online") switch
    {
        "online" => "在线",
        "offline" => "离线",
        _ => "未上报",
    };

    static string Seen(JsonObject row)
    {
        var seen = JsonText.Str(row, "last_seen");
        return seen.Length == 0 ? "还没有客户端更新" : "最近更新：" + JsonText.When(seen);
    }

    static string Owner(JsonObject row)
    {
        var name = JsonText.Str(row, "owner_name");
        return name.Length == 0 ? "未分配" : name;
    }

    static string OrDash(string value) => value.Length == 0 ? "—" : value;
}

sealed class ComputerDialog : Form
{
    public JsonObject? Payload { get; private set; }
    readonly TextBox _hostname = Ui.Box(64);
    readonly TextBox _sn = Ui.Box(128);
    readonly TextBox _ip = Ui.Box(64);
    readonly TextBox _account = Ui.Box(128);
    readonly ComboBox _firm = Ui.ListBox();
    readonly ComboBox _user = Ui.ListBox();
    readonly TextBox _cpu = Ui.Box(160);
    readonly TextBox _ram = Ui.Box(64);
    readonly TextBox _gpu = Ui.Box(160);
    readonly TextBox _board = Ui.Box(160);
    readonly TextBox _model = Ui.Box(160);
    readonly DateTimePicker _bought = Ui.Date(optional: false);
    readonly DateTimePicker _scrap = Ui.Date(optional: true);
    readonly TextBox _remark = new() { Width = 580, Height = 64, Multiline = true, ScrollBars = ScrollBars.Vertical };
    readonly Label _error = Ui.ErrorLabel();

    public ComputerDialog(JsonObject? row, JsonArray firms, JsonArray employees)
    {
        Text = row == null ? "新增电脑" : "编辑电脑";
        Font = Ui.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(680, 560);
        BackColor = Ui.Paper;
        _firm.Items.Add(new Pick(0, "请选择"));
        foreach (var firm in firms)
            _firm.Items.Add(new Pick(JsonText.Num(firm, "id"), $"{JsonText.Str(firm, "name")}（{JsonText.Str(firm, "code")}）"));
        _user.Items.Add(new Pick(0, "未分配"));
        foreach (var employee in employees)
            _user.Items.Add(new Pick(JsonText.Num(employee, "id"), JsonText.Str(employee, "username")));
        _firm.SelectedIndex = 0;
        _user.SelectedIndex = 0;
        if (row != null)
        {
            _hostname.Text = JsonText.Str(row, "hostname");
            _sn.Text = JsonText.Str(row, "sn");
            _ip.Text = JsonText.Str(row, "ip");
            _account.Text = JsonText.Str(row, "computerusernames");
            _cpu.Text = JsonText.Str(row, "cpu");
            _ram.Text = JsonText.Str(row, "ram");
            _gpu.Text = JsonText.Str(row, "graphiccard");
            _board.Text = JsonText.Str(row, "motherboard");
            _model.Text = JsonText.Str(row, "model");
            _remark.Text = JsonText.Str(row, "remark");
            Ui.SetDay(_bought, JsonText.Str(row, "purchasedate"));
            Ui.SetDay(_scrap, JsonText.Str(row, "scrapdate"));
            Select(_firm, JsonText.Num(row, "firm"));
            Select(_user, JsonText.Num(row, "username"));
        }
        var save = Ui.Primary("保存");
        var cancel = Ui.Ghost("取消");
        AcceptButton = save;
        CancelButton = cancel;
        cancel.Click += (_, _) => Close();
        save.Click += (_, _) => Save();
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var field = 0;
        void AddField(string label, Control input)
        {
            var wrap = new Panel { Height = 58, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0) };
            var caption = Ui.TextLabel(label);
            caption.Dock = DockStyle.Top;
            input.Dock = DockStyle.Top;
            wrap.Controls.Add(input);
            wrap.Controls.Add(caption);
            var row = field / 2;
            while (grid.RowCount <= row)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
                grid.RowCount++;
            }
            grid.Controls.Add(wrap, field % 2, row);
            field++;
        }
        AddField("计算机名", _hostname);
        AddField("SN", _sn);
        AddField("IP", _ip);
        AddField("系统用户名", _account);
        AddField("所属公司", _firm);
        AddField("当前使用者", _user);
        AddField("CPU", _cpu);
        AddField("内存", _ram);
        AddField("显卡", _gpu);
        AddField("主板", _board);
        AddField("型号", _model);
        AddField("购买日期", _bought);
        AddField("报废日期", _scrap);
        var span = new Panel { Height = 90, Dock = DockStyle.Fill };
        var remarkLabel = Ui.TextLabel("备注");
        remarkLabel.Dock = DockStyle.Top;
        _remark.Dock = DockStyle.Top;
        span.Controls.Add(_remark);
        span.Controls.Add(remarkLabel);
        var remarkRow = (field + 1) / 2;
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        grid.RowCount++;
        grid.Controls.Add(span, 0, remarkRow);
        grid.SetColumnSpan(span, 2);
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        var foot = new Panel { Dock = DockStyle.Bottom, Height = 78, Padding = new Padding(16, 0, 16, 12) };
        _error.Dock = DockStyle.Top;
        buttons.Dock = DockStyle.Bottom;
        foot.Controls.Add(buttons);
        foot.Controls.Add(_error);
        Controls.Add(grid);
        Controls.Add(foot);
    }

    static void Select(ComboBox box, int id)
    {
        for (var i = 0; i < box.Items.Count; i++)
        {
            if (box.Items[i] is Pick pick && pick.Id == id) box.SelectedIndex = i;
        }
    }

    void Save()
    {
        var firm = (_firm.SelectedItem as Pick)?.Id ?? 0;
        var user = (_user.SelectedItem as Pick)?.Id ?? 0;
        if (firm == 0)
        {
            _error.Text = "请选择所属公司";
            return;
        }
        var scrap = Ui.Day(_scrap);
        Payload = new JsonObject
        {
            ["hostname"] = _hostname.Text.Trim(),
            ["sn"] = _sn.Text.Trim(),
            ["ip"] = _ip.Text.Trim(),
            ["computerusernames"] = _account.Text.Trim(),
            ["username"] = user == 0 ? null : user,
            ["cpu"] = _cpu.Text.Trim(),
            ["ram"] = _ram.Text.Trim(),
            ["graphiccard"] = _gpu.Text.Trim(),
            ["motherboard"] = _board.Text.Trim(),
            ["model"] = _model.Text.Trim(),
            ["firm"] = firm,
            ["purchasedate"] = Ui.Day(_bought),
            ["scrapdate"] = scrap.Length == 0 ? null : scrap,
            ["remark"] = _remark.Text.Trim(),
        };
        DialogResult = DialogResult.OK;
        Close();
    }
}
