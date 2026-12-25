using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Forms;

class MainForm : Form
{
    static readonly Color Green = Color.FromArgb(22, 135, 70), Red = Color.FromArgb(190, 45, 45),
        Ink = Color.FromArgb(0x19, 0x19, 0x19), Gray = Color.FromArgb(0x66, 0x66, 0x66);

    readonly Label status = new Label(), conns = new Label(), hint = new Label(), verdict = new Label(), server = new Label();
    readonly Label[] values = new Label[5];
    readonly Button toggle = new Button(), edit = new Button(), log = new Button();
    readonly RadioButton min5 = new RadioButton(), min60 = new RadioButton();
    readonly ComboBox every = new ComboBox();
    readonly PingChart chart = new PingChart();
    readonly Timer timer = new Timer();
    readonly Tunnel tunnel = new Tunnel();
    readonly ServerMonitor monitor = new ServerMonitor();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly MenuItem trayToggle = new MenuItem();
    bool trayTipShown;
    Config config;
    string configError = "";
    DateTime configTime;
    int retries, ticks;
    // Restarting after sing-box stopped by itself: at most 3 times, counted anew after 10 good minutes.
    const int MaxCrashes = 3;
    int crashes;
    bool wasReady, warnedDead;
    DateTime restartBy = DateTime.MinValue; // set while waiting for the old network adapter to disappear

    public MainForm()
    {
        Font = new Font("Microsoft YaHei UI", 9f);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 546);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        ForeColor = Ink;
        using (Stream ico = GetType().Assembly.GetManifestResourceStream("app.ico")) Icon = new Icon(ico);

        status.SetBounds(20, 14, 320, 34);
        status.Font = new Font(Font.FontFamily, 16f, FontStyle.Bold);
        conns.SetBounds(21, 50, 356, 22);
        toggle.SetBounds(380, 18, 160, 48);
        toggle.Font = new Font(Font.FontFamily, 12f, FontStyle.Bold);
        toggle.FlatStyle = FlatStyle.Flat;
        toggle.FlatAppearance.BorderSize = 0;
        toggle.ForeColor = Color.White;
        toggle.Click += delegate { Toggle(); };
        hint.SetBounds(21, 78, 519, 40);

        string[] names = { "当前", "平均", "抖动", "最高", "丢包" };
        for (int i = 0; i < 5; i++)
        {
            var n = new Label { Text = names[i], ForeColor = Gray };
            n.SetBounds(21 + i * 104, 126, 100, 20);
            values[i] = new Label { Font = new Font(Font.FontFamily, 14f, FontStyle.Bold) };
            values[i].SetBounds(19 + i * 104, 146, 104, 30);
            Controls.Add(n);
            Controls.Add(values[i]);
        }

        server.SetBounds(21, 184, 420, 22);
        every.SetBounds(442, 180, 98, 26);
        every.DropDownStyle = ComboBoxStyle.DropDownList;
        every.SelectionChangeCommitted += delegate { SaveInterval(((Interval)every.SelectedItem).Seconds); };
        verdict.SetBounds(21, 216, 330, 22);
        min5.SetBounds(376, 213, 78, 26);
        min60.SetBounds(462, 213, 78, 26);
        min5.Text = "5 分钟";
        min60.Text = "1 小时";
        foreach (RadioButton r in new[] { min5, min60 })
        {
            r.Appearance = Appearance.Button;
            r.TextAlign = ContentAlignment.MiddleCenter;
            r.FlatStyle = FlatStyle.System;
        }
        min5.Checked = true;
        min5.CheckedChanged += delegate { chart.Minutes = min5.Checked ? 5 : 60; ShowStats(); };
        chart.SetBounds(14, 246, 532, 246);

