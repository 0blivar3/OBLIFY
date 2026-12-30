using Xunit;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using OBLIFY.Infrastructure.Updates;

namespace OBLIFY.Infrastructure.Tests;

public sealed class UpdateServiceTests
{
    [Fact]
    public async Task CheckForUpdateReturnsNewerVerifiedReleaseMetadata()
    {
        var installer = Encoding.UTF8.GetBytes("test-installer-payload");
        var hash = Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(installer.Length, hash));
        var service = new UpdateService(client);

        var update = await service.CheckForUpdateAsync(new Version(0, 1, 0));

        Assert.NotNull(update);
        Assert.Equal(new Version(0, 2, 0), update.Version);
        Assert.Equal("OBLIFY-0.2.0-win-x64-setup.exe", update.FileName);
        Assert.Equal(installer.Length, update.Size);
        Assert.Equal(hash, update.Sha256);
    }

    [Fact]
    public async Task CheckForUpdateReturnsNullWhenInstalledVersionIsCurrent()
    {
        var installer = Encoding.UTF8.GetBytes("test-installer-payload");
        var hash = Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(installer.Length, hash));
        var service = new UpdateService(client);

        var update = await service.CheckForUpdateAsync(new Version(0, 2, 0));

        Assert.Null(update);
    }

    [Fact]
    public async Task CheckForUpdateRejectsInstallerUrlsOutsideOfficialRepository()
    {
        var installer = Encoding.UTF8.GetBytes("test-installer-payload");
        var hash = Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant();
        var manifest = CreateManifest(installer.Length, hash)
            .Replace("https://github.com/0blivar3/OBLIFY/", "https://example.com/", StringComparison.Ordinal);
        using var client = CreateClient(manifest);
        var service = new UpdateService(client);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => service.CheckForUpdateAsync(new Version(0, 1, 0)));
    }

    [Fact]
    public async Task DownloadInstallerVerifiesSha256BeforePublishingFile()
    {
        var installer = Encoding.UTF8.GetBytes("verified-installer-payload");
        var hash = Convert.ToHexString(SHA256.HashData(installer)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(installer.Length, hash), installer);
        var service = new UpdateService(client);
        var update = await service.CheckForUpdateAsync(new Version(0, 1, 0));
        Assert.NotNull(update);

        var directory = Path.Combine(Path.GetTempPath(), "OBLIFY-update-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var path = await service.DownloadInstallerAsync(update, directory);

            Assert.True(File.Exists(path));
            Assert.Equal(installer, await File.ReadAllBytesAsync(path));
            Assert.False(File.Exists(path + ".download"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadInstallerRejectsChecksumMismatchAndCleansPartialFile()
    {
        var installer = Encoding.UTF8.GetBytes("tampered-installer-payload");
        var expected = Encoding.UTF8.GetBytes("different-installer-payload");
        var hash = Convert.ToHexString(SHA256.HashData(expected)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(installer.Length, hash), installer);
        var service = new UpdateService(client);
        var update = await service.CheckForUpdateAsync(new Version(0, 1, 0));
        Assert.NotNull(update);

        var directory = Path.Combine(Path.GetTempPath(), "OBLIFY-update-tests", Guid.NewGuid().ToString("N"));
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadInstallerAsync(update, directory));
            Assert.Empty(Directory.Exists(directory) ? Directory.GetFiles(directory) : Array.Empty<string>());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static HttpClient CreateClient(string manifest, byte[]? installer = null) =>
        new(new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri?.AbsolutePath.EndsWith("/latest.json", StringComparison.Ordinal) == true)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json")
                };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(installer ?? [])
            };
        }));

    private static string CreateManifest(long size, string sha256) =>
        $$"""
        {
          "product": "OBLIFY",
          "version": "0.2.0",
          "platform": "win-x64",
          "assets": [
            {
              "kind": "installer",
              "file": "OBLIFY-0.2.0-win-x64-setup.exe",
              "url": "https://github.com/0blivar3/OBLIFY/releases/download/v0.2.0/OBLIFY-0.2.0-win-x64-setup.exe",
              "size": {{size}},
              "sha256": "{{sha256}}"
            }
          ]
        }
        """;

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responseFactory(request));
    }
}
