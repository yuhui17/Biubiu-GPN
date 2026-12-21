using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

class Person
{
    public string Name;
    public bool Removed, Shared;
    public int Connections, Days, Ips;
    public DateTime? Last;
    public bool IsMe { get { return Name == "me"; } }
}

class Usage
{
    public bool OnlineKnown;
    public int Spare; // accounts that can be handed out without restarting sing-box
    public List<Person> People = new List<Person>();
    public int Online { get { return People.Count(p => p.Connections > 0); } }
    public Person Find(string name) { return People.FirstOrDefault(p => !p.Removed && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)); }
}

// Talks to server\gpn-users.py over SSH. Every call blocks, so use it from a worker thread.
static class Server
{
    static Dictionary<string, object> Call(string args)
    {
        string key = Path.Combine(Environment.GetEnvironmentVariable("USERPROFILE") ?? "", ".ssh", "gpn_ed25519");
        string ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        if (!File.Exists(ssh)) throw new Exception("Windows 没有安装 OpenSSH 客户端。");
        if (!File.Exists(key)) throw new Exception("找不到 SSH 密钥，请先运行 new-server.bat。");
        var info = new ProcessStartInfo(ssh, "-n -T -i \"" + key + "\" -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=10 -o ServerAliveCountMax=3" +
            " -o StrictHostKeyChecking=accept-new \"root@" + Config.Load().Address + "\" \"python3 /root/gpn-users.py " + args + "\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var p = new Process { StartInfo = info })
        {
            var error = new StringBuilder();
            p.ErrorDataReceived += (s, e) => { lock (error) error.AppendLine(e.Data); };
            p.Start();
            p.BeginErrorReadLine();
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception(Explain(error.ToString().Trim()));
            return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(output.Trim().Split('\n').Last());
        }
    }

    public static string Explain(string error)
    {
        if (error.Contains("HOST IDENTIFICATION HAS CHANGED")) return "SSH 指纹跟以前不同，已停止连接（服务器重装过？）";
        if (error.Contains("Permission denied")) return "SSH 密钥没授权，请运行 new-server.bat。";
        if (error.Contains("gpn-users.py") && error.Contains("No such file")) return "服务器还没更新，请先运行一次 new-server.bat。";
        if (error.Contains("connect to host") || error.Contains("timed out")) return "连不上服务器，请看 VPS 有没有开机。";
        return "服务器没有完成：" + error.Split('\n').Last().Trim();
    }

    static string B64(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); }

    public static Usage GetUsage()
    {
        var r = Call("usage " + (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalSeconds);
        var u = new Usage { OnlineKnown = (bool)r["online_known"], Spare = Convert.ToInt32(r["spare"]) };
        foreach (Dictionary<string, object> p in (System.Collections.IEnumerable)r["users"])
        {
            long last = Convert.ToInt64(p["last"]);
            u.People.Add(new Person
            {
                Name = (string)p["name"], Removed = (bool)p["removed"], Shared = (bool)p["shared"],
                Connections = Convert.ToInt32(p["connections"]), Days = Convert.ToInt32(p["days"]), Ips = Convert.ToInt32(p["ips"]),
                Last = last == 0 ? (DateTime?)null : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(last).ToLocalTime()
            });
        }
        return u;
    }

    // Returns the person's password; someone already on the list keeps the old one.
    public static string Add(string name) { return (string)Call("add " + B64(name))["password"]; }
    public static void Remove(string name) { Call("remove " + B64(name)); }
    // Also takes the name off the list.
    public static void Forget(string name) { Call("forget " + B64(name)); }
}

// Makes users\name\ (the program plus an encrypted config.dat) and users\name.zip.
static class Package
{
    static readonly string App = Path.Combine(Config.Dir, "biubiu-gpn.exe");
    public static readonly string Folder = Path.Combine(Config.Dir, "users");

    public static void CheckApp()
    {
        if (!File.Exists(App)) throw new Exception("找不到 biubiu-gpn.exe，它要跟这个程序放在同一个文件夹。");
        if (new FileInfo(App).Length < 5000000) throw new Exception("biubiu-gpn.exe 是旧版，请先运行 src\\build.bat。");
    }

    public static string ZipPath(string name) { return Path.Combine(Folder, name + ".zip"); }

    // Deletes only what Make created.
    public static void Delete(string name)
    {
        string dir = Path.Combine(Folder, name);
        File.Delete(ZipPath(name));
        if (!Directory.Exists(dir)) return;
        foreach (string f in new[] { "biubiu-gpn.exe", "config.dat" }) File.Delete(Path.Combine(dir, f));
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }

    public static string Make(string name, string password)
    {
        CheckApp();
        Config c = Config.Load();
        string text = string.Join("\n", "name = " + c.Name, "address = " + c.Address, "port = " + c.Port, "password = " + password,
            "networks = " + string.Join(", ", c.Networks), "tun_name = " + c.TunName, "tun_address = " + c.TunAddress,
            "cert_data = " + Convert.ToBase64String(Encoding.ASCII.GetBytes(c.CertPem)));
        var key = new MemoryStream();
        using (Stream s = Core.Resource("secret.key")) s.CopyTo(key);
        string dir = Path.Combine(Folder, name), zip = ZipPath(name);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "config.dat"), Vault.Seal(Encoding.UTF8.GetBytes(text), key.ToArray()));
        File.Copy(App, Path.Combine(dir, "biubiu-gpn.exe"), true);
        File.Delete(zip);
        using (ZipArchive z = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (string f in new[] { "biubiu-gpn.exe", "config.dat" }) z.CreateEntryFromFile(Path.Combine(dir, f), f, CompressionLevel.Fastest);
        return zip;
    }
}