        edit.SetBounds(20, 502, 100, 30);
        edit.Text = "修改配置";
        edit.FlatStyle = FlatStyle.System;
        edit.Click += delegate { if (File.Exists(Config.FilePath)) Process.Start("notepad.exe", "\"" + Config.FilePath + "\""); };
        log.SetBounds(128, 502, 100, 30);
        log.Text = "查看日志";
        log.FlatStyle = FlatStyle.System;
        log.Click += delegate
        {
            if (File.Exists(Config.LogPath)) Process.Start("notepad.exe", "\"" + Config.LogPath + "\"");
            else Hint("还没有日志，先启动一次。", false);
        };
        if (Config.Sealed)
        {
            // Someone else's copy: no settings to edit, and no SSH key to read the server's load with.
            edit.Visible = server.Visible = every.Visible = false;
            log.Left = edit.Left;
            verdict.Top -= 26; min5.Top -= 26; min60.Top -= 26;
            chart.SetBounds(chart.Left, chart.Top - 26, chart.Width, chart.Height + 26);
        }
        Controls.AddRange(new Control[] { status, conns, toggle, hint, server, every, verdict, min5, min60, chart, edit, log });
        ActiveControl = toggle;

        var open = new MenuItem("打开窗口", delegate { ShowWindow(); }) { DefaultItem = true };
        trayToggle.Click += delegate { Toggle(); if (hint.ForeColor == Red) ShowWindow(); };
        tray.ContextMenu = new ContextMenu(new[] { open, trayToggle, new MenuItem("-"), new MenuItem("退出", delegate { Close(); }) });
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        tray.BalloonTipClicked += delegate { ShowWindow(); };
        tray.Icon = new Icon(Icon, SystemInformation.SmallIconSize);
        tray.Visible = true;

