using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Stupidit.Console;

sealed class DeskException : Exception
{
    public DeskException(string message, bool unauthorized = false) : base(message)
    {
        Unauthorized = unauthorized;
    }

    public bool Unauthorized { get; }
}

sealed class DeskSettings
{
    public string ApiBase { get; set; } = "http://127.0.0.1:8000";
    public string Token { get; set; } = "";

    public static string Path =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Stupidit", "console.json");

    public static DeskSettings Load()
    {
        try
        {
            if (!File.Exists(Path)) return new DeskSettings();
            var node = JsonNode.Parse(File.ReadAllText(Path)) as JsonObject;
            return new DeskSettings
            {
                ApiBase = Text(node, "apiBase", "http://127.0.0.1:8000"),
                Token = Text(node, "token", ""),
            };
        }
        catch (Exception)
        {
            return new DeskSettings();
        }
    }

    public void Save()
    {
        var folder = System.IO.Path.GetDirectoryName(Path)!;
        Directory.CreateDirectory(folder);
        var body = new JsonObject
        {
            ["apiBase"] = ApiBase,
            ["token"] = Token,
        };
        File.WriteAllText(Path, body.ToJsonString());
    }

    public Uri RelayUri()
    {
        var api = new Uri(ApiBase.TrimEnd('/') + "/");
        if (api.IsLoopback) return new Uri("ws://127.0.0.1:8011");
        var scheme = api.Scheme == "https" ? "wss" : "ws";
        var port = api.IsDefaultPort ? "" : ":" + api.Port;
        return new Uri($"{scheme}://{api.IdnHost}{port}");
    }

    static string Text(JsonObject? node, string name, string fallback)
    {
        var value = node?[name];
        if (value == null || value.GetValueKind() != System.Text.Json.JsonValueKind.String) return fallback;
        var text = value.GetValue<string>().Trim();
        return text.Length == 0 ? fallback : text;
    }
}

sealed class DeskApi
{
    static readonly HashSet<string> SilentFields = new(StringComparer.Ordinal)
    {
        "company_code", "detail", "non_field_errors", "old_password", "new_password", "confirm_password",
    };

    static readonly Dictionary<string, string> Labels = new()
    {
        ["hostname"] = "计算机",
        ["username"] = "用户",
        ["ip"] = "IP",
        ["computerusernames"] = "系统用户名",
        ["cpu"] = "CPU",
        ["ram"] = "内存",
        ["graphiccard"] = "显卡",
        ["motherboard"] = "主板",
        ["model"] = "型号",
        ["purchasedate"] = "购买日期",
        ["sn"] = "SN",
        ["scrapdate"] = "报废日期",
        ["remark"] = "备注",
        ["onboarddate"] = "入职日期",
        ["offboarddate"] = "离职日期",
        ["companyoffice"] = "办公室",
        ["companydepartment"] = "部门",
        ["companyname"] = "公司名称",
        ["name"] = "公司名称",
        ["code"] = "公司代码",
        ["firm"] = "所属公司",
        ["ping_host"] = "Ping 服务器",
        ["tracert_host"] = "Tracert 服务器",
        ["shares"] = "共享文件",
        ["server_base"] = "后台地址",
        ["assigndate"] = "分配日期",
        ["unassighdate"] = "交回日期",
        ["password"] = "密码",
        ["confirm"] = "确认密码",
        ["firms"] = "可访问的公司",
        ["file"] = "文件",
        ["folder"] = "文件夹",
    };

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    public DeskSettings Settings { get; }
    public string Token { get; private set; }
    public string Username { get; private set; } = "";
    public bool Staff { get; private set; }
    public event Action? SessionEnded;

    public DeskApi(DeskSettings settings)
    {
        Settings = settings;
        Token = settings.Token;
    }

    public async Task<bool> Restore()
    {
        if (string.IsNullOrEmpty(Token)) return false;
        try
        {
            await LoadMe();
            return true;
        }
        catch (DeskException ex) when (ex.Unauthorized)
        {
            ClearToken();
            return false;
        }
    }

    public async Task Login(string username, string password)
    {
        var data = await Send("POST", "/api/auth/login/", new JsonObject
        {
            ["username"] = username,
            ["password"] = password,
        }, auth: false);
        var token = JsonText.Str(data, "token");
        if (token.Length == 0) throw new DeskException("登录没有返回凭证");
        Token = token;
        Settings.Token = token;
        Settings.Save();
        Username = JsonText.Str(data, "username");
        Staff = false;
    }

    public async Task LoadMe()
    {
        var data = await Send("GET", "/api/auth/me/");
        Username = JsonText.Str(data, "username");
        Staff = JsonText.Flag(data, "staff");
    }

    public async Task Logout()
    {
        try
        {
            await Send("POST", "/api/auth/logout/");
        }
        catch (DeskException)
        {
            // 服务端拒绝时仍然清除本地登录状态
        }
        ClearToken();
    }

    public Task<JsonNode?> Get(string path) => Send("GET", path);

    public async Task<JsonArray> GetArray(string path)
    {
        var node = await Send("GET", path);
        return node as JsonArray ?? new JsonArray();
    }

