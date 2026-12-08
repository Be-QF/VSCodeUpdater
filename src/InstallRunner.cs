using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VSCodeUpdater
{
    internal sealed class InstallRequest
    {
        public string TargetDir;
        public string Channel = "stable";
        public string Arch = "x64";
        public bool CreateDataFolder = true;
        public bool CreateShortcut;

        /// <summary>给一个本地 zip 就跳过下载（离线/内网安装）。</summary>
        public string ZipPath;

        /// <summary>下载方式等设置（决定用内置下载还是 Gopeed）。</summary>
        public Settings Settings;
    }

    internal sealed class InstallOutcome
    {
        public string TargetDir;
        public string Version;
        public string ExePath;
        public int FilesCopied;
        public string ShortcutPath;
    }

    /// <summary>
    /// 全新安装：下载官方压缩包 → 校验 → 解压 → 写入目标目录 → 可选创建 data 目录 / 桌面快捷方式。
    /// 和升级共用同一套下载、解压、复制代码。
    /// </summary>
    internal static class InstallRunner
    {
        public static async Task<InstallOutcome> RunAsync(InstallRequest request, IUpdateSink sink, CancellationToken token)
        {
            if (request == null || string.IsNullOrEmpty(request.TargetDir))
            {
                throw new UpdateException("请先选择要安装到哪个目录。");
            }
            if (sink == null) sink = new NullSink();

            string targetDir = Path.GetFullPath(request.TargetDir);
            string latest = null;
            if (string.IsNullOrEmpty(request.ZipPath))
            {
                sink.Progress(-1, "正在获取最新版本…");
                latest = await Task.Run(() => UpdateService.GetLatestVersionAsync(request.Channel, token));
                sink.Log(string.Format("准备安装 VS Code {0}（{1} / win32-{2}）", latest, request.Channel, request.Arch),
                    LogKind.Ok);
            }
            else
            {
                sink.Log("使用本地安装包：" + request.ZipPath, LogKind.Ok);
            }
            sink.Log("安装目录：" + targetDir, LogKind.Info);

            string tempRoot = Path.Combine(AppPaths.TempRoot,
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-install-" + Guid.NewGuid().ToString("N").Substring(0, 4));
            try
            {
                Directory.CreateDirectory(tempRoot);

                string zipPath;
                if (string.IsNullOrEmpty(request.ZipPath))
                {
                    sink.Progress(-1, "正在下载 VS Code " + latest + "…");
                    var progress = new Progress<DownloadProgress>(p =>
                    {
                        if (p.Total > 0)
                        {
                            sink.Progress((int)Math.Round(p.Percent),
                                string.Format("正在下载… {0:0.0}%   {1} / {2}", p.Percent,
                                    Util.FormatBytes(p.Received), Util.FormatBytes(p.Total)));
                        }
                        else
                        {
                            sink.Progress(-1, "正在下载… " + Util.FormatBytes(p.Received));
                        }
                    });
                    DownloadResult download = await DownloadService.DownloadAsync(request.Settings, request.Channel,
                        request.Arch, tempRoot, progress, token,
                        delegate (string message, LogKind kind) { sink.Log(message, kind); });
                    sink.Log("下载完成：" + Util.FormatBytes(download.Size), LogKind.Ok);

                    if (!string.IsNullOrEmpty(download.Sha256))
                    {
                        string actual;
                        if (!UpdateService.VerifySha256(download.FilePath, download.Sha256, out actual))
                        {
                            throw new UpdateException("SHA256 校验失败，下载的安装包可能已损坏，请重试。");
                        }
                        sink.Log("SHA256 校验通过。", LogKind.Ok);
                    }
                    zipPath = download.FilePath;
                }
                else
                {
                    zipPath = request.ZipPath;
                }

                sink.Progress(-1, "正在解压安装包…");
                string sourceDir = await Task.Run(() =>
                    UpdateService.ExtractArchive(zipPath, Path.Combine(tempRoot, "app"),
                        delegate (string s) { sink.Log(s, LogKind.Detail); }));
                sink.Log("解压完成，开始写入安装目录…", LogKind.Info);
                token.ThrowIfCancellationRequested();

                sink.Progress(-1, "正在写入安装目录…");
                int files = await Task.Run(() =>
                    UpdateService.Install(targetDir, sourceDir, request.CreateDataFolder,
                        delegate (string s) { sink.Log(s, LogKind.Detail); }, token));

                string version = VSCodeInfo.ReadVersion(VSCodeInfo.FindPackageJson(targetDir));
                string exePath = null;
                foreach (string name in VSCodeInfo.ExeNames)
                {
                    if (File.Exists(Path.Combine(targetDir, name)))
                    {
                        exePath = Path.Combine(targetDir, name);
                        break;
                    }
                }
                if (exePath == null) throw new UpdateException("安装后没有找到 Code.exe，请检查目标目录权限。");

                var outcome = new InstallOutcome
                {
                    TargetDir = targetDir,
                    Version = version,
                    ExePath = exePath,
                    FilesCopied = files
                };

                if (request.CreateShortcut)
                {
                    string shortcutPath;
                    string error;
                    if (Shortcut.CreateDesktop(exePath, "Visual Studio Code", out shortcutPath, out error))
                    {
                        outcome.ShortcutPath = shortcutPath;
                        sink.Log("已创建桌面快捷方式：" + shortcutPath, LogKind.Ok);
                    }
                    else
                    {
                        sink.Log("创建桌面快捷方式失败：" + error, LogKind.Warn);
                    }
                }

                sink.Progress(100, "安装完成：" + version);
                return outcome;
            }
            finally
            {
                Util.TryDeleteDirectory(tempRoot);
            }
        }

        private sealed class NullSink : IUpdateSink
        {
            public void Log(string message, LogKind kind) { }
            public void Progress(int percent, string status) { }
        }
    }
}
