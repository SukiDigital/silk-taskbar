// SilkCorner: an invisible strip at the far right of the taskbar. Click it to show the desktop, like classic Windows.
using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class N {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int s);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}

class Corner : Form {
    public IntPtr Owner_ = IntPtr.Zero;
    public Corner() {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        TopMost = true; BackColor = Color.Black; Opacity = 0.01; Bounds = new Rectangle(-100, -100, 12, 80); Text = "SilkCorner";
    }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000; return cp; } }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        try { var t = Type.GetTypeFromProgID("Shell.Application"); object sh = Activator.CreateInstance(t); t.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, sh, null); Marshal.ReleaseComObject(sh); } catch { }
    }
}

static class Program {
    static Corner c;
    [STAThread]
    static void Main() {
        bool created;
        using (var m = new Mutex(true, "Local\\SilkCorner.Single", out created)) {
            if (!created) return;
            try { N.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            Application.EnableVisualStyles();
            var timer = new System.Windows.Forms.Timer { Interval = 1000 };
            timer.Tick += (s, e) => Tick();
            timer.Start();
            Application.Run(new ApplicationContext());
        }
    }
    static void Tick() {
        IntPtr tray = N.FindWindow("Shell_TrayWnd", null);
        // Explorer restarted: Windows destroyed our taskbar-owned window, make a new one
        if (c == null || c.IsDisposed || (c.Owner_ != IntPtr.Zero && !c.IsHandleCreated)) { if (c != null) { try { c.Dispose(); } catch { } } c = new Corner(); c.Show(); }
        if (tray == IntPtr.Zero || !N.IsWindowVisible(tray) || FullScreen()) { if (c.Visible) c.Hide(); return; }
        if (c.Owner_ != tray) { N.SetWindowLongPtr(c.Handle, -8, tray); c.Owner_ = tray; last = Rectangle.Empty; }   // owned windows stay above the taskbar
        N.RECT tr; N.GetWindowRect(tray, out tr);
        if (!c.Visible) { c.Show(); last = Rectangle.Empty; }
        var want = new Rectangle(tr.R - 12, tr.T, 12, tr.B - tr.T);
        if (want != last) { last = want; N.SetWindowPos(c.Handle, new IntPtr(-1), want.X, want.Y, want.Width, want.Height, 0x10 | 0x40 | 0x200); }   // only when it moved
    }
    static Rectangle last = Rectangle.Empty;
    static bool FullScreen() {
        int st; if (N.SHQueryUserNotificationState(out st) == 0 && (st == 2 || st == 3 || st == 4)) return true;
        IntPtr fg = N.GetForegroundWindow(); if (fg == IntPtr.Zero) return false;
        var sb = new StringBuilder(64); N.GetClassName(fg, sb, 64); string cls = sb.ToString();
        if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
        N.RECT r; var scr = Screen.PrimaryScreen.Bounds;
        return N.GetWindowRect(fg, out r) && r.L <= scr.Left && r.T <= scr.Top && r.R >= scr.Right && r.B >= scr.Bottom;
    }
}

