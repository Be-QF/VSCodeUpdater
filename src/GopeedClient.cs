using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace VSCodeUpdater
{
    /// <summary>Gopeed 返回的任务状态（对应 Gopeed 的 base.Status）。</summary>
    internal static class GopeedStatus
    {
        public const string Ready = "ready";
        public const string Running = "running";
        public const string Pause = "pause";
        public const string Wait = "wait";
        public const string Error = "error";
        public const string Done = "done";

        public static bool IsFinished(string status)
        {
            return string.Equals(status, Done, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsFailed(string status)
        {
            return string.Equals(status, Error, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsPaused(string status)
        {
            return string.Equals(status, Pause, StringComparison.OrdinalIgnoreCase);
        }

        public static string Describe(string status)
        {
            if (string.IsNullOrEmpty(status)) return "未知";
            switch (status.ToLowerInvariant())
            {
                case Ready: return "等待开始";
                case Running: return "下载中";
                case Pause: return "已暂停";
                case Wait: return "排队中";
                case Error: return "出错";
                case Done: return "已完成";
                default: return status;
            }
        }
    }

    internal sealed class GopeedTaskInfo
    {
        public string Id;
        public string Status;
        public long Downloaded;
        public long Total;
        public long Speed;
        public string FilePath;
        public string FileName;

        public double Percent
        {
            get { return Total > 0 ? Math.Min(100.0, Downloaded * 100.0 / Total) : 0; }
        }
    }

    internal sealed class GopeedException : Exception
    {
        public GopeedException(string message) : base(message) { }
    }

    /// <summary>
    /// Gopeed HTTP API 的最小客户端。
    /// 用到的接口（Gopeed 需在 设置 → 高级 → 通讯协议 里选 TCP 并设好端口）：
    ///   GET    /api/v1/info          连通性/版本
    ///   POST   /api/v1/tasks         创建下载任务，body { req: { url }, opts: { name, path } }
    ///   GET    /api/v1/tasks/{id}    查询任务状态与进度
    ///   DELETE /api/v1/tasks/{id}    删除任务记录（force=true 时连文件一起删）
    /// 设置了 API 令牌时通过 X-Api-Token 头传递。
    /// </summary>
    internal sealed class GopeedClient : IDisposable
    {
        private readonly HttpClient _http;
        private readonly string _baseUrl;
        private readonly string _token;

        public GopeedClient(string baseUrl, string token, TimeSpan timeout)
        {
            _baseUrl = NormalizeBaseUrl(baseUrl);
            _token = (token ?? "").Trim();
            var handler = new HttpClientHandler { AllowAutoRedirect = true };
            _http = new HttpClient(handler);
            _http.Timeout = timeout <= TimeSpan.Zero ? TimeSpan.FromSeconds(30) : timeout;
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("VSCodeUpdater/" + AppInfo.Version);
            if (_token.Length > 0) _http.DefaultRequestHeaders.TryAddWithoutValidation("X-Api-Token", _token);
        }

        public string BaseUrl { get { return _baseUrl; } }

        public static string NormalizeBaseUrl(string baseUrl)
        {
            string url = (baseUrl ?? "").Trim();
            if (url.Length == 0) url = "http://127.0.0.1:9999";
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "http://" + url;
            }
            return url.TrimEnd('/');
        }

        /// <summary>测试连通性，返回 Gopeed 版本号。</summary>
        public async Task<string> GetVersionAsync(CancellationToken token)
        {
            var root = await GetJsonAsync("/api/v1/info", token).ConfigureAwait(false);
            var data = Json.Obj(root, "data");
            string version = Json.Str(data, "version");
            if (string.IsNullOrEmpty(version)) throw new GopeedException("Gopeed 返回的信息里没有版本号。");
            return version;
        }

        /// <summary>创建一个 HTTP 下载任务，返回任务 id。</summary>
        public async Task<string> CreateUrlTaskAsync(string url, string fileName, string directory, CancellationToken token)
        {
            var req = new Dictionary<string, object>
            {
                { "url", url },
                { "rawUrl", url }
            };
            var opts = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(fileName)) opts["name"] = fileName;
            if (!string.IsNullOrEmpty(directory)) opts["path"] = directory;

            var body = new Dictionary<string, object>
            {
                { "req", req },
                { "opts", opts }
            };

            string json = Json.Serialize(body);
            var root = await PostJsonAsync("/api/v1/tasks", json, token).ConfigureAwait(false);
            string taskId = Json.Str(root, "data");
            if (string.IsNullOrEmpty(taskId)) throw new GopeedException("Gopeed 没有返回任务 id。");
            return taskId;
        }

        /// <summary>查询任务详情。</summary>
        public async Task<GopeedTaskInfo> GetTaskAsync(string taskId, CancellationToken token)
        {
            var root = await GetJsonAsync("/api/v1/tasks/" + Uri.EscapeDataString(taskId), token).ConfigureAwait(false);
            var data = Json.Obj(root, "data");
            if (data == null) throw new GopeedException("Gopeed 没有返回任务信息。");

            var info = new GopeedTaskInfo
            {
                Id = Json.Str(data, "id"),
                Status = Json.Str(data, "status")
            };

            var progress = Json.Obj(data, "progress");
            if (progress != null)
            {
                info.Downloaded = (long)Json.Num(progress, "downloaded");
                info.Total = (long)Json.Num(progress, "total");
                info.Speed = (long)Json.Num(progress, "speed");
            }

            // meta.res.files[] 里有文件名；meta.opts.path 是这个任务的下载目录
            var meta = Json.Obj(data, "meta");
            string directory = null;
            if (meta != null)
            {
                var opts = Json.Obj(meta, "opts");
                if (opts != null) directory = Json.Str(opts, "path");

                var res = Json.Obj(meta, "res");
                if (res != null)
                {
                    if (info.Total <= 0) info.Total = (long)Json.Num(res, "size");
                    object filesValue;
                    if (res.TryGetValue("files", out filesValue))
                    {
                        var files = filesValue as object[];
                        if (files != null && files.Length > 0)
                        {
                            var first = files[0] as Dictionary<string, object>;
                            if (first != null)
                            {
                                string filePath = Json.Str(first, "path");
                                info.FileName = Json.Str(first, "name");
                                if (!string.IsNullOrEmpty(filePath))
                                {
                                    info.FilePath = System.IO.Path.IsPathRooted(filePath) || string.IsNullOrEmpty(directory)
                                        ? filePath
                                        : System.IO.Path.Combine(directory, filePath);
                                }
                            }
                        }
                    }
                    if (string.IsNullOrEmpty(info.FileName)) info.FileName = Json.Str(res, "name");
                }
            }

            if (string.IsNullOrEmpty(info.FilePath) && !string.IsNullOrEmpty(directory) &&
                !string.IsNullOrEmpty(info.FileName))
            {
                info.FilePath = System.IO.Path.Combine(directory, info.FileName);
            }
            return info;
        }

        /// <summary>删除任务记录；deleteFiles 为 true 时连下载的文件一起删。</summary>
        public async Task DeleteTaskAsync(string taskId, bool deleteFiles, CancellationToken token)
        {
            string path = "/api/v1/tasks/" + Uri.EscapeDataString(taskId) + (deleteFiles ? "?force=true" : "");
            using (var request = new HttpRequestMessage(HttpMethod.Delete, _baseUrl + path))
            using (var response = await _http.SendAsync(request, token).ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new GopeedException(string.Format("删除任务失败：HTTP {0}", (int)response.StatusCode));
                }
            }
        }

        private async Task<Dictionary<string, object>> GetJsonAsync(string path, CancellationToken token)
        {
            try
            {
                using (var response = await _http.GetAsync(_baseUrl + path, token).ConfigureAwait(false))
                {
                    return await ReadEnvelopeAsync(response, path).ConfigureAwait(false);
                }
            }
            catch (GopeedException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new GopeedException(DescribeError(ex));
            }
        }

        private async Task<Dictionary<string, object>> PostJsonAsync(string path, string json, CancellationToken token)
        {
            try
            {
                using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                using (var response = await _http.PostAsync(_baseUrl + path, content, token).ConfigureAwait(false))
                {
                    return await ReadEnvelopeAsync(response, path).ConfigureAwait(false);
                }
            }
            catch (GopeedException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new GopeedException(DescribeError(ex));
            }
        }

        private async Task<Dictionary<string, object>> ReadEnvelopeAsync(HttpResponseMessage response, string path)
        {
            string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if ((int)response.StatusCode == 401 || (int)response.StatusCode == 403)
            {
                throw new GopeedException("Gopeed 拒绝了请求：API 令牌不正确或没有设置。");
            }
            if (!response.IsSuccessStatusCode)
            {
                throw new GopeedException(string.Format("Gopeed 返回 HTTP {0}（{1}）", (int)response.StatusCode, path));
            }

            var root = Json.ParseObject(text);
            if (root == null) throw new GopeedException("Gopeed 返回的内容不是合法 JSON。");

            double code = Json.Num(root, "code");
            if ((int)code != 0)
            {
                string message = Json.Str(root, "msg");
                throw new GopeedException("Gopeed 报错：" + (string.IsNullOrEmpty(message) ? "code=" + code : message));
            }
            return root;
        }

        private string DescribeError(Exception ex)
        {
            string message = ex.Message;
            Exception inner = ex.InnerException;
            while (inner != null)
            {
                message = inner.Message;
                inner = inner.InnerException;
            }
            return string.Format("连接 Gopeed（{0}）失败：{1}。请确认 Gopeed 已启动，且 设置 → 高级 → 通讯协议 选的是 TCP。",
                _baseUrl, message);
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }

    /// <summary>没装 Newtonsoft，就用 .NET Framework 自带的 JavaScriptSerializer 处理 JSON。</summary>
    internal static class Json
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue,
            RecursionLimit = 200
        };

        public static string Serialize(object value)
        {
            return Serializer.Serialize(value);
        }

        public static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            object parsed;
            try
            {
                parsed = Serializer.DeserializeObject(json);
            }
            catch
            {
                return null;
            }
            return parsed as Dictionary<string, object>;
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> parent, string key)
        {
            if (parent == null || !parent.ContainsKey(key)) return null;
            return parent[key] as Dictionary<string, object>;
        }

        public static string Str(Dictionary<string, object> parent, string key)
        {
            if (parent == null || !parent.ContainsKey(key)) return null;
            object value = parent[key];
            if (value == null) return null;
            return value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        public static double Num(Dictionary<string, object> parent, string key)
        {
            if (parent == null || !parent.ContainsKey(key)) return 0;
            object value = parent[key];
            if (value == null) return 0;
            if (value is double) return (double)value;
            if (value is int) return (int)value;
            if (value is long) return (long)value;
            if (value is decimal) return (double)(decimal)value;
            double result;
            if (double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Any,
                CultureInfo.InvariantCulture, out result))
            {
                return result;
            }
            return 0;
        }
    }
}
