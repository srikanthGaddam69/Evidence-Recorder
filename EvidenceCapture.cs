using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

class WinItem
{
    public IntPtr H; public string Title;
    public override string ToString() { return Title; }
}

static class Native
{
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int length, flags, showCmd; public POINT minPos, maxPos; public RECT normal;
    }
}

// Minimal Motion-JPEG AVI writer (plays in VLC, Windows Media Player, most editors)
class AviWriter : IDisposable
{
    FileStream fs; BinaryWriter bw; int w, h, fps, frames; long moviBytes; int maxChunk;
    List<int> sizes = new List<int>();
    const int MoviStart = 224; // first chunk position (after 'movi' fourcc)

    public AviWriter(string path, int w, int h, int fps)
    {
        this.w = w; this.h = h; this.fps = fps;
        fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
        bw = new BinaryWriter(fs);
        WriteHeader();
    }
    void Tag(string s) { bw.Write(Encoding.ASCII.GetBytes(s)); }
    void WriteHeader()
    {
        long moviList = 4 + moviBytes;
        long idxBytes = 8 + 16L * frames;
        Tag("RIFF"); bw.Write((int)(4 + 200 + 8 + moviList + idxBytes)); Tag("AVI ");
        Tag("LIST"); bw.Write(192); Tag("hdrl");
        Tag("avih"); bw.Write(56);
        bw.Write(1000000 / fps); bw.Write(0); bw.Write(0); bw.Write(0x10);
        bw.Write(frames); bw.Write(0); bw.Write(1); bw.Write(maxChunk); bw.Write(w); bw.Write(h);
        bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        Tag("LIST"); bw.Write(116); Tag("strl");
        Tag("strh"); bw.Write(56);
        Tag("vids"); Tag("MJPG"); bw.Write(0); bw.Write((short)0); bw.Write((short)0);
        bw.Write(0); bw.Write(1); bw.Write(fps); bw.Write(0); bw.Write(frames);
        bw.Write(maxChunk); bw.Write(-1); bw.Write(0);
        bw.Write((short)0); bw.Write((short)0); bw.Write((short)w); bw.Write((short)h);
        Tag("strf"); bw.Write(40);
        bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24);
        Tag("MJPG"); bw.Write(w * h * 3); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        Tag("LIST"); bw.Write((int)moviList); Tag("movi");
    }
    public void AddFrame(Bitmap bmp)
    {
        byte[] jpg;
        using (var ms = new MemoryStream())
        {
            var enc = Array.Find(ImageCodecInfo.GetImageEncoders(), e => e.MimeType == "image/jpeg");
            var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
            bmp.Save(ms, enc, p);
            jpg = ms.ToArray();
        }
        fs.Seek(MoviStart + moviBytes, SeekOrigin.Begin);
        Tag("00dc"); bw.Write(jpg.Length); bw.Write(jpg);
        int pad = jpg.Length & 1; if (pad == 1) bw.Write((byte)0);
        sizes.Add(jpg.Length);
        moviBytes += 8 + jpg.Length + pad;
        if (jpg.Length > maxChunk) maxChunk = jpg.Length;
        frames++;
    }
    public void Dispose()
    {
        if (fs == null) return;
        fs.Seek(MoviStart + moviBytes, SeekOrigin.Begin);
        Tag("idx1"); bw.Write(16 * frames);
        int off = 4;
        foreach (int s in sizes)
        {
            Tag("00dc"); bw.Write(0x10); bw.Write(off); bw.Write(s);
            off += 8 + s + (s & 1);
        }
        fs.Seek(0, SeekOrigin.Begin); WriteHeader();
        bw.Flush(); fs.Close(); fs = null;
    }
    public int W { get { return w; } }
    public int H { get { return h; } }
}

class MainForm : Form
{
    ComboBox cbWin = new ComboBox();
    RadioButton rbVideo = new RadioButton(), rbShots = new RadioButton();
    NumericUpDown nFps = new NumericUpDown(), nInterval = new NumericUpDown();
    NumericUpDown nH = new NumericUpDown(), nM = new NumericUpDown(), nS = new NumericUpDown();
    CheckBox cbStamp = new CheckBox(), cbHide = new CheckBox();
    int origX, origY; bool moved;
    TextBox tbFolder = new TextBox();
    Button bStart = new Button(), bPause = new Button(), bStop = new Button();
    Label lStatus = new Label();
    Timer timer = new Timer();
    AviWriter avi; IntPtr target; bool paused, running, video;
    Stopwatch sw = new Stopwatch(); TimeSpan limit; int shots; DateTime nextShot;
    Size lastSize = new Size(800, 600);

