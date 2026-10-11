# 把 Windows 客户端打成可旁加载的 MSIX。
# 本机没有购买的代码签名证书时，用当前用户证书库里的自签名证书签名。
# 安装包和公钥证书写到 client/dist，私钥留在当前用户证书库，不写入仓库。

$ErrorActionPreference = "Stop"
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$client = Join-Path $root "client"
$project = Join-Path $client "Stupidit.Agent\Stupidit.Agent.csproj"
$icon = Join-Path $client "Stupidit.Agent\apple-touch-icon.png"
$template = Join-Path $PSScriptRoot "AppxManifest.xml"
$layout = Join-Path $client ".build\msix"
$dist = Join-Path $client "dist"
$sdk = "C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64"
$makeappx = Join-Path $sdk "makeappx.exe"
$signtool = Join-Path $sdk "signtool.exe"

if (-not (Test-Path $makeappx)) { throw "找不到 makeappx.exe：$makeappx" }
if (-not (Test-Path $signtool)) { throw "找不到 signtool.exe：$signtool" }

[xml]$projectXml = Get-Content -LiteralPath $project -Encoding UTF8
$versionNode = $projectXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($versionNode -notmatch '^(\d+)\.(\d+)\.(\d+)$') { throw "无法从项目文件读取版本：$versionNode" }
$versionName = "$($Matches[1]).$($Matches[2]).$($Matches[3])"
$packageVersion = "$versionName.0"

Write-Host "发布 $packageVersion ..."
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败" }

$published = Join-Path $client "Stupidit.Agent\bin\Release\net8.0-windows\win-x64\publish\Stupidit.Agent.exe"
if (-not (Test-Path $published)) { throw "找不到发布结果：$published" }

$subject = "CN=Stupidit"
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object {
    $_.Subject -eq $subject -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30)
} | Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $subject -KeyUsage DigitalSignature `
        -FriendlyName "Stupidit MSIX" -CertStoreLocation "Cert:\CurrentUser\My" `
        -NotAfter (Get-Date).AddYears(5) `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
}
if ($cert.Subject -ne $subject) { throw "证书使用者与包标识不一致：$($cert.Subject)" }

$public = Join-Path $dist "Stupidit.Agent.cer"
New-Item -ItemType Directory -Force -Path $dist | Out-Null
Export-Certificate -Cert $cert -FilePath $public -Force | Out-Null
$trusted = Get-ChildItem Cert:\CurrentUser\TrustedPeople | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
if (-not $trusted) {
    Import-Certificate -FilePath $public -CertStoreLocation Cert:\CurrentUser\TrustedPeople | Out-Null
}

if (Test-Path $layout) { Remove-Item -LiteralPath $layout -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $layout "Assets") | Out-Null
Copy-Item -LiteralPath $published -Destination (Join-Path $layout "Stupidit.Agent.exe")

Add-Type -AssemblyName System.Drawing
$source = [System.Drawing.Image]::FromFile($icon)
try {
    function Save-Logo([int]$width, [int]$height, [string]$name) {
        $bitmap = New-Object System.Drawing.Bitmap $width, $height
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.Clear([System.Drawing.Color]::Transparent)
        $side = [Math]::Min($width, $height)
        $x = [int](($width - $side) / 2)
        $y = [int](($height - $side) / 2)
        $graphics.DrawImage($source, $x, $y, $side, $side)
        $graphics.Dispose()
        $bitmap.Save((Join-Path $layout "Assets\$name"), [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Dispose()
    }
    Save-Logo 44 44 "Square44x44Logo.png"
    Save-Logo 150 150 "Square150x150Logo.png"
    Save-Logo 50 50 "StoreLogo.png"
    Save-Logo 310 150 "Wide310x150Logo.png"
}
finally {
    $source.Dispose()
}

$manifest = Get-Content -LiteralPath $template -Raw -Encoding UTF8
$manifest = $manifest.Replace("__VERSION__", $packageVersion)
$utf8 = New-Object System.Text.UTF8Encoding $false
[System.IO.File]::WriteAllText((Join-Path $layout "AppxManifest.xml"), $manifest, $utf8)

$msix = Join-Path $dist "Stupidit.Agent-$versionName.msix"
if (Test-Path $msix) { Remove-Item -LiteralPath $msix -Force }
& $makeappx pack /d $layout /p $msix /o
if ($LASTEXITCODE -ne 0) { throw "makeappx 失败" }

& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint /tr http://timestamp.digicert.com /td SHA256 $msix
if ($LASTEXITCODE -ne 0) {
    Write-Host "时间戳服务器不可用，改为本地签名。"
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $msix
    if ($LASTEXITCODE -ne 0) { throw "签名失败" }
}

Write-Host "已生成 $msix"
Write-Host "安装前把 $public 导入“受信任的人”。本机已经导入当前用户。"
