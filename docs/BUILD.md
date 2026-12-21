# 源码编译与许可

## 编译

1. 下载 [uxplay-windows](https://github.com/leapbtw/uxplay-windows/releases) **2.0.0.1736** 的 `uxplay-windows.zip`（其他版本会因补丁对不上而编译失败），解压到 `vendor\uxplay\`（这个文件夹里要有 `uxplay-windows.exe`）
2. 运行：

   ```powershell
   powershell -ExecutionPolicy Bypass -File build.ps1
   ```

3. 编译结果在 `build\iPhone投屏\`

外壳程序的源码是 `src\App.cs`，用系统自带的 .NET Framework 4 编译器编译。

## 对内核的修改

发布包里的 `uxplay-windows.exe` 被修改过：改了两处时间计算，修复手机长时间锁屏后解锁画面卡死。修改内容和说明都在 [build.ps1](../build.ps1) 里。发布包还去掉了内核自带的 `D3Dcompiler_47.dll`，改用系统自带的。

## 许可

- 本项目使用 [GPL-3.0](../LICENSE) 许可证
- 投屏内核：[UxPlay](https://github.com/FDH2/UxPlay)（GPL-3.0），Windows 版来自 [uxplay-windows](https://github.com/leapbtw/uxplay-windows)（GPL-3.0）

AirPlay、iPhone 是 Apple Inc. 的商标。
