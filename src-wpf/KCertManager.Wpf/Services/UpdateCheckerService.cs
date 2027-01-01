using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KCert.Core.Common;

namespace KCertManager.Wpf.Services
{
    public class AppUpdateInfo
    {
        public bool HasUpdate { get; set; }
        public string CurrentVersion { get; set; } = "2.7.4";
        public string LatestVersion { get; set; } = "2.7.4";
        public string ReleaseName { get; set; } = string.Empty;
        public string ReleaseNotes { get; set; } = string.Empty;
        public string ReleaseUrl { get; set; } = "https://github.com/AhBiYout-all/K-Certificate-Manager/releases";
        public string? DownloadUrl { get; set; }
        public string? AssetName { get; set; }
        public long? AssetSizeBytes { get; set; }
        public string? ExpectedSha256 { get; set; }
        public string? Sha256Url { get; set; }
        public string? PublishedAt { get; set; }
        public string DetectionSource { get; set; } = "release_latest";
    }

    public sealed class UpdateInstallProgress
    {
        public int Percentage { get; set; }
        public long DownloadedBytes { get; set; }
        public long TotalBytes { get; set; }
        public string Stage { get; set; } = "downloading"; // downloading | verifying | installing | completed | error
        public string Message { get; set; } = string.Empty;
    }

    public sealed class SelfUpdateResult
    {
        public bool Success { get; set; }
        public bool ShouldShutdownForInstall { get; set; }
        public bool Sha256Verified { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? DownloadedFilePath { get; set; }
        public string? UpdateLogPath { get; set; }
    }

    /// <summary>
    /// GitHub Releases & Git Tags API를 조회하여 최신 데스크톱 버전 업데이트를 확인하고,
    /// 브라우저 이동 없이 앱 내부에서 직접 다운로드·검증·무인 셀프 설치를 수행하는 서비스
    /// </summary>
    public static class UpdateCheckerService
    {
        private const string GITHUB_REPO = "AhBiYout-all/K-Certificate-Manager";
        private const string INNO_APP_ID_REG_KEY = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{8F5B123A-4C2E-497B-902B-6277D8C7B8E1}_is1";
        public const string CURRENT_VERSION = "2.7.4";
        public static string LastUpdateLogPath { get; private set; } = Path.Combine(
            Path.GetTempPath(), "KCertManager_AutoUpdate", "update.log");

        private static string GetPendingMarkerPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KCertManager",
            "self_update_pending.json");

        public static string GetCurrentVersion()
        {
            try
            {
                var asm = Assembly.GetEntryAssembly();
                var infoVer = asm?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                if (!string.IsNullOrWhiteSpace(infoVer))
                {
                    var normalized = SelfUpdateValidator.NormalizeVersion(infoVer.Split('+')[0]);
                    if (!string.IsNullOrWhiteSpace(normalized) && !normalized.StartsWith("0.0.0", StringComparison.Ordinal))
                    {
                        return normalized;
                    }
                }

                var asmVer = asm?.GetName().Version;
                if (asmVer != null && (asmVer.Major > 0 || asmVer.Minor > 0))
                {
                    return $"{asmVer.Major}.{asmVer.Minor}.{Math.Max(0, asmVer.Build)}";
                }
            }
            catch { }

            return CURRENT_VERSION;
        }

        private static void SavePendingUpdateMarker(string targetVersion, string previousVersion)
        {
            try
            {
                var markerPath = GetPendingMarkerPath();
                var dir = Path.GetDirectoryName(markerPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var payload = JsonSerializer.Serialize(new
                {
                    TargetVersion = targetVersion,
                    PreviousVersion = previousVersion,
                    StartedAtUtc = DateTime.UtcNow
                });
                File.WriteAllText(markerPath, payload, Encoding.UTF8);
            }
            catch { }
        }

        public static string? TryConsumeCompletedUpdateVersion()
        {
            try
            {
                var markerPath = GetPendingMarkerPath();
                if (!File.Exists(markerPath)) return null;

                var json = File.ReadAllText(markerPath, Encoding.UTF8);
                File.Delete(markerPath);

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("TargetVersion", out var tvProp))
                {
                    var targetVer = SelfUpdateValidator.NormalizeVersion(tvProp.GetString());
                    var currentVer = GetCurrentVersion();
                    if (!string.IsNullOrWhiteSpace(targetVer) && !IsVersionNewer(targetVer, currentVer))
                    {
                        return currentVer;
                    }
                }
            }
            catch { }
            return null;
        }

