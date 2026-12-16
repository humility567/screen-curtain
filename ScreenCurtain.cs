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

// 之前 exe 的文件版本一直是 0.0.0.0、描述为空，资源管理器属性里看不出这是什么。
[assembly: System.Reflection.AssemblyTitle("电脑幕布")]
[assembly: System.Reflection.AssemblyDescription("遮屏幕布 + 整点提醒")]
[assembly: System.Reflection.AssemblyProduct("电脑幕布")]
[assembly: System.Reflection.AssemblyVersion("1.9.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.9.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.9.2")]
[assembly: System.Reflection.AssemblyCopyright("MIT License")]

namespace ScreenCurtainTool
{
    internal static class Native
    {
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int GWL_EXSTYLE = -20;

        public const uint LWA_ALPHA = 0x00000002;

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_NOREPEAT = 0x4000;

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_FRAMECHANGED = 0x0020;
        public const uint GW_OWNER = 4;

        // 让窗口不进入屏幕截图/录屏（Windows 10 2004+）
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        [DllImport("user32.dll")]
        public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

        public const int SW_RESTORE = 9;
        public const int SW_HIDE = 0;

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int RegisterWindowMessage(string lpString);

        // Windows 10 1607+；老系统没有这个导出，调用处必须兜住
        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hWnd);

