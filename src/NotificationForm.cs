using System;
using System.Drawing;
using System.Windows.Forms;

namespace VSCodeUpdater
{
    /// <summary>
    /// 发现新版本时自动弹出的小窗口：倒计时自动更新，也可以稍后/跳过。
    /// 更新过程中同一个窗口显示进度条。
    /// </summary>
    internal sealed class NotificationForm : Form
    {
        private static readonly Color Accent = Color.FromArgb(0, 120, 212);
        private static readonly Color Muted = Color.FromArgb(110, 116, 124);

        private readonly Label _lblTitle;
        private readonly Label _lblDetail;
        private readonly Label _lblCountdown;
        private readonly Label _lblStatus;
        private readonly ProgressBar _bar;
        private readonly Button _btnNow;
        private readonly Button _btnLater;
        private readonly Button _btnSkip;
        private readonly Timer _countdownTimer;
        private readonly Timer _closeTimer;

        private int _remaining;
        private bool _updating;
        private bool _finished;

        public event EventHandler UpdateRequested;
        public event EventHandler SnoozeRequested;
        public event EventHandler SkipRequested;

        public NotificationForm(VSCodeInfo target, string latest, bool autoUpdate)
        {
            Text = "VS Code 更新提醒";
            ClientSize = new Size(480, 268);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(250, 251, 253);
            Font = new Font("Microsoft YaHei UI", 9F, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.None;
            Icon = AppIcon.Load();

            _lblTitle = MakeLabel("发现新版本 " + latest, 20, 16, 440, 32,
                new Font("Microsoft YaHei UI", 12F, FontStyle.Bold), Color.FromArgb(30, 30, 30));
            _lblDetail = MakeLabel(
                string.Format("当前版本 {0}，最新版本 {1}。\n更新只替换程序文件，data 目录（设置与扩展）保持不动。",
                    target == null ? "?" : target.Version, latest),
                20, 52, 440, 58, new Font("Microsoft YaHei UI", 9F), Color.FromArgb(60, 60, 60));

            _lblCountdown = MakeLabel("", 20, 114, 440, 24,
                new Font("Microsoft YaHei UI", 9F, FontStyle.Bold), Accent);

            _bar = new ProgressBar
            {
                Location = new Point(20, 140),
                Size = new Size(440, 14),
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous,
                Visible = false
            };
            Controls.Add(_bar);

            _lblStatus = MakeLabel("", 20, 160, 440, 44, new Font("Microsoft YaHei UI", 8.25F), Muted);

            _btnNow = MakeButton("立即更新", 20, 212, 120, 34, true, delegate { RequestUpdate(); });
            _btnLater = MakeButton("稍后", 150, 212, 100, 34, false, delegate { Snooze(); });
            _btnSkip = MakeButton("跳过此版本", 260, 212, 130, 34, false, delegate { Skip(); });

            _countdownTimer = new Timer { Interval = 1000 };
            _countdownTimer.Tick += OnCountdownTick;

            _closeTimer = new Timer { Interval = 4500 };
            _closeTimer.Tick += delegate { _closeTimer.Stop(); if (!_updating) Hide(); };

            if (autoUpdate) BeginCountdown(15);
            else _lblCountdown.Text = "点击「立即更新」开始";
        }

        public string Headline
        {
            set
            {
                if (InvokeRequired) { BeginInvoke(new Action(delegate { Headline = value; })); return; }
                _lblTitle.Text = value;
            }
        }

        public void BeginCountdown(int seconds)
        {
            _remaining = Math.Max(3, seconds);
            UpdateCountdownText();
            _countdownTimer.Start();
            if (!Visible) Show();
            Activate();
        }

        private void OnCountdownTick(object sender, EventArgs e)
        {
            if (_updating || _finished) { _countdownTimer.Stop(); return; }
            _remaining--;
            UpdateCountdownText();
            if (_remaining > 0) return;
            _countdownTimer.Stop();
            _lblCountdown.Text = "正在开始更新…";
            RequestUpdate();
        }

        private void UpdateCountdownText()
        {
            _lblCountdown.Text = string.Format("{0} 秒后自动更新（会先关闭 VS Code）", _remaining);
        }

        private void RequestUpdate()
        {
            if (_updating || _finished) return;
            _countdownTimer.Stop();
            _btnNow.Enabled = false;
            _btnLater.Enabled = false;
            _btnSkip.Enabled = false;
            EventHandler handler = UpdateRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void Snooze()
        {
            if (_updating || _finished) return;
            _countdownTimer.Stop();
            Hide();
            EventHandler handler = SnoozeRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void Skip()
        {
            if (_updating || _finished) return;
            _countdownTimer.Stop();
            Hide();
            EventHandler handler = SkipRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        /// <summary>进入更新状态：显示进度条，隐藏倒计时。</summary>
        public void EnterProgressMode(string title)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(EnterProgressMode), title); return; }
            _updating = true;
            _countdownTimer.Stop();
            _lblTitle.Text = title;
            _lblCountdown.Visible = false;
            _bar.Visible = true;
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = 0;
            _lblStatus.Text = "";
            _btnNow.Visible = false;
            _btnLater.Visible = false;
            _btnSkip.Visible = false;
            _closeTimer.Stop();
            if (!Visible) Show();
            Activate();
        }

        public void SetStatus(string message)
        {
            if (IsDisposed || message == null) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(SetStatus), message); } catch { }
                return;
            }
            _lblStatus.Text = message;
        }

        public void SetProgress(int percent, string status)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<int, string>(SetProgress), percent, status); } catch { }
                return;
            }
            if (!_updating) return;
            if (status != null) _lblStatus.Text = status;
            if (percent < 0)
            {
                if (_bar.Style != ProgressBarStyle.Marquee) _bar.Style = ProgressBarStyle.Marquee;
                return;
            }
            if (_bar.Style != ProgressBarStyle.Continuous) _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = Math.Max(0, Math.Min(100, percent));
        }

        public void ShowFinished(bool success, string message)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<bool, string>(ShowFinished), success, message); } catch { }
                return;
            }
            _updating = false;
            _finished = true;
            _countdownTimer.Stop();
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Value = success ? 100 : 0;
            _lblTitle.Text = success ? "更新完成" : "更新失败";
            _lblCountdown.Visible = false;
            _lblStatus.Text = message;
            _lblStatus.ForeColor = success ? Color.FromArgb(0, 120, 60) : Color.FromArgb(190, 40, 40);
            _btnLater.Visible = false;
            _btnSkip.Visible = false;
            _btnNow.Text = "关闭";
            _btnNow.Enabled = true;
            _btnNow.Click -= OnNowClick;
            _btnNow.Click += delegate { _closeTimer.Stop(); Hide(); };
            _btnNow.Visible = true;
            if (!Visible) Show();
            _closeTimer.Start();
        }

        private void OnNowClick(object sender, EventArgs e)
        {
            RequestUpdate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_finished && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Snooze();
                return;
            }
            base.OnFormClosing(e);
        }

        private Label MakeLabel(string text, int x, int y, int width, int height, Font font, Color color)
        {
            var label = new Label
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                ForeColor = color,
                Font = font,
                BackColor = Color.Transparent,
                AutoSize = false,
                TextAlign = ContentAlignment.TopLeft
            };
            Controls.Add(label);
            return label;
        }

        private Button MakeButton(string text, int x, int y, int width, int height, bool primary, EventHandler onClick)
        {
            var button = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 9F),
                BackColor = primary ? Accent : Color.White,
                ForeColor = primary ? Color.White : Color.FromArgb(40, 40, 40)
            };
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(210, 215, 221);
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 103, 184) : Color.FromArgb(238, 242, 246);
            if (text == "立即更新") button.Click += OnNowClick;
            else if (onClick != null) button.Click += onClick;
            Controls.Add(button);
            return button;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UiScale.Apply(this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _countdownTimer.Dispose();
                _closeTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
