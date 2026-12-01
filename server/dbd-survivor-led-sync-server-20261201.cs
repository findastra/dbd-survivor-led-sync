using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Media.Audio;
using Windows.Storage.Streams;

public static class DbdSurvivorLedSync
{
    public const int Port = 38790;
    public const string Version = "1.0.0-20261201";
    public static string PageUrl { get { return "http://127.0.0.1:" + Port + "/"; } }
    const int MaxFlashesPerSecond = 25;
    public const int MinGapMs = 16;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly Regex LocalOrigin = new Regex(@"^http://(localhost|127\.0\.0\.1|\[::1\]):" + Port + "$");
    static readonly object gate = new object();
    static int[] lastColor = { 57, 255, 136 }; static int lastBright = 100;
    static readonly Queue<DateTime> flashes = new Queue<DateTime>();
    static bool running = true;

    public static void Main(string[] args)
    {
        bool quiet = args.Any(a => a == "--quiet");
        TcpListener listener;
        try { listener = new TcpListener(IPAddress.Loopback, Port); listener.Start(); }
        catch (SocketException) { if (!quiet) OpenPage(); return; }
        Console.WriteLine("DBD Survivor LED Sync " + Version + " on this PC only, port " + Port);
        Tray.Start();
        if (!quiet) OpenPage();
        AppDomain.CurrentDomain.ProcessExit += (a, b) => Apc64.Release();
        new Thread(Razer.Heartbeat) { IsBackground = true }.Start();
        new Thread(Corsair.Heartbeat) { IsBackground = true }.Start();
        new Thread(() => { Govee.Scan(3000); while (true) { Thread.Sleep(20000); if (Govee.Devices().Count == 0) Govee.Scan(2500); } }) { IsBackground = true }.Start();
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        Sync.Load();
        ThreadPool.SetMinThreads(64, 64);
        GoveeBle.Start();
        new Thread(Game.Watch) { IsBackground = true }.Start();
        new Thread(DbdEyes.Run) { IsBackground = true }.Start();
        new Thread(DbdEyes.Clicks) { IsBackground = true }.Start();
        new Thread(DbdEyes.Heart) { IsBackground = true }.Start();
        Themes.Start();
        while (running)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); } catch { break; }
            ThreadPool.QueueUserWorkItem(_ => { try { Handle(client); } catch (Exception e) { Console.WriteLine("Request failed: " + e.Message); } finally { client.Close(); } });
        }
        Razer.Close();
        Corsair.Close();
    }

    public static string Home { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DBD Survivor LED Sync"); } }
    public static void OpenPage() { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PageUrl) { UseShellExecute = true }); } catch { } }
    public static void Quit() { running = false; try { Apc64.Release(); } catch { } try { Razer.Close(); } catch { } try { Corsair.Close(); } catch { } Environment.Exit(0); }
    static string AppDir { get { return Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location); } }

    static void ServePage(NetworkStream stream)
    {
        string file = Directory.GetFiles(AppDir, "dbd-survivor-led-sync-*.html").OrderByDescending(f => f).FirstOrDefault();
        byte[] body = file != null ? File.ReadAllBytes(file) : Encoding.UTF8.GetBytes("<!doctype html><p>The page file is missing next to the program.</p>");
        string head = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n";
        var h = Encoding.ASCII.GetBytes(head); stream.Write(h, 0, h.Length); stream.Write(body, 0, body.Length);
    }

    static void ServeFile(NetworkStream stream, string name)
    {
        string file = Path.Combine(AppDir, name);
        byte[] body = File.Exists(file) ? File.ReadAllBytes(file) : null;
        string head = body == null ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
            : "HTTP/1.1 200 OK\r\nContent-Type: " + (name.EndsWith(".svg") ? "image/svg+xml" : "image/png") + "\r\nCache-Control: max-age=86400\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n";
        var h = Encoding.ASCII.GetBytes(head); stream.Write(h, 0, h.Length); if (body != null) stream.Write(body, 0, body.Length);
    }

    static bool Allowed(string origin)
    {
        if (origin == null) return true;
        return LocalOrigin.IsMatch(origin);
    }

    static void Handle(TcpClient client)
    {
        client.ReceiveTimeout = 4000;
        var stream = client.GetStream();
        var reader = new StreamReader(stream, Encoding.ASCII, false, 8192, true);
        string first = reader.ReadLine();
        if (first == null) return;
        string[] parts = first.Split(' ');
        if (parts.Length < 2) return;
        string method = parts[0], path = parts[1].Split('?')[0];
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string line;
        while (!string.IsNullOrEmpty(line = reader.ReadLine()))
        {
            int c = line.IndexOf(':');
            if (c > 0) headers[line.Substring(0, c).Trim()] = line.Substring(c + 1).Trim();
        }
        string origin = headers.ContainsKey("Origin") ? headers["Origin"] : null;
        string host = headers.ContainsKey("Host") ? headers["Host"] : "";
        if (!Regex.IsMatch(host, @"^(localhost|127\.0\.0\.1|\[::1\])(:\d+)?$")) { Reply(stream, 403, null, Said(false, "Only this PC may ask.")); return; }
        if (!Allowed(origin)) { Reply(stream, 403, null, Said(false, "Only pages on this PC may ask.")); return; }
        if (method == "GET" && (path == "/" || path == "/index.html")) { ServePage(stream); return; }
        if (method == "GET" && Regex.IsMatch(path, @"^/dbd-survivor-led-sync-[a-z0-9-]{1,60}\.(svg|png)$")) { ServeFile(stream, path.Substring(1)); return; }
        if (method == "OPTIONS") { Reply(stream, 204, origin, null); return; }
        if (method == "GET" && path == "/lights") { Reply(stream, 200, origin, Look(parts[1].Contains("rescan"))); return; }
        if (method == "GET" && path == "/sync/watch") { Watch.Hold(client, stream, origin); return; }
        if (method == "GET" && path == "/sync") { if (origin != null) Watch.Saw(); Reply(stream, 200, origin, Sync.Describe()); return; }
        if (method != "POST") { Reply(stream, 404, origin, Said(false, "Not here.")); return; }
        Dictionary<string, object> body = new Dictionary<string, object>();
        int size;
        if (headers.ContainsKey("Content-Length") && int.TryParse(headers["Content-Length"], out size) && size > 0)
        {
            if (size > (path == "/mcp" ? 65536 : path == "/sync" ? 8192 : 2048)) { Reply(stream, 400, origin, Said(false, "Too long.")); return; }
            var buf = new char[size]; int got = 0;
            while (got < size) { int n = reader.Read(buf, got, size - got); if (n <= 0) break; got += n; }
            try { body = Json.Deserialize<Dictionary<string, object>>(new string(buf, 0, got)) ?? body; } catch { Reply(stream, 400, origin, Said(false, "Not JSON.")); return; }
        }
        switch (path)
        {
            case "/color":
                {
                    int r = Num(body, "r", 0, 255, 57), g = Num(body, "g", 0, 255, 255), b = Num(body, "b", 0, 255, 136), br = Num(body, "bright", 1, 100, 100);
                    Reply(stream, 200, origin, SetColor(r, g, b, br));
                    return;
                }
            case "/flash":
                {
                    int r = Num(body, "r", 0, 255, 235), g = Num(body, "g", 0, 255, 240), b = Num(body, "b", 0, 255, 255), ms = Num(body, "ms", 40, 400, 120);
                    if (!Hand.Taken) Hand.Take(true);
                    var answer = Flash(r, g, b, ms);
                    Reply(stream, answer == null ? 429 : 200, origin, answer ?? Said(false, "No more than 25 flashes a second."));
                    return;
                }
            case "/theme":
                {
                    string name = Convert.ToString(body.ContainsKey("theme") ? body["theme"] : "none");
                    bool music = !body.ContainsKey("music") || !(body["music"] is bool) || (bool)body["music"];
                    if (body.ContainsKey("colors")) Themes.SetPair(body["colors"]);
                    string said = Themes.Set(name, music);
                    Reply(stream, said == null ? 400 : 200, origin, Said(said != null, said ?? "Themes: " + string.Join(", ", Themes.Names) + ", none."));
                    return;
                }
            case "/sync":
                {
                    if (body.ContainsKey("on") && body["on"] is bool) Themes.Set((bool)body["on"] ? "spotify-sync" : "none", true);
                    Reply(stream, 200, origin, Sync.Apply(body, true));
                    return;
                }
            case "/dbd/moment":
                {
                    string mname = Convert.ToString(body.ContainsKey("moment") ? body["moment"] : "");
                    if (body.ContainsKey("stop") && body["stop"] is bool && (bool)body["stop"]) { Reply(stream, 200, origin, Said(true, Moments.StopTest())); return; }
                    string said = mname.Trim().ToLowerInvariant().EndsWith("-end") ? Moments.Play(mname) : Moments.Test(mname, body.ContainsKey("build") ? Num(body, "build", 2, 90, 8) : 0);
                    Reply(stream, said == null ? 400 : 200, origin, Said(said != null && (said.StartsWith("Playing") || said.StartsWith("Testing") || said.EndsWith("is over.")), said ?? "Moments: " + string.Join(", ", Moments.Names) + "."));
                    return;
                }
            case "/release": Hand.Manual = false; Themes.Set("none", false); Hand.BackAsked = true; Reply(stream, 200, origin, Said(true, "Every light is going back to its own app's settings: Razer to Synapse, Corsair to iCUE, the Govee lights to how they were before.")); return;
            case "/quit": Reply(stream, 200, origin, Said(true, "DBD Survivor LED Sync is stopping.")); Quit(); return;
        }
        Reply(stream, 404, origin, Said(false, "Not here."));
    }

    static int Num(Dictionary<string, object> body, string key, int min, int max, int fallback)
    {
        object v; if (!body.TryGetValue(key, out v) || v == null) return fallback;
        double d; if (!double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return fallback;
        return (int)Math.Max(min, Math.Min(max, Math.Round(d)));
    }

    static Dictionary<string, object> Look(bool rescan)
    {
        if (rescan) Govee.Scan(2500);
        return new Dictionary<string, object> {
            { "ok", true }, { "helper", Version },
            { "razer", Razer.Status() },
            { "corsair", Corsair.Status() },
            { "govee", Govee.Devices().Select(d => new Dictionary<string, object> { { "ip", d.Ip }, { "sku", d.Sku }, { "device", d.Id } }).ToList() },
            { "bluetooth", GoveeBle.Status() },
            { "cloud", GoveeCloud.Status() },
            { "apc64", Apc64.Plugged },
            { "theme", Themes.Current }
        };
    }

    public static Dictionary<string, object> SetColor(int r, int g, int b, int bright)
    {
        Hand.Manual = true;
        Themes.Set("none", false);
        Hand.Take(true);
        lock (gate) { lastColor = new[] { r, g, b }; lastBright = bright; }
        return SendAll(r, g, b, bright, false);
    }

    public static Dictionary<string, object> Flash(int r, int g, int b, int ms)
    {
        lock (gate)
        {
            DateTime now = DateTime.UtcNow;
            while (flashes.Count > 0 && (now - flashes.Peek()).TotalMilliseconds > 1000) flashes.Dequeue();
            if (flashes.Count >= MaxFlashesPerSecond) return null;
            flashes.Enqueue(now);
        }
        var answer = SendAll(r, g, b, 100, true);
        new Thread(() => { Thread.Sleep(ms); int[] c; int br; lock (gate) { c = lastColor; br = lastBright; } SendAll(c[0], c[1], c[2], br, true); }) { IsBackground = true }.Start();
        return answer;
    }

    public static void ThemeColor(int r, int g, int b, int bright)
    {
        lock (gate) { lastColor = new[] { r, g, b }; lastBright = bright; }
        SendAll(r, g, b, bright, true);
    }

    static Dictionary<string, object> SendAll(int r, int g, int b, int bright, bool quick)
    {
        int vis = Math.Max(bright, 10);
        int sr = r * vis / 100, sg = g * vis / 100, sb = b * vis / 100;
        var razer = new Thread(() => Razer.Static(sr, sg, sb)); razer.Start();
        var corsair = new Thread(() => Corsair.Static(sr, sg, sb)); corsair.Start();
        int govee = Govee.Color(r, g, b, bright, quick);
        int ble = GoveeBle.Color(r, g, b, bright, quick);
        GoveeCloud.Color(r, g, b, bright, null, quick);
        razer.Join(400); corsair.Join(400);
        return new Dictionary<string, object> { { "ok", true }, { "razer", Razer.LastResult }, { "corsair", Corsair.LastResult }, { "govee", govee }, { "bluetooth", ble } };
    }

    static Dictionary<string, object> Said(bool ok, string text) { return new Dictionary<string, object> { { "ok", ok }, { "said", text } }; }

    static void Reply(NetworkStream stream, int code, string origin, object data)
    {
        string body = data == null ? "" : Json.Serialize(data);
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        string head = "HTTP/1.1 " + code + (code == 200 ? " OK" : code == 202 ? " Accepted" : code == 204 ? " No Content" : code == 405 ? " Method Not Allowed" : " Refused") +
            "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + bytes.Length +
            "\r\nConnection: close\r\nCache-Control: no-store\r\nVary: Origin\r\n" +
            (origin != null ? "Access-Control-Allow-Origin: " + origin + "\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
            "Access-Control-Allow-Headers: Content-Type\r\nAccess-Control-Allow-Private-Network: true\r\n" : "") + "\r\n";
        byte[] h = Encoding.ASCII.GetBytes(head);
        stream.Write(h, 0, h.Length); stream.Write(bytes, 0, bytes.Length);
    }

    static class Razer
    {
        static string uri; static DateTime lastUse = DateTime.MinValue; static readonly object rz = new object();
        public static string LastResult = "not asked yet";
        static readonly string[] Kinds = { "keyboard", "mouse", "headset", "mousepad", "keypad", "chromalink" };

        public static Dictionary<string, object> Status()
        {
            try { var v = Json.Deserialize<Dictionary<string, object>>(Http("GET", "http://localhost:54235/razer/chromasdk", null)); return new Dictionary<string, object> { { "ok", true }, { "version", v.ContainsKey("version") ? v["version"] : "?" }, { "session", uri != null } }; }
            catch { return new Dictionary<string, object> { { "ok", false }, { "said", "The Razer Chroma App is not running." } }; }
        }

        static bool Open()
        {
            if (uri != null) return true;
            try
            {
                if (System.Diagnostics.Process.GetProcessesByName("RazerAppEngine").Length == 0)
                {
                    string engine = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Razer\RazerAppEngine\RazerAppEngine.exe");
                    if (File.Exists(engine)) { System.Diagnostics.Process.Start(engine, "--url-params=apps=synapse,chroma-app --launch-force-hidden=synapse,chroma-app --autoStart=1"); Thread.Sleep(15000); }
                }
            }
            catch { }
            try { if (Native.Init() != 0) { LastResult = "Razer's Chroma library did not start"; return false; } }
            catch (Exception e) { LastResult = "Razer's Chroma library is missing: " + e.Message; return false; }
            uri = "native"; Thread.Sleep(1500); return true;
        }

        static bool held; static uint heldColor, heldPad;
        public static void Static(int r, int g, int b) { Set(r, g, b, true, true); }
        public static void StaticPad(int r, int g, int b) { Set(r, g, b, false, true); }
        public static void StaticMain(int r, int g, int b) { Set(r, g, b, true, false); }

        static void Set(int r, int g, int b, bool main, bool pad)
        {
            lock (rz)
            {
                if (!Open()) return;
                lastUse = DateTime.UtcNow;
                uint c = (uint)((b << 16) | (g << 8) | r); held = true;
                if (main) heldColor = c; if (pad) heldPad = c;
                LastResult = Paint(main, pad) ? "ok" : "Razer's Chroma library refused the colour";
            }
        }

        static bool Paint(bool main, bool pad)
        {
            int ok = 0; uint p;
            if (main)
            {
                p = heldColor; if (Native.CreateHeadsetEffect(1, ref p, IntPtr.Zero) == 0) ok++;
                p = heldColor; if (Native.CreateChromaLinkEffect(2, ref p, IntPtr.Zero) == 0) ok++;
                p = heldColor; if (Native.CreateKeyboardEffect(4, ref p, IntPtr.Zero) == 0) ok++;
                p = heldColor; if (Native.CreateKeypadEffect(5, ref p, IntPtr.Zero) == 0) ok++;
            }
            if (pad) { p = heldPad; if (Native.CreateMousepadEffect(4, ref p, IntPtr.Zero) == 0) ok++; }
            return ok > 0;
        }

        public static void Heartbeat()
        {
            while (true)
            {
                Thread.Sleep(3000);
                lock (rz)
                {
                    if (uri == null || !held || (DateTime.UtcNow - lastUse).TotalSeconds < 2) continue;
                    try { Paint(true, true); } catch { }
                }
            }
        }

        public static void Close() { lock (rz) CloseLocked(); }
        static void CloseLocked() { held = false; if (uri == null) return; try { Native.UnInit(); } catch { } uri = null; }

        static class Native
        {
            [DllImport("RzChromaSDK64.dll")] public static extern int Init();
            [DllImport("RzChromaSDK64.dll")] public static extern int UnInit();
            [DllImport("RzChromaSDK64.dll")] public static extern int CreateHeadsetEffect(int type, ref uint param, IntPtr id);
            [DllImport("RzChromaSDK64.dll")] public static extern int CreateChromaLinkEffect(int type, ref uint param, IntPtr id);
            [DllImport("RzChromaSDK64.dll")] public static extern int CreateMousepadEffect(int type, ref uint param, IntPtr id);
            [DllImport("RzChromaSDK64.dll")] public static extern int CreateKeyboardEffect(int type, ref uint param, IntPtr id);
            [DllImport("RzChromaSDK64.dll")] public static extern int CreateKeypadEffect(int type, ref uint param, IntPtr id);
        }

        static string Http(string method, string url, string body)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method; req.Timeout = 1500; req.Proxy = null;
            if (body != null) { var bytes = Encoding.UTF8.GetBytes(body); req.ContentType = "application/json"; req.ContentLength = bytes.Length; using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length); }
            using (var res = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(res.GetResponseStream())) return rd.ReadToEnd();
        }
    }

    static class Corsair
    {
        static readonly object cs = new object();
        static bool loaded, connecting; static int state; static string versions = "";
        public static string LastResult = "not asked yet";
        static Native.StateHandler keep;

        static bool onTop;

        static bool Open()
        {
            if (state == 6 && onTop) return true;
            if (!loaded)
            {
                string exeDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                string data = DbdSurvivorLedSync.Home;
                foreach (string p in new[] { Path.Combine(exeDir, "iCUESDK.x64_2019.dll"), Path.Combine(data, @"icue-sdk-4.0.84-20261126\iCUESDK\redist\x64\iCUESDK.x64_2019.dll") })
                    if (File.Exists(p) && Native.LoadLibrary(p) != IntPtr.Zero) { loaded = true; break; }
                if (!loaded) { LastResult = "Corsair's iCUE SDK file is missing"; return false; }
            }
            if (System.Diagnostics.Process.GetProcessesByName("iCUE").Length == 0) { LastResult = "iCUE is not running"; return false; }
            if (!connecting)
            {
                keep = (IntPtr c, ref Native.SessionStateChanged e) =>
                {
                    state = e.state; if (e.state != 6) onTop = false;
                    versions = "iCUE " + e.host.major + "." + e.host.minor + "." + e.host.patch;
                };
                int rc = Native.CorsairConnect(keep, IntPtr.Zero);
                if (rc != 0) { LastResult = "iCUE refused the connection (" + rc + ")"; return false; }
                connecting = true;
            }
            for (int w = 0; w < 30 && state != 6; w++) Thread.Sleep(100);
            if (state == 6 && !onTop) { if (Native.CorsairSetLayerPriority(255) == 0) onTop = true; else LastResult = "iCUE refused the top layer"; }
            if (state != 6) LastResult = state == 4 ? "iCUE refused the connection: third-party control may be off in iCUE's settings" : "iCUE did not answer (state " + state + ")";
            return state == 6;
        }

        static List<KeyValuePair<string, uint[]>> lit = new List<KeyValuePair<string, uint[]>>(); static DateTime litTime = DateTime.MinValue;

        static void List()
        {
            var filter = new Native.DeviceFilter { deviceTypeMask = -1 }; var devs = new Native.DeviceInfo[64]; int n;
            int rc = Native.CorsairGetDevices(ref filter, devs.Length, devs, out n);
            if (rc != 0) throw new Exception("iCUE did not list its devices (" + rc + ")");
            var found = new List<KeyValuePair<string, uint[]>>();
            for (int d = 0; d < n; d++)
            {
                var leds = new Native.LedPosition[512]; int ln;
                if (Native.CorsairGetLedPositions(devs[d].id, leds.Length, leds, out ln) == 0 && ln > 0)
                    found.Add(new KeyValuePair<string, uint[]>(devs[d].id, leds.Take(ln).Select(l => l.id).ToArray()));
            }
            lit = found; litTime = DateTime.UtcNow;
        }

        static int[] held; static DateTime lastUse = DateTime.MinValue;

        public static void Heartbeat()
        {
            while (true)
            {
                Thread.Sleep(3000);
                int[] c = held;
                if (c != null && (DateTime.UtcNow - lastUse).TotalSeconds >= 2) Static(c[0], c[1], c[2]);
            }
        }

        public static void Static(int r, int g, int b)
        {
            if (!Monitor.TryEnter(cs, 1500)) return;
            try
            {
                held = new[] { r, g, b }; lastUse = DateTime.UtcNow;
                if (!Open()) return;
                if ((DateTime.UtcNow - litTime).TotalSeconds > 10) List();
                int painted = 0;
                foreach (var dev in lit)
                {
                    var colors = dev.Value.Select(id => new Native.LedColor { id = id, r = (byte)r, g = (byte)g, b = (byte)b, a = 255 }).ToArray();
                    if (Native.CorsairSetLedColors(dev.Key, colors.Length, colors) == 0) painted++; else litTime = DateTime.MinValue;
                }
                LastResult = painted > 0 ? "ok" : lit.Count == 0 ? "iCUE sees no Corsair lights" : "iCUE refused the colour";
            }
            catch (Exception e) { LastResult = "Corsair failed: " + e.Message; litTime = DateTime.MinValue; }
            finally { Monitor.Exit(cs); }
        }

        static Dictionary<string, Native.LedPosition[]> places = new Dictionary<string, Native.LedPosition[]>(); static DateTime placesTime = DateTime.MinValue;
        public static void Picture(Func<double, double, int[]> colourAt)
        {
            if (!Monitor.TryEnter(cs, 200)) return;
            try
            {
                lastUse = DateTime.UtcNow; held = null;
                if (!Open()) return;
                if ((DateTime.UtcNow - placesTime).TotalSeconds > 10)
                {
                    var filter = new Native.DeviceFilter { deviceTypeMask = -1 }; var devs = new Native.DeviceInfo[64]; int n;
                    var found = new Dictionary<string, Native.LedPosition[]>();
                    if (Native.CorsairGetDevices(ref filter, devs.Length, devs, out n) == 0)
                        for (int d = 0; d < n; d++) { var leds = new Native.LedPosition[512]; int ln; if (Native.CorsairGetLedPositions(devs[d].id, leds.Length, leds, out ln) == 0 && ln > 0) found[devs[d].id] = leds.Take(ln).ToArray(); }
                    places = found; placesTime = DateTime.UtcNow;
                }
                int painted = 0;
                foreach (var dev in places)
                {
                    double x0 = dev.Value.Min(l => l.cx), x1 = dev.Value.Max(l => l.cx), y0 = dev.Value.Min(l => l.cy), y1 = dev.Value.Max(l => l.cy);
                    var colors = dev.Value.Select(l =>
                    {
                        int[] c = colourAt((l.cx - x0) / Math.Max(1e-6, x1 - x0), (l.cy - y0) / Math.Max(1e-6, y1 - y0));
                        return new Native.LedColor { id = l.id, r = (byte)c[0], g = (byte)c[1], b = (byte)c[2], a = 255 };
                    }).ToArray();
                    if (Native.CorsairSetLedColors(dev.Key, colors.Length, colors) == 0) painted++; else placesTime = DateTime.MinValue;
                }
                LastResult = painted > 0 ? "ok" : places.Count == 0 ? "iCUE sees no Corsair lights" : "iCUE refused the colour";
            }
            catch (Exception e) { LastResult = "Corsair failed: " + e.Message; placesTime = DateTime.MinValue; }
            finally { Monitor.Exit(cs); }
        }

        public static Dictionary<string, object> Status()
        {
            if (!Hand.Taken) return new Dictionary<string, object> { { "ok", System.Diagnostics.Process.GetProcessesByName("iCUE").Length > 0 }, { "icue", versions }, { "devices", new List<object>() }, { "last", "given back: iCUE's own lighting" } };
            lock (cs)
            {
                var models = new List<object>();
                try
                {
                    if (Open())
                    {
                        var filter = new Native.DeviceFilter { deviceTypeMask = -1 }; var devs = new Native.DeviceInfo[64]; int n;
                        if (Native.CorsairGetDevices(ref filter, devs.Length, devs, out n) == 0)
                            for (int d = 0; d < n; d++)
                            {
                                string showing = "?"; var leds = new Native.LedPosition[512]; int ln;
                                if (Native.CorsairGetLedPositions(devs[d].id, leds.Length, leds, out ln) == 0 && ln > 0)
                                {
                                    var now = leds.Take(ln).Select(l => new Native.LedColor { id = l.id }).ToArray();
                                    if (Native.CorsairGetLedColors(devs[d].id, ln, now) == 0)
                                        showing = string.Join(", ", now.GroupBy(c => "#" + c.r.ToString("x2") + c.g.ToString("x2") + c.b.ToString("x2")).OrderByDescending(gr => gr.Count()).Take(3).Select(gr => gr.Key + " x" + gr.Count()));
                                }
                                models.Add(new Dictionary<string, object> { { "model", devs[d].model }, { "leds", devs[d].ledCount }, { "showing", showing } });
                            }
                    }
                }
                catch (Exception e) { LastResult = "Corsair failed: " + e.Message; }
                return new Dictionary<string, object> { { "ok", state == 6 }, { "icue", versions }, { "devices", models }, { "last", LastResult } };
            }
        }

        public static void Close() { lock (cs) { held = null; try { if (connecting) Native.CorsairDisconnect(); } catch { } connecting = false; state = 0; onTop = false; } }

        public static class Native
        {
            const string Dll = "iCUESDK.x64_2019.dll";
            [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] public static extern IntPtr LoadLibrary(string path);
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
            public struct DeviceInfo
            {
                public int type;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string id;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string serial;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string model;
                public int ledCount, channelCount;
            }
            [StructLayout(LayoutKind.Sequential)] public struct LedPosition { public uint id; public double cx, cy; }
            [StructLayout(LayoutKind.Sequential)] public struct LedColor { public uint id; public byte r, g, b, a; }
            [StructLayout(LayoutKind.Sequential)] public struct DeviceFilter { public int deviceTypeMask; }
            [StructLayout(LayoutKind.Sequential)] public struct Version { public int major, minor, patch; }
            [StructLayout(LayoutKind.Sequential)] public struct SessionStateChanged { public int state; public Version client, server, host; }
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void StateHandler(IntPtr context, ref SessionStateChanged e);
            [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int CorsairConnect(StateHandler h, IntPtr context);
            [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int CorsairDisconnect();
            [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int CorsairGetDevices(ref DeviceFilter f, int sizeMax, [Out] DeviceInfo[] devices, out int size);
            [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)] public static extern int CorsairGetLedPositions(string deviceId, int sizeMax, [Out] LedPosition[] leds, out int size);
            [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)] public static extern int CorsairSetLedColors(string deviceId, int size, LedColor[] colors);
            [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int CorsairSetLayerPriority(uint priority);
            [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)] public static extern int CorsairGetLedColors(string deviceId, int size, [In, Out] LedColor[] colors);
        }
    }

    class GoveeLight { public string Ip, Sku, Id; }
    static class Govee
    {
        static readonly Dictionary<string, GoveeLight> found = new Dictionary<string, GoveeLight>();
        static readonly object gv = new object();
        public static List<GoveeLight> Devices() { lock (gv) return found.Values.ToList(); }
        public static HashSet<string> Skus() { lock (gv) return new HashSet<string>(found.Values.Select(l => l.Sku)); }

        public static void Scan(int waitMs)
        {
            try
            {
                using (var u = new UdpClient())
                {
                    u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    u.Client.Bind(new IPEndPoint(IPAddress.Any, 4002));
                    u.JoinMulticastGroup(IPAddress.Parse("239.255.255.250"));
                    byte[] scan = Encoding.ASCII.GetBytes("{\"msg\":{\"cmd\":\"scan\",\"data\":{\"account_topic\":\"reserve\"}}}");
                    u.Send(scan, scan.Length, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 4001));
                    foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                        foreach (var a in ni.GetIPProperties().UnicastAddresses)
                        {
                            if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                            byte[] o = a.Address.GetAddressBytes();
                            bool home = o[0] == 192 && o[1] == 168 || o[0] == 10 || o[0] == 172 && o[1] >= 16 && o[1] <= 31;
                            if (!home) continue;
                            try
                            {
                                using (var s = new UdpClient(new IPEndPoint(a.Address, 0)))
                                {
                                    s.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, a.Address.GetAddressBytes());
                                    s.Send(scan, scan.Length, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 4001));
                                }
                            }
                            catch { }
                        }
                    }
                    DateTime end = DateTime.UtcNow.AddMilliseconds(waitMs);
                    u.Client.ReceiveTimeout = 300;
                    while (DateTime.UtcNow < end)
                    {
                        try
                        {
                            var from = new IPEndPoint(IPAddress.Any, 0);
                            var data = Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(u.Receive(ref from)));
                            var d = (Dictionary<string, object>)((Dictionary<string, object>)data["msg"])["data"];
                            var light = new GoveeLight { Ip = Convert.ToString(d.ContainsKey("ip") ? d["ip"] : from.Address.ToString()), Sku = Convert.ToString(d.ContainsKey("sku") ? d["sku"] : "?"), Id = Convert.ToString(d.ContainsKey("device") ? d["device"] : "") };
                            lock (gv) found[light.Ip] = light;
                        }
                        catch (SocketException) { }
                        catch { }
                    }
                }
            }
            catch (Exception e) { Console.WriteLine("Govee scan: " + e.Message); }
            Console.WriteLine("Govee lights with LAN Control on: " + Devices().Count);
        }

        public static int Color(int r, int g, int b, int bright, bool quick)
        {
            var lights = Devices();
            using (var u = new UdpClient())
            {
                foreach (var l in lights)
                {
                    if (Guest.Quiet(l.Sku) || Array.IndexOf(Hold, l.Sku) >= 0) continue;
                    try
                    {
                        var to = new IPEndPoint(IPAddress.Parse(l.Ip), 4003);
                        bool wake; lock (darkened) wake = NeedsOn(l.Ip);
                        if (!quick || wake) Send(u, to, "{\"msg\":{\"cmd\":\"turn\",\"data\":{\"value\":1}}}");
                        Send(u, to, "{\"msg\":{\"cmd\":\"brightness\",\"data\":{\"value\":" + bright + "}}}");
                        Send(u, to, "{\"msg\":{\"cmd\":\"colorwc\",\"data\":{\"color\":{\"r\":" + r + ",\"g\":" + g + ",\"b\":" + b + "},\"colorTemInKelvin\":0}}}");
                        if (Guest.StripMasked(l.Sku)) Send(u, to, BlackEnd());
                    }
                    catch { }
                }
            }
            return lights.Count;
        }

        static readonly HashSet<string> darkened = new HashSet<string>();
        static readonly HashSet<string> switchedOn = new HashSet<string>();
        static bool NeedsOn(string ip) { return darkened.Remove(ip) | switchedOn.Add(ip); }
        public static void ColorOnly(int r, int g, int b)
        {
            bool black = r + g + b == 0;
            using (var u = new UdpClient())
                foreach (var l in Devices())
                    if (!Guest.Quiet(l.Sku) && Array.IndexOf(Hold, l.Sku) < 0) try
                    {
                        var to = new IPEndPoint(IPAddress.Parse(l.Ip), 4003);
                        lock (darkened)
                        {
                            if (black) { if (darkened.Add(l.Ip)) Send(u, to, "{\"msg\":{\"cmd\":\"turn\",\"data\":{\"value\":0}}}"); continue; }
                            if (NeedsOn(l.Ip)) Send(u, to, "{\"msg\":{\"cmd\":\"turn\",\"data\":{\"value\":1}}}");
                        }
                        Send(u, to, "{\"msg\":{\"cmd\":\"colorwc\",\"data\":{\"color\":{\"r\":" + r + ",\"g\":" + g + ",\"b\":" + b + "},\"colorTemInKelvin\":0}}}");
                        if (Guest.StripMasked(l.Sku)) Send(u, to, BlackEnd());
                    }
                    catch { }
        }

        static string BlackEnd() { return "{\"msg\":{\"cmd\":\"ptReal\",\"data\":{\"command\":[\"" + Convert.ToBase64String(Guest.BlackPacket()) + "\"]}}}"; }
        public static void StripDark()
        {
            using (var u = new UdpClient())
                foreach (var l in Devices()) { if (!Guest.StripMasked(l.Sku)) continue; try { Send(u, new IPEndPoint(IPAddress.Parse(l.Ip), 4003), BlackEnd()); } catch { } }
        }

        public static volatile string[] Hold = new string[0];
        public static int Sections(string sku, int[][] cols)
        {
            var groups = new Dictionary<string, int>();
            for (int i = 0; i < Math.Min(cols.Length, 15); i++)
            {
                int[] c = Guest.Dark(i + 1) && sku == Guest.Strip ? new[] { 0, 0, 0 } : cols[i];
                string k = c[0] + "," + c[1] + "," + c[2]; int m; groups.TryGetValue(k, out m); groups[k] = m | (1 << i);
            }
            var b64 = new List<string>();
            foreach (var kv in groups)
            {
                int[] c = kv.Key.Split(',').Select(int.Parse).ToArray(); int m = kv.Value;
                int[] b = { 0x33, 0x05, 0x15, 0x01, c[0], c[1], c[2], 0, 0, 0, 0, 0, m & 0xFF, (m >> 8) & 0xFF, (m >> 16) & 0xFF };
                var p = new byte[20]; for (int i = 0; i < b.Length; i++) p[i] = (byte)b[i]; byte x = 0; for (int i = 0; i < 19; i++) x ^= p[i]; p[19] = x;
                b64.Add("\"" + Convert.ToBase64String(p) + "\"");
            }
            int n = 0;
            using (var u = new UdpClient())
                foreach (var l in Devices()) { if (l.Sku != sku || Guest.Quiet(l.Sku)) continue; try { lock (darkened) if (NeedsOn(l.Ip)) Send(u, new IPEndPoint(IPAddress.Parse(l.Ip), 4003), "{\"msg\":{\"cmd\":\"turn\",\"data\":{\"value\":1}}}"); Send(u, new IPEndPoint(IPAddress.Parse(l.Ip), 4003), "{\"msg\":{\"cmd\":\"ptReal\",\"data\":{\"command\":[" + string.Join(",", b64) + "]}}}"); n++; } catch { } }
            return n;
        }

        public static void Paint(string sku, int mask, int[] c)
        {
            int[] b = { 0x33, 0x05, 0x15, 0x01, c[0], c[1], c[2], 0, 0, 0, 0, 0, mask & 0xFF, (mask >> 8) & 0xFF, (mask >> 16) & 0xFF };
            var p = new byte[20]; for (int i = 0; i < b.Length; i++) p[i] = (byte)b[i]; byte x = 0; for (int i = 0; i < 19; i++) x ^= p[i]; p[19] = x;
            using (var u = new UdpClient())
                foreach (var l in Devices()) { if (l.Sku != sku) continue; try { Send(u, new IPEndPoint(IPAddress.Parse(l.Ip), 4003), "{\"msg\":{\"cmd\":\"ptReal\",\"data\":{\"command\":[\"" + Convert.ToBase64String(p) + "\"]}}}"); } catch { } }
        }

        static void Send(UdpClient u, IPEndPoint to, string text) { byte[] bytes = Encoding.ASCII.GetBytes(text); u.Send(bytes, bytes.Length, to); }

        public static void PowerOn()
        {
            using (var u = new UdpClient())
                foreach (var l in Devices()) { if (Guest.Quiet(l.Sku)) continue; try { Send(u, new IPEndPoint(IPAddress.Parse(l.Ip), 4003), "{\"msg\":{\"cmd\":\"turn\",\"data\":{\"value\":1}}}"); } catch { } }
        }

        public static void Off(ICollection<string> skus)
        {
            using (var u = new UdpClient())
                foreach (var l in Devices()) { if (!skus.Contains(l.Sku)) continue; try { Send(u, new IPEndPoint(IPAddress.Parse(l.Ip), 4003), "{\"msg\":{\"cmd\":\"turn\",\"data\":{\"value\":0}}}"); } catch { } }
        }
    }

    public sealed class Lane
    {
        readonly string name; Action want; readonly AutoResetEvent ev = new AutoResetEvent(false);
        public Lane(string n) { name = n; new Thread(Run) { IsBackground = true, Name = "lane-" + n }.Start(); }
        public void Post(Action a) { Interlocked.Exchange(ref want, a); ev.Set(); }
        void Run()
        {
            while (true)
            {
                ev.WaitOne();
                var a = Interlocked.Exchange(ref want, null); if (a == null) continue;
                try { a(); } catch (Exception e) { Console.WriteLine("lane " + name + ": " + e.Message); }
            }
        }
    }

    // No lights are ever held dark here (the Govee code asks).
    static class Guest
    {
        public const bool Asleep = false;
        public const string Strip = "";
        public static readonly int[] StripDark = new int[0];
        public static bool Quiet(string sku) { return false; }
        public static bool StripMasked(string sku) { return false; }
        public static bool Dark(int section) { return false; }
        public static byte[] BlackPacket() { return new byte[20]; }
    }
    static class Meter
    {
        static float held; static Thread sampler; static readonly object hk = new object();

        public static float Take()
        {
            lock (hk)
            {
                if (sampler == null)
                {
                    sampler = new Thread(() => { while (true) { Thread.Sleep(20); float p = Peak(); lock (hk) held = Math.Max(held, p); } }) { IsBackground = true };
                    sampler.Start();
                }
                float v = held; held = 0; return v;
            }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator { int EnumAudioEndpoints(int dataFlow, int mask, out IntPtr devices); [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }

        static IAudioMeterInformation meter; static DateTime opened = DateTime.MinValue; static readonly object mt = new object();

        public static float Peak()
        {
            lock (mt)
            {
                return WindowsPeak();
            }
        }

        static float WindowsPeak()
        {
            {
                try
                {
                    if (meter == null || (DateTime.UtcNow - opened).TotalSeconds > 10)
                    {
                        var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                        IMMDevice dev; if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0) return 0;
                        Guid iid = typeof(IAudioMeterInformation).GUID; object o;
                        if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return 0;
                        meter = (IAudioMeterInformation)o; opened = DateTime.UtcNow;
                    }
                    float p; meter.GetPeakValue(out p); return Math.Max(0, Math.Min(1, p));
                }
                catch { meter = null; return 0; }
            }
        }
    }

    static class Ears
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator { int EnumAudioEndpoints(int dataFlow, int mask, out IntPtr devices); [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        static string DefaultId(IMMDeviceEnumerator en) { IMMDevice d; string id; return en.GetDefaultAudioEndpoint(0, 1, out d) == 0 && d.GetId(out id) == 0 ? id : ""; }
        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int shareMode, int flags, long bufferDuration, long periodicity, IntPtr format, IntPtr session);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long def, out long min);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr h);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }

        const int N = 2048, Hop = 1024;
        public static readonly string[] BandNames = { "bass", "low-mid", "mid", "high-mid", "treble" };
        static readonly double[] Edges5 = { 20, 160, 500, 2000, 6000, 16000 };
        static readonly double[] Edges15 = Enumerable.Range(0, 16).Select(i => 40 * Math.Pow(400, i / 15.0)).ToArray();
        static readonly double[] Win = Enumerable.Range(0, N).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1))).ToArray();
        static readonly float[] ring = new float[N]; static int pos, fresh, rate = 48000;
        static readonly double[] peak5 = new double[5], lo5 = new double[5], show5 = new double[5], peak15 = new double[15], lo15 = new double[15], show15 = new double[15];
        static readonly HitFinder finder = new HitFinder(); static readonly BassLineTracker bassLine = new BassLineTracker();
        static long looks;
        static readonly DateTime[] lastPart = new DateTime[5]; public static readonly int[] PartHits = new int[5];
        public static readonly Dictionary<string, string> PartKinds = new Dictionary<string, string> {
            { "bass", "kick" }, { "low-mid", "bass line" }, { "mid", "vocals" }, { "high-mid", "snare" }, { "treble", "hats" } };
        public static Dictionary<string, object> HitStages()
        {
            lock (ek)
            {
                var d = new Dictionary<string, object>();
                for (int k = 0; k < 5; k++)
                    d[HitFinder.Kinds[k]] = new Dictionary<string, int> { { "too quiet", finder.Counts[k, 2] }, { "wrong shape", finder.Counts[k, 3] }, { "too soon", finder.Counts[k, 4] }, { "counted", finder.Counts[k, 5] } };
                d["kick tries (rise, jump, loudness, click, loud enough)"] = finder.KickTries.Select(x => x.ToList()).ToList();
                return d;
            }
        }

        public static int[] Hits() { lock (ek) return (int[])PartHits.Clone(); }
        public static DateTime HeardAt = DateTime.MinValue;
        static DateTime lastBeat = DateTime.MinValue, lastLook = DateTime.MinValue;
        static readonly object ek = new object(); static Thread worker;
        public static int Beats; public static bool Ok; public static string Problem = "not started yet", Source = "Windows' loopback of the default speakers";
        public static double RawLow, RawMid;
        public static bool Fresh { get { lock (ek) return Ok && (DateTime.UtcNow - lastLook).TotalSeconds < 1; } }

        public static bool Read(out double[] b5, out double[] b15, out int beats)
        {
            lock (ek)
            {
                if (worker == null) { worker = new Thread(Run) { IsBackground = true }; worker.Start(); }
                b5 = (double[])show5.Clone(); b15 = (double[])show15.Clone(); beats = Beats;
                return Ok && (DateTime.UtcNow - lastLook).TotalSeconds < 1;
            }
        }

        static void Check(int hr, string what) { if (hr != 0) throw new Exception(what + " (0x" + hr.ToString("X8") + ")"); }

        static void Run()
        {
            while (true)
            {
                string why = "";
                try { Listen(); } catch (Exception e) { why = e.Message; lock (ek) { Ok = false; Problem = e.Message; } }
                Thread.Sleep(why == "the default speakers changed" ? 300 : 3000);
            }
        }

        static void Listen()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice dev; Check(en.GetDefaultAudioEndpoint(0, 1, out dev), "no default speakers");
            string openedId; dev.GetId(out openedId); DateTime checkedDefault = DateTime.UtcNow;
            Guid iid = typeof(IAudioClient).GUID; object o; Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o), "the speakers would not open");
            var ac = (IAudioClient)o; IntPtr fmt; Check(ac.GetMixFormat(out fmt), "no sound format");
            int tag = Marshal.ReadInt16(fmt, 0) & 0xFFFF, ch = Marshal.ReadInt16(fmt, 2), align = Marshal.ReadInt16(fmt, 12), bits = Marshal.ReadInt16(fmt, 14);
            int r = Marshal.ReadInt32(fmt, 4);
            bool isFloat = tag == 3 || (tag == 0xFFFE && Marshal.ReadInt32(fmt, 24) == 3);
            try
            {
                if (!(isFloat && bits == 32) && !(!isFloat && bits == 16)) throw new Exception("sound format " + tag + "/" + bits + " bit isn't handled");
                Check(ac.Initialize(0, 0x00020000, 2000000, 0, fmt, IntPtr.Zero), "loopback would not start");
            }
            finally { Marshal.FreeCoTaskMem(fmt); }
            Guid cid = typeof(IAudioCaptureClient).GUID; object co; Check(ac.GetService(ref cid, out co), "no loopback reader");
            var cap = (IAudioCaptureClient)co;
            Check(ac.Start(), "loopback would not run");
            lock (ek) { rate = r; Ok = true; Problem = ""; }
            var fbuf = new float[48000 * 8]; var sbuf = new short[48000 * 8]; DateTime heard = DateTime.UtcNow;
            try
            {
                while (true)
                {
                    Thread.Sleep(10);
                    if ((DateTime.UtcNow - checkedDefault).TotalSeconds > 2)
                    {
                        checkedDefault = DateTime.UtcNow;
                        string nowId = DefaultId(en);
                        if (nowId != "" && nowId != openedId) throw new Exception("the default speakers changed");
                    }
                    uint next; Check(cap.GetNextPacketSize(out next), "lost the speakers");
                    if (next == 0)
                    {
                        if ((DateTime.UtcNow - heard).TotalMilliseconds > 150) { for (int i = 0; i < Hop; i++) Push(0); heard = DateTime.UtcNow; }
                        continue;
                    }
                    while (next > 0)
                    {
                        IntPtr data; uint frames, flags; ulong p1, p2;
                        Check(cap.GetBuffer(out data, out frames, out flags, out p1, out p2), "lost the speakers");
                        int count = (int)frames * ch; bool silent = (flags & 2) != 0;
                        if (!silent && isFloat && align == ch * 4 && count <= fbuf.Length) Marshal.Copy(data, fbuf, 0, count);
                        else if (!silent && !isFloat && align == ch * 2 && count <= sbuf.Length) { Marshal.Copy(data, sbuf, 0, count); for (int i = 0; i < count; i++) fbuf[i] = sbuf[i] / 32768f; }
                        else silent = true;
                        for (int f = 0; f < frames; f++)
                        {
                            float s = 0; if (!silent) for (int c = 0; c < ch; c++) s += fbuf[f * ch + c];
                            Push(s / ch);
                        }
                        cap.ReleaseBuffer(frames); heard = DateTime.UtcNow;
                        Check(cap.GetNextPacketSize(out next), "lost the speakers");
                    }
                }
            }
            finally { try { ac.Stop(); } catch { } }
        }

        static void Push(float s)
        {
            ring[pos] = s; pos = (pos + 1) % N; ring8[pos8] = s; pos8 = (pos8 + 1) % N8;
            if (++fresh >= Hop) { fresh = 0; Look(); if (++sinceNotes >= 4) { sinceNotes = 0; Notes(); } }
        }

        const int N8 = 8192; static readonly float[] ring8 = new float[N8]; static int pos8, sinceNotes;
        static readonly double[] Win8 = Enumerable.Range(0, N8).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N8 - 1))).ToArray();
        static readonly double[] bassChroma = new double[12], melChroma = new double[12];
        public static int BassNote = -1, TopNote = -1, SecondNote = -1, ThirdNote = -1; public static double Height = 0.5;
        static int bassCand = -1, topCand = -1; static DateTime bassCandSince, topCandSince;

        static void Notes()
        {
            var re = new double[N8]; var im = new double[N8]; double sq = 0;
            for (int i = 0; i < N8; i++) { double v = ring8[(pos8 + i) % N8]; sq += v * v; re[i] = v * Win8[i]; }
            if (Math.Sqrt(sq / N8) < 1e-4) return;
            Fft(re, im);
            double binHz = (double)rate / N8; var b = new double[12]; var m = new double[12]; double hSum = 0, hW = 0;
            var mag8 = new double[N8 / 2]; for (int k = 1; k < N8 / 2; k++) mag8[k] = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
            lock (ek) if (bassLine.Look(mag8, binHz, (double)looks * Hop / rate, finder)) PartHit(HitFinder.BassLine);
            for (int k = (int)(55 / binHz); k < Math.Min(N8 / 2, (int)(2000 / binHz)); k++)
            {
                double f = k * binHz, mag = Math.Sqrt(re[k] * re[k] + im[k] * im[k]); if (mag <= 0) continue;
                double midi = 69 + 12 * Math.Log(f / 440, 2); int pc = ((int)Math.Round(midi) % 12 + 12) % 12;
                if (f < 250) b[pc] += mag; else { m[pc] += mag; hSum += mag * midi; hW += mag; }
            }
            lock (ek)
            {
                for (int i = 0; i < 12; i++) { bassChroma[i] = bassChroma[i] * 0.6 + b[i] * 0.4; melChroma[i] = melChroma[i] * 0.6 + m[i] * 0.4; }
                DateTime now = DateTime.UtcNow;
                BassNote = Settle(bassChroma, BassNote, ref bassCand, ref bassCandSince, now);
                TopNote = Settle(melChroma, TopNote, ref topCand, ref topCandSince, now);
                var order = Enumerable.Range(0, 12).OrderByDescending(i => melChroma[i]).ToArray();
                SecondNote = order[0] == TopNote ? order[1] : order[0]; ThirdNote = order.First(i => i != TopNote && i != SecondNote);
                if (hW > 0) Height = Height * 0.8 + 0.2 * Math.Max(0, Math.Min(1, (hSum / hW - 55) / 36));
            }
        }

        static int Settle(double[] chroma, int held, ref int cand, ref DateTime since, DateTime now)
        {
            int best = 0; for (int i = 1; i < 12; i++) if (chroma[i] > chroma[best]) best = i;
            if (held < 0) return best;
            if (best == held || chroma[best] < chroma[held] * 1.2) { cand = -1; return held; }
            if (best != cand) { cand = best; since = now; return held; }
            return (now - since).TotalMilliseconds >= 150 ? best : held;
        }

        static readonly double[] NoteHue = { 0, 17, 51, 68, 103, 154, 171, 206, 223, 257, 274, 309 };
        static readonly double[] NoteSat = { 1, 1, 0.95, 0.95, 0.90, 0.85, 0.85, 0.80, 0.80, 0.75, 0.75, 0.70 };
        public static string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        public static List<string> NoteHex() { return Enumerable.Range(0, 12).Select(pc => { var k = NoteColour(pc, 0); return "#" + k[0].ToString("x2") + k[1].ToString("x2") + k[2].ToString("x2"); }).ToList(); }
        public static int[] NoteColour(int pc, double lighter)
        {
            if (pc < 0) return new[] { 255, 0, 255 };
            double h = NoteHue[pc], s = NoteSat[pc] * (1 - 0.45 * lighter), c = s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), mm = 1 - c; double r, g, bl;
            if (h < 60) { r = c; g = x; bl = 0; } else if (h < 120) { r = x; g = c; bl = 0; } else if (h < 180) { r = 0; g = c; bl = x; }
            else if (h < 240) { r = 0; g = x; bl = c; } else if (h < 300) { r = x; g = 0; bl = c; } else { r = c; g = 0; bl = x; }
            return new[] { (int)((r + mm) * 255), (int)((g + mm) * 255), (int)((bl + mm) * 255) };
        }

        static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit; j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int j = 0; j < len / 2; j++)
                    {
                        int a = i + j, b = a + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                        double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                    }
                }
            }
        }

        static void Look()
        {
            var re = new double[N]; var im = new double[N]; double sq = 0;
            for (int i = 0; i < N; i++) { double s = ring[(pos + i) % N]; sq += s * s; re[i] = s * Win[i]; }
            Fft(re, im);
            var mag = new double[N / 2]; for (int i = 1; i < N / 2; i++) mag[i] = Math.Sqrt(re[i] * re[i] + im[i] * im[i]);
            double binHz = (double)rate / N; bool quiet = Math.Sqrt(sq / N) < 1e-4;
            Func<double, double, double> band = (lo, hi) =>
            {
                int a = Math.Max(1, (int)(lo / binHz)), b = Math.Min(N / 2 - 1, (int)(hi / binHz)); if (b < a) b = a;
                double e = 0; for (int i = a; i <= b; i++) e += mag[i]; return e / (b - a + 1);
            };
            double contrast = 0.8 + 0.022 * Sync.Contrast;
            lock (ek)
            {
                lastLook = DateTime.UtcNow;
                RawLow = band(40, 90); RawMid = band(300, 4000);
                for (int k = 0; k < 5; k++) show5[k] = Shape(band(Edges5[k], Edges5[k + 1]), quiet, peak5, lo5, show5, k, contrast);
                for (int k = 0; k < 15; k++) show15[k] = Shape(band(Edges15[k], Edges15[k + 1]), quiet, peak15, lo15, show15, k, contrast);
                bool[] found = finder.Step(mag, binHz, N / 4.0, quiet, Sync.Sensitivity, Sync.GapMs, (double)(looks++) * Hop / rate);
                bool bassHit = found[HitFinder.Kick], allHit = bassHit || found[HitFinder.Snare] || found[HitFinder.Hats];
                double minGap = Math.Max(0.3, period > 0 ? period * 0.95 : 0.4);
                if (bassHit && finder.KickStrength >= 1.25 + 0.08 * Sync.Accent && finder.KickEnergy > 0.8 * finder.KickPeak && (DateTime.UtcNow - lastAccent).TotalSeconds >= minGap) { Accents++; lastAccent = DateTime.UtcNow; }
                Song(finder.Env, bassHit, Math.Sqrt(sq / N), quiet);
                bool hit = Sync.BeatOn == "bass" ? bassHit : allHit;
                if (hit && (DateTime.UtcNow - lastBeat).TotalMilliseconds >= Sync.GapMs) { Beats++; lastBeat = DateTime.UtcNow; }
                for (int k = 0; k < 5; k++)
                    if (k != HitFinder.BassLine && found[k]) PartHit(k);
            }
        }

        public static int TempoTicks, Sections; public static double Bpm;
        static readonly TempoFinder tempoFinder = new TempoFinder();
        static double period; static DateTime nextTick = DateTime.MinValue, lastSection = DateTime.MinValue, lastLoud = DateTime.MinValue;
        public static double Period { get { lock (ek) return period; } }
        public static DateTime NextTick { get { lock (ek) return nextTick; } }
        public static bool Hearing { get { lock (ek) return Ok && (DateTime.UtcNow - lastLoud).TotalSeconds < 1.5; } }
        static double shortE, longE; static int sectionState;
        public static int Mood { get { lock (ek) return sectionState; } }
        public static double Energy { get { lock (ek) return longE > 1e-4 ? shortE / longE : 1; } }

        static void Song(double env, bool kick, double rms, bool quiet)
        {
            double frameSec = (double)Hop / rate; DateTime now = DateTime.UtcNow;
            if (!quiet) lastLoud = now;
            tempoFinder.Feed(env, frameSec);
            if (tempoFinder.Period > 0) { period = tempoFinder.Period; Bpm = tempoFinder.Bpm; }
            if (period > 0 && !quiet)
            {
                if (nextTick == DateTime.MinValue || (now - nextTick).TotalSeconds > period) nextTick = now.AddSeconds(period);
                if (now >= nextTick) { TempoTicks++; nextTick = nextTick.AddSeconds(period); }
                if (kick)
                {
                    double toNext = (nextTick - now).TotalSeconds, toLast = period - toNext;
                    double err = toNext < toLast ? toNext : -toLast;
                    if (Math.Abs(err) < 0.2 * period) nextTick = nextTick.AddSeconds(-0.15 * err);
                }
            }
            shortE = shortE * (1 - frameSec / 4) + rms * frameSec / 4; longE = longE * (1 - frameSec / 16) + rms * frameSec / 16;
            if (longE > 1e-4 && (now - lastSection).TotalSeconds > 8)
            {
                if (sectionState != 1 && shortE > longE * 1.3) { sectionState = 1; Sections++; Drops++; lastSection = now; }
                else if (sectionState != -1 && shortE < longE * 0.65) { sectionState = -1; Sections++; lastSection = now; }
                else if (sectionState != 0 && shortE > longE * 0.85 && shortE < longE * 1.1 && (now - lastSection).TotalSeconds > 20) sectionState = 0;
            }
        }

        static void PartHit(int k)
        {
            if ((DateTime.UtcNow - lastPart[k]).TotalMilliseconds < Sync.GapMs) return;
            PartHits[k]++; lastPart[k] = DateTime.UtcNow; HeardAt = lastPart[k];
        }

        public static int Accents, Drops; static DateTime lastAccent = DateTime.MinValue;

        static double Shape(double e, bool quiet, double[] peak, double[] lo, double[] show, int k, double contrast)
        {
            double v = quiet ? 0 : Math.Log10(1 + 1000 * e);
            peak[k] = Math.Max(v, peak[k] * 0.998); lo[k] = lo[k] * 0.97 + v * 0.03;
            double floor = lo[k] * contrast, x = (v - floor) / Math.Max(peak[k] - floor, 0.2);
            x = Math.Max(0, Math.Min(1, x)); return Math.Max(x, show[k] * 0.82);
        }
    }

    public static class Sync
    {
        public static readonly string[] Modes = { "pulse", "scatter", "beat", "ping-pong", "bands" }, Strips = { "blocks", "same", "spectrum", "meter", "bounce" },
            Parts = { "bass", "low-mid", "mid", "high-mid", "treble", "beat", "tempo", "section" }, Lights = { "strip", "mirror", "squiggle", "keyboard", "razer", "mousepad" },
            BeatSources = { "any", "bass", "all" }, ColorWays = { "synesthesia", "groups", "components", "room", "parts" }, ChangeOn = { "both", "sections", "beats" },
            KeyboardFx = { "auto", "ripple", "sparkle", "sweep", "gradient", "chase", "fill", "halves", "comet", "snake", "roll", "solid" },
            ApcFx = { "auto", "bars", "drums", "steps", "session", "snake", "off" },
            Rainbows = { "drops", "sections", "off" },
            Slows = { "auto", "off" },
            Scales = { "level", "blocks" }, Lines = { "auto", "segments", "wave", "center", "chase", "fill", "halves", "stack", "comet", "snake", "roll" },
            Monos = { "auto", "on", "off" },
            Whites = { "both", "drops", "accents", "off" };
        public static string Mode = "pulse", Strip = "blocks", BeatOn = "any", Order = "cycle", ColorsBy = "groups", ChangeWhen = "both", Scale = "blocks", Line = "auto", White = "both", Keyboard = "auto", Mono = "auto";
        public static int Run = 8, MonoEvery = 3, MonoBeats = 16, SparkleKeys = 18;
        public static string Apc = "auto", Slow = "auto", Rainbow = "drops"; public static int ColorSet = 3, CalmBeats = 16, RainbowBeats = 8;
        public static int PatternBars = 4, StrobeBars = 2;
        public static int Bed = 25;
        public static string GoveeFxMode = "moments";
        public static readonly string[] StripClouds = { "music", "show", "dark" };
        public static string StripCloud = "music", StripMusic = "Rhythm";
        public static List<string> GoveeFxLights = new List<string> { "squiggle", "mirror" };
        public static int GoveeFxBeats = 16, GoveeFxEvery = 2, GoveeFxBrightness = 0;
        public static List<string> GoveeFxLoud = new List<string> { "Electro Dance", "Poppin", "Disco", "Dance Party", "Fireworks", "Party", "Crazy", "Rush", "Energetic", "Flash" };
        public static List<string> GoveeFxCalm = new List<string> { "Aurora", "Flow", "Meteor", "Wave", "Deep sea", "Starry Sky" };
        public static List<string> GoveeFxRainbow = new List<string> { "Rainbow-B", "Rainbow" };
        public static readonly string[] DbdModes = { "auto", "on", "off" };
        public static volatile List<string> DbdOff = new List<string>();
        public static volatile Dictionary<string, string> DbdKinds = StartKinds();
        static Dictionary<string, string> StartKinds() { var d = Killers.Kinds(); d["play"] = "white"; d["ready"] = "white"; d["heartbeat"] = "red"; d["locker-grab"] = "red"; return d; }
        public static volatile Dictionary<string, double> DbdLengths = Killers.Lengths();
        public static volatile Dictionary<string, double> DbdHz = Killers.Hz();
        public static volatile Dictionary<string, string> DbdPatterns = Killers.Patterns();
        public static readonly string[] PatternNames = { "strobe", "solid", "sparkle", "sable-sparkle", "pulse", "ramp-up", "ramp-down" };
        public const double MaxHz = 120;
        public static string Dbd = "auto"; public static int DbdBrightness = 3, DbdBreathS = 4, DbdPeak = 35;
        public static volatile string PlayerName = "";   // your DBD name, to find your own portrait (empty: the top row)
        public static readonly string[] LookModes = { "on", "off" }; public static string DbdLook = "on";
        static List<string> Names(Dictionary<string, object> d, string key)
        {
            object v; if (!d.TryGetValue(key, out v) || v is string) return null; var items = v as System.Collections.IEnumerable; if (items == null) return null;
            var list = items.Cast<object>().Select(x => Convert.ToString(x).Trim()).Where(x => x.Length > 0 && x.Length <= 40).Take(24).ToList();
            return list.Count > 0 ? list : null;
        }
        public static Dictionary<string, int> LightBrightness = new Dictionary<string, int> {
            { "strip", 0 }, { "mirror", 0 }, { "squiggle", 0 }, { "keyboard", 35 }, { "razer", 0 }, { "mousepad", 0 }, { "apc64", 50 } };
        static int Bars(int beats) { return Math.Max(4, (int)Math.Round(beats / 4.0) * 4); }
        public static Dictionary<string, List<string>> Groups = new Dictionary<string, List<string>> {
            { "bass", new List<string> { "#ff0040", "#ff2bd6" } }, { "low-mid", new List<string> { "#ff2bd6", "#ff0040" } },
            { "mid", new List<string> { "#9e00ff", "#6a2bff" } }, { "high-mid", new List<string> { "#00e5ff", "#2bffd5" } },
            { "treble", new List<string> { "#2b5bff", "#00b3ff" } }, { "beat", new List<string> { "#9e00ff", "#ff2bd6" } },
            { "tempo", new List<string> { "#ffb02b", "#ff7a00" } }, { "section", new List<string> { "#9e00ff", "#ff2bd6", "#00e5ff" } } };
        public static int Flash = 12, Base = 0, HoldMs = 200, ChangeEvery = 16, Heat = 0, WaveSpeed = 30, WaveTail = 4, WhiteMs = 60;
        public static bool SongColorsOn = true;
        public static int StrobeCount = 3, StrobeDiv = 4, Accent = 6;
        public static List<string> Segments = new List<string> { "high-mid", "bass", "high-mid" };
        public static List<string> Palette = new List<string> { "#9e00ff", "#ff2bd6", "#00e5ff", "#2b5bff" };
        public static List<string> BandColors = new List<string> { "#ff0040", "#ff7a00", "#39ff14", "#00e5ff", "#9e00ff" };
        public static int Brightness = 60, Sensitivity = 11, GapMs = 60, Floor = 10, Steps = 4, Contrast = 5;
        public static Dictionary<string, string> Assign = new Dictionary<string, string> { { "strip", "bass" }, { "mirror", "section" }, { "squiggle", "mid" }, { "keyboard", "treble" }, { "razer", "mid" }, { "mousepad", "tempo" } };
        public static Dictionary<string, string> Side = new Dictionary<string, string> { { "strip", "A" }, { "mirror", "B" }, { "squiggle", "B" }, { "keyboard", "A" }, { "razer", "B" }, { "mousepad", "A" } };
        static readonly object sk = new object();
        static string SettingsFile { get { return Path.Combine(DbdSurvivorLedSync.Home, "settings.json"); } }

        public static void Load()
        {
            try
            {
                if (!System.IO.File.Exists(SettingsFile)) return;
                var d = Json.Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(SettingsFile));
                Apply(d, false);
                Moments.NoNone();
                object tv; string t = d.TryGetValue("theme", out tv) ? Convert.ToString(tv) : "";
                if (t == "dbd-sync" || t == "spotify-sync") Themes.Set(t, true);
            }
            catch (Exception e) { Console.WriteLine("settings: " + e.Message); }
        }

        public static void SaveNow()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); System.IO.File.WriteAllText(SettingsFile, Json.Serialize(Settings())); }
            catch (Exception e) { Console.WriteLine("settings not saved: " + e.Message); }
        }

        static string Pick(Dictionary<string, object> d, string key, string[] allowed, string now)
        {
            object v; if (!d.TryGetValue(key, out v)) return now; string s = Convert.ToString(v).Trim().ToLowerInvariant();
            return allowed.Contains(s) ? s : now;
        }

        static List<string> Colors(Dictionary<string, object> d, string key, int min, int max)
        {
            object v; if (!d.TryGetValue(key, out v) || v is string) return null; var items = v as System.Collections.IEnumerable; if (items == null) return null;
            var list = new List<string>();
            foreach (object o in items) { string h = Convert.ToString(o).Trim().TrimStart('#').ToLowerInvariant(); if (!Regex.IsMatch(h, "^[0-9a-f]{6}$")) return null; list.Add("#" + h); }
            return list.Count >= min && list.Count <= max ? list : null;
        }

        static void Map(Dictionary<string, object> d, string key, string[] allowed, Dictionary<string, string> into)
        {
            object v; if (!d.TryGetValue(key, out v)) return; var m = v as Dictionary<string, object>; if (m == null) return;
            foreach (string light in Lights) { object x; if (m.TryGetValue(light, out x)) { string s = Convert.ToString(x).Trim(); if (allowed.Contains(s)) into[light] = s; } }
        }

        public static Dictionary<string, object> Apply(Dictionary<string, object> d, bool save)
        {
            lock (sk)
            {
                Mode = Pick(d, "mode", Modes, Mode); Strip = Pick(d, "strip", Strips, Strip);
                BeatOn = Pick(d, "beat_on", BeatSources, BeatOn); Order = Pick(d, "order", new[] { "cycle", "random" }, Order);
                var p = Colors(d, "palette", 1, 8); if (p != null) Palette = p;
                var bc = Colors(d, "band_colors", 5, 5); if (bc != null) BandColors = bc;
                Brightness = Num(d, "brightness", 5, 100, Brightness); Sensitivity = Num(d, "sensitivity", 1, 12, Sensitivity);
                GapMs = Num(d, "gap_ms", MinGapMs, 2000, GapMs);
                Floor = Num(d, "floor", 0, 50, Floor); Steps = Num(d, "steps", 2, 8, Steps); Contrast = Num(d, "contrast", 1, 10, Contrast);
                Map(d, "assign", Parts, Assign); Map(d, "side", new[] { "A", "B" }, Side);
                ColorsBy = Pick(d, "colors_by", ColorWays, ColorsBy); ChangeWhen = Pick(d, "change_on", ChangeOn, ChangeWhen);
                Scale = Pick(d, "scale", Scales, Scale); Line = Pick(d, "line", Lines, Line);
                Heat = Num(d, "heat", 0, 100, Heat); WaveSpeed = Num(d, "wave_speed", 5, 80, WaveSpeed); WaveTail = Num(d, "wave_tail", 1, 8, WaveTail);
                White = Pick(d, "white", Whites, White); WhiteMs = Num(d, "white_ms", MinGapMs, 600, WhiteMs);
                Keyboard = Pick(d, "keyboard", KeyboardFx, Keyboard);
                Run = Num(d, "run", 1, 15, Run); Mono = Pick(d, "mono", Monos, Mono);
                MonoEvery = Num(d, "mono_every", 1, 8, MonoEvery); MonoBeats = Num(d, "mono_beats", 4, 64, MonoBeats);
                SparkleKeys = Num(d, "sparkle_keys", 1, 48, SparkleKeys);
                Apc = Pick(d, "apc64", ApcFx, Apc); Slow = Pick(d, "slow", Slows, Slow);
                ColorSet = Num(d, "color_set", 0, 5, ColorSet); CalmBeats = Num(d, "calm_beats", 4, 64, CalmBeats);
                Rainbow = Pick(d, "rainbow", Rainbows, Rainbow); RainbowBeats = Num(d, "rainbow_beats", 2, 32, RainbowBeats);
                object sc; if (d.TryGetValue("song_colors", out sc) && sc is bool) SongColorsOn = (bool)sc;
                StrobeCount = Num(d, "strobe_count", 1, 8, StrobeCount); StrobeDiv = Num(d, "strobe_div", 1, 8, StrobeDiv); Accent = Num(d, "accent", 1, 10, Accent);
                object gv; var gm = d.TryGetValue("groups", out gv) ? gv as Dictionary<string, object> : null;
                if (gm != null)
                    foreach (string part in Parts)
                        if (gm.ContainsKey(part)) { var list = Colors(gm, part, 1, 6); if (list != null) Groups[part] = list; }
                object sg; if (d.TryGetValue("segments", out sg) && !(sg is string) && sg is System.Collections.IEnumerable)
                {
                    var parts = ((System.Collections.IEnumerable)sg).Cast<object>().Select(x => Convert.ToString(x).Trim()).ToList();
                    if (parts.Count >= 1 && parts.Count <= 5 && parts.All(x => Parts.Contains(x))) Segments = parts;
                }
                Flash = Num(d, "flash", 5, 100, Flash);
                Base = Num(d, "base", 0, 30, Base);
                HoldMs = Num(d, "hold_ms", MinGapMs, 1000, HoldMs);
                ChangeEvery = Bars(Num(d, "change_every", 4, 64, ChangeEvery));
                CalmBeats = Bars(CalmBeats); MonoBeats = Bars(MonoBeats); RainbowBeats = Bars(RainbowBeats);
                PatternBars = Num(d, "pattern_bars", 1, 16, PatternBars); StrobeBars = Num(d, "strobe_bars", 1, 16, StrobeBars);
                Bed = Num(d, "bed", 0, 100, Bed);
                StripCloud = Pick(d, "strip_cloud", StripClouds, StripCloud);
                Dbd = Pick(d, "dbd", DbdModes, Dbd); if (Dbd == "off" && !Game.Running) Dbd = "auto";
                DbdBrightness = Num(d, "dbd_brightness", 1, 50, DbdBrightness); DbdBreathS = Num(d, "dbd_breath_s", 2, 12, DbdBreathS);
                DbdPeak = Num(d, "dbd_peak", 10, 100, DbdPeak); DbdLook = Pick(d, "dbd_eyes", LookModes, DbdLook);
                object pnv; if (d.TryGetValue("player_name", out pnv) && pnv != null) PlayerName = new string(Convert.ToString(pnv).Where(ch => !char.IsControl(ch)).Take(40).ToArray()).Trim();
                object dov; if (d.TryGetValue("dbd_off", out dov) && dov is System.Collections.IEnumerable && !(dov is string))
                    DbdOff = ((System.Collections.IEnumerable)dov).Cast<object>().Select(x => Convert.ToString(x).Trim().ToLowerInvariant()).Where(x => Moments.Names.Contains(x) && !x.EndsWith("-end")).Distinct().ToList();
                object dkv; var dkm = d.TryGetValue("dbd_kinds", out dkv) ? dkv as Dictionary<string, object> : null;
                if (dkm != null)
                {
                    var next = new Dictionary<string, string>(DbdKinds); var offNow = new List<string>();
                    foreach (var kv in dkm)
                    {
                        string n = (kv.Key ?? "").Trim().ToLowerInvariant(), v = Convert.ToString(kv.Value ?? "").Trim().ToLowerInvariant();
                        if (!Moments.Names.Contains(n) || n.EndsWith("-end")) continue;
                        if (v == "rgb" || v == "blocks" || Moments.ColourNames.ContainsKey(v) || Regex.IsMatch(v, "^#[0-9a-f]{6}$")) next[n] = v;
                        else { if (!next.ContainsKey(n)) next[n] = Moments.DefaultColour; offNow.Add(n); }
                    }
                    DbdKinds = next;
                    if (offNow.Count > 0) DbdOff = DbdOff.Union(offNow).ToList();
                }
                object dlv; var dlm = d.TryGetValue("dbd_lengths", out dlv) ? dlv as Dictionary<string, object> : null;
                if (dlm != null)
                {
                    var next = new Dictionary<string, double>(DbdLengths);
                    foreach (var kv in dlm)
                    {
                        string n = (kv.Key ?? "").Trim().ToLowerInvariant(); double sec;
                        if (!Moments.Names.Contains(n) || n.EndsWith("-end")) continue;
                        if (double.TryParse(Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sec) && sec >= 0.1)
                            next[n] = Math.Round(sec, 2);
                        else next.Remove(n);
                    }
                    DbdLengths = next;
                }
                object dpv; var dpm = d.TryGetValue("dbd_patterns", out dpv) ? dpv as Dictionary<string, object> : null;
                if (dpm != null)
                {
                    var next = new Dictionary<string, string>(DbdPatterns);
                    foreach (var kv in dpm)
                    {
                        string n = (kv.Key ?? "").Trim().ToLowerInvariant(), v = Convert.ToString(kv.Value ?? "").Trim().ToLowerInvariant();
                        if (!Moments.Names.Contains(n) || n.EndsWith("-end")) continue;
                        if (v == "state") v = "solid";
                        if (PatternNames.Contains(v)) next[n] = v; else next.Remove(n);
                    }
                    DbdPatterns = next;
                }
                object dhv; var dhm = d.TryGetValue("dbd_hz", out dhv) ? dhv as Dictionary<string, object> : null;
                if (dhm != null)
                {
                    var next = new Dictionary<string, double>(DbdHz);
                    foreach (var kv in dhm)
                    {
                        string n = (kv.Key ?? "").Trim().ToLowerInvariant(); double hz;
                        if (!Moments.Names.Contains(n) || n.EndsWith("-end")) continue;
                        if (double.TryParse(Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out hz) && hz > 0)
                            next[n] = Math.Min(MaxHz, Math.Round(hz, 1));
                        else next.Remove(n);
                    }
                    DbdHz = next;
                }
                object wv; if (d.TryGetValue("dbd_wipe", out wv) && wv is bool && (bool)wv) { DbdKinds = StartKinds(); DbdOff = new List<string>(); }
                string heldNow = Moments.Holding;
                if (heldNow != null && DbdOff.Contains(heldNow)) ThreadPool.QueueUserWorkItem(_ => Moments.Play(heldNow + "-end"));
                object lbv; var lbm = d.TryGetValue("light_brightness", out lbv) ? lbv as Dictionary<string, object> : null;
                if (lbm != null)
                    foreach (string light in Lights.Concat(new[] { "apc64" }))
                        if (lbm.ContainsKey(light)) LightBrightness[light] = Num(lbm, light, 0, 100, LightBrightness.ContainsKey(light) ? LightBrightness[light] : 0);
            }
            if (save)
                try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); System.IO.File.WriteAllText(SettingsFile, Json.Serialize(Settings())); }
                catch (Exception e) { Console.WriteLine("settings not saved: " + e.Message); }
            return Describe();
        }

        public static Dictionary<string, object> Settings()
        {
            lock (sk) return new Dictionary<string, object> {
                { "mode", Mode }, { "strip", Strip }, { "beat_on", BeatOn }, { "order", Order }, { "palette", Palette.ToList() }, { "band_colors", BandColors.ToList() },
                { "brightness", Brightness }, { "sensitivity", Sensitivity }, { "gap_ms", GapMs }, { "floor", Floor }, { "steps", Steps }, { "contrast", Contrast },
                { "assign", new Dictionary<string, string>(Assign) }, { "side", new Dictionary<string, string>(Side) },
                { "colors_by", ColorsBy }, { "flash", Flash }, { "base", Base }, { "hold_ms", HoldMs }, { "change_every", ChangeEvery },
                { "change_on", ChangeWhen }, { "segments", Segments.ToList() },
                { "scale", Scale }, { "line", Line }, { "heat", Heat }, { "wave_speed", WaveSpeed }, { "wave_tail", WaveTail },
                { "white", White }, { "white_ms", WhiteMs }, { "keyboard", Keyboard }, { "song_colors", SongColorsOn },
                { "strobe_count", StrobeCount }, { "strobe_div", StrobeDiv }, { "accent", Accent },
                { "run", Run }, { "mono", Mono }, { "mono_every", MonoEvery }, { "mono_beats", MonoBeats }, { "sparkle_keys", SparkleKeys },
                { "apc64", Apc }, { "slow", Slow }, { "color_set", ColorSet }, { "calm_beats", CalmBeats }, { "rainbow", Rainbow }, { "rainbow_beats", RainbowBeats },
                { "pattern_bars", PatternBars }, { "strobe_bars", StrobeBars }, { "bed", Bed }, { "light_brightness", new Dictionary<string, int>(LightBrightness) },
                { "strip_cloud", StripCloud }, { "strip_music", StripMusic },
                { "govee_fx", GoveeFxMode }, { "govee_fx_lights", GoveeFxLights.ToList() }, { "govee_fx_beats", GoveeFxBeats }, { "govee_fx_every", GoveeFxEvery },
                { "govee_fx_brightness", GoveeFxBrightness }, { "govee_fx_loud", GoveeFxLoud.ToList() }, { "govee_fx_calm", GoveeFxCalm.ToList() }, { "govee_fx_rainbow", GoveeFxRainbow.ToList() },
                { "dbd", Dbd }, { "dbd_eyes", DbdLook }, { "player_name", PlayerName },
                { "dbd_brightness", DbdBrightness }, { "dbd_breath_s", DbdBreathS }, { "dbd_peak", DbdPeak }, { "theme", Themes.Current },
                { "dbd_off", DbdOff.ToList() }, { "dbd_kinds", new Dictionary<string, string>(DbdKinds) }, { "dbd_lengths", DbdLengths.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "dbd_hz", DbdHz.ToDictionary(kv => kv.Key, kv => (object)kv.Value) }, { "dbd_patterns", new Dictionary<string, string>(DbdPatterns) }, { "dbd_max_hz", MaxHz },
                { "groups", Groups.ToDictionary(kv => kv.Key, kv => (object)kv.Value.ToList()) } };
        }

        public static Dictionary<string, object> Describe()
        {
            double[] b5, b15; int beats; bool ears = Ears.Read(out b5, out b15, out beats);
            return new Dictionary<string, object> {
                { "ok", true }, { "settings", Settings() }, { "on", Themes.Current == "spotify-sync" }, { "theme", Themes.Current },
                { "doing", Themes.Doing },
                { "live", new Dictionary<string, object> {
                    { "dbd", new Dictionary<string, object> { { "setting", Dbd }, { "game", Game.Running }, { "lights", Game.Dbd },
                        { "moment", Moments.Playing }, { "building", Moments.Building }, { "chasing", Moments.Chasing }, { "holding", Moments.Holding }, { "moments_played", Moments.Played },
                        { "eyes", new Dictionary<string, object> { { "looking", DbdEyes.Looking }, { "gens_left", DbdEyes.GensLeft }, { "last", DbdEyes.Last },
                            { "reads", DbdEyes.Reads }, { "problem", DbdEyes.Problem }, { "heart", DbdEyes.HeartOn }, { "heart_level", Math.Round(DbdEyes.HeartLevel, 2) }, { "heart_low_mid", Math.Round(DbdEyes.RawLowNow / Math.Max(1e-9, DbdEyes.RawMidNow), 2) }, { "heart_bpm", DbdEyes.HeartBpm }, { "in_locker", DbdEyes.InLocker }, { "look", DbdEyes.Look }, { "row", DbdEyes.Row }, { "claws", DbdEyes.Claws }, { "bar", DbdEyes.BarNow } } } } },
                    { "page", Watch.Live() }, { "given_back", !Hand.Taken },
                    { "hearing", ears }, { "listening", Ears.Source }, { "problem", Ears.Problem }, { "apc64", Apc64.State } } },
                { "options", new Dictionary<string, object> { { "lights", Lights },
                    { "dbd", DbdModes }, { "dbd_moments", Moments.Names }, { "dbd_chart", Moments.Chart() }, { "dbd_eyes", LookModes } } } };
        }

        public static int[] Rgb(string hex) { int v = Convert.ToInt32(hex.TrimStart('#'), 16); return new[] { v >> 16 & 255, v >> 8 & 255, v & 255 }; }
    }

    static class Apc64
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MIDIOUTCAPS { public ushort wMid, wPid; public uint vDriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname; public ushort wTechnology, wVoices, wNotes, wChannelMask; public uint dwSupport; }
        [StructLayout(LayoutKind.Sequential)]
        struct MIDIHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags; public IntPtr lpNext, reserved; public uint dwOffset; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public IntPtr[] dwReserved; }
        [DllImport("winmm.dll")] static extern uint midiOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint midiOutGetDevCaps(UIntPtr id, out MIDIOUTCAPS caps, uint size);
        [DllImport("winmm.dll")] static extern uint midiOutOpen(out IntPtr h, uint id, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern uint midiOutShortMsg(IntPtr h, uint msg);
        [DllImport("winmm.dll")] static extern uint midiOutPrepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern uint midiOutUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern uint midiOutLongMsg(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern uint midiOutClose(IntPtr h);

        static readonly object ak = new object(); static IntPtr dev = IntPtr.Zero;
        static DateTime nextTry = DateTime.MinValue, lastFull = DateTime.MinValue; static readonly int[] shown = new int[64];
        public static string State = "off";
        static readonly int[][] Pal = {
            new[] { 3, 255, 255, 255 }, new[] { 5, 255, 0, 0 }, new[] { 4, 255, 76, 76 }, new[] { 9, 255, 84, 0 }, new[] { 8, 255, 189, 108 },
            new[] { 13, 255, 255, 0 }, new[] { 12, 255, 255, 76 }, new[] { 17, 84, 255, 0 }, new[] { 16, 136, 255, 76 },
            new[] { 21, 0, 255, 0 }, new[] { 20, 76, 255, 76 }, new[] { 29, 0, 255, 85 }, new[] { 28, 76, 255, 136 },
            new[] { 33, 0, 255, 153 }, new[] { 32, 76, 255, 183 }, new[] { 37, 0, 169, 255 }, new[] { 36, 76, 195, 255 },
            new[] { 41, 0, 85, 255 }, new[] { 40, 76, 136, 255 }, new[] { 45, 0, 0, 255 }, new[] { 44, 76, 76, 255 },
            new[] { 49, 84, 0, 255 }, new[] { 48, 135, 76, 255 }, new[] { 53, 255, 0, 255 }, new[] { 52, 255, 76, 255 },
            new[] { 57, 255, 0, 84 }, new[] { 56, 255, 76, 135 } };
        static readonly int[] Levels = { 10, 25, 50, 60, 75, 90, 100 };

        static void Sysex(params byte[] b)
        {
            IntPtr data = Marshal.AllocHGlobal(b.Length); Marshal.Copy(b, 0, data, b.Length);
            var hdr = new MIDIHDR { lpData = data, dwBufferLength = (uint)b.Length, dwBytesRecorded = (uint)b.Length, dwReserved = new IntPtr[8] };
            int size = Marshal.SizeOf(typeof(MIDIHDR)); IntPtr ph = Marshal.AllocHGlobal(size); Marshal.StructureToPtr(hdr, ph, false);
            if (midiOutPrepareHeader(dev, ph, (uint)size) == 0) midiOutLongMsg(dev, ph, (uint)size);
            for (int i = 0; i < 100; i++) { if (midiOutUnprepareHeader(dev, ph, (uint)size) != 65) break; Thread.Sleep(5); }
            Marshal.FreeHGlobal(ph); Marshal.FreeHGlobal(data);
        }

        static bool Open()
        {
            if (dev != IntPtr.Zero) return true;
            if (DateTime.UtcNow < nextTry) return false;
            nextTry = DateTime.UtcNow.AddSeconds(5);
            int found = -1; uint n = midiOutGetNumDevs();
            for (uint i = 0; i < n && found < 0; i++)
            {
                MIDIOUTCAPS c; if (midiOutGetDevCaps((UIntPtr)i, out c, (uint)Marshal.SizeOf(typeof(MIDIOUTCAPS))) == 0 && (c.szPname ?? "").Trim() == "APC64") found = (int)i;
            }
            if (found < 0) { State = "not plugged in (no MIDI out named APC64)"; return false; }
            IntPtr h; uint rc = midiOutOpen(out h, (uint)found, IntPtr.Zero, IntPtr.Zero, 0);
            if (rc != 0) { State = rc == 4 ? "busy: another program (Ableton Live?) has the APC64" : "could not open the APC64 (" + rc + ")"; return false; }
            dev = h;
            Sysex(0xF0, 0x47, 0x00, 0x53, 0x1C, 0x00, 0x01, 0x01, 0xF7);
            Sysex(0xF0, 0x47, 0x00, 0x53, 0x19, 0x00, 0x01, 0x00, 0xF7);
            for (int i = 0; i < 64; i++) shown[i] = -1;
            lastFull = DateTime.MinValue; State = "showing";
            return true;
        }

        public static bool Opened { get { lock (ak) return dev != IntPtr.Zero; } }
        public static bool Plugged
        {
            get
            {
                if (Opened) return true;
                uint n = midiOutGetNumDevs();
                for (uint i = 0; i < n; i++) { MIDIOUTCAPS c; if (midiOutGetDevCaps((UIntPtr)i, out c, (uint)Marshal.SizeOf(typeof(MIDIOUTCAPS))) == 0 && (c.szPname ?? "").Trim() == "APC64") return true; }
                return false;
            }
        }

        public static void Release()
        {
            lock (ak)
            {
                if (dev == IntPtr.Zero) return;
                try { Sysex(0xF0, 0x47, 0x00, 0x53, 0x1C, 0x00, 0x01, 0x00, 0xF7); } catch { }
                midiOutClose(dev); dev = IntPtr.Zero; State = "off (DAW mode off, free for Ableton)";
            }
        }

        public static void Show(Func<int, int, int[]> colourAt, bool player = false)
        {
            lock (ak)
            {
                if (!Open()) return;
                bool full = (DateTime.UtcNow - lastFull).TotalSeconds >= 1; if (full) lastFull = DateTime.UtcNow;
                for (int pad = 0; pad < 64; pad++)
                {
                    int[] c = colourAt(pad % 8, pad / 8); int m = Math.Max(c[0], Math.Max(c[1], c[2])), v = 0;
                    if (m >= 3)
                    {
                        int r = c[0] * 255 / m, g = c[1] * 255 / m, b = c[2] * 255 / m, best = 3, bestD = int.MaxValue;
                        foreach (var p in Pal) { int d = (p[1] - r) * (p[1] - r) + (p[2] - g) * (p[2] - g) + (p[3] - b) * (p[3] - b); if (d < bestD) { bestD = d; best = p[0]; } }
                        double pct = m * 100.0 / 255; int ch = 0;
                        for (int k = 1; k < Levels.Length; k++) if (Math.Abs(Levels[k] - pct) < Math.Abs(Levels[ch] - pct)) ch = k;
                        v = ch << 8 | best;
                    }
                    if (!full && shown[pad] == v) continue;
                    if (midiOutShortMsg(dev, (uint)((0x90 | (v >> 8)) | (pad << 8) | ((v & 0x7F) << 16))) != 0)
                    {
                        midiOutClose(dev); dev = IntPtr.Zero; State = "lost (unplugged?)"; return;
                    }
                    shown[pad] = v;
                }
            }
        }
    }

    static class Hand
    {
        public static volatile bool Taken, Manual, BackAsked;
        public static DateTime GaveBack = DateTime.MinValue;
        static readonly object hk = new object();

        public static void Take(bool manual)
        {
            Manual = manual;
            lock (hk)
            {
                if (Taken) return;
                Taken = true;
                ThreadPool.QueueUserWorkItem(_ => { try { GoveeCloud.Remember(); } catch { } });
                Govee.PowerOn(); GoveeBle.PowerOn();
            }
        }

        public static void Back()
        {
            bool was;
            lock (hk) { was = Taken; if (!was && !GoveeCloud.Saved) return; Taken = false; Manual = false; }
            Apc64.Release();
            Razer.Close(); Corsair.Close();
            GoveeBle.LetGo();
            GoveeCloud.Restore(was);
            GaveBack = DateTime.UtcNow;
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(600); if (!Taken) { Razer.Close(); Corsair.Close(); GoveeBle.LetGo(); } });
            Console.WriteLine("Lights given back to their own apps.");
        }
    }

    static class Game
    {
        public static volatile bool Running; public static volatile int Pid;
        public static bool Dbd { get { return Sync.Dbd == "on" || (Sync.Dbd == "auto" && Running); } }
        const string SteamApp = "381210";
        static long logAt = -1; static DateTime launchUntil = DateTime.MinValue;
        static bool SteamLaunched()
        {
            try
            {
                string sp = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                if (string.IsNullOrEmpty(sp)) return false;
                string f = Path.Combine(sp.Replace('/', '\\'), "logs", "console_log.txt");
                if (!File.Exists(f)) return false;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (logAt < 0 || fs.Length < logAt) { logAt = fs.Length; return false; }
                    if (fs.Length == logAt) return false;
                    fs.Seek(logAt, SeekOrigin.Begin);
                    var buf = new byte[Math.Min(fs.Length - logAt, 1 << 20)]; int n = fs.Read(buf, 0, buf.Length); logAt += n;
                    string s = Encoding.UTF8.GetString(buf, 0, n);
                    return s.Contains("rungameid/" + SteamApp) || s.Contains("GameAction [AppID " + SteamApp + ",");
                }
            }
            catch { return false; }
        }
        public static void Watch()
        {
            bool seenProcess = false;
            while (true)
            {
                bool now = false;
                try
                {
                    foreach (var p in System.Diagnostics.Process.GetProcesses())
                    {
                        try { if (p.ProcessName.StartsWith("DeadByDaylight", StringComparison.OrdinalIgnoreCase)) { now = true; Pid = p.Id; } } catch { }
                        p.Dispose();
                    }
                }
                catch { }
                if (SteamLaunched()) { launchUntil = DateTime.UtcNow.AddSeconds(90); seenProcess = false; }
                if (now) seenProcess = true;
                else if (seenProcess) launchUntil = DateTime.MinValue;
                bool was = Running; Running = now || DateTime.UtcNow < launchUntil;
                if (was && !Running && Sync.Dbd != "auto") Sync.Apply(new Dictionary<string, object> { { "dbd", "auto" } }, true);
                Thread.Sleep(500);
            }
        }
    }

    static class DbdEyes
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out WinRect r);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        struct WinRect { public int L, T, R, B; }
        public static volatile string GensLeft = "", Last = "", Problem = ""; public static volatile bool Looking; public static int Reads;
        public static volatile bool InMatch; static DateTime matchSeen = DateTime.MinValue;
        static double[][] shapes; static string[] shapeNames; static Windows.Media.Ocr.OcrEngine ocr;
        static string File { get { return Path.Combine(DbdSurvivorLedSync.Home, "dbd-counter-shapes-20261129.json"); } }

        static void Load()
        {
            try
            {
                var d = Json.Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(File));
                shapeNames = ((System.Collections.ArrayList)d["names"]).Cast<object>().Select(Convert.ToString).ToArray();
                shapes = ((System.Collections.ArrayList)d["templates"]).Cast<System.Collections.ArrayList>().Select(a => a.Cast<object>().Select(Convert.ToDouble).ToArray()).ToArray();
            }
            catch (Exception e) { Problem = "no generator counter shapes yet (" + e.Message + ")"; }
            try { ocr = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages(); if (ocr == null) Problem = "Windows has no text recognition language"; }
            catch (Exception e) { Problem = "Windows' text recognition: " + e.Message; }
        }

        public static void Run()
        {
            try { SetProcessDPIAware(); } catch { }
            Load();
            string stable = "", last = "", seen = ""; int same = 0; DateTime counterSeen = DateTime.MinValue, nextRead = DateTime.MinValue, lastGreat = DateTime.MinValue;
            int prevGreats = 0, tick = 0; bool prevGreatTop = false, escaped = false, collapse = false, intro = false, carried = false, carryOn = false; DateTime lastWiggle = DateTime.MinValue, freedAt = DateTime.MinValue; int collapseReads = 0, collapseGone = 0; var prevRewards = new HashSet<string>();
            DateTime lastReward = DateTime.MinValue, nextToast = DateTime.MinValue, lastAchievement = DateTime.MinValue; int prevGreatPoints = -1, prevGoods = 0; bool prevProt = false; var prevEvents = new HashSet<string>(); var eventAt = new Dictionary<string, DateTime>();
            var prevTotems = new HashSet<string>(); DateTime lastTotem = DateTime.MinValue; bool prevChaseEscaped = false, prevStun = false, sawNone = false; int noCounter = 0;
            string label = ""; DateTime labelFirst = DateTime.MinValue, labelLast = DateTime.MinValue; int labelGone = 0; bool flip = false;
            while (true)
            {
                Thread.Sleep(125);
                try
                {
                    Looking = false;
                    if (Sync.DbdLook != "on" || !Game.Running || Themes.Doing != "dbd-sync") { Thread.Sleep(750); continue; }
                    IntPtr fg = GetForegroundWindow(); uint pid; GetWindowThreadProcessId(fg, out pid);
                    if ((int)pid != Game.Pid) continue;
                    WinRect w; if (!GetWindowRect(fg, out w) || w.R - w.L < 640) continue;
                    double s = (w.R - w.L) / 1920.0; Looking = true; Reads++;

                    if (shapes != null)
                    {
                        string now;
                        using (var b = Grab(w, s, 96, 798, 48, 60)) now = Classify(CounterFeature(b, s));
                        if (now != "?") counterSeen = DateTime.UtcNow;
                        noCounter = now == "?" ? noCounter + 1 : 0;
                        if (noCounter >= 80) sawNone = true;
                        if (stable != "" && now != "?") sawNone = false;
                        same = now == last ? same + 1 : 0; last = now;
                        if (same == 1 && now != "?" && now != stable)
                        {
                            int was, got; bool wasDigit = int.TryParse(stable, out was), gotDigit = int.TryParse(now, out got);
                            if (now == "5" && (stable == "exit" || (wasDigit && was < 5) || (stable == "" && sawNone)))
                            { escaped = false; collapse = false; Fire("start-end"); }
                            else if (gotDigit && wasDigit && got < was) Fire("gen");
                            else if (now == "exit" && wasDigit) { Fire("gen"); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(1700); Fire("endgame"); }); }
                            stable = now; GensLeft = now;
                        }
                        if (stable != "" && (DateTime.UtcNow - counterSeen).TotalSeconds > 15 && GensLeft != "") { GensLeft = ""; }
                        if (stable != "" && (DateTime.UtcNow - counterSeen).TotalSeconds > 15) stable = "";
                    }

                    using (var b = Grab(w, s, 380, 30, 1160, 16))
                    {
                        bool on = OrangeShare(b) > 0.5; collapseReads = on ? collapseReads + 1 : 0;
                        if (collapseReads == 2 && !collapse) { collapse = true; Fire("collapse"); }
                        if (!on && collapse && ++collapseGone == 8) Moments.EndFlash("collapse"); else if (on) collapseGone = 0;
                    }

                    Portrait(w, s);

                    GenCheck(w, s);
                    if (ocr != null && InMatch && !carryOn && DateTime.UtcNow >= nextPrompt)
                    {
                        nextPrompt = DateTime.UtcNow.AddMilliseconds(250);
                        List<KeyValuePair<string, double>> prompt; using (var b = Grab(w, s, 840, 922, 320, 50)) prompt = Read(b, s);
                        if (prompt.Any(l => l.Key.Contains("HIDE")))
                        {
                            hideSeenAt = DateTime.UtcNow;
                            if (InLocker && (DateTime.UtcNow - lockerAt).TotalSeconds > 2) EndLocker();
                        }
                    }
                    if (InLocker && (DateTime.UtcNow - lockerAt).TotalMinutes > 10) EndLocker();
                    if (label != "" && label != "perk" && label != "struggle" && (DateTime.UtcNow - labelLast).TotalSeconds < 1.5) BarRead(w, s, label);

                    if (ocr != null && DateTime.UtcNow >= nextToast)
                    {
                        nextToast = DateTime.UtcNow.AddSeconds(1);
                        List<KeyValuePair<string, double>> toast; using (var b = Grab(w, s, 1500, 900, 420, 180)) toast = Read(b, s);
                        if (toast.Any(l => l.Key.Contains("ACHIEVEMENT")) && (DateTime.UtcNow - lastAchievement).TotalSeconds > 10)
                        { lastAchievement = DateTime.UtcNow; Moments.Play("achievement"); Last = "achievement at " + DateTime.Now.ToString("HH:mm:ss"); }
                    }

                    if (ocr == null || DateTime.UtcNow < nextRead) continue;
                    nextRead = DateTime.UtcNow.AddMilliseconds(110); flip = carried ? (++tick % 4 != 0) : !flip;
                    if (flip)
                    {
                        List<KeyValuePair<string, double>> lines; using (var b = Grab(w, s, 1440, 20, 380, 320)) lines = Read(b, s);
                        if (lines.Any(l => l.Key.Contains("WIGGLE")) && (DateTime.UtcNow - freedAt).TotalSeconds > 6)
                        { lastWiggle = DateTime.UtcNow; if (!carryOn) { carryOn = true; StartCarry(); } }
                        Func<string, bool> isGreat = t => t.Contains("GREAT") && (t.Contains("SKILL") || t.Contains("CHECK") || t.Contains("WIGGLE"));
                        int greats = lines.Count(l => isGreat(l.Key)); bool greatTop = lines.Any(l => isGreat(l.Key) && l.Value < 130);
                        if (carryOn) { greats = lines.Count(l => isGreat(l.Key) && l.Key.Contains("GREAT")); greatTop = lines.Any(l => isGreat(l.Key) && l.Key.Contains("GREAT") && l.Value < 80); }
                        int greatPoints = 0;
                        foreach (var l in lines) if (isGreat(l.Key) && l.Key.Contains("GREAT")) { int v; var d = new string(l.Key.Where(char.IsDigit).ToArray()); if (d.Length > 0 && d.Length < 7 && int.TryParse(d, out v)) greatPoints += v; }
                        bool pointsUp = carryOn && greatPoints > prevGreatPoints && prevGreatPoints >= 0;
                        prevGreatPoints = carryOn ? greatPoints : -1;
                        if ((greats > prevGreats || (greatTop && !prevGreatTop) || pointsUp) && (DateTime.UtcNow - lastGreat).TotalMilliseconds > 200)
                        {
                            lastGreat = DateTime.UtcNow;
                            if (carryOn) { if (Moments.Building != "carried") Moments.Build("carried", 16, false); Moments.CarryGreat(); }
                            else Fire("great");
                        }
                        prevGreats = greats; prevGreatTop = greatTop;
                        int goods = lines.Count(l => l.Key.Contains("GOOD") && (l.Key.Contains("SKILL") || l.Key.Contains("CHECK")));
                        if (goods > prevGoods && !carryOn) Fire("good");
                        prevGoods = goods;
                        var nowEvents = new HashSet<string>();
                        foreach (var l in lines)
                            foreach (var ev in ScoreEvents)
                                if (l.Key.Contains(ev[0])) { nowEvents.Add(ev[1]); break; }
                        foreach (var m in nowEvents)
                            if (!prevEvents.Contains(m) && (!eventAt.ContainsKey(m) || (DateTime.UtcNow - eventAt[m]).TotalSeconds > 3))
                            {
                                eventAt[m] = DateTime.UtcNow;
                                if (m == "free") { freedAt = DateTime.UtcNow; if (carryOn) { carryOn = false; Moments.StopBuild("carried"); } }
                                Fire(m);
                            }
                        prevEvents = nowEvents;
                        bool protNow = lines.Any(l => l.Key.Contains("PROTECTION"));
                        if (protNow && !prevProt) Fire("protection");
                        prevProt = protNow;
                        bool introNow = stable == "" && lines.Any(l => l.Key.Contains("MATCH DETAILS") || (l.Key.Contains("MATCH") && l.Key.Contains("DETAIL")));
                        if (introNow && !intro) { escaped = false; collapse = false; Fire("start"); }
                        intro = introNow || (intro && stable == "");
                        if (intro || (DateTime.UtcNow - counterSeen).TotalSeconds < 5) matchSeen = DateTime.UtcNow;
                        InMatch = (DateTime.UtcNow - matchSeen).TotalSeconds < 90;
                        bool chaseEscaped = lines.Any(l => l.Key.Contains("ESCAPED")) && lines.Any(l => l.Key.Contains("CHASE"));
                        if (chaseEscaped && !prevChaseEscaped && Moments.Holding == "chase") Fire("chase-end");
                        prevChaseEscaped = chaseEscaped;
                        if (!escaped && (lines.Any(l => l.Key.Contains("SURVIVED")) || (!chaseEscaped && stable == "exit" && lines.Any(l => l.Key.Contains("ESCAPED")))))
                        { escaped = true; Fire("escape"); }
                        bool stunNow = lines.Any(l => l.Key.Contains("KILLER") && (l.Key.Contains("STUN") || l.Key.Contains("BLIND")));
                        if (stunNow && !prevStun) Fire("stun");
                        prevStun = stunNow;
                        Func<string, string> letters = t => new string(t.Where(char.IsLetter).ToArray());
                        Func<string, bool> isScore = t =>
                        {
                            string a = letters(t); if (a.Length < 4) return false;
                            if (t.Contains("KILLER") || t.Contains("POWER") || t.Contains("MATCH") || t.Contains("DETAIL")) return false;
                            if (isGreat(t) || t.Contains("SURVIVED") || t.Contains("TOTEM") || t.Contains("STUN") || t.Contains("BLIND")) return false;
                            if (t.Contains("GOOD") || t.Contains("PROTECTION")) return false;
                            if (ScoreEvents.Any(ev => t.Contains(ev[0]))) return false;
                            if (t.Contains("ESCAPED") && !lines.Any(l => l.Key.Contains("CHASE"))) return false;
                            return true;
                        };
                        var rewards = new HashSet<string>(lines.Select(l => l.Key).Where(isScore).Select(letters));
                        var fresh = rewards.Where(r => !prevRewards.Contains(r)).ToList();
                        if (fresh.Count > 0 && (DateTime.UtcNow - lastReward).TotalSeconds > 4)
                        { lastReward = DateTime.UtcNow; Fire(fresh.Any(r => r.Contains("CHEST")) ? "chest" : "reward"); }
                        prevRewards = rewards;
                        var totems = new HashSet<string>(lines.Select(l => l.Key).Where(t => t.Contains("TOTEM")));
                        if (totems.Any(t => !prevTotems.Contains(t)) && (DateTime.UtcNow - lastTotem).TotalSeconds > 8) { lastTotem = DateTime.UtcNow; Fire("totem"); }
                        prevTotems = totems;
                        seen = string.Join(" / ", lines.Select(l => l.Key).Take(4));
                    }
                    else
                    {
                        string text; using (var b = Grab(w, s, 780, 828, 420, 56)) text = string.Join(" ", Read(b, s).Select(l => l.Key));
                        carried = text.Contains("WIGGLE");
                        actionText = text; actionAt = DateTime.UtcNow;
                        if (carried && (DateTime.UtcNow - freedAt).TotalSeconds > 6) { lastWiggle = DateTime.UtcNow; if (!carryOn) { carryOn = true; StartCarry(); } }
                        if (carryOn && !carried)
                        {
                            List<KeyValuePair<string, double>> mid; using (var b = Grab(w, s, 860, 495, 200, 60)) mid = Read(b, s);
                            if (mid.Any(l => l.Key.Contains("SPACE"))) lastWiggle = DateTime.UtcNow;
                        }
                        if (carryOn && (DateTime.UtcNow - lastWiggle).TotalSeconds > 3) { carryOn = false; Moments.StopBuild("carried"); }
                        string kind = text.Contains("INVOCATION") ? "perk" : text.Contains("CLEANSE") && text.Contains("TOTEM") ? "totem"
                            : text.Contains("UNHOOK") ? "unhook" : text.Contains("SABOTAGE") ? "sabotage"
                            : text.Contains("STRUGGLE") ? "struggle" : text.Contains("MEND") ? "mend" : text.Contains("RECOVER") ? "recover" : text.Contains("BLESS") ? "bless"
                            : text.Contains("REPAIR") ? "gen" : text.Contains("HEAL") ? "heal" : text.Contains("CHEST") || text.Contains("SEARCH") ? "chest"
                            : text.Contains("OPEN") || text.Contains("EXIT GATE") ? "gate" : "";
                        string kk = Killers.BarKind(text); if (kk != null && kind != "perk" && kind != "totem" && kind != "struggle") kind = kk;
                        DateTime now2 = DateTime.UtcNow;
                        if (kind != "")
                        {
                            if (kind != "struggle") EndLocker();
                            if (kind != label || (now2 - labelLast).TotalSeconds > 4) { labelFirst = now2; if (kind == "struggle") Fire("struggle"); if (kind == "perk") Moments.Build("perk", Moments.PerkSeconds(), false); }
                            label = kind; labelLast = now2; labelGone = 0;
                            if (kind != "perk" && kind != "struggle") { if (Moments.Building != kind + "-fill") BarRead(w, s, kind); Moments.Fill(kind + "-fill", labelFirst); }
                        }
                        else if (label != "" && ++labelGone >= 2)
                        {
                            double held = (labelLast - labelFirst).TotalSeconds;
                            if (label == "perk" && held >= 25) Fire("perk-done"); else if (label == "perk") Moments.StopBuild("perk");
                            if (label == "totem" && held >= 8 && (now2 - lastTotem).TotalSeconds > 8) { lastTotem = now2; Fire("totem"); }
                            if (label == "struggle") Fire("struggle-end");
                            if (label == "mend" && held >= 8) Fire("mend");
                            if (label == "bless" && held >= 10) Fire("bless");
                            if (label == "heal" && held >= 8) Fire("heal");
                            if (label == "gate" && held >= 12) Fire("gate");
                            if (label == "unhook" && held >= 0.5) Fire("rescue");
                            if (label == "sabotage" && held >= 1.5) Fire("sabotage");
                            var kRow = Killers.Of(label);
                            if (kRow != null && held >= kRow.Held && (!eventAt.ContainsKey(label) || (now2 - eventAt[label]).TotalSeconds > 3)) { eventAt[label] = now2; Fire(label); }
                            if (label != "perk" && label != "struggle") Moments.StopFill(label + "-fill");
                            label = "";
                        }
                    }
                }
                catch (Exception e) { Problem = "looking: " + e.Message; Thread.Sleep(1000); }
            }
        }

        static readonly string[][] ScoreEvents = Killers.Scores().Concat(new[] {
            new[] { "SAFE HOOK RESCUE", "safe-rescue" }, new[] { "KILLER GRASP RESCUE", "grasp-rescue" }, new[] { "KILLER GRASP ESCAPE", "free" },
            new[] { "LATE HOOK RESCUE", "rescue" }, new[] { "HOOK RESCUE", "rescue" }, new[] { "HOOK SABOTAGE", "sabotage" }, new[] { "HOOK ESCAPE", "self-unhook" },
            new[] { "INVOCATION COMPLETED", "perk-done" }, new[] { "FULLY MENDED", "mend" }, new[] { "BASEMENT TIME", "basement" },
            new[] { "PALLET DROP", "pallet-drop" }, new[] { "DISTRACTION", "distraction" }, new[] { "OPEN HATCH", "open-hatch" },
            new[] { "QUICK UNLOCK", "chest" }, new[] { "KEEN EYE", "chest" }, new[] { "CLEANSING", "totem" }, new[] { "BLESSING", "bless" },
            new[] { "VAULT", "vault" }, new[] { "BOLD", "bold" } }).ToArray();
        public static volatile bool HeartOn; public static double HeartLevel, RawLowNow, RawMidNow, HeartBpm; static double thumpLevel;
        public static void Heart()
        {
            var thumps = new List<DateTime>(); double avg = 0, maxLow = 1e-6; DateTime lastThump = DateTime.MinValue; int lastStep = -1;
            while (true)
            {
                Thread.Sleep(25);
                try
                {
                    double[] b5, b15; int beats;
                    if (Themes.Doing != "dbd-sync" || !Game.Running) { if (HeartOn) { HeartOn = false; } Thread.Sleep(500); continue; }
                    Ears.Read(out b5, out b15, out beats);
                    if (!Ears.Fresh) continue;
                    double low = Ears.RawLow, mid = Ears.RawMid; DateTime now = DateTime.UtcNow;
                    avg = avg * 0.975 + low * 0.025;
                    maxLow = Math.Max(low, maxLow * 0.9992);
                    RawLowNow = low; RawMidNow = mid;
                    if (low > avg * 1.8 && low > mid * 3 && low > 1e-4 && (now - lastThump).TotalSeconds >= 0.25)
                    {
                        double gap = (now - lastThump).TotalSeconds; lastThump = now;
                        if (gap > 1.5) thumps.Clear(); thumps.Add(now);
                        if (thumps.Count >= 3 && (now - thumps[thumps.Count - 3]).TotalSeconds <= 3) HeartOn = true;
                    }
                    if (HeartOn && (now - lastThump).TotalSeconds > 2.5) { HeartOn = false; thumps.Clear(); if (Moments.Resting) Moments.RestNow(); }
                    HeartLevel = Math.Min(1, low / Math.Max(1e-6, maxLow));
                    if (thumps.Count >= 2) { var gaps = new List<double>(); for (int i = 1; i < thumps.Count; i++) gaps.Add((thumps[i] - thumps[i - 1]).TotalSeconds); gaps.Sort(); HeartBpm = Math.Round(60 / gaps[gaps.Count / 2]); }
                    if (!HeartOn || !InMatch || !Moments.Resting || Sync.DbdOff.Contains("heartbeat")) { lastStep = -1; continue; }
                    if ((now - lastThump).TotalMilliseconds < 30) thumpLevel = HeartLevel;
                    double period = HeartBpm > 0 ? 60.0 / HeartBpm : 0.8, f = thumpLevel * Math.Exp(-(now - lastThump).TotalSeconds / Math.Max(0.08, period * 0.35));
                    int st = (int)(f * 40);
                    if (st != lastStep) { lastStep = st; Moments.HeartRoom(0.04 + 0.96 * st / 40.0); }
                }
                catch { }
            }
        }

        public static volatile bool InLocker; static DateTime lockerAt = DateTime.MinValue, hideSeenAt = DateTime.MinValue, nextPrompt = DateTime.MinValue;
        static void EndLocker() { if (!InLocker) return; InLocker = false; Fire("locker-end"); }
        static void StartCarry()
        {
            if (!InLocker) { Moments.Build("carried", 16, false); return; }
            InLocker = false; Moments.Play("locker-end"); Fire("locker-grab");
            double wait = Moments.LengthFor("locker-grab");
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep((int)(Math.Min(5, wait) * 1000)); Moments.Build("carried", 16, false); });
        }
        static readonly HashSet<string> OutOfLocker = new HashSet<string> { "hit", "downed", "hook", "picked-up", "escape", "dead" };
        static void Fire(string moment)
        {
            if (InLocker && OutOfLocker.Contains(moment)) EndLocker();
            if (moment == "start" && Moments.Holding == "dead") Moments.Play("dead-end");
            if (!InMatch && moment != "start" && moment != "start-end") { Last = moment + " skipped (not in a match) at " + DateTime.Now.ToString("HH:mm:ss"); return; }
            string said = Moments.Play(moment);
            Last = moment + " at " + DateTime.Now.ToString("HH:mm:ss");
            Console.WriteLine("DBD saw: " + moment + " (" + said + ")");
        }

        public static volatile bool Claws; public static volatile int Row = -1;
        static int Me = -1; static DateTime nextName = DateTime.MinValue, nameSeen = DateTime.MinValue;
        static double[][] faceTpl; static int clawOn, clawOff = 99; static string look = "", seen = ""; static int seenReads;
        static readonly string[] mateLook = { "", "", "" }, mateSeen = { "", "", "" }; static readonly int[] mateReads = new int[3];
        public static volatile string Look = "";

        static void Portrait(WinRect w, double s)
        {
            if (faceTpl == null)
            {
                try
                {
                    var d = Json.Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(Path.Combine(Path.GetDirectoryName(File), "dbd-portrait-faces-20261129.json")));
                    faceTpl = new[] { "injured", "dying", "carried", "hooked" }.Select(k => ((System.Collections.ArrayList)d[k]).Cast<object>().Select(Convert.ToDouble).ToArray()).ToArray();
                }
                catch (Exception e) { Problem = "no portrait looks yet (" + e.Message + ")"; faceTpl = new double[0][]; }
            }
            if (ocr != null && DateTime.UtcNow >= nextName)
            {
                nextName = DateTime.UtcNow.AddSeconds(2);
                List<KeyValuePair<string, double>> names; using (var b = Grab(w, s, 180, 420, 280, 380)) names = Read(b, s);
                // Your own row: found by your DBD name (settings "player_name"); with no name set, the top row (the
                // game lists you first unless a name moves it).
                string want = (Sync.PlayerName ?? "").Replace(" ", "").ToUpperInvariant();
                var mine = want.Length == 0 ? new List<KeyValuePair<string, double>>() : names.Where(n => n.Key.Replace(" ", "").Contains(want)).ToList();
                if (want.Length == 0 && names.Count >= 2) { if (Me != 0) { look = ""; seen = ""; seenReads = 0; } Me = 0; nameSeen = DateTime.UtcNow; }
                if (mine.Count == 1)
                {
                    int row = (int)Math.Round((420 + mine[0].Value - 467) / 88.0);
                    if (row >= 0 && row <= 3) { if (row != Me) { look = ""; seen = ""; seenReads = 0; } Me = row; nameSeen = DateTime.UtcNow; }
                }
                if ((DateTime.UtcNow - nameSeen).TotalSeconds > 20) Me = -1;
            }
            Row = Me;
            if (Me < 0) { Claws = false; return; }
            double l, r; int dy = 88 * Me;
            using (var b = Grab(w, s, 68, 452 + dy, 26, 44)) l = Ridge(Sample(b, 26, 44, false));
            using (var b = Grab(w, s, 160, 452 + dy, 26, 44)) r = Ridge(Sample(b, 26, 44, false));
            if (l >= 0.02 && r >= 0.02) { clawOn++; clawOff = 0; } else { clawOn = 0; clawOff++; }
            Claws = clawOn >= 2;
            if (GensLeft != "" && clawOn >= 3 && Moments.Holding != "chase") Fire("chase");
            else if (Moments.Holding == "chase" && clawOff >= 40) Fire("chase-end");
            if (faceTpl.Length < 4) return;

            string now = FaceLook(w, s, Me, true);
            if (now == seen) seenReads++; else { seen = now; seenReads = 1; }
            if (seenReads == 3 && now != look)
            {
                string was = look; look = now; Look = now;
                if (was == "healthy" && now == "injured") Fire("hit");
                else if (now == "down") Fire("downed");
                else if (now == "hooked") Fire("hook");
                else if (was == "down" && now == "injured") { Fire("downed-end"); Fire("picked-up"); }
                else if (was == "hooked" && now == "injured") { Fire("hook-end"); Fire("unhooked"); }
                else if (was == "hooked") { Fire("hook-end"); Fire("dead"); }
                else if (was == "down") { Fire("downed-end"); Fire("mori"); double ml = Moments.LengthFor("mori"); ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep((int)(ml * 1000)); if (Moments.Playing == "mori" || Moments.Playing == null) Fire("dead"); }); }
            }
            for (int m = 0; m < 3; m++)
            {
                string mn = FaceLook(w, s, m < Me ? m : m + 1, false);
                if (mn == mateSeen[m]) mateReads[m]++; else { mateSeen[m] = mn; mateReads[m] = 1; }
                if (mateReads[m] == 3 && mn != mateLook[m])
                {
                    if (mn == "hooked" && mateLook[m] != "") Fire("mate-hook");
                    if (mateLook[m] == "hooked") { int row = m < Me ? m : m + 1; WinRect ww = w; double ss = s; ThreadPool.QueueUserWorkItem(_ => SavePortraits(ww, ss, row)); }
                    mateLook[m] = mn;
                }
            }
        }

        static void SavePortraits(WinRect w, double s, int row)
        {
            try
            {
                string dir = Path.Combine(DbdSurvivorLedSync.Home, "learn-portraits");
                Directory.CreateDirectory(dir);
                for (int i = 0; i < 6; i++)
                {
                    using (var b = Grab(w, s, 60, 405 + 88 * row, 300, 100)) b.Save(Path.Combine(dir, "mate-off-hook-row" + row + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                    Thread.Sleep(500);
                }
            }
            catch { }
        }

        static string FaceLook(WinRect w, double s, int row, bool hers)
        {
            double[] f; using (var b = Grab(w, s, 98, 425 + 88 * row, 64, 64)) f = Sample(b, 64, 64, true);
            double injured = Ncc(f, faceTpl[0]), dying = Ncc(f, faceTpl[1]), carried = Ncc(f, faceTpl[2]), hooked = Ncc(f, faceTpl[3]);
            if (hooked >= 0.9) return "hooked";
            if (!hers) return "other";
            if (injured >= 0.88) return "injured";
            if (injured < 0.48 && Math.Max(dying, carried) >= 0.55) return "down";
            return "healthy";
        }

        static double[] Sample(System.Drawing.Bitmap b, int w, int h, bool red)
        {
            var px = Pixels(b); int bw = b.Width, bh = b.Height; var o = new double[w * h];
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++)
            {
                int c = px[Math.Min(bh - 1, j * bh / h) * bw + Math.Min(bw - 1, i * bw / w)];
                int rr = (c >> 16) & 255, g = (c >> 8) & 255, bl = c & 255;
                o[j * w + i] = red ? Math.Max(0, rr - Math.Max(g, bl)) : Math.Min(rr, Math.Min(g, bl));
            }
            return o;
        }

        static double Ridge(double[] a)
        {
            var srt = (double[])a.Clone(); Array.Sort(srt); double med = srt[srt.Length / 2]; int n = 0;
            foreach (double v in a) if (v > med + 40 && v > 60) n++;
            return (double)n / a.Length;
        }

        static double Ncc(double[] a, double[] t)
        {
            int n = Math.Min(a.Length, t.Length); double ma = 0, mt = 0; for (int i = 0; i < n; i++) { ma += a[i]; mt += t[i]; } ma /= n; mt /= n;
            double sa = 0, st = 0, sat = 0; for (int i = 0; i < n; i++) { double da = a[i] - ma, dt = t[i] - mt; sa += da * da; st += dt * dt; sat += da * dt; }
            return sa < 1e-6 || st < 1e-6 ? 0 : sat / Math.Sqrt(sa * st);
        }

        public static volatile string BarNow = "";
        static volatile string actionText = ""; static DateTime actionAt = DateTime.MinValue, lastMiss = DateTime.MinValue;
        static readonly Queue<KeyValuePair<DateTime, int>> fills = new Queue<KeyValuePair<DateTime, int>>(); static int dropReads;

        static void GenCheck(WinRect w, double s)
        {
            DateTime now = DateTime.UtcNow;
            if (!actionText.Contains("REPAIR") || (now - actionAt).TotalSeconds > 1.5) { fills.Clear(); dropReads = 0; BarNow = ""; return; }
            int fill, track; using (var b = Grab(w, s, 790, 858, 430, 24)) BarFill(b, s, out fill, out track);
            BarNow = fill + "/" + track;
            if (track < 230) { dropReads = 0; return; }
            while (fills.Count > 0 && (now - fills.Peek().Key).TotalSeconds > 2) fills.Dequeue();
            int top = fills.Count > 0 ? fills.Max(f => f.Value) : fill;
            if (top - fill >= 12)
            {
                if (++dropReads >= 2) { fills.Clear(); dropReads = 0; if ((now - lastMiss).TotalSeconds > 3) { lastMiss = now; Fire("miss"); } }
                return;
            }
            dropReads = 0; fills.Enqueue(new KeyValuePair<DateTime, int>(now, fill));
        }

        const double BarFull = 297;
        static void BarRead(WinRect w, double s, string kind)
        {
            int fill, track; using (var b = Grab(w, s, 790, 858, 430, 24)) BarFill(b, s, out fill, out track);
            if (track < 230) return;
            Moments.Bar = new Moments.BarSeen(kind + "-fill", Math.Min(1, fill / BarFull), DateTime.UtcNow);
        }

        static void BarFill(System.Drawing.Bitmap b, double s, out int fill, out int track)
        {
            var px = Pixels(b); int W = b.Width, H = b.Height; double f = 0, t = 0;
            Func<int, int, int, double> avg = (x, y0, y1) =>
            {
                int a = Math.Max(0, (int)(y0 * s)), z = Math.Min(H - 1, (int)((y1 + 1) * s) - 1); double sum = 0; int n = 0;
                for (int y = a; y <= z; y++) { int c = px[y * W + x]; sum += (((c >> 16) & 255) + ((c >> 8) & 255) + (c & 255)) / 3.0; n++; }
                return n == 0 ? 0 : sum / n;
            };
            for (int x = 0; x < W; x++)
            {
                double mid = avg(x, 11, 15), around = (avg(x, 3, 5) + avg(x, 20, 22)) / 2, c = mid - around;
                if (mid > 95 && c > 50) f++;
                if (c > 18) t++;
            }
            fill = (int)Math.Round(f / s); track = (int)Math.Round(t / s);
        }

        static System.Drawing.Bitmap Grab(WinRect w, double s, int x, int y, int wd, int ht)
        {
            int pw = Math.Max(1, (int)(wd * s)), ph = Math.Max(1, (int)(ht * s));
            var b = new System.Drawing.Bitmap(pw, ph, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(w.L + (int)(x * s), w.T + (int)(y * s), 0, 0, new System.Drawing.Size(pw, ph));
            return b;
        }

        static int[] Pixels(System.Drawing.Bitmap b)
        {
            var d = b.LockBits(new System.Drawing.Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var px = new int[b.Width * b.Height]; Marshal.Copy(d.Scan0, px, 0, px.Length); b.UnlockBits(d); return px;
        }

        static double[] CounterFeature(System.Drawing.Bitmap b, double s)
        {
            var px = Pixels(b); int W = b.Width, H = b.Height; var v = new double[24 * 30];
            for (int j = 0; j < 30; j++)
                for (int i = 0; i < 24; i++)
                {
                    int x0 = (int)(i * 2 * s), x1 = Math.Min(W, Math.Max(x0 + 1, (int)((i * 2 + 2) * s))), y0 = (int)(j * 2 * s), y1 = Math.Min(H, Math.Max(y0 + 1, (int)((j * 2 + 2) * s)));
                    double sum = 0; int n = 0;
                    for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { int c = px[y * W + x]; sum += Math.Min((c >> 16) & 255, Math.Min((c >> 8) & 255, c & 255)); n++; }
                    v[j * 24 + i] = n > 0 ? sum / n : 0;
                }
            double m = v.Average(); for (int k = 0; k < v.Length; k++) v[k] -= m;
            double norm = Math.Sqrt(v.Sum(x => x * x)); if (norm > 1e-6) for (int k = 0; k < v.Length; k++) v[k] /= norm;
            return v;
        }

        static string Classify(double[] f)
        {
            double best = -2, second = -2; int bi = -1;
            for (int t = 0; t < shapes.Length; t++)
            {
                double sc = 0; for (int k = 0; k < f.Length && k < shapes[t].Length; k++) sc += f[k] * shapes[t][k];
                if (sc > best) { second = best; best = sc; bi = t; } else if (sc > second) second = sc;
            }
            return best > 0.5 && best - second > 0.08 ? shapeNames[bi] : "?";
        }

        static double OrangeShare(System.Drawing.Bitmap b)
        {
            var px = Pixels(b); int hits = 0;
            foreach (int c in px) { int r = (c >> 16) & 255, g = (c >> 8) & 255, bl = c & 255; if (r > 170 && g > 60 && g < 200 && bl < 100 && r - bl > 100) hits++; }
            return px.Length == 0 ? 0 : (double)hits / px.Length;
        }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out WinPoint p);
        struct WinPoint { public int X, Y; }
        public static void Clicks()
        {
            bool was = false, spaceWas = false; DateTime lastPlay = DateTime.MinValue, lastReady = DateTime.MinValue;
            while (true)
            {
                Thread.Sleep(10);
                try
                {
                    bool sp = (GetAsyncKeyState(0x20) & 0x8000) != 0, spPress = sp && !spaceWas; spaceWas = sp;
                    if (spPress && Game.Running && Themes.Doing == "dbd-sync")
                    {
                        if (!InLocker && (DateTime.UtcNow - hideSeenAt).TotalSeconds < 0.8) { InLocker = true; lockerAt = DateTime.UtcNow; Fire("locker"); }
                        else if (InLocker && (DateTime.UtcNow - lockerAt).TotalSeconds > 1.0) EndLocker();
                    }
                    bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0, press = down && !was; was = down;
                    bool dead = Moments.Holding == "dead";
                    if (!press || ocr == null || (InMatch && !dead) || !Game.Running || Themes.Doing != "dbd-sync" || Sync.DbdLook != "on") continue;
                    if ((DateTime.UtcNow - lastPlay).TotalSeconds < 2 && (DateTime.UtcNow - lastReady).TotalSeconds < 2) continue;
                    IntPtr fg = GetForegroundWindow(); uint pid; GetWindowThreadProcessId(fg, out pid);
                    if ((int)pid != Game.Pid) continue;
                    WinRect w; WinPoint p; if (!GetWindowRect(fg, out w) || w.R - w.L < 640 || !GetCursorPos(out p)) continue;
                    double s = (w.R - w.L) / 1920.0; int cx = (int)((p.X - w.L) / s), cy = (int)((p.Y - w.T) / s);
                    List<KeyValuePair<string, double>> lines; using (var b = Grab(w, s, Math.Max(0, cx - 200), Math.Max(0, cy - 60), 400, 120)) lines = Read(b, s);
                    Func<string, bool> isPlay = t => { string u = new string(t.Where(char.IsLetter).ToArray()); return u.Contains("PLAY") && !u.Contains("PLAYER") && !u.Contains("DISPLAY") && !u.Contains("REPLAY"); };
                    Func<string, bool> isReady = t => { string u = new string(t.Where(char.IsLetter).ToArray()); return u.Contains("READY") && !u.Contains("UNREADY") && !u.Contains("NOTREADY") && !u.Contains("ALREADY"); };
                    if (dead && lines.Any(l => { string u = new string(l.Key.Where(char.IsLetter).ToArray()); return u.Contains("MENU") || u.Contains("CONTINUE") || u.Contains("LEAVE"); }))
                    { Moments.Play("dead-end"); Last = "back to the menu at " + DateTime.Now.ToString("HH:mm:ss"); continue; }
                    if (dead && InMatch) continue;
                    bool playOk = (DateTime.UtcNow - lastPlay).TotalSeconds >= 2, readyOk = (DateTime.UtcNow - lastReady).TotalSeconds >= 2;
                    if (dead && lines.Any(l => isPlay(l.Key) || isReady(l.Key))) Moments.Play("dead-end");
                    if (playOk && lines.Any(l => isPlay(l.Key))) { lastPlay = DateTime.UtcNow; Moments.Play("play"); Last = "play at " + DateTime.Now.ToString("HH:mm:ss"); }
                    else if (readyOk && lines.Any(l => isReady(l.Key))) { lastReady = DateTime.UtcNow; Moments.Play("ready"); Last = "ready at " + DateTime.Now.ToString("HH:mm:ss"); }
                }
                catch { }
            }
        }

        static List<KeyValuePair<string, double>> Read(System.Drawing.Bitmap b, double s)
        {
            var d = b.LockBits(new System.Drawing.Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            var bytes = new byte[d.Stride * b.Height]; Marshal.Copy(d.Scan0, bytes, 0, bytes.Length); b.UnlockBits(d);
            var wr = new DataWriter(); wr.WriteBytes(bytes);
            var sb = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(wr.DetachBuffer(), Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, b.Width, b.Height, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
            var op = ocr.RecognizeAsync(sb); DateTime end = DateTime.UtcNow.AddMilliseconds(2000);
            while (op.Status == AsyncStatus.Started) { if (DateTime.UtcNow > end) { op.Cancel(); return new List<KeyValuePair<string, double>>(); } Thread.Sleep(3); }
            if (op.Status != AsyncStatus.Completed) return new List<KeyValuePair<string, double>>();
            return op.GetResults().Lines.Select(l => new KeyValuePair<string, double>(l.Text.ToUpperInvariant(), l.Words.Count > 0 ? l.Words.Min(x => x.BoundingRect.Y) / s : 0)).ToList();
        }
    }

    static class Watch
    {
        const int PollLeaseSec = 90;
        static int open; static DateTime lastLook = DateTime.MinValue; static readonly object wk = new object();
        public static void Saw() { lock (wk) lastLook = DateTime.UtcNow; }
        public static bool Here { get { lock (wk) return open > 0 || (DateTime.UtcNow - lastLook).TotalSeconds < PollLeaseSec; } }
        public static Dictionary<string, object> Live()
        {
            lock (wk) return new Dictionary<string, object> { { "open", open > 0 || (DateTime.UtcNow - lastLook).TotalSeconds < PollLeaseSec }, { "streams", open },
                { "last_look_s", lastLook == DateTime.MinValue ? -1 : Math.Round((DateTime.UtcNow - lastLook).TotalSeconds, 1) } };
        }

        public static void Hold(TcpClient client, NetworkStream stream, string origin)
        {
            client.SendTimeout = 5000;
            string head = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream; charset=utf-8\r\nCache-Control: no-store\r\nConnection: keep-alive\r\nVary: Origin\r\n" +
                (origin != null ? "Access-Control-Allow-Origin: " + origin + "\r\nAccess-Control-Allow-Private-Network: true\r\n" : "") + "\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            lock (wk) open++;
            try
            {
                stream.Write(h, 0, h.Length);
                byte[] retry = Encoding.ASCII.GetBytes("retry: 3000\n\n"); stream.Write(retry, 0, retry.Length);
                DateTime sent = DateTime.MinValue;
                while (running)
                {
                    if (client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0) break;
                    if ((DateTime.UtcNow - sent).TotalSeconds >= 2)
                    {
                        string data = Json.Serialize(new Dictionary<string, object> { { "on", Themes.Current == "spotify-sync" }, { "doing", Themes.Doing }, { "dbd", Game.Dbd } });
                        byte[] b = Encoding.UTF8.GetBytes("event: here\ndata: " + data + "\n\n");
                        stream.Write(b, 0, b.Length); sent = DateTime.UtcNow;
                    }
                    Thread.Sleep(250);
                }
            }
            catch { }
            finally { lock (wk) { open--; if (open == 0) lastLook = DateTime.MinValue; } }
        }
    }

    public sealed class KillerRow
    {
        public string Killer, Name, Label, Bar, Colour, Pattern; public string[] Scores; public double Held, Hz, Length;
    }
    public static class Killers
    {
        static KillerRow R(string killer, string name, string label, string bar, string scores, double held, string colour, string pattern, double hz, double length)
        { return new KillerRow { Killer = killer, Name = name, Label = label, Bar = bar, Scores = scores == "" ? new string[0] : scores.Split('|'), Held = held, Colour = colour, Pattern = pattern, Hz = hz, Length = length }; }
        static readonly string Onryo = "The Onry" + (char)0x14D;
        static readonly string[] MoriKillers = { "The Trapper", "The Wraith", "The Hillbilly", "The Nurse", "The Shape", "The Hag", "The Doctor",
            "The Huntress", "The Cannibal", "The Nightmare", "The Pig", "The Clown", "The Spirit", "The Legion", "The Plague", "The Ghost Face",
            "The Demogorgon", "The Oni", "The Deathslinger", "The Executioner", "The Blight", "The Twins", "The Trickster", "The Nemesis",
            "The Cenobite", "The Artist", "The Onry" + (char)0x14D, "The Dredge", "The Mastermind", "The Knight", "The Skull Merchant",
            "The Singularity", "The Xenomorph", "The Good Guy", "The Unknown", "The Lich", "The Dark Lord", "The Houndmaster", "The Ghoul",
            "The Animatronic", "The Krasue", "The First" };
        public static bool IsMori(string n) { return n != null && n.StartsWith("mori-"); }
        static IEnumerable<KillerRow> Moris() { foreach (var k in MoriKillers) yield return R(k, "mori-" + new string(k.Substring(4).ToLowerInvariant().Select(ch => ch >= 'a' && ch <= 'z' ? ch : '-').ToArray()), "Memento Mori", "", "", 0, "red", "strobe", 60, 10); }
        public static readonly KillerRow[] Rows = Powers();
        static KillerRow[] Powers() { return new[] {
            R("The Animatronic", "anim-axe", "Removing the Fire Axe", "REMOVE+AXE", "FRIEND IN NEED|DO IT YOURSELF", 4, "orange", "strobe", 10, 1),
            R("The Animatronic", "anim-door", "Security Door travel", "", "DOOR TO DOOR", 0, "purple", "pulse", 2, 1),
            R("The Animatronic", "anim-cheese", "Caught him on camera", "", "SAY CHEESE", 0, "white", "strobe", 12, 1),
            R("The Artist", "artist-crows", "Repelling crows", "REPEL", "WING CLIPPER", 6, "purple", "strobe", 10, 1),
            R("The Blight", "blight-dodge", "Lethal Rush dodged", "", "LETHAL RUSH DODGED", 0, "white", "strobe", 12, 0.8),
            R("The Cenobite", "ceno-chain", "Chains broken", "", "TEAR ASUNDER|UNBOUND", 0, "red", "strobe", 10, 0.8),
            R("The Cenobite", "ceno-pickup", "Picked up the Lament Configuration", "", "PAIN OR PLEASURE", 0, "yellow", "pulse", 2, 1.5),
            R("The Cenobite", "ceno-box", "Solving the Lament Configuration", "SOLVE", "PUZZLE BOX SOLVED", 5, "yellow", "strobe", 10, 1.5),
            R("The Clown", "clown-cure", "Antidote (Invigorated or Cured)", "", "INVIGORATED|CURED", 0, "pink", "sparkle", 8, 1),
            R("The Deathslinger", "slinger-free", "Broke the Redeemer's chain", "", "TOO CLOSE FOR COMFORT|BREAKAWAY|CHAIN-BREAKER|CHAIN BREAKER", 0, "white", "strobe", 12, 1),
            R("The Deathslinger", "slinger-dodge", "Spear near-miss", "", "NEAR-MISS|NEAR MISS", 0, "white", "strobe", 12, 0.6),
            R("The Demogorgon", "demo-seal", "Sealing a Portal", "SEAL", "PORTAL SEALED", 5, "red", "strobe", 12, 1.5),
            R("The Doctor", "doc-snap", "Snapping out of Madness", "SNAP", "SNAPPED OUT", 10, "blue", "strobe", 14, 1),
            R("The Dredge", "dredge-lock", "Locking a Locker", "LOCK+LOCKER", "LOCKER LOCKED", 1, "purple", "strobe", 10, 1),
            R("The Dredge", "dredge-remnant", "Remnant destroyed", "", "REMNANT DESTROYED", 0, "white", "strobe", 12, 1),
            R("The Executioner", "pyramid-cage", "Cage of Atonement rescue", "", "SAFE CAGE RESCUE|CAGE RESCUE", 0, "red", "strobe", 10, 1.5),
            R("The First", "first-clock", "Setting the Grandfather Clock", "CLOCK", "CLOCK SETTER", 3, "red", "pulse", 2, 1.5),
            R("The First", "first-unbroken", "Escaped still unbroken", "", "STILL UNBROKEN", 0, "rgb", "solid", 0, 3),
            R("The Ghost Face", "ghost-reveal", "Revealed the Ghost Face", "", "REVEAL", 0, "white", "strobe", 12, 1),
            R("The Ghost Face", "ghost-outlast", "Outlasted his Mark", "", "OUTLAST", 0, "white", "pulse", 2, 1.5),
            R("The Ghoul", "ghoul-mark", "Kagune Mark removed", "", "MARK REMOVED", 0, "red", "strobe", 10, 1),
            R("The Hag", "hag-trap", "Wiping a Phantasm Trap", "WIPE", "DESTROY TRAP", 2, "green", "strobe", 10, 1),
            R("The Houndmaster", "hound-free", "Freed from the Dog", "", "DOG REPELLENT|DOG STUNNED", 0, "white", "strobe", 12, 1),
            R("The Houndmaster", "hound-dodge", "Chase Command dodged", "", "CHASE EVADER|NIPPING AT YOUR HEELS", 0, "white", "strobe", 12, 0.8),
            R("The Judgment", "judge-repent", "Removing Heresy at a Shrine", "SHRINE", "REPENTANCE", 20, "aqua", "strobe", 10, 1.5),
            R("The Judgment", "judge-rescue", "Rescued from Exile", "", "GOOD SAMARITAN|BEAR WITNESS|SENTENCE WELL-SERVED", 0, "white", "strobe", 12, 1.5),
            R("The Knight", "knight-flag", "Grabbed the Standard", "", "CAPTURE THE FLAG", 0, "yellow", "strobe", 12, 1),
            R("The Knight", "knight-hunt", "Outlasted the Hunt", "", "OUTLAST THE HUNT|GRACE UNDER FIRE", 0, "white", "pulse", 2, 1.5),
            R("The Krasue", "krasue-fungus", "Eating Glowing Fungus", "EAT+FUNGUS", "NATURAL REMEDY", 2, "green", "sparkle", 8, 1),
            R("The Krasue", "krasue-dodge", "Whip or spit dodged", "", "GUTSY EVASION|SPIT SIDESTEP", 0, "white", "strobe", 12, 0.8),
            R("The Lich", "lich-loot", "Magic Item loot", "", "LEGENDARY LOOT|COUNTERFEIT CACHE|GOT LOOT", 0, "rgb", "strobe", 10, 1.5),
            R("The Lich", "lich-vecna", "Wielding the Hand or Eye of Vecna", "", "TERRIBLE POWER|WIELDING EVIL", 0, "purple", "pulse", 2, 2),
            R("The Mastermind", "wesker-spray", "First Aid Spray (Uroboros cured)", "SPRAY", "SELF-INOCULATION|SELF INOCULATION|SPREAD THE CURE", 3, "green", "strobe", 10, 1),
            R("The Mastermind", "wesker-dodge", "Bound Attack dodged", "", "DASH DODGER", 0, "white", "strobe", 12, 0.8),
            R("The Nemesis", "nemesis-vaccine", "Vaccinating (T-Virus cured)", "VACCIN", "T-VIRUS CURE|VACCINE DONOR", 2, "green", "strobe", 10, 1),
            R("The Nemesis", "nemesis-zombie", "Zombie blinded or stunned", "", "ZOMBIE HUNTER|UNDEAD BLINDING", 0, "white", "strobe", 12, 0.8),
            R("The Nightmare", "freddy-wake", "Waking up", "WAKE", "WOKE UP|WAKE UP", 1.5, "yellow", "strobe", 12, 1),
            R(Onryo, "onryo-tv", "Turning off a TV", "TURN OFF", "TUNE OUT", 0.3, "blue", "strobe", 10, 0.8),
            R(Onryo, "onryo-tape", "Cursed Tape played back", "TAPE", "PLAYBACK|CURSE AVERTED", 0.5, "aqua", "strobe", 10, 1.5),
            R("The Pig", "pig-box", "Searching a Jigsaw Box", "BOX", "TRAP ESCAPE|MACABRE SEARCH", 10, "red", "strobe", 12, 2),
            R("The Plague", "plague-cleanse", "Cleansing at a Pool of Devotion", "CLEANSE", "PURIFY", 6, "green", "strobe", 10, 1),
            R("The Singularity", "sing-emp", "EMP used", "", "TEMPORAL REPAIR|SHORT CIRCUITED|BASHED BIOPOD|POD CRUSHER", 0, "blue", "strobe", 14, 1),
            R("The Skull Merchant", "skull-hack", "Hacking a drone", "HACK", "EXECUTE HACK|CLAW YOUR WAY OUT", 2, "green", "strobe", 12, 1),
            R("The Slasher", "jason-spike", "Extracting a spike", "EXTRACT", "EXTRACTION|EXTREME PIERCING|FIELD SURGERY", 3, "red", "strobe", 10, 1),
            R("The Trapper", "trapper-trap", "Disarming or rescuing from a trap", "DISARM", "TRAP DISARM|TRAP RESCUE", 2.5, "orange", "strobe", 10, 1),
            R("The Trickster", "trick-wound", "Laceration shaken off", "", "STAUNCHED WOUND|LEGENDARY COMEBACK", 0, "pink", "strobe", 10, 1),
            R("The Twins", "twins-victor", "Victor crushed or removed", "", "VICTOR CRUSHED", 0, "white", "strobe", 12, 1),
            R("The Unknown", "unknown-dispel", "Dispelling a Hallucination", "DISPEL", "DISPELLING|SCATHED ESCAPE", 3, "green", "strobe", 10, 1),
            R("The Xenomorph", "xeno-turret", "Placing or repairing a Flame Turret", "TURRET", "TURRET ON THE MOVE|TURRET DEPLOYED|TURRET REPAIR|TURRET PRODUCED", 1.5, "orange", "strobe", 10, 1),
        }; }
        public static KillerRow Of(string n) { if (n == null) return null; string b = n.EndsWith("-fill") ? n.Substring(0, n.Length - 5) : n; return Rows.FirstOrDefault(r => r.Name == b); }
        public static IEnumerable<string> Names() { foreach (var r in Rows) { if (r.Bar != "") yield return r.Name + "-fill"; yield return r.Name; } }
        public static string BarKind(string text) { var r = Rows.FirstOrDefault(x => x.Bar != "" && x.Bar.Split('+').All(w => text.Contains(w))); return r == null ? null : r.Name; }
        public static string[][] Scores() { return Rows.SelectMany(r => r.Scores.Select(s => new[] { s, r.Name })).OrderByDescending(x => x[0].Length).ToArray(); }
        public static Dictionary<string, string> Kinds() { var d = new Dictionary<string, string>(); foreach (var n in Names()) d[n] = Of(n).Colour; return d; }
        public static Dictionary<string, string> Patterns() { var d = new Dictionary<string, string>(); foreach (var r in Rows) { d[r.Name] = r.Pattern; if (r.Bar != "") d[r.Name + "-fill"] = "ramp-up"; } return d; }
        public static Dictionary<string, double> Hz() { var d = new Dictionary<string, double>(); foreach (var r in Rows) if (r.Hz > 0) d[r.Name] = r.Hz; return d; }
        public static Dictionary<string, double> Lengths() { var d = new Dictionary<string, double>(); foreach (var r in Rows) { d[r.Name] = r.Length; if (r.Bar != "") d[r.Name + "-fill"] = Math.Max(1, r.Held * 2); } return d; }
    }

    static class Moments
    {
        public static readonly string[] Names = new[] { "start", "start-end", "gen-fill", "gen", "great", "reward", "chest-fill", "chest", "achievement", "perk", "endgame", "gate-fill", "gate", "totem-fill", "totem", "escape",
            "hit", "miss", "stun", "free", "self-unhook", "mate-hook", "hatch", "picked-up", "unhooked", "carried",
            "chase", "chase-end", "downed", "downed-end", "hook", "hook-end", "mate-dead", "mate-dead-end", "dead", "dead-end",
            "heal-fill", "heal", "heal-end", "struggle-end", "heartbeat", "locker", "locker-end", "locker-grab", "exposed", "exposed-end", "collapse", "collapse-end", "mori",
            "good", "unhook-fill", "rescue", "sabotage-fill", "sabotage", "protection",
            "mend-fill", "mend", "recover-fill", "struggle", "bless-fill", "bless",
            "perk-done", "pallet-drop", "vault", "grasp-rescue", "distraction", "safe-rescue", "open-hatch", "basement", "bold", "play", "ready" }.Concat(Killers.Names()).ToArray();
        static readonly string[] States = { "start", "dead", "hook", "downed", "chase", "mate-dead", "collapse", "locker", "exposed", "near", "heal", "struggle" };
        public static readonly HashSet<string> Held = new HashSet<string> { "downed", "hook", "locker", "struggle", "chase", "dead" };
        public static double LengthFor(string n) { return LengthOf(n); }
        public static double HzFor(string n) { return HzOf(n); }
        static readonly Dictionary<string, string> Until = new Dictionary<string, string> {
            { "dead", "until you're back at the menu (Return to Menu, Continue, Leave, PLAY or READY)" },
            { "chase", "until the chase ends (the claws around your portrait go)" },
            { "downed", "until you're picked up, healed or hooked" }, { "hook", "until you're off the hook" },
            { "locker", "until you leave the locker" }, { "struggle", "until the struggle ends" } };
        static double HeldCap(string n) { return n == "downed" ? 240 : n == "hook" ? 150 : n == "locker" ? 600 : n == "chase" ? 180 : n == "dead" ? 900 : 90; }
        enum Kind { Red, White, Rgb, Aqua, Carried, Colour }
        public static readonly Dictionary<string, int[]> ColourNames = new Dictionary<string, int[]> {
            { "red", new[] { 255, 0, 0 } }, { "orange", new[] { 255, 120, 0 } }, { "yellow", new[] { 255, 230, 0 } }, { "green", new[] { 0, 255, 0 } },
            { "blue", new[] { 0, 60, 255 } }, { "white", new[] { 255, 255, 255 } }, { "purple", new[] { 150, 0, 255 } }, { "pink", new[] { 255, 30, 170 } },
            { "aqua", new[] { 0, 229, 255 } },
            { "black", new[] { 0, 0, 0 } } };
        public static int[] ColourOf(string n)
        {
            string k; if (!Sync.DbdKinds.TryGetValue(n, out k)) k = DefaultColour;
            int[] c; if (ColourNames.TryGetValue(k, out c)) return c;
            if (k.Length == 7 && k[0] == '#') try { return new[] { Convert.ToInt32(k.Substring(1, 2), 16), Convert.ToInt32(k.Substring(3, 2), 16), Convert.ToInt32(k.Substring(5, 2), 16) }; } catch { }
            return Red;
        }
        static string PatternOf(string n) { string v; return Sync.DbdPatterns.TryGetValue(n, out v) ? v : TypeOf(n) == "fill" ? "ramp-up" : HzOf(n) > 0 ? "strobe" : "solid"; }

        public const string DefaultColour = "white";
        public static void NoNone()
        {
            var kinds = new Dictionary<string, string>(Sync.DbdKinds); var off = new List<string>(Sync.DbdOff); bool changed = false;
            foreach (var n in Names.Where(x => !x.EndsWith("-end")))
                if (!kinds.ContainsKey(n)) { kinds[n] = DefaultColour; if (!off.Contains(n)) off.Add(n); changed = true; }
            if (changed) { Sync.DbdKinds = kinds; Sync.DbdOff = off; }
        }
        static Kind? KindOf(string n)
        {
            string k; if (!Sync.DbdKinds.TryGetValue(n, out k)) k = DefaultColour;
            switch (k) { case "red": return Kind.Red; case "white": return Kind.White; case "rgb": return Kind.Rgb; case "aqua": return Kind.Aqua; case "blocks": return Kind.Carried; }
            return ColourNames.ContainsKey(k) || k.StartsWith("#") ? Kind.Colour : (Kind?)null;
        }
        static string KindName(Kind? k) { return k == Kind.Colour ? "colour" : k == null ? "none" : k == Kind.White ? "white" : k == Kind.Rgb ? "rgb" : k == Kind.Aqua ? "aqua" : k == Kind.Carried ? "blocks" : "red"; }

        static double LengthOf(string n) { double v; return Sync.DbdLengths.TryGetValue(n, out v) ? v : 0.5; }
        static double HzOf(string n) { double v; return Sync.DbdHz.TryGetValue(n, out v) ? v : 0; }

        static string TypeOf(string n)
        {
            if (n.EndsWith("-fill") || n == "perk") return "fill";
            if (Killers.IsMori(n)) return "moment";
            if (Killers.Of(n) != null) return "completion";
            if (n == "gen" || n == "heal" || n == "gate" || n == "totem" || n == "chest" || n == "perk-done" || n == "rescue" || n == "sabotage" || n == "mend" || n == "bless") return "completion";
            if (n == "great" || n == "good" || n == "miss" || n == "carried" || n == "struggle") return "skill check";
            return "moment";
        }
        public static double FillGuess(string n) { var kr = n.EndsWith("-fill") ? Killers.Of(n) : null; if (kr != null) return Math.Max(1, kr.Held * 2); return n == "gen-fill" ? 80 : n == "heal-fill" ? 16 : n == "gate-fill" ? 20 : n == "totem-fill" ? 14 : n == "unhook-fill" ? 1 : n == "sabotage-fill" ? 2.5 : n == "mend-fill" ? 12 : n == "recover-fill" ? 32 : n == "bless-fill" ? 14 : 10; }

        public sealed class BarSeen { public readonly string Name; public readonly double P; public readonly DateTime At; public BarSeen(string n, double p, DateTime at) { Name = n; P = p; At = at; } }
        public static volatile BarSeen Bar;
        public static void Fill(string name, DateTime started, double testSeconds = 0)
        {
            if (Themes.Doing != "dbd-sync" || (testSeconds <= 0 && Sync.DbdOff.Contains(name))) return;
            Kind? k = KindOf(name); if (k == null || Building == name) return;
            if (Playing != null) { if (Held.Contains(Playing)) { Interlocked.Increment(ref era); Playing = null; StopWorm(); } else return; }
            int my = Interlocked.Increment(ref buildEra); Building = name;
            double len = testSeconds > 0 ? testSeconds : Sync.DbdLengths.ContainsKey(name) ? LengthOf(name) : FillGuess(name);
            int[] col = ColourOf(name);
            string pattern = PatternOf(name); double hz = HzOf(name);
            if (hz <= 0) hz = pattern == "pulse" ? 2 : 8;
            DateTime mine = DateTime.UtcNow;
            var rnd = new Random();
            new Thread(() =>
            {
                int last = -1; DateTime sent = DateTime.MinValue;
                try
                {
                    while (buildEra == my && Themes.Doing == "dbd-sync" && Playing == null)
                    {
                        if (testSeconds > 0 && (DateTime.UtcNow - started).TotalSeconds > testSeconds + 0.15) break;
                        double p = Math.Min(1, (DateTime.UtcNow - started).TotalSeconds / Math.Max(1, len)), t = (DateTime.UtcNow - mine).TotalSeconds;
                        var br = Bar;
                        if (testSeconds <= 0 && br != null && br.Name == name && br.At >= started.AddSeconds(-1))
                            p = Math.Min(1, br.P + Math.Min(0.5, (DateTime.UtcNow - br.At).TotalSeconds) / Math.Max(1, len));
                        double f; int st;
                        switch (pattern)
                        {
                            case "ramp-down": st = (int)(p * 50); f = 1 - st / 50.0; break;
                            case "solid": st = 0; f = 1; break;
                            case "strobe": st = (int)(t * hz * 2); f = st % 2 == 0 ? 1 : -1; break;
                            case "pulse": st = (int)(t / 0.02); f = 0.1 + 0.9 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * hz * t)); break;
                            case "sparkle": st = (int)(t * hz); f = rnd.Next(2) == 0 ? 1 : 0.25; break;
                            case "sable-sparkle": st = (int)(t * (1 + 15 * p * p)); f = rnd.Next(2) == 0 ? 1 : 0.25; break;
                            default: st = (int)(p * 50); f = 0.1 + 0.9 * st / 50.0; break;
                        }
                        FillP = (float)p;
                        if (st != last || (DateTime.UtcNow - sent).TotalSeconds >= 1) { last = st; Room(f < 0 ? Base : Scale(col, f)); sent = DateTime.UtcNow; }
                        Thread.Sleep(pattern == "strobe" || pattern == "sparkle" || pattern == "sable-sparkle" ? 2 : 20);
                    }
                }
                catch (Exception e) { Console.WriteLine("Fill: " + e.Message); }
                if (buildEra == my) { Building = null; if (Playing == null) Rest(); }
            }) { IsBackground = true }.Start();
        }
        public static volatile float FillP;
        static string CompletionOf(string fill)
        {
            if (fill == "unhook-fill") return "rescue";
            if (!fill.EndsWith("-fill")) return null;
            string c = fill.Substring(0, fill.Length - 5); return Names.Contains(c) ? c : null;
        }
        const double HandoffWait = 2;
        public static void StopFill(string name)
        {
            if (Building != name) return;
            if (FillP < 0.85) { StopBuild(name); return; }
            int my = buildEra;
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep((int)(HandoffWait * 1000)); if (buildEra == my && Building == name) StopBuild(name); });
        }

        public static List<object> Chart()
        {
            var off = Sync.DbdOff;
            return Names.Where(n => !n.EndsWith("-end")).Select(n => (object)new Dictionary<string, object> {
                { "name", n }, { "type", TypeOf(n) }, { "kind", KindName(KindOf(n)) }, { "color", Sync.DbdKinds.ContainsKey(n) ? Sync.DbdKinds[n] : DefaultColour }, { "pattern", PatternOf(n) }, { "held", Held.Contains(n) || n == "heartbeat" }, { "until", Held.Contains(n) ? Until[n] : n == "heartbeat" ? "while the heartbeat is heard, as loud as it is" : null }, { "seconds", n == "perk" ? PerkSeconds() : n.EndsWith("-fill") && !Sync.DbdLengths.ContainsKey(n) ? FillGuess(n) : LengthOf(n) }, { "hz", HzOf(n) }, { "on", !off.Contains(n) }, { "patterned", true },
                { "label", Killers.Of(n) == null ? null : Killers.Of(n).Label + (n.EndsWith("-fill") || Killers.IsMori(n) ? "" : " (done)") }, { "killer", Killers.Of(n) == null ? null : Killers.Of(n).Killer } }).ToList();
        }

        public static readonly int[] Base = { 25, 0, 0 };
        public const int BasePercent = 10;
        static readonly int[] White = { 255, 255, 255 }, Red = { 255, 0, 0 }, Aqua = { 0, 229, 255 };
        static readonly int[][] Rainbow = { new[] { 255, 0, 0 }, new[] { 255, 120, 0 }, new[] { 255, 230, 0 }, new[] { 0, 255, 0 }, new[] { 0, 60, 255 }, new[] { 150, 0, 255 }, new[] { 255, 30, 170 } };
        static readonly int[] Dark = { 0, 0, 0 };
        static int[] HueColour(double h)
        {
            h = ((h % 360) + 360) % 360; double x = 1 - Math.Abs(h / 60 % 2 - 1); double r = 0, g = 0, b = 0;
            if (h < 60) { r = 1; g = x; } else if (h < 120) { r = x; g = 1; } else if (h < 180) { g = 1; b = x; }
            else if (h < 240) { g = x; b = 1; } else if (h < 300) { r = x; b = 1; } else { r = 1; b = x; }
            return new[] { (int)(r * 255), (int)(g * 255), (int)(b * 255) };
        }
        const double RainbowStep = 0.1, RainbowHold = 0.3;

        public static volatile string Playing, Holding, Building; public static int Played;
        public static bool Chasing { get { return Holding == "chase"; } }
        public static bool Resting { get { return Playing == null && Building == null; } }
        static int era, buildEra; public static int CarryFlips;

        public static void Room(int[] c, bool wake = false, bool keyboard = true, bool pads = true)
        {
            var a = new[] { c[0], c[1], c[2] };
            if (keyboard) Kb.Post(() => Corsair.Static(a[0], a[1], a[2]));
            Rz.Post(() => Razer.Static(a[0], a[1], a[2]));
            if (pads) Pad.Post(() => Apc64.Show((x, y) => a));
            if (wake) Govee.Color(a[0], a[1], a[2], 100, false); else Govee.ColorOnly(a[0], a[1], a[2]);
            var skip = Govee.Skus(); string[] hold = Govee.Hold;
            if (hold.Length > 0) { skip = new HashSet<string>(skip); foreach (var h in hold) skip.Add(h); if (a[0] + a[1] + a[2] > 0) WormLevel = Math.Max(a[0], Math.Max(a[1], a[2])) / 255.0; }
            GoveeBle.Color(a[0], a[1], a[2], 100, !wake, null, skip);
        }

        public static volatile int WormEra; static double WormLevel = 1;
        const double WormPass = 2.0, WormStepS = 0.08;
        // Every Govee light found on the home network that lights its sections one by one (not the whole-colour ones).
        static string[] SectionSkus() { return Govee.Skus().Where(s => !GoveeBle.IsPlain(s)).ToArray(); }
        static void Worm(int my, double len)
        {
            string[] strips = SectionSkus();
            int wormMy = Interlocked.Increment(ref WormEra); Govee.Hold = strips; WormLevel = 1;
            new Thread(() =>
            {
                try
                {
                    DateTime start = DateTime.UtcNow; string last = null;
                    while (era == my && WormEra == wormMy && (DateTime.UtcNow - start).TotalSeconds < len)
                    {
                        double pos = (DateTime.UtcNow - start).TotalSeconds / WormPass, f = Math.Max(0.1, Math.Min(1, WormLevel));
                        var secs = new int[15][];
                        for (int i = 0; i < 15; i++) { double q = ((i / 15.0 - pos) % 1 + 1) % 1; secs[i] = Scale(Rainbow[(int)(q * Rainbow.Length) % Rainbow.Length], f); }
                        string key = string.Join(",", secs.Select(c => c[0] + "." + c[1] + "." + c[2]));
                        if (key != last) { last = key; foreach (string sku in strips) if (Govee.Sections(sku, secs) == 0 && GoveeBle.Connected(sku)) GoveeBle.Sections(sku, secs, 100); }
                        Thread.Sleep((int)(WormStepS * 1000));
                    }
                }
                catch (Exception e) { Console.WriteLine("Worm: " + e.Message); }
                finally { if (WormEra == wormMy) Govee.Hold = new string[0]; }
            }) { IsBackground = true }.Start();
        }
        public static readonly Lane Kb = new Lane("keyboard"), Rz = new Lane("razer"), Pad = new Lane("apc64");

        public static void HeartRoom(double f) { Room(Scale(ColourOf("heartbeat"), f)); }
        static string HeartTest()
        {
            double bpm = DbdEyes.HeartBpm; if (bpm > 150) bpm /= 2; if (bpm < 50 || bpm > 150) bpm = 93;
            double period = 60 / bpm, dub = Math.Min(0.26, period * 0.4);
            int my = Interlocked.Increment(ref era); Playing = "heartbeat"; StopWorm(); Interlocked.Increment(ref Played);
            new Thread(() =>
            {
                DateTime start = DateTime.UtcNow; int last = -1;
                try
                {
                    while (era == my)
                    {
                        double t = (DateTime.UtcNow - start).TotalSeconds; if (t >= DurationTest) break;
                        double inBeat = t % period, since = inBeat >= dub ? inBeat - dub : inBeat, level = inBeat >= dub ? 0.7 : 1;
                        double f = level * Math.Exp(-since / Math.Max(0.06, period * 0.2));
                        int st = (int)(f * 40); if (st != last) { last = st; HeartRoom(0.04 + 0.96 * st / 40.0); }
                        Thread.Sleep(10);
                    }
                }
                finally { if (era == my) { Playing = null; if (Building == null) Rest(); } }
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
            return "Testing heartbeat at " + Math.Round(bpm) + " beats a minute.";
        }
        public static void RestNow() { Rest(); }
        static void Rest()
        {
            StopWorm();
            string h = Holding;
            if (h != null && Held.Contains(h) && Playing == null && Building == null && Themes.Doing == "dbd-sync" && !Sync.DbdOff.Contains(h))
            {
                ThreadPool.QueueUserWorkItem(_ => { Kind? hk = KindOf(h); if (Holding == h && Playing == null && Building == null && hk != null) StartFlash(h, hk.Value, HeldCap(h), HzOf(h)); });
                return;
            }
            Room(Base); Themes.BaseAgainAt = DateTime.UtcNow.AddMilliseconds(200);
        }

        public static string Play(string name)
        {
            name = (name ?? "").Trim().ToLowerInvariant();
            if (!Names.Contains(name)) return null;
            if (Themes.Doing != "dbd-sync") return "DBD isn't on: game moments play only over DBD.";
            if (name.EndsWith("-end")) { string st = name.Substring(0, name.Length - 4); if (Holding == st) Holding = null; if (st == "start" || Held.Contains(st)) EndFlash(st); return st + " is over."; }
            if (States.Contains(name)) Holding = name;
            if (Sync.DbdOff.Contains(name)) return name + " is unchecked in dbd-sync's chart.";
            Kind? k = KindOf(name);
            if (k == null) return name + " has no flash picked yet.";
            if (k == Kind.Carried) return StartHold(name, Kind.Carried, 0, false);
            if (k == Kind.Aqua && (Building == name || (name == "perk" && Playing == name))) return Play("perk-done");
            if (Building != null) { Interlocked.Increment(ref buildEra); Building = null; }
            return StartFlash(name, k.Value, FlashLength(name), HzOf(name));
        }

        public static double PerkSeconds() { double v; return Sync.DbdLengths.TryGetValue("perk", out v) ? v : 140; }
        const double PerkStrobe = 1;
        static double FlashLength(string name) { return name == "collapse" ? 300 : name == "start" ? 60 : Held.Contains(name) ? HeldCap(name) : LengthOf(name); }
        public static void EndFlash(string name)
        {
            if (Playing != name) return;
            Interlocked.Increment(ref era); Playing = null; if (Building == null) Rest();
        }

        public static string Build(string name, double seconds, bool test)
        {
            name = (name ?? "").Trim().ToLowerInvariant();
            if (!Names.Contains(name)) return null;
            if (Themes.Doing != "dbd-sync") return "DBD isn't on: game moments play only over DBD.";
            if (Sync.DbdOff.Contains(name)) return name + " is unchecked in dbd-sync's chart.";
            Kind? k = KindOf(name);
            if (k != Kind.Aqua && k != Kind.Carried) return test ? Play(name) : name + " has no build-up (only aqua and carried hold).";
            if (name == "perk") { if (Building != null) { Interlocked.Increment(ref buildEra); Building = null; } return StartFlash(name, k.Value, seconds, HzOf(name)); }
            return StartHold(name, k.Value, seconds, test);
        }
        public static void StopBuild(string only = null)
        {
            if (only == "perk" && Playing == "perk") { EndFlash("perk"); return; }
            string b = Building; if (b == null || (only != null && b != only)) return;
            Interlocked.Increment(ref buildEra); Building = null; if (Playing == null) Rest();
        }

        public static void CarryGreat()
        {
            if (Building != "carried") return;
            int f = Interlocked.Increment(ref CarryFlips); Room((f & 1) == 1 ? Red : White);
        }

        public static DateTime TestUntil = DateTime.MinValue, CarryTestUntil = DateTime.MinValue;
        const double DurationTest = 5, CarryTestHold = DurationTest;
        public static string Test(string name, double seconds)
        {
            name = (name ?? "").Trim().ToLowerInvariant();
            if (!Names.Contains(name) || name.EndsWith("-end")) return null;
            Kind? k = KindOf(name);
            if (k == null) return name + " has no flash picked yet.";
            double len = name.EndsWith("-fill") ? (Sync.DbdLengths.ContainsKey(name) ? LengthOf(name) : FillGuess(name)) : k == Kind.Carried ? CarryTestHold : k == Kind.Aqua && name == "perk" ? (seconds > 0 ? seconds : PerkSeconds()) : Held.Contains(name) || name == "collapse" || name == "start" || name == "heartbeat" ? DurationTest : LengthOf(name);
            if (Themes.Doing != "dbd-sync" || DateTime.UtcNow < TestUntil)
            {
                TestUntil = DateTime.UtcNow.AddSeconds(len + 0.5);
                for (int i = 0; i < 60 && Themes.Doing != "dbd-sync"; i++) Thread.Sleep(5);
                if (Themes.Doing != "dbd-sync") return "The lights didn't switch to DBD in time; press Test again.";
            }
            if (k == Kind.Carried)
            {
                CarryTestUntil = DateTime.UtcNow.AddSeconds(CarryTestHold); TestUntil = CarryTestUntil.AddSeconds(0.5);
                if (Building == "carried") { CarryGreat(); return "Testing carried: " + ((CarryFlips & 1) == 0 ? "red" : "white") + "."; }
                { string said = StartHold(name, k.Value, CarryTestHold, true); CarryGreat(); return said; }
            }
            if (name == "heartbeat") { if (Building != null) { Interlocked.Increment(ref buildEra); Building = null; } return HeartTest(); }
            if (name.EndsWith("-fill")) { if (Building != null) { Interlocked.Increment(ref buildEra); Building = null; } Interlocked.Increment(ref era); Playing = null; Fill(name, DateTime.UtcNow, len); return "Testing " + name + "."; }
            if (Building != null) { Interlocked.Increment(ref buildEra); Building = null; }
            return StartFlash(name, k.Value, len, HzOf(name));
        }

        public static string StopTest()
        {
            string was = Playing ?? Building;
            Interlocked.Increment(ref era); Interlocked.Increment(ref buildEra); Playing = null; Building = null; StopWorm();
            TestUntil = DateTime.UtcNow; CarryTestUntil = DateTime.UtcNow;
            Rest();
            return was == null ? "Nothing was playing." : "Stopped " + was + ".";
        }

        static string StartFlash(string name, Kind kind, double len, double hz)
        {
            int my = Interlocked.Increment(ref era); Playing = name; Interlocked.Increment(ref Played);
            int[] colour = ColourOf(name); string pattern = PatternOf(name);
            if (pattern == "solid") hz = 0; else if (hz <= 0) hz = pattern == "pulse" ? 2 : 8;
            if (kind == Kind.Rgb && pattern != "sparkle" && pattern != "sable-sparkle") Worm(my, len); else StopWorm();
            new Thread(() => Flash(kind, len, hz, my, colour, pattern, name)) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
            return "Playing " + name + ".";
        }
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        static Moments() { try { timeBeginPeriod(1); } catch { } }
        static void Flash(Kind kind, double len, double hz, int my, int[] colour, string pattern, string name = null)
        {
            try
            {
                DateTime start = DateTime.UtcNow; int step = -1;
                int[] on = colour;
                if (pattern == "ramp-up" || pattern == "ramp-down")
                {
                    int last = -1; double rampLen = name != null && Held.Contains(name) ? Math.Max(0.1, LengthOf(name)) : len;
                    while (era == my)
                    {
                        double t = (DateTime.UtcNow - start).TotalSeconds; if (t >= len) break;
                        double p = Math.Min(1, t / Math.Max(0.1, rampLen)); int st = (int)(p * 50);
                        double f = pattern == "ramp-up" ? 0.1 + 0.9 * st / 50.0 : 1 - st / 50.0;
                        int[] c = kind == Kind.Rgb ? Rainbow[Math.Min(Rainbow.Length - 1, (int)(p * Rainbow.Length))] : on;
                        if (st != last) { last = st; Room(Scale(c, f)); }
                        Thread.Sleep(5);
                    }
                    return;
                }
                if (pattern == "pulse")
                {
                    int last = -1;
                    while (era == my)
                    {
                        double t = (DateTime.UtcNow - start).TotalSeconds; if (t >= len) break;
                        int[] c = kind == Kind.Rgb ? Rainbow[(int)(t * hz) % Rainbow.Length] : on;
                        double f = 0.1 + 0.9 * (0.5 - 0.5 * Math.Cos(2 * Math.PI * hz * t));
                        int st = (int)(t / 0.02);
                        if (st != last) { last = st; Room(Scale(c, f)); }
                        Thread.Sleep(2);
                    }
                    return;
                }
                if (pattern == "sable-sparkle")
                {
                    var rnd = new Random(); DateTime next = DateTime.MinValue, nextFlash = DateTime.MinValue; var fx = new Sparkle(); bool rgb = kind == Kind.Rgb, lit = false;
                    Govee.Hold = SectionSkus();
                    while (era == my)
                    {
                        double t = (DateTime.UtcNow - start).TotalSeconds; if (t >= len) break;
                        double p = Math.Min(1, t / Math.Max(0.1, len)), rate = 1 + 15 * p * p;
                        int[] c = rgb ? Rainbow[(int)(t / 0.25) % Rainbow.Length] : on;
                        if (p >= 0.8 && DateTime.UtcNow >= nextFlash)
                        {
                            double fhz = 4 + 16 * (p - 0.8) / 0.2;   // 4 to 20 flashes a second
                            nextFlash = DateTime.UtcNow.AddMilliseconds(500 / fhz); lit = !lit; Room(lit ? c : Dark);
                        }
                        else if (DateTime.UtcNow >= next) { next = DateTime.UtcNow.AddMilliseconds(Math.Max(60, (0.5 + rnd.NextDouble()) * 1000 / rate)); SparkleRoom(c, rgb, rnd); }
                        fx.Step(Math.Min(1, 0.2 + p), c, White);
                        Thread.Sleep(5);
                    }
                    return;
                }
                if (pattern == "sparkle")
                {
                    var rnd = new Random(); DateTime next = DateTime.MinValue; var fx = new Sparkle(); bool rgb = kind == Kind.Rgb;
                    Govee.Hold = SectionSkus();
                    while (era == my)
                    {
                        double t = (DateTime.UtcNow - start).TotalSeconds; if (t >= len) break;
                        int[] c = rgb ? Rainbow[(int)(t / 0.25) % Rainbow.Length] : on;
                        if (DateTime.UtcNow >= next) { next = DateTime.UtcNow.AddMilliseconds(Math.Max(120, (0.5 + rnd.NextDouble()) * 1000 / Math.Max(0.05, hz))); SparkleRoom(c, rgb, rnd); }
                        fx.Step(0.6, c, White);
                        Thread.Sleep(5);
                    }
                    return;
                }
                double half = hz > 0 ? 0.5 / hz : 0;
                if (kind == Kind.Rgb)
                {
                    double each = hz > 0 ? 1 / hz : RainbowHold; int lastStep = -1;
                    while (era == my)
                    {
                        double t = (DateTime.UtcNow - start).TotalSeconds; if (t >= len) break;
                        int k = (int)(t / each);
                        bool lit = hz <= 0 || ((int)(t / half)) % 2 == 0;
                        int st = k * 2 + (lit ? 0 : 1);
                        if (st != lastStep)
                        {
                            lastStep = st; int[] c = lit ? Rainbow[k % Rainbow.Length] : Dark; Room(c, false, false);
                            int k0 = k; bool on2 = lit;
                            Kb.Post(() => Corsair.Picture((x, y) => on2 ? Rainbow[(Math.Min(6, (int)(x * 7)) - k0 % 7 + 7) % 7] : Dark));
                        }
                        Thread.Sleep(1);
                    }
                    return;
                }
                if (hz <= 0) Room(on);
                while (era == my)
                {
                    double t = (DateTime.UtcNow - start).TotalSeconds; if (t >= len) break;
                    if (hz > 0)
                    {
                        int st = (int)(t / half);
                        if (st != step) { step = st; Room(st % 2 == 1 ? (kind == Kind.Rgb ? Dark : Base) : kind == Kind.Rgb ? Rainbow[(st / 2) % Rainbow.Length] : on); }
                    }
                    else if (kind == Kind.Rgb) { int st = (int)(t / RainbowStep); if (st != step) { step = st; Room(Rainbow[st % Rainbow.Length]); } }
                    Thread.Sleep(1);
                }
            }
            catch (Exception e) { Console.WriteLine("Flash: " + e.Message); }
            finally { if (era == my) { StopWorm(); Playing = null; if (name != null && Holding == name && Held.Contains(name)) Holding = null; if (Building == null) Rest(); } }
        }
        static void StopWorm() { if (Govee.Hold.Length == 0) return; Interlocked.Increment(ref WormEra); Govee.Hold = new string[0]; }

        static int lastSpark = -1; static DateTime nextChantSpark = DateTime.MinValue; static readonly Random chantRnd = new Random();
        static void SparkleRoom(int[] c, bool rgb, Random rnd, bool pads = true)
        {
            Func<int[]> pick = () => rgb ? Rainbow[rnd.Next(Rainbow.Length)] : c;
            Func<int, int[][]> some = n => { var a = new int[n][]; int lit = 0; for (int i = 0; i < n; i++) { bool on = rnd.NextDouble() < 0.33; a[i] = on ? pick() : Dark; if (on) lit++; } if (lit == 0) a[rnd.Next(n)] = pick(); return a; };
            Func<int[][]> fine = () =>
            {
                var a = new int[15][]; for (int i = 0; i < 15; i++) a[i] = Dark;
                int at; do at = rnd.Next(15); while (at == lastSpark); lastSpark = at;
                a[at] = pick();
                return a;
            };
            foreach (string sku in SectionSkus())
            {
                var secs = fine();
                if (Govee.Sections(sku, secs) == 0 && GoveeBle.Connected(sku)) GoveeBle.Sections(sku, secs, 100);
            }
            if (pads)
            {
                var grid = new int[64][]; for (int i = 0; i < 64; i++) grid[i] = Dark; grid[rnd.Next(64)] = pick();
                Pad.Post(() => Apc64.Show((x, y) => grid[(y * 8 + x) & 63]));
            }
            int[] one = rnd.Next(2) == 0 ? pick() : Scale(pick(), 0.2), two = rnd.Next(2) == 0 ? pick() : Scale(pick(), 0.2);
            Rz.Post(() => Razer.Static(one[0], one[1], one[2]));
            Govee.ColorOnly(two[0], two[1], two[2]);
            var skip = new HashSet<string>(Govee.Skus()); foreach (var h in Govee.Hold) skip.Add(h);
            GoveeBle.Color(two[0], two[1], two[2], 100, true, null, skip);
        }

        static string StartHold(string name, Kind kind, double seconds, bool test)
        {
            int my = Interlocked.Increment(ref buildEra); Building = name; CarryFlips = 0; StopWorm();
            Interlocked.Increment(ref era); Playing = null;
            if (kind == Kind.Carried) { }
            new Thread(() => Hold(kind, seconds, test, my)) { IsBackground = true }.Start();
            return (test ? "Testing " : "Holding ") + name + ".";
        }
        static void Hold(Kind kind, double seconds, bool test, int my)
        {
            DateTime start = DateTime.UtcNow, sent = DateTime.UtcNow; int lastStep = -1; bool covered = false;
            try
            {
                while (buildEra == my && Themes.Doing == "dbd-sync")
                {
                    double t = (DateTime.UtcNow - start).TotalSeconds;
                    if (kind == Kind.Carried && test ? DateTime.UtcNow >= CarryTestUntil : t >= (test ? seconds : kind == Kind.Aqua ? seconds + 30 : 90)) break;
                    if (Playing != null) return;
                    if (kind == Kind.Carried)
                    {
                        if (CarryFlips > 0 && (DateTime.UtcNow - sent).TotalSeconds >= 1) { Room((CarryFlips & 1) == 1 ? Red : White); sent = DateTime.UtcNow; }
                    }
                    else
                    {
                        double p = Math.Min(1, t / Math.Max(1, seconds));
                        if (DateTime.UtcNow >= nextChantSpark) { nextChantSpark = DateTime.UtcNow.AddMilliseconds(1000 / (1 + 7 * p)); SparkleRoom(chantRnd.NextDouble() < 0.35 ? White : Aqua, false, chantRnd, false); }
                        sparkle.Step(p);
                    }
                    Thread.Sleep(10);
                }
            }
            catch (Exception e) { Console.WriteLine("Hold: " + e.Message); }
            if (buildEra != my) return;
            Building = null;
            if (kind == Kind.Aqua && test && Playing == null) { Kind? pd = KindOf("perk-done"); if (pd != null) { StartFlash("perk-done", pd.Value, LengthOf("perk-done"), HzOf("perk-done")); return; } }
            if (Playing == null) Rest();
        }

        static readonly Sparkle sparkle = new Sparkle();
        sealed class Sparkle
        {
            struct Drop { public double X, Y, Born, Life; public bool White; }
            readonly List<Drop> drops = new List<Drop>(); readonly Random rnd = new Random();
            DateTime last = DateTime.MinValue, origin = DateTime.UtcNow; double owed;
            public void Step(double p) { Step(p, Aqua, White, true); }
            public void Step(double p, int[] colA, int[] colB, bool pads = false)
            {
                DateTime now = DateTime.UtcNow;
                if ((now - last).TotalMilliseconds < 33) return;
                double dt = last == DateTime.MinValue ? 0 : Math.Min(0.2, (now - last).TotalSeconds); last = now;
                double t = (now - origin).TotalSeconds, rate = 2 + 58 * p * p, life = 1.2 - 0.9 * p;
                owed += rate * dt;
                while (owed >= 1) { owed -= 1; drops.Add(new Drop { X = rnd.NextDouble(), Y = rnd.NextDouble(), Born = t, Life = life, White = rnd.NextDouble() < 0.35 }); }
                drops.RemoveAll(d => t - d.Born >= d.Life);
                var now2 = drops.ToArray(); double bg = 0.15 * p;
                Kb.Post(() => Corsair.Picture((x, y) =>
                {
                    double best = 0; bool white = false;
                    foreach (var d in now2)
                    {
                        double dx = x - d.X, dy = (y - d.Y) * 0.35, r = Math.Sqrt(dx * dx + dy * dy);
                        if (r > 0.035) continue;
                        double a = 1 - (t - d.Born) / d.Life; if (a > best) { best = a; white = d.White; }
                    }
                    int[] c = best <= 0 ? colA : white ? colB : colA; double f = Math.Max(bg, best);
                    return new[] { (int)(c[0] * f), (int)(c[1] * f), (int)(c[2] * f) };
                }));
                if (!pads) return;
                var grid = new int[64][];
                for (int i = 0; i < 64; i++) grid[i] = Scale(colA, bg);
                foreach (var d in now2)
                {
                    int col = Math.Min(7, (int)(d.X * 8)), row = Math.Min(7, (int)(d.Y * 8)), i = row * 8 + col;
                    double a = 1 - (t - d.Born) / d.Life; int[] c = d.White ? colB : colA;
                    if (a > bg) grid[i] = Scale(c, a);
                }
                Pad.Post(() => Apc64.Show((x, y) => grid[y * 8 + x]));
            }
        }

        public static int[] Scale(int[] c, double f) { f = Math.Max(0, Math.Min(1, f)); return new[] { (int)(c[0] * f), (int)(c[1] * f), (int)(c[2] * f) }; }

        public static string PlayPad(int[] colour, string pattern, double hz, double len)
        {
            if (Themes.Doing != "dbd-sync" || DateTime.UtcNow < TestUntil)
            {
                TestUntil = DateTime.UtcNow.AddSeconds(len + 0.5);
                for (int i = 0; i < 60 && Themes.Doing != "dbd-sync"; i++) Thread.Sleep(5);
                if (Themes.Doing != "dbd-sync") return "the lights didn't switch over in time; press it again.";
            }
            if (Building != null) { Interlocked.Increment(ref buildEra); Building = null; }
            int my = Interlocked.Increment(ref era); Playing = "apc64-player"; Interlocked.Increment(ref Played); StopWorm();
            new Thread(() => Flash(Kind.Colour, len, hz, my, colour, pattern)) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
            return "playing.";
        }
        public static void EndPad()
        {
            if (Playing == "apc64-player") EndFlash("apc64-player");
            if (TestUntil > DateTime.UtcNow.AddSeconds(0.3)) TestUntil = DateTime.UtcNow.AddSeconds(0.3);
        }
    }

    public static class Themes
    {
        public static readonly string[] Names = { "dbd-sync" }; static readonly string[] OldNames = { "spotify-sync", "storm", "night-storm", "purple-storm", "dnb", "rainforest-storm", "rainforest", "party", "chill", "fire", "rgb-experimenter" };
        public static string Current = "none"; public static bool Music = true; public static int Bolts, Beats;
        public static double[] PairA = { 0.62, 0, 1 }, PairB = { 0, 0.9, 1 };

        public static void SetPair(object colors)
        {
            var list = new List<double[]>();
            var items = colors as System.Collections.IEnumerable;
            if (items == null || colors is string) return;
            foreach (object o in items)
            {
                string h = Convert.ToString(o).Trim().TrimStart('#');
                int v; if (h.Length != 6 || !int.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out v)) return;
                list.Add(new[] { (v >> 16 & 255) / 255.0, (v >> 8 & 255) / 255.0, (v & 255) / 255.0 });
            }
            if (list.Count == 2) { PairA = list[0]; PairB = list[1]; }
        }
        static Thread loop; static readonly object th = new object();

        public static string Set(string name, bool music)
        {
            name = (name ?? "").Trim().ToLowerInvariant();
            if (name == "none" || name == "off" || name == "stop") { Current = "none"; Sync.SaveNow(); return "No theme: the lights stay as they are."; }
            if (!Names.Contains(name)) return null;
            lock (th)
            {
                Current = name; Music = music;
                if (loop == null) { loop = new Thread(Run) { IsBackground = true }; loop.Start(); }
            }
            Sync.SaveNow();
            return "Theme " + name + (music ? ", following the music." : ", on its own.");
        }

        static double Wave(double t, double period) { return 0.5 + 0.5 * Math.Sin(t * 2 * Math.PI / period); }

        public static void Start() { lock (th) if (loop == null) { loop = new Thread(Run) { IsBackground = true }; loop.Start(); } }

        public static volatile string Doing = "none";
        static string Decide()
        {
            string c = Current;
            if (DateTime.UtcNow < Moments.TestUntil) return "dbd-sync";
            if (Game.Dbd || c == "dbd-sync") return Watch.Here ? "dbd-sync" : "paused";
            if (c == "spotify-sync") return Watch.Here ? c : "paused";
            return c;
        }

        static void Run()
        {
            var rnd = new Random(); double level = 0, avg = 0, hue = 0, loud = 0.05; DateTime lastBolt = DateTime.MinValue, start = DateTime.UtcNow;
            DateTime nextQuietBolt = DateTime.UtcNow.AddSeconds(4);
            int side = 0; DateTime lastSwap = DateTime.MinValue; string prev = "";
            while (true)
            {
                string ahead = Decide();
                Thread.Sleep(ahead == "spotify-sync" || ahead == "rgb-experimenter" ? 20 : ahead == "dbd-sync" ? 40 : 125);
                string theme = Decide(); bool fresh = theme != prev; string was = prev; prev = theme; Doing = theme;
                if (Hand.BackAsked) { Hand.BackAsked = false; Hand.Back(); }
                if (fresh)
                {
                    if (was == "dbd-sync" && theme == "none") { if (Hand.Manual) { int[] lc; int lb; lock (gate) { lc = lastColor; lb = lastBright; } SendAll(lc[0], lc[1], lc[2], lb, true); } else SetColor(255, 0, 0, Moments.BasePercent); }
                    else if (theme == "none" || theme == "paused") { if (!(theme == "none" && Hand.Manual)) Hand.Back(); }
                    else Hand.Take(Hand.Manual && DateTime.UtcNow < Moments.TestUntil);
                }
                if (theme != "spotify-sync" && theme != "dbd-sync" && theme != "rgb-experimenter") Apc64.Release();
                if (theme == "none" || theme == "paused") continue;
                double t = (DateTime.UtcNow - start).TotalSeconds;
                if (theme == "dbd-sync") { DbdStep(fresh, t); continue; }
                double peak = Music ? Meter.Take() : 0;
                level = Math.Max(peak, level * 0.85); avg = avg * 0.97 + peak * 0.03;
                loud = Math.Max(peak, loud * 0.995);
                bool hearing = Music && avg > 0.003;
                double energy = hearing ? Math.Min(1, level / Math.Max(loud, 0.006)) : 0.5;
                bool kick = hearing && peak > 0.006 && peak > avg * 1.4;
                double[] c; double bright;
                switch (theme)
                {
                    case "storm":
                    case "night-storm":
                    case "purple-storm":
                    case "rainforest-storm":
                        c = theme == "storm" ? Hsv(220 + 15 * Wave(t, 9), 0.85, 1)
                          : theme == "night-storm" ? Hsv(232 + 50 * Wave(t, 11), 0.9, 1)
                          : theme == "purple-storm" ? Hsv(268 + 18 * Wave(t, 11), 0.95, 1)
                          : Hsv(100 + 40 * Wave(t, 14), 0.85, 0.8);
                        bright = theme == "storm" ? 12 + 45 * energy : theme == "night-storm" || theme == "purple-storm" ? 1 : 18 + 40 * energy;
                        bool bolt = hearing ? (kick && rnd.NextDouble() < 0.5) || (DateTime.UtcNow > nextQuietBolt && peak > avg * 1.1)
                                            : DateTime.UtcNow > nextQuietBolt;
                        if (bolt && (DateTime.UtcNow - lastBolt).TotalSeconds > 2)
                        {
                            lastBolt = DateTime.UtcNow; nextQuietBolt = DateTime.UtcNow.AddSeconds(4 + rnd.Next(9)); Bolts++;
                            ThemeColor((int)(c[0] * 255), (int)(c[1] * 255), (int)(c[2] * 255), (int)bright);
                            Flash(235, 240, 255, 90 + rnd.Next(60));
                            if (rnd.NextDouble() < 0.4) { Thread.Sleep(380); Flash(200, 210, 255, 70); }
                            continue;
                        }
                        break;
                    case "dnb":
                        {
                            double since = (DateTime.UtcNow - lastSwap).TotalMilliseconds;
                            bool hit = hearing ? kick || (since > 1200 && peak > avg * 1.1) : since > 1500;
                            if (hit && since >= MinGapMs) { side = 1 - side; lastSwap = DateTime.UtcNow; Beats++; }
                            else if (!fresh) continue;
                            c = side == 0 ? PairA : PairB; bright = 60;
                            break;
                        }
                    case "rainforest": c = Hsv(95 + 50 * Wave(t, 14), 0.8, 1); bright = 30 + 60 * energy; break;
                    case "party": hue = (hue + 1.5 + 20 * energy + (kick ? 50 : 0)) % 360; c = Hsv(hue, 1, 1); bright = 45 + 55 * energy; break;
                    case "chill": c = Hsv(235 + 55 * Wave(t, 20), 0.7, 1); bright = 20 + 35 * energy; break;
                    default: c = Hsv(8 + 22 * rnd.NextDouble() * (0.4 + energy), 1, 1); bright = 45 + 35 * energy + 15 * rnd.NextDouble(); break;
                }
                ThemeColor((int)(c[0] * 255), (int)(c[1] * 255), (int)(c[2] * 255), (int)Math.Max(1, Math.Min(100, bright)));
            }
        }

        public static DateTime BaseAgainAt = DateTime.MaxValue; static DateTime baseSent = DateTime.MinValue;
        public static volatile bool DbdRefresh;
        static void DbdStep(bool fresh, double t)
        {
            if (!Moments.Resting) return;
            DateTime now = DateTime.UtcNow;
            if (fresh) { Moments.Room(Moments.Base, true); GoveeCloud.Color(255, 0, 0, Moments.BasePercent, null, true); baseSent = now; BaseAgainAt = DateTime.MaxValue; DbdRefresh = false; return; }
            if (DbdRefresh || now >= BaseAgainAt || (now - baseSent).TotalSeconds >= 1)
            {
                DbdRefresh = false; BaseAgainAt = DateTime.MaxValue; baseSent = now;
                Moments.Room(Moments.Base);
            }
        }

        static double[] Hsv(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360; double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return new[] { r + m, g + m, b + m };
        }
    }

    class BleLight { public ulong Addr; public string Name, Sku, State = "seen"; public BluetoothLEDevice Dev; public volatile GattCharacteristic Ch; public volatile bool Connecting; public DateTime Seen, Failed = DateTime.MinValue, Kept = DateTime.MinValue; public List<byte[]> Want; public int[][] Sent, WantFrame; public int SentBright = -1, WantBright; public bool NeedOn; public readonly AutoResetEvent Wake = new AutoResetEvent(false); }
    static class GoveeBle
    {
        static readonly Guid Write = new Guid("00010203-0405-0607-0809-0a0b0c0d2b11");
        static readonly Dictionary<ulong, BleLight> lights = new Dictionary<ulong, BleLight>();
        static readonly object lk = new object();
        static BluetoothLEAdvertisementWatcher watcher;
        static string problem; static volatile bool connecting;

        public static void Start()
        {
            try
            {
                watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
                watcher.Received += Heard;
                watcher.Start();
            }
            catch (Exception e) { problem = "Bluetooth is off or missing: " + e.Message; Console.WriteLine(problem); }
        }

        static void Heard(BluetoothLEAdvertisementWatcher w, BluetoothLEAdvertisementReceivedEventArgs e)
        {
            string n = e.Advertisement.LocalName ?? "";
            if (!(n.StartsWith("ihoment_") || n.StartsWith("GBK_") || n.StartsWith("Govee_"))) return;
            lock (lk)
            {
                BleLight l;
                if (!lights.TryGetValue(e.BluetoothAddress, out l))
                {
                    var m = Regex.Match(n, @"_(H[0-9A-Z]{4})");
                    l = new BleLight { Addr = e.BluetoothAddress, Name = n, Sku = m.Success ? m.Groups[1].Value : "?" };
                    lights[e.BluetoothAddress] = l; Console.WriteLine("Govee Bluetooth light: " + n);
                    var wl = l; new Thread(() => Writer(wl)) { IsBackground = true, Name = "ble-" + n }.Start();
                }
                l.Seen = DateTime.UtcNow;
            }
        }

        public static List<Dictionary<string, object>> Status()
        {
            lock (lk) return lights.Values.Select(l => new Dictionary<string, object> { { "name", l.Name }, { "sku", l.Sku }, { "state", l.Ch != null ? "connected" : l.State } }).ToList();
        }

        static byte[] Pkt(params int[] b) { var p = new byte[20]; for (int i = 0; i < b.Length && i < 19; i++) p[i] = (byte)b[i]; byte x = 0; for (int i = 0; i < 19; i++) x ^= p[i]; p[19] = x; return p; }

        static readonly HashSet<string> PlainColor = new HashSet<string> { "H6159" };   // whole-colour strips (no sections)
        public static bool IsPlain(string sku) { return PlainColor.Contains(sku); }

        public static bool Connected(string sku) { lock (lk) return lights.Values.Any(l => l.Sku == sku && l.Ch != null); }
        public static bool Seen(string sku) { lock (lk) return lights.Values.Any(l => l.Sku == sku); }

        public static int Sections(string sku, int[][] cols, int bright)
        {
            int n = 0;
            lock (lk)
            {
                Free = false;
                foreach (var l in lights.Values)
                {
                    if (l.Sku != sku || PlainColor.Contains(l.Sku) || Guest.Quiet(l.Sku)) continue;
                    var lost = l.Sku == Corrector.Light ? Corrector.Lost() : new Dictionary<int, string>();
                    var frame = new int[Math.Min(cols.Length, 24)][];
                    for (int i = 0; i < frame.Length; i++)
                    {
                        int[] c = cols[i]; string gone; if (lost.TryGetValue(i + 1, out gone)) c = Corrector.Fix(gone, c[0], c[1], c[2]);
                        if (l.Sku == Guest.Strip && Guest.Dark(i + 1)) c = new[] { 0, 0, 0 };
                        frame[i] = new[] { c[0], c[1], c[2] };
                    }
                    var was = l.Sent; bool full = was == null || was.Length != frame.Length || l.SentBright != bright;
                    var groups = new Dictionary<string, int>();
                    for (int i = 0; i < frame.Length; i++)
                    {
                        int[] c = frame[i];
                        if (!full && was[i][0] == c[0] && was[i][1] == c[1] && was[i][2] == c[2]) continue;
                        string k = c[0] + "," + c[1] + "," + c[2]; int m; groups.TryGetValue(k, out m); groups[k] = m | (1 << i);
                    }
                    if (!full && groups.Count == 0) { l.Want = null; l.WantFrame = null; continue; }
                    var p = new List<byte[]>(); if (full) p.Add(Pkt(0x33, 0x04, bright));
                    foreach (var kv in groups)
                    {
                        int[] c = kv.Key.Split(',').Select(int.Parse).ToArray(); int m = kv.Value;
                        p.Add(Pkt(0x33, 0x05, 0x15, 0x01, c[0], c[1], c[2], 0, 0, 0, 0, 0, m & 0xFF, (m >> 8) & 0xFF, (m >> 16) & 0xFF));
                    }
                    l.Want = p; l.WantFrame = frame; l.WantBright = bright; n++; l.Wake.Set();
                }
            }
            return n;
        }

        public static int Color(int r, int g, int b, int bright, bool quick, string only = null, ICollection<string> skip = null)
        {
            int n = 0;
            lock (lk)
            {
                Free = false;
                foreach (var l in lights.Values)
                {
                    if (only != null && l.Sku != only) continue;
                    if (skip != null && skip.Contains(l.Sku)) continue;
                    if (Guest.Quiet(l.Sku)) continue;
                    var p = new List<byte[]>();
                    if (!quick) p.Add(Pkt(0x33, 0x01, 0x01));
                    if (!quick || l.SentBright != bright) p.Add(Pkt(0x33, 0x04, bright));
                    p.Add(PlainColor.Contains(l.Sku) ? Pkt(0x33, 0x05, 0x02, r, g, b) : Pkt(0x33, 0x05, 0x15, 0x01, r, g, b, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF));
                    if (!PlainColor.Contains(l.Sku) && l.Sku == Corrector.Light)
                        foreach (var kv in Corrector.Lost())
                        {
                            int[] c = Corrector.Fix(kv.Value, r, g, b); int m = 1 << (kv.Key - 1);
                            p.Add(Pkt(0x33, 0x05, 0x15, 0x01, c[0], c[1], c[2], 0, 0, 0, 0, 0, m & 0xFF, (m >> 8) & 0xFF, (m >> 16) & 0xFF));
                        }
                    if (Guest.StripMasked(l.Sku)) p.Add(Guest.BlackPacket());
                    l.Want = p; l.Sent = null; l.WantFrame = null; l.WantBright = bright; n++; l.Wake.Set();
                }
            }
            return n;
        }

        public static void Hold(string sku)
        {
            lock (lk) foreach (var l in lights.Values) if (l.Sku == sku) { l.Want = null; l.WantFrame = null; l.Sent = null; }
        }

        public static volatile bool Free = true;
        public static void LetGo() { lock (lk) { foreach (var l in lights.Values) { l.Want = null; l.WantFrame = null; l.NeedOn = false; } Free = true; } }
        public static void PowerOn() { lock (lk) foreach (var l in lights.Values) l.NeedOn = !Guest.Quiet(l.Sku); }

        public static void Off(ICollection<string> skus)
        {
            lock (lk)
            {
                bool any = false;
                foreach (var l in lights.Values) if (skus.Contains(l.Sku)) { l.Want = new List<byte[]> { Pkt(0x33, 0x01, 0x00) }; l.WantFrame = null; l.Sent = null; l.NeedOn = false; l.WantBright = 0; l.SentBright = -1; l.Wake.Set(); any = true; }
                if (!any) return;
                Free = false;
            }
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(20000); if (!Hand.Taken) LetGo(); });
        }

        public static void StripDark()
        {
            lock (lk)
                foreach (var l in lights.Values)
                {
                    if (!Guest.StripMasked(l.Sku)) continue;
                    var p = l.Want != null ? new List<byte[]>(l.Want) : new List<byte[]>(); p.Add(Guest.BlackPacket());
                    l.Want = p; l.WantFrame = null; l.Sent = null; l.Wake.Set(); Free = false;
                }
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(20000); if (!Hand.Taken) LetGo(); });
        }
        public static void Whole(string sku) { lock (lk) foreach (var l in lights.Values) if (l.Sku == sku) l.Sent = null; }

        public static int Find(int section)
        {
            int n = 0;
            lock (lk)
            {
                Free = false;
                foreach (var l in lights.Values)
                {
                    if (PlainColor.Contains(l.Sku) || Guest.Quiet(l.Sku)) continue;
                    int m = 1 << (section - 1);
                    l.Want = new List<byte[]> { Pkt(0x33, 0x01, 0x01), Pkt(0x33, 0x04, 40),
                        Pkt(0x33, 0x05, 0x15, 0x01, 0, 0, 60, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF),
                        Pkt(0x33, 0x05, 0x15, 0x01, 255, 255, 255, 0, 0, 0, 0, 0, m & 0xFF, (m >> 8) & 0xFF, (m >> 16) & 0xFF) };
                    if (Guest.StripMasked(l.Sku)) l.Want.Add(Guest.BlackPacket());
                    l.Sent = null; l.WantFrame = null; l.WantBright = 0; l.SentBright = -1; n++; l.Wake.Set();
                }
            }
            return n;
        }

        static T W<T>(IAsyncOperation<T> op, int ms)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            while (op.Status == AsyncStatus.Started) { if (DateTime.UtcNow > end) { op.Cancel(); throw new TimeoutException("took too long"); } Thread.Sleep(10); }
            if (op.Status != AsyncStatus.Completed) throw new Exception(op.Status.ToString());
            return op.GetResults();
        }

        static IBuffer Buf(byte[] b) { var w = new DataWriter(); w.WriteBytes(b); return w.DetachBuffer(); }

        static bool Connect(BleLight l)
        {
            if (l.Ch != null) return true;
            if ((DateTime.UtcNow - l.Failed).TotalSeconds < 8) return false;
            try
            {
                l.Dev = W(BluetoothLEDevice.FromBluetoothAddressAsync(l.Addr), 8000);
                if (l.Dev == null) throw new Exception("not found");
                var svcs = W(l.Dev.GetGattServicesAsync(BluetoothCacheMode.Uncached), 10000);
                foreach (var s in svcs.Services)
                {
                    var cs = W(s.GetCharacteristicsForUuidAsync(Write), 5000);
                    if (cs.Status == GattCommunicationStatus.Success && cs.Characteristics.Count > 0) { l.Ch = cs.Characteristics[0]; break; }
                }
                if (l.Ch == null) throw new Exception("no light control (" + svcs.Status + ")");
                l.State = "connected"; Console.WriteLine("Govee Bluetooth connected: " + l.Name); return true;
            }
            catch (Exception e) { Drop(l, "not reached: " + e.Message); return false; }
        }

        static void Drop(BleLight l, string why)
        {
            l.Ch = null; l.State = why; l.Failed = DateTime.UtcNow; l.Sent = null; l.SentBright = -1;
            if (l.Dev != null) { try { l.Dev.Dispose(); } catch { } l.Dev = null; }
        }

        static int connectingNow;
        static void Writer(BleLight l)
        {
            while (true)
            {
                l.Wake.WaitOne(40);
                try
                {
                    if (Free)
                    {
                        if (l.Ch != null || l.Dev != null) { Drop(l, "let go: on Govee's own settings"); l.Failed = DateTime.MinValue; Console.WriteLine("Govee Bluetooth let go: " + l.Name); }
                        continue;
                    }
                    List<byte[]> want; int[][] frame; int fb; bool on;
                    lock (lk) { want = l.Want; l.Want = null; frame = l.WantFrame; fb = l.WantBright; l.WantFrame = null; l.WantBright = 0; on = l.NeedOn; }
                    if (want == null && (l.Ch == null || (DateTime.UtcNow - l.Kept).TotalSeconds < 2)) continue;
                    if (want == null) want = new List<byte[]> { Pkt(0xAA, 0x01) };
                    else if (on && l.Ch != null) { want = new List<byte[]>(want); want.Insert(0, Pkt(0x33, 0x01, 0x01)); lock (lk) l.NeedOn = false; }
                    bool real = want.Count > 1 || want[0][0] != 0xAA;
                    var ch = l.Ch;
                    if (ch == null)
                    {
                        List<BleLight> all; lock (lk) all = lights.Values.ToList();
                        bool stripWaits = l.Sku != Corrector.Light && all.Any(o => o.Sku == Corrector.Light && o.Ch == null && (DateTime.UtcNow - o.Failed).TotalSeconds >= 8);
                        if (!stripWaits && (DateTime.UtcNow - l.Failed).TotalSeconds >= 8 && Interlocked.CompareExchange(ref connectingNow, 1, 0) == 0)
                        {
                            l.Connecting = true; var cl = l;
                            new Thread(() => { try { Connect(cl); } finally { cl.Connecting = false; Interlocked.Exchange(ref connectingNow, 0); cl.Wake.Set(); } }) { IsBackground = true }.Start();
                        }
                        if (real) lock (lk) { if (l.Want == null) { l.Want = want; l.WantFrame = frame; l.WantBright = fb; } }
                        continue;
                    }
                    try
                    {
                        foreach (var pk in want) { var st = W(ch.WriteValueAsync(Buf(pk), GattWriteOption.WriteWithoutResponse), 2000); if (st != GattCommunicationStatus.Success) throw new Exception(st.ToString()); }
                        l.Kept = DateTime.UtcNow;
                        lock (lk) { if (frame != null) { l.Sent = frame; l.SentBright = fb; } else if (fb > 0) l.SentBright = fb; }
                    }
                    catch (Exception e) { Drop(l, "dropped: " + e.Message); if (real) lock (lk) { if (l.Want == null) { l.Want = want; l.WantFrame = frame; l.WantBright = fb; } } }
                }
                catch (Exception e) { Console.WriteLine("Bluetooth " + l.Name + ": " + e.Message); Thread.Sleep(200); }
            }
        }
    }

    class CloudLight { public string Sku, Device, Name, State = "waiting"; public bool? On; public int[] Want; public DateTime Sent; }
    static class GoveeCloud
    {
        const string Api = "https://openapi.api.govee.com/router/api/v1/";
        static readonly object ck = new object();
        static List<CloudLight> lights = new List<CloudLight>();
        static string problem = "no key yet (LIGHT_HIVE_GOVEE_API_KEY)";
        static DateTime listed = DateTime.MinValue;
        static bool started;

        static string Key()
        {
            return Environment.GetEnvironmentVariable("LIGHT_HIVE_GOVEE_API_KEY", EnvironmentVariableTarget.User)
                ?? Environment.GetEnvironmentVariable("LIGHT_HIVE_GOVEE_API_KEY");
        }

        public static object Status()
        {
            lock (ck)
            {
                if (lights.Count == 0) return problem;
                return lights.Select(l => new Dictionary<string, object> { { "name", l.Name }, { "sku", l.Sku }, { "state", l.State } }).ToList();
            }
        }

        public static void Color(int r, int g, int b, int bright, string only = null, bool skipBle = false)
        {
            lock (ck)
            {
                if (!started) { started = true; new Thread(Pump) { IsBackground = true }.Start(); }
                var lan = new HashSet<string>(Govee.Devices().Select(x => x.Id));
                foreach (var l in lights)
                {
                    if (only != null && l.Sku != only) continue;
                    if (lan.Contains(l.Device)) continue;
                    if (skipBle && GoveeBle.Connected(l.Sku)) continue;
                    if (Guest.Quiet(l.Sku)) continue;
                    l.Want = new[] { r, g, b, bright };
                }
                if (only == null) pending = new[] { r, g, b, bright };
            }
        }
        static int[] pending;

        static void List(string key)
        {
            var d = Json.Deserialize<Dictionary<string, object>>(Http("GET", Api + "user/devices", key, null));
            var lan = new HashSet<string>(Govee.Devices().Select(x => x.Id));
            var list = new List<CloudLight>(); var all = new List<CloudLight>();
            foreach (var o in (System.Collections.ArrayList)d["data"])
            {
                var x = (Dictionary<string, object>)o;
                string dev = Convert.ToString(x["device"]);
                if (Convert.ToString(x["sku"]) == "BaseGroup") continue;
                var light = new CloudLight { Sku = Convert.ToString(x["sku"]), Device = dev, Name = Convert.ToString(x.ContainsKey("deviceName") ? x["deviceName"] : x["sku"]) };
                all.Add(light);
                if (lan.Contains(dev)) continue;
                list.Add(light);
            }
            lock (ck) { lights = list; every = all; foreach (var l in lights) l.Want = pending; problem = list.Count == 0 ? "no Govee lights on this account need the cloud" : null; }
        }

        static List<CloudLight> every = new List<CloudLight>();
        static readonly Dictionary<string, List<KeyValuePair<string, object>>> scenes = new Dictionary<string, List<KeyValuePair<string, object>>>();
        static readonly Dictionary<string, DateTime> scenesAsked = new Dictionary<string, DateTime>();
        public static readonly string[] MusicModes = { "Energic", "Rhythm", "Spectrum", "Rolling", "Separation", "Hopping", "PianoKeys", "Fountain", "DayAndNight", "Sprouting", "Shiny" };

        public static void Prefetch(string sku)
        {
            string key = Key(); if (string.IsNullOrEmpty(key)) return; CloudLight l;
            lock (ck)
            {
                DateTime asked; scenesAsked.TryGetValue(sku, out asked);
                if (scenes.ContainsKey(sku) || (DateTime.UtcNow - asked).TotalSeconds <= 30) return;
                l = every.FirstOrDefault(x => x.Sku == sku); if (l == null) return;
                scenesAsked[sku] = DateTime.UtcNow;
                if (!started) { started = true; new Thread(Pump) { IsBackground = true }.Start(); }
            }
            ThreadPool.QueueUserWorkItem(_ => AskScenes(key, l));
        }

        public static List<string> SceneNames(string sku)
        {
            lock (ck) { List<KeyValuePair<string, object>> l; return scenes.TryGetValue(sku, out l) ? l.Select(kv => kv.Key).Distinct().ToList() : new List<string>(); }
        }

        public static string Scene(string sku, IList<string> names, int pick, int bright)
        {
            CloudLight l; string key = Key(); if (string.IsNullOrEmpty(key) || Guest.Quiet(sku) || Guest.StripMasked(sku)) return null;
            lock (ck) l = every.FirstOrDefault(x => x.Sku == sku);
            if (l == null) return null;
            List<KeyValuePair<string, object>> have;
            lock (ck) scenes.TryGetValue(sku, out have);
            DateTime asked; lock (ck) scenesAsked.TryGetValue(sku, out asked);
            if (have == null && (DateTime.UtcNow - asked).TotalSeconds > 30) { lock (ck) scenesAsked[sku] = DateTime.UtcNow; var dev = l; ThreadPool.QueueUserWorkItem(_ => AskScenes(key, dev)); }
            string chosen = null; object value = null; string type = "devices.capabilities.dynamic_scene", instance = "lightScene";
            foreach (string want in names)
            {
                string w = (want ?? "").Trim();
                if (w.StartsWith("music:", StringComparison.OrdinalIgnoreCase))
                {
                    int m = Array.FindIndex(MusicModes, x => x.Equals(w.Substring(6).Trim(), StringComparison.OrdinalIgnoreCase));
                    if (m < 0) continue;
                    chosen = "music: " + MusicModes[m]; type = "devices.capabilities.music_setting"; instance = "musicMode";
                    value = new Dictionary<string, object> { { "musicMode", m + 1 }, { "sensitivity", 100 }, { "autoColor", 1 } };
                    break;
                }
                if (have == null) continue;
                var hits = have.Where(kv => kv.Key.Equals(w, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0) hits = have.Where(kv => kv.Key.StartsWith(w, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0) continue;
                var kv2 = hits[((pick % hits.Count) + hits.Count) % hits.Count]; chosen = kv2.Key; value = kv2.Value;
                break;
            }
            if (chosen == null) return null;
            string t2 = type, i2 = instance; object v2 = value;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    lock (l)
                    {
                        if (l.On != true) { Send(key, l, "devices.capabilities.on_off", "powerSwitch", 1); l.On = true; }
                        Send(key, l, "devices.capabilities.range", "brightness", Math.Max(1, Math.Min(100, bright))); SendAny(key, l, t2, i2, v2);
                    }
                    l.State = "ok";
                }
                catch (Exception e) { l.State = "effect not started: " + e.Message; }
            });
            return chosen;
        }

        static void AskScenes(string key, CloudLight l)
        {
            try
            {
                var body = new Dictionary<string, object> { { "requestId", Guid.NewGuid().ToString() }, { "payload", new Dictionary<string, object> { { "sku", l.Sku }, { "device", l.Device } } } };
                var d = Json.Deserialize<Dictionary<string, object>>(Http("POST", Api + "device/scenes", key, Json.Serialize(body)));
                var list = new List<KeyValuePair<string, object>>();
                var caps = ((Dictionary<string, object>)d["payload"])["capabilities"] as System.Collections.ArrayList;
                foreach (Dictionary<string, object> c in caps)
                {
                    var p = c["parameters"] as Dictionary<string, object>; if (p == null || !p.ContainsKey("options")) continue;
                    foreach (Dictionary<string, object> o in (System.Collections.ArrayList)p["options"])
                        list.Add(new KeyValuePair<string, object>(Regex.Replace(Convert.ToString(o["name"]), @"\s+", " ").Trim(), o["value"]));
                }
                lock (ck) scenes[l.Sku] = list;
            }
            catch (Exception e) { Console.WriteLine("Govee scenes for " + l.Sku + ": " + e.Message); }
        }

        public static void Cancel(string sku) { lock (ck) foreach (var l in lights) if (l.Sku == sku) l.Want = null; }

        static readonly object before = new object();
        static string BeforeFile { get { return Path.Combine(DbdSurvivorLedSync.Home, "govee-before.json"); } }
        public static bool Saved { get { return System.IO.File.Exists(BeforeFile); } }

        static void EnsureListed(string key)
        {
            lock (ck) { if (!started) { started = true; new Thread(Pump) { IsBackground = true }.Start(); } if (every.Count > 0) return; }
            try { List(key); listed = DateTime.UtcNow; } catch (Exception e) { lock (ck) problem = "Govee cloud: " + e.Message; }
        }

        static readonly string[] Kept = { "powerSwitch", "brightness", "colorRgb", "colorTemperatureK" };
        static Dictionary<string, object> State(string key, CloudLight l)
        {
            var body = new Dictionary<string, object> { { "requestId", Guid.NewGuid().ToString() }, { "payload", new Dictionary<string, object> { { "sku", l.Sku }, { "device", l.Device } } } };
            var d = Json.Deserialize<Dictionary<string, object>>(Http("POST", Api + "device/state", key, Json.Serialize(body)));
            var s = new Dictionary<string, object> { { "sku", l.Sku } };
            foreach (Dictionary<string, object> c in (System.Collections.ArrayList)((Dictionary<string, object>)d["payload"])["capabilities"])
            {
                string inst = Convert.ToString(c["instance"]); var st = c.ContainsKey("state") ? c["state"] as Dictionary<string, object> : null;
                if (!Kept.Contains(inst) || st == null || !st.ContainsKey("value")) continue;
                object v = st["value"]; if (v is int || v is long || v is decimal || v is double) s[inst] = Convert.ToInt32(v);
            }
            return s;
        }

        public static int[] StripColour()
        {
            string key = Key(); if (string.IsNullOrEmpty(key)) return null;
            EnsureListed(key);
            CloudLight l; lock (ck) l = every.FirstOrDefault(x => x.Sku == Guest.Strip); if (l == null) return null;
            var s = State(key, l); object v; if (!s.TryGetValue("colorRgb", out v)) return null;
            int rgb = Convert.ToInt32(v); if (rgb == 0) return null;
            int r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF, top = Math.Max(r, Math.Max(g, b));
            return new[] { r * 255 / top, g * 255 / top, b * 255 / top };
        }
        public static void GradientOff(string sku) { Gradient(sku, false); }
        public static void Gradient(string sku, bool on)
        {
            string key = Key(); if (string.IsNullOrEmpty(key)) return;
            EnsureListed(key);
            List<CloudLight> all; lock (ck) all = every.Where(x => x.Sku == sku).ToList();
            foreach (var l in all)
                try { SendAny(key, l, "devices.capabilities.toggle", "gradientToggle", on ? 1 : 0); }
                catch (Exception e) { Console.WriteLine("Govee gradient: " + e.Message); }
        }
        public static void Paint(string sku, int[] sections, int[] c)
        {
            string key = Key(); if (string.IsNullOrEmpty(key)) return;
            List<CloudLight> all; lock (ck) all = every.Where(x => x.Sku == sku).ToList();
            foreach (var l in all)
                try { SendAny(key, l, "devices.capabilities.segment_color_setting", "segmentedColorRgb", new Dictionary<string, object> { { "segment", sections.Select(s => s - 1).ToList() }, { "rgb", (c[0] << 16) | (c[1] << 8) | c[2] } }); }
                catch (Exception e) { Console.WriteLine("Govee cloud sections: " + e.Message); }
        }

        public static volatile bool Remembering;
        public static void Remember()
        {
            string key = Key(); if (string.IsNullOrEmpty(key)) return;
            Remembering = true;
            try { RememberNow(key); } finally { Remembering = false; }
        }
        static void RememberNow(string key)
        {
            lock (before)
            {
                if (Saved) return;
                EnsureListed(key);
                List<CloudLight> all; lock (ck) all = every.ToList();
                var got = new Dictionary<string, object>();
                var asks = all.Select(l => { var th = new Thread(() => { try { var s = State(key, l); lock (got) got[l.Device] = s; } catch (Exception e) { Console.WriteLine("Govee state for " + l.Sku + ": " + e.Message); } }) { IsBackground = true }; th.Start(); return th; }).ToList();
                foreach (var th in asks) th.Join(6000);
                Dictionary<string, object> copy; lock (got) copy = new Dictionary<string, object>(got);
                if (copy.Count == 0) return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(BeforeFile));
                    System.IO.File.WriteAllText(BeforeFile, Json.Serialize(new Dictionary<string, object> { { "time", DateTime.UtcNow.ToString("o") }, { "lights", copy } }));
                }
                catch (Exception e) { Console.WriteLine("Govee state not saved: " + e.Message); }
            }
        }

        public static void Restore(bool offIfUnknown)
        {
            lock (ck) { foreach (var l in lights) l.Want = null; pending = null; }
            string key = Key(); if (string.IsNullOrEmpty(key)) return;
            new Thread(() =>
            {
                lock (before)
                {
                    try
                    {
                        Thread.Sleep(1500);
                        if (Hand.Taken) return;
                        Dictionary<string, object> saved = null;
                        try { if (Saved) saved = Json.Deserialize<Dictionary<string, object>>(System.IO.File.ReadAllText(BeforeFile))["lights"] as Dictionary<string, object>; }
                        catch (Exception e) { Console.WriteLine("Govee state not read: " + e.Message); }
                        if (saved == null && !offIfUnknown) return;
                        EnsureListed(key);
                        List<CloudLight> all; lock (ck) all = every.ToList();
                        foreach (var l in all)
                        {
                            if (Hand.Taken) return;
                            object o; var s = saved != null && saved.TryGetValue(l.Device, out o) ? o as Dictionary<string, object> : null;
                            try
                            {
                                lock (l)
                                {
                                    if (s == null) { if (!offIfUnknown) continue; Send(key, l, "devices.capabilities.on_off", "powerSwitch", 0); l.On = false; }
                                    else if (s.ContainsKey("powerSwitch") && Convert.ToInt32(s["powerSwitch"]) == 0) { Send(key, l, "devices.capabilities.on_off", "powerSwitch", 0); l.On = false; }
                                    else
                                    {
                                        Func<string, int> at = k => s.ContainsKey(k) ? Convert.ToInt32(s[k]) : 0;
                                        Send(key, l, "devices.capabilities.on_off", "powerSwitch", 1); l.On = true;
                                        if (at("brightness") > 0) Send(key, l, "devices.capabilities.range", "brightness", Math.Max(1, Math.Min(100, at("brightness"))));
                                        if (at("colorRgb") > 0) Send(key, l, "devices.capabilities.color_setting", "colorRgb", at("colorRgb"));
                                        else if (at("colorTemperatureK") > 0) Send(key, l, "devices.capabilities.color_setting", "colorTemperatureK", at("colorTemperatureK"));
                                    }
                                }
                                l.State = "back on its own settings";
                            }
                            catch (Exception e) { l.State = "not put back: " + e.Message; Console.WriteLine("Govee " + l.Sku + " not put back: " + e.Message); }
                        }
                        try { if (Saved) System.IO.File.Delete(BeforeFile); } catch { }
                        Console.WriteLine("Govee lights put back on their own settings.");
                    }
                    catch (Exception e) { Console.WriteLine("Govee put back: " + e.Message); }
                }
            }) { IsBackground = true }.Start();
        }

        static void SendAny(string key, CloudLight l, string type, string instance, object value)
        {
            if (Guest.Quiet(l.Sku)) return;
            var body = new Dictionary<string, object> { { "requestId", Guid.NewGuid().ToString() }, { "payload", new Dictionary<string, object> {
                { "sku", l.Sku }, { "device", l.Device }, { "capability", new Dictionary<string, object> { { "type", type }, { "instance", instance }, { "value", value } } } } } };
            var d = Json.Deserialize<Dictionary<string, object>>(Http("POST", Api + "device/control", key, Json.Serialize(body)));
            Check(d);
        }

        static void Pump()
        {
            while (true)
            {
                Thread.Sleep(100);
                if (Remembering) continue;
                string key = Key();
                if (string.IsNullOrEmpty(key)) { lock (ck) { lights.Clear(); problem = "no key yet (LIGHT_HIVE_GOVEE_API_KEY)"; } Thread.Sleep(5000); continue; }
                if ((DateTime.UtcNow - listed).TotalMinutes > 10) { listed = DateTime.UtcNow; try { List(key); } catch (Exception e) { lock (ck) problem = "Govee cloud: " + e.Message; } }
                List<CloudLight> all; lock (ck) all = lights.ToList();
                foreach (var l in all)
                {
                    int[] w; lock (ck) { w = l.Want; if (w == null || (DateTime.UtcNow - l.Sent).TotalMilliseconds < 1000) continue; l.Want = null; l.Sent = DateTime.UtcNow; }
                    try
                    {
                        bool off = w[0] + w[1] + w[2] == 0;
                        if (off) { Send(key, l, "devices.capabilities.on_off", "powerSwitch", 0); l.On = false; }
                        else
                        {
                            if (l.On != true) { Send(key, l, "devices.capabilities.on_off", "powerSwitch", 1); l.On = true; }
                            Send(key, l, "devices.capabilities.range", "brightness", Math.Max(1, Math.Min(100, w[3])));
                            Send(key, l, "devices.capabilities.color_setting", "colorRgb", (w[0] << 16) | (w[1] << 8) | w[2]);
                            if (Guest.StripMasked(l.Sku)) BlackEnd(key, l);
                        }
                        l.State = "ok";
                    }
                    catch (Exception e) { l.State = "not reached: " + e.Message; }
                }
            }
        }

        public static void Off(ICollection<string> skus)
        {
            string key = Key(); if (string.IsNullOrEmpty(key)) return;
            EnsureListed(key);
            List<CloudLight> all; lock (ck) { all = every.Where(x => skus.Contains(x.Sku)).ToList(); foreach (var l in lights) if (skus.Contains(l.Sku)) l.Want = null; }
            foreach (var l in all)
                try { lock (l) { Send(key, l, "devices.capabilities.on_off", "powerSwitch", 0); l.On = false; } l.State = "off"; }
                catch (Exception e) { l.State = "not turned off: " + e.Message; Console.WriteLine("Govee " + l.Sku + " not turned off: " + e.Message); }
        }
        public static void Wake(ICollection<string> skus) { lock (ck) foreach (var l in every) if (skus.Contains(l.Sku)) { l.On = false; l.State = "waiting"; } }

        static void Check(Dictionary<string, object> d)
        {
            object c, m; int code = d != null && (d.TryGetValue("code", out c) || d.TryGetValue("status", out c)) ? Convert.ToInt32(c) : 0;
            if (code == 200) return;
            string said = d != null && (d.TryGetValue("message", out m) || d.TryGetValue("msg", out m)) ? Convert.ToString(m) : "no answer";
            throw new Exception(said.ToLowerInvariant().Contains("offline") || said.ToLowerInvariant().Contains("not online") ? "offline (Govee says the light isn't connected: check its power and Wi-Fi)" : said);
        }

        static void BlackEnd(string key, CloudLight l)
        {
            SendAny(key, l, "devices.capabilities.segment_color_setting", "segmentedColorRgb",
                new Dictionary<string, object> { { "segment", Guest.StripDark.Select(s => s - 1).ToList() }, { "rgb", 0 } });
        }
        public static void StripDark()
        {
            string key = Key(); if (string.IsNullOrEmpty(key)) return;
            List<CloudLight> all; lock (ck) all = every.Where(x => Guest.StripMasked(x.Sku) && x.On == true).ToList();
            foreach (var l in all) try { lock (l) BlackEnd(key, l); } catch (Exception e) { l.State = "strip end not darkened: " + e.Message; }
        }

        static void Send(string key, CloudLight l, string type, string instance, int value)
        {
            if (Guest.Quiet(l.Sku) && !(instance == "powerSwitch" && value == 0)) return;
            var body = new Dictionary<string, object> { { "requestId", Guid.NewGuid().ToString() }, { "payload", new Dictionary<string, object> {
                { "sku", l.Sku }, { "device", l.Device }, { "capability", new Dictionary<string, object> { { "type", type }, { "instance", instance }, { "value", value } } } } } };
            var d = Json.Deserialize<Dictionary<string, object>>(Http("POST", Api + "device/control", key, Json.Serialize(body)));
            Check(d);
        }

        static string Http(string method, string url, string key, string body)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method; req.Timeout = 5000; req.Headers["Govee-API-Key"] = key; req.ContentType = "application/json";
            if (body != null) { var bytes = Encoding.UTF8.GetBytes(body); req.ContentLength = bytes.Length; using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length); }
            try { using (var res = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(res.GetResponseStream())) return rd.ReadToEnd(); }
            catch (WebException e) { var r = e.Response as HttpWebResponse; throw new Exception(r != null ? "Govee said " + (int)r.StatusCode : e.Message); }
        }
    }

    static void Redirect(NetworkStream stream, string to)
    {
        byte[] h = Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: " + to + "\r\nContent-Length: 0\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n");
        stream.Write(h, 0, h.Length);
    }

    static class Corrector
    {
        public const int Sections = 15;
        public const string Light = "";
        public static Dictionary<int, string> Lost() { return new Dictionary<int, string>(); }
        public static int[] Fix(string gone, int r, int g, int b) { return new[] { r, g, b }; }
    }

    // The tray icon: open the page, start with Windows on or off, quit. The program has no window of its own; the page is
    // its window.
    static class Tray
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "DBD Survivor LED Sync";
        public static bool StartsWithWindows
        {
            get { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
            set
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue(RunName, "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --quiet"); else k.DeleteValue(RunName, false);
            }
        }
        public static System.Drawing.Icon MakeIcon()
        {
            var bmp = new System.Drawing.Bitmap(32, 32);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(System.Drawing.Color.Transparent);
                using (var red = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 59, 59))) g.FillEllipse(red, 2, 2, 28, 28);
                using (var dark = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(17, 19, 26))) g.FillEllipse(dark, 9, 9, 14, 14);
                using (var dot = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(255, 210, 63))) g.FillEllipse(dot, 13, 13, 6, 6);
            }
            return System.Drawing.Icon.FromHandle(bmp.GetHicon());
        }
        public static void Start()
        {
            var t = new Thread(() =>
            {
                try
                {
                    var menu = new System.Windows.Forms.ContextMenuStrip();
                    menu.Items.Add("Open DBD Survivor LED Sync", null, (a, b) => OpenPage());
                    var auto = new System.Windows.Forms.ToolStripMenuItem("Start with Windows") { Checked = StartsWithWindows };
                    auto.Click += (a, b) => { try { StartsWithWindows = !auto.Checked; auto.Checked = StartsWithWindows; } catch { } };
                    menu.Items.Add(auto);
                    menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                    menu.Items.Add("Quit", null, (a, b) => Quit());
                    var icon = new System.Windows.Forms.NotifyIcon { Icon = MakeIcon(), Text = "DBD Survivor LED Sync", ContextMenuStrip = menu, Visible = true };
                    icon.DoubleClick += (a, b) => OpenPage();
                    AppDomain.CurrentDomain.ProcessExit += (a, b) => { try { icon.Visible = false; } catch { } };
                    System.Windows.Forms.Application.Run();
                }
                catch (Exception e) { Console.WriteLine("Tray: " + e.Message); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }
    }
}