    [STAThread]
    static void Main() { Native.SetProcessDPIAware(); Application.EnableVisualStyles(); Application.Run(new MainForm()); }

    Label L(string t, int x, int y) { var l = new Label { Text = t, Left = x, Top = y + 3, AutoSize = true }; Controls.Add(l); return l; }
    T Add<T>(T c, int x, int y, int w) where T : Control { c.Left = x; c.Top = y; c.Width = w; Controls.Add(c); return c; }

    public MainForm()
    {
        Text = "Evidence Capture";         ClientSize = new Size(520, 365); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        L("Capture source:", 12, 14);
        Add(cbWin, 110, 12, 300); cbWin.DropDownStyle = ComboBoxStyle.DropDownList;
        var br = Add(new Button { Text = "Refresh" }, 420, 11, 85); br.Click += (s, e) => RefreshWindows();

        rbVideo.Text = "Video (AVI)"; rbVideo.Checked = true; Add(rbVideo, 12, 50, 110);
        L("FPS", 130, 50); Add(nFps, 165, 50, 50); nFps.Minimum = 1; nFps.Maximum = 30; nFps.Value = 5;
        rbShots.Text = "Screenshot every"; Add(rbShots, 12, 80, 120);
        Add(nInterval, 135, 80, 60); nInterval.Minimum = 1; nInterval.Maximum = 86400; nInterval.Value = 30; L("seconds", 200, 80);

        L("Duration (0 = until Stop):", 12, 120);
        Add(nH, 170, 118, 50); nH.Maximum = 99; L("h", 222, 118);
        Add(nM, 240, 118, 50); nM.Maximum = 59; nM.Value = 1; L("m", 292, 118);
        Add(nS, 310, 118, 50); nS.Maximum = 59; L("s", 362, 118);

        cbStamp.Text = "Add timestamp overlay"; cbStamp.Checked = true; Add(cbStamp, 12, 155, 200);
        cbHide.Text = "Hide window off-screen while capturing (keeps it rendering; restored on Stop)"; cbHide.Checked = true; Add(cbHide, 12, 335, 500);
        L("Save folder:", 12, 190);
        Add(tbFolder, 90, 188, 330);
        tbFolder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures");
        var bb = Add(new Button { Text = "Browse" }, 425, 187, 80);
        bb.Click += (s, e) => { var d = new FolderBrowserDialog(); if (d.ShowDialog() == DialogResult.OK) tbFolder.Text = d.SelectedPath; };

        Add(bStart, 12, 235, 160); bStart.Text = "START"; bStart.Height = 36;
        Add(bPause, 182, 235, 160); bPause.Text = "PAUSE"; bPause.Height = 36; bPause.Enabled = false;
        Add(bStop, 352, 235, 150); bStop.Text = "STOP"; bStop.Height = 36; bStop.Enabled = false;
        Add(lStatus, 12, 290, 495); lStatus.Height = 60; lStatus.Text = "Ready. Pick a window and press START. You may minimize it afterwards.";

        bStart.Click += (s, e) => Start();
        bPause.Click += (s, e) => { paused = !paused; if (paused) sw.Stop(); else sw.Start(); bPause.Text = paused ? "RESUME" : "PAUSE"; };
        bStop.Click += (s, e) => Stop("Stopped.");
        timer.Tick += (s, e) => Tick();
        FormClosing += (s, e) => { if (running) Stop("Stopped."); };
        RefreshWindows();
    }

    void RefreshWindows()
    {
        cbWin.Items.Clear();
        cbWin.Items.Add(new WinItem { H = IntPtr.Zero, Title = "[Entire primary screen]" });
        Native.EnumWindows((h, l) =>
        {
            if (h == Handle || !Native.IsWindowVisible(h)) return true;
            int n = Native.GetWindowTextLength(h); if (n == 0) return true;
            var sb = new StringBuilder(n + 1); Native.GetWindowText(h, sb, sb.Capacity);
            cbWin.Items.Add(new WinItem { H = h, Title = sb.ToString() });
            return true;
        }, IntPtr.Zero);
        cbWin.SelectedIndex = cbWin.Items.Count > 1 ? 1 : 0;
    }

