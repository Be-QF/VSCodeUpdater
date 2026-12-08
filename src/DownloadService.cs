using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace VSCodeUpdater
{
    /// <summary>
    /// 统一的下载入口：按设置决定用内置下载，还是把链接交给本机的 Gopeed。
    /// 更新和安装都走这里，保证两条路径行为一致。
    /// </summary>
    internal static class DownloadService
    {
        public static string BuildArchiveUrl(string channel, string arch)
        {
            string platform = "win32-" + (string.Equals(arch, "arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64")
                              + "-archive";
            return string.Format("{0}/latest/{1}/{2}", AppInfo.BaseUrl, platform, UpdateService.NormalizeChannel(channel));
        }

        public static async Task<DownloadResult> DownloadAsync(Settings settings, string channel, string arch,
            string workDir, IProgress<DownloadProgress> progress, CancellationToken token, Action<string, LogKind> log)
        {
            Action<string, LogKind> write = log ?? delegate { };
            if (settings != null && settings.GopeedEnabled && !string.IsNullOrWhiteSpace(settings.GopeedUrl))
            {
                try
                {
                    return await DownloadWithGopeedAsync(settings, channel, arch, workDir, progress, token, write)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (settings.GopeedFallback)
                    {
                        write("Gopeed 下载没成功：" + ex.Message, LogKind.Warn);
                        write("改用内置下载继续。", LogKind.Warn);
                    }
                    else
                    {
                        throw new UpdateException("Gopeed 下载失败：" + ex.Message);
                    }
                }
            }

            return await UpdateService.DownloadAsync(channel, arch, workDir, progress, token).ConfigureAwait(false);
        }

        private static async Task<DownloadResult> DownloadWithGopeedAsync(Settings settings, string channel, string arch,
            string workDir, IProgress<DownloadProgress> progress, CancellationToken token, Action<string, LogKind> write)
        {
            string url = BuildArchiveUrl(channel, arch);
            Directory.CreateDirectory(workDir);
            string fileName = "vscode-" + UpdateService.NormalizeChannel(channel) + "-" +
                              (string.Equals(arch, "arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64") + ".zip";
            string targetPath = Path.Combine(workDir, fileName);

            // 走 Gopeed 时就没机会读它自己的响应头了，这里先补一次 HEAD：
            // 官方服务器不一定给 SHA256，但 Content-Length 一定有，用来校验文件完整性
            RemoteFileInfo remote = await TryGetRemoteInfoAsync(url, token).ConfigureAwait(false);
            string expectedSha = remote.Sha256;
            long expectedSize = remote.Size;

            using (var client = new GopeedClient(settings.GopeedUrl, settings.GopeedToken, TimeSpan.FromSeconds(30)))
            {
                string version = await client.GetVersionAsync(token).ConfigureAwait(false);
                write(string.Format("已连接 Gopeed {0}（{1}），下载任务交给它处理。", version, client.BaseUrl), LogKind.Info);

                string taskId = await client.CreateUrlTaskAsync(url, fileName, workDir, token).ConfigureAwait(false);
                write("Gopeed 任务已创建：" + taskId, LogKind.Detail);

                GopeedTaskInfo task = null;
                int stall = 0;
                long lastDownloaded = -1;

                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    await Task.Delay(900, token).ConfigureAwait(false);

                    task = await client.GetTaskAsync(taskId, token).ConfigureAwait(false);

                    if (GopeedStatus.IsFailed(task.Status))
                    {
                        throw new UpdateException("Gopeed 报告任务出错（" + GopeedStatus.Describe(task.Status) + "）。");
                    }
                    if (GopeedStatus.IsFinished(task.Status)) break;

                    if (task.Downloaded == lastDownloaded)
                    {
                        stall++;
                    }
                    else
                    {
                        stall = 0;
                        lastDownloaded = task.Downloaded;
                    }

                    // 任务被暂停（比如用户在 Gopeed 里手动暂停）太久就提醒一次，但不打断
                    if (GopeedStatus.IsPaused(task.Status) && stall == 8)
                    {
                        write("Gopeed 里的任务处于暂停状态，恢复后会自动继续。", LogKind.Warn);
                    }

                    if (progress != null)
                    {
                        progress.Report(new DownloadProgress { Received = task.Downloaded, Total = task.Total });
                    }
                }

                if (progress != null)
                {
                    long total = task.Total > 0 ? task.Total : task.Downloaded;
                    progress.Report(new DownloadProgress { Received = total, Total = total });
                }

                // 优先用我们指定的 workDir 下的文件，其次才是 Gopeed 自己的下载目录
                string filePath = null;
                if (File.Exists(targetPath)) filePath = targetPath;
                else if (!string.IsNullOrEmpty(task.FilePath) && File.Exists(task.FilePath)) filePath = task.FilePath;
                if (filePath == null)
                {
                    throw new UpdateException("Gopeed 显示任务已完成，但找不到下载下来的文件（" +
                                              (task.FilePath ?? targetPath) + "）。");
                }

                long size = new FileInfo(filePath).Length;
                if (size < 1024) throw new UpdateException("Gopeed 下载的文件不完整（" + size + " 字节）。");
                if (expectedSize > 0 && size != expectedSize)
                {
                    throw new UpdateException(string.Format(
                        "Gopeed 下载的文件大小不对：得到 {0}，服务器上是 {1}。可以重试，或改用内置下载。",
                        Util.FormatBytes(size), Util.FormatBytes(expectedSize)));
                }

                // 任务记录删掉，避免 Gopeed 列表里堆一堆；文件留着给后面解压用
                try
                {
                    await client.DeleteTaskAsync(taskId, false, CancellationToken.None).ConfigureAwait(false);
                    write("已从 Gopeed 任务列表移除该任务（文件保留）。", LogKind.Detail);
                }
                catch (Exception ex)
                {
                    write("清理 Gopeed 任务记录失败（不影响更新）：" + ex.Message, LogKind.Detail);
                }

                return new DownloadResult
                {
                    FilePath = filePath,
                    Version = null,
                    Sha256 = expectedSha,
                    Size = size,
                    Url = url
                };
            }
        }

        private struct RemoteFileInfo
        {
            public long Size;
            public string Sha256;
        }

        /// <summary>
        /// HEAD 一下官方包：拿到 Content-Length（用于校验大小）；
        /// 服务器若提供 X-SHA256 也一并返回，没有就留空。
        /// </summary>
        private static async Task<RemoteFileInfo> TryGetRemoteInfoAsync(string url, CancellationToken token)
        {
            var info = new RemoteFileInfo();
            try
            {
                using (var client = UpdateService.CreateClient(TimeSpan.FromSeconds(30)))
                using (var request = new HttpRequestMessage(HttpMethod.Head, url))
                using (var response = await client.SendAsync(request, token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return info;
                    if (response.Content.Headers.ContentLength.HasValue)
                    {
                        info.Size = response.Content.Headers.ContentLength.Value;
                    }
                    System.Collections.Generic.IEnumerable<string> values;
                    if (response.Headers.TryGetValues("X-SHA256", out values))
                    {
                        foreach (string value in values)
                        {
                            if (!string.IsNullOrWhiteSpace(value))
                            {
                                info.Sha256 = value.Trim();
                                break;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return info;
        }
    }
}
