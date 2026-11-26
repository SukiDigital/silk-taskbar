// SilkBar: widget chips on the Windows taskbar (Gmail, calendar, music, disk, BTC, TikTok, YouTube) with glass pop-up panels.
// Build: build.ps1 (csc from .NET Framework 4.x, WebView2 SDK in this folder). C# 5 syntax on purpose.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using WA = System.Windows.Automation;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace SilkBar {

static class Native {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    public delegate void WinEventDelegate(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr v);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
    [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref MARGINS m);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int l, r, t, b; }
    public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    public const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200;
}

// Borderless window whose client area DWM treats as glass, so a transparent WebView2 shows what is behind it.
class GlassForm : Form {
    readonly bool noActivate, rounded, acrylic;
    public GlassForm(bool noActivate, bool rounded, bool acrylic) {
        this.noActivate = noActivate; this.rounded = rounded; this.acrylic = acrylic;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black; TopMost = true; Text = "SilkBar";
    }
    protected override CreateParams CreateParams {
        get {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80;                       // WS_EX_TOOLWINDOW: no taskbar button, no Alt+Tab
            if (noActivate) cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE: clicking the bar never steals focus
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return noActivate; } }
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        var m = new Native.MARGINS { l = -1, r = -1, t = -1, b = -1 };
        Native.DwmExtendFrameIntoClientArea(Handle, ref m);
        int one = 1; Native.DwmSetWindowAttribute(Handle, 20, ref one, 4);               // dark mode
        int corner = rounded ? 2 : 1; Native.DwmSetWindowAttribute(Handle, 33, ref corner, 4); // round / no rounding
        if (acrylic) { int bd = 3; Native.DwmSetWindowAttribute(Handle, 38, ref bd, 4); }  // acrylic backdrop
    }
}

// The one frame behind the apps and the widgets, in the same glass style as the widgets.
// Layered (per-pixel alpha) and click-through; it sits directly under the taskbar, so the icons stay on top of it.
class FrameWindow : Form {
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Point pDst, ref Size size, IntPtr src, ref Point pSrc, int key, ref BLEND b, int flags);
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
    Rectangle last = Rectangle.Empty; int lastDiv = -1;
    public FrameWindow() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true; Text = "SilkFrame"; }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000; return cp; } }  // layered, click-through, tool, no-activate
    protected override bool ShowWithoutActivation { get { return true; } }
    public void Render(Rectangle r, int divX) {
        if (r == last && divX == lastDiv) return;
        last = r; lastDiv = divX;
        if (r.Width < 4 || r.Height < 4) return;
        using (var bmp = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb)) {
            using (var g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                float rad = 12f, x = 0.5f, y = 0.5f, w = r.Width - 1f, h = r.Height - 1f, d = rad * 2;
                using (var p = new System.Drawing.Drawing2D.GraphicsPath()) {
                    p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90); p.CloseFigure();
                    using (var fill = new SolidBrush(Color.FromArgb(26, 255, 255, 255))) g.FillPath(fill, p);      // rgba(255,255,255,.10)
                    using (var pen = new Pen(Color.FromArgb(61, 255, 255, 255), 1f)) g.DrawPath(pen, p);           // rgba(255,255,255,.24)
                }
                if (divX > 0) using (var pen = new Pen(Color.FromArgb(34, 255, 255, 255), 1f)) g.DrawLine(pen, divX + 0.5f, h * 0.24f, divX + 0.5f, h * 0.76f);
            }
            IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
            var dst = new Point(r.X, r.Y); var src = new Point(0, 0); var size = new Size(r.Width, r.Height);
            var bl = new BLEND { Op = 0, Flags = 0, Alpha = 255, Format = 1 };
            UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref bl, 2);
            SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
        }
    }
}

// Hidden window registered for shell hook messages (HSHELL_WINDOWCREATED / DESTROYED / REPLACED).
class ShellHookWindow : NativeWindow {
    [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    readonly uint msg; readonly Action onChange;
    public ShellHookWindow(Action onChange) {
        this.onChange = onChange;
        CreateHandle(new CreateParams { Caption = "SilkBarShellHook" });
        msg = RegisterWindowMessage("SHELLHOOK");
        RegisterShellHookWindow(Handle);
    }
    protected override void WndProc(ref Message m) {
        if ((uint)m.Msg == msg) {
            int code = (int)m.WParam.ToInt64() & 0x7FFF;
            if (code == 1 || code == 2 || code == 13) onChange();   // created, destroyed, replaced
        }
        base.WndProc(ref m);
    }
}

class BarWin { public GlassForm Form; public WebView2 Web; public string Zone; public Rectangle Area = Rectangle.Empty; public int Content; public bool Ready; }

class App {
    public static App I;
    public readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    public CoreWebView2Environment Env;
    public GlassForm Panel;
    public WebView2 PanelWeb;
    BarWin L, R; IntPtr ownerTray = IntPtr.Zero; bool rebuilding = false;
    IEnumerable<BarWin> Bars() { if (L != null) yield return L; if (R != null) yield return R; }
    Panel header; Label headerTitle;
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 50000000 };
    readonly Dictionary<string, object> cache = new Dictionary<string, object>();
    string panelRoute = null; bool panelExternal = false; DateTime panelHiddenAt = DateTime.MinValue; string lastHiddenRoute = null;
    bool barWanted = true;
    System.Windows.Forms.Timer fastTimer, layoutTimer, mediaTimer, slowTimer, gmailTimer;
    const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0.0.0";

