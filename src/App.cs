// iPhone 投屏 —— 极简手机外壳窗口，内核为 UxPlay（engine 文件夹）。
// 编译：build.ps1（使用 Windows 自带的 .NET Framework csc，C# 5 语法）。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

[assembly: AssemblyTitle("iPhone 投屏")]
[assembly: AssemblyProduct("iPhone 投屏")]
[assembly: AssemblyVersion("1.4.0.0")]

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool created;
        bool isDemo = Array.IndexOf(args, "--demo") >= 0;
        var mutex = new Mutex(true, isDemo ? "Local\\iPhoneMirrorShellDemo" : "Local\\iPhoneMirrorShell", out created);
        const string showName = "Local\\iPhoneMirrorShellShow";
        if (!created)
        {
            // 已经在运行：让它把窗口显示到前面
            EventWaitHandle ev;
            if (!isDemo && EventWaitHandle.TryOpenExisting(showName, out ev)) { Native.AllowSetForegroundWindow(-1); ev.Set(); }
            return;
        }
        Log.Init();
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log.Write("崩溃: " + e.ExceptionObject); PhoneShell.RemoveTray(); };
        AppDomain.CurrentDomain.ProcessExit += delegate { PhoneShell.RemoveTray(); };
        var app = new Application();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
        {
            Log.Write("界面异常: " + e.Exception);
            e.Handled = true;
        };
        var shell = new PhoneShell(Array.IndexOf(args, "--demo") >= 0);
        shell.Start();
        if (!isDemo)
        {
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, showName);
            ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(shell.ShowWindow)); }, null, -1, false);
        }
        app.Run();
        GC.KeepAlive(mutex);
    }
}

enum MirrorState { Waiting, Streaming, Locked, Lost, Error }

// 运行日志：%APPDATA%\iPhone投屏\app.log（上一次的保存为 app.prev.log）
static class Log
{
    static readonly object gate = new object();
    static string file;

    public static void Init()
    {
        try
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "iPhone投屏");
            Directory.CreateDirectory(dir);
            file = System.IO.Path.Combine(dir, "app.log");
            string prev = System.IO.Path.Combine(dir, "app.prev.log");
            if (File.Exists(file)) { if (File.Exists(prev)) File.Delete(prev); File.Move(file, prev); }
        }
        catch { }
        Write("启动");
    }

    static StreamWriter writer;
    static long written;

    public static void Write(string msg)
    {
        if (file == null) return;
        lock (gate)
        {
            try
            {
                if (written > 40 * 1024 * 1024) return;
                if (writer == null) writer = new StreamWriter(file, true, new UTF8Encoding(false)) { AutoFlush = true };
                string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg;
                writer.WriteLine(line);
                written += line.Length * 2;
            }
            catch { }
        }
    }
}

class Settings
{
    // 没有保存过位置（NaN）时放在主显示器右侧居中
    public double Left = double.NaN, Top = double.NaN, Short = 555;
    public bool Topmost = false;
    public double Volume = 0.5;
    public double Ratio = 2556.0 / 1179.0;   // 上次连接机型的屏幕长宽比
    public string Name = "我的电脑";
    public bool PasswordOn = false;
    public string Password = "";      // 4 位数字
    public bool HighQuality = true;

    static string Dir { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "iPhone投屏"); } }
    static string FilePath { get { return System.IO.Path.Combine(Dir, "settings.ini"); } }

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (!File.Exists(FilePath)) return s;
            foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i <= 0) continue;
                string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                double d;
                bool num = double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d);
                if (k == "left" && num) s.Left = d;
                else if (k == "top" && num) s.Top = d;
                else if (k == "size" && num) s.Short = d;
                else if (k == "topmost") s.Topmost = v == "1";
                else if (k == "volume" && num) s.Volume = Math.Max(0, Math.Min(1, d));
                else if (k == "ratio" && num && d > 1.2 && d < 3) s.Ratio = d;
                else if (k == "name" && v.Length > 0) s.Name = v;
                else if (k == "password_on") s.PasswordOn = v == "1";
                else if (k == "password" && Regex.IsMatch(v, "^[0-9]{4}$")) s.Password = v;
                else if (k == "quality") s.HighQuality = v != "low";
            }
        }
        catch { }
        if (s.Password.Length == 0) s.PasswordOn = false;
        return s;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            File.WriteAllText(FilePath,
                "left=" + Left.ToString(ci) + "\r\ntop=" + Top.ToString(ci) + "\r\nsize=" + Short.ToString(ci) +
                "\r\ntopmost=" + (Topmost ? "1" : "0") + "\r\nvolume=" + Volume.ToString(ci) + "\r\nratio=" + Ratio.ToString(ci) + "\r\nname=" + Name +
                "\r\npassword_on=" + (PasswordOn ? "1" : "0") + "\r\npassword=" + Password + "\r\nquality=" + (HighQuality ? "high" : "low") + "\r\n", new UTF8Encoding(false));
        }
        catch { }
    }
}

class PhoneShell
{
    const double Bezel = 7;

    readonly bool demo;
    readonly bool raw = Array.IndexOf(Environment.GetCommandLineArgs(), "--raw") >= 0;
    readonly Settings cfg;
    Window host;    // 装视频的窗口（在下层，任务栏显示它）
    Window shell;   // 手机外壳（在上层，透明，负责外观与鼠标）
    IntPtr hostHwnd;

    double ratio = 2556.0 / 1179.0;   // 长边 / 短边，默认 iPhone 15
    bool landscape;
    MirrorState state = MirrorState.Waiting;
    bool streamStopped;   // 收到手机的停止推流包后为 true，直到重新开始推流

    Path bezelPath, edgePath, island, classicDeco, classicRing;
    Border hole, overlay, toolbar, pinBtn, toolbarHost, pinBadge;
    Viewbox guide;
    StackPanel statusPanel;
    const double TopBar = 50;   // 手机上方放工具条的透明区高度
    Path overlayIcon;
    TextBlock overlayText;
    Border retryBtn;
    string errorText = "";
    Storyboard pulse;

    Engine engine;
    IntPtr videoHwnd = IntPtr.Zero;
    int trayRemovedPid;
    DispatcherTimer finder;

    public PhoneShell(bool demo)
    {
        this.demo = demo;
        cfg = Settings.Load();
        if (cfg.Short < 160) cfg.Short = 160;
        ratio = cfg.Ratio;
    }

    double ShortSide { get { return cfg.Short; } }
    double SW { get { return landscape ? ShortSide * ratio : ShortSide; } }
    double SH { get { return landscape ? ShortSide : ShortSide * ratio; } }
    // 外壳造型：长宽比 < 1.9 为 Home 键机型（SE 系列），否则为全面屏（灵动岛）
    bool Classic { get { return ratio < 1.9; } }
    double SidePad { get { return Classic ? ShortSide * 0.075 : Bezel; } }
    double ChinPad { get { return Classic ? ShortSide * 0.30 : Bezel; } }
    double PadX { get { return landscape ? ChinPad : SidePad; } }   // 左右边框
    double PadY { get { return landscape ? SidePad : ChinPad; } }   // 上下边框
    double OW { get { return SW + 2 * PadX; } }
    double OH { get { return SH + 2 * PadY; } }
    double InnerR { get { return Classic ? 0 : ShortSide * 0.14; } }
    double OuterR { get { return Classic ? (ShortSide + 2 * SidePad) * 0.15 : InnerR + Bezel; } }

    // 在给定区域内能放下的最大屏幕短边
    double MaxShort(double areaW, double areaH)
    {
        return Math.Min(areaW / (OW / ShortSide), (areaH - TopBar) / (OH / ShortSide));
    }

