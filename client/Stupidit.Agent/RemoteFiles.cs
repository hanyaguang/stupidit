using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Stupidit.Agent;

static class RemoteFiles
{
    const int MaxBytes = 32 * 1024 * 1024;
    static readonly Channel<Job> Queue = Channel.CreateUnbounded<Job>();
    static int _started;

    readonly record struct Job(AgentConfig Config, int Id);

    public static void Enqueue(AgentConfig config, int id)
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
            _ = Task.Run(Worker);
        Queue.Writer.TryWrite(new Job(config, id));
    }

    static async Task Worker()
    {
        await foreach (var job in Queue.Reader.ReadAllAsync())
        {
            try
            {
                await Handle(job);
            }
            catch (Exception)
            {
                await Report(job, "{\"ok\":false,\"message\":\"文件传输失败\"}", null);
            }
        }
    }

    static async Task Handle(Job job)
    {
        using var client = Client(job.Config);
        using var metaResponse = await client.GetAsync($"api/remote/agent/transfers/{job.Id}/");
        if (!metaResponse.IsSuccessStatusCode) return;
        using var meta = JsonDocument.Parse(await metaResponse.Content.ReadAsStringAsync());
        var root = meta.RootElement;
        var kind = root.GetProperty("kind").GetString() ?? "";
        var folderName = root.GetProperty("folder").GetString() ?? "";
        var name = root.GetProperty("name").GetString() ?? "";
        var folder = ResolveFolder(folderName);
        if (folder == null)
        {
            await Report(job, "{\"ok\":false,\"message\":\"找不到这个文件夹\"}", null);
            return;
        }
        if (kind == "push")
            await SavePush(job, client, folder, name);
        else if (kind == "pull")
            await SendPull(job, folder, name);
        else if (kind == "list")
            await SendList(job, folder);
    }

    static async Task SavePush(Job job, HttpClient client, string folder, string name)
    {
        if (!SafeName(name))
        {
            await Report(job, "{\"ok\":false,\"message\":\"这个文件名不能使用\"}", null);
            return;
        }
        using var response = await client.GetAsync($"api/remote/agent/transfers/{job.Id}/content/");
        if (!response.IsSuccessStatusCode)
        {
            await Report(job, "{\"ok\":false,\"message\":\"文件传输失败\"}", null);
            return;
        }
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length > MaxBytes)
        {
            await Report(job, "{\"ok\":false,\"message\":\"文件不能超过 32 MB\"}", null);
            return;
        }
        Directory.CreateDirectory(folder);
        var target = UniquePath(folder, name);
        if (target == null)
        {
            await Report(job, "{\"ok\":false,\"message\":\"无法保存这个文件\"}", null);
            return;
        }
        await File.WriteAllBytesAsync(target, bytes);
        await Report(job, "{\"ok\":true}", null);
    }

    static async Task SendPull(Job job, string folder, string name)
    {
        var path = Inside(folder, name);
        if (path == null || !File.Exists(path))
        {
            await Report(job, "{\"ok\":false,\"message\":\"找不到这个文件\"}", null);
            return;
        }
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
        {
            await Report(job, "{\"ok\":false,\"message\":\"文件不能超过 32 MB\"}", null);
            return;
        }
        var bytes = await File.ReadAllBytesAsync(path);
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", name);
        await Report(job, null, form);
    }

    static async Task SendList(Job job, string folder)
    {
        var files = new List<object>();
        if (Directory.Exists(folder))
        {
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                if (files.Count >= 200) break;
                var info = new FileInfo(path);
                if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                if (!SafeName(info.Name) || info.Length > int.MaxValue) continue;
                files.Add(new { name = info.Name, size = info.Length });
            }
        }
        var json = JsonSerializer.Serialize(new { files });
        await Report(job, json, null);
    }

    static async Task Report(Job job, string? json, HttpContent? content)
    {
        try
        {
            using var client = Client(job.Config);
            using var body = content ?? new StringContent(json ?? "{}", Encoding.UTF8, "application/json");
            await client.PostAsync($"api/remote/agent/transfers/{job.Id}/result/", body);
        }
        catch (Exception)
        {
            // 控制台会在等待超时后提示失败
        }
    }

    static HttpClient Client(AgentConfig config)
    {
        var client = new HttpClient
        {
            BaseAddress = new Uri(AgentConfig.NormalizeUrl(config.ServerUrl) + "/"),
            Timeout = TimeSpan.FromMinutes(2),
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Token", config.Token);
        client.DefaultRequestHeaders.Add("X-Device-Key", config.DeviceKey);
        return client;
    }

    static string? ResolveFolder(string folder)
    {
        var path = folder switch
        {
            "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            _ => "",
        };
        if (string.IsNullOrWhiteSpace(path)) return null;
        return Path.GetFullPath(path);
    }

    static bool SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 180) return false;
        if (name is "." or ".." || name.Contains('/') || name.Contains('\\')) return false;
        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    static string? Inside(string folder, string name)
    {
        if (!SafeName(name)) return null;
        var root = Path.GetFullPath(folder);
        var path = Path.GetFullPath(Path.Combine(root, name));
        var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return path;
    }

    static string? UniquePath(string folder, string name)
    {
        var path = Inside(folder, name);
        if (path == null) return null;
        if (!File.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (var index = 2; index < 100; index++)
        {
            var candidate = Inside(folder, $"{stem} ({index}){ext}");
            if (candidate != null && !File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
