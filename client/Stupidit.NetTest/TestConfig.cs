using System.Text;
using System.Text.Json;

namespace Stupidit.NetTest;

sealed class TestConfig
{
    public const int PayloadLength = 512;
    static readonly byte[] Magic = "STUPIDIT-NETTEST-SLOT-V1\n"u8.ToArray();

    public string Server { get; set; } = "";
    public string Token { get; set; } = "";

    public static TestConfig Load()
    {
        var embedded = TryLoadEmbedded();
        if (embedded != null) return embedded;
        var path = Path.Combine(AppDirectory(), "nettest.json");
        if (!File.Exists(path))
            throw new InvalidOperationException("没有找到测试配置。请从网页重新下载测试程序。");
        return Parse(File.ReadAllText(path));
    }

    static TestConfig? TryLoadEmbedded()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        var bytes = File.ReadAllBytes(path);
        var index = bytes.AsSpan().IndexOf(Magic);
        if (index < 0 || index + Magic.Length + PayloadLength > bytes.Length) return null;
        var payload = bytes.AsSpan(index + Magic.Length, PayloadLength);
        var end = payload.IndexOf((byte)0);
        if (end <= 0) return null;
        return Parse(Encoding.UTF8.GetString(payload[..end]));
    }

    static TestConfig Parse(string json)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var config = JsonSerializer.Deserialize<TestConfig>(json, options)
            ?? throw new InvalidOperationException("测试配置无法读取。");
        config.Server = config.Server.Trim().TrimEnd('/');
        config.Token = config.Token.Trim();
        if (string.IsNullOrWhiteSpace(config.Server) || string.IsNullOrWhiteSpace(config.Token))
            throw new InvalidOperationException("测试配置缺少后台地址或口令。");
        return config;
    }

    public static string AppDirectory()
    {
        var path = Environment.ProcessPath;
        var directory = string.IsNullOrWhiteSpace(path) ? AppContext.BaseDirectory : Path.GetDirectoryName(path);
        return string.IsNullOrWhiteSpace(directory) ? AppContext.BaseDirectory : directory;
    }
}
