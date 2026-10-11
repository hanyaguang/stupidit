using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Stupidit.Agent;

public sealed class MachineInfo
{
    public const int HostnameLimit = 64;
    public const int IpLimit = 64;
    public const int UserLimit = 128;
    public const int CpuLimit = 160;
    public const int RamLimit = 64;
    public const int GraphicLimit = 160;
    public const int BoardLimit = 160;
    public const int ModelLimit = 160;
    public const int SnLimit = 128;

    static readonly HashSet<string> PlaceholderSerials = new(StringComparer.OrdinalIgnoreCase)
    {
        "",
        "none",
        "default string",
        "to be filled by o.e.m.",
        "system serial number",
        "chassis serial number",
        "not specified",
        "not applicable",
        "o.e.m.",
        "0",
        "00000000",
        "123456789",
        "ffffffffffffffff-ffff-ffff-ffff-ffffffffffff",
    };

    public string Hostname { get; init; } = "";
    public string Ip { get; init; } = "";
    public string ComputerUsernames { get; init; } = "";
    public string Cpu { get; init; } = "";
    public string Ram { get; init; } = "";
    public string GraphicCard { get; init; } = "";
    public string Motherboard { get; init; } = "";
    public string Model { get; init; } = "";
    public string Sn { get; init; } = "";

    public Dictionary<string, string> ToPayload() => new()
    {
        ["hostname"] = Hostname,
        ["ip"] = Ip,
        ["computerusernames"] = ComputerUsernames,
        ["cpu"] = Cpu,
        ["ram"] = Ram,
        ["graphiccard"] = GraphicCard,
        ["motherboard"] = Motherboard,
        ["model"] = Model,
        ["sn"] = Sn,
    };

    public static MachineInfo Read()
    {
        try
        {
            var sn = FirstRealSerial(
                Query("Win32_BIOS", "SerialNumber"),
                Query("Win32_ComputerSystemProduct", "UUID"),
                Query("Win32_BaseBoard", "SerialNumber"));
            if (string.IsNullOrWhiteSpace(sn))
                throw new InvalidOperationException("没有读到可用的序列号或主板 UUID");

            return new MachineInfo
            {
                Hostname = Clip(Environment.MachineName, HostnameLimit),
                Ip = Clip(ReadIp(), IpLimit),
                ComputerUsernames = Clip(ReadUser(), UserLimit),
                Cpu = Clip(Join(Query("Win32_Processor", "Name")), CpuLimit),
                Ram = Clip(ReadRam(), RamLimit),
                GraphicCard = Clip(ReadGpu(), GraphicLimit),
                Motherboard = Clip(ReadBoard(), BoardLimit),
                Model = Clip(ReadModel(), ModelLimit),
                Sn = Clip(sn, SnLimit),
            };
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("读取本机信息失败：" + ex.Message, ex);
        }
    }

    static string ReadUser()
    {
        var user = Environment.UserName;
        var domain = Environment.UserDomainName;
        if (!string.IsNullOrWhiteSpace(domain)
            && !domain.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            return domain + "\\" + user;
        return string.IsNullOrWhiteSpace(user) ? "未知" : user;
    }

    static string ReadIp()
    {
        string? fallback = null;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback) continue;
            var props = nic.GetIPProperties();
            var hasGateway = props.GatewayAddresses.Any(item =>
                item.Address.AddressFamily == AddressFamily.InterNetwork && !item.Address.Equals(IPAddress.Any));
            foreach (var address in props.UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                if (IPAddress.IsLoopback(address.Address)) continue;
                var text = address.Address.ToString();
                if (text.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                if (hasGateway) return text;
                fallback ??= text;
            }
        }
        return fallback ?? "未知";
    }

    static string ReadRam()
    {
        long bytes = 0;
        foreach (var capacity in Query("Win32_PhysicalMemory", "Capacity"))
        {
            if (long.TryParse(capacity, out var value)) bytes += value;
        }
        if (bytes <= 0) return "未知";
        var gb = bytes / 1024d / 1024d / 1024d;
        return $"{gb:0.#} GB";
    }

    static string ReadGpu()
    {
        var all = Query("Win32_VideoController", "Name").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var names = all.Where(name => !IsVirtualDisplay(name)).ToList();
        return Join(names.Count > 0 ? names : all);
    }

    static bool IsVirtualDisplay(string name)
    {
        string[] markers =
        {
            "Basic Display",
            "Virtual",
            "IddDriver",
            "Indirect Display",
            "GameViewer",
            "Oray",
            "MuMu",
            "Parsec",
            "Sunshine",
            "spacedesk",
            "Remote Desktop",
        };
        return markers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    static string ReadBoard()
    {
        var maker = FirstRealSerial(Query("Win32_BaseBoard", "Manufacturer"));
        var product = FirstRealSerial(Query("Win32_BaseBoard", "Product"));
        var text = string.Join(" ", new[] { maker, product }.Where(item => !string.IsNullOrWhiteSpace(item)));
        return string.IsNullOrWhiteSpace(text) ? "未知" : text;
    }

    static string ReadModel()
    {
        var maker = FirstRealSerial(Query("Win32_ComputerSystem", "Manufacturer"));
        var model = FirstRealSerial(Query("Win32_ComputerSystem", "Model"));
        if (model != null && IsGenericModel(model)) model = null;
        if (model == null)
            model = FirstRealSerial(Query("Win32_BaseBoard", "Product"));
        var text = string.Join(" ", new[] { maker, model }.Where(item => !string.IsNullOrWhiteSpace(item)));
        return string.IsNullOrWhiteSpace(text) ? "未知" : text;
    }

    static string Join(IEnumerable<string> values)
    {
        var text = string.Join(" / ", values
            .Select(item => item.Trim())
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));
        return string.IsNullOrWhiteSpace(text) ? "未知" : text;
    }

    static string? FirstRealSerial(params IEnumerable<string>[] groups)
    {
        foreach (var group in groups)
        {
            foreach (var value in group)
            {
                var text = value.Trim().Trim('{', '}');
                if (!IsPlaceholder(text)) return text;
            }
        }
        return null;
    }

    static bool IsGenericModel(string value)
    {
        return value.Contains("System Product Name", StringComparison.OrdinalIgnoreCase)
            || value.Contains("To Be Filled", StringComparison.OrdinalIgnoreCase)
            || value.Contains("Default string", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsPlaceholder(string value)
    {
        var text = value.Trim();
        if (PlaceholderSerials.Contains(text)) return true;
        return text.Equals("ffffffff-ffff-ffff-ffff-ffffffffffff", StringComparison.OrdinalIgnoreCase);
    }

    static string Clip(string value, int limit)
    {
        var text = value.Trim();
        if (text.Length <= limit) return text;
        return text[..limit];
    }

    static List<string> Query(string wmiClass, string property)
    {
        var values = new List<string>();
        using var searcher = new ManagementObjectSearcher($"SELECT {property} FROM {wmiClass}");
        using var collection = searcher.Get();
        foreach (ManagementObject item in collection)
        {
            using (item)
            {
                var value = item[property]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value)) values.Add(value);
            }
        }
        return values;
    }
}
