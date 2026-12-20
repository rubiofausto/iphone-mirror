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
    /r:System.Xaml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    (Join-Path $root "src\App.cs")
if ($LASTEXITCODE -ne 0) { throw "编译失败" }

# 内核文件
if (-not (Test-Path "$out\engine\uxplay-windows.exe")) {
    Copy-Item -Recurse -Force (Join-Path $root "vendor\uxplay") "$out\engine"
}
# 内核自带的 D3Dcompiler_47.dll 是 Win11 版，依赖新版 VC 运行库，Win10 上用 D3D11 时会弹“无法找到入口”；
# 删掉后自动用系统自带的同名文件（Win10/11 都有）
Remove-Item -Force -ErrorAction SilentlyContinue "$out\engine\D3Dcompiler_47.dll"
"OK -> $out"
