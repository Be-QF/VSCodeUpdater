using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VSCodeUpdater
{
    internal enum LogKind
    {
        Info,
        Ok,
        Warn,
        Error,
        Detail
    }

    internal sealed class MainForm : Form
    {
        // 配色
        private static readonly Color BgColor = Color.FromArgb(245, 247, 250);
        private static readonly Color CardColor = Color.White;
        private static readonly Color AccentColor = Color.FromArgb(0, 120, 212);
        private static readonly Color AccentHover = Color.FromArgb(0, 103, 184);
        private static readonly Color AccentDown = Color.FromArgb(0, 86, 153);
        private static readonly Color TextColor = Color.FromArgb(30, 30, 30);
        private static readonly Color MutedColor = Color.FromArgb(110, 116, 124);
        private static readonly Color BorderColor = Color.FromArgb(210, 215, 221);
        private static readonly Color LogBack = Color.FromArgb(30, 30, 30);
        private static readonly Color LogFore = Color.FromArgb(212, 212, 212);

        private readonly Settings _settings;
        private readonly AppController _controller;

        private VSCodeInfo _info;
        private string _installTarget;
        private string _latestVersion;
        private CancellationTokenSource _cts;
        private bool _busy;
        private bool _dataWarningShown;

        private TextBox _txtPath;
        private Button _btnBrowse;
        private Button _btnDetect;
        private Button _btnCheck;
        private Button _btnUpdate;
        private Button _btnCancel;
        private Button _btnOpen;
        private Button _btnClear;
        private ComboBox _cboChannel;
        private ComboBox _cboArch;
        private ComboBox _cboInterval;
        private Label _lblCurrent;
        private Label _lblLatest;
        private Label _lblStatus;
        private RichTextBox _txtLog;
        private ProgressBar _bar;
        private CheckBox _chkKeepBackup;
        private CheckBox _chkLaunchAfter;
        private CheckBox _chkAutoCheck;
        private Label _lblDownload;
        private Button _btnDownloadSettings;
        private CheckBox _chkAutoUpdate;
        private CheckBox _chkAutoStart;
        private CheckBox _chkHideToTray;

        public MainForm(AppController controller, Settings settings, string initialPath)
        {
            _controller = controller;
            _settings = settings ?? Settings.Load();
            if (!string.IsNullOrEmpty(initialPath)) _settings.InstallPath = initialPath;

            BuildUi();
            ApplySettings();
            Shown += OnShown;
            FormClosing += OnFormClosing;
        }

        // ---------------------------------------------------------------- UI

        private void BuildUi()
        {
            Text = AppInfo.Name + "  v" + AppInfo.Version;
            ClientSize = new Size(784, 630);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = BgColor;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            // 界面坐标按 96 DPI 设计，OnLoad 里按实际 DPI 等比放大控件尺寸。
            AutoScaleMode = AutoScaleMode.None;
            Icon = AppIcon.Load();

            Label lblPath = MakeLabel("VS Code 安装目录", 20, 21, 132, 20, null, TextColor);
            lblPath.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);

            _txtPath = new TextBox
            {
                Location = new Point(156, 18),
                Size = new Size(396, 26),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 9F),
                AllowDrop = true
            };
            _txtPath.DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            _txtPath.DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    _txtPath.Text = files[0];
                    RefreshInfo(true);
                }
            };
            Controls.Add(_txtPath);

            _btnBrowse = MakeButton("浏览…", 560, 17, 96, 28, false, OnBrowse);
            _btnDetect = MakeButton("自动检测", 664, 17, 100, 28, false, OnDetect);

            Label hint = MakeLabel("更新只替换程序文件，data 目录（用户数据与扩展）会完整保留。", 156, 48, 608, 18,
                new Font("Microsoft YaHei UI", 8.25F), MutedColor);
            hint.TextAlign = ContentAlignment.MiddleLeft;

            var group = new GroupBox
            {
                Text = " 版本信息 ",
                Location = new Point(20, 72),
                Size = new Size(744, 104),
                BackColor = CardColor,
                ForeColor = MutedColor,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            Controls.Add(group);

            group.Controls.Add(MakeLabel("当前版本", 14, 26, 70, 20, null, MutedColor));
            _lblCurrent = MakeLabel("—", 92, 23, 190, 26, new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), TextColor);
            group.Controls.Add(_lblCurrent);

            group.Controls.Add(MakeLabel("最新版本", 14, 60, 70, 20, null, MutedColor));
            _lblLatest = MakeLabel("—", 92, 57, 190, 26, new Font("Microsoft YaHei UI", 10F, FontStyle.Bold), TextColor);
            group.Controls.Add(_lblLatest);

            group.Controls.Add(MakeLabel("更新通道", 300, 26, 66, 20, null, MutedColor));
            _cboChannel = new ComboBox
            {
                Location = new Point(368, 22),
                Size = new Size(122, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.System,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            _cboChannel.Items.AddRange(new object[] { "稳定版 (stable)", "预览版 (insider)" });
            group.Controls.Add(_cboChannel);

            group.Controls.Add(MakeLabel("系统架构", 300, 60, 66, 20, null, MutedColor));
            _cboArch = new ComboBox
            {
                Location = new Point(368, 56),
                Size = new Size(122, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.System,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            _cboArch.Items.AddRange(new object[] { "x64", "arm64" });
            group.Controls.Add(_cboArch);

            _btnCheck = MakeButton("检查更新", 540, 27, 180, 50, false, OnCheck);
            group.Controls.Add(_btnCheck);

            _chkKeepBackup = MakeCheck("保留旧版本备份", 20, 184, 140, 24);
            _chkLaunchAfter = MakeCheck("更新后启动 VS Code", 166, 184, 158, 24);
            _chkAutoCheck = MakeCheck("启动时检查一次", 330, 184, 130, 24);
            _chkHideToTray = MakeCheck("关闭窗口后驻留托盘", 466, 184, 168, 24);

            _lblDownload = MakeLabel("下载：内置下载", 20, 210, 320, 22, new Font("Microsoft YaHei UI", 8.25F), MutedColor);
            _lblDownload.TextAlign = ContentAlignment.MiddleLeft;

            _btnDownloadSettings = MakeButton("下载设置…", 344, 206, 112, 28, false, OnDownloadSettings);
            Controls.Add(_btnDownloadSettings);

            Label tip = MakeLabel("更新前会自动关闭正在运行的 VS Code", 468, 210, 296, 22,
                new Font("Microsoft YaHei UI", 8.25F), MutedColor);
            tip.TextAlign = ContentAlignment.MiddleRight;

            var dlTip = new ToolTip();
            dlTip.SetToolTip(_btnDownloadSettings, "选择用内置下载，或把下载任务交给本机的 Gopeed（支持 API 令牌）");
            dlTip.SetToolTip(_lblDownload, "当前下载方式");

            Label intervalLabel = MakeLabel("自动检查", 20, 240, 62, 22, null, MutedColor);
            intervalLabel.TextAlign = ContentAlignment.MiddleLeft;
            _cboInterval = new ComboBox
            {
                Location = new Point(84, 236),
                Size = new Size(116, 26),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.System,
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            _cboInterval.Items.AddRange(new object[] { "关闭", "30 分钟", "1 小时", "2 小时", "4 小时", "12 小时", "24 小时" });
            Controls.Add(_cboInterval);

            _chkAutoUpdate = MakeCheck("有新版时自动弹窗并更新", 216, 240, 210, 24);
            _chkAutoStart = MakeCheck("开机自动启动", 430, 240, 130, 24);

            Label trayHint = MakeLabel("托盘图标 → 右键可退出", 566, 240, 198, 22, new Font("Microsoft YaHei UI", 8.25F), MutedColor);
            trayHint.TextAlign = ContentAlignment.MiddleRight;

            Label logTitle = MakeLabel("运行日志", 20, 272, 90, 18, null, MutedColor);
            logTitle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            _btnClear = MakeButton("清空", 696, 268, 68, 22, false, delegate { _txtLog.Clear(); });

            _txtLog = new RichTextBox
            {
                Location = new Point(20, 292),
                Size = new Size(744, 240),
                BackColor = LogBack,
                ForeColor = LogFore,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point),
                ReadOnly = true,
                WordWrap = true,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                DetectUrls = false,
                HideSelection = false,
                TabStop = false
            };
            Controls.Add(_txtLog);

            _bar = new ProgressBar
            {
                Location = new Point(20, 542),
                Size = new Size(744, 16),
                Style = ProgressBarStyle.Continuous,
                Minimum = 0,
                Maximum = 100
            };
            Controls.Add(_bar);

            _lblStatus = MakeLabel("请选择 VS Code 安装目录，然后点击「检查更新」。", 20, 562, 744, 22,
                new Font("Microsoft YaHei UI", 9F), MutedColor);
            Controls.Add(_lblStatus);

            _btnUpdate = MakeButton("开始更新", 20, 586, 150, 36, true, OnUpdate);
            _btnCancel = MakeButton("取消", 180, 586, 100, 36, false, OnCancel);
            _btnCancel.Enabled = false;
            _btnOpen = MakeButton("打开目录", 290, 586, 110, 36, false, OnOpenFolder);

            Label version = MakeLabel("v" + AppInfo.Version + "  ·  官方 update.code.visualstudio.com", 430, 593, 334, 22,
                new Font("Microsoft YaHei UI", 8F), Color.FromArgb(160, 165, 172));
            version.TextAlign = ContentAlignment.MiddleRight;

            var tooltip = new ToolTip();
            tooltip.SetToolTip(_btnCheck, "向官方服务器查询所选通道的最新版本号");
            tooltip.SetToolTip(_btnUpdate, "目录里没有 VS Code 时是安装，已经装过就是更新（data 目录保持不变）");
            tooltip.SetToolTip(_btnDetect, "在常见安装位置查找 VS Code");
            tooltip.SetToolTip(_txtPath, "也可以把 VS Code 文件夹直接拖到这里");

            UpdateButtons();
        }

        private Label MakeLabel(string text, int x, int y, int width, int height, Font font, Color color)
        {
            var label = new Label
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent,
                ForeColor = color,
                Font = font ?? Font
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
                TextImageRelation = TextImageRelation.ImageBeforeText
            };
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = primary ? AccentColor : BorderColor;
            button.BackColor = primary ? AccentColor : CardColor;
            button.ForeColor = primary ? Color.White : TextColor;
            button.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Color.FromArgb(238, 242, 246);
            button.FlatAppearance.MouseDownBackColor = primary ? AccentDown : Color.FromArgb(228, 234, 240);
            if (onClick != null) button.Click += onClick;
            Controls.Add(button);
            return button;
        }

        private CheckBox MakeCheck(string text, int x, int y, int width, int height)
        {
            var check = new CheckBox
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, height),
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = TextColor,
                Font = new Font("Microsoft YaHei UI", 9F),
                TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(check);
            return check;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            UiScale.Apply(this);
        }
        // ------------------------------------------------------------ settings

        private void ApplySettings()
        {
            _txtPath.Text = _settings.InstallPath ?? "";
            _cboChannel.SelectedIndex = _settings.Channel == "insider" ? 1 : 0;
            _cboArch.SelectedIndex = _settings.Arch == "arm64" ? 1 : 0;
            _chkKeepBackup.Checked = _settings.KeepBackup;
            _chkLaunchAfter.Checked = _settings.LaunchAfterUpdate;
            _chkAutoCheck.Checked = _settings.CheckOnStart;
            _chkAutoUpdate.Checked = _settings.AutoUpdate;
            _chkAutoStart.Checked = AutoStart.IsEnabled();
            _chkHideToTray.Checked = _settings.HideToTray;
            _cboInterval.SelectedIndex = IntervalToIndex(_settings.CheckIntervalMinutes);
            UpdateDownloadLabel();
        }

        private void UpdateDownloadLabel()
        {
            if (_lblDownload == null || _lblDownload.IsDisposed) return;
            if (_settings.GopeedEnabled)
            {
                string url = string.IsNullOrWhiteSpace(_settings.GopeedUrl) ? "http://127.0.0.1:9999" : _settings.GopeedUrl;
                _lblDownload.Text = "下载：Gopeed（" + url.Replace("http://", "").Replace("https://", "") + "）";
                _lblDownload.ForeColor = AccentColor;
            }
            else
            {
                _lblDownload.Text = "下载：内置下载";
                _lblDownload.ForeColor = MutedColor;
            }
        }

        /// <summary>下载设置：内置下载 / Gopeed。</summary>
        private void OnDownloadSettings(object sender, EventArgs e)
        {
            using (var dialog = new GopeedForm(_settings))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                UpdateDownloadLabel();
                if (_settings.GopeedEnabled)
                {
                    Log("下载方式已切换为 Gopeed（" + _settings.GopeedUrl + "）。", LogKind.Info);
                }
                else
                {
                    Log("下载方式已切换为内置下载。", LogKind.Info);
                }
            }
        }

        private void CollectSettings()
        {
            _settings.InstallPath = _txtPath.Text.Trim();
            _settings.Channel = SelectedChannel();
            _settings.Arch = SelectedArch();
            _settings.KeepBackup = _chkKeepBackup.Checked;
            _settings.LaunchAfterUpdate = _chkLaunchAfter.Checked;
            _settings.CheckOnStart = _chkAutoCheck.Checked;
            _settings.AutoUpdate = _chkAutoUpdate.Checked;
            _settings.HideToTray = _chkHideToTray.Checked;
            _settings.CheckIntervalMinutes = IndexToInterval(_cboInterval.SelectedIndex);

            if (_chkAutoStart.Checked != AutoStart.IsEnabled())
            {
                if (!AutoStart.Set(_chkAutoStart.Checked))
                {
                    Log("写入开机启动项失败（可能被安全软件拦截）。", LogKind.Warn);
                    _chkAutoStart.Checked = AutoStart.IsEnabled();
                }
            }
            _settings.AutoStart = _chkAutoStart.Checked;

            _settings.Save();
            if (_controller != null) _controller.ApplySettings();
        }

        /// <summary>托盘菜单改了设置后，把界面上的勾选同步回来。</summary>
        public void SyncSettingsFromController()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(SyncSettingsFromController));
                return;
            }
            _chkAutoUpdate.Checked = _settings.AutoUpdate;
            _chkAutoStart.Checked = AutoStart.IsEnabled();
        }

        /// <summary>后台更新完成后刷新界面上的版本信息。</summary>
        public void RefreshFromOutside()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(RefreshFromOutside)); } catch { }
                return;
            }
            RefreshInfo(true);
        }

        public void SetLatestVersion(string latest)
        {
            if (IsDisposed || string.IsNullOrEmpty(latest)) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(SetLatestVersion), latest); } catch { }
                return;
            }
            _latestVersion = latest;
            _lblLatest.Text = latest;
        }

        /// <summary>后台发现新版本、且主界面正开着时，在界面上提示一下。</summary>
        public void ShowUpdateAvailable(string latest)
        {
            if (IsDisposed || string.IsNullOrEmpty(latest)) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(ShowUpdateAvailable), latest); } catch { }
                return;
            }
            _latestVersion = latest;
            _lblLatest.Text = latest;
            Log("发现新版本 " + latest + "，点击「开始更新」即可升级。", LogKind.Ok);
            SetStatus("发现新版本 " + latest + "，点击「开始更新」即可升级。");
            UpdateButtons();
        }

        private static int IntervalToIndex(int minutes)
        {
            switch (minutes)
            {
                case 0: return 0;
                case 30: return 1;
                case 60: return 2;
                case 120: return 3;
                case 240: return 4;
                case 720: return 5;
                case 1440: return 6;
                default: return minutes <= 0 ? 0 : 3;
            }
        }

        private static int IndexToInterval(int index)
        {
            switch (index)
            {
                case 0: return 0;
                case 1: return 30;
                case 2: return 60;
                case 3: return 120;
                case 4: return 240;
                case 5: return 720;
                case 6: return 1440;
                default: return 120;
            }
        }

        private string SelectedChannel()
        {
            return _cboChannel.SelectedIndex == 1 ? "insider" : "stable";
        }

        private string SelectedArch()
        {
            return _cboArch.SelectedIndex == 1 ? "arm64" : "x64";
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (_busy)
            {
                DialogResult answer = MessageBox.Show(this, "更新正在进行中，确定要退出吗？", "确认退出",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }

            CollectSettings();

            // 关窗口不等于退出：驻留托盘继续后台检查（托盘菜单里才有"退出"）
            if (_controller != null && !_controller.IsExiting && _settings.HideToTray &&
                e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                _controller.NotifyHiddenToTray();
            }
        }

        private async void OnShown(object sender, EventArgs e)
        {
            Log(AppInfo.Name + " v" + AppInfo.Version, LogKind.Ok);
            Log("更新方式：下载官方压缩包，只替换程序文件，data 目录（便携版用户数据与扩展）保持不动。", LogKind.Detail);
            if (string.IsNullOrEmpty(_txtPath.Text))
            {
                Log("提示：点击「自动检测」或「浏览…」指定 VS Code 安装目录。", LogKind.Warn);
                return;
            }
            RefreshInfo(true);
            if (_chkAutoCheck.Checked) await CheckForUpdatesAsync(true);
        }

        // -------------------------------------------------------------- path

        private void OnBrowse(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "请选择 VS Code 安装目录（包含 Code.exe 的文件夹）";
                dialog.ShowNewFolderButton = false;
                if (Directory.Exists(_txtPath.Text)) dialog.SelectedPath = _txtPath.Text;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                _txtPath.Text = dialog.SelectedPath;
                OnPathChanged();
            }
        }

        private void OnDetect(object sender, EventArgs e)
        {
            string found = DetectInstalled();
            if (found == null)
            {
                Log("没有在常见位置找到 VS Code，请手动选择目录。", LogKind.Warn);
                return;
            }
            _txtPath.Text = found;
            Log("已找到 VS Code：" + found, LogKind.Ok);
            OnPathChanged();
        }

        private static string DetectInstalled()
        {
            VSCodeInfo found = VSCodeInfo.FindInstalled();
            return found == null ? null : found.Dir;
        }

        private void OnPathChanged()
        {
            RefreshInfo(true);
            if (!_busy && _chkAutoCheck.Checked) _ = CheckForUpdatesAsync(true);
        }

        private bool RefreshInfo(bool quiet)
        {
            string error;
            VSCodeInfo info;
            if (!VSCodeInfo.TryDetect(_txtPath.Text, out info, out error))
            {
                _info = null;
                _installTarget = ResolveInstallTarget(_txtPath.Text);
                if (_installTarget != null)
                {
                    _lblCurrent.Text = "未安装";
                    if (!quiet)
                    {
                        Log("该目录还没有 VS Code，可以直接安装：" + _installTarget, LogKind.Info);
                    }
                    SetStatus("该目录还没有 VS Code，点「安装 VS Code」即可装好。");
                }
                else
                {
                    _lblCurrent.Text = "—";
                    if (!quiet) Log(error, LogKind.Warn);
                }
                UpdateButtons();
                return false;
            }

            _installTarget = null;

            bool changed = _info == null || !string.Equals(_info.Dir, info.Dir, StringComparison.OrdinalIgnoreCase);
            _info = info;
            _lblCurrent.Text = info.Version + (string.IsNullOrEmpty(info.Arch) ? "" : "  ·  " + info.Arch);
            if (changed)
            {
                if (info.Arch == "arm64") _cboArch.SelectedIndex = 1;
                else if (info.Arch == "x64") _cboArch.SelectedIndex = 0;
                if (VersionUtil.IsInsider(info.Version)) _cboChannel.SelectedIndex = 1;
                Log("检测到 VS Code " + info.Version + "：" + info.Dir, LogKind.Info);
                if (!Directory.Exists(Path.Combine(info.Dir, "data")) && !_dataWarningShown)
                {
                    _dataWarningShown = true;
                    Log("该目录下没有 data 子目录：更新后用户数据仍在 %APPDATA%\\Code 中，程序文件照样会被替换。", LogKind.Warn);
                }
                else if (Directory.Exists(Path.Combine(info.Dir, "data")))
                {
                    Log("已确认 data 目录存在，更新时会完整保留。", LogKind.Detail);
                }
            }
            UpdateButtons();
            return true;
        }

        // ------------------------------------------------------------- check

        private async void OnCheck(object sender, EventArgs e)
        {
            await CheckForUpdatesAsync(false);
        }

        private async Task CheckForUpdatesAsync(bool quiet)
        {
            if (_busy) return;
            if (!RefreshInfo(true))
            {
                if (!quiet) MessageBox.Show(this, "请先选择正确的 VS Code 安装目录。", AppInfo.Name,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string channel = SelectedChannel();
            SetBusy(true, "正在检查更新…");
            try
            {
                string latest = await Task.Run(() => UpdateService.GetLatestVersionAsync(channel, CancellationToken.None));
                _latestVersion = latest;
                _lblLatest.Text = latest;

                int compare = VersionUtil.Compare(latest, _info.Version);
                if (compare > 0)
                {
                    Log("发现新版本 " + latest + "（当前 " + _info.Version + "）。", LogKind.Ok);
                    SetStatus("发现新版本 " + latest + "，点击「开始更新」即可升级。");
                }
                else if (compare == 0)
                {
                    Log("当前已是最新版本 " + latest + "。", LogKind.Ok);
                    SetStatus("已是最新版本 " + latest + "。");
                }
                else
                {
                    Log("本地版本 " + _info.Version + " 比通道最新版 " + latest + " 还新。", LogKind.Warn);
                    SetStatus("本地版本较新，无需更新。");
                }
            }
            catch (Exception ex)
            {
                Log(ex.Message, LogKind.Error);
                SetStatus("检查更新失败，请检查网络后重试。");
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        // ------------------------------------------------------------ update

        private async void OnUpdate(object sender, EventArgs e)
        {
            if (_info == null && _installTarget != null)
            {
                OnInstall();
                return;
            }
            await RunUpdateAsync();
        }

        /// <summary>全新安装：弹出安装对话框，装好后自动刷新界面。</summary>
        private void OnInstall()
        {
            if (_busy) return;
            string target = _installTarget ?? ResolveInstallTarget(_txtPath.Text);
            if (string.IsNullOrEmpty(target))
            {
                MessageBox.Show(this, "请先选择一个可以写入的安装目录（可以让父目录存在、子目录由安装器创建）。",
                    "选择安装目录", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            CollectSettings();
            using (var dialog = new InstallForm(target, SelectedChannel(), SelectedArch(), _settings))
            {
                dialog.Installed = delegate (InstallOutcome outcome)
                {
                    Log(string.Format("安装完成：VS Code {0}，共 {1} 个文件", outcome.Version, outcome.FilesCopied), LogKind.Ok);
                    _txtPath.Text = outcome.TargetDir;
                    _settings.InstallPath = outcome.TargetDir;
                    _settings.Save();
                    if (_controller != null) _controller.ApplySettings();
                    RefreshInfo(true);
                    SetStatus("已安装 VS Code " + outcome.Version + "。");
                };
                dialog.ShowDialog(this);
            }
            RefreshInfo(true);
        }

        private async Task RunUpdateAsync()
        {
            if (_busy) return;
            if (!RefreshInfo(true))
            {
                MessageBox.Show(this, "请先选择正确的 VS Code 安装目录。", AppInfo.Name,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // 1. 关闭正在运行的 VS Code
            List<Process> running = ProcessUtil.FindRunningInstances(_info.Dir);
            if (running.Count > 0)
            {
                DialogResult answer = MessageBox.Show(this,
                    string.Format("检测到 VS Code 正在运行（{0} 个进程）。\n\n更新必须先关闭它，否则程序文件会被占用。\n是否自动关闭并继续？",
                        running.Count),
                    "需要关闭 VS Code", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer != DialogResult.Yes)
                {
                    foreach (Process process in running) process.Dispose();
                    Log("已取消更新。", LogKind.Warn);
                    return;
                }
                SetBusy(true, "正在关闭 VS Code…");
                bool closed = await Task.Run(() => ProcessUtil.CloseInstances(running, 8000, true, delegate (string s) { Log(s, LogKind.Info); }));
                SetBusy(false, null);
                if (!closed)
                {
                    Log("未能关闭全部 VS Code 进程，请手动关闭后重试。", LogKind.Error);
                    return;
                }
                Log("VS Code 已关闭。", LogKind.Ok);
            }

            // 2. 写入权限
            string writeError;
            if (!Util.TestWriteAccess(_info.Dir, out writeError))
            {
                Log("无法写入安装目录：" + writeError, LogKind.Error);
                DialogResult answer = MessageBox.Show(this,
                    "当前没有该目录的写入权限（安装在 Program Files 下时通常需要管理员权限）。\n\n是否以管理员身份重新启动更新器？",
                    "需要管理员权限", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer == DialogResult.Yes) RestartElevated();
                return;
            }

            // 3. 磁盘空间（新版安装包解压后约 1.1 GB）
            long targetFree = Util.FreeSpace(_info.Dir);
            if (targetFree >= 0 && targetFree < 1600L * 1024 * 1024)
            {
                Log("安装目录所在磁盘只剩 " + Util.FormatBytes(targetFree) + "，建议至少留 1.6 GB。", LogKind.Warn);
            }
            long tempFree = Util.FreeSpace(Path.GetTempPath());
            if (tempFree >= 0 && tempFree < 1200L * 1024 * 1024)
            {
                Log("临时目录空间不足（" + Util.FormatBytes(tempFree) + "），请清理 %TEMP% 后重试。", LogKind.Error);
                MessageBox.Show(this,
                    "系统临时目录空间不足，解压新版本至少需要 1.2 GB。\n\n请清理 %TEMP% 或磁盘空间后重试。",
                    "空间不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            CollectSettings();
            string channel = SelectedChannel();
            string arch = SelectedArch();
            VSCodeInfo target = _info;
            _cts = new CancellationTokenSource();
            CancellationToken token = _cts.Token;

            SetBusy(true, "准备更新…");
            try
            {
                SetStatus("正在获取最新版本…");
                string latest = await Task.Run(() => UpdateService.GetLatestVersionAsync(channel, token));
                _latestVersion = latest;
                _lblLatest.Text = latest;
                Log(string.Format("通道 {0} 最新版本：{1}", channel, latest), LogKind.Info);

                if (!VersionUtil.IsNewer(latest, target.Version))
                {
                    DialogResult answer = MessageBox.Show(this,
                        string.Format("当前版本 {0} 已是最新（通道最新：{1}）。\n\n是否仍然重新安装一次？", target.Version, latest),
                        "无需更新", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (answer != DialogResult.Yes)
                    {
                        Log("用户取消了更新。", LogKind.Warn);
                        SetStatus("已取消。");
                        return;
                    }
                }

                var sink = new FormSink(this);
                var request = new UpdateRequest
                {
                    Target = target,
                    Channel = channel,
                    Arch = arch,
                    KeepBackup = _chkKeepBackup.Checked,
                    LatestVersion = latest,
                    Settings = _settings
                };
                UpdateOutcome outcome = _controller != null
                    ? await _controller.RunUpdateFromUiAsync(target, channel, arch, _chkKeepBackup.Checked, latest, sink, token)
                    : await UpdateRunner.RunAsync(request, sink, token);

                SetProgress(100);
                Log(string.Format("更新成功：{0} → {1}", outcome.FromVersion, outcome.ToVersion), LogKind.Ok);
                SetStatus("更新完成：" + outcome.ToVersion);

                RefreshInfo(true);
                if (_chkLaunchAfter.Checked && !string.IsNullOrEmpty(outcome.ExePath))
                {
                    Program.StartExe(outcome.ExePath);
                    Log("已启动 VS Code。", LogKind.Ok);
                }
                MessageBox.Show(this,
                    string.Format("更新完成！\n\n{0} → {1}\n\n用户数据与扩展（data 目录）已保留。",
                        outcome.FromVersion, outcome.ToVersion),
                    "更新成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (OperationCanceledException)
            {
                Log("已取消更新。", LogKind.Warn);
                SetStatus("已取消。");
            }
            catch (Exception ex)
            {
                Log(ex.Message, LogKind.Error);
                SetStatus("更新失败：" + ex.Message);
                MessageBox.Show(this, "更新失败：\n\n" + ex.Message, "更新失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (_cts != null)
                {
                    _cts.Dispose();
                    _cts = null;
                }
                _bar.Style = ProgressBarStyle.Continuous;
                SetBusy(false, null);
                SetProgress(0);
            }
        }

        /// <summary>把更新流水线的日志/进度接到界面控件上。</summary>
        private sealed class FormSink : IUpdateSink
        {
            private readonly MainForm _form;

            public FormSink(MainForm form) { _form = form; }

            public void Log(string message, LogKind kind)
            {
                if (_form.IsDisposed) return;
                _form.Log(message, kind);
            }

            public void Progress(int percent, string status)
            {
                if (_form.IsDisposed) return;
                try
                {
                    _form.BeginInvoke(new Action(delegate
                    {
                        if (_form.IsDisposed) return;
                        if (percent < 0)
                        {
                            if (_form._bar.Style != ProgressBarStyle.Marquee) _form._bar.Style = ProgressBarStyle.Marquee;
                        }
                        else
                        {
                            _form.SetProgress(percent);
                        }
                        if (status != null) _form.SetStatus(status);
                    }));
                }
                catch
                {
                }
            }
        }

        private void OnCancel(object sender, EventArgs e)
        {
            if (_cts == null) return;
            try
            {
                _cts.Cancel();
                Log("正在取消…", LogKind.Warn);
            }
            catch
            {
            }
        }

        private void OnOpenFolder(object sender, EventArgs e)
        {
            string dir = _info != null ? _info.Dir : _txtPath.Text.Trim();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                Log("目录不存在，无法打开。", LogKind.Warn);
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log("打开目录失败：" + ex.Message, LogKind.Error);
            }
        }

        private void RestartElevated()
        {
            try
            {
                CollectSettings();
                string arguments = "--path \"" + _settings.InstallPath + "\"";
                var startInfo = new ProcessStartInfo(Application.ExecutablePath)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = arguments
                };
                Process.Start(startInfo);
                Close();
            }
            catch (Exception ex)
            {
                Log("以管理员身份启动失败：" + ex.Message, LogKind.Error);
            }
        }

        // -------------------------------------------------------------- helpers

        private void SetBusy(bool busy, string status)
        {
            _busy = busy;
            _txtPath.Enabled = !busy;
            _btnBrowse.Enabled = !busy;
            _btnDetect.Enabled = !busy;
            _btnCheck.Enabled = !busy;
            _btnOpen.Enabled = !busy;
            _cboChannel.Enabled = !busy;
            _cboArch.Enabled = !busy;
            _chkKeepBackup.Enabled = !busy;
            _chkLaunchAfter.Enabled = !busy;
            _chkAutoCheck.Enabled = !busy;
            _btnCancel.Enabled = busy && _cts != null;
            _btnUpdate.Enabled = !busy;
            Cursor = busy ? Cursors.AppStarting : Cursors.Default;
            if (busy) SetProgress(0);
            if (status != null) SetStatus(status);
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            if (_busy) return;
            if (_info != null)
            {
                _btnUpdate.Enabled = true;
                _btnUpdate.Text = "开始更新";
                _btnCheck.Enabled = true;
            }
            else if (_installTarget != null)
            {
                _btnUpdate.Enabled = true;
                _btnUpdate.Text = "安装 VS Code";
                _btnCheck.Enabled = false;
            }
            else
            {
                _btnUpdate.Enabled = false;
                _btnUpdate.Text = "开始更新";
                _btnCheck.Enabled = true;
            }
        }

        /// <summary>这个路径能不能装 VS Code：已存在的空目录、或父目录存在的新路径都行。</summary>
        private string ResolveInstallTarget(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            try
            {
                string text = input.Trim().Trim('"');
                string dir = text;
                if (File.Exists(text))
                {
                    if (!Path.GetExtension(text).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
                    dir = Path.GetDirectoryName(text);
                }
                if (string.IsNullOrEmpty(dir)) return null;
                string full = Path.GetFullPath(dir).TrimEnd('\\', '/');
                if (Directory.Exists(full))
                {
                    // 有 Code.exe 但识别失败（文件损坏等）时，不当作安装目标，避免误覆盖
                    foreach (string name in VSCodeInfo.ExeNames)
                    {
                        if (File.Exists(Path.Combine(full, name))) return null;
                    }
                    return full;
                }
                string parent = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) return full;
                return null;
            }
            catch
            {
                return null;
            }
        }

        private void SetProgress(int percent)
        {
            if (_bar.Style != ProgressBarStyle.Continuous) _bar.Style = ProgressBarStyle.Continuous;
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            _bar.Value = percent;
        }

        private void SetStatus(string text)
        {
            _lblStatus.Text = text;
        }

        private void Log(string message, LogKind kind)
        {
            if (message == null) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<string, LogKind>(Log), message, kind);
                }
                catch
                {
                }
                return;
            }

            Color color;
            switch (kind)
            {
                case LogKind.Ok:
                    color = Color.FromArgb(106, 220, 148);
                    break;
                case LogKind.Warn:
                    color = Color.FromArgb(240, 190, 100);
                    break;
                case LogKind.Error:
                    color = Color.FromArgb(255, 120, 120);
                    break;
                case LogKind.Detail:
                    color = Color.FromArgb(150, 156, 164);
                    break;
                default:
                    color = LogFore;
                    break;
            }

            string prefix = kind == LogKind.Detail ? "    " : "[" + DateTime.Now.ToString("HH:mm:ss") + "] ";
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.SelectionLength = 0;
            _txtLog.SelectionColor = color;
            _txtLog.AppendText(prefix + message + Environment.NewLine);
            _txtLog.SelectionColor = _txtLog.ForeColor;
            _txtLog.ScrollToCaret();
        }
    }

    /// <summary>加载程序图标：优先嵌入资源，其次从 exe 自身提取。</summary>
    internal static class AppIcon
    {
        private static Icon _icon;
        private static bool _tried;

        public static Icon Load()
        {
            if (_tried) return _icon;
            _tried = true;
            try
            {
                var assembly = typeof(AppIcon).Assembly;
                foreach (string name in assembly.GetManifestResourceNames())
                {
                    if (!name.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) continue;
                    using (Stream stream = assembly.GetManifestResourceStream(name))
                    {
                        if (stream == null) continue;
                        _icon = new Icon(stream);
                        return _icon;
                    }
                }
            }
            catch
            {
            }
            try
            {
                _icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }
            return _icon;
        }
    }
}