    public void Start()
    {
        BuildHost();
        BuildShell();
        PlaceInitial();
        host.Show();
        shell.Owner = host;
        shell.Show();
        Layout();
        SetState(MirrorState.Waiting);

        if (demo)
        {
            shell.KeyDown += DemoKeys;
            // 截图用：--demo s=2 land toolbar
            foreach (var a in Environment.GetCommandLineArgs())
            {
                if (a == "s=2") SetState(MirrorState.Streaming);
                else if (a == "s=3") SetState(MirrorState.Locked);
                else if (a == "s=4") SetState(MirrorState.Lost);
                else if (a == "s=5") { errorText = Engine.BonjourError; SetState(MirrorState.Error); }
                else if (a == "land") SetLandscape(true);
                else if (a == "settings") ShowSettings();
                else if (a == "toolbar") FadeToolbar(true);
                else if (a == "vol") ShowVolume(true);
                else if (a == "pin") { cfg.Topmost = true; UpdatePinLook(); }
                else if (a == "se") { ratio = 1080.0 / 608.0; Layout(); }
            }
            return;
        }
        BuildTray();
        engine = new Engine(cfg);
        engine.Line += OnEngineLine;
        engine.Failed += delegate(string msg)
        {
            shell.Dispatcher.BeginInvoke(new Action(delegate { errorText = msg; SetState(MirrorState.Error); }));
        };
        engine.Start();

        finder = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        finder.Tick += delegate { FindVideoWindow(); };
        finder.Start();

        // 内核每次出声都会新建音频会话：后台每 0.5 秒检查一次，一出现就设成默认音量
        var vt = new Thread(delegate()
        {
            while (true)
            {
                Thread.Sleep(500);
                int pid = engine.Pid;
                if (pid != 0) AppVolume.Set(pid, (float)cfg.Volume);
            }
        }) { IsBackground = true, Name = "volume" };
        vt.Start();
        new Thread(WatchPhone) { IsBackground = true, Name = "watch" }.Start();
    }

