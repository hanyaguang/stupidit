using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class RemoteFileForm : Form
{
    readonly DeskApi _api;
    readonly int _sessionId;
    readonly string _folder;
    readonly Action<int> _signal;
    readonly ListBox _files = new() { IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    readonly Label _status = Ui.ErrorLabel();
    readonly Button _save;
    bool _busy;

    public RemoteFileForm(DeskApi api, int sessionId, string folder, string folderLabel, Action<int> signal)
    {
        _api = api;
        _sessionId = sessionId;
        _folder = folder;
        _signal = signal;
        Text = "取回文件";
        Font = Ui.Font;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(420, 360);
        var title = new Label { Text = folderLabel, AutoSize = true, Location = new Point(16, 16) };
        _files.SetBounds(16, 44, 388, 240);
        _status.SetBounds(16, 292, 388, 20);
        _save = Ui.Primary("保存到本机");
        var close = Ui.Ghost("关闭");
        _save.SetBounds(196, 316, 100, 32);
        close.SetBounds(304, 316, 100, 32);
        _save.Enabled = false;
        _save.Click += async (_, _) => await Save();
        close.Click += (_, _) => Close();
        _files.SelectedIndexChanged += (_, _) => _save.Enabled = !_busy && _files.SelectedItem != null;
        Controls.Add(title);
        Controls.Add(_files);
        Controls.Add(_status);
        Controls.Add(_save);
        Controls.Add(close);
        Shown += async (_, _) => await Reload();
    }

    async Task Reload()
    {
        _busy = true;
        _save.Enabled = false;
        _status.Text = "正在读取…";
        try
        {
            var created = await _api.Send("POST", $"/api/remote/sessions/{_sessionId}/transfers/", new JsonObject
            {
                ["kind"] = "list",
                ["folder"] = _folder,
            });
            var id = JsonText.Num(created, "id");
            _signal(id);
            var done = await Wait(id);
            if (JsonText.Str(done, "state") == "failed")
                throw new DeskException(JsonText.Str(done, "message").Length == 0 ? "文件传输失败" : JsonText.Str(done, "message"));
            _files.Items.Clear();
            if (done?["files"] is JsonArray files)
            {
                foreach (var item in files)
                {
                    if (item == null) continue;
                    _files.Items.Add(new RemoteFileItem(JsonText.Str(item, "name"), JsonText.Num(item, "size")));
                }
            }
            _status.Text = _files.Items.Count == 0 ? "这个文件夹里没有文件" : "";
        }
        catch (DeskException ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _busy = false;
            _save.Enabled = _files.SelectedItem != null;
        }
    }

    async Task Save()
    {
        if (_files.SelectedItem is not RemoteFileItem item || _busy) return;
        using var dialog = new SaveFileDialog { FileName = item.Name, Filter = "所有文件|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _busy = true;
        _save.Enabled = false;
        _status.Text = "正在传输文件…";
        try
        {
            var created = await _api.Send("POST", $"/api/remote/sessions/{_sessionId}/transfers/", new JsonObject
            {
                ["kind"] = "pull",
                ["folder"] = _folder,
                ["name"] = item.Name,
            });
            var id = JsonText.Num(created, "id");
            _signal(id);
            var done = await Wait(id);
            if (JsonText.Str(done, "state") != "ready")
                throw new DeskException(JsonText.Str(done, "message").Length == 0 ? "文件传输失败" : JsonText.Str(done, "message"));
            var bytes = await _api.GetBytes($"/api/remote/sessions/{_sessionId}/transfers/{id}/download/");
            await File.WriteAllBytesAsync(dialog.FileName, bytes);
            _status.Text = "已保存到本机";
        }
        catch (DeskException ex)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _busy = false;
            _save.Enabled = _files.SelectedItem != null;
        }
    }

    async Task<JsonNode?> Wait(int id)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            var row = await _api.Get($"/api/remote/sessions/{_sessionId}/transfers/{id}/");
            var state = JsonText.Str(row, "state");
            if (state is "done" or "ready" or "failed") return row;
            await Task.Delay(500);
        }
        throw new DeskException("文件传输失败");
    }

    sealed record RemoteFileItem(string Name, int Size)
    {
        public override string ToString()
        {
            if (Size < 1024) return $"{Name}  {Size} B";
            if (Size < 1024 * 1024) return $"{Name}  {(Size + 1023) / 1024} KB";
            return $"{Name}  {Size / 1048576.0:0.0} MB";
        }
    }
}
