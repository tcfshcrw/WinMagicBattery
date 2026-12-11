using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace MagicKeyboardMonitor
{
    public sealed class UpdateCheckResult
    {
        public bool IsUpdateAvailable { get; init; }
        public string CurrentVersion { get; init; } = "0.0.0.0";
        public string LatestVersion { get; init; } = string.Empty;
        public string LatestTag { get; init; } = string.Empty;
        public string? DownloadUrl { get; init; }
        public string? ReleasePageUrl { get; init; }
        public string? ErrorMessage { get; init; }
    }

    public static class UpdateService
    {
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/tcfshcrw/WinMagicBattery/releases/latest";

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("WinMagicBattery/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public static string GetCurrentVersionString()
        {
            var assembly = Assembly.GetExecutingAssembly();
            string? infoVer = assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion;

            if (!string.IsNullOrWhiteSpace(infoVer))
            {
                int plusIndex = infoVer.IndexOf('+');
                return plusIndex >= 0 ? infoVer[..plusIndex] : infoVer;
            }

            return assembly.GetName().Version?.ToString() ?? "0.0.0.0";
        }

        public static async Task<UpdateCheckResult> CheckForUpdateAsync()
        {
            string currentStr = GetCurrentVersionString();

            try
            {
                using var response = await Http.GetAsync(LatestReleaseApiUrl);
                if (!response.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult
                    {
                        CurrentVersion = currentStr,
                        ErrorMessage = $"GitHub API returned {(int)response.StatusCode} ({response.ReasonPhrase})."
                    };
                }

                string json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? string.Empty : string.Empty;
                string releaseUrl = root.TryGetProperty("html_url", out var htmlProp) ? htmlProp.GetString() ?? string.Empty : string.Empty;
                string latestStr = tag.TrimStart('v', 'V');

                string? downloadUrl = null;
                if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        string name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? string.Empty : string.Empty;
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            downloadUrl = asset.TryGetProperty("browser_download_url", out var urlProp) ? urlProp.GetString() : null;
                            if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                            {
                                break;
                            }
                        }
                    }
                }

                bool isNewer = Version.TryParse(latestStr, out var latestVer)
                            && Version.TryParse(currentStr, out var currentVer)
                            && latestVer > currentVer;

                return new UpdateCheckResult
                {
                    IsUpdateAvailable = isNewer,
                    CurrentVersion = currentStr,
                    LatestVersion = latestStr,
                    LatestTag = tag,
                    DownloadUrl = downloadUrl,
                    ReleasePageUrl = releaseUrl
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = currentStr,
                    ErrorMessage = ex.Message
                };
            }
        }

        public static async Task<bool> DownloadAndLaunchUpdaterAsync(string downloadUrl)
        {
            string updateRoot = Path.Combine(Path.GetTempPath(), "WinMagicBattery_Update");
            string zipPath = Path.Combine(updateRoot, "update.zip");
            string stagedExePath = Path.Combine(updateRoot, "WinMagicBattery.exe");
            string scriptPath = Path.Combine(updateRoot, "apply_update.ps1");

            if (Directory.Exists(updateRoot))
            {
                Directory.Delete(updateRoot, recursive: true);
            }
            Directory.CreateDirectory(updateRoot);

            using (var stream = await Http.GetStreamAsync(downloadUrl))
            using (var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await stream.CopyToAsync(fileStream);
            }

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry? exeEntry = null;
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    if (entry.Name.Equals("WinMagicBattery.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        exeEntry = entry;
                        break;
                    }

                    if (exeEntry == null && entry.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        exeEntry = entry;
                    }
                }

                if (exeEntry == null)
                {
                    throw new InvalidDataException("No executable found in the update archive.");
                }

                exeEntry.ExtractToFile(stagedExePath, overwrite: true);
            }

            string targetDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string preferredExe = Path.Combine(targetDir, "WinMagicBattery.exe");
            string targetExe = !string.IsNullOrWhiteSpace(Environment.ProcessPath)
                && Environment.ProcessPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? Environment.ProcessPath
                : preferredExe;
            int currentPid = Environment.ProcessId;

            string script = $@"
$ErrorActionPreference = 'SilentlyContinue'
Wait-Process -Id {currentPid} -Timeout 15
Start-Sleep -Milliseconds 500
Copy-Item -Path '{EscapePsSingleQuotes(stagedExePath)}' -Destination '{EscapePsSingleQuotes(targetExe)}' -Force
Start-Process -FilePath '{EscapePsSingleQuotes(targetExe)}'
Start-Sleep -Seconds 2
Remove-Item -Path '{EscapePsSingleQuotes(updateRoot)}' -Recurse -Force
";
            await File.WriteAllTextAsync(scriptPath, script, Encoding.UTF8);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };

            Process.Start(psi);
            return true;
        }

        private static string EscapePsSingleQuotes(string value)
        {
            return value.Replace("'", "''");
        }
    }
}