        public static async Task<AppUpdateInfo> CheckForUpdatesAsync()
        {
            string currentVersion = GetCurrentVersion();
            var result = new AppUpdateInfo
            {
                CurrentVersion = currentVersion,
                LatestVersion = currentVersion,
                ReleaseUrl = $"https://github.com/{GITHUB_REPO}/releases"
            };

            try
            {
                using var client = new HttpClient();
                client.Timeout = TimeSpan.FromSeconds(5);
                client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("KCertManager-Desktop", currentVersion));
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.v3+json"));
                client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

                long ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                // -------------------------------------------------------------
                // Tier 1: /releases/latest
                // -------------------------------------------------------------
                try
                {
                    var response = await client.GetAsync($"https://api.github.com/repos/{GITHUB_REPO}/releases/latest?_t={ts}");
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;

                        if (PopulateFromReleaseElement(root, result, "release_latest"))
                        {
                            return result;
                        }
                    }
                }
                catch { }

                // -------------------------------------------------------------
                // Tier 2: /releases (List all - prefer latest stable, non-draft)
                // -------------------------------------------------------------
                try
                {
                    var response = await client.GetAsync($"https://api.github.com/repos/{GITHUB_REPO}/releases?_t={ts}");
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                        {
                            JsonElement? bestStable = null;
                            string bestStableVer = "";
                            JsonElement? bestAnyNonDraft = null;
                            string bestAnyVer = "";

                            foreach (var rel in doc.RootElement.EnumerateArray())
                            {
                                bool isDraft = rel.TryGetProperty("draft", out var dProp) && dProp.ValueKind == JsonValueKind.True;
                                if (isDraft) continue;

                                string rawTag = rel.TryGetProperty("tag_name", out var tProp) ? (tProp.GetString() ?? "") : "";
                                string ver = CleanVersion(rawTag);
                                if (string.IsNullOrWhiteSpace(ver)) continue;

                                bool isPre = rel.TryGetProperty("prerelease", out var pProp) && pProp.ValueKind == JsonValueKind.True;
                                if (!isPre && (bestStable == null || IsVersionNewer(ver, bestStableVer)))
                                {
                                    bestStable = rel;
                                    bestStableVer = ver;
                                }
                                if (bestAnyNonDraft == null || IsVersionNewer(ver, bestAnyVer))
                                {
                                    bestAnyNonDraft = rel;
                                    bestAnyVer = ver;
                                }
                            }

                            var chosen = bestStable ?? bestAnyNonDraft;
                            if (chosen.HasValue && PopulateFromReleaseElement(chosen.Value, result, "releases_list"))
                            {
                                return result;
                            }
                        }
                    }
                }
                catch { }

