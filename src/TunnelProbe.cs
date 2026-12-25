using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

// Checks that the server really answers through the tunnel; the network adapter alone is also up when the server is off.
// sing-box listens on a local port (see Config.ToSingBoxJson) and passes one tiny connection to the server, which rejects it.
// That rejection is the answer we want. The address is reserved for documentation, so nothing ever reaches the game.
class TunnelProbe
{
    const int Timeout = 8000, GoodSeconds = 60, BadSeconds = 5;

    public enum Result { Unknown, Ok, Failed }

    // One per start of the tunnel, so a late answer cannot be mistaken for one about the next start.
    class Run { public int Port, Misses; public volatile bool Busy; public volatile string Error; public volatile Result State; public DateTime Next; }
    Run run;

    public Result State { get { return run == null ? Result.Unknown : run.State; } }
    public string Error { get { return run == null ? "" : run.Error ?? ""; } } // sing-box's own words, may be empty

    public static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; } finally { l.Stop(); }
    }

    public void Start(int port) { run = new Run { Port = port }; }
    public void Stop() { run = null; }

    // Called while the adapter is up. suspicious: pings are being lost, so do not wait for the next regular check.
    public void Tick(bool suspicious)
    {
        Run r = run;
        if (r == null || r.Busy || (DateTime.Now < r.Next && !(suspicious && r.State == Result.Ok && r.Next > DateTime.Now.AddSeconds(BadSeconds)))) return;
        r.Busy = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool refused = false, ok = false;
            try { ok = Ask(r.Port, out refused); } catch (Exception) { }
            if (ok) { r.Misses = 0; r.Error = ""; r.State = Result.Ok; }
            else
            {
                r.Misses++;
                // One unanswered check can be ordinary packet loss; a refusal (such as a wrong password) is certain.
                if (refused || r.Misses >= 2) { r.Error = refused ? Tunnel.LastError() : ""; r.State = Result.Failed; }
            }
            r.Next = DateTime.Now.AddSeconds(ok ? GoodSeconds : BadSeconds);
            r.Busy = false;
        });
    }

    // Speaks SOCKS5. sing-box confirms once it is connected to the server, and closes when the server has rejected the address.
    static bool Ask(int port, out bool refused)
    {
        refused = false;
        using (var c = new TcpClient())
        {
            c.ReceiveTimeout = c.SendTimeout = Timeout;
            c.Connect(IPAddress.Loopback, port);
            NetworkStream s = c.GetStream();
            s.Write(new byte[] { 5, 1, 0 }, 0, 3);
            Read(s, 2);
            byte[] ip = IPAddress.Parse(Config.ProbeTarget).GetAddressBytes();
            s.Write(new byte[] { 5, 1, 0, 1, ip[0], ip[1], ip[2], ip[3], 0, 1 }, 0, 10);
            if (Read(s, 10)[1] != 0) { refused = true; return false; }
            try
            {
                s.WriteByte(0);
                s.ReadByte();
                return true;
            }
            catch (System.IO.IOException e)
            {
                var x = e.InnerException as SocketException;
                return x != null && x.SocketErrorCode != SocketError.TimedOut; // closed abruptly is an answer too, silence is not
            }
        }
    }

    static byte[] Read(NetworkStream s, int count)
    {
        var b = new byte[count];
        for (int n = 0, got; n < count; n += got)
            if ((got = s.Read(b, n, count - n)) == 0) throw new System.IO.EndOfStreamException();
        return b;
    }
}
