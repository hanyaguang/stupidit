using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class AccountsPage : UserControl
{
    readonly DeskApi _api;
    readonly DataGridView _grid = Ui.Grid();
    readonly Label _error = Ui.ErrorLabel();
    JsonArray _rows = new();
    JsonArray _firms = new();

    public AccountsPage(DeskApi api)
    {
        _api = api;
        Dock = DockStyle.Fill;
        BackColor = Ui.Paper;
        foreach (var column in new[] { "用户名", "可访问范围" }) _grid.Columns.Add(Ui.Column(column));
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 8, 0, 8) };
        var add = Ui.Primary("新增账号");
        var edit = Ui.Ghost("编辑");
        var remove = Ui.DangerButton("删除");
        add.Click += (_, _) => Edit(null);
        edit.Click += (_, _) => Edit(Current());
        remove.Click += async (_, _) => await Remove();
        tools.Controls.Add(add);
        tools.Controls.Add(edit);
        tools.Controls.Add(remove);
        var note = new Panel { Dock = DockStyle.Top, Height = 24 };
        _error.Dock = DockStyle.Fill;
        note.Controls.Add(_error);
        var head = new Panel { Dock = DockStyle.Top, Height = 58 };
        var heading = new Label { Text = "账号", Font = new Font(Ui.Font.FontFamily, 16f, FontStyle.Bold), AutoSize = true, Location = new Point(0, 0) };
        var intro = Ui.TextLabel("添加可以登录控制台的账号，并指定这个账号能查看、修改和远程哪些公司的主机。", muted: true);
        intro.Location = new Point(0, 32);
        head.Controls.Add(heading);
        head.Controls.Add(intro);
        Controls.Add(_grid);
        Controls.Add(tools);
        Controls.Add(note);
        Controls.Add(head);
        _ = Reload();
    }

    async Task Reload()
    {
        _error.Text = "";
        try
        {
            _rows = await _api.GetArray("/api/accounts/");
            _firms = await _api.GetArray("/api/firms/");
            Bind();
        }
        catch (DeskException ex)
        {
            _error.Text = ex.Message;
        }
    }

    void Bind()
    {
        _grid.Rows.Clear();
        foreach (var row in _rows)
        {
            if (row == null) continue;
            var index = _grid.Rows.Add(JsonText.Str(row, "username"), Scope(row));
            _grid.Rows[index].Tag = row;
        }
    }

    static string Scope(JsonNode row)
    {
        if (JsonText.Flag(row, "staff")) return "管理员";
        if (JsonText.Flag(row, "sees_all")) return "全部公司";
        if (row["firms"] is not JsonArray firms || firms.Count == 0) return "全部公司";
        return string.Join("，", firms.Select(item => JsonText.Str(item, "name")).Where(name => name.Length > 0));
    }

    JsonNode? Current()
    {
        if (_grid.CurrentRow == null) return null;
        return _grid.CurrentRow.Tag as JsonNode;
    }

    void Edit(JsonNode? row)
    {
        if (row != null && JsonText.Flag(row, "staff"))
        {
            _error.Text = "不能修改管理员账号";
            return;
        }
        using var dialog = new AccountDialog(_firms, row);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        var id = dialog.AccountId;
        var username = dialog.Username;
        var password = dialog.Password;
        var confirm = dialog.Confirm;
        var firms = dialog.FirmIds();
        _ = Save(id, username, password, confirm, firms);
    }

    async Task Save(int id, string username, string password, string confirm, JsonArray firms)
    {
        _error.Text = "";
        var body = new JsonObject { ["firms"] = firms };
        if (id == 0)
        {
            body["username"] = username;
            body["password"] = password;
            body["confirm"] = confirm;
        }
        else if (password.Length > 0 || confirm.Length > 0)
        {
            body["password"] = password;
            body["confirm"] = confirm;
        }
        try
        {
            if (id == 0)
                await _api.Send("POST", "/api/accounts/", body);
            else
                await _api.Send("PATCH", $"/api/accounts/{id}/", body);
            await Reload();
        }
        catch (DeskException ex)
        {
            _error.Text = ex.Message;
        }
    }

    async Task Remove()
    {
        var row = Current();
        if (row == null) return;
        if (JsonText.Flag(row, "staff"))
        {
            _error.Text = "不能删除管理员账号";
            return;
        }
        var name = JsonText.Str(row, "username");
        if (!Ui.Confirm(FindForm()!, $"确定删除账号「{name}」？这个账号将不能再登录。")) return;
        try
        {
            await _api.Send("DELETE", $"/api/accounts/{JsonText.Num(row, "id")}/");
            await Reload();
        }
        catch (DeskException ex)
        {
            _error.Text = ex.Message;
        }
    }
}

