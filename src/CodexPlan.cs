using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace QuotaDesk
{
    internal static class CodexPlan
    {
        // Codex app-server's documented stdio protocol: https://developers.openai.com/codex/app-server
        public static Task<Snapshot> FetchAsync(CancellationToken ct)
        {
            return Task.Run(() => FetchFromCli(ct), ct);
        }

        private static async Task<Snapshot> FetchFromCli(CancellationToken ct)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
            using (var process = new Process())
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(20));
                var expired = new TaskCompletionSource<bool>();
                process.StartInfo = new ProcessStartInfo
                {
                    FileName = FindExecutable(),
                    // app-server defaults to stdio, including on versions predating --listen.
                    // These overrides apply only to this read-only helper process.
                    Arguments = "app-server -c analytics.enabled=false -c features.plugins=false -c features.apps=false",
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = new UTF8Encoding(false)
                };
                ct.ThrowIfCancellationRequested();
                try { process.Start(); }
                catch (Win32Exception ex)
                {
                    throw new InvalidDataException("Windows 未能启动 Codex CLI。请检查 Codex 安装和应用执行权限。", ex);
                }
                try
                {
                    process.BeginErrorReadLine();
                    using (deadline.Token.Register(() => expired.TrySetResult(true)))
                    {
                        process.StandardInput.WriteLine("{\"id\":1,\"method\":\"initialize\",\"params\":{\"clientInfo\":{\"name\":\"quotadesk\",\"title\":\"QuotaDesk\",\"version\":\"1.0\"}}}");
                        await ReadResponse(process.StandardOutput, 1, expired.Task).ConfigureAwait(false);
                        process.StandardInput.WriteLine("{\"method\":\"initialized\",\"params\":{}}");
                        process.StandardInput.WriteLine("{\"id\":2,\"method\":\"account/rateLimits/read\"}");
                        var body = await ReadResponse(process.StandardOutput, 2, expired.Task).ConfigureAwait(false);
                        return Parse(body);
                    }
                }
                catch (TimeoutException ex)
                {
                    ct.ThrowIfCancellationRequested();
                    throw new InvalidDataException(ex.Message, ex);
                }
                catch (IOException ex)
                {
                    ct.ThrowIfCancellationRequested();
                    throw new InvalidDataException("Codex CLI 连接中断，请检查 CLI 版本并重试。", ex);
                }
                finally
                {
                    // EOF allows the official CLI to clean up its transient files on a successful query.
                    try { process.StandardInput.Close(); }
                    catch (IOException) { }
                    try { if (!process.WaitForExit(300)) process.Kill(); }
                    catch (InvalidOperationException) { } // Process already exited.
                    catch (Win32Exception) { if (!process.HasExited) throw; }
                }
            }
        }

        private static string FindExecutable()
        {
            var arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ??
                       Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");
            bool arm = string.Equals(arch, "ARM64", StringComparison.OrdinalIgnoreCase);
            string target = arm ? "aarch64-pc-windows-msvc" : "x86_64-pc-windows-msvc";
            string package = arm ? "codex-win32-arm64" : "codex-win32-x64";
            var folders = new List<string>((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            // Explorer can retain a PATH from before the CLI was installed.
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".local\bin"));
            foreach (string entry in folders)
            {
                string folder = entry.Trim().Trim('"').TrimEnd('\\', '/');
                // Only explicit local drive paths qualify. Never search the current directory or run a shell shim.
                if (folder.Length < 3 || !char.IsLetter(folder[0]) || folder[1] != ':' ||
                    (folder[2] != '\\' && folder[2] != '/'))
                    continue;
                try
                {
                    folder = Path.GetFullPath(folder);
                    if (string.Equals(folder, Environment.CurrentDirectory.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                        continue;
                    string native = Path.Combine(folder, "codex.exe");
                    if (File.Exists(native)) return native;
                    // The official npm command shim invokes a native binary in a platform-specific package.
                    string cli = Path.Combine(folder, @"node_modules\@openai\codex");
                    string packaged = Path.Combine(cli, @"node_modules\@openai", package, "vendor", target);
                    foreach (var vendor in new[] { packaged, Path.Combine(cli, "vendor", target) })
                    {
                        foreach (var subdir in new[] { "bin", "codex" })
                        {
                            var exe = Path.Combine(vendor, subdir, "codex.exe");
                            if (File.Exists(exe)) return exe;
                        }
                    }
                }
                catch (ArgumentException) { } // Ignore a malformed PATH entry.
                catch (NotSupportedException) { }
                catch (PathTooLongException) { }
            }
            string storeCli = FindStoreExecutable();
            if (storeCli != null) return storeCli;
            throw new InvalidDataException("找不到 Codex CLI。请安装官方 Windows 版 Codex CLI，或将 codex.exe 所在目录加入 PATH 后重启额度台。");
        }

        private static string FindStoreExecutable()
        {
            // A Store installation registers its actual package root even on non-system volumes.
            const string packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            try
            {
                using (var installed = Registry.CurrentUser.OpenSubKey(packages))
                {
                    if (installed == null) return null;
                    foreach (string name in installed.GetSubKeyNames())
                    {
                        if (!name.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) ||
                            !name.EndsWith("__2p2nqsd0c76g0", StringComparison.OrdinalIgnoreCase)) continue;
                        using (var key = installed.OpenSubKey(name))
                        {
                            string root = key == null ? null : key.GetValue("PackageRootFolder") as string;
                            if (string.IsNullOrEmpty(root) || root.Length < 3 || root[1] != ':' || root[2] != '\\')
                                continue;
                            string exe = Path.Combine(root, @"app\resources\codex.exe");
                            if (File.Exists(exe)) return exe;
                        }
                    }
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return null;
        }

        private static async Task<Dictionary<string, object>> ReadResponse(StreamReader output, int id, Task expired)
        {
            var serializer = new JavaScriptSerializer();
            while (true)
            {
                Task<string> read = output.ReadLineAsync();
                if (await Task.WhenAny(expired, read).ConfigureAwait(false) == expired)
                    throw new TimeoutException("Codex 查询超时，请检查网络和 Codex CLI 登录状态。");
                string line = await read.ConfigureAwait(false);
                if (line == null)
                    throw new InvalidDataException("Codex CLI 已退出，请检查版本和登录状态。");
                if (line.Length == 0) continue;
                Dictionary<string, object> message;
                try { message = serializer.DeserializeObject(line) as Dictionary<string, object>; }
                catch (ArgumentException ex) { throw new InvalidDataException("Codex CLI 返回了无效的 JSON 数据。", ex); }
                if (message == null)
                    throw new InvalidDataException("Codex CLI 返回的数据格式无效。");
                object responseId;
                if (!message.TryGetValue("id", out responseId) || !object.Equals(id, responseId)) continue;
                if (message.ContainsKey("error"))
                    throw new InvalidDataException("Codex CLI 未能查询套餐。请确认 CLI 已使用 ChatGPT 账号登录，并检查网络和版本。");
                var result = ObjectAt(message, "result");
                if (result == null) throw new InvalidDataException("Codex CLI 未返回查询结果。");
                return result;
            }
        }

        internal static Snapshot Parse(Dictionary<string, object> result)
        {
            var snapshot = new Snapshot();
            var byId = ObjectAt(result, "rateLimitsByLimitId");
            if (byId != null)
            {
                foreach (var entry in byId)
                    AddBucket(snapshot, entry.Value as Dictionary<string, object>, entry.Key);
            }
            if (snapshot.Metrics.Count == 0)
                AddBucket(snapshot, ObjectAt(result, "rateLimits"), "codex");
            if (snapshot.Metrics.Count == 0)
                throw new InvalidDataException("此 Codex 账户没有返回套餐窗口数据。请确认 CLI 已使用 ChatGPT 账号登录。");
            return snapshot;
        }

        private static void AddBucket(Snapshot snapshot, Dictionary<string, object> bucket, string fallbackName)
        {
            if (bucket == null) return;
            object rawName;
            string name = bucket.TryGetValue("limitName", out rawName) ? rawName as string : null;
            if (string.IsNullOrWhiteSpace(name)) name = fallbackName;
            foreach (var key in new[] { "primary", "secondary" })
            {
                var window = ObjectAt(bucket, key);
                if (window == null) continue;
                decimal? used = OptionalNumber(window, "usedPercent");
                if (!used.HasValue || used.Value < 0 || used.Value > 100)
                    throw new InvalidDataException("Codex 返回的已用百分比无效。");
                decimal? minutes = OptionalNumber(window, "windowDurationMins");
                string period = key == "primary" ? "主窗口" : "次窗口";
                if (minutes.HasValue && minutes.Value > 0)
                {
                    decimal n = minutes.Value;
                    period = n % 1440 == 0 ? (n / 1440) + " 天" :
                             n % 60 == 0 ? (n / 60) + " 小时" : n + " 分钟";
                }
                decimal? reset = OptionalNumber(window, "resetsAt");
                DateTime? resetsAt = null;
                if (reset.HasValue)
                {
                    if (reset.Value < 0 || reset.Value > 253402300799m)
                        throw new InvalidDataException("Codex 返回的重置时间无效。");
                    resetsAt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds((double)reset.Value);
                }
                snapshot.Metrics.Add(new Metric
                {
                    Label = string.Equals(name, "codex", StringComparison.OrdinalIgnoreCase) ? period + "剩余" : name + " · " + period + "剩余",
                    Unit = "%",
                    Value = 100 - used.Value,
                    Limit = 100,
                    ResetUtc = resetsAt
                });
            }
        }

        private static Dictionary<string, object> ObjectAt(Dictionary<string, object> data, string field)
        {
            object raw;
            return data != null && data.TryGetValue(field, out raw) ? raw as Dictionary<string, object> : null;
        }

        private static decimal? OptionalNumber(Dictionary<string, object> data, string field)
        {
            object raw;
            if (!data.TryGetValue(field, out raw) || raw == null) return null;
            decimal value;
            if (!decimal.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float,
                                  CultureInfo.InvariantCulture, out value))
                throw new InvalidDataException("Codex 返回的数值字段无效（" + field + "）。");
            return value;
        }
    }
}
