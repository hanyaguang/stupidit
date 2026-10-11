namespace Stupidit.NetTest;

sealed class TargetConfig
{
    public string FirmName { get; set; } = "";
    public string PingHost { get; set; } = "";
    public string TracertHost { get; set; } = "";
    public List<ShareTarget> Shares { get; set; } = [];
}

sealed class ShareTarget
{
    public string Unc { get; set; } = "";
    public string Filename { get; set; } = "";
}

sealed class TestRecord
{
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public bool? Ok { get; set; }
    public string Summary { get; set; } = "";
    public Dictionary<string, object?> Detail { get; set; } = [];
}
