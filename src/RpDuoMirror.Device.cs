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
    internal sealed partial class MainForm : Form
    {

        private void OnPollTick(object sender, EventArgs e)
        {
            bool alive = _main.Hwnd != IntPtr.Zero && IsWindow(_main.Hwnd);
            if (!alive && !_installing) DetectDevice(true);
        }

        // ---------------------------------------------------------------- mirror
        private void StartMirror()
        {
            if (_scrcpyPath == null || _adbPath == null || _serial == null) return;
            StopMirror();
            KillStaleEmbedded();

            bool okMain = StartSession(_main);
            if (!okMain)
            {
                SetStatus("启动 scrcpy 失败，请检查 scrcpy 目录", StatusKind.Err);
                return;
            }
            StartSession(_sub);

            SetStatus("正在连接 " + _serial + " …", StatusKind.Info);
            _waitTimer.Start();
        }

        private bool StartSession(ScreenState s)
        {
            s.Hwnd = IntPtr.Zero;
            s.Thumb = IntPtr.Zero;
            s.VideoW = 0;
            s.VideoH = 0;
            s.Retried = false;

            StringBuilder args = new StringBuilder();
            args.Append("--display-id=").Append(s.DisplayId);
            args.Append(" --port=").Append(s.Port);
            args.Append(" --window-title=\"").Append(s.Title).Append('"');
            args.Append(" --window-borderless");
            args.Append(" --window-x=-8000 --window-y=-8000");
            if (!_cfg.Audio) args.Append(" --no-audio");
            args.Append(" -s ").Append(_serial);

            ProcessStartInfo psi = new ProcessStartInfo(_scrcpyPath, args.ToString());
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.WorkingDirectory = Path.GetDirectoryName(_scrcpyPath);
            // 让 scrcpy 用我们解析到的 adb（便携包里就是程序自带的那个），
            // 避免它自带的 adb 再起一个 server 抢设备
            psi.EnvironmentVariables["ADB"] = _adbPath;

            try
            {
                Process p = new Process();
                p.StartInfo = psi;
                p.EnableRaisingEvents = true;
                p.OutputDataReceived += OnScrcpyOutput;
                p.ErrorDataReceived += OnScrcpyOutput;
                p.Exited += OnScrcpyExited;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                s.Proc = p;
                Log.Write("started scrcpy display=" + s.DisplayId + " pid=" + p.Id);
            }
            catch (Exception ex)
            {
                Log.Write("start scrcpy failed display=" + s.DisplayId + ": " + ex.Message);
                SetStatus("启动 scrcpy 失败：" + ex.Message, StatusKind.Err);
                return false;
            }
            return true;
        }

        private ScreenState ScreenOf(Process p)
        {
            if (p == null) return null;
            if (_main.Proc != null && ReferenceEquals(_main.Proc, p)) return _main;
            if (_sub.Proc != null && ReferenceEquals(_sub.Proc, p)) return _sub;
            return null;
        }

        private void OnScrcpyOutput(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            ScreenState s = ScreenOf(sender as Process);
            if (s == null) return;
            Log.Write("scrcpy[" + s.Label + "]: " + e.Data);

            if (!s.Retried && e.Data.IndexOf("Connection refused", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // 设备上残留的旧 scrcpy-server 占着本地 socket，清掉后重连一次
                s.Retried = true;
                Log.Write("connection refused -> cleanup device server and retry (" + s.Label + ")");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        ProcessStartInfo p = new ProcessStartInfo(_adbPath,
                            "-s " + _serial + " shell pkill -f com.genymobile.scrcpy");
                        p.UseShellExecute = false;
                        p.CreateNoWindow = true;
                        using (Process pr = Process.Start(p)) { pr.WaitForExit(4000); }
                    }
                    catch { }
                    try { BeginInvoke((MethodInvoker)delegate { StartMirror(); }); }
                    catch { }
                });
                return;
            }

            Match m = Regex.Match(e.Data, @"Texture \([^)]*\): (\d+)x(\d+)");
            if (m.Success)
            {
                s.VideoW = int.Parse(m.Groups[1].Value);
                s.VideoH = int.Parse(m.Groups[2].Value);
                try { BeginInvoke(new Action(delegate { ApplyVideoSize(s); })); }
                catch { }
            }
        }

        // scrcpy 偶尔会停在自己 256x256 的默认窗口尺寸上，视频被缩在这块方形里。
        // 解析到真实视频尺寸后，把它的窗口纠正成视频大小，DWM 缩略图才会铺满。
        private void ApplyVideoSize(ScreenState s)
        {
            if (s.Hwnd == IntPtr.Zero || s.VideoW <= 0 || s.VideoH <= 0) return;
            RECT r;
            if (!GetWindowRect(s.Hwnd, out r)) return;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (Math.Abs(w - s.VideoW) <= 32 && Math.Abs(h - s.VideoH) <= 32) return;
            MoveWindow(s.Hwnd, -8000, -8000, s.VideoW, s.VideoH, false);
            Log.Write("video size -> force window " + s.VideoW + "x" + s.VideoH + " (was " + w + "x" + h + ", " + s.Label + ")");
            UpdateThumbFor(s);
        }

        private void OnScrcpyExited(object sender, EventArgs e)
        {
            if (_stopping) return;
            ScreenState s = ScreenOf(sender as Process);
            if (s == null) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    UnregisterThumb(s);
                    s.Hwnd = IntPtr.Zero;
                    s.Proc = null;
                    if (s == _main)
                    {
                        SetStatus("设备已断开，等待重新连接…", StatusKind.Err);
                        StopInputShell();
                    }
                    Invalidate();
                });
            }
            catch { }
        }

        private void OnWaitTick(object sender, EventArgs e)
        {
            int pending = 0;
            foreach (ScreenState s in new ScreenState[] { _main, _sub })
            {
                if (s.Proc == null || s.Hwnd != IntPtr.Zero) continue;
                IntPtr hwnd = FindWindowW(null, s.Title);
                if (hwnd == IntPtr.Zero) { pending++; continue; }
                HookWindow(s, hwnd);
            }
            if (pending == 0) _waitTimer.Stop();
        }

        private void HookWindow(ScreenState s, IntPtr hwnd)
        {
            s.Hwnd = hwnd;
            s.Retried = false;
            try
            {
                long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                ex = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));

                RECT r;
                if (GetWindowRect(hwnd, out r))
                {
                    int w = r.Right - r.Left, h = r.Bottom - r.Top;
                    if (w < 100 || h < 100) { w = s.DisplayId == 0 ? 1920 : 1280; h = s.DisplayId == 0 ? 1080 : 960; }
                    MoveWindow(hwnd, -8000, -8000, w, h, false);
                }
            }
            catch (Exception ex2) { Log.Write("hook window: " + ex2.Message); }

            RegisterThumb(s);
            ApplyVideoSize(s);
            if (_main.Hooked && _sub.Hooked)
                SetStatus("主屏 + 副屏已连接 — 画面里可直接点击操作，拖入 APK 即安装", StatusKind.Ok);
            else
                SetStatus(_main.Hooked ? "主屏已连接，副屏等待中…" : "正在建立画面…", StatusKind.Info);
            // 不在这里 Activate()：之前每连一路就把窗口抢到最前，用户切到别的窗口也会被拽回来
            Invalidate();
        }

        private void RegisterThumb(ScreenState s)
        {
            UnregisterThumb(s);
            if (s.Hwnd == IntPtr.Zero) return;
            try
            {
                IntPtr t;
                int hr = DwmRegisterThumbnail(Handle, s.Hwnd, out t);
                if (hr != 0)
                {
                    Log.Write("DwmRegisterThumbnail failed hr=0x" + hr.ToString("X8") + " (" + s.Label + ")");
                    SetStatus("无法建立画面预览（DWM 合成不可用）", StatusKind.Err);
                    return;
                }
                s.Thumb = t;
                UpdateThumbFor(s);
                _thumbTimer.Start();
            }
            catch (Exception ex) { Log.Write("register thumb: " + ex); }
        }

        private void UnregisterThumb(ScreenState s)
        {
            if (s.Thumb != IntPtr.Zero)
            {
                try { DwmUnregisterThumbnail(s.Thumb); } catch { }
                s.Thumb = IntPtr.Zero;
            }
            if (!_main.Thumb.Equals(IntPtr.Zero) || !_sub.Thumb.Equals(IntPtr.Zero)) return;
            _thumbTimer.Stop();
        }

        private void UnregisterAllThumbs()
        {
            UnregisterThumb(_main);
            UnregisterThumb(_sub);
            _thumbTimer.Stop();
        }

        private void UpdateThumbs()
        {
            UpdateThumbFor(_main);
            UpdateThumbFor(_sub);
        }

        private void UpdateThumbFor(ScreenState s)
        {
            if (s.Thumb == IntPtr.Zero || s.Hwnd == IntPtr.Zero) return;

            RECT src;
            int sw = s.DisplayId == 0 ? 1920 : 1280;
            int sh = s.DisplayId == 0 ? 1080 : 960;
            if (GetClientRect(s.Hwnd, out src))
            {
                if (src.Right - src.Left > 0) sw = src.Right - src.Left;
                if (src.Bottom - src.Top > 0) sh = src.Bottom - src.Top;
            }

            Rectangle box = s.Rect.Width > 10 ? s.Rect : _mirrorRect;
            s.FitRect = Fit(box, sw, sh);

            DWM_THUMBNAIL_PROPERTIES p = new DWM_THUMBNAIL_PROPERTIES();
            p.dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_SOURCECLIENTAREAONLY;
            p.rcDestination = new RECT { Left = s.FitRect.Left, Top = s.FitRect.Top, Right = s.FitRect.Right, Bottom = s.FitRect.Bottom };
            p.rcSource = new RECT();
            p.opacity = 255;
            p.fVisible = true;
            p.fSourceClientAreaOnly = true;
            if (s.Dbg < 3)
            {
                s.Dbg++;
                Log.Write(string.Format("thumb[{0}]: client={1}x{2} box={3} dest={4},{5},{6},{7} src={8}x{9}",
                    s.Label, ClientSize.Width, ClientSize.Height, box,
                    s.FitRect.Left, s.FitRect.Top, s.FitRect.Right, s.FitRect.Bottom, sw, sh));
            }
            try { DwmUpdateThumbnailProperties(s.Thumb, ref p); }
            catch { }
        }

        private static Rectangle Fit(Rectangle box, int w, int h)
        {
            if (w <= 0 || h <= 0) return box;
            double scale = Math.Min((double)box.Width / w, (double)box.Height / h);
            int nw = (int)Math.Round(w * scale);
            int nh = (int)Math.Round(h * scale);
            return new Rectangle(box.X + (box.Width - nw) / 2, box.Y + (box.Height - nh) / 2, nw, nh);
        }

        // 上一次运行如果是被强杀，scrcpy.exe 会成为孤儿进程继续占着设备编码器，
        // 导致新的会话 MediaCodec.start 失败。启动前先按窗口标题前缀清理掉。
        private static void KillStaleEmbedded()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'scrcpy.exe'"))
                {
                    foreach (ManagementBaseObject o in searcher.Get())
                    {
                        object cmd = o["CommandLine"];
                        if (cmd == null) continue;
                        if (((string)cmd).IndexOf(EmbedPrefix, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        try
                        {
                            Process.GetProcessById(Convert.ToInt32(o["ProcessId"])).Kill();
                            Log.Write("killed stale scrcpy pid=" + o["ProcessId"]);
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex) { Log.Write("stale cleanup: " + ex.Message); }
        }

        private void StopMirror()
        {
            _stopping = true;
            _waitTimer.Stop();
            UnregisterAllThumbs();
            StopInputShell();
            _inputScreen = null;
            _pointerScreen = null;
            foreach (ScreenState s in new ScreenState[] { _main, _sub })
            {
                s.Hwnd = IntPtr.Zero;
                s.VideoW = 0;
                s.VideoH = 0;
                try
                {
                    if (s.Proc != null && !s.Proc.HasExited) s.Proc.Kill();
                }
                catch { }
                s.Proc = null;
            }
            _stopping = false;
        }

        // ---------------------------------------------------------------- drag & drop
        // 兜底：Windows 经典拖放通道（OLE 没生效时走这里）
        private void HandleDropFiles(IntPtr hDrop)
        {
            List<string> apks = new List<string>();
            try
            {
                uint n = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
                for (uint i = 0; i < n; i++)
                {
                    StringBuilder sb = new StringBuilder(1024);
                    if (DragQueryFile(hDrop, i, sb, 1024) > 0)
                    {
                        string f = sb.ToString();
                        if (f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) && File.Exists(f)) apks.Add(f);
                    }
                }
            }
            catch (Exception ex) { Log.Write("dropfiles: " + ex.Message); }
            finally { DragFinish(hDrop); }

            Log.Write("dropfiles: found=" + apks.Count);
            if (apks.Count == 0)
            {
                SetStatus("只能拖入 .apk 文件", StatusKind.Err);
                return;
            }
            InstallApks(apks);
        }

        private void OnFormDragEnter(object sender, DragEventArgs e)
        {
            List<string> apks = ExtractApks(e);
            Log.Write("dragenter: found=" + apks.Count);
            if (apks.Count > 0)
            {
                e.Effect = DragDropEffects.Copy;
                _dragActive = true;
                _dragText = apks.Count == 1 ? Path.GetFileName(apks[0]) : apks.Count + " 个 APK";
                Invalidate();
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        }

        private void OnFormDragOver(object sender, DragEventArgs e)
        {
            e.Effect = ExtractApks(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private static List<string> ExtractApks(DragEventArgs e)
        {
            List<string> result = new List<string>();
            try
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return result;
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files == null) return result;
                foreach (string f in files)
                {
                    if (f != null && f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) && File.Exists(f)) result.Add(f);
                }
            }
            catch { }
            return result;
        }

        private void OnFormDragDrop(object sender, DragEventArgs e)
        {
            Log.Write("dragdrop");
            _dragActive = false;
            Invalidate();
            List<string> apks = ExtractApks(e);
            if (apks.Count == 0)
            {
                SetStatus("只能拖入 .apk 文件", StatusKind.Err);
                return;
            }
            InstallApks(apks);
        }

        // ---------------------------------------------------------------- install
        private void InstallApks(List<string> apks)
        {
            if (apks == null || apks.Count == 0) return;
            if (_adbPath == null)
            {
                SetStatus("未找到 adb，无法安装", StatusKind.Err);
                return;
            }
            if (_serial == null)
            {
                SetStatus("没有已连接的设备", StatusKind.Err);
                return;
            }
            if (_installing)
            {
                SetStatus("上一批 APK 还在安装，请稍候", StatusKind.Info);
                return;
            }

            _installing = true;
            _installName = apks.Count == 1 ? Path.GetFileName(apks[0]) : apks.Count + " 个 APK";
            _animTimer.Start();
            SetStatus("正在安装 " + _installName + " …", StatusKind.Info);

            List<string> copy = new List<string>(apks);
            ThreadPool.QueueUserWorkItem(delegate { DoInstall(copy); });
        }

        private void DoInstall(List<string> apks)
        {
            int ok = 0;
            StringBuilder failures = new StringBuilder();
            StringBuilder logAll = new StringBuilder();

            foreach (string apk in apks)
            {
                string name = Path.GetFileName(apk);
                UiStatus("正在安装 " + name + " …", StatusKind.Info);

                int code;
                string output = RunExe(_adbPath, "-s " + _serial + " install -r -t -d \"" + apk + "\"", out code, 240000);

                logAll.Append("=== ").Append(name).Append(" (exit ").Append(code).AppendLine(") ===");
                logAll.AppendLine(output);

                bool success = output.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0;
                if (success)
                {
                    ok++;
                }
                else
                {
                    string reason = ExtractFailure(output);
                    if (reason == null) reason = FirstMeaningfulLine(output);
                    if (reason == null) reason = "adb 退出码 " + code;
                    failures.Append(name).Append(": ").Append(reason).AppendLine();
                }
            }

            try
            {
                File.AppendAllText(Log.LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  install" + Environment.NewLine + logAll + Environment.NewLine, Encoding.UTF8);
            }
            catch { }

            string summary;
            StatusKind kind;
            if (failures.Length == 0)
            {
                summary = ok == 1 ? "已安装 " + Path.GetFileName(apks[0]) : ok + " 个 APK 全部安装成功";
                kind = StatusKind.Ok;
            }
            else
            {
                if (ok > 0) summary = ok + " 个成功，" + (apks.Count - ok) + " 个失败：" + FirstLine(failures.ToString());
                else summary = "安装失败：" + FirstLine(failures.ToString());
                kind = StatusKind.Err;
            }

            UiStatus(summary, kind, true);
        }
    }
}
