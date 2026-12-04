// Mostra a % de bateria do mouse Redragon King Ultra M999 (receptor 2.4G VID 320F / PID 226F)
// na bandeja do Windows, perto do relógio.
// Protocolo (capturado do app oficial "Redragon M999" com USBPcap), canal HID vendor MI_01&COL02, relatórios de 64 bytes:
//   envia  04 1C 00 1A 02 00 ...   (byte1 = cmd + len; antes um ping 04 AA 00 AA)
//   recebe 04 1C 00 1A 02 00 00 00 <bateria%> ...
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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
    [DllImport("hid.dll")] public static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
    [DllImport("hid.dll")] public static extern bool HidD_FreePreparsedData(IntPtr p);
    [DllImport("hid.dll")] public static extern int HidP_GetCaps(IntPtr p, out CAPS c);
    [StructLayout(LayoutKind.Sequential)] public struct IFD { public int cb; public Guid g; public int f; public IntPtr r; }
    [StructLayout(LayoutKind.Sequential)] public struct CAPS {
        public ushort Usage, UsagePage, InLen, OutLen, FeatLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] rest;
    }

    // Caminhos (minúsculos) de todas as interfaces HID que contêm `match`.
    public static List<string> HidPaths(string match) {
        var list = new List<string>();
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
        try {
            for (uint i = 0; ; i++) {
                var f = new IFD(); f.cb = Marshal.SizeOf(f);
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref f)) return list;
                int req; SetupDiGetDeviceInterfaceDetail(set, ref f, IntPtr.Zero, 0, out req, IntPtr.Zero);
                IntPtr b = Marshal.AllocHGlobal(req);
                try {
                    Marshal.WriteInt32(b, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref f, b, req, out req, IntPtr.Zero)) {
                        string p = Marshal.PtrToStringUni(b + 4).ToLowerInvariant();
                        if (p.Contains(match)) list.Add(p);
                    }
                } finally { Marshal.FreeHGlobal(b); }
            }
        } finally { SetupDiDestroyDeviceInfoList(set); }
    }

    public static SafeFileHandle Open(string path, bool overlapped) {
        return CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, overlapped ? 0x40000000u : 0, IntPtr.Zero);
    }

    // Usage page << 16 | usage da coleção, ou 0.
    public static uint Usage(string path) {
        using (var h = Open(path, false)) {
            IntPtr p; CAPS c;
            if (h.IsInvalid || !HidD_GetPreparsedData(h, out p)) return 0;
            HidP_GetCaps(p, out c); HidD_FreePreparsedData(p);
            return (uint)c.UsagePage << 16 | c.Usage;
        }
    }
}

// Log curto ao lado do .exe (log.txt), útil pra diagnosticar leituras que falham. Fica com no máximo ~200 KB.
static class Log {
    static readonly object gate = new object();
    public static void Write(string msg) {
        try {
            lock (gate) {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log.txt");
                var fi = new FileInfo(f);
                if (fi.Exists && fi.Length > 200 * 1024) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
            }
        } catch { }
    }
}

static class Mouse {
    const string Match = "vid_320f&pid_226f&mi_01&col02";

    public static string FindPath() {
        var l = Native.HidPaths(Match);
        return l.Count > 0 ? l[0] : null;
    }

    // Cabeçalho: 04 <soma> 00 <cmd> <len> <addr>; soma = cmd + len + addr. Nenhum comando usado aqui leva dados.
    static byte[] Cmd(byte cmd, byte len, byte addr = 0) {
        var b = new byte[64]; b[0] = 4; b[1] = (byte)(cmd + len + addr); b[3] = cmd; b[4] = len; b[5] = addr; return b;
    }

