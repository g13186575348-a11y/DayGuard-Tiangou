// DayGuard (原 ChaiGuard): desktop watchdog for the Muse fast bridge.
// v1.1.0 (2026-12-14): 界面名换 DayGuard·天狗; 路径改跟当前用户目录走
// (旧版写死 C:\Users\your-user, jy 上是 your-user 用不了); 守的目标未安装时只报
// 「未安装」不反复修复不弹气泡; 新增 agent CLI: --help / status --json / repair。
// 计划任务名与目录名保留 ChaiGuard 作别名, 不动既有注册。
// v1.1.1 (2026-12-15): 界面跟随系统深浅主题 (含标题栏与托盘菜单);
// 托盘图标按健康状态变色; 日志列表禁选中、只在贴底时自动滚动;
// 状态刷新只写变化的文字, 看门狗一轮只探活一次不再重复探。
// Watches ChaiAgent (28765) and MuseWinClient (28766); restarts them when they
// die, re-registers their scheduled tasks when those vanish, and reports every
// repair with a tray balloon + a log file. Task Scheduler restarts ChaiGuard
// itself if it ever exits (RestartCount 999), so the watchers watch each other.
using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using Microsoft.Win32;

class ChaiGuard : Form
{
    const string Version = "1.1.1";
    static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static readonly string Dir = Path.Combine(Home, "ChaiGuard");
    static readonly string LogFile = Path.Combine(Dir, "guard.log");
    static readonly string AgentDir = Path.Combine(Home, "ChaiAgent");
    static readonly string WinClientDir = Path.Combine(Home, "MuseWinClient");
    static bool AgentInstalled { get { return File.Exists(Path.Combine(AgentDir, "ChaiAgent.ps1")); } }
    static bool WinClientInstalled { get { return File.Exists(Path.Combine(WinClientDir, "MuseWinClient.exe")); } }

