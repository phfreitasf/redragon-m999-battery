// Mostra a % de bateria do mouse Redragon King Ultra M999 (receptor 2.4G VID 320F / PID 226F)
// na bandeja do Windows, perto do relógio.
// Protocolo (capturado do app oficial "Redragon M999" com USBPcap), canal HID vendor MI_01&COL02, relatórios de 64 bytes:
//   envia  04 1C 00 1A 02 00 ...   (byte1 = cmd + len; antes um ping 04 AA 00 AA)
//   recebe 04 1C 00 1A 02 00 00 00 <bateria%> ...
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

static class Native {
    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("setupapi.dll")] public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, uint f);
    [DllImport("setupapi.dll")] public static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref IFD f);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref IFD f, IntPtr b, int sz, out int req, IntPtr d);
    [DllImport("setupapi.dll")] public static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    [StructLayout(LayoutKind.Sequential)] public struct IFD { public int cb; public Guid g; public int f; public IntPtr r; }
}

static class Mouse {
    const string Match = "vid_320f&pid_226f&mi_01&col02";

    static string FindPath() {
        Guid g; Native.HidD_GetHidGuid(out g);
        IntPtr set = Native.SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
        try {
            for (uint i = 0; ; i++) {
                var f = new Native.IFD(); f.cb = Marshal.SizeOf(f);
                if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref f)) return null;
                int req; Native.SetupDiGetDeviceInterfaceDetail(set, ref f, IntPtr.Zero, 0, out req, IntPtr.Zero);
                IntPtr b = Marshal.AllocHGlobal(req);
                try {
                    Marshal.WriteInt32(b, IntPtr.Size == 8 ? 8 : 6);
                    if (Native.SetupDiGetDeviceInterfaceDetail(set, ref f, b, req, out req, IntPtr.Zero)) {
                        string p = Marshal.PtrToStringUni(b + 4);
                        if (p.ToLowerInvariant().Contains(Match)) return p;
                    }
                } finally { Marshal.FreeHGlobal(b); }
            }
        } finally { Native.SetupDiDestroyDeviceInfoList(set); }
    }

    static byte[] Cmd(byte cmd, byte len) {
        var b = new byte[64]; b[0] = 4; b[1] = (byte)(cmd + len); b[3] = cmd; b[4] = len; return b;
    }

    // Retorna 0-100, ou -1 se não conseguiu ler.
    public static int ReadBattery() {
        string path = FindPath();
        if (path == null) return -1;
        // FILE_FLAG_OVERLAPPED: leituras com timeout, sem travar thread se o mouse não responder
        SafeFileHandle h = Native.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (h.IsInvalid) { h.Dispose(); return -1; }
        using (var fs = new FileStream(h, FileAccess.ReadWrite, 64, true)) {
            try {
                var buf = new byte[64];
                var pending = fs.ReadAsync(buf, 0, 64);
                var ping = Cmd(0xaa, 0); ping[1] = 0xaa;
                fs.WriteAsync(ping, 0, 64).Wait(1000);
                Thread.Sleep(50);
                fs.WriteAsync(Cmd(0x1a, 2), 0, 64).Wait(1000);
                DateTime until = DateTime.UtcNow.AddSeconds(2);
                while (DateTime.UtcNow < until) {
                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0 || !pending.Wait(left)) break;
                    if (pending.Result > 8 && buf[0] == 4 && buf[3] == 0x1a)
                        return buf[8] <= 100 ? buf[8] : -1;
                    buf = new byte[64];
                    pending = fs.ReadAsync(buf, 0, 64);
                }
            } catch { }
        }
        return -1;
    }
}

static class Theme {
    static int Reg(string name) {
        try {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k == null ? 0 : Convert.ToInt32(k.GetValue(name, 0));
        } catch { return 0; }
    }
    public static bool TaskbarLight { get { return Reg("SystemUsesLightTheme") == 1; } }
    public static bool AppsLight { get { return Reg("AppsUseLightTheme") == 1; } }

    public static Color Level(int v, bool light) {
        if (v < 0) return light ? Color.FromArgb(140, 140, 140) : Color.FromArgb(150, 150, 150);
        if (v <= 20) return Color.FromArgb(232, 72, 85);
        if (v <= 50) return light ? Color.FromArgb(214, 148, 0) : Color.FromArgb(252, 196, 25);
        return light ? Color.FromArgb(16, 137, 62) : Color.FromArgb(108, 203, 95);
    }

    public static string FontName() {
        using (var f = new Font("Segoe UI Variable Display", 10f))
            return f.Name == "Segoe UI Variable Display" ? f.Name : "Segoe UI";
    }

