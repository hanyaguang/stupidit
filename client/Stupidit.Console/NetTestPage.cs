using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class NetTestPage : UserControl
{
    readonly string _production;
    readonly DeskApi _api;
    readonly ComboBox _firms = Ui.ListBox();
    readonly TextBox _ping = Ui.Box(253);
    readonly TextBox _tracert = Ui.Box(253);
    readonly DataGridView _shares = new()
    {
        Height = 120,
        AllowUserToAddRows = false,
        RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        BackgroundColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle,
    };
    readonly ComboBox _server = Ui.ListBox();
    readonly DataGridView _passes = Ui.Grid();
    readonly DataGridView _runs = Ui.Grid();
    readonly TextBox _detail = new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Height = 180,
        Font = new Font("Consolas", 9f),
    };
    readonly Label _error = Ui.ErrorLabel();
    readonly Button _save = Ui.Primary("保存配置");
    JsonArray _passRows = new();
    JsonArray _runRows = new();
    bool _loading = true;

    public NetTestPage(DeskApi api)
    {
        _api = api;
        Dock = DockStyle.Fill;
        BackColor = Ui.Paper;
        AutoScroll = true;
        _ping.PlaceholderText = "例如 10.0.0.1";
        _tracert.PlaceholderText = "例如 10.0.0.1";
        _ping.Width = _tracert.Width = 320;
        _shares.Columns.Add("unc", "共享文件夹");
        _shares.Columns.Add("file", "文件名");
        _firms.Width = 280;
        _server.Width = 460;
        _server.Items.Add(new Pick(0, "测试　" + api.Settings.ApiBase));
        _production = ProductionAddress(api);
        _server.Items.Add(new Pick(1, "生产　" + _production));
        _server.SelectedIndex = 0;
        foreach (var column in new[] { "到期时间", "下载链接" }) _passes.Columns.Add(Ui.Column(column, column == "下载链接" ? 240 : 100));
        _passes.Height = 140;
        foreach (var column in new[] { "计算机名", "登记情况", "当前用户", "测试时间", "网卡描述", "WiFi名称", "记录" })
            _runs.Columns.Add(Ui.Column(column));
        _runs.Height = 160;
        _runs.SelectionChanged += (_, _) => ShowRun();
        _firms.SelectedIndexChanged += async (_, _) =>
        {
            if (_loading) return;
            await LoadFirm();
        };
        _save.Click += async (_, _) => await SaveProfile();
        var addShare = Ui.Ghost("添加共享文件");
        var removeShare = Ui.Ghost("移除");
        addShare.Click += (_, _) => _shares.Rows.Add("", "");
        removeShare.Click += (_, _) =>
        {
            if (_shares.CurrentRow != null && !_shares.CurrentRow.IsNewRow) _shares.Rows.Remove(_shares.CurrentRow);
        };
        var create = Ui.Primary("生成口令和下载链接");
        create.Click += async (_, _) => await CreatePass();
        var copy = Ui.Ghost("复制链接");
        copy.Click += (_, _) => CopyPass(copy);

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 0, 24, 12),
        };
        layout.Controls.Add(Title("网络测试"));
        layout.Controls.Add(Hint("选择一家公司后，用它的口令测试。这台电脑还没登记也可以测试并上传，结果记在这家公司下面。不属于任何公司的电脑，改用「未归属公司」。口令在 24 小时内可以重复测试。"));
        layout.Controls.Add(_firms);
        layout.Controls.Add(Pair("Ping 服务器", _ping, "Tracert 服务器", _tracert));
        layout.Controls.Add(Ui.TextLabel("共享文件"));
        _shares.Width = 760;
        layout.Controls.Add(_shares);
        var shareButtons = Row(addShare, removeShare);
        layout.Controls.Add(shareButtons);
        layout.Controls.Add(_error);
        layout.Controls.Add(_save);
        layout.Controls.Add(Title("24 小时测试"));
        layout.Controls.Add(Hint("下载的是压缩包，解压后直接运行里面的程序。这一次的后台地址和口令已经写在程序里，测试电脑要能访问这个地址。"));
        layout.Controls.Add(Ui.TextLabel("后台地址"));
        layout.Controls.Add(_server);
        layout.Controls.Add(create);
        _passes.Width = 760;
        layout.Controls.Add(_passes);
        layout.Controls.Add(copy);
        layout.Controls.Add(Title("测试结果"));
        layout.Controls.Add(Hint("一次测试里的连通、路由、网卡和共享拷贝会各自保存成一条记录。"));
        _runs.Width = 760;
        _detail.Width = 760;
        layout.Controls.Add(_runs);
        layout.Controls.Add(_detail);
        Controls.Add(layout);
        _ = ReloadFirms();
    }

    static Label Title(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(Ui.Font.FontFamily, 15f, FontStyle.Bold),
        Margin = new Padding(0, 12, 0, 4),
    };

    static Label Hint(string text)
    {
        var label = Ui.TextLabel(text, muted: true);
        label.MaximumSize = new Size(760, 0);
        return label;
    }

    static FlowLayoutPanel Pair(string left, Control a, string right, Control b)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        var first = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var second = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(16, 0, 0, 0) };
        first.Controls.Add(Ui.TextLabel(left));
        first.Controls.Add(a);
        second.Controls.Add(Ui.TextLabel(right));
        second.Controls.Add(b);
        panel.Controls.Add(first);
        panel.Controls.Add(second);
        return panel;
    }

    static FlowLayoutPanel Row(params Control[] items)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (var item in items) panel.Controls.Add(item);
        return panel;
    }

    async Task ReloadFirms()
    {
        try
        {
            _loading = true;
            var firms = await _api.GetArray("/api/firms/");
            var selected = (_firms.SelectedItem as Pick)?.Id ?? 0;
            _firms.Items.Clear();
            _firms.Items.Add(new Pick(0, "未归属公司"));
            foreach (var firm in firms)
                _firms.Items.Add(new Pick(JsonText.Num(firm, "id"), $"{JsonText.Str(firm, "name")}（{JsonText.Str(firm, "code")}）"));
            var index = 0;
            for (var i = 0; i < _firms.Items.Count; i++)
                if (_firms.Items[i] is Pick pick && pick.Id == selected) index = i;
            _firms.SelectedIndex = _firms.Items.Count > 1 && selected == 0 ? 1 : index;
            _loading = false;
            await LoadFirm();
        }
        catch (Exception ex)
        {
            _loading = false;
            _error.Text = ex.Message;
        }
    }

    async Task LoadFirm()
    {
        var firm = (_firms.SelectedItem as Pick)?.Id ?? 0;
        try
        {
            _error.Text = "";
            var profile = await _api.Get($"/api/nettest/profiles/{firm}/");
            _ping.Text = JsonText.Str(profile, "ping_host");
            _tracert.Text = JsonText.Str(profile, "tracert_host");
            _shares.Rows.Clear();
            if (profile?["shares"] is JsonArray shares)
            {
                foreach (var share in shares)
                    _shares.Rows.Add(JsonText.Str(share, "unc"), JsonText.Str(share, "filename"));
            }
            _passRows = await _api.GetArray($"/api/nettest/passes/?firm={firm}");
            _runRows = await _api.GetArray($"/api/nettest/runs/?firm={firm}");
            BindPasses();
            BindRuns();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }

    void BindPasses()
    {
        _passes.Rows.Clear();
        foreach (var item in _passRows)
        {
            if (item is not JsonObject row) continue;
            var index = _passes.Rows.Add(JsonText.When(JsonText.Str(row, "expires_at")), JsonText.Str(row, "download_url"));
            _passes.Rows[index].Tag = row;
        }
    }

    void BindRuns()
    {
        _runs.Rows.Clear();
        _detail.Clear();
        foreach (var item in _runRows)
        {
            if (item is not JsonObject row) continue;
            var records = row["records"] as JsonArray;
            var index = _runs.Rows.Add(
                JsonText.Str(row, "hostname"),
                Register(JsonText.Str(row, "computer_label")),
                JsonText.Str(row, "windows_user"),
                JsonText.When(JsonText.Str(row, "tested_at")),
                Adapters(records, "description"),
                Adapters(records, "ssid"),
                $"{records?.Count ?? 0} 条");
            _runs.Rows[index].Tag = row;
        }
        if (_runs.Rows.Count > 0) _runs.Rows[0].Selected = true;
    }

    static string Register(string value) => value switch
    {
        "未登记" => "未登记",
        "未归属公司" => "未归属公司",
        "" => "—",
        _ => value,
    };

    static string Adapters(JsonArray? records, string key)
    {
        if (records == null) return "—";
        var names = new List<string>();
        foreach (var record in records)
        {
            if (JsonText.Str(record, "kind") != "adapter") continue;
            var name = Field(record?["detail"], key);
            if (name.Length > 0 && !names.Contains(name)) names.Add(name);
        }
        return names.Count == 0 ? "—" : string.Join(key == "ssid" ? "、" : "；", names);
    }

    void ShowRun()
    {
        if (_runs.CurrentRow?.Tag is not JsonObject row || row["records"] is not JsonArray records)
        {
            _detail.Clear();
            return;
        }
        var lines = new List<string>();
        foreach (var record in records)
        {
            var kind = Kind(JsonText.Str(record, "kind"), JsonText.Str(record, "kind_label"));
            lines.Add($"{kind}  {JsonText.Str(record, "title")}");
            var description = Field(record?["detail"], "description");
            var ssid = Field(record?["detail"], "ssid");
            if (description.Length > 0) lines.Add("网卡描述：" + description);
            if (ssid.Length > 0) lines.Add("WiFi名称：" + ssid);
            var summary = JsonText.Str(record, "summary");
            lines.Add(summary.Length == 0 ? "—" : summary);
            var output = Field(record?["detail"], "output");
            if (output.Length > 0) lines.Add(output);
            lines.Add("");
        }
        _detail.Text = string.Join(Environment.NewLine, lines);
    }

    static string Kind(string kind, string label)
    {
        var known = kind switch
        {
            "ping" => "连通",
            "tracert" => "路由",
            "adapter" => "网卡",
            "smb" => "共享拷贝",
            _ => "",
        };
        return known.Length > 0 ? known : label.Length > 0 ? label : kind;
    }

    static string Field(JsonNode? detail, string key)
    {
        if (detail == null) return "";
        var value = detail[key];
        if (value == null || value.GetValueKind() != System.Text.Json.JsonValueKind.String) return "";
        return value.GetValue<string>().Trim();
    }

    async Task SaveProfile()
    {
        var firm = (_firms.SelectedItem as Pick)?.Id ?? 0;
        var shares = new JsonArray();
        foreach (DataGridViewRow row in _shares.Rows)
        {
            if (row.IsNewRow) continue;
            shares.Add(new JsonObject
            {
                ["unc"] = row.Cells[0].Value?.ToString() ?? "",
                ["filename"] = row.Cells[1].Value?.ToString() ?? "",
            });
        }
        _save.Enabled = false;
        try
        {
            await _api.Send("PUT", $"/api/nettest/profiles/{firm}/", new JsonObject
            {
                ["ping_host"] = _ping.Text.Trim(),
                ["tracert_host"] = _tracert.Text.Trim(),
                ["shares"] = shares,
            });
            await LoadFirm();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
        finally
        {
            _save.Enabled = true;
        }
    }

    static string ProductionAddress(DeskApi api)
    {
        var configured = Environment.GetEnvironmentVariable("STUPIDIT_PRODUCTION_BASE");
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim().TrimEnd('/');
        return api.Settings.ApiBase.TrimEnd('/');
    }

    async Task CreatePass()
    {
        var firm = (_firms.SelectedItem as Pick)?.Id ?? 0;
        var server = (_server.SelectedItem as Pick)?.Id == 1 ? _production : _api.Settings.ApiBase;
        try
        {
            await _api.Send("POST", "/api/nettest/passes/", new JsonObject
            {
                ["firm"] = firm,
                ["server_base"] = server,
            });
            await LoadFirm();
        }
        catch (Exception ex)
        {
            _error.Text = ex.Message;
        }
    }

    void CopyPass(Button button)
    {
        if (_passes.CurrentRow?.Tag is not JsonObject row) return;
        var url = JsonText.Str(row, "download_url");
        if (url.Length == 0) return;
        Clipboard.SetText(url);
        button.Text = "已复制";
    }
}
