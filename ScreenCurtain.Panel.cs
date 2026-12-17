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

        private const string AppVersion = "1.14.0";

        // 整点过了这么久还没弹，就不再补弹（睡眠唤醒、系统卡顿在 1 分钟内仍然照弹）
        private const double ReminderGraceSeconds = 60.0;

        private readonly CurtainSettings settings = new CurtainSettings();
        private List<CurtainForm> curtains = new List<CurtainForm>();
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
        private Button btnHotkey;
        private CheckBox chkArea;
        private Button btnArea;
        private Label lblAreaInfo;
        private bool suppressAreaCheck;
        private bool suppressTransparencyEvent;
        private bool suppressModeEvent;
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
        private ComboBox cboReminderMode;
        private ComboBox cboAutoHide;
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
        private ComboBox cboCountdown;
        private Button btnCountdown;
        private Label lblCountdown;
        private DateTime countdownAt = DateTime.MinValue;   // 番茄钟倒计时的到点时间；MinValue = 没在计时
        private bool curtainYielded;                        // 因前台全屏程序暂时让开，不是用户关的
        private CheckBox chkHour12;                         // 12 小时制
        private CheckBox chkDate;                           // 幕布时钟带日期
        private TrackBar tbVolume;                          // 提示音音量
        private Label lblVolumeValue;
        private Button[] chimeStyleButtons = new Button[3]; // 提示音音色（分段按钮，避开下拉框文字裁切）
        private static readonly string[] ChimeStyleNames = new string[] { "钢琴三音", "单音叮", "双音叮咚" };
        private CheckBox chkSchedule;                       // 按时段自动铺幕布
        private ComboBox cboScheduleFrom;
        private ComboBox cboScheduleTo;
        private CheckBox chkWeekdays;                       // 仅工作日
        private bool suppressScheduleEvent;
        private bool scheduledOn;                           // 时段自动当前是否盖着
        private Timer reminderTimer;
        private ReminderSession reminderSession;
        private string lastReminderKey = "";
        private DateTime nextReminderAt = DateTime.MinValue;   // 下一个提醒点的时间戳；MinValue = 还没排定
        private DateTime autoHideAt = DateTime.MinValue;       // 自动撤幕的到点时间；MinValue = 没在计时
        private Timer saveTimer;                                // 设置写盘防抖
        // 当前生效的快捷键（从 settings 解析而来，注册失败会被标出来）
        private HotkeyCombo hotkeyToggle = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT, Keys.B);
        private HotkeyCombo hotkeyPanel = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT, Keys.P);
        private HotkeyCombo hotkeyQuit = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT, Keys.Q);
        private bool hotkeyToggleOk, hotkeyPanelOk, hotkeyQuitOk;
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
        private readonly List<CurtainForm> fadingOut = new List<CurtainForm>();   // 正在淡出、走完再释放的幕布
        private Button btnReset;
        private Button[] presetButtons = new Button[CurtainPresets.All.Length]; // 面板上的快速预设分段按钮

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
            ClientSize = new Size(760, 996);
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

        // 破坏性操作（恢复出厂）用浅红描边红字，和普通次要按钮区分开
        private static void StyleDanger(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(196, 78, 72);
            b.BackColor = Color.FromArgb(252, 247, 247);
            b.ForeColor = Color.FromArgb(160, 50, 45);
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
            cardCurtain.Size = new Size(362, 830);
            Controls.Add(cardCurtain);

            chkCurtainOn = MakeCheck("显示幕布", 16, 42, 330);
            chkCurtainOn.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
            chkCurtainOn.CheckedChanged -= OnAnyChanged;
            chkCurtainOn.CheckedChanged += chkCurtainOn_CheckedChanged;
            cardCurtain.Controls.Add(chkCurtainOn);
            tips.SetToolTip(chkCurtainOn, "勾上立刻铺幕布，取消立刻撤掉；与右边的整点提醒互不影响，可以只开其中一个");

            preview = new CurtainPreview(settings);
            preview.Location = new Point(16, 76);
            preview.Size = new Size(330, 112);
            preview.PositionPicked += delegate { OnPreviewPicked(); };
            cardCurtain.Controls.Add(preview);
            tips.SetToolTip(preview, "点击预览图中任意位置，即可把时钟摆到那块区域");

            // ---- 快速预设：连颜色带浓度一键切换（与托盘右键菜单同一套） ----
            cardCurtain.Controls.Add(FieldLabel("快速预设", 16, 196));
            for (int pi = 0; pi < CurtainPresets.All.Length; pi++)
            {
                CurtainPreset preset = CurtainPresets.All[pi];
                Button pb = new Button();
                pb.Text = preset.ShortName;
                pb.Tag = preset;
                pb.Location = new Point(16 + pi * 84, 216);
                pb.Size = new Size(78, 28);
                pb.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                pb.Cursor = Cursors.Hand;
                pb.Click += presetBtn_Click;
                cardCurtain.Controls.Add(pb);
                presetButtons[pi] = pb;
                tips.SetToolTip(pb, preset.Name + "：一键换颜色和浓度，清掉分屏单独设的覆盖");
            }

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
            tips.SetToolTip(cboScreen, "只盖一块屏或多屏全盖；选某一块屏时，左上角颜色/自定义只改这一块屏（分屏配色）");

            // ---- 时钟 ----
            Panel lineCurtain = new Panel();
            lineCurtain.BackColor = Color.FromArgb(236, 236, 236);
            lineCurtain.Location = new Point(16, 436);
            lineCurtain.Size = new Size(330, 1);
            cardCurtain.Controls.Add(lineCurtain);

            cardCurtain.Controls.Add(SectionLabel("幕布时钟", 16, 442));

            chkClock = MakeCheck("时间", 16, 462, 70);
            chkSeconds = MakeCheck("秒", 92, 462, 52);
            chkHour12 = MakeCheck("12 小时制", 152, 462, 104);
            chkDate = MakeCheck("日期", 264, 462, 64);
            chkHint = MakeCheck("快捷键提示", 16, 490, 140);
            chkClickThrough = MakeCheck("鼠标穿透（不挡操作）", 168, 490, 178);

            cardCurtain.Controls.Add(chkClock);
            cardCurtain.Controls.Add(chkSeconds);
            cardCurtain.Controls.Add(chkHour12);
            cardCurtain.Controls.Add(chkDate);
            cardCurtain.Controls.Add(chkHint);
            cardCurtain.Controls.Add(chkClickThrough);

            tips.SetToolTip(chkHour12, "勾上显示「下午 3:24」这种 12 小时制，不勾是 24 小时制");
            tips.SetToolTip(chkDate, "在时间下面再显示一行日期（12月17日 周四）");

            Label lblClockSize = FieldLabel("时间大小", 16, 526);
            cardCurtain.Controls.Add(lblClockSize);

            lblClockSizeValue = new Label();
            lblClockSizeValue.Text = "100%";
            lblClockSizeValue.Location = new Point(224, 528);
            lblClockSizeValue.Size = new Size(50, 20);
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
            tbClockSize.Location = new Point(84, 524);
            tbClockSize.Size = new Size(132, 38);
            tbClockSize.ValueChanged += tbClockSize_ValueChanged;
            cardCurtain.Controls.Add(tbClockSize);

            cardCurtain.Controls.Add(FieldLabel("自动撤幕", 16, 600));

            cboAutoHide = new ComboBox();
            cboAutoHide.DropDownStyle = ComboBoxStyle.DropDownList;
            cboAutoHide.FlatStyle = FlatStyle.Standard;
            cboAutoHide.Location = new Point(16, 620);
            cboAutoHide.Size = new Size(330, 28);
            cboAutoHide.SelectedIndexChanged += cboAutoHide_SelectedIndexChanged;
            cboAutoHide.DropDown += Combo_DropDown;
            cboAutoHide.DropDownClosed += Combo_DropDownClosed;
            cardCurtain.Controls.Add(cboAutoHide);
            tips.SetToolTip(cboAutoHide, "幕布盖上以后过了设定的时间自动撤掉，避免忙起来忘了揭开；「不自动」= 一直盖着");
            tips.SetToolTip(tbClockSize, "幕布时钟的字号：50% 到 200%，与整点提醒分别设置");
            tips.SetToolTip(lblClockSize, "幕布时钟的字号：50% 到 200%，与整点提醒分别设置");

            // ---- 按时段自动：到点自己盖上，过了结束时刻自己撤掉 ----
            chkSchedule = MakeCheck("按时段自动铺幕布", 16, 648, 220);
            chkWeekdays = MakeCheck("仅工作日", 244, 648, 106);
            cardCurtain.Controls.Add(chkSchedule);
            cardCurtain.Controls.Add(chkWeekdays);
            tips.SetToolTip(chkSchedule, "勾上后，每天到这个时间段自动盖上幕布、结束时刻自动撤掉；跨午夜（如 22:00-06:00）也支持");
            tips.SetToolTip(chkWeekdays, "只在周一到周五生效，周末不自动铺");

            cboScheduleFrom = MakeScheduleCombo(16, 672);
            cboScheduleFrom.Size = new Size(116, 28);
            cboScheduleTo = MakeScheduleCombo(156, 672);
            cboScheduleTo.Size = new Size(116, 28);
            cboScheduleFrom.SelectedIndexChanged += scheduleTime_Changed;
            cboScheduleTo.SelectedIndexChanged += scheduleTime_Changed;
            cardCurtain.Controls.Add(cboScheduleFrom);
            cardCurtain.Controls.Add(cboScheduleTo);
            tips.SetToolTip(cboScheduleFrom, "从这个时刻开始自动盖上幕布");
            tips.SetToolTip(cboScheduleTo, "到这个时刻自动撤掉幕布");

            Label lblScheduleDash = new Label();
            lblScheduleDash.Text = "—";
            lblScheduleDash.Location = new Point(138, 677);
            lblScheduleDash.AutoSize = true;
            lblScheduleDash.ForeColor = TextGray;
            lblScheduleDash.BackColor = Color.Transparent;
            cardCurtain.Controls.Add(lblScheduleDash);

            // ---- 区域幕布：只盖屏幕的一块，不动的地方照常看得见 ----
            cardCurtain.Controls.Add(FieldLabel("幕布区域", 16, 716));

            chkArea = MakeCheck("只盖框选范围（不全屏）", 16, 738, 300);
            chkArea.CheckedChanged += chkArea_CheckedChanged;
            cardCurtain.Controls.Add(chkArea);
            tips.SetToolTip(chkArea, "勾上后幕布只盖住框选的那块区域，其余部分照常可见；第一次勾会自动弹出框选");

            btnArea = new Button();
            btnArea.Text = "框选范围…";
            btnArea.Location = new Point(16, 764);
            btnArea.Size = new Size(140, 30);
            btnArea.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            btnArea.Click += btnArea_Click;
            StyleSecondary(btnArea);
            cardCurtain.Controls.Add(btnArea);
            tips.SetToolTip(btnArea, "在选中的屏幕上拖一个矩形，以后幕布只盖这一块");

            lblAreaInfo = new Label();
            lblAreaInfo.Text = "当前：整屏";
            lblAreaInfo.Location = new Point(164, 770);
            lblAreaInfo.Size = new Size(190, 20);
            lblAreaInfo.ForeColor = TextGray;
            lblAreaInfo.BackColor = Color.Transparent;
            lblAreaInfo.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            cardCurtain.Controls.Add(lblAreaInfo);

            tips.SetToolTip(chkClock, "在幕布上叠加一个时钟");
            tips.SetToolTip(chkSeconds, "时分秒，不勾只显示时分");
            tips.SetToolTip(chkHint, "幕布底部那行很淡的快捷键说明，正式场合可以关掉");
            tips.SetToolTip(chkClickThrough, "开启后幕布不吃鼠标，点哪里都还是落在下面真实的窗口上；关掉后幕布会挡住点击，此时右键幕布可应急撤掉，关闭面板也会自动恢复穿透");

            posPad = new PositionPad();
            posPad.Caption = "时钟位置";
            posPad.Location = new Point(286, 516);
            posPad.Size = new Size(60, 78);
            posPad.SelectedChanged += delegate { OnPadChanged(); };
            cardCurtain.Controls.Add(posPad);
            tips.SetToolTip(posPad, "九宫格：把时钟摆到左上 … 右下任意位置");

            // ================= 卡片二：整点时间提醒 =================
            CardPanel cardReminder = new CardPanel();
            cardReminder.Title = "整点时间提醒";
            cardReminder.Subtitle = "独立屏幕/颜色/字号 · 匀速淡出";
            cardReminder.Accent = Color.FromArgb(14, 124, 102);
            cardReminder.Location = new Point(386, 12);
            cardReminder.Size = new Size(362, 830);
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

            cardReminder.Controls.Add(FieldLabel("提醒频率", 16, 204));
            cardReminder.Controls.Add(FieldLabel("显示时长", 188, 204));

            cboReminderMode = new ComboBox();
            cboReminderMode.DropDownStyle = ComboBoxStyle.DropDownList;
            cboReminderMode.FlatStyle = FlatStyle.Standard;
            cboReminderMode.Location = new Point(16, 224);
            cboReminderMode.Size = new Size(158, 28);
            cboReminderMode.SelectedIndexChanged += cboReminderMode_SelectedIndexChanged;
            cboReminderMode.DropDown += Combo_DropDown;
            cboReminderMode.DropDownClosed += Combo_DropDownClosed;
            cardReminder.Controls.Add(cboReminderMode);
            tips.SetToolTip(cboReminderMode, "每到整点 / 整点与半点 / 每隔 N 分钟提醒一次；在「幕布时钟」里勾选显示秒才会显示秒");

            cboReminderSeconds = new ComboBox();
            cboReminderSeconds.DropDownStyle = ComboBoxStyle.DropDownList;
            cboReminderSeconds.FlatStyle = FlatStyle.Standard;
            cboReminderSeconds.Location = new Point(188, 224);
            cboReminderSeconds.Size = new Size(158, 28);
            cboReminderSeconds.SelectedIndexChanged += cboReminderSeconds_SelectedIndexChanged;
            cboReminderSeconds.DropDown += Combo_DropDown;
            cboReminderSeconds.DropDownClosed += Combo_DropDownClosed;
            cardReminder.Controls.Add(cboReminderSeconds);
            tips.SetToolTip(cboReminderSeconds, "从出现到完全消失的总时长，整段时间用同一个速度淡出");

            chkReminderShowSeconds = MakeCheck("显示秒", 16, 262, 110);
            cardReminder.Controls.Add(chkReminderShowSeconds);
            tips.SetToolTip(chkReminderShowSeconds, "提醒显示 HH:mm:ss，秒数会逐秒跳动；不勾只显示 HH:mm");

            cardReminder.Controls.Add(SectionLabel("提醒外观", 16, 294));

            cardReminder.Controls.Add(FieldLabel("时间大小", 16, 314));

            lblReminderSizeValue = new Label();
            lblReminderSizeValue.Text = "100%";
            lblReminderSizeValue.Location = new Point(292, 314);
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
            tbReminderSize.Location = new Point(84, 312);
            tbReminderSize.Size = new Size(208, 38);
            tbReminderSize.ValueChanged += tbReminderSize_ValueChanged;
            cardReminder.Controls.Add(tbReminderSize);
            tips.SetToolTip(tbReminderSize, "整点提醒的字号：50% 到 200%，与左侧幕布时钟分别设置");

            cardReminder.Controls.Add(FieldLabel("幕布浓度", 16, 358));

            lblReminderOpacityValue = new Label();
            lblReminderOpacityValue.Text = "88%";
            lblReminderOpacityValue.Location = new Point(292, 358);
            lblReminderOpacityValue.Size = new Size(52, 20);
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
            tbReminderOpacity.Location = new Point(84, 356);
            tbReminderOpacity.Size = new Size(208, 36);
            tbReminderOpacity.ValueChanged += tbReminderOpacity_ValueChanged;
            cardReminder.Controls.Add(tbReminderOpacity);
            tips.SetToolTip(tbReminderOpacity, "提醒幕布的浓度：10% 几乎透明，100% 完全不透；与左边屏幕幕布的透明度各管各的");

            cardReminder.Controls.Add(FieldLabel("提醒色", 16, 402));

            int rx = 16;
            for (int i = 0; i < Presets.Length; i++)
            {
                Color c = Presets[i];
                Button b = new Button();
                b.Size = new Size(26, 26);
                b.Location = new Point(rx, 420);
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
            btnReminderCustom.Location = new Point(262, 419);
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

            btnReminderPreview = new Button();
            btnReminderPreview.Text = "预览提醒效果";
            btnReminderPreview.Location = new Point(16, 464);
            btnReminderPreview.Size = new Size(330, 34);
            btnReminderPreview.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            btnReminderPreview.Click += btnReminderPreview_Click;
            StyleSecondary(btnReminderPreview);
            cardReminder.Controls.Add(btnReminderPreview);
            tips.SetToolTip(btnReminderPreview, "立刻演示一次提醒效果，方便调颜色、字号和时长");

            // 番茄钟：不定死“整点”，只想要“25 分钟后提醒我一下”时用它
            cardReminder.Controls.Add(SectionLabel("倒计时提醒", 16, 516));

            cboCountdown = new ComboBox();
            cboCountdown.DropDownStyle = ComboBoxStyle.DropDownList;
            cboCountdown.FlatStyle = FlatStyle.Standard;
            cboCountdown.Location = new Point(16, 538);
            cboCountdown.Size = new Size(158, 28);
            cboCountdown.DropDown += Combo_DropDown;
            cboCountdown.DropDownClosed += Combo_DropDownClosed;
            cardReminder.Controls.Add(cboCountdown);
            tips.SetToolTip(cboCountdown, "倒计时多久：到点弹一次提醒，用来做番茄钟或午休正计时");

            btnCountdown = new Button();
            btnCountdown.Text = "开始倒计时";
            btnCountdown.Location = new Point(188, 538);
            btnCountdown.Size = new Size(158, 28);
            btnCountdown.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            btnCountdown.Click += btnCountdown_Click;
            StyleSecondary(btnCountdown);
            cardReminder.Controls.Add(btnCountdown);
            tips.SetToolTip(btnCountdown, "开始/取消倒计时；到点弹一次提醒，不影响上面的整点提醒");

            lblCountdown = new Label();
            lblCountdown.Text = "未开始";
            lblCountdown.Location = new Point(16, 572);
            lblCountdown.Size = new Size(330, 20);
            lblCountdown.ForeColor = TextGray;
            lblCountdown.BackColor = Color.Transparent;
            lblCountdown.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            cardReminder.Controls.Add(lblCountdown);

            // ---- 提醒声音：开关、试听、音量和音色（音色是合成好的几段，不依赖外部音频文件） ----
            cardReminder.Controls.Add(SectionLabel("提醒声音", 16, 612));

            chkChime = MakeCheck("提醒时放提示音", 16, 634, 180);
            cardReminder.Controls.Add(chkChime);
            tips.SetToolTip(chkChime, "提醒出现时放一下提示音；音色和音量在下面调，默认关闭以免打扰");

            Button btnChimeTest = new Button();
            btnChimeTest.Text = "试听";
            btnChimeTest.Location = new Point(258, 632);
            btnChimeTest.Size = new Size(88, 28);
            btnChimeTest.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnChimeTest.Click += btnChimeTest_Click;
            StyleSecondary(btnChimeTest);
            cardReminder.Controls.Add(btnChimeTest);
            tips.SetToolTip(btnChimeTest, "按当前音色和音量放一遍，不用等到整点");

            cardReminder.Controls.Add(FieldLabel("音量", 16, 676));
            tbVolume = new TrackBar();
            tbVolume.Minimum = 0;
            tbVolume.Maximum = 100;
            tbVolume.TickFrequency = 25;
            tbVolume.SmallChange = 5;
            tbVolume.LargeChange = 10;
            tbVolume.Location = new Point(84, 672);
            tbVolume.Size = new Size(208, 34);
            tbVolume.ValueChanged += tbVolume_ValueChanged;
            tbVolume.MouseUp += tbVolume_MouseUp;
            cardReminder.Controls.Add(tbVolume);
            tips.SetToolTip(tbVolume, "0% 等于静音；松手才存盘，拖动过程中不会一直写配置");

            lblVolumeValue = new Label();
            lblVolumeValue.Text = "70%";
            lblVolumeValue.Location = new Point(292, 676);
            lblVolumeValue.Size = new Size(52, 20);
            lblVolumeValue.ForeColor = TextGray;
            lblVolumeValue.BackColor = Color.Transparent;
            cardReminder.Controls.Add(lblVolumeValue);

            cardReminder.Controls.Add(FieldLabel("音色", 16, 722));
            for (int si = 0; si < 3; si++)
            {
                Button sb = new Button();
                sb.Text = ChimeStyleNames[si];
                sb.Tag = si;
                sb.Location = new Point(84 + si * 82, 718);
                sb.Size = new Size(76, 28);
                sb.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
                sb.Cursor = Cursors.Hand;
                sb.Click += chimeStyleBtn_Click;
                cardReminder.Controls.Add(sb);
                chimeStyleButtons[si] = sb;
                tips.SetToolTip(sb, "换了音色可以点上面的「试听」听一下");
            }

            // ================= 底部：程序级操作（全局，不属于幕布或提醒任一模块） =================
            chkAutoStart = MakeCheck("开机自动启动（关闭窗口后在托盘运行）", 12, 850, 300);
            chkAutoStart.CheckedChanged += chkAutoStart_CheckedChanged;
            Controls.Add(chkAutoStart);
            tips.SetToolTip(chkAutoStart, "写入当前用户启动项；开机自动启动，关闭设置窗口后在托盘待命，不弹设置面板");

            btnReset = new Button();
            btnReset.Text = "恢复出厂设置";
            btnReset.Location = new Point(328, 848);
            btnReset.Size = new Size(420, 30);
            btnReset.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            btnReset.Click += btnReset_Click;
            StyleDanger(btnReset);
            Controls.Add(btnReset);
            tips.SetToolTip(btnReset, "全局复位：清空幕布和提醒两边的颜色、浓度、屏幕、时钟、时段、快捷键等全部自定义项，回到初始状态");

            lblHotkey = new Label();
            lblHotkey.Text = "快捷键：Ctrl+Alt+B 幕布  ·  Ctrl+Alt+P 面板  ·  Ctrl+Alt+Q 退出";
            lblHotkey.Location = new Point(12, 882);
            lblHotkey.Size = new Size(636, 22);
            lblHotkey.ForeColor = TextGray;
            lblHotkey.BackColor = Color.Transparent;
            lblHotkey.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular, GraphicsUnit.Point);
            Controls.Add(lblHotkey);

            // 以前快捷键写死在代码里，撞上输入法就只能改注册表。这里给个入口自己换。
            btnHotkey = new Button();
            btnHotkey.Text = "改键…";
            btnHotkey.Location = new Point(652, 878);
            btnHotkey.Size = new Size(96, 26);
            btnHotkey.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular, GraphicsUnit.Point);
            btnHotkey.Click += btnHotkey_Click;
            StyleSecondary(btnHotkey);
            Controls.Add(btnHotkey);
            tips.SetToolTip(btnHotkey, "自定义三组全局快捷键；被其他程序占用时会标出来");

            Label lblHelpTitle = new Label();
            lblHelpTitle.Text = "使用说明";
            lblHelpTitle.Location = new Point(12, 904);
            lblHelpTitle.AutoSize = true;
            lblHelpTitle.ForeColor = TextDark;
            lblHelpTitle.BackColor = Color.Transparent;
            lblHelpTitle.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold, GraphicsUnit.Point);
            Controls.Add(lblHelpTitle);

            Label lblHelp = new Label();
            lblHelp.Text = "幕布：勾选左上「显示幕布」盖住所选屏幕，鼠标键盘照常使用；双击幕布可直接撤掉\r\n" +
                           "提醒：每到整点全屏显示时间，可选秒，出现后全程同一速度淡出\r\n" +
                           "时段：勾「按时段自动铺幕布」后到点自己盖上、到点自己撤掉，跨午夜也支持\r\n" +
                           "截图：幕布和提醒不会进入截图/录屏，可正常截取桌面";
            lblHelp.Location = new Point(12, 921);
            lblHelp.Size = new Size(736, 70);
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
            btnReset.TabIndex = 15;
            posPad.TabIndex = 16;

            // 两张卡片的首行开关统一字重，避免 DPI 缩放后一边粗一边细
            chkCurtainOn.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
            chkReminder.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point);
        }

        private void LoadSettingsToUi()
        {
            suppressCurtainCheck = true;
            if (chkCurtainOn != null) chkCurtainOn.Checked = curtains.Count > 0;
            suppressCurtainCheck = false;

            suppressAreaCheck = true;
            if (chkArea != null) chkArea.Checked = settings.AreaMode;
            suppressAreaCheck = false;
            UpdateAreaInfo();

            UpdateTransparencyUi();

            chkClock.Checked = settings.ShowClock;
            chkSeconds.Checked = settings.ShowSeconds;
            chkHour12.Checked = settings.Hour12;
            chkDate.Checked = settings.ShowDate;
            chkHint.Checked = settings.ShowHint;
            chkClickThrough.Checked = settings.ClickThrough;

            suppressScheduleEvent = true;
            chkSchedule.Checked = settings.ScheduleOn;
            chkWeekdays.Checked = settings.ScheduleWeekdays;
            SelectScheduleTime(cboScheduleFrom, settings.ScheduleFrom);
            SelectScheduleTime(cboScheduleTo, settings.ScheduleTo);
            suppressScheduleEvent = false;
            UpdateScheduleUi();

            int vol = Math.Max(0, Math.Min(100, settings.ChimeVolume));
            tbVolume.Value = vol;
            lblVolumeValue.Text = vol + "%";
            int style = settings.ChimeStyle;
            if (style < 0 || style > 2) style = 0;
            UpdateChimeStyleUi();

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

            cboReminderMode.Items.Clear();
            for (int i = 0; i < ReminderModeUi.Labels.Length; i++) cboReminderMode.Items.Add(ReminderModeUi.Labels[i]);
            string extraModeLabel;
            int modeSel = ReminderModeUi.Select(settings, out extraModeLabel);
            if (extraModeLabel != null) cboReminderMode.Items.Add(extraModeLabel);   // 手改 ini 的分钟数：临时补一条
            if (modeSel < 0)
            {
                settings.ReminderMode = "hour";
                modeSel = 0;
            }
            cboReminderMode.SelectedIndex = modeSel;

            cboAutoHide.Items.Clear();
            int[] hideOptions = AutoHideOptions;
            for (int i = 0; i < hideOptions.Length; i++)
                cboAutoHide.Items.Add(hideOptions[i] == 0 ? "不自动撤幕" : hideOptions[i] + " 分钟后自动撤幕");
            int hideSel = Array.IndexOf(hideOptions, settings.AutoHideMinutes);
            if (hideSel < 0) hideSel = 0;
            cboAutoHide.SelectedIndex = hideSel;

            cboCountdown.Items.Clear();
            int[] countOptions = CountdownOptions;
            for (int i = 0; i < countOptions.Length; i++) cboCountdown.Items.Add(countOptions[i] + " 分钟");
            cboCountdown.SelectedIndex = 3;   // 默认 25 分钟，番茄钟
            UpdateCountdownUi();

            tbReminderOpacity.Value = Math.Max(tbReminderOpacity.Minimum, Math.Min(tbReminderOpacity.Maximum, settings.ReminderOpacity));
            lblReminderOpacityValue.Text = settings.ReminderOpacity + "%";
            UpdateReminderSwatchSelection();

            posPad.Selected = settings.ClockPos;
            posPad.Enabled = settings.ShowClock;

            RebuildScreenList();
            UpdateSwatchSelection();
            UpdatePresetUi();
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

        /// <summary>滑块/读数按当前选中的屏对齐：选「全部」显示全局值，选某块屏显示它自己的</summary>
        private void UpdateTransparencyUi()
        {
            int t = settings.TransparencyForScreen(settings.ScreenKey);
            suppressTransparencyEvent = true;
            try
            {
                tbTransparency.Value = Math.Max(tbTransparency.Minimum, Math.Min(tbTransparency.Maximum, t));
                lblTransparencyValue.Text = tbTransparency.Value + "%";
            }
            finally { suppressTransparencyEvent = false; }
            UpdatePresetUi();
        }

        private void UpdateSwatchSelection()
        {
            bool customSelected = true;
            for (int i = 0; i < swatches.Count; i++)
            {
                Button b = swatches[i];
                Color c = (Color)b.Tag;
                bool selected = (c.ToArgb() == settings.ColorForScreen(settings.ScreenKey).ToArgb());
                if (selected) customSelected = false;
                b.FlatAppearance.BorderSize = selected ? 3 : 1;
                b.FlatAppearance.BorderColor = selected ? Accent : BorderGray;
            }
            if (btnCustom != null)
            {
                btnCustom.FlatAppearance.BorderSize = customSelected ? 3 : 1;
                btnCustom.FlatAppearance.BorderColor = customSelected ? Accent : BorderGray;
            }
            UpdatePresetUi();
        }

        /// <summary>面板预设按钮：当前外观正好命中某套预设时高亮，用户手动改过则都不亮</summary>
        private void UpdatePresetUi()
        {
            for (int i = 0; i < presetButtons.Length; i++)
            {
                Button b = presetButtons[i];
                if (b == null) continue;
                CurtainPreset p = (CurtainPreset)b.Tag;
                bool on = settings.PerScreenColors.Count == 0
                    && settings.PerScreenTransparency.Count == 0
                    && settings.CurtainColor.ToArgb() == p.Color.ToArgb()
                    && settings.Transparency == p.Transparency;
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = on ? 2 : 1;
                b.FlatAppearance.BorderColor = on ? Accent : BorderGray;
                b.BackColor = on ? Color.FromArgb(232, 241, 251) : Color.FromArgb(252, 252, 252);
                b.ForeColor = on ? Accent : TextDark;
            }
        }

        private void presetBtn_Click(object sender, EventArgs e)
        {
            if (!ready) return;
            Button b = sender as Button;
            if (b == null) return;
            CurtainPreset p = b.Tag as CurtainPreset;
            ApplyPreset(p);
            UpdatePresetUi();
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

        // 调度算法本身放在 ReminderSchedule 里，面板和 --selftest 共用同一份，不会出现
        // 「自检用的是一套、真正跑的又是另一套」这种自欺欺人的结果。
        private DateTime NextDue(DateTime now) { return ReminderSchedule.NextDue(settings, now); }

        private DateTime NextAfter(DateTime slot) { return ReminderSchedule.NextAfter(settings, slot); }

        private string ReminderModeText() { return ReminderSchedule.ModeText(settings); }

        private static string LeftText(TimeSpan span)
        {
            return ReminderSchedule.LeftText(span);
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
            DateTime next = nextReminderAt > now ? nextReminderAt : NextDue(now);
            TimeSpan left = next - now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            lblReminderNext.Text = ReminderModeText() + " · 下次 " + next.ToString("HH:mm") + " · " + LeftText(left);
            lblReminderNext.ForeColor = Color.FromArgb(70, 70, 70);
            if (reminderDot != null) reminderDot.ForeColor = Color.FromArgb(14, 124, 102);
        }

        private void reminderTimer_Tick(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;

            TickCountdown(now);

            // 按时段自动铺/撤：进入/离开时间段的那一刻动手（用户手动改过就不抢回控制权）
            if (settings.ScheduleOn) ApplyScheduleNow();

            if (settings.ReminderOn)
            {
                if (nextReminderAt == DateTime.MinValue) nextReminderAt = NextDue(now);

                // 用“下一个提醒点的时间戳”驱动，而不是“分钟==0 且 秒<=5”这种 5 秒窗口：
                // 系统卡顿、刚睡醒、消息循环晚到几秒都不会像以前那样静默漏掉这一次。
                if (now >= nextReminderAt)
                {
                    DateTime due = nextReminderAt;
                    nextReminderAt = NextAfter(due);
                    // 睡了很久才醒：把目标一路推到现在之后，只补最近这一次（迟到超过容差就不弹）
                    int guard = 0;
                    while (nextReminderAt <= now && guard++ < 5000) nextReminderAt = NextAfter(nextReminderAt);
                    if (nextReminderAt <= now) nextReminderAt = NextDue(now);

                    double late = (now - due).TotalSeconds;
                    string key = due.ToString("yyyyMMddHHmm");
                    if (late <= ReminderGraceSeconds && key != lastReminderKey)
                    {
                        lastReminderKey = key;
                        ShowReminder(ReminderTimeText(due), settings.ReminderSeconds, settings.ReminderChime);
                    }
                }
            }
            else
            {
                nextReminderAt = DateTime.MinValue;
                lastReminderKey = "";
            }

            // 自动撤幕：到点就把幕布撤掉（提醒定时器本来就每秒跑一次，顺手判断，不额外开线程）
            if (settings.AutoHideMinutes > 0 && curtains.Count > 0 && autoHideAt != DateTime.MinValue && now >= autoHideAt)
            {
                autoHideAt = DateTime.MinValue;
                HideCurtainForms();
                try
                {
                    if (tray != null)
                        tray.ShowBalloonTip(4000, "已自动撤掉幕布",
                            "按「自动撤幕」设置（" + settings.AutoHideMinutes + " 分钟）撤掉了幕布。",
                            ToolTipIcon.Info);
                }
                catch (Exception ex) { Program.LogOnce("托盘:气泡提示失败", ex); }
            }

            // 只在本面板看得见时刷新那行小字，省得白跑
            if (Visible && lblReminderNext != null) UpdateReminderStatus();

            // 全屏程序让位：放视频、打游戏、讲 PPT 时不该被自己的幕布挡着
            if (settings.YieldFullscreen) CheckFullscreenYield();
        }

        // ---------- 番茄钟倒计时 ----------

        private void btnCountdown_Click(object sender, EventArgs e)
        {
            if (countdownAt != DateTime.MinValue)
            {
                countdownAt = DateTime.MinValue;
                UpdateCountdownUi();
                return;
            }
            int minutes = 25;
            string text = cboCountdown.SelectedItem as string;
            if (text != null)
            {
                int.TryParse(text.Replace(" 分钟", "").Trim(), out minutes);
            }
            if (minutes < 1) minutes = 25;
            countdownAt = DateTime.Now.AddMinutes(minutes);
            UpdateCountdownUi();
        }

        private void TickCountdown(DateTime now)
        {
            if (countdownAt == DateTime.MinValue) return;
            if (now >= countdownAt)
            {
                countdownAt = DateTime.MinValue;
                UpdateCountdownUi();
                ShowReminder("时间到", settings.ReminderSeconds, settings.ReminderChime);
                return;
            }
            if (Visible) UpdateCountdownUi();
        }

        private void UpdateCountdownUi()
        {
            if (btnCountdown == null || lblCountdown == null) return;
            if (countdownAt == DateTime.MinValue)
            {
                btnCountdown.Text = "开始倒计时";
                lblCountdown.Text = "未开始";
                lblCountdown.ForeColor = TextGray;
                return;
            }
            TimeSpan left = countdownAt - DateTime.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            int total = (int)Math.Ceiling(left.TotalSeconds);
            btnCountdown.Text = "取消倒计时";
            lblCountdown.Text = "还剩 " + (total / 60).ToString("00") + ":" + (total % 60).ToString("00")
                + " · 到点 " + countdownAt.ToString("HH:mm:ss");
            lblCountdown.ForeColor = Color.FromArgb(14, 124, 102);
        }

        // ---------- 全屏程序让位 ----------

        /// <summary>
        /// 前台窗口正好铺满某块显示器、且不是本程序自己的窗口 → 判定为全屏程序。
        /// 只对「可见的幕布」起作用，用户手动撤幕时不去碰它。
        /// </summary>
        private void CheckFullscreenYield()
        {
            if (curtains.Count == 0)
            {
                curtainYielded = false;
                return;
            }
            bool fullscreen = ForegroundIsFullscreen();
            if (fullscreen == curtainYielded) return;

            curtainYielded = fullscreen;
            for (int i = 0; i < curtains.Count; i++)
            {
                try
                {
                    if (fullscreen) curtains[i].Hide();
                    else
                    {
                        curtains[i].Show();
                        curtains[i].RaiseTopMost();
                    }
                }
                catch (Exception ex) { Program.LogOnce("幕布:全屏让位切换失败", ex); }
            }
        }

        private bool ForegroundIsFullscreen()
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == Native.GetDesktopWindow()) return false;

                uint pid;
                Native.GetWindowThreadProcessId(fg, out pid);
                if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return false;

                Native.RECT r;
                if (!Native.GetWindowRect(fg, out r)) return false;

                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w < 200 || h < 200) return false;

                Screen[] screens = Screen.AllScreens;
                for (int i = 0; i < screens.Length; i++)
                {
                    Rectangle b = screens[i].Bounds;
                    // 允许 2 像素误差：有些播放器会把窗口撑到 -1 或 +1
                    if (Math.Abs(r.Left - b.Left) <= 2 && Math.Abs(r.Top - b.Top) <= 2
                        && Math.Abs(w - b.Width) <= 4 && Math.Abs(h - b.Height) <= 4)
                        return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Program.LogOnce("幕布:前台全屏检测失败", ex);
                return false;
            }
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
            if (chime) Chime.Play(settings.ChimeStyle, settings.ChimeVolume);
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

        /// <summary>
        /// 颜色跟着「显示屏幕」的选择走：选「全部显示器」= 所有屏同一个色（顺手清掉分屏覆盖），
        /// 选某一块屏 = 只改这一块，别的屏保持自己原来的颜色。
        /// </summary>
        private void SetColor(Color c)
        {
            string key = settings.ScreenKey;
            if (string.IsNullOrEmpty(key) || key == "ALL")
            {
                settings.CurtainColor = c;
                settings.PerScreenColors.Clear();
            }
            else
            {
                settings.PerScreenColors[key] = c;
            }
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

        /// <summary>
        /// 透明度跟着「显示屏幕」的选择走，和配色同一套规则：
        /// 选「全部显示器」= 所有屏统一浓度（顺手清掉分屏覆盖），选某块屏 = 只改这块。
        /// </summary>
        private void SetTransparency(int value)
        {
            string key = settings.ScreenKey;
            if (string.IsNullOrEmpty(key) || key == "ALL")
            {
                settings.Transparency = value;
                settings.PerScreenTransparency.Clear();
            }
            else
            {
                settings.PerScreenTransparency[key] = value;
            }
            lblTransparencyValue.Text = value + "%";
            SyncAll();
            UpdateTrayStatus();
        }

        private void tbTransparency_ValueChanged(object sender, EventArgs e)
        {
            if (!ready || suppressTransparencyEvent)
            {
                lblTransparencyValue.Text = tbTransparency.Value + "%";
                return;
            }
            SetTransparency(tbTransparency.Value);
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
            settings.Hour12 = chkHour12.Checked;
            settings.ShowDate = chkDate.Checked;
            settings.ShowHint = chkHint.Checked;
            settings.ClickThrough = chkClickThrough.Checked;
            settings.ReminderOn = chkReminder.Checked;
            settings.ReminderChime = chkChime.Checked;
            settings.ReminderShowSeconds = chkReminderShowSeconds.Checked;
            if (sender == chkSchedule || sender == chkWeekdays)
            {
                settings.ScheduleOn = chkSchedule.Checked;
                settings.ScheduleWeekdays = chkWeekdays.Checked;
                UpdateScheduleUi();
                ApplyScheduleNow();
            }
            UpdateEnabledStates();
            SyncAll();
            UpdateReminderStatus();
            SettingsStore.Save(settings);
        }

        // 提醒频率下拉的取值与文案在 ReminderModeUi（Core）里，面板和自检共用一份
        private static readonly int[] AutoHideOptions = new int[] { 0, 5, 15, 30, 60, 120, 240 };

        // 番茄钟的常见档位：25 分钟是标准一个番茄，5 分钟多是“小睡一下”
        private static readonly int[] CountdownOptions = new int[] { 5, 10, 15, 25, 30, 45, 60 };

        private void cboReminderMode_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ready || suppressModeEvent) return;
            int i = cboReminderMode.SelectedIndex;
            string before = settings.ReminderMode;
            if (!ReminderModeUi.Apply(settings, i)) return;   // 自定义分钟数那一条：保持原值不动

            // 选了「每天指定时刻」就当场问几点；取消则退回原来那条，不留下一个没说时间的模式
            if (settings.ReminderMode == "at")
            {
                using (TimeDialog dlg = new TimeDialog(settings.ReminderAt))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK)
                    {
                        settings.ReminderMode = before;
                        string extraLabel;
                        int back = ReminderModeUi.Select(settings, out extraLabel);
                        if (back >= 0)
                        {
                            suppressModeEvent = true;
                            try { cboReminderMode.SelectedIndex = back; }
                            finally { suppressModeEvent = false; }
                        }
                        return;
                    }
                    settings.ReminderAt = dlg.ValueText;
                }
            }

            nextReminderAt = DateTime.MinValue;   // 频率变了，重新排下一次
            lastReminderKey = "";
            SettingsStore.Save(settings);
            UpdateReminderStatus();
        }

        private void cboAutoHide_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ready) return;
            int i = cboAutoHide.SelectedIndex;
            if (i < 0 || i >= AutoHideOptions.Length) return;
            settings.AutoHideMinutes = AutoHideOptions[i];
            // 已经盖着的时候改这项，从改的这一刻重新计时（免得刚改完就被判超时撤掉）
            if (curtains.Count > 0)
                autoHideAt = settings.AutoHideMinutes > 0
                    ? DateTime.Now.AddMinutes(settings.AutoHideMinutes)
                    : DateTime.MinValue;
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

        // ---------- 按时段自动 / 提醒声音 ----------

        /// <summary>时段下拉：先灌满 15 分钟一格，配置里的非常规时间（09:07）在 SelectScheduleTime 里补进去</summary>
        private ComboBox MakeScheduleCombo(int x, int y)
        {
            ComboBox cb = new ComboBox();
            cb.DropDownStyle = ComboBoxStyle.DropDownList;
            cb.FlatStyle = FlatStyle.Standard;
            cb.Location = new Point(x, y);
            cb.Size = new Size(120, 28);
            cb.DropDown += Combo_DropDown;
            cb.DropDownClosed += Combo_DropDownClosed;
            for (int h = 0; h < 24; h++)
                for (int m = 0; m < 60; m += 15)
                    cb.Items.Add(h.ToString("00") + ":" + m.ToString("00"));
            return cb;
        }

        private void SelectScheduleTime(ComboBox cb, string value)
        {
            if (cb == null) return;
            TimeSpan t;
            if (!ReminderSchedule.TryParseTimeOfDay(value, out t)) return;
            string text = ClockRenderer.Hhmm(t);
            int idx = cb.Items.IndexOf(text);
            if (idx < 0)
            {
                cb.Items.Add(text);
                idx = cb.Items.Count - 1;
            }
            bool before = suppressScheduleEvent;
            suppressScheduleEvent = true;
            try { cb.SelectedIndex = idx; }
            finally { suppressScheduleEvent = before; }
        }

        private void UpdateScheduleUi()
        {
            bool on = chkSchedule != null && chkSchedule.Checked;
            if (cboScheduleFrom != null) cboScheduleFrom.Enabled = on;
            if (cboScheduleTo != null) cboScheduleTo.Enabled = on;
            if (chkWeekdays != null) chkWeekdays.Enabled = on;
        }

        private void scheduleTime_Changed(object sender, EventArgs e)
        {
            if (!ready || suppressScheduleEvent) return;
            TimeSpan t;
            if (cboScheduleFrom.SelectedIndex >= 0
                && ReminderSchedule.TryParseTimeOfDay(Convert.ToString(cboScheduleFrom.SelectedItem), out t))
                settings.ScheduleFrom = ClockRenderer.Hhmm(t);
            if (cboScheduleTo.SelectedIndex >= 0
                && ReminderSchedule.TryParseTimeOfDay(Convert.ToString(cboScheduleTo.SelectedItem), out t))
                settings.ScheduleTo = ClockRenderer.Hhmm(t);
            ApplyScheduleNow();
            SettingsStore.Save(settings);
        }

        /// <summary>
        /// 只在「该不该盖」发生翻转时动手：时段内用户自己手动撤掉幕布不会被下一秒强行盖回来，
        /// 一直等到时段结束；时段外手动盖上同理，等下一个时段开始再接管。
        /// </summary>
        private void ApplyScheduleNow()
        {
            if (!ready) return;
            if (!settings.ScheduleOn)
            {
                if (scheduledOn)
                {
                    scheduledOn = false;
                    if (curtains.Count > 0) HideCurtainForms();
                }
                return;
            }

            bool inBand = TimeBand.InBand(settings, DateTime.Now);
            if (inBand == scheduledOn) return;
            scheduledOn = inBand;
            if (inBand)
            {
                if (curtains.Count == 0) ShowCurtain();
            }
            else
            {
                if (curtains.Count > 0) HideCurtainForms();
            }
        }

        private void tbVolume_ValueChanged(object sender, EventArgs e)
        {
            if (lblVolumeValue != null) lblVolumeValue.Text = tbVolume.Value + "%";
            if (!ready) return;
            settings.ChimeVolume = tbVolume.Value;
            QueueSave();
        }

        private void tbVolume_MouseUp(object sender, MouseEventArgs e)
        {
            if (!ready) return;
            settings.ChimeVolume = tbVolume.Value;
            StoreNow();
        }

        private void chimeStyleBtn_Click(object sender, EventArgs e)
        {
            if (!ready) return;
            Button b = sender as Button;
            if (b == null) return;
            int i = (int)b.Tag;
            if (i < 0 || i > 2) return;
            settings.ChimeStyle = i;
            UpdateChimeStyleUi();
            SettingsStore.Save(settings);
        }

        /// <summary>音色分段按钮：选中的一套用强调色描边和浅底，其余走次级按钮样式</summary>
        private void UpdateChimeStyleUi()
        {
            int current = settings.ChimeStyle;
            Color onColor = Color.FromArgb(14, 124, 102);
            for (int i = 0; i < chimeStyleButtons.Length; i++)
            {
                Button b = chimeStyleButtons[i];
                if (b == null) continue;
                bool on = i == current;
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = on ? 2 : 1;
                b.FlatAppearance.BorderColor = on ? onColor : BorderGray;
                b.BackColor = on ? Color.FromArgb(232, 244, 241) : Color.FromArgb(252, 252, 252);
                b.ForeColor = on ? onColor : TextDark;
            }
        }

        private void btnChimeTest_Click(object sender, EventArgs e)
        {
            Chime.Play(settings.ChimeStyle, settings.ChimeVolume);
        }

        private void cboScreen_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ready || suppressScreenEvents) return;
            ScreenChoice choice = cboScreen.SelectedItem as ScreenChoice;
            if (choice == null) return;
            settings.ScreenKey = choice.Key;
            // 色板高亮跟着切到这块屏自己的颜色，避免「看着选中黑其实这块屏是绿的」
            UpdateSwatchSelection();
            // 透明度同理：切到哪块屏，滑块就显示那块屏自己的浓度
            UpdateTransparencyUi();
            preview.Invalidate();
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
            // 重建前先即时撤掉旧窗，避免旧窗淡出和新窗淡入叠在一起
            HideCurtainForms(false);

            List<Screen> screens = SelectedScreens();
            for (int i = 0; i < screens.Count; i++)
            {
                CurtainForm f = new CurtainForm(screens[i], settings, settings.ColorForScreen(screens[i].DeviceName));
                f.RescueRequested += CurtainForm_RescueRequested;
                f.Show();
                f.FadeIn();
                curtains.Add(f);
            }

            suppressCurtainCheck = true;
            if (chkCurtainOn != null) chkCurtainOn.Checked = true;
            suppressCurtainCheck = false;

            // 幕布显示期间设置面板需要常驻最上层
            TopMost = true;
            RaisePanel();

            // 自动撤幕：按设置的分钟数排一个到点时间
            autoHideAt = settings.AutoHideMinutes > 0
                ? DateTime.Now.AddMinutes(settings.AutoHideMinutes)
                : DateTime.MinValue;

            // 幕布窗口的层级会在显示后若干毫秒才最终落定，用低频定时器持续把面板压在最上面
            if (keepOnTopTimer == null)
            {
                keepOnTopTimer = new Timer();
                keepOnTopTimer.Interval = 400;
                keepOnTopTimer.Tick += delegate { RaisePanel(); };
            }
            keepOnTopTimer.Start();

            UpdateTrayStatus();
            SettingsStore.Save(settings);
        }

        /// <summary>撤幕：默认走淡出动画；应急撤幕 / 退出 / 导入配置这种需要立刻看不见的路径传 false</summary>
        private void HideCurtainForms()
        {
            HideCurtainForms(true);
        }

        private void HideCurtainForms(bool fadeOut)
        {
            // 先屏蔽「显示幕布」的联动，再撤窗；避免关闭过程中又被勾回来。
            suppressCurtainCheck = true;
            try
            {
                if (!fadeOut)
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
                }
                else
                {
                    // 淡出：先把幕布从主列表摘走（不再参与置顶校准/全屏让位），
                    // 走完 180ms 动画的回调里再真正关闭释放
                    List<CurtainForm> pending = curtains;
                    curtains = new List<CurtainForm>();
                    foreach (CurtainForm captured in pending)
                    {
                        if (captured == null) continue;
                        fadingOut.Add(captured);
                        captured.FadeOut(delegate
                        {
                            try { if (captured.IsHandleCreated) Native.ShowWindow(captured.Handle, Native.SW_HIDE); } catch { }
                            try { captured.Close(); captured.Dispose(); } catch { }
                            fadingOut.Remove(captured);
                        });
                    }
                }
                lastNeighbor.Clear();
                autoHideAt = DateTime.MinValue;
                if (keepOnTopTimer != null) keepOnTopTimer.Stop();
                if (chkCurtainOn != null) chkCurtainOn.Checked = false;
            }
            finally
            {
                suppressCurtainCheck = false;
            }
            TopMost = false;

            // 手动撤幕（勾掉开关 / 托盘 / 热键 / 双击幕布 / 自动撤幕）后，把「时段自动」的当前判定同步成“已响应”，
            // 否则时段还开着，下一秒定时器又会把幕布盖回来，用户会觉得双击根本没用。
            if (settings != null && settings.ScheduleOn)
                scheduledOn = TimeBand.InBand(settings, DateTime.Now);
            UpdateTrayStatus();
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
            HideCurtainForms(false);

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
                try { tray.ShowBalloonTip(2500, "已撤掉幕布", "右键或双击幕布都能应急撤掉，设置面板已打开。", ToolTipIcon.Info); }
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

        /// <summary>托盘里的透明度快捷档：一次对所有屏生效（会清掉分屏单独设的浓度，免得改了没反应）</summary>
        private void ApplyQuickTransparency(int value)
        {
            settings.PerScreenTransparency.Clear();
            settings.Transparency = value;
            UpdateTransparencyUi();
            SyncAll();
            UpdateTrayStatus();
            StoreNow();
        }

        /// <summary>一键切预设：颜色、浓度、分屏覆盖一起换，切完立刻重铺</summary>
        private void ApplyPreset(CurtainPreset preset)
        {
            if (preset == null) return;
            CurtainPresets.Apply(settings, preset);
            UpdateSwatchSelection();
            UpdatePresetUi();
            UpdateTransparencyUi();
            preview.Invalidate();
            if (curtains.Count > 0)
            {
                for (int i = 0; i < curtains.Count; i++)
                {
                    try { curtains[i].ApplyColor(); } catch (Exception ex) { Program.LogOnce("预设:应用颜色失败", ex); }
                }
            }
            SyncAll();
            UpdateTrayStatus();
            StoreNow();
            if (tray != null)
            {
                try { tray.ShowBalloonTip(2000, "已切换预设", preset.Name, ToolTipIcon.Info); }
                catch (Exception ex) { Program.LogOnce("托盘:气泡提示失败", ex); }
            }
        }

        private void ExportConfig()
        {
            try
            {
                using (SaveFileDialog dlg = new SaveFileDialog())
                {
                    dlg.Title = "导出配置";
                    dlg.Filter = "配置文件 (*.ini)|*.ini|所有文件 (*.*)|*.*";
                    dlg.FileName = "电脑幕布-配置-" + DateTime.Now.ToString("yyyyMMdd") + ".ini";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;

                    StoreNow();   // 先把内存里的当前状态落盘，导出的才是眼前看到的
                    string src = SettingsStore.ActivePath;
                    if (!File.Exists(src))
                    {
                        MessageBox.Show(this, "当前还没有配置文件可导出。\n改任意一项设置后会自动生成。", "导出配置",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    File.Copy(src, dlg.FileName, true);
                    MessageBox.Show(this, "已导出到：\n" + dlg.FileName, "导出配置",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                Program.LogOnce("配置:导出失败", ex);
                MessageBox.Show(this, "导出失败：" + ex.Message, "导出配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ImportConfig()
        {
            try
            {
                using (OpenFileDialog dlg = new OpenFileDialog())
                {
                    dlg.Title = "导入配置";
                    dlg.Filter = "配置文件 (*.ini)|*.ini|所有文件 (*.*)|*.*";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;

                    SettingsStore.LoadFrom(dlg.FileName, settings);
                    SettingsStore.Save(settings);
                    LoadSettingsToUi();
                    UpdateEnabledStates();
                    nextReminderAt = DateTime.MinValue;
                    lastReminderKey = "";
                    if (curtains.Count > 0)
                    {
                        HideCurtainForms(false);
                        ShowCurtain();
                    }
                    scheduledOn = false;
                    ApplyScheduleNow();
                    SyncAll();
                    UpdateReminderStatus();
                    if (tray != null)
                    {
                        try { tray.ShowBalloonTip(2500, "已导入配置", Path.GetFileName(dlg.FileName), ToolTipIcon.Info); }
                        catch (Exception ex) { Program.LogOnce("托盘:气泡提示失败", ex); }
                    }
                }
            }
            catch (Exception ex)
            {
                Program.LogOnce("配置:导入失败", ex);
                MessageBox.Show(this, "导入失败：" + ex.Message, "导入配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>一键回出厂：清掉颜色/浓度/提醒/时段/快捷键等全部自定义，再按默认值刷新界面与热键</summary>
        private void btnReset_Click(object sender, EventArgs e)
        {
            DialogResult r = MessageBox.Show(this,
                "这是全局复位：幕布和提醒两边的颜色、浓度、屏幕、时钟、时段、快捷键等全部自定义项都会被清空，回到初始状态。\n\n是否继续？",
                "恢复出厂设置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;

            HideCurtainForms(false);

            SettingsStore.ResetToDefaults(settings);
            if (settings.ReminderColor.IsEmpty) settings.ReminderColor = settings.CurtainColor;
            SettingsStore.Save(settings);

            nextReminderAt = DateTime.MinValue;
            lastReminderKey = "";
            countdownAt = DateTime.MinValue;
            scheduledOn = false;

            LoadSettingsToUi();
            ApplyHotkeys(false);
            ApplyScheduleNow();
            SyncAll();
            UpdateTrayStatus();
            StoreNow();

            MessageBox.Show(this, "已恢复出厂设置。", "恢复出厂设置", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>便携模式开关：在 exe 旁边建/删 portable.txt，并把已有配置搬过去，不丢设置</summary>
        private void SwitchPortable()
        {
            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                string flag = Path.Combine(dir, "portable.txt");
                string appDataIni = Path.Combine(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "电脑幕布"),
                    "settings.ini");
                string portableIni = Path.Combine(dir, "settings.ini");
                bool wasPortable = SettingsStore.UsePortable;

                StoreNow();   // 切之前先把当前状态写进“旧位置”

                if (wasPortable)
                {
                    if (File.Exists(flag)) File.Delete(flag);
                    MessageBox.Show(this,
                        "已关闭便携模式。\n\n配置改回 %APPDATA%\\电脑幕布\\settings.ini。\n" +
                        "exe 旁边的 settings.ini 保留未动，可自行删除。", "便携模式",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    File.WriteAllText(flag, "存在这个文件时，配置写在同目录的 settings.ini 里，可整目录拷走。\r\n");
                    if (!File.Exists(portableIni) && File.Exists(appDataIni))
                    {
                        try { File.Copy(appDataIni, portableIni, true); }
                        catch (Exception ex) { Program.LogOnce("便携模式:迁移配置失败", ex); }
                    }
                    MessageBox.Show(this,
                        "已开启便携模式。\n\n配置写在 exe 同目录的 settings.ini，" +
                        "整个文件夹拷到别的电脑也带着设置。", "便携模式",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                Program.LogOnce("便携模式:切换失败", ex);
                MessageBox.Show(this, "切换失败：" + ex.Message, "便携模式", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SetYieldFullscreen(bool on)
        {
            settings.YieldFullscreen = on;
            if (!on && curtainYielded)
            {
                // 关掉这项时立刻把让开的幕布盖回来，不留在“看不见但还开着”的状态
                curtainYielded = false;
                for (int i = 0; i < curtains.Count; i++)
                {
                    try
                    {
                        curtains[i].Show();
                        curtains[i].RaiseTopMost();
                    }
                    catch (Exception ex) { Program.LogOnce("幕布:恢复让位失败", ex); }
                }
            }
            StoreNow();
        }

        private void StoreNow()
        {
            if (saveTimer != null) saveTimer.Stop();
            SettingsStore.Save(settings);
            WarnSaveErrorOnce();
        }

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

            // 午休想一键调淡一点，不用翻面板找滑块
            ToolStripMenuItem miOpacity = new ToolStripMenuItem("幕布透明度");
            int[] quickOpacity = new int[] { 30, 60, 90 };
            ToolStripMenuItem[] opacityItems = new ToolStripMenuItem[quickOpacity.Length];
            for (int i = 0; i < quickOpacity.Length; i++)
            {
                int value = quickOpacity[i];
                ToolStripMenuItem item = new ToolStripMenuItem(value + "%");
                item.Click += delegate { ApplyQuickTransparency(value); };
                miOpacity.DropDownItems.Add(item);
                opacityItems[i] = item;
            }
            menu.Items.Add(miOpacity);

            // 护眼 / 专注 / 极淡 / 深蓝：换场景不用再逐项拖滑块
            ToolStripMenuItem miPreset = new ToolStripMenuItem("快速预设");
            ToolStripMenuItem[] presetItems = new ToolStripMenuItem[CurtainPresets.All.Length];
            for (int i = 0; i < CurtainPresets.All.Length; i++)
            {
                CurtainPreset preset = CurtainPresets.All[i];
                ToolStripMenuItem item = new ToolStripMenuItem(preset.Name);
                item.Click += delegate { ApplyPreset(preset); };
                miPreset.DropDownItems.Add(item);
                presetItems[i] = item;
            }
            menu.Items.Add(miPreset);

            ToolStripMenuItem miConfig = new ToolStripMenuItem("配置");
            miConfig.DropDownItems.Add("导出配置…", null, delegate { ExportConfig(); });
            miConfig.DropDownItems.Add("导入配置…", null, delegate { ImportConfig(); });
            miConfig.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem miPortable = new ToolStripMenuItem("便携模式（配置跟随 exe）");
            miPortable.Click += delegate { SwitchPortable(); };
            miConfig.DropDownItems.Add(miPortable);
            menu.Items.Add(miConfig);

            ToolStripMenuItem miYield = new ToolStripMenuItem("全屏程序时自动让位");
            miYield.Click += delegate { SetYieldFullscreen(!settings.YieldFullscreen); };
            menu.Items.Add(miYield);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitApp(); });

            // 右键菜单弹出来时按当前状态改文案，不用点一次才知道是开还是关
            menu.Opening += delegate
            {
                miCurtain.Text = (curtains.Count > 0 ? "撤掉幕布" : "显示幕布")
                    + (hotkeyToggle.IsEmpty ? "" : "   " + hotkeyToggle.ToText());
                miReminder.Text = chkReminder.Checked ? "暂停整点提醒" : "恢复整点提醒";
                miOpacity.Text = "幕布透明度（当前 " + settings.Transparency + "%）";
                for (int i = 0; i < opacityItems.Length; i++)
                {
                    opacityItems[i].Checked = settings.PerScreenTransparency.Count == 0
                        && settings.Transparency == quickOpacity[i];
                }
                miYield.Checked = settings.YieldFullscreen;
                miPortable.Checked = SettingsStore.UsePortable;
                for (int i = 0; i < presetItems.Length; i++)
                {
                    CurtainPreset p = CurtainPresets.All[i];
                    presetItems[i].Checked = settings.PerScreenColors.Count == 0
                        && settings.PerScreenTransparency.Count == 0
                        && settings.CurtainColor.ToArgb() == p.Color.ToArgb()
                        && settings.Transparency == p.Transparency;
                }
            };
            tray.ContextMenuStrip = menu;
            UpdateTrayStatus();
        }

        /// <summary>托盘提示按当前状态刷新：铺开/收起 + 透明度档位 + 切换热键</summary>
        private void UpdateTrayStatus()
        {
            if (tray == null) return;
            bool on = curtains.Count > 0;
            string state = on ? "幕布已铺开 · 透明度 " + settings.Transparency + "%" : "幕布未铺开";
            string hot = hotkeyToggle.IsEmpty ? "" : "（" + hotkeyToggle.ToText() + " 显示 / 隐藏）";
            string text = "电脑幕布 v" + AppVersion + " · " + state + hot;
            if (text.Length > 63) text = text.Substring(0, 63);   // NotifyIcon.Text 上限 63 字符
            tray.Text = text;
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

        /// <summary>上次关闭面板时留下的位置和大小；没存过（PanelW=0）就仍居中打开</summary>
        private void RestorePanelBounds()
        {
            if (settings.PanelW <= 0 || settings.PanelH <= 0) return;
            Screen sc = Screen.FromControl(this);
            if (sc == null) sc = Screen.PrimaryScreen;
            if (sc == null) return;
            Rectangle wa = sc.WorkingArea;

            int x = settings.PanelX;
            int y = settings.PanelY;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            if (x + settings.PanelW > wa.Right) x = wa.Right - settings.PanelW;
            if (y + settings.PanelH > wa.Bottom) y = wa.Bottom - settings.PanelH;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;

            Location = new Point(x, y);
            ClientSize = new Size(settings.PanelW, settings.PanelH);
        }

        /// <summary>把面板当前位置/大小记进设置，下次打开沿用；最小化时不记（避免存到屏幕外坐标）</summary>
        private void StorePanelBounds()
        {
            if (WindowState == FormWindowState.Minimized) return;
            settings.PanelX = Location.X;
            settings.PanelY = Location.Y;
            settings.PanelW = ClientSize.Width;
            settings.PanelH = ClientSize.Height;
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

            StorePanelBounds();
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
            RestorePanelBounds();

            // exe 可能被移动过：已开启自启时，按当前路径刷新一次启动项
            if (chkAutoStart.Checked) WriteAutoStart(true);

            ApplyHotkeys(false);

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

        /// <summary>
        /// 按当前设置重新注册三组快捷键。改键后必须先撤旧键再注册新键，
        /// 否则旧组合会继续被吃住，用户会以为改键没生效。
        /// </summary>
        private void ApplyHotkeys(bool warnOnFail)
        {
            if (Handle == IntPtr.Zero) return;

            Native.UnregisterHotKey(Handle, HOTKEY_TOGGLE);
            Native.UnregisterHotKey(Handle, HOTKEY_PANEL);
            Native.UnregisterHotKey(Handle, HOTKEY_QUIT);

            hotkeyToggle = HotkeyCombo.Parse(settings.HotkeyToggle, HotkeyDialog.DefaultToggle);
            hotkeyPanel = HotkeyCombo.Parse(settings.HotkeyPanel, HotkeyDialog.DefaultPanel);
            hotkeyQuit = HotkeyCombo.Parse(settings.HotkeyQuit, HotkeyDialog.DefaultQuit);

            hotkeyToggleOk = RegisterOne(HOTKEY_TOGGLE, hotkeyToggle);
            hotkeyQuitOk = RegisterOne(HOTKEY_QUIT, hotkeyQuit);
            hotkeyPanelOk = RegisterOne(HOTKEY_PANEL, hotkeyPanel);

            // 默认的面板键 Ctrl+Alt+P 最常被输入法/词典类软件抢先，
            // 只有在用默认值时才继续按老规矩往后退，用户自己设的键不去偷偷替换。
            if (!hotkeyPanelOk && hotkeyPanel.ToText() == HotkeyDialog.DefaultPanel.ToText())
            {
                HotkeyCombo alt = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT, Keys.P);
                if (RegisterOne(HOTKEY_PANEL, alt))
                {
                    hotkeyPanel = alt;
                    hotkeyPanelOk = true;
                }
                else
                {
                    alt = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT, Keys.S);
                    if (RegisterOne(HOTKEY_PANEL, alt))
                    {
                        hotkeyPanel = alt;
                        hotkeyPanelOk = true;
                    }
                }
            }

            UpdateHotkeyText();

            if (warnOnFail && (!hotkeyToggleOk || !hotkeyPanelOk || !hotkeyQuitOk))
            {
                try
                {
                    if (tray != null)
                        tray.ShowBalloonTip(4000, "有快捷键被占用",
                            "标「被占用」的那个请点「改键」换一个组合，现在它按不出来。", ToolTipIcon.Warning);
                }
                catch (Exception ex) { Program.LogOnce("托盘:快捷键占用提示失败", ex); }
            }
        }

        private bool RegisterOne(int id, HotkeyCombo c)
        {
            if (c.IsEmpty) return false;
            return Native.RegisterHotKey(Handle, id, c.Modifiers | Native.MOD_NOREPEAT, (uint)c.Key);
        }

        /// <summary>把面板页脚、托盘提示里的快捷键文案统一刷新</summary>
        private void UpdateHotkeyText()
        {
            string t = hotkeyToggle.ToText() + (hotkeyToggleOk ? "" : "(被占用)");
            string p = hotkeyPanel.ToText() + (hotkeyPanelOk ? "" : "(被占用)");
            string q = hotkeyQuit.ToText() + (hotkeyQuitOk ? "" : "(被占用)");

            if (lblHotkey != null)
            {
                lblHotkey.Text = "快捷键：" + t + " 幕布  ·  " + p + " 面板  ·  " + q + " 退出";
                if (!hotkeyToggleOk || !hotkeyPanelOk || !hotkeyQuitOk)
                    lblHotkey.Text += "   ← 标「被占用」的点右边改键";
            }
            UpdateTrayStatus();
        }

        /// <summary>区域幕布开关：第一次勾上就自动进框选，选完再真正盖上</summary>
        private void chkArea_CheckedChanged(object sender, EventArgs e)
        {
            if (suppressAreaCheck) return;
            bool want = chkArea.Checked;
            settings.AreaMode = want;

            // 还没选过范围（相对矩形仍是整屏）就先弹框选，省得用户勾了发现没变化
            if (want && settings.AreaWidth >= 0.999 && settings.AreaHeight >= 0.999)
            {
                if (!SelectArea())
                {
                    // 框选取消了：回到整屏，别留下「勾着却还是整屏」的糊涂状态
                    suppressAreaCheck = true;
                    chkArea.Checked = false;
                    suppressAreaCheck = false;
                    settings.AreaMode = false;
                }
            }

            UpdateAreaInfo();
            if (curtains.Count > 0) ShowCurtain();
            QueueSave();
        }

        private void btnArea_Click(object sender, EventArgs e)
        {
            if (!SelectArea()) return;

            suppressAreaCheck = true;
            chkArea.Checked = true;
            suppressAreaCheck = false;
            settings.AreaMode = true;
            UpdateAreaInfo();
            if (curtains.Count > 0) ShowCurtain();
            QueueSave();
        }

        /// <summary>弹出全屏框选界面；返回 true 表示用户选定了一块区域</summary>
        private bool SelectArea()
        {
            List<Screen> screens = SelectedScreens();
            Screen target = screens.Count > 0 ? screens[0] : Screen.PrimaryScreen;
            if (target == null) return false;

            bool wasOn = curtains.Count > 0;
            if (wasOn) HideCurtainForms(false);   // 先撤幕布，否则框选界面下面什么都看不见
            Hide();                          // 面板也让开
            bool ok = false;
            try
            {
                using (AreaSelectForm f = new AreaSelectForm(target.Bounds))
                {
                    ok = f.ShowDialog() == DialogResult.OK;
                    if (ok)
                    {
                        Rectangle b = target.Bounds;
                        Rectangle r = f.SelectedRect;
                        settings.AreaLeft = Clamp01((double)(r.Left - b.Left) / b.Width);
                        settings.AreaTop = Clamp01((double)(r.Top - b.Top) / b.Height);
                        settings.AreaWidth = Clamp01((double)r.Width / b.Width);
                        settings.AreaHeight = Clamp01((double)r.Height / b.Height);
                        settings.AreaMode = true;
                    }
                }
            }
            catch (Exception ex) { Program.LogOnce("框选:打开框选界面失败", ex); }
            finally
            {
                Show();
                Activate();
                UpdateAreaInfo();
                if (wasOn) ShowCurtain();
            }
            return ok;
        }

        private static double Clamp01(double v)
        {
            if (v < 0) return 0;
            if (v > 1) return 1;
            return v;
        }

        private void UpdateAreaInfo()
        {
            if (lblAreaInfo == null) return;
            if (!settings.AreaMode)
            {
                lblAreaInfo.Text = "当前：整屏";
                return;
            }
            Screen sc = Screen.PrimaryScreen;
            Rectangle r = CurtainForm.AreaOf(sc, settings);
            lblAreaInfo.Text = "当前：" + r.Width + "×" + r.Height
                + "（占屏 " + (int)Math.Round(settings.AreaWidth * 100) + "%×"
                + (int)Math.Round(settings.AreaHeight * 100) + "%）";
        }

        /// <summary>改键入口：对话框里要按新组合键，先把自己占着的热键撤掉，否则一按就先触发幕布</summary>
        private void btnHotkey_Click(object sender, EventArgs e)
        {
            Native.UnregisterHotKey(Handle, HOTKEY_TOGGLE);
            Native.UnregisterHotKey(Handle, HOTKEY_PANEL);
            Native.UnregisterHotKey(Handle, HOTKEY_QUIT);
            try
            {
                using (HotkeyDialog dlg = new HotkeyDialog(settings))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;

                    HotkeyCombo t = dlg.ToggleCombo;
                    HotkeyCombo p = dlg.PanelCombo;
                    HotkeyCombo q = dlg.QuitCombo;
                    settings.HotkeyToggle = t.ToText();
                    settings.HotkeyPanel = p.ToText();
                    settings.HotkeyQuit = q.ToText();
                    QueueSave();
                }
            }
            finally
            {
                // 不管确定还是取消，出来都按当前设置重新注册，绝不会出现“热键全没了”的状态
                ApplyHotkeys(true);
            }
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

            nextReminderAt = NextDue(DateTime.Now);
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
            nextReminderAt = NextDue(DateTime.Now);
            lastReminderKey = "";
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

            StorePanelBounds();
            FlushPendingSave();
            SettingsStore.Save(settings);
            HideCurtainForms(false);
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
            // --toggle：外部脚本/快捷方式让已有实例切换幕布铺/撤
            if (Program.ToggleMessage != 0 && m.Msg == Program.ToggleMessage)
            {
                ToggleCurtain();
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

}
