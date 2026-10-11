using System.Net;
using System.Text;
using System.Text.Json;

namespace Stupidit.NetTest;

static class ApiClient
{
    public static async Task<TargetConfig> LoadTargetsAsync(TestConfig config)
    {
        using var client = Create(config);
        using var response = await client.GetAsync("api/nettest/client/config/");
        var body = await response.Content.ReadAsStringAsync();
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException(ReadError(body, "测试口令已过期或不存在"));
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadError(body, "无法读取测试配置"));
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

    public static async Task<int> UploadAsync(TestConfig config, string hostname, string windowsUser, IReadOnlyList<TestRecord> records)
    {
        var payload = new Dictionary<string, object?>
        {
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
        using var client = Create(config);
        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("api/nettest/client/results/", content);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(ReadError(body, "上传失败"));
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("records").GetArrayLength();
    }

    static HttpClient Create(TestConfig config)
    {
        var client = new HttpClient { BaseAddress = new Uri(config.Server + "/"), Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Nettest " + config.Token);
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
