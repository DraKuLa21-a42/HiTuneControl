using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
using C = HiTuneControl.Protocol.Cmd;

namespace HiTuneControl;

public enum LinkStatus { Searching, NotConnected, Connecting, Connected }

public sealed class EarbudsState
{
    public bool HasInfo;
    public int BatteryLeft = -1, BatteryRight = -1, BatteryCase = -1;
    public int Anc = -1;          // low nibble: 0 off / 1 ANC / 2 transparency; high nibble: A..D level
    public int Eq = -1;
    public bool Dual, Game, Ldac, Spatial;
    public int Wear = -1;         // 0 off, 1 pause+play, 2 pause only
    public byte[] Buttons = new byte[8];
    public int PromptType = -1;   // 0 English, 1 Chinese, 2 tones
    public int PromptVolume = -1; // 0..15
    public string? Firmware;
    public string? Codec;
    public string? Phone1, Phone2;
    public bool FindLeft, FindRight;
}

/// <summary>
/// Keeps an RFCOMM control link to the earbuds, reconnects automatically, parses replies/events into <see cref="State"/>.
/// All public members must be used from the UI thread (continuations resume on the captured WPF context).
/// </summary>
public sealed class EarbudsClient
{
    readonly string _nameFilter;
    readonly SemaphoreSlim _writeLock = new(1, 1);
    readonly SemaphoreSlim _wake = new(0, 1000);

    BluetoothDevice? _dev;
    StreamSocket? _sock;
    DataWriter? _writer;

    public EarbudsState State { get; } = new();
    public LinkStatus Status { get; private set; } = LinkStatus.Searching;
    public string? DeviceName { get; private set; }

    /// <summary>Raised on the UI thread after any state or status change.</summary>
    public event Action? Changed;

