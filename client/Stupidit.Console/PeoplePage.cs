using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class PeoplePage : UserControl
{
    readonly DeskApi _api;
    readonly DataGridView _firms = Ui.Grid();
    readonly DataGridView _staff = Ui.Grid();
    readonly DataGridView _orgs = Ui.Grid();
    readonly TextBox _search = Ui.Box();
    readonly Label _error = Ui.ErrorLabel();
    JsonArray _firmRows = new();
    JsonArray _staffRows = new();
    JsonArray _orgRows = new();

    public PeoplePage(DeskApi api)
    {
        _api = api;
        Dock = DockStyle.Fill;
        BackColor = Ui.Paper;
        _search.PlaceholderText = "搜索姓名、办公室或部门";
        _search.Width = 280;
        _search.TextChanged += (_, _) => BindStaff();
        foreach (var column in new[] { "公司名称", "公司代码" }) _firms.Columns.Add(Ui.Column(column));
        foreach (var column in new[] { "姓名", "状态", "入职日期", "离职日期", "办公室", "部门" }) _staff.Columns.Add(Ui.Column(column));
        foreach (var column in new[] { "公司名称", "办公室", "部门" }) _orgs.Columns.Add(Ui.Column(column));

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(Page("公司", "公司代码用于客户端上报。安装客户端时填写同一个代码，电脑就会归到这家公司。", _firms, "新增公司", () => EditFirm(null), () => EditFirm(Current(_firms)), () => RemoveFirm()));
        var staffTools = Tools("新增员工", () => EditStaff(null), () => EditStaff(Current(_staff)), () => RemoveStaff());
        staffTools.Controls.Add(_search);
        tabs.TabPages.Add(Wrap("员工", "办公室和部门从组织记录里选择。离职日期留空表示仍在职。", staffTools, _staff));
        tabs.TabPages.Add(Page("组织", "一条记录表示某家公司下的一个办公室和一个部门。", _orgs, "新增组织", () => EditOrg(null), () => EditOrg(Current(_orgs)), () => RemoveOrg()));

        var head = Header("用户视图", "先登记公司，再维护办公室、部门和员工。");
        var note = new Panel { Dock = DockStyle.Top, Height = 24 };
        _error.Dock = DockStyle.Fill;
        note.Controls.Add(_error);
        Controls.Add(tabs);
        Controls.Add(note);
        Controls.Add(head);
        _ = Reload();
    }

    static Panel Header(string title, string intro)
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 58 };
        var heading = new Label { Text = title, Font = new Font(Ui.Font.FontFamily, 16f, FontStyle.Bold), AutoSize = true, Location = new Point(0, 0) };
        var text = Ui.TextLabel(intro, muted: true);
        text.Location = new Point(0, 32);
        panel.Controls.Add(heading);
        panel.Controls.Add(text);
        return panel;
    }

    TabPage Page(string title, string hint, DataGridView grid, string addText, Action add, Action edit, Action remove)
    {
        return Wrap(title, hint, Tools(addText, add, edit, remove), grid);
    }

    static TabPage Wrap(string title, string hint, Control tools, DataGridView grid)
    {
        var page = new TabPage(title) { BackColor = Ui.Paper, Padding = new Padding(8) };
        var hintLabel = Ui.TextLabel(hint, muted: true);
        hintLabel.Dock = DockStyle.Top;
        hintLabel.Height = 24;
        tools.Dock = DockStyle.Top;
        page.Controls.Add(grid);
        page.Controls.Add(tools);
        page.Controls.Add(hintLabel);
        return page;
    }

    static FlowLayoutPanel Tools(string addText, Action add, Action edit, Action remove)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Padding = new Padding(0, 4, 0, 8) };
        var addButton = Ui.Primary(addText);
        var editButton = Ui.Ghost("编辑");
        var removeButton = Ui.DangerButton("删除");
        addButton.Click += (_, _) => add();
        editButton.Click += (_, _) => edit();
        removeButton.Click += (_, _) => remove();
        panel.Controls.Add(addButton);
        panel.Controls.Add(editButton);
        panel.Controls.Add(removeButton);
        return panel;
    }

    async Task Reload()
    {
        try
        {
            _error.Text = "";
            _firmRows = await _api.GetArray("/api/firms/");
            _orgRows = await _api.GetArray("/api/companies/");
            _staffRows = await _api.GetArray("/api/employees/");
            BindFirms();
            BindOrgs();
            BindStaff();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }

    void BindFirms()
    {
        _firms.Rows.Clear();
        foreach (var item in _firmRows)
        {
            if (item is not JsonObject row) continue;
            var index = _firms.Rows.Add(JsonText.Str(row, "name"), JsonText.Str(row, "code"));
            _firms.Rows[index].Tag = row;
        }
    }

    void BindOrgs()
    {
        _orgs.Rows.Clear();
        foreach (var item in _orgRows)
        {
            if (item is not JsonObject row) continue;
            var name = JsonText.Str(row, "firm_name");
            if (name.Length == 0) name = JsonText.Str(row, "companyname");
            var index = _orgs.Rows.Add(name, JsonText.Str(row, "companyoffice"), JsonText.Str(row, "companydepartment"));
            _orgs.Rows[index].Tag = row;
        }
    }

    void BindStaff()
    {
        var keyword = _search.Text.Trim();
        _staff.Rows.Clear();
        foreach (var item in _staffRows)
        {
            if (item is not JsonObject row) continue;
            var offices = Join(row["offices"]);
            var departments = Join(row["departments"]);
            var hay = JsonText.Str(row, "username") + " " + offices + " " + departments;
            if (keyword.Length > 0 && !hay.Contains(keyword, StringComparison.OrdinalIgnoreCase)) continue;
            var left = JsonText.Str(row, "offboarddate");
            var index = _staff.Rows.Add(
                JsonText.Str(row, "username"),
                left.Length == 0 ? "在职" : "离职",
                JsonText.Str(row, "onboarddate"),
                left.Length == 0 ? "—" : left,
                offices.Length == 0 ? "—" : offices,
                departments.Length == 0 ? "—" : departments);
            _staff.Rows[index].Tag = row;
        }
    }

    static string Join(JsonNode? node)
    {
        if (node is not JsonArray array) return "";
        return string.Join("、", array.Select(item => item?.GetValueKind() == System.Text.Json.JsonValueKind.String ? item.GetValue<string>() : "").Where(item => item.Length > 0));
    }

    static JsonObject? Current(DataGridView grid) => grid.CurrentRow?.Tag as JsonObject;

    void EditFirm(JsonObject? row)
    {
        using var dialog = Ui.Dialog(row == null ? "新增公司" : "编辑公司", 420, 220);
        var name = Ui.Box(64);
        var code = Ui.Box(32);
        name.Text = JsonText.Str(row, "name");
        code.Text = JsonText.Str(row, "code");
        name.Width = code.Width = 360;
        var error = Ui.ErrorLabel();
        var save = Ui.Primary("保存");
        var cancel = Ui.Ghost("取消");
        dialog.CancelButton = cancel;
        dialog.AcceptButton = save;
        cancel.Click += (_, _) => dialog.Close();
        save.Click += async (_, _) =>
        {
            save.Enabled = false;
            try
            {
                var body = new JsonObject { ["name"] = name.Text.Trim(), ["code"] = code.Text.Trim() };
                if (row == null) await _api.Send("POST", "/api/firms/", body);
                else await _api.Send("PATCH", $"/api/firms/{JsonText.Num(row, "id")}/", body);
                dialog.Close();
                await Reload();
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                save.Enabled = true;
            }
        };
        var layout = Stack(dialog, Ui.TextLabel("公司名称"), name, Ui.TextLabel("公司代码"), code, error);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(16, 0, 0, 8) };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        dialog.Controls.Add(layout);
        dialog.Controls.Add(buttons);
        dialog.ShowDialog(FindForm());
    }

    void EditOrg(JsonObject? row)
    {
        using var dialog = Ui.Dialog(row == null ? "新增组织" : "编辑组织", 460, 280);
        var firm = Ui.ListBox();
        firm.Width = 400;
        firm.Items.Add(new Pick(0, "请选择"));
        foreach (var item in _firmRows)
            firm.Items.Add(new Pick(JsonText.Num(item, "id"), $"{JsonText.Str(item, "name")}（{JsonText.Str(item, "code")}）"));
        firm.SelectedIndex = 0;
        var office = Ui.Box(32);
        var department = Ui.Box(32);
        office.Width = department.Width = 400;
        office.Text = JsonText.Str(row, "companyoffice");
        department.Text = JsonText.Str(row, "companydepartment");
        var firmId = JsonText.Num(row, "firm");
        for (var i = 0; i < firm.Items.Count; i++)
            if (firm.Items[i] is Pick pick && pick.Id == firmId) firm.SelectedIndex = i;
        var error = Ui.ErrorLabel();
        var save = Ui.Primary("保存");
        var cancel = Ui.Ghost("取消");
        dialog.CancelButton = cancel;
        dialog.AcceptButton = save;
        cancel.Click += (_, _) => dialog.Close();
        save.Click += async (_, _) =>
        {
            var chosen = (firm.SelectedItem as Pick)?.Id ?? 0;
            if (chosen == 0)
            {
                error.Text = "请选择公司";
                return;
            }
            save.Enabled = false;
            try
            {
                var body = new JsonObject
                {
                    ["firm"] = chosen,
                    ["companyoffice"] = office.Text.Trim(),
                    ["companydepartment"] = department.Text.Trim(),
                };
                if (row == null) await _api.Send("POST", "/api/companies/", body);
                else await _api.Send("PATCH", $"/api/companies/{JsonText.Num(row, "id")}/", body);
                dialog.Close();
                await Reload();
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                save.Enabled = true;
            }
        };
        var layout = Stack(dialog, Ui.TextLabel("公司"), firm, Ui.TextLabel("办公室"), office, Ui.TextLabel("部门"), department, error);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(16, 0, 0, 8) };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        dialog.Controls.Add(layout);
        dialog.Controls.Add(buttons);
        dialog.ShowDialog(FindForm());
    }

    void EditStaff(JsonObject? row)
    {
        using var dialog = Ui.Dialog(row == null ? "新增员工" : "编辑员工", 560, 560);
        var name = Ui.Box(32);
        var joined = Ui.Date(optional: false);
        var left = Ui.Date(optional: true);
        name.Width = 500;
        name.Text = JsonText.Str(row, "username");
        Ui.SetDay(joined, JsonText.Str(row, "onboarddate"));
        Ui.SetDay(left, JsonText.Str(row, "offboarddate"));
        var offices = Checks(_orgRows, JsonText.Nums(row, "companyoffice"));
        var departments = Checks(_orgRows, JsonText.Nums(row, "companydepartment"));
        var error = Ui.ErrorLabel();
        var save = Ui.Primary("保存");
        var cancel = Ui.Ghost("取消");
        dialog.CancelButton = cancel;
        dialog.AcceptButton = save;
        cancel.Click += (_, _) => dialog.Close();
        save.Click += async (_, _) =>
        {
            save.Enabled = false;
            try
            {
                var offboard = Ui.Day(left);
                var body = new JsonObject
                {
                    ["username"] = name.Text.Trim(),
                    ["onboarddate"] = Ui.Day(joined),
                    ["offboarddate"] = offboard.Length == 0 ? null : offboard,
                    ["companyoffice"] = Ids(offices),
                    ["companydepartment"] = Ids(departments),
                };
                if (row == null) await _api.Send("POST", "/api/employees/", body);
                else await _api.Send("PATCH", $"/api/employees/{JsonText.Num(row, "id")}/", body);
                dialog.Close();
                await Reload();
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
                save.Enabled = true;
            }
        };
        var layout = Stack(dialog, Ui.TextLabel("用户姓名"), name, Ui.TextLabel("入职日期"), joined, Ui.TextLabel("离职日期"), left, Ui.TextLabel("办公室"), offices, Ui.TextLabel("部门"), departments, error);
        offices.Height = 110;
        departments.Height = 110;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(16, 0, 0, 8) };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        dialog.Controls.Add(layout);
        dialog.Controls.Add(buttons);
        dialog.ShowDialog(FindForm());
    }

    static CheckedListBox Checks(JsonArray orgs, List<int> selected)
    {
        var list = new CheckedListBox { Width = 500, Height = 110, CheckOnClick = true };
        if (orgs.Count == 0) list.Items.Add(new Pick(0, "请先添加组织"));
        foreach (var item in orgs)
        {
            if (item is not JsonObject row) continue;
            var firm = JsonText.Str(row, "firm_name");
            if (firm.Length == 0) firm = JsonText.Str(row, "companyname");
            var pick = new Pick(JsonText.Num(row, "id"), $"{firm} / {JsonText.Str(row, "companyoffice")} / {JsonText.Str(row, "companydepartment")}");
            var index = list.Items.Add(pick);
            if (selected.Contains(pick.Id)) list.SetItemChecked(index, true);
        }
        return list;
    }

    static JsonArray Ids(CheckedListBox list)
    {
        var ids = new JsonArray();
        foreach (var item in list.CheckedItems)
        {
            if (item is Pick pick && pick.Id != 0) ids.Add(pick.Id);
        }
        return ids;
    }

    async void RemoveFirm()
    {
        var row = Current(_firms);
        if (row == null) return;
        if (!Ui.Confirm(FindForm()!, $"确定删除公司「{JsonText.Str(row, "name")}」？下属办公室、部门和电脑还在时不能删除。")) return;
        await Remove($"/api/firms/{JsonText.Num(row, "id")}/");
    }

    async void RemoveOrg()
    {
        var row = Current(_orgs);
        if (row == null) return;
        var firm = JsonText.Str(row, "firm_name");
        if (firm.Length == 0) firm = JsonText.Str(row, "companyname");
        var label = $"{firm} / {JsonText.Str(row, "companyoffice")} / {JsonText.Str(row, "companydepartment")}";
        if (!Ui.Confirm(FindForm()!, $"确定删除组织「{label}」？已关联的员工不会被删除。")) return;
        await Remove($"/api/companies/{JsonText.Num(row, "id")}/");
    }

    async void RemoveStaff()
    {
        var row = Current(_staff);
        if (row == null) return;
        if (!Ui.Confirm(FindForm()!, $"确定删除员工「{JsonText.Str(row, "username")}」？名下电脑的当前使用者会被清空。")) return;
        await Remove($"/api/employees/{JsonText.Num(row, "id")}/");
    }

    async Task Remove(string path)
    {
        try
        {
            await _api.Send("DELETE", path);
            await Reload();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }

    static Panel Stack(Form dialog, params Control[] items)
    {
        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16, 8, 16, 0) };
        var top = 0;
        foreach (var item in items)
        {
            item.Location = new Point(0, top);
            panel.Controls.Add(item);
            top += item.Height + 6;
        }
        return panel;
    }
}
