# iPhone 投屏

把 iPhone 屏幕投到 Windows 电脑上，用的是 iPhone 自带的「屏幕镜像」，手机上不用装任何 App。

![连接引导](docs/guide.png)

## 下载使用

1. 到本仓库的 [Releases](../../releases) 页面下载 `iPhone-Mirror-v1.3.zip`
2. 解压到任意文件夹，双击 `iPhone投屏.exe`
3. 第一次打开时 Windows 会弹出防火墙提示，点「允许」
4. iPhone 和电脑连同一个 Wi-Fi。从手机右上角往下滑，点「屏幕镜像」，选「我的电脑」

要求：Windows 10/11 64 位。不需要另外安装 .NET 或 iTunes。

## 功能

- 窗口做成手机外形，可以拖拽、缩放，支持横屏
- 置顶、调节音量、重新连接
- 记住窗口位置、大小和设置（保存在 `%APPDATA%\iPhone投屏`）

## 常见问题

- **列表里找不到电脑**：确认两边连的是同一个 Wi-Fi，并且防火墙已放行。可以重启一下本程序。
- **手机锁屏后断开**：这是 iOS 的规定，解锁后要重新点「屏幕镜像」。

## 从源码编译

1. 下载 [uxplay-windows](https://github.com/leapbtw/uxplay-windows/releases) 的 zip，解压到 `vendor\uxplay\`（这个文件夹里要有 `uxplay-windows.exe`）
2. 运行：

   ```powershell
   powershell -ExecutionPolicy Bypass -File build.ps1
   ```

3. 编译结果在 `build\iPhone投屏\`

外壳程序只用系统自带的 .NET Framework 4 编译器（`csc.exe`）编译，源码是 `src\App.cs` 这一个文件。

## 致谢与许可

- 投屏内核：[UxPlay](https://github.com/FDH2/UxPlay)（GPL-3.0），Windows 版来自 [uxplay-windows](https://github.com/leapbtw/uxplay-windows)
- 本项目使用 [GPL-3.0](LICENSE) 许可证

AirPlay、iPhone 是 Apple Inc. 的商标。本项目与 Apple 没有关联。
