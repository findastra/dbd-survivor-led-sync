// DBD Survivor LED Sync's installer: one file people download. It carries the program inside it, installs for this
// Windows user only (no admin), adds a Start menu shortcut and an Apps entry to uninstall it, and can start it with
// Windows. Its window wears the program page's colors: near black, red, the yellow seizure warning (once, in the cover).
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Setup
{
    public const string Name = "DBD Survivor LED Sync", Version = "1.0.1", Exe = "dbd-survivor-led-sync.exe", Port = "38790";
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    public static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DBDSurvivorLEDSync", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static readonly Color Bg = Color.FromArgb(5, 5, 7), Card = Color.FromArgb(17, 18, 23), Line = Color.FromArgb(42, 44, 52),
        Ink = Color.FromArgb(242, 245, 248), Soft = Color.FromArgb(195, 204, 213), Red = Color.FromArgb(255, 59, 59), Yellow = Color.FromArgb(255, 212, 0);

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    static void Main(string[] args)
    {
        // Sharp, full-size text on big and high-DPI screens (2026-12-01: on another PC the window was too small to read).
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // --silent installs (or with --uninstall, uninstalls) with no window; --snapshot <file.png> saves a picture of the
        // window without showing it (for the README and for checking the look).
        if (args.Contains("--silent")) { if (args.Contains("--uninstall")) Uninstall(); else Install(!args.Contains("--no-autostart")); return; }
        int snap = Array.IndexOf(args, "--snapshot");
        if (snap >= 0 && snap + 1 < args.Length)
        {
            var w = new Window(args.Contains("--uninstall")) { StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), ShowInTaskbar = false, Opacity = 0.01 };
            w.Shown += (a, b) =>
            {
                Application.DoEvents();
                using (var bmp = new Bitmap(w.Width, w.Height)) { w.DrawToBitmap(bmp, new Rectangle(Point.Empty, w.Size)); bmp.Save(args[snap + 1], System.Drawing.Imaging.ImageFormat.Png); }
                w.Close();
            };
            Application.Run(w);
            return;
        }
        Application.Run(new Window(args.Contains("--uninstall")));
    }

    public static bool Installed { get { return File.Exists(Path.Combine(Dir, Exe)); } }

    // Asks a running copy to quit (its own /quit, on this PC only), then waits for it to let go of its files.
    public static void StopRunning()
    {
        try
        {
            using (var c = new TcpClient("127.0.0.1", int.Parse(Port)))
            {
                var s = c.GetStream(); var req = Encoding.ASCII.GetBytes("POST /quit HTTP/1.0\r\nHost: 127.0.0.1:" + Port + "\r\nContent-Length: 0\r\n\r\n");
                s.Write(req, 0, req.Length); s.ReadTimeout = 2000; try { s.ReadByte(); } catch { }
            }
        }
        catch { }
        for (int i = 0; i < 40 && Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Length > 0; i++) Thread.Sleep(150);
    }

    public static void Install(bool startWithWindows)
    {
        StopRunning();
        Directory.CreateDirectory(Dir);
        var asm = Assembly.GetExecutingAssembly();
        foreach (string res in asm.GetManifestResourceNames().Where(r => r.StartsWith("app/")))
            using (var from = asm.GetManifestResourceStream(res))
            using (var to = File.Create(Path.Combine(Dir, res.Substring(4)))) from.CopyTo(to);
        string self = asm.Location, setupCopy = Path.Combine(Dir, "dbd-survivor-led-sync-setup.exe");
        if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(setupCopy), StringComparison.OrdinalIgnoreCase)) File.Copy(self, setupCopy, true);
        string exe = Path.Combine(Dir, Exe);
        MakeShortcut(Shortcut, exe);
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", Name); k.SetValue("DisplayVersion", Version); k.SetValue("Publisher", "Astra");
            k.SetValue("DisplayIcon", exe); k.SetValue("InstallLocation", Dir);
            k.SetValue("UninstallString", "\"" + setupCopy + "\" --uninstall");
            k.SetValue("URLInfoAbout", "https://github.com/findastra/dbd-survivor-led-sync");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            if (startWithWindows) k.SetValue(Name, "\"" + exe + "\" --quiet"); else k.DeleteValue(Name, false);
    }

    public static void Uninstall()
    {
        StopRunning();
        try { File.Delete(Shortcut); } catch { }
        try { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.DeleteValue(Name, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
        // The folder goes a moment after this window closes (this installer runs from inside it).
        Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 2 /nobreak >nul & rmdir /s /q \"" + Dir + "\"") { CreateNoWindow = true, UseShellExecute = false });
    }

    static void MakeShortcut(string lnk, string target)
    {
        Type shell = Type.GetTypeFromProgID("WScript.Shell");
        dynamic sh = Activator.CreateInstance(shell);
        dynamic s = sh.CreateShortcut(lnk);
        s.TargetPath = target; s.WorkingDirectory = Path.GetDirectoryName(target); s.IconLocation = target + ",0";
        s.Description = "Your room's lights play Dead by Daylight with you";
        s.Save();
    }

    public static void Launch() { try { Process.Start(new ProcessStartInfo(Path.Combine(Dir, Exe)) { UseShellExecute = true, WorkingDirectory = Dir }); } catch { } }
}