    // Sequência que o app oficial manda ao abrir (capturada com USBPcap). Só leituras de configuração e
    // abre/fecha sessão (01/02): nada é gravado no mouse. Depois de o receptor ser ligado, ele só informa a
    // bateria depois de receber essa sequência; antes disso o comando 1A fica sem resposta ou volta zerado.
    static byte[][] InitSequence() {
        var c19 = Cmd(0x19, 0); c19[1] = 0; // o app manda o 19 com o byte de soma zerado
        return new[] {
            Cmd(0xaa, 0), Cmd(0x01, 0), Cmd(0x03, 0x18, 0x00), Cmd(0x03, 0x0a, 0x18), Cmd(0x02, 0),
            Cmd(0x01, 0), Cmd(0x07, 0x18, 0x00), Cmd(0x07, 0x18, 0x18), Cmd(0x07, 0x18, 0x30),
            Cmd(0x07, 0x18, 0x48), Cmd(0x07, 0x18, 0x60), Cmd(0x07, 0x06, 0x78), Cmd(0x02, 0),
            Cmd(0xaa, 0), Cmd(0x05, 0x01, 0x00), Cmd(0x05, 0x18, 0x00), Cmd(0x05, 0x18, 0x18),
            Cmd(0x05, 0x18, 0x30), Cmd(0x05, 0x0f, 0x48), c19, Cmd(0xaa, 0),
        };
    }

    // Envia um comando e espera a resposta com o mesmo código (byte 3). null se não vier.
    // Escrita síncrona num handle, leitura assíncrona em outro: no mesmo FileStream as respostas atrasam.
    static byte[] Send(FileStream w, FileStream fs, ref Task<int> pending, ref byte[] buf, byte[] cmd, int timeoutMs) {
        w.Write(cmd, 0, 64);
        DateTime until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true) {
            int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0 || !pending.Wait(left)) return null;
            var r = buf;
            buf = new byte[64];
            pending = fs.ReadAsync(buf, 0, 64);
            if (r[0] == 4 && r[3] == cmd[3]) return r;
        }
    }

    // Retorna 0-100, ou -1 se não conseguiu ler.
    public static int ReadBattery() {
        string path = FindPath();
        if (path == null) return -1;
        // FILE_FLAG_OVERLAPPED: leituras com timeout, sem travar thread se o mouse não responder
        SafeFileHandle h = Native.Open(path, true), wh = Native.Open(path, false);
        if (h.IsInvalid || wh.IsInvalid) { h.Dispose(); wh.Dispose(); return -1; }
        using (var w = new FileStream(wh, FileAccess.ReadWrite, 1, false))
        using (var fs = new FileStream(h, FileAccess.ReadWrite, 64, true)) {
            try {
                var buf = new byte[64];
                var pending = fs.ReadAsync(buf, 0, 64);
                Send(w, fs, ref pending, ref buf, Cmd(0xaa, 0), 500);
                var r = Send(w, fs, ref pending, ref buf, Cmd(0x1a, 2), 1000);
                if (r != null && r[8] > 0 && r[8] <= 100) return r[8];
                Log.Write("Redragon: 1A " + (r == null ? "sem resposta" : "respondeu " + BitConverter.ToString(r, 0, 12)) + "; mandando inicialização");

                // sem resposta ou zerado: faz a mesma inicialização do app oficial e tenta de novo
                foreach (var c in InitSequence()) Send(w, fs, ref pending, ref buf, c, 300);
                r = Send(w, fs, ref pending, ref buf, Cmd(0x1a, 2), 1000);
                Log.Write("Redragon: depois da inicialização, 1A " + (r == null ? "sem resposta" : BitConverter.ToString(r, 0, 12)));
                if (r != null && r[8] <= 100) return r[8];
            } catch (Exception e) { Log.Write("Redragon: erro " + e.Message); }
        }
        return -1;
    }
}

// Logitech (receptores Unifying / Nano / Lightspeed) via HID++. Cada receptor expõe duas coleções vendor 0xFF00:
// usage 1 = relatório curto 0x10 (7 bytes), usage 2 = longo 0x11 (20 bytes). Aparelhos pareados ficam nos slots 1-6.
//   receptor: 10 FF 83 B5 <20+slot-1>     -> pairing info, byte 11 = tipo (1 teclado, 2 mouse); erro 8F se slot vazio
//   aparelho: 11 dd 00 0s <feature hi lo> -> getFeature, byte 4 = índice da feature (0 = não tem)
//             0x1004 Unified Battery, fn 1 -> byte 4 = %      0x1000 Battery Status, fn 0 -> byte 4 = %
// O nibble baixo do byte 3 (software id) casa resposta com pergunta.
class Logi : IDisposable {
    public class Device { public string Receiver, Name; public byte Slot; }

