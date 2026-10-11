# Stupidit

Stupidit 是一套给组织用的电脑信息系统。网页后台登记公司和人员、记录电脑分配，Windows 托盘客户端上报本机信息。控制台可以按公司限制账号能看到的主机，并在对方同意后远程查看桌面、传文件。

## 目录

- `server/stupidit`：Django 接口、管理后台、下载页
- `web`：Vue 控制台
- `client/Stupidit.Agent`：Windows 托盘客户端
- `client/Stupidit.Console`：Windows 管理控制台
- `client/Stupidit.NetTest`：Windows 网络测试客户端
- `client/macos`：macOS（Apple 芯片）菜单栏客户端
- `client/installer`：Windows 安装包和 MSIX 打包脚本

## 本地运行

需要 Python 3、Node.js，以及 Windows 客户端所需的 .NET 8 SDK。

```bash
pip install "Django==5.0.4" djangorestframework django-jazzmin
cd server/stupidit
python manage.py migrate
python manage.py createsuperuser
python manage.py runserver 127.0.0.1:8000
```

另开一个终端启动远程中继：

```bash
cd server/stupidit
python remote_relay.py
```

再开一个终端启动网页：

```bash
cd web
npm install
npm run dev -- --host 127.0.0.1 --port 5173
```

浏览器打开 `http://127.0.0.1:5173`。开发服务器会把 `/api` 转到 Django，把 `/remote` 转到中继。

Windows 客户端：

```bash
dotnet build client/Stupidit.Agent/Stupidit.Agent.csproj
dotnet build client/Stupidit.Console/Stupidit.Console.csproj
dotnet build client/Stupidit.NetTest/Stupidit.NetTest.csproj
```

## 配置

生产环境请设置自己的密钥，不要使用代码里的开发默认值。

| 变量 | 作用 |
| --- | --- |
| `DJANGO_SECRET_KEY` | Django 密钥 |
| `DJANGO_DEBUG` | 设为 `false` 关闭调试 |
| `DJANGO_ALLOWED_HOSTS` | 允许的主机名，逗号分隔 |
| `DJANGO_CSRF_TRUSTED_ORIGINS` | 可信来源，逗号分隔 |
| `DJANGO_BEHIND_PROXY` | 设为 `true` 时信任反向代理的 HTTPS 头 |
| `STUPIDIT_COOKIE_DOMAIN` | 跨子域共享后台登录时填写的父域名；留空则只使用接口令牌 |
| `VITE_PRODUCTION_BASE` | 网页里网络测试的“生产”地址；不设则使用当前网页来源 |
| `STUPIDIT_PRODUCTION_BASE` | Windows 控制台里网络测试的“生产”地址；不设则与控制台服务器地址相同 |

客户端和管理控制台默认连接 `http://127.0.0.1:8000`，可以在各自的登录界面里改。

远程桌面和文件传输需要中继在运行，并且对方在托盘里同意。文件只在桌面、文档和下载这三个文件夹之间传输，单文件不超过 32 MB。

## 打包

MSIX 脚本会读取客户端版本，并用当前用户证书库里使用者为 `CN=Stupidit` 的证书签名。提交到 Microsoft Store 之前，请同时修改 `client/installer/AppxManifest.xml` 里的 `Identity`、`Publisher`，以及 `client/installer/package-msix.ps1` 里的证书使用者，三者必须一致。`runFullTrust` 是完整信任的 Win32 应用所需的受限能力，商店发布前需要说明用途。

Inno Setup 脚本是 `client/installer/setup.iss`。安装包输出在 `client/dist`，这个目录不会进入仓库。

下载页和隐私策略是给部署方自己改的模板。发布给真实用户之前，请写上你的组织名称和联系方式。

## 不会放进仓库的内容

数据库、远程传输的临时文件、安装包、证书私钥和本机站点配置都已忽略。不要把它们提交上来。

## 许可

本项目以 [MIT 许可证](LICENSE) 发布。
