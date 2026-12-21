using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

// sing-box is packed inside the exe, but Windows can only run it from a real file. src\pack.ps1 prepares the resources.
static class Core
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "biubiu-gpn");

    public static Stream Resource(string name) { return typeof(Core).Assembly.GetManifestResourceStream(name); }

    // Unpacks what is missing or changed and returns the path of sing-box.exe.
    public static string Prepare()
    {
        string[][] files;
        using (var r = new StreamReader(Resource("core.txt")))
            files = r.ReadToEnd().Split('\n').Select(l => l.Trim().Split(' ')).Where(f => f.Length == 2).ToArray(); // "sha256 name"
        Protect();
        // A new version gets its own folder, so it never collides with one that is still running.
        string dir = Path.Combine(Root, "core-" + files[0][0].Substring(0, 12));
        Directory.CreateDirectory(dir);
        foreach (string[] f in files)
        {
            string path = Path.Combine(dir, f[1]), temp = path + ".new";
            if (File.Exists(path) && Hash(path) == f[0]) continue;
            using (Stream packed = Resource(f[1] + ".gz"))
            using (var unzip = new GZipStream(packed, CompressionMode.Decompress))
            using (Stream to = File.Create(temp)) unzip.CopyTo(to);
            if (Hash(temp) != f[0]) throw new Exception("程序文件损坏，请重新下载。");
            File.Delete(path);
            File.Move(temp, path);
        }
        return Path.Combine(dir, files[0][1]);
    }

    static string Hash(string path)
    {
        using (var sha = new SHA256CryptoServiceProvider()) using (Stream s = File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
    }

    // sing-box runs as administrator, so ordinary programs must not be able to replace it.
    static void Protect()
    {
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) { Directory.CreateDirectory(Root); return; }
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        if (Directory.Exists(Root))
        {
            if (admins.Equals(Directory.GetAccessControl(Root, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)))) return;
            Directory.Delete(Root, true); // made by something else
        }
        var s = new DirectorySecurity();
        s.SetOwner(admins);
        s.SetAccessRuleProtection(true, false);
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        s.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        Directory.CreateDirectory(Root, s);
    }
}
