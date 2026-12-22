# 编译外壳程序并组装发布目录：build\iPhone投屏\
# 用法：powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$out  = Join-Path $root "build\iPhone投屏"
$fw   = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf  = "$fw\WPF"
New-Item -ItemType Directory -Force $out | Out-Null

# 图标：两个叠加的圆角方框（由 tools\make_icon.py 生成）
$ico = Join-Path $root "src\app.ico"
if (-not (Test-Path $ico)) { python (Join-Path $root "tools\make_icon.py") }

& "$fw\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 `
    "/out:$out\iPhone投屏.exe" "/win32icon:$ico" `
    /r:"$wpf\PresentationFramework.dll" /r:"$wpf\PresentationCore.dll" /r:"$wpf\WindowsBase.dll" `
    /r:System.Core.dll /r:System.Xaml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.ServiceProcess.dll `
    (Join-Path $root "src\*.cs")
if ($LASTEXITCODE -ne 0) { throw "编译失败" }

# 内核文件
if (-not (Test-Path "$out\engine\uxplay-windows.exe")) {
    Copy-Item -Recurse -Force (Join-Path $root "vendor\uxplay") "$out\engine"
}
# 内核自带的 D3Dcompiler_47.dll 是 Win11 版，依赖新版 VC 运行库，Win10 上用 D3D11 时会弹“无法找到入口”；
# 删掉后自动用系统自带的同名文件（Win10/11 都有）
Remove-Item -Force -ErrorAction SilentlyContinue "$out\engine\D3Dcompiler_47.dll"

# 内核补丁（只针对 uxplay-windows 2.0.0.1736 / UxPlay 1.73.6 的 video_process，先核对原始字节，对不上就停止）
# 1) 每帧都按最新 NTP 校准的本地时间重算时钟偏移：手机深度休眠时时钟几乎停走，固定偏移会让解锁后的时间戳整体错位
# 2) 修复“adjust timestamps”重试时把偏移再加一遍的 bug：那一帧会被排到极远的将来，后面画面全部卡死
$exe = "$out\engine\uxplay-windows.exe"
$bytes = [IO.File]::ReadAllBytes($exe)
function Hex($s) { [byte[]]($s -split ' ' | ForEach-Object { [Convert]::ToByte($_, 16) }) }
$patches = @(
    @{ Off = 0xdac0; Old = (Hex "0f 84 9a 00 00 00");                New = (Hex "e9 9b 00 00 00 90") },
    @{ Off = 0xdb45; Old = (Hex "48 8b 53 20 eb 91 0f 1f 44 00 00"); New = (Hex "48 8b 53 20 48 8b 44 24 28 eb 8c") }
)
$changed = $false
foreach ($p in $patches) {
    $cur = $bytes[$p.Off..($p.Off + $p.Old.Length - 1)]
    if (-not (Compare-Object $cur $p.New -SyncWindow 0)) { continue }                  # 已打过
    if (Compare-Object $cur $p.Old -SyncWindow 0) { throw ("内核版本不符，补丁位置 0x{0:x} 的字节对不上" -f $p.Off) }
    [Array]::Copy($p.New, 0, $bytes, $p.Off, $p.New.Length); $changed = $true
}
if ($changed) { [IO.File]::WriteAllBytes($exe, $bytes); "内核补丁已应用" }
"OK -> $out"
