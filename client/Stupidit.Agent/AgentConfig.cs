using System.Text.Json;

namespace Stupidit.Agent;

public sealed class AgentConfig
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string ServerUrl { get; set; } = "http://127.0.0.1:8000";
    public string Token { get; set; } = "";
    public string Username { get; set; } = "";
    public string CompanyCode { get; set; } = "";
    public string DeviceKey { get; set; } = "";
    public int IntervalMinutes { get; set; } = 30;
    public bool StartWithWindows { get; set; }
    public DateTimeOffset? LastReportAt { get; set; }
    public string LastReportMessage { get; set; } = "";
    public bool LastReportOk { get; set; }

    public static string FilePath { get; } = ResolvePath();

    public void EnsureDeviceKey()
    {
        if (!string.IsNullOrWhiteSpace(DeviceKey)) return;
        DeviceKey = Guid.NewGuid().ToString("N");
        Save();
    }

    public static AgentConfig Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AgentConfig();
            var config = JsonSerializer.Deserialize<AgentConfig>(File.ReadAllText(FilePath)) ?? new AgentConfig();
            config.ServerUrl = NormalizeUrl(config.ServerUrl);
            config.CompanyCode = NormalizeCode(config.CompanyCode);
            config.IntervalMinutes = Math.Clamp(config.IntervalMinutes, 5, 1440);
            return config;
        }
        catch
        {
            return new AgentConfig();
        }
    }

    public void Save()
    {
        ServerUrl = NormalizeUrl(ServerUrl);
        CompanyCode = NormalizeCode(CompanyCode);
        IntervalMinutes = Math.Clamp(IntervalMinutes, 5, 1440);
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temp, FilePath, true);
    }

    public static string NormalizeCode(string? code)
    {
        return (code ?? "").Trim().ToUpperInvariant();
    }

    public static string NormalizeUrl(string? url)
    {
        var text = (url ?? "").Trim().TrimEnd('/');
        return string.IsNullOrWhiteSpace(text) ? "http://127.0.0.1:8000" : text;
    }

    static string ResolvePath()
    {
        var overridePath = Environment.GetEnvironmentVariable("STUPIDIT_AGENT_CONFIG");
        if (!string.IsNullOrWhiteSpace(overridePath)) return overridePath;
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Stupidit",
            "agent.json");
    }
}
