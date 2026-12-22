// 设置窗口：设置页 + 检测页（同一个窗口里切换）。
using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

// 开机自动启动：写在当前用户的启动项里，不需要管理员权限
static class AutoStart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "iPhone投屏";
    static string Command { get { return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\""; } }

    // 程序换了文件夹后，旧的启动项不算数
    public static bool Enabled
    {
        get { using (var k = Registry.CurrentUser.OpenSubKey(Key)) return k != null && string.Equals(k.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase); }
        set
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (value) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
            }
        }
    }
}

class SettingsWindow : Window
{
    static SolidColorBrush C(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r, g, b)); }
    static readonly Brush Panel = C(0x1c, 0x1c, 0x1e), Line = C(0x2f, 0x2f, 0x32), Edge = C(0x48, 0x48, 0x4a),
        Dim = C(0xa1, 0xa1, 0xa6), Blue = C(0x0a, 0x84, 0xff), Green = C(0x30, 0xd1, 0x58), Orange = C(0xff, 0x9f, 0x0a);
    const double HeadH = 54, RowH = 50;

    readonly Settings cfg;
    readonly Engine engine;
    readonly Func<bool> streaming;
    readonly Action saved;      // 保存后通知主窗口
    readonly StackPanel settingsPage, checkPage;

    TextBox nameBox, pwBox;
    Border pwSwitch, autoSwitch, hdSwitch;
    TextBlock done;
    bool pwOn, autoOn, hd;

    public SettingsWindow(Settings cfg, Engine engine, Func<bool> streaming, Action saved)
    {
        this.cfg = cfg; this.engine = engine; this.streaming = streaming; this.saved = saved;
        Title = "iPhone 投屏 设置";
        Width = 300;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 14; Foreground = Brushes.White;
        UseLayoutRounding = true;

        settingsPage = BuildSettings();
        checkPage = BuildCheck();
        var pages = new Grid();
        pages.Children.Add(settingsPage);
        pages.Children.Add(checkPage);
        Content = new Border { Background = Panel, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(18),
            Padding = new Thickness(20, 0, 20, 10), Child = pages };
        ShowPage(false);

        MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } } };
        KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); else if (e.Key == Key.Enter) Save(); };   // Esc 不保存
    }

    void ShowPage(bool check)
    {
        settingsPage.Visibility = check ? Visibility.Collapsed : Visibility.Visible;
        checkPage.Visibility = check ? Visibility.Visible : Visibility.Collapsed;
        Height = HeadH + RowH * (check ? 4 : 5) + 12;
        if (check) RunChecks();
    }

    // ---------- 小零件 ----------
    static Path Glyph(string g, double size, Brush color)
    {
        return new Path { Data = Geometry.Parse(g), Width = size, Height = size, Stretch = Stretch.Uniform, Stroke = color, StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center };
    }

    static Border Clickable(UIElement child, Action a)
    {
        var b = new Border { Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Child = child, Cursor = Cursors.Hand };
        b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
        b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; a(); };
        return b;
    }

    static DockPanel Header(string title, UIElement left, Border right)
    {
        var d = new DockPanel { Height = HeadH, Background = Brushes.Transparent };
        right.Padding = new Thickness(12, 8, 0, 8);   // 图标小，点击范围放大一些
        DockPanel.SetDock(right, Dock.Right);
        d.Children.Add(right);
        if (left != null) { DockPanel.SetDock(left, Dock.Left); d.Children.Add(left); }
        d.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        return d;
    }

    static Border Row(string title, FrameworkElement right)
    {
        var d = new DockPanel { Background = Brushes.Transparent };
        DockPanel.SetDock(right, Dock.Right);
        d.Children.Add(right);
        d.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
        return new Border { Height = RowH, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = d };
    }

    static TextBox Input(string text, int max, double width)
    {
        return new TextBox { Text = text, MaxLength = max, Width = width, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, Foreground = Dim, CaretBrush = Brushes.White, BorderThickness = new Thickness(0) };
    }

    static Border Switch(Action flip)
    {
        var b = Clickable(new Border { Width = 21, Height = 21, CornerRadius = new CornerRadius(10.5), Background = Brushes.White, Margin = new Thickness(2, 0, 2, 0) }, flip);
        b.Width = 42; b.Height = 25; b.CornerRadius = new CornerRadius(12.5);
        return b;
    }

    static void SetSwitch(Border b, bool on)
    {
        b.Background = on ? Blue : Edge;
        ((Border)b.Child).HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    // ---------- 设置页 ----------
    StackPanel BuildSettings()
    {
        pwOn = cfg.PasswordOn; autoOn = AutoStart.Enabled; hd = cfg.HighQuality;
        // 名字会用在 Bonjour 服务名里，系统限制总长 63 字节，16 个汉字以内是安全的
        nameBox = Input(cfg.Name, 16, 180);
        pwBox = Input(cfg.Password, 4, 56);
        InputMethod.SetIsInputMethodEnabled(pwBox, false);
        nameBox.TextChanged += delegate { Refresh(); };
        pwBox.TextChanged += delegate
        {
            string digits = new string(pwBox.Text.Where(delegate(char c) { return c >= '0' && c <= '9'; }).ToArray());
            if (digits != pwBox.Text) { pwBox.Text = digits; pwBox.CaretIndex = digits.Length; }
            pwBox.Foreground = Dim;
            Refresh();
        };

        pwSwitch = Switch(delegate
        {
            pwOn = !pwOn;
            if (pwOn && pwBox.Text.Length != 4) pwBox.Text = new Random().Next(1000, 10000).ToString();   // 第一次打开先给一个随机密码
            Refresh();
        });
        pwSwitch.Margin = new Thickness(12, 0, 0, 0);
        hdSwitch = Switch(delegate { hd = !hd; Refresh(); });
        autoSwitch = Switch(delegate { autoOn = !autoOn; Refresh(); });
        var pw = new StackPanel { Orientation = Orientation.Horizontal };
        pw.Children.Add(pwBox);
        pw.Children.Add(pwSwitch);

        done = new TextBlock { Foreground = Blue, FontSize = 15, FontWeight = FontWeights.SemiBold };
        var go = Clickable(Row("检测连接", Glyph("M8,4 L16,12 L8,20", 11, Dim)), delegate { ShowPage(true); });

        var page = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        page.Children.Add(Header("设置", null, Clickable(done, Save)));
        page.Children.Add(Row("名称", nameBox));
        page.Children.Add(Row("密码", pw));
        page.Children.Add(Row("高清", hdSwitch));
        page.Children.Add(Row("开机启动", autoSwitch));
        page.Children.Add(go);
        Refresh();
        return page;
    }

    // 开头的“-”会被内核当成参数；清空则保留原来的名字
    string NewName
    {
        get
        {
            string n = nameBox.Text.Replace("\"", "").Trim().TrimStart('-').Trim();
            return n.Length > 0 ? n : cfg.Name;
        }
    }

    // 这几项改了要重启内核，手机会断开
    bool NeedRestart { get { return NewName != cfg.Name || pwOn != cfg.PasswordOn || (pwOn && pwBox.Text != cfg.Password) || hd != cfg.HighQuality; } }

    void Refresh()
    {
        if (done == null) return;   // 界面还没搭完
        SetSwitch(pwSwitch, pwOn);
        SetSwitch(hdSwitch, hd);
        SetSwitch(autoSwitch, autoOn);
        pwBox.Visibility = pwOn ? Visibility.Visible : Visibility.Hidden;
        done.Text = NeedRestart && streaming() ? "重连" : "完成";
    }

    void Save()
    {
        if (pwOn && pwBox.Text.Length != 4) { pwBox.Foreground = Orange; pwBox.Focus(); return; }
        try { if (AutoStart.Enabled != autoOn) AutoStart.Enabled = autoOn; }
        catch (Exception ex) { Log.Write("开机启动设置失败: " + ex.Message); MessageBox.Show(this, "开机启动没有设置成功。", "iPhone 投屏"); }

        bool restart = NeedRestart;
        cfg.Name = NewName; cfg.PasswordOn = pwOn; cfg.HighQuality = hd;
        if (pwBox.Text.Length == 4) cfg.Password = pwBox.Text;
        cfg.Save();
        Close();
        saved();
        if (restart && engine != null) { Log.Write("设置已改，重启内核"); engine.Restart(); }
    }

    // ---------- 检测页 ----------
    static readonly string[] CheckNames = { "网络", "Bonjour", "防火墙", "投屏服务" };
    readonly Border[] marks = new Border[4];
    int checkRun;

    StackPanel BuildCheck()
    {
        var back = Clickable(Glyph("M16,4 L8,12 L16,20", 11, Brushes.White), delegate { ShowPage(false); });
        back.Padding = new Thickness(0, 8, 12, 8);
        var page = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        page.Children.Add(Header("检测", back, Clickable(Glyph("M20,12 A8,8 0 1 1 17.7,6.3 M20,4 L20,8 L16,8", 13, Brushes.White), RunChecks)));
        for (int i = 0; i < 4; i++) page.Children.Add(Row(CheckNames[i], marks[i] = new Border { VerticalAlignment = VerticalAlignment.Center }));
        return page;
    }

    static bool NetworkOk()
    {
        return NetworkInterface.GetAllNetworkInterfaces().Any(delegate(NetworkInterface n)
        {
            return n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel && n.GetIPProperties().GatewayAddresses.Count > 0;
        });
    }

    void RunChecks()
    {
        int run = ++checkRun;
        foreach (var m in marks) m.Child = new TextBlock { Text = "…", Foreground = Dim };
        ThreadPool.QueueUserWorkItem(delegate
        {
            var tests = new Func<bool>[] { NetworkOk, delegate { return Engine.BonjourRunning(0); }, Engine.FirewallOk, delegate { return engine != null && engine.Pid != 0; } };
            for (int i = 0; i < 4; i++)
            {
                int n = i;
                bool ok = false;
                try { ok = tests[i](); } catch (Exception ex) { Log.Write("检测失败 " + CheckNames[i] + ": " + ex.Message); }
                Log.Write("检测 " + CheckNames[i] + (ok ? " 正常" : " 有问题"));
                Dispatcher.BeginInvoke(new Action(delegate { if (run == checkRun) ShowMark(n, ok); }));
            }
        });
    }

    void ShowMark(int i, bool ok)
    {
        if (ok) marks[i].Child = Glyph("M4,12 L10,18 L20,6", 13, Green);
        else if (i == 0) marks[i].Child = new TextBlock { Text = "未连接", Foreground = Orange };   // 网络只能用户自己连
        else
        {
            var b = Clickable(new TextBlock { Text = "修复", FontSize = 13 }, delegate { Fix(i); });
            b.Background = Blue; b.CornerRadius = new CornerRadius(14); b.Padding = new Thickness(14, 4, 14, 5);
            marks[i].Child = b;
        }
    }

    void Fix(int i)
    {
        if (i == 1) { if (Engine.EnsureBonjour() && engine != null && engine.Pid == 0) engine.Retry(); }
        else if (i == 2) Engine.FixFirewall();
        else if (i == 3 && engine != null) engine.Retry();
        RunChecks();
    }
}
