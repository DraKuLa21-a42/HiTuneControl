using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
using HiTuneCtl;
using C = HiTuneCtl.Protocol.Cmd;

// Usage: HiTuneCtl.exe [name-filter]   (default "H6")
string filter = args.Length > 0 ? args[0] : "H6";

Console.WriteLine($"Looking for paired Bluetooth devices matching \"{filter}\"...");
var paired = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
foreach (var d in paired) Console.WriteLine($"  paired: {d.Name}");
var info = paired.FirstOrDefault(d => d.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));
if (info is null) { Console.WriteLine("Not found. Pair the earbuds in Windows first."); return 1; }

using var dev = await BluetoothDevice.FromIdAsync(info.Id);
Console.WriteLine($"Device: {dev.Name}  {dev.BluetoothAddress:X12}  status={dev.ConnectionStatus}");

// Diagnostics: list all RFCOMM services the buds expose.
var all = await dev.GetRfcommServicesAsync(BluetoothCacheMode.Uncached);
Console.WriteLine($"RFCOMM services ({all.Error}):");
foreach (var s in all.Services) Console.WriteLine($"  {s.ServiceId.Uuid}  -> {s.ConnectionServiceName}");

var res = await dev.GetRfcommServicesForIdAsync(RfcommServiceId.FromUuid(Protocol.ServiceUuid), BluetoothCacheMode.Uncached);
var svc = res.Services.FirstOrDefault();
if (svc is null)
{
    Console.WriteLine($"UGREEN service {Protocol.ServiceUuid} not found ({res.Error}). " +
                      "Make sure the buds are connected (audio) and try again.");
    return 2;
}

using var sock = new StreamSocket();
await sock.ConnectAsync(svc.ConnectionHostName, svc.ConnectionServiceName,
    SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication);
Console.WriteLine("Connected to control channel.\n");

var writer = new DataWriter(sock.OutputStream);
var cts = new CancellationTokenSource();
int lastAnc = 0xA0;

_ = Task.Run(async () =>
{
    var reader = new DataReader(sock.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
    try
    {
        while (!cts.IsCancellationRequested)
        {
            uint n = await reader.LoadAsync(512);
            if (n == 0) { Console.WriteLine("[link closed]"); break; }
            var buf = new byte[n];
            reader.ReadBytes(buf);
            foreach (var f in Protocol.Split(buf))
            {
                Console.WriteLine($"<< {Protocol.Hex(f)}");
                Console.WriteLine("   " + Protocol.Describe(f).Replace("\n", "\n   "));
                if (f.Length > 9 && f[0] == 0xDD && f[3] == C.DeviceInfo && f[4] != 0) lastAnc = f[9];
                if (f.Length > 6 && f[0] == 0xDD && f[3] == C.Anc && f[4] != 0) lastAnc = f[6];
            }
            Console.Write("> ");
        }
    }
    catch (Exception e) when (!cts.IsCancellationRequested) { Console.WriteLine($"[read error] {e.Message}"); }
});

async Task Send(byte cmd, params byte[] data)
{
    var p = Protocol.Build(cmd, data);
    Console.WriteLine($">> {Protocol.Hex(p)}");
    writer.WriteBytes(p);
    await writer.StoreAsync();
}

byte OnOff(string? s) => s?.ToLowerInvariant() switch
{
    "on" or "1" or "true" => 1,
    "off" or "0" or "false" => 0,
    _ => throw new ArgumentException("expected on/off"),
};

const string help = """
commands:
  info                         full state (battery, ANC, EQ, buttons...)
  fw | codec | phones          firmware version / active codec / connected phones
  anc off|on|transparent [deep|medium|light|auto]
  eq <0-7 | classic|jazz|electronic|pop|classical|rock|bass|treble>
  game on|off     spatial on|off     ldac on|off     dual on|off     wind on|off
  find left|right|stop
  buttons <8 codes>            L tap,dbl,triple,long R tap,dbl,triple,long
                               0 none 1 play/pause 2 vol+ 3 vol- 4 next 5 prev
                               6 assistant 7 game 8 noise-ctl 9 answer 11 spatial
  raw <cmd> [hex-data]         e.g. raw 4 00
  help | quit
""";
Console.WriteLine(help);
await Send(C.DeviceInfo, 0);

while (true)
{
    Console.Write("> ");
    var line = Console.ReadLine();
    if (line is null) break;
    var a = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (a.Length == 0) continue;
    try
    {
        switch (a[0].ToLowerInvariant())
        {
            case "quit" or "exit": cts.Cancel(); return 0;
            case "help": Console.WriteLine(help); break;
            case "info": await Send(C.DeviceInfo, 0); break;
            case "fw": await Send(C.FirmwareVersion, 0); break;
            case "codec": await Send(C.CodecInfo, 0); break;
            case "phones": await Send(C.ConnectedPhones, 0); break;
            case "anc":
            {
                int level = a.Length > 2 ? Protocol.AncLevels[a[2].ToLowerInvariant()] : (lastAnc >> 4) is >= 0xA and <= 0xD ? lastAnc >> 4 : 0xA;
                int mode = a[1].ToLowerInvariant() switch { "off" => 0, "on" => 1, "transparent" or "trans" => 2, _ => throw new ArgumentException("off|on|transparent") };
                await Send(C.Anc, (byte)((level << 4) | mode));
                break;
            }
            case "eq":
            {
                int i = int.TryParse(a[1], out var n) ? n : Array.IndexOf(Protocol.EqNames, a[1].ToLowerInvariant());
                if (i < 0 || i > 7) throw new ArgumentException("eq 0..7");
                await Send(C.Equalizer, (byte)i);
                break;
            }
            case "game": await Send(C.GameMode, OnOff(a.ElementAtOrDefault(1))); break;
            case "spatial": await Send(C.SpatialAudio, OnOff(a.ElementAtOrDefault(1))); break;
            case "ldac": await Send(C.HighQualityCodec, OnOff(a.ElementAtOrDefault(1))); break;
            case "dual": await Send(C.DualConnection, OnOff(a.ElementAtOrDefault(1))); break;
            case "wind": await Send(C.WindNoise, OnOff(a.ElementAtOrDefault(1))); break;
            case "find":
                switch (a.ElementAtOrDefault(1))
                {
                    case "left": await Send(C.FindEarbud, 1, 1); break;
                    case "right": await Send(C.FindEarbud, 1, 2); break;
                    default: await Send(C.FindEarbud, 0, 1); await Send(C.FindEarbud, 0, 2); break;
                }
                break;
            case "buttons":
                if (a.Length != 9) throw new ArgumentException("need 8 codes");
                await Send(C.Buttons, a.Skip(1).Select(x => byte.Parse(x)).ToArray());
                break;
            case "raw":
                await Send(byte.Parse(a[1]), a.Length > 2 ? Convert.FromHexString(string.Concat(a.Skip(2))) : Array.Empty<byte>());
                break;
            default: Console.WriteLine("unknown command, type help"); break;
        }
    }
    catch (Exception e) { Console.WriteLine($"error: {e.Message}"); }
}
return 0;