    readonly FileStream shortW, longW;
    readonly List<FileStream> readers = new List<FileStream>();
    readonly Queue<byte[]> inbox = new Queue<byte[]>();
    int swId;

    // receiver = parte do caminho antes de "&col", igual para as duas coleções
    static bool Pair(string receiver, out string sp, out string lp) {
        sp = lp = null;
        foreach (var p in Native.HidPaths(receiver)) {
            uint u = Native.Usage(p);
            if (u == 0xFF000001) sp = p; else if (u == 0xFF000002) lp = p;
        }
        return sp != null && lp != null;
    }

    Logi(string sp, string lp) {
        // escrita síncrona num handle, leitura assíncrona em outro: no mesmo FileStream as respostas atrasam
        shortW = new FileStream(Native.Open(sp, false), FileAccess.ReadWrite, 1, false);
        longW = new FileStream(Native.Open(lp, false), FileAccess.ReadWrite, 1, false);
        Pump(sp, 7); Pump(lp, 20);
    }

    void Pump(string path, int n) {
        var fs = new FileStream(Native.Open(path, true), FileAccess.ReadWrite, 1, true);
        readers.Add(fs);
        Action next = null;
        next = () => {
            var b = new byte[n];
            fs.ReadAsync(b, 0, n).ContinueWith(t => {
                if (t.Status != TaskStatus.RanToCompletion) return;
                lock (inbox) { inbox.Enqueue(b); Monitor.Pulse(inbox); }
                next();
            });
        };
        next();
    }

    public void Dispose() {
        foreach (var f in readers) try { f.Dispose(); } catch { }
        try { shortW.Dispose(); } catch { }
        try { longW.Dispose(); } catch { }
    }

    static byte[] Msg(byte id, params byte[] p) {
        var b = new byte[id == 0x10 ? 7 : 20]; b[0] = id; Array.Copy(p, 0, b, 1, p.Length); return b;
    }

