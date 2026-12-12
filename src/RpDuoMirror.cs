using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace RpDuoMirror
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                Log.Write("UI exception: " + e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log.Write("fatal: " + e.ExceptionObject);
            };
            Application.Run(new MainForm(args));
        }
    }

    // 便携优先：程序目录可写就用程序目录（config.ini / app.log 全在程序旁边），
    // 只读介质（U 盘只读、Program Files）才退回 %APPDATA%。
    internal static class Paths
    {
        private static string _dataDir;

        public static string AppDir
        {
            get
            {
                try { return Path.GetDirectoryName(Application.ExecutablePath) ?? ""; }
                catch { return ""; }
            }
        }

        public static string DataDir
        {
            get
            {
                if (_dataDir != null) return _dataDir;
                string app = AppDir;
                try
                {
                    string probe = Path.Combine(app, ".rpduo_write_test");
                    File.WriteAllText(probe, "1");
                    File.Delete(probe);
                    _dataDir = app;
                }
                catch
                {
                    string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RpDuoMirror");
                    try { Directory.CreateDirectory(d); } catch { }
                    _dataDir = d;
                }
                return _dataDir;
            }
        }
    }

    internal static class Log
    {
        private static readonly object Gate = new object();
        public static string LogPath
        {
            get
            {
                string dir = Paths.DataDir;
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "app.log");
            }
        }
        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    internal sealed class Config
    {
        public int DisplayId = 0;
        public bool Audio = false;
        public int X = int.MinValue, Y = int.MinValue, W = 1320, H = 820;
        public string ScrcpyPath = "";
        public string AdbPath = "";

        private static string FilePath
        {
            get
            {
                string dir = Paths.DataDir;
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "config.ini");
            }
        }

        public static Config Load()
        {
            Config c = new Config();
            try
            {
                if (!File.Exists(FilePath)) return c;
                foreach (string raw in File.ReadAllLines(FilePath))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    try
                    {
                        if (k == "display") c.DisplayId = int.Parse(v);
                        else if (k == "audio") c.Audio = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
                        else if (k == "x") c.X = int.Parse(v);
                        else if (k == "y") c.Y = int.Parse(v);
                        else if (k == "w") c.W = int.Parse(v);
                        else if (k == "h") c.H = int.Parse(v);
                        else if (k == "scrcpy") c.ScrcpyPath = v;
                        else if (k == "adb") c.AdbPath = v;
                    }
                    catch { }
                }
            }
            catch { }
            return c;
        }

        public void Save(int x, int y, int w, int h)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# RP Duo Mirror settings");
                sb.AppendLine("display=" + DisplayId);
                sb.AppendLine("audio=" + (Audio ? "1" : "0"));
                sb.AppendLine("x=" + x);
                sb.AppendLine("y=" + y);
                sb.AppendLine("w=" + w);
                sb.AppendLine("h=" + h);
                if (!string.IsNullOrEmpty(ScrcpyPath)) sb.AppendLine("scrcpy=" + ScrcpyPath);
                if (!string.IsNullOrEmpty(AdbPath)) sb.AppendLine("adb=" + AdbPath);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    internal sealed partial class MainForm : Form
    {
        // ---------------------------------------------------------------- win32
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DWM_THUMBNAIL_PROPERTIES
        {
            public int dwFlags;
            public RECT rcDestination;
            public RECT rcSource;
            public byte opacity;
            [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
            [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
        [DllImport("dwmapi.dll")]
        private static extern int DwmUnregisterThumbnail(IntPtr thumb);
        [DllImport("dwmapi.dll")]
        private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("shell32.dll")]
        private static extern void DragAcceptFiles(IntPtr hwnd, bool accept);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder file, uint cch);
        [DllImport("shell32.dll")]
        private static extern void DragFinish(IntPtr hDrop);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr val);

        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TOOLWINDOW = 0x00000080L;
        private const long WS_EX_APPWINDOW = 0x00040000L;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private const int WM_NCHITTEST = 0x0084;
        private const int WM_DROPFILES = 0x0233;
        private const int HTCLIENT = 1, HTCAPTION = 2;
        private const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

        private const int DWM_TNP_RECTDESTINATION = 0x1;
        private const int DWM_TNP_VISIBLE = 0x8;
        private const int DWM_TNP_SOURCECLIENTAREAONLY = 0x10;

        // ---------------------------------------------------------------- state
        // 两路 scrcpy：主屏(display 0) + 副屏(display 2)，各一个隐藏进程、一个 DWM 缩略图
        private sealed class ScreenState
        {
            public int DisplayId;
            public int Port = 27183;
            public string Title;
            public string Label;
            public Process Proc;
            public IntPtr Hwnd = IntPtr.Zero;
            public IntPtr Thumb = IntPtr.Zero;
            public int VideoW, VideoH;
            public bool Retried;
            public Rectangle Rect;      // 窗口内分配到的画面区（含黑边）
            public Rectangle Caption;   // 画面上方的标题带
            public Rectangle FitRect;   // 实际画面矩形
            public int Dbg;
            public bool Hooked { get { return Hwnd != IntPtr.Zero && Thumb != IntPtr.Zero; } }
        }

        private const string EmbedPrefix = "RPDUOMIRROR_";
        private readonly ScreenState _main = new ScreenState { DisplayId = 0, Port = 27183, Title = "RPDUOMIRROR_MAIN_SURFACE", Label = "主屏" };
        private readonly ScreenState _sub = new ScreenState { DisplayId = 2, Port = 27184, Title = "RPDUOMIRROR_SUB_SURFACE", Label = "副屏" };

        private readonly Config _cfg;
        private string _adbPath;
        private string _scrcpyPath;

        // 输入转发：常驻一条 adb shell 管道，比每次起进程快一个数量级
        private Process _inputShell;
        private bool _pointerDown;
        private Point _pointerStart;
        private Point _pointerNow;
        private ScreenState _pointerScreen;
        private ScreenState _inputScreen;   // 键盘输入落到哪块屏（最后一次点过的那块）
        private DateTime _pointerTime;

        private volatile bool _stopping;

        private string _serial;
        private string _deviceLabel = "";

        private bool _detecting;
        private bool _installing;
        private string _installName = "";

        private bool _dragActive;
        private string _dragText = "";

        private string _status = "正在启动…";
        private StatusKind _statusKind = StatusKind.Info;
        private string _lastResult = "";

        private readonly List<Button> _buttons = new List<Button>();
        private Rectangle _mirrorRect;
        private Rectangle _headerRect;
        private Rectangle _footerRect;

        // 机身参考图（Retroid Pocket Duo 正面图）与其上两块屏幕的像素矩形。
        // 比例来自真机：上屏 5.5" 1920x1080 16:9 = 121.8x68.5mm，下屏 4.5" 1280x960 4:3 = 91.4x68.6mm，
        // 两屏等高、下屏更窄，屏间距约 26mm，机身宽 162mm。
        private const int BodyW = 829;
        private const int BodyH = 919;
        private static readonly Rectangle BodyTopSrc = new Rectangle(109, 49, 610, 342);
        private static readonly Rectangle BodyBottomSrc = new Rectangle(184, 520, 461, 342);
        // M3 矢量机身的外框（829x919 参考坐标里的一块）：上屏 610 宽 + 边框 18 + 左右各 22
        private static readonly Rectangle M3Shell = new Rectangle(78, 18, 672, 877);
        // 当前用来铺满 stage 的那块参考区域：有照片时是整张 829x919，否则只取机身外框
        private Rectangle _viewRect = new Rectangle(0, 0, BodyW, BodyH);
        private float _bodyScale = 1f;
        private Image _body;
        private Rectangle _bodyRect;
        private Rectangle _captionRect;
        private string _lastLayout;

        private float _s = 1f;
        private int _headerH = 46;
        private int _footerH = 34;
        private int _pad = 10;

        private Font _fontTitle, _fontUi, _fontSmall, _fontHint;
        private Font _fontM3Label, _fontM3Brand;
        private readonly System.Windows.Forms.Timer _waitTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _pollTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _animTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _thumbTimer = new System.Windows.Forms.Timer();

        private int _animPhase;

        private readonly string _startupInstall;

        // ---------------------------------------------------------------- theme
        private static readonly Color Bg = Color.FromArgb(0x0B, 0x0E, 0x13);
        private static readonly Color HeaderBg = Color.FromArgb(0x12, 0x16, 0x1E);
        private static readonly Color FooterBg = Color.FromArgb(0x0E, 0x12, 0x18);
        private static readonly Color Border = Color.FromArgb(0x22, 0x2A, 0x36);
        private static readonly Color TextColor = Color.FromArgb(0xE6, 0xED, 0xF3);
        private static readonly Color Muted = Color.FromArgb(0x8B, 0x98, 0xA8);
        private static readonly Color Accent = Color.FromArgb(0x5B, 0x8C, 0xFF);
        private static readonly Color AccentDim = Color.FromArgb(0x24, 0x30, 0x4A);
        private static readonly Color OkColor = Color.FromArgb(0x3F, 0xB9, 0x50);
        private static readonly Color ErrColor = Color.FromArgb(0xF8, 0x51, 0x49);
        private static readonly Color BtnHover = Color.FromArgb(0x1B, 0x22, 0x30);

        private enum StatusKind { Info, Ok, Err }

        private sealed class Button
        {
            public string Id;
            public string Label;
            public Rectangle Rect;
            public bool Active;
            public bool Accent;
        }

        // ---------------------------------------------------------------- ctor
        public MainForm(string[] args)
        {
            _cfg = Config.Load();
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "--install" && i + 1 < args.Length) _startupInstall = args[i + 1];
                }
            }

            Text = "RP Duo Mirror";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            AutoScaleDimensions = new SizeF(96f, 96f);
            BackColor = Bg;
            KeyPreview = true;
            MinimumSize = new Size(680, 820);
            AllowDrop = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            Rectangle bounds = new Rectangle(_cfg.X, _cfg.Y, _cfg.W, _cfg.H);
            if (_cfg.X == int.MinValue)
            {
                // 双屏上下排列需要较高的窗口：默认 940x1240（96dpi 逻辑像素），
                // 但小屏幕上要收进来，否则副屏会被挤到屏幕外
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                int w = Math.Min(940, (int)(wa.Width * 0.92));
                int h = Math.Min(1240, (int)(wa.Height * 0.92));
                bounds = new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
            }
            bool visible = false;
            foreach (Screen sc in Screen.AllScreens)
            {
                Rectangle inter = Rectangle.Intersect(sc.WorkingArea, bounds);
                if (inter.Width > 200 && inter.Height > 150) visible = true;
            }
            if (!visible)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                bounds = new Rectangle(wa.Left + (wa.Width - 940) / 2, wa.Top + (wa.Height - 1240) / 2, 940, 1240);
            }
            Bounds = bounds;

            _waitTimer.Interval = 150;
            _waitTimer.Tick += OnWaitTick;
            _pollTimer.Interval = 3000;
            _pollTimer.Tick += OnPollTick;
            _animTimer.Interval = 90;
            _animTimer.Tick += delegate { if (_installing) { _animPhase = (_animPhase + 1) % 100; Invalidate(_footerRect); } };
            _thumbTimer.Interval = 250;
            _thumbTimer.Tick += delegate { UpdateThumbs(); };

            DragEnter += OnFormDragEnter;
            DragOver += OnFormDragOver;
            DragLeave += delegate { _dragActive = false; Invalidate(); };
            DragDrop += OnFormDragDrop;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            DragAcceptFiles(Handle, true); // WM_DROPFILES 兜底通道，OLE 失效时也能接住拖入
            using (Graphics g = CreateGraphics()) _s = Math.Max(1f, g.DpiX / 96f);
            if (_s <= 1.01f) _s = 1f;

            _headerH = (int)(46 * _s);
            _footerH = (int)(34 * _s);
            _pad = (int)(10 * _s);

            // 首次运行（没有保存过位置）时按当前 DPI 给一个合适的大小并居中
            if (_cfg.X == int.MinValue)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                int w = (int)(900 * _s);
                int h = (int)(1230 * _s);
                if (w > wa.Width - 80) w = wa.Width - 80;
                if (h > wa.Height - 80) h = wa.Height - 80;
                MinimumSize = new Size((int)(680 * _s), (int)(900 * _s));
                Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
            }

            _fontTitle = MakeFont("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            _fontUi = MakeFont("Microsoft YaHei UI", 9f, FontStyle.Regular);
            _fontSmall = MakeFont("Microsoft YaHei UI", 8.25f, FontStyle.Regular);
            _fontHint = MakeFont("Microsoft YaHei UI", 9f, FontStyle.Bold);
            // 机身里的字号按参考坐标像素给，绘制时由缩放矩阵统一放大
            _fontM3Label = MakeFontPx("Segoe UI Semibold", 17f, FontStyle.Bold);
            _fontM3Brand = MakeFontPx("Segoe UI", 17f, FontStyle.Regular);

            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }

            LoadBody();
        }

        // 机身图放在 device\duo-body.png；换了也可以，只要保持 829x919 的比例并更新下面的屏幕矩形
        private void LoadBody()
        {
            string[] names = { "duo-body.png", "body.png" };
            foreach (string name in names)
            {
                string p = Path.Combine(Paths.AppDir, "device", name);
                if (!File.Exists(p)) continue;
                try
                {
                    using (FileStream fs = File.OpenRead(p))
                    using (Image tmp = Image.FromStream(fs))
                    {
                        _body = new Bitmap(tmp);
                    }
                    Log.Write("body: " + p + " " + _body.Width + "x" + _body.Height);
                    return;
                }
                catch (Exception ex) { Log.Write("body load failed: " + ex.Message); }
            }
            Log.Write("body: 未找到 device\\duo-body.png，使用内置矢量机身");
        }

        private Font MakeFontPx(string family, float px, FontStyle style)
        {
            try { return new Font(family, px, style, GraphicsUnit.Pixel); }
            catch { return new Font(SystemFonts.MessageBoxFont.FontFamily, px, style, GraphicsUnit.Pixel); }
        }

        private Font MakeFont(string family, float size, FontStyle style)
        {
            try { return new Font(family, size * _s, style, GraphicsUnit.Point); }
            catch { return new Font(SystemFonts.MessageBoxFont.FontFamily, size * _s, style, GraphicsUnit.Point); }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ResolveTools();
            _pollTimer.Start();
            DetectDevice(true);
            if (_startupInstall != null)
            {
                string p = _startupInstall;
                BeginInvoke((MethodInvoker)delegate { InstallApks(new List<string> { p }); });
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _pollTimer.Stop();
            _waitTimer.Stop();
            _animTimer.Stop();
            StopMirror();
            try { _cfg.Save(Left, Top, Width, Height); } catch { }
            base.OnFormClosing(e);
        }

        // ---------------------------------------------------------------- tools
        private void ResolveTools()
        {
            // 便携优先：程序目录自带的 adb（bin\adb.exe）先于系统 adb
            _adbPath = FirstExisting(_cfg.AdbPath,
                Environment.GetEnvironmentVariable("ADB"),
                AppDir("bin\\adb.exe"),
                AppDir("adb.exe"),
                @"C:\Android\platform-tools\adb.exe",
                WhichOnPath("adb.exe"));

            _scrcpyPath = FirstExisting(_cfg.ScrcpyPath,
                Environment.GetEnvironmentVariable("SCRCPY"),
                AppDir("scrcpy\\scrcpy.exe"),
                @"C:\Tools\scrcpy-win64-v5.1\scrcpy.exe",
                WhichOnPath("scrcpy.exe"));

            Log.Write("adb=" + (_adbPath ?? "<none>") + " scrcpy=" + (_scrcpyPath ?? "<none>"));
            if (_adbPath == null || _scrcpyPath == null)
            {
                SetStatus("未找到 " + (_adbPath == null ? "adb" : "scrcpy") + "，请检查安装", StatusKind.Err);
            }
        }

        private static string AppDir(string leaf)
        {
            string d = Path.GetDirectoryName(Application.ExecutablePath);
            return string.IsNullOrEmpty(d) ? null : Path.Combine(d, leaf);
        }

        private static string FirstExisting(params string[] candidates)
        {
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }
            return null;
        }

        private static string WhichOnPath(string exe)
        {
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH");
                if (path == null) return null;
                foreach (string dir in path.Split(';'))
                {
                    if (dir.Trim().Length == 0) continue;
                    try
                    {
                        string full = Path.Combine(dir.Trim(), exe);
                        if (File.Exists(full)) return full;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        // ---------------------------------------------------------------- device
        private void DetectDevice(bool andStart)
        {
            if (_detecting) return;
            _detecting = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                int code;
                string output = RunExe(_adbPath, "devices -l", out code, 12000);
                string serial = null, model = null;
                foreach (string raw in output.Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("List of devices")) continue;
                    string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2) continue;
                    if (parts[1] != "device") continue;
                    serial = parts[0].Trim();
                    int mi = line.IndexOf("model:");
                    if (mi > 0)
                    {
                        model = line.Substring(mi + 6).Trim();
                        int sp = model.IndexOf(' ');
                        if (sp > 0) model = model.Substring(0, sp);
                    }
                    break;
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _detecting = false;
                        bool changed = serial != _serial;
                        _serial = serial;
                        _deviceLabel = serial == null ? "" : (string.IsNullOrEmpty(model) ? serial : model + "  ·  " + serial);
                        if (serial == null)
                        {
                            if (_main.Hwnd == IntPtr.Zero) SetStatus("未检测到设备，请用 USB 连接 RP Duo 并开启 USB 调试", StatusKind.Err);
                            Invalidate();
                            return;
                        }
                        if (changed) { StopInputShell(); }
                        if (andStart || _main.Hwnd == IntPtr.Zero) StartMirror();
                    });
                }
                catch { _detecting = false; }
            });
        }
    }
}
