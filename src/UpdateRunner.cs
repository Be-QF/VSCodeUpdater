using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VSCodeUpdater
{
    /// <summary>更新过程中的日志/进度输出口，界面和后台弹窗各自实现。</summary>
    internal interface IUpdateSink
    {
        void Log(string message, LogKind kind);

        /// <summary>percent 为 -1 表示"进行中但无法给出百分比"（解压、关闭 VS Code 等）。</summary>
        void Progress(int percent, string status);
    }

    internal sealed class UpdateRequest
    {
        public VSCodeInfo Target;
        public string Channel = "stable";
        public string Arch = "x64";
        public bool KeepBackup;
        public string LatestVersion;

        /// <summary>下载方式等设置（决定用内置下载还是 Gopeed）。</summary>
        public Settings Settings;
    }

    internal sealed class UpdateOutcome
    {
        public bool Updated;
        public string FromVersion;
        public string ToVersion;
        public string ExePath;
        public string LatestVersion;
    }

    /// <summary>
    /// 与界面无关的更新流水线：取版本 → 下载 → 校验 → 解压 → 替换（保留 data）。
    /// 主界面和后台托盘模式共用，保证两条路径行为一致。
    /// </summary>
    internal static class UpdateRunner
    {
        public static async Task<UpdateOutcome> RunAsync(UpdateRequest request, IUpdateSink sink, CancellationToken token)
        {
            if (request == null || request.Target == null) throw new UpdateException("没有可更新的 VS Code 目录。");
            if (sink == null) sink = new NullSink();

            string latest = request.LatestVersion;
            if (string.IsNullOrEmpty(latest))
            {
                sink.Progress(-1, "正在获取最新版本…");
                latest = await Task.Run(() => UpdateService.GetLatestVersionAsync(request.Channel, token));
                token.ThrowIfCancellationRequested();
            }
            sink.Log(string.Format("通道 {0} 最新版本：{1}", request.Channel, latest), LogKind.Info);

            string tempRoot = Path.Combine(AppPaths.TempRoot,
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 4));
            try
            {
                Directory.CreateDirectory(tempRoot);

                sink.Progress(-1, "正在下载 VS Code " + latest + "…");
                sink.Log("开始下载：win32-" + request.Arch + " / " + request.Channel, LogKind.Info);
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
                    request.Arch, tempRoot, progress, token, delegate (string message, LogKind kind) { sink.Log(message, kind); });
                sink.Log("下载完成：" + Util.FormatBytes(download.Size), LogKind.Ok);

                if (!string.IsNullOrEmpty(download.Sha256))
                {
                    string actual;
                    if (!UpdateService.VerifySha256(download.FilePath, download.Sha256, out actual))
                    {
                        throw new UpdateException("SHA256 校验失败，下载的安装包可能已损坏，请重试。");
                    }
                    sink.Log("SHA256 校验通过（" + actual.Substring(0, 12) + "…）。", LogKind.Ok);
                }

                sink.Progress(-1, "正在解压安装包…");
                string sourceDir = await Task.Run(() =>
                    UpdateService.ExtractArchive(download.FilePath, Path.Combine(tempRoot, "app"),
                        delegate (string s) { sink.Log(s, LogKind.Detail); }));
                string newVersion = VSCodeInfo.ReadVersion(VSCodeInfo.FindPackageJson(sourceDir));
                sink.Log("解压完成，新版本：" + (string.IsNullOrEmpty(newVersion) ? "未知" : newVersion), LogKind.Ok);

                token.ThrowIfCancellationRequested();

                sink.Progress(-1, "正在替换程序文件（保留 data 目录）…");
                sink.Log("开始替换程序文件，data 目录不会被改动…", LogKind.Info);
                ApplyResult applied = await Task.Run(() =>
                    UpdateService.Apply(request.Target.Dir, sourceDir, request.KeepBackup,
                        delegate (string s) { sink.Log(s, LogKind.Detail); }, token));

                sink.Progress(100, "更新完成：" + applied.Version);
                return new UpdateOutcome
                {
                    Updated = true,
                    FromVersion = request.Target.Version,
                    ToVersion = applied.Version,
                    ExePath = applied.ExePath,
                    LatestVersion = latest
                };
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
