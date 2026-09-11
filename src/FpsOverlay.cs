// FPS Overlay - a lightweight FPS counter for games on Windows.
//
// Frames are measured through Intel PresentMon (ETW) - nothing is injected into
// the game. The reading is painted onto a layered window with real per-pixel alpha.
//
// The window is inert: WS_EX_TRANSPARENT plus WM_NCHITTEST returning HTTRANSPARENT
// make the mouse pass straight through. No hover, no clicks, no focus stealing.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// ---------------------------------------------------------------- settings

public class Settings
{
    public string Position          = "TL";   // TL, TR, BR, BL
    public int    FontSize          = 18;     // pixel height of the main number
    public int    BackgroundOpacity = 0;      // 0-255 (0 = no background)
    public bool   ShowFpsLabel      = false;
    public bool   Show1PercentLow   = false;
    public bool   ShowFrameTime     = false;
    public bool   ShowAppName       = false;
    public bool   ColorCode         = true;
    public bool   Outline           = true;
    public int    Margin            = 0;      // distance from the screen edge

    static string Dir()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FpsOverlay");
    }

    static string FilePath() { return Path.Combine(Dir(), "settings.ini"); }

    public static Settings Load()
    {
        Settings s = new Settings();
        try
        {
            string f = FilePath();
            if (!File.Exists(f)) return s;
            string[] lines = File.ReadAllLines(f);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                s.Apply(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
            }
        }
        catch { }
        return s;
    }

    void Apply(string k, string v)
    {
        int n;
        bool b = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
        if      (k == "Position")          Position = v.ToUpperInvariant();
        else if (k == "FontSize")          { if (int.TryParse(v, out n)) FontSize = Clamp(n, 8, 96); }
        else if (k == "BackgroundOpacity") { if (int.TryParse(v, out n)) BackgroundOpacity = Clamp(n, 0, 255); }
        else if (k == "ShowFpsLabel")      ShowFpsLabel = b;
        else if (k == "Show1PercentLow")   Show1PercentLow = b;
        else if (k == "ShowFrameTime")     ShowFrameTime = b;
        else if (k == "ShowAppName")       ShowAppName = b;
        else if (k == "ColorCode")         ColorCode = b;
        else if (k == "Outline")           Outline = b;
        else if (k == "Margin")            { if (int.TryParse(v, out n)) Margin = Clamp(n, 0, 400); }
    }

    static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }
    static string B(bool v) { return v ? "1" : "0"; }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir());
            List<string> l = new List<string>();
            l.Add("# FPS Overlay settings - safe to edit by hand");
            l.Add("# Position: TL, TR, BR or BL");
            l.Add("# Margin:   distance from the screen edge in pixels (0 = flush)");
            l.Add("Position="          + Position);
            l.Add("FontSize="          + FontSize.ToString(CultureInfo.InvariantCulture));
            l.Add("BackgroundOpacity=" + BackgroundOpacity.ToString(CultureInfo.InvariantCulture));
            l.Add("ShowFpsLabel="      + B(ShowFpsLabel));
            l.Add("Show1PercentLow="   + B(Show1PercentLow));
            l.Add("ShowFrameTime="     + B(ShowFrameTime));
            l.Add("ShowAppName="       + B(ShowAppName));
            l.Add("ColorCode="         + B(ColorCode));
            l.Add("Outline="           + B(Outline));
            l.Add("Margin="            + Margin.ToString(CultureInfo.InvariantCulture));
            File.WriteAllLines(FilePath(), l.ToArray());
        }
        catch { }
    }
}

// ---------------------------------------------------------------- startup entry
//
// The overlay needs elevation (ETW), so a plain Run-key entry would either fail or
// pop UAC on every logon. A scheduled task with RunLevel=HighestAvailable starts it
// elevated and silently instead.

public static class Startup
{
    public const string TaskName = "FPS Overlay";