        public const uint GW_HWNDPREV = 3;
    }

    /// <summary>
    /// 自绘用的 DPI 换算。WinForms 只会按 DPI 缩放控件的 Bounds 和 Point 字号，
    /// OnPaint 里那些硬编码像素（分割线、色条、九宫格间距……）不会跟着变，
    /// 所以统一按“窗口当前实际 DPI / 96”算一遍。100% 缩放下结果与原值完全一致。
    /// </summary>
    internal static class Ui
    {
        public static float ScaleOf(Control c)
        {
            if (c != null && c.IsHandleCreated)
            {
                try
                {
                    uint dpi = Native.GetDpiForWindow(c.Handle);
                    if (dpi > 0) return dpi / 96f;
                }
                catch (Exception ex) { Program.LogOnce("DPI:GetDpiForWindow 不可用（老系统）", ex); }
            }
            return 1f;
        }

        public static int Px(Graphics g, float value)
        {
            float s = g == null ? 1f : g.DpiX / 96f;
            int v = (int)Math.Round(value * s);
            if (v < 1 && value > 0) v = 1;
            return v;
        }
    }

    internal class CurtainSettings
    {
        public Color CurtainColor = Color.Black;
        public int Transparency = 25;      // 0 - 95，数值越大越透明
        public string ScreenKey = "ALL";   // "ALL" 或显示器设备名
        public bool ShowClock = true;
        public bool ShowSeconds = true;
        public bool ShowHint = true;
        public bool ClickThrough = true;
        public int ClockPos = 4;           // 0-8，九宫格：左上 … 右下
        public int TimeScale = 100;        // 幕布时钟字号百分比，50 - 200
        public int ReminderTimeScale = 100; // 整点提醒字号百分比，50 - 200；与幕布时钟分开
        public bool ReminderShowSeconds = false; // 整点提醒是否显示秒

        // 整点提醒
        public bool ReminderOn = false;    // 每到整点弹一次提醒
        public bool ReminderChime = false; // 提醒时放一段钢琴三音
        public int ReminderSeconds = 7;    // 提醒从出现到完全消失的秒数（全程匀速淡出）
        public int ReminderOpacity = 88;   // 提醒幕布浓度，10 - 100，越大越不透明
        public string ReminderScreenKey = ""; // "ALL" 或显示器设备名；空 = 跟随幕布的显示屏幕
        public Color ReminderColor = Color.Empty; // 提醒幕布自己的颜色；Empty = 尚未初始化，取幕布颜色
    }

    /// <summary>九宫格位置换算 + 时钟绘制，幕布和预览共用同一套逻辑</summary>
    internal static class ClockRenderer
    {
        public static string Text(CurtainSettings s)
        {
            return s.ShowSeconds ? DateTime.Now.ToString("HH:mm:ss") : DateTime.Now.ToString("HH:mm");
        }

        public static StringAlignment Horizontal(int pos)
        {
            int col = pos % 3;
            if (col == 0) return StringAlignment.Near;
            if (col == 1) return StringAlignment.Center;
            return StringAlignment.Far;
        }

        public static StringAlignment Vertical(int pos)
        {
            int row = pos / 3;
            if (row == 0) return StringAlignment.Near;
            if (row == 1) return StringAlignment.Center;
            return StringAlignment.Far;
        }

        public static Font CreateFont(float pixelSize)
        {
            return new Font("Segoe UI", pixelSize, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        /// <summary>font 由调用方持有并复用：幕布每秒重绘时不重复创建 GDI 字体句柄</summary>
        public static void DrawClock(Graphics g, RectangleF area, CurtainSettings s, Font font, float marginX, float marginY)
        {
            string text = Text(s);
            bool dark = IsDark(s.CurtainColor);

            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = Horizontal(s.ClockPos);
                sf.LineAlignment = Vertical(s.ClockPos);
                sf.FormatFlags = StringFormatFlags.NoWrap;

                RectangleF rect = new RectangleF(
                    area.X + marginX,
                    area.Y + marginY,
                    Math.Max(1f, area.Width - marginX * 2f),
                    Math.Max(1f, area.Height - marginY * 2f));

                RectangleF shadowRect = rect;
                shadowRect.Offset(0, Math.Max(2f, font.Size * 0.03f));

                using (SolidBrush shadow = new SolidBrush(dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(60, 255, 255, 255)))
                {
                    g.DrawString(text, font, shadow, shadowRect, sf);
                }
                using (SolidBrush fore = new SolidBrush(dark ? Color.White : Color.Black))
                {
                    g.DrawString(text, font, fore, rect, sf);
                }
            }
        }

        public static bool IsDark(Color c)
        {
            double luminance = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            return luminance < 0.55;
        }

        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal class CurtainForm : Form
    {
        private readonly CurtainSettings settings;
        private readonly Timer clockTimer;

        // 重绘只在“文字真的变了”的那一帧发生，所以这些资源可以一直复用，不必每帧重建
        private string lastClockText = "";
        private SolidBrush bgBrush;
        private Font clockFont;
        private float clockFontSize;

        /// <summary>鼠标穿透关闭时，右键幕布发出求救：请面板撤掉所有幕布</summary>
        public event EventHandler RescueRequested;

        public CurtainForm(Screen screen, CurtainSettings settings)
        {
            this.settings = settings;

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = screen.Bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = settings.CurtainColor;
            Cursor = Cursors.Default;

            clockTimer = new Timer();
            clockTimer.Tick += clockTimer_Tick;
            lastClockText = ClockRenderer.Text(settings);
            RestartClockTimer();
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
                if (sc != null && Bounds != sc.Bounds) Bounds = sc.Bounds;
            }
            catch (Exception ex) { Program.LogOnce("幕布:WM_DPICHANGED 重置边界失败", ex); }
            ApplyClock();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            // 只有鼠标穿透关闭时幕布才收得到鼠标事件：右键 = 应急撤掉幕布
            if (!settings.ClickThrough && e.Button == MouseButtons.Right && RescueRequested != null)
            {
                RescueRequested(this, EventArgs.Empty);
            }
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
            ApplyAlpha();
            // 截图/录屏里不出现幕布，看到的是幕布下面的真实内容
            try { Native.SetWindowDisplayAffinity(Handle, Native.WDA_EXCLUDEFROMCAPTURE); } catch { }
        }

        public void ApplyAlpha()
        {            int t = settings.Transparency;
            if (t < 0) t = 0;
            if (t > 95) t = 95;
            byte alpha = (byte)Math.Round(255.0 * (100 - t) / 100.0);
            if (alpha < 1) alpha = 1;
            Native.SetLayeredWindowAttributes(Handle, 0, alpha, Native.LWA_ALPHA);
        }

        public void ApplyColor()
        {
            BackColor = settings.CurtainColor;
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
                if (bgBrush == null || bgBrush.Color.ToArgb() != settings.CurtainColor.ToArgb())
                {
                    if (bgBrush != null) bgBrush.Dispose();
                    bgBrush = new SolidBrush(settings.CurtainColor);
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
                    ClockFont(size), ClientSize.Width * 0.05f, ClientSize.Height * 0.08f);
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

    internal class ScreenChoice
    {
        public string Key;
        public string Text;

        public ScreenChoice(string key, string text)
        {
            Key = key;
            Text = text;
        }

        public override string ToString()
        {
            return Text;
        }
    }

    /// <summary>把用户的设置记在 %APPDATA%\电脑幕布\settings.ini，下次打开沿用</summary>
    internal static class SettingsStore
    {
        /// <summary>上一次写盘失败的原因；成功后置回 null。面板据此给用户弹一次提示。</summary>
        internal static string LastSaveError;

        private static string FilePath
        {
            get
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "电脑幕布");
                return System.IO.Path.Combine(dir, "settings.ini");
            }
        }

        public static void Load(CurtainSettings s)
        {
            try
            {
                if (!System.IO.File.Exists(FilePath)) return;
                string[] lines = System.IO.File.ReadAllLines(FilePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    string k = line.Substring(0, idx).Trim();
                    string v = line.Substring(idx + 1).Trim();
                    switch (k)
                    {
                        case "Color": s.CurtainColor = ParseColor(v, s.CurtainColor); break;
                        case "Transparency":
                            {
                                int t;
                                if (int.TryParse(v, out t)) s.Transparency = Math.Max(0, Math.Min(95, t));
                                break;
                            }
                        case "Screen": if (v.Length > 0) s.ScreenKey = v; break;
                        case "ShowClock": s.ShowClock = v == "1"; break;
                        case "ShowSeconds": s.ShowSeconds = v == "1"; break;
                        case "ShowHint": s.ShowHint = v == "1"; break;
                        case "ClickThrough": s.ClickThrough = v == "1"; break;
                        case "ClockPos":
                            {
                                int p;
                                if (int.TryParse(v, out p) && p >= 0 && p <= 8) s.ClockPos = p;
                                break;
                            }
                        case "TimeScale":
                            {
                                int scale;
                                if (int.TryParse(v, out scale)) s.TimeScale = Math.Max(50, Math.Min(200, scale));
                                break;
                            }
                        case "ReminderTimeScale":
                            {
                                int scale;
                                if (int.TryParse(v, out scale)) s.ReminderTimeScale = Math.Max(50, Math.Min(200, scale));
                                break;
                            }
                        case "ReminderShowSeconds": s.ReminderShowSeconds = v == "1"; break;
                        case "ReminderOn": s.ReminderOn = v == "1"; break;
                        case "ReminderChime": s.ReminderChime = v == "1"; break;
                        case "ReminderScreen": if (v.Length > 0) s.ReminderScreenKey = v; break;
                        case "ReminderColor": s.ReminderColor = v.Length > 0 ? ParseColor(v, s.CurtainColor) : Color.Empty; break;
                        case "ReminderSeconds":
                            {
                                int sec;
                                if (int.TryParse(v, out sec) && sec >= 2 && sec <= 60) s.ReminderSeconds = sec;
                                break;
                            }
                        case "ReminderOpacity":
                            {
                                int op;
                                if (int.TryParse(v, out op)) s.ReminderOpacity = Math.Max(10, Math.Min(100, op));
                                break;
                            }
                    }
                }
                // 老配置没有 ReminderScreen：默认跟随幕布的显示屏幕，保持原有行为
                if (string.IsNullOrEmpty(s.ReminderScreenKey)) s.ReminderScreenKey = s.ScreenKey;
                // 老配置没有 ReminderColor：第一次取当前幕布颜色作为提醒自己的颜色，之后两套颜色互不影响
                if (s.ReminderColor.IsEmpty) s.ReminderColor = s.CurtainColor;
            }
            catch (Exception ex) { Program.LogOnce("配置:读取失败（已回退默认值）", ex); }
        }

        public static void Save(CurtainSettings s)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(FilePath);
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                string[] lines = new string[]
                {
                    "Color=" + s.CurtainColor.R.ToString("X2") + s.CurtainColor.G.ToString("X2") + s.CurtainColor.B.ToString("X2"),
                    "Transparency=" + s.Transparency,
                    "Screen=" + s.ScreenKey,
                    "ShowClock=" + (s.ShowClock ? "1" : "0"),
                    "ShowSeconds=" + (s.ShowSeconds ? "1" : "0"),
                    "ShowHint=" + (s.ShowHint ? "1" : "0"),
                    "ClickThrough=" + (s.ClickThrough ? "1" : "0"),
                    "ClockPos=" + s.ClockPos,
                    "TimeScale=" + s.TimeScale,
                    "ReminderTimeScale=" + s.ReminderTimeScale,
                    "ReminderShowSeconds=" + (s.ReminderShowSeconds ? "1" : "0"),
                    "ReminderOn=" + (s.ReminderOn ? "1" : "0"),
                    "ReminderChime=" + (s.ReminderChime ? "1" : "0"),
                    "ReminderScreen=" + s.ReminderScreenKey,
                    "ReminderColor=" + (s.ReminderColor.IsEmpty ? "" : s.ReminderColor.R.ToString("X2") + s.ReminderColor.G.ToString("X2") + s.ReminderColor.B.ToString("X2")),
                    "ReminderSeconds=" + s.ReminderSeconds,
                    "ReminderOpacity=" + s.ReminderOpacity
                };
                // 先写临时文件再整体替换：中途断电/被杀进程时，宁可留着上一份完整配置，
                // 也不要把 settings.ini 写成半截（否则下次启动会读到一堆默认值）。
                string tmp = FilePath + ".tmp";
                System.IO.File.WriteAllLines(tmp, lines, System.Text.Encoding.UTF8);
                if (System.IO.File.Exists(FilePath)) System.IO.File.Replace(tmp, FilePath, null);
                else System.IO.File.Move(tmp, FilePath);
                LastSaveError = null;
            }
            catch (Exception ex)
            {
                // 写盘失败最坑：界面上看着改了，一重启全回默认值。留痕并由面板弹一次提示。
                LastSaveError = ex.Message;
                Program.LogOnce("配置:写入失败", ex);
            }
        }

        private static Color ParseColor(string v, Color fallback)
        {
            try
            {
                int rgb = Convert.ToInt32(v, 16);
                return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            }
            catch { return fallback; }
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

    /// <summary>提示音：内存里合成一段钢琴三音下行（E4→C4→A3，A2 垫底），不依赖外部音频文件</summary>
    internal static class Chime
    {
        private const int Rate = 44100;
        private const double Length = 5.6;
        private const double PeakTarget = 0.130;
        private static SoundPlayer player;

        public static void Play()
        {
            try
            {
                if (player == null)
                {
                    MemoryStream ms = BuildWav();
                    player = new SoundPlayer(ms);
                    player.Load();
                }
                player.Play();
            }
            catch (Exception ex) { Program.LogOnce("提示音:播放失败", ex); }
        }

        private static MemoryStream BuildWav()
        {
            int samples = (int)Math.Round(Rate * Length);
            double[] buffer = new double[samples];

            Note(buffer, 329.63, 0.00, 2.5, 1.00);  // E4
            Note(buffer, 261.63, 0.34, 2.5, 0.95);  // C4
            Note(buffer, 220.00, 0.68, 2.8, 0.92);  // A3
            Note(buffer, 110.00, 0.72, 3.2, 0.55);  // A2 垫底

            Echo(buffer, 0.18, 0.26);
            Echo(buffer, 0.36, 0.15);
            Echo(buffer, 0.55, 0.08);

            double peak = 0.0;
            for (int i = 0; i < samples; i++)
            {
                double v = Math.Abs(buffer[i]);
                if (v > peak) peak = v;
            }
            double gain = peak > 0.0001 ? PeakTarget / peak : 0.0;
            if (gain > 1.0) gain = 1.0;

            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            int dataBytes = samples * 2;
            Tag(w, "RIFF");
            w.Write(36 + dataBytes);
            Tag(w, "WAVE");
            Tag(w, "fmt ");
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(Rate);
            w.Write(Rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            Tag(w, "data");
            w.Write(dataBytes);

            for (int i = 0; i < samples; i++)
            {
                double v = buffer[i] * gain;
                if (v > 1.0) v = 1.0;
                if (v < -1.0) v = -1.0;
                short s = (short)Math.Round(v * 32767.0);
                w.Write(s);
            }

            w.Flush();
            ms.Position = 0;
            return ms;
        }

        private static void Tag(BinaryWriter w, string fourcc)
        {
            w.Write(System.Text.Encoding.ASCII.GetBytes(fourcc));
        }

        private static void Note(double[] buffer, double freq, double start, double ring, double volume)
        {
            int begin = (int)Math.Round(start * Rate);
            int count = (int)Math.Round(ring * Rate);
            double[] gains = new double[] { 1.00, 0.40, 0.19, 0.10, 0.05 };
            double[] decays = new double[] { 0.58, 1.30, 2.05, 2.85, 3.70 };

            for (int h = 0; h < gains.Length; h++)
            {
                double f = freq * (h + 1);
                if (f > Rate / 2.2) break;
                double amp = volume * gains[h];
                for (int i = 0; i < count; i++)
                {
                    int idx = begin + i;
                    if (idx < 0 || idx >= buffer.Length) continue;
                    double t = (double)i / Rate;
                    double attack = Math.Min(1.0, t / 0.006);
                    double env = attack * Math.Exp(-t / decays[h]);
                    buffer[idx] += amp * env * Math.Sin(2.0 * Math.PI * f * t);
                }
            }
        }

        private static void Echo(double[] buffer, double delay, double amount)
        {
            int offset = (int)Math.Round(delay * Rate);
            for (int i = buffer.Length - 1; i >= offset; i--)
            {
                buffer[i] += buffer[i - offset] * amount;
            }
        }
    }

    /// <summary>一次提醒：出现即满浓度，随后从第一毫秒到消失全程同一个速度线性淡出，可同时覆盖多块屏</summary>
    internal class ReminderSession
    {
        private readonly int opacityPercent;   // 不透明度百分比，来自整点提醒的独立浓度设置
        private readonly int startAlpha;       // 起始 0-255 图层 alpha，淡出直接在这个值上做
        private readonly int durationMs;       // 从出现到完全消失的总时长
        private readonly bool showSeconds;
        private string lastText;

        private readonly List<ReminderForm> forms = new List<ReminderForm>();
        private readonly Timer timer;
        private readonly DateTime startedAt;
        private bool closed;
        private Timer cleanupTimer;

        public DateTime ClosedAt { get; private set; }

        public ReminderSession(IEnumerable<Screen> screens, Color color, string text, int seconds, int opacity, int timeScale, bool showSeconds)
        {
            durationMs = Math.Max(2, seconds) * 1000;
            opacityPercent = Math.Max(10, Math.Min(100, opacity));
            startAlpha = (int)Math.Round(255.0 * opacityPercent / 100.0);
            this.showSeconds = showSeconds;
            lastText = text;

            foreach (Screen sc in screens)
            {
                ReminderForm f = new ReminderForm(sc, color, text, timeScale);
                f.SetOpacityAlpha(0);   // 先把句柄建好并压到全透明，避免 Show 的第一帧闪满色
                f.Show();
                f.SetOpacityAlpha(startAlpha);   // 不做淡入，直接满浓度出现
                forms.Add(f);
            }

            startedAt = DateTime.Now;
            timer = new Timer();
            timer.Interval = 15;
            timer.Tick += Tick;
            timer.Start();
        }

        public bool IsClosed { get { return closed; } }

        public void RaiseTop()
        {
            for (int i = 0; i < forms.Count; i++)
            {
                try
                {
                    Native.SetWindowPos(forms[i].Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
                catch (Exception ex) { Program.LogOnce("幕布:置顶失败", ex); }
            }
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            ClosedAt = DateTime.Now;
            try { timer.Stop(); timer.Dispose(); } catch { }
            StopCleanupTimer();
            HideForms();
            DisposeForms();
        }

        /// <summary>淡出到 0 后先隐藏，留一帧给 DWM 提交透明状态，再销毁窗口；避免关窗瞬间闪一下</summary>
        private void FinishFadeOut()
        {
            if (closed) return;
            closed = true;
            ClosedAt = DateTime.Now;
            try { timer.Stop(); timer.Dispose(); } catch { }
            HideForms();
            if (cleanupTimer == null)
            {
                cleanupTimer = new Timer();
                cleanupTimer.Interval = 80;
                cleanupTimer.Tick += delegate
                {
                    StopCleanupTimer();
                    DisposeForms();
                };
            }
            cleanupTimer.Start();
        }

        private void StopCleanupTimer()
        {
            if (cleanupTimer == null) return;
            try { cleanupTimer.Stop(); cleanupTimer.Dispose(); } catch { }
            cleanupTimer = null;
        }

        private void HideForms()
        {
            for (int i = 0; i < forms.Count; i++)
            {
                try
                {
                    if (forms[i].IsHandleCreated) Native.ShowWindow(forms[i].Handle, Native.SW_HIDE);
                }
                catch (Exception ex) { Program.LogOnce("幕布:隐藏失败", ex); }
            }
        }

        private void DisposeForms()
        {
            for (int i = 0; i < forms.Count; i++)
            {
                try { forms[i].Close(); forms[i].Dispose(); } catch { }
            }
            forms.Clear();
        }

        private void Tick(object sender, EventArgs e)
        {
            if (closed) return;
            double t = (DateTime.Now - startedAt).TotalMilliseconds / durationMs;
            if (t >= 1.0) { ApplyAlpha(0); FinishFadeOut(); return; }

            if (showSeconds)
            {
                string nowText = DateTime.Now.ToString("HH:mm:ss");
                if (nowText != lastText)
                {
                    lastText = nowText;
                    for (int i = 0; i < forms.Count; i++)
                    {
                        try { forms[i].SetTimeText(nowText); } catch { }
                    }
                }
            }

            // 线性：起点到终点速度完全一致；直接用 0-255 alpha，避免百分比取整形成阶梯
            int alpha = (int)Math.Round(startAlpha * (1.0 - t));
            ApplyAlpha(alpha);
        }

        private void ApplyAlpha(int alpha)
        {
            for (int i = 0; i < forms.Count; i++)
            {
                try { forms[i].SetOpacityAlpha(alpha); } catch { }
            }
        }
    }

    /// <summary>带标题、强调色条和圆角描边的分组卡片，用来把不同功能分成清晰的层</summary>
    internal class CardPanel : Panel
    {
        public string Title = "";
        public string Subtitle = "";
        public bool ShowHeader = true;
        public Color Accent = Color.FromArgb(0, 120, 212);

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width > 8 && Height > 8)
            {
                using (Graphics g = CreateGraphics())
                using (GraphicsPath path = RoundedRect(new Rectangle(0, 0, Width, Height), Ui.Px(g, 8)))
                {
                    Region old = Region;
                    Region = new Region(path);
                    if (old != null) old.Dispose();
                }
            }
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            int edge = Ui.Px(e.Graphics, 1);
            int radius = Ui.Px(e.Graphics, 8);
            using (GraphicsPath path = RoundedRect(new Rectangle(edge, edge, Width - edge * 2, Height - edge * 2), radius))
            using (Pen pen = new Pen(Color.FromArgb(225, 225, 225)))
            {
                e.Graphics.DrawPath(pen, path);
            }

            if (!ShowHeader) return;

            int lineY = Ui.Px(e.Graphics, 38);
            using (Pen divider = new Pen(Color.FromArgb(238, 238, 238)))
            {
                e.Graphics.DrawLine(divider, Ui.Px(e.Graphics, 16), lineY, Width - Ui.Px(e.Graphics, 17), lineY);
            }

            using (SolidBrush accent = new SolidBrush(Accent))
            {
                e.Graphics.FillRectangle(accent, Ui.Px(e.Graphics, 16), Ui.Px(e.Graphics, 15),
                    Ui.Px(e.Graphics, 3), Ui.Px(e.Graphics, 16));
            }

            using (Font titleFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold, GraphicsUnit.Point))
            using (SolidBrush titleBrush = new SolidBrush(Color.FromArgb(32, 32, 32)))
            {
                e.Graphics.DrawString(Title, titleFont, titleBrush, Ui.Px(e.Graphics, 26), Ui.Px(e.Graphics, 11));
            }

            if (Subtitle.Length > 0)
            {
                using (Font subFont = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point))
                using (SolidBrush subBrush = new SolidBrush(Color.FromArgb(130, 130, 130)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Far;
                    sf.LineAlignment = StringAlignment.Near;
                    int left = Ui.Px(e.Graphics, 140);
                    e.Graphics.DrawString(Subtitle, subFont, subBrush,
                        new RectangleF(left, Ui.Px(e.Graphics, 16), Width - left - Ui.Px(e.Graphics, 16), Ui.Px(e.Graphics, 20)), sf);
                }
            }
        }
    }

    internal class ControlPanel : Form
    {
        private const int HOTKEY_TOGGLE = 0x1001;
        private const int HOTKEY_QUIT = 0x1002;
        private const int HOTKEY_PANEL = 0x1003;

        private static readonly Color Accent = Color.FromArgb(0, 120, 212);
        private static readonly Color BorderGray = Color.FromArgb(206, 206, 206);
        private static readonly Color TextGray = Color.FromArgb(110, 110, 110);
        private static readonly Color TextDark = Color.FromArgb(38, 38, 38);
        private static readonly Color FormBg = Color.FromArgb(248, 248, 248);

        private static readonly Color[] Presets = new Color[]
        {
            Color.FromArgb(0, 0, 0),
            Color.FromArgb(32, 32, 32),
            Color.FromArgb(64, 64, 64),
            Color.FromArgb(128, 128, 128),
            Color.FromArgb(255, 255, 255),
            Color.FromArgb(11, 37, 69),
            Color.FromArgb(14, 59, 46),
            Color.FromArgb(240, 232, 214)
        };

        private const string AppVersion = "1.9.2";

        // 整点过了这么久还没弹，就不再补弹（睡眠唤醒、系统卡顿在 1 分钟内仍然照弹）
        private const double ReminderGraceSeconds = 60.0;

        private readonly CurtainSettings settings = new CurtainSettings();
        private readonly List<CurtainForm> curtains = new List<CurtainForm>();
        private readonly List<Button> swatches = new List<Button>();
        private readonly List<Button> reminderSwatches = new List<Button>();

        private CurtainPreview preview;
        private PositionPad posPad;
        private ComboBox cboScreen;
        private TrackBar tbTransparency;
        private Label lblTransparencyValue;
        private TrackBar tbClockSize;
        private Label lblClockSizeValue;
        private Label lblHotkey;
        private CheckBox chkClock;
        private CheckBox chkSeconds;
        private CheckBox chkHint;
        private CheckBox chkClickThrough;
        private CheckBox chkCurtainOn;
        private CheckBox chkAutoStart;
        private CheckBox chkReminder;
        private CheckBox chkChime;
        private ComboBox cboReminderSeconds;
        private ComboBox cboReminderScreen;
        private CheckBox chkReminderShowSeconds;
        private TrackBar tbReminderSize;
        private Label lblReminderSizeValue;
        private TrackBar tbReminderOpacity;
        private Label lblReminderOpacityValue;
        private Button btnReminderCustom;
        private Button btnCustom;
        private Label lblReminderNext;
        private Label reminderDot;
        private Button btnReminderPreview;
        private Timer reminderTimer;
        private ReminderSession reminderSession;
        private string lastReminderHour = "";
        private DateTime nextReminderAt = DateTime.MinValue;   // 下一个整点的时间戳；MinValue = 还没排定
        private Timer saveTimer;                                // 设置写盘防抖
        private string panelHotkeyText = "Ctrl+Alt+P";
        private Timer keepOnTopTimer;
        private ToolTip tips;
        private NotifyIcon tray;
        private bool exiting;
        private bool balloonShown;
        private bool ready;
        private bool startHidden;
        private bool suppressAutoStartEvent;
        private bool suppressCurtainCheck;
        private bool suppressScreenEvents;
        private bool suppressClickThroughPrompt;
        private bool saveErrorWarned;

        public ControlPanel() : this(false)
        {
        }

        public ControlPanel(bool startHiddenInTray)
        {
            startHidden = startHiddenInTray;
            SettingsStore.Load(settings);
            if (settings.ReminderColor.IsEmpty) settings.ReminderColor = settings.CurtainColor;

            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            Text = "电脑幕布  v" + AppVersion;
            BackColor = FormBg;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(760, 752);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = false;

            // 开机自启时不弹面板，直接缩到托盘：先设成全透明，出现后立刻藏起来，避免窗口闪一下
            if (startHidden) Opacity = 0;

            BuildUi();
            LoadSettingsToUi();
            ready = true;

            reminderTimer = new Timer();
            reminderTimer.Interval = 1000;
            reminderTimer.Tick += reminderTimer_Tick;
            reminderTimer.Start();
        }

        // ---------- 构建界面 ----------

        private Label SectionLabel(string text, int x, int y)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Location = new Point(x, y);
            lbl.AutoSize = true;
            lbl.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold, GraphicsUnit.Point);
            lbl.ForeColor = TextDark;
            lbl.BackColor = Color.Transparent;
            return lbl;
        }

        private Label FieldLabel(string text, int x, int y)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Location = new Point(x, y);
            lbl.AutoSize = true;
            lbl.ForeColor = Color.FromArgb(70, 70, 70);
            lbl.BackColor = Color.Transparent;
            return lbl;
        }

        private static void StyleSecondary(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = BorderGray;
            b.BackColor = Color.FromArgb(252, 252, 252);
            b.ForeColor = TextDark;
            b.Cursor = Cursors.Hand;
        }

        private CheckBox MakeCheck(string text, int x, int y, int width)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.Location = new Point(x, y);
            c.Size = new Size(width, 26);
            c.AutoSize = false;
            c.BackColor = Color.Transparent;
            c.ForeColor = TextDark;
            c.CheckedChanged += OnAnyChanged;
            return c;
        }

        private void BuildUi()
        {
            tips = new ToolTip();
            tips.AutoPopDelay = 8000;
            tips.InitialDelay = 400;

            // ================= 卡片一：屏幕幕布 =================
            CardPanel cardCurtain = new CardPanel();
            cardCurtain.Title = "屏幕幕布";
            cardCurtain.Subtitle = "遮屏不挡鼠标 · 颜色 / 透明度 / 时钟";
            cardCurtain.Accent = Accent;
            cardCurtain.Location = new Point(12, 12);
            cardCurtain.Size = new Size(362, 600);
            Controls.Add(cardCurtain);

            chkCurtainOn = MakeCheck("显示幕布", 16, 42, 330);
            chkCurtainOn.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
            chkCurtainOn.CheckedChanged -= OnAnyChanged;
            chkCurtainOn.CheckedChanged += chkCurtainOn_CheckedChanged;
            cardCurtain.Controls.Add(chkCurtainOn);
            tips.SetToolTip(chkCurtainOn, "勾上立刻铺幕布，取消立刻撤掉；与右边的整点提醒互不影响，可以只开其中一个");

            preview = new CurtainPreview(settings);
            preview.Location = new Point(16, 76);
            preview.Size = new Size(330, 150);
            preview.PositionPicked += delegate { OnPreviewPicked(); };
            cardCurtain.Controls.Add(preview);
            tips.SetToolTip(preview, "点击预览图中任意位置，即可把时钟摆到那块区域");

            Label caption = new Label();
            caption.Text = "点击预览图，把时钟摆到对应位置";
            caption.Location = new Point(16, 232);
            caption.AutoSize = true;
            caption.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            caption.ForeColor = TextGray;
            caption.BackColor = Color.Transparent;
            cardCurtain.Controls.Add(caption);

            // ---- 颜色 ----
            cardCurtain.Controls.Add(SectionLabel("幕布颜色", 16, 258));

            int x = 16;
            for (int i = 0; i < Presets.Length; i++)
            {
                Color c = Presets[i];
                Button b = new Button();
                b.Size = new Size(26, 26);
                b.Location = new Point(x, 278);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = BorderGray;
                b.BackColor = c;
                b.TabStop = false;
                b.Cursor = Cursors.Hand;
                b.Tag = c;
                b.Click += swatch_Click;
                cardCurtain.Controls.Add(b);
                swatches.Add(b);
                x += 31;
            }

            btnCustom = new Button();
            btnCustom.Text = "自定义";
            btnCustom.Location = new Point(262, 277);
            btnCustom.Size = new Size(82, 28);
            btnCustom.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnCustom.FlatStyle = FlatStyle.Flat;
            btnCustom.FlatAppearance.BorderSize = 1;
            btnCustom.FlatAppearance.BorderColor = BorderGray;
            btnCustom.BackColor = Color.FromArgb(252, 252, 252);
            btnCustom.ForeColor = TextDark;
            btnCustom.Cursor = Cursors.Hand;
            btnCustom.Click += btnCustom_Click;
            cardCurtain.Controls.Add(btnCustom);
            tips.SetToolTip(btnCustom, "打开调色板，任意指定幕布颜色");

            // ---- 透明度 ----
            cardCurtain.Controls.Add(FieldLabel("透明度", 16, 316));

            lblTransparencyValue = new Label();
            lblTransparencyValue.Text = "25%";
            lblTransparencyValue.Location = new Point(250, 316);
            lblTransparencyValue.Size = new Size(76, 20);
            lblTransparencyValue.TextAlign = ContentAlignment.MiddleRight;
            lblTransparencyValue.ForeColor = TextDark;
            lblTransparencyValue.BackColor = Color.Transparent;
            cardCurtain.Controls.Add(lblTransparencyValue);

            tbTransparency = new TrackBar();
            tbTransparency.Minimum = 0;
            tbTransparency.Maximum = 95;
            tbTransparency.TickFrequency = 5;
            tbTransparency.SmallChange = 5;
            tbTransparency.LargeChange = 10;
            tbTransparency.Location = new Point(12, 332);
            tbTransparency.Size = new Size(336, 42);
            tbTransparency.ValueChanged += tbTransparency_ValueChanged;
            cardCurtain.Controls.Add(tbTransparency);
            tips.SetToolTip(tbTransparency, "数值越大越透明：0 完全不透，95 几乎看不见");

            // ---- 屏幕 ----
            cardCurtain.Controls.Add(FieldLabel("显示屏幕", 16, 378));

            cboScreen = new ComboBox();
            cboScreen.DropDownStyle = ComboBoxStyle.DropDownList;
            cboScreen.FlatStyle = FlatStyle.Standard;
            cboScreen.Location = new Point(16, 398);
            cboScreen.Size = new Size(330, 30);
            cboScreen.SelectedIndexChanged += cboScreen_SelectedIndexChanged;
            cboScreen.DropDown += Combo_DropDown;
            cboScreen.DropDownClosed += Combo_DropDownClosed;
            cardCurtain.Controls.Add(cboScreen);
            tips.SetToolTip(cboScreen, "只盖一块屏或多屏全盖");

            // ---- 时钟 ----
            Panel lineCurtain = new Panel();
            lineCurtain.BackColor = Color.FromArgb(236, 236, 236);
            lineCurtain.Location = new Point(16, 436);
            lineCurtain.Size = new Size(330, 1);
            cardCurtain.Controls.Add(lineCurtain);

            cardCurtain.Controls.Add(SectionLabel("幕布时钟", 16, 444));

            chkClock = MakeCheck("显示时间", 16, 464, 100);
            chkSeconds = MakeCheck("显示秒", 124, 464, 90);
            chkHint = MakeCheck("显示快捷键提示", 16, 492, 200);
            chkClickThrough = MakeCheck("鼠标穿透（不挡操作）", 16, 518, 222);

            cardCurtain.Controls.Add(chkClock);
            cardCurtain.Controls.Add(chkSeconds);
            cardCurtain.Controls.Add(chkHint);
            cardCurtain.Controls.Add(chkClickThrough);

            Label lblClockSize = FieldLabel("时间大小", 16, 546);
            cardCurtain.Controls.Add(lblClockSize);

            lblClockSizeValue = new Label();
            lblClockSizeValue.Text = "100%";
            lblClockSizeValue.Location = new Point(292, 554);
            lblClockSizeValue.Size = new Size(52, 20);
            lblClockSizeValue.TextAlign = ContentAlignment.MiddleRight;
            lblClockSizeValue.ForeColor = TextDark;
            lblClockSizeValue.BackColor = Color.Transparent;
            cardCurtain.Controls.Add(lblClockSizeValue);

            tbClockSize = new TrackBar();
            tbClockSize.Minimum = 50;
            tbClockSize.Maximum = 200;
            tbClockSize.TickStyle = TickStyle.None;
            tbClockSize.SmallChange = 5;
            tbClockSize.LargeChange = 10;
            tbClockSize.Location = new Point(84, 544);
            tbClockSize.Size = new Size(208, 38);
            tbClockSize.ValueChanged += tbClockSize_ValueChanged;
            cardCurtain.Controls.Add(tbClockSize);
            tips.SetToolTip(tbClockSize, "幕布时钟的字号：50% 到 200%，与整点提醒分别设置");
            tips.SetToolTip(lblClockSize, "幕布时钟的字号：50% 到 200%，与整点提醒分别设置");

            tips.SetToolTip(chkClock, "在幕布上叠加一个时钟");
            tips.SetToolTip(chkSeconds, "时分秒，不勾只显示时分");
            tips.SetToolTip(chkHint, "幕布底部那行很淡的快捷键说明，正式场合可以关掉");
            tips.SetToolTip(chkClickThrough, "开启后幕布不吃鼠标，点哪里都还是落在下面真实的窗口上；关掉后幕布会挡住点击，此时右键幕布可应急撤掉，关闭面板也会自动恢复穿透");

            posPad = new PositionPad();
            posPad.Caption = "时钟位置";
            posPad.Location = new Point(246, 444);
            posPad.Size = new Size(84, 100);
            posPad.SelectedChanged += delegate { OnPadChanged(); };
            cardCurtain.Controls.Add(posPad);
            tips.SetToolTip(posPad, "九宫格：把时钟摆到左上 … 右下任意位置");

            // ================= 卡片二：整点时间提醒 =================
            CardPanel cardReminder = new CardPanel();
            cardReminder.Title = "整点时间提醒";
            cardReminder.Subtitle = "独立屏幕/颜色/字号 · 匀速淡出";
            cardReminder.Accent = Color.FromArgb(14, 124, 102);
            cardReminder.Location = new Point(386, 12);
            cardReminder.Size = new Size(362, 600);
            Controls.Add(cardReminder);

            chkReminder = MakeCheck("开启整点提醒", 16, 44, 330);
            chkReminder.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
            cardReminder.Controls.Add(chkReminder);
            tips.SetToolTip(chkReminder, "每到整点，用「提醒色」铺满「提醒屏幕」选中的屏幕，正中显示时间，出现后匀速淡出");

            reminderDot = new Label();
            reminderDot.Text = "●";
            reminderDot.Location = new Point(13, 76);
            reminderDot.Size = new Size(13, 20);
            reminderDot.TextAlign = ContentAlignment.MiddleCenter;
            reminderDot.Font = new Font("Microsoft YaHei UI", 7F, FontStyle.Regular, GraphicsUnit.Point);
            reminderDot.ForeColor = Color.FromArgb(14, 124, 102);
            reminderDot.BackColor = Color.Transparent;
            cardReminder.Controls.Add(reminderDot);

            lblReminderNext = new Label();
            lblReminderNext.Text = "";
            lblReminderNext.Location = new Point(29, 76);
            lblReminderNext.Size = new Size(304, 20);
            lblReminderNext.TextAlign = ContentAlignment.MiddleLeft;
            lblReminderNext.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            lblReminderNext.ForeColor = TextGray;
            lblReminderNext.BackColor = Color.Transparent;
            cardReminder.Controls.Add(lblReminderNext);

            Panel lineReminder = new Panel();
            lineReminder.BackColor = Color.FromArgb(236, 236, 236);
            lineReminder.Location = new Point(16, 112);
            lineReminder.Size = new Size(330, 1);
            cardReminder.Controls.Add(lineReminder);

            cardReminder.Controls.Add(SectionLabel("提醒设置", 16, 122));

            cardReminder.Controls.Add(FieldLabel("提醒屏幕", 16, 146));

            cboReminderScreen = new ComboBox();
            cboReminderScreen.DropDownStyle = ComboBoxStyle.DropDownList;
            cboReminderScreen.FlatStyle = FlatStyle.Standard;
            cboReminderScreen.Location = new Point(16, 166);
            cboReminderScreen.Size = new Size(330, 30);
            cboReminderScreen.SelectedIndexChanged += cboReminderScreen_SelectedIndexChanged;
            cboReminderScreen.DropDown += Combo_DropDown;
            cboReminderScreen.DropDownClosed += Combo_DropDownClosed;
            cardReminder.Controls.Add(cboReminderScreen);
            tips.SetToolTip(cboReminderScreen, "整点提醒显示在哪块屏；和左边幕布的「显示屏幕」各管各的，可只提醒副屏");

            cardReminder.Controls.Add(FieldLabel("显示时长", 16, 204));

            cboReminderSeconds = new ComboBox();
            cboReminderSeconds.DropDownStyle = ComboBoxStyle.DropDownList;
            cboReminderSeconds.FlatStyle = FlatStyle.Standard;
            cboReminderSeconds.Location = new Point(16, 224);
            cboReminderSeconds.Size = new Size(330, 30);
            cboReminderSeconds.SelectedIndexChanged += cboReminderSeconds_SelectedIndexChanged;
            cboReminderSeconds.DropDown += Combo_DropDown;
            cboReminderSeconds.DropDownClosed += Combo_DropDownClosed;
            cardReminder.Controls.Add(cboReminderSeconds);
            tips.SetToolTip(cboReminderSeconds, "从出现到完全消失的总时长，整段时间用同一个速度淡出");

            chkReminderShowSeconds = MakeCheck("显示秒", 16, 264, 110);
            cardReminder.Controls.Add(chkReminderShowSeconds);
            tips.SetToolTip(chkReminderShowSeconds, "提醒显示 HH:mm:ss，秒数会逐秒跳动；不勾只显示 HH:mm");

            cardReminder.Controls.Add(SectionLabel("提醒外观", 16, 296));

            cardReminder.Controls.Add(FieldLabel("时间大小", 16, 316));

            lblReminderSizeValue = new Label();
            lblReminderSizeValue.Text = "100%";
            lblReminderSizeValue.Location = new Point(292, 316);
            lblReminderSizeValue.Size = new Size(52, 20);
            lblReminderSizeValue.TextAlign = ContentAlignment.MiddleRight;
            lblReminderSizeValue.ForeColor = Color.FromArgb(70, 70, 70);
            lblReminderSizeValue.BackColor = Color.Transparent;
            cardReminder.Controls.Add(lblReminderSizeValue);

            tbReminderSize = new TrackBar();
            tbReminderSize.Minimum = 50;
            tbReminderSize.Maximum = 200;
            tbReminderSize.TickStyle = TickStyle.None;
            tbReminderSize.SmallChange = 5;
            tbReminderSize.LargeChange = 10;
            tbReminderSize.Location = new Point(84, 314);
            tbReminderSize.Size = new Size(208, 38);
            tbReminderSize.ValueChanged += tbReminderSize_ValueChanged;
            cardReminder.Controls.Add(tbReminderSize);
            tips.SetToolTip(tbReminderSize, "整点提醒的字号：50% 到 200%，与左侧幕布时钟分别设置");

            cardReminder.Controls.Add(FieldLabel("幕布浓度", 16, 360));

            lblReminderOpacityValue = new Label();
            lblReminderOpacityValue.Text = "88%";
            lblReminderOpacityValue.Location = new Point(270, 360);
            lblReminderOpacityValue.Size = new Size(60, 20);
            lblReminderOpacityValue.TextAlign = ContentAlignment.MiddleRight;
            lblReminderOpacityValue.ForeColor = Color.FromArgb(70, 70, 70);
            lblReminderOpacityValue.BackColor = Color.Transparent;
            cardReminder.Controls.Add(lblReminderOpacityValue);

            tbReminderOpacity = new TrackBar();
            tbReminderOpacity.Minimum = 10;
            tbReminderOpacity.Maximum = 100;
            tbReminderOpacity.TickStyle = TickStyle.None;
            tbReminderOpacity.SmallChange = 5;
            tbReminderOpacity.LargeChange = 10;
            tbReminderOpacity.Location = new Point(12, 378);
            tbReminderOpacity.Size = new Size(336, 36);
            tbReminderOpacity.ValueChanged += tbReminderOpacity_ValueChanged;
            cardReminder.Controls.Add(tbReminderOpacity);
            tips.SetToolTip(tbReminderOpacity, "提醒幕布的浓度：10% 几乎透明，100% 完全不透；与左边屏幕幕布的透明度各管各的");

            cardReminder.Controls.Add(FieldLabel("提醒色", 16, 422));

            int rx = 16;
            for (int i = 0; i < Presets.Length; i++)
            {
                Color c = Presets[i];
                Button b = new Button();
                b.Size = new Size(26, 26);
                b.Location = new Point(rx, 442);
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = BorderGray;
                b.BackColor = c;
                b.TabStop = false;
                b.Cursor = Cursors.Hand;
                b.Tag = c;
                b.Click += reminderSwatch_Click;
                cardReminder.Controls.Add(b);
                reminderSwatches.Add(b);
                tips.SetToolTip(b, "整点提醒自己的幕布颜色，和左边屏幕幕布的颜色分开");
                rx += 31;
            }

            btnReminderCustom = new Button();
            btnReminderCustom.Text = "自定义";
            btnReminderCustom.Location = new Point(262, 441);
            btnReminderCustom.Size = new Size(82, 28);
            btnReminderCustom.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnReminderCustom.FlatStyle = FlatStyle.Flat;
            btnReminderCustom.UseVisualStyleBackColor = false;
            btnReminderCustom.FlatAppearance.BorderSize = 1;
            btnReminderCustom.FlatAppearance.BorderColor = BorderGray;
            btnReminderCustom.BackColor = Color.FromArgb(252, 252, 252);
            btnReminderCustom.ForeColor = TextDark;
            btnReminderCustom.Cursor = Cursors.Hand;
            btnReminderCustom.Click += btnReminderCustom_Click;
            btnReminderCustom.TabIndex = 12;
            cardReminder.Controls.Add(btnReminderCustom);
            tips.SetToolTip(btnReminderCustom, "打开调色板，任意指定提醒幕布的颜色");

            cardReminder.Controls.Add(FieldLabel("提示音", 16, 476));

            chkChime = MakeCheck("钢琴三音（5.6 秒）", 76, 470, 254);
            cardReminder.Controls.Add(chkChime);
            tips.SetToolTip(chkChime, "提醒出现时放一段钢琴三音，默认关闭以免打扰");

            btnReminderPreview = new Button();
            btnReminderPreview.Text = "预览提醒效果";
            btnReminderPreview.Location = new Point(16, 506);
            btnReminderPreview.Size = new Size(330, 34);
            btnReminderPreview.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            btnReminderPreview.Click += btnReminderPreview_Click;
            StyleSecondary(btnReminderPreview);
            cardReminder.Controls.Add(btnReminderPreview);
            tips.SetToolTip(btnReminderPreview, "立刻演示一次提醒效果，方便调颜色、字号和时长");


            // ================= 底部：程序级操作 =================
            chkAutoStart = MakeCheck("开机自动启动（关闭窗口后在托盘运行）", 12, 620, 340);
            chkAutoStart.CheckedChanged += chkAutoStart_CheckedChanged;
            Controls.Add(chkAutoStart);
            tips.SetToolTip(chkAutoStart, "写入当前用户启动项；开机自动启动，关闭设置窗口后在托盘待命，不弹设置面板");

            lblHotkey = new Label();
            lblHotkey.Text = "快捷键：Ctrl+Alt+B 幕布  ·  Ctrl+Alt+P 面板  ·  Ctrl+Alt+Q 退出";
            lblHotkey.Location = new Point(12, 652);
            lblHotkey.Size = new Size(736, 22);
            lblHotkey.ForeColor = TextGray;
            lblHotkey.BackColor = Color.Transparent;
            lblHotkey.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            Controls.Add(lblHotkey);

            Label lblHelpTitle = new Label();
            lblHelpTitle.Text = "使用说明";
            lblHelpTitle.Location = new Point(12, 674);
            lblHelpTitle.AutoSize = true;
            lblHelpTitle.ForeColor = TextDark;
            lblHelpTitle.BackColor = Color.Transparent;
            lblHelpTitle.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point);
            Controls.Add(lblHelpTitle);

            Label lblHelp = new Label();
            lblHelp.Text = "幕布：勾选左上「显示幕布」盖住所选屏幕，鼠标键盘照常使用\r\n" +
                           "提醒：每到整点全屏显示时间，可选秒，出现后全程同一速度淡出\r\n" +
                           "截图：幕布和提醒不会进入截图/录屏，可正常截取桌面";
            lblHelp.Location = new Point(12, 691);
            lblHelp.Size = new Size(736, 48);
            lblHelp.ForeColor = TextGray;
            lblHelp.BackColor = Color.Transparent;
            lblHelp.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            Controls.Add(lblHelp);

            // Tab 顺序：先幕布，再提醒，最后程序操作
            preview.TabIndex = 0;
            btnCustom.TabIndex = 1;
            tbTransparency.TabIndex = 2;
            cboScreen.TabIndex = 3;
            chkClock.TabIndex = 4;
            chkSeconds.TabIndex = 5;
            chkHint.TabIndex = 6;
            chkClickThrough.TabIndex = 7;
            chkReminder.TabIndex = 8;
            chkChime.TabIndex = 9;
            cboReminderScreen.TabIndex = 10;
            cboReminderSeconds.TabIndex = 11;
            btnReminderPreview.TabIndex = 13;
            chkAutoStart.TabIndex = 14;
            posPad.TabIndex = 15;

            // 两张卡片的首行开关统一字重，避免 DPI 缩放后一边粗一边细
            chkCurtainOn.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
            chkReminder.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
        }

        private void LoadSettingsToUi()
        {
            suppressCurtainCheck = true;
            if (chkCurtainOn != null) chkCurtainOn.Checked = curtains.Count > 0;
            suppressCurtainCheck = false;

            tbTransparency.Value = Math.Max(tbTransparency.Minimum, Math.Min(tbTransparency.Maximum, settings.Transparency));
            lblTransparencyValue.Text = settings.Transparency + "%";

            chkClock.Checked = settings.ShowClock;
            chkSeconds.Checked = settings.ShowSeconds;
            chkHint.Checked = settings.ShowHint;
            chkClickThrough.Checked = settings.ClickThrough;

            tbClockSize.Value = Math.Max(tbClockSize.Minimum, Math.Min(tbClockSize.Maximum, settings.TimeScale));
            lblClockSizeValue.Text = tbClockSize.Value + "%";

            suppressAutoStartEvent = true;
            chkAutoStart.Checked = IsAutoStartEnabled();
            suppressAutoStartEvent = false;

            chkReminder.Checked = settings.ReminderOn;
            chkChime.Checked = settings.ReminderChime;
            chkReminderShowSeconds.Checked = settings.ReminderShowSeconds;

            tbReminderSize.Value = Math.Max(tbReminderSize.Minimum, Math.Min(tbReminderSize.Maximum, settings.ReminderTimeScale));
            lblReminderSizeValue.Text = tbReminderSize.Value + "%";

            cboReminderSeconds.Items.Clear();
            int[] options = new int[] { 3, 5, 7, 10, 15, 20 };
            for (int i = 0; i < options.Length; i++)
            {
                cboReminderSeconds.Items.Add(options[i] + " 秒");
            }
            int sel = Array.IndexOf(options, settings.ReminderSeconds);
            if (sel < 0)
            {
                settings.ReminderSeconds = 7;
                sel = Array.IndexOf(options, 7);
            }
            cboReminderSeconds.SelectedIndex = sel;

            tbReminderOpacity.Value = Math.Max(tbReminderOpacity.Minimum, Math.Min(tbReminderOpacity.Maximum, settings.ReminderOpacity));
            lblReminderOpacityValue.Text = settings.ReminderOpacity + "%";
            UpdateReminderSwatchSelection();

            posPad.Selected = settings.ClockPos;
            posPad.Enabled = settings.ShowClock;

            RebuildScreenList();
            UpdateSwatchSelection();
            UpdateEnabledStates();
            UpdateReminderStatus();
            preview.Invalidate();
        }

        private void RebuildScreenList()
        {
            suppressScreenEvents = true;
            try
            {
                cboScreen.Items.Clear();
                cboReminderScreen.Items.Clear();

                string allText = "全部显示器（" + Screen.AllScreens.Length + " 台）";
                cboScreen.Items.Add(new ScreenChoice("ALL", allText));
                cboReminderScreen.Items.Add(new ScreenChoice("ALL", allText));

                Screen[] screens = Screen.AllScreens;
                for (int i = 0; i < screens.Length; i++)
                {
                    Rectangle b = screens[i].Bounds;
                    string text = string.Format("显示器 {0}：{1}×{2}{3}", i + 1, b.Width, b.Height, screens[i].Primary ? "（主屏）" : "");
                    cboScreen.Items.Add(new ScreenChoice(screens[i].DeviceName, text));
                    cboReminderScreen.Items.Add(new ScreenChoice(screens[i].DeviceName, text));
                }

                int curtainIndex = FindScreenIndex(cboScreen, settings.ScreenKey);
                if (curtainIndex < 0) curtainIndex = 0;
                cboScreen.SelectedIndex = curtainIndex;
                settings.ScreenKey = ((ScreenChoice)cboScreen.Items[curtainIndex]).Key;

                // 提醒屏幕独立保存；显示器拔掉后回落到幕布当前屏幕，再不行回“全部”
                int reminderIndex = FindScreenIndex(cboReminderScreen, settings.ReminderScreenKey);
                if (reminderIndex < 0) reminderIndex = FindScreenIndex(cboReminderScreen, settings.ScreenKey);
                if (reminderIndex < 0) reminderIndex = 0;
                cboReminderScreen.SelectedIndex = reminderIndex;
                settings.ReminderScreenKey = ((ScreenChoice)cboReminderScreen.Items[reminderIndex]).Key;
            }
            finally
            {
                suppressScreenEvents = false;
            }
        }

        private static int FindScreenIndex(ComboBox cbo, string key)
        {
            for (int i = 0; i < cbo.Items.Count; i++)
            {
                if (((ScreenChoice)cbo.Items[i]).Key == key) return i;
            }
            return -1;
        }

        private void UpdateSwatchSelection()
        {
            bool customSelected = true;
            for (int i = 0; i < swatches.Count; i++)
            {
                Button b = swatches[i];
                Color c = (Color)b.Tag;
                bool selected = (c.ToArgb() == settings.CurtainColor.ToArgb());
                if (selected) customSelected = false;
                b.FlatAppearance.BorderSize = selected ? 3 : 1;
                b.FlatAppearance.BorderColor = selected ? Accent : BorderGray;
            }
            if (btnCustom != null)
            {
                btnCustom.FlatAppearance.BorderSize = customSelected ? 3 : 1;
                btnCustom.FlatAppearance.BorderColor = customSelected ? Accent : BorderGray;
            }
        }

        private void UpdateEnabledStates()
        {
            chkSeconds.Enabled = chkClock.Checked;
            posPad.Enabled = chkClock.Checked;
            tbClockSize.Enabled = chkClock.Checked;
            chkChime.Enabled = chkReminder.Checked;
            chkReminderShowSeconds.Enabled = chkReminder.Checked;
            cboReminderScreen.Enabled = chkReminder.Checked;
            cboReminderSeconds.Enabled = chkReminder.Checked;
            tbReminderSize.Enabled = chkReminder.Checked;
            tbReminderOpacity.Enabled = chkReminder.Checked;
        }

        // ---------- 整点提醒 ----------

        private static DateTime NextHour(DateTime now)
        {
            // 整点刚过的几秒里，弹的还是这个整点
            if (now.Minute == 0 && now.Second <= 5) return now.Date.AddHours(now.Hour);
            return now.Date.AddHours(now.Hour + 1);
        }

        private static string LeftText(TimeSpan span)
        {
            if (span.TotalMinutes < 1) return "不到 1 分钟后";
            if (span.TotalHours < 1) return ((int)Math.Round(span.TotalMinutes)) + " 分钟后";
            return ((int)span.TotalHours + " 小时 " + span.Minutes + " 分钟后");
        }

        private void UpdateReminderStatus()
        {
            if (lblReminderNext == null) return;
            if (!settings.ReminderOn)
            {
                lblReminderNext.Text = "提醒已关闭";
                lblReminderNext.ForeColor = TextGray;
                if (reminderDot != null) reminderDot.ForeColor = Color.FromArgb(180, 180, 180);
                return;
            }
            DateTime now = DateTime.Now;
            DateTime next = nextReminderAt > now ? nextReminderAt : NextHour(now);
            TimeSpan left = next - now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            lblReminderNext.Text = "下次 " + next.ToString("HH:mm") + " · " + LeftText(left);
            lblReminderNext.ForeColor = Color.FromArgb(70, 70, 70);
            if (reminderDot != null) reminderDot.ForeColor = Color.FromArgb(14, 124, 102);
        }

        private void reminderTimer_Tick(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;

            if (settings.ReminderOn)
            {
                if (nextReminderAt == DateTime.MinValue) nextReminderAt = NextHour(now);

                // 用“下一个整点的时间戳”驱动，而不是“分钟==0 且 秒<=5”这种 5 秒窗口：
                // 系统卡顿、刚睡醒、消息循环晚到几秒都不会像以前那样静默漏掉这一次整点。
                if (now >= nextReminderAt)
                {
                    DateTime due = nextReminderAt;
                    nextReminderAt = due.AddHours(1);
                    // 睡了很久才醒：把目标一路推到现在之后，只补最近这一次（迟到超过容差就不弹）
                    int guard = 0;
                    while (nextReminderAt <= now && guard++ < 400) nextReminderAt = nextReminderAt.AddHours(1);
                    if (nextReminderAt <= now) nextReminderAt = NextHour(now);

                    double late = (now - due).TotalSeconds;
                    string key = due.ToString("yyyyMMddHH");
                    if (late <= ReminderGraceSeconds && key != lastReminderHour)
                    {
                        lastReminderHour = key;
                        ShowReminder(ReminderTimeText(due), settings.ReminderSeconds, settings.ReminderChime);
                    }
                }
            }
            else
            {
                nextReminderAt = DateTime.MinValue;
                lastReminderHour = "";
            }

            // 只在本面板看得见时刷新那行小字，省得白跑
            if (Visible && lblReminderNext != null) UpdateReminderStatus();
        }

        private string ReminderTimeText(DateTime at)
        {
            return at.ToString(settings.ReminderShowSeconds ? "HH:mm:ss" : "HH:mm");
        }

        private string ReminderTimeText()
        {
            return ReminderTimeText(DateTime.Now);
        }

        private void btnReminderPreview_Click(object sender, EventArgs e)
        {
            ShowReminder(ReminderTimeText(), settings.ReminderSeconds, settings.ReminderChime);
        }

        private List<Screen> SelectedReminderScreens()
        {
            string key = settings.ReminderScreenKey;
            if (string.IsNullOrEmpty(key)) key = settings.ScreenKey;

            List<Screen> list = new List<Screen>();
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                if (key == "ALL" || screens[i].DeviceName == key)
                    list.Add(screens[i]);
            }
            if (list.Count == 0 && Screen.PrimaryScreen != null) list.Add(Screen.PrimaryScreen);
            return list;
        }

        private void ShowReminder(string text, int seconds, bool chime)
        {
            CloseReminder();

            List<Screen> screens = SelectedReminderScreens();
            if (screens.Count == 0) screens.Add(Screen.PrimaryScreen);

            Color shade = settings.ReminderColor.IsEmpty ? settings.CurtainColor : settings.ReminderColor;
            reminderSession = new ReminderSession(screens, shade, text, seconds, settings.ReminderOpacity,
                settings.ReminderTimeScale, settings.ReminderShowSeconds);
            reminderSession.RaiseTop();   // 只抬一次，保证压过设置面板；淡出期间不再反复 relayer
            if (chime) Chime.Play();
        }

        private void CloseReminder()
        {
            if (reminderSession == null) return;
            try { reminderSession.Close(); } catch { }
            reminderSession = null;
        }

        // ---------- 开机自启 ----------

        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "电脑幕布";

        private static string AutoStartCommand()
        {
            return "\"" + Application.ExecutablePath + "\" --startup";
        }

        private static string ReadAutoStartValue()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return null;
                    return key.GetValue(RunValueName) as string;
                }
            }
            catch { return null; }
        }

        private static bool IsAutoStartEnabled()
        {
            return !string.IsNullOrEmpty(ReadAutoStartValue());
        }

        private static bool WriteAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return false;
                    if (enable) key.SetValue(RunValueName, AutoStartCommand(), RegistryValueKind.String);
                    else if (key.GetValue(RunValueName) != null) key.DeleteValue(RunValueName, false);
                }
                return true;
            }
            catch { return false; }
        }

        private void chkAutoStart_CheckedChanged(object sender, EventArgs e)
        {
            if (!ready || suppressAutoStartEvent) return;
            if (WriteAutoStart(chkAutoStart.Checked)) return;

            suppressAutoStartEvent = true;
            try
            {
                chkAutoStart.Checked = !chkAutoStart.Checked;
                MessageBox.Show(this, "写入开机启动项失败：可能被安全软件拦截，或当前账户无权修改启动项。",
                    "电脑幕布", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { suppressAutoStartEvent = false; }
        }

        // ---------- 交互 ----------

        private void SetColor(Color c)
        {
            settings.CurtainColor = c;
            UpdateSwatchSelection();
            SyncAll();
        }

        private void swatch_Click(object sender, EventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            SetColor((Color)b.Tag);
        }

        private void btnCustom_Click(object sender, EventArgs e)
        {
            Color? picked = PickColorNearPanel(settings.CurtainColor);
            if (picked.HasValue) SetColor(picked.Value);
        }

        /// <summary>把系统调色板挪到设置面板旁边，而不是默认弹在屏幕正中</summary>
        private Color? PickColorNearPanel(Color current)
        {
            using (ColorDialog dlg = new ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = current;

                int attempts = 0;
                Timer positionTimer = new Timer();
                positionTimer.Interval = 25;
                positionTimer.Tick += delegate
                {
                    attempts++;
                    if (PositionColorDialog())
                    {
                        positionTimer.Stop();
                    }
                    else if (attempts >= 80)
                    {
                        positionTimer.Stop();
                    }
                };
                positionTimer.Start();
                try
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK) return dlg.Color;
                    return null;
                }
                finally
                {
                    positionTimer.Stop();
                    positionTimer.Dispose();
                }
            }
        }

        private bool PositionColorDialog()
        {
            IntPtr owned = IntPtr.Zero;
            IntPtr fallback = IntPtr.Zero;
            uint myPid = (uint)Process.GetCurrentProcess().Id;

            Native.EnumWindows(delegate(IntPtr hwnd, IntPtr lParam)
            {
                if (!Native.IsWindowVisible(hwnd) || hwnd == Handle) return true;
                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                if (pid != myPid) return true;

                StringBuilder cls = new StringBuilder(64);
                Native.GetClassName(hwnd, cls, cls.Capacity);
                if (cls.ToString() != "#32770") return true;

                if (Native.GetWindow(hwnd, Native.GW_OWNER) == Handle)
                {
                    owned = hwnd;
                    return false;
                }
                if (fallback == IntPtr.Zero) fallback = hwnd;
                return true;
            }, IntPtr.Zero);

            IntPtr dialog = owned != IntPtr.Zero ? owned : fallback;
            if (dialog == IntPtr.Zero) return false;

            Native.RECT dr;
            if (!Native.GetWindowRect(dialog, out dr)) return false;
            int w = dr.Right - dr.Left;
            int h = dr.Bottom - dr.Top;
            if (w <= 0 || h <= 0) return false;

            Rectangle panel = Bounds;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int gap = 12;

            int x = panel.Right + gap;
            if (x + w > area.Right) x = panel.Left - w - gap;
            if (x < area.Left) x = area.Left + gap;

            int y = panel.Top + 48;
            if (y + h > area.Bottom) y = area.Bottom - h - gap;
            if (y < area.Top) y = area.Top + gap;

            Native.SetWindowPos(dialog, IntPtr.Zero, x, y, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            return true;
        }

        private void tbClockSize_ValueChanged(object sender, EventArgs e)
        {
            lblClockSizeValue.Text = tbClockSize.Value + "%";
            if (!ready) return;
            settings.TimeScale = tbClockSize.Value;
            SyncAll();
            QueueSave();
        }

        private void tbReminderSize_ValueChanged(object sender, EventArgs e)
        {
            lblReminderSizeValue.Text = tbReminderSize.Value + "%";
            if (!ready) return;
            settings.ReminderTimeScale = tbReminderSize.Value;
            QueueSave();
        }

        private void tbTransparency_ValueChanged(object sender, EventArgs e)
        {
            settings.Transparency = tbTransparency.Value;
            lblTransparencyValue.Text = tbTransparency.Value + "%";
            if (!ready) return;
            SyncAll();
        }

        /// <summary>整点提醒的浓度，只影响提醒幕布，跟左边屏幕幕布的透明度互不干扰</summary>
        private void tbReminderOpacity_ValueChanged(object sender, EventArgs e)
        {
            lblReminderOpacityValue.Text = tbReminderOpacity.Value + "%";
            if (!ready) return;
            settings.ReminderOpacity = tbReminderOpacity.Value;
            QueueSave();
        }

        /// <summary>
        /// 设置写盘防抖：拖滑块时每变化一格都落盘会卡手，还会把 ini 反复重写。
        /// 这里攒 400ms，松手或停顿一下才真正写一次。
        /// </summary>
        private void QueueSave()
        {
            if (saveTimer == null)
            {
                saveTimer = new Timer();
                saveTimer.Interval = 400;
                saveTimer.Tick += delegate
                {
                    saveTimer.Stop();
                    SettingsStore.Save(settings);
                };
            }
            saveTimer.Stop();
            saveTimer.Start();
        }

        /// <summary>退出/收进托盘/真正要落盘的地方：把还没写的那次立刻补上</summary>
        private void FlushPendingSave()
        {
            if (saveTimer == null || !saveTimer.Enabled) return;
            saveTimer.Stop();
            SettingsStore.Save(settings);
            WarnSaveErrorOnce();
        }

        /// <summary>配置写盘失败绝不能无声无息：用户以为存上了，下次开机全变默认值</summary>
        private void WarnSaveErrorOnce()
        {
            if (SettingsStore.LastSaveError == null)
            {
                saveErrorWarned = false;
                return;
            }
            if (saveErrorWarned) return;
            saveErrorWarned = true;
            try
            {
                if (tray != null)
                {
                    tray.ShowBalloonTip(6000, "设置没能保存",
                        "写入 settings.ini 失败：" + SettingsStore.LastSaveError
                        + "。本次改动只在内存里生效，退出后不会保留。",
                        ToolTipIcon.Warning);
                }
            }
            catch (Exception ex) { Program.LogOnce("托盘:气泡提示失败", ex); }
        }

        private void reminderSwatch_Click(object sender, EventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            SetReminderColor((Color)b.Tag);
        }

        private void btnReminderCustom_Click(object sender, EventArgs e)
        {
            Color initial = settings.ReminderColor.IsEmpty ? settings.CurtainColor : settings.ReminderColor;
            Color? picked = PickColorNearPanel(initial);
            if (picked.HasValue) SetReminderColor(picked.Value);
        }

        private void SetReminderColor(Color c)
        {
            settings.ReminderColor = c;
            UpdateReminderSwatchSelection();
            SettingsStore.Save(settings);
        }

        private void UpdateReminderSwatchSelection()
        {
            Color current = settings.ReminderColor.IsEmpty ? settings.CurtainColor : settings.ReminderColor;
            bool customSelected = true;
            for (int i = 0; i < reminderSwatches.Count; i++)
            {
                Button b = reminderSwatches[i];
                Color c = (Color)b.Tag;
                bool selected = (c.ToArgb() == current.ToArgb());
                if (selected) customSelected = false;
                b.FlatAppearance.BorderSize = selected ? 3 : 1;
                b.FlatAppearance.BorderColor = selected ? Accent : BorderGray;
            }
            if (btnReminderCustom != null)
            {
                btnReminderCustom.FlatAppearance.BorderSize = customSelected ? 3 : 1;
                btnReminderCustom.FlatAppearance.BorderColor = customSelected ? Accent : BorderGray;
            }
        }

        private void OnAnyChanged(object sender, EventArgs e)
        {
            if (!ready) return;

            // 关掉鼠标穿透是个危险操作：先明确告知三道保险，默认按钮放在“否”
            if (sender == chkClickThrough && !chkClickThrough.Checked && settings.ClickThrough && !suppressClickThroughPrompt)
            {
                DialogResult r = MessageBox.Show(this,
                    "关掉鼠标穿透后，幕布会挡住鼠标点击，整屏可能点不动。\n\n" +
                    "保护措施：\n" +
                    "· 关闭 / 最小化设置面板，会自动恢复鼠标穿透\n" +
                    "· 在幕布上点右键，可应急撤掉所有幕布\n\n" +
                    "仍要关闭鼠标穿透吗？",
                    "关闭鼠标穿透", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.Yes)
                {
                    suppressClickThroughPrompt = true;
                    chkClickThrough.Checked = true;
                    suppressClickThroughPrompt = false;
                    return;
                }
            }

            settings.ShowClock = chkClock.Checked;
            settings.ShowSeconds = chkSeconds.Checked;
            settings.ShowHint = chkHint.Checked;
            settings.ClickThrough = chkClickThrough.Checked;
            settings.ReminderOn = chkReminder.Checked;
            settings.ReminderChime = chkChime.Checked;
            settings.ReminderShowSeconds = chkReminderShowSeconds.Checked;
            UpdateEnabledStates();
            SyncAll();
            UpdateReminderStatus();
            SettingsStore.Save(settings);
        }

        private void cboReminderSeconds_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ready) return;
            int[] options = new int[] { 3, 5, 7, 10, 15, 20 };
            if (cboReminderSeconds.SelectedIndex >= 0 && cboReminderSeconds.SelectedIndex < options.Length)
            {
                settings.ReminderSeconds = options[cboReminderSeconds.SelectedIndex];
            }
            SettingsStore.Save(settings);
            UpdateReminderStatus();
        }

        private void cboReminderScreen_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ready || suppressScreenEvents) return;
            ScreenChoice choice = cboReminderScreen.SelectedItem as ScreenChoice;
            if (choice == null) return;
            settings.ReminderScreenKey = choice.Key;
            SettingsStore.Save(settings);
        }

        private void cboScreen_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ready || suppressScreenEvents) return;
            ScreenChoice choice = cboScreen.SelectedItem as ScreenChoice;
            if (choice == null) return;
            settings.ScreenKey = choice.Key;
            if (curtains.Count > 0) ShowCurtain();
        }

        /// <summary>在预览图上点击选位置：把九宫格同步过来</summary>
        private void OnPreviewPicked()
        {
            if (posPad.Selected != settings.ClockPos) posPad.Selected = settings.ClockPos;
            preview.Invalidate();
            if (!ready) return;
            SyncAll();
        }

        /// <summary>九宫格选位置：把预览同步过来</summary>
        private void OnPadChanged()
        {
            settings.ClockPos = posPad.Selected;
            preview.Invalidate();
            if (!ready) return;
            SyncAll();
        }

        private void SyncAll()
        {
            preview.Invalidate();
            posPad.Invalidate();
            UpdateReminderSwatchSelection();
            for (int i = 0; i < curtains.Count; i++)
            {
                curtains[i].ApplyColor();
                curtains[i].ApplyAlpha();
                curtains[i].ApplyClickThrough();
                // ApplyClock 内部会按新的“是否显示秒”重新排重绘节拍，并整屏刷一次
                curtains[i].ApplyClock();
            }
            RaisePanel();
        }

        // 下拉展开期间暂停“面板每 400ms 置顶”，否则会把下拉列表顶掉/闪一下
        private void Combo_DropDown(object sender, EventArgs e)
        {
            if (keepOnTopTimer != null) keepOnTopTimer.Stop();
        }

        private void Combo_DropDownClosed(object sender, EventArgs e)
        {
            if (keepOnTopTimer != null && curtains.Count > 0) keepOnTopTimer.Start();
        }

        private bool RestoreClickThroughIfNeeded()
        {
            if (curtains.Count == 0 || settings.ClickThrough) return false;

            settings.ClickThrough = true;
            if (chkClickThrough != null) chkClickThrough.Checked = true;
            for (int i = 0; i < curtains.Count; i++)
            {
                curtains[i].ApplyClickThrough();
                curtains[i].Invalidate();
            }
            SettingsStore.Save(settings);
            return true;
        }

        private void RaisePanel()
        {
            if (curtains.Count == 0 || !IsHandleCreated) return;

            // 最后一道保险：穿透关着，但面板被隐藏/最小化（Win+D、任务栏最小化等），
            // 400ms 内自动恢复穿透，保证任何路径都不会把鼠标锁死。
            if (!settings.ClickThrough && (!Visible || WindowState == FormWindowState.Minimized))
                RestoreClickThroughIfNeeded();

            // 下拉展开时不要再抬面板，避免把下拉列表顶掉/闪一下
            if (AnyComboDroppedDown()) return;

            // 整点提醒显示期间，面板不要压到提醒窗口上面，也不要反复 relayer 造成闪烁。
            // 提醒刚隐藏后的 300ms 内也先不要抬面板，给桌面合成留一个稳定间隔。
            if (reminderSession != null)
            {
                if (!reminderSession.IsClosed) return;
                if ((DateTime.Now - reminderSession.ClosedAt).TotalMilliseconds < 300) return;
            }

            // TopMost 窗口之间也有前后顺序；定时把幕布重新压回置顶层，
            // 再把设置面板放到幕布之上，避免别的置顶窗口后来居上。
            //
            // 但静止桌面下不需要每 400ms 都真的重排一次（SetWindowPos 会让窗口管理器
            // 重新算一次合成）。先看“紧挨在我们上面的那个窗口”有没有变：没变就说明
            // 没人插队，这次跳过；变了说明有窗口压上来了，立刻重排。
            // 兜底：最多连跳 5 次（约 2 秒）就无条件重排一次，避免任何“看不出来”的插队被漏掉。
            bool forceRelayer = skippedTicks >= 5;
            bool raisedAny = false;

            for (int i = 0; i < curtains.Count; i++)
            {
                CurtainForm cf = curtains[i];
                if (cf == null || !cf.IsHandleCreated) continue;
                if (!forceRelayer && !NeedRelayer(cf.Handle)) continue;
                cf.RaiseTopMost();
                MarkRelayered(cf.Handle);
                raisedAny = true;
            }

            // 面板收进托盘/最小化时抬高自己是纯粹的无用功，直接跳过
            bool panelOnScreen = IsHandleCreated && Visible && WindowState != FormWindowState.Minimized;
            if (panelOnScreen && (forceRelayer || NeedRelayer(Handle)))
            {
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                MarkRelayered(Handle);
                raisedAny = true;
            }

            skippedTicks = raisedAny ? 0 : skippedTicks + 1;
        }

        // 上次重排后“紧挨在我们上面”的窗口句柄。没变就代表 Z 序没被别人动过。
        private readonly Dictionary<IntPtr, IntPtr> lastNeighbor = new Dictionary<IntPtr, IntPtr>();
        private int skippedTicks;

        private bool NeedRelayer(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return false;
            IntPtr above = Native.GetWindow(hWnd, Native.GW_HWNDPREV);
            IntPtr known;
            if (lastNeighbor.TryGetValue(hWnd, out known) && known == above) return false;
            return true;
        }

        private void MarkRelayered(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return;
            lastNeighbor[hWnd] = Native.GetWindow(hWnd, Native.GW_HWNDPREV);
        }

        private bool AnyComboDroppedDown()
        {
            return (cboScreen != null && cboScreen.DroppedDown)
                || (cboReminderScreen != null && cboReminderScreen.DroppedDown)
                || (cboReminderSeconds != null && cboReminderSeconds.DroppedDown);
        }

        // ---------- 幕布 ----------

        private List<Screen> SelectedScreens()
        {
            List<Screen> list = new List<Screen>();
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                if (settings.ScreenKey == "ALL" || screens[i].DeviceName == settings.ScreenKey)
                    list.Add(screens[i]);
            }
            if (list.Count == 0 && Screen.PrimaryScreen != null) list.Add(Screen.PrimaryScreen);
            return list;
        }

        private void ShowCurtain()
        {
            HideCurtainForms();

            List<Screen> screens = SelectedScreens();
            for (int i = 0; i < screens.Count; i++)
            {
                CurtainForm f = new CurtainForm(screens[i], settings);
                f.RescueRequested += CurtainForm_RescueRequested;
                f.Show();
                curtains.Add(f);
            }

            suppressCurtainCheck = true;
            if (chkCurtainOn != null) chkCurtainOn.Checked = true;
            suppressCurtainCheck = false;

            // 幕布显示期间设置面板需要常驻最上层
            TopMost = true;
            RaisePanel();

            // 幕布窗口的层级会在显示后若干毫秒才最终落定，用低频定时器持续把面板压在最上面
            if (keepOnTopTimer == null)
            {
                keepOnTopTimer = new Timer();
                keepOnTopTimer.Interval = 400;
                keepOnTopTimer.Tick += delegate { RaisePanel(); };
            }
            keepOnTopTimer.Start();

            SettingsStore.Save(settings);
        }

        private void HideCurtainForms()
        {
            // 先屏蔽「显示幕布」的联动，再撤窗；避免关闭过程中又被勾回来。
            suppressCurtainCheck = true;
            try
            {
                for (int i = 0; i < curtains.Count; i++)
                {
                    CurtainForm f = curtains[i];
                    if (f == null) continue;
                    // 应急撤幕要求“立刻看不见”：先同步隐藏，再做关闭/释放，
                    // 不能只依赖 Close() 的消息队列处理。
                    try { if (f.IsHandleCreated) Native.ShowWindow(f.Handle, Native.SW_HIDE); } catch { }
                    try { f.Hide(); } catch { }
                    try { f.Close(); f.Dispose(); } catch { }
                }
                curtains.Clear();
                lastNeighbor.Clear();
                if (keepOnTopTimer != null) keepOnTopTimer.Stop();
                if (chkCurtainOn != null) chkCurtainOn.Checked = false;
            }
            finally
            {
                suppressCurtainCheck = false;
            }
            TopMost = false;
        }

        private void CurtainForm_RescueRequested(object sender, EventArgs e)
        {
            // 延迟到鼠标事件结束再关窗，避免在 CurtainForm 自己的 MouseUp 里 Dispose 自己
            if (IsHandleCreated)
            {
                try
                {
                    BeginInvoke(new MethodInvoker(PerformRescue));
                    return;
                }
                catch (Exception ex) { Program.LogOnce("应急撤幕:BeginInvoke 失败，改走同步", ex); }
            }
            PerformRescue();
        }

        private void PerformRescue()
        {
            // 应急出口：右键幕布 -> 先把所有幕布撤掉，再恢复鼠标穿透并叫回设置面板。
            // 顺序不能反：以前先改穿透，某些情况下只看到穿透被重新打开，幕布却还留在屏幕上。
            HideCurtainForms();

            settings.ClickThrough = true;
            suppressClickThroughPrompt = true;
            try
            {
                if (chkClickThrough != null && !chkClickThrough.Checked) chkClickThrough.Checked = true;
            }
            finally
            {
                suppressClickThroughPrompt = false;
            }
            SettingsStore.Save(settings);
            ShowPanel();
            if (tray != null)
            {
                try { tray.ShowBalloonTip(2500, "已撤掉幕布", "右键应急出口生效，设置面板已打开。", ToolTipIcon.Info); }
                catch (Exception ex) { Program.LogOnce("托盘:气泡提示失败", ex); }
            }
        }

        /// <summary>左侧「显示幕布」开关：勾上铺幕布，取消撤掉，与整点提醒互不影响</summary>
        private void chkCurtainOn_CheckedChanged(object sender, EventArgs e)
        {
            if (suppressCurtainCheck || !ready) return;
            if (chkCurtainOn.Checked)
            {
                if (curtains.Count == 0) ShowCurtain();
            }
            else
            {
                if (curtains.Count > 0) HideCurtainForms();
            }
        }

        private void ToggleCurtain()
        {
            if (curtains.Count > 0) HideCurtainForms();
            else ShowCurtain();
        }

        // ---------- 托盘 ----------

        private void SetupTray()
        {
            tray = new NotifyIcon();
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { tray.Icon = SystemIcons.Application; }
            tray.Text = "电脑幕布 v" + AppVersion + "（Ctrl+Alt+B 显示 / 隐藏）";
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowPanel();
            };
            tray.DoubleClick += delegate { ShowPanel(); };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("显示设置面板", null, delegate { ShowPanel(); });

            ToolStripMenuItem miCurtain = new ToolStripMenuItem("显示幕布");
            miCurtain.Click += delegate
            {
                if (curtains.Count > 0) HideCurtainForms();
                else ShowCurtain();
            };
            menu.Items.Add(miCurtain);

            ToolStripMenuItem miReminder = new ToolStripMenuItem("暂停整点提醒");
            miReminder.Click += delegate { chkReminder.Checked = !chkReminder.Checked; };
            menu.Items.Add(miReminder);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitApp(); });

            // 右键菜单弹出来时按当前状态改文案，不用点一次才知道是开还是关
            menu.Opening += delegate
            {
                miCurtain.Text = curtains.Count > 0 ? "撤掉幕布" : "显示幕布";
                miReminder.Text = chkReminder.Checked ? "暂停整点提醒" : "恢复整点提醒";
            };
            tray.ContextMenuStrip = menu;
        }

        /// <summary>把窗口自身渲染成一张干净 PNG：不带鼠标悬停、按下和焦点框</summary>
        internal void RenderUiTo(string path, bool moveCursorAway)
        {
            Point oldCursor = Cursor.Position;
            try
            {
                // 先把鼠标移开并清掉焦点，避免把“悬停/按下”状态画进图里
                if (moveCursorAway)
                {
                    Cursor.Position = new Point(1, 1);
                    Application.DoEvents();
                }
                ActiveControl = null;
                Application.DoEvents();

                using (Bitmap bmp = new Bitmap(Width, Height))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    bool ok;
                    try { ok = Native.PrintWindow(Handle, hdc, 2); }
                    finally { g.ReleaseHdc(hdc); }
                    if (!ok) DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                    bmp.Save(path, ImageFormat.Png);
                }
            }
            finally
            {
                if (moveCursorAway) Cursor.Position = oldCursor;
            }
        }

        private void ShowPanel()
        {
            Show();
            if (IsHandleCreated) Native.ShowWindow(Handle, Native.SW_RESTORE);
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Opacity = 1;
            EnsureOnScreen();
            Activate();
            BringToFront();
            if (curtains.Count > 0)
            {
                TopMost = true;
                RaisePanel();
            }
        }

        // 显示器数量/分辨率变了以后，窗口可能留在已经拔掉的那块屏的坐标上（屏幕外看不见），
        // 这里检查面板是否还有足够大的部分落在某块屏上，没有就搬回主屏居中。
        private void EnsureOnScreen()
        {
            if (!IsHandleCreated) return;

            Rectangle b = Bounds;
            Screen best = null;
            long bestArea = 0;
            Screen[] all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++)
            {
                Rectangle inter = Rectangle.Intersect(all[i].WorkingArea, b);
                long area = inter.Width > 0 && inter.Height > 0 ? (long)inter.Width * inter.Height : 0;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = all[i];
                }
            }

            long minArea = (long)b.Width * 100;   // 至少露出大约 100 像素高的一条，否则算看不见
            if (best != null && bestArea >= minArea) return;

            Screen dst = Screen.PrimaryScreen != null ? Screen.PrimaryScreen : (all.Length > 0 ? all[0] : null);
            if (dst == null) return;
            Rectangle wa = dst.WorkingArea;
            int x = wa.Left + (wa.Width - Width) / 2;
            int y = wa.Top + (wa.Height - Height) / 2;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            Location = new Point(x, y);
        }

        private void HideToTray(bool silent)
        {
            // 保险：幕布正盖着且鼠标穿透被关掉时，面板一藏起来就会整屏点不动。
            // 关闭面板时强制恢复穿透，宁可幕布挡不住鼠标，也不能把电脑锁死。
            bool restoredClickThrough = RestoreClickThroughIfNeeded();

            FlushPendingSave();
            SettingsStore.Save(settings);
            Hide();

            if (restoredClickThrough && tray != null)
            {
                try
                {
                    tray.ShowBalloonTip(4000, "已自动恢复鼠标穿透",
                        "关闭面板时检测到「鼠标穿透」是关的，已自动打开，避免整屏无法操作。",
                        ToolTipIcon.Warning);
                }
                catch (Exception ex) { Program.LogOnce("托盘:气泡提示失败", ex); }
            }
            else if (!silent && !balloonShown && tray != null)
            {
                balloonShown = true;
                try
                {
                    tray.ShowBalloonTip(2500, "电脑幕布", "已最小化到任务栏通知区域，双击图标可重新打开。", ToolTipIcon.Info);
                }
                catch (Exception ex) { Program.LogOnce("托盘:气泡提示失败", ex); }
            }
        }

        private void ExitApp()
        {
            exiting = true;
            Close();
        }

        // ---------- 生命周期 ----------

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            SetupTray();
            Activated += delegate { RaisePanel(); };
            FitToWorkingArea();

            // exe 可能被移动过：已开启自启时，按当前路径刷新一次启动项
            if (chkAutoStart.Checked) WriteAutoStart(true);

            bool okToggle = Native.RegisterHotKey(Handle, HOTKEY_TOGGLE, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (uint)Keys.B);
            bool okQuit = Native.RegisterHotKey(Handle, HOTKEY_QUIT, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (uint)Keys.Q);
            bool okPanel = RegisterPanelHotkey();

            lblHotkey.Text = "快捷键：Ctrl+Alt+B 幕布  ·  " + panelHotkeyText + " 面板  ·  Ctrl+Alt+Q 退出";
            if (!okToggle || !okQuit || !okPanel)
                lblHotkey.Text = "提示：部分快捷键被其他程序占用，可先用窗口按钮或托盘图标操作。";

            try
            {
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
                Microsoft.Win32.SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
                Microsoft.Win32.SystemEvents.TimeChanged += SystemEvents_TimeChanged;
            }
            catch (Exception ex) { Program.LogOnce("系统事件:订阅失败（睡眠唤醒/改时间不会重锚）", ex); }
        }

        /// <summary>
        /// 面板是 760×752 的绝对坐标布局，在 1366×768 的笔记本上、或者 150% 缩放的
        /// 屏幕上会被挤出工作区，底部按钮够不着。这里按工作区收口：放得下就一动不动
        /// （100% 缩放下的观感与旧版逐像素一致），放不下才缩小并允许滚动。
        /// </summary>
        private void FitToWorkingArea()
        {
            Screen sc = Screen.FromControl(this);
            if (sc == null) sc = Screen.PrimaryScreen;
            if (sc == null) return;
            Rectangle wa = sc.WorkingArea;
            if (wa.Width < 240 || wa.Height < 240) return;

            // 控件实际占用的范围（含页脚按钮/快捷键提示）
            int needW = 0, needH = 0;
            for (int i = 0; i < Controls.Count; i++)
            {
                Rectangle r = Controls[i].Bounds;
                if (r.Right > needW) needW = r.Right;
                if (r.Bottom > needH) needH = r.Bottom;
            }
            if (needW <= 0 || needH <= 0) return;

            // 放得下：保持原样，绝不改尺寸
            if (needW <= wa.Width - 16 && needH <= wa.Height - 16) return;

            AutoScroll = true;
            // +20 是给滚动条留的余量，避免竖条一出现就多出一条横条
            int cw = Math.Min(needW + 20, Math.Max(320, wa.Width - 16));
            int ch = Math.Min(needH + 20, Math.Max(240, wa.Height - 16));
            ClientSize = new Size(cw, ch);
            Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
            Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
        }

        // Ctrl+Alt+P 常被输入法/词典类软件占用，依次退到 Ctrl+Alt+Shift+P、Ctrl+Alt+S
        private bool RegisterPanelHotkey()
        {
            if (Native.RegisterHotKey(Handle, HOTKEY_PANEL, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (uint)Keys.P))
            {
                panelHotkeyText = "Ctrl+Alt+P";
                return true;
            }
            if (Native.RegisterHotKey(Handle, HOTKEY_PANEL, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT | Native.MOD_NOREPEAT, (uint)Keys.P))
            {
                panelHotkeyText = "Ctrl+Alt+Shift+P";
                return true;
            }
            if (Native.RegisterHotKey(Handle, HOTKEY_PANEL, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (uint)Keys.S))
            {
                panelHotkeyText = "Ctrl+Alt+S";
                return true;
            }
            return false;
        }

        private void SystemEvents_DisplaySettingsChanged(object sender, EventArgs e)
        {
            bool wasVisible = curtains.Count > 0;
            RebuildScreenList();
            if (wasVisible) ShowCurtain();
            // 拔掉/关掉显示器后，面板可能停在已经不存在的屏幕坐标上
            if (Visible) EnsureOnScreen();
        }

        /// <summary>睡眠期间 1 秒定时器是停摆的，醒来先重新锚定整点，再补判一次</summary>
        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;

            nextReminderAt = NextHour(DateTime.Now);
            try { reminderTimer_Tick(null, EventArgs.Empty); } catch { }

            // 唤醒后幕布的几何和层级都可能失效，重建一遍最稳
            if (curtains.Count > 0) ShowCurtain();
            if (Visible)
            {
                EnsureOnScreen();
                RaisePanel();
            }
        }

        /// <summary>系统时间被改（含时区/DST）后，原来算好的整点已经不对了，重锚一次</summary>
        private void SystemEvents_TimeChanged(object sender, EventArgs e)
        {
            nextReminderAt = NextHour(DateTime.Now);
            lastReminderHour = "";
            if (Visible) UpdateReminderStatus();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (startHidden)
            {
                // 开机自启：出现的一瞬间就藏进托盘，不弹面板
                startHidden = false;
                Hide();
                Opacity = 1;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 点右上角关闭时收进托盘继续后台运行，只有「退出」才真的结束
            if (!exiting && e.CloseReason != CloseReason.WindowsShutDown)
            {
                e.Cancel = true;
                HideToTray(false);
                return;
            }

            FlushPendingSave();
            SettingsStore.Save(settings);
            HideCurtainForms();
            CloseReminder();
            if (IsHandleCreated)
            {
                Native.UnregisterHotKey(Handle, HOTKEY_TOGGLE);
                Native.UnregisterHotKey(Handle, HOTKEY_QUIT);
                Native.UnregisterHotKey(Handle, HOTKEY_PANEL);
            }
            try
            {
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
                Microsoft.Win32.SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
                Microsoft.Win32.SystemEvents.TimeChanged -= SystemEvents_TimeChanged;
            }
            catch (Exception ex) { Program.LogOnce("系统事件:退订失败", ex); }
            if (tray != null) tray.Visible = false;
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            // 第二个实例启动时广播过来：说明用户又双击了一次 exe，把面板叫出来即可
            if (Program.ShowPanelMessage != 0 && m.Msg == Program.ShowPanelMessage)
            {
                ShowPanel();
                return;
            }

            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_TOGGLE)
                {
                    ToggleCurtain();
                    return;
                }
                if (id == HOTKEY_QUIT)
                {
                    ExitApp();
                    return;
                }
                if (id == HOTKEY_PANEL)
                {
                    ShowPanel();
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }

    internal static class Program
    {
        private const string InstanceMutexName = @"Local\ScreenCurtainTool.SingleInstance";

        private static System.Threading.Mutex instanceMutex;
        private static int showPanelMessage;

        /// <summary>第二个实例用它广播“把面板叫出来”；0 表示注册失败</summary>
        internal static int ShowPanelMessage { get { return showPanelMessage; } }

        [STAThread]
        private static void Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); }
            catch (Exception ex) { Program.LogOnce("DPI:SetProcessDPIAware 失败", ex); }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 以前所有 catch 都是空的，出问题时程序一消失现场也没了。
            // 这里兜住没被接住的异常，统一写 %APPDATA%\电脑幕布\crash.log。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                LogCrash(e.Exception, "界面线程");
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                LogCrash(e.ExceptionObject as Exception, "后台线程");
            };

            bool testMode = false;
            bool snapshotMode = false;
            string snapshotPath = null;
            bool startInTray = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--test", StringComparison.OrdinalIgnoreCase)) testMode = true;
                if (string.Equals(args[i], "--startup", StringComparison.OrdinalIgnoreCase)) startInTray = true;
                if (string.Equals(args[i], "--snapshot", StringComparison.OrdinalIgnoreCase))
                {
                    snapshotMode = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) snapshotPath = args[i + 1];
                }
            }

            if (snapshotMode)
            {
                // 文档用：不开交互界面，直接把设置面板渲染成一张干净 PNG 后退出
                if (string.IsNullOrEmpty(snapshotPath))
                    snapshotPath = Path.Combine(Application.StartupPath, "效果预览-设置面板.png");
                try
                {
                    using (ControlPanel p = new ControlPanel(false))
                    {
                        p.StartPosition = FormStartPosition.Manual;
                        p.Location = new Point(0, 0);
                        p.ShowInTaskbar = false;
                        p.Show();
                        p.Activate();
                        for (int i = 0; i < 8; i++)
                        {
                            Application.DoEvents();
                            System.Threading.Thread.Sleep(40);
                        }
                        p.RenderUiTo(snapshotPath, false);
                    }
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText(Path.Combine(Application.StartupPath, "snapshot-error.txt"), ex.ToString()); }
                    catch (Exception ex2) { Program.LogOnce("快照:写错误信息失败", ex2); }
                    Environment.Exit(1);
                }
                Environment.Exit(0);
            }

            if (testMode)
            {
                // 自检：全屏幕布显示 3 秒后自动退出，用于验证绘制与时钟
                CurtainSettings s = new CurtainSettings();
                s.Transparency = 45;
                s.ClickThrough = true;
                CurtainForm f = new CurtainForm(Screen.PrimaryScreen, s);
                Timer t = new Timer();
                t.Interval = 3000;
                t.Tick += delegate { t.Stop(); Application.Exit(); };
                f.Shown += delegate { t.Start(); };
                Application.Run(f);
                return;
            }

            // 单实例：双击第二次 exe 时不再起第二个进程（否则两套托盘图标、热键注册失败、两个面板抢同一份配置）
            if (!EnsureSingleInstance()) return;

            try
            {
                Application.Run(new ControlPanel(startInTray));
            }
            finally
            {
                ReleaseInstanceMutex();
            }
        }

        private static bool EnsureSingleInstance()
        {
            showPanelMessage = Native.RegisterWindowMessage("ScreenCurtainTool.ShowPanel");

            bool createdNew;
            instanceMutex = new System.Threading.Mutex(true, InstanceMutexName, out createdNew);
            if (createdNew) return true;

            // 已有实例在跑：广播一条消息让它把面板叫到前台，自己直接退出
            try
            {
                if (showPanelMessage != 0)
                    Native.PostMessage(Native.HWND_BROADCAST, showPanelMessage, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex) { Program.LogOnce("单实例:广播唤面板失败", ex); }

            try { instanceMutex.Dispose(); } catch { }
            instanceMutex = null;
            return false;
        }

        private static void ReleaseInstanceMutex()
        {
            if (instanceMutex == null) return;
            try { instanceMutex.ReleaseMutex(); } catch { }
            try { instanceMutex.Dispose(); } catch { }
            instanceMutex = null;
        }

        /// <summary>
        /// 分级日志：不算崩溃、但“失败得会让人莫名其妙”的地方走这里。
        /// 同一个标签在一次运行里只记一次（定时器里也不会刷爆磁盘），
        /// 平时不打扰用户，出问题时 %APPDATA%\电脑幕布\diagnostics.log 里有据可查。
        /// </summary>
        internal static void LogOnce(string tag, Exception ex)
        {
            try
            {
                if (string.IsNullOrEmpty(tag)) tag = "未分类";
                lock (tracedTags)
                {
                    if (!tracedTags.Add(tag)) return;
                }

                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "电脑幕布");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);

                string path = System.IO.Path.Combine(dir, "diagnostics.log");
                try
                {
                    System.IO.FileInfo fi = new System.IO.FileInfo(path);
                    if (fi.Exists && fi.Length > 64 * 1024) System.IO.File.Delete(path);
                }
                catch { /* 日志自身失败时不再记录，避免递归 */ }

                System.IO.File.AppendAllText(path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  [" + tag + "]  "
                    + (ex == null ? "(没有异常对象)" : ex.GetType().Name + ": " + ex.Message) + "\r\n",
                    System.Text.Encoding.UTF8);
            }
            catch { /* 日志自身失败时不再记录，避免递归 */ }
        }

        private static readonly System.Collections.Generic.HashSet<string> tracedTags =
            new System.Collections.Generic.HashSet<string>();

        /// <summary>崩溃日志：只留最近 64KB，避免无限长大</summary>
        internal static void LogCrash(Exception ex, string source)
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "电脑幕布");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);

                string path = System.IO.Path.Combine(dir, "crash.log");
                try
                {
                    System.IO.FileInfo fi = new System.IO.FileInfo(path);
                    if (fi.Exists && fi.Length > 64 * 1024) System.IO.File.Delete(path);
                }
                catch { /* 日志自身失败时不再记录，避免递归 */ }

                System.IO.File.AppendAllText(path,
                    "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  [" + source + "] ====\r\n"
                    + (ex == null ? "(没有异常对象)" : ex.ToString()) + "\r\n\r\n",
                    System.Text.Encoding.UTF8);
            }
            catch { /* 日志自身失败时不再记录，避免递归 */ }
        }
    }
}


















