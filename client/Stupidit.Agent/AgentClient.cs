using System.Reflection;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using Stupidit.NetTest;

namespace Stupidit.Agent;

public static class AgentClient
{
    public static async Task<(bool Ok, string Token, string Username, string Message)> LoginAsync(
        string serverUrl,
        string username,
        string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            return (false, "", "", "请填写用户名和密码");
        try
        {
            using var client = Create(serverUrl, token: null);
            using var response = await PostJsonAsync(client, "api/auth/login/", new { username, password });
            var body = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                return (false, "", "", ReadError(body, "登录失败"));
            using var document = JsonDocument.Parse(body);
            var token = document.RootElement.GetProperty("token").GetString() ?? "";
            var name = document.RootElement.GetProperty("username").GetString() ?? username.Trim();
            if (string.IsNullOrWhiteSpace(token))
                return (false, "", "", "登录失败");
            return (true, token, name, "登录成功");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (false, "", "", "无法连接服务器，请确认地址和后端是否可用");
        }
    }

    public static async Task<(bool Ok, string Message)> ReportAsync(AgentConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Token))
            return (false, "尚未登录，请先在设置中登录后台账号");
        var companyCode = AgentConfig.NormalizeCode(config.CompanyCode);
        if (string.IsNullOrWhiteSpace(companyCode))
            return (false, "请先在设置中填写公司代码");
        try
        {
            var info = MachineInfo.Read();
            var payload = info.ToPayload();
            payload["company_code"] = companyCode;
            payload["interval_minutes"] = Math.Clamp(config.IntervalMinutes, 5, 1440).ToString();
            if (!string.IsNullOrWhiteSpace(config.DeviceKey))
                payload["device_key"] = config.DeviceKey;
            using var client = Create(config.ServerUrl, config.Token);
            using var response = await PostJsonAsync(client, "api/agent/report/", payload);
            var body = await response.Content.ReadAsStringAsync();
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (false, "登录已失效，请在设置中重新登录");
            if (!response.IsSuccessStatusCode)
                return (false, ReadError(body, "更新失败"));
            var created = false;
            var firmName = "";
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("created", out var flag))
                    created = flag.GetBoolean();
                if (document.RootElement.TryGetProperty("firm_name", out var name))
                    firmName = name.GetString() ?? "";
            }
            catch (JsonException)
            {
                // 上报已经成功，状态文案退回默认说法
            }
            var company = string.IsNullOrWhiteSpace(firmName) ? "" : $"（{firmName}）";
            return (true, created ? $"已登记 {info.Hostname}{company}" : $"已更新 {info.Hostname}{company}");
        }
        catch (InvalidOperationException ex)
        {
            return (false, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, "无法连接服务器，请确认地址和后端是否可用");
        }
    }

    public static string VersionText { get; } = FormatVersion(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0));

    public static async Task<(bool Ok, bool Available, string Version, string Message)> CheckUpdateAsync(AgentConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Token))
            return (false, false, "", "尚未登录，请先在设置中登录后台账号");
        try
        {
            using var client = Create(config.ServerUrl, config.Token, TimeSpan.FromSeconds(30));
            using var response = await client.GetAsync("api/agent/update/");
            var body = await response.Content.ReadAsStringAsync();
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (false, false, "", "登录已失效，请在设置中重新登录");
            if (!response.IsSuccessStatusCode)
                return (false, false, "", ReadError(body, "无法检查更新"));
            using var document = JsonDocument.Parse(body);
            var versionText = document.RootElement.GetProperty("version").GetString() ?? "";
            if (!Version.TryParse(versionText, out var remote))
                return (false, false, "", "服务器上的版本号无法识别");
            var local = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            if (ThreePart(remote) <= ThreePart(local))
                return (true, false, versionText, $"已是最新版本 {VersionText}");
            return (true, true, versionText, $"发现新版本 {versionText}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (false, false, "", "无法连接服务器，请确认地址和后端是否可用");
        }
    }

    public static async Task<string> DownloadUpdateAsync(AgentConfig config, IProgress<int> progress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.Token))
            throw new InvalidOperationException("尚未登录，请先在设置中登录后台账号");
        using var client = Create(config.ServerUrl, config.Token, TimeSpan.FromMinutes(10));
        using var response = await client.GetAsync("api/agent/update/download/", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("登录已失效，请在设置中重新登录");
        if (!response.IsSuccessStatusCode || contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException(ReadError(body, "安装包下载失败"));
        }
        var total = response.Content.Headers.ContentLength ?? 0;
        var target = Path.Combine(Path.GetTempPath(), "stupidit-setup.exe");
        var partial = target + ".part";
        try
        {
            await using (var stream = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                long readTotal = 0;
                while (true)
                {
                    var count = await stream.ReadAsync(buffer, cancellationToken);
                    if (count == 0) break;
                    await file.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                    readTotal += count;
                    if (total > 0)
                        progress.Report((int)Math.Min(100, readTotal * 100 / total));
                }
            }
            await using (var check = File.OpenRead(partial))
            {
                var head = new byte[2];
                if (await check.ReadAsync(head, cancellationToken) < 2 || head[0] != (byte)'M' || head[1] != (byte)'Z')
                    throw new InvalidOperationException("下载的安装包无效");
            }
            File.Move(partial, target, true);
            progress.Report(100);
            return target;
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // 没下完的安装包留在临时目录时，下次升级会重新下载
        }
    }

    static Version ThreePart(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));

    static string FormatVersion(Version version)
    {
        if (version.Build >= 0) return $"{version.Major}.{version.Minor}.{version.Build}";
        return $"{version.Major}.{version.Minor}";
    }

    internal static async Task<TargetConfig> LoadNetTestAsync(AgentConfig config)
    {
        EnsureReady(config);
        using var client = Create(config.ServerUrl, config.Token, TimeSpan.FromSeconds(30));
        var code = Uri.EscapeDataString(AgentConfig.NormalizeCode(config.CompanyCode));
        using var response = await client.GetAsync("api/nettest/agent/config/?company_code=" + code);
        var body = await response.Content.ReadAsStringAsync();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("登录已失效，请在设置中重新登录");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadError(body, "无法读取网络测试配置"));
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var shares = new List<ShareTarget>();
        if (root.TryGetProperty("shares", out var shareArray))
        {
            foreach (var item in shareArray.EnumerateArray())
            {
                shares.Add(new ShareTarget
                {
                    Unc = item.GetProperty("unc").GetString() ?? "",
                    Filename = item.GetProperty("filename").GetString() ?? "",
                });
            }
        }
        return new TargetConfig
        {
            FirmName = root.GetProperty("firm_name").GetString() ?? "",
            PingHost = root.GetProperty("ping_host").GetString() ?? "",
            TracertHost = root.GetProperty("tracert_host").GetString() ?? "",
            Shares = shares,
        };
    }

    internal static async Task<int> UploadNetTestAsync(AgentConfig config, string hostname, string windowsUser, IReadOnlyList<TestRecord> records)
    {
        EnsureReady(config);
        var payload = new Dictionary<string, object?>
        {
            ["company_code"] = AgentConfig.NormalizeCode(config.CompanyCode),
            ["hostname"] = hostname,
            ["windows_user"] = windowsUser,
            ["tested_at"] = DateTimeOffset.Now.ToString("o"),
            ["records"] = records.Select(item => new Dictionary<string, object?>
            {
                ["kind"] = item.Kind,
                ["title"] = item.Title,
                ["ok"] = item.Ok,
                ["summary"] = item.Summary,
                ["detail"] = item.Detail,
            }).ToList(),
        };
        using var client = Create(config.ServerUrl, config.Token, TimeSpan.FromSeconds(30));
        using var response = await PostJsonAsync(client, "api/nettest/agent/results/", payload);
        var body = await response.Content.ReadAsStringAsync();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException("登录已失效，请在设置中重新登录");
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadError(body, "上传失败"));
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("records").GetArrayLength();
    }

    static void EnsureReady(AgentConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Token))
            throw new InvalidOperationException("尚未登录，请先在设置中登录后台账号");
        if (string.IsNullOrWhiteSpace(AgentConfig.NormalizeCode(config.CompanyCode)))
            throw new InvalidOperationException("请先在设置中填写公司代码");
    }

    static async Task<HttpResponseMessage> PostJsonAsync<T>(HttpClient client, string path, T payload)
    {
        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await client.PostAsync(path, content);
    }

    static HttpClient Create(string serverUrl, string? token, TimeSpan? timeout = null)
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri(AgentConfig.NormalizeUrl(serverUrl) + "/"),
            Timeout = timeout ?? TimeSpan.FromSeconds(20),
        };
        if (!string.IsNullOrWhiteSpace(token))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Token", token);
        return client;
    }

    static string ReadError(string body, string fallback)
    {
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            var parts = new List<string>();
            Collect(document.RootElement, parts);
            var text = string.Join("；", parts.Where(item => item.Length > 0));
            return string.IsNullOrWhiteSpace(text) ? fallback : text;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    static void Collect(JsonElement element, List<string> parts)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var text = element.GetString();
                if (!string.IsNullOrWhiteSpace(text)) parts.Add(text);
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) Collect(item, parts);
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) Collect(property.Value, parts);
                break;
        }
    }
}
