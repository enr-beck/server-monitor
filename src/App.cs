// User interface: tray icon, menu and details window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ServerTray
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var mutex = new Mutex(true, @"Local\ServerTray-HetznerMonitor", out first))
            {
                if (!first) return;
                // 12288 = TLS 1.3, which has no name in this compiler yet
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
                // English number format to match the English texts
                Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }

    public static class Ui
    {
        public static readonly Color Green = Color.FromArgb(22, 128, 60), Yellow = Color.FromArgb(250, 190, 30),
            Red = Color.FromArgb(205, 35, 35), Gray = Color.FromArgb(110, 115, 125);

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        public static Color ForValue(double v, Config c)
        {
            return v >= c.Critical ? Red : v >= c.Warn ? Yellow : Green;
        }

        public static Color ForSnapshot(Snapshot s, Config c)
        {
            if (s.State == State.Down) return Red;
            if (s.State != State.Up && s.State != State.Degraded) return Gray;
            double worst = 0;
            if (s.Metrics != null)
                worst = Math.Max(s.Metrics.Cpu ?? 0, Math.Max(s.Metrics.Ram, s.Metrics.Disk));
            Color col = ForValue(worst, c);
            return s.State == State.Degraded && col == Green ? Yellow : col;
        }

        public static string IconText(Snapshot s)
        {
            if (s.State == State.Down) return "!";
            if (s.State == State.NotConfigured || s.State == State.LocalOffline) return "?";
            if (s.Metrics == null || s.Metrics.Cpu == null) return "–";
            return Math.Round(s.Metrics.Cpu.Value).ToString();
        }

        public static Bitmap DrawIcon(string text, Color back, int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            using (var b = new SolidBrush(back))
            using (var fg = new SolidBrush(back == Yellow ? Color.Black : Color.White))
            using (var path = new GraphicsPath())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var r = Round(new RectangleF(0, 0, size, size), size * 0.2f)) g.FillPath(b, r);
                // Text as an outline, fitted exactly and centered
                using (var ff = new FontFamily("Segoe UI"))
                    path.AddString(text, ff, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
                RectangleF box = path.GetBounds();
                float k = Math.Min(size * 0.84f / box.Width, size * 0.66f / box.Height);
                if (text == "–") k = size * 0.5f / box.Width;
                using (var m = new Matrix())
                {
                    m.Translate(size / 2f, size / 2f);
                    m.Scale(k, k);
                    m.Translate(-box.X - box.Width / 2, -box.Y - box.Height / 2);
                    path.Transform(m);
                }
                g.FillPath(fg, path);
            }
            return bmp;
        }

        public static void SetIcon(NotifyIcon ni, Bitmap bmp)
        {
            IntPtr h = bmp.GetHicon();
            Icon old = ni.Icon;
            using (Icon tmp = Icon.FromHandle(h)) ni.Icon = (Icon)tmp.Clone(); // Clone is an independent copy
            DestroyIcon(h);
            if (old != null) old.Dispose();
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static string StatusText(Snapshot s)
        {
            switch (s.State)
            {
                case State.NotConfigured: return "Not configured";
                case State.Starting: return "Connecting …";
                case State.Down:
                    return "Unreachable" + (s.DownSince == null ? "" :
                        " for " + ServerMonitor.Duration((DateTime.UtcNow - s.DownSince.Value).TotalSeconds));
                case State.LocalOffline: return "Your own internet is down";
                case State.Degraded: return "Reachable, with problems";
                default: return "Reachable";
            }
        }
    }

    public class Flyout : Form
    {
        public Snapshot Snap = new Snapshot();
        public Config Cfg = new Config();
        public DateTime HiddenAt = DateTime.MinValue;
        readonly float k;
        bool dark;

        public Flyout()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; TopMost = true; DoubleBuffered = true; KeyPreview = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
            ReadTheme();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ClassStyle |= 0x20000;   // shadow
                p.ExStyle |= 0x80;         // hidden from Alt+Tab
                return p;
            }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; // rounded corners on Windows 11, older versions ignore this
            DwmSetWindowAttribute(Handle, 33, ref round, 4);
        }

        void ReadTheme()
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1);
            SetDark(v is int && (int)v == 0);
        }

        public void SetDark(bool d)
        {
            dark = d;
            BackColor = dark ? Color.FromArgb(32, 32, 34) : Color.FromArgb(250, 250, 251);
        }

        public void UpdateData(Snapshot s, Config c)
        {
            Snap = s; Cfg = c;
            int h = Render(null);
            var size = new Size((int)(320 * k), h);
            if (Size != size) { Size = size; if (Visible) Place(); }
            Invalidate();
        }

        void Place()
        {
            Rectangle w = Screen.FromPoint(Cursor.Position).WorkingArea;
            int m = (int)(12 * k);
            Location = new Point(w.Right - Width - m, w.Bottom - Height - m);
        }

        public void ShowNearTray() { ReadTheme(); Place(); Show(); Activate(); }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); HiddenAt = DateTime.UtcNow; Hide(); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); base.OnKeyDown(e); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Render(e.Graphics);
        }

        // Draws the content and returns the height. Without Graphics it only measures.
        int Render(Graphics g)
        {
            float x = 18 * k, w = 284 * k, y = 16 * k;
            Color text = dark ? Color.FromArgb(240, 240, 242) : Color.FromArgb(28, 28, 32);
            Color dim = dark ? Color.FromArgb(165, 165, 172) : Color.FromArgb(95, 95, 105);
            Color track = dark ? Color.FromArgb(62, 62, 66) : Color.FromArgb(224, 225, 229);
            using (var big = new Font("Segoe UI", 15 * k, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var norm = new Font("Segoe UI", 13 * k, GraphicsUnit.Pixel))
            {
                Label(g, Cfg.Name, big, text, x, y, w, false); y += 23 * k;
                if (g != null)
                    using (var b = new SolidBrush(Snap.State == State.Up ? Ui.Green : Snap.State == State.Degraded ? Ui.Yellow : Snap.State == State.Down ? Ui.Red : Ui.Gray))
                        g.FillEllipse(b, x, y + 5 * k, 9 * k, 9 * k);
                Label(g, Ui.StatusText(Snap), norm, dim, x + 15 * k, y, w - 15 * k, false);
                y += 30 * k;

                Metrics m = Snap.Metrics;
                if (m != null)
                {
                    Bar(g, "CPU", m.Cpu, m.Cpu == null ? "measuring …" : Pct(m.Cpu.Value), norm, text, track, x, ref y, w);
                    Bar(g, "RAM", m.Ram, Gb(m.MemUsedKb) + " / " + Gb(m.MemTotalKb) + " GB   " + Pct(m.Ram), norm, text, track, x, ref y, w);
                    Bar(g, "Disk " + Cfg.Disk, m.Disk, Gb(m.DiskUsedKb) + " / " + Gb(m.DiskTotalKb) + " GB   " + Pct(m.Disk), norm, text, track, x, ref y, w);
                    if (Snap.CpuHistory.Length > 1)
                    {
                        string span = ServerMonitor.Duration((Snap.CpuHistory.Length - 1) * Cfg.Interval);
                        Label(g, "CPU history, last " + span, norm, dim, x, y, w, false); y += 22 * k;
                        Spark(g, x, y, w, 36 * k, track, dim); y += 46 * k;
                    }
                    Row(g, "Load (1/5/15 min)", m.Load1.ToString("0.00") + "  " + m.Load5.ToString("0.00") + "  " + m.Load15.ToString("0.00"), norm, dim, text, x, ref y, w);
                    if (m.Cores > 0) Row(g, "CPU cores", m.Cores.ToString(), norm, dim, text, x, ref y, w);
                    Row(g, "Uptime", ServerMonitor.Duration(m.UptimeSeconds), norm, dim, text, x, ref y, w);
                }
                if (Snap.LatencyMs != null) Row(g, "Response time", Snap.LatencyMs + " ms", norm, dim, text, x, ref y, w);
                if (Cfg.Url != "" && Snap.UrlDetail != "") Row(g, "Website", Snap.UrlDetail, norm, dim, Snap.UrlOk == false ? (dark ? Color.FromArgb(255, 120, 115) : Ui.Red) : text, x, ref y, w);

                string note = Snap.ConfigProblem ?? (m == null ? Snap.SshError : null);
                if (note != null)
                {
                    int h = TextRenderer.MeasureText(note, norm, new Size((int)w, 1000), TextFormatFlags.WordBreak).Height;
                    if (g != null) TextRenderer.DrawText(g, note, norm, new Rectangle((int)x, (int)y, (int)w, h + 2), text, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    y += h + 6 * k;
                }
            }
            return (int)(y + 10 * k);
        }

        static string Pct(double v) { return Math.Round(v) + " %"; }
        static string Gb(double kb) { double g = kb / 1048576; return g.ToString(g < 100 ? "0.0" : "0"); }

        void Label(Graphics g, string s, Font f, Color c, float x, float y, float w, bool right)
        {
            if (g == null) return;
            TextRenderer.DrawText(g, s, f, new Rectangle((int)x, (int)y, (int)w, (int)(24 * k)), c,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        }

        void Row(Graphics g, string a, string b, Font f, Color ca, Color cb, float x, ref float y, float w)
        {
            Label(g, a, f, ca, x, y, w * 0.5f, false);
            Label(g, b, f, cb, x + w * 0.42f, y, w * 0.58f, true);
            y += 22 * k;
        }

        void Bar(Graphics g, string label, double? v, string value, Font f, Color c, Color track, float x, ref float y, float w)
        {
            Label(g, label, f, c, x, y, w * 0.45f, false);
            Label(g, value, f, c, x + w * 0.4f, y, w * 0.6f, true);
            y += 21 * k;
            if (g != null)
            {
                using (var b = new SolidBrush(track))
                using (var p = Ui.Round(new RectangleF(x, y, w, 6 * k), 3 * k)) g.FillPath(b, p);
                if (v != null && v.Value >= 0.5)
                    using (var b = new SolidBrush(Ui.ForValue(v.Value, Cfg)))
                    using (var p = Ui.Round(new RectangleF(x, y, Math.Max(6 * k, (float)(w * v.Value / 100)), 6 * k), 3 * k)) g.FillPath(b, p);
            }
            y += 16 * k;
        }

        void Spark(Graphics g, float x, float y, float w, float h, Color track, Color line)
        {
            if (g == null) return;
            double[] d = Snap.CpuHistory;
            var pts = new PointF[d.Length];
            for (int i = 0; i < d.Length; i++)
                pts[i] = new PointF(x + w * i / (d.Length - 1), y + h - (float)(h * d[i] / 100));
            using (var p = new Pen(track, 1)) { g.DrawLine(p, x, y + h, x + w, y + h); g.DrawLine(p, x, y, x + w, y); }
            using (var p = new Pen(line, 1.6f * k) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
        }
    }

    public class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ServerTray";
        static readonly string ConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");
        readonly NotifyIcon icon = new NotifyIcon();
        readonly Flyout flyout = new Flyout();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        readonly ToolStripMenuItem autostart;
        ServerMonitor monitor;
        string lastIcon = "";

        public TrayApp()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Show details", null, delegate { ShowFlyout(); });
            menu.Items.Add("Check now", null, delegate { monitor.CheckNow(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Open configuration", null, delegate { OpenConfig(); });
            menu.Items.Add("Reload configuration", null, delegate { Load(); ShowFlyout(); });
            autostart = new ToolStripMenuItem("Start with Windows", null, delegate { ToggleAutostart(); });
            menu.Items.Add(autostart);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Quit", null, delegate { Quit(); });
            menu.Opening += delegate { autostart.Checked = AutostartValue() != null; };

            icon.ContextMenuStrip = menu;
            icon.MouseClick += delegate(object o, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                // Clicking the icon already closes an open window because it loses focus.
                if ((DateTime.UtcNow - flyout.HiddenAt).TotalMilliseconds > 300) ShowFlyout();
            };
            icon.BalloonTipClicked += delegate { ShowFlyout(); };

            bool firstRun = !File.Exists(ConfigPath);
            if (firstRun) File.WriteAllText(ConfigPath, Config.Template, new UTF8Encoding(true));
            // If the program was moved, update the autostart entry to the new location.
            string run = AutostartValue();
            if (run != null && run != Quoted()) SetAutostart(true);

            Load();
            icon.Visible = true;
            timer.Tick += delegate { Tick(); };
            timer.Start();
            if (firstRun) OpenConfig();
        }

        void Load()
        {
            if (monitor != null) monitor.Dispose();
            Config cfg;
            string error = null;
            try { cfg = Config.Parse(File.ReadAllText(ConfigPath)); }
            catch (Exception ex) { cfg = new Config(); error = ex.Message; }
            monitor = new ServerMonitor(cfg);
            if (error == null) monitor.Start();
            configError = error;
            Tick();
        }
        string configError;

        void Tick()
        {
            Snapshot s = monitor.Get();
            if (configError != null) s.ConfigProblem = configError;
            string t = Ui.IconText(s);
            Color c = Ui.ForSnapshot(s, monitor.Cfg);
            string key = t + c.ToArgb();
            if (key != lastIcon)
            {
                using (Bitmap b = Ui.DrawIcon(t, c, SystemInformation.SmallIconSize.Width)) Ui.SetIcon(icon, b);
                lastIcon = key;
            }
            string tip = monitor.Cfg.Name + ": " + Ui.StatusText(s);
            if (s.Metrics != null)
                tip += "\nCPU " + (s.Metrics.Cpu == null ? "–" : Math.Round(s.Metrics.Cpu.Value) + " %") +
                    " · RAM " + Math.Round(s.Metrics.Ram) + " % · Disk " + Math.Round(s.Metrics.Disk) + " %";
            icon.Text = tip.Length > 63 ? tip.Substring(0, 62) + "…" : tip;
            flyout.UpdateData(s, monitor.Cfg);

            Notice n;
            while (monitor.Notices.TryDequeue(out n))
                icon.ShowBalloonTip(10000, n.Title, n.Text, n.Bad ? ToolTipIcon.Error : ToolTipIcon.Info);
        }

        void ShowFlyout() { Tick(); flyout.ShowNearTray(); }

        void OpenConfig()
        {
            Process.Start("notepad.exe", "\"" + ConfigPath + "\"");
        }

        static string Quoted() { return "\"" + Application.ExecutablePath + "\""; }
        static string AutostartValue()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k == null ? null : k.GetValue(RunName) as string;
        }
        static void SetAutostart(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (on) k.SetValue(RunName, Quoted()); else k.DeleteValue(RunName, false);
        }
        void ToggleAutostart() { SetAutostart(AutostartValue() == null); }

        void Quit()
        {
            timer.Stop();
            monitor.Dispose();
            icon.Visible = false; icon.Dispose();
            ExitThread();
        }
    }
}