    public EarbudsClient(string nameFilter) => _nameFilter = nameFilter;

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ConnectAndReadAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                System.Diagnostics.Debug.WriteLine("[HiTune] " + ex);
            }
            catch
            {
                break;
            }

            Cleanup();

            try
            {
                await _wake.WaitAsync(TimeSpan.FromSeconds(5), ct);
                while (_wake.CurrentCount > 0) _wake.Wait(0);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        Cleanup();
    }

    async Task ConnectAndReadAsync(CancellationToken ct)
    {
        if (_dev == null)
        {
            SetStatus(LinkStatus.Searching);
            var list = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            var info = list.FirstOrDefault(d => d.Name.Contains(_nameFilter, StringComparison.OrdinalIgnoreCase));
            if (info == null) return;

            _dev = await BluetoothDevice.FromIdAsync(info.Id);
            if (_dev == null) return;
            DeviceName = _dev.Name;
            _dev.ConnectionStatusChanged += (_, _) => _wake.Release();
        }

        if (_dev.ConnectionStatus != BluetoothConnectionStatus.Connected)
        {
            SetStatus(LinkStatus.NotConnected);
            return;
        }

        SetStatus(LinkStatus.Connecting);
        var res = await _dev.GetRfcommServicesForIdAsync(
            RfcommServiceId.FromUuid(Protocol.ServiceUuid), BluetoothCacheMode.Uncached);
        var svc = res.Services.FirstOrDefault();
        if (svc == null)
        {
            SetStatus(LinkStatus.NotConnected);
            return;
        }

        var sock = new StreamSocket();
        await sock.ConnectAsync(svc.ConnectionHostName, svc.ConnectionServiceName,
            SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication);
        _sock = sock;
        _writer = new DataWriter(sock.OutputStream);
        SetStatus(LinkStatus.Connected);

        _ = RequestRefreshAsync();

        var reader = new DataReader(sock.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
        using var reg = ct.Register(() => { try { sock.Dispose(); } catch { } });
        while (!ct.IsCancellationRequested)
        {
            uint n = await reader.LoadAsync(1024);
            if (n == 0) break;
            var buf = new byte[n];
            reader.ReadBytes(buf);
            HandleChunk(buf);
        }
    }

    void Cleanup()
    {
        try { _sock?.Dispose(); } catch { }
        _sock = null;
        _writer = null;
        State.HasInfo = false;
        State.FindLeft = State.FindRight = false;
        if (Status == LinkStatus.Connected || Status == LinkStatus.Connecting)
            SetStatus(LinkStatus.NotConnected);
    }

    void SetStatus(LinkStatus s)
    {
        Status = s;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- sending

    public async Task SendAsync(byte cmd, params byte[] data)
    {
        var w = _writer;
        if (w == null) return;
        var p = Protocol.Build(cmd, data);
        await _writeLock.WaitAsync();
        try
        {
            w.WriteBytes(p);
            await w.StoreAsync();
            await Task.Delay(80); // give the firmware a moment between commands
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[HiTune] write failed: " + ex.Message);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task RequestRefreshAsync()
    {
        await SendAsync(C.DeviceInfo, 0);
        await SendAsync(C.FirmwareVersion, 0);
        await SendAsync(C.CodecInfo, 0);
        await SendAsync(C.ConnectedPhones, 0);
    }

    // Optimistic setters: update local state immediately, the reply/event confirms or corrects it.

    public void SetAnc(int raw)
    {
        State.Anc = raw;
        Changed?.Invoke();
        _ = SendAsync(C.Anc, (byte)raw);
    }

    public void SetEq(int preset)
    {
        State.Eq = preset;
        Changed?.Invoke();
        _ = SendAsync(C.Equalizer, (byte)preset);
    }

    public void SetGame(bool on) { State.Game = on; Changed?.Invoke(); _ = SendAsync(C.GameMode, B(on)); }
    public void SetLdac(bool on) { State.Ldac = on; Changed?.Invoke(); _ = SendAsync(C.Ldac, B(on)); }
    public void SetSpatial(bool on) { State.Spatial = on; Changed?.Invoke(); _ = SendAsync(C.SpatialAudio, B(on)); }
    public void SetDual(bool on) { State.Dual = on; Changed?.Invoke(); _ = SendAsync(C.DualConnection, B(on)); }
    public void SetWear(int mode) { State.Wear = mode; Changed?.Invoke(); _ = SendAsync(C.WearDetection, (byte)mode); }
    public void SetPromptType(int t) { State.PromptType = t; Changed?.Invoke(); _ = SendAsync(C.PromptLanguage, (byte)t); }
    public void SetPromptVolume(int v) { State.PromptVolume = v; Changed?.Invoke(); _ = SendAsync(C.PromptVolume, (byte)v); }

    public void SetButton(int index, int action)
    {
        State.Buttons[index] = (byte)action;
        Changed?.Invoke();
        _ = SendAsync(C.Buttons, (byte[])State.Buttons.Clone());
    }

    public void Find(bool left, bool on)
    {
        if (left) State.FindLeft = on; else State.FindRight = on;
        Changed?.Invoke();
        _ = SendAsync(C.FindEarbud, B(on), (byte)(left ? 1 : 2));
    }

    static byte B(bool v) => v ? (byte)1 : (byte)0;

    // ---------------------------------------------------------------- receiving

    void HandleChunk(byte[] buf)
    {
        bool changed = false;
        foreach (var f in Protocol.Split(buf))
        {
            try
            {
                if (Protocol.IsReply(f)) changed |= ApplyReply(f);
                else if (Protocol.IsEvent(f)) changed |= ApplyEvent(f);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[HiTune] parse error: " + ex.Message);
            }
        }
        if (changed) Changed?.Invoke();
    }

    bool ApplyReply(byte[] f)
    {
        int cmd = f[3], ok = f[4], len = f[5];
        int end = Math.Min(f.Length, 6 + len);
        int V(int i) => i < end ? f[i] : -1;

        if (ok == 0)
        {
            // Command rejected: re-read the real state so the UI doesn't lie.
            if (cmd != C.DeviceInfo) _ = SendAsync(C.DeviceInfo, 0);
            return false;
        }

        var s = State;
        switch (cmd)
        {
            case C.DeviceInfo:
                s.BatteryLeft = V(6);
                s.BatteryRight = V(7);
                s.BatteryCase = V(8);
                s.Anc = V(9);
                s.Eq = V(10);
                s.Dual = V(11) == 1;
                s.Game = V(12) == 1;
                s.Ldac = V(13) == 1;
                for (int i = 0; i < 8; i++) s.Buttons[i] = (byte)Math.Max(0, V(14 + i));
                s.PromptType = V(22);
                s.PromptVolume = V(25);
                s.Spatial = V(26) == 1;
                s.Wear = V(27);
                s.HasInfo = true;
                return true;
            case C.Anc: s.Anc = V(6); return true;
            case C.Equalizer: s.Eq = V(6); return true;
            case C.GameMode: s.Game = V(6) == 1; return true;
            case C.DualConnection: if (len > 0) s.Dual = V(6) == 1; return true;
            case C.Ldac: s.Ldac = V(6) == 1; return true;
            case C.SpatialAudio: s.Spatial = V(6) == 1; return true;
            case C.WearDetection: if (len > 0) s.Wear = V(6); return true;
            case C.PromptLanguage: if (len > 0) s.PromptType = V(6); return true;
            case C.PromptVolume: if (len > 0) s.PromptVolume = V(6); return true;
            case C.FirmwareVersion:
            {
                string a = $"{V(6)}.{V(7)}.{V(8)}", b = $"{V(9)}.{V(10)}.{V(11)}";
                s.Firmware = a != "0.0.0" ? a : b;
                return true;
            }
            case C.CodecInfo:
            {
                string c1 = V(6) >= 0 ? Protocol.CodecName(V(7)) : "—";
                string c2 = V(8) >= 0 ? Protocol.CodecName(V(9)) : "—";
                s.Codec = c1 == c2 || c2 == "—" ? c1 : $"{c1} / {c2}";
                return true;
            }
            case C.ConnectedPhones:
            {
                if (len < 2) return false;
                int count = f[6], idx = f[7];
                string name = len > 8 ? Encoding.UTF8.GetString(f, 8, len - 8).TrimEnd('\0') : "";
                if (idx == 0) { s.Phone1 = s.Phone2 = null; }
                if (idx == 1) { s.Phone1 = name; if (count == 1) s.Phone2 = null; }
                if (idx == 2) s.Phone2 = name;
                return true;
            }
        }
        return false;
    }

    bool ApplyEvent(byte[] f)
    {
        int E(int i) => i < f.Length ? f[i] : -1;
        var s = State;
        switch (E(4))
        {
            case 1: s.BatteryLeft = E(5); s.BatteryRight = E(6); s.BatteryCase = E(7); return true;
            case 2: s.Anc = E(5); return true;
            case 4: s.Game = E(5) == 1; return true;
            case 5: s.Eq = E(5); return true;
            case 8: _ = SendAsync(C.DeviceInfo, 0); return false; // master/slave switch
            case 9: s.FindLeft = E(5) == 1; s.FindRight = E(6) == 1; return true;
            case 10: s.Spatial = E(5) == 1; return true;
            case 12: s.Dual = E(5) == 1; return true;
        }
        return false;
    }
}