// A pill button like the page's: red with black text, or quiet with a grey line.
class Pill : Button
{
    public bool Main;
    public Pill(string text, bool main, float s)
    {
        Text = text; Main = main; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 12f, FontStyle.Bold); Height = (int)(48 * s); Width = (int)((main ? 170 : 130) * s);
        BackColor = Setup.Bg; ForeColor = main ? Color.Black : Setup.Ink; SetStyle(ControlStyles.SupportsTransparentBackColor, true);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Parent != null ? Parent.BackColor : Setup.Bg);
        var r = new Rectangle(1, 1, Width - 3, Height - 3);
        using (var path = Round(r, r.Height / 2))
        {
            bool hot = ClientRectangle.Contains(PointToClient(MousePosition));
            if (Main) using (var b = new SolidBrush(Enabled ? (hot ? Color.FromArgb(255, 95, 95) : Setup.Red) : Color.FromArgb(90, 40, 40))) g.FillPath(b, path);
            else using (var p = new Pen(hot ? Setup.Soft : Setup.Line, 1.5f)) g.DrawPath(p, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Main ? Color.Black : Setup.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
    public static GraphicsPath Round(Rectangle r, int rad)
    {
        var p = new GraphicsPath(); int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
}

// A tick box drawn like the page's: a rounded square, red with a black tick when on, sized to its text.
class Tick : CheckBox
{
    public Tick(string text) { Text = text; Checked = true; Cursor = Cursors.Hand; AutoSize = false; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Parent != null ? Parent.BackColor : Setup.Bg);
        int box = Font.Height, top = (Height - box) / 2;
        var r = new Rectangle(1, top, box - 2, box - 2);
        using (var path = Pill.Round(r, Math.Max(2, box / 5)))
        {
            if (Checked) using (var b = new SolidBrush(Setup.Red)) g.FillPath(b, path);
            using (var p = new Pen(Checked ? Setup.Red : Setup.Soft, Math.Max(1.5f, box / 14f))) g.DrawPath(p, path);
        }
        if (Checked)
            using (var p = new Pen(Color.Black, Math.Max(2f, box / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(r.X + r.Width * .24f, r.Y + r.Height * .52f), new PointF(r.X + r.Width * .43f, r.Y + r.Height * .72f), new PointF(r.X + r.Width * .78f, r.Y + r.Height * .30f) });
        var text = new Rectangle(box + box / 2, 0, Width - box - box / 2, Height);
        TextRenderer.DrawText(g, Text, Font, text, Setup.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.WordBreak);
    }
}

class Window : Form
{
    readonly bool uninstall;
    readonly Label status = new Label(), title = new Label(), sub = new Label();
    readonly Tick autoStart = new Tick("Start with Windows (it waits by the clock until you play)"), openNow = new Tick("Open it when it’s installed");
    readonly Pill go, cancel;
    readonly int barH;
    Point drag;

    public Window(bool uninstallMode)
    {
        uninstall = uninstallMode;
        Text = Setup.Name + (uninstall ? " · Uninstall" : " · Setup");
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen; BackColor = Setup.Bg; ForeColor = Setup.Ink;
        DoubleBuffered = true; Font = new Font("Segoe UI", 12f);
        // Sizes below are at 100% scaling; s grows them with the screen's scaling (fonts in points grow by themselves).
        float s; using (var g0 = CreateGraphics()) s = g0.DpiX / 96f;
        Func<int, int> S = v => (int)Math.Round(v * s);
        int w = S(720), pad = S(24);
        ClientSize = new Size(w, S(400));
        try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }

        // The title row, with the × to close (people can always X out).
        barH = S(48);
        var bar = new Panel { Bounds = new Rectangle(1, 1, w - 2, barH - 1), BackColor = Setup.Bg };
        var name = new Label { Text = Setup.Name, ForeColor = Setup.Ink, Font = new Font("Segoe UI", 12f, FontStyle.Bold), AutoSize = true };
        var x = new Label { Text = "×", ForeColor = Setup.Soft, Font = new Font("Segoe UI", 18f), Size = new Size(barH, barH), TextAlign = ContentAlignment.MiddleCenter, Location = new Point(w - 2 - barH, 0), Cursor = Cursors.Hand };
        x.MouseEnter += (a, b) => { x.BackColor = Setup.Red; x.ForeColor = Color.Black; }; x.MouseLeave += (a, b) => { x.BackColor = Setup.Bg; x.ForeColor = Setup.Soft; };
        x.Click += (a, b) => Close();
        MouseEventHandler down = (a, e) => drag = e.Location, move = (a, e) => { if (e.Button == MouseButtons.Left) Location = new Point(Location.X + e.X - drag.X, Location.Y + e.Y - drag.Y); };
        bar.MouseDown += down; bar.MouseMove += move; name.MouseDown += down; name.MouseMove += move;
        bar.Controls.Add(name); bar.Controls.Add(x); Controls.Add(bar);
        name.Location = new Point(pad, (barH - name.PreferredHeight) / 2);

        int y = barH + S(12);
        if (!uninstall)
        {
            // The cover: the name, what it does and the seizure warning (docs\images\dbd-survivor-led-sync-cover-20261201.html).
            Image cover = null;
            try { cover = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("cover.png")); } catch { }
            int cw = w - 2 * pad, ch = cover != null ? cover.Height * cw / cover.Width : cw * 7 / 20;
            var pic = new PictureBox { Bounds = new Rectangle(pad, y, cw, ch), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Setup.Bg, Image = cover };
            Controls.Add(pic); y = pic.Bottom + S(20);
        }

        title.Text = uninstall ? "Uninstall " + Setup.Name + "?" : Setup.Installed ? "Update " + Setup.Name : "Install " + Setup.Name;
        title.Font = new Font("Segoe UI", 20f, FontStyle.Bold); title.ForeColor = Setup.Ink; title.AutoSize = true; title.Location = new Point(pad - S(3), y); Controls.Add(title);
        y = title.Bottom + S(4);
        sub.Text = uninstall ? "Removes the program, its Start menu shortcut and its start with Windows. Your effect settings stay, in case you come back."
            : "Installs for you only, in your user folder: no admin needed. Version " + Setup.Version + ".";
        sub.ForeColor = Setup.Soft; sub.MaximumSize = new Size(w - 2 * pad, 0); sub.AutoSize = true; sub.Location = new Point(pad - S(2), y); Controls.Add(sub); y = sub.Bottom + S(16);

        if (!uninstall)
        {
            foreach (var box in new[] { autoStart, openNow })
            {
                box.ForeColor = Setup.Ink; box.Bounds = new Rectangle(pad, y, w - 2 * pad, S(36));
                Controls.Add(box); y += S(40);
            }
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) if (Setup.Installed && (k == null || k.GetValue(Setup.Name) == null)) autoStart.Checked = false;
            y += S(4);
        }

        // What it is doing, on its own line so a long message never hides behind the buttons.
        status.ForeColor = Setup.Soft; status.AutoSize = false; status.Bounds = new Rectangle(pad - S(2), y, w - 2 * pad, S(30)); status.TextAlign = ContentAlignment.MiddleLeft; status.AutoEllipsis = true;
        Controls.Add(status); y = status.Bottom + S(10);

        go = new Pill(uninstall ? "Uninstall" : Setup.Installed ? "Update" : "Install", true, s);
        cancel = new Pill("Cancel", false, s);
        go.Location = new Point(w - pad - go.Width, y); cancel.Location = new Point(go.Left - S(12) - cancel.Width, y);
        Controls.Add(go); Controls.Add(cancel);
        ClientSize = new Size(w, go.Bottom + pad);
        cancel.Click += (a, b) => Close();
        go.Click += (a, b) => Run();
        AcceptButton = go; CancelButton = cancel;
    }

    void Run()
    {
        if (go.Text == "Done") { Close(); return; }
        go.Enabled = false; cancel.Enabled = false; status.Text = uninstall ? "Uninstalling…" : "Installing…"; Refresh();
        try
        {
            if (uninstall) { Setup.Uninstall(); status.Text = "Uninstalled. Thanks for playing."; }
            else
            {
                Setup.Install(autoStart.Checked);
                status.Text = "Installed. Find it in the Start menu, or by the clock while it runs.";
                if (openNow.Checked) Setup.Launch();
            }
            go.Text = "Done"; go.Enabled = true; go.Invalidate(); cancel.Visible = false;
        }
        catch (Exception e)
        {
            status.ForeColor = Setup.Red; status.Text = (uninstall ? "Couldn’t uninstall: " : "Couldn’t install: ") + e.Message;
            go.Enabled = true; cancel.Enabled = true; go.Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var p = new Pen(Setup.Red, 1)) e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        using (var p = new Pen(Setup.Line, 1)) e.Graphics.DrawLine(p, 1, barH, ClientSize.Width - 2, barH);
    }
}
