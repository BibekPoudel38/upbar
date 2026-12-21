using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// The phone over Wi-Fi, no ADB: UpBar speaks the KDE Connect protocol (v8), so the free KDE Connect app on the phone
// pairs with it. We announce ourselves by UDP on 1716; the phone opens TCP to us, sends its identity in plain text,
// then acts as the TLS server and we as the client (both present self-signed certs; a paired phone's cert is pinned).
// Battery, notifications, clipboard, find-my-phone and file sharing ride on that link; file bytes use a second TLS socket.
static class Kde
{
    public class Note { public string Id, App, Title, Text; }
    public class Peer
    {
        public string Id, Name;
        public bool Paired, Asked;              // Asked: we sent a pair request and wait for the phone
        public int Battery = -1, Signal = -1;   // signal 0-4
        public bool Charging;
        public List<Note> Notes = new List<Note>();
        internal SslStream Ssl;
        internal IPAddress Ip;
        internal byte[] Cert;
    }

    public static volatile Peer Phone;          // shortcut: one phone, the last one to connect; list peers if anyone pairs two
    public static int Version;                  // bumps on every change, for the quick settings signature
    public static event Action Changed;
    public static Func<string, bool> AskPair;   // the UI asks "pair with X?"; called on a worker thread
    public static Action<string> ClipboardIn;   // text copied on the phone; the UI puts it on the clipboard
    public static Action<string> Received;      // a file the phone sent, saved to Downloads

