using System;
using System.Collections.Generic;

namespace HiTuneControl;

/// <summary>
/// UGREEN "Universal" earbuds protocol (protocol_type = 1), HiTune H6 Pro.
/// RFCOMM service 66666666-6666-6666-6666-666666666666.
/// App -> buds:   AA BB CC | cmd | len | data | crc16 (LE, MODBUS over cmd..data)
/// Reply:         DD EE FF | cmd | ok  | len | data | crc16
/// Event:         85 86 87 | len | type | values...
/// See PROTOCOL.md.
/// </summary>
public static class Protocol
{
    public static readonly Guid ServiceUuid = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public static class Cmd
    {
        public const byte FirmwareVersion = 1;
        public const byte DeviceInfo = 4;
        public const byte Equalizer = 5;
        public const byte DualConnection = 6;
        public const byte FindEarbud = 7;
        public const byte GameMode = 8;
        public const byte Anc = 9;
        public const byte Buttons = 10;
        public const byte Ldac = 11;
        public const byte PromptLanguage = 12;
        public const byte ConnectedPhones = 13;
        public const byte CodecInfo = 15;
        public const byte PromptVolume = 17;
        public const byte SpatialAudio = 18;
        public const byte WearDetection = 19;
    }

    static readonly byte[][] Sofs =
    {
        new byte[] { 0xDD, 0xEE, 0xFF },
        new byte[] { 0x85, 0x86, 0x87 },
        new byte[] { 0xFE, 0xDC, 0xBA },
    };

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
        p[0] = 0xAA; p[1] = 0xBB; p[2] = 0xCC;
        p[3] = cmd;
        p[4] = (byte)data.Length;
        data.CopyTo(p, 5);
        ushort crc = Crc16(p.AsSpan(3, 2 + data.Length));
        p[p.Length - 2] = (byte)(crc & 0xFF);
        p[p.Length - 1] = (byte)(crc >> 8);
        return p;
    }

    /// <summary>Splits a received chunk on start-of-frame markers, the same way the official app does.</summary>
    public static List<byte[]> Split(byte[] buf)
    {
        var starts = new List<int>();
        for (int i = 0; i + 3 <= buf.Length; i++)
        {
            foreach (var s in Sofs)
            {
                if (buf[i] == s[0] && buf[i + 1] == s[1] && buf[i + 2] == s[2])
                {
                    starts.Add(i);
                    i += 2;
                    break;
                }
            }
        }

        var res = new List<byte[]>();
        for (int k = 0; k < starts.Count; k++)
        {
            int end = k + 1 < starts.Count ? starts[k + 1] : buf.Length;
            res.Add(buf[starts[k]..end]);
        }
        return res;
    }

    public static bool IsReply(byte[] f) => f.Length >= 6 && f[0] == 0xDD && f[1] == 0xEE && f[2] == 0xFF;
    public static bool IsEvent(byte[] f) => f.Length >= 5 && f[0] == 0x85 && f[1] == 0x86 && f[2] == 0x87;

    public static string CodecName(int v) => v switch
    {
        0 => "SBC",
        2 => "AAC",
        255 => "LDAC",
        _ => "—",
    };
}
