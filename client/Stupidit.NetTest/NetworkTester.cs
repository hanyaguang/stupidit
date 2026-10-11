using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;

namespace Stupidit.NetTest;

static class NetworkTester
{
    public static async Task<List<TestRecord>> RunAsync(TargetConfig target, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var records = new List<TestRecord>
        {
            await PingAsync(target.PingHost, progress, cancellationToken),
            await TracertAsync(target.TracertHost, progress, cancellationToken),
        };
        records.AddRange(ReadAdapters(progress));
        foreach (var share in target.Shares)
            records.AddRange(await CopyShareAsync(share, progress, cancellationToken));
        return records;
    }

    static async Task<TestRecord> PingAsync(string host, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report($"正在 ping {host}");
        const int count = 4;
        var times = new List<long>();
        var lines = new List<string>();
        try
        {
            using var ping = new Ping();
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var reply = await ping.SendPingAsync(host, TimeSpan.FromSeconds(2), cancellationToken: cancellationToken);
                if (reply.Status == IPStatus.Success)
                {
                    times.Add(reply.RoundtripTime);
                    lines.Add($"第 {i + 1} 次：{reply.RoundtripTime} ms，来自 {reply.Address}");
                }
                else
                {
                    lines.Add($"第 {i + 1} 次：{reply.Status}");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Record("ping", $"Ping {host}", false, ex.Message, new() { ["host"] = host, ["output"] = ex.Message });
        }

        var received = times.Count;
        var loss = (count - received) * 100 / count;
        var summary = received == 0
            ? $"{host} 没有响应"
            : $"{host} 丢包 {loss}%，平均 {times.Average():0} ms";
        progress.Report(summary);
        return Record("ping", $"Ping {host}", received > 0, summary, new()
        {
            ["host"] = host,
            ["sent"] = count,
            ["received"] = received,
            ["loss_percent"] = loss,
            ["min_ms"] = times.Count == 0 ? null : times.Min(),
            ["avg_ms"] = times.Count == 0 ? null : Math.Round(times.Average(), 1),
            ["max_ms"] = times.Count == 0 ? null : times.Max(),
            ["output"] = string.Join("\r\n", lines),
        });
    }

    static async Task<TestRecord> TracertAsync(string host, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report($"正在 tracert {host}");
        if (!Regex.IsMatch(host, @"^[A-Za-z0-9.-]{1,253}$") || host.Contains("..", StringComparison.Ordinal))
            return Record("tracert", $"路由 {host}", false, "服务器地址不正确", new() { ["host"] = host });
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var outputEncoding = Encoding.GetEncoding(936);
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = "tracert",
                Arguments = $"-d -h 20 -w 1000 {host}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = outputEncoding,
                StandardErrorEncoding = outputEncoding,
            };
            process.Start();
            var readOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var readError = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(50));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                process.Kill(entireProcessTree: true);
                return Record("tracert", $"路由 {host}", false, $"{host} 路由跟踪超时", new() { ["host"] = host, ["output"] = "超时" });
            }
            var output = (await readOutput + await readError).Trim();
            if (output.Length > 8000) output = output[..8000];
            var hopLines = output.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0 && char.IsDigit(line[0])).ToList();
            var addresses = new List<string> { host };
            try
            {
                addresses.AddRange((await Dns.GetHostAddressesAsync(host, cancellationToken)).Select(item => item.ToString()));
            }
            catch (Exception)
            {
                // 地址已经写在输出里，解析失败时只按原地址判断
            }
            var reached = hopLines.Any(line => !line.Contains('*') && addresses.Any(address => line.Contains(address, StringComparison.OrdinalIgnoreCase)));
            var hops = hopLines.Count;
            var summary = reached ? $"{host} 已到达，约 {hops} 跳" : $"{host} 没有到达";
            progress.Report(summary);
            return Record("tracert", $"路由 {host}", reached, summary, new()
            {
                ["host"] = host,
                ["reached"] = reached,
                ["hops"] = hops,
                ["output"] = output,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Record("tracert", $"路由 {host}", false, ex.Message, new() { ["host"] = host, ["output"] = ex.Message });
        }
    }

    static List<TestRecord> ReadAdapters(IProgress<string> progress)
    {
        progress.Report("正在读取网卡");
        var wireless = ReadWirelessInterfaces();
        var records = new List<TestRecord>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            if (adapter.OperationalStatus != OperationalStatus.Up) continue;
            var properties = adapter.GetIPProperties();
            var ips = properties.UnicastAddresses
                .Select(item => item.Address.ToString())
                .Where(item => item.Contains('.'))
                .ToList();
            var gateways = properties.GatewayAddresses.Select(item => item.Address.ToString()).Where(item => item.Contains('.')).ToList();
            var dns = properties.DnsAddresses.Select(item => item.ToString()).Where(item => item.Contains('.')).ToList();
            var mac = BitConverter.ToString(adapter.GetPhysicalAddress().GetAddressBytes());
            var speed = adapter.Speed > 0 ? adapter.Speed / 1_000_000 : 0;
            var ssid = MatchWirelessName(adapter.Name, mac, adapter.NetworkInterfaceType, wireless);
            var parts = new List<string> { adapter.Name };
            if (ssid.Length > 0) parts.Add($"WiFi {ssid}");
            if (ips.Count > 0) parts.Add(string.Join("、", ips));
            parts.Add($"{speed} Mbps");
            records.Add(Record("adapter", adapter.Name, true, string.Join("，", parts), new()
            {
                ["name"] = adapter.Name,
                ["description"] = adapter.Description,
                ["status"] = adapter.OperationalStatus.ToString(),
                ["ssid"] = ssid,
                ["ips"] = ips,
                ["mac"] = mac,
                ["gateways"] = gateways,
                ["dns"] = dns,
                ["speed_mbps"] = speed,
            }));
        }
        if (records.Count == 0)
        {
            records.Add(Record("adapter", "网卡", false, "没有已连接的网卡", new() { ["status"] = "Down" }));
        }
        progress.Report($"已连接网卡 {records.Count(item => item.Ok == true)} 块");
        return records;
    }

    static string MatchWirelessName(string adapterName, string mac, NetworkInterfaceType type, IReadOnlyList<WirelessInterface> wireless)
    {
        var connected = wireless.Where(item => item.Ssid.Length > 0 && (item.Connected || !wireless.Any(other => other.Connected))).ToList();
        var normalized = NormalizeMac(mac);
        var byMac = connected.FirstOrDefault(item => item.Mac.Length > 0 && item.Mac == normalized);
        if (byMac != null) return byMac.Ssid;
        var byName = connected.FirstOrDefault(item => item.Name.Equals(adapterName, StringComparison.OrdinalIgnoreCase));
        if (byName != null) return byName.Ssid;
        if (connected.Count == 1 && type == NetworkInterfaceType.Wireless80211) return connected[0].Ssid;
        return "";
    }

    static List<WirelessInterface> ReadWirelessInterfaces()
    {
        var items = new List<WirelessInterface>();
        try
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = "wlan show interfaces",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            process.Start();
            using var memory = new MemoryStream();
            var copy = process.StandardOutput.BaseStream.CopyToAsync(memory);
            if (!process.WaitForExit(5000))
            {
                process.Kill(entireProcessTree: true);
                return items;
            }
            copy.GetAwaiter().GetResult();
            WirelessInterface? current = null;
            foreach (var raw in DecodeNetsh(memory.ToArray()).Split('\n'))
            {
                var line = raw.Trim();
                var split = line.IndexOf(':');
                if (split <= 0) continue;
                var key = line[..split].Trim();
                var value = line[(split + 1)..].Trim();
                if (key is "名称" or "Name")
                {
                    current = new WirelessInterface { Name = value };
                    items.Add(current);
                    continue;
                }
                if (key.Equals("SSID", StringComparison.OrdinalIgnoreCase))
                {
                    if (current == null)
                    {
                        current = new WirelessInterface();
                        items.Add(current);
                    }
                    current.Ssid = value;
                    continue;
                }
                if (current == null) continue;
                if (key is "状态" or "State") current.Connected = value.Equals("已连接", StringComparison.Ordinal) || value.Equals("connected", StringComparison.OrdinalIgnoreCase);
                else if (key is "物理地址" or "Physical address") current.Mac = NormalizeMac(value);
            }
        }
        catch (Exception)
        {
            return items;
        }
        return items;
    }

    static string DecodeNetsh(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (Exception ex) when (ex is DecoderFallbackException or ArgumentException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(936).GetString(bytes);
        }
    }

    static string NormalizeMac(string value)
    {
        var chars = value.Where(Uri.IsHexDigit).ToArray();
        return new string(chars).ToUpperInvariant();
    }

    sealed class WirelessInterface
    {
        public string Name { get; set; } = "";
        public string Ssid { get; set; } = "";
        public string Mac { get; set; } = "";
        public bool Connected { get; set; }
    }

    static async Task<List<TestRecord>> CopyShareAsync(ShareTarget share, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var source = Path.Combine(share.Unc, share.Filename);
        var local = Path.Combine(Path.GetTempPath(), "stupidit-nettest-" + Guid.NewGuid().ToString("N"));
        var remote = Path.Combine(share.Unc, "stupidit-nettest-" + Guid.NewGuid().ToString("N") + ".bin");
        var records = new List<TestRecord>();
        try
        {
            records.Add(await MeasureDownloadAsync(share, source, local, progress, cancellationToken));
            records.Add(await MeasureUploadAsync(share, local, remote, progress, cancellationToken));
            return records;
        }
        finally
        {
            TryDelete(local);
            TryDelete(remote);
        }
    }

    static async Task<TestRecord> MeasureDownloadAsync(ShareTarget share, string source, string destination, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report($"正在下载 {source}");
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous);
            await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous);
            var measured = await CopyLimitedAsync(input, output, cancellationToken);
            return SpeedRecord(share, "下载", source, measured);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Record("smb", $"下载 {source}", false, ex.Message, ShareDetail(share, "下载", 0, 0, 0, false, ex.Message));
        }
    }

    static async Task<TestRecord> MeasureUploadAsync(ShareTarget share, string source, string destination, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report($"正在上传到 {share.Unc}");
        if (!File.Exists(source) || new FileInfo(source).Length == 0)
            return Record("smb", $"上传 {share.Unc}", false, "没有可上传的数据", ShareDetail(share, "上传", 0, 0, 0, false, "没有可上传的数据"));
        try
        {
            await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous);
            await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.Asynchronous);
            var measured = await CopyLimitedAsync(input, output, cancellationToken);
            return SpeedRecord(share, "上传", share.Unc, measured);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Record("smb", $"上传 {share.Unc}", false, ex.Message, ShareDetail(share, "上传", 0, 0, 0, false, ex.Message));
        }
    }

    static async Task<CopyMeasure> CopyLimitedAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var watch = Stopwatch.StartNew();
        var buffer = new byte[128 * 1024];
        long total = 0;
        var stopped = false;
        while (true)
        {
            int read;
            try
            {
                read = await input.ReadAsync(buffer, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                stopped = true;
                break;
            }
            if (read == 0) break;
            try
            {
                await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                stopped = true;
                break;
            }
            total += read;
        }
        watch.Stop();
        return new CopyMeasure(total, watch.Elapsed.TotalSeconds, stopped);
    }

    static TestRecord SpeedRecord(ShareTarget share, string direction, string titlePath, CopyMeasure measured)
    {
        if (measured.Total <= 0)
        {
            var empty = measured.Stopped ? $"{direction}在 1 分钟内没有数据" : $"{direction}没有读到数据";
            return Record("smb", $"{direction} {titlePath}", false, empty, ShareDetail(share, direction, 0, measured.Seconds, 0, measured.Stopped, empty));
        }
        var seconds = Math.Max(measured.Seconds, 0.001);
        var mbps = Math.Round(measured.Total * 8 / seconds / 1_000_000, 2);
        var summary = measured.Stopped
            ? $"{direction}速度 {mbps} Mbps，已测 60 秒，{FormatSize(measured.Total)}"
            : $"{direction}速度 {mbps} Mbps，{FormatSize(measured.Total)}";
        return Record("smb", $"{direction} {titlePath}", true, summary, ShareDetail(share, direction, measured.Total, seconds, mbps, measured.Stopped, ""));
    }

    static Dictionary<string, object?> ShareDetail(ShareTarget share, string direction, long bytes, double seconds, double mbps, bool stopped, string error)
    {
        var detail = new Dictionary<string, object?>
        {
            ["unc"] = share.Unc,
            ["filename"] = share.Filename,
            ["direction"] = direction,
            ["bytes"] = bytes,
            ["seconds"] = Math.Round(seconds, 3),
            ["mbps"] = mbps,
            ["stopped"] = stopped,
        };
        if (error.Length > 0) detail["error"] = error;
        return detail;
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // 测速文件留在临时目录或共享里时，下次测试会使用新的文件名
        }
    }

    readonly record struct CopyMeasure(long Total, double Seconds, bool Stopped);

    static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024) return $"{bytes / 1024d / 1024d:0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024d:0.0} KB";
        return $"{bytes} B";
    }

    static TestRecord Record(string kind, string title, bool ok, string summary, Dictionary<string, object?> detail) => new()
    {
        Kind = kind,
        Title = title,
        Ok = ok,
        Summary = summary,
        Detail = detail,
    };
}
