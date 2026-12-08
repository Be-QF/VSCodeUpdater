using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VSCodeUpdater
{
    internal enum RunMode
    {
        Gui,
        Check,
        Auto,
        Install,
        Help
    }

    /// <summary>命令行参数。</summary>
    internal sealed class Options
    {
        public RunMode Mode = RunMode.Gui;
        public string Path;
        public string Zip;
        public string Channel;
        public string Arch;
        public bool KeepBackup;
        public bool NoLaunch;
        public bool Force;
        public bool Background;
        public bool Shortcut;
        public bool NoData;
        public string GopeedUrl;
        public string GopeedToken;
        public bool NoGopeed;
    }

    internal static class Program
    {
        private const int AttachParentProcess = -1;
        private const int StdOutputHandle = -11;
        private const int StdErrorHandle = -12;
        private const uint FileTypeDisk = 1;
        private const uint FileTypePipe = 3;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int stdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        private static Mutex _guiMutex;

        [STAThread]
        private static int Main(string[] args)
        {
            EnableModernTls();
            Options options = ParseArgs(args);

            if (options.Mode == RunMode.Help)
            {
                AttachToConsole();
                Console.WriteLine(HelpText());
                return 0;
            }

            if (options.Mode == RunMode.Gui)
            {
                bool createdNew;
                _guiMutex = new Mutex(true, @"Local\VSCodeUpdater.Gui", out createdNew);
                if (!createdNew)
                {
                    // 已经在后台跑着：通知它把主界面显示出来，然后自己退出
                    AppController.SignalExistingInstance();
                    return 0;
                }

                try
                {
                    SetProcessDPIAware();
                }
                catch
                {
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate (object sender, ThreadExceptionEventArgs e)
                {
                    MessageBox.Show("程序出现异常：\n\n" + e.Exception.Message, AppInfo.Name,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                };

                var settings = Settings.Load();
                if (!string.IsNullOrEmpty(options.Path)) settings.InstallPath = options.Path;
                ApplyDownloadOptions(options, settings);

                using (var controller = new AppController(settings))
                {
                    controller.Start(options.Background);
                    Application.Run();
                }
                return 0;
            }

            AttachToConsole();
            try
            {
                return RunCommandLine(options);
            }
            catch (Exception ex)
            {
                Console.WriteLine("错误：" + ex.Message);
                LogFile.Write("命令行模式异常：" + ex);
                return 1;
            }
        }

        private static void EnableModernTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }
        }

        private static Options ParseArgs(string[] args)
        {
            var options = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                string lower = arg.ToLowerInvariant();
                switch (lower)
                {
                    case "--check":
                    case "-c":
                        options.Mode = RunMode.Check;
                        break;
                    case "--auto":
                    case "--apply":
                    case "-u":
                        options.Mode = RunMode.Auto;
                        break;
                    case "--force":
                        options.Force = true;
                        break;
                    case "--keep-backup":
                        options.KeepBackup = true;
                        break;
                    case "--no-launch":
                        options.NoLaunch = true;
                        break;
                    case "--background":
                    case "--tray":
                    case "--minimized":
                        options.Background = true;
                        break;
                    case "--install":
                    case "-i":
                        options.Mode = RunMode.Install;
                        break;
                    case "--shortcut":
                        options.Shortcut = true;
                        break;
                    case "--no-data":
                        options.NoData = true;
                        break;
                    case "--gopeed":
                        options.GopeedUrl = NextValue(args, ref i);
                        break;
                    case "--gopeed-token":
                        options.GopeedToken = NextValue(args, ref i);
                        break;
                    case "--no-gopeed":
                        options.NoGopeed = true;
                        break;
                    case "--help":
                    case "-h":
                    case "/?":
                        options.Mode = RunMode.Help;
                        break;
                    case "--path":
                    case "-p":
                        options.Path = NextValue(args, ref i);
                        break;
                    case "--zip":
                        options.Zip = NextValue(args, ref i);
                        break;
                    case "--channel":
                        options.Channel = UpdateService.NormalizeChannel(NextValue(args, ref i));
                        break;
                    case "--arch":
                        options.Arch = string.Equals(NextValue(args, ref i), "arm64", StringComparison.OrdinalIgnoreCase)
                            ? "arm64"
                            : "x64";
                        break;
                    default:
                        if (!arg.StartsWith("-") && string.IsNullOrEmpty(options.Path)) options.Path = arg;
                        break;
                }
            }
            return options;
        }

        private static string NextValue(string[] args, ref int index)
        {
            if (index + 1 < args.Length)
            {
                index++;
                return args[index];
            }
            return null;
        }

        /// <summary>把 --gopeed / --gopeed-token / --no-gopeed 写到设置里并保存。</summary>
        private static void ApplyDownloadOptions(Options options, Settings settings)
        {
            if (options == null || settings == null) return;
            bool changed = false;
            if (options.NoGopeed && settings.GopeedEnabled)
            {
                settings.GopeedEnabled = false;
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(options.GopeedUrl))
            {
                settings.GopeedEnabled = true;
                settings.GopeedUrl = GopeedClient.NormalizeBaseUrl(options.GopeedUrl);
                changed = true;
            }
            if (!string.IsNullOrEmpty(options.GopeedToken))
            {
                settings.GopeedEnabled = true;
                settings.GopeedToken = options.GopeedToken;
                changed = true;
            }
            if (changed) settings.Save();
        }

        private static string HelpText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(AppInfo.Name + " v" + AppInfo.Version);
            sb.AppendLine("更新 VS Code 时保留 data 目录，只替换程序文件。");
            sb.AppendLine();
            sb.AppendLine("用法：");
            sb.AppendLine("  VSCodeUpdater.exe                                 打开界面（窗口关了还在托盘里继续监视）");
            sb.AppendLine("  VSCodeUpdater.exe --background                    直接后台运行，不显示界面");
            sb.AppendLine("  VSCodeUpdater.exe --check --path \"D:\\VSCode\"      仅检查是否有新版本");
            sb.AppendLine("  VSCodeUpdater.exe --auto  --path \"D:\\VSCode\"      静默更新（适合计划任务）");
            sb.AppendLine("  VSCodeUpdater.exe --install --path \"D:\\VSCode\"    全新安装（目录不存在会自动创建）");
            sb.AppendLine();
            sb.AppendLine("选项：");
            sb.AppendLine("  -p, --path <目录>        VS Code 安装目录（包含 Code.exe）");
            sb.AppendLine("      --background         启动后隐藏界面，只留托盘图标");
            sb.AppendLine("      --install            全新安装 VS Code 到 --path 指定的目录");
            sb.AppendLine("      --shortcut           安装时在桌面创建快捷方式");
            sb.AppendLine("      --no-data            安装时不创建 data 目录（默认创建，便携模式）");
            sb.AppendLine("      --zip <文件>         使用本地压缩包，跳过下载（离线安装/更新）");
            sb.AppendLine("      --gopeed <地址>      交给本机 Gopeed 下载，例如 http://127.0.0.1:9999");
            sb.AppendLine("      --gopeed-token <令牌> Gopeed 的 API 令牌（在 Gopeed 设置里配过才需要）");
            sb.AppendLine("      --no-gopeed          强制用内置下载");
            sb.AppendLine("      --channel <通道>     stable（默认）或 insider");
            sb.AppendLine("      --arch <架构>        x64（默认）或 arm64");
            sb.AppendLine("      --keep-backup        更新后保留旧版本备份目录");
            sb.AppendLine("      --no-launch          更新完成后不自动启动 VS Code");
            sb.AppendLine("      --force              即使已是最新版本也重新安装");
            sb.AppendLine("  -h, --help              显示本帮助");
            sb.AppendLine();
            sb.AppendLine("退出码：0 已是最新或安装成功 / 1 出错 / 2 有新版本或已完成更新");
            return sb.ToString();
        }

        /// <summary>
        /// 让命令行模式能输出文字：输出被重定向（文件/管道）时直接写继承的句柄，
        /// 否则附加到父进程的控制台；两者都不可用时静默丢弃（还有日志文件兜底）。
        /// 不调用 AllocConsole，避免计划任务里闪出黑色窗口。
        /// </summary>
        private static void AttachToConsole()
        {
            try
            {
                uint outputType = GetFileType(GetStdHandle(StdOutputHandle));
                if (outputType != FileTypeDisk && outputType != FileTypePipe)
                {
                    AttachConsole(AttachParentProcess);
                }

                Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
                Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
                try
                {
                    Console.OutputEncoding = new UTF8Encoding(false);
                }
                catch
                {
                }
            }
            catch
            {
            }
        }

        private static int RunCommandLine(Options options)
        {
            var settings = Settings.Load();
            ApplyDownloadOptions(options, settings);
            string path = !string.IsNullOrEmpty(options.Path) ? options.Path : settings.InstallPath;
            if (string.IsNullOrEmpty(path))
            {
                Console.WriteLine("错误：请用 --path 指定 VS Code 安装目录。");
                return 1;
            }

            if (options.Mode == RunMode.Install)
            {
                return RunInstall(options, path, settings);
            }

            VSCodeInfo info;
            string error;
            if (!VSCodeInfo.TryDetect(path, out info, out error))
            {
                Console.WriteLine("错误：" + error);
                if (options.Mode == RunMode.Auto)
                {
                    Console.WriteLine("提示：该目录还没有 VS Code，可以先用 --install 安装。");
                }
                return 1;
            }

            string channel = !string.IsNullOrEmpty(options.Channel)
                ? options.Channel
                : (VersionUtil.IsInsider(info.Version) ? "insider" : "stable");
            string arch = !string.IsNullOrEmpty(options.Arch)
                ? options.Arch
                : (!string.IsNullOrEmpty(info.Arch) && info.Arch != "x86" ? info.Arch : "x64");

            Console.WriteLine("目录      ：" + info.Dir);
            Console.WriteLine("当前版本  ：" + info.Version + (string.IsNullOrEmpty(info.Arch) ? "" : "  (" + info.Arch + ")"));

            if (options.Mode == RunMode.Check)
            {
                try
                {
                    string latest = UpdateService.GetLatestVersionAsync(channel, CancellationToken.None)
                        .GetAwaiter().GetResult();
                    Console.WriteLine("通道      ：" + channel);
                    Console.WriteLine("最新版本  ：" + latest);
                    bool newer = VersionUtil.IsNewer(latest, info.Version);
                    Console.WriteLine("状态      ：" + (newer ? "有新版本可用" : "已是最新版本"));
                    if (newer)
                    {
                        LogFile.Write(string.Format("检查：{0} 有新版本 {1}（当前 {2}）", info.Dir, latest, info.Version));
                        return 2;
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("错误      ：" + ex.Message);
                    LogFile.Write("检查更新失败：" + ex.Message);
                    return 1;
                }
            }

            // ---- --auto / --apply ----
            string zipPath = options.Zip;
            string targetVersion = null;
            if (string.IsNullOrEmpty(zipPath))
            {
                try
                {
                    targetVersion = UpdateService.GetLatestVersionAsync(channel, CancellationToken.None)
                        .GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("错误      ：" + ex.Message);
                    LogFile.Write("获取最新版本失败：" + ex.Message);
                    return 1;
                }
                Console.WriteLine("最新版本  ：" + targetVersion + "  (" + channel + ")");
                if (!VersionUtil.IsNewer(targetVersion, info.Version) && !options.Force)
                {
                    Console.WriteLine("状态      ：已是最新版本，无需更新");
                    return 0;
                }
            }

            if (ProcessUtil.HasRunningInstances(info.Dir))
            {
                Console.WriteLine("错误      ：VS Code 正在运行，请先关闭后再更新。");
                LogFile.Write("更新跳过：VS Code 正在运行 - " + info.Dir);
                return 1;
            }

            string workDir = Path.Combine(AppPaths.TempRoot, "cli-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try
            {
                Directory.CreateDirectory(workDir);
                string sourceDir;
                if (!string.IsNullOrEmpty(zipPath))
                {
                    if (!File.Exists(zipPath))
                    {
                        Console.WriteLine("错误      ：找不到压缩包 " + zipPath);
                        return 1;
                    }
                    Console.WriteLine("压缩包    ：" + zipPath);
                    sourceDir = UpdateService.ExtractArchive(zipPath, workDir, null);
                }
                else
                {
                    Console.WriteLine("开始下载…");
                    long lastPercent = -1;
                    var progress = new Progress<DownloadProgress>(p =>
                    {
                        if (p.Total <= 0) return;
                        long percent = (long)p.Percent;
                        if (percent == lastPercent) return;
                        lastPercent = percent;
                        Console.Write(string.Format("\r下载进度  ：{0,3}%  {1} / {2}   ", percent,
                            Util.FormatBytes(p.Received), Util.FormatBytes(p.Total)));
                    });
                    DownloadResult download = DownloadService
                        .DownloadAsync(settings, channel, arch, workDir, progress, CancellationToken.None,
                            delegate (string message, LogKind kind) { Console.WriteLine(message); })
                        .GetAwaiter().GetResult();
                    Console.WriteLine();
                    Console.WriteLine("下载完成  ：" + Util.FormatBytes(download.Size));
                    if (!string.IsNullOrEmpty(download.Sha256))
                    {
                        string actual;
                        if (!UpdateService.VerifySha256(download.FilePath, download.Sha256, out actual))
                        {
                            Console.WriteLine("错误      ：SHA256 校验失败，请重试。");
                            return 1;
                        }
                        Console.WriteLine("SHA256    ：校验通过");
                    }
                    sourceDir = UpdateService.ExtractArchive(download.FilePath, Path.Combine(workDir, "app"), null);
                }

                ApplyResult result = UpdateService.Apply(info.Dir, sourceDir, options.KeepBackup, Console.WriteLine);
                Console.WriteLine(string.Format("更新完成  ：{0} → {1}", info.Version, result.Version));
                if (result.BackupKept) Console.WriteLine("旧版本    ：" + result.BackupDir);
                LogFile.Write(string.Format("更新成功：{0} {1} → {2}", info.Dir, info.Version, result.Version));

                if (!options.NoLaunch && !string.IsNullOrEmpty(result.ExePath)) StartExe(result.ExePath);
                return 2;
            }
            catch (Exception ex)
            {
                Console.WriteLine("错误      ：" + ex.Message);
                LogFile.Write("更新失败：" + ex.Message);
                return 1;
            }
            finally
            {
                Util.TryDeleteDirectory(workDir);
            }
        }

        /// <summary>--install：全新安装。</summary>
        private static int RunInstall(Options options, string path, Settings settings)
        {
            string channel = string.IsNullOrEmpty(options.Channel) ? "stable" : options.Channel;
            string arch = string.IsNullOrEmpty(options.Arch) ? "x64" : options.Arch;
            string target;
            try { target = Path.GetFullPath(path.Trim().Trim('"')); }
            catch (Exception ex) { Console.WriteLine("错误：路径无效 - " + ex.Message); return 1; }

            Console.WriteLine("安装目录  ：" + target);
            Console.WriteLine("版本      ：" + channel + " / win32-" + arch);
            Console.WriteLine("data 目录 ：" + (options.NoData ? "不创建" : "创建（便携模式）"));
            Console.WriteLine("开始安装…");

            var request = new InstallRequest
            {
                TargetDir = target,
                Channel = channel,
                Arch = arch,
                CreateDataFolder = !options.NoData,
                CreateShortcut = options.Shortcut,
                ZipPath = options.Zip,
                Settings = settings
            };

            if (!string.IsNullOrEmpty(options.Zip))
            {
                if (!File.Exists(options.Zip))
                {
                    Console.WriteLine("错误      ：找不到压缩包 " + options.Zip);
                    return 1;
                }
                Console.WriteLine("本地安装包：" + options.Zip);
            }

            try
            {
                InstallOutcome outcome = InstallRunner.RunAsync(request, new ConsoleSink(), CancellationToken.None)
                    .GetAwaiter().GetResult();
                Console.WriteLine();
                Console.WriteLine(string.Format("安装完成  ：VS Code {0}，共 {1} 个文件", outcome.Version, outcome.FilesCopied));
                if (!string.IsNullOrEmpty(outcome.ShortcutPath))
                {
                    Console.WriteLine("快捷方式  ：" + outcome.ShortcutPath);
                }
                LogFile.Write(string.Format("安装成功：{0} {1}", target, outcome.Version));

                settings.InstallPath = target;
                settings.Save();

                if (!options.NoLaunch && !string.IsNullOrEmpty(outcome.ExePath)) StartExe(outcome.ExePath);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine();
                Console.WriteLine("错误      ：" + ex.Message);
                LogFile.Write("安装失败：" + ex);
                return 1;
            }
        }

        /// <summary>把安装进度打到控制台。</summary>
        private sealed class ConsoleSink : IUpdateSink
        {
            private int _lastPercent = -1;

            public void Log(string message, LogKind kind)
            {
                if (kind != LogKind.Detail) Console.WriteLine(message);
            }

            public void Progress(int percent, string status)
            {
                if (percent < 0)
                {
                    Console.WriteLine(status);
                    return;
                }
                if (percent == _lastPercent) return;
                _lastPercent = percent;
                Console.Write(string.Format("\r进度      ：{0,3}%   {1}      ", percent, status));
                if (percent >= 100) Console.WriteLine();
            }
        }

        public static void StartExe(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return;
                Process.Start(new ProcessStartInfo(exePath)
                {
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = true
                });
            }
            catch
            {
            }
        }
    }
}
