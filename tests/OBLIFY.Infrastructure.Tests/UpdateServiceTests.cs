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
        var package = Encoding.UTF8.GetBytes("test-package-payload");
        var hash = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(package.Length, hash));
        var service = new UpdateService(client);

        var update = await service.CheckForUpdateAsync(new Version(0, 1, 0));

        Assert.NotNull(update);
        Assert.Equal(new Version(0, 2, 0), update.Version);
        Assert.Equal("OBLIFY-0.2.0-win-x64.zip", update.FileName);
        Assert.Equal(package.Length, update.Size);
        Assert.Equal(hash, update.Sha256);
    }

    [Fact]
    public async Task CheckForUpdateReturnsNullWhenInstalledVersionIsCurrent()
    {
        var package = Encoding.UTF8.GetBytes("test-package-payload");
        var hash = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(package.Length, hash));
        var service = new UpdateService(client);

        var update = await service.CheckForUpdateAsync(new Version(0, 2, 0));

        Assert.Null(update);
    }

    [Fact]
    public async Task CheckForUpdateRejectsPackageUrlsOutsideOfficialRepository()
    {
        var package = Encoding.UTF8.GetBytes("test-package-payload");
        var hash = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        var manifest = CreateManifest(package.Length, hash)
            .Replace("https://github.com/0blivar3/OBLIFY/", "https://example.com/", StringComparison.Ordinal);
        using var client = CreateClient(manifest);
        var service = new UpdateService(client);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => service.CheckForUpdateAsync(new Version(0, 1, 0)));
    }

    [Fact]
    public async Task DownloadPackageVerifiesSha256BeforePublishingFile()
    {
        var package = Encoding.UTF8.GetBytes("verified-package-payload");
        var hash = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(package.Length, hash), package);
        var service = new UpdateService(client);
        var update = await service.CheckForUpdateAsync(new Version(0, 1, 0));
        Assert.NotNull(update);

        var directory = Path.Combine(Path.GetTempPath(), "OBLIFY-update-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var path = await service.DownloadUpdatePackageAsync(update, directory);

            Assert.True(File.Exists(path));
            Assert.Equal(package, await File.ReadAllBytesAsync(path));
            Assert.False(File.Exists(path + ".download"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadPackageRejectsChecksumMismatchAndCleansPartialFile()
    {
        var package = Encoding.UTF8.GetBytes("tampered-package-payload");
        var expected = Encoding.UTF8.GetBytes("different-package-payload");
        var hash = Convert.ToHexString(SHA256.HashData(expected)).ToLowerInvariant();
        using var client = CreateClient(CreateManifest(package.Length, hash), package);
        var service = new UpdateService(client);
        var update = await service.CheckForUpdateAsync(new Version(0, 1, 0));
        Assert.NotNull(update);

        var directory = Path.Combine(Path.GetTempPath(), "OBLIFY-update-tests", Guid.NewGuid().ToString("N"));
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => service.DownloadUpdatePackageAsync(update, directory));
            Assert.Empty(Directory.Exists(directory) ? Directory.GetFiles(directory) : Array.Empty<string>());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static HttpClient CreateClient(string manifest, byte[]? package = null) =>
        new(new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri?.AbsolutePath.EndsWith("/latest.json", StringComparison.Ordinal) == true)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(manifest, Encoding.UTF8, "application/json")
                };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(package ?? [])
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
              "kind": "portable",
              "file": "OBLIFY-0.2.0-win-x64.zip",
              "url": "https://github.com/0blivar3/OBLIFY/releases/download/v0.2.0/OBLIFY-0.2.0-win-x64.zip",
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
