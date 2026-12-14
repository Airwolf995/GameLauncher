using GameLauncher.Services;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace GameLauncher.Tests;

public sealed class RemoteArtworkCacheTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("launcher-artwork-").FullName;
    private static readonly Uri Banner = new("https://example.test/cover.jpg");

    [Fact]
    public async Task ValidImageIsAvailableAfterCacheRestartWithoutDownloading()
    {
        await new RemoteArtworkCache(_directory, 100).LoadAsync(
            Banner, (_, _) => Task.FromResult(new byte[] { 1, 2, 3 }), Decode, default);

        var (bytes, _) = await new RemoteArtworkCache(_directory, 100).LoadAsync(
            Banner, (_, _) => throw new InvalidOperationException("Kein Netzwerk verfügbar"), Decode, default);

        Assert.Equal(new byte[] { 1, 2, 3 }, bytes);
    }

    [Fact]
    public async Task InvalidDownloadIsNotStoredAndCorruptFileIsReplaced()
    {
        var cache = new RemoteArtworkCache(_directory, 100);
        await Assert.ThrowsAsync<FormatException>(() => cache.LoadAsync(
            Banner, (_, _) => Task.FromResult(Array.Empty<byte>()), Decode, default));
        Assert.Empty(Directory.GetFiles(_directory));

        await cache.LoadAsync(Banner, (_, _) => Task.FromResult(new byte[] { 1 }), Decode, default);
        string path = Assert.Single(Directory.GetFiles(_directory));
        await File.WriteAllBytesAsync(path, []);

        await cache.LoadAsync(Banner, (_, _) => Task.FromResult(new byte[] { 2 }), Decode, default);
        Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task CacheRemovesOlderFilesWhenBudgetIsExceeded()
    {
        var cache = new RemoteArtworkCache(_directory, 4);
        await cache.LoadAsync(Banner, (_, _) => Task.FromResult(new byte[] { 1, 2, 3 }), Decode, default);

        await cache.LoadAsync(new Uri(Banner, "other.jpg"),
            (_, _) => Task.FromResult(new byte[] { 4, 5, 6 }), Decode, default);

        string path = Assert.Single(Directory.GetFiles(_directory));
        Assert.Equal(new byte[] { 4, 5, 6 }, await File.ReadAllBytesAsync(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecentlyUsedImageSurvivesEviction(bool memoryHit)
    {
        var cache = new RemoteArtworkCache(_directory, 6);
        Uri lessUsed = new(Banner, "less-used.jpg");
        Uri newest = new(Banner, "newest.jpg");
        await cache.LoadAsync(Banner, Download, Decode, default);
        await cache.LoadAsync(lessUsed, Download, Decode, default);
        File.SetLastWriteTimeUtc(GetFile(Banner), DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(GetFile(lessUsed), DateTime.UtcNow.AddDays(-1));

        if (memoryHit)
        {
            cache.RecordMemoryHit(Banner);
        }
        else
        {
            await cache.LoadAsync(Banner, (_, _) => throw new InvalidOperationException("Unerwarteter Download"), Decode, default);
        }

        await cache.LoadAsync(newest, Download, Decode, default);
        Assert.True(File.Exists(GetFile(Banner)));
        Assert.False(File.Exists(GetFile(lessUsed)));
        Assert.True(File.Exists(GetFile(newest)));

        string GetFile(Uri uri) => Path.Combine(_directory,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri))) + ".image");

        static Task<byte[]> Download(Uri _, CancellationToken ct) => Task.FromResult(new byte[] { 1, 2, 3 });
    }

    [Fact]
    public async Task MissingImageIsRememberedAcrossRestartsUntilItExpires()
    {
        var cache = new RemoteArtworkCache(_directory, 100);
        await Assert.ThrowsAsync<HttpRequestException>(() => cache.LoadAsync(Banner,
            (_, _) => throw new HttpRequestException("Nicht gefunden", null, HttpStatusCode.NotFound), Decode, default));

        var reopened = new RemoteArtworkCache(_directory, 100);
        var missing = await Assert.ThrowsAsync<RemoteArtworkCache.RememberedNotFoundException>(() =>
            reopened.LoadAsync(Banner, (_, _) => throw new InvalidOperationException("Unerwarteter Download"), Decode, default));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        string marker = Assert.Single(Directory.GetFiles(_directory, "*.missing"));
        File.SetLastWriteTimeUtc(marker, DateTime.UtcNow.AddHours(-25));
        var (bytes, _) = await reopened.LoadAsync(Banner, (_, _) => Task.FromResult(new byte[] { 1 }), Decode, default);
        Assert.Equal(new byte[] { 1 }, bytes);
    }

    [Fact]
    public async Task TemporaryNetworkFailureIsNotRememberedAcrossRestarts()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => new RemoteArtworkCache(_directory, 100).LoadAsync(
            Banner, (_, _) => throw new HttpRequestException("Nicht erreichbar", null, HttpStatusCode.ServiceUnavailable),
            Decode, default));

        var (bytes, _) = await new RemoteArtworkCache(_directory, 100)
            .LoadAsync(Banner, (_, _) => Task.FromResult(new byte[] { 1 }), Decode, default);
        Assert.Equal(new byte[] { 1 }, bytes);
    }

    private static int Decode(byte[] bytes) =>
        bytes.Length > 0 ? bytes.Length : throw new FormatException("Ungültiges Bild");

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