    // 手机突然断网时内核很久才知道（输出还会攒一批才送来），画面会停在最后一帧。
    // 所以投屏时外壳自己每秒 ping 一次手机：连续 5 次不通就提示连接中断，通了就恢复画面。
    // 只有这部手机 ping 通过才判断，避免网络禁 ping 时误报。
    volatile string phoneIp;
    void WatchPhone()
    {
        string ip = null;
        bool seen = false;
        int fails = 0;
        while (true)
        {
            Thread.Sleep(1000);
            if (phoneIp != ip) { ip = phoneIp; seen = false; fails = 0; }
            if (ip == null || (state != MirrorState.Streaming && state != MirrorState.Lost)) { fails = 0; continue; }
            bool ok = false;
            try { using (var p = new Ping()) ok = p.Send(ip, 1000).Status == IPStatus.Success; }
            catch { }
            if (ok) { seen = true; fails = 0; } else fails++;
            var from = ok ? MirrorState.Lost : MirrorState.Streaming;
            var to = ok ? MirrorState.Streaming : MirrorState.Lost;
            if (state != from || (!ok && (!seen || fails < 5))) continue;
            shell.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (state != from) return;
                Log.Write(to == MirrorState.Lost ? "手机连续 5 次没有回应，提示连接中断" : "手机恢复回应");
                SetState(to);
            }));
        }
    }

    // ---------- 窗口搭建 ----------
    void BuildHost()
    {
        host = new Window
        {
            Title = "iPhone 投屏",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Background = Brushes.Black,
            Topmost = cfg.Topmost
        };
        if (demo)
        {
            var g = new LinearGradientBrush(Color.FromRgb(0xa1, 0xc4, 0xfd), Color.FromRgb(0xe0, 0xc3, 0xfc), 90);
            g.GradientStops.Insert(1, new GradientStop(Color.FromRgb(0xc2, 0xe9, 0xfb), 0.45));
            host.Background = g;
        }
        host.SourceInitialized += delegate { hostHwnd = new WindowInteropHelper(host).Handle; };
        host.SizeChanged += delegate { FitVideo(); };
        host.Closing += delegate { Quit(); };
        host.Activated += delegate { if (shell != null && shell.IsVisible) shell.Activate(); };
        host.StateChanged += delegate { if (host.WindowState == WindowState.Normal) Layout(); };
    }

    void BuildShell()
    {
        shell = new Window
        {
            Title = "iPhone 投屏",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = cfg.Topmost
        };

        // 窗口 = 上方工具条区（平时全透明）+ 手机
        var root = new Grid();
        shell.Content = root;
        var phone = new Grid { Margin = new Thickness(0, TopBar, 0, 0) };
        root.Children.Add(phone);

        bezelPath = new Path { Fill = Brushes.Black };
        phone.Children.Add(bezelPath);
        edgePath = new Path { Stroke = new SolidColorBrush(Color.FromRgb(0x48, 0x48, 0x4a)), StrokeThickness = 1, IsHitTestVisible = false };
        phone.Children.Add(edgePath);

        // 屏幕区域：几乎透明，用来接收鼠标；视频在下层窗口
        hole = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
        phone.Children.Add(hole);
        var holeGrid = new Grid();
        hole.Child = holeGrid;

        // 状态遮罩：图标 + 极少文字
        overlay = new Border { Background = Brushes.Black };
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        overlayIcon = new Path { Width = 34, Height = 34, Stretch = Stretch.Uniform, Stroke = Brushes.White, StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center };
        overlayText = new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), FontSize = 13,
            Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            FontFamily = new FontFamily("Microsoft YaHei UI") };
        sp.Margin = new Thickness(18, 0, 18, 0);
        sp.Children.Add(overlayIcon);
        sp.Children.Add(overlayText);
        retryBtn = new Border { Background = Blue, CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 6, 20, 7), Margin = new Thickness(0, 18, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand, Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "重试", Foreground = Brushes.White, FontSize = 13, FontFamily = new FontFamily("Microsoft YaHei UI") } };
        retryBtn.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
        retryBtn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            SetState(MirrorState.Waiting);
            if (engine != null) engine.Retry();
        };
        sp.Children.Add(retryBtn);
        var ovGrid = new Grid();
        ovGrid.Children.Add(sp);
        guide = BuildGuide();
        ovGrid.Children.Add(guide);
        overlay.Child = ovGrid;
        statusPanel = sp;
        holeGrid.Children.Add(overlay);

        pulse = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        var da = new DoubleAnimation(0.35, 0.95, TimeSpan.FromSeconds(1.2)) { EasingFunction = new SineEase() };
        Storyboard.SetTarget(da, overlayIcon);
        Storyboard.SetTargetProperty(da, new PropertyPath(UIElement.OpacityProperty));
        pulse.Children.Add(da);

        island = new Path { Fill = Brushes.Black, IsHitTestVisible = false };
        phone.Children.Add(island);
        classicDeco = new Path { Fill = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x26)), IsHitTestVisible = false };
        phone.Children.Add(classicDeco);
        classicRing = new Path { Stroke = new SolidColorBrush(Color.FromRgb(0x3a, 0x3a, 0x3e)), IsHitTestVisible = false };
        phone.Children.Add(classicRing);

        // 手机上方的工具条区：悬停才出现，不遮挡手机画面
        toolbarHost = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),   // 几乎透明，但能接收鼠标
            Height = TopBar,
            Padding = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        var hostGrid = new Grid();
        toolbarHost.Child = hostGrid;
        toolbar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 28, 28, 30)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(21),
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Opacity = 0,
            IsHitTestVisible = false
        };
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        BuildVolume(bar);
        bar.Children.Add(IconButton(SpeakerIcon, "音量", delegate { ShowVolume(volumeBox.Visibility != Visibility.Visible); }));
        pinBtn = IconButton(PinIcon, "置顶", TogglePin);
        bar.Children.Add(pinBtn);
        bar.Children.Add(IconButton("M20,12 A8,8 0 1 1 17.7,6.3 M20,4 L20,8 L16,8", "旋转", delegate { SetLandscape(!landscape); }));
        bar.Children.Add(IconButton(SettingsIcon, "设置", ShowSettings));
        bar.Children.Add(IconButton("M6,6 L18,18 M18,6 L6,18", "关闭", delegate { Quit(); }));
        toolbar.Child = bar;
        // 窗口很小时工具条整体缩小，按钮不会被挤出去
        hostGrid.Children.Add(new Viewbox { Child = toolbar, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom });

        // 置顶时常驻的小蓝图钉（工具条收起后也能看出正在置顶）
        pinBadge = new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromRgb(0x0a, 0x84, 0xff)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 6, 4), IsHitTestVisible = false, ToolTip = "已置顶",
            Child = new Path { Data = Geometry.Parse(PinIcon), Stroke = Brushes.White, StrokeThickness = 2, Width = 12, Height = 12, Stretch = Stretch.Uniform,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round }
        };
        hostGrid.Children.Add(pinBadge);
        root.Children.Add(toolbarHost);
        UpdatePinLook();

        // 右下角缩放手柄
        var grip = new Border { Width = 26, Height = 26, Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE };
        HookResize(grip);
        phone.Children.Add(grip);

        shell.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) { try { shell.DragMove(); } catch { } }
        };
        shell.LocationChanged += delegate { SyncHost(); };
        // 鼠标滚轮缩放窗口（以窗口中心为准）
        shell.MouseWheel += delegate(object s, MouseWheelEventArgs e)
        {
            double cx = shell.Left + OW / 2, cy = shell.Top + TopBar + OH / 2;   // 手机中心
            var wa = SystemParameters.WorkArea;
            double maxShort = MaxShort(wa.Width, wa.Height);
            double f = e.Delta > 0 ? 1.06 : 1 / 1.06;
            cfg.Short = Math.Max(160, Math.Min(maxShort, cfg.Short * f));
            shell.Left = cx - OW / 2;
            shell.Top = cy - OH / 2 - TopBar;
            Layout();
            cfg.Save();
        };
        shell.MouseEnter += delegate { FadeToolbar(true); };
        shell.MouseLeave += delegate { FadeToolbar(false); };
        shell.Closing += delegate { Quit(); };
    }

    const string PinIcon = "M12,17 L12,22 M9,3 L15,3 L14,9 L17,13 L7,13 L10,9 Z";

    const string SettingsIcon = "M3,7 L13,7 M19,7 L21,7 M3,17 L5,17 M11,17 L21,17 M13,7 A3,3 0 1 0 19,7 A3,3 0 1 0 13,7 M5,17 A3,3 0 1 0 11,17 A3,3 0 1 0 5,17";

    SettingsWindow settingsWin;
    void ShowSettings()
    {
        if (settingsWin != null) { settingsWin.Activate(); return; }
        settingsWin = new SettingsWindow(cfg, engine, delegate { return state == MirrorState.Streaming; }, delegate { pickName.Text = " " + cfg.Name; });
        settingsWin.Owner = shell;
        settingsWin.Closed += delegate { settingsWin = null; };
        // 放在手机窗口中间，并保证不超出当前显示器
        double k = DpiScale(), cx = shell.Left + OW / 2, cy = shell.Top + TopBar + OH / 2;
        var scr = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(cx * k), (int)(cy * k))).WorkingArea;
        settingsWin.Left = Math.Max(scr.Left / k, Math.Min(scr.Right / k - settingsWin.Width, cx - settingsWin.Width / 2));
        settingsWin.Top = Math.Max(scr.Top / k, Math.Min(scr.Bottom / k - settingsWin.Height, cy - settingsWin.Height / 2));
        settingsWin.Show();
    }

    Border IconButton(string geometry, string tip, Action onClick)
    {
        var b = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(1, 0, 1, 0),
            Background = Brushes.Transparent, ToolTip = tip, Cursor = Cursors.Hand };
        b.Child = new Path { Data = Geometry.Parse(geometry), Stroke = Brushes.White, StrokeThickness = 2, Width = 16, Height = 16,
            Stretch = Stretch.Uniform, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        b.MouseEnter += delegate { if (b != pinBtn || !cfg.Topmost) b.Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)); };
        b.MouseLeave += delegate { if (b != pinBtn || !cfg.Topmost) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
        b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; onClick(); };
        return b;
    }

    // ---------- 音量小组件：玻璃胶囊 + 细滑条，只调投屏声音 ----------
    const string SpeakerIcon = "M4,9 L8,9 L13,5 L13,19 L8,15 L4,15 Z M16.5,8.5 A5,5 0 0 1 16.5,15.5";
    Border volumeBox, volumeFill;
    Grid volumeTrack;
    const double TrackW = 104;

    // 音量滑条嵌在工具条最左边，点喇叭展开/收起
    void BuildVolume(StackPanel bar)
    {
        volumeBox = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(12, 0, 6, 0),
            Height = 34,
            Visibility = Visibility.Collapsed,
            Cursor = Cursors.Hand
        };
        volumeTrack = new Grid { Width = TrackW, Height = 20, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        volumeTrack.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)) });
        volumeFill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left };
        volumeTrack.Children.Add(volumeFill);
        volumeBox.Child = volumeTrack;
        bar.Children.Add(volumeBox);

        volumeBox.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            volumeBox.CaptureMouse();
            SetVolumeFromMouse(e);
            e.Handled = true;
        };
        volumeBox.MouseMove += delegate(object s, MouseEventArgs e) { if (volumeBox.IsMouseCaptured) SetVolumeFromMouse(e); };
        volumeBox.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { volumeBox.ReleaseMouseCapture(); cfg.Save(); e.Handled = true; };
        volumeBox.MouseWheel += delegate(object s, MouseWheelEventArgs e)
        {
            SetVolume(cfg.Volume + (e.Delta > 0 ? 0.05 : -0.05));
            cfg.Save();
            e.Handled = true;
        };
        SetVolume(cfg.Volume);
    }

    void SetVolumeFromMouse(MouseEventArgs e)
    {
        SetVolume(e.GetPosition(volumeTrack).X / TrackW);
    }

    void SetVolume(double v)
    {
        cfg.Volume = Math.Max(0, Math.Min(1, v));
        volumeFill.Width = cfg.Volume * TrackW;
        ApplyVolume();
    }

    int volumeBusy;
    // 在后台线程设置音量，避免卡住界面线程（它和视频窗口绑在一起）
    void ApplyVolume()
    {
        if (engine == null) return;
        int pid = engine.Pid;
        if (pid == 0) return;
        if (Interlocked.Exchange(ref volumeBusy, 1) == 1) return;
        float level = (float)cfg.Volume;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { AppVolume.Set(pid, level); }
            finally { Interlocked.Exchange(ref volumeBusy, 0); }
        });
    }

    void ShowVolume(bool show)
    {
        volumeBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    void FadeToolbar(bool show)
    {
        if (!show && volumeBox != null && !volumeBox.IsMouseCaptured) ShowVolume(false);
        toolbar.IsHitTestVisible = show;
        toolbar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 160 : 260)));
        pinBadge.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(show ? 0 : 1, TimeSpan.FromMilliseconds(show ? 120 : 260)));
    }

    void HookResize(Border grip)
    {
        Point start = new Point();
        double startShort = 0;
        grip.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            start = shell.PointToScreen(e.GetPosition(shell));
            startShort = cfg.Short;
            grip.CaptureMouse();
            e.Handled = true;
        };
        grip.MouseMove += delegate(object s, MouseEventArgs e)
        {
            if (!grip.IsMouseCaptured) return;
            Point p = shell.PointToScreen(e.GetPosition(shell));
            double k = DpiScale();
            double dx = (p.X - start.X) / k, dy = (p.Y - start.Y) / k;
            double d = landscape ? (dx / ratio + dy) / 2 : (dx + dy / ratio) / 2;
            double maxShort = MaxShort(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
            cfg.Short = Math.Max(160, Math.Min(maxShort, startShort + d));
            Layout();
        };
        grip.MouseLeftButtonUp += delegate { grip.ReleaseMouseCapture(); cfg.Save(); };
    }

    double DpiScale()
    {
        var src = PresentationSource.FromVisual(shell);
        if (src != null && src.CompositionTarget != null) return src.CompositionTarget.TransformToDevice.M11;
        using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96.0;   // 窗口还没显示时用系统缩放
    }

    void PlaceInitial()
    {
        var wa = SystemParameters.WorkArea;
        var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (OH + TopBar > wa.Height || OW > wa.Width) cfg.Short = Math.Max(160, MaxShort(wa.Width, wa.Height) * 0.95);
        double w = OW, h = OH;
        bool ok = !double.IsNaN(cfg.Left) && !double.IsNaN(cfg.Top) &&
                  cfg.Left + 60 < vs.Right && cfg.Left + w - 60 > vs.Left && cfg.Top >= vs.Top - 10 && cfg.Top + 60 < vs.Bottom;
        if (!ok) { cfg.Left = wa.Right - w - 60; cfg.Top = wa.Top + TopBar + (wa.Height - TopBar - h) / 2; }
        // cfg.Top 记的是手机顶边。上次可能是横屏时退出的，竖屏打开要重新保证整个窗口都在屏幕里
        Reposition(cfg.Left + w / 2, cfg.Top + h / 2);
    }

    // ---------- 布局 ----------
    void Layout()
    {
        double w = OW, h = OH, px = PadX, py = PadY;
        double outerR = OuterR;
        shell.Width = w; shell.Height = h + TopBar;

        var outer = new RectangleGeometry(new Rect(0.5, 0.5, w - 1, h - 1), outerR, outerR);
        var inner = new RectangleGeometry(new Rect(px, py, SW, SH), InnerR, InnerR);
        bezelPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
        edgePath.Data = outer;

        hole.Margin = new Thickness(px, py, px, py);
        hole.CornerRadius = new CornerRadius(InnerR);
        // 遮罩四周多出 2，压住外壳内沿，避免抗锯齿留缝
        overlay.Margin = new Thickness(-2);
        overlay.CornerRadius = new CornerRadius(InnerR > 0 ? InnerR + 2 : 0);

        // 全面屏：灵动岛
        island.Visibility = Classic ? Visibility.Collapsed : Visibility.Visible;
        double iw = ShortSide * 0.31, ih = ShortSide * 0.09, gap = ShortSide * 0.03;
        if (!landscape)
            island.Data = new RectangleGeometry(new Rect((w - iw) / 2, py + gap, iw, ih), ih / 2, ih / 2);
        else
            island.Data = new RectangleGeometry(new Rect(px + gap, (h - iw) / 2, ih, iw), ih / 2, ih / 2);

        // Home 键机型：听筒 + 前摄 + Home 键圆环（横屏时听筒在左、Home 键在右）
        classicDeco.Visibility = classicRing.Visibility = Classic ? Visibility.Visible : Visibility.Collapsed;
        if (Classic)
        {
            double s = ShortSide, chin = ChinPad;
            double spL = s * 0.17, spT = s * 0.022, cam = s * 0.035, home = s * 0.19;
            var deco = new GeometryGroup();
            var ring = new GeometryGroup();
            if (!landscape)
            {
                double cyTop = chin / 2, cyBot = h - chin / 2;
                deco.Children.Add(new RectangleGeometry(new Rect((w - spL) / 2, cyTop - spT / 2, spL, spT), spT / 2, spT / 2));
                deco.Children.Add(new EllipseGeometry(new Point(w / 2 - spL / 2 - s * 0.07, cyTop), cam / 2, cam / 2));
                ring.Children.Add(new EllipseGeometry(new Point(w / 2, cyBot), home / 2, home / 2));
            }
            else
            {
                double cxL = chin / 2, cxR = w - chin / 2;
                deco.Children.Add(new RectangleGeometry(new Rect(cxL - spT / 2, (h - spL) / 2, spT, spL), spT / 2, spT / 2));
                deco.Children.Add(new EllipseGeometry(new Point(cxL, h / 2 + spL / 2 + s * 0.07), cam / 2, cam / 2));
                ring.Children.Add(new EllipseGeometry(new Point(cxR, h / 2), home / 2, home / 2));
            }
            classicDeco.Data = deco;
            classicRing.Data = ring;
            classicRing.StrokeThickness = Math.Max(1, s * 0.006);
        }

        // 引导动画占屏幕中间部分
        guide.Margin = landscape ? new Thickness(SH * 0.25, SW * 0.08, SH * 0.25, SW * 0.08) : new Thickness(SW * 0.14, SH * 0.12, SW * 0.14, SH * 0.12);
        // 工具条右边与手机屏幕右边对齐
        toolbarHost.Margin = new Thickness(0, 0, px, 0);

        SyncHost();
    }

    void SyncHost()
    {
        if (host == null || shell == null) return;
        if (host.WindowState != WindowState.Normal) return;
        // 视频窗口比屏幕孔四周各大 1，藏在外壳下面，避免边缘漏出桌面
        host.Left = shell.Left + PadX - 1;
        host.Top = shell.Top + TopBar + PadY - 1;
        host.Width = SW + 2;
        host.Height = SH + 2;
        cfg.Left = shell.Left; cfg.Top = shell.Top + TopBar;
        FitVideo();
    }

    void FitVideo()
    {
        if (hostHwnd == IntPtr.Zero) return;
        Native.RECT rc;
        Native.GetClientRect(hostHwnd, out rc);
        int pw = rc.Right - rc.Left, ph = rc.Bottom - rc.Top;
        int r = (int)Math.Round(InnerR * DpiScale() * 2);
        Native.SetWindowRgn(hostHwnd, Native.CreateRoundRectRgn(0, 0, pw + 1, ph + 1, r, r), true);
        if (videoHwnd != IntPtr.Zero) Native.MoveWindow(videoHwnd, 0, 0, pw, ph, true);
    }

    void SetLandscape(bool on)
    {
        if (landscape == on) return;
        // 以窗口中心为轴旋转
        double cx = shell.Left + OW / 2, cy = shell.Top + TopBar + OH / 2;
        landscape = on;
        Reposition(cx, cy);
    }

    // 换机型/转屏后：以 (cx,cy) 为中心重新摆放，并保证不超出当前显示器
    void Reposition(double cx, double cy)
    {
        double w = OW, h = OH;
        // 转完不超出当前显示器
        var k = DpiScale();
        var scr = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(cx * k), (int)(cy * k))).WorkingArea;
        double sl = scr.Left / k, st = scr.Top / k, sr = scr.Right / k, sb = scr.Bottom / k;
        if (w > sr - sl || h + TopBar > sb - st)
        {
            double f = Math.Min((sr - sl) / w, (sb - st - TopBar) / h) * 0.95;
            cfg.Short = Math.Max(160, cfg.Short * f);
            w = OW; h = OH;
        }
        shell.Left = Math.Max(sl, Math.Min(sr - w, cx - w / 2));
        shell.Top = Math.Max(st, Math.Min(sb - h - TopBar, cy - h / 2 - TopBar));
        Layout();
    }

    void TogglePin()
    {
        cfg.Topmost = !cfg.Topmost;
        host.Topmost = cfg.Topmost;
        shell.Topmost = cfg.Topmost;
        UpdatePinLook();
        cfg.Save();
    }

    void UpdatePinLook()
    {
        // 置顶时按钮变成苹果蓝实心圆；工具条收起后上方常驻一个蓝色小图钉
        pinBtn.Background = cfg.Topmost ? new SolidColorBrush(Color.FromRgb(0x0a, 0x84, 0xff)) : Brushes.Transparent;
        pinBtn.ToolTip = cfg.Topmost ? "取消置顶" : "置顶";
        pinBadge.Visibility = cfg.Topmost ? Visibility.Visible : Visibility.Collapsed;
    }


    // ---------- 等待连接：动态引导（下拉控制中心 → 屏幕镜像 → 选电脑 → 完成） ----------
    Grid[] scenes;
    TextBlock guideCaption;
    DispatcherTimer guideTimer;
    int guideStep;
    Ellipse swipeDot, tapDot1, tapDot2;
    Border pickRow;
    TextBlock pickName;
    Path pickCheck;

    static SolidColorBrush Rgb(byte r, byte g, byte b, byte a = 255) { return new SolidColorBrush(Color.FromArgb(a, r, g, b)); }
    static readonly SolidColorBrush Blue = Rgb(0x0a, 0x84, 0xff);

    static UIElement At(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }
    static Border Tile(double w, double h, double r, Brush bg) { return new Border { Width = w, Height = h, CornerRadius = new CornerRadius(r), Background = bg }; }
    static Path Icon(string g, double size, Brush stroke, double th = 1.4)
    {
        return new Path { Data = Geometry.Parse(g), Width = size, Height = size, Stretch = Stretch.Uniform, Stroke = stroke, StrokeThickness = th,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
    const string MirrorIcon = "M5,4 L15,4 A2,2 0 0 1 17,6 L17,7 M3,13 L3,6 A2,2 0 0 1 5,4 M9,9 L19,9 A2,2 0 0 1 21,11 L21,18 A2,2 0 0 1 19,20 L9,20 A2,2 0 0 1 7,18 L7,11 A2,2 0 0 1 9,9 Z";
    static Ellipse Finger() { return new Ellipse { Width = 16, Height = 16, Fill = Rgb(255, 255, 255, 210), Stroke = Rgb(255, 255, 255, 90), StrokeThickness = 4, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1) }; }

    Viewbox BuildGuide()
    {
        const double W = 128, H = 262;
        var stage = new Grid { Width = W, Height = H, ClipToBounds = true };
        // 迷你 iPhone 的壁纸
        var wall = new LinearGradientBrush(Color.FromRgb(0x3a, 0x5b, 0xc7), Color.FromRgb(0x8e, 0x4f, 0xc9), 60);
        stage.Children.Add(new Border { Background = wall });

        scenes = new Grid[4];
        // 1. 锁屏界面，手指从右上角往下滑
        var c0 = new Canvas();
        var time = new TextBlock { Text = "9:41", Foreground = Brushes.White, FontSize = 30, FontWeight = FontWeights.SemiBold, Width = W, TextAlignment = TextAlignment.Center, FontFamily = new FontFamily("Segoe UI") };
        c0.Children.Add(At(time, 0, 40));
        c0.Children.Add(At(Icon("M2,10 L4,10 M6,8 L6,10 M8,6 L8,10 M10,4 L10,10 M14,4 L22,4 L22,10 L14,10 Z", 18, Brushes.White, 1.2), 100, 8));
        swipeDot = Finger();
        c0.Children.Add(At(swipeDot, 102, 6));
        scenes[0] = new Grid(); scenes[0].Children.Add(c0);

        // 2. 控制中心，点“屏幕镜像”
        var c1 = new Canvas { Background = Rgb(0, 0, 0, 150) };
        var tileBg = Rgb(255, 255, 255, 45);
        var conn = Tile(50, 50, 13, tileBg);
        var cg = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 2, Margin = new Thickness(6) };
        foreach (var col in new[] { Rgb(0xff, 0x9f, 0x0a), Rgb(0x30, 0xd1, 0x58), Blue, Blue })
            cg.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = col });
        conn.Child = cg;
        c1.Children.Add(At(conn, 11, 34));
        var media = Tile(50, 50, 13, tileBg);
        media.Child = Icon("M8,5 L19,12 L8,19 Z", 14, Brushes.White);
        c1.Children.Add(At(media, 67, 34));
        c1.Children.Add(At(Tile(22, 22, 7, tileBg), 11, 90));
        c1.Children.Add(At(Tile(22, 22, 7, tileBg), 39, 90));
        var mirror = Tile(50, 22, 7, tileBg);
        mirror.Child = Icon(MirrorIcon, 13, Brushes.White);
        c1.Children.Add(At(mirror, 67, 90));
        var bright = Tile(22, 50, 7, tileBg);
        bright.Child = new Border { Height = 20, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.White, CornerRadius = new CornerRadius(0, 0, 7, 7) };
        c1.Children.Add(At(bright, 67, 118));
        var vol = Tile(22, 50, 7, tileBg);
        vol.Child = new Border { Height = 30, VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.White, CornerRadius = new CornerRadius(0, 0, 7, 7) };
        c1.Children.Add(At(vol, 95, 118));
        c1.Children.Add(At(Tile(50, 22, 7, tileBg), 11, 118));
        c1.Children.Add(At(Tile(50, 22, 7, tileBg), 11, 146));
        tapDot1 = Finger();
        c1.Children.Add(At(tapDot1, 84, 93));
        scenes[1] = new Grid(); scenes[1].Children.Add(c1);

        // 3. 屏幕镜像列表，选这台电脑
        var c2 = new Canvas { Background = Rgb(0, 0, 0, 150) };
        var sheet = new Border { Width = 110, CornerRadius = new CornerRadius(14), Background = Rgb(0x2c, 0x2c, 0x2e, 245), Padding = new Thickness(0, 10, 0, 6) };
        var sv = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(Icon(MirrorIcon, 10, Brushes.White, 1.6));
        head.Children.Add(new TextBlock { Text = " 屏幕镜像", Foreground = Brushes.White, FontSize = 9, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Microsoft YaHei UI") });
        sv.Children.Add(head);
        sv.Children.Add(new Border { Height = 0.6, Background = Rgb(255, 255, 255, 40) });
        pickRow = new Border { Padding = new Thickness(10, 7, 10, 7) };
        var row = new DockPanel();
        pickCheck = Icon("M4,12 L10,18 L20,6", 9, Blue, 2.2);
        pickCheck.Opacity = 0;
        DockPanel.SetDock(pickCheck, Dock.Right);
        row.Children.Add(pickCheck);
        row.Children.Add(Icon("M4.5,4 L19.5,4 A2,2 0 0 1 21.5,6 L21.5,15 A2,2 0 0 1 19.5,17 L4.5,17 A2,2 0 0 1 2.5,15 L2.5,6 A2,2 0 0 1 4.5,4 Z M8,20.5 L16,20.5", 11, Brushes.White, 1.6));
        pickName = new TextBlock { Text = " " + cfg.Name, Foreground = Brushes.White, FontSize = 8.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily("Microsoft YaHei UI") };
        row.Children.Add(pickName);
        pickRow.Child = row;
        sv.Children.Add(pickRow);
        sheet.Child = sv;
        c2.Children.Add(At(sheet, 9, 88));
        tapDot2 = Finger();
        c2.Children.Add(At(tapDot2, 50, 124));
        scenes[2] = new Grid(); scenes[2].Children.Add(c2);

        // 4. 完成
        var done = new Grid { Background = Rgb(0, 0, 0, 120) };
        var ok = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = Blue, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ok.Child = Icon(MirrorIcon, 22, Brushes.White, 1.8);
        done.Children.Add(ok);
        scenes[3] = done;

        foreach (var sc in scenes) { sc.Opacity = 0; stage.Children.Add(sc); }

        // 外框
        var phone = new Border { Width = W + 8, Height = H + 8, CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(4),
            BorderBrush = Rgb(0x3a, 0x3a, 0x3c), Child = stage };
        stage.Clip = new RectangleGeometry(new Rect(0, 0, W, H), 20, 20);

        guideCaption = new TextBlock { Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = new FontFamily("Microsoft YaHei UI") };

        var all = new StackPanel { Width = 210 };
        all.Children.Add(phone);
        all.Children.Add(guideCaption);
        return new Viewbox { Child = all, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
    }

    void StartGuide()
    {
        if (guideTimer == null)
        {
            guideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
            guideTimer.Tick += delegate { ShowGuideStep((guideStep + 1) % 4); };
        }
        if (guideTimer.IsEnabled) return;
        ShowGuideStep(0);
        guideTimer.Start();
    }

    void StopGuide() { if (guideTimer != null) guideTimer.Stop(); }

    static void Anim(UIElement e, DependencyProperty p, double from, double to, int beginMs, int durMs)
    {
        e.BeginAnimation(p, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(durMs)) { BeginTime = TimeSpan.FromMilliseconds(beginMs), EasingFunction = new SineEase() }, HandoffBehavior.SnapshotAndReplace);
    }

    void Tap(Ellipse dot, int at)
    {
        var st = (ScaleTransform)dot.RenderTransform;
        var k = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(at) };
        k.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        k.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
        k.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700))));
        k.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000))));
        dot.BeginAnimation(UIElement.OpacityProperty, k);
        var press = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(at) };
        press.KeyFrames.Add(new LinearDoubleKeyFrame(1.4, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        press.KeyFrames.Add(new LinearDoubleKeyFrame(1.4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250))));
        press.KeyFrames.Add(new SplineDoubleKeyFrame(0.85, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(450))));
        press.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650))));
        st.BeginAnimation(ScaleTransform.ScaleXProperty, press);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, press);
    }

    void ShowGuideStep(int i)
    {
        guideStep = i;
        for (int n = 0; n < 4; n++)
        {
            Anim(scenes[n], UIElement.OpacityProperty, scenes[n].Opacity, n == i ? 1 : 0, 0, 280);
        }
        string[] text = { "从手机右上角往下滑", "点「屏幕镜像」", "选「" + cfg.Name + "」", "画面会显示在这里" };
        guideCaption.Text = text[i];
        if (i == 0)
        {
            var k = new DoubleAnimationUsingKeyFrames();
            k.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            k.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(500))));
            k.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1500))));
            k.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1900))));
            swipeDot.BeginAnimation(UIElement.OpacityProperty, k);
            Anim(swipeDot, Canvas.TopProperty, 6, 110, 600, 900);
        }
        else if (i == 1) Tap(tapDot1, 500);
        else if (i == 2)
        {
            Tap(tapDot2, 500);
            Anim(pickCheck, UIElement.OpacityProperty, 0, 1, 1000, 250);
        }
    }

    // ---------- 状态 ----------
    static readonly Geometry IconWait = Geometry.Parse("M4.5,4 L19.5,4 A2,2 0 0 1 21.5,6 L21.5,15 A2,2 0 0 1 19.5,17 L4.5,17 A2,2 0 0 1 2.5,15 L2.5,6 A2,2 0 0 1 4.5,4 Z M8,20.5 L16,20.5");
    static readonly Geometry IconLock = Geometry.Parse("M7.5,11 L16.5,11 A2.5,2.5 0 0 1 19,13.5 L19,18.5 A2.5,2.5 0 0 1 16.5,21 L7.5,21 A2.5,2.5 0 0 1 5,18.5 L5,13.5 A2.5,2.5 0 0 1 7.5,11 Z M8,11 L8,7.5 A4,4 0 0 1 16,7.5 L16,11");

    static readonly Geometry IconWarn = Geometry.Parse("M12,3.5 L22,20.5 L2,20.5 Z M12,10 L12,14.5 M12,17.3 L12,17.5");

    void SetState(MirrorState s)
    {
        state = s;
        if (s == MirrorState.Streaming)
        {
            pulse.Stop();
            StopGuide();
            overlay.Visibility = Visibility.Collapsed;
            return;
        }
        overlay.Visibility = Visibility.Visible;
        bool waiting = s == MirrorState.Waiting;
        guide.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        statusPanel.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
        retryBtn.Visibility = s == MirrorState.Error ? Visibility.Visible : Visibility.Collapsed;
        if (waiting) StartGuide(); else StopGuide();
        if (waiting)
        {
            overlayIcon.Data = IconWait;
            overlayText.Text = raw ? cfg.Name + " · 对比测试" : cfg.Name;
        }
        else
        {
            pulse.Stop();
            overlayIcon.Opacity = 0.85;
            overlayIcon.Data = s == MirrorState.Locked ? IconLock : IconWarn;
            overlayText.Text = s == MirrorState.Locked ? "手机已锁屏" : s == MirrorState.Lost ? "连接中断，等待手机恢复" : errorText;
        }
    }

    static readonly Regex SizeRe = new Regex(@"width_source = ([\d.]+) height_source = ([\d.]+)");

    void OnEngineLine(string line)
    {
        if (line.Contains("bus message")) return;   // GStreamer 状态噪音，不记录
        Log.Write("[内核] " + line);
        IPAddress addr;
        if (line.StartsWith("Remote: ") && IPAddress.TryParse(line.Substring(8).Trim(), out addr)) phoneIp = addr.ToString();
        if (!(line.Contains("width_source") || line.Contains("video stream is stopping") || line.Contains("Received unencrypted codec packet")
              || line.Contains("Open connections: 0") || line.Contains("lost connection with client"))) return;
        shell.Dispatcher.BeginInvoke(new Action(delegate
        {
            var m = SizeRe.Match(line);
            if (m.Success)
            {
                double ws = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                double hs = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (ws > 0 && hs > 0)
                {
                    double r = Math.Max(ws, hs) / Math.Min(ws, hs);
                    bool land = ws > hs;
                    if (Math.Abs(r - ratio) > 0.01)
                    {
                        double cx = shell.Left + OW / 2, cy = shell.Top + TopBar + OH / 2;
                        ratio = r;
                        cfg.Ratio = r;
                        Reposition(cx, cy);
                        cfg.Save();
                    }
                    SetLandscape(land);
                }
                // 停止包里也带画面尺寸，不能当成开始推流
                if (!streamStopped) SetState(MirrorState.Streaming);
            }
            else if (line.Contains("video stream is stopping"))
            {
                // 手机锁屏：盖上“手机已锁屏”，不留最后一帧；之后真正断开才回到连接动画
                if (state != MirrorState.Waiting) SetState(MirrorState.Locked);
            }
            else if (line.Contains("Received unencrypted codec packet"))
            {
                // 头部 56/5e 是停止包，其余（如 16）是重新开始推流
                streamStopped = line.Contains(" 56 01") || line.Contains(" 5e 01");
            }
            else if (line.Contains("Open connections: 0") || line.Contains("lost connection with client"))
            {
                SetState(MirrorState.Waiting);
            }
        }));
    }

    // ---------- 把内核的视频窗口嵌进来 ----------
    void FindVideoWindow()
    {
        if (videoHwnd != IntPtr.Zero && !Native.IsWindow(videoHwnd))
        {
            videoHwnd = IntPtr.Zero;
            if (state == MirrorState.Streaming || state == MirrorState.Lost) SetState(MirrorState.Waiting);
        }
        if (engine == null) return;
        int pid = engine.Pid;
        if (pid == 0) return;
        // 内核自带的右下角托盘图标：一出现就去掉，退出时也就不会残留
        if (trayRemovedPid != pid && Native.RemoveTrayIcon(pid)) { trayRemovedPid = pid; Log.Write("已隐藏内核托盘图标"); }
        if (videoHwnd != IntPtr.Zero) return;

        IntPtr found = IntPtr.Zero;
        Native.EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p;
            Native.GetWindowThreadProcessId(h, out p);
            if (p != pid || !Native.IsWindowVisible(h)) return true;
            var cls = new StringBuilder(256);
            Native.GetClassName(h, cls, 256);
            string c = cls.ToString();
            if (c.StartsWith("Qt") || c == "#32770")
            {
                // 内核自带的英文设置窗口/提示框：记下来并关掉（设置窗口关闭只是隐藏，内核继续运行）
                var t = new StringBuilder(512);
                Native.GetWindowText(h, t, 512);
                if (c.EndsWith("QWindowIcon") || c == "#32770")
                {
                    Native.RECT r;
                    Native.GetWindowRect(h, out r);
                    Log.Write("关闭内核窗口: " + c + " \"" + t + "\" " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top));
                    Native.PostMessage(h, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                }
                return true;
            }
            if (c == "ConsoleWindowClass" || c.StartsWith("tooltips")) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        if (found == IntPtr.Zero) return;
        if (raw)
        {
            // 对比测试：不嵌入，让内核用自己的原生窗口播放
            return;
        }

        videoHwnd = found;
        var vc = new StringBuilder(256);
        Native.GetClassName(found, vc, 256);
        Log.Write("嵌入视频窗口: " + vc);
        int style = Native.GetWindowLong(found, Native.GWL_STYLE);
        style &= ~(Native.WS_POPUP | Native.WS_CAPTION | Native.WS_THICKFRAME | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX | Native.WS_MAXIMIZEBOX);
        style |= Native.WS_CHILD;
        Native.SetWindowLong(found, Native.GWL_STYLE, style);
        int ex = Native.GetWindowLong(found, Native.GWL_EXSTYLE);
        ex &= ~(Native.WS_EX_APPWINDOW | Native.WS_EX_WINDOWEDGE | Native.WS_EX_CLIENTEDGE | Native.WS_EX_DLGMODALFRAME);
        Native.SetWindowLong(found, Native.GWL_EXSTYLE, ex);
        Native.SetParent(found, hostHwnd);
        Native.EnableWindow(found, false);
        FitVideo();
        if (state == MirrorState.Waiting) SetState(MirrorState.Streaming);
    }

    // 程序自己的托盘图标：运行时显示，退出时立即移除（不残留）
    public static System.Windows.Forms.NotifyIcon Tray;

    void BuildTray()
    {
        try
        {
            Tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location),
                Text = "iPhone 投屏",
                Visible = true
            };
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("显示窗口", null, delegate { ShowWindow(); });
            menu.Items.Add("设置", null, delegate { ShowWindow(); ShowSettings(); });
            menu.Items.Add("退出", null, delegate { Quit(); });
            Tray.ContextMenuStrip = menu;
            Tray.MouseClick += delegate(object s, System.Windows.Forms.MouseEventArgs e)
            {
                if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowWindow();
            };
        }
        catch (Exception ex) { Log.Write("托盘图标失败: " + ex.Message); }
    }

    public void ShowWindow()
    {
        if (host.WindowState == WindowState.Minimized) host.WindowState = WindowState.Normal;
        host.Activate();
        shell.Activate();
    }

    public static void RemoveTray()
    {
        var t = Tray;
        Tray = null;
        if (t != null) { try { t.Visible = false; t.Dispose(); } catch { } }
    }

    void Quit()
    {
        Log.Write("退出");
        RemoveTray();
        cfg.Save();
        if (finder != null) finder.Stop();
        if (engine != null) engine.Stop();
        Environment.Exit(0);
    }

    // 演示模式：1 等待  2 投屏  3 锁定  4 横竖屏
    void DemoKeys(object s, KeyEventArgs e)
    {
        if (e.Key == Key.D1) SetState(MirrorState.Waiting);
        else if (e.Key == Key.D2) SetState(MirrorState.Streaming);
        else if (e.Key == Key.D3) SetState(MirrorState.Locked);
        else if (e.Key == Key.D4) SetLandscape(!landscape);
        else if (e.Key == Key.D5) FadeToolbar(true);
        else if (e.Key == Key.Escape) Quit();
    }
}