sealed class AccountDialog : Form
{
    readonly TextBox _username = Ui.Box(150);
    readonly TextBox _password = Ui.Box(128, password: true);
    readonly TextBox _confirm = Ui.Box(128, password: true);
    readonly CheckedListBox _firms = new() { CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    public int AccountId { get; }
    public string Username => _username.Text.Trim();
    public string Password => _password.Text;
    public string Confirm => _confirm.Text;

    public AccountDialog(JsonArray firms, JsonNode? account)
    {
        AccountId = account == null ? 0 : JsonText.Num(account, "id");
        Text = AccountId == 0 ? "新增账号" : "编辑账号";
        Font = Ui.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(460, 420);
        var selected = new HashSet<int>();
        if (account?["firms"] is JsonArray chosen)
        {
            foreach (var item in chosen) selected.Add(JsonText.Num(item, "id"));
        }
        _username.Text = account == null ? "" : JsonText.Str(account, "username");
        _username.ReadOnly = AccountId != 0;
        var y = 16;
        Controls.Add(LabelAt("用户名", y));
        _username.SetBounds(120, y - 3, 310, 28);
        Controls.Add(_username);
        y += 40;
        Controls.Add(LabelAt(AccountId == 0 ? "密码" : "新密码", y));
        _password.SetBounds(120, y - 3, 310, 28);
        Controls.Add(_password);
        y += 40;
        Controls.Add(LabelAt("确认密码", y));
        _confirm.SetBounds(120, y - 3, 310, 28);
        Controls.Add(_confirm);
        y += 40;
        Controls.Add(LabelAt("可访问的公司", y));
        _firms.SetBounds(120, y - 3, 310, 210);
        foreach (var firm in firms)
        {
            if (firm == null) continue;
            var id = JsonText.Num(firm, "id");
            var code = JsonText.Str(firm, "code");
            var name = JsonText.Str(firm, "name");
            var index = _firms.Items.Add(new FirmPick(id, code.Length == 0 ? name : $"{name}（{code}）"));
            _firms.SetItemChecked(index, selected.Contains(id));
        }
        Controls.Add(_firms);
        var save = Ui.Primary("保存");
        var cancel = Ui.Ghost("取消");
        save.SetBounds(250, 372, 88, 32);
        cancel.SetBounds(346, 372, 88, 32);
        save.Click += (_, _) =>
        {
            if (Username.Length == 0)
            {
                MessageBox.Show(this, "请填写用户名", "账号");
                return;
            }
            if (AccountId == 0 && Password.Length == 0)
            {
                MessageBox.Show(this, "请填写密码", "账号");
                return;
            }
            if (Password != Confirm)
            {
                MessageBox.Show(this, "两次输入的密码不一致", "账号");
                return;
            }
            if (FirmIds().Count == 0)
            {
                MessageBox.Show(this, "请至少选择一家公司", "账号");
                return;
            }
            DialogResult = DialogResult.OK;
        };
        cancel.Click += (_, _) => DialogResult = DialogResult.Cancel;
        Controls.Add(save);
        Controls.Add(cancel);
        AcceptButton = save;
        CancelButton = cancel;
    }

    public JsonArray FirmIds()
    {
        var ids = new JsonArray();
        foreach (FirmPick item in _firms.CheckedItems) ids.Add(item.Id);
        return ids;
    }

    static Label LabelAt(string text, int y)
    {
        return new Label { Text = text, AutoSize = true, Location = new Point(16, y) };
    }

    sealed record FirmPick(int Id, string Label)
    {
        public override string ToString() => Label;
    }
}
