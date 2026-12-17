using System;
using System.Collections;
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
[assembly: System.Reflection.AssemblyVersion("1.14.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.14.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.14.0")]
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
        public const uint MOD_WIN = 0x0008;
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

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern IntPtr GetDesktopWindow();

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

    /// <summary>
    /// 提醒时间点的计算：整点 / 整点+半点 / 每 N 分钟三种口径。
    /// 独立成静态类是为了让 --selftest 能直接断言，而不必等上几分钟去看窗口气泡。
    /// </summary>
    internal static class ReminderSchedule
    {
        /// <summary>刚过几秒仍算这一次（配合 60 秒容差，系统卡顿不会漏）</summary>
        private const double RecentWindowSeconds = 5.0;

        /// <summary>
        /// 下一个该响的时间点：算出此刻所在、或刚过去没多久的那一个点。
        /// </summary>
        public static DateTime NextDue(CurtainSettings s, DateTime now)
        {
            DateTime slot;
            if (s.ReminderMode == "at")
            {
                // 每天固定时刻：今天这个点还没过（或刚过几秒）就算今天，否则明天
                slot = now.Date.Add(AtTimeOfDay(s));
                if (now - slot > TimeSpan.FromSeconds(RecentWindowSeconds)) slot = slot.AddDays(1);
                return slot;
            }
            if (s.ReminderIsInterval)
            {
                int step = s.ReminderIntervalMinutes;
                long minutes = (long)(now - now.Date).TotalMinutes;
                slot = now.Date.AddMinutes((minutes / step) * step);
                if (now - slot > TimeSpan.FromSeconds(RecentWindowSeconds)) slot = slot.AddMinutes(step);
                return slot;
            }
            if (s.ReminderMode == "half")
            {
                slot = now.Date.AddHours(now.Hour).AddMinutes(now.Minute >= 30 ? 30 : 0);
                if (now - slot > TimeSpan.FromSeconds(RecentWindowSeconds)) slot = slot.AddMinutes(30);
                return slot;
            }
            slot = now.Date.AddHours(now.Hour);
            if (now - slot > TimeSpan.FromSeconds(RecentWindowSeconds)) slot = slot.AddHours(1);
            return slot;
        }

        /// <summary>从某个提醒点往后推一格</summary>
        public static DateTime NextAfter(CurtainSettings s, DateTime slot)
        {
            if (s.ReminderMode == "at") return slot.AddDays(1);
            if (s.ReminderIsInterval) return slot.AddMinutes(s.ReminderIntervalMinutes);
            if (s.ReminderMode == "half") return slot.AddMinutes(30);
            return slot.AddHours(1);
        }

        /// <summary>"14:30" → 当天 14:30 的偏移；写坏了退回 09:00</summary>
        public static TimeSpan AtTimeOfDay(CurtainSettings s)
        {
            TimeSpan t;
            if (TryParseTimeOfDay(s.ReminderAt, out t)) return t;
            return new TimeSpan(9, 0, 0);
        }

        /// <summary>解析 HH:mm（也接受 H:mm、8:5 这种随手写法）</summary>
        public static bool TryParseTimeOfDay(string text, out TimeSpan value)
        {
            value = TimeSpan.Zero;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Trim().Split(':');
            if (parts.Length != 2) return false;
            int h, m;
            if (!int.TryParse(parts[0].Trim(), out h)) return false;
            if (!int.TryParse(parts[1].Trim(), out m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            value = new TimeSpan(h, m, 0);
            return true;
        }

        /// <summary>「还有多久」的中文说法（面板小字与自检共用）</summary>
        public static string LeftText(TimeSpan span)
        {
            if (span.TotalMinutes < 1) return "不到 1 分钟后";
            if (span.TotalHours < 1) return ((int)Math.Round(span.TotalMinutes)) + " 分钟后";
            return ((int)span.TotalHours + " 小时 " + span.Minutes + " 分钟后");
        }

        /// <summary>提醒频率的中文说法（面板小字 / 托盘提示共用）</summary>
        public static string ModeText(CurtainSettings s)
        {
            if (s.ReminderMode == "at")
            {
                TimeSpan at = AtTimeOfDay(s);
                return "每天 " + ((int)at.TotalHours).ToString("00") + ":" + at.Minutes.ToString("00");
            }
            if (s.ReminderIsInterval) return "每 " + s.ReminderIntervalMinutes + " 分钟";
            if (s.ReminderMode == "half") return "整点与半点";
            return "每到整点";
        }
    }

    /// <summary>
    /// 「提醒频率」下拉的取值与文案。放在 Core 里是为了能被 --selftest 直接测，
    /// 也免得面板和自检各写一份、将来改一处忘另一处。
    /// </summary>
    internal static class ReminderModeUi
    {
        public static readonly string[] Keys = new string[] { "hour", "half", "at", "5", "15", "30", "60" };
        public static readonly string[] Labels = new string[] { "每到整点", "整点与半点", "每天指定时刻", "每 5 分钟", "每 15 分钟", "每 30 分钟", "每 60 分钟" };

        /// <summary>
        /// 该选中第几条。返回 Keys.Length 表示「手改 ini 写了个 1～720 的自定义分钟数」，
        /// 此时 extraLabel 是临时补的那一条文案（调用方要把它加进下拉），
        /// 千万别当成"没匹配上"退回整点——那会把用户手写的分钟数悄悄改掉。
        /// </summary>
        public static int Select(CurtainSettings s, out string extraLabel)
        {
            extraLabel = null;
            int i = Array.IndexOf(Keys, s.ReminderMode);
            if (i >= 0) return i;
            if (s.ReminderIsInterval)
            {
                extraLabel = "每 " + s.ReminderIntervalMinutes + " 分钟";
                return Keys.Length;
            }
            return -1;
        }

        /// <summary>把下拉选中的那一条写回设置（自定义那一条不动，保持原值）</summary>
        public static bool Apply(CurtainSettings s, int index)
        {
            if (index < 0 || index >= Keys.Length) return false;
            s.ReminderMode = Keys[index];
            return true;
        }
    }

    /// <summary>
    /// 一组快捷键：修饰键 + 一个主键。存盘时写成文本（"Ctrl+Alt+B"），
    /// 这样 settings.ini 可以直接手改，出问题也不至于对着一堆数字猜。
    /// </summary>
    internal struct HotkeyCombo
    {
        public uint Modifiers;   // Native.MOD_*，不含 MOD_NOREPEAT
        public Keys Key;

        public bool IsEmpty { get { return Key == Keys.None; } }

        public static HotkeyCombo From(uint mods, Keys key)
        {
            HotkeyCombo c = new HotkeyCombo();
            c.Modifiers = mods;
            c.Key = key;
            return c;
        }

        /// <summary>解析失败就退回 fallback，调用方不用自己判断</summary>
        public static HotkeyCombo Parse(string text, HotkeyCombo fallback)
        {
            HotkeyCombo c;
            return TryParse(text, out c) ? c : fallback;
        }

        public static bool TryParse(string text, out HotkeyCombo combo)
        {
            combo = new HotkeyCombo();
            if (string.IsNullOrEmpty(text)) return false;

            string[] parts = text.Split('+');
            uint mods = 0;
            Keys key = Keys.None;
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) return false;
                string low = p.ToLowerInvariant();
                if (low == "ctrl" || low == "control") { mods |= Native.MOD_CONTROL; continue; }
                if (low == "alt") { mods |= Native.MOD_ALT; continue; }
                if (low == "shift") { mods |= Native.MOD_SHIFT; continue; }
                if (low == "win" || low == "windows") { mods |= Native.MOD_WIN; continue; }

                if (key != Keys.None) return false;   // 主键只能有一个
                key = ParseKey(p);
                if (key == Keys.None) return false;
            }

            // 纯按键不监听：没有修饰键的全局热键会把正常打字吃掉
            if (key == Keys.None || mods == 0) return false;

            combo.Modifiers = mods;
            combo.Key = key;
            return true;
        }

        private static Keys ParseKey(string p)
        {
            if (p.Length == 1)
            {
                char ch = char.ToUpperInvariant(p[0]);
                if (ch >= 'A' && ch <= 'Z') return (Keys)(int)ch;
                if (ch >= '0' && ch <= '9') return Keys.D0 + (ch - '0');
            }
            if ((p[0] == 'F' || p[0] == 'f') && p.Length <= 3)
            {
                int n;
                if (int.TryParse(p.Substring(1), out n) && n >= 1 && n <= 24) return Keys.F1 + (n - 1);
            }
            try
            {
                return (Keys)Enum.Parse(typeof(Keys), p, true);
            }
            catch { return Keys.None; }
        }

        public string ToText()
        {
            if (IsEmpty) return "";
            StringBuilder sb = new StringBuilder();
            // Win 放最前：和系统里「Win+Shift+S」这种写法一致，用户手改 ini 时不会觉得别扭
            if ((Modifiers & Native.MOD_WIN) != 0) sb.Append("Win+");
            if ((Modifiers & Native.MOD_CONTROL) != 0) sb.Append("Ctrl+");
            if ((Modifiers & Native.MOD_ALT) != 0) sb.Append("Alt+");
            if ((Modifiers & Native.MOD_SHIFT) != 0) sb.Append("Shift+");

            int k = (int)Key;
            if (k >= (int)Keys.D0 && k <= (int)Keys.D9) sb.Append((char)('0' + (k - (int)Keys.D0)));
            else if (k >= (int)Keys.NumPad0 && k <= (int)Keys.NumPad9) sb.Append("Num" + (k - (int)Keys.NumPad0));
            else sb.Append(Key.ToString());
            return sb.ToString();
        }
    }

    internal class CurtainSettings
    {
        public Color CurtainColor = Color.Black;

        // 分屏独立配色：设备名（\\.\DISPLAY2）→ 颜色；没条目就跟着 CurtainColor 走
        public Dictionary<string, Color> PerScreenColors = new Dictionary<string, Color>();

        /// <summary>这块屏实际该用的幕布色</summary>
        public Color ColorForScreen(string deviceName)
        {
            if (!string.IsNullOrEmpty(deviceName))
            {
                Color c;
                if (PerScreenColors.TryGetValue(deviceName, out c)) return c;
            }
            return CurtainColor;
        }
        public int Transparency = 25;      // 0 - 95，数值越大越透明

        // 分屏独立透明度：设备名 → 0-95；没条目就跟着 Transparency 走
        public Dictionary<string, int> PerScreenTransparency = new Dictionary<string, int>();

        /// <summary>这块屏实际该用的透明度</summary>
        public int TransparencyForScreen(string deviceName)
        {
            if (!string.IsNullOrEmpty(deviceName))
            {
                int t;
                if (PerScreenTransparency.TryGetValue(deviceName, out t))
                    return Math.Max(0, Math.Min(95, t));
            }
            return Math.Max(0, Math.Min(95, Transparency));
        }

        public string ScreenKey = "ALL";   // "ALL" 或显示器设备名
        public bool ShowClock = true;
        public bool ShowSeconds = true;
        public bool ShowHint = true;
        public bool ClickThrough = true;
        public int ClockPos = 4;           // 0-8，九宫格：左上 … 右下
        public int TimeScale = 100;        // 幕布时钟字号百分比，50 - 200
        public int ReminderTimeScale = 100; // 整点提醒字号百分比，50 - 200；与幕布时钟分开
        public bool ReminderShowSeconds = false; // 整点提醒是否显示秒

        // 时钟文字外观：默认 24 小时制；12 小时制显示「下午 3:24」，可选再带一行日期
        public bool Hour12 = false;
        public bool ShowDate = false;

        // 整点提醒
        public bool ReminderOn = false;    // 每到整点弹一次提醒
        public bool ReminderChime = false; // 提醒时放一段钢琴三音
        public int ChimeVolume = 70;       // 提示音音量 0-100，0 = 静音
        public int ChimeStyle = 0;         // 0 钢琴三音 / 1 单音钟 / 2 双音（叮咚）
        public int ReminderSeconds = 7;    // 提醒从出现到完全消失的秒数（全程匀速淡出）
        public int ReminderOpacity = 88;   // 提醒幕布浓度，10 - 100，越大越不透明
        public string ReminderScreenKey = ""; // "ALL" 或显示器设备名；空 = 跟随幕布的显示屏幕
        public Color ReminderColor = Color.Empty; // 提醒幕布自己的颜色；Empty = 尚未初始化，取幕布颜色

        // 提醒频率："hour" 每到整点 / "half" 整点+半点 / "5" / "15" / "30" / "60" 每 N 分钟 / "at" 每天固定时刻
        public string ReminderMode = "hour";
        public string ReminderAt = "09:00";   // ReminderMode = "at" 时每天几点提醒，HH:mm

        // 自动撤幕：0 = 不自动；否则幕布盖上多少分钟后自己撤掉
        public int AutoHideMinutes = 0;

        // 按时段自动铺/撤：到点自动盖上，过了结束时刻自动撤掉；支持跨午夜与「仅工作日」
        public bool ScheduleOn = false;
        public string ScheduleFrom = "09:00";
        public string ScheduleTo = "18:00";
        public bool ScheduleWeekdays = false;

        // 前台跑全屏程序（游戏/播放器/PPT）时自动把幕布让开，退出全屏再自己盖回来
        public bool YieldFullscreen = false;

        // 快捷键：文本形式存盘（"Ctrl+Alt+B"），空串表示用默认值
        public string HotkeyToggle = "Ctrl+Alt+B";   // 开关幕布
        public string HotkeyPanel = "Ctrl+Alt+P";    // 叫出设置面板
        public string HotkeyQuit = "Ctrl+Alt+Q";     // 退出程序

        // 区域幕布：只为 true 时按下面的比例矩形盖住屏幕的一块，而不是整屏
        // 用 0-1 的相对坐标存，换分辨率、多屏不同尺寸都能等比还原
        public bool AreaMode = false;
        public double AreaLeft = 0.0;
        public double AreaTop = 0.0;
        public double AreaWidth = 1.0;
        public double AreaHeight = 1.0;

        // 设置面板上次留下的位置与大小；MinValue / 0 = 没存过，下次仍居中打开
        public int PanelX = int.MinValue;
        public int PanelY = int.MinValue;
        public int PanelW = 0;
        public int PanelH = 0;

        public bool ReminderIsInterval
        {
            get
            {
                int m;
                return int.TryParse(ReminderMode, out m) && m >= 1 && m <= 720;
            }
        }

        public int ReminderIntervalMinutes
        {
            get
            {
                int m;
                if (int.TryParse(ReminderMode, out m) && m >= 1 && m <= 720) return m;
                return 60;
            }
        }
    }

    /// <summary>九宫格位置换算 + 时钟绘制，幕布和预览共用同一套逻辑</summary>
    internal static class ClockRenderer
    {
        public static string Text(CurtainSettings s)
        {
            return FormatTime(DateTime.Now, s.Hour12, s.ShowSeconds);
        }

        /// <summary>时间文本：24 小时制 HH:mm(:ss)；12 小时制「下午 3:24(:05)」</summary>
        public static string FormatTime(DateTime t, bool hour12, bool showSeconds)
        {
            if (!hour12) return showSeconds ? t.ToString("HH:mm:ss") : t.ToString("HH:mm");
            int h = t.Hour % 12;
            if (h == 0) h = 12;
            return (t.Hour < 12 ? "上午 " : "下午 ") + h + ":" + t.Minute.ToString("00")
                + (showSeconds ? ":" + t.Second.ToString("00") : "");
        }

        /// <summary>日期文本：12月17日 周四</summary>
        public static string DateText(DateTime t)
        {
            string[] week = new string[] { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
            return t.Month + "月" + t.Day + "日 " + week[(int)t.DayOfWeek];
        }

        /// <summary>TimeSpan → HH:mm，存配置用（8:5 这种随手写法会被归一）</summary>
        public static string Hhmm(TimeSpan t)
        {
            return ((int)t.TotalHours).ToString("00") + ":" + t.Minutes.ToString("00");
        }

        private static Font dateFont;
        private static float dateFontSize;

        /// <summary>日期那行的小字：按幕布字号比例缓存，避免每秒重画都新建 GDI 字体句柄</summary>
        public static Font DateFont(float pixelSize)
        {
            if (dateFont == null || Math.Abs(dateFontSize - pixelSize) > 0.5f)
            {
                if (dateFont != null) dateFont.Dispose();
                dateFontSize = pixelSize;
                dateFont = new Font("Segoe UI", pixelSize, FontStyle.Bold, GraphicsUnit.Pixel);
            }
            return dateFont;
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
            DrawClock(g, area, s, font, marginX, marginY, s.CurtainColor);
        }

        /// <summary>
        /// shade 是这块屏实际用的幕布色：多屏独立配色后，字色要按自己那块屏的底色算深浅，
        /// 否则浅色幕布上还会给你压白字。
        /// </summary>
        public static void DrawClock(Graphics g, RectangleF area, CurtainSettings s, Font font, float marginX, float marginY, Color shade)
        {
            string text = Text(s);
            bool dark = IsDark(shade);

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

                if (!s.ShowDate)
                {
                    using (SolidBrush shadow = new SolidBrush(dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(60, 255, 255, 255)))
                    using (SolidBrush fore = new SolidBrush(dark ? Color.White : Color.Black))
                    {
                        g.DrawString(text, font, shadow, shadowRect, sf);
                        g.DrawString(text, font, fore, rect, sf);
                    }
                    return;
                }

                // 带日期时把「时间 + 日期」当成一整块来对齐：贴底那两行才不会把日期顶出屏幕外
                float timeH = font.Size * 1.20f;
                float datePx = Math.Max(11f, font.Size * 0.26f);
                float dateH = datePx * 1.60f;
                float blockH = timeH + dateH * 0.80f;
                float top;
                if (sf.LineAlignment == StringAlignment.Near) top = rect.Top;
                else if (sf.LineAlignment == StringAlignment.Far) top = rect.Bottom - blockH;
                else top = rect.Top + (rect.Height - blockH) / 2f;
                if (top < rect.Top) top = rect.Top;

                RectangleF timeRect = new RectangleF(rect.X, top, rect.Width, timeH);
                RectangleF dateRect = new RectangleF(rect.X, top + timeH * 0.98f, rect.Width, dateH);
                RectangleF timeShadow = timeRect;
                timeShadow.Offset(0, Math.Max(2f, font.Size * 0.03f));

                using (SolidBrush shadow = new SolidBrush(dark ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(60, 255, 255, 255)))
                using (SolidBrush fore = new SolidBrush(dark ? Color.White : Color.Black))
                {
                    g.DrawString(text, font, shadow, timeShadow, sf);
                    g.DrawString(text, font, fore, timeRect, sf);
                    g.DrawString(DateText(DateTime.Now), DateFont(datePx), fore, dateRect, sf);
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

        /// <summary>
        /// 只读模式：--snapshot / --snapshot-dialog 这类"只是为了渲一张图"的运行必须打开它。
        /// 否则面板一初始化就会把演示状态写回用户真正的 settings.ini（踩过一次，用户配色被冲掉了）。
        /// </summary>
        internal static bool ReadOnly;

        /// <summary>
        /// 便携模式：exe 旁边放着 portable.txt（或干脆已经有一份 settings.ini）时，
        /// 配置就跟着程序走，不写 %APPDATA% —— 放 U 盘、换机器、整目录拷走都能带着设置。
        /// </summary>
        internal static bool UsePortable
        {
            get
            {
                try
                {
                    string dir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                    if (string.IsNullOrEmpty(dir)) return false;
                    if (System.IO.File.Exists(System.IO.Path.Combine(dir, "portable.txt"))) return true;
                    return System.IO.File.Exists(System.IO.Path.Combine(dir, "settings.ini"));
                }
                catch { return false; }
            }
        }

        /// <summary>当前真正在用的配置文件（导入/导出、文档、自检都走这里，避免各说各话）</summary>
        internal static string ActivePath
        {
            get
            {
                if (UsePortable)
                {
                    string dir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                    return System.IO.Path.Combine(dir, "settings.ini");
                }
                string appData = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "电脑幕布");
                return System.IO.Path.Combine(appData, "settings.ini");
            }
        }

        private static string FilePath
        {
            get { return ActivePath; }
        }

        /// <summary>
        /// 把指定文件整份读进来（导入配置用）：先恢复出厂值再逐行覆盖，
        /// 否则被导入文件里缺的键会留着上一份配置的值，出现「导入了但没说的地方还是旧的」。
        /// </summary>
        public static void LoadFrom(string path, CurtainSettings s)
        {
            if (s == null || string.IsNullOrEmpty(path)) return;
            try
            {
                if (!System.IO.File.Exists(path)) return;
                ResetToDefaults(s);
                string[] lines = System.IO.File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    ApplySetting(s, line.Substring(0, idx).Trim(), line.Substring(idx + 1).Trim());
                }
                if (string.IsNullOrEmpty(s.ReminderScreenKey)) s.ReminderScreenKey = s.ScreenKey;
                if (s.ReminderColor.IsEmpty) s.ReminderColor = s.CurtainColor;
            }
            catch (Exception ex) { Program.LogOnce("配置:导入失败（保持原有设置）", ex); }
        }

        /// <summary>恢复出厂值：反射复制，以后加字段不用记着回来同步第二份清单</summary>
        public static void ResetToDefaults(CurtainSettings target)
        {
            if (target == null) return;
            CurtainSettings def = new CurtainSettings();
            System.Reflection.FieldInfo[] fields = typeof(CurtainSettings).GetFields(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            for (int i = 0; i < fields.Length; i++)
            {
                System.Reflection.FieldInfo f = fields[i];
                object val = f.GetValue(def);
                IDictionary srcDict = val as IDictionary;
                if (srcDict != null)
                {
                    IDictionary dstDict = f.GetValue(target) as IDictionary;
                    if (dstDict == null) continue;
                    dstDict.Clear();
                    foreach (DictionaryEntry entry in srcDict) dstDict[entry.Key] = entry.Value;
                    continue;
                }
                f.SetValue(target, val);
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
                    ApplySetting(s, k, v);
                }
                // 老配置没有 ReminderScreen：默认跟随幕布的显示屏幕，保持原有行为
                if (string.IsNullOrEmpty(s.ReminderScreenKey)) s.ReminderScreenKey = s.ScreenKey;
                // 老配置没有 ReminderColor：第一次取当前幕布颜色作为提醒自己的颜色，之后两套颜色互不影响
                if (s.ReminderColor.IsEmpty) s.ReminderColor = s.CurtainColor;
            }
            catch (Exception ex) { Program.LogOnce("配置:读取失败（已回退默认值）", ex); }
        }

        /// <summary>
        /// 单行 key=value 落到设置上。抽成公开静态方法有两个好处：
        /// 一是 --selftest 能直接喂各种脏值验证夹取规则，二是 Save/Load 之外的
        /// 导入配置、命令行覆盖将来也能复用同一套解析。
        /// </summary>
        public static void ApplySetting(CurtainSettings s, string k, string v)
        {
            if (s == null) return;
            k = (k ?? "").Trim();
            v = (v ?? "").Trim();
            HotkeyCombo dummyHotkey;   // 只为 TryParse 的 out 参数占个位

            // 分屏配色 / 分屏透明度：ScreenColor.<设备名>=RRGGBB、ScreenAlpha.<设备名>=0-95
            if (k.StartsWith("ScreenColor.", StringComparison.Ordinal))
            {
                string dev = k.Substring("ScreenColor.".Length).Trim();
                if (dev.Length > 0) s.PerScreenColors[dev] = ParseColor(v, s.CurtainColor);
                return;
            }
            if (k.StartsWith("ScreenAlpha.", StringComparison.Ordinal))
            {
                string dev = k.Substring("ScreenAlpha.".Length).Trim();
                int a;
                if (dev.Length > 0 && int.TryParse(v, out a))
                    s.PerScreenTransparency[dev] = Math.Max(0, Math.Min(95, a));
                return;
            }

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
                case "ReminderMode":
                    {
                        string mode = v.ToLowerInvariant();
                        int m;
                        if (mode == "hour" || mode == "half" || mode == "at") s.ReminderMode = mode;
                        else if (int.TryParse(mode, out m) && m >= 1 && m <= 720) s.ReminderMode = m.ToString();
                        break;
                    }
                case "ReminderAt":
                    {
                        TimeSpan at;
                        if (ReminderSchedule.TryParseTimeOfDay(v, out at)) s.ReminderAt = ((int)at.TotalHours).ToString("00") + ":" + at.Minutes.ToString("00");
                        break;
                    }
                case "AutoHideMinutes":
                    {
                        int min;
                        if (int.TryParse(v, out min)) s.AutoHideMinutes = Math.Max(0, Math.Min(720, min));
                        break;
                    }
                case "YieldFullscreen": s.YieldFullscreen = v == "1"; break;
                case "Hour12": s.Hour12 = v == "1"; break;
                case "ShowDate": s.ShowDate = v == "1"; break;
                case "ChimeVolume":
                    {
                        int vol;
                        if (int.TryParse(v, out vol)) s.ChimeVolume = Math.Max(0, Math.Min(100, vol));
                        break;
                    }
                case "ChimeStyle":
                    {
                        int st;
                        if (int.TryParse(v, out st) && st >= 0 && st <= 2) s.ChimeStyle = st;
                        break;
                    }
                case "ScheduleOn": s.ScheduleOn = v == "1"; break;
                case "ScheduleFrom":
                    {
                        TimeSpan from;
                        if (ReminderSchedule.TryParseTimeOfDay(v, out from)) s.ScheduleFrom = ClockRenderer.Hhmm(from);
                        break;
                    }
                case "ScheduleTo":
                    {
                        TimeSpan to;
                        if (ReminderSchedule.TryParseTimeOfDay(v, out to)) s.ScheduleTo = ClockRenderer.Hhmm(to);
                        break;
                    }
                case "ScheduleWeekdays": s.ScheduleWeekdays = v == "1"; break;
                case "HotkeyToggle": if (HotkeyCombo.TryParse(v, out dummyHotkey)) s.HotkeyToggle = dummyHotkey.ToText(); break;
                case "HotkeyPanel": if (HotkeyCombo.TryParse(v, out dummyHotkey)) s.HotkeyPanel = dummyHotkey.ToText(); break;
                case "HotkeyQuit": if (HotkeyCombo.TryParse(v, out dummyHotkey)) s.HotkeyQuit = dummyHotkey.ToText(); break;
                case "AreaMode": s.AreaMode = v == "1"; break;
                case "AreaLeft": s.AreaLeft = ParseRatio(v, s.AreaLeft); break;
                case "AreaTop": s.AreaTop = ParseRatio(v, s.AreaTop); break;
                case "AreaWidth": s.AreaWidth = ParseRatio(v, s.AreaWidth); break;
                case "AreaHeight": s.AreaHeight = ParseRatio(v, s.AreaHeight); break;
                case "PanelX": { int px; if (int.TryParse(v, out px)) s.PanelX = px; break; }
                case "PanelY": { int py; if (int.TryParse(v, out py)) s.PanelY = py; break; }
                case "PanelW":
                    {
                        int pw;
                        if (int.TryParse(v, out pw)) s.PanelW = pw > 0 ? pw : 0;
                        break;
                    }
                case "PanelH":
                    {
                        int ph;
                        if (int.TryParse(v, out ph)) s.PanelH = ph > 0 ? ph : 0;
                        break;
                    }
            }
        }

        public static void Save(CurtainSettings s)
        {
            if (ReadOnly) return;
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
                    "ReminderOpacity=" + s.ReminderOpacity,
                    "ReminderMode=" + s.ReminderMode,
                    "ReminderAt=" + s.ReminderAt,
                    "AutoHideMinutes=" + s.AutoHideMinutes,
                    "YieldFullscreen=" + (s.YieldFullscreen ? "1" : "0"),
                    "Hour12=" + (s.Hour12 ? "1" : "0"),
                    "ShowDate=" + (s.ShowDate ? "1" : "0"),
                    "ChimeVolume=" + s.ChimeVolume,
                    "ChimeStyle=" + s.ChimeStyle,
                    "ScheduleOn=" + (s.ScheduleOn ? "1" : "0"),
                    "ScheduleFrom=" + s.ScheduleFrom,
                    "ScheduleTo=" + s.ScheduleTo,
                    "ScheduleWeekdays=" + (s.ScheduleWeekdays ? "1" : "0"),
                    "HotkeyToggle=" + s.HotkeyToggle,
                    "HotkeyPanel=" + s.HotkeyPanel,
                    "HotkeyQuit=" + s.HotkeyQuit,
                    "AreaMode=" + (s.AreaMode ? "1" : "0"),
                    "AreaLeft=" + s.AreaLeft.ToString("0.####"),
                    "AreaTop=" + s.AreaTop.ToString("0.####"),
                    "AreaWidth=" + s.AreaWidth.ToString("0.####"),
                    "AreaHeight=" + s.AreaHeight.ToString("0.####"),
                    "PanelX=" + s.PanelX,
                    "PanelY=" + s.PanelY,
                    "PanelW=" + s.PanelW,
                    "PanelH=" + s.PanelH
                };
                // 先写临时文件再整体替换：中途断电/被杀进程时，宁可留着上一份完整配置，
                // 也不要把 settings.ini 写成半截（否则下次启动会读到一堆默认值）。
                string tmp = FilePath + ".tmp";
                List<string> outLines = new List<string>(lines);
                foreach (KeyValuePair<string, Color> kv in s.PerScreenColors)
                    outLines.Add("ScreenColor." + kv.Key + "=" + kv.Value.R.ToString("X2") + kv.Value.G.ToString("X2") + kv.Value.B.ToString("X2"));
                foreach (KeyValuePair<string, int> kv in s.PerScreenTransparency)
                    outLines.Add("ScreenAlpha." + kv.Key + "=" + kv.Value);
                System.IO.File.WriteAllLines(tmp, outLines.ToArray(), System.Text.Encoding.UTF8);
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

        /// <summary>0-1 的相对坐标；写成 0.25 或 25% 都能认，超出范围就夹回去</summary>
        private static double ParseRatio(string v, double fallback)
        {
            if (string.IsNullOrEmpty(v)) return fallback;
            string t = v.Trim();
            bool percent = t.EndsWith("%");
            if (percent) t = t.Substring(0, t.Length - 1).Trim();
            double d;
            if (!double.TryParse(t, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out d)) return fallback;
            if (percent) d = d / 100.0;
            if (d < 0) d = 0;
            if (d > 1) d = 1;
            return d;
        }
    }

    /// <summary>
    /// 提示音：全部在内存里合成，不依赖外部音频文件。
    /// style 0 = 钢琴三音下行（E4→C4→A3，A2 垫底）5.6 秒；1 = 单音「叮」；2 = 双音「叮咚」。
    /// 音量在合成时按峰值缩放：SoundPlayer 本身没法调音量，只能把音量烘进波形。
    /// </summary>
    internal static class Chime
    {
        private const int Rate = 44100;
        private const double PeakTarget = 0.130;
        private static readonly Dictionary<string, SoundPlayer> players = new Dictionary<string, SoundPlayer>();

        public static void Play(int style, int volume)
        {
            try
            {
                int v = Math.Max(0, Math.Min(100, volume));
                if (v <= 0) return;
                if (style < 0 || style > 2) style = 0;
                int bucket = Math.Max(10, v - (v % 10));   // 每 10% 一档，缓存不会随拖动无限增长
                string key = style + ":" + bucket;

                SoundPlayer player;
                if (!players.TryGetValue(key, out player))
                {
                    if (players.Count >= 24) players.Clear();
                    player = new SoundPlayer(BuildWav(style, bucket));
                    player.Load();
                    players[key] = player;
                }
                player.Play();
            }
            catch (Exception ex) { Program.LogOnce("提示音:播放失败", ex); }
        }

        internal static double LengthOf(int style)
        {
            if (style == 1) return 1.4;
            if (style == 2) return 2.0;
            return 5.6;
        }

        private static MemoryStream BuildWav(int style, int volume)
        {
            double length = LengthOf(style);
            int samples = (int)Math.Round(Rate * length);
            double[] buffer = new double[samples];

            if (style == 1)
            {
                Note(buffer, 880.00, 0.00, 1.2, 0.95);
            }
            else if (style == 2)
            {
                Note(buffer, 880.00, 0.00, 0.9, 0.95);
                Note(buffer, 659.25, 0.22, 1.2, 0.90);
            }
            else
            {
                Note(buffer, 329.63, 0.00, 2.5, 1.00);  // E4
                Note(buffer, 261.63, 0.34, 2.5, 0.95);  // C4
                Note(buffer, 220.00, 0.68, 2.8, 0.92);  // A3
                Note(buffer, 110.00, 0.72, 3.2, 0.55);  // A2 垫底

                Echo(buffer, 0.18, 0.26);
                Echo(buffer, 0.36, 0.15);
                Echo(buffer, 0.55, 0.08);
            }

            double peak = 0.0;
            for (int i = 0; i < samples; i++)
            {
                double v = Math.Abs(buffer[i]);
                if (v > peak) peak = v;
            }
            // 音量按 70% 为基准等比缩放：拖到 100% 也不会削顶失真，拖到 10% 还能听见
            double target = PeakTarget * (volume / 70.0);
            if (target > 0.35) target = 0.35;
            if (target < 0.02) target = 0.02;
            double gain = peak > 0.0001 ? target / peak : 0.0;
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

    /// <summary>一套现成的外观：换场景（护眼 / 专注 / 极淡 / 深蓝）时一键切换，不用再逐项拖滑块</summary>
    internal class CurtainPreset
    {
        public string Name;
        public string ShortName;
        public Color Color;
        public int Transparency;
        public bool ShowClock;

        public CurtainPreset(string name, string shortName, Color color, int transparency, bool showClock)
        {
            Name = name;
            ShortName = shortName;
            Color = color;
            Transparency = transparency;
            ShowClock = showClock;
        }
    }

    internal static class CurtainPresets
    {
        public static readonly CurtainPreset[] All = new CurtainPreset[]
        {
            new CurtainPreset("护眼（深灰 35%）", "护眼", Color.FromArgb(0x1E, 0x1E, 0x1E), 35, true),
            new CurtainPreset("专注（纯黑 95%）", "专注", Color.Black, 95, true),
            new CurtainPreset("极淡（纯黑 10%）", "极淡", Color.Black, 10, true),
            new CurtainPreset("深蓝（30%）", "深蓝", Color.FromArgb(0x0B, 0x25, 0x45), 30, true)
        };

        /// <summary>
        /// 预设落到设置上：连分屏单独配的颜色/浓度一起清掉。
        /// 不清的话“选了极淡但副屏还是 70%”，用户会以为预设没生效。
        /// </summary>
        public static void Apply(CurtainSettings s, CurtainPreset p)
        {
            if (s == null || p == null) return;
            s.CurtainColor = p.Color;
            s.Transparency = Math.Max(0, Math.Min(95, p.Transparency));
            s.ShowClock = p.ShowClock;
            s.PerScreenColors.Clear();
            s.PerScreenTransparency.Clear();
        }
    }

    /// <summary>按时段自动铺/撤幕：只回答一个问题——「现在这一刻该不该盖着」</summary>
    internal static class TimeBand
    {
        public static bool InBand(CurtainSettings s, DateTime now)
        {
            if (s == null || !s.ScheduleOn) return false;
            if (s.ScheduleWeekdays
                && (now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday))
                return false;

            TimeSpan from, to;
            if (!ReminderSchedule.TryParseTimeOfDay(s.ScheduleFrom, out from)) return false;
            if (!ReminderSchedule.TryParseTimeOfDay(s.ScheduleTo, out to)) return false;
            if (from == to) return false;

            TimeSpan t = now.TimeOfDay;
            if (from < to) return t >= from && t < to;
            return t >= from || t < to;   // 跨午夜，例如 22:00 - 06:00
        }
    }

}