                // -------------------------------------------------------------
                // Tier 3: /tags (Direct Git Tags)
                // -------------------------------------------------------------
                try
                {
                    var response = await client.GetAsync($"https://api.github.com/repos/{GITHUB_REPO}/tags?_t={ts}");
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync();
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
                        {
                            string highestTag = "";
                            foreach (var tagItem in doc.RootElement.EnumerateArray())
                            {
                                if (tagItem.TryGetProperty("name", out var nameElem))
                                {
                                    var tagStr = CleanVersion(nameElem.GetString() ?? "");
                                    if (string.IsNullOrEmpty(highestTag) || IsVersionNewer(tagStr, highestTag))
                                    {
                                        highestTag = tagStr;
                                    }
                                }
                            }

                            if (!string.IsNullOrWhiteSpace(highestTag))
                            {
                                result.LatestVersion = highestTag;
                                result.HasUpdate = IsVersionNewer(highestTag, result.CurrentVersion);
                                result.ReleaseName = $"v{highestTag} 공식 배포판";
                                result.ReleaseNotes = $"GitHub Git 태그(v{highestTag})가 감지되었습니다. 앱 내 셀프 업데이트로 즉시 설치할 수 있습니다.";
                                result.ReleaseUrl = $"https://github.com/{GITHUB_REPO}/releases/tag/v{highestTag}";
                                result.DownloadUrl = $"https://github.com/{GITHUB_REPO}/releases/download/v{highestTag}/kcert-manager-v{highestTag}-setup.exe";
                                result.Sha256Url = $"{result.DownloadUrl}.sha256";
                                result.AssetName = $"kcert-manager-v{highestTag}-setup.exe";
                                result.DetectionSource = "git_tags";

                                return result;
                            }
                        }
                    }
                }
                catch { }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[UpdateCheckerService] Update check failed: {ex.Message}");
            }

            return result;
        }

        private static bool PopulateFromReleaseElement(JsonElement releaseElem, AppUpdateInfo result, string source)
        {
            if (!releaseElem.TryGetProperty("tag_name", out var tagElem))
                return false;

            var tagName = CleanVersion(tagElem.GetString() ?? "");
            if (string.IsNullOrWhiteSpace(tagName))
                return false;

            result.LatestVersion = tagName;
            result.HasUpdate = IsVersionNewer(tagName, result.CurrentVersion);
            result.DetectionSource = source;

            if (releaseElem.TryGetProperty("name", out var nameElem))
                result.ReleaseName = nameElem.GetString() ?? $"v{tagName}";

            if (releaseElem.TryGetProperty("body", out var bodyElem))
                result.ReleaseNotes = bodyElem.GetString() ?? "";

            if (releaseElem.TryGetProperty("html_url", out var urlElem))
            {
                result.ReleaseUrl = urlElem.GetString() ?? result.ReleaseUrl;
                result.DownloadUrl = result.ReleaseUrl;
            }

            if (releaseElem.TryGetProperty("published_at", out var pubElem))
            {
                result.PublishedAt = pubElem.GetString();
            }

            // Prefer Windows setup installer (.exe) over portable .zip archive, and extract SHA-256 digest / sidecar URL
            string? exeUrl = null;
            string? exeName = null;
            long? exeSize = null;
            string? exeSha256 = null;
            string? zipUrl = null;
            string? zipName = null;
            long? zipSize = null;
            string? zipSha256 = null;
            string? sha256Url = null;

            if (releaseElem.TryGetProperty("assets", out var assetsElem) && assetsElem.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsElem.EnumerateArray())
                {
                    if (!asset.TryGetProperty("name", out var assetNameElem) ||
                        !asset.TryGetProperty("browser_download_url", out var downloadElem))
                        continue;

                    var name = assetNameElem.GetString() ?? "";
                    var url = downloadElem.GetString();
                    if (string.IsNullOrWhiteSpace(url)) continue;

                    long? size = null;
                    if (asset.TryGetProperty("size", out var sizeElem) && sizeElem.TryGetInt64(out var parsedSize))
                        size = parsedSize;

                    string? digest = null;
                    if (asset.TryGetProperty("digest", out var digestElem))
                        digest = SelfUpdateValidator.ParseSha256Value(digestElem.GetString());

                    if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith(".sha256.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        if (sha256Url == null || name.Contains("setup", StringComparison.OrdinalIgnoreCase))
                        {
                            sha256Url = url;
                        }
                    }
                    else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        if (exeUrl == null || name.Contains("setup", StringComparison.OrdinalIgnoreCase))
                        {
                            exeUrl = url;
                            exeName = name;
                            exeSize = size;
                            exeSha256 = digest;
                        }
                    }
                    else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && zipUrl == null)
                    {
                        zipUrl = url;
                        zipName = name;
                        zipSize = size;
                        zipSha256 = digest;
                    }
                }
            }

            if (exeUrl != null)
            {
                result.DownloadUrl = exeUrl;
                result.AssetName = exeName;
                result.AssetSizeBytes = exeSize;
                result.ExpectedSha256 = exeSha256;
                result.Sha256Url = sha256Url;
            }
            else if (zipUrl != null)
            {
                result.DownloadUrl = zipUrl;
                result.AssetName = zipName;
                result.AssetSizeBytes = zipSize;
                result.ExpectedSha256 = zipSha256;
                result.Sha256Url = sha256Url;
            }
            else
            {
                // Standard release asset naming fallback
                result.DownloadUrl = $"https://github.com/{GITHUB_REPO}/releases/download/v{tagName}/kcert-manager-v{tagName}-setup.exe";
                result.Sha256Url = $"{result.DownloadUrl}.sha256";
                result.AssetName = $"kcert-manager-v{tagName}-setup.exe";
            }

            return true;
        }

        /// <summary>
        /// 브라우저/GitHub 페이지로 이동하지 않고 앱 내부에서 직접 업데이트 패키지를 다운로드·검증 후
        /// 무인(Silent) 셀프 설치 및 자동 재시작을 수행합니다.
        /// </summary>
        public static async Task<SelfUpdateResult> DownloadAndInstallAsync(
            AppUpdateInfo info,
            IProgress<UpdateInstallProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var downloadRes = await DownloadPackageOnlyAsync(info, progress, cancellationToken);
            if (!downloadRes.Success || string.IsNullOrWhiteSpace(downloadRes.DownloadedFilePath))
            {
                return downloadRes;
            }

            return ApplyDownloadedPackageAndPrepareRestart(
                info,
                downloadRes.DownloadedFilePath,
                downloadRes.Sha256Verified,
                progress);
        }

        private static string ResolveDownloadUrl(AppUpdateInfo info, string cleanLatest)
        {
            var downloadUrl = !string.IsNullOrWhiteSpace(info.DownloadUrl)
                ? info.DownloadUrl!
                : $"https://github.com/{GITHUB_REPO}/releases/download/v{cleanLatest}/kcert-manager-v{cleanLatest}-setup.exe";

            if (downloadUrl.Contains("/releases/tag/", StringComparison.OrdinalIgnoreCase) &&
                !downloadUrl.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                !downloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                downloadUrl = $"https://github.com/{GITHUB_REPO}/releases/download/v{cleanLatest}/kcert-manager-v{cleanLatest}-setup.exe";
            }

            return downloadUrl;
        }

        private static string ResolvePackageFileName(AppUpdateInfo info, string downloadUrl, string cleanLatest)
        {
            var fileName = !string.IsNullOrWhiteSpace(info.AssetName)
                ? Path.GetFileName(info.AssetName!)
                : (Uri.TryCreate(downloadUrl, UriKind.Absolute, out var parsedUri)
                    ? Path.GetFileName(parsedUri.AbsolutePath)
                    : string.Empty);

            if (string.IsNullOrWhiteSpace(fileName) ||
                (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                 !fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                fileName = $"kcert-manager-v{cleanLatest}-setup.exe";
            }

            return fileName;
        }

        private static bool HasValidMagicHeader(string filePath, bool isZip)
        {
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length < 4096) return false;
                byte[] magic = new byte[2];
                if (fs.Read(magic, 0, 2) < 2) return false;
                return isZip
                    ? (magic[0] == 0x50 && magic[1] == 0x4B)
                    : (magic[0] == 0x4D && magic[1] == 0x5A);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 업데이트 패키지만 백그라운드로 다운로드 및 무결성(SHA-256) 검증하여 스테이징합니다.
        /// 이미 검증된 동일 버전 파일이 존재하면 재다운로드 없이 즉시 재사용합니다.
        /// </summary>
        public static async Task<SelfUpdateResult> DownloadPackageOnlyAsync(
            AppUpdateInfo info,
            IProgress<UpdateInstallProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var cleanLatest = CleanVersion(info.LatestVersion);
            var downloadUrl = ResolveDownloadUrl(info, cleanLatest);

            if (!SelfUpdateValidator.IsTrustedUpdateUrl(downloadUrl))
            {
                return new SelfUpdateResult
                {
                    Success = false,
                    Message = "보안 정책상 허용되지 않은 업데이트 다운로드 주소입니다 (HTTPS 공식 GitHub 경로만 허용)."
                };
            }

            var workRoot = Path.Combine(Path.GetTempPath(), "KCertManager_AutoUpdate");
            var workDir = Path.Combine(workRoot, $"v{cleanLatest}");
            var logPath = Path.Combine(workRoot, "update.log");
            LastUpdateLogPath = logPath;

            try
            {
                Directory.CreateDirectory(workRoot);
                Directory.CreateDirectory(workDir);

                var fileName = ResolvePackageFileName(info, downloadUrl, cleanLatest);
                var targetFilePath = Path.Combine(workDir, fileName);
                bool isZip = fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

                // Reuse already downloaded & validated package when present
                string? preExpectedSha = SelfUpdateValidator.ParseSha256Value(info.ExpectedSha256);
                if (File.Exists(targetFilePath) && HasValidMagicHeader(targetFilePath, isZip))
                {
                    string? reuseExpectedSha = preExpectedSha;
                    if (string.IsNullOrEmpty(reuseExpectedSha) &&
                        !string.IsNullOrWhiteSpace(info.Sha256Url) &&
                        SelfUpdateValidator.IsTrustedUpdateUrl(info.Sha256Url))
                    {
                        try
                        {
                            using var shaClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                            shaClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("KCertManager-SelfUpdater", GetCurrentVersion()));
                            using var shaResp = await shaClient.GetAsync(info.Sha256Url, cancellationToken);
                            if (shaResp.IsSuccessStatusCode)
                            {
                                var shaText = await shaResp.Content.ReadAsStringAsync(cancellationToken);
                                reuseExpectedSha = SelfUpdateValidator.ParseSha256Value(shaText);
                            }
                        }
                        catch { }
                    }

                    bool reuseOk = string.IsNullOrEmpty(reuseExpectedSha) ||
                                   SelfUpdateValidator.VerifyFileSha256(targetFilePath, reuseExpectedSha, out _);
                    if (reuseOk)
                    {
                        var len = new FileInfo(targetFilePath).Length;
                        bool shaVerifiedReuse = !string.IsNullOrEmpty(reuseExpectedSha);
                        progress?.Report(new UpdateInstallProgress
                        {
                            Percentage = 92,
                            DownloadedBytes = len,
                            TotalBytes = len,
                            Stage = "verifying",
                            Message = shaVerifiedReuse
                                ? $"이미 다운로드된 패키지({fileName}) SHA-256 검증 완료"
                                : $"이미 다운로드된 패키지({fileName}) 형식 검증 완료"
                        });
                        return new SelfUpdateResult
                        {
                            Success = true,
                            ShouldShutdownForInstall = false,
                            Sha256Verified = shaVerifiedReuse,
                            DownloadedFilePath = targetFilePath,
                            UpdateLogPath = logPath,
                            Message = $"v{cleanLatest} 업데이트 패키지 준비 완료"
                        };
                    }
                    try { File.Delete(targetFilePath); } catch { }
                }

                progress?.Report(new UpdateInstallProgress
                {
                    Percentage = 2,
                    Stage = "downloading",
                    Message = $"업데이트 서버 연결 중... ({fileName})"
                });

                using var handler = new HttpClientHandler { AllowAutoRedirect = true };
                using var client = new HttpClient(handler);
                client.Timeout = TimeSpan.FromMinutes(10);
                client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("KCertManager-SelfUpdater", GetCurrentVersion()));

                using var response = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return new SelfUpdateResult
                    {
                        Success = false,
                        UpdateLogPath = logPath,
                        Message = $"업데이트 패키지를 다운로드할 수 없습니다 (HTTP {(int)response.StatusCode}). 릴리스에 설치 파일이 아직 업로드되지 않았거나 네트워크를 확인해 주세요."
                    };
                }

                var finalUri = response.RequestMessage?.RequestUri?.AbsoluteUri;
                if (!string.IsNullOrEmpty(finalUri) && !SelfUpdateValidator.IsTrustedUpdateUrl(finalUri))
                {
                    return new SelfUpdateResult
                    {
                        Success = false,
                        UpdateLogPath = logPath,
                        Message = "리디렉션된 다운로드 주소가 신뢰할 수 없는 호스트여서 업데이트를 중단했습니다."
                    };
                }

                var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
                if (contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase))
                {
                    return new SelfUpdateResult
                    {
                        Success = false,
                        UpdateLogPath = logPath,
                        Message = "설치 실행 파일 대신 HTML 페이지가 응답되었습니다. 릴리스 에셋 구성을 확인해 주세요."
                    };
                }

                long totalBytes = response.Content.Headers.ContentLength ?? info.AssetSizeBytes ?? -1L;
                long downloadedBytes = 0;
                string tempPartPath = targetFilePath + ".part";

                await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var localStream = new FileStream(tempPartPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                {
                    var buffer = new byte[65536];
                    int read;
                    var lastReportTime = DateTime.UtcNow;

                    while ((read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                    {
                        await localStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        downloadedBytes += read;

                        if ((DateTime.UtcNow - lastReportTime).TotalMilliseconds >= 80 || downloadedBytes == totalBytes)
                        {
                            lastReportTime = DateTime.UtcNow;
                            int pct = totalBytes > 0
                                ? Math.Clamp((int)Math.Round((double)downloadedBytes / totalBytes * 82.0), 3, 82)
                                : 45;

                            var downloadedMb = downloadedBytes / (1024.0 * 1024.0);
                            var msg = totalBytes > 0
                                ? $"설치 패키지 다운로드 중... ({downloadedMb:F1} MB / {totalBytes / (1024.0 * 1024.0):F1} MB)"
                                : $"설치 패키지 다운로드 중... ({downloadedMb:F1} MB)";

                            progress?.Report(new UpdateInstallProgress
                            {
                                Percentage = pct,
                                DownloadedBytes = downloadedBytes,
                                TotalBytes = Math.Max(0, totalBytes),
                                Stage = "downloading",
                                Message = msg
                            });
                        }
                    }
                }

                progress?.Report(new UpdateInstallProgress
                {
                    Percentage = 88,
                    DownloadedBytes = downloadedBytes,
                    TotalBytes = downloadedBytes,
                    Stage = "verifying",
                    Message = "다운로드된 패키지 형식 및 SHA-256 무결성 검증 중..."
                });

                var fileInfo = new FileInfo(tempPartPath);
                if (!fileInfo.Exists || fileInfo.Length < 4096)
                {
                    try { File.Delete(tempPartPath); } catch { }
                    return new SelfUpdateResult
                    {
                        Success = false,
                        UpdateLogPath = logPath,
                        Message = "다운로드된 업데이트 파일이 손상되었거나 크기가 비정상적입니다."
                    };
                }

                if (!HasValidMagicHeader(tempPartPath, isZip))
                {
                    try { File.Delete(tempPartPath); } catch { }
                    return new SelfUpdateResult
                    {
                        Success = false,
                        UpdateLogPath = logPath,
                        Message = isZip
                            ? "다운로드된 파일이 유효한 ZIP 압축 패키지 형식이 아닙니다."
                            : "다운로드된 파일이 유효한 Windows 설치 프로그램(PE .exe) 형식이 아닙니다."
                    };
                }

                // Real SHA-256 checksum verification (GitHub asset digest or sidecar .sha256 file)
                string? expectedSha256 = preExpectedSha;
                if (string.IsNullOrEmpty(expectedSha256) &&
                    !string.IsNullOrWhiteSpace(info.Sha256Url) &&
                    SelfUpdateValidator.IsTrustedUpdateUrl(info.Sha256Url))
                {
                    try
                    {
                        using var shaResp = await client.GetAsync(info.Sha256Url, cancellationToken);
                        if (shaResp.IsSuccessStatusCode)
                        {
                            var shaText = await shaResp.Content.ReadAsStringAsync(cancellationToken);
                            expectedSha256 = SelfUpdateValidator.ParseSha256Value(shaText);
                        }
                    }
                    catch { }
                }

                bool shaVerified = false;
                if (!string.IsNullOrEmpty(expectedSha256))
                {
                    bool hashOk = SelfUpdateValidator.VerifyFileSha256(tempPartPath, expectedSha256, out var actualHash);
                    if (!hashOk)
                    {
                        try { File.Delete(tempPartPath); } catch { }
                        string expectedPreview = expectedSha256.Length > 12 ? expectedSha256.Substring(0, 12) : expectedSha256;
                        string actualPreview = (actualHash ?? string.Empty).Length > 12 ? actualHash!.Substring(0, 12) : (actualHash ?? string.Empty);
                        return new SelfUpdateResult
                        {
                            Success = false,
                            UpdateLogPath = logPath,
                            Message = $"다운로드 파일의 SHA-256 무결성 검증에 실패했습니다.\n(기대: {expectedPreview}... / 실제: {actualPreview}...)"
                        };
                    }
                    shaVerified = true;
                }

                if (File.Exists(targetFilePath)) File.Delete(targetFilePath);
                File.Move(tempPartPath, targetFilePath);

                return new SelfUpdateResult
                {
                    Success = true,
                    ShouldShutdownForInstall = false,
                    Sha256Verified = shaVerified,
                    DownloadedFilePath = targetFilePath,
                    UpdateLogPath = logPath,
                    Message = shaVerified
                        ? $"v{cleanLatest} 패키지 다운로드 및 SHA-256 검증 완료"
                        : $"v{cleanLatest} 패키지 다운로드 및 형식 검증 완료"
                };
            }
            catch (OperationCanceledException)
            {
                return new SelfUpdateResult
                {
                    Success = false,
                    UpdateLogPath = logPath,
                    Message = "사용자에 의해 자동 업데이트가 취소되었습니다."
                };
            }
            catch (Exception ex)
            {
                return new SelfUpdateResult
                {
                    Success = false,
                    UpdateLogPath = logPath,
                    Message = $"자동 다운로드 중 오류가 발생했습니다: {ex.Message}"
                };
            }
        }

        /// <summary>
        /// 이미 다운로드·검증된 업데이트 패키지를 대상으로 무인 셀프 설치 스크립트를 실행하고 재시작을 준비합니다.
        /// </summary>
        public static SelfUpdateResult ApplyDownloadedPackageAndPrepareRestart(
            AppUpdateInfo info,
            string targetFilePath,
            bool shaVerified,
            IProgress<UpdateInstallProgress>? progress = null)
        {
            var cleanLatest = CleanVersion(info.LatestVersion);
            var workRoot = Path.Combine(Path.GetTempPath(), "KCertManager_AutoUpdate");
            var workDir = Path.GetDirectoryName(targetFilePath) ?? Path.Combine(workRoot, $"v{cleanLatest}");
            var logPath = Path.Combine(workRoot, "update.log");
            LastUpdateLogPath = logPath;

            try
            {
                if (!File.Exists(targetFilePath))
                {
                    return new SelfUpdateResult
                    {
                        Success = false,
                        UpdateLogPath = logPath,
                        Message = "스테이징된 업데이트 패키지를 찾을 수 없습니다. 다시 다운로드해 주세요."
                    };
                }

                bool isZip = targetFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

                progress?.Report(new UpdateInstallProgress
                {
                    Percentage = 95,
                    Stage = "installing",
                    Message = shaVerified
                        ? "SHA-256 검증 통과! 프로그램을 종료하고 셀프 설치를 시작합니다..."
                        : "파일 형식 검증 완료! 프로그램을 종료하고 셀프 설치를 시작합니다..."
                });

                var currentExePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(currentExePath))
                {
                    currentExePath = Process.GetCurrentProcess().MainModule?.FileName
                        ?? Path.Combine(AppContext.BaseDirectory, "KCertManager.exe");
                }

                var currentDir = Path.GetDirectoryName(currentExePath) ?? AppContext.BaseDirectory;
                var currentPid = Environment.ProcessId;
                var psScriptPath = Path.Combine(workDir, "apply_self_update.ps1");

                string? setupExeToRun = null;
                string? extractedPortableDir = null;

                if (!isZip)
                {
                    setupExeToRun = targetFilePath;
                }
                else
                {
                    var extractDir = Path.Combine(workDir, "extracted");
                    SelfUpdateValidator.ExtractZipSafely(targetFilePath, extractDir);
                    var foundSetup = Directory.GetFiles(extractDir, "*setup*.exe", SearchOption.AllDirectories).FirstOrDefault();
                    if (foundSetup != null)
                    {
                        setupExeToRun = foundSetup;
                    }
                    else
                    {
                        extractedPortableDir = extractDir;
                    }
                }

                var psScript = BuildSelfUpdatePowerShellScript(
                    currentPid,
                    currentExePath,
                    currentDir,
                    workDir,
                    logPath,
                    cleanLatest,
                    setupExeToRun,
                    extractedPortableDir);

                // Write UTF-8 with BOM for full Korean path compatibility in Windows PowerShell 5.1
                File.WriteAllText(psScriptPath, psScript, new UTF8Encoding(true));
                SavePendingUpdateMarker(cleanLatest, GetCurrentVersion());

                Process.Start(new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{psScriptPath}\"",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true
                });

                progress?.Report(new UpdateInstallProgress
                {
                    Percentage = 100,
                    Stage = "completed",
                    Message = "셀프 업데이트 설치가 시작되었습니다. 완료 후 새 버전이 자동으로 실행됩니다."
                });

                return new SelfUpdateResult
                {
                    Success = true,
                    ShouldShutdownForInstall = true,
                    Sha256Verified = shaVerified,
                    DownloadedFilePath = targetFilePath,
                    UpdateLogPath = logPath,
                    Message = "셀프 업데이트 설치가 시작되었습니다."
                };
            }
            catch (Exception ex)
            {
                return new SelfUpdateResult
                {
                    Success = false,
                    UpdateLogPath = logPath,
                    Message = $"설치 준비 중 오류가 발생했습니다: {ex.Message}"
                };
            }
        }

        private static string BuildSelfUpdatePowerShellScript(
            int parentPid,
            string currentExePath,
            string currentDir,
            string workDir,
            string logPath,
            string targetVersion,
            string? setupExePath,
            string? portableExtractDir)
        {
            static string Esc(string s) => SelfUpdateValidator.EscapePowerShellSingleQuoted(s);

            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine($"$parentPid = {parentPid}");
            sb.AppendLine($"$currentExe = '{Esc(currentExePath)}'");
            sb.AppendLine($"$currentDir = '{Esc(currentDir)}'");
            sb.AppendLine($"$workDir = '{Esc(workDir)}'");
            sb.AppendLine($"$logFile = '{Esc(logPath)}'");
            sb.AppendLine($"$targetVer = '{Esc(targetVersion)}'");
            sb.AppendLine($"$regPath = 'HKLM:\\{INNO_APP_ID_REG_KEY}'");
            sb.AppendLine($"$regPathCu = 'HKCU:\\{INNO_APP_ID_REG_KEY}'");
            sb.AppendLine();
            sb.AppendLine("function Write-UpdateLog([string]$msg) {");
            sb.AppendLine("  try {");
            sb.AppendLine("    $ts = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')");
            sb.AppendLine("    Add-Content -Path $logFile -Value \"[$ts] $msg\" -Encoding UTF8");
            sb.AppendLine("  } catch {}");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("function Show-UpdateError([string]$msg) {");
            sb.AppendLine("  try {");
            sb.AppendLine("    Add-Type -AssemblyName System.Windows.Forms | Out-Null");
            sb.AppendLine("    [System.Windows.Forms.MessageBox]::Show($msg, 'K-인증서 매니저 셀프 업데이트 안내', 'OK', 'Warning') | Out-Null");
            sb.AppendLine("  } catch {}");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("Write-UpdateLog \"=== Self-update started (target=v$targetVer, parentPid=$parentPid) ===\"");
            sb.AppendLine();
            sb.AppendLine("# 1. Wait up to 30 seconds for running KCertManager.exe to release locks");
            sb.AppendLine("try { Wait-Process -Id $parentPid -Timeout 30 -ErrorAction SilentlyContinue } catch {}");
            sb.AppendLine("Start-Sleep -Milliseconds 800");
            sb.AppendLine();
            sb.AppendLine("try {");

            if (!string.IsNullOrWhiteSpace(setupExePath))
            {
                var innoLogPath = Path.Combine(workDir, "inno_install.log");
                sb.AppendLine($"  $installer = '{Esc(setupExePath)}'");
                sb.AppendLine($"  $innoLog = '{Esc(innoLogPath)}'");
                sb.AppendLine("  $installDir = ''");
                sb.AppendLine("  foreach ($rp in @($regPath, $regPathCu)) {");
                sb.AppendLine("    if (Test-Path $rp) {");
                sb.AppendLine("      $loc = (Get-ItemProperty -Path $rp -Name 'InstallLocation' -ErrorAction SilentlyContinue).InstallLocation");
                sb.AppendLine("      if ($loc) { $installDir = $loc.TrimEnd('\\'); break }");
                sb.AppendLine("    }");
                sb.AppendLine("  }");
                sb.AppendLine("  $setupArgs = @('/SILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS', \"/LOG=$innoLog\")");
                sb.AppendLine("  if ($installDir) { $setupArgs += \"/DIR=$installDir\" }");
                sb.AppendLine("  Write-UpdateLog \"Running installer: $installer $($setupArgs -join ' ')\"");
                sb.AppendLine("  $proc = Start-Process -FilePath $installer -ArgumentList $setupArgs -Wait -PassThru");
                sb.AppendLine("  $exitCode = if ($null -ne $proc) { $proc.ExitCode } else { -1 }");
                sb.AppendLine("  Write-UpdateLog \"Installer finished with exitCode=$exitCode\"");
                sb.AppendLine();
                sb.AppendLine("  # Resolve relaunch executable");
                sb.AppendLine("  $launchExe = $currentExe");
                sb.AppendLine("  foreach ($rp in @($regPath, $regPathCu)) {");
                sb.AppendLine("    if (Test-Path $rp) {");
                sb.AppendLine("      $loc = (Get-ItemProperty -Path $rp -Name 'InstallLocation' -ErrorAction SilentlyContinue).InstallLocation");
                sb.AppendLine("      if ($loc) {");
                sb.AppendLine("        $candidate = Join-Path $loc 'KCertManager.exe'");
                sb.AppendLine("        if (Test-Path $candidate) { $launchExe = $candidate; break }");
                sb.AppendLine("      }");
                sb.AppendLine("    }");
                sb.AppendLine("  }");
                sb.AppendLine("  $defaultPfExe = Join-Path ${env:ProgramFiles} 'K-Certificate Manager\\KCertManager.exe'");
                sb.AppendLine("  if (-not (Test-Path $launchExe) -and (Test-Path $defaultPfExe)) { $launchExe = $defaultPfExe }");
                sb.AppendLine();
                sb.AppendLine("  if ($exitCode -ne 0) {");
                sb.AppendLine("    Write-UpdateLog \"Installation failed or cancelled (exitCode=$exitCode). Relaunching previous version.\"");
                sb.AppendLine("    Show-UpdateError \"새 버전(v$targetVer) 자동 설치가 완료되지 않았습니다 (코드: $exitCode).`n기존 버전으로 다시 실행합니다.`n`n로그 위치: $logFile\"");
                sb.AppendLine("  }");
                sb.AppendLine("  if (Test-Path $launchExe) {");
                sb.AppendLine("    Write-UpdateLog \"Launching: $launchExe\"");
                sb.AppendLine("    Start-Process -FilePath $launchExe -WorkingDirectory (Split-Path $launchExe)");
                sb.AppendLine("  }");
            }
            else if (!string.IsNullOrWhiteSpace(portableExtractDir))
            {
                sb.AppendLine($"  $extractDir = '{Esc(portableExtractDir)}'");
                sb.AppendLine("  $backupExe = \"$currentExe.kcert_bak\"");
                sb.AppendLine("  Write-UpdateLog \"Applying portable update from $extractDir to $currentDir\"");
                sb.AppendLine("  if (Test-Path $currentExe) { Copy-Item -Path $currentExe -Destination $backupExe -Force }");
                sb.AppendLine("  try {");
                sb.AppendLine("    Copy-Item -Path (Join-Path $extractDir '*') -Destination $currentDir -Recurse -Force");
                sb.AppendLine("    if (Test-Path $backupExe) { Remove-Item -Path $backupExe -Force -ErrorAction SilentlyContinue }");
                sb.AppendLine("    Write-UpdateLog 'Portable update copy succeeded.'");
                sb.AppendLine("  } catch {");
                sb.AppendLine("    Write-UpdateLog \"Portable update copy failed: $($_.Exception.Message). Rolling back.\"");
                sb.AppendLine("    if (Test-Path $backupExe) { Move-Item -Path $backupExe -Destination $currentExe -Force }");
                sb.AppendLine("    Show-UpdateError \"포터블 자동 업데이트 중 오류가 발생해 기존 버전으로 복구했습니다.`n`n로그 위치: $logFile\"");
                sb.AppendLine("  }");
                sb.AppendLine("  if (Test-Path $currentExe) {");
                sb.AppendLine("    Start-Process -FilePath $currentExe -WorkingDirectory $currentDir");
                sb.AppendLine("  }");
            }

            sb.AppendLine("} catch {");
            sb.AppendLine("  Write-UpdateLog \"Self-update error: $($_.Exception.Message)\"");
            sb.AppendLine("  Show-UpdateError \"셀프 업데이트 중 오류가 발생했습니다: $($_.Exception.Message)`n`n로그 위치: $logFile\"");
            sb.AppendLine("  if (Test-Path $currentExe) {");
            sb.AppendLine("    Start-Process -FilePath $currentExe -WorkingDirectory (Split-Path $currentExe)");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("# 4. Clean up temporary update workspace (keep update.log for diagnostics)");
            sb.AppendLine("Start-Sleep -Seconds 2");
            sb.AppendLine("try { Remove-Item -Path $workDir -Recurse -Force -ErrorAction SilentlyContinue } catch {}");
            return sb.ToString();
        }

        private static string CleanVersion(string v) => SelfUpdateValidator.NormalizeVersion(v);

        public static bool IsVersionNewer(string latest, string current) => SelfUpdateValidator.IsVersionNewer(latest, current);
    }
}