    NotifyIcon tray;
    ContextMenuStrip trayMenu;
    Label lblAgent, lblWin, lblLast, lblCount;
    ListBox logBox;
    CheckBox chkAuto;
    readonly List<Button> buttons = new List<Button>();
    Icon iconOk, iconChecking, iconDown;
    string trayState = "";
    bool balloonShown = false;
    bool hasState = false, lastA = false, lastW = false;
    System.Windows.Forms.Timer uiTimer;
    int agentFails = 0, winFails = 0, repairs = 0;
    bool busy = false;
    DateTime started = DateTime.Now;
    string token = "";

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    static bool SystemLight()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                return v == null || (int)v != 0;
            }
        }
        catch { return true; }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] != "--tray") return Cli(args);
        return GuiMain(args.Length > 0);
    }

    static int Cli(string[] args)
    {
        AttachConsole(-1);
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        bool json = Array.IndexOf(args, "--json") >= 0;
        string cmd = args[0].ToLowerInvariant();
        if (cmd == "--help" || cmd == "-h" || cmd == "help")
        {
            Console.WriteLine("DayGuard·天狗 v" + Version + " — 快桥保活 (原 ChaiGuard)");
            Console.WriteLine("用法: DayGuard.exe [--help] [status [--json]] [repair [--json]]");
            Console.WriteLine("  (无参数)      打开托盘保活窗口");
            Console.WriteLine("  --tray        只进托盘不弹窗 (部署/自启不抢前景)");
            Console.WriteLine("  status        探活 ChaiAgent(28765)/MuseWinClient(28766), 报安装与任务状态");
            Console.WriteLine("  repair        对已安装但无响应的部件跑 schtasks /run 拉起");
            Console.WriteLine("  --json        结构化输出");
            return 0;
        }
        if (cmd != "status" && cmd != "repair")
        {
            Console.WriteLine(json ? "{\"ok\":false,\"error\":\"unknown command: " + cmd + "\"}" : "未知命令: " + cmd + " (--help 看用法)");
            return 2;
        }
        var g = new ChaiGuard(true);
        if (cmd == "repair")
        {
            if (AgentInstalled && !g.AgentOk()) { g.Run("schtasks", "/run /tn ChaiAgent"); Thread.Sleep(3000); }
            if (WinClientInstalled && !g.WinClientOk()) { g.Run("schtasks", "/run /tn MuseWinClient"); Thread.Sleep(3000); }
        }
        bool aOk = g.AgentOk(), wOk = g.WinClientOk();
        bool aTask = g.TaskExists("ChaiAgent"), wTask = g.TaskExists("MuseWinClient"), gTask = g.TaskExists("ChaiGuard");
        if (json)
        {
            Console.WriteLine("{\"ok\":true,\"app\":\"DayGuard\",\"version\":\"" + Version + "\",\"home\":\"" + Home.Replace("\\", "\\\\") + "\","
                + "\"agent\":{\"installed\":" + B(AgentInstalled) + ",\"ok\":" + B(aOk) + ",\"task\":" + B(aTask) + ",\"port\":28765},"
                + "\"winclient\":{\"installed\":" + B(WinClientInstalled) + ",\"ok\":" + B(wOk) + ",\"task\":" + B(wTask) + ",\"port\":28766},"
                + "\"guard_task\":" + B(gTask) + "}");
        }
        else
        {
            Console.WriteLine("DayGuard·天狗 v" + Version + "  home=" + Home);
            Console.WriteLine("ChaiAgent      installed=" + AgentInstalled + " ok=" + aOk + " task=" + aTask);
            Console.WriteLine("MuseWinClient  installed=" + WinClientInstalled + " ok=" + wOk + " task=" + wTask);
            Console.WriteLine("ChaiGuard task=" + gTask);
        }
        return 0;
    }
    static string B(bool v) { return v ? "true" : "false"; }

    static int GuiMain(bool trayOnly)
    {
        bool created;
        using (var m = new Mutex(true, "ChaiGuardSingleInstance", out created))
        {
            if (!created)
            {
                try { using (var ev = EventWaitHandle.OpenExisting("DayGuardShowWindow")) ev.Set(); } catch { }
                return 0;
            }
            Directory.CreateDirectory(Dir);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new ChaiGuard();
            if (trayOnly) { form.WindowState = FormWindowState.Minimized; form.ShowInTaskbar = false; form.Load += (o, e) => form.Hide(); }
            Application.Run(form);
        }
        return 0;
    }

    // CLI 探活专用: 不建窗口不启定时器
    ChaiGuard(bool cliOnly) { LoadToken(); }

    ChaiGuard()
    {
        Text = "DayGuard·天狗 v" + Version;
        Width = 560; Height = 460;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        lblAgent = MkLabel(16, 14, "快桥代理 ChaiAgent：检查中…");
        lblWin = MkLabel(16, 40, "省流客户端 MuseWinClient：检查中…");
        lblLast = MkLabel(16, 66, "上次检查：—");
        lblCount = MkLabel(16, 92, "本次运行已修复：0 次");

        var btnFix = MkButton(16, 122, "一键修复", (s, e) => ThreadPool.QueueUserWorkItem(_ => { RepairAgent(true); RepairWinClient(true); RefreshStatus(); }));
        var btnAgent = MkButton(126, 122, "重启快桥代理", (s, e) => ThreadPool.QueueUserWorkItem(_ => { RepairAgent(true); RefreshStatus(); }));
        var btnLog = MkButton(256, 122, "打开日志文件夹", (s, e) => Process.Start("explorer.exe", Dir));
        var btnTray = MkButton(406, 122, "收起到托盘", (s, e) => HideToTray());

        chkAuto = new CheckBox { Left = 16, Top = 160, Width = 520, Font = new Font("Microsoft YaHei", 9.5f), Text = "开机自启（任务计划程序守着我，挂了自动拉起）" };
        chkAuto.Checked = TaskExists("ChaiGuard");
        chkAuto.CheckedChanged += (s, e) => { if (chkAuto.Checked) RegisterGuardTask(); else Run("schtasks", "/delete /tn ChaiGuard /f"); Log(chkAuto.Checked ? "已开启开机自启" : "已关闭开机自启"); };

        // Log is display-only: no selection (global no-select rule);
        // the full log file is one button away for copying.
        logBox = new ListBox { Left = 16, Top = 190, Width = 512, Height = 210, Font = new Font("Consolas", 8.5f),
            SelectionMode = SelectionMode.None, TabStop = false, BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(logBox);

        iconOk = MakeIcon(Color.FromArgb(30, 160, 90));
        iconChecking = MakeIcon(Color.FromArgb(220, 160, 40));
        iconDown = MakeIcon(Color.FromArgb(205, 60, 50));
        tray = new NotifyIcon { Icon = iconChecking, Text = "DayGuard·天狗 v" + Version, Visible = true };
        trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("打开窗口", null, (s, e) => ShowWindow());
        trayMenu.Items.Add("一键修复", null, (s, e) => ThreadPool.QueueUserWorkItem(_ => { RepairAgent(true); RepairWinClient(true); RefreshStatus(); }));
        trayMenu.Items.Add("退出", null, (s, e) => { tray.Visible = false; Application.Exit(); });
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += (s, e) => ShowWindow();

        FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideToTray(); } };
        ApplyTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        FormClosed += (s, e) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

        LoadToken();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, "DayGuardShowWindow"))
                while (ev.WaitOne()) { try { BeginInvoke(new Action(ShowWindow)); } catch { break; } }
        });
        LoadLogTail();
        Log("DayGuard·天狗 v" + Version + " 启动，开始守着快桥");
        if (!TaskExists("ChaiGuard")) RegisterGuardTask();

        uiTimer = new System.Windows.Forms.Timer { Interval = 10000 };
        uiTimer.Tick += (s, e) => ThreadPool.QueueUserWorkItem(_ => Watchdog());
        uiTimer.Start();
        ThreadPool.QueueUserWorkItem(_ => Watchdog());
    }

    Label MkLabel(int x, int y, string t) { var l = new Label { Left = x, Top = y, Width = 520, Text = t, Font = new Font("Microsoft YaHei", 10f) }; Controls.Add(l); return l; }
    Button MkButton(int x, int y, string t, EventHandler h)
    {
        var b = new Button { Left = x, Top = y, Width = 104, Height = 30, Text = t,
            Font = new Font("Microsoft YaHei", 9.5f), FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, TabStop = false };
        b.FlatAppearance.BorderSize = 1;
        b.Click += h; Controls.Add(b); buttons.Add(b); return b;
    }

    void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        try { if (!IsDisposed) BeginInvoke(new Action(ApplyTheme)); } catch { }
    }

    // Whole window follows the system light/dark preference: form,
    // controls, tray menu and the DWM title bar. The controls stay
    // native WinForms (opaque), so no backdrop is faked behind them.
    void ApplyTheme()
    {
        bool light = SystemLight();
        Color bg = light ? Color.FromArgb(248, 249, 251) : Color.FromArgb(28, 31, 40);
        Color fg = light ? Color.FromArgb(22, 26, 34) : Color.FromArgb(238, 240, 244);
        Color dim = light ? Color.FromArgb(110, 116, 128) : Color.FromArgb(150, 156, 168);
        Color card = light ? Color.White : Color.FromArgb(38, 42, 54);
        Color border = light ? Color.FromArgb(210, 215, 224) : Color.FromArgb(70, 78, 96);
        BackColor = bg;
        lblLast.ForeColor = dim;
        lblCount.ForeColor = fg;
        chkAuto.ForeColor = fg;
        chkAuto.BackColor = bg;
        logBox.BackColor = card;
        logBox.ForeColor = fg;
        foreach (var b in buttons)
        {
            b.BackColor = card;
            b.ForeColor = fg;
            b.FlatAppearance.BorderColor = border;
            b.FlatAppearance.MouseOverBackColor = light ? Color.FromArgb(232, 236, 242) : Color.FromArgb(52, 60, 78);
            b.FlatAppearance.MouseDownBackColor = light ? Color.FromArgb(220, 226, 236) : Color.FromArgb(62, 72, 92);
        }
        trayMenu.Renderer = new ToolStripProfessionalRenderer(new GuardMenuColors(light));
        trayMenu.BackColor = bg;
        trayMenu.ForeColor = fg;
        if (hasState) PaintStatusColors(light);
        else { lblAgent.ForeColor = dim; lblWin.ForeColor = dim; }
        try
        {
            int dark = light ? 0 : 1;
            if (DwmSetWindowAttribute(Handle, 20, ref dark, 4) != 0)
                DwmSetWindowAttribute(Handle, 19, ref dark, 4);
        }
        catch { }
    }

    void PaintStatusColors(bool light)
    {
        lblAgent.ForeColor = lastA ? (light ? Color.FromArgb(20, 130, 70) : Color.FromArgb(90, 220, 140))
            : !AgentInstalled ? (light ? Color.Gray : Color.FromArgb(150, 156, 168))
            : (light ? Color.Firebrick : Color.FromArgb(255, 120, 110));
        lblWin.ForeColor = lastW ? (light ? Color.FromArgb(20, 130, 70) : Color.FromArgb(90, 220, 140))
            : !WinClientInstalled ? (light ? Color.Gray : Color.FromArgb(150, 156, 168))
            : (light ? Color.Firebrick : Color.FromArgb(255, 120, 110));
    }

    void ShowWindow() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    void HideToTray()
    {
        Hide();
        if (!balloonShown)
        {
            balloonShown = true;
            tray.ShowBalloonTip(2000, "DayGuard·天狗", "我在托盘里守着，挂了自动修。", ToolTipIcon.Info);
        }
    }

    Icon MakeIcon(Color fill)
    {
        var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var br = new SolidBrush(fill))
                g.FillEllipse(br, 2, 2, 28, 28);
            using (var p = new Pen(Color.FromArgb(160, 255, 255, 255), 1.6f))
                g.DrawArc(p, 3, 3, 26, 26, 140, 110);
            using (var p = new Pen(Color.White, 3.5f))
            {
                g.DrawLine(p, 9, 16, 14, 21);
                g.DrawLine(p, 14, 21, 23, 10);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    void LoadToken()
    {
        try { token = File.ReadAllText(AgentDir + @"\token.txt").Trim(); } catch { token = ""; }
    }

    void Log(string msg)
    {
        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg;
        try { File.AppendAllText(LogFile, line + "\r\n", Encoding.UTF8); } catch { }
        if (logBox.InvokeRequired) logBox.BeginInvoke(new Action(() => AddLine(line)));
        else AddLine(line);
    }
    void AddLine(string line)
    {
        // Only auto-scroll when already pinned to the bottom, so
        // reading older lines is not yanked away by new entries.
        int visible = Math.Max(1, logBox.Height / Math.Max(1, logBox.ItemHeight));
        bool atBottom = logBox.Items.Count == 0 || logBox.TopIndex >= logBox.Items.Count - visible;
        logBox.Items.Add(line);
        if (logBox.Items.Count > 300) logBox.Items.RemoveAt(0);
        if (atBottom) logBox.TopIndex = logBox.Items.Count - 1;
    }
    void LoadLogTail()
    {
        try
        {
            if (!File.Exists(LogFile)) return;
            var lines = File.ReadAllLines(LogFile, Encoding.UTF8);
            for (int i = Math.Max(0, lines.Length - 60); i < lines.Length; i++) logBox.Items.Add(lines[i]);
            if (logBox.Items.Count > 0) logBox.TopIndex = logBox.Items.Count - 1;
        }
        catch { }
    }

    void Balloon(string title, string text, bool ok)
    {
        try { tray.ShowBalloonTip(4000, title, text, ok ? ToolTipIcon.Info : ToolTipIcon.Warning); } catch { }
    }

    bool AgentOk()
    {
        try
        {
            if (token.Length == 0) LoadToken();
            var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:28765/");
            req.Method = "POST"; req.Timeout = 5000; req.ReadWriteTimeout = 5000;
            req.ContentType = "application/json";
            req.Headers["X-Chai-Token"] = token;
            var body = Encoding.UTF8.GetBytes("{\"op\":\"ping\"}");
            req.ContentLength = body.Length;
            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            using (var r = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(r.GetResponseStream()))
                return sr.ReadToEnd().Contains("\"ok\":true");
        }
        catch { return false; }
    }

    bool WinClientOk()
    {
        try
        {
            var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:28766/");
            req.Method = "GET"; req.Timeout = 5000; req.ReadWriteTimeout = 5000;
            using (var r = (HttpWebResponse)req.GetResponse()) return (int)r.StatusCode == 200;
        }
        catch { return false; }
    }

    bool TaskExists(string name)
    {
        return Run("schtasks", "/query /tn " + name).Contains(name);
    }

    string Run(string exe, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(15000);
                return o;
            }
        }
        catch (Exception ex) { return "ERR " + ex.Message; }
    }

    void RegisterAgentTask()
    {
        string ps = "$a=New-ScheduledTaskAction -Execute 'powershell.exe' -Argument '-STA -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " + AgentDir + "\\ChaiAgent.ps1';" +
            "$t=New-ScheduledTaskTrigger -AtLogOn;" +
            "$p=New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive;" +
            "$s=New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 3650) -MultipleInstances IgnoreNew;" +
            "Register-ScheduledTask -TaskName ChaiAgent -Action $a -Trigger $t -Principal $p -Settings $s -Force|Out-Null";
        Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"");
    }

    void RegisterWinClientTask()
    {
        string ps = "$a=New-ScheduledTaskAction -Execute '" + WinClientDir + "\\MuseWinClient.exe' -WorkingDirectory '" + WinClientDir + "';" +
            "$t=New-ScheduledTaskTrigger -AtLogOn;" +
            "$p=New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive;" +
            "$s=New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 3650) -MultipleInstances IgnoreNew;" +
            "Register-ScheduledTask -TaskName MuseWinClient -Action $a -Trigger $t -Principal $p -Settings $s -Force|Out-Null";
        Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"");
    }

    void RegisterGuardTask()
    {
        string exe = Application.ExecutablePath;
        string ps = "$a=New-ScheduledTaskAction -Execute '" + exe + "' -WorkingDirectory '" + Dir + "';" +
            "$t=New-ScheduledTaskTrigger -AtLogOn;" +
            "$p=New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive;" +
            "$s=New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Days 3650) -MultipleInstances IgnoreNew;" +
            "Register-ScheduledTask -TaskName ChaiGuard -Action $a -Trigger $t -Principal $p -Settings $s -Force|Out-Null";
        Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps + "\"");
        Log("已注册 ChaiGuard 开机自启任务（挂了由任务计划程序自动拉起）");
    }

    void RepairAgent(bool manual)
    {
        if (!AgentInstalled) { if (manual) Log("ChaiAgent 未安装 (" + AgentDir + " 无 ChaiAgent.ps1)，跳过修复"); RefreshStatus(); return; }
        if (AgentOk() && !manual) return;
        Log(manual ? "手动修复快桥代理…" : "快桥代理无响应，开始修复…");
        if (!TaskExists("ChaiAgent")) { Log("ChaiAgent 任务不见了，重新注册"); RegisterAgentTask(); }
        Run("schtasks", "/end /tn ChaiAgent");
        Thread.Sleep(800);
        Run("schtasks", "/run /tn ChaiAgent");
        for (int i = 0; i < 10; i++) { Thread.Sleep(2000); if (AgentOk()) { repairs++; Log("快桥代理已恢复"); Balloon("DayGuard·天狗", "快桥代理刚挂了，已自动修好。", true); RefreshStatus(); return; } }
        Log("快桥代理修复失败，20 秒内没起来");
        Balloon("DayGuard·天狗", "快桥代理修不好，点开窗口看日志。", false);
        RefreshStatus();
    }

    void RepairWinClient(bool manual)
    {
        if (!WinClientInstalled) { if (manual) Log("MuseWinClient 未安装 (" + WinClientDir + " 无 MuseWinClient.exe)，跳过修复"); RefreshStatus(); return; }
        if (WinClientOk() && !manual) return;
        Log(manual ? "手动修复省流客户端…" : "省流客户端无响应，开始修复…");
        if (!TaskExists("MuseWinClient")) { Log("MuseWinClient 任务不见了，重新注册"); RegisterWinClientTask(); }
        Run("schtasks", "/end /tn MuseWinClient");
        Thread.Sleep(800);
        Run("schtasks", "/run /tn MuseWinClient");
        for (int i = 0; i < 10; i++) { Thread.Sleep(2000); if (WinClientOk()) { repairs++; Log("省流客户端已恢复"); Balloon("DayGuard·天狗", "省流客户端刚挂了，已自动修好。", true); RefreshStatus(); return; } }
        Log("省流客户端修复失败，20 秒内没起来");
        Balloon("DayGuard·天狗", "省流客户端修不好，点开窗口看日志。", false);
        RefreshStatus();
    }

    void Watchdog()
    {
        if (busy) return;
        busy = true;
        try
        {
            bool a = AgentOk(), w = WinClientOk();
            agentFails = (a || !AgentInstalled) ? 0 : agentFails + 1;
            winFails = (w || !WinClientInstalled) ? 0 : winFails + 1;
            if (agentFails >= 2) { RepairAgent(false); agentFails = 0; }
            if (winFails >= 2) { RepairWinClient(false); winFails = 0; }
            RefreshStatus(a, w);
        }
        catch { }
        busy = false;
    }

    void RefreshStatus() { RefreshStatus(AgentOk(), WinClientOk()); }

    static void SetTextIfChanged(Control c, string text)
    {
        if (c.Text != text) c.Text = text;
    }

    void RefreshStatus(bool a, bool w)
    {
        var act = new Action(() =>
        {
            hasState = true; lastA = a; lastW = w;
            SetTextIfChanged(lblAgent, "快桥代理 ChaiAgent：" + (!AgentInstalled ? "○ 未安装" : a ? "● 正常" : "● 无响应"));
            SetTextIfChanged(lblWin, "省流客户端 MuseWinClient：" + (!WinClientInstalled ? "○ 未安装" : w ? "● 正常" : "● 无响应"));
            PaintStatusColors(SystemLight());
            SetTextIfChanged(lblLast, "上次检查：" + DateTime.Now.ToString("HH:mm:ss") + "（每 10 秒一轮）");
            SetTextIfChanged(lblCount, "本次运行已修复：" + repairs + " 次");
            bool healthy = (a || !AgentInstalled) && (w || !WinClientInstalled);
            string state = healthy ? "ok" : "down";
            string tip = "DayGuard·天狗：" + (healthy ? "一切正常" : "有部件无响应");
            if (tray.Text != tip) tray.Text = tip;
            if (trayState != state)
            {
                trayState = state;
                tray.Icon = healthy ? iconOk : iconDown;
            }
        });
        if (InvokeRequired) BeginInvoke(act); else act();
    }
}

