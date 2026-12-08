using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace VSCodeUpdater
{
    internal static class AppInfo
    {
        public const string Name = "VS Code 便携版更新器";
        public const string Version = "1.1.0";
        public const string BaseUrl = "https://update.code.visualstudio.com";
    }

    internal static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "VSCodeUpdater");
            }
        }

        public static string SettingsFile { get { return Path.Combine(DataDir, "settings.ini"); } }
        public static string LogFile { get { return Path.Combine(DataDir, "updater.log"); } }
        public static string TempRoot { get { return Path.Combine(Path.GetTempPath(), "VSCodeUpdater"); } }
    }

    /// <summary>保存在 %LOCALAPPDATA%\VSCodeUpdater\settings.ini 里的简单设置。</summary>
    internal sealed class Settings
    {
        public string InstallPath = "";
        public string Channel = "stable";
        public string Arch = "x64";
        public bool CheckOnStart = true;
        public bool KeepBackup = false;
        public bool LaunchAfterUpdate = true;
        public bool AutoUpdate = true;
        public int CheckIntervalMinutes = 120;
        public bool AutoStart = false;
        public bool HideToTray = true;
        public string SkippedVersion = "";
        public bool InstallCreateData = true;
        public bool InstallShortcut = true;

        // 下载方式：内置 HttpClient，或交给本机的 Gopeed
        public bool GopeedEnabled = false;
        public string GopeedUrl = "http://127.0.0.1:9999";
        public string GopeedToken = "";
        public bool GopeedFallback = true;

        public static Settings Load()
        {
            var settings = new Settings();
            try
            {
                if (!File.Exists(AppPaths.SettingsFile)) return settings;
                foreach (string raw in File.ReadAllLines(AppPaths.SettingsFile, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int split = line.IndexOf('=');
                    if (split <= 0) continue;
                    string key = line.Substring(0, split).Trim().ToLowerInvariant();
                    string value = line.Substring(split + 1).Trim();
                    switch (key)
                    {
                        case "path":
                            settings.InstallPath = value;
                            break;
                        case "channel":
                            settings.Channel = value.Equals("insider", StringComparison.OrdinalIgnoreCase) ? "insider" : "stable";
                            break;
                        case "arch":
                            settings.Arch = value.Equals("arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64";
                            break;
                        case "checkonstart":
                            settings.CheckOnStart = value != "0";
                            break;
                        case "keepbackup":
                            settings.KeepBackup = value == "1";
                            break;
                        case "launchafter":
                            settings.LaunchAfterUpdate = value != "0";
                            break;
                        case "autoupdate":
                            settings.AutoUpdate = value != "0";
                            break;
                        case "interval":
                            int minutes;
                            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes) && minutes >= 0)
                            {
                                settings.CheckIntervalMinutes = minutes;
                            }
                            break;
                        case "autostart":
                            settings.AutoStart = value == "1";
                            break;
                        case "hidetotray":
                            settings.HideToTray = value != "0";
                            break;
                        case "skipversion":
                            settings.SkippedVersion = value;
                            break;
                        case "installdata":
                            settings.InstallCreateData = value != "0";
                            break;
                        case "installshortcut":
                            settings.InstallShortcut = value != "0";
                            break;
                        case "gopeedenabled":
                            settings.GopeedEnabled = value == "1";
                            break;
                        case "gopeedurl":
                            if (!string.IsNullOrWhiteSpace(value)) settings.GopeedUrl = value.TrimEnd('/');
                            break;
                        case "gopeedtoken":
                            settings.GopeedToken = value;
                            break;
                        case "gopeedfallback":
                            settings.GopeedFallback = value != "0";
                            break;
                    }
                }
            }
            catch
            {
                // 设置损坏时使用默认值，不影响主流程
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                var sb = new StringBuilder();
                sb.AppendLine("# VS Code 更新器设置");
                sb.AppendLine("path=" + (InstallPath ?? ""));
                sb.AppendLine("channel=" + (Channel ?? "stable"));
                sb.AppendLine("arch=" + (Arch ?? "x64"));
                sb.AppendLine("checkonstart=" + (CheckOnStart ? "1" : "0"));
                sb.AppendLine("keepbackup=" + (KeepBackup ? "1" : "0"));
                sb.AppendLine("launchafter=" + (LaunchAfterUpdate ? "1" : "0"));
                sb.AppendLine("autoupdate=" + (AutoUpdate ? "1" : "0"));
                sb.AppendLine("interval=" + CheckIntervalMinutes);
                sb.AppendLine("autostart=" + (AutoStart ? "1" : "0"));
                sb.AppendLine("hidetotray=" + (HideToTray ? "1" : "0"));
                sb.AppendLine("skipversion=" + (SkippedVersion ?? ""));
                sb.AppendLine("installdata=" + (InstallCreateData ? "1" : "0"));
                sb.AppendLine("installshortcut=" + (InstallShortcut ? "1" : "0"));
                sb.AppendLine("gopeedenabled=" + (GopeedEnabled ? "1" : "0"));
                sb.AppendLine("gopeedurl=" + (string.IsNullOrWhiteSpace(GopeedUrl) ? "http://127.0.0.1:9999" : GopeedUrl));
                sb.AppendLine("gopeedtoken=" + (GopeedToken ?? ""));
                sb.AppendLine("gopeedfallback=" + (GopeedFallback ? "1" : "0"));
                File.WriteAllText(AppPaths.SettingsFile, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // 忽略：设置保存失败不影响更新
            }
        }
    }

    internal static class VersionUtil
    {
        public static int[] Parse(string version)
        {
            if (string.IsNullOrEmpty(version)) return new int[0];
            string text = version.Trim();
            int dash = text.IndexOf('-');
            if (dash >= 0) text = text.Substring(0, dash);
            string[] pieces = text.Split('.');
            var numbers = new List<int>();
            foreach (string piece in pieces)
            {
                int number;
                if (!int.TryParse(piece.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) number = 0;
                numbers.Add(number);
            }
            return numbers.ToArray();
        }

        /// <summary>返回 -1 / 0 / 1。预发布版本（xxx-insider）视为小于同号的正式版。</summary>
        public static int Compare(string left, string right)
        {
            int[] a = Parse(left);
            int[] b = Parse(right);
            int length = Math.Max(a.Length, b.Length);
            for (int i = 0; i < length; i++)
            {
                int x = i < a.Length ? a[i] : 0;
                int y = i < b.Length ? b[i] : 0;
                if (x != y) return x < y ? -1 : 1;
            }
            bool insiderA = IsInsider(left);
            bool insiderB = IsInsider(right);
            if (insiderA != insiderB) return insiderA ? -1 : 1;
            return 0;
        }

        public static bool IsInsider(string version)
        {
            return !string.IsNullOrEmpty(version) &&
                   version.IndexOf("insider", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsNewer(string candidate, string current)
        {
            return Compare(candidate, current) > 0;
        }
    }

    /// <summary>一个可用的 VS Code 安装目录。</summary>
    internal sealed class VSCodeInfo
    {
        public string Dir;
        public string ExePath;
        public string Version;
        public string Arch;

        public string ArchText { get { return string.IsNullOrEmpty(Arch) ? "未知" : Arch; } }

        public static readonly string[] ExeNames = { "Code.exe", "Code - Insiders.exe" };

        /// <summary>在常见安装位置找一个可用的 VS Code（找不到返回 null）。</summary>
        public static VSCodeInfo FindInstalled()
        {
            var candidates = new List<string>();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(local))
            {
                candidates.Add(Path.Combine(local, "Programs", "Microsoft VS Code"));
                candidates.Add(Path.Combine(local, "Programs", "Microsoft VS Code Insiders"));
            }
            if (!string.IsNullOrEmpty(programFiles))
            {
                candidates.Add(Path.Combine(programFiles, "Microsoft VS Code"));
                candidates.Add(Path.Combine(programFiles, "Microsoft VS Code Insiders"));
            }
            if (!string.IsNullOrEmpty(programFilesX86))
            {
                candidates.Add(Path.Combine(programFilesX86, "Microsoft VS Code"));
            }
            foreach (string candidate in candidates)
            {
                VSCodeInfo info;
                string error;
                if (TryDetect(candidate, out info, out error)) return info;
            }
            return null;
        }

        public static bool TryDetect(string input, out VSCodeInfo info, out string error)
        {
            info = null;
            error = null;
            if (string.IsNullOrWhiteSpace(input))
            {
                error = "请先选择 VS Code 安装目录。";
                return false;
            }

            string dir;
            try
            {
                string text = input.Trim().Trim('"');
                if (File.Exists(text))
                {
                    if (!Path.GetExtension(text).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        error = "请选择包含 Code.exe 的文件夹。";
                        return false;
                    }
                    dir = Path.GetDirectoryName(text);
                }
                else
                {
                    dir = text;
                }
                if (dir == null || !Directory.Exists(dir))
                {
                    error = "目录不存在：" + (dir ?? text);
                    return false;
                }
                dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            }
            catch (Exception ex)
            {
                error = "路径无效：" + ex.Message;
                return false;
            }

            string exe = null;
            foreach (string name in ExeNames)
            {
                string candidate = Path.Combine(dir, name);
                if (File.Exists(candidate))
                {
                    exe = candidate;
                    break;
                }
            }
            if (exe == null)
            {
                error = "该目录下没有找到 Code.exe，请确认选对了 VS Code 安装目录。";
                return false;
            }

            string packageJson = FindPackageJson(dir);
            string version = packageJson != null ? ReadVersion(packageJson) : null;
            if (string.IsNullOrEmpty(version))
            {
                error = "未找到 resources\\app\\package.json，无法识别 VS Code 版本。";
                return false;
            }

            info = new VSCodeInfo
            {
                Dir = dir,
                ExePath = exe,
                Version = version,
                Arch = PeArch.Detect(exe)
            };
            return true;
        }

        /// <summary>
        /// 找到 resources\app\package.json。新版官方压缩包会把运行时放在
        /// 以 commit 命名的子目录里（例如 Code.exe 同级有 661626d0e7\），
        /// 所以根目录找不到时就往下一层找。
        /// </summary>
        public static string FindPackageJson(string rootDir)
        {
            if (string.IsNullOrEmpty(rootDir)) return null;
            string direct = Path.Combine(rootDir, "resources", "app", "package.json");
            if (File.Exists(direct)) return direct;
            try
            {
                foreach (string sub in Directory.GetDirectories(rootDir))
                {
                    string nested = Path.Combine(sub, "resources", "app", "package.json");
                    if (File.Exists(nested)) return nested;
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>从 package.json 中读取第一个 version 字段。</summary>
        public static string ReadVersion(string packageJsonPath)
        {
            try
            {
                if (!File.Exists(packageJsonPath)) return null;
                string text = File.ReadAllText(packageJsonPath, Encoding.UTF8);
                Match match = Regex.Match(text, "\"version\"\\s*:\\s*\"([^\"]+)\"");
                return match.Success ? match.Groups[1].Value : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>通过 PE 头判断 exe 的目标架构。</summary>
    internal static class PeArch
    {
        public static string Detect(string exePath)
        {
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return "";
                using (var stream = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length < 0x40) return "";
                    stream.Position = 0x3C;
                    int peOffset = reader.ReadInt32();
                    if (peOffset <= 0 || peOffset > stream.Length - 6) return "";
                    stream.Position = peOffset;
                    if (reader.ReadUInt32() != 0x00004550) return "";
                    ushort machine = reader.ReadUInt16();
                    switch (machine)
                    {
                        case 0x8664:
                            return "x64";
                        case 0xAA64:
                            return "arm64";
                        case 0x014C:
                            return "x86";
                        default:
                            return "";
                    }
                }
            }
            catch
            {
                return "";
            }
        }
    }

    internal sealed class UpdateException : Exception
    {
        public UpdateException(string message) : base(message) { }
    }

    internal struct DownloadProgress
    {
        public long Received;
        public long Total;

        public double Percent
        {
            get { return Total > 0 ? Math.Min(100.0, Received * 100.0 / Total) : 0; }
        }
    }

    internal sealed class DownloadResult
    {
        public string FilePath;
        public string Version;
        public string Sha256;
        public long Size;
        public string Url;
    }

    internal sealed class ApplyResult
    {
        public string Version;
        public string ExePath;
        public string BackupDir;
        public bool BackupKept;
        public int FilesCopied;
    }

    internal static class UpdateService
    {
        public static HttpClient CreateClient(TimeSpan timeout)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler);
            client.Timeout = timeout;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("VSCodeUpdater/" + AppInfo.Version + " (Windows)");
            return client;
        }

        /// <summary>查询通道里的最新版本号（stable / insider）。</summary>
        public static async Task<string> GetLatestVersionAsync(string channel, CancellationToken token)
        {
            string quality = NormalizeChannel(channel);
            string url = AppInfo.BaseUrl + "/api/releases/" + quality;
            try
            {
                using (var client = CreateClient(TimeSpan.FromSeconds(30)))
                using (var response = await client.GetAsync(url, token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new UpdateException(string.Format("更新服务器返回 HTTP {0}，请稍后再试。", (int)response.StatusCode));
                    }
                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    MatchCollection matches = Regex.Matches(json, "\"([^\"]+)\"");
                    if (matches.Count == 0) throw new UpdateException("更新服务器返回了无法解析的数据。");
                    return matches[0].Groups[1].Value;
                }
            }
            catch (UpdateException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new UpdateException("无法获取最新版本：" + DescribeNetworkError(ex));
            }
        }

        /// <summary>下载官方 Windows 绿色压缩包，返回 zip 路径与版本号。</summary>
        public static async Task<DownloadResult> DownloadAsync(string channel, string arch, string workDir,
            IProgress<DownloadProgress> progress, CancellationToken token)
        {
            string platform = "win32-" + (string.Equals(arch, "arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64") + "-archive";
            string url = string.Format("{0}/latest/{1}/{2}", AppInfo.BaseUrl, platform, NormalizeChannel(channel));
            Directory.CreateDirectory(workDir);
            string zipPath = Path.Combine(workDir, "vscode-" + platform + ".zip");

            using (var client = CreateClient(Timeout.InfiniteTimeSpan))
            {
                HttpResponseMessage response = null;
                try
                {
                    response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new UpdateException(string.Format("下载失败：HTTP {0} {1}", (int)response.StatusCode, response.ReasonPhrase));
                    }

                    long total = response.Content.Headers.ContentLength.HasValue
                        ? response.Content.Headers.ContentLength.Value
                        : -1;
                    string sha = FirstHeader(response, "X-SHA256");
                    string finalUrl = response.RequestMessage != null && response.RequestMessage.RequestUri != null
                        ? response.RequestMessage.RequestUri.ToString()
                        : url;
                    string version = ParseVersionFromUrl(finalUrl);

                    long received = 0;
                    int lastReport = Environment.TickCount;
                    using (Stream input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
                    {
                        var buffer = new byte[128 * 1024];
                        while (true)
                        {
                            token.ThrowIfCancellationRequested();
                            int read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                            if (read <= 0) break;
                            await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                            received += read;
                            if (progress != null && Environment.TickCount - lastReport > 80)
                            {
                                lastReport = Environment.TickCount;
                                progress.Report(new DownloadProgress { Received = received, Total = total });
                            }
                        }
                    }
                    if (progress != null) progress.Report(new DownloadProgress { Received = received, Total = total > 0 ? total : received });
                    if (received < 1024) throw new UpdateException("下载失败：服务器返回的文件不完整。");

                    return new DownloadResult
                    {
                        FilePath = zipPath,
                        Version = version,
                        Sha256 = sha,
                        Size = new FileInfo(zipPath).Length,
                        Url = finalUrl
                    };
                }
                catch (UpdateException)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new UpdateException("下载失败：" + DescribeNetworkError(ex));
                }
                finally
                {
                    if (response != null) response.Dispose();
                }
            }
        }

        public static async Task<DownloadResult> DownloadAsync(string channel, string arch, string workDir,
            IProgress<DownloadProgress> progress)
        {
            return await DownloadAsync(channel, arch, workDir, progress, CancellationToken.None).ConfigureAwait(false);
        }

        /// <summary>解压到临时目录，返回真正的程序根目录（含 Code.exe 的那一层）。</summary>
        public static string ExtractArchive(string zipPath, string destDir, Action<string> log)
        {
            if (Directory.Exists(destDir))
            {
                try { Directory.Delete(destDir, true); }
                catch (Exception ex) { throw new UpdateException("无法清理临时目录：" + ex.Message); }
            }
            Directory.CreateDirectory(destDir);
            try
            {
                ZipFile.ExtractToDirectory(zipPath, destDir);
            }
            catch (Exception ex)
            {
                throw new UpdateException("解压失败（安装包可能不完整）：" + ex.Message);
            }

            string root = FindAppRoot(destDir);
            if (root == null) throw new UpdateException("压缩包结构异常：解压后没有找到 Code.exe。");
            if (log != null && !string.Equals(root, destDir, StringComparison.OrdinalIgnoreCase))
            {
                log("安装包内层目录：" + Path.GetFileName(root));
            }
            return root;
        }

        private static string FindAppRoot(string dir)
        {
            if (HasExe(dir)) return dir;
            string[] subDirs;
            try { subDirs = Directory.GetDirectories(dir); }
            catch { return null; }
            if (subDirs.Length == 1 && HasExe(subDirs[0])) return subDirs[0];
            foreach (string sub in subDirs)
            {
                if (HasExe(sub)) return sub;
            }
            return null;
        }

        private static bool HasExe(string dir)
        {
            foreach (string name in VSCodeInfo.ExeNames)
            {
                if (File.Exists(Path.Combine(dir, name))) return true;
            }
            return false;
        }

        /// <summary>
        /// 核心步骤：把 sourceDir 中的程序文件写入 targetDir，
        /// 唯一的例外是 data 目录——它会被原样保留。
        /// 旧文件先移动到同级备份目录，失败时自动回滚。
        /// </summary>
        public static ApplyResult Apply(string targetDir, string sourceDir, bool keepBackup, Action<string> log,
            CancellationToken token)
        {
            Action<string> write = log ?? delegate { };
            targetDir = Path.GetFullPath(targetDir).TrimEnd('\\', '/');
            sourceDir = Path.GetFullPath(sourceDir).TrimEnd('\\', '/');
            if (!Directory.Exists(targetDir)) throw new UpdateException("目标目录不存在：" + targetDir);
            if (!Directory.Exists(sourceDir)) throw new UpdateException("解压目录不存在：" + sourceDir);

            string newVersion = VSCodeInfo.ReadVersion(VSCodeInfo.FindPackageJson(sourceDir));
            string sourceExeName = null;
            foreach (string name in VSCodeInfo.ExeNames)
            {
                if (File.Exists(Path.Combine(sourceDir, name)))
                {
                    sourceExeName = name;
                    break;
                }
            }
            if (sourceExeName == null) throw new UpdateException("新版本文件中缺少 Code.exe。");

            // 备份目录用“被替换掉的版本号”命名，便于识别
            string currentVersion = VSCodeInfo.ReadVersion(VSCodeInfo.FindPackageJson(targetDir));
            string backupVersion = string.IsNullOrEmpty(currentVersion) ? newVersion : currentVersion;
            string backupDir = MakeBackupPath(targetDir, backupVersion, out bool backupInside);
            var moved = new List<string>();
            var result = new ApplyResult { Version = newVersion, BackupDir = backupDir };
            bool success = false;

            try
            {
                if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true);
                Directory.CreateDirectory(backupDir);
                write("旧文件备份位置：" + backupDir);

                foreach (string entry in Directory.GetFileSystemEntries(targetDir))
                {
                    token.ThrowIfCancellationRequested();
                    string name = Path.GetFileName(entry);
                    if (string.Equals(name, "data", StringComparison.OrdinalIgnoreCase))
                    {
                        write("保留 data 目录（用户数据与扩展）");
                        continue;
                    }
                    if (backupInside && string.Equals(Path.GetFullPath(entry), backupDir, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string destination = Path.Combine(backupDir, name);
                    if (Directory.Exists(entry)) Directory.Move(entry, destination);
                    else File.Move(entry, destination);
                    moved.Add(name);
                }
                write(string.Format("已移走 {0} 个旧项目，开始写入新版本…", moved.Count));

                int files = 0;
                CopyTopLevel(sourceDir, targetDir, ref files, token);
                result.FilesCopied = files;

                if (!File.Exists(Path.Combine(targetDir, sourceExeName)))
                {
                    throw new UpdateException("写入后校验失败：目标目录缺少 " + sourceExeName + "。");
                }
                string installed = VSCodeInfo.ReadVersion(VSCodeInfo.FindPackageJson(targetDir));
                if (!string.IsNullOrEmpty(newVersion) &&
                    !string.Equals(installed, newVersion, StringComparison.OrdinalIgnoreCase))
                {
                    throw new UpdateException(string.Format("写入后校验失败：目标版本为 {0}，期望 {1}。",
                        string.IsNullOrEmpty(installed) ? "未知" : installed, newVersion));
                }

                result.ExePath = Path.Combine(targetDir, sourceExeName);
                success = true;
                write(string.Format("新版本文件写入完成，共 {0} 个文件。", files));
            }
            catch (Exception ex)
            {
                write("更新中断：" + ex.Message);
                Rollback(targetDir, backupDir, moved, backupInside, write);
                throw;
            }

            if (success)
            {
                if (keepBackup)
                {
                    result.BackupKept = true;
                    write("已保留旧版本备份：" + backupDir);
                }
                else
                {
                    DeleteDirectoryQuiet(backupDir, write);
                }
            }
            return result;
        }

        public static ApplyResult Apply(string targetDir, string sourceDir, bool keepBackup, Action<string> log)
        {
            return Apply(targetDir, sourceDir, keepBackup, log, CancellationToken.None);
        }

        /// <summary>
        /// 全新安装：把解压出来的程序文件写进目标目录（目录不存在就创建）。
        /// data 目录只会在缺失时新建，绝不会覆盖已有内容；目标里已有 VS Code 时退化为升级。
        /// </summary>
        public static int Install(string targetDir, string sourceDir, bool createDataFolder, Action<string> log,
            CancellationToken token)
        {
            Action<string> write = log ?? delegate { };
            targetDir = Path.GetFullPath(targetDir).TrimEnd('\\', '/');
            sourceDir = Path.GetFullPath(sourceDir).TrimEnd('\\', '/');
            if (!Directory.Exists(sourceDir)) throw new UpdateException("解压目录不存在：" + sourceDir);

            if (HasExe(targetDir))
            {
                write("目标目录里已经有 VS Code，按更新方式替换程序文件");
                ApplyResult result = Apply(targetDir, sourceDir, false, write, token);
                return result.FilesCopied;
            }

            Directory.CreateDirectory(targetDir);
            write("安装目录：" + targetDir);
            int files = 0;
            CopyTopLevel(sourceDir, targetDir, ref files, token);
            write(string.Format("已写入 {0} 个文件", files));

            string exeName = null;
            foreach (string name in VSCodeInfo.ExeNames)
            {
                if (File.Exists(Path.Combine(targetDir, name)))
                {
                    exeName = name;
                    break;
                }
            }
            if (exeName == null) throw new UpdateException("安装后校验失败：目标目录缺少 Code.exe。");
            string version = VSCodeInfo.ReadVersion(VSCodeInfo.FindPackageJson(targetDir));
            if (string.IsNullOrEmpty(version)) throw new UpdateException("安装后校验失败：读不到 package.json 里的版本号。");

            if (createDataFolder && !Directory.Exists(Path.Combine(targetDir, "data")))
            {
                Directory.CreateDirectory(Path.Combine(targetDir, "data"));
                write("已创建 data 目录（便携模式）");
            }
            write("安装完成：" + version);
            return files;
        }

        public static int Install(string targetDir, string sourceDir, bool createDataFolder, Action<string> log)
        {
            return Install(targetDir, sourceDir, createDataFolder, log, CancellationToken.None);
        }

        private static string MakeBackupPath(string targetDir, string version, out bool insideTarget)
        {
            insideTarget = false;
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string suffix = ".backup-" + (string.IsNullOrEmpty(version) ? "unknown" : version) + "-" + stamp;
            DirectoryInfo parent = null;
            try { parent = Directory.GetParent(targetDir); }
            catch { parent = null; }

            if (parent != null)
            {
                string sibling = Path.Combine(parent.FullName, Path.GetFileName(targetDir) + suffix);
                try
                {
                    Directory.CreateDirectory(sibling);
                    Directory.Delete(sibling, true);
                    insideTarget = false;
                    return sibling;
                }
                catch
                {
                    // 同级目录不可写时退回到目标目录内部
                }
            }
            insideTarget = true;
            return Path.Combine(targetDir, ".updater-backup-" + stamp);
        }

        /// <summary>复制新版本文件的顶层内容；data 即使出现在压缩包里也不会覆盖本地数据。</summary>
        private static void CopyTopLevel(string source, string target, ref int files, CancellationToken token)
        {
            string sourcePath = LongPath(source);
            string targetPath = LongPath(target);
            PrepareDirectory(targetPath);
            foreach (string file in Directory.GetFiles(sourcePath))
            {
                token.ThrowIfCancellationRequested();
                if (IsDataName(file)) continue;
                CopyFile(file, Path.Combine(targetPath, Path.GetFileName(file)));
                files++;
            }
            foreach (string dir in Directory.GetDirectories(sourcePath))
            {
                token.ThrowIfCancellationRequested();
                if (IsDataName(dir)) continue;
                CopyDirectory(dir, Path.Combine(targetPath, Path.GetFileName(dir)), ref files, token);
            }
        }

        private static void CopyDirectory(string source, string target, ref int files, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string sourcePath = LongPath(source);
            string targetPath = LongPath(target);
            PrepareDirectory(targetPath);
            foreach (string file in Directory.GetFiles(sourcePath))
            {
                token.ThrowIfCancellationRequested();
                CopyFile(file, Path.Combine(targetPath, Path.GetFileName(file)));
                files++;
            }
            foreach (string dir in Directory.GetDirectories(sourcePath))
            {
                token.ThrowIfCancellationRequested();
                CopyDirectory(dir, Path.Combine(targetPath, Path.GetFileName(dir)), ref files, token);
            }
        }

        private static bool IsDataName(string path)
        {
            return string.Equals(Path.GetFileName(path), "data", StringComparison.OrdinalIgnoreCase);
        }

        private static void PrepareDirectory(string path)
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
            Directory.CreateDirectory(path);
        }

        /// <summary>
        /// 复制单个文件。360/火绒这类安全软件偶尔会短暂锁定新写入的文件，
        /// 所以遇到权限/占用错误时清理只读属性并逐渐延长间隔重试。
        /// </summary>
        private static void CopyFile(string source, string destination)
        {
            string src = LongPath(source);
            string dst = LongPath(destination);
            if (Directory.Exists(dst))
            {
                Directory.Delete(dst, true);
            }

            int[] delays = { 200, 400, 800, 1500, 2500 };
            Exception last = null;
            Exception first = null;
            for (int attempt = 0; attempt <= delays.Length; attempt++)
            {
                try
                {
                    if (File.Exists(dst)) ClearReadOnly(dst);
                    File.Copy(src, dst, true);
                    return;
                }
                catch (ArgumentException ex)
                {
                    throw new UpdateException(string.Format("复制文件失败：{0}\n→ {1}\n{2}", source, destination, ex.Message));
                }
                catch (Exception ex)
                {
                    if (!(ex is UnauthorizedAccessException) && !(ex is IOException)) throw;
                    if (first == null) first = ex;
                    last = ex;
                }
                if (attempt == delays.Length) break;
                Thread.Sleep(delays[attempt]);
                try
                {
                    if (File.Exists(dst))
                    {
                        ClearReadOnly(dst);
                        File.Delete(dst);
                    }
                }
                catch
                {
                }
            }
            WriteCopyDiagnostics(source, destination, first, last);
            throw new UpdateException(string.Format(
                "写入文件失败：{0}\n{1}\n\n如果反复出现，可能是杀毒软件（360、火绒等）拦截了写入，请把该目录加入白名单或暂时关闭防护后重试。",
                destination, last == null ? "未知错误" : last.Message));
        }

        private static void WriteCopyDiagnostics(string source, string destination, Exception first, Exception last)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("---- " + DateTime.Now.ToString("HH:mm:ss") + " ----");
                sb.AppendLine("source=" + source);
                sb.AppendLine("dest=" + destination);
                sb.AppendLine("src exists=" + File.Exists(source) +
                              (File.Exists(source) ? " len=" + new FileInfo(source).Length : ""));
                sb.AppendLine("dst file exists=" + File.Exists(destination) + " dst dir exists=" + Directory.Exists(destination));
                sb.AppendLine("dst parent exists=" + Directory.Exists(Path.GetDirectoryName(destination)));
                if (File.Exists(destination))
                {
                    sb.AppendLine("dst attrs=" + File.GetAttributes(destination));
                }
                sb.AppendLine("first=" + Describe(first));
                sb.AppendLine("last=" + Describe(last));
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "updater-copy-diag.txt"), sb.ToString());
            }
            catch
            {
            }
        }

        private static string Describe(Exception ex)
        {
            if (ex == null) return "null";
            return ex.GetType().FullName + " hr=0x" + ex.HResult.ToString("X8") + " " + ex.Message;
        }

        private static void ClearReadOnly(string path)
        {
            try
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != FileAttributes.Normal)
                {
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }
            }
            catch
            {
            }
        }

        /// <summary>超长路径加上 \\?\ 前缀，避免 260 字符限制（新版安装包里有 140+ 字符的深层路径）。</summary>
        private static string LongPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            try
            {
                if (!Path.IsPathRooted(path)) path = Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
            if (path.Length < 240) return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        private static void Rollback(string targetDir, string backupDir, List<string> moved, bool backupInside,
            Action<string> log)
        {
            try
            {
                log("正在回滚到更新前的状态…");
                foreach (string entry in Directory.GetFileSystemEntries(targetDir))
                {
                    string name = Path.GetFileName(entry);
                    if (string.Equals(name, "data", StringComparison.OrdinalIgnoreCase)) continue;
                    if (backupInside && string.Equals(Path.GetFullPath(entry), backupDir, StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if (Directory.Exists(entry)) Directory.Delete(entry, true);
                        else File.Delete(entry);
                    }
                    catch (Exception ex)
                    {
                        log("回滚：无法删除 " + name + "（" + ex.Message + "）");
                    }
                }
                foreach (string name in moved)
                {
                    string source = Path.Combine(backupDir, name);
                    string destination = Path.Combine(targetDir, name);
                    try
                    {
                        if (Directory.Exists(source)) Directory.Move(source, destination);
                        else if (File.Exists(source)) File.Move(source, destination);
                    }
                    catch (Exception ex)
                    {
                        log("回滚：无法恢复 " + name + "（" + ex.Message + "）");
                    }
                }
                try
                {
                    if (Directory.Exists(backupDir) && Directory.GetFileSystemEntries(backupDir).Length == 0)
                    {
                        Directory.Delete(backupDir);
                    }
                }
                catch
                {
                }
                log("回滚完成，原有文件已恢复。");
            }
            catch (Exception ex)
            {
                log("回滚过程中出现问题：" + ex.Message);
            }
        }

        private static void DeleteDirectoryQuiet(string dir, Action<string> log)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    Directory.Delete(dir, true);
                    return;
                }
                catch
                {
                    Thread.Sleep(400);
                }
            }
            if (Directory.Exists(dir))
            {
                log("提示：旧版本备份没能删除（可能被杀毒软件占用），可稍后手动删除：" + dir);
            }
        }

        public static bool VerifySha256(string filePath, string expected, out string actual)
        {
            actual = ComputeSha256(filePath);
            return !string.IsNullOrEmpty(expected) && string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        }

        public static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(stream);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static string FirstHeader(HttpResponseMessage response, string name)
        {
            try
            {
                IEnumerable<string> values;
                if (response.Headers.TryGetValues(name, out values))
                {
                    string value = values.FirstOrDefault();
                    if (!string.IsNullOrEmpty(value)) return value;
                }
            }
            catch
            {
            }
            return null;
        }

        private static string ParseVersionFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            Match match = Regex.Match(url, @"VSCode-[^/]*?-(\d+\.\d+\.\d+(?:-insider)?)\.zip",
                RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }

        public static string NormalizeChannel(string channel)
        {
            return string.Equals(channel, "insider", StringComparison.OrdinalIgnoreCase) ? "insider" : "stable";
        }

        private static string DescribeNetworkError(Exception ex)
        {
            if (ex == null) return "未知错误";
            string message = ex.Message;
            Exception inner = ex.InnerException;
            while (inner != null)
            {
                message = inner.Message;
                inner = inner.InnerException;
            }
            if (ex is HttpRequestException || ex is WebException)
            {
                return "无法连接到 update.code.visualstudio.com（" + message + "）。请检查网络或代理设置。";
            }
            return message;
        }
    }

    internal static class ProcessUtil
    {
        /// <summary>找出从指定目录启动的 VS Code 进程（主进程 + 渲染进程）。</summary>
        public static List<Process> FindRunningInstances(string installDir)
        {
            var list = new List<Process>();
            string prefix;
            try { prefix = Path.GetFullPath(installDir).TrimEnd('\\') + "\\"; }
            catch { return list; }

            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return list; }

            foreach (Process process in all)
            {
                bool keep = false;
                try
                {
                    if (process.ProcessName.StartsWith("Code", StringComparison.OrdinalIgnoreCase))
                    {
                        string exe = null;
                        try
                        {
                            if (process.MainModule != null) exe = process.MainModule.FileName;
                        }
                        catch
                        {
                            exe = null;
                        }
                        if (exe != null && exe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) keep = true;
                    }
                }
                catch
                {
                }

                if (keep)
                {
                    list.Add(process);
                }
                else
                {
                    try { process.Dispose(); } catch { }
                }
            }
            return list;
        }

        public static bool HasRunningInstances(string installDir)
        {
            List<Process> processes = FindRunningInstances(installDir);
            bool any = processes.Count > 0;
            foreach (Process process in processes)
            {
                try { process.Dispose(); } catch { }
            }
            return any;
        }

        public static bool CloseInstances(List<Process> processes, int timeoutMs, bool forceKill, Action<string> log)
        {
            if (processes == null || processes.Count == 0) return true;

            foreach (Process process in processes)
            {
                try
                {
                    if (!process.HasExited && process.MainWindowHandle != IntPtr.Zero) process.CloseMainWindow();
                }
                catch
                {
                }
            }

            int waited = 0;
            while (waited < timeoutMs)
            {
                if (AllExited(processes)) return true;
                Thread.Sleep(200);
                waited += 200;
            }

            if (forceKill)
            {
                if (log != null) log("VS Code 未在时限内退出，正在强制结束进程…");
                foreach (Process process in processes)
                {
                    try
                    {
                        if (!process.HasExited) process.Kill();
                    }
                    catch
                    {
                    }
                }
                for (int i = 0; i < 15; i++)
                {
                    if (AllExited(processes)) break;
                    Thread.Sleep(200);
                }
            }
            return AllExited(processes);
        }

        private static bool AllExited(List<Process> processes)
        {
            foreach (Process process in processes)
            {
                try
                {
                    if (!process.HasExited) return false;
                }
                catch
                {
                }
            }
            return true;
        }
    }

    internal static class Util
    {
        public static string FormatBytes(long bytes)
        {
            if (bytes < 0) return "未知";
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }
            return unit == 0 ? string.Format("{0:0} {1}", value, units[unit]) : string.Format("{0:0.0} {1}", value, units[unit]);
        }

        public static bool TestWriteAccess(string dir, out string error)
        {
            error = null;
            string probe = Path.Combine(dir, ".updater-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static long FreeSpace(string dir)
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(dir));
                if (string.IsNullOrEmpty(root)) return -1;
                return new DriveInfo(root).AvailableFreeSpace;
            }
            catch
            {
                return -1;
            }
        }

        public static void TryDeleteDirectory(string dir)
        {
            // 调试时设 VSCodeUpdater_KEEP_TEMP=1 可以保留临时目录，方便排查
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VSCodeUpdater_KEEP_TEMP"))) return;
            try
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch
            {
            }
        }
    }

    /// <summary>开机自启（写 HKCU\...\Run，不需要管理员权限）。</summary>
    internal static class AutoStart
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "VSCodeUpdater";

        public static string ExpectedCommand
        {
            get { return "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --background"; }
        }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    return key.GetValue(ValueName) != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool Set(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return false;
                    if (enabled) key.SetValue(ValueName, ExpectedCommand);
                    else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>启动时校正注册表：开关打开就补上，关掉就删掉（比如程序被移动过）。</summary>
        public static void Sync(bool enabled)
        {
            if (enabled)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                    {
                        object current = key == null ? null : key.GetValue(ValueName);
                        if (current == null || !string.Equals(current.ToString(), ExpectedCommand, StringComparison.OrdinalIgnoreCase))
                        {
                            Set(true);
                        }
                    }
                }
                catch
                {
                    Set(true);
                }
            }
            else if (IsEnabled())
            {
                Set(false);
            }
        }
    }

    /// <summary>桌面快捷方式（用 WScript.Shell 的 COM 接口，反射调用，不引入额外引用）。</summary>
    internal static class Shortcut
    {
        public static bool CreateDesktop(string exePath, string description, out string shortcutPath, out string error)
        {
            shortcutPath = null;
            error = null;
            try
            {
                if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                {
                    error = "找不到 " + exePath;
                    return false;
                }
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrEmpty(desktop))
                {
                    error = "找不到桌面目录";
                    return false;
                }

                string name = "Visual Studio Code";
                if (exePath.IndexOf("Insiders", StringComparison.OrdinalIgnoreCase) >= 0) name += " Insiders";
                string linkPath = Path.Combine(desktop, name + ".lnk");

                object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                object link = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { linkPath });
                Type linkType = link.GetType();
                linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { exePath });
                linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link,
                    new object[] { Path.GetDirectoryName(exePath) });
                linkType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { exePath + ",0" });
                linkType.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { description });
                linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);

                shortcutPath = linkPath;
                return File.Exists(linkPath);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    /// <summary>命令行/静默模式使用的日志文件（GUI 模式一般不写）。</summary>
    internal static class LogFile
    {
        private static readonly object Gate = new object();

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    string path = AppPaths.LogFile;
                    if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                    {
                        string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                        int keep = Math.Max(200, lines.Length / 2);
                        File.WriteAllLines(path, lines.Skip(lines.Length - keep), Encoding.UTF8);
                    }
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message +
                        Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
            }
        }
    }
}
