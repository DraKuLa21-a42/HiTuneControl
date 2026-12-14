namespace HiTuneCtl;

/// <summary>
/// UGREEN "Universal" earbuds protocol (protocol_type = 1), used by HiTune H6 Pro.
/// Transport: Bluetooth Classic RFCOMM, SDP service UUID 66666666-6666-6666-6666-666666666666.
///
/// App -> buds:  AA BB CC | cmd | len | data[len] | crc16 lo | crc16 hi
/// Buds -> app (reply):         DD EE FF | cmd | state | len | data[len] | crc16 (2)
/// Buds -> app (unsolicited):   85 86 87 | ?   | type  | value...
/// CRC16 = CRC-16/MODBUS (init 0xFFFF, poly 0xA001), over cmd..data, little-endian.
/// </summary>
public static class Protocol
{
    public static readonly Guid ServiceUuid = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public static readonly byte[] SofApp = { 0xAA, 0xBB, 0xCC };
    public static readonly byte[] SofReply = { 0xDD, 0xEE, 0xFF };
    public static readonly byte[] SofEvent = { 0x85, 0x86, 0x87 };
    public static readonly byte[] SofOther = { 0xFE, 0xDC, 0xBA };

    public static class Cmd
    {
        public const byte FirmwareVersion = 1;
        public const byte HeadphoneId = 2;
        public const byte HeadphoneColor = 3;
        public const byte DeviceInfo = 4;     // full state query, data = [0]
        public const byte Equalizer = 5;      // [preset 0..7]
        public const byte DualConnection = 6; // [0/1]
        public const byte FindEarbud = 7;     // [on/off, 1=left/2=right]
        public const byte GameMode = 8;       // [0/1]
        public const byte Anc = 9;            // [mode byte, see AncByte]
        public const byte Buttons = 10;       // [8 bytes: L tap,dbl,triple,long, R tap,dbl,triple,long]
        public const byte HighQualityCodec = 11; // LDAC [0/1]
        public const byte PromptLanguage = 12;
        public const byte ConnectedPhones = 13;  // [0]
        public const byte FactoryReset = 14;     // [0]  -- NOT exposed in CLI on purpose
        public const byte CodecInfo = 15;        // [0]
        public const byte InBox = 16;
        public const byte PromptVolume = 17;
        public const byte SpatialAudio = 18;     // [0/1]
        public const byte WindNoise = 23;        // [0/1]
    }

    public static readonly string[] EqNames =
        { "classic", "jazz", "electronic", "pop", "classical", "rock", "bass", "treble" };

    public static readonly Dictionary<int, string> ButtonActions = new()
    {
        [0] = "none", [1] = "play-pause", [2] = "volume-up", [3] = "volume-down",
        [4] = "next", [5] = "prev", [6] = "voice-assistant", [7] = "game-mode",
        [8] = "noise-control", [9] = "answer-hangup", [11] = "spatial-audio",
    };

    // ANC byte: low nibble = mode (0 off, 1 ANC, 2 transparency),
    //           high nibble = ANC level (A deep, B medium, C light, D auto; 0 = none)
    public static readonly Dictionary<string, int> AncLevels = new()
    {
        ["deep"] = 0xA, ["medium"] = 0xB, ["light"] = 0xC, ["auto"] = 0xD,
    };

