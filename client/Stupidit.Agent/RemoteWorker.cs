using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Stupidit.Agent;

static class RemoteWorker
{
    public static void Start(SynchronizationContext ui, CancellationToken cancel, Func<AgentConfig> config)
    {
        _ = Task.Run(() => Loop(ui, cancel, config), cancel);
    }

    static async Task Loop(SynchronizationContext ui, CancellationToken cancel, Func<AgentConfig> config)
    {
        var asking = false;
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                if (!asking)
                    asking = await PollOnce(ui, cancel, config());
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // 这一轮失败后继续轮询
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    static async Task<bool> PollOnce(SynchronizationContext ui, CancellationToken cancel, AgentConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Token) || string.IsNullOrWhiteSpace(config.DeviceKey))
            return false;
        string sn;
        try
        {
            sn = MachineInfo.Read().Sn;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        using var client = new HttpClient
        {
            BaseAddress = new Uri(AgentConfig.NormalizeUrl(config.ServerUrl) + "/"),
            Timeout = TimeSpan.FromSeconds(15),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Token", config.Token);
        client.DefaultRequestHeaders.Add("X-Device-Key", config.DeviceKey);
        using var response = await client.GetAsync("api/remote/offers/?sn=" + Uri.EscapeDataString(sn), cancel);
        if (!response.IsSuccessStatusCode) return false;
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        if (!document.RootElement.TryGetProperty("offers", out var offers) || offers.GetArrayLength() == 0)
            return false;
        var offer = offers[0];
        var id = offer.GetProperty("id").GetInt32();
        var name = offer.GetProperty("requester_name").GetString() ?? "管理员";
        var streamUrl = offer.GetProperty("stream_url").GetString() ?? "";
        var allowed = await Ask(ui, name);
        await Decide(client, id, allowed ? "accept" : "reject", cancel);
        if (!allowed || string.IsNullOrWhiteSpace(streamUrl)) return false;
        try
        {
            await Stream(config, streamUrl, cancel);
        }
        finally
        {
            if (!cancel.IsCancellationRequested)
                NotifyEnded(ui, name);
        }
        return false;
    }

    static void NotifyEnded(SynchronizationContext ui, string name)
    {
        ui.Post(_ =>
        {
            MessageBox.Show(
                $"远程控制已结束。\n管理员 {name} 已断开，不能再看到或操作这台电脑。",
                "信息系统",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }, null);
    }

    static Task<bool> Ask(SynchronizationContext ui, string name)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ =>
        {
            var result = MessageBox.Show(
                $"管理员 {name} 请求远程控制这台电脑。\n允许后对方可以看到屏幕、操作键鼠，并在桌面、文档和下载之间传输文件。",
                "信息系统",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            done.TrySetResult(result == DialogResult.Yes);
        }, null);
        return done.Task;
    }

    static async Task Decide(HttpClient client, int id, string decision, CancellationToken cancel)
    {
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"api/remote/offers/{id}/{decision}/", content, cancel);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("远程请求已经结束");
    }

    static async Task Stream(AgentConfig config, string streamUrl, CancellationToken cancel)
    {
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Token " + config.Token);
        socket.Options.SetRequestHeader("X-Device-Key", config.DeviceKey);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await socket.ConnectAsync(new Uri(streamUrl), timeout.Token);
        var buffer = new byte[32];
        var message = await socket.ReceiveAsync(buffer, timeout.Token);
        var text = Encoding.UTF8.GetString(buffer, 0, message.Count);
        if (message.MessageType != WebSocketMessageType.Text || text != "start")
            return;
        await new RfbSession(socket, cancel, config).Run();
    }
}
