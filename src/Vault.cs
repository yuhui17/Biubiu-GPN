using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

// Encrypts config.dat: AES-256, then HMAC-SHA256 so a changed file is refused. Also compiled by server\make-config.ps1.
// The key is inside the exe, so this hides the settings from ordinary users, not from someone who takes the exe apart.
public static class Vault
{
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("BBG1");

    static byte[] Derive(byte[] key, string use) { using (var h = new HMACSHA256(key)) return h.ComputeHash(Encoding.ASCII.GetBytes(use)); }

    static byte[] Aes256(byte[] key, byte[] iv, byte[] data, int offset, int count, bool encrypt)
    {
        using (var aes = Aes.Create())
        {
            aes.Key = Derive(key, "encrypt"); // 32 bytes; CBC and PKCS7 are the defaults
            aes.IV = iv;
            using (var t = encrypt ? aes.CreateEncryptor() : aes.CreateDecryptor()) return t.TransformFinalBlock(data, offset, count);
        }
    }

    // Layout: magic (4), IV (16), encrypted data, HMAC (32) of everything before it.
    public static byte[] Seal(byte[] plain, byte[] key)
    {
        var iv = new byte[16];
        using (var r = RandomNumberGenerator.Create()) r.GetBytes(iv);
        byte[] body = Aes256(key, iv, plain, 0, plain.Length, true);
        using (var m = new MemoryStream())
        {
            m.Write(Magic, 0, 4);
            m.Write(iv, 0, 16);
            m.Write(body, 0, body.Length);
            using (var h = new HMACSHA256(Derive(key, "sign")))
            {
                byte[] mac = h.ComputeHash(m.ToArray());
                m.Write(mac, 0, 32);
            }
            return m.ToArray();
        }
    }

    // Returns null when the file is damaged, changed, or made with another key.
    public static byte[] Open(byte[] data, byte[] key)
    {
        int end = data.Length - 32, diff = 0;
        if (end < 36) return null;
        for (int i = 0; i < 4; i++) diff |= data[i] ^ Magic[i];
        using (var h = new HMACSHA256(Derive(key, "sign")))
        {
            byte[] mac = h.ComputeHash(data, 0, end);
            for (int i = 0; i < 32; i++) diff |= mac[i] ^ data[end + i];
        }
        if (diff != 0) return null;
        var iv = new byte[16];
        Array.Copy(data, 4, iv, 0, 16);
        return Aes256(key, iv, data, 20, end - 20, false);
    }
}