    static int Run(string args, out string stdout)
    {
        stdout = "";
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", args);
            psi.UseShellExecute        = false;
            psi.CreateNoWindow         = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError  = true;
            using (Process p = Process.Start(psi))
            {
                stdout = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit(8000);
                return p.ExitCode;
            }
        }
        catch { return -1; }
    }

    public static bool IsEnabled()
    {
        string o;
        return Run("/query /tn \"" + TaskName + "\"", out o) == 0;
    }

    public static bool Enable()
    {
        string exe = Application.ExecutablePath;
        string dir = Path.GetDirectoryName(exe);
        string user = Environment.UserDomainName + "\\" + Environment.UserName;

        // /xml avoids the notorious quoting problems of schtasks /tr with spaces in paths
        StringBuilder x = new StringBuilder();
        x.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>");
        x.Append("<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">");
        x.Append("<RegistrationInfo><Description>Starts the FPS Overlay at logon.</Description></RegistrationInfo>");
        x.Append("<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + Esc(user) + "</UserId></LogonTrigger></Triggers>");
        x.Append("<Principals><Principal id=\"Author\"><UserId>" + Esc(user) + "</UserId>");
        x.Append("<LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>");
        x.Append("<Settings>");
        x.Append("<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>");
        x.Append("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>");
        x.Append("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>");
        x.Append("<AllowHardTerminate>true</AllowHardTerminate>");
        x.Append("<StartWhenAvailable>false</StartWhenAvailable>");
        x.Append("<RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>");
        x.Append("<IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>");
        x.Append("<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden>");
        x.Append("<RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun>");
        x.Append("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority>");
        x.Append("</Settings>");
        x.Append("<Actions Context=\"Author\"><Exec><Command>" + Esc(exe) + "</Command>");
        x.Append("<WorkingDirectory>" + Esc(dir) + "</WorkingDirectory></Exec></Actions>");
        x.Append("</Task>");

        string tmp = Path.Combine(Path.GetTempPath(), "fpsoverlay-task.xml");
        try
        {
            File.WriteAllText(tmp, x.ToString(), Encoding.Unicode);
            string o;
            int rc = Run("/create /f /tn \"" + TaskName + "\" /xml \"" + tmp + "\"", out o);
            return rc == 0;
        }
        catch { return false; }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public static bool Disable()
    {
        string o;
        return Run("/delete /f /tn \"" + TaskName + "\"", out o) == 0;
    }

    static string Esc(string s)
    {
        return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }
}

// ---------------------------------------------------------------- overlay

public class FpsOverlay : Form
{
    const int WS_EX_LAYERED     = 0x00080000;
    const int WS_EX_TRANSPARENT = 0x00000020;
    const int WS_EX_TOOLWINDOW  = 0x00000080;
    const int WS_EX_NOACTIVATE  = 0x08000000;
    const int WS_EX_TOPMOST     = 0x00000008;
    const int WM_HOTKEY         = 0x0312;
    const int WM_NCHITTEST      = 0x0084;
    const int WM_MOUSEACTIVATE  = 0x0021;
    const int HTTRANSPARENT     = -1;
    const int MA_NOACTIVATEANDEAT = 4;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;
    const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;
    const int ULW_ALPHA = 0x02;
    const byte AC_SRC_OVER = 0x00, AC_SRC_ALPHA = 0x01;

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE  { public int CX, CY; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }

    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pd,
        ref SIZE ps, IntPtr src, ref POINT psrc, int key, ref BLENDFUNCTION bf, int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    const uint SWP_NOMOVE = 0x0002, SWP_NOSIZE = 0x0001, SWP_NOACTIVATE = 0x0010;

    class Bucket { public List<double> Ft = new List<double>(); public DateTime Last = DateTime.MinValue; }

    static readonly object gate = new object();
    static readonly Dictionary<string, Bucket> data = new Dictionary<string, Bucket>(StringComparer.OrdinalIgnoreCase);
    static readonly List<string> deny = new List<string> {
        "dwm.exe", "explorer.exe", "TextInputHost.exe", "ApplicationFrameHost.exe", "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe", "SearchHost.exe", "SearchApp.exe", "FpsOverlay.exe"
    };

    // reused buffer: keeps the hot path allocation-free
    static readonly double[] scratch = new double[1400];

    Settings cfg;
    Process pm;
    NotifyIcon tray;
    ContextMenuStrip menu;
    ToolStripMenuItem header;
    string exeDir;

    double curFps = -1, curLow = 0, curMs = 0;
    string curApp = null;
    bool hudOn = true;
    bool rendered = false;

    // render caches
    int cfgRev = 0, drawnRev = -1;
    string drawnSig = null;
    Font fBig, fSml;
    int fontsFor = -1;
    float topTrim = 0;
    Bitmap canvas;
    Graphics canvasG;

    // foreground process cache (GetProcessById is too costly to call every tick)
    IntPtr fgHwnd = IntPtr.Zero;
    string fgName = null;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    public FpsOverlay(string dir)
    {
        exeDir = dir;
        cfg = Settings.Load();

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar   = false;
        TopMost         = true;
        StartPosition   = FormStartPosition.Manual;
        Size            = new Size(160, 60);
        Location        = new Point(-32000, -32000);

        BuildTray();

        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
        t.Interval = 250;
        t.Tick += OnTick;
        t.Start();

        StartPresentMon();
    }

    // ------------------------------------------------------------ tray

    void Changed() { cfgRev++; cfg.Save(); Redraw(); }

    void BuildTray()
    {
        menu = new ContextMenuStrip();
        menu.ShowImageMargin = false;

        header = new ToolStripMenuItem("waiting for a game...");
        header.Enabled = false;
        menu.Items.Add(header);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(Toggle("Show overlay\tCtrl+Alt+F", "hud"));
        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem pos = new ToolStripMenuItem("Position");
        pos.DropDownItems.Add(PosItem("Top left",     "TL"));
        pos.DropDownItems.Add(PosItem("Top right",    "TR"));
        pos.DropDownItems.Add(PosItem("Bottom right", "BR"));
        pos.DropDownItems.Add(PosItem("Bottom left",  "BL"));
        pos.DropDownItems.Add(new ToolStripSeparator());
        int[] margins = new int[] { 0, 6, 16, 32 };
        string[] mn = new string[] { "Flush to edge", "6 px margin", "16 px margin", "32 px margin" };
        for (int i = 0; i < margins.Length; i++) pos.DropDownItems.Add(MarginItem(mn[i], margins[i]));
        menu.Items.Add(pos);

        ToolStripMenuItem size = new ToolStripMenuItem("Font size");
        int[] sizes = new int[] { 12, 14, 18, 22, 28, 36, 48 };
        for (int i = 0; i < sizes.Length; i++)
            size.DropDownItems.Add(SizeItem(sizes[i].ToString(CultureInfo.InvariantCulture) + " px", sizes[i]));
        menu.Items.Add(size);

        ToolStripMenuItem look = new ToolStripMenuItem("Appearance");
        ToolStripMenuItem op = new ToolStripMenuItem("Background");
        int[] ops = new int[] { 0, 40, 90, 150, 205, 255 };
        string[] opn = new string[] { "None (0%)", "15%", "35%", "60%", "80%", "Solid (100%)" };
        for (int i = 0; i < ops.Length; i++) op.DropDownItems.Add(OpacityItem(opn[i], ops[i]));
        look.DropDownItems.Add(op);
        look.DropDownItems.Add(Toggle("Text outline", "outline"));
        look.DropDownItems.Add(Toggle("Color by performance", "color"));
        menu.Items.Add(look);

        ToolStripMenuItem show = new ToolStripMenuItem("Display");
        show.DropDownItems.Add(Toggle("\"FPS\" label", "label"));
        show.DropDownItems.Add(Toggle("1% low", "low"));
        show.DropDownItems.Add(Toggle("Frame time (ms)", "ms"));
        show.DropDownItems.Add(Toggle("Game name", "app"));
        menu.Items.Add(show);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Toggle("Start with Windows", "startup"));
        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem quit = new ToolStripMenuItem("Exit");
        quit.Click += delegate { Close(); };
        menu.Items.Add(quit);

        menu.Opening += delegate { startupCache = Startup.IsEnabled(); SyncChecks(menu.Items); };

        tray = new NotifyIcon();
        tray.Icon = MakeIcon();
        tray.Text = "FPS Overlay";
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.MouseClick += delegate(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { hudOn = !hudOn; Redraw(); }
        };
    }

    bool startupCache = false;

    ToolStripMenuItem PosItem(string text, string code)
    {
        ToolStripMenuItem it = new ToolStripMenuItem(text);
        it.Tag = "pos:" + code;
        it.Click += delegate { cfg.Position = code; Changed(); };
        return it;
    }

    ToolStripMenuItem MarginItem(string text, int px)
    {
        ToolStripMenuItem it = new ToolStripMenuItem(text);
        it.Tag = "mar:" + px.ToString(CultureInfo.InvariantCulture);
        it.Click += delegate { cfg.Margin = px; Changed(); };
        return it;
    }

    ToolStripMenuItem SizeItem(string text, int px)
    {
        ToolStripMenuItem it = new ToolStripMenuItem(text);
        it.Tag = "size:" + px.ToString(CultureInfo.InvariantCulture);
        it.Click += delegate { cfg.FontSize = px; Changed(); };
        return it;
    }

    ToolStripMenuItem OpacityItem(string text, int a)
    {
        ToolStripMenuItem it = new ToolStripMenuItem(text);
        it.Tag = "op:" + a.ToString(CultureInfo.InvariantCulture);
        it.Click += delegate { cfg.BackgroundOpacity = a; Changed(); };
        return it;
    }

    ToolStripMenuItem Toggle(string text, string key)
    {
        ToolStripMenuItem it = new ToolStripMenuItem(text);
        it.Tag = "tog:" + key;
        it.Click += delegate
        {
            if (key == "startup")
            {
                bool now = Startup.IsEnabled();
                bool ok = now ? Startup.Disable() : Startup.Enable();
                startupCache = now ? !ok : ok;
                if (!ok)
                    MessageBox.Show("Could not update the scheduled task.\nAdministrator rights are required.",
                        "FPS Overlay", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (key == "hud") { hudOn = !hudOn; Redraw(); return; }
            if      (key == "outline") cfg.Outline = !cfg.Outline;
            else if (key == "color")   cfg.ColorCode = !cfg.ColorCode;
            else if (key == "label")   cfg.ShowFpsLabel = !cfg.ShowFpsLabel;
            else if (key == "low")     cfg.Show1PercentLow = !cfg.Show1PercentLow;
            else if (key == "ms")      cfg.ShowFrameTime = !cfg.ShowFrameTime;
            else if (key == "app")     cfg.ShowAppName = !cfg.ShowAppName;
            Changed();
        };
        return it;
    }

    void SyncChecks(ToolStripItemCollection items)
    {
        foreach (ToolStripItem raw in items)
        {
            ToolStripMenuItem it = raw as ToolStripMenuItem;
            if (it == null) continue;
            if (it.HasDropDownItems) SyncChecks(it.DropDownItems);

            string tag = it.Tag as string;
            if (tag == null) continue;

            if (tag.StartsWith("pos:", StringComparison.Ordinal))
                it.Checked = (cfg.Position == tag.Substring(4));
            else if (tag.StartsWith("mar:", StringComparison.Ordinal))
                it.Checked = (cfg.Margin.ToString(CultureInfo.InvariantCulture) == tag.Substring(4));
            else if (tag.StartsWith("size:", StringComparison.Ordinal))
                it.Checked = (cfg.FontSize.ToString(CultureInfo.InvariantCulture) == tag.Substring(5));
            else if (tag.StartsWith("op:", StringComparison.Ordinal))
                it.Checked = (cfg.BackgroundOpacity.ToString(CultureInfo.InvariantCulture) == tag.Substring(3));
            else if (tag.StartsWith("tog:", StringComparison.Ordinal))
            {
                string k = tag.Substring(4);
                if      (k == "hud")     it.Checked = hudOn;
                else if (k == "outline") it.Checked = cfg.Outline;
                else if (k == "color")   it.Checked = cfg.ColorCode;
                else if (k == "label")   it.Checked = cfg.ShowFpsLabel;
                else if (k == "low")     it.Checked = cfg.Show1PercentLow;
                else if (k == "ms")      it.Checked = cfg.ShowFrameTime;
                else if (k == "app")     it.Checked = cfg.ShowAppName;
                else if (k == "startup") it.Checked = startupCache;
            }
        }
    }

    static Icon MakeIcon()
    {
        using (Bitmap bmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(24, 24, 28)))
                    g.FillEllipse(b, 0, 0, 15, 15);
                using (Pen p = new Pen(Color.FromArgb(80, 230, 120), 2f))
                    g.DrawArc(p, 2.5f, 2.5f, 10, 10, 140, 260);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(80, 230, 120)))
                    g.FillEllipse(b, 6.5f, 6.5f, 3, 3);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
    }

    // ------------------------------------------------------------ fully inert window

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.F);
        RegisterHotKey(Handle, 2, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.P);
        RegisterHotKey(Handle, 3, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Q);
    }

    protected override void WndProc(ref Message m)
    {
        // the mouse passes straight through: no hover, no click, no cursor change
        if (m.Msg == WM_NCHITTEST)     { m.Result = (IntPtr)HTTRANSPARENT; return; }
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATEANDEAT; return; }

        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == 1) { hudOn = !hudOn; Redraw(); }
            else if (id == 2)
            {
                string[] order = new string[] { "TL", "TR", "BR", "BL" };
                int i = Array.IndexOf(order, cfg.Position);
                cfg.Position = order[(i < 0 ? 0 : (i + 1) % 4)];
                Changed();
            }
            else if (id == 3) { Close(); return; }
        }
        base.WndProc(ref m);
    }

    // ------------------------------------------------------------ capture

    void StartPresentMon()
    {
        string exe = Path.Combine(exeDir, "PresentMon.exe");
        if (!File.Exists(exe))
        {
            MessageBox.Show("PresentMon.exe was not found in:\n" + exeDir,
                "FPS Overlay", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Environment.Exit(1);
        }
        ProcessStartInfo psi = new ProcessStartInfo(exe);
        // --no_track_gpu and --no_track_input cut down the ETW event volume: neither
        // GPU time nor input latency is displayed, so there is no point tracking them.
        psi.Arguments = "--output_stdout --no_console_stats --stop_existing_session --v2_metrics " +
                        "--no_track_input --no_track_gpu";
        psi.UseShellExecute        = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError  = true;
        psi.CreateNoWindow         = true;
        psi.WorkingDirectory       = exeDir;
        pm = new Process();
        pm.StartInfo = psi;
        pm.Start();
        System.Threading.Thread th = new System.Threading.Thread(ReadLoop);
        th.IsBackground = true;
        th.Priority = System.Threading.ThreadPriority.BelowNormal;
        th.Start();
    }

    void ReadLoop()
    {
        int idxApp = -1, idxFt = -1;
        try
        {
            StreamReader sr = pm.StandardOutput;
            string line;
            while ((line = sr.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                string[] c = line.Split(',');

                if (idxFt < 0)
                {
                    // resolve columns by name: the layout differs between PresentMon versions
                    for (int i = 0; i < c.Length; i++)
                    {
                        string h = c[i].Trim();
                        if (h.Equals("Application", StringComparison.OrdinalIgnoreCase)) idxApp = i;
                        if (h.Equals("FrameTime", StringComparison.OrdinalIgnoreCase) ||
                            h.Equals("msBetweenPresents", StringComparison.OrdinalIgnoreCase)) idxFt = i;
                    }
                    continue;
                }

                if (idxFt >= c.Length) continue;
                double ft;
                if (!double.TryParse(c[idxFt].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ft)) continue;
                if (ft <= 0.0 || ft > 2000.0) continue;

                string app = (idxApp >= 0 && idxApp < c.Length) ? c[idxApp].Trim() : "app";
                bool skip = app.StartsWith("<", StringComparison.Ordinal);
                for (int i = 0; i < deny.Count && !skip; i++)
                    if (string.Equals(deny[i], app, StringComparison.OrdinalIgnoreCase)) skip = true;
                if (skip) continue;

                lock (gate)
                {
                    Bucket b;
                    if (!data.TryGetValue(app, out b)) { b = new Bucket(); data[app] = b; }
                    b.Ft.Add(ft);
                    b.Last = DateTime.UtcNow;
                    if (b.Ft.Count > 1200) b.Ft.RemoveRange(0, b.Ft.Count - 1200);
                }
            }
        }
        catch { }
    }

    string ForegroundProcessName()
    {
        IntPtr h = GetForegroundWindow();
        if (h == fgHwnd) return fgName;      // window unchanged, reuse the last answer
        fgHwnd = h;
        fgName = null;
        if (h != IntPtr.Zero)
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid != 0)
                    using (Process p = Process.GetProcessById((int)pid)) fgName = p.ProcessName;
            }
            catch { }
        }
        return fgName;
    }

    static string StripExe(string n)
    {
        if (n == null) return null;
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return n.Substring(0, n.Length - 4);
        return n;
    }

    void OnTick(object s, EventArgs e)
    {
        string bestApp = null;
        int n = 0;
        double sum = 0.0;

        lock (gate)
        {
            DateTime now = DateTime.UtcNow;
            List<string> stale = null;
            Bucket best = null;
            int bestCount = 0;

            foreach (KeyValuePair<string, Bucket> kv in data)
            {
                if ((now - kv.Value.Last).TotalSeconds > 3.0)
                {
                    if (stale == null) stale = new List<string>();
                    stale.Add(kv.Key);
                    continue;
                }
                // count frames over the last second without allocating
                List<double> ft = kv.Value.Ft;
                int cnt = 0; double acc = 0.0;
                for (int i = ft.Count - 1; i >= 0 && acc < 1000.0; i--) { acc += ft[i]; cnt++; }
                if (cnt > bestCount) { bestCount = cnt; best = kv.Value; bestApp = kv.Key; }
            }

            if (stale != null)
                for (int i = 0; i < stale.Count; i++) data.Remove(stale[i]);

            if (best != null && bestCount >= 2)
            {
                List<double> ft = best.Ft;
                for (int i = ft.Count - 1; i >= 0 && sum < 1000.0 && n < scratch.Length; i--)
                {
                    scratch[n++] = ft[i];
                    sum += ft[i];
                }
            }
        }

        if (n < 2)
        {
            curFps = -1; curApp = null;
            header.Text = "waiting for a game...";
        }
        else
        {
            curFps = n / (sum / 1000.0);
            curMs  = sum / n;
            Array.Sort(scratch, 0, n);
            int p99 = (int)Math.Floor(n * 0.99);
            if (p99 >= n) p99 = n - 1;
            curLow = 1000.0 / scratch[p99];
            curApp = bestApp;
            header.Text = string.Format(CultureInfo.InvariantCulture, "{0} - {1:0} FPS",
                StripExe(bestApp), Math.Round(curFps));
        }

        Redraw();
    }

    // ------------------------------------------------------------ painting

    bool ShouldShow()
    {
        if (!hudOn) return false;
        if (curFps < 0 || curApp == null) return false;
        // always tied to the game having focus - deliberately not configurable
        string fg = ForegroundProcessName();
        if (fg == null) return false;
        return string.Equals(fg, StripExe(curApp), StringComparison.OrdinalIgnoreCase);
    }

    Color FpsColor()
    {
        if (!cfg.ColorCode) return Color.White;
        if (curFps >= 60) return Color.FromArgb(90, 235, 130);
        if (curFps >= 30) return Color.FromArgb(252, 205, 80);
        return Color.FromArgb(252, 100, 100);
    }

    void EnsureFonts()
    {
        if (fontsFor == cfg.FontSize && fBig != null) return;
        if (fBig != null) fBig.Dispose();
        if (fSml != null) fSml.Dispose();
        int big = cfg.FontSize;
        int small = Math.Max(7, (int)Math.Round(big * 0.42));
        fBig = new Font("Consolas", big, FontStyle.Bold, GraphicsUnit.Pixel);
        fSml = new Font("Consolas", small, FontStyle.Bold, GraphicsUnit.Pixel);
        fontsFor = big;

        // how much dead space sits above the glyphs - subtracted so the digits sit
        // truly flush against the top edge instead of floating below it
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddString("0123456789", fBig.FontFamily, (int)fBig.Style, fBig.Size,
                new PointF(0, 0), StringFormat.GenericTypographic);
            topTrim = p.GetBounds().Y;
        }
    }

    void Redraw()
    {
        if (!ShouldShow())
        {
            if (rendered) { ShowWindow(Handle, SW_HIDE); rendered = false; }
            return;
        }

        EnsureFonts();

        string sNum = Math.Round(curFps).ToString(CultureInfo.InvariantCulture);
        string sSub = "";
        if (cfg.Show1PercentLow)
            sSub = "1% low " + Math.Round(curLow).ToString(CultureInfo.InvariantCulture);
        if (cfg.ShowFrameTime)
        {
            if (sSub.Length > 0) sSub += "   ";
            sSub += curMs.ToString("0.0", CultureInfo.InvariantCulture) + " ms";
        }
        string sApp = cfg.ShowAppName ? StripExe(curApp) : "";
        if (sApp != null && sApp.Length > 24) sApp = sApp.Substring(0, 24);

        // nothing changed since the last frame means there is no work to do
        Color col = FpsColor();
        string sig = sNum + "" + sSub + "" + sApp + "" + col.ToArgb().ToString(CultureInfo.InvariantCulture);
        if (rendered && cfgRev == drawnRev && sig == drawnSig) return;
        drawnSig = sig;
        drawnRev = cfgRev;

        bool hasBg = cfg.BackgroundOpacity > 0;
        int gap = Math.Max(1, (int)Math.Round(cfg.FontSize * 0.08));
        // with no background the padding is only what the outline needs to avoid clipping
        int pad = hasBg ? Math.Max(3, (int)Math.Round(cfg.FontSize * 0.25))
                        : (cfg.Outline ? Math.Max(1, (int)Math.Ceiling(cfg.FontSize * 0.07)) : 0);

        SizeF zNum, zLbl = SizeF.Empty, zSub = SizeF.Empty, zApp = SizeF.Empty;
        using (Bitmap probe = new Bitmap(1, 1))
        using (Graphics mg = Graphics.FromImage(probe))
        {
            zNum = mg.MeasureString(sNum, fBig, 4000, StringFormat.GenericTypographic);
            if (cfg.ShowFpsLabel) zLbl = mg.MeasureString("FPS", fSml, 4000, StringFormat.GenericTypographic);
            if (sSub.Length > 0)  zSub = mg.MeasureString(sSub, fSml, 4000, StringFormat.GenericTypographic);
            if (sApp.Length > 0)  zApp = mg.MeasureString(sApp, fSml, 4000, StringFormat.GenericTypographic);
        }

        float row1W = zNum.Width + (cfg.ShowFpsLabel ? zLbl.Width + gap : 0);
        float contentW = Math.Max(row1W, Math.Max(zSub.Width, zApp.Width));
        float contentH = zNum.Height - topTrim;
        if (zSub.Height > 0) contentH += gap + zSub.Height;
        if (zApp.Height > 0) contentH += gap + zApp.Height;

        int w = (int)Math.Ceiling(contentW) + pad * 2 + 1;
        int h = (int)Math.Ceiling(contentH) + pad * 2 + 1;

        if (canvas == null || canvas.Width != w || canvas.Height != h)
        {
            if (canvasG != null) canvasG.Dispose();
            if (canvas != null) canvas.Dispose();
            canvas = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            canvasG = Graphics.FromImage(canvas);
            canvasG.SmoothingMode     = SmoothingMode.AntiAlias;
            canvasG.TextRenderingHint = TextRenderingHint.AntiAlias;
        }

        Graphics g = canvasG;
        g.Clear(Color.Transparent);

        if (hasBg)
        {
            Rectangle r = new Rectangle(0, 0, w - 1, h - 1);
            using (GraphicsPath p = Round(r, Math.Max(3, pad)))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(cfg.BackgroundOpacity, 14, 14, 17)))
            {
                g.FillPath(bg, p);
                if (cfg.BackgroundOpacity > 60)
                    using (Pen bo = new Pen(Color.FromArgb(cfg.BackgroundOpacity, 72, 72, 82), 1f))
                        g.DrawPath(bo, p);
            }
        }

        float y = pad - topTrim;
        DrawText(g, sNum, fBig, col, pad, y);
        if (cfg.ShowFpsLabel)
        {
            float ly = y + zNum.Height - zLbl.Height - (zNum.Height * 0.10f);
            DrawText(g, "FPS", fSml, Color.FromArgb(170, 170, 180), pad + zNum.Width + gap, ly);
        }
        y += zNum.Height;

        if (zSub.Height > 0)
        {
            y += gap;
            DrawText(g, sSub, fSml, Color.FromArgb(155, 155, 166), pad, y);
            y += zSub.Height;
        }
        if (zApp.Height > 0)
        {
            y += gap;
            DrawText(g, sApp, fSml, Color.FromArgb(120, 120, 132), pad, y);
        }

        SetBitmap(canvas, CornerFor(w, h));
        if (!rendered) { ShowWindow(Handle, SW_SHOWNOACTIVATE); rendered = true; }
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    void DrawText(Graphics g, string text, Font f, Color c, float x, float y)
    {
        if (string.IsNullOrEmpty(text)) return;

        if (cfg.Outline)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddString(text, f.FontFamily, (int)f.Style, f.Size,
                    new PointF(x, y), StringFormat.GenericTypographic);
                using (Pen pen = new Pen(Color.FromArgb(200, 0, 0, 0), Math.Max(2f, f.Size * 0.13f)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, p);
                }
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
            }
        }
        else
        {
            using (SolidBrush b = new SolidBrush(c))
                g.DrawString(text, f, b, new PointF(x, y), StringFormat.GenericTypographic);
        }
    }

    Point CornerFor(int w, int h)
    {
        Rectangle sc = Screen.PrimaryScreen.Bounds;
        int m = cfg.Margin;
        bool right  = (cfg.Position == "TR" || cfg.Position == "BR");
        bool bottom = (cfg.Position == "BR" || cfg.Position == "BL");
        int x = right  ? sc.Right  - w - m : sc.Left + m;
        int y = bottom ? sc.Bottom - h - m : sc.Top  + m;
        return new Point(x, y);
    }

    void SetBitmap(Bitmap bmp, Point loc)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc    = CreateCompatibleDC(screenDc);
        IntPtr hBitmap  = IntPtr.Zero;
        IntPtr oldBmp   = IntPtr.Zero;
        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            oldBmp  = SelectObject(memDc, hBitmap);

            SIZE size = new SIZE(); size.CX = bmp.Width; size.CY = bmp.Height;
            POINT src = new POINT(); src.X = 0; src.Y = 0;
            POINT dst = new POINT(); dst.X = loc.X; dst.Y = loc.Y;
            BLENDFUNCTION bf = new BLENDFUNCTION();
            bf.Op = AC_SRC_OVER; bf.Flags = 0; bf.Alpha = 255; bf.Format = AC_SRC_ALPHA;

            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref bf, ULW_ALPHA);
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
            if (hBitmap != IntPtr.Zero)
            {
                SelectObject(memDc, oldBmp);
                DeleteObject(hBitmap);
            }
            DeleteDC(memDc);
        }
    }

    static GraphicsPath Round(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath();
        int d = Math.Max(2, rad) * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        for (int i = 1; i <= 3; i++) { try { UnregisterHotKey(Handle, i); } catch { } }
        try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
        try { if (pm != null && !pm.HasExited) pm.Kill(); } catch { }
        try { if (canvasG != null) canvasG.Dispose(); if (canvas != null) canvas.Dispose(); } catch { }
        base.OnFormClosing(e);
    }

    [STAThread]
    public static void Main(string[] args)
    {
        string dir = Path.GetDirectoryName(Application.ExecutablePath);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new FpsOverlay(dir));
    }
}