    const int UdpPort = 1716;
    static X509Certificate2 me;
    static string myId;
    static int tcpPort;
    static TcpListener tcp;
    static UdpClient udp;
    static System.Threading.Timer announce;
    static volatile bool running;
    static string lastClip;
    static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 4 << 20 };

    public static void Enable(bool on)
    {
        if (on == running) return;
        running = on;
        if (!on)
        {
            if (announce != null) announce.Dispose();
            try { if (tcp != null) tcp.Stop(); } catch (SocketException) { }
            if (udp != null) udp.Close();
            var p = Phone;
            if (p != null && p.Ssl != null) p.Ssl.Close();
            Phone = null; Fire();
            return;
        }
        new Thread(Start) { IsBackground = true, Name = "kde" }.Start();
    }

    static void Start()
    {
        try
        {
            me = LoadCert();
            myId = me.GetNameInfo(X509NameType.SimpleName, false);
            for (int p = 1716; p <= 1764 && tcp == null; p++)
                try { var l = new TcpListener(IPAddress.Any, p); l.Start(); tcp = l; tcpPort = p; }
                catch (SocketException) { }
            if (tcp == null) return;
            udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.EnableBroadcast = true;
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, UdpPort));
            new Thread(ListenUdp) { IsBackground = true, Name = "kde-udp" }.Start();
            announce = new System.Threading.Timer(_ => { if (Phone == null) Broadcast(); }, null, 0, 30000);
            while (running)
            {
                var c = tcp.AcceptTcpClient();
                new Thread(() => Serve(c)) { IsBackground = true, Name = "kde-link" }.Start();
            }
        }
        catch (SocketException) { }        // stopped
        catch (ObjectDisposedException) { }
        catch (CryptographicException) { }
        finally { tcp = null; }
    }

    // ---- identity and discovery ----

    static Dictionary<string, object> Identity()
    {
        string name = new string(Environment.MachineName.Where(ch => "\"',;:.!?()[]<>".IndexOf(ch) < 0).ToArray());
        if (name.Length > 32) name = name.Substring(0, 32);
        return new Dictionary<string, object>
        {
            { "deviceId", myId }, { "deviceName", name.Length > 0 ? name : "UpBar" },
            { "deviceType", System.Windows.Forms.SystemInformation.PowerStatus.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery ? "desktop" : "laptop" },
            { "protocolVersion", 8 }, { "tcpPort", tcpPort },
            { "incomingCapabilities", new[] { "kdeconnect.battery", "kdeconnect.notification", "kdeconnect.clipboard", "kdeconnect.clipboard.connect", "kdeconnect.ping",
                                              "kdeconnect.share.request", "kdeconnect.connectivity_report", "kdeconnect.findmyphone.request" } },
            { "outgoingCapabilities", new[] { "kdeconnect.ping", "kdeconnect.findmyphone.request", "kdeconnect.clipboard", "kdeconnect.clipboard.connect", "kdeconnect.share.request",
                                              "kdeconnect.notification.request", "kdeconnect.battery.request", "kdeconnect.connectivity_report.request" } },
        };
    }

    // Our identity to every IPv4 network's broadcast address (255.255.255.255 leaves by one adapter only).
    static void Broadcast()
    {
        var b = Encoding.UTF8.GetBytes(Packet("kdeconnect.identity", Identity(), 0, 0));
        var to = new List<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    byte[] a = ua.Address.GetAddressBytes(), m = ua.IPv4Mask.GetAddressBytes();
                    for (int i = 0; i < 4; i++) a[i] = (byte)(a[i] | ~m[i]);
                    to.Add(new IPAddress(a));
                }
            }
        }
        catch (NetworkInformationException) { }
        foreach (var ip in to) Udp(b, new IPEndPoint(ip, UdpPort));
    }

    static void Udp(byte[] b, IPEndPoint to) { try { udp.Send(b, b.Length, to); } catch (SocketException) { } catch (ObjectDisposedException) { } }

    // The phone announces itself when its app opens or refreshes: answer it directly, and it connects to us.
    static void ListenUdp()
    {
        try
        {
            while (running)
            {
                var from = new IPEndPoint(IPAddress.Any, 0);
                var data = udp.Receive(ref from);
                var p = Parse(Encoding.UTF8.GetString(data));
                if (p == null || Str(p, "type") != "kdeconnect.identity") continue;
                string id = Str(Body(p), "deviceId");
                var cur = Phone;
                if (id == null || id == myId || (cur != null && cur.Id == id)) continue;
                Udp(Encoding.UTF8.GetBytes(Packet("kdeconnect.identity", Identity(), 0, 0)), new IPEndPoint(from.Address, UdpPort));
            }
        }
        catch (SocketException) { }
        catch (ObjectDisposedException) { }
    }

    // ---- the link ----

    static void Serve(TcpClient c)
    {
        Peer peer = null;
        try
        {
            c.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            c.ReceiveTimeout = 15000;
            var ns = c.GetStream();
            var hello = Parse(PlainLine(ns));
            if (hello == null || Str(hello, "type") != "kdeconnect.identity") return;
            var hb = Body(hello);
            string id = Str(hb, "deviceId");
            if (id == null || id == myId) return;
            var trusted = Trusted(id);
            byte[] cert = null;
            var ssl = new SslStream(ns, false,
                (s, crt, chain, err) => { if (crt == null) return false; cert = crt.GetRawCertData(); return trusted == null || trusted.Item2.SequenceEqual(cert); },
                (s, host, certs, remote, issuers) => me);
            ssl.AuthenticateAsClient(id, new X509CertificateCollection { me }, SslProtocols.Tls12, false);
            var reader = new StreamReader(ssl, new UTF8Encoding(false));
            int version = Int(hb, "protocolVersion", 7);
            if (version >= 8) // v8: both resend the full identity inside TLS
            {
                Write(ssl, Packet("kdeconnect.identity", Identity(), 0, 0));
                var inner = Parse(reader.ReadLine());
                if (inner == null || Str(Body(inner), "deviceId") != id) return;
                hb = Body(inner);
            }
            c.ReceiveTimeout = 0; // idle links stay up; TCP keep-alive notices a phone that left
            peer = new Peer { Id = id, Name = Str(hb, "deviceName") ?? "Phone", Paired = trusted != null, Ssl = ssl, Cert = cert, Ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address };
            var old = Phone;
            Phone = peer;
            if (old != null && old.Ssl != null) try { old.Ssl.Close(); } catch (IOException) { }
            if (peer.Paired) Hello(peer);
            Fire();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var p = Parse(line);
                if (p != null) Handle(peer, Str(p, "type"), Body(p), p);
            }
        }
        catch (IOException) { }
        catch (AuthenticationException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
        finally
        {
            c.Close();
            if (peer != null && Phone == peer) { Phone = null; Fire(); }
        }
    }

    // Ask a paired phone for its current state.
    static void Hello(Peer p)
    {
        Send(p, "kdeconnect.battery.request", new Dictionary<string, object> { { "request", true } });
        Send(p, "kdeconnect.notification.request", new Dictionary<string, object> { { "request", true } });
        Send(p, "kdeconnect.connectivity_report.request", new Dictionary<string, object>());
    }

    static void Handle(Peer p, string type, Dictionary<string, object> b, Dictionary<string, object> whole)
    {
        if (type == "kdeconnect.pair") { Pair(p, b.ContainsKey("pair") && b["pair"] is bool && (bool)b["pair"]); return; }
        if (!p.Paired) return; // unpaired phones may only pair
        if (type != "kdeconnect.share.request" && whole.ContainsKey("payloadTransferInfo")) Drain(p, whole);
        switch (type)
        {
            case "kdeconnect.battery":
                p.Battery = Int(b, "currentCharge", p.Battery);
                if (b.ContainsKey("isCharging")) p.Charging = b["isCharging"] is bool && (bool)b["isCharging"];
                break;
            case "kdeconnect.connectivity_report":
                var all = b.ContainsKey("signalStrengths") ? b["signalStrengths"] as Dictionary<string, object> : null;
                int sig = all == null ? p.Signal : all.Values.OfType<Dictionary<string, object>>().Select(s => Int(s, "signalStrength", -1)).DefaultIfEmpty(-1).Max();
                if (sig == p.Signal) return; // the phone repeats this every few seconds: redraw only on a change
                p.Signal = sig;
                break;
            case "kdeconnect.notification":
            {
                string id = Str(b, "id");
                if (id == null) return;
                lock (p.Notes)
                {
                    p.Notes.RemoveAll(n => n.Id == id);
                    if (!(b.ContainsKey("isCancel") && b["isCancel"] is bool && (bool)b["isCancel"]))
                    {
                        p.Notes.Insert(0, new Note { Id = id, App = Str(b, "appName") ?? "", Title = Str(b, "title") ?? "", Text = Str(b, "text") ?? Str(b, "ticker") ?? "" });
                        if (p.Notes.Count > 30) p.Notes.RemoveAt(p.Notes.Count - 1);
                    }
                }
                break;
            }
            case "kdeconnect.clipboard":
            case "kdeconnect.clipboard.connect":
            {
                string text = Str(b, "content");
                if (string.IsNullOrEmpty(text) || text == lastClip) return;
                if (type == "kdeconnect.clipboard.connect" && Int(b, "timestamp", 0) == 0) return; // 0: the phone has nothing new
                lastClip = text;
                if (ClipboardIn != null) ClipboardIn(text);
                return;
            }
            case "kdeconnect.share.request":
            {
                string url = Str(b, "url"), text = Str(b, "text"), file = Str(b, "filename");
                if (url != null && (url.StartsWith("https://") || url.StartsWith("http://"))) Shell.Open(url);
                else if (text != null) { lastClip = text; if (ClipboardIn != null) ClipboardIn(text); }
                else if (file != null) Download(p, file, whole);
                return;
            }
            default: return; // ping and others: nothing to show
        }
        Fire();
    }

    static void Pair(Peer p, bool yes)
    {
        if (!yes) { if (p.Paired) Forget(p.Id); p.Paired = p.Asked = false; Fire(); return; }
        if (p.Paired) return;
        if (!p.Asked) // the phone asks: we answer
        {
            // shortcut: no verification code shown (SHA-256 of both public keys); the user pairs only phones they hold.
            bool ok = AskPair != null && AskPair(p.Name);
            if (!ok) { Send(p, "kdeconnect.pair", new Dictionary<string, object> { { "pair", false } }); return; }
            Send(p, "kdeconnect.pair", new Dictionary<string, object> { { "pair", true } });
        }
        p.Paired = true; p.Asked = false;
        Trust(p);
        Hello(p);
        Fire();
    }

    // ---- what the UI can do ----

    public static void RequestPair()
    {
        var p = Phone;
        if (p == null || p.Paired) return;
        p.Asked = true;
        Send(p, "kdeconnect.pair", new Dictionary<string, object> { { "pair", true }, { "timestamp", (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds } });
        Fire();
    }

    public static void Unpair()
    {
        var p = Phone;
        if (p == null) return;
        Send(p, "kdeconnect.pair", new Dictionary<string, object> { { "pair", false } });
        Forget(p.Id); p.Paired = false; Fire();
    }

    public static void Ring() { Send(Phone, "kdeconnect.findmyphone.request", new Dictionary<string, object>()); }

    public static void Dismiss(Note n)
    {
        var p = Phone;
        if (p == null) return;
        Send(p, "kdeconnect.notification.request", new Dictionary<string, object> { { "cancel", n.Id } });
        lock (p.Notes) p.Notes.Remove(n);
        Fire();
    }

    // The PC clipboard changed (UI thread): hand text to a paired phone, unless it came from the phone or a password manager.
    public static void OnClipboard(bool force = false)
    {
        var p = Phone;
        if (p == null || !p.Paired) return;
        try
        {
            var d = System.Windows.Forms.Clipboard.GetDataObject();
            if (d == null || d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || !d.GetDataPresent(System.Windows.Forms.DataFormats.UnicodeText)) return;
            var text = d.GetData(System.Windows.Forms.DataFormats.UnicodeText) as string;
            if (string.IsNullOrEmpty(text) || (text == lastClip && !force) || text.Length > 100000) return;
            lastClip = text;
            Send(p, "kdeconnect.clipboard", new Dictionary<string, object> { { "content", text } });
        }
        catch (System.Runtime.InteropServices.ExternalException) { } // clipboard busy
    }

    // Offers each file on a short-lived TLS port; the phone connects and downloads it.
    public static void SendFiles(string[] files)
    {
        var p = Phone;
        if (p == null || !p.Paired) return;
        new Thread(() =>
        {
            foreach (var f in files)
            {
                TcpListener l = null;
                try
                {
                    var fi = new FileInfo(f);
                    int port = 0;
                    for (int q = 1739; q <= 1764 && l == null; q++)
                        try { var t = new TcpListener(IPAddress.Any, q); t.Start(); l = t; port = q; } catch (SocketException) { }
                    if (l == null) return;
                    Send(p, "kdeconnect.share.request", new Dictionary<string, object>
                    {
                        { "filename", fi.Name }, { "lastModified", (long)(fi.LastWriteTimeUtc - new DateTime(1970, 1, 1)).TotalMilliseconds },
                        { "numberOfFiles", files.Length }, { "totalPayloadSize", fi.Length },
                    }, fi.Length, port);
                    var until = DateTime.Now.AddSeconds(60);
                    while (!l.Pending()) { if (DateTime.Now > until || Phone != p) return; Thread.Sleep(100); }
                    using (var c = l.AcceptTcpClient())
                    {
                        if (!((IPEndPoint)c.Client.RemoteEndPoint).Address.Equals(p.Ip)) return; // only the paired phone
                        using (var ssl = new SslStream(c.GetStream(), false, (s, crt, ch, e) => true))
                        using (var src = File.OpenRead(f))
                        {
                            ssl.AuthenticateAsServer(me, false, SslProtocols.Tls12, false);
                            src.CopyTo(ssl);
                        }
                    }
                }
                catch (IOException) { }
                catch (AuthenticationException) { }
                catch (UnauthorizedAccessException) { }
                finally { if (l != null) l.Stop(); }
            }
        }) { IsBackground = true, Name = "kde-send" }.Start();
    }

    // A file from the phone, saved to Downloads.
    static void Download(Peer p, string name, Dictionary<string, object> packet)
    {
        new Thread(() =>
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            string safe = string.Concat(Path.GetFileName(name).Split(Path.GetInvalidFileNameChars()));
            if (safe.Trim('.', ' ').Length == 0) safe = "from phone";
            string path = Path.Combine(dir, safe);
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, Path.GetFileNameWithoutExtension(safe) + " (" + i + ")" + Path.GetExtension(safe));
            bool ok;
            try { using (var dst = File.Create(path)) ok = Pull(p, packet, dst); }
            catch (IOException) { ok = false; }
            catch (UnauthorizedAccessException) { return; }
            if (!ok) { try { File.Delete(path); } catch (IOException) { } return; }
            if (Received != null) Received(path);
        }) { IsBackground = true, Name = "kde-get" }.Start();
    }

    // Payloads we don't use (notification icons) still have to be fetched, or the phone waits 10 s on each before giving up.
    static void Drain(Peer p, Dictionary<string, object> packet)
    {
        ThreadPool.QueueUserWorkItem(_ => Pull(p, packet, Stream.Null));
    }

    // Connects to the port the phone offers for a packet's payload and copies its bytes; false when cut short.
    static bool Pull(Peer p, Dictionary<string, object> packet, Stream dst)
    {
        long size = packet.ContainsKey("payloadSize") ? Convert.ToInt64(packet["payloadSize"]) : -1;
        var info = packet.ContainsKey("payloadTransferInfo") ? packet["payloadTransferInfo"] as Dictionary<string, object> : null;
        int port = info == null ? 0 : Int(info, "port", 0);
        if (size < 0 || port <= 0) return false;
        try
        {
            using (var c = new TcpClient())
            {
                c.ReceiveTimeout = 15000;
                c.Connect(p.Ip, port);
                using (var ssl = new SslStream(c.GetStream(), false, (s, crt, ch, e) => crt != null && p.Cert != null && p.Cert.SequenceEqual(crt.GetRawCertData()), (s, h, cs, r, iss) => me))
                {
                    ssl.AuthenticateAsClient(p.Id, new X509CertificateCollection { me }, SslProtocols.Tls12, false);
                    var buf = new byte[81920];
                    long left = size;
                    int n;
                    while (left > 0 && (n = ssl.Read(buf, 0, (int)Math.Min(buf.Length, left))) > 0) { dst.Write(buf, 0, n); left -= n; }
                    return left == 0;
                }
            }
        }
        catch (IOException) { return false; }
        catch (SocketException) { return false; }
        catch (AuthenticationException) { return false; }
    }

    // ---- packets ----

    public static string Packet(string type, Dictionary<string, object> body, long payload, int port)
    {
        var d = new Dictionary<string, object> { { "id", (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds }, { "type", type }, { "body", body } };
        if (port > 0) { d["payloadSize"] = payload; d["payloadTransferInfo"] = new Dictionary<string, object> { { "port", port } }; }
        return json.Serialize(d) + "\n";
    }

    static void Send(Peer p, string type, Dictionary<string, object> body, long payload = 0, int port = 0)
    {
        if (p == null || p.Ssl == null) return;
        try { Write(p.Ssl, Packet(type, body, payload, port)); }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (NotSupportedException) { } // a write already in flight on a closing stream
    }

    static void Write(SslStream s, string text)
    {
        var b = Encoding.UTF8.GetBytes(text);
        lock (s) { s.Write(b); s.Flush(); }
    }

    public static Dictionary<string, object> Parse(string line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        try { return json.DeserializeObject(line) as Dictionary<string, object>; }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    static Dictionary<string, object> Body(Dictionary<string, object> p)
    {
        object b;
        return p.TryGetValue("body", out b) && b is Dictionary<string, object> ? (Dictionary<string, object>)b : new Dictionary<string, object>();
    }

    static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null; }

    static int Int(Dictionary<string, object> d, string k, int def)
    {
        object v;
        if (!d.TryGetValue(k, out v) || v == null) return def;
        try { return Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture); }
        catch (FormatException) { return def; }
        catch (OverflowException) { return def; }
    }

    // The plain-text identity line before TLS, read a byte at a time so nothing past it is swallowed.
    static string PlainLine(Stream s)
    {
        var buf = new MemoryStream();
        int b;
        while ((b = s.ReadByte()) >= 0 && b != '\n') { buf.WriteByte((byte)b); if (buf.Length > 65536) return null; }
        return Encoding.UTF8.GetString(buf.ToArray());
    }

    static void Fire() { Interlocked.Increment(ref Version); var c = Changed; if (c != null) c(); }

    // ---- our certificate, and the phones we trust ----

    static X509Certificate2 LoadCert()
    {
        string f = App.File("kdeconnect.pfx");
        if (!File.Exists(f))
        {
            using (var rsa = new RSACryptoServiceProvider(2048))
            {
                var req = new CertificateRequest("CN=" + Guid.NewGuid().ToString("N") + ", O=KDE, OU=Kde connect", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using (var c = req.CreateSelfSigned(DateTimeOffset.Now.AddYears(-1), DateTimeOffset.Now.AddYears(10)))
                    File.WriteAllBytes(f, c.Export(X509ContentType.Pfx, "upbar"));
            }
        }
        // SChannel needs a key it can reach: persisted, not ephemeral
        return new X509Certificate2(f, "upbar", X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);
    }

    static string TrustFile { get { return App.File("kdeconnect-trust.txt"); } }
    static readonly object trustLock = new object();

    // id -> (name, pinned cert)
    static Tuple<string, byte[]> Trusted(string id)
    {
        lock (trustLock)
        {
            if (!File.Exists(TrustFile)) return null;
            foreach (var l in File.ReadAllLines(TrustFile))
            {
                var f = l.Split('\t');
                if (f.Length == 3 && f[0] == id) try { return Tuple.Create(f[1], Convert.FromBase64String(f[2])); } catch (FormatException) { }
            }
            return null;
        }
    }

    static void Trust(Peer p)
    {
        if (p.Cert == null) return;
        lock (trustLock)
        {
            var keep = File.Exists(TrustFile) ? File.ReadAllLines(TrustFile).Where(l => !l.StartsWith(p.Id + "\t")).ToList() : new List<string>();
            keep.Add(p.Id + "\t" + p.Name.Replace("\t", " ") + "\t" + Convert.ToBase64String(p.Cert));
            File.WriteAllLines(TrustFile, keep);
        }
    }

    static void Forget(string id)
    {
        lock (trustLock)
            if (File.Exists(TrustFile)) File.WriteAllLines(TrustFile, File.ReadAllLines(TrustFile).Where(l => !l.StartsWith(id + "\t")).ToArray());
    }
}
