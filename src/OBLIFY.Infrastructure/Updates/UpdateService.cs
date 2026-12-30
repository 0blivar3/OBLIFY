using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OBLIFY.Infrastructure.Updates;

public sealed record AvailableUpdate(Version Version, string FileName, Uri DownloadUri, long Size, string Sha256);

public sealed class UpdateService(HttpClient httpClient)
{
    private static readonly Uri ManifestUri = new("https://github.com/0blivar3/OBLIFY/releases/latest/download/latest.json");
    private const long MaximumPackageSize = 1024L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public async Task<AvailableUpdate?> CheckForUpdateAsync(
        Version currentVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentVersion);

        using var response = await httpClient.GetAsync(
            ManifestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new HttpRequestException("No public OBLIFY release manifest is available yet.", null, response.StatusCode);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > 262144)
            throw new InvalidDataException("The update manifest is unexpectedly large.");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var manifest = await JsonSerializer.DeserializeAsync<UpdateManifest>(
            stream, JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("The update manifest is empty or invalid.");

        if (!string.Equals(manifest.Product, "OBLIFY", StringComparison.Ordinal) ||
            !string.Equals(manifest.Platform, "win-x64", StringComparison.Ordinal))
            throw new InvalidDataException("The update manifest targets an unsupported product or platform.");

        if (!Version.TryParse(manifest.Version, out var latestVersion))
            throw new InvalidDataException("The update manifest contains an invalid version.");

        if (latestVersion <= currentVersion)
            return null;

        var package = manifest.Assets?.SingleOrDefault(asset =>
            string.Equals(asset.Kind, "portable", StringComparison.Ordinal));
        if (package is null)
            throw new InvalidDataException("The update manifest does not contain a portable Windows package.");

        if (string.IsNullOrWhiteSpace(package.File) ||
            !string.Equals(Path.GetFileName(package.File), package.File, StringComparison.Ordinal) ||
            !package.File.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The update package filename in the manifest is invalid.");

        if (!Uri.TryCreate(package.Url, UriKind.Absolute, out var downloadUri) ||
            downloadUri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(downloadUri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            !downloadUri.AbsolutePath.StartsWith(
                "/0blivar3/OBLIFY/releases/download/", StringComparison.Ordinal))
            throw new InvalidDataException("The update package URL is not an approved OBLIFY GitHub release URL.");

        if (package.Size is <= 0 or > MaximumPackageSize)
            throw new InvalidDataException("The update package size is outside the permitted range.");

        if (package.Sha256 is null || package.Sha256.Length != 64 ||
            !package.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("The update package SHA-256 checksum is invalid.");

        return new AvailableUpdate(latestVersion, package.File, downloadUri, package.Size, package.Sha256);
    }

    public async Task<string> DownloadUpdatePackageAsync(
        AvailableUpdate update,
        string updateDirectory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ArgumentException.ThrowIfNullOrWhiteSpace(updateDirectory);
        Directory.CreateDirectory(updateDirectory);

        var destinationPath = Path.Combine(updateDirectory, update.FileName);
        var temporaryPath = destinationPath + ".download";
        try
        {
            using var response = await httpClient.GetAsync(
                update.DownloadUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is long contentLength &&
                contentLength != update.Size)
                throw new InvalidDataException("The downloaded update package size does not match the release manifest.");

            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var output = new FileStream(
                temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[81920];
                long totalBytes = 0;
                int bytesRead;
                while ((bytesRead = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    totalBytes += bytesRead;
                    if (totalBytes > update.Size || totalBytes > MaximumPackageSize)
                        throw new InvalidDataException("The update package download exceeded its declared size.");

                    await output.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    progress?.Report((double)totalBytes / update.Size);
                }

                if (totalBytes != update.Size)
                    throw new InvalidDataException("The update package download is incomplete.");
                await output.FlushAsync(cancellationToken);
            }

            byte[] actualHash;
            await using (var verificationStream = new FileStream(
                temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                actualHash = await SHA256.HashDataAsync(verificationStream, cancellationToken);
            }

            var expectedHash = Convert.FromHexString(update.Sha256);
            if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
                throw new InvalidDataException("The update package SHA-256 checksum does not match the release manifest.");

            File.Move(temporaryPath, destinationPath, overwrite: true);
            return destinationPath;
        }
        catch
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            throw;
        }
    }

    public static Process StartInPlaceUpdate(
        string packagePath,
        string updateDirectory,
        string installDirectory,
        string executablePath,
        int processId)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("OBLIFY's in-place updater is currently available on Windows x64 only.");

        var package = Path.GetFullPath(packagePath);
        var updates = Path.GetFullPath(updateDirectory);
        var install = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory));
        var executable = Path.GetFullPath(executablePath);
        if (!File.Exists(package) || !package.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The verified OBLIFY update package could not be found.");
        if (!File.Exists(executable) || !string.Equals(
                Path.GetDirectoryName(executable), install, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The OBLIFY installation directory could not be validated.");
        if (processId <= 0 || processId == Environment.ProcessId)
            throw new ArgumentOutOfRangeException(nameof(processId));

        Directory.CreateDirectory(updates);
        var scriptPath = Path.Combine(updates, "apply-update.ps1");
        File.WriteAllText(scriptPath, InPlaceUpdateScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-WaitForPid");
        startInfo.ArgumentList.Add(processId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-PackagePath");
        startInfo.ArgumentList.Add(package);
        startInfo.ArgumentList.Add("-UpdateDirectory");
        startInfo.ArgumentList.Add(updates);
        startInfo.ArgumentList.Add("-InstallDirectory");
        startInfo.ArgumentList.Add(install);
        startInfo.ArgumentList.Add("-ExecutablePath");
        startInfo.ArgumentList.Add(executable);

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows could not start the OBLIFY update helper.");
    }

    private const string InPlaceUpdateScript = """
param(
    [Parameter(Mandatory = $true)][int]$WaitForPid,
    [Parameter(Mandatory = $true)][string]$PackagePath,
    [Parameter(Mandatory = $true)][string]$UpdateDirectory,
    [Parameter(Mandatory = $true)][string]$InstallDirectory,
    [Parameter(Mandatory = $true)][string]$ExecutablePath
)
$ErrorActionPreference = 'Stop'
$stage = Join-Path $UpdateDirectory ('stage-' + [guid]::NewGuid().ToString('N'))
$backup = Join-Path $UpdateDirectory ('backup-' + [guid]::NewGuid().ToString('N'))
$log = Join-Path $UpdateDirectory 'last-update.log'
$backupReady = $false
try {
    while (Get-Process -Id $WaitForPid -ErrorAction SilentlyContinue) {
        Start-Sleep -Milliseconds 400
    }

    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    Expand-Archive -LiteralPath $PackagePath -DestinationPath $stage -Force
    if (-not (Test-Path -LiteralPath (Join-Path $stage 'OBLIFY.exe'))) {
        throw 'The update archive does not contain OBLIFY.exe at its root.'
    }

    New-Item -ItemType Directory -Path $backup -Force | Out-Null
    Get-ChildItem -LiteralPath $InstallDirectory -Force |
        Copy-Item -Destination $backup -Recurse -Force
    $backupReady = $true

    try {
        Get-ChildItem -LiteralPath $InstallDirectory -Force |
            Remove-Item -Recurse -Force
        Copy-Item -Path (Join-Path $stage '*') -Destination $InstallDirectory -Recurse -Force
    }
    catch {
        Get-ChildItem -LiteralPath $backup -Force |
            Copy-Item -Destination $InstallDirectory -Recurse -Force
        throw
    }

    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue
    Start-Process -FilePath $ExecutablePath -WorkingDirectory $InstallDirectory
    Add-Content -LiteralPath $log -Value ('Updated successfully: ' + (Get-Date -Format o))
}
catch {
    if ($backupReady -and (Test-Path -LiteralPath $backup)) {
        Get-ChildItem -LiteralPath $backup -Force -ErrorAction SilentlyContinue |
            Copy-Item -Destination $InstallDirectory -Recurse -Force -ErrorAction SilentlyContinue
    }
    Add-Content -LiteralPath $log -Value ('Update failed: ' + $_.Exception.Message)
    try {
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.MessageBox]::Show(
            ('OBLIFY could not finish updating. Your previous files were restored when possible.' + [Environment]::NewLine + $_.Exception.Message + [Environment]::NewLine + 'Log: ' + $log),
            'OBLIFY Update',
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Error
        ) | Out-Null
    }
    catch { }
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
""";

    private sealed class UpdateManifest
    {
        [JsonPropertyName("product")] public string? Product { get; init; }
        [JsonPropertyName("version")] public string? Version { get; init; }
        [JsonPropertyName("platform")] public string? Platform { get; init; }
        [JsonPropertyName("assets")] public List<UpdateAsset>? Assets { get; init; }
    }

    private sealed class UpdateAsset
    {
        [JsonPropertyName("kind")] public string? Kind { get; init; }
        [JsonPropertyName("file")] public string? File { get; init; }
        [JsonPropertyName("url")] public string? Url { get; init; }
        [JsonPropertyName("size")] public long Size { get; init; }
        [JsonPropertyName("sha256")] public string? Sha256 { get; init; }
    }
}