    public static string DescribeAnc(int b)
    {
        string mode = (b & 0x0F) switch { 0 => "off", 1 => "ANC", 2 => "transparency", _ => $"?{b & 0x0F}" };
        string lvl = (b >> 4) switch { 0xA => "deep", 0xB => "medium", 0xC => "light", 0xD => "auto", 0 => "-", _ => $"?{b >> 4:X}" };
        return $"{mode} (level {lvl}, raw 0x{b:X2})";
    }

    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        int crc = 0xFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
        }
        return (ushort)crc;
    }

    public static byte[] Build(byte cmd, params byte[] data)
    {
        var p = new byte[3 + 2 + data.Length + 2];
        SofApp.CopyTo(p, 0);
        p[3] = cmd;
        p[4] = (byte)data.Length;
        data.CopyTo(p, 5);
        ushort crc = Crc16(p.AsSpan(3, 2 + data.Length));
        p[^2] = (byte)(crc & 0xFF);
        p[^1] = (byte)(crc >> 8);
        return p;
    }

    /// <summary>Splits a received chunk on known start-of-frame markers (same approach as the official app).</summary>
    public static List<byte[]> Split(byte[] buf)
    {
        var sofs = new[] { SofReply, SofEvent, SofOther };
        var starts = new List<int>();
        for (int i = 0; i + 3 <= buf.Length; i++)
            foreach (var s in sofs)
                if (buf[i] == s[0] && buf[i + 1] == s[1] && buf[i + 2] == s[2]) { starts.Add(i); i += 2; break; }

        var res = new List<byte[]>();
        if (starts.Count == 0) { res.Add(buf); return res; }
        for (int k = 0; k < starts.Count; k++)
        {
            int end = k + 1 < starts.Count ? starts[k + 1] : buf.Length;
            res.Add(buf[starts[k]..end]);
        }
        return res;
    }

    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    public static string Describe(byte[] f)
    {
        if (f.Length >= 6 && f[0] == 0xDD && f[1] == 0xEE && f[2] == 0xFF)
            return DescribeReply(f);
        if (f.Length >= 5 && f[0] == 0x85 && f[1] == 0x86 && f[2] == 0x87)
            return DescribeEvent(f);
        return "unknown frame";
    }

    static int At(byte[] f, int i, int def = -1) => i < f.Length ? f[i] : def;

    static string DescribeReply(byte[] f)
    {
        int cmd = f[3], state = f[4], len = f[5];
        string ok = state != 0 ? "ok" : "FAIL";
        switch (cmd)
        {
            case Cmd.DeviceInfo when state != 0:
                f = f[..Math.Min(f.Length, 6 + len)]; // drop CRC, ignore fields the firmware doesn't send
                var sb = new System.Text.StringBuilder("device info:\n");
                sb.AppendLine($"  battery L/R/case : {Bat(At(f, 6))} / {Bat(At(f, 7))} / {Bat(At(f, 8))}");
                sb.AppendLine($"  noise control    : {DescribeAnc(At(f, 9))}");
                int eq = At(f, 10);
                sb.AppendLine($"  EQ               : {eq} ({(eq >= 0 && eq < EqNames.Length ? EqNames[eq] : "?")})");
                sb.AppendLine($"  dual connection  : {At(f, 11)}");
                sb.AppendLine($"  game mode        : {At(f, 12)}");
                sb.AppendLine($"  LDAC / HQ codec  : {At(f, 13)}");
                sb.AppendLine($"  buttons L        : {Btn(At(f, 14))}, {Btn(At(f, 15))}, {Btn(At(f, 16))}, {Btn(At(f, 17))}  (tap, double, triple, long)");
                sb.AppendLine($"  buttons R        : {Btn(At(f, 18))}, {Btn(At(f, 19))}, {Btn(At(f, 20))}, {Btn(At(f, 21))}");
                sb.AppendLine($"  prompt type      : {At(f, 22)}");
                sb.AppendLine($"  prompt volume    : {At(f, 25)}");
                sb.AppendLine($"  spatial audio    : {At(f, 26)}");
                sb.AppendLine($"  wear detection   : {At(f, 27)}");
                if (At(f, 31) >= 0) sb.Append($"  wind noise       : {At(f, 31)}");
                return sb.ToString();
            case Cmd.FirmwareVersion when state != 0:
                return $"firmware: {At(f, 6)}.{At(f, 7)}.{At(f, 8)} / {At(f, 9)}.{At(f, 10)}.{At(f, 11)}";
            case Cmd.Anc:
                return $"ANC -> {ok}, now {DescribeAnc(At(f, 6))}";
            case Cmd.Equalizer:
                return $"EQ -> {ok}, now {At(f, 6)}";
            case Cmd.CodecInfo when state != 0:
                return $"codec: phone{At(f, 6)}={Codec(At(f, 7))}, phone{At(f, 8)}={Codec(At(f, 9))}";
            case Cmd.ConnectedPhones when state != 0:
                try
                {
                    var g = f.AsSpan(6, len).ToArray();
                    string name = System.Text.Encoding.UTF8.GetString(g, 2, g.Length - 8);
                    return $"connected phone #{g[1]} of {g[0]}: \"{name}\"";
                }
                catch { return $"connected phones (raw): {Hex(f)}"; }
            default:
                return $"reply cmd={cmd} {ok} data={Hex(f.AsSpan(6, Math.Min(len, Math.Max(0, f.Length - 6))).ToArray())}";
        }
    }

    static string DescribeEvent(byte[] f) => At(f, 4) switch
    {
        1 => $"event: battery L/R/case {Bat(At(f, 5))} / {Bat(At(f, 6))} / {Bat(At(f, 7))}",
        2 => $"event: noise control {DescribeAnc(At(f, 5))}",
        4 => $"event: game mode {At(f, 5)}",
        5 => $"event: EQ {At(f, 5)}",
        9 => $"event: finder L={At(f, 5)} R={At(f, 6)}",
        10 => $"event: spatial audio {At(f, 5)}",
        12 => $"event: dual connection {At(f, 5)}",
        _ => $"event type {At(f, 4)}: {Hex(f)}",
    };

    static string Bat(int v) => v is >= 0 and <= 100 ? $"{v}%" : "n/a";
    static string Btn(int v) => ButtonActions.TryGetValue(v, out var n) ? n : $"#{v}";
    static string Codec(int v) => v switch { 0 => "SBC", 2 => "AAC", 255 => "LDAC", _ => $"#{v}" };
}