// ---------- 内核进程管理 ----------
class Engine
{
    readonly Settings cfg;
    Process proc;
    IntPtr job;
    bool stopping, starting;
    volatile bool restarting;   // 改了设置，主动重启
    readonly List<DateTime> restarts = new List<DateTime>();
    public event Action<string> Line;
    public event Action<string> Failed;   // 无法继续运行，参数是给用户看的原因
    public const string BonjourError = "手机找不到这台电脑\nBonjour 服务没有运行";

    void Fail(string msg)
    {
        Log.Write("出错: " + msg.Replace("\n", "，"));
        if (Failed != null) Failed(msg);
    }

    public void Retry()
    {
        restarts.Clear();
        Start();
    }

    // 让新设置生效。内核没在运行就直接启动
    public void Restart()
    {
        if (Pid == 0) { Retry(); return; }
        restarting = true;
        try { proc.Kill(); } catch { restarting = false; }
    }

    // 外层按空格拆参数、不认引号，名字里的空格换成不换行空格（手机上看起来一样）
    string ServerName { get { return cfg.Name.Replace("\"", "").Trim().Replace(' ', '\u00A0'); } }
    public Engine(Settings cfg) { this.cfg = cfg; }
    bool softDecode;   // 显卡硬解出错后改用软件解码

