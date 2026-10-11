using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class AssignmentsPage : UserControl
{
    readonly DeskApi _api;
    readonly DataGridView _grid = Ui.Grid();
    readonly Label _error = Ui.ErrorLabel();
    readonly Label _empty = Ui.TextLabel("", muted: true);
    JsonArray _rows = new();
    JsonArray _computers = new();
    JsonArray _employees = new();

    public AssignmentsPage(DeskApi api)
    {
        _api = api;
        Dock = DockStyle.Fill;
        BackColor = Ui.Paper;
        foreach (var column in new[] { "状态", "电脑", "员工", "分配日期", "交回日期" })
            _grid.Columns.Add(Ui.Column(column));
        var add = Ui.Primary("新增分配");
        var edit = Ui.Ghost("编辑");
        var remove = Ui.DangerButton("删除");
        add.Click += (_, _) => Edit(null);
        edit.Click += (_, _) => { if (Current() != null) Edit(Current()); };
        remove.Click += async (_, _) => await Remove();
        _grid.CellDoubleClick += (_, _) => { if (Current() != null) Edit(Current()); };
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 0, 8) };
        var title = new Label { Text = "变化视图", AutoSize = true, Font = new Font(Font.FontFamily, 16f, FontStyle.Bold), Margin = new Padding(0, 4, 16, 0) };
        tools.Controls.Add(title);
        tools.Controls.Add(add);
        tools.Controls.Add(edit);
        tools.Controls.Add(remove);
        var intro = Ui.TextLabel("记录电脑分配和交回。只选择一名员工且未填写交回日期时，会把这些电脑的当前使用者改成该员工。", muted: true);
        intro.Dock = DockStyle.Top;
        intro.Height = 36;
        var note = new Panel { Dock = DockStyle.Top, Height = 24 };
        note.Controls.Add(_error);
        note.Controls.Add(_empty);
        Controls.Add(_grid);
        Controls.Add(note);
        Controls.Add(intro);
        Controls.Add(tools);
        _ = Reload();
    }

    async Task Reload()
    {
        try
        {
            _error.Text = "";
            _rows = await _api.GetArray("/api/assignments/");
            _computers = await _api.GetArray("/api/computers/");
            _employees = await _api.GetArray("/api/employees/");
            _grid.Rows.Clear();
            foreach (var item in _rows)
            {
                if (item is not JsonObject row) continue;
                var returned = JsonText.Str(row, "unassighdate");
                var index = _grid.Rows.Add(
                    returned.Length == 0 ? "使用中" : "已交回",
                    Names(row["computers"], "hostname"),
                    Names(row["employees"], "username"),
                    JsonText.Str(row, "assigndate"),
                    returned.Length == 0 ? "—" : returned);
                _grid.Rows[index].Tag = row;
            }
            _empty.Text = _rows.Count == 0 ? "还没有分配记录。" : "";
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }

    static string Names(JsonNode? node, string key)
    {
        if (node is not JsonArray array || array.Count == 0) return "—";
        return string.Join("、", array.Select(item => JsonText.Str(item, key)).Where(item => item.Length > 0));
    }

    JsonObject? Current() => _grid.CurrentRow?.Tag as JsonObject;

    void Edit(JsonObject? row)
    {
        using var dialog = Ui.Dialog(row == null ? "新增分配" : "编辑分配", 640, 560);
        var computers = ListOf(_computers, "hostname", "ip", JsonText.Nums(row, "hostname"));
        var employees = ListOf(_employees, "username", "", JsonText.Nums(row, "username"));
        var assigned = Ui.Date(optional: false);
        var returned = Ui.Date(optional: true);
        Ui.SetDay(assigned, JsonText.Str(row, "assigndate"));
        Ui.SetDay(returned, JsonText.Str(row, "unassighdate"));
        var error = Ui.ErrorLabel();
        var save = Ui.Primary("保存");
        var cancel = Ui.Ghost("取消");
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        cancel.Click += (_, _) => dialog.Close();
        save.Click += async (_, _) =>
        {
            var hostIds = Checked(computers);
            var userIds = Checked(employees);
            if (hostIds.Count == 0 || userIds.Count == 0)
            {
                error.Text = hostIds.Count == 0 ? "请至少选择一台电脑" : "请至少选择一名员工";
                return;
            }
            save.Enabled = false;
            try
            {
                var back = Ui.Day(returned);
                var body = new JsonObject
                {
                    ["hostname"] = ToArray(hostIds),
                    ["username"] = ToArray(userIds),
                    ["assigndate"] = Ui.Day(assigned),
                    ["unassighdate"] = back.Length == 0 ? null : back,
                };
                if (row == null) await _api.Send("POST", "/api/assignments/", body);
                else await _api.Send("PATCH", $"/api/assignments/{JsonText.Num(row, "id")}/", body);
                dialog.Close();
                await Reload();
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                save.Enabled = true;
            }
        };
        computers.Height = 160;
        employees.Height = 140;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1 };
        layout.Controls.Add(Ui.TextLabel("电脑"), 0, 0);
        layout.Controls.Add(computers, 0, 1);
        layout.Controls.Add(Ui.TextLabel("员工"), 0, 2);
        layout.Controls.Add(employees, 0, 3);
        layout.Controls.Add(Ui.TextLabel("分配日期"), 0, 4);
        layout.Controls.Add(assigned, 0, 5);
        layout.Controls.Add(Ui.TextLabel("交回日期"), 0, 6);
        layout.Controls.Add(returned, 0, 7);
        layout.Controls.Add(error, 0, 8);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(16, 0, 0, 8) };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        dialog.Controls.Add(layout);
        dialog.Controls.Add(buttons);
        if (_computers.Count == 0) error.Text = "请先在电脑视图添加电脑";
        else if (_employees.Count == 0) error.Text = "请先在用户视图添加员工";
        dialog.ShowDialog(FindForm());
    }

    static CheckedListBox ListOf(JsonArray rows, string name, string extra, List<int> selected)
    {
        var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true };
        foreach (var item in rows)
        {
            if (item is not JsonObject row) continue;
            var label = JsonText.Str(row, name);
            var more = extra.Length == 0 ? "" : JsonText.Str(row, extra);
            if (more.Length > 0) label += $"（{more}）";
            var pick = new Pick(JsonText.Num(row, "id"), label);
            var index = list.Items.Add(pick);
            if (selected.Contains(pick.Id)) list.SetItemChecked(index, true);
        }
        return list;
    }

    static List<int> Checked(CheckedListBox list)
    {
        var ids = new List<int>();
        foreach (var item in list.CheckedItems)
            if (item is Pick pick) ids.Add(pick.Id);
        return ids;
    }

    static JsonArray ToArray(List<int> ids)
    {
        var array = new JsonArray();
        foreach (var id in ids) array.Add(id);
        return array;
    }

    async Task Remove()
    {
        var row = Current();
        if (row == null) return;
        if (!Ui.Confirm(FindForm()!, "确定删除这条分配记录？若电脑仍由其中唯一员工使用，当前使用者会被清空。")) return;
        try
        {
            await _api.Send("DELETE", $"/api/assignments/{JsonText.Num(row, "id")}/");
            await Reload();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }
}
