using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

// Reads config.ini. Nothing about the server or the game is hard-coded in the exe.
class Config
{
    public static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string FilePath = Path.Combine(Dir, "config.ini");
    public static readonly string LogPath = Path.Combine(Dir, "gpn.log");

    public string Name, Address, Password, CertPath, TunName, TunAddress;
    public int Port;
    public List<string> Networks;

    public string TunIp { get { return TunAddress.Split('/')[0]; } }

    public static Config Load()
    {
        if (!File.Exists(FilePath))
            throw new Exception("找不到 config.ini。请复制 config.example.ini 并改名。");

        var v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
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
        c.CertPath = Path.Combine(Dir, Get(v, "cert", "server.crt"));
        c.TunName = Get(v, "tun_name", "GPN");
        c.TunAddress = Get(v, "tun_address", "172.31.250.1/30");
        if (!int.TryParse(Get(v, "port", "24443"), out c.Port) || c.Port < 1 || c.Port > 65535)
            throw new Exception("config.ini：port 要填 1 到 65535 的数字。");
        c.Networks = Get(v, "networks", null).Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Contains("/") ? n : n + "/32").ToList();
        uint ip, mask;
        foreach (string n in c.Networks)
            if (!TryParseNet(n, out ip, out mask)) throw new Exception("config.ini：networks 里的 " + n + " 格式不对。\n例子：45.58.9.0/24");
        if (!TryParseNet(c.TunAddress, out ip, out mask)) throw new Exception("config.ini：tun_address 格式不对。");
        if (!File.Exists(c.CertPath)) throw new Exception("找不到服务器证书：" + Path.GetFileName(c.CertPath));
        return c;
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

    // The sing-box configuration. Only Networks enter the tunnel; DNS is left alone.
    public string ToSingBoxJson()
    {
        string nets = "[" + string.Join(", ", Networks.Select(Q)) + "]";
        return @"{
  ""log"": {""level"": ""info"", ""timestamp"": true, ""output"": " + Q(LogPath) + @"},
  ""inbounds"": [{
    ""type"": ""tun"", ""tag"": ""tun"", ""interface_name"": " + Q(TunName) + @", ""address"": [" + Q(TunAddress) + @"], ""mtu"": 1400,
    ""auto_route"": true, ""dns_mode"": ""disabled"", ""strict_route"": false, ""route_address"": " + nets + @", ""stack"": ""mixed""
  }],
  ""outbounds"": [
    {""type"": ""hysteria2"", ""tag"": ""gpn"", ""server"": " + Q(Address) + @", ""server_port"": " + Port + @", ""password"": " + Q(Password) + @",
     ""tls"": {""enabled"": true, ""server_name"": ""gpn.local"", ""certificate_path"": " + Q(CertPath) + @"}},
    {""type"": ""direct"", ""tag"": ""direct""}
  ],
  ""route"": {
    ""auto_detect_interface"": true,
    ""rules"": [{""ip_cidr"": " + nets + @", ""action"": ""route"", ""outbound"": ""gpn""}],
    ""final"": ""direct""
  }
}";
    }
}
