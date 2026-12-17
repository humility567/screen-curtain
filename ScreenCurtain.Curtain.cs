using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenCurtainTool
{
    internal class CurtainForm : Form
    {
        private readonly CurtainSettings settings;
        private readonly Timer clockTimer;

        // 这块屏自己的幕布色与设备名（多屏独立配色要按屏取色）
        private Color curtainColor;
        private readonly string deviceName;

        // 重绘只在“文字真的变了”的那一帧发生，所以这些资源可以一直复用，不必每帧重建
        private string lastClockText = "";
        private SolidBrush bgBrush;
        private Font clockFont;
        private float clockFontSize;

        // 铺/撤的淡入淡出：按 16ms 一帧把图层 alpha 从 0 插值到目标值（反之亦然）
        private Timer fadeTimer;
        private int currentAlpha;
        private int fadeStartAlpha;
        private int fadeTargetAlpha;
        private DateTime fadeStartedAt;
        private Action fadeDone;
        private bool fadeRunning;
        private const int FadeFrameMs = 16;
        private const int FadeInMs = 240;
        private const int FadeOutMs = 180;

        /// <summary>鼠标穿透关闭时，右键幕布发出求救：请面板撤掉所有幕布</summary>
        public event EventHandler RescueRequested;

        public CurtainForm(Screen screen, CurtainSettings settings)
            : this(screen, settings, settings == null ? Color.Black : settings.CurtainColor)
        {
        }

        public CurtainForm(Screen screen, CurtainSettings settings, Color color)
        {
            this.settings = settings;
            this.curtainColor = color;
            this.deviceName = screen == null ? null : screen.DeviceName;

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = AreaOf(screen, settings);
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = color;
            Cursor = Cursors.Default;

            clockTimer = new Timer();
            clockTimer.Tick += clockTimer_Tick;
            lastClockText = ClockRenderer.Text(settings);
            RestartClockTimer();
        }

        /// <summary>
        /// 幕布要盖住的矩形：默认整屏；开了区域幕布就按 0-1 的相对矩形换算到这块屏上，
        /// 换分辨率或换到副屏都会等比还原，不会跑到屏幕外面去。
        /// </summary>
        public static Rectangle AreaOf(Screen screen, CurtainSettings s)
        {
            if (screen == null) return Rectangle.Empty;
            Rectangle b = screen.Bounds;
            if (s == null || !s.AreaMode) return b;

            int x = b.Left + (int)Math.Round(b.Width * s.AreaLeft);
            int y = b.Top + (int)Math.Round(b.Height * s.AreaTop);
            int w = (int)Math.Round(b.Width * s.AreaWidth);
            int h = (int)Math.Round(b.Height * s.AreaHeight);
            if (w < 80) w = 80;
            if (h < 80) h = 80;
            if (x + w > b.Right) x = b.Right - w;
            if (y + h > b.Bottom) y = b.Bottom - h;
            if (x < b.Left) x = b.Left;
            if (y < b.Top) y = b.Top;
            return new Rectangle(x, y, w, h);
        }

        /// <summary>
        /// 旧版固定 200ms 重绘整屏，只显示时分时也每秒刷 5 次，纯属白烧显卡。
        /// 现在按“显示内容什么时候会变”来排下一次重绘：显示秒 → 对齐到下一个整秒，
        /// 只显示时分 → 对齐到下一分钟，不显示时钟 → 完全不排（提示文字是静态的）。
        /// </summary>
        private void RestartClockTimer()
        {
            clockTimer.Stop();
            if (!settings.ShowClock) return;

            DateTime now = DateTime.Now;
            int due = 1000 - now.Millisecond;
            if (!settings.ShowSeconds) due = (60 - now.Second) * 1000 - now.Millisecond;
            if (due < 60) due = 60;   // 贴着边界时别原地空转，让这一帧稍晚一点到
            clockTimer.Interval = due;
            clockTimer.Start();
        }

        private void clockTimer_Tick(object sender, EventArgs e)
        {
            RestartClockTimer();

            string text = ClockRenderer.Text(settings);
            if (text == lastClockText) return;
            lastClockText = text;
            Invalidate();
        }

        /// <summary>设置改了（开关时钟、时分/时分秒、字号、穿透）后重新排节拍并整屏刷一次</summary>
        public void ApplyClock()
        {
            RestartClockTimer();
            lastClockText = ClockRenderer.Text(settings);
            Invalidate();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        private const int WM_DPICHANGED = 0x02E0;

        /// <summary>
        /// 换屏或改缩放后，WinForms 会按系统建议的矩形调整窗口大小；
        /// 幕布必须始终严格铺满整块屏，所以拿到消息后按屏幕重铺一次。
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != WM_DPICHANGED || !IsHandleCreated) return;
            try
            {
                Screen sc = Screen.FromHandle(Handle);
                if (sc != null)
                {
                    Rectangle want = AreaOf(sc, settings);
                    if (Bounds != want) Bounds = want;
                }
            }
            catch (Exception ex) { Program.LogOnce("幕布:WM_DPICHANGED 重置边界失败", ex); }
            ApplyClock();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            // 只有鼠标穿透关闭时幕布才收得到鼠标事件：右键 = 应急撤掉幕布
            if (!settings.ClickThrough && e.Button == MouseButtons.Right)
                RequestRescue();
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            // 左键双击幕布也撤：不想找快捷键、也不想开右键菜单的场合最顺手
            if (!settings.ClickThrough) RequestRescue();
        }

        private void RequestRescue()
        {
            if (RescueRequested != null) RescueRequested(this, EventArgs.Empty);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                // 基类构造期间 settings 尚未赋值，需要判空
                if (settings != null && settings.ClickThrough) cp.ExStyle |= Native.WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 先压到全透明，避免 Show 的第一帧闪满色；随后由 FadeIn()  ramp 到目标浓度
            SetLayeredAlpha(0);
            // 截图/录屏里不出现幕布，看到的是幕布下面的真实内容
            try { Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); } catch { }
        }

        /// <summary>这块屏按当前设置该有的目标 alpha（1-255）</summary>
        private int ComputeTargetAlpha()
        {
            // 透明度也按这块屏取：多屏各自一套颜色 / 透明度后，一块屏改浓度不会带上另一块
            int t = settings.TransparencyForScreen(deviceName);
            if (t < 0) t = 0;
            if (t > 95) t = 95;
            int alpha = (int)Math.Round(255.0 * (100 - t) / 100.0);
            if (alpha < 1) alpha = 1;
            return alpha;
        }

        private void SetLayeredAlpha(int alpha)
        {
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            currentAlpha = alpha;
            if (IsHandleCreated) Native.SetLayeredWindowAttributes(Handle, 0, (byte)alpha, Native.LWA_ALPHA);
        }

        public void ApplyAlpha()
        {
            StopFade();
            SetLayeredAlpha(ComputeTargetAlpha());
        }

        /// <summary>淡入：从全透明 ramp 到当前浓度（约 240ms）</summary>
        public void FadeIn()
        {
            if (!IsHandleCreated) { ApplyAlpha(); return; }
            StartFade(0, ComputeTargetAlpha(), FadeInMs, null);
        }

        /// <summary>淡出：从当前 alpha ramp 到全透明（约 180ms），走完后回调释放窗口</summary>
        public void FadeOut(Action onDone)
        {
            if (!IsHandleCreated) { if (onDone != null) onDone(); return; }
            StartFade(currentAlpha, 0, FadeOutMs, onDone);
        }

        private void StartFade(int from, int to, int durationMs, Action done)
        {
            fadeStartAlpha = from;
            fadeTargetAlpha = to;
            fadeDone = done;
            fadeStartedAt = DateTime.Now;
            if (fadeTimer == null)
            {
                fadeTimer = new Timer();
                fadeTimer.Interval = FadeFrameMs;
                fadeTimer.Tick += fadeTimer_Tick;
            }
            fadeRunning = true;
            SetLayeredAlpha(from);
            fadeTimer.Start();
        }

        private void StopFade()
        {
            fadeRunning = false;
            fadeDone = null;
            if (fadeTimer != null) fadeTimer.Stop();
        }

        private void fadeTimer_Tick(object sender, EventArgs e)
        {
            if (!fadeRunning) return;
            double p = (DateTime.Now - fadeStartedAt).TotalMilliseconds / (fadeTargetAlpha == 0 ? FadeOutMs : FadeInMs);
            if (p >= 1.0)
            {
                fadeRunning = false;
                fadeTimer.Stop();
                SetLayeredAlpha(fadeTargetAlpha);
                Action done = fadeDone;
                fadeDone = null;
                if (done != null) done();
                return;
            }
            int a = (int)Math.Round(fadeStartAlpha + (fadeTargetAlpha - fadeStartAlpha) * p);
            SetLayeredAlpha(a);
        }

        public void ApplyColor()
        {
            // 改色时按这块屏重新取一次：多屏独立配色下每块屏各用各的
            curtainColor = settings.ColorForScreen(deviceName);
            BackColor = curtainColor;
            Invalidate();
        }

        public void ApplyClickThrough()
        {
            int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
            if (settings.ClickThrough) ex |= Native.WS_EX_TRANSPARENT;
            else ex &= ~Native.WS_EX_TRANSPARENT;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
            Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED);
        }

        /// <summary>
        /// 重新压回置顶层。TopMost 只是“置顶层”而不是绝对最上面，
        /// 别的置顶窗口后来创建/抬起时仍可能跑到幕布上面，所以需要定时校准。
        /// </summary>
        public void RaiseTopMost()
        {
            if (!IsHandleCreated) return;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        private SolidBrush BackgroundBrush
        {
            get
            {
                if (bgBrush == null || bgBrush.Color.ToArgb() != curtainColor.ToArgb())
                {
                    if (bgBrush != null) bgBrush.Dispose();
                    bgBrush = new SolidBrush(curtainColor);
                }
                return bgBrush;
            }
        }

        private Font ClockFont(float pixelSize)
        {
            if (clockFont == null || Math.Abs(clockFontSize - pixelSize) > 0.5f)
            {
                if (clockFont != null) clockFont.Dispose();
                clockFont = ClockRenderer.CreateFont(pixelSize);
                clockFontSize = pixelSize;
            }
            return clockFont;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.FillRectangle(BackgroundBrush, ClientRectangle);

            if (settings.ShowClock)
            {
                float scale = Math.Max(0.5f, Math.Min(2f, settings.TimeScale / 100f));
                float size = Math.Max(36f, ClientSize.Height / 8f) * scale;
                ClockRenderer.DrawClock(g, new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), settings,
                    ClockFont(size), ClientSize.Width * 0.05f, ClientSize.Height * 0.08f, curtainColor);
            }

            // 鼠标穿透关闭时即使关了快捷键提示，也要保留“右键撤掉”的救命提示
            if (settings.ShowHint || !settings.ClickThrough) DrawHint(g);
        }

        private void DrawHint(Graphics g)
        {
            float size = Math.Max(13f, ClientSize.Height / 160f);
            float bandHeight = Math.Max(60f, size * 4f);
            bool clockAtBottomCenter = settings.ShowClock && settings.ClockPos == 7;
            float y = clockAtBottomCenter ? 0 : ClientSize.Height - bandHeight;
            bool dark = ClockRenderer.IsDark(settings.CurtainColor);
            string text = settings.ClickThrough
                ? "Ctrl+Alt+B 显示 / 隐藏幕布      Ctrl+Alt+Q 退出"
                : "右键幕布可撤掉      Ctrl+Alt+B 显示 / 隐藏幕布      Ctrl+Alt+Q 退出";

            using (Font font = new Font("Microsoft YaHei UI", size, FontStyle.Regular, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                RectangleF rect = new RectangleF(0, y, ClientSize.Width, bandHeight);
                using (SolidBrush fore = new SolidBrush(dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(75, 0, 0, 0)))
                {
                    g.DrawString(text, font, fore, rect, sf);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (clockTimer != null) clockTimer.Dispose();
                if (fadeTimer != null) fadeTimer.Dispose();
                if (clockFont != null) clockFont.Dispose();
                if (bgBrush != null) bgBrush.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>面板内的实时预览：既是效果预览，也是时钟位置的点击选择器</summary>
    internal class CurtainPreview : Control
    {
        private readonly CurtainSettings settings;
        private int hoverCell = -1;

        public event EventHandler PositionPicked;

        public CurtainPreview(CurtainSettings settings)
        {
            this.settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(248, 248, 248);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int cell = CellAt(e.X, e.Y);
            if (cell != hoverCell)
            {
                hoverCell = cell;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverCell != -1)
            {
                hoverCell = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int cell = CellAt(e.X, e.Y);
            if (cell < 0) return;
            settings.ClockPos = cell;
            Invalidate();
            if (PositionPicked != null) PositionPicked(this, EventArgs.Empty);
        }

        private int CellAt(int x, int y)
        {
            if (Width <= 0 || Height <= 0) return -1;
            int col = x < Width / 3 ? 0 : (x < Width * 2 / 3 ? 1 : 2);
            int row = y < Height / 3 ? 0 : (y < Height * 2 / 3 ? 1 : 2);
            return row * 3 + col;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = ClockRenderer.RoundedRect(r, Ui.Px(g, 8)))
            {
                using (LinearGradientBrush backdrop = new LinearGradientBrush(r, Color.FromArgb(32, 74, 122), Color.FromArgb(14, 34, 58), 90f))
                {
                    g.FillPath(backdrop, path);
                }

                int alpha = (int)Math.Round(255.0 * (100 - settings.Transparency) / 100.0);
                if (alpha < 1) alpha = 1;
                if (alpha > 255) alpha = 255;
                using (SolidBrush overlay = new SolidBrush(Color.FromArgb(alpha, settings.CurtainColor)))
                {
                    g.FillPath(overlay, path);
                }

                using (Pen border = new Pen(Color.FromArgb(214, 214, 214)))
                {
                    g.DrawPath(border, path);
                }
            }

            // 当前选中的九宫格区域 + 悬停高亮
            Rectangle selected = CellRect(settings.ClockPos);
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(22, 0, 120, 212)))
            {
                g.FillRectangle(fill, Rectangle.Inflate(selected, -3, -3));
            }
            if (hoverCell >= 0 && hoverCell != settings.ClockPos)
            {
                Rectangle hover = CellRect(hoverCell);
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(24, 255, 255, 255)))
                {
                    g.FillRectangle(fill, Rectangle.Inflate(hover, -1, -1));
                }
            }

            if (settings.ShowClock)
            {
                float scale = Math.Max(0.5f, Math.Min(2f, settings.TimeScale / 100f));
                float fontSize = Math.Max(15f, Height * 0.20f) * scale;
                using (Font f = ClockRenderer.CreateFont(fontSize))
                {
                    ClockRenderer.DrawClock(g, new RectangleF(0, 0, Width, Height), settings,
                        f, Width * 0.055f, Height * 0.09f);
                }
            }
        }

        private Rectangle CellRect(int pos)
        {
            int col = pos % 3;
            int row = pos / 3;
            int cw = Width / 3;
            int ch = Height / 3;
            return new Rectangle(col * cw, row * ch, col == 2 ? Width - cw * 2 : cw, row == 2 ? Height - ch * 2 : ch);
        }
    }

    /// <summary>九宫格位置选择控件</summary>
    internal class PositionPad : Control
    {
        private int selected = 4;

        // 这两个值原来写死成 16 / 4，高 DPI 下命中区和绘制会一起错位，改成按 DPI 现算
        private int captionHeight = 16;
        private int cellGap = 4;

        public string Caption = "";

        public event EventHandler SelectedChanged;

        public PositionPad()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(248, 248, 248);
            Cursor = Cursors.Hand;
        }

        public int Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                selected = value;
                Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        private void UpdateMetrics()
        {
            float s = Ui.ScaleOf(this);
            captionHeight = Math.Max(10, (int)Math.Round(16 * s));
            cellGap = Math.Max(2, (int)Math.Round(4 * s));
        }

        private int CellAt(int x, int y)
        {
            UpdateMetrics();
            int cw = (Width - cellGap * 2) / 3;
            int ch = (Height - captionHeight - cellGap * 2) / 3;
            int gy = Math.Max(0, y - captionHeight);
            int col = x / Math.Max(1, cw + cellGap);
            int row = gy / Math.Max(1, ch + cellGap);
            if (col > 2) col = 2;
            if (row > 2) row = 2;
            return row * 3 + col;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Selected = CellAt(e.X, e.Y);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            UpdateMetrics();

            if (!string.IsNullOrEmpty(Caption))
            {
                using (Font f = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point))
                {
                    TextRenderer.DrawText(g, Caption, f,
                        new Rectangle(0, 0, Width, captionHeight),
                        Color.FromArgb(110, 110, 110), TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }

            int cw = (Width - cellGap * 2) / 3;
            int ch = (Height - captionHeight - cellGap * 2) / 3;

            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    Rectangle cell = new Rectangle(col * (cw + cellGap), captionHeight + row * (ch + cellGap), cw, ch);
                    bool isSelected = idx == selected;

                    using (GraphicsPath path = ClockRenderer.RoundedRect(cell, Ui.Px(g, 4)))
                    using (SolidBrush fill = new SolidBrush(isSelected ? Color.FromArgb(0, 120, 212) : Color.FromArgb(233, 233, 233)))
                    using (Pen pen = new Pen(isSelected ? Color.FromArgb(0, 120, 212) : Color.FromArgb(208, 208, 208)))
                    {
                        g.FillPath(fill, path);
                        g.DrawPath(pen, path);
                    }

                    int dot = isSelected ? Ui.Px(g, 6) : Ui.Px(g, 4);
                    using (SolidBrush dotBrush = new SolidBrush(isSelected ? Color.White : Color.FromArgb(146, 146, 146)))
                    {
                        g.FillEllipse(dotBrush, cell.X + (cell.Width - dot) / 2f, cell.Y + (cell.Height - dot) / 2f, dot, dot);
                    }
                }
            }
        }
    }

    /// <summary>整点提醒用的全屏窗口：铺纯色 + 居中超大时分，不抢焦点、不吃鼠标</summary>
    internal class ReminderForm : Form
    {
        private readonly Color shade;
        private string timeText;
        private readonly int timeScale;

        public ReminderForm(Screen screen, Color shade, string timeText, int timeScale)
        {
            this.shade = shade;
            this.timeText = timeText;
            this.timeScale = Math.Max(50, Math.Min(200, timeScale));

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = screen.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = shade;
            Cursor = Cursors.Default;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 整点提醒同样不进截图/录屏
            try { Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); } catch { }
        }

        /// <summary>percent 为不透明度百分比，0 全透明，100 完全不透</summary>
        public void SetOpacityPercent(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            SetOpacityAlpha((int)Math.Round(255.0 * percent / 100.0));
        }

        /// <summary>直接设置 0-255 的图层 alpha，供淡出动画逐帧使用，避免百分比取整造成台阶</summary>
        public void SetOpacityAlpha(int alpha)
        {
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            Native.SetLayeredWindowAttributes(Handle, 0, (byte)alpha, Native.LWA_ALPHA);
        }

        public void SetTimeText(string text)
        {
            if (text == timeText) return;
            timeText = text;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (SolidBrush bg = new SolidBrush(shade))
            {
                g.FillRectangle(bg, ClientRectangle);
            }

            bool dark = ClockRenderer.IsDark(shade);
            float size = Math.Min(ClientSize.Height * 0.36f, ClientSize.Width * 0.155f);
            if (size < 48f) size = 48f;
            size *= timeScale / 100f;
            // 放大后仍要保证时间不会横向溢出屏幕；带秒时字符更多，上限更保守
            float maxSize = ClientSize.Width * (timeText.Length > 5 ? 0.20f : 0.30f);
            if (size > maxSize) size = maxSize;

            using (Font font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat sf = new StringFormat())
            using (SolidBrush fore = new SolidBrush(dark ? Color.White : Color.Black))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                RectangleF area = new RectangleF(0f, 0f, ClientSize.Width, ClientSize.Height);
                g.DrawString(timeText, font, fore, area, sf);
            }
        }
    }

}
