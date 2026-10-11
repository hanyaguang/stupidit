using System.Diagnostics;
using System.Text;

namespace Stupidit.Agent;

static class AgentUpdate
{
    public static void LaunchInstaller(string setupPath)
    {
        var app = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(app))
            throw new InvalidOperationException("找不到当前客户端的位置");
        var script = Path.Combine(Path.GetTempPath(), "stupidit-upgrade.ps1");
        var body = """
            param([int]$ProcessId, [string]$Setup, [string]$App)
            while (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 1 }
            $installer = Start-Process -FilePath $Setup -ArgumentList '/SILENT' -Wait -PassThru
            if (Test-Path -LiteralPath $App) { Start-Process -FilePath $App }
            if ($installer.ExitCode -eq 0) { Remove-Item -LiteralPath $Setup -Force -ErrorAction SilentlyContinue }
            Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
            """;
        File.WriteAllText(script, body.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var start = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -ProcessId {Environment.ProcessId} -Setup \"{setupPath}\" -App \"{app}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        Process.Start(start);
    }
}

sealed class UpdateDownloadForm : Form
{
    readonly AgentConfig _config;
    readonly ProgressBar _bar = new() { Width = 360, Height = 18, Style = ProgressBarStyle.Continuous };
    readonly Label _label = new() { AutoSize = true, Text = "正在下载安装包…" };
    readonly Button _cancel = new() { Text = "取消", Width = 88, Height = 32, DialogResult = DialogResult.Cancel };
    readonly CancellationTokenSource _cancelSource = new();
    string? _path;

    public string? InstallerPath => _path;

    public UpdateDownloadForm(AgentConfig config)
    {
        _config = config;
        Text = "升级客户端";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(420, 140);
        Font = new Font("Microsoft YaHei UI", 9F);
        Icon = AppIcon.Create();
        CancelButton = _cancel;
        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            Padding = new Padding(20, 18, 20, 12),
            WrapContents = false,
        };
        layout.Controls.Add(_label);
        layout.Controls.Add(_bar);
        layout.Controls.Add(_cancel);
        Controls.Add(layout);
        Load += async (_, _) => await DownloadAsync();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cancelSource.Cancel();
        base.OnFormClosing(e);
    }

    async Task DownloadAsync()
    {
        try
        {
            var progress = new Progress<int>(value =>
            {
                if (!IsDisposed) _bar.Value = Math.Clamp(value, 0, 100);
            });
            _path = await AgentClient.DownloadUpdateAsync(_config, progress, _cancelSource.Token);
            if (IsDisposed) return;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) Close();
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _label.Text = ex.Message;
            _cancel.Text = "关闭";
        }
    }
}
