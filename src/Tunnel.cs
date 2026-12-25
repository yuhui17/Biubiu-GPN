using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// Starts and stops sing-box.exe (see Core.cs).
class Tunnel
{
    Process proc;
    static volatile string fatal; // why sing-box could not start: it prints that, but does not write it to the log
    public DateTime Started;
    public readonly TunnelProbe Probe = new TunnelProbe();

    public bool HasProcess { get { return proc != null; } }
    public bool Running { get { return proc != null && !proc.HasExited; } }

    public static bool IsUp(string tunIp)
    {
        return NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
            n.GetIPProperties().UnicastAddresses.Any(a => a.Address.ToString() == tunIp));
    }

    public void Start(Config c)
    {
        string exe = Core.Prepare();
        int port = TunnelProbe.FreePort();
        if (File.Exists(Config.LogPath)) File.Delete(Config.LogPath);
        // sing-box inherits this flag; if it ignores Ctrl+C it can only be killed (see CtrlC below).
        SetConsoleCtrlHandler(IntPtr.Zero, false);
        // The configuration goes through stdin, so the password is kept only in config.ini or config.dat.
        proc = Process.Start(new ProcessStartInfo(exe, "run -c stdin")
        { WorkingDirectory = Config.Dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true });
        fatal = null;
        proc.ErrorDataReceived += (s, e) => { if (e.Data != null && e.Data.Contains("FATAL")) fatal = Clean(e.Data); };
        proc.BeginErrorReadLine();
        ChildJob.Add(proc);
        Started = DateTime.Now;
        byte[] json = new UTF8Encoding(false).GetBytes(c.ToSingBoxJson(port));
        proc.StandardInput.BaseStream.Write(json, 0, json.Length);
        proc.StandardInput.BaseStream.Flush();
        proc.StandardInput.Close();
        Probe.Start(port);
    }

    public void Forget() { proc = null; Probe.Stop(); }

    // The next start deletes the log, so keep the one that shows why it stopped.
    public static void KeepLog()
    {
        try { File.Copy(Config.LogPath, Path.Combine(Config.Dir, "gpn-crash.log"), true); } catch (Exception) { }
    }

    public void Stop()
    {
        try { if (Running) CtrlC(proc); } catch (Exception) { }
        Forget();
    }

    static string Clean(string line) { return Regex.Replace(line, "\x1b\\[[0-9;]*m", "").Trim(); }

    // Only after it stopped.
    public string ExitError()
    {
        proc.WaitForExit(); // the rest of what it printed
        return LastError();
    }

    public static string LastError()
    {
        if (fatal != null) return fatal;
        try
        {
            using (var s = new FileStream(Config.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (s.Length > 8192) s.Seek(-8192, SeekOrigin.End);
                string l = new StreamReader(s).ReadToEnd().Split('\n').LastOrDefault(x => x.Contains("ERROR") || x.Contains("FATAL"));
                return l == null ? "" : Clean(l);
            }
        }
        catch (Exception) { return ""; }
    }

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr h, bool add);
    [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint e, uint group);

    // Killing sing-box leaves a phantom network adapter that blocks the next start, so ask it to quit first.
    static void CtrlC(Process p)
    {
        FreeConsole();
        if (AttachConsole(p.Id))
        {
            SetConsoleCtrlHandler(IntPtr.Zero, true); // this program ignores the Ctrl+C
            GenerateConsoleCtrlEvent(0, 0);
            p.WaitForExit(6000);
            FreeConsole();
            SetConsoleCtrlHandler(IntPtr.Zero, false); // or the next sing-box would ignore it too
        }
        if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); }
    }
}

// Windows closes sing-box together with this program, even if it crashes.
static class ChildJob
{
    [StructLayout(LayoutKind.Sequential)]
    struct Basic { public long a, b; public uint Flags; public UIntPtr c, d; public uint e; public UIntPtr f; public uint g, h; }
    [StructLayout(LayoutKind.Sequential)]
    struct Io { public ulong a, b, c, d, e, f; }
    [StructLayout(LayoutKind.Sequential)]
    struct Extended { public Basic Basic; public Io Io; public UIntPtr a, b, c, d; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, ref Extended i, int l);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
    static IntPtr job = IntPtr.Zero;

    public static void Add(Process p)
    {
        if (job == IntPtr.Zero)
        {
            job = CreateJobObject(IntPtr.Zero, null);
            var x = new Extended();
            x.Basic.Flags = 0x2000; // KILL_ON_JOB_CLOSE
            SetInformationJobObject(job, 9, ref x, Marshal.SizeOf(typeof(Extended)));
        }
        AssignProcessToJobObject(job, p.Handle);
    }
}