    // Envia e espera a resposta; null em erro ou timeout (aparelho desligado).
    byte[] Req(byte[] m) {
        if (m[1] != 0xFF) { swId = swId % 15 + 1; m[3] = (byte)((m[3] & 0xF0) | swId); }
        lock (inbox) inbox.Clear();
        (m[0] == 0x10 ? shortW : longW).Write(m, 0, m.Length);
        DateTime until = DateTime.UtcNow.AddSeconds(3); // aparelho dormindo leva ~1,5 s pra acordar
        lock (inbox) {
            while (true) {
                while (inbox.Count > 0) {
                    var r = inbox.Dequeue();
                    if (r[1] != m[1]) continue;
                    if (r[2] == m[2] && r[3] == m[3] && (m[1] != 0xFF || r[4] == m[4])) return r;
                    if ((r[2] == 0x8F || r[2] == 0xFF) && r[3] == m[2] && r[4] == m[3]) return null;
                }
                int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0) return null;
                Monitor.Wait(inbox, left);
            }
        }
    }

    static readonly string[] Kinds = { null, "Teclado", "Mouse" };

    public static List<Device> FindAll() {
        var list = new List<Device>();
        var seen = new HashSet<string>();
        foreach (var p in Native.HidPaths("vid_046d")) {
            int i = p.IndexOf("&col");
            if (i < 0) continue;
            string rcv = p.Substring(0, i);
            if (!seen.Add(rcv)) continue;
            string sp, lp;
            if (!Pair(rcv, out sp, out lp)) continue;
            try {
                using (var s = new Logi(sp, lp))
                    for (byte slot = 1; slot <= 6; slot++) {
                        var r = s.Req(Msg(0x10, 0xFF, 0x83, 0xB5, (byte)(0x20 + slot - 1)));
                        if (r == null || r.Length < 20) continue;
                        string kind = r[11] < Kinds.Length ? Kinds[r[11]] : null;
                        list.Add(new Device { Receiver = rcv, Slot = slot,
                            Name = (kind ?? "Aparelho " + slot) + " Logitech" });
                    }
            } catch { }
        }
        return list;
    }

    // Retorna 0-100, ou -1 se não conseguiu ler.
    public static int ReadBattery(Device d) {
        string sp, lp;
        if (!Pair(d.Receiver, out sp, out lp)) return -1;
        try {
            using (var s = new Logi(sp, lp)) {
                byte[] r;
                if ((r = s.Req(Msg(0x11, d.Slot, 0, 0x00, 0x10, 0x04))) != null && r[4] != 0 &&
                    (r = s.Req(Msg(0x11, d.Slot, r[4], 0x10))) != null) return Math.Min((int)r[4], 100);
                if ((r = s.Req(Msg(0x11, d.Slot, 0, 0x00, 0x10, 0x00))) != null && r[4] != 0 &&
                    (r = s.Req(Msg(0x11, d.Slot, r[4], 0x00))) != null) return Math.Min((int)r[4], 100);
            }
        } catch { }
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

    // Logitech sem medição precisa informa só degraus; mostrar palavra em vez de número
    public static string Word(int v) { return v < 0 ? "--" : v <= 20 ? "Baixa" : v <= 50 ? "Média" : "Boa"; }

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
    int value = -1; DateTime? updated; readonly string font = Theme.FontName(), label; readonly bool coarse;
    public event Action RefreshRequested;

    public Flyout(string label, bool coarse) {
        this.label = label; this.coarse = coarse;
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
        using (var b = new SolidBrush(sub)) g.DrawString(label.ToUpperInvariant(), f, b, pad, pad - 2 * s);

        string big = value < 0 ? "--" : coarse ? Theme.Word(value) : value.ToString();
        float bigY = pad + 12 * s;
        SizeF bigSz;
        using (var f = new Font(font, 44 * s, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(fg)) { bigSz = g.MeasureString(big, f); g.DrawString(big, f, b, pad - 6 * s, bigY); }
        if (!coarse)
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

        string status = value < 0 ? "Sem resposta — está desligado?"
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

// Um ícone na bandeja por aparelho.
class BatteryIcon {
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Flyout flyout;
    readonly string label;
    readonly Func<int> read;
    IntPtr lastIcon = IntPtr.Zero;
    int value = -1; DateTime? updated;
    int warnedAt = 101;
    volatile bool busy;
    readonly bool coarse;

    public BatteryIcon(string label, Func<int> read, ContextMenuStrip menu, bool coarse) {
        this.label = label; this.read = read; this.coarse = coarse;
        flyout = new Flyout(label, coarse);
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (s, e) => {
            if (e.Button != MouseButtons.Left) return;
            if (flyout.Visible) { flyout.Hide(); return; }
            flyout.SetValue(value, updated); flyout.ShowNearTray(); Refresh();
        };
        flyout.RefreshRequested += Refresh;
        // Form escondido não cria o handle com CreateControl(); sem handle o BeginInvoke falha e o valor lido se perde
        var unused = flyout.Handle;
        Redraw();
        tray.Text = label + ": lendo...";
        tray.Visible = true;
    }

    public void Hide() { tray.Visible = false; }
    public void Restyle() { Redraw(); flyout.Invalidate(); }

    public void Refresh() {
        if (busy) return;
        busy = true;
        ThreadPool.QueueUserWorkItem(_ => {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int v = -1; string err = "";
            try { v = read(); } catch (Exception e) { err = " erro: " + e.Message; }
            busy = false;
            Log.Write(label + " = " + v + " (" + sw.ElapsedMilliseconds + " ms)" + err);
            try { flyout.BeginInvoke((Action)(() => Apply(v))); } catch (Exception e) { Log.Write("BeginInvoke: " + e.Message); }
        });
    }

    void Apply(int v) {
        if (v >= 0) updated = DateTime.Now;
        bool changed = v != value; value = v;
        tray.Text = label + ": " + (v < 0 ? "sem resposta" : coarse ? "bateria " + Theme.Word(v).ToLowerInvariant() : v + "%");
        if (changed) Redraw();
        flyout.SetValue(value, updated);

        if (v >= 0) {
            if (v > 25) warnedAt = 101;
            int threshold = v <= 10 ? 10 : v <= 20 ? 20 : 101;
            if (threshold < warnedAt) {
                warnedAt = threshold;
                tray.ShowBalloonTip(8000, "Bateria " + (v <= 10 ? "muito baixa" : "baixa") + ": " + label,
                    label + (coarse ? " está com bateria baixa." : " está com " + v + "%.") + (v <= 10 ? " Carregue logo." : ""), ToolTipIcon.Warning);
            }
        }
    }

    void Redraw() {
        var old = lastIcon;
        lastIcon = TrayApp.RenderIcon(value, Theme.TaskbarLight, coarse);
        tray.Icon = Icon.FromHandle(lastIcon);
        if (old != IntPtr.Zero) Native.DestroyIcon(old);
    }
}

class TrayApp : ApplicationContext {
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly List<BatteryIcon> icons = new List<BatteryIcon>();
    readonly ToolStripMenuItem autoItem;

    public TrayApp() {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Atualizar agora", null, (s, e) => RefreshAll());
        autoItem = new ToolStripMenuItem("Iniciar com o Windows", null, (s, e) => ToggleAutostart());
        autoItem.Checked = AutostartEnabled();
        menu.Items.Add(autoItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair", null, (s, e) => { foreach (var i in icons) i.Hide(); Application.Exit(); });

        // ponytail: aparelhos procurados só na abertura; parear um novo pede reiniciar o app
        var logi = Logi.FindAll();
        // Redragon: aparece se o receptor estiver conectado, ou se não houver nada da Logitech (comportamento original)
        if (Mouse.FindPath() != null || logi.Count == 0)
            icons.Add(new BatteryIcon("Mouse Redragon", Mouse.ReadBattery, menu, false));
        foreach (var d in logi) {
            var dev = d;
            icons.Add(new BatteryIcon(dev.Name, () => Logi.ReadBattery(dev), menu, true));
        }
        SystemEvents.UserPreferenceChanged += (s, e) => { foreach (var i in icons) i.Restyle(); };

        timer.Interval = 60000;
        timer.Tick += (s, e) => RefreshAll();
        timer.Start();
        RefreshAll();
    }

    void RefreshAll() { foreach (var i in icons) i.Refresh(); }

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

    // Pilha 16x16: contorno + preenchimento na cor do nível (sem número)
    static Bitmap RenderBattery16(int v, bool light) {
        var bmp = new Bitmap(16, 16);
        Color edge = light ? Color.FromArgb(28, 28, 28) : Color.White;
        for (int x = 0; x <= 13; x++) { bmp.SetPixel(x, 3, edge); bmp.SetPixel(x, 12, edge); }
        for (int y = 3; y <= 12; y++) { bmp.SetPixel(0, y, edge); bmp.SetPixel(13, y, edge); }
        for (int y = 6; y <= 9; y++) { bmp.SetPixel(14, y, edge); bmp.SetPixel(15, y, edge); }
        int fill = v <= 0 ? 0 : Math.Max(2, (int)Math.Round(10 * v / 100.0));
        Color lvl = Theme.Level(v, light);
        for (int x = 0; x < fill; x++)
            for (int y = 5; y <= 10; y++) bmp.SetPixel(2 + x, y, lvl);
        return bmp;
    }

    public static IntPtr RenderIcon(int v, bool light, bool coarse) {
        int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        if (size % 16 == 0 || coarse) {
            using (var px = coarse ? RenderBattery16(v, light) : RenderPixel16(v, light)) {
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