    public static void Log(string s) {
        try { File.AppendAllText(Path.Combine(I.Dir, "silkbar.log"), DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine); } catch { }
    }

    public void Start() {
        var boot = new System.Windows.Forms.Timer { Interval = 50 };
        boot.Tick += async (s, e) => { boot.Stop(); await InitAll(); };
        boot.Start();

        Panel = new GlassForm(false, true, true);
        Panel.Size = new Size(520, 600);
        header = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Color.FromArgb(22, 22, 25), Visible = false };
        var back = HeaderButton("‹  Natrag", DockStyle.Left, 110); back.Click += (s, e) => ShowLocal(panelRoute ?? "gmail");
        var close = HeaderButton("✕", DockStyle.Right, 44); close.Click += (s, e) => HidePanel();
        var ext = HeaderButton("Otvori u pregledniku ↗", DockStyle.Right, 190); ext.Click += (s, e) => {
            try { if (PanelWeb.CoreWebView2 != null) OpenUrl(PanelWeb.CoreWebView2.Source); } catch { } };
        headerTitle = new Label { Dock = DockStyle.Fill, ForeColor = Color.FromArgb(150, 150, 156), TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9f) };
        header.Controls.Add(headerTitle); header.Controls.Add(ext); header.Controls.Add(close); header.Controls.Add(back);
        PanelWeb = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Transparent };
        Panel.Controls.Add(PanelWeb); Panel.Controls.Add(header);
        Panel.Deactivate += (s, e) => { if (Panel.Visible && !panelExternal) HidePanel(); };
        Panel.KeyPreview = true;
        Panel.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) HidePanel(); };

        fastTimer = new System.Windows.Forms.Timer { Interval = 500 }; fastTimer.Tick += (s, e) => KeepOnTop(); fastTimer.Start();
        layoutTimer = new System.Windows.Forms.Timer { Interval = 500 }; layoutTimer.Tick += (s, e) => UpdateLayout(); layoutTimer.Start();
        mediaTimer = new System.Windows.Forms.Timer { Interval = 2000 }; mediaTimer.Tick += async (s, e) => await MediaTick(); mediaTimer.Start();
        slowTimer = new System.Windows.Forms.Timer { Interval = 60000 }; slowTimer.Tick += (s, e) => DiskTick(); slowTimer.Start();
        gmailTimer = new System.Windows.Forms.Timer { Interval = 60000 }; gmailTimer.Tick += async (s, e) => await FetchGmail(); gmailTimer.Start();
    }

    Button HeaderButton(string text, DockStyle dock, int w) {
        var b = new Button { Text = text, Dock = dock, Width = w, FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(235, 235, 240), BackColor = Color.FromArgb(22, 22, 25), Font = new Font("Segoe UI", 9.5f), TabStop = false };
        b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(44, 44, 50); b.FlatAppearance.MouseDownBackColor = Color.FromArgb(60, 60, 68);
        return b;
    }

    async Task InitAll() {
        try {
            Env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Dir, "data"), new CoreWebView2EnvironmentOptions("--disable-features=msSmartScreenProtection,msEdgeSidebarV2,msWebOOUI --disable-background-networking --disable-sync --disable-default-apps --disable-component-update"));
            L = await MakeBar("L"); R = null;   // one frame for all widgets, left of the apps
            InstallHooks();
            DiskTick();
            UpdateLayout();
            await FetchGmail();
        } catch (Exception ex) { Log("InitAll: " + ex); MessageBox.Show("SilkBar se nije pokrenuo: " + ex.Message, "SilkBar"); Application.Exit(); }
    }

    // one bar window per zone: L = left of the app icons, R = right of them
    async Task<BarWin> MakeBar(string zone) {
        var b = new BarWin { Zone = zone };
        b.Form = new GlassForm(true, false, false);
        b.Form.Bounds = new Rectangle(-32000, -32000, 10, 10);
        b.Web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Transparent };
        b.Form.Controls.Add(b.Web);
        b.Form.Show();
        await b.Web.EnsureCoreWebView2Async(Env);
        var c = b.Web.CoreWebView2;
        c.Settings.AreDefaultContextMenusEnabled = false; c.Settings.AreDevToolsEnabled = false;
        c.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;   // a few small widgets: keep the renderer lean
        c.Settings.IsStatusBarEnabled = false; c.Settings.IsZoomControlEnabled = false;
        c.SetVirtualHostNameToFolderMapping("silkbar.local", Path.Combine(Dir, "web"), CoreWebView2HostResourceAccessKind.Allow);
        c.WebMessageReceived += (s, e) => OnMessage(e.WebMessageAsJson, b);
        c.NewWindowRequested += (s, e) => { e.Handled = true; OpenUrl(e.Uri); };
        c.Navigate("https://silkbar.local/bar.html?zone=" + zone);
        ownerTray = IntPtr.Zero;   // (re)attach to the taskbar on the next tick
        b.Ready = true;
        return b;
    }

    // Explorer restarted: Windows destroyed our taskbar-owned windows, so build them again
    async void RebuildBars() {
        if (rebuilding) return; rebuilding = true;
        try {
            foreach (var b in new List<BarWin>(Bars())) { try { b.Form.Dispose(); } catch { } }
            L = null; R = null;
            await Task.Delay(1500);
            L = await MakeBar("L"); R = null;   // one frame for all widgets, left of the apps
            UpdateLayout();
        } catch (Exception ex) { Log("Rebuild: " + ex.Message); }
        finally { rebuilding = false; }
    }

    async Task EnsurePanelWeb() {
        if (PanelWeb.CoreWebView2 != null) return;
        var h = Panel.Handle;
        await PanelWeb.EnsureCoreWebView2Async(Env);
        var c = PanelWeb.CoreWebView2;
        c.Settings.AreDevToolsEnabled = false; c.Settings.IsStatusBarEnabled = false;
        c.SetVirtualHostNameToFolderMapping("silkbar.local", Path.Combine(Dir, "web"), CoreWebView2HostResourceAccessKind.Allow);
        c.WebMessageReceived += (s, e) => OnMessage(e.WebMessageAsJson, null);
        c.NewWindowRequested += (s, e) => {
            e.Handled = true;
            Uri u; if (Uri.TryCreate(e.Uri, UriKind.Absolute, out u) && u.Host.EndsWith("google.com")) c.Navigate(e.Uri); else OpenUrl(e.Uri);
        };
        c.NavigationCompleted += async (s, e) => {
            string src = c.Source ?? "";
            bool local = src.StartsWith("https://silkbar.local/");
            SetExternal(!local);
            if (!local) headerTitle.Text = new Uri(src).Host;
            if (src.StartsWith("https://mail.google.com/")) await FetchGmail();   // just signed in or opened Gmail
        };
    }

    // ---------------- messages from the pages ----------------
    void OnMessage(string raw, BarWin src) {
        Dictionary<string, object> m;
        try { m = json.Deserialize<Dictionary<string, object>>(raw); } catch { return; }
        string cmd = Str(m, "cmd");
        switch (cmd) {
            case "hello": foreach (var kv in cache) Post(src == null ? PanelWeb : src.Web, kv.Value); if (src != null) UpdateLayout(); break;
            case "size": if (src != null) { src.Content = (int)Num(m, "w"); ApplyBarBounds(); } break;
            case "open": if (src != null) OpenPanel(Str(m, "panel"), src.Form.Left + (int)Num(m, "cx")); break;
            case "media": MediaCommand(Str(m, "action")); break;
            case "url": OpenUrl(Str(m, "url")); break;
            case "close": HidePanel(); break;
            case "gmail-login": { string acct = GmailAccount(); ShowExternal("https://accounts.google.com/ServiceLogin?service=mail&continue=https%3A%2F%2Fmail.google.com%2Fmail%2Fu%2F0%2F" + (acct != "" ? "&Email=" + Uri.EscapeDataString(acct) : ""), "Prijava u Google"); break; }
            case "gmail-open": ShowExternal("https://mail.google.com/mail/u/0/#inbox", "Gmail"); break;
            case "gmail-compose": ShowExternal("https://mail.google.com/mail/u/0/#inbox?compose=new", "Gmail"); break;
            case "gmail-thread": { string u = Str(m, "link"); Uri uri; if (Uri.TryCreate(u, UriKind.Absolute, out uri) && uri.Host == "mail.google.com") ShowExternal(u, "Gmail"); break; }
            case "gmail-refresh": var t = FetchGmail(); break;
            case "cal-open": ShowExternal("https://calendar.google.com/calendar/u/0/r/month", "Google Kalendar"); break;
            case "menu": ShowMenu(); break;
        }
    }

    static string Str(Dictionary<string, object> m, string k) { object v; return m.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
    static double Num(Dictionary<string, object> m, string k) { object v; double d; return m.TryGetValue(k, out v) && v != null && double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0; }

    void Post(WebView2 wv, object msg) {
        try { if (wv != null && wv.CoreWebView2 != null) wv.CoreWebView2.PostWebMessageAsJson(json.Serialize(msg)); } catch (Exception ex) { Log("Post: " + ex.Message); }
    }
    void Broadcast(string key, object msg) {
        cache[key] = msg;
        foreach (var b in Bars()) Post(b.Web, msg);
        if (Panel.Visible && !panelExternal) Post(PanelWeb, msg);
    }

    // optional: which Google account the Gmail widget signs in with (one address in gmail-account.txt)
    string GmailAccount() { try { string p = Path.Combine(Dir, "gmail-account.txt"); return File.Exists(p) ? File.ReadAllText(p).Trim() : ""; } catch { return ""; } }

    void OpenUrl(string url) {
        Uri u; if (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http")) return;
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch (Exception ex) { Log("OpenUrl: " + ex.Message); }
    }

    void ShowMenu() {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Osvježi", null, (s, e) => { foreach (var b in Bars()) if (b.Web.CoreWebView2 != null) b.Web.CoreWebView2.Reload(); var t = FetchGmail(); DiskTick(); });
        menu.Items.Add("Postavke trake (Windows)", null, (s, e) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Ugasi SilkBar", null, (s, e) => Application.Exit());
        menu.Show(Cursor.Position);
    }
    void OpenSettings() { try { Process.Start(new ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true }); } catch { } }

    // ---------------- panel ----------------
    static Size PanelSize(string route) {
        switch (route) {
            case "gmail": return new Size(520, 640);
            case "calendar": return new Size(720, 470);
            case "music": return new Size(420, 560);
            case "disk": return new Size(440, 380);
            case "crypto": return new Size(640, 560);
            default: return new Size(520, 600);
        }
    }

    async void OpenPanel(string route, int cx) {
        try {
            if (Panel.Visible && panelRoute == route && !panelExternal) { HidePanel(); return; }
            if (!Panel.Visible && lastHiddenRoute == route && (DateTime.Now - panelHiddenAt).TotalMilliseconds < 300) return; // the click that just closed it
            panelRoute = route;
            var sz = PanelSize(route);
            Native.RECT tr; IntPtr tray = Native.FindWindow("Shell_TrayWnd", null); Native.GetWindowRect(tray, out tr);
            var scr = Screen.PrimaryScreen.Bounds;
            int x =Math.Max(scr.Left + 10, Math.Min(scr.Right - sz.Width - 10, cx - sz.Width / 2));
            int y = tr.T - sz.Height - 8;
            Panel.Bounds = new Rectangle(x, y, sz.Width, sz.Height);
            await EnsurePanelWeb();
            try { PanelWeb.CoreWebView2.Resume(); PanelWeb.Visible = true; PanelWeb.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
            ShowLocal(route);
            Panel.Show(); Panel.Activate();
        } catch (Exception ex) { Log("OpenPanel: " + ex); }
    }

    void ShowLocal(string route) {
        panelRoute = route; SetExternal(false);
        var c = PanelWeb.CoreWebView2; if (c == null) return;
        if ((c.Source ?? "").StartsWith("https://silkbar.local/panel.html")) { Post(PanelWeb, new Dictionary<string, object> { { "type", "route" }, { "route", route } }); foreach (var kv in cache) Post(PanelWeb, kv.Value); }
        else c.Navigate("https://silkbar.local/panel.html#" + route);
    }

    void ShowExternal(string url, string title) {
        var c = PanelWeb.CoreWebView2; if (c == null) return;
        // a full web page needs more room than a widget panel
        var b = Panel.Bounds; int w = Math.Max(b.Width, 980), h = Math.Max(b.Height, 760);
        var scr = Screen.PrimaryScreen.Bounds;
        int x = Math.Max(scr.Left + 10, Math.Min(scr.Right - w - 10, b.Left + b.Width / 2 - w / 2));
        Panel.Bounds = new Rectangle(x, b.Bottom - h, w, h);
        headerTitle.Text = title; SetExternal(true);
        c.Navigate(url);
    }

    void SetExternal(bool ext) {
        panelExternal = ext; header.Visible = ext;
        if (!ext && panelRoute != null) {
            var sz = PanelSize(panelRoute); var b = Panel.Bounds;
            if (b.Width != sz.Width || b.Height != sz.Height) {
                var scr = Screen.PrimaryScreen.Bounds;
                int x = Math.Max(scr.Left + 10, Math.Min(scr.Right - sz.Width - 10, b.Left + b.Width / 2 - sz.Width / 2));
                Panel.Bounds = new Rectangle(x, b.Bottom - sz.Height, sz.Width, sz.Height);
            }
        }
    }

    // a closed panel costs nothing: its renderer is suspended until the next click
    async void SuspendPanel() {
        try { await Task.Delay(1500); if (Panel.Visible || PanelWeb.CoreWebView2 == null) return; PanelWeb.CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; PanelWeb.Visible = false; await PanelWeb.CoreWebView2.TrySuspendAsync(); } catch (Exception ex) { Log("panel suspend: " + ex.Message); }
    }

    void HidePanel() {
        if (!Panel.Visible) return;
        lastHiddenRoute = panelRoute; panelHiddenAt = DateTime.Now;
        Panel.Hide();
        SuspendPanel();
        if (panelExternal) { SetExternal(false); if (PanelWeb.CoreWebView2 != null) PanelWeb.CoreWebView2.Navigate("https://silkbar.local/panel.html#" + (panelRoute ?? "gmail")); }
    }

    // ---------------- position over the empty part of the taskbar ----------------
    // Reading the taskbar through UI Automation makes Explorer work hard for as long as someone keeps asking
    // (measured: ~85 ms of Explorer CPU per second at one read per second). So it is read only when something
    // changed: a window appeared or disappeared (WinEvent hook, free for Explorer), the taskbar moved or resized,
    // plus a slow 30 s check for pinning/unpinning.
    bool layoutBusy = false;
    DateTime layoutDue = DateTime.MinValue, layoutFollowUp = DateTime.MaxValue;
    Native.RECT lastTrayRect; IntPtr lastTray = IntPtr.Zero;

    // Shell hook: Explorer itself tells us when a window that has a taskbar button is created or destroyed.
    // (Global WinEvent hooks were tried first: they make the taskbar's XAML raise automation events nonstop.)
    ShellHookWindow shellHook;
    void InstallHooks() {
        shellHook = new ShellHookWindow(MarkLayoutDirty);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) => MarkLayoutDirty();
    }

    void MarkLayoutDirty() {
        var now = DateTime.Now;
        if (layoutDue > now.AddMilliseconds(350)) layoutDue = now.AddMilliseconds(350);
        layoutFollowUp = now.AddMilliseconds(1600);   // once more after the taskbar's button animation settles
    }

    // Cheap fingerprint of the windows that have a taskbar button (plain Win32, Explorer does no work for it).
    long lastWinSig = 0;
    Native.EnumWindowsProc enumProc;
    long sigAcc;
    long TaskbarWindowsSignature() {
        if (enumProc == null) enumProc = (h, l) => {
            if (!Native.IsWindowVisible(h)) return true;
            long ex = (long)Native.GetWindowLongPtr(h, -20);
            if ((ex & 0x80) != 0) return true;                                                   // tool window
            if ((ex & 0x40000) == 0 && Native.GetWindow(h, 4) != IntPtr.Zero) return true;       // owned, not WS_EX_APPWINDOW
            int cloaked; if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
            sigAcc = sigAcc * 31 + h.ToInt64(); return true;
        };
        sigAcc = 17; Native.EnumWindows(enumProc, IntPtr.Zero); return sigAcc;
    }

    void UpdateLayout() {
        if (layoutBusy || !shown) return;   // nothing to place while hidden
        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
        Native.RECT tr; Native.GetWindowRect(tray, out tr);
        if (tray != lastTray || tr.L != lastTrayRect.L || tr.T != lastTrayRect.T || tr.R != lastTrayRect.R || tr.B != lastTrayRect.B) { lastTray = tray; lastTrayRect = tr; MarkLayoutDirty(); }
        long sig = TaskbarWindowsSignature();
        if (sig != lastWinSig) { lastWinSig = sig; MarkLayoutDirty(); }
        var now = DateTime.Now;
        if (now < layoutDue && now < layoutFollowUp) return;
        if (now >= layoutFollowUp) layoutFollowUp = DateTime.MaxValue;
        layoutDue = now.AddSeconds(30);   // slow fallback check
        layoutBusy = true;
        Task.Run(() => ComputeAreas()).ContinueWith(t => {
            layoutBusy = false;
            if (t.Status != TaskStatus.RanToCompletion || t.Result == null) return;
            if (L != null) L.Area = t.Result[0]; appsArea = t.Result[1];
            try { if (L != null && L.Form.IsHandleCreated) L.Form.BeginInvoke(new Action(ApplyBarBounds)); } catch { }
        });
    }

    // One frame holds the apps and the widgets: [ apps | widgets ].
    // [0] = where the widgets go (right after the last app icon), [1] = the apps themselves (left..right of the icons)
    // TaskbarFrame = the box that holds Start, Search and all app buttons (6 px padding each side).
    // Found once and cached: later polls read one property instead of searching the tree (which is costly for
    // SilkBar and for Explorer, and also contains SilkBar's own windows).
    WA.AutomationElement frameEl; IntPtr frameElTray = IntPtr.Zero;

    Rectangle[] ComputeAreas() {
        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero) return null;
        Native.RECT tr; Native.GetWindowRect(tray, out tr);
        int appL = -1, appR = -1, trayL = tr.R - 280;
        IntPtr tn = Native.FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);   // plain Win32, no UI Automation
        Native.RECT nr; if (tn != IntPtr.Zero && Native.GetWindowRect(tn, out nr) && nr.R - nr.L > 20) trayL = nr.L;
        for (int attempt = 0; attempt < 2 && appL < 0; attempt++) {
            try {
                if (frameEl == null || frameElTray != tray) {
                    frameEl = WA.AutomationElement.FromHandle(tray).FindFirst(WA.TreeScope.Descendants,
                        new WA.PropertyCondition(WA.AutomationElement.AutomationIdProperty, "TaskbarFrame"));
                    frameElTray = tray;
                    if (frameEl == null) break;
                }
                var r = frameEl.Current.BoundingRectangle;
                if (!r.IsEmpty && r.Width > 20) { appL = (int)r.Left + 6; appR = (int)r.Right - 6; }
                else frameEl = null;   // stale element (Explorer rebuilt its XAML): look it up again
            } catch { frameEl = null; }
        }
        if (appL < 0) return null;   // keep the last good position rather than guessing
        int y = tr.T + 3, h = Math.Max(30, tr.B - tr.T - 6);
        int wl = appR + 12;   // divider sits in this gap
        return new[] { new Rectangle(wl, y, Math.Max(0, trayL - 24 - wl), h), new Rectangle(appL, y, appR - appL, h) };
    }

    Rectangle appsArea = Rectangle.Empty;
    FrameWindow frame;

    int lastPostedW = -1;
    void ApplyBarBounds() {
        if (L == null || L.Area.IsEmpty || !L.Ready) return;
        // tell the page its room only when it changed (each message wakes the renderer)
        if (L.Area.Width != lastPostedW) { lastPostedW = L.Area.Width; Post(L.Web, new Dictionary<string, object> { { "type", "layout" }, { "w", L.Area.Width } }); }
        int w = Math.Max(10, L.Content > 0 ? Math.Min(L.Area.Width, L.Content + 2) : L.Area.Width);
        var want = new Rectangle(L.Area.Left, L.Area.Top, w, L.Area.Height);
        if (L.Form.Bounds != want) L.Form.Bounds = want;
        if (appsArea.IsEmpty) return;
        // the shared frame: from just left of the Start button to just right of the last widget
        if (frame == null || frame.IsDisposed) { frame = new FrameWindow(); frame.Show(); }
        int fl = appsArea.Left - 8, fr = want.Right + 6;
        frame.Render(new Rectangle(fl, want.Top, fr - fl, want.Height), (appsArea.Right + 6) - fl);
    }

    void KeepOnTop() {
        if (rebuilding) return;
        // after an Explorer crash the bar is rebuilt; if that failed (taskbar not ready yet), try again every 5 s
        if (L == null) { if (Env != null && (DateTime.Now - lastRebuild).TotalSeconds > 5) { lastRebuild = DateTime.Now; RebuildBars(); } return; }
        foreach (var b in Bars()) if (b.Ready && (b.Form.IsDisposed || !b.Form.IsHandleCreated)) { RebuildBars(); return; }
        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && tray != ownerTray) {   // owned windows always stay above their owner (the taskbar)
            foreach (var b in Bars()) Native.SetWindowLongPtr(b.Form.Handle, -8, tray);
            ownerTray = tray;
        }
        // hide only when the full-screen state lasts ~1.5 s (3 ticks), so short pop-ups never make the bar blink
        if (barWanted && ShouldShow()) hideTicks = 0; else hideTicks++;
        bool show = hideTicks < 3;
        if (show != shown) {
            shown = show;
            foreach (var b in Bars()) { if (show) b.Form.Show(); else b.Form.Hide(); }
            if (frame != null && !frame.IsDisposed) { if (show) frame.Show(); else frame.Hide(); }
            // no renderer suspend/resume here: a fast Alt+Tab could leave the widgets asleep while the apps came back.
            // Hidden windows cost nothing anyway; only polling (music, layout) pauses while hidden.
            if (show) { MarkLayoutDirty(); var mt = MediaTick(); } else { if (Panel.Visible && !Panel.ContainsFocus) HidePanel(); }
        }
        // while hidden (game / full-screen video) check 10x per second, so the widgets return together with the apps after Alt+Tab
        int want = show ? 400 : 100; if (fastTimer.Interval != want) fastTimer.Interval = want;
        if (!show || tray == IntPtr.Zero) return;
        // The bars are owned by the taskbar, so Windows keeps them above it by itself.
        // The frame must sit directly UNDER the taskbar; fix the z-order only when something moved in between.
        if (frame != null && !frame.IsDisposed && frame.IsHandleCreated && Native.GetWindow(tray, 2 /*GW_HWNDNEXT*/) != frame.Handle)
            Native.SetWindowPos(frame.Handle, tray, 0, 0, 0, 0, Native.SWP_NOACTIVATE | 0x1 | 0x2 | 0x10);
    }

    bool shown = true;
    DateTime lastRebuild = DateTime.MinValue;

    // While a game or video is full screen the bars are hidden: suspend their renderers and stop polling.
    async void SuspendWebViews() {
        foreach (var b in Bars()) {
            try { if (b.Form.IsHandleCreated && !b.Web.IsDisposed && !b.Form.IsDisposed && b.Web.CoreWebView2 != null) { b.Web.Visible = false; await b.Web.CoreWebView2.TrySuspendAsync(); } } catch (Exception ex) { Log("suspend: " + ex.Message); }
        }
    }
    void ResumeWebViews() {
        foreach (var b in Bars()) {
            try { if (b.Form.IsHandleCreated && !b.Web.IsDisposed && !b.Form.IsDisposed && b.Web.CoreWebView2 != null) { b.Web.CoreWebView2.Resume(); b.Web.Visible = true; } } catch (Exception ex) { Log("resume: " + ex.Message); }
        }
        var t = MediaTick();   // catch up on what changed while hidden
    }

    bool IsOurs(IntPtr h) { if (h == Panel.Handle) return true; foreach (var b in Bars()) if (b.Form.IsHandleCreated && b.Form.Handle == h) return true; return false; }

    int hideTicks = 0;
    readonly Dictionary<uint, string> procNames = new Dictionary<uint, string>();
    // Windows' own pop-ups (Start, Search, Alt+Tab, notifications, Task View) cover the screen but are not full-screen apps
    static readonly HashSet<string> ShellProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "explorer", "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost", "ShellHost", "TextInputHost", "LockApp", "SilkBar", "SilkCorner" };

    string ProcOf(IntPtr h) {
        uint pid; Native.GetWindowThreadProcessId(h, out pid);
        string n; if (procNames.TryGetValue(pid, out n)) return n;
        try { n = Process.GetProcessById((int)pid).ProcessName; } catch { n = ""; }
        if (procNames.Count > 200) procNames.Clear();
        procNames[pid] = n; return n;
    }

    bool ShouldShow() {
        IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !Native.IsWindowVisible(tray)) return false;
        IntPtr fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero || IsOurs(fg) || ShellProcs.Contains(ProcOf(fg))) return true;
        int st; if (Native.SHQueryUserNotificationState(out st) == 0 && (st == 2 || st == 3 || st == 4)) return false; // full-screen app, game, presentation
        {
            var sb = new StringBuilder(64); Native.GetClassName(fg, sb, 64); string cls = sb.ToString();
            if (cls != "Progman" && cls != "WorkerW" && cls != "Shell_TrayWnd") {
                Native.RECT r; var scr = Screen.PrimaryScreen.Bounds;
                if (Native.GetWindowRect(fg, out r) && r.L <= scr.Left && r.T <= scr.Top && r.R >= scr.Right && r.B >= scr.Bottom) return false;
            }
        }
        return true;
    }

    // ---------------- Gmail (Atom feed with the WebView2 sign-in) ----------------
    bool gmailBusy = false;
    async Task FetchGmail() {
        var web = L != null ? L.Web : null;
        if (gmailBusy || web == null || web.CoreWebView2 == null) return;
        gmailBusy = true;
        try {
            var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync("https://mail.google.com/mail/u/0/feed/atom");
            if (cookies.Count == 0) { Broadcast("gmail", new Dictionary<string, object> { { "type", "gmail" }, { "state", "login" }, { "hint", GmailAccount() } }); return; }
            var sb = new StringBuilder();
            foreach (var c in cookies) { if (sb.Length > 0) sb.Append("; "); sb.Append(c.Name).Append('=').Append(c.Value); }
            string cookieHeader = sb.ToString();
            string xml = await Task.Run(() => HttpGet("https://mail.google.com/mail/u/0/feed/atom", cookieHeader));
            if (xml == null) { Broadcast("gmail", new Dictionary<string, object> { { "type", "gmail" }, { "state", "login" }, { "hint", GmailAccount() } }); return; }
            Broadcast("gmail", ParseAtom(xml));
        } catch (Exception ex) {
            Log("Gmail: " + ex.Message);
            Broadcast("gmail", new Dictionary<string, object> { { "type", "gmail" }, { "state", "error" } });
        } finally { gmailBusy = false; }
    }

    static string HttpGet(string url, string cookie) {
        try {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Headers[HttpRequestHeader.Cookie] = cookie; req.UserAgent = UA; req.AllowAutoRedirect = false; req.Timeout = 20000;
            using (var resp = (HttpWebResponse)req.GetResponse()) {
                if ((int)resp.StatusCode != 200) return null;
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
            }
        } catch (WebException ex) { Log("HttpGet: " + ex.Message); return null; }
    }

    static Dictionary<string, object> ParseAtom(string xml) {
        var doc = new XmlDocument(); doc.LoadXml(xml);
        var ns = new XmlNamespaceManager(doc.NameTable); ns.AddNamespace("a", doc.DocumentElement.NamespaceURI);
        Func<XmlNode, string, string> T = (n, p) => { var x = n.SelectSingleNode(p, ns); return x == null ? "" : x.InnerText; };
        string title = T(doc.DocumentElement, "a:title");
        int count; int.TryParse(T(doc.DocumentElement, "a:fullcount"), out count);
        var items = new List<object>();
        foreach (XmlNode e in doc.DocumentElement.SelectNodes("a:entry", ns)) {
            var link = e.SelectSingleNode("a:link", ns);
            items.Add(new Dictionary<string, object> {
                { "subject", T(e, "a:title") }, { "summary", T(e, "a:summary") },
                { "from", T(e, "a:author/a:name") }, { "email", T(e, "a:author/a:email") },
                { "time", T(e, "a:issued") != "" ? T(e, "a:issued") : T(e, "a:modified") },
                { "link", link != null && link.Attributes["href"] != null ? link.Attributes["href"].Value : "" } });
        }
        string account = title.Contains(" for ") ? title.Substring(title.LastIndexOf(" for ") + 5) : "";
        return new Dictionary<string, object> { { "type", "gmail" }, { "state", "ok" }, { "account", account }, { "count", count }, { "items", items }, { "at", DateTime.Now.ToString("HH:mm") } };
    }

    // ---------------- music (Windows media session; Spotify first) ----------------
    GlobalSystemMediaTransportControlsSessionManager mediaMgr;
    GlobalSystemMediaTransportControlsSession mediaSession;
    string lastTrackKey = null, lastArt = null; int mediaTick = 0; bool mediaBusy = false;

    static Task<R> W<R>(IAsyncOperation<R> op) {
        var tcs = new TaskCompletionSource<R>();
        op.Completed = (o, st) => { if (st == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults()); else tcs.TrySetException(new Exception("winrt " + st)); };
        return tcs.Task;
    }

    string lastMediaSig = null;
    async Task MediaTick() {
        if (mediaBusy) return;
        if (!shown && !Panel.Visible) return;   // nothing on screen to update (e.g. a game is full screen)
        mediaBusy = true;
        try {
            if (mediaMgr == null) mediaMgr = await W(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            GlobalSystemMediaTransportControlsSession pick = null;
            foreach (var s in mediaMgr.GetSessions()) if ((s.SourceAppUserModelId ?? "").IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0) pick = s;
            if (pick == null) pick = mediaMgr.GetCurrentSession();
            mediaSession = pick;
            if (pick == null) { if (lastTrackKey != "") { lastTrackKey = ""; Broadcast("media", new Dictionary<string, object> { { "type", "media" }, { "state", "none" } }); } return; }
            var info = pick.GetPlaybackInfo();
            var tl = pick.GetTimelineProperties();
            string title = "", artist = "";
            {
                var p = await W(pick.TryGetMediaPropertiesAsync());
                title = p.Title ?? ""; artist = p.Artist ?? "";
                string key = pick.SourceAppUserModelId + "|" + title + "|" + artist;
                if (key != lastTrackKey) {
                    lastTrackKey = key; lastArt = null;
                    if (p.Thumbnail != null) {
                        try {
                            var st = await W(p.Thumbnail.OpenReadAsync());
                            var rd = new DataReader(st.GetInputStreamAt(0));
                            uint n = await W(rd.LoadAsync((uint)st.Size)); var buf = new byte[n]; rd.ReadBytes(buf);
                            lastArt = "data:" + (string.IsNullOrEmpty(st.ContentType) ? "image/jpeg" : st.ContentType) + ";base64," + Convert.ToBase64String(buf);
                        } catch (Exception ex) { Log("art: " + ex.Message); }
                    }
                }
            }
            string app = pick.SourceAppUserModelId ?? "";
            if (app.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0) app = "Spotify";
            else if (app.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0) app = "Chrome";
            string state = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? "playing" : "paused";
            var msg = new Dictionary<string, object> {
                { "type", "media" }, { "state", state },
                { "title", title }, { "artist", artist }, { "app", app }, { "art", lastArt ?? "" },
                { "pos", tl.Position.TotalSeconds }, { "dur", (tl.EndTime - tl.StartTime).TotalSeconds },
                { "age", (DateTimeOffset.Now - tl.LastUpdatedTime).TotalSeconds } };
            // the bar only shows song, artist, cover and play state: redraw it only when one of those changed
            string sig = app + "|" + title + "|" + artist + "|" + state + "|" + (lastArt == null ? 0 : lastArt.Length);
            if (sig != lastMediaSig) { lastMediaSig = sig; Broadcast("media", msg); }
            else { cache["media"] = msg; if (Panel.Visible && !panelExternal && panelRoute == "music") Post(PanelWeb, msg); }   // progress for the open music panel
        } catch (Exception ex) { Log("media: " + ex.Message); }
        finally { mediaBusy = false; }
    }

    async void MediaCommand(string action) {
        var s = mediaSession; if (s == null) return;
        try {
            if (action == "playpause") await W(s.TryTogglePlayPauseAsync());
            else if (action == "next") await W(s.TrySkipNextAsync());
            else if (action == "prev") await W(s.TrySkipPreviousAsync());
            mediaTick = 0; lastTrackKey = lastTrackKey == null ? null : lastTrackKey + "?";
            await Task.Delay(350); await MediaTick();
        } catch (Exception ex) { Log("media cmd: " + ex.Message); }
    }

    // ---------------- disks ----------------
    void DiskTick() {
        var list = new List<object>();
        foreach (var d in DriveInfo.GetDrives()) {
            try {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                list.Add(new Dictionary<string, object> { { "name", d.Name.TrimEnd('\\') }, { "label", d.VolumeLabel ?? "" }, { "total", d.TotalSize }, { "free", d.AvailableFreeSpace } });
            } catch { }
        }
        Broadcast("disk", new Dictionary<string, object> { { "type", "disk" }, { "drives", list } });
    }
}

static class Program {
    [STAThread]
    static void Main() {
        bool created;
        using (var mutex = new Mutex(true, "Local\\SilkBar.Single", out created)) {
            if (!created) return;
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            App.I = new App();
            Application.ThreadException += (s, e) => App.Log("UI: " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => App.Log("Fatal: " + e.ExceptionObject);
            App.I.Start();
            Application.Run(new ApplicationContext());   // bars can be rebuilt after an Explorer restart, so no main form
        }
    }
}
}