    void Start()
    {
        var it = cbWin.SelectedItem as WinItem; if (it == null) return;
        target = it.H; video = rbVideo.Checked;
        try { Directory.CreateDirectory(tbFolder.Text); } catch (Exception ex) { MessageBox.Show(ex.Message); return; }
        limit = new TimeSpan((int)nH.Value, (int)nM.Value, (int)nS.Value);
        shots = 0; paused = false; running = true; avi = null; sw.Reset(); sw.Start();
        nextShot = DateTime.Now;
        if (cbHide.Checked && target != IntPtr.Zero)
        {
            // Minimized windows stop rendering; moving the window off-screen keeps it live for capture.
            if (Native.IsIconic(target)) Native.ShowWindow(target, 4);
            Native.RECT r; Native.GetWindowRect(target, out r); origX = r.L; origY = r.T;
            Native.SetWindowPos(target, IntPtr.Zero, -20000, 0, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE|NOZORDER|NOACTIVATE
            moved = true;
        }
        timer.Interval = video ? Math.Max(10, 1000 / (int)nFps.Value) : 250;
        timer.Start();
        bStart.Enabled = false; bPause.Enabled = true; bStop.Enabled = true; bPause.Text = "PAUSE";
    }

    void Stop(string msg)
    {
        timer.Stop(); running = false; sw.Stop();
        if (avi != null) { avi.Dispose(); avi = null; }
        if (moved) { Native.SetWindowPos(target, IntPtr.Zero, origX, origY, 0, 0, 0x0001 | 0x0004 | 0x0010); moved = false; }
        bStart.Enabled = true; bPause.Enabled = false; bStop.Enabled = false;
        lStatus.Text = msg + " Saved to: " + tbFolder.Text;
    }

    Bitmap Grab()
    {
        if (target == IntPtr.Zero)
        {
            var b = Screen.PrimaryScreen.Bounds;
            var bmp = new Bitmap(b.Width, b.Height);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(b.Location, Point.Empty, b.Size);
            return bmp;
        }
        int w, h;
        if (Native.IsIconic(target))
        {
            var wp = new Native.WINDOWPLACEMENT(); wp.length = Marshal.SizeOf(wp);
            Native.GetWindowPlacement(target, ref wp);
            w = wp.normal.R - wp.normal.L; h = wp.normal.B - wp.normal.T;
        }
        else
        {
            Native.RECT r; Native.GetWindowRect(target, out r); w = r.R - r.L; h = r.B - r.T;
        }
        if (w < 16 || h < 16) { w = lastSize.Width; h = lastSize.Height; }
        lastSize = new Size(w, h);
        var bm = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bm))
        {
            IntPtr dc = g.GetHdc();
            Native.PrintWindow(target, dc, 2); // PW_RENDERFULLCONTENT
            g.ReleaseHdc(dc);
        }
        return bm;
    }

    void Stamp(Bitmap bmp)
    {
        using (var g = Graphics.FromImage(bmp))
        using (var f = new Font("Consolas", Math.Max(10, bmp.Height / 50f), FontStyle.Bold))
        {
            string t = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var sz = g.MeasureString(t, f);
            g.FillRectangle(Brushes.Black, 4, 4, sz.Width, sz.Height);
            g.DrawString(t, f, Brushes.Yellow, 4, 4);
        }
    }

    void Tick()
    {
        if (!running || paused) return;
        var el = sw.Elapsed;
        if (limit > TimeSpan.Zero && el >= limit) { Stop("Duration reached."); return; }
        string rem = limit > TimeSpan.Zero ? "   Remaining: " + (limit - el).ToString(@"hh\:mm\:ss") : "";
        try
        {
            if (video)
            {
                using (var bmp = Grab())
                {
                    if (cbStamp.Checked) Stamp(bmp);
                    if (avi == null)
                        avi = new AviWriter(Path.Combine(tbFolder.Text, "Recording_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".avi"),
                            bmp.Width & ~1, bmp.Height & ~1, (int)nFps.Value);
                    using (var fit = new Bitmap(avi.W, avi.H))
                    {
                        using (var g = Graphics.FromImage(fit)) { g.InterpolationMode = InterpolationMode.Bilinear; g.DrawImage(bmp, 0, 0, avi.W, avi.H); }
                        avi.AddFrame(fit);
                    }
                }
                lStatus.Text = "Recording: " + el.ToString(@"hh\:mm\:ss") + rem;
            }
            else
            {
                if (DateTime.Now >= nextShot)
                {
                    using (var bmp = Grab())
                    {
                        if (cbStamp.Checked) Stamp(bmp);
                        bmp.Save(Path.Combine(tbFolder.Text, "Evidence_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".png"), ImageFormat.Png);
                    }
                    shots++; nextShot = DateTime.Now.AddSeconds((double)nInterval.Value);
                }
                lStatus.Text = "Capturing: " + el.ToString(@"hh\:mm\:ss") + "   Screenshots: " + shots + rem;
            }
        }
        catch (Exception ex) { Stop("Error: " + ex.Message); }
    }
}
