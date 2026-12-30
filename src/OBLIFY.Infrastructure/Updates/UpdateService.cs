using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OBLIFY.Infrastructure.Updates;

public sealed record AvailableUpdate(Version Version, string FileName, Uri DownloadUri, long Size, string Sha256);

public sealed class UpdateService(HttpClient httpClient)
{
    private static readonly Uri ManifestUri = new("https://github.com/0blivar3/OBLIFY/releases/latest/download/latest.json");
    private const long MaximumInstallerSize = 1024L * 1024 * 1024;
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

        var installer = manifest.Assets?.SingleOrDefault(asset =>
            string.Equals(asset.Kind, "installer", StringComparison.Ordinal));
        if (installer is null)
            throw new InvalidDataException("The update manifest does not contain a Windows installer.");

        if (string.IsNullOrWhiteSpace(installer.File) ||
            !string.Equals(Path.GetFileName(installer.File), installer.File, StringComparison.Ordinal) ||
            !installer.File.EndsWith("-win-x64-setup.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The installer filename in the update manifest is invalid.");

        if (!Uri.TryCreate(installer.Url, UriKind.Absolute, out var downloadUri) ||
            downloadUri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(downloadUri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            !downloadUri.AbsolutePath.StartsWith(
                "/0blivar3/OBLIFY/releases/download/", StringComparison.Ordinal))
            throw new InvalidDataException("The installer URL is not an approved OBLIFY GitHub release URL.");

        if (installer.Size is <= 0 or > MaximumInstallerSize)
            throw new InvalidDataException("The installer size is outside the permitted range.");

        if (installer.Sha256 is null || installer.Sha256.Length != 64 ||
            !installer.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("The installer SHA-256 checksum is invalid.");

        return new AvailableUpdate(latestVersion, installer.File, downloadUri, installer.Size, installer.Sha256);
    }

    public async Task<string> DownloadInstallerAsync(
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
                throw new InvalidDataException("The downloaded installer size does not match the release manifest.");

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
                    if (totalBytes > update.Size || totalBytes > MaximumInstallerSize)
                        throw new InvalidDataException("The installer download exceeded its declared size.");

                    await output.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    progress?.Report((double)totalBytes / update.Size);
                }

                if (totalBytes != update.Size)
                    throw new InvalidDataException("The installer download is incomplete.");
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
                throw new InvalidDataException("The installer SHA-256 checksum does not match the release manifest.");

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

    public static Process StartInstaller(string installerPath)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("OBLIFY's in-app installer is currently available on Windows x64 only.");

        var fullPath = Path.GetFullPath(installerPath);
        if (!File.Exists(fullPath) || !fullPath.EndsWith("-win-x64-setup.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The verified OBLIFY installer could not be found.");

        return Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true })
            ?? throw new InvalidOperationException("Windows could not start the OBLIFY installer.");
    }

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
