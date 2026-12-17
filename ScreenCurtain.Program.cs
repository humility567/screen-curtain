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
    internal static class Program
    {
        private const string InstanceMutexName = @"Local\ScreenCurtainTool.SingleInstance";

        private static System.Threading.Mutex instanceMutex;
        private static int showPanelMessage;
        private static int toggleMessage;
        private static bool pendingToggle;

        /// <summary>第二个实例用它广播“把面板叫出来”；0 表示注册失败</summary>
        internal static int ShowPanelMessage { get { return showPanelMessage; } }

        /// <summary>第二个实例用它广播“切换幕布铺/撤”；0 表示注册失败</summary>
        internal static int ToggleMessage { get { return toggleMessage; } }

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
                MaybeAutoRestart("界面线程");
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                LogCrash(e.ExceptionObject as Exception, "后台线程");
                MaybeAutoRestart("后台线程");
            };

            bool testMode = false;
            bool snapshotMode = false;
            string snapshotPath = null;
            bool dialogSnapshotMode = false;
            string dialogSnapshotPath = null;
            bool selfTestMode = false;
            bool startInTray = false;
            bool wantToggle = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--test", StringComparison.OrdinalIgnoreCase)) testMode = true;
                if (string.Equals(args[i], "--selftest", StringComparison.OrdinalIgnoreCase)) selfTestMode = true;
                if (string.Equals(args[i], "--startup", StringComparison.OrdinalIgnoreCase)) startInTray = true;
                if (string.Equals(args[i], "--restarted", StringComparison.OrdinalIgnoreCase)) autoRestarted = true;
                if (string.Equals(args[i], "--toggle", StringComparison.OrdinalIgnoreCase)) wantToggle = true;
                // --show：已有实例在跑时把面板叫到前台（与默认第二次双击 exe 行为一致，无需额外分支）
                if (string.Equals(args[i], "--snapshot-dialog", StringComparison.OrdinalIgnoreCase))
                {
                    dialogSnapshotMode = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) dialogSnapshotPath = args[i + 1];
                }
                if (string.Equals(args[i], "--snapshot", StringComparison.OrdinalIgnoreCase))
                {
                    snapshotMode = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) snapshotPath = args[i + 1];
                }
            }

            if (snapshotMode)
            {
                // 文档用：不开交互界面，直接把设置面板渲染成一张干净 PNG 后退出
                // 只读：渲图绝不能顺手改写用户真正的配置
                SettingsStore.ReadOnly = true;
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

            if (dialogSnapshotMode)
            {
                // 文档/自查用：把「设置快捷键」对话框也渲成 PNG，不用真的弹给用户看
                SettingsStore.ReadOnly = true;
                try
                {
                    CurtainSettings ds = new CurtainSettings();
                    SettingsStore.Load(ds);
                    using (HotkeyDialog dlg = new HotkeyDialog(ds))
                    {
                        SnapshotForm(dlg, dialogSnapshotPath);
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

            if (selfTestMode)
            {
                // 无界面自检：算法类断言全跑一遍，结果写 自检报告.txt，退出码 0=全过
                Environment.Exit(RunSelfTest());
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
            pendingToggle = wantToggle;
            if (!EnsureSingleInstance()) return;

            try
            {
                appRunning = true;
                Application.Run(new ControlPanel(startInTray));
            }
            finally
            {
                ReleaseInstanceMutex();
            }
        }

        /// <summary>把任意窗口渲成一张 PNG（不带鼠标悬停和焦点框），给文档与自查用</summary>
        internal static void SnapshotForm(Form f, string path)
        {
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(Application.StartupPath, "效果预览-快捷键.png");

            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(0, 0);
            f.ShowInTaskbar = false;
            f.Show();
            f.Activate();
            for (int i = 0; i < 8; i++)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(40);
            }

            using (Bitmap bmp = new Bitmap(f.Width, f.Height))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try { Native.PrintWindow(f.Handle, hdc, 2); }
                finally { g.ReleaseHdc(hdc); }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        /// <summary>
        /// 无界面自检：把「算得对不对」的部分全断言一遍（快捷键解析、提醒时间点、区域换算、分屏取色），
        /// 结果写 exe 同目录的 自检报告.txt，退出码 0 = 全过、1 = 有失败。
        /// 定时提醒这种要等时间的功能，先靠它兜住算法错误，不必每次都盯着屏幕等一刻钟。
        /// </summary>
        internal static int RunSelfTest()
        {
            StringBuilder sb = new StringBuilder();
            int fail = 0;
            Action<bool, string> check = delegate(bool ok, string name)
            {
                sb.AppendLine((ok ? "[OK]   " : "[FAIL] ") + name);
                if (!ok) fail++;
            };

            sb.AppendLine("电脑幕布 v" + System.Windows.Forms.Application.ProductVersion
                + " 自检报告   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("------------------------------------------------------------");

            // 1) 快捷键文本 <-> 组合键
            HotkeyCombo hc;
            check(HotkeyCombo.TryParse("Ctrl+Alt+B", out hc) && hc.ToText() == "Ctrl+Alt+B", "快捷键：Ctrl+Alt+B 解析后原样回写");
            check(HotkeyCombo.TryParse("ctrl+shift+f9", out hc) && hc.ToText() == "Ctrl+Shift+F9", "快捷键：ctrl+shift+f9 归一成 Ctrl+Shift+F9");
            check(HotkeyCombo.TryParse("Ctrl+Alt+1", out hc) && hc.ToText() == "Ctrl+Alt+1", "快捷键：数字键 Ctrl+Alt+1");
            check(HotkeyCombo.TryParse("Win+Shift+S", out hc) && hc.ToText() == "Win+Shift+S", "快捷键：Win+Shift+S");
            check(!HotkeyCombo.TryParse("B", out hc), "快捷键：裸键 B 被拒（没有修饰键会吃掉正常打字）");
            check(!HotkeyCombo.TryParse("Ctrl+Alt", out hc), "快捷键：只有修饰键被拒");
            check(!HotkeyCombo.TryParse("Ctrl+A+B", out hc), "快捷键：两个主键被拒");
            check(!HotkeyCombo.TryParse("Ctrl+Alt+Nope", out hc), "快捷键：不认识的键名被拒");

            // 2) 提醒时间点
            CurtainSettings hourMode = new CurtainSettings();
            hourMode.ReminderMode = "hour";
            check(ReminderSchedule.NextDue(hourMode, new DateTime(2026, 12, 17, 10, 23, 0)) == new DateTime(2026, 12, 17, 11, 0, 0),
                "整点：10:23 → 11:00");
            check(ReminderSchedule.NextDue(hourMode, new DateTime(2026, 12, 17, 10, 0, 3)) == new DateTime(2026, 12, 17, 10, 0, 0),
                "整点：10:00:03 仍算刚过去的 10:00（容差内不漏响）");

            CurtainSettings halfMode = new CurtainSettings();
            halfMode.ReminderMode = "half";
            check(ReminderSchedule.NextDue(halfMode, new DateTime(2026, 12, 17, 10, 20, 0)) == new DateTime(2026, 12, 17, 10, 30, 0),
                "半点：10:20 → 10:30");
            check(ReminderSchedule.NextDue(halfMode, new DateTime(2026, 12, 17, 10, 40, 0)) == new DateTime(2026, 12, 17, 11, 0, 0),
                "半点：10:40 → 11:00");
            check(ReminderSchedule.NextAfter(halfMode, new DateTime(2026, 12, 17, 10, 30, 0)) == new DateTime(2026, 12, 17, 11, 0, 0),
                "半点：10:30 的下一格是 11:00");

            CurtainSettings fiveMode = new CurtainSettings();
            fiveMode.ReminderMode = "5";
            check(ReminderSchedule.NextDue(fiveMode, new DateTime(2026, 12, 17, 10, 23, 0)) == new DateTime(2026, 12, 17, 10, 25, 0),
                "每5分钟：10:23 → 10:25");
            check(ReminderSchedule.NextAfter(fiveMode, new DateTime(2026, 12, 17, 10, 25, 0)) == new DateTime(2026, 12, 17, 10, 30, 0),
                "每5分钟：10:25 的下一格是 10:30");

            CurtainSettings oneMode = new CurtainSettings();
            oneMode.ReminderMode = "1";
            DateTime cur = ReminderSchedule.NextDue(oneMode, new DateTime(2026, 12, 17, 0, 0, 0));
            bool perMinute = true;
            for (int i = 0; i < 1440; i++)
            {
                DateTime nx = ReminderSchedule.NextAfter(oneMode, cur);
                if (nx - cur != TimeSpan.FromMinutes(1)) { perMinute = false; break; }
                cur = nx;
            }
            check(perMinute, "每1分钟：连推 1440 格都是整分钟、不跳格（挂一夜也不会错位）");

            // 2.5) 手改 ini 的分钟数不能被面板下拉悄悄改回整点
            string extraLabel;
            int idxCustom = ReminderModeUi.Select(oneMode, out extraLabel);
            check(idxCustom == ReminderModeUi.Keys.Length && extraLabel == "每 1 分钟",
                "频率下拉：ini 里写 1 分钟会补一条「每 1 分钟」，不退回整点");
            CurtainSettings fiveUi = new CurtainSettings();
            fiveUi.ReminderMode = "5";
            int idxFive = ReminderModeUi.Select(fiveUi, out extraLabel);
            check(idxFive == 3 && extraLabel == null && ReminderModeUi.Apply(fiveUi, idxFive) && fiveUi.ReminderMode == "5",
                "频率下拉：每 5 分钟对应第 4 条，选中后原样写回");
            check(!ReminderModeUi.Apply(oneMode, ReminderModeUi.Keys.Length) && oneMode.ReminderMode == "1",
                "频率下拉：自定义那一条不改动设置（不然一开面板就被改成整点）");

            // 3) 区域幕布换算
            Screen sc0 = Screen.PrimaryScreen;
            if (sc0 != null)
            {
                CurtainSettings full = new CurtainSettings();
                check(CurtainForm.AreaOf(sc0, full) == sc0.Bounds, "区域：默认（未开区域）= 整块屏幕");

                CurtainSettings quarter = new CurtainSettings();
                quarter.AreaMode = true;
                quarter.AreaLeft = 0.25;
                quarter.AreaTop = 0.5;
                quarter.AreaWidth = 0.5;
                quarter.AreaHeight = 0.25;
                Rectangle b = sc0.Bounds;
                Rectangle r1 = CurtainForm.AreaOf(sc0, quarter);
                bool areaOk = Math.Abs(r1.Left - (b.Left + b.Width / 4)) <= 1
                    && Math.Abs(r1.Top - (b.Top + b.Height / 2)) <= 1
                    && Math.Abs(r1.Width - b.Width / 2) <= 1
                    && Math.Abs(r1.Height - b.Height / 4) <= 1;
                check(areaOk, "区域：25% 起点 + 50%×25% 大小按比例落到屏幕像素");

                CurtainSettings outside = new CurtainSettings();
                outside.AreaMode = true;
                outside.AreaLeft = 0.9;
                outside.AreaTop = 0.9;
                outside.AreaWidth = 0.5;
                outside.AreaHeight = 0.5;
                Rectangle r2 = CurtainForm.AreaOf(sc0, outside);
                check(b.Contains(r2), "区域：越界的选区会被收回屏幕内（不会盖到别的屏上）");
            }
            else
            {
                check(false, "区域：拿不到主屏信息，无法校验");
            }

            // 4) 分屏配色回落
            string dev2 = @"\\.\DISPLAY2";
            CurtainSettings cs = new CurtainSettings();
            cs.PerScreenColors[dev2] = Color.FromArgb(0x12, 0x34, 0x56);
            check(cs.ColorForScreen(dev2).ToArgb() == Color.FromArgb(0x12, 0x34, 0x56).ToArgb(),
                "分屏配色：配过的屏取到自己的颜色");
            check(cs.ColorForScreen(@"\\.\DISPLAY9").ToArgb() == cs.CurtainColor.ToArgb(),
                "分屏配色：没配过的屏回落到全局颜色");
            check(ClockRenderer.IsDark(Color.Black) && !ClockRenderer.IsDark(Color.White),
                "分屏配色：深浅判断正确（白底用黑字、黑底用白字）");

            // 5) 每天固定时刻
            CurtainSettings atMode = new CurtainSettings();
            atMode.ReminderMode = "at";
            atMode.ReminderAt = "14:30";
            check(ReminderSchedule.NextDue(atMode, new DateTime(2026, 12, 17, 9, 0, 0)) == new DateTime(2026, 12, 17, 14, 30, 0),
                "指定时刻：09:00 时下一个是当天 14:30");
            check(ReminderSchedule.NextDue(atMode, new DateTime(2026, 12, 17, 16, 0, 0)) == new DateTime(2026, 12, 18, 14, 30, 0),
                "指定时刻：16:00 时下一个是明天 14:30");
            check(ReminderSchedule.NextDue(atMode, new DateTime(2026, 12, 17, 14, 30, 3)) == new DateTime(2026, 12, 17, 14, 30, 0),
                "指定时刻：14:30:03 仍算刚过去的 14:30（容差内不漏响）");
            check(ReminderSchedule.NextAfter(atMode, new DateTime(2026, 12, 17, 14, 30, 0)) == new DateTime(2026, 12, 18, 14, 30, 0),
                "指定时刻：下一格是明天同一时刻");
            check(ReminderSchedule.ModeText(atMode) == "每天 14:30", "指定时刻：面板文案为「每天 14:30」");
            TimeSpan tp;
            check(ReminderSchedule.TryParseTimeOfDay("8:5", out tp) && tp == new TimeSpan(8, 5, 0),
                "指定时刻：8:5 这种随手写法能解析");
            check(!ReminderSchedule.TryParseTimeOfDay("25:00", out tp) && !ReminderSchedule.TryParseTimeOfDay("9点", out tp),
                "指定时刻：25:00 / 9点 这类脏值被拒");

            // 6) 每屏独立透明度
            string devB = @"\\.\DISPLAY2";
            CurtainSettings tr = new CurtainSettings();
            tr.Transparency = 25;
            tr.PerScreenTransparency[devB] = 10;
            check(tr.TransparencyForScreen(devB) == 10, "分屏透明度：配过的屏取到自己的浓度（10%）");
            check(tr.TransparencyForScreen(@"\\.\DISPLAY9") == 25, "分屏透明度：没配过的屏回落到全局（25%）");
            SettingsStore.ApplySetting(tr, "ScreenAlpha." + devB, "999");
            check(tr.PerScreenTransparency[devB] == 95, "分屏透明度：超出 0-95 的值被夹住（999 → 95）");

            // 7) 配置解析（以前只有人工试，没有断言）
            CurtainSettings ps = new CurtainSettings();
            SettingsStore.ApplySetting(ps, "Transparency", "120");
            check(ps.Transparency == 95, "配置解析：Transparency 120 被夹到 95");
            SettingsStore.ApplySetting(ps, "AreaLeft", "25%");
            check(Math.Abs(ps.AreaLeft - 0.25) < 0.0001, "配置解析：AreaLeft 支持 25% 写法");
            SettingsStore.ApplySetting(ps, "ReminderMode", "7");
            check(ps.ReminderMode == "7" && ps.ReminderIntervalMinutes == 7, "配置解析：ReminderMode=7 是每 7 分钟");
            ps.ReminderAt = "14:30";
            SettingsStore.ApplySetting(ps, "ReminderAt", "写坏了");
            check(ps.ReminderAt == "14:30", "配置解析：ReminderAt 写坏时保留原值，不被清成空");
            SettingsStore.ApplySetting(ps, "YieldFullscreen", "1");
            check(ps.YieldFullscreen, "配置解析：YieldFullscreen=1 生效");
            SettingsStore.ApplySetting(ps, "HotkeyToggle", "Ctrl+Shift+F9");
            check(ps.HotkeyToggle == "Ctrl+Shift+F9", "配置解析：快捷键文本归一后写回");

            // 8) 剩余时间文案
            check(ReminderSchedule.LeftText(TimeSpan.FromSeconds(30)) == "不到 1 分钟后", "剩余时间：30 秒 → 不到 1 分钟后");
            check(ReminderSchedule.LeftText(TimeSpan.FromMinutes(59)) == "59 分钟后", "剩余时间：59 分钟");
            check(ReminderSchedule.LeftText(TimeSpan.FromMinutes(135)) == "2 小时 15 分钟后", "剩余时间：135 分钟 → 2 小时 15 分钟后");

            // 9) 12 小时制与日期
            DateTime noon = new DateTime(2026, 12, 17, 12, 5, 9);
            DateTime midnight = new DateTime(2026, 12, 18, 0, 5, 9);
            DateTime afternoon = new DateTime(2026, 12, 17, 15, 24, 5);
            check(ClockRenderer.FormatTime(noon, false, true) == "12:05:09", "12/24 小时制：24 小时制带秒");
            check(ClockRenderer.FormatTime(noon, false, false) == "12:05", "12/24 小时制：24 小时制不带秒");
            check(ClockRenderer.FormatTime(afternoon, true, false) == "下午 3:24", "12 小时制：15:24 → 下午 3:24");
            check(ClockRenderer.FormatTime(midnight, true, false) == "上午 12:05", "12 小时制：0:05 → 上午 12:05（不是 0 点）");
            check(ClockRenderer.FormatTime(new DateTime(2026, 12, 17, 11, 5, 0), true, true) == "上午 11:05:00",
                "12 小时制：11:05 仍是上午、带秒补零");
            check(ClockRenderer.DateText(new DateTime(2026, 12, 17)) == "12月17日 周四", "日期：2026-12-17 → 12月17日 周四");
            check(ClockRenderer.DateText(new DateTime(2026, 12, 20)) == "12月20日 周日", "日期：2026-12-20 → 周日");
            check(ClockRenderer.Hhmm(new TimeSpan(8, 5, 0)) == "08:05", "时刻归一：8:05 → 08:05");

            // 10) 按时段自动铺/撤
            CurtainSettings band = new CurtainSettings();
            band.ScheduleOn = true;
            band.ScheduleFrom = "09:00";
            band.ScheduleTo = "18:00";
            check(TimeBand.InBand(band, new DateTime(2026, 12, 17, 12, 0, 0)), "时段：12:00 在 09:00-18:00 内");
            check(!TimeBand.InBand(band, new DateTime(2026, 12, 17, 8, 59, 0)), "时段：08:59 在段外");
            check(!TimeBand.InBand(band, new DateTime(2026, 12, 17, 18, 0, 0)), "时段：正好 18:00 已算段外（左闭右开）");
            band.ScheduleFrom = "22:00";
            band.ScheduleTo = "06:00";
            check(TimeBand.InBand(band, new DateTime(2026, 12, 17, 23, 30, 0)), "时段：跨午夜 23:30 在内");
            check(TimeBand.InBand(band, new DateTime(2026, 12, 18, 5, 59, 0)), "时段：跨午夜 05:59 在内");
            check(!TimeBand.InBand(band, new DateTime(2026, 12, 18, 6, 0, 0)), "时段：跨午夜 06:00 已结束");
            band.ScheduleWeekdays = true;
            check(!TimeBand.InBand(band, new DateTime(2026, 12, 19, 23, 30, 0)), "时段：仅工作日时周六不铺（2026-12-19 周六）");
            band.ScheduleWeekdays = false;
            band.ScheduleOn = false;
            check(!TimeBand.InBand(band, new DateTime(2026, 12, 17, 12, 0, 0)), "时段：总开关关掉后一律不铺");
            band.ScheduleOn = true;
            band.ScheduleFrom = "09:00";
            band.ScheduleTo = "09:00";
            check(!TimeBand.InBand(band, new DateTime(2026, 12, 17, 9, 0, 0)), "时段：起止相同视为不启用（不然会全天盖着）");

            // 11) 提醒声音
            CurtainSettings snd = new CurtainSettings();
            SettingsStore.ApplySetting(snd, "ChimeVolume", "120");
            check(snd.ChimeVolume == 100, "提示音：音量 120 被夹到 100");
            SettingsStore.ApplySetting(snd, "ChimeVolume", "-5");
            check(snd.ChimeVolume == 0, "提示音：音量负数被夹到 0");
            SettingsStore.ApplySetting(snd, "ChimeStyle", "9");
            check(snd.ChimeStyle == 0, "提示音：音色 9 是脏值，保持默认 0");
            SettingsStore.ApplySetting(snd, "ChimeStyle", "2");
            check(snd.ChimeStyle == 2, "提示音：音色 2 生效");
            check(Chime.LengthOf(0) > Chime.LengthOf(2) && Chime.LengthOf(2) > Chime.LengthOf(1),
                "提示音：三音最长、叮咚居中、单音最短");

            // 12) 配置导入导出 / 便携模式
            SettingsStore.ApplySetting(snd, "ScheduleFrom", "6:7");
            check(snd.ScheduleFrom == "06:07", "配置解析：ScheduleFrom 写 6:7 归一成 06:07");
            snd.ScheduleFrom = "09:00";
            SettingsStore.ApplySetting(snd, "ScheduleFrom", "写坏了");
            check(snd.ScheduleFrom == "09:00", "配置解析：ScheduleFrom 脏值保留原值");
            check(!string.IsNullOrEmpty(SettingsStore.ActivePath), "便携模式：配置路径非空");
            bool portableFlag = File.Exists(Path.Combine(Application.StartupPath, "portable.txt"))
                || File.Exists(Path.Combine(Application.StartupPath, "settings.ini"));
            check(SettingsStore.UsePortable == portableFlag,
                "便携模式：exe 旁有 portable.txt 或 settings.ini 时判定为便携");

            CurtainSettings imported = new CurtainSettings();
            imported.Transparency = 88;
            imported.CurtainColor = Color.FromArgb(1, 2, 3);
            imported.PerScreenTransparency[devB] = 55;
            SettingsStore.ResetToDefaults(imported);
            check(imported.Transparency == new CurtainSettings().Transparency, "导入：ResetToDefaults 把透明度恢复出厂");
            check(imported.PerScreenTransparency.Count == 0, "导入：ResetToDefaults 顺手清掉分屏浓度");

            // 13) 预设方案
            CurtainSettings ps2 = new CurtainSettings();
            ps2.PerScreenColors[devB] = Color.Red;
            ps2.PerScreenTransparency[devB] = 80;
            CurtainPresets.Apply(ps2, CurtainPresets.All[2]);
            check(ps2.Transparency == 10 && ps2.CurtainColor.ToArgb() == Color.Black.ToArgb(),
                "预设：选「极淡」后浓度 10%、纯黑");
            check(ps2.PerScreenColors.Count == 0 && ps2.PerScreenTransparency.Count == 0,
                "预设：应用后清掉分屏单独配色/浓度（否则副屏还是旧的）");
            check(CurtainPresets.All.Length == 4, "预设：内置四套方案");
            bool shortNamesOk = true;
            for (int pi = 0; pi < CurtainPresets.All.Length; pi++)
            {
                if (string.IsNullOrEmpty(CurtainPresets.All[pi].ShortName)) shortNamesOk = false;
            }
            check(shortNamesOk, "预设：每套都有面板按钮用的短名");

            // 14) 面板位置记忆
            CurtainSettings pb = new CurtainSettings();
            SettingsStore.ApplySetting(pb, "PanelX", "120");
            SettingsStore.ApplySetting(pb, "PanelY", "80");
            SettingsStore.ApplySetting(pb, "PanelW", "700");
            SettingsStore.ApplySetting(pb, "PanelH", "900");
            check(pb.PanelX == 120 && pb.PanelY == 80 && pb.PanelW == 700 && pb.PanelH == 900,
                "面板位置：PanelX/Y/W/H 读入并保留");
            SettingsStore.ApplySetting(pb, "PanelW", "-10");
            check(pb.PanelW == 0, "面板位置：宽度脏值夹回 0（视为未存过）");
            CurtainSettings pbDef = new CurtainSettings();
            pbDef.PanelX = 5; pbDef.PanelY = 6; pbDef.PanelW = 700; pbDef.PanelH = 900;
            SettingsStore.ResetToDefaults(pbDef);
            check(pbDef.PanelW == 0 && pbDef.PanelX == int.MinValue, "面板位置：恢复出厂清空面板坐标");

            sb.AppendLine("------------------------------------------------------------");
            sb.AppendLine(fail == 0 ? "全部通过。" : ("失败 " + fail + " 项。"));

            try { File.WriteAllText(Path.Combine(Application.StartupPath, "自检报告.txt"), sb.ToString(), System.Text.Encoding.UTF8); }
            catch (Exception ex) { LogOnce("自检:写报告失败", ex); }

            return fail == 0 ? 0 : 1;
        }

        private static bool EnsureSingleInstance()
        {
            showPanelMessage = Native.RegisterWindowMessage("ScreenCurtainTool.ShowPanel");
            toggleMessage = Native.RegisterWindowMessage("ScreenCurtainTool.ToggleCurtain");

            bool createdNew;
            instanceMutex = new System.Threading.Mutex(true, InstanceMutexName, out createdNew);
            if (createdNew) return true;

            // 已有实例在跑：按命令行意图广播「叫面板」或「切换幕布」，自己直接退出
            int msg = pendingToggle ? toggleMessage : showPanelMessage;
            try
            {
                if (msg != 0)
                    Native.PostMessage(Native.HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex) { Program.LogOnce("单实例:广播消息失败", ex); }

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

        // ---------- 崩溃后自动重启 ----------

        private static bool appRunning;                       // Application.Run 已进入（自检/快照/--test 分支不重启）
        private static bool autoRestarted;                    // 本次进程是“崩溃后重启”起来的
        private static DateTime lastRestartAt = DateTime.MinValue;

        /// <summary>
        /// 崩溃兜底：写完 crash.log 再拉一个干净的新进程。
        /// 三重限制——只在正常界面模式下、120 秒内只重启一次、重启出来的进程不再重启
        /// （否则一个必崩的 bug 会变成无限重启，把机器拖死）。
        /// </summary>
        internal static void MaybeAutoRestart(string source)
        {
            try
            {
                if (!appRunning) return;
                if (autoRestarted) return;
                if (lastRestartAt != DateTime.MinValue && (DateTime.Now - lastRestartAt).TotalSeconds < 120) return;

                string guard = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "crash.guard");
                try
                {
                    if (File.Exists(guard))
                    {
                        DateTime t = File.GetLastWriteTime(guard);
                        if ((DateTime.Now - t).TotalSeconds < 120) return;
                    }
                }
                catch (Exception ex) { Program.LogOnce("崩溃重启:读守卫文件失败", ex); }

                lastRestartAt = DateTime.Now;
                try { File.WriteAllText(guard, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + source + "\r\n"); }
                catch (Exception ex) { Program.LogOnce("崩溃重启:写守卫文件失败", ex); }

                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.Arguments = "--restarted" + (Application.OpenForms.Count == 0 ? " --startup" : "");
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
                Process.Start(psi);
            }
            catch (Exception ex) { Program.LogOnce("崩溃重启:拉起新进程失败", ex); }
        }
    }

}