    void OnOutput(string s)
    {
        if (s == null) return;
        if (Line != null) Line(s);
        // 显卡不支持 D3D11 硬解（虚拟机、远程桌面、很老的显卡）时管线报错：改软件解码重启内核
        if (!softDecode && s.Contains("GStreamer error (video)"))
        {
            softDecode = true;
            Log.Write("显卡解码出错，改用软件解码并重启内核");
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch { }
        }
    }

    public int Pid { get { try { return proc != null && !proc.HasExited ? proc.Id : 0; } catch { return 0; } } }

    static string EngineDir { get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine"); } }

    static string EngineExe { get { return System.IO.Path.Combine(EngineDir, "uxplay-windows.exe"); } }

    public void Start()
    {
        // 自动重启和用户点“重试/保存”可能碰到一起，只启动一个
        if (starting || Pid != 0) return;
        starting = true;
        try { StartCore(); } finally { starting = false; }
    }

    void StartCore()
    {
        string exe = EngineExe;
        if (!File.Exists(exe))
        {
            Fail("缺少 engine 文件夹\n请把它和程序放在一起");
            return;
        }
        string rc = WriteConfig();
        EnsureFirewall();
        if (!EnsureBonjour()) { Fail(BonjourError); return; }
        KillStale(exe);
        job = Native.CreateKillOnCloseJob();

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = EngineDir
        };
        // 内核自己的配置文件放在用户目录（程序文件夹可能只读）；用环境变量指定，路径里有空格也没关系
        if (rc != null) psi.EnvironmentVariables["UXPLAYRC"] = rc;
        proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { OnOutput(e.Data); };
        proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { OnOutput(e.Data); };
        proc.Exited += delegate
        {
            int code = 0;
            try { code = proc.ExitCode; } catch { }
            Log.Write("内核退出，代码 " + code);
            if (Line != null) Line("Open connections: 0");
            if (stopping) return;
            if (restarting) { restarting = false; Application.Current.Dispatcher.BeginInvoke(new Action(Start)); return; }
            // 3 分钟内反复退出就不再重启，避免死循环（有的错误要十几秒才退出一次）
            restarts.Add(DateTime.Now);
            restarts.RemoveAll(delegate(DateTime t) { return (DateTime.Now - t).TotalSeconds > 180; });
            if (restarts.Count > 4) { Fail("投屏服务启动失败\n请重试或重启电脑"); return; }
            Thread.Sleep(2000);
            if (!stopping) Application.Current.Dispatcher.BeginInvoke(new Action(Start));
        };
        proc.Start();
        Log.Write("内核启动 pid=" + proc.Id);
        if (job != IntPtr.Zero) Native.AssignProcessToJobObject(job, proc.Handle);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
    }

