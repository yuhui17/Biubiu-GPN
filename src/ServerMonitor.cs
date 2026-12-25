using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

// Reads the server's CPU and memory use over one SSH connection that stays open. It changes nothing on the server.
class ServerMonitor
{
    class Load { public DateTime Time; public double Cpu, UsedMb, TotalMb, GameMs; public bool SingBox, First; }

    // Prints "LOAD cpu% usedMB totalMB sing-box gameMs" after 3 seconds and then once per interval; cpu% is the average since the last line.
    // gameMs is the delay between the server and the game, which Linux already measures on the game's own connections, so nothing
    // extra is sent. The plain "rtt" includes up to 40 ms of the game server's delayed replies, so the lowest of the last
    // 5 minutes (minrtt) is used, averaged over the connections that sent something in that time; -1 = none did.
    // The first second is skipped: logging in uses CPU by itself.
    // "read -t" is a sleep that ends at once when the connection closes, so nothing stays behind on the server.
    const string Script = @"export LC_ALL=C
cpu() { awk '/^cpu /{printf(""%.0f %.0f\n"", $2+$3+$4+$5+$6+$7+$8+$9, $5+$6); exit}' /proc/stat; }
pause() { read -r -t $1 _; [ $? -gt 128 ]; }
pause 1 || exit
read -r t1 d1 <<< ""$(cpu)""
n=2
while pause $n; do
  n=__SECONDS__
  read -r t2 d2 <<< ""$(cpu)""
  systemctl is-active -q sing-box && s=1 || s=0
  g=$(ss -tinH state established '( __NETS__ )' 2>/dev/null | awk '{m=l=""""; for(i=1;i<=NF;i++){if($i~/^minrtt:/)m=substr($i,8); if($i~/^lastsnd:/)l=substr($i,9)}
    if(m!="""" && l<300000){s+=m; c++}} END{printf(""%.1f"", c ? s/c : -1)}')
  awk -v g=""${g:--1}"" -v t=$((t2-t1)) -v d=$((d2-d1)) -v s=$s '/^MemTotal/{m=$2} /^MemAvailable/{a=$2}
    END{printf(""LOAD %.1f %.0f %.0f %d %s\n"", (t>0 ? (t-d)*100/t : 0), (m-a)/1024, m/1024, s, g)}' /proc/meminfo || exit
  t1=$t2; d1=$d2
done";

    string address, nets, status = "";
    int seconds = 60;
    Process proc;
    StringBuilder errors;
    volatile Load load;
    bool blocked; // retrying cannot help until the user does something
    DateTime next;

    // Also called when config.ini was edited or GPN is started, which is a good moment to try again.
    public void Watch(Config c)
    {
        string newAddress = c == null ? null : c.Address, newNets = c == null ? "" : string.Join(" or ", c.Networks.Select(n => "dst " + n));
        int newSeconds = c == null ? 60 : c.LoadSeconds;
        if (newAddress != address || newSeconds != seconds || newNets != nets) { Stop(); address = newAddress; seconds = newSeconds; nets = newNets; }
        if (proc != null) return;
        blocked = false;
        next = DateTime.MinValue;
        status = "正在读取…";
    }

    // Called every second by the window.
    public void Tick()
    {
        if (address == null) return;
        if (proc != null)
        {
            if (!proc.HasExited) return;
            proc.WaitForExit(); // the rest of the error text
            lock (errors) status = Explain(errors.ToString(), out blocked);
            Stop();
            next = DateTime.Now.AddSeconds(60);
        }
        if (blocked || DateTime.Now < next) return;
        try { Start(); }
        catch (Exception e) { Stop(); status = "读取失败：" + e.Message; next = DateTime.Now.AddSeconds(60); }
    }

    public static string Explain(string error, out bool blocked)
    {
        blocked = true;
        if (error.Contains("HOST IDENTIFICATION HAS CHANGED")) return "SSH 指纹跟以前不同，已停止读取（服务器重装过？）";
        if (error.Contains("Permission denied")) return "SSH 密钥没授权，请运行 new-server.bat";
        blocked = false;
        return "SSH 连不上，每分钟自动重试";
    }

    void Start()
    {
        string key = Path.Combine(Environment.GetEnvironmentVariable("USERPROFILE") ?? "", ".ssh", "gpn_ed25519");
        string ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        if (!File.Exists(ssh)) { status = "Windows 没有安装 OpenSSH 客户端"; blocked = true; return; }
        if (!File.Exists(key)) { status = "找不到 SSH 密钥，请运行 new-server.bat"; blocked = true; return; }

        // base64 keeps quotes and line ends intact on the way to the server
        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(Script.Replace("\r", "").Replace("__SECONDS__", seconds.ToString()).Replace("__NETS__", nets)));
        var p = new Process();
        p.StartInfo = new ProcessStartInfo(ssh, "-T -i \"" + key + "\" -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=20" +
            " -o ServerAliveCountMax=2 -o StrictHostKeyChecking=accept-new \"root@" + address + "\" \"bash -c \\\"$(echo " + b64 + " | base64 -d)\\\"\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        var err = new StringBuilder();
        p.OutputDataReceived += (s, e) => { if (p == proc) Read(e.Data); };
        p.ErrorDataReceived += (s, e) => { lock (err) if (e.Data != null && err.Length < 4000) err.AppendLine(e.Data); };
        p.Start();
        proc = p;
        errors = err;
        ChildJob.Add(p);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
    }

    void Read(string line)
    {
        string[] f = (line ?? "").Split(' ');
        double cpu, used, total, game;
        if (f.Length != 6 || f[0] != "LOAD" || !Number(f[1], out cpu) || !Number(f[2], out used) || !Number(f[3], out total) || total <= 0 || !Number(f[5], out game)) return;
        load = new Load { Time = DateTime.Now, Cpu = cpu, UsedMb = used, TotalMb = total, GameMs = game, SingBox = f[4] == "1", First = load == null };
    }

    static bool Number(string s, out double v) { return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v); }

    public void Stop()
    {
        Process p = proc;
        proc = null;
        load = null;
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(); } catch (Exception) { }
        p.Dispose();
    }

    // Delay from the server to the game in ms, or -1 if unknown.
    public double GameMs
    {
        get { Load l = load; return l == null || (DateTime.Now - l.Time).TotalSeconds > seconds + 15 ? -1 : l.GameMs; }
    }

    // What to show. warn: memory nearly full, CPU busy for a whole interval (the first reading is too short to tell), or sing-box not running.
    public string Describe(out bool warn)
    {
        warn = false;
        if (address == null) return "";
        Load l = load;
        if (l == null) return "服务器：" + status;
        if ((DateTime.Now - l.Time).TotalSeconds > seconds + 15) return "服务器：没有收到新数据…";
        double mem = l.UsedMb * 100 / l.TotalMb;
        bool hot = l.Cpu >= 90 && !l.First, full = mem >= 90;
        warn = hot || full || !l.SingBox;
        return "服务器：CPU " + l.Cpu.ToString("0.0") + "%   内存 " + mem.ToString("0") + "%（" + l.UsedMb + " / " + l.TotalMb + " MB）" +
            (!l.SingBox ? " ▲ sing-box 停了" : hot || full ? "  ▲ 负载过高" : "    " + l.Time.ToString("HH:mm:ss"));
    }
}