        FormClosing += delegate { timer.Stop(); monitor.Stop(); tunnel.Stop(); };
        FormClosed += delegate { tray.Visible = false; tray.Dispose(); };
        LoadConfig();
        timer.Interval = 1000;
        timer.Tick += delegate { Tick(); };
        Tick();
        timer.Start();
    }

    // Minimizing hides the window; the tray icon stays and the tunnel keeps running.
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState != FormWindowState.Minimized || !Visible) return;
        Hide();
        if (trayTipShown) return;
        trayTipShown = true;
        tray.ShowBalloonTip(3000, "biubiu GPN 在后台运行", "点右下角的图标可以打开窗口。", ToolTipIcon.None);
    }

    public void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    bool Restarting { get { return restartBy != DateTime.MinValue; } }

    void Toggle()
    {
        bool stop = tunnel.Running || Restarting;
        retries = crashes = 0;
        restartBy = DateTime.MinValue;
        if (stop) StopGpn(); else StartGpn();
    }

    void Hint(string text, bool error) { hint.Text = text; hint.ForeColor = error ? Red : Gray; }

    void LoadConfig()
    {
        configTime = File.GetLastWriteTimeUtc(Config.FilePath);
        string before = config == null ? "" : config.Address;
        try { config = Config.Load(); configError = ""; }
        catch (Exception e) { config = null; configError = e.Message; }
        if (config == null || config.Address != before) chart.Samples.Clear();
        monitor.Watch(Config.Sealed ? null : config);
        ShowInterval();
        Text = "biubiu GPN" + (config == null ? "" : " · " + config.Name);
        Hint(configError, configError != "");
    }

    void StartGpn()
    {
        wasReady = warnedDead = false;
        LoadConfig();
        if (config == null) return;
        if (Tunnel.IsUp(config.TunIp)) { Hint("另一个 GPN 正在运行，请先把它关掉。", true); return; }
        try { tunnel.Start(config); Hint("", false); }
        catch (Exception e) { tunnel.Stop(); Hint("启动失败：" + e.Message, true); }
        ShowState();
    }

    void StopGpn() { tunnel.Stop(); Hint("", false); ShowState(); }

    bool ShowState()
    {
        bool on = tunnel.Running, ready = on && Tunnel.IsUp(config.TunIp);
        TunnelProbe.Result server = tunnel.Probe.State;
        bool dead = ready && server == TunnelProbe.Result.Failed, good = ready && server == TunnelProbe.Result.Ok;
        status.Text = Restarting ? "正在重新启动…" : !on ? "未启动" : !ready ? "正在启动…" : dead ? "连不上服务器" : good ? "运行中" : "正在连接服务器…";
        status.ForeColor = good ? Green : dead ? Red : Gray;
        toggle.Text = on || Restarting ? "停止" : "启动";
        toggle.BackColor = on || Restarting ? Red : Green;
        trayToggle.Text = toggle.Text;
        return ready;
    }

    void Tick()
    {
        SendPing();
        ShowStats();
        ShowServer();
        if (ticks++ % 2 != 0) return;

        // Pick up edits to config.ini by itself; a running tunnel keeps its old settings until restarted.
        bool edited = File.GetLastWriteTimeUtc(Config.FilePath) != configTime;
        if (edited && !tunnel.HasProcess) LoadConfig();

        if (tunnel.HasProcess && !tunnel.Running)
        {
            string e = tunnel.ExitError();
            bool longRun = wasReady && (DateTime.Now - tunnel.Started).TotalMinutes > 10;
            tunnel.Forget();
            // The adapter of the last run is still there, or another program just took the probe's port.
            if ((e.Contains("already exists") || e.Contains("bind:")) && retries < 3) { retries++; StartGpn(); return; }
            if (longRun) crashes = 0;
            if ((wasReady || crashes > 0) && crashes < MaxCrashes)
            {
                if (wasReady) { Tunnel.KeepLog(); retries = 0; }
                crashes++;
                restartBy = DateTime.Now.AddSeconds(20);
                Hint("GPN 意外停止了，正在自动重新启动…", true);
                if (!Visible) tray.ShowBalloonTip(5000, "biubiu GPN 正在重新启动", "刚才意外停止了。游戏断线的话，等恢复后再登录。", ToolTipIcon.Warning);
                ShowState();
                return;
            }
            Hint("GPN 意外停止了。" + (e == "" ? "请点“查看日志”。" : e), true);
            if (!Visible) tray.ShowBalloonTip(5000, "biubiu GPN 意外停止了", "游戏已经不走 GPN，点这里查看。", ToolTipIcon.Warning);
        }
        if (Restarting)
        {
            if (config != null && Tunnel.IsUp(config.TunIp) && DateTime.Now < restartBy) { ShowState(); return; }
            restartBy = DateTime.MinValue;
            StartGpn();
            return;
        }
        if (tunnel.Running && Tunnel.IsUp(config.TunIp))
        {
            wasReady = true;
            tunnel.Probe.Tick(PingsLost());
        }
        bool ready = ShowState(), dead = ready && tunnel.Probe.State == TunnelProbe.Result.Failed;
        if (!dead) warnedDead = false;
        else if (!warnedDead)
        {
            warnedDead = true;
            if (!Visible) tray.ShowBalloonTip(5000, "biubiu GPN 连不上服务器", DeadReason(), ToolTipIcon.Warning);
        }
        if (config == null) { conns.Text = ""; return; }

        var game = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections()
            .Where(c => c.State == TcpState.Established && config.IsGame(c.RemoteEndPoint.Address)).ToList();
        int via = game.Count(c => c.LocalEndPoint.Address.ToString() == config.TunIp), other = game.Count - via;
        conns.Text = "游戏连接：" + via + " 条走 GPN，" + other + " 条没走" +
            (monitor.GameMs >= 0 ? " · 服务器到游戏 " + monitor.GameMs.ToString("0.0") + " ms" : "");
        bool mud = Process.GetProcessesByName("mudfish").Length > 0;

        if (dead) Hint(DeadReason(), true);
        else if (ready)
            Hint(edited ? "配置已修改，停止再启动后生效。"
               : other > 0 ? "有游戏连接没走 GPN，请重新登录游戏。"
               : crashes > 0 && (DateTime.Now - tunnel.Started).TotalMinutes < 10 ? "刚才意外停止过，已自动重新启动。游戏断线的话请重新登录。"
               : mud ? "Mudfish 也开着，建议关掉再对比。"
               : "只有游戏走 GPN，其他网络不受影响。", false);
        else if (tunnel.Running)
        {
            if ((DateTime.Now - tunnel.Started).TotalSeconds > 30) Hint("启动太久了，请点“查看日志”。", true);
            else Hint(retries > 0 ? "上次的虚拟网卡没清干净，正在自动重试…" : "正在建立连接，最多约 30 秒。", false);
        }
        else if (hint.ForeColor != Red)
            Hint((via > 0 ? "另一个 GPN 正在运行，要用这个请先关掉它。" : other > 0 ? "游戏正在运行，点启动会让它断线。" : "")
               + (mud ? "Mudfish 正在运行，建议先关掉。" : ""), false);
    }

    bool PingsLost()
    {
        var last = chart.Samples.Where(x => x.Ms != Sample.Pending).Reverse().Take(3).ToList();
        return last.Count == 3 && last.All(x => x.Ms == Sample.Lost);
    }

    string DeadReason()
    {
        string e = tunnel.Probe.Error, fix = Config.Sealed ? "请重新拿一份 config.dat。" : "请再运行一次 new-server.bat。";
        if (e.Contains("authentication failed")) return "服务器不接受这个密码，" + fix;
        if (e.Contains("not yet valid") || e.Contains("expired")) return "证书的日期不对，请先同步 Windows 时间。";
        if (e.Contains("certificate") || e.Contains("x509")) return "证书跟服务器不配，" + fix;
        return PingsLost() ? "服务器没有回应。可能关机了，或你的网络断了。会一直自动重试。"
            : "ping 得到服务器，但 GPN 连不上。可能 sing-box 停了，或 UDP 被挡住。会一直自动重试。";
    }

    void SendPing()
    {
        chart.Samples.RemoveAll(x => (DateTime.Now - x.Time).TotalMinutes > 61);
        if (config == null) return;
        var sample = new Sample { Time = DateTime.Now };
        chart.Samples.Add(sample);
        var p = new Ping();
        p.PingCompleted += (s, e) =>
        {
            bool ok = e.Error == null && !e.Cancelled && e.Reply != null && e.Reply.Status == IPStatus.Success;
            sample.Ms = ok ? (int)e.Reply.RoundtripTime : Sample.Lost;
            p.Dispose();
        };
        try { p.SendAsync(config.Address, 1500, null); }
        catch (Exception) { sample.Ms = Sample.Lost; p.Dispose(); }
    }

    class Interval
    {
        public int Seconds;
        public override string ToString() { return "每 " + (Seconds % 60 == 0 ? Seconds / 60 + " 分钟" : Seconds + " 秒"); }
    }

    // The usual choices, plus whatever config.ini says.
    void ShowInterval()
    {
        every.Enabled = config != null;
        every.Items.Clear();
        if (config == null) return;
        foreach (int s in new[] { 10, 30, 60, 300, 600, config.LoadSeconds }.Distinct().OrderBy(x => x))
        {
            every.Items.Add(new Interval { Seconds = s });
            if (s == config.LoadSeconds) every.SelectedIndex = every.Items.Count - 1;
        }
    }

    // Takes effect at once. It has nothing to do with the tunnel, so it must not ask for a restart.
    void SaveInterval(int seconds)
    {
        if (config == null || seconds == config.LoadSeconds) return;
        bool edited = File.GetLastWriteTimeUtc(Config.FilePath) != configTime;
        config.LoadSeconds = seconds;
        monitor.Watch(config);
        try { Config.Save("load_seconds", seconds.ToString()); }
        catch (Exception e) { Hint("间隔没有保存：" + e.Message, true); return; }
        if (!edited) configTime = File.GetLastWriteTimeUtc(Config.FilePath);
    }

    void ShowServer()
    {
        bool warn;
        monitor.Tick();
        server.Text = monitor.Describe(out warn);
        server.ForeColor = warn ? Red : Ink;
    }

    void ShowStats()
    {
        DateTime from = DateTime.Now.AddMinutes(-chart.Minutes);
        var s = new PingStats(chart.Samples.Where(x => x.Time >= from).ToList());
        bool any = s.Max > 0;
        values[0].Text = s.Current >= 0 ? s.Current + " ms" : s.Current == Sample.Lost ? "丢包" : "–";
        values[1].Text = any ? s.Average + " ms" : "–";
        values[2].Text = any ? s.Jitter + " ms" : "–";
        values[3].Text = any ? s.Max + " ms" : "–";
        values[4].Text = s.Count > 0 ? s.LossPercent.ToString("0.#") + "%" : "–";
        verdict.Text = "到服务器的延迟（ms）：" + new[] { "测量中…", "● 稳定", "▲ 有些波动", "■ 不稳定" }[s.Level];
        chart.Invalidate();
        tray.Text = "biubiu GPN：" + status.Text + (s.Current >= 0 ? "，" + s.Current + " ms" : "");
    }
}
