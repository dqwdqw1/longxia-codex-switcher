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
if (Test-Path -LiteralPath $distDir) {
    Remove-Item -LiteralPath $distDir -Recurse -Force
}
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

$exeOut = Join-Path $root 'CodexSwitcher.exe'
$manifest = Join-Path $root 'src\app.manifest'
$srcFiles = Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }

Write-Host "=== Compiling CodexSwitcher.exe ($($srcFiles.Count) source files) ==="
& $csc /nologo /codepage:65001 /optimize+ /target:winexe /platform:anycpu `
    /win32manifest:$manifest `
    /out:$exeOut `
    /lib:$wpfDir `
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
$zipRelease = Join-Path $distDir 'Longxia-Codex-Switcher-v3.5.zip'
$zipCompat = Join-Path $distDir 'Longxia-Codex-Switcher-v3.2.zip'
Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zipCn -Force
Copy-Item -LiteralPath $zipCn -Destination $zipRelease -Force
Copy-Item -LiteralPath $zipCn -Destination $zipCompat -Force
Remove-Item -LiteralPath $stageDir -Recurse -Force

$exeHash = (Get-FileHash -LiteralPath $exeOut -Algorithm SHA256).Hash.ToLowerInvariant()
$versionManifest = [ordered]@{
    version             = '3.5.0'
    display_version     = 'v3.5'
    sha256              = $exeHash
    published_at        = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    download_url        = 'https://api.longxiadev.store/docs/CodexSwitcher.exe'
    backup_download_url = 'https://github.com/dqwdqw1/longxia-codex-switcher/releases/latest/download/CodexSwitcher.exe'
    changelog           = 'v3.5 更新：新增本地 DPAPI 加密记忆（自动恢复密钥、勾选模型、主题与登录态）、客户端内直接切换 Key 分组、真实流式首字延迟连通性测试与一键热更新。'
}
$manifestPath = Join-Path $distDir 'codex-version.json'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($manifestPath, ($versionManifest | ConvertTo-Json -Depth 4), $utf8NoBom)

Write-Host "Built EXE: $exeOut ($((Get-Item $exeOut).Length) bytes, sha256=$exeHash)"
Write-Host "Built ZIP: $zipRelease ($((Get-Item $zipRelease).Length) bytes)"
Write-Host "Built Manifest: $manifestPath"
