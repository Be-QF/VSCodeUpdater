using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VSCodeUpdater
{
    /// <summary>
    /// 全新安装对话框：确认目标目录和选项，然后下载官方包并装好。
    /// </summary>
    internal sealed class InstallForm : Form
    {
        private static readonly Color Accent = Color.FromArgb(0, 120, 212);
        private static readonly Color Muted = Color.FromArgb(110, 116, 124);

        private readonly string _targetDir;
        private readonly string _channel;
        private readonly string _arch;
        private readonly Settings _settings;

        private readonly Label _lblTitle;
        private readonly Label _lblPath;
        private readonly CheckBox _chkData;
        private readonly CheckBox _chkShortcut;
        private readonly CheckBox _chkLaunch;
        private readonly ProgressBar _bar;
        private readonly Label _lblStatus;
        private readonly Button _btnStart;
        private readonly Button _btnCancel;
        private readonly System.Windows.Forms.Timer _closeTimer;

        private CancellationTokenSource _cts;
        private bool _busy;
        private bool _finished;

        public Action<InstallOutcome> Installed;

        public InstallForm(string targetDir, string channel, string arch, Settings settings)
        {
            _targetDir = targetDir;
            _channel = channel;
            _arch = arch;
            _settings = settings ?? new Settings();

            Text = "安装 VS Code";
            ClientSize = new Size(540, 346);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(250, 251, 253);
            Font = new Font("Microsoft YaHei UI", 9F, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.None;
            Icon = AppIcon.Load();

            _lblTitle = MakeLabel("安装 VS Code", 20, 16, 500, 30,
                new Font("Microsoft YaHei UI", 12F, FontStyle.Bold), Color.FromArgb(30, 30, 30));
            MakeLabel("安装目录", 20, 52, 500, 18, new Font("Microsoft YaHei UI", 8.25F), Muted);
            _lblPath = MakeLabel(targetDir, 20, 72, 500, 42,
                new Font("Microsoft YaHei UI", 9F, FontStyle.Bold), Color.FromArgb(60, 60, 60));

            _chkData = MakeCheck("创建 data 目录（便携模式，设置和扩展都放这里）", 20, 124, 500, 24,
                _settings.InstallCreateData);
            _chkShortcut = MakeCheck("在桌面创建快捷方式", 20, 152, 500, 24, _settings.InstallShortcut);
            _chkLaunch = MakeCheck("安装完成后启动 VS Code", 20, 180, 500, 24, _settings.LaunchAfterUpdate);

            _bar = new ProgressBar
            {
                Location = new Point(20, 216),
                Size = new Size(500, 14),
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous,
                Visible = false
            };
            Controls.Add(_bar);

            _lblStatus = MakeLabel("会从官方服务器下载完整安装包，网络慢的话需要几分钟。", 20, 238, 500, 44,
                new Font("Microsoft YaHei UI", 8.25F), Muted);

            _btnStart = MakeButton("开始安装", 20, 292, 130, 36, true, OnStart);
            _btnCancel = MakeButton("取消", 162, 292, 100, 36, false, OnCancel);

            _closeTimer = new System.Windows.Forms.Timer { Interval = 4000 };
            _closeTimer.Tick += delegate
            {
                _closeTimer.Stop();
                if (!_busy) Close();
            };
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UiScale.Apply(this);
        }

        private async void OnStart(object sender, EventArgs e)
        {
            if (_busy) return;
            _busy = true;

            _cts = new CancellationTokenSource();

            _finished = false;
            _chkData.Enabled = false;
            _chkShortcut.Enabled = false;
            _chkLaunch.Enabled = false;
            _btnStart.Visible = false;
            _btnCancel.Text = "取消安装";
            _bar.Visible = true;
            _bar.Style = ProgressBarStyle.Marquee;
            _lblStatus.ForeColor = Muted;
            _lblStatus.Text = "";
            _lblTitle.Text = "正在安装 VS Code…";

            try
            {
                var request = new InstallRequest
                {
                    TargetDir = _targetDir,
                    Channel = _channel,
                    Arch = _arch,
                    CreateDataFolder = _chkData.Checked,
                    CreateShortcut = _chkShortcut.Checked,
                    Settings = _settings
                };
                InstallOutcome outcome = await InstallRunner.RunAsync(request, new Sink(this), _cts.Token);

                _busy = false;
                _finished = true;
                _lblTitle.Text = "安装完成";
                _bar.Style = ProgressBarStyle.Continuous;
                _bar.Value = 100;
                _lblStatus.ForeColor = Color.FromArgb(0, 120, 60);
                _lblStatus.Text = string.Format("已安装 VS Code {0}，共 {1} 个文件。{2}", outcome.Version,
                    outcome.FilesCopied,
                    _chkData.Checked ? "data 目录已就绪（便携模式）。" : "");

                _btnCancel.Visible = false;
                _btnStart.Visible = true;
                _btnStart.Text = "关闭";
                _btnStart.Enabled = true;
                _btnStart.Click -= OnStart;
                _btnStart.Click += delegate { _closeTimer.Stop(); Close(); };
                _closeTimer.Start();

                Action<InstallOutcome> handler = Installed;
                if (handler != null) handler(outcome);

                if (_chkLaunch.Checked && !string.IsNullOrEmpty(outcome.ExePath))
                {
                    Program.StartExe(outcome.ExePath);
                }
            }
            catch (OperationCanceledException)
            {
                _busy = false;
                _finished = true;
                _lblTitle.Text = "安装已取消";
                _lblStatus.ForeColor = Muted;
                _lblStatus.Text = "安装没有完成，再次运行安装可以把文件补齐。";
                _btnStart.Visible = true;
                _btnStart.Text = "关闭";
                _btnStart.Enabled = true;
                _btnStart.Click -= OnStart;
                _btnStart.Click += delegate { Close(); };
                _btnCancel.Visible = false;
            }
            catch (Exception ex)
            {
                _busy = false;
                _finished = true;
                _lblTitle.Text = "安装失败";
                _bar.Style = ProgressBarStyle.Continuous;
                _bar.Value = 0;
                _lblStatus.ForeColor = Color.FromArgb(190, 40, 40);
                _lblStatus.Text = ex.Message;
                _btnStart.Visible = true;
                _btnStart.Text = "重试";
                _btnStart.Enabled = true;
                _btnStart.Click -= OnStart;
                _btnStart.Click += OnStart;
                _btnCancel.Text = "关闭";
                LogFile.Write("安装失败：" + ex.Message);
            }
            finally
            {
                if (_cts != null)
                {
                    _cts.Dispose();
                    _cts = null;
                }
            }
        }

        private void OnCancel(object sender, EventArgs e)
        {
            if (_busy && _cts != null)
            {
                DialogResult answer = MessageBox.Show(this, "安装正在进行，确定要中断吗？", "中断安装",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) return;
                try { _cts.Cancel(); } catch { }
                return;
            }
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_busy && _cts != null)
            {
                DialogResult answer = MessageBox.Show(this, "安装正在进行，确定要中断吗？", "中断安装",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                try { _cts.Cancel(); } catch { }
            }

            // 记住这次的选项，下次少点两下
            _settings.InstallCreateData = _chkData.Checked;
            _settings.InstallShortcut = _chkShortcut.Checked;
            _settings.Save();

            base.OnFormClosing(e);
        }

        // -------------------------------------------------------------- 辅助

        private sealed class Sink : IUpdateSink
        {
            private readonly InstallForm _form;

            public Sink(InstallForm form) { _form = form; }

            public void Log(string message, LogKind kind)
            {
                if (_form.IsDisposed) return;
                try { _form.BeginInvoke(new Action<string>(_form.AppendStatus), message); } catch { }
            }

            public void Progress(int percent, string status)
            {
                if (_form.IsDisposed) return;
                try
                {
                    _form.BeginInvoke(new Action(delegate
                    {
                        if (_form.IsDisposed || _form._finished) return;
                        if (percent < 0)
                        {
                            if (_form._bar.Style != ProgressBarStyle.Marquee) _form._bar.Style = ProgressBarStyle.Marquee;
                        }
                        else
                        {
                            if (_form._bar.Style != ProgressBarStyle.Continuous) _form._bar.Style = ProgressBarStyle.Continuous;
                            _form._bar.Value = Math.Max(0, Math.Min(100, percent));
                        }
                        if (status != null) _form.AppendStatus(status);
                    }));
                }
                catch
                {
                }
            }
        }

        private void AppendStatus(string message)
        {
            if (string.IsNullOrEmpty(message) || _finished) return;
            _lblStatus.Text = message;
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

        private CheckBox MakeCheck(string text, int x, int y, int width, int height, bool isChecked)
        {
            var check = new CheckBox
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                AutoSize = false,
                Checked = isChecked,
                BackColor = Color.Transparent,
                ForeColor = Color.FromArgb(40, 40, 40),
                Font = new Font("Microsoft YaHei UI", 9F),
                TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(check);
            return check;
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
            if (onClick != null) button.Click += onClick;
            Controls.Add(button);
            return button;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _closeTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