/// <summary>Tray menu colours following the system light/dark
/// preference instead of the default light-grey WinForms chrome.</summary>
class GuardMenuColors : ProfessionalColorTable
{
    readonly bool light;
    public GuardMenuColors(bool light) { this.light = light; }
    Color Bg { get { return light ? Color.FromArgb(248, 249, 251) : Color.FromArgb(32, 36, 46); } }
    Color Hover { get { return light ? Color.FromArgb(232, 236, 242) : Color.FromArgb(52, 60, 78); } }
    public override Color ToolStripDropDownBackground { get { return Bg; } }
    public override Color ImageMarginGradientBegin { get { return Bg; } }
    public override Color ImageMarginGradientMiddle { get { return Bg; } }
    public override Color ImageMarginGradientEnd { get { return Bg; } }
    public override Color MenuItemSelected { get { return Hover; } }
    public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
    public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
    public override Color MenuItemPressedGradientBegin { get { return Hover; } }
    public override Color MenuItemPressedGradientEnd { get { return Hover; } }
    public override Color MenuItemBorder { get { return Hover; } }
    public override Color MenuBorder { get { return light ? Color.FromArgb(210, 215, 224) : Color.FromArgb(70, 78, 96); } }
    public override Color SeparatorDark { get { return MenuBorder; } }
    public override Color SeparatorLight { get { return Bg; } }
    public override Color CheckBackground { get { return Hover; } }
    public override Color CheckSelectedBackground { get { return Hover; } }
    public override Color CheckPressedBackground { get { return Hover; } }
}
