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

        private void DrawM3Button(Graphics g, float cx, float cy, string label)
        {
            using (SolidBrush b = new SolidBrush(M3High))
            using (Pen p = new Pen(M3Outline, 1.4f))
            {
                g.FillEllipse(b, cx - 24, cy - 24, 48, 48);
                g.DrawEllipse(p, cx - 24, cy - 24, 48, 48);
            }
            if (_fontM3Label == null) return;
            using (SolidBrush b = new SolidBrush(M3OnVariant))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(label, _fontM3Label, b, new RectangleF(cx - 24, cy - 24, 48, 48), sf);
            }
        }

        private static GraphicsPath RoundedRectF(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Max(2f, rad * 2f);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private void DrawCaption(Graphics g)
        {
            Rectangle cap = _captionRect;
            if (cap.Width < 20) return;
            int d = (int)(7 * _s);
            int x = cap.X + (int)(2 * _s);
            float ty = cap.Y + (cap.Height - _fontSmall.GetHeight(g)) / 2f;

            foreach (ScreenState s in new ScreenState[] { _main, _sub })
            {
                bool live = s.Thumb != IntPtr.Zero && s.Hwnd != IntPtr.Zero && IsWindow(s.Hwnd);
                using (SolidBrush b = new SolidBrush(live ? OkColor : Color.FromArgb(0x55, 0x5E, 0x6C)))
                {
                    g.FillEllipse(b, x, cap.Y + (cap.Height - d) / 2, d, d);
                }
                // scrcpy 的内部纹理高度会补齐到 16 的倍数（1080 -> 1088），按机型标称显示
                string res = s.DisplayId == 0 ? "1920×1080" : "1280×960";
                if (s.VideoW > 0 && Math.Abs(s.VideoW - (s.DisplayId == 0 ? 1920 : 1280)) > 160)
                {
                    res = s.VideoW + "×" + s.VideoH;
                }
                string tag = s.Label + " " + res;
                using (SolidBrush b = new SolidBrush(live ? TextColor : Muted))
                {
                    g.DrawString(tag, _fontSmall, b, x + d + (int)(6 * _s), ty);
                }
                x += d + (int)(6 * _s) + (int)g.MeasureString(tag, _fontSmall).Width + (int)(16 * _s);
            }

            string right = "可点击操作 · 拖入 APK 即安装";
            SizeF rs = g.MeasureString(right, _fontSmall);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(0x66, 0x74, 0x84)))
            {
                g.DrawString(right, _fontSmall, b, cap.Right - rs.Width - (int)(4 * _s), ty);
            }
        }

        private static GraphicsPath RoundedRect(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Max(2, rad * 2);
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private void DrawButton(Graphics g, Button btn)
        {
            bool hover = btn.Rect.Contains(PointToClient(Cursor.Position));

            if (btn.Id == "close" || btn.Id == "min")
            {
                if (hover)
                {
                    using (SolidBrush b = new SolidBrush(btn.Id == "close" ? Color.FromArgb(0xC4, 0x2B, 0x1C) : BtnHover))
                    {
                        g.FillRectangle(b, btn.Rect);
                    }
                }
                using (Pen p = new Pen(hover && btn.Id == "close" ? Color.White : Muted, 1.4f * _s))
                {
                    float m = btn.Rect.Width / 2f;
                    float cx = btn.Rect.X + m, cy = btn.Rect.Y + m;
                    float r = 4.2f * _s;
                    if (btn.Id == "close")
                    {
                        g.DrawLine(p, cx - r, cy - r, cx + r, cy + r);
                        g.DrawLine(p, cx + r, cy - r, cx - r, cy + r);
                    }
                    else
                    {
                        g.DrawLine(p, cx - r, cy + r, cx + r, cy + r);
                    }
                }
                return;
            }

            Color fill;
            Color fg;
            if (btn.Active)
            {
                fill = AccentDim;
                fg = Accent;
            }
            else
            {
                fill = hover ? BtnHover : Color.FromArgb(0x16, 0x1B, 0x25);
                fg = hover ? TextColor : Muted;
            }

            using (GraphicsPath path = RoundRect(btn.Rect, (int)(6 * _s)))
            using (SolidBrush b = new SolidBrush(fill))
            {
                g.FillPath(b, path);
            }
            if (btn.Active)
            {
                using (GraphicsPath path = RoundRect(btn.Rect, (int)(6 * _s)))
                using (Pen p = new Pen(Color.FromArgb(0x3A, 0x55, 0x92)))
                {
                    g.DrawPath(p, path);
                }
            }

            SizeF ts = g.MeasureString(btn.Label, _fontUi);
            using (SolidBrush b = new SolidBrush(fg))
            {
                g.DrawString(btn.Label, _fontUi, b,
                    btn.Rect.X + (btn.Rect.Width - ts.Width) / 2f,
                    btn.Rect.Y + (btn.Rect.Height - ts.Height) / 2f + 1);
            }
        }

        private static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0) { p.AddRectangle(r); return p; }
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------------------------------------------------------------- input
        // 画面内直接操作：点击=点按，拖动=滑动，长按=长按。走一条常驻 adb shell 管道。
        private ScreenState ScreenAt(Point p)
        {
            if (_main.Rect.Width > 10 && _main.Rect.Contains(p)) return _main;
            if (_sub.Rect.Width > 10 && _sub.Rect.Contains(p)) return _sub;
            return null;
        }

        private bool ToDevice(ScreenState s, Point p, out int dx, out int dy)
        {
            dx = dy = 0;
            if (s == null || s.FitRect.Width < 8 || s.FitRect.Height < 8) return false;
            int vw = s.VideoW > 0 ? s.VideoW : (s.DisplayId == 0 ? 1920 : 1280);
            int vh = s.VideoH > 0 ? s.VideoH : (s.DisplayId == 0 ? 1080 : 960);
            double fx = (double)(p.X - s.FitRect.X) / s.FitRect.Width;
            double fy = (double)(p.Y - s.FitRect.Y) / s.FitRect.Height;
            if (fx < 0) fx = 0; if (fx > 1) fx = 1;
            if (fy < 0) fy = 0; if (fy > 1) fy = 1;
            dx = (int)Math.Round(fx * (vw - 1));
            dy = (int)Math.Round(fy * (vh - 1));
            return true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            foreach (Button btn in _buttons)
            {
                if (btn.Rect.Contains(e.Location)) return;
            }
            ScreenState s = ScreenAt(e.Location);
            if (s == null || !s.Hooked) return;
            _pointerScreen = s;
            _inputScreen = s;
            _pointerDown = true;
            _pointerStart = e.Location;
            _pointerNow = e.Location;
            _pointerTime = DateTime.UtcNow;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            for (int i = 0; i < _buttons.Count; i++)
            {
                if (_buttons[i].Rect.Contains(e.Location))
                {
                    Invalidate(_headerRect);
                    break;
                }
            }

            bool overScreen = ScreenAt(e.Location) != null;
            Cursor = overScreen ? Cursors.Cross : Cursors.Default;
            if (_pointerDown)
            {
                _pointerNow = e.Location;
                Invalidate(_mirrorRect);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Cursor = Cursors.Default;
            Invalidate(_headerRect);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_pointerDown)
            {
                foreach (Button btn in _buttons)
                {
                    if (btn.Rect.Contains(e.Location)) { HandleButton(btn.Id); return; }
                }
                return;
            }

            _pointerDown = false;
            Capture = false;
            ScreenState s = _pointerScreen;
            _pointerScreen = null;
            Invalidate(_mirrorRect);
            if (s == null) return;

            int x1, y1, x2, y2;
            if (!ToDevice(s, _pointerStart, out x1, out y1)) return;
            ToDevice(s, e.Location, out x2, out y2);

            int dx = Math.Abs(e.X - _pointerStart.X);
            int dy = Math.Abs(e.Y - _pointerStart.Y);
            double ms = (DateTime.UtcNow - _pointerTime).TotalMilliseconds;

            if (dx <= 6 && dy <= 6)
            {
                if (ms >= 550) SendInput(s.DisplayId, "swipe " + x1 + " " + y1 + " " + x1 + " " + y1 + " " + (int)Math.Min(1200, ms));
                else SendInput(s.DisplayId, "tap " + x1 + " " + y1);
            }
            else
            {
                int dur = (int)Math.Max(80, Math.Min(1200, ms));
                SendInput(s.DisplayId, "swipe " + x1 + " " + y1 + " " + x2 + " " + y2 + " " + dur);
            }
        }

        private void SendInput(int displayId, string cmd)
        {
            if (_adbPath == null || _serial == null) return;
            try
            {
                EnsureInputShell();
                if (_inputShell == null || _inputShell.HasExited) return;
                Log.Write("input[" + displayId + "]: " + cmd);
                _inputShell.StandardInput.WriteLine("input -d " + displayId + " " + cmd);
                _inputShell.StandardInput.Flush();
            }
            catch (Exception ex)
            {
                Log.Write("send input failed: " + ex.Message);
                StopInputShell();
            }
        }

        private void EnsureInputShell()
        {
            if (_inputShell != null && !_inputShell.HasExited) return;
            StopInputShell();
            ProcessStartInfo psi = new ProcessStartInfo(_adbPath, "-s " + _serial + " shell");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.EnvironmentVariables["ADB"] = _adbPath;
            Process p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            p.OutputDataReceived += delegate { };
            p.ErrorDataReceived += delegate { };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _inputShell = p;
            Log.Write("input shell started");
        }

        private void StopInputShell()
        {
            try
            {
                if (_inputShell != null && !_inputShell.HasExited) _inputShell.Kill();
            }
            catch { }
            _inputShell = null;
        }

        private void HandleButton(string id)
        {
            Log.Write("button " + id);
            if (id == "close") { Close(); return; }
            if (id == "min") { WindowState = FormWindowState.Minimized; return; }
            if (id == "reconnect")
            {
                if (_serial == null) { DetectDevice(true); return; }
                SetStatus("正在重新连接…", StatusKind.Info);
                StartMirror();
                return;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DROPFILES)
            {
                HandleDropFiles(m.WParam);
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result != HTCLIENT) return;

                Point sp = new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF));
                Point p = PointToClient(sp);
                int border = (int)(6 * _s);
                bool left = p.X <= border, right = p.X >= Width - border;
                bool top = p.Y <= border, bottom = p.Y >= Height - border;

                if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                if (left) { m.Result = (IntPtr)HTLEFT; return; }
                if (right) { m.Result = (IntPtr)HTRIGHT; return; }
                if (top) { m.Result = (IntPtr)HTTOP; return; }
                if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }

                if (p.Y < _headerH)
                {
                    foreach (Button btn in _buttons)
                    {
                        if (btn.Rect.Contains(p)) return;
                    }
                    m.Result = (IntPtr)HTCAPTION;
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            ScreenState s = _inputScreen;
            if (s != null && s.Hooked)
            {
                Keys k = keyData & Keys.KeyCode;
                string code = null;
                if (k == Keys.Enter) code = "KEYCODE_ENTER";
                else if (k == Keys.Back) code = "KEYCODE_DEL";
                else if (k == Keys.Delete) code = "KEYCODE_FORWARD_DEL";
                else if (k == Keys.Left) code = "KEYCODE_DPAD_LEFT";
                else if (k == Keys.Right) code = "KEYCODE_DPAD_RIGHT";
                else if (k == Keys.Up) code = "KEYCODE_DPAD_UP";
                else if (k == Keys.Down) code = "KEYCODE_DPAD_DOWN";
                else if (k == Keys.Home) code = "KEYCODE_MOVE_HOME";
                else if (k == Keys.End) code = "KEYCODE_MOVE_END";
                if (code != null)
                {
                    SendInput(s.DisplayId, "keyevent " + code);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            ScreenState s = _inputScreen;
            if (s != null && s.Hooked && e.KeyChar >= ' ' && e.KeyChar < 127)
            {
                char c = e.KeyChar;
                string arg;
                if (c == '\'') arg = "%27";
                else if (c == ' ') arg = "%s";
                else arg = c.ToString();
                SendInput(s.DisplayId, "text '" + arg + "'");
                e.Handled = true;
                return;
            }
            base.OnKeyPress(e);
        }

        private string RunExe(string exe, string args, out int exitCode, int timeoutMs)
        {
            return MainForm.RunProcess(exe, args, out exitCode, timeoutMs);
        }

        private static string RunProcess(string exe, string args, out int exitCode, int timeoutMs)
        {
            exitCode = -1;
            StringBuilder sb = new StringBuilder();
            if (string.IsNullOrEmpty(exe))
            {
                sb.Append("ERR: executable not found");
                return sb.ToString();
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) lock (sb) sb.AppendLine(e.Data);
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) lock (sb) sb.AppendLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        lock (sb) sb.AppendLine("ERR: timeout after " + timeoutMs + "ms");
                        return sb.ToString();
                    }
                    p.WaitForExit();
                    exitCode = p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                lock (sb) sb.AppendLine("ERR: " + ex.Message);
            }
            lock (sb) return sb.ToString();
        }
    }
}