    // 内核从这里读取启动参数
    string WriteConfig()
    {
        string rc = null;
        try
        {
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "leapbtw", "uxplay-windows");
            Directory.CreateDirectory(dir);
            // 按时间戳匀速出帧（默认 vsync）更顺滑；-d 1 只输出关键调试信息，不逐帧打印
            // 测量模式（--measure）：完整调试输出，记录每一帧的到达时间
            bool measure = Array.IndexOf(Environment.GetCommandLineArgs(), "--measure") >= 0;
            // 固定用 D3D11 硬解+显示：默认自动选的 D3D12 在部分显卡上会黑屏、卡在第一帧或掉帧
            // （显示组件写在 uxplay.rc 里；renderer_mode 必须是 auto，否则外层会追加自己的 -vs 把它覆盖）
            // -s 3840x2160：默认 1920x1080 时竖屏只发 498x1080，放大到窗口会糊；声明 4K 屏让手机按更高分辨率发
            // 显示组件的设置带空格，arguments.txt 会被外层按空格拆开，所以写进内核自己的配置文件（见 Start 里的 UXPLAYRC）
            // 硬解出错后改用 -avdec 软件解码
            // -reset 150：手机失联 150 秒后断开、重新等待连接。不能更短：锁屏后手机也停发心跳，满约 2 分钟才自己断开
            string args = "-n " + ServerName + " -nh -nohold -reset 150 -s " + (cfg.HighQuality ? "3840x2160@60" : "1920x1080@60") + " -fps 60 "
                + (cfg.PasswordOn ? "-pw " + cfg.Password + " " : "") + (softDecode ? "-avdec " : "-vd d3d11h264dec ") + (measure ? "-d" : "-d 1");
            File.WriteAllText(System.IO.Path.Combine(dir, "arguments.txt"), args, new UTF8Encoding(false));
            // async=false：手机解锁恢复推流时，内核只等 0.1 秒就读时间基准；显示组件若在等第一帧，读到的是锁屏前的旧值，
            // 之后每帧都被推迟“锁屏时长”才显示（画面卡住）。不等待则状态立即切换，时间基准正确
            // max-lateness=-1 qos=false：手机锁屏期间自己的时钟会慢 0.5~1.5 秒，解锁后每帧都“迟到”，默认会被全部丢弃（画面卡死）；
            // 改成迟到的帧照样立即显示。正常时帧都提前到，仍按时间戳匀速显示
            string rcPath = System.IO.Path.Combine(dir, "uxplay.rc");
            File.WriteAllText(rcPath, "vs \"d3d11videosink async=false max-lateness=-1 qos=false\"\n", new UTF8Encoding(false));
            rc = rcPath;
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\leapbtw\uxplay-windows"))
            {
                k.SetValue("ble_enabled", "false");
                k.SetValue("renderer_mode", "auto");
                k.SetValue("force_fs_enabled", "false");
            }
        }
        catch (Exception ex) { Log.Write("写内核配置失败: " + ex.Message); }
        return rc;
    }

    // 手机靠 Bonjour（mDNS）找到电脑。没装时内核会弹英文提示，但内核弹窗会被外壳自动关掉，内核随即退出。
    // 所以由外壳先检查：没装，或装了但程序文件已不存在（比如旧版本文件夹被删）→ 用中文说明后安装
    // 装了但没运行也一样找不到电脑，要启动它并设成开机自动运行。返回服务最终是否在运行
    const string BonjourService = "Bonjour Service";

    public static bool BonjourRunning(int waitSeconds)
    {
        try
        {
            using (var sc = new ServiceController(BonjourService))
            {
                if (sc.Status == ServiceControllerStatus.Stopped && waitSeconds == 0) return false;
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(Math.Max(5, waitSeconds)));
                return true;
            }
        }
        catch { return false; }   // 没装，或等待超时
    }

    public static bool EnsureBonjour()
    {
        try
        {
            var q = Process.Start(new ProcessStartInfo("sc.exe", "qc \"" + BonjourService + "\"")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.Default });
            string info = q.StandardOutput.ReadToEnd();
            q.WaitForExit();
            bool installed = q.ExitCode == 0, fileOk = false;
            if (installed)
            {
                var m = Regex.Match(info, "BINARY_PATH_NAME\\s*:\\s*\"?([^\"\\r\\n]+?\\.exe)", RegexOptions.IgnoreCase);
                fileOk = !m.Success || File.Exists(m.Groups[1].Value);
                // 开机自动启动时服务可能还没起来，等一等
                bool booting = (uint)Environment.TickCount < 180000 && info.Contains("AUTO_START");
                if (fileOk && BonjourRunning(booting ? 20 : 0)) { Log.Write("Bonjour 正在运行"); return true; }
                Log.Write(fileOk ? "Bonjour 没有运行" : "Bonjour 程序文件不存在，重新安装: " + m.Groups[1].Value);
            }
            else Log.Write("未安装 Bonjour");

            MessageBox.Show("手机要通过 Bonjour 服务才能找到这台电脑，现在需要" + (fileOk ? "启动它，并设为开机自动运行" : "安装（或修复）它") + "。\n\n点“确定”后 Windows 会请求管理员权限，请选“是”。",
                "iPhone 投屏", MessageBoxButton.OK, MessageBoxImage.Information);
            string responder = System.IO.Path.Combine(EngineDir, "mDNSResponder.exe");
            string cmd = (installed && !fileOk ? "sc delete \"" + BonjourService + "\" & " : "")
                + (fileOk ? "" : "\"" + responder + "\" -install & ")
                + "sc config \"" + BonjourService + "\" start= auto & sc start \"" + BonjourService + "\"";
            var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p.WaitForExit();
            bool ok = BonjourRunning(10);
            Log.Write("Bonjour 处理结果 " + p.ExitCode + (ok ? "，已运行" : "，仍未运行"));
            return ok;
        }
        catch (Exception ex)
        {
            // 用户在确认框点了“否”
            Log.Write("Bonjour 未处理: " + ex.Message);
            return false;
        }
    }

    // iPhone 连进来需要防火墙放行内核；没有规则就添加一次（会弹出 Windows 的确认框）
    // 很多电脑把 Wi-Fi 设成“公用网络”，只放行专用/域网络时手机连不上；规则只针对内核这一个程序
    const string FirewallRule = "iPhone投屏（所有网络）";
    static bool firewallChecked;
    static void EnsureFirewall()
    {
        if (firewallChecked) return;
        firewallChecked = true;
        if (FirewallOk()) { Log.Write("防火墙规则已存在"); return; }
        if (!FixFirewall()) MessageBox.Show("没有放行网络，手机可能连不上这台电脑。\n可以在“设置 → 检测连接”里修复。", "iPhone 投屏");
    }

    public static bool FirewallOk()
    {
        try
        {
            var check = Process.Start(new ProcessStartInfo("netsh", "advfirewall firewall show rule name=\"" + FirewallRule + "\" verbose")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.Default });
            string existing = check.StandardOutput.ReadToEnd();
            check.WaitForExit();
            // 规则要放行的是当前这个路径的内核；程序换了文件夹（新版本、测试版）就要再加一条
            return check.ExitCode == 0 && existing.IndexOf(EngineExe, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch (Exception ex) { Log.Write("防火墙检查失败: " + ex.Message); return false; }
    }

    public static bool FixFirewall()
    {
        try
        {
            // 先删掉针对这个内核的旧规则：用户在 Windows 弹窗里点过“取消”会留下阻止规则，它比放行规则优先
            string netsh = "netsh advfirewall firewall ", program = " dir=in program=\"" + EngineExe + "\"";
            var add = Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + netsh + "delete rule name=all" + program + " & "
                + netsh + "add rule name=\"" + FirewallRule + "\" action=allow enable=yes profile=any" + program + "\"")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            add.WaitForExit();
            Log.Write("防火墙规则添加结果 " + add.ExitCode);
            return add.ExitCode == 0;
        }
        catch (Exception ex)
        {
            // 用户在确认框点了“否”
            Log.Write("防火墙规则未添加: " + ex.Message);
            return false;
        }
    }

    static void KillStale(string exe)
    {
        foreach (var p in Process.GetProcessesByName("uxplay-windows"))
        {
            try
            {
                if (string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) { Log.Write("结束残留内核 pid=" + p.Id); p.Kill(); p.WaitForExit(2000); }
            }
            catch { }
        }
    }

    public void Stop()
    {
        stopping = true;
        int pid = Pid;
        if (pid != 0) Native.RemoveTrayIcon(pid);
        try { if (proc != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(1500); } } catch { }
    }
}