    public Task<JsonNode?> Send(string method, string path, JsonNode? body = null, bool auth = true)
    {
        HttpContent? content = null;
        if (body != null)
            content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return SendCore(method, path, content, auth);
    }

    public async Task<JsonNode?> PostFile(string path, string filePath, string folder)
    {
        var info = new FileInfo(filePath);
        if (info.Length > 32 * 1024 * 1024) throw new DeskException("文件不能超过 32 MB");
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(filePath));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", info.Name);
        form.Add(new StringContent(folder), "folder");
        return await SendCore("POST", path, form, true);
    }

    public async Task<byte[]> GetBytes(string path)
    {
        var uri = new Uri(new Uri(Settings.ApiBase.TrimEnd('/') + "/"), path.TrimStart('/'));
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (Token.Length > 0)
            request.Headers.Authorization = new AuthenticationHeaderValue("Token", Token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request);
        }
        catch (Exception)
        {
            throw new DeskException("无法连接服务器，请确认后端已启动");
        }
        using (response)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                ClearToken();
                SessionEnded?.Invoke();
                throw new DeskException("登录已失效，请重新登录", unauthorized: true);
            }
            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync();
                JsonNode? data = null;
                if (text.Length > 0)
                {
                    try { data = JsonNode.Parse(text); }
                    catch (System.Text.Json.JsonException) { data = null; }
                }
                throw new DeskException(FormatError(data));
            }
            return await response.Content.ReadAsByteArrayAsync();
        }
    }

    async Task<JsonNode?> SendCore(string method, string path, HttpContent? content, bool auth)
    {
        var uri = new Uri(new Uri(Settings.ApiBase.TrimEnd('/') + "/"), path.TrimStart('/'));
        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        if (auth && Token.Length > 0)
            request.Headers.Authorization = new AuthenticationHeaderValue("Token", Token);
        if (content != null)
            request.Content = content;
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request);
        }
        catch (Exception)
        {
            throw new DeskException("无法连接服务器，请确认后端已启动");
        }
        using (response)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return null;
            var text = await response.Content.ReadAsStringAsync();
            JsonNode? data = null;
            if (text.Length > 0)
            {
                try
                {
                    data = JsonNode.Parse(text);
                }
                catch (System.Text.Json.JsonException)
                {
                    data = null;
                }
            }
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                ClearToken();
                SessionEnded?.Invoke();
                throw new DeskException("登录已失效，请重新登录", unauthorized: true);
            }
            if (!response.IsSuccessStatusCode)
                throw new DeskException(FormatError(data));
            return data;
        }
    }

    void ClearToken()
    {
        Token = "";
        Username = "";
        Staff = false;
        Settings.Token = "";
        Settings.Save();
    }

    static string FormatError(JsonNode? data)
    {
        if (data is not JsonObject obj) return "请求失败";
        var parts = new List<string>();
        foreach (var pair in obj)
        {
            var text = Flatten(pair.Value);
            if (text.Length == 0) continue;
            if (SilentFields.Contains(pair.Key) || !Labels.TryGetValue(pair.Key, out var label))
                parts.Add(text);
            else
                parts.Add(label + "：" + text);
        }
        return parts.Count == 0 ? "请求失败" : string.Join("；", parts);
    }

    static string Flatten(JsonNode? value)
    {
        if (value == null) return "";
        if (value is JsonArray array)
            return string.Join("，", array.Select(Flatten).Where(item => item.Length > 0));
        if (value is JsonObject obj)
            return string.Join("，", obj.Select(pair => Flatten(pair.Value)).Where(item => item.Length > 0));
        if (value.GetValueKind() == System.Text.Json.JsonValueKind.String) return value.GetValue<string>();
        return value.ToJsonString();
    }
}

static class JsonText
{
    public static string Str(JsonNode? node, string name)
    {
        var value = node?[name];
        if (value == null || value.GetValueKind() == System.Text.Json.JsonValueKind.Null) return "";
        if (value.GetValueKind() == System.Text.Json.JsonValueKind.String) return value.GetValue<string>();
        return value.ToJsonString();
    }

    public static int Num(JsonNode? node, string name)
    {
        var value = node?[name];
        if (value == null || value.GetValueKind() != System.Text.Json.JsonValueKind.Number) return 0;
        return value.GetValue<int>();
    }

    public static bool Flag(JsonNode? node, string name)
    {
        var value = node?[name];
        return value != null && value.GetValueKind() == System.Text.Json.JsonValueKind.True;
    }

    public static List<int> Nums(JsonNode? node, string name)
    {
        var list = new List<int>();
        if (node?[name] is not JsonArray array) return list;
        foreach (var item in array)
        {
            if (item != null && item.GetValueKind() == System.Text.Json.JsonValueKind.Number)
                list.Add(item.GetValue<int>());
        }
        return list;
    }

    public static string When(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "—";
        if (!DateTime.TryParse(value, out var time)) return value;
        if (time.Kind == DateTimeKind.Utc) time = time.ToLocalTime();
        return time.ToString("yyyy-MM-dd HH:mm:ss");
    }
}