    public static GraphicsPath Rounded(RectangleF r, float rad) {
        var p = new GraphicsPath(); float d = rad * 2;
        if (d > r.Height) d = r.Height; if (d > r.Width) d = r.Width;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
}

class Flyout : Form {
    int value = -1; DateTime? updated; readonly string font = Theme.FontName();
    public event Action RefreshRequested;

    public Flyout() {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true;
        StartPosition = FormStartPosition.Manual; DoubleBuffered = true;
        float s = DeviceDpi / 96f; ClientSize = new Size((int)(300 * s), (int)(150 * s));
        KeyPreview = true;
        KeyDown += (o, e) => { if (e.KeyCode == Keys.Escape) Hide(); };
        Click += (o, e) => { if (RefreshRequested != null) RefreshRequested(); };
    }

    protected override CreateParams CreateParams {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80; /* WS_EX_TOOLWINDOW */ cp.ClassStyle |= 0x20000; /* CS_DROPSHADOW */ return cp; }
    }

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        int round = 2; // DWMWCP_ROUND (Windows 11)
        Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Hide(); }

    public void SetValue(int v, DateTime? when) { value = v; updated = when; Invalidate(); }

    public void ShowNearTray() {
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        int m = (int)(12 * DeviceDpi / 96f);
        Location = new Point(wa.Right - Width - m, wa.Bottom - Height - m);
        Show(); Activate(); Native.SetForegroundWindow(Handle);
    }

    protected override void OnPaint(PaintEventArgs e) {
        bool light = Theme.AppsLight; float s = DeviceDpi / 96f;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        Color bg = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(32, 32, 32);
        Color fg = light ? Color.FromArgb(26, 26, 26) : Color.White;
        Color sub = light ? Color.FromArgb(96, 96, 96) : Color.FromArgb(170, 170, 170);
        Color track = light ? Color.FromArgb(224, 224, 224) : Color.FromArgb(60, 60, 60);
        Color border = light ? Color.FromArgb(220, 220, 220) : Color.FromArgb(58, 58, 58);
        Color lvl = Theme.Level(value, light);
        g.Clear(bg);
        using (var p = new Pen(border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);

        float pad = 20 * s;
        using (var f = new Font(font, 10.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(sub)) g.DrawString("MOUSE REDRAGON", f, b, pad, pad - 2 * s);

        string big = value < 0 ? "--" : value.ToString();
        float bigY = pad + 12 * s;
        SizeF bigSz;
        using (var f = new Font(font, 44 * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(fg)) { bigSz = g.MeasureString(big, f); g.DrawString(big, f, b, pad - 6 * s, bigY); }
        using (var f = new Font(font, 20 * s, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(sub)) g.DrawString("%", f, b, pad - 6 * s + bigSz.Width - 10 * s, bigY + 24 * s);

        // ícone de bateria à direita
        float bw = 58 * s, bh = 28 * s, bx = Width - pad - bw - 5 * s, by = bigY + 18 * s;
        using (var path = Theme.Rounded(new RectangleF(bx, by, bw, bh), 6 * s))
        using (var p = new Pen(sub, 2 * s)) g.DrawPath(p, path);
        using (var path = Theme.Rounded(new RectangleF(bx + bw + 1.5f * s, by + bh * 0.3f, 4 * s, bh * 0.4f), 1.5f * s))
        using (var b = new SolidBrush(sub)) g.FillPath(b, path);
        if (value > 0) {
            float inner = (bw - 8 * s) * value / 100f;
            using (var path = Theme.Rounded(new RectangleF(bx + 4 * s, by + 4 * s, Math.Max(inner, 3 * s), bh - 8 * s), 3 * s))
            using (var b = new SolidBrush(lvl)) g.FillPath(b, path);
        }

        // barra de nível + status
        float barY = Height - pad - 26 * s, barW = Width - 2 * pad, barH = 6 * s;
        using (var path = Theme.Rounded(new RectangleF(pad, barY, barW, barH), barH / 2))
        using (var b = new SolidBrush(track)) g.FillPath(b, path);
        if (value > 0)
            using (var path = Theme.Rounded(new RectangleF(pad, barY, Math.Max(barW * value / 100f, barH), barH), barH / 2))
            using (var b = new SolidBrush(lvl)) g.FillPath(b, path);

        string status = value < 0 ? "Sem resposta — o mouse está desligado?"
            : value <= 10 ? "Bateria muito baixa — carregue logo"
            : value <= 20 ? "Bateria baixa"
            : value <= 50 ? "Bateria média" : "Bateria boa";
        string when = updated.HasValue ? "atualizado " + updated.Value.ToString("HH:mm") : "";
        using (var f = new Font(font, 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel)) {
            using (var b = new SolidBrush(value < 0 ? sub : lvl)) g.DrawString(status, f, b, pad - 2 * s, barY + 12 * s);
            var wsz = g.MeasureString(when, f);
            using (var b = new SolidBrush(sub)) g.DrawString(when, f, b, Width - pad - wsz.Width + 2 * s, barY + 12 * s);
        }
    }
}

class TrayApp : ApplicationContext {
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly Flyout flyout = new Flyout();
    readonly ToolStripMenuItem autoItem;
    IntPtr lastIcon = IntPtr.Zero;
    int value = -1; DateTime? updated;
    int warnedAt = 101;
    volatile bool busy;

    public TrayApp() {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Atualizar agora", null, (s, e) => Refresh());
        autoItem = new ToolStripMenuItem("Iniciar com o Windows", null, (s, e) => ToggleAutostart());
        autoItem.Checked = AutostartEnabled();
        menu.Items.Add(autoItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (s, e) => { tray.Visible = false; Application.Exit(); });
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (s, e) => {
            if (e.Button != MouseButtons.Left) return;
            if (flyout.Visible) { flyout.Hide(); return; }
            flyout.SetValue(value, updated); flyout.ShowNearTray(); Refresh();
        };
        flyout.RefreshRequested += Refresh;
        flyout.CreateControl();
        SystemEvents.UserPreferenceChanged += (s, e) => { Redraw(); flyout.Invalidate(); };

        Redraw();
        tray.Text = "Mouse Redragon: lendo...";
        tray.Visible = true;
        timer.Interval = 60000;
        timer.Tick += (s, e) => Refresh();
        timer.Start();
        Refresh();
    }

    bool AutostartEnabled() {
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("MouseBattery") != null;
    }

    void ToggleAutostart() {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) {
            if (AutostartEnabled()) k.DeleteValue("MouseBattery", false);
            else k.SetValue("MouseBattery", "\"" + Application.ExecutablePath + "\"");
        }
        autoItem.Checked = AutostartEnabled();
    }

    void Refresh() {
        if (busy) return;
        busy = true;
        ThreadPool.QueueUserWorkItem(_ => {
            int v = Mouse.ReadBattery();
            busy = false;
            try { flyout.BeginInvoke((Action)(() => Apply(v))); } catch { }
        });
    }

    void Apply(int v) {
        if (v >= 0) updated = DateTime.Now;
        bool changed = v != value; value = v;
        tray.Text = v < 0 ? "Mouse Redragon: sem resposta" : "Mouse Redragon: " + v + "%";
        if (changed) Redraw();
        flyout.SetValue(value, updated);

        if (v >= 0) {
            if (v > 25) warnedAt = 101;
            int threshold = v <= 10 ? 10 : v <= 20 ? 20 : 101;
            if (threshold < warnedAt) {
                warnedAt = threshold;
                tray.ShowBalloonTip(8000, "Bateria do mouse " + (v <= 10 ? "muito baixa" : "baixa"),
                    "O mouse Redragon está com " + v + "%." + (v <= 10 ? " Carregue logo." : ""), ToolTipIcon.Warning);
            }
        }
    }

    void Redraw() {
        var old = lastIcon;
        lastIcon = RenderIcon(value, Theme.TaskbarLight);
        tray.Icon = Icon.FromHandle(lastIcon);
        if (old != IntPtr.Zero) Native.DestroyIcon(old);
    }

    // Fonte pixel feita à mão: nítida no ícone de 16x16 (escala 100%).
    static readonly System.Collections.Generic.Dictionary<char, string[]> Glyphs = new System.Collections.Generic.Dictionary<char, string[]> {
        { '0', new[] { ".####.", "##..##", "##..##", "##..##", "##..##", "##..##", "##..##", "##..##", "##..##", ".####." } },
        { '1', new[] { "..##..", ".###..", "####..", "..##..", "..##..", "..##..", "..##..", "..##..", "..##..", "######" } },
        { '2', new[] { ".####.", "##..##", "....##", "....##", "...##.", "..##..", ".##...", "##....", "##....", "######" } },
        { '3', new[] { ".####.", "##..##", "....##", "....##", "..###.", "....##", "....##", "....##", "##..##", ".####." } },
        { '4', new[] { "...##.", "..###.", ".####.", "##.##.", "##.##.", "######", "...##.", "...##.", "...##.", "...##." } },
        { '5', new[] { "######", "##....", "##....", "#####.", "....##", "....##", "....##", "....##", "##..##", ".####." } },
        { '6', new[] { ".####.", "##..##", "##....", "##....", "#####.", "##..##", "##..##", "##..##", "##..##", ".####." } },
        { '7', new[] { "######", "....##", "....##", "...##.", "...##.", "..##..", "..##..", ".##...", ".##...", ".##..." } },
        { '8', new[] { ".####.", "##..##", "##..##", "##..##", ".####.", "##..##", "##..##", "##..##", "##..##", ".####." } },
        { '9', new[] { ".####.", "##..##", "##..##", "##..##", "##..##", ".#####", "....##", "....##", "##..##", ".####." } },
        { '-', new[] { "......", "......", "......", "......", "######", "######", "......", "......", "......", "......" } },
        // versões estreitas, só para "100"
        { 'i', new[] { ".#.", "##.", ".#.", ".#.", ".#.", ".#.", ".#.", ".#.", ".#.", "###" } },
        { 'o', new[] { ".##.", "#..#", "#..#", "#..#", "#..#", "#..#", "#..#", "#..#", "#..#", ".##." } },
    };

    static Bitmap RenderPixel16(int v, bool light) {
        var bmp = new Bitmap(16, 16);
        Color lvl = Theme.Level(v, light);
        Color text = v >= 0 && v <= 20 ? lvl : (light ? Color.FromArgb(28, 28, 28) : Color.White);
        string t = v < 0 ? "--" : v >= 100 ? "ioo" : v.ToString();
        int gap = 1, width = -gap;
        foreach (char c in t) width += Glyphs[c][0].Length + gap;
        int x = (16 - width + 1) / 2, y = 1;
        foreach (char c in t) {
            var gl = Glyphs[c];
            for (int r = 0; r < gl.Length; r++)
                for (int col = 0; col < gl[r].Length; col++)
                    if (gl[r][col] == '#') bmp.SetPixel(x + col, y + r, text);
            x += gl[0].Length + gap;
        }
        // barra de nível: linhas 13-14, colunas 1-14
        Color track = light ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(80, 255, 255, 255);
        int fill = v <= 0 ? 0 : Math.Max(1, (int)Math.Round(14 * v / 100.0));
        for (int col = 0; col < 14; col++)
            for (int r = 13; r <= 14; r++)
                bmp.SetPixel(1 + col, r, col < fill ? lvl : track);
        return bmp;
    }

    static IntPtr RenderIcon(int v, bool light) {
        int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        if (size % 16 == 0) {
            using (var px = RenderPixel16(v, light)) {
                if (size == 16) return px.GetHicon();
                using (var big = new Bitmap(size, size))
                using (var g = Graphics.FromImage(big)) {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(px, 0, 0, size, size);
                    return big.GetHicon();
                }
            }
        }
        float s = size / 16f;
        using (var bmp = new Bitmap(size, size))
        using (var g = Graphics.FromImage(bmp)) {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            Color lvl = Theme.Level(v, light);
            Color text = v >= 0 && v <= 20 ? lvl : (light ? Color.FromArgb(28, 28, 28) : Color.White);
            string t = v < 0 ? "--" : v.ToString();

            // número na parte de cima
            float fs = size * (t.Length >= 3 ? 0.52f : 0.70f);
            float textH = size - 3.5f * s;
            using (var font = new Font("Segoe UI", fs, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(text))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                g.DrawString(t, font, brush, new RectangleF(-3, -0.5f * s, size + 6, textH), sf);
            }

            // barrinha de nível embaixo
            float barH = Math.Max(2f, 2.5f * s), barY = size - barH - 0.5f * s, barX = 1.5f * s, barW = size - 3f * s;
            Color track = light ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(80, 255, 255, 255);
            using (var path = Theme.Rounded(new RectangleF(barX, barY, barW, barH), barH / 2))
            using (var b = new SolidBrush(track)) g.FillPath(b, path);
            if (v > 0)
                using (var path = Theme.Rounded(new RectangleF(barX, barY, Math.Max(barW * v / 100f, barH), barH), barH / 2))
                using (var b = new SolidBrush(lvl)) g.FillPath(b, path);
            return bmp.GetHicon();
        }
    }
}

static class Program {
    [STAThread]
    static void Main() {
        bool created;
        using (new Mutex(true, "MouseBatteryTray_Redragon", out created)) {
            if (!created) return;
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayApp());
        }
    }
}
