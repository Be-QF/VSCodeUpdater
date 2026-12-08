using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VSCodeUpdater
{
    /// <summary>
    /// 后台驻留的主体：托盘图标、定时检查、自动弹窗更新、主界面管理。
    /// 窗口关掉后进程还在，只有托盘菜单的"退出"才结束。
    /// </summary>
    internal sealed class AppController : IDisposable
    {
        private const int HwndBroadcast = 0xFFFF;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string message);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private static readonly int ShowMainMessage = RegisterWindowMessage("VSCodeUpdater.ShowMainWindow");

        private readonly Settings _settings;
        private readonly NotifyIcon _tray;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly System.Windows.Forms.Timer _firstCheckTimer;
        private readonly HiddenMessageWindow _hiddenWindow;
        private readonly Icon _icon;

        private MainForm _form;
        private NotificationForm _popup;
        private CancellationTokenSource _updateCancel;
        private bool _checking;
        private bool _updating;
        private bool _exiting;
        private string _latestVersion;

        public AppController(Settings settings)
        {
            _settings = settings ?? new Settings();
            _icon = AppIcon.Load();

            _tray = new NotifyIcon
            {
                Icon = Icon != null ? new Icon(_icon, SystemInformation.SmallIconSize) : SystemIcons.Application,
                Text = "VS Code 更新器（后台监视中）",
                Visible = true
            };
            _tray.DoubleClick += delegate { ShowMain(); };
            _tray.MouseClick += delegate (object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowMain();
            };
            _tray.ContextMenuStrip = BuildMenu();

            _timer = new System.Windows.Forms.Timer();
            _timer.Tick += async delegate { await CheckAsync(false); };

            // 启动后延迟几秒做第一次检查，避免和开机自启的其它程序抢资源
            _firstCheckTimer = new System.Windows.Forms.Timer { Interval = 4000 };
            _firstCheckTimer.Tick += async delegate
            {
                _firstCheckTimer.Stop();
                if (_settings.CheckOnStart) await CheckAsync(false);
            };

            _hiddenWindow = new HiddenMessageWindow();
            _hiddenWindow.ShowRequested = ShowMain;
        }

        public Settings Settings { get { return _settings; } }
        public bool IsExiting { get { return _exiting; } }
        public bool IsUpdating { get { return _updating; } }
        public Icon Icon { get { return _icon; } }

        // ------------------------------------------------------------- 生命周期

        public void Start(bool startHidden)
        {
            AutoStart.Sync(_settings.AutoStart);
            ApplyInterval();
            UpdateTrayText(null, null);

            if (!startHidden) ShowMain();
            else
            {
                ShowBalloon("VS Code 更新器已在后台运行", "有新版本时会自动提醒并更新；右键托盘图标可以打开界面或退出。");
            }

            ApplyInterval();
            _firstCheckTimer.Start();
            LogFile.Write(startHidden ? "后台模式启动" : "界面模式启动");
        }

        public void ShowMain()
        {
            if (_exiting) return;
            if (_form == null || _form.IsDisposed)
            {
                _form = new MainForm(this, _settings, null);
                _form.FormClosed += delegate
                {
                    _form = null;
                    // 没勾"驻留托盘"就是关窗即退出
                    if (!_settings.HideToTray && !_exiting) Exit();
                };
            }
            if (!_form.Visible) _form.Show();
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            _form.Activate();
            _form.BringToFront();
        }

        public void NotifyHiddenToTray()
        {
            ShowBalloon("仍在后台运行", "关闭窗口不会退出，有新版本时会自动提醒；右键托盘图标可退出。");
        }

        public void ApplySettings()
        {
            ApplyInterval();
            AutoStart.Sync(_settings.AutoStart);
            UpdateTrayText(null, _latestVersion);
        }

        private void ApplyInterval()
        {
            int minutes = _settings.CheckIntervalMinutes;
            if (minutes <= 0)
            {
                _timer.Stop();
                return;
            }
            // Timer.Interval 是 int 毫秒，最长约 24 天，这里最多 24 小时
            if (minutes > 1440) minutes = 1440;
            _timer.Interval = minutes * 60 * 1000;
            _timer.Start();
        }

        public void Exit()
        {
            _exiting = true;
            try { if (_updateCancel != null) _updateCancel.Cancel(); } catch { }
            _timer.Stop();
            _firstCheckTimer.Stop();
            _tray.Visible = false;
            if (_popup != null && !_popup.IsDisposed) _popup.Dispose();
            if (_form != null && !_form.IsDisposed) _form.Dispose();
            Application.Exit();
        }

        public void Dispose()
        {
            _timer.Dispose();
            _firstCheckTimer.Dispose();
            _hiddenWindow.ReleaseHandle();
            _tray.Dispose();
        }

        // ---------------------------------------------------------------- 托盘

        private ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开界面", null, delegate { ShowMain(); });
            menu.Items.Add("安装 VS Code…", null, delegate { ShowMain(); });
            menu.Items.Add("立即检查更新", null, async delegate { await CheckAsync(true); });
            menu.Items.Add(new ToolStripSeparator());

            var auto = new ToolStripMenuItem("有新版时自动弹窗并更新");
            auto.Checked = _settings.AutoUpdate;
            auto.Click += delegate
            {
                _settings.AutoUpdate = !_settings.AutoUpdate;
                auto.Checked = _settings.AutoUpdate;
                _settings.Save();
                if (_form != null) _form.SyncSettingsFromController();
            };
            menu.Items.Add(auto);

            var start = new ToolStripMenuItem("开机自动启动（后台）");
            start.Checked = AutoStart.IsEnabled();
            start.Click += delegate
            {
                bool enable = !AutoStart.IsEnabled();
                _settings.AutoStart = enable;
                if (!AutoStart.Set(enable))
                {
                    ShowBalloon("设置失败", "无法写入开机启动项，可能被安全软件拦截。");
                    start.Checked = AutoStart.IsEnabled();
                    return;
                }
                start.Checked = enable;
                _settings.Save();
                if (_form != null) _form.SyncSettingsFromController();
            };
            menu.Items.Add(start);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { Exit(); });
            return menu;
        }

        private void UpdateTrayText(string currentVersion, string latestVersion)
        {
            try
            {
                string text = "VS Code 更新器";
                if (!string.IsNullOrEmpty(currentVersion)) text += "\n当前 " + currentVersion;
                if (!string.IsNullOrEmpty(latestVersion)) text += " · 最新 " + latestVersion;
                if (text.Length > 120) text = text.Substring(0, 117) + "…";
                _tray.Text = text;
            }
            catch
            {
            }
        }

        private void ShowBalloon(string title, string message)
        {
            try
            {
                _tray.BalloonTipTitle = title;
                _tray.BalloonTipText = message;
                _tray.BalloonTipIcon = ToolTipIcon.Info;
                _tray.ShowBalloonTip(4000);
            }
            catch
            {
            }
        }

        // ------------------------------------------------------------ 检查更新

        public async Task CheckAsync(bool manual)
        {
            if (_checking || _updating) return;
            _checking = true;
            try
            {
                VSCodeInfo info = ResolveTarget();
                if (info == null)
                {
                    if (manual)
                    {
                        ShowBalloon("还没有找到 VS Code", "打开界面选个目录：那里没有 VS Code 的话可以直接一键安装。");
                        ShowMain();
                    }
                    return;
                }

                string latest = await Task.Run(() => UpdateService.GetLatestVersionAsync(_settings.Channel, CancellationToken.None));
                _latestVersion = latest;
                UpdateTrayText(info.Version, latest);
                _settings.InstallPath = info.Dir;
                _settings.Save();

                if (!VersionUtil.IsNewer(latest, info.Version))
                {
                    if (manual) ShowBalloon("已是最新版本", "当前 " + info.Version + "，通道最新 " + latest + "。");
                    LogFile.Write(string.Format("检查：{0} 已是最新（{1}）", info.Dir, info.Version));
                    return;
                }

                LogFile.Write(string.Format("发现新版本：{0} → {1}（{2}）", info.Version, latest, info.Dir));

                if (string.Equals(latest, _settings.SkippedVersion, StringComparison.OrdinalIgnoreCase))
                {
                    if (manual) ShowBalloon("新版本 " + latest + " 已被跳过", "可以在主界面点「开始更新」手动更新。");
                    return;
                }

                if (!_settings.AutoUpdate)
                {
                    ShowBalloon("发现新版本 " + latest, "当前 " + info.Version + "。打开界面即可更新。");
                    if (_form != null) _form.SetLatestVersion(latest);
                    return;
                }

                ShowUpdatePrompt(info, latest);
            }
            catch (Exception ex)
            {
                LogFile.Write("检查更新失败：" + ex.Message);
                if (manual) ShowBalloon("检查更新失败", ex.Message);
            }
            finally
            {
                _checking = false;
                ApplyInterval();
            }
        }

        private VSCodeInfo ResolveTarget()
        {
            string error;
            VSCodeInfo info;
            if (!string.IsNullOrEmpty(_settings.InstallPath) &&
                VSCodeInfo.TryDetect(_settings.InstallPath, out info, out error))
            {
                return info;
            }
            VSCodeInfo found = VSCodeInfo.FindInstalled();
            if (found != null)
            {
                _settings.InstallPath = found.Dir;
                return found;
            }
            return null;
        }

        private void ShowUpdatePrompt(VSCodeInfo info, string latest)
        {
            // 主界面正开着：直接在上面提示，不再弹小窗打断
            if (_form != null && _form.Visible)
            {
                _form.SetLatestVersion(latest);
                _form.ShowUpdateAvailable(latest);
                return;
            }

            if (_popup != null && !_popup.IsDisposed)
            {
                _popup.BeginCountdown(15);
                return;
            }

            _popup = new NotificationForm(info, latest, _settings.AutoUpdate);
            _popup.FormClosed += delegate { _popup = null; };
            _popup.UpdateRequested += async delegate { await RunAutoUpdateAsync(info, latest); };
            _popup.SnoozeRequested += delegate
            {
                // 稍后 = 30 分钟后再看一眼，之后回到正常间隔
                _timer.Stop();
                _timer.Interval = 30 * 60 * 1000;
                _timer.Start();
            };
            _popup.SkipRequested += delegate
            {
                _settings.SkippedVersion = latest;
                _settings.Save();
                LogFile.Write("用户跳过版本 " + latest);
            };
            _popup.Show();
            ShowBalloon("发现 VS Code 新版本 " + latest, "15 秒后自动更新，可在弹窗里选择稍后。");
        }

        private async Task RunAutoUpdateAsync(VSCodeInfo info, string latest)
        {
            if (_updating) return;
            _updating = true;
            _updateCancel = new CancellationTokenSource();
            NotificationForm popup = _popup;
            try
            {
                if (popup != null) popup.EnterProgressMode("正在更新 VS Code " + latest);
                LogFile.Write(string.Format("开始自动更新：{0} → {1}", info.Version, latest));

                // 自动更新时优雅关闭 VS Code（不强制杀进程，避免丢数据）
                var running = ProcessUtil.FindRunningInstances(info.Dir);
                if (running.Count > 0)
                {
                    if (popup != null) popup.SetProgress(-1, "正在关闭 VS Code…");
                    LogFile.Write("自动更新：检测到 " + running.Count + " 个 VS Code 进程，先优雅关闭");
                    bool closed = await Task.Run(() => ProcessUtil.CloseInstances(running, 12000, false, null));
                    if (!closed)
                    {
                        throw new UpdateException("VS Code 仍在运行，自动更新已暂停。请手动关闭 VS Code 后，从托盘菜单「立即检查更新」重试。");
                    }
                }

                string writeError;
                if (!Util.TestWriteAccess(info.Dir, out writeError))
                {
                    throw new UpdateException("没有写入权限（安装在 Program Files 下时需要管理员权限）。请打开界面手动更新。");
                }

                var request = new UpdateRequest
                {
                    Target = info,
                    Channel = _settings.Channel,
                    Arch = string.IsNullOrEmpty(info.Arch) || info.Arch == "x86" ? _settings.Arch : info.Arch,
                    KeepBackup = _settings.KeepBackup,
                    LatestVersion = latest,
                    Settings = _settings
                };

                UpdateOutcome outcome = await UpdateRunner.RunAsync(request, new PopupSink(popup), _updateCancel.Token);

                LogFile.Write(string.Format("自动更新完成：{0} → {1}", outcome.FromVersion, outcome.ToVersion));
                string message = string.Format("已从 {0} 更新到 {1}，data 目录未改动。", outcome.FromVersion, outcome.ToVersion);
                if (popup != null) popup.ShowFinished(true, message);
                ShowBalloon("VS Code 已更新到 " + outcome.ToVersion, "用户数据与扩展已保留。");

                if (_settings.LaunchAfterUpdate && !string.IsNullOrEmpty(outcome.ExePath))
                {
                    Program.StartExe(outcome.ExePath);
                }
                if (_form != null) _form.RefreshFromOutside();
                _latestVersion = outcome.ToVersion;
                UpdateTrayText(outcome.ToVersion, outcome.ToVersion);
            }
            catch (OperationCanceledException)
            {
                if (popup != null) popup.ShowFinished(false, "更新已取消。");
            }
            catch (Exception ex)
            {
                LogFile.Write("自动更新失败：" + ex.Message);
                if (popup != null) popup.ShowFinished(false, ex.Message);
                ShowBalloon("自动更新失败", ex.Message);
            }
            finally
            {
                _updating = false;
                if (_updateCancel != null)
                {
                    _updateCancel.Dispose();
                    _updateCancel = null;
                }
            }
        }

        /// <summary>主界面点「开始更新」时复用同一条流水线。</summary>
        public async Task<UpdateOutcome> RunUpdateFromUiAsync(VSCodeInfo target, string channel, string arch,
            bool keepBackup, string latestVersion, IUpdateSink sink, CancellationToken token)
        {
            if (_updating) throw new UpdateException("已有更新任务正在进行。");
            _updating = true;
            try
            {
                var request = new UpdateRequest
                {
                    Target = target,
                    Channel = channel,
                    Arch = arch,
                    KeepBackup = keepBackup,
                    LatestVersion = latestVersion,
                    Settings = _settings
                };
                UpdateOutcome outcome = await UpdateRunner.RunAsync(request, sink, token);
                _latestVersion = outcome.ToVersion;
                UpdateTrayText(outcome.ToVersion, outcome.ToVersion);
                return outcome;
            }
            finally
            {
                _updating = false;
            }
        }

        public void SetLatestVersion(string latest)
        {
            _latestVersion = latest;
            UpdateTrayText(null, latest);
        }

        private sealed class PopupSink : IUpdateSink
        {
            private readonly NotificationForm _popup;

            public PopupSink(NotificationForm popup) { _popup = popup; }

            public void Log(string message, LogKind kind)
            {
                LogFile.Write(message);
                if (_popup != null && kind != LogKind.Detail) _popup.SetStatus(message);
            }

            public void Progress(int percent, string status)
            {
                if (_popup != null) _popup.SetProgress(percent, status);
            }
        }

        /// <summary>接收"第二个实例要求显示主界面"的广播消息。</summary>
        private sealed class HiddenMessageWindow : NativeWindow
        {
            public Action ShowRequested;

            public HiddenMessageWindow()
            {
                CreateHandle(new CreateParams { Caption = "VSCodeUpdater.Hidden", X = -2000, Y = -2000 });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == ShowMainMessage)
                {
                    if (ShowRequested != null) ShowRequested();
                    return;
                }
                base.WndProc(ref m);
            }
        }

        /// <summary>已有实例在运行时，通知它把主界面显示出来。</summary>
        public static void SignalExistingInstance()
        {
            try
            {
                PostMessage(new IntPtr(HwndBroadcast), ShowMainMessage, IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
            }
        }
    }
}