// 设置某个进程在 Windows 音量合成器里的音量（不影响电脑其他声音）
static class AppVolume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        int GetAudioSessionControl();
        int GetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        int GetState(); int GetDisplayName(); int SetDisplayName(); int GetIconPath(); int SetIconPath();
        int GetGroupingParam(); int SetGroupingParam(); int RegisterAudioSessionNotification(); int UnregisterAudioSessionNotification();
        int GetSessionIdentifier(); int GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolume(out float level);
    }

    static bool failLogged;

    public static void Set(int pid, float level)
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            IMMDevice dev;
            if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out dev) != 0) return;
            Guid iid = typeof(IAudioSessionManager2).GUID;
            object o;
            if (dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out o) != 0) return;
            IAudioSessionEnumerator list;
            if (((IAudioSessionManager2)o).GetSessionEnumerator(out list) != 0) return;
            int count;
            list.GetCount(out count);
            Guid ctx = Guid.Empty;
            for (int i = 0; i < count; i++)
            {
                object s;
                if (list.GetSession(i, out s) != 0 || s == null) continue;
                uint p;
                if (((IAudioSessionControl2)s).GetProcessId(out p) == 0 && p == pid)
                {
                    var vol = (ISimpleAudioVolume)s;
                    float cur;
                    vol.GetMasterVolume(out cur);
                    if (Math.Abs(cur - level) > 0.001f)
                    {
                        vol.SetMasterVolume(level, ref ctx);
                        Log.Write("音量 " + cur.ToString("0.00") + " → " + level.ToString("0.00"));
                    }
                }
            }
        }
        catch (Exception ex) { if (!failLogged) { failLogged = true; Log.Write("音量设置失败: " + ex.Message); } }
    }
}

