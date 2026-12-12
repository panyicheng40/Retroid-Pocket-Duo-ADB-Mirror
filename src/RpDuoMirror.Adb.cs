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

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] lines = s.Split('\n');
            foreach (string l in lines)
            {
                string t = l.Trim();
                if (t.Length > 0) return t;
            }
            return s.Trim();
        }

        private static string ExtractFailure(string output)
        {
            int i = output.IndexOf("Failure [", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int end = output.IndexOf(']', i);
            if (end < 0) return output.Substring(i).Trim();
            return output.Substring(i + 9, end - i - 9).Trim();
        }

        private static string FirstMeaningfulLine(string output)
        {
            foreach (string raw in output.Split('\n'))
            {
                string t = raw.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("Performing Streamed Install", StringComparison.OrdinalIgnoreCase)) continue;
                if (t.StartsWith("adb:", StringComparison.OrdinalIgnoreCase)) return t;
                return t;
            }
            return null;
        }

        private void UiStatus(string text, StatusKind kind)
        {
            UiStatus(text, kind, false);
        }

        private void UiStatus(string text, StatusKind kind, bool stopAnimation)
        {
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (stopAnimation)
                    {
                        _installing = false;
                        _animTimer.Stop();
                    }
                    SetStatus(text, kind);
                });
            }
            catch { }
        }

        private void SetStatus(string text, StatusKind kind)
        {
            _status = text;
            _statusKind = kind;
            if (kind == StatusKind.Ok) _lastResult = text;
            Invalidate(_footerRect);
            Invalidate(_mirrorRect);
        }

        // ---------------------------------------------------------------- layout & paint
        private void Relayout()
        {
            _headerRect = new Rectangle(0, 0, Width, _headerH);
            _footerRect = new Rectangle(0, Height - _footerH, Width, _footerH);
            _mirrorRect = new Rectangle(_pad, _headerH + _pad, Width - 2 * _pad, Height - _headerH - _footerH - 2 * _pad);
            if (_mirrorRect.Width < 10) _mirrorRect.Width = 10;
            if (_mirrorRect.Height < 10) _mirrorRect.Height = 10;

            // 真机几何：机身 162x188mm 正面图，上屏/下屏按同一毫米刻度摆放，屏间距直接由图里的铰链带决定。
            // 顶部留一条状态带，其余空间按 829:919 等比放机身。
            Rectangle area = _mirrorRect;
            int capH = (int)(24 * _s);
            _captionRect = new Rectangle(area.X, area.Y, area.Width, capH);
            Rectangle stage = new Rectangle(area.X, area.Y + capH + (int)(6 * _s), area.Width,
                                           area.Height - capH - (int)(6 * _s));
            if (stage.Height < 40) stage.Height = 40;

            Rectangle view = _body != null ? new Rectangle(0, 0, BodyW, BodyH) : M3Shell;
            double scale = Math.Min((double)stage.Width / view.Width, (double)stage.Height / view.Height);
            if (scale <= 0.01) scale = 0.01;
            int bw = (int)Math.Round(view.Width * scale);
            int bh = (int)Math.Round(view.Height * scale);
            _bodyRect = new Rectangle(stage.X + (stage.Width - bw) / 2, stage.Y + (stage.Height - bh) / 2, bw, bh);
            _viewRect = view;
            _bodyScale = (float)_bodyRect.Width / view.Width;

            _main.Rect = MapBody(BodyTopSrc, _bodyRect);
            _sub.Rect = MapBody(BodyBottomSrc, _bodyRect);
            _main.Caption = _captionRect;
            _sub.Caption = Rectangle.Empty;

            string geo = "win=" + Width + "x" + Height + " pad=" + _pad + " body=" + _bodyRect
                         + " main=" + _main.Rect + " sub=" + _sub.Rect;
            if (geo != _lastLayout)
            {
                _lastLayout = geo;
                Log.Write("layout: " + geo);
            }

            _buttons.Clear();
            int bs = (int)(30 * _s);
            int gap = (int)(8 * _s);
            int right = Width - (int)(10 * _s);
            int by = (_headerH - bs) / 2;

            AddButton("close", "", new Rectangle(right - bs, by, bs, bs), false, false);
            right -= bs + gap;
            AddButton("min", "", new Rectangle(right - bs, by, bs, bs), false, false);
            right -= bs + (int)(14 * _s);

            int rcW = (int)(62 * _s);
            AddButton("reconnect", "重连", new Rectangle(right - rcW, by, rcW, bs), false, false);
        }

        // 把机身图里的像素矩形映射到窗口坐标
        private Rectangle MapBody(Rectangle src, Rectangle dst)
        {
            double sx = (double)dst.Width / _viewRect.Width;
            double sy = (double)dst.Height / _viewRect.Height;
            return new Rectangle(
                dst.X + (int)Math.Round((src.X - _viewRect.X) * sx),
                dst.Y + (int)Math.Round((src.Y - _viewRect.Y) * sy),
                Math.Max(1, (int)Math.Round(src.Width * sx)),
                Math.Max(1, (int)Math.Round(src.Height * sy)));
        }

        private void AddButton(string id, string label, Rectangle rect, bool active, bool accent)
        {
            Button b = new Button();
            b.Id = id;
            b.Label = label;
            b.Rect = rect;
            b.Active = active;
            b.Accent = accent;
            _buttons.Add(b);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout();
            UpdateThumbs();
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.Low;

            Relayout();

            // header
            using (SolidBrush b = new SolidBrush(HeaderBg)) g.FillRectangle(b, _headerRect);
            using (Pen p = new Pen(Border)) g.DrawLine(p, 0, _headerH - 1, Width, _headerH - 1);

            // footer
            using (SolidBrush b = new SolidBrush(FooterBg)) g.FillRectangle(b, _footerRect);
            using (Pen p = new Pen(Border)) g.DrawLine(p, 0, _footerRect.Top, Width, _footerRect.Top);

            // brand dot
            int dot = (int)(8 * _s);
            using (SolidBrush b = new SolidBrush(_serial != null ? Accent : Color.FromArgb(0x44, 0x4C, 0x5A)))
            {
                g.FillEllipse(b, (int)(16 * _s), _headerH / 2 - dot / 2, dot, dot);
            }

            // title
            float tx = 16 * _s + dot + 10 * _s;
            float ty = _headerH / 2f - _fontTitle.GetHeight(g) / 2f;
            using (SolidBrush b = new SolidBrush(TextColor))
            {
                g.DrawString("RP DUO MIRROR", _fontTitle, b, tx, ty);
            }
            float titleW = g.MeasureString("RP DUO MIRROR", _fontTitle).Width;
            string sub = _serial == null ? "未连接" : _deviceLabel;
            using (SolidBrush b = new SolidBrush(Muted))
            {
                g.DrawString("·  " + sub, _fontSmall, b, tx + titleW + 4 * _s, ty + (int)(3 * _s));
            }

            // buttons
            foreach (Button btn in _buttons)
            {
                DrawButton(g, btn);
            }

            // mirror frame
            DrawScreens(g);

            // footer text
            Color sc = _statusKind == StatusKind.Ok ? OkColor : (_statusKind == StatusKind.Err ? ErrColor : Muted);
            float fy = _footerRect.Top + (_footerH - _fontUi.GetHeight(g)) / 2f;
            using (SolidBrush b = new SolidBrush(sc))
            {
                g.DrawString(_status, _fontUi, b, 16 * _s, fy);
            }

            string hint = _dragActive ? ("松开即可安装 " + _dragText) : "把 APK 拖进画面即可安装";
            SizeF hs = g.MeasureString(hint, _fontSmall);
            using (SolidBrush b = new SolidBrush(_dragActive ? Accent : Color.FromArgb(0x5C, 0x68, 0x78)))
            {
                g.DrawString(hint, _fontSmall, b, Width - hs.Width - 16 * _s, fy + (int)(2 * _s));
            }

            // install progress strip
            if (_installing)
            {
                int barH = (int)(3 * _s);
                using (SolidBrush b = new SolidBrush(AccentDim))
                {
                    g.FillRectangle(b, 0, Height - barH, Width, barH);
                }
                int segW = (int)(Width * 0.25);
                int segX = (int)((_animPhase / 100f) * (Width + segW)) - segW;
                using (SolidBrush b = new SolidBrush(Accent))
                {
                    g.FillRectangle(b, segX, Height - barH, segW, barH);
                }
            }
        }

        private void DrawScreens(Graphics g)
        {
            if (_dragActive)
            {
                Rectangle ring = _bodyRect;
                ring.Inflate((int)(4 * _s), (int)(4 * _s));
                using (Pen p = new Pen(Accent, 2f * _s))
                {
                    g.DrawRectangle(p, ring);
                }
            }

            DrawBody(g);

            foreach (ScreenState s in new ScreenState[] { _main, _sub })
            {
                Rectangle r = s.Rect;
                if (r.Width < 10 || r.Height < 10) continue;
                bool live = s.Thumb != IntPtr.Zero && s.Hwnd != IntPtr.Zero && IsWindow(s.Hwnd);
                if (live) continue;

                using (SolidBrush b = new SolidBrush(Color.FromArgb(0x0A, 0x0C, 0x12)))
                {
                    g.FillRectangle(b, r);
                }

                string line1, line2;
                if (_serial == null)
                {
                    line1 = "未检测到设备";
                    line2 = "用 USB 连接 RP Duo，开启「开发者选项 → USB 调试」";
                }
                else if (_statusKind == StatusKind.Err)
                {
                    line1 = s.Label + "：" + _status;
                    line2 = "拖入 APK 可在设备恢复后安装";
                }
                else
                {
                    line1 = s.Label + " 正在建立画面…";
                    line2 = "首次连接会在设备上临时推送 scrcpy-server";
                }

                float fit = Math.Min(1f, r.Width / (float)(340 * _s));
                Font f1 = fit < 0.8f ? _fontSmall : _fontHint;
                SizeF s1 = g.MeasureString(line1, f1);
                SizeF s2 = g.MeasureString(line2, _fontSmall);
                float cx = r.X + (r.Width - Math.Max(s1.Width * fit, s2.Width * fit)) / 2f;
                float cy = r.Y + r.Height / 2f - (s1.Height + s2.Height) * fit / 2f;
                using (SolidBrush b = new SolidBrush(TextColor)) g.DrawString(line1, f1, b, cx, cy);
                using (SolidBrush b = new SolidBrush(Muted)) g.DrawString(line2, _fontSmall, b, cx, cy + s1.Height * fit + 4 * _s);
            }

            DrawCaption(g);

            // 按下时的触点指示
            if (_pointerDown && _pointerScreen != null && _pointerScreen.Hooked)
            {
                int rr = (int)(11 * _s);
                using (Pen p = new Pen(Accent, 2f * _s))
                {
                    g.DrawEllipse(p, _pointerNow.X - rr, _pointerNow.Y - rr, rr * 2, rr * 2);
                }
            }
        }

        // 机身：有 device\duo-body.png 就贴真机正面图，没有就按同一套几何画一个矢量机身。
        // Material Design 3 风格机身：扁平色块 + 细描边 + 大圆角，
        // 几何完全沿用真机（829x919 参考坐标里的 BodyTopSrc / BodyBottomSrc），只是换成 MD 的视觉语言。
        private static readonly Color M3Top = Color.FromArgb(0x27, 0x24, 0x30);
        private static readonly Color M3Bottom = Color.FromArgb(0x1E, 0x1B, 0x26);
        private static readonly Color M3High = Color.FromArgb(0x31, 0x2E, 0x3B);
        private static readonly Color M3Outline = Color.FromArgb(0x4A, 0x45, 0x57);
        private static readonly Color M3OutlineSoft = Color.FromArgb(0x4C, 0x47, 0x59);
        private static readonly Color M3OnVariant = Color.FromArgb(0xB9, 0xB3, 0xC6);
        private static readonly Color M3Well = Color.FromArgb(0x0C, 0x0B, 0x11);

        private void DrawBody(Graphics g)
        {
            if (_bodyRect.Width < 20 || _bodyRect.Height < 20) return;
            if (_body != null)
            {
                InterpolationMode old = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_body, _bodyRect);
                g.InterpolationMode = old;
                return;
            }

            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(_bodyRect.X - _viewRect.X * _bodyScale, _bodyRect.Y - _viewRect.Y * _bodyScale);
            g.ScaleTransform(_bodyScale, _bodyScale);
            DrawBodyM3(g);
            g.Restore(state);
        }

        private void DrawBodyM3(Graphics g)
        {
            // 用户要求：不要铰链、不要两块分开的面板；一整块机身包住两块屏幕。
            // 四周留白统一收窄：上 22 / 下 24 / 左右各 22（都从边框外沿算起）。
            // 机身宽度 = 上屏可视宽 610 + 边框 18 + 左右各 22 = 672。
            RectangleF shell = new RectangleF(M3Shell.X, M3Shell.Y, M3Shell.Width, M3Shell.Height);

            using (Pen line = new Pen(M3Outline, 1.6f))
            using (SolidBrush fill = new SolidBrush(M3Top))
            using (GraphicsPath p = RoundedRectF(shell, 34))
            {
                g.FillPath(fill, p);
                g.DrawPath(line, p);
            }

            // 屏幕开孔：铺黑底 + 一圈细边框（缩略图正好盖住内侧，边框留在外面）
            foreach (Rectangle src in new Rectangle[] { BodyTopSrc, BodyBottomSrc })
            {
                RectangleF s = new RectangleF(src.X, src.Y, src.Width, src.Height);
                using (SolidBrush b = new SolidBrush(M3Well)) g.FillRectangle(b, s);
                using (Pen p = new Pen(M3Outline, 1.4f))
                using (GraphicsPath gp = RoundedRectF(RectangleF.Inflate(s, 9, 9), 12)) g.DrawPath(p, gp);
            }

            // 机型字样放在两块屏幕中间的空档里（上屏玻璃 391 → 下屏玻璃 520）
            if (_fontM3Brand != null)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0x93, 0x8C, 0xA2)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("R E T R O I D   P O C K E T   D U O", _fontM3Brand, b,
                                 new RectangleF(0, 400, BodyW, 111), sf);
                }
            }

            // 铰链 / 前摄 / 十字键 / 摇杆 / ABXY / 胶囊键：按用户要求不画。
            // DrawM3Cross / DrawM3Stick / DrawM3Button 仍保留在文件里，需要时再调用。
        }

        private void DrawM3Cross(Graphics g, float cx, float cy)
        {
            using (SolidBrush b = new SolidBrush(M3High))
            using (Pen p = new Pen(M3Outline, 1.4f))
            using (GraphicsPath gp = RoundedRectF(new RectangleF(cx - 49, cy - 49, 98, 98), 28))
            {
                g.FillPath(b, gp);
                g.DrawPath(p, gp);
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(0x8E, 0x88, 0x9C)))
            {
                using (GraphicsPath v = RoundedRectF(new RectangleF(cx - 7, cy - 26, 14, 52), 7)) g.FillPath(b, v);
                using (GraphicsPath h = RoundedRectF(new RectangleF(cx - 26, cy - 7, 52, 14), 7)) g.FillPath(b, h);
            }
        }

        private void DrawM3Stick(Graphics g, float cx, float cy)
        {
            using (SolidBrush b = new SolidBrush(M3Well))
            using (Pen p = new Pen(M3Outline, 1.4f))
            {
                g.FillEllipse(b, cx - 50, cy - 50, 100, 100);
                g.DrawEllipse(p, cx - 50, cy - 50, 100, 100);
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(0x4F, 0x37, 0x8B)))
            {
                g.FillEllipse(b, cx - 26, cy - 26, 52, 52);
            }
            using (Pen p = new Pen(Color.FromArgb(0x6E, 0x55, 0xAE), 1.2f))
            {
                g.DrawEllipse(p, cx - 26, cy - 26, 52, 52);
            }
        }
    }
}
