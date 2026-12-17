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

    /// <summary>
    /// 快捷键对话框：三行「动作 + 当前键」，点输入框（或「改键」）再按下想要的组合即可。
    /// 对话框只负责收集，真正注册由面板统一做——注册失败的键会被标出来，
    /// 不能让用户以为改成功了其实没生效。
    /// </summary>
    internal class HotkeyDialog : Form
    {
        public static readonly HotkeyCombo DefaultToggle = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT, Keys.B);
        public static readonly HotkeyCombo DefaultPanel = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT, Keys.P);
        public static readonly HotkeyCombo DefaultQuit = HotkeyCombo.From(Native.MOD_CONTROL | Native.MOD_ALT, Keys.Q);

        public HotkeyCombo ToggleCombo;
        public HotkeyCombo PanelCombo;
        public HotkeyCombo QuitCombo;

        private readonly TextBox[] boxes = new TextBox[3];
        private readonly HotkeyCombo[] values = new HotkeyCombo[3];
        private int capturing = -1;

        public HotkeyDialog(CurtainSettings s)
        {
            Text = "设置快捷键";
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(430, 254);

            values[0] = HotkeyCombo.Parse(s.HotkeyToggle, DefaultToggle);
            values[1] = HotkeyCombo.Parse(s.HotkeyPanel, DefaultPanel);
            values[2] = HotkeyCombo.Parse(s.HotkeyQuit, DefaultQuit);

            string[] titles = new string[] { "开关幕布", "叫出设置面板", "退出程序" };
            for (int i = 0; i < 3; i++)
            {
                Label lb = new Label();
                lb.Text = titles[i];
                lb.Location = new Point(18, 20 + i * 42);
                lb.Size = new Size(96, 26);
                lb.TextAlign = ContentAlignment.MiddleLeft;
                lb.ForeColor = Color.FromArgb(45, 45, 45);
                Controls.Add(lb);

                TextBox tb = new TextBox();
                tb.Location = new Point(118, 20 + i * 42);
                tb.Size = new Size(190, 26);
                tb.ReadOnly = true;
                tb.TabStop = false;
                tb.TextAlign = HorizontalAlignment.Center;
                tb.BackColor = Color.FromArgb(250, 250, 250);
                tb.Cursor = Cursors.Hand;
                tb.Tag = i;
                tb.Text = values[i].ToText();
                tb.Click += HotkeyBox_Click;
                tb.KeyDown += HotkeyBox_KeyDown;
                Controls.Add(tb);
                boxes[i] = tb;

                Button bt = new Button();
                bt.Text = "改键";
                bt.Location = new Point(318, 19 + i * 42);
                bt.Size = new Size(72, 28);
                bt.Tag = i;
                bt.Click += delegate(object sender, EventArgs e) { StartCapture((int)((Button)sender).Tag); };
                StyleDialogButton(bt);
                Controls.Add(bt);
            }

            Label hint = new Label();
            hint.Text = "点输入框（或「改键」）后按下组合键，Esc 取消录制；\r\n至少要带一个 Ctrl / Alt / Shift。";
            hint.Location = new Point(18, 150);
            hint.Size = new Size(394, 38);
            hint.ForeColor = Color.FromArgb(120, 120, 120);
            Controls.Add(hint);

            Button btnReset = new Button();
            btnReset.Text = "恢复默认";
            btnReset.Location = new Point(18, 204);
            btnReset.Size = new Size(96, 30);
            btnReset.Click += btnReset_Click;
            StyleDialogButton(btnReset);
            Controls.Add(btnReset);

            Button btnOk = new Button();
            btnOk.Text = "确定";
            btnOk.Location = new Point(232, 204);
            btnOk.Size = new Size(88, 30);
            btnOk.Click += btnOk_Click;
            StyleDialogButton(btnOk);
            Controls.Add(btnOk);

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(324, 204);
            btnCancel.Size = new Size(88, 30);
            btnCancel.DialogResult = DialogResult.Cancel;
            StyleDialogButton(btnCancel);
            Controls.Add(btnCancel);

            CancelButton = btnCancel;
            ActiveControl = btnOk;
        }

        internal static void StyleDialogButton(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(208, 208, 208);
            b.BackColor = Color.FromArgb(252, 252, 252);
            b.ForeColor = Color.FromArgb(45, 45, 45);
            b.Cursor = Cursors.Hand;
        }

        private void HotkeyBox_Click(object sender, EventArgs e)
        {
            StartCapture((int)((TextBox)sender).Tag);
        }

        private void StartCapture(int i)
        {
            EndCapture();
            capturing = i;
            boxes[i].ReadOnly = false;
            boxes[i].BackColor = Color.FromArgb(255, 248, 220);
            boxes[i].Text = "请按组合键…";
            boxes[i].Focus();
        }

        private void EndCapture()
        {
            if (capturing < 0) return;
            int i = capturing;
            capturing = -1;
            boxes[i].ReadOnly = true;
            boxes[i].BackColor = Color.FromArgb(250, 250, 250);
            boxes[i].Text = values[i].ToText();
        }

        private static bool IsModifierOnly(Keys k)
        {
            return k == Keys.ControlKey || k == Keys.LControlKey || k == Keys.RControlKey
                || k == Keys.ShiftKey || k == Keys.LShiftKey || k == Keys.RShiftKey
                || k == Keys.Menu || k == Keys.LMenu || k == Keys.RMenu
                || k == Keys.LWin || k == Keys.RWin;
        }

        private void HotkeyBox_KeyDown(object sender, KeyEventArgs e)
        {
            TextBox tb = (TextBox)sender;
            int i = (int)tb.Tag;
            if (capturing != i) return;

            e.Handled = true;
            e.SuppressKeyPress = true;

            if (e.KeyCode == Keys.Escape)
            {
                EndCapture();
                return;
            }
            if (IsModifierOnly(e.KeyCode))
            {
                tb.Text = "再按一个主键…";
                return;
            }

            uint mods = 0;
            if ((Control.ModifierKeys & Keys.Control) != 0) mods |= Native.MOD_CONTROL;
            if ((Control.ModifierKeys & Keys.Alt) != 0) mods |= Native.MOD_ALT;
            if ((Control.ModifierKeys & Keys.Shift) != 0) mods |= Native.MOD_SHIFT;
            if (mods == 0)
            {
                tb.Text = "要带 Ctrl / Alt / Shift";
                return;
            }

            values[i] = HotkeyCombo.From(mods, e.KeyCode);
            EndCapture();
        }

        private void btnReset_Click(object sender, EventArgs e)
        {
            EndCapture();
            values[0] = DefaultToggle;
            values[1] = DefaultPanel;
            values[2] = DefaultQuit;
            for (int i = 0; i < 3; i++) boxes[i].Text = values[i].ToText();
        }

        private void btnOk_Click(object sender, EventArgs e)
        {
            EndCapture();
            for (int i = 0; i < 3; i++)
            {
                if (values[i].IsEmpty)
                {
                    MessageBox.Show(this, "三个快捷键都要设置。", "还有没设的", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            for (int i = 0; i < 3; i++)
            {
                for (int j = i + 1; j < 3; j++)
                {
                    if (values[i].Modifiers == values[j].Modifiers && values[i].Key == values[j].Key)
                    {
                        MessageBox.Show(this, "两个动作用了同一个组合键：" + values[i].ToText() + "，请换一个。",
                            "组合键重复", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
            }

            ToggleCombo = values[0];
            PanelCombo = values[1];
            QuitCombo = values[2];
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>
    /// 挑「每天几点提醒」的小时/分钟。做成对话框而不是让用户去改 ini，
    /// 是因为指定时刻这条一旦选了就必须能当场把时间说清楚，否则等于没做。
    /// </summary>
    internal class TimeDialog : Form
    {
        private readonly NumericUpDown nudHour;
        private readonly NumericUpDown nudMinute;

        public string ValueText
        {
            get
            {
                return ((int)nudHour.Value).ToString("00") + ":" + ((int)nudMinute.Value).ToString("00");
            }
        }

        public TimeDialog(string current)
        {
            Text = "每天几点提醒";
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(300, 168);

            TimeSpan at;
            if (!ReminderSchedule.TryParseTimeOfDay(current, out at)) at = new TimeSpan(9, 0, 0);

            Label title = new Label();
            title.Text = "每天到这个时刻提醒一次";
            title.Location = new Point(20, 18);
            title.Size = new Size(260, 24);
            title.ForeColor = Color.FromArgb(45, 45, 45);
            Controls.Add(title);

            nudHour = new NumericUpDown();
            nudHour.Location = new Point(22, 50);
            nudHour.Size = new Size(80, 28);
            nudHour.Minimum = 0;
            nudHour.Maximum = 23;
            nudHour.Value = (int)at.TotalHours;
            nudHour.TextAlign = HorizontalAlignment.Center;
            Controls.Add(nudHour);

            Label colon = new Label();
            colon.Text = "：";
            colon.Location = new Point(106, 50);
            colon.Size = new Size(20, 28);
            colon.TextAlign = ContentAlignment.MiddleCenter;
            colon.ForeColor = Color.FromArgb(45, 45, 45);
            Controls.Add(colon);

            nudMinute = new NumericUpDown();
            nudMinute.Location = new Point(126, 50);
            nudMinute.Size = new Size(80, 28);
            nudMinute.Minimum = 0;
            nudMinute.Maximum = 59;
            nudMinute.Value = at.Minutes;
            nudMinute.TextAlign = HorizontalAlignment.Center;
            Controls.Add(nudMinute);

            Label hint = new Label();
            hint.Text = "时（0-23）　分（0-59）";
            hint.Location = new Point(22, 82);
            hint.Size = new Size(240, 22);
            hint.ForeColor = Color.FromArgb(120, 120, 120);
            Controls.Add(hint);

            Button btnOk = new Button();
            btnOk.Text = "确定";
            btnOk.Location = new Point(102, 118);
            btnOk.Size = new Size(88, 30);
            btnOk.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            HotkeyDialog.StyleDialogButton(btnOk);
            Controls.Add(btnOk);

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(194, 118);
            btnCancel.Size = new Size(88, 30);
            btnCancel.DialogResult = DialogResult.Cancel;
            HotkeyDialog.StyleDialogButton(btnCancel);
            Controls.Add(btnCancel);

            AcceptButton = btnOk;
            CancelButton = btnCancel;
            ActiveControl = nudHour;
        }
    }

    /// <summary>
    /// 框选幕布范围：在目标屏上铺一层半透明黑，拖出要遮住的矩形，松手确定、Esc 取消。
    /// 得到的是这块屏上的像素矩形，面板再换算成 0-1 相对值存盘（换分辨率能等比还原）。
    /// </summary>
    internal class AreaSelectForm : Form
    {
        public Rectangle SelectedRect = Rectangle.Empty;

        private Point startPoint = Point.Empty;
        private bool dragging = false;
        private Rectangle dragRect = Rectangle.Empty;

        public AreaSelectForm(Rectangle screenBounds)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = screenBounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.55;
            Cursor = Cursors.Cross;
            KeyPreview = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            startPoint = e.Location;
            dragRect = Rectangle.Empty;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            dragRect = MakeRect(startPoint, e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging) return;
            dragging = false;

            Rectangle r = MakeRect(startPoint, e.Location);
            // 手抖点了一下不算数：太小的框继续留在框选界面重来
            if (r.Width < 80 || r.Height < 80)
            {
                dragRect = Rectangle.Empty;
                Invalidate();
                return;
            }

            SelectedRect = r;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static Rectangle MakeRect(Point a, Point b)
        {
            return Rectangle.FromLTRB(
                Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
                Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            string tip = "拖动鼠标框出要遮住的区域，松手确定；Esc 取消";
            using (Font f = new Font("Microsoft YaHei UI", 12F, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush br = new SolidBrush(Color.White))
            {
                SizeF sz = g.MeasureString(tip, f);
                float x = (Width - sz.Width) / 2f;
                if (x < 16f) x = 16f;
                g.DrawString(tip, f, br, x, 40f);
            }

            if (dragRect.Width <= 0 || dragRect.Height <= 0) return;

            using (SolidBrush hole = new SolidBrush(Color.FromArgb(110, 255, 255, 255)))
                g.FillRectangle(hole, dragRect);
            using (Pen pen = new Pen(Color.FromArgb(255, 214, 74), 2f))
                g.DrawRectangle(pen, dragRect);
            using (Font f2 = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush br2 = new SolidBrush(Color.White))
                g.DrawString(dragRect.Width + " × " + dragRect.Height, f2, br2,
                    dragRect.Left + 6f, dragRect.Top + 6f);
        }
    }

}
