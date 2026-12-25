using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

// Reads config.ini, or the encrypted config.dat that other people get (see Vault.cs). Nothing about the server or the game is hard-coded in the exe.
class Config
{
    public static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Ini = Path.Combine(Dir, "config.ini"), Dat = Path.Combine(Dir, "config.dat");
    public static readonly bool Sealed = !File.Exists(Ini) && File.Exists(Dat);
    public static readonly string FilePath = Sealed ? Dat : Ini;
    public static readonly string LogPath = Path.Combine(Dir, "gpn.log");

    public const string ProbeTarget = "198.51.100.1"; // see TunnelProbe.cs

    public string Name, Address, Password, CertPem, TunName, TunAddress;
    public int Port, LoadSeconds;
    public List<string> Networks;

    public string TunIp { get { return TunAddress.Split('/')[0]; } }

    public static Config Load()
    {
        if (!File.Exists(FilePath))
            throw new Exception("找不到配置文件。请把 config.dat 或 config.ini 跟程序放在同一个文件夹，再重新打开。");

        var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in ReadText().Split('\n'))
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            if (line == "" || line[0] == '#' || line[0] == ';' || line[0] == '[' || eq < 1) continue;
            v[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
        }

        var c = new Config();
        c.Address = Get(v, "address", null);
        c.Password = Get(v, "password", null);
        c.Name = Get(v, "name", c.Address);
        c.TunName = Get(v, "tun_name", "GPN");
        c.TunAddress = Get(v, "tun_address", "172.31.250.1/30");
        if (!int.TryParse(Get(v, "port", "24443"), out c.Port) || c.Port < 1 || c.Port > 65535)
            throw new Exception("config.ini：port 要填 1 到 65535 的数字。");
        if (!int.TryParse(Get(v, "load_seconds", "60"), out c.LoadSeconds) || c.LoadSeconds < 10 || c.LoadSeconds > 3600)
            throw new Exception("config.ini：load_seconds 要填 10 到 3600 的数字（秒）。");
        c.Networks = Get(v, "networks", null).Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Contains("/") ? n : n + "/32").ToList();
        uint ip, mask;
        foreach (string n in c.Networks)
            if (!TryParseNet(n, out ip, out mask)) throw new Exception("config.ini：networks 里的 " + n + " 格式不对。\n例子：45.58.9.0/24");
        if (!TryParseNet(c.TunAddress, out ip, out mask)) throw new Exception("config.ini：tun_address 格式不对。");
        string cert = Get(v, "cert", "server.crt"), data = Get(v, "cert_data", "");
        if (data != "") c.CertPem = Encoding.ASCII.GetString(Convert.FromBase64String(data));
        else if (File.Exists(Path.Combine(Dir, cert))) c.CertPem = File.ReadAllText(Path.Combine(Dir, cert));
        else throw new Exception("找不到服务器证书：" + cert);
        return c;
    }

    static string ReadText()
    {
        if (!Sealed) return File.ReadAllText(FilePath, Encoding.UTF8);
        var key = new MemoryStream();
        using (Stream s = Core.Resource("secret.key")) s.CopyTo(key);
        byte[] plain = Vault.Open(File.ReadAllBytes(FilePath), key.ToArray());
        if (plain == null) throw new Exception("config.dat 打不开：文件损坏，或跟这个程序的版本不配。请重新拿一份。");
        return Encoding.UTF8.GetString(plain);
    }

    // Changes one setting and leaves the rest of the file as it is.
    public static void Save(string key, string value)
    {
        string text = File.ReadAllText(FilePath, Encoding.UTF8), line = key + " = " + value;
        var rx = new Regex("^[ \\t]*" + key + "[ \\t]*=[^\\r\\n]*", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        text = rx.IsMatch(text) ? rx.Replace(text, line) : text.TrimEnd() + "\r\n\r\n" + line + "\r\n";
        File.WriteAllText(FilePath, text, new UTF8Encoding(false));
    }

    static string Get(Dictionary<string, string> v, string key, string fallback)
    {
        string s;
        if (v.TryGetValue(key, out s) && s != "") return s;
        if (fallback == null) throw new Exception("config.ini：还没填 " + key + "。");
        return fallback;
    }

    static uint ToUInt(IPAddress a)
    {
        byte[] b = a.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    static bool TryParseNet(string s, out uint ip, out uint mask)
    {
        ip = mask = 0;
        string[] p = s.Split('/');
        IPAddress a; int bits;
        if (p.Length != 2 || p[0].Split('.').Length != 4 || !IPAddress.TryParse(p[0], out a) ||
            a.AddressFamily != AddressFamily.InterNetwork || !int.TryParse(p[1], out bits) || bits < 1 || bits > 32) return false;
        ip = ToUInt(a);
        mask = uint.MaxValue << (32 - bits);
        return true;
    }

    public bool IsGame(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        uint x = ToUInt(a), ip, mask;
        foreach (string n in Networks)
            if (TryParseNet(n, out ip, out mask) && (x & mask) == (ip & mask)) return true;
        return false;
    }

    static string Q(string s)
    {
        var b = new StringBuilder("\"");
        foreach (char ch in s)
        {
            if (ch == '"' || ch == '\\') b.Append('\\').Append(ch);
            else if (ch < 32) b.Append("\\u").Append(((int)ch).ToString("x4"));
            else b.Append(ch);
        }
        return b.Append('"').ToString();
    }

    // The sing-box configuration. Only Networks enter the tunnel; DNS is left alone. probePort: see TunnelProbe.cs.
    public string ToSingBoxJson(int probePort)
    {
        string nets = "[" + string.Join(", ", Networks.Select(Q)) + "]";
        return @"{
  ""log"": {""level"": ""info"", ""timestamp"": true, ""output"": " + Q(LogPath) + @"},
  ""inbounds"": [{
    ""type"": ""tun"", ""tag"": ""tun"", ""interface_name"": " + Q(TunName) + @", ""address"": [" + Q(TunAddress) + @"], ""mtu"": 1400,
    ""auto_route"": true, ""dns_mode"": ""disabled"", ""strict_route"": false, ""route_address"": " + nets + @", ""stack"": ""mixed""
  }, {""type"": ""socks"", ""tag"": ""probe"", ""listen"": ""127.0.0.1"", ""listen_port"": " + probePort + @"}],
  ""outbounds"": [
    {""type"": ""hysteria2"", ""tag"": ""gpn"", ""server"": " + Q(Address) + @", ""server_port"": " + Port + @", ""password"": " + Q(Password) + @",
     ""tls"": {""enabled"": true, ""server_name"": ""gpn.local"", ""certificate"": " + Q(CertPem) + @"}},
    {""type"": ""direct"", ""tag"": ""direct""}
  ],
  ""route"": {
    ""auto_detect_interface"": true,
    ""rules"": [{""inbound"": [""probe""], ""ip_cidr"": [""" + ProbeTarget + @"/32""], ""action"": ""route"", ""outbound"": ""gpn""},
      {""inbound"": [""probe""], ""action"": ""reject""},
      {""ip_cidr"": " + nets + @", ""action"": ""route"", ""outbound"": ""gpn""}],
    ""final"": ""direct""
  }
}";
    }
}