static class Native
{
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const int WS_CHILD = 0x40000000, WS_POPUP = unchecked((int)0x80000000), WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000,
        WS_SYSMENU = 0x00080000, WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000;
    public const int WS_EX_APPWINDOW = 0x40000, WS_EX_WINDOWEDGE = 0x100, WS_EX_CLIENTEDGE = 0x200, WS_EX_DLGMODALFRAME = 0x1, WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
    [DllImport("user32.dll")] public static extern bool EnableWindow(IntPtr h, bool en);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID, uFlags, uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);

    // 删除某个进程的托盘图标（Qt 的托盘消息窗口 + 图标编号 0）
    public static bool RemoveTrayIcon(int pid)
    {
        bool removed = false;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            uint p;
            GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            var cls = new StringBuilder(256);
            GetClassName(h, cls, 256);
            if (!cls.ToString().Contains("TrayIconMessageWindow")) return true;
            var d = new NOTIFYICONDATA { cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA)), hWnd = h, uID = 0 };
            if (Shell_NotifyIcon(2 /* NIM_DELETE */, ref d)) removed = true;
            return true;
        }, IntPtr.Zero);
        return removed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int len);
    [DllImport("kernel32.dll")] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION Basic;
        public IO_COUNTERS Io;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    // 外壳退出（包括崩溃）时，系统自动结束内核进程
    public static IntPtr CreateKillOnCloseJob()
    {
        IntPtr job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return job;
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)));
        return job;
    }
}
