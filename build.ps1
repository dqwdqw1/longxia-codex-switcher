# ============================================================================
# 龙虾助手 · Codex Desktop 一键编译打包脚本
# 说明：直接调用 Windows 10/11 系统自带的 .NET Framework 4.x 编译器 (csc.exe)，
#       无需安装 Visual Studio、.NET SDK 或 Python，双击 build.cmd 即可生成单文件 EXE。
# ============================================================================
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpfDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'

if (-not (Test-Path -LiteralPath $csc)) {
    throw "未找到系统自带编译器 csc.exe: $csc"
}

$distDir = Join-Path $root 'dist'
$stageDir = Join-Path $distDir 'stage'
$sdk = Join-Path $distDir 'webview-sdk'
$pkg = Join-Path $distDir 'webview.zip'
$version = '1.0.4402.50'
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
if (!(Test-Path -LiteralPath $pkg)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -OutFile $pkg
}
if ((Get-FileHash $pkg).Hash -ne 'CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B') { throw 'WebView2 package checksum mismatch' }
Expand-Archive -LiteralPath $pkg -DestinationPath $sdk -Force
$core = Join-Path $sdk 'lib/net462/Microsoft.Web.WebView2.Core.dll'
$wv = Join-Path $sdk 'lib/net462/Microsoft.Web.WebView2.Wpf.dll'
$x64 = Join-Path $sdk 'runtimes/win-x64/native/WebView2Loader.dll'
$x86 = Join-Path $sdk 'runtimes/win-x86/native/WebView2Loader.dll'
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

$exeOut = Join-Path $root 'CodexSwitcher.exe'
$manifest = Join-Path $root 'src\app.manifest'
$srcFiles = Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }

Write-Host "=== Compiling CodexSwitcher.exe ($($srcFiles.Count) source files) ==="
& $csc /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu `
    /win32manifest:$manifest `
    /out:$exeOut `
    /lib:$wpfDir `
    "/r:$core" "/r:$wv" `
    "/resource:$core,Microsoft.Web.WebView2.Core.dll" "/resource:$wv,Microsoft.Web.WebView2.Wpf.dll" `
    "/resource:$x64,loader64" "/resource:$x86,loader32" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Security.dll `
    /r:System.Net.Http.dll `
    /r:System.Web.Extensions.dll `
    /r:System.Xaml.dll `
    /r:WindowsBase.dll `
    /r:PresentationCore.dll `
    /r:PresentationFramework.dll `
    $srcFiles

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Copy-Item -LiteralPath $exeOut -Destination (Join-Path $stageDir 'CodexSwitcher.exe') -Force
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $stageDir 'README.md') -Force

$zipCn = Join-Path $distDir 'codex登录切换.zip'
$zipRelease = Join-Path $distDir 'Longxia-Codex-Switcher-v3.7.3.zip'
Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zipCn -Force
Copy-Item -LiteralPath $zipCn -Destination $zipRelease -Force

Remove-Item -LiteralPath $stageDir -Recurse -Force

$exeHash = (Get-FileHash -LiteralPath $exeOut -Algorithm SHA256).Hash.ToLowerInvariant()
$versionManifest = [ordered]@{
    version             = '3.7.3'
    display_version     = 'v3.7.3'
    sha256              = $exeHash
    published_at        = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    download_url        = 'https://github.com/dqwdqw1/longxia-codex-switcher/releases/download/v3.7.3/CodexSwitcher.exe'
    backup_download_url = 'https://github.com/dqwdqw1/longxia-codex-switcher/releases/latest/download/CodexSwitcher.exe'
    changelog           = '修复微软商店版 ChatGPT Work / Codex 桌面端无法被自动识别的问题（自动优选本机最新内核），并为「一键安装 Codex」新增国内高速镜像直装兜底（无需 Node.js 与代理）。'
}
$manifestPath = Join-Path $distDir 'codex-version.json'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($manifestPath, ($versionManifest | ConvertTo-Json -Depth 4), $utf8NoBom)

Write-Host "Built EXE: $exeOut ($((Get-Item $exeOut).Length) bytes, sha256=$exeHash)"
Write-Host "Built ZIP: $zipRelease ($((Get-Item $zipRelease).Length) bytes)"
Write-Host "Built Manifest: $manifestPath"
