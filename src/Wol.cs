namespace AIniceCtrl;

/// <summary>标准 WoL 魔术包：6 字节 0xFF + 16 次重复的 6 字节 MAC，共 102 字节。</summary>
public static class Wol
{
    public static bool TryParseMagic(byte[] data, int length, out string macColon, out string macPlain)
    {
        macColon = null;
        macPlain = null;

        if (data == null || length < 102) return false;

        for (int i = 0; i < 6; i++)
            if (data[i] != 0xFF) return false;

        var mac = new byte[6];
        Array.Copy(data, 6, mac, 0, 6);

        for (int rep = 1; rep < 16; rep++)
        {
            int off = 6 + rep * 6;
            for (int j = 0; j < 6; j++)
                if (data[off + j] != mac[j]) return false;
        }

        macPlain = Convert.ToHexString(mac);
        macColon = string.Join(":", mac.Select(b => b.ToString("X2")));
        return true;
    }

    public static bool TryParseMagic(byte[] data, out string macColon, out string macPlain)
        => TryParseMagic(data, data?.Length ?? 0, out macColon, out macPlain);

    public static byte[] BuildMagic(string mac)
    {
        if (!Config.TryNormalizeMac(mac, out string norm))
            throw new ArgumentException("MAC 格式无效: " + mac);

        var packet = new byte[102];
        for (int i = 0; i < 6; i++) packet[i] = 0xFF;

        var macBytes = new byte[6];
        for (int i = 0; i < 6; i++)
            macBytes[i] = Convert.ToByte(norm.Substring(i * 3, 2), 16);

        for (int rep = 0; rep < 16; rep++)
            Array.Copy(macBytes, 0, packet, 6 + rep * 6, 6);

        return packet;
    }
}