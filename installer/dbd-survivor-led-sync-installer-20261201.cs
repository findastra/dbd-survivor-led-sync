// DBD Survivor LED Sync's installer: one file people download. It carries the program inside it, installs for this
// Windows user only (no admin), adds a Start menu shortcut and an Apps entry to uninstall it, and can start it with
// Windows. Its window wears the program page's colours: near black, red, the yellow seizure warning.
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
    public const string Name = "DBD Survivor LED Sync", Version = "1.0.0", Exe = "dbd-survivor-led-sync.exe", Port = "38790";
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    public static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DBDSurvivorLEDSync", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static readonly Color Bg = Color.FromArgb(5, 5, 7), Card = Color.FromArgb(17, 18, 23), Line = Color.FromArgb(42, 44, 52),
        Ink = Color.FromArgb(242, 245, 248), Soft = Color.FromArgb(195, 204, 213), Red = Color.FromArgb(255, 59, 59), Yellow = Color.FromArgb(255, 212, 0);

    [STAThread]
    static void Main(string[] args)
    {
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
    public Pill(string text, bool main)
    {
        Text = text; Main = main; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 10.5f, FontStyle.Bold); Height = 38; Width = main ? 150 : 110;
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

class Window : Form
{
    readonly bool uninstall;
    readonly Label status = new Label(), title = new Label(), sub = new Label();
    readonly CheckBox autoStart = new CheckBox(), openNow = new CheckBox();
    readonly Pill go, cancel;
    Point drag;

    public Window(bool uninstallMode)
    {
        uninstall = uninstallMode;
        Text = Setup.Name + (uninstall ? " · Uninstall" : " · Setup");
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterScreen; BackColor = Setup.Bg; ForeColor = Setup.Ink;
        ClientSize = new Size(620, uninstall ? 300 : 640); DoubleBuffered = true; Font = new Font("Segoe UI", 10f);
        try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }

        // The title row, with the × to close (people can always X out).
        var bar = new Panel { Bounds = new Rectangle(0, 0, ClientSize.Width, 40), BackColor = Setup.Bg };
        var name = new Label { Text = Setup.Name, ForeColor = Setup.Ink, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), AutoSize = true, Location = new Point(16, 11) };
        var x = new Label { Text = "×", ForeColor = Setup.Soft, Font = new Font("Segoe UI", 16f), Size = new Size(40, 40), TextAlign = ContentAlignment.MiddleCenter, Location = new Point(ClientSize.Width - 42, 0), Cursor = Cursors.Hand };
        x.MouseEnter += (a, b) => { x.BackColor = Setup.Red; x.ForeColor = Color.Black; }; x.MouseLeave += (a, b) => { x.BackColor = Setup.Bg; x.ForeColor = Setup.Soft; };
        x.Click += (a, b) => Close();
        MouseEventHandler down = (a, e) => drag = e.Location, move = (a, e) => { if (e.Button == MouseButtons.Left) Location = new Point(Location.X + e.X - drag.X, Location.Y + e.Y - drag.Y); };
        bar.MouseDown += down; bar.MouseMove += move; name.MouseDown += down; name.MouseMove += move;
        bar.Controls.Add(name); bar.Controls.Add(x); Controls.Add(bar);

        int y = 44;
        if (!uninstall)
        {
            var pic = new PictureBox { Bounds = new Rectangle(16, y, ClientSize.Width - 32, (ClientSize.Width - 32) * 9 / 16), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Setup.Bg };
            try { pic.Image = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("cover.png")); } catch { }
            Controls.Add(pic); y = pic.Bottom + 14;
        }

        title.Text = uninstall ? "Uninstall " + Setup.Name + "?" : Setup.Installed ? "Update " + Setup.Name : "Install " + Setup.Name;
        title.Font = new Font("Segoe UI", 15f, FontStyle.Bold); title.ForeColor = Setup.Ink; title.AutoSize = true; title.Location = new Point(16, y); Controls.Add(title); y += 36;
        sub.Text = uninstall ? "Removes the program, its Start menu shortcut and its start with Windows. Your effect settings stay, in case you come back."
            : "Your room’s lights play Dead by Daylight with you. Installs for you only, in your user folder: no admin needed. Version " + Setup.Version + ".";
        sub.ForeColor = Setup.Soft; sub.MaximumSize = new Size(ClientSize.Width - 32, 0); sub.AutoSize = true; sub.Location = new Point(16, y); Controls.Add(sub); y = sub.Bottom + 12;

        if (!uninstall)
        {
            // The page's yellow seizure warning.
            var warn = new Panel { Bounds = new Rectangle(16, y, ClientSize.Width - 32, 52), BackColor = Color.FromArgb(30, 27, 6) };
            warn.Paint += (a, e) =>
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(Setup.Yellow, 1.5f)) using (var path = Pill.Round(new Rectangle(0, 0, warn.Width - 1, warn.Height - 1), 10)) g.DrawPath(p, path);
                var tri = new[] { new PointF(30, 11), new PointF(48, 42), new PointF(12, 42) };
                using (var b = new SolidBrush(Setup.Yellow)) g.FillPolygon(b, tri);
                using (var p = new Pen(Color.FromArgb(17, 17, 17), 2.5f) { LineJoin = LineJoin.Round }) g.DrawPolygon(p, tri);
                using (var b = new SolidBrush(Color.FromArgb(17, 17, 17))) { g.FillRectangle(b, 28.6f, 20, 2.8f, 12); g.FillEllipse(b, 28.2f, 34.5f, 3.6f, 3.6f); }
                TextRenderer.DrawText(g, "Photosensitive seizure warning", new Font("Segoe UI", 10f, FontStyle.Bold), new Point(60, 8), Setup.Yellow);
                TextRenderer.DrawText(g, "Every light in the room can strobe fast, up to 120 flashes a second.", new Font("Segoe UI", 9f), new Point(60, 27), Setup.Soft);
            };
            Controls.Add(warn); y = warn.Bottom + 12;

            autoStart.Text = "Start with Windows (it waits by the clock until you play)"; openNow.Text = "Open it when it’s installed";
            foreach (var box in new[] { autoStart, openNow })
            {
                box.Checked = true; box.ForeColor = Setup.Ink; box.AutoSize = true; box.Location = new Point(16, y); box.FlatStyle = FlatStyle.Flat; box.Cursor = Cursors.Hand;
                Controls.Add(box); y += 26;
            }
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) if (Setup.Installed && (k == null || k.GetValue(Setup.Name) == null)) autoStart.Checked = false;
        }

        go = new Pill(uninstall ? "Uninstall" : Setup.Installed ? "Update" : "Install", true);
        cancel = new Pill("Cancel", false);
        y = Math.Max(y + 10, ClientSize.Height - 58);
        go.Location = new Point(ClientSize.Width - 16 - go.Width, y); cancel.Location = new Point(go.Left - 10 - cancel.Width, y);
        status.ForeColor = Setup.Soft; status.AutoSize = false; status.Bounds = new Rectangle(16, y, cancel.Left - 26, 38); status.TextAlign = ContentAlignment.MiddleLeft;
        Controls.Add(go); Controls.Add(cancel); Controls.Add(status);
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
        using (var p = new Pen(Setup.Line, 1)) e.Graphics.DrawLine(p, 1, 40, ClientSize.Width - 2, 40);
    }
}
