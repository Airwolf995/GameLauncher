using GameLauncher.Services;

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

    private static int Decode(byte[] bytes) =>
        bytes.Length > 0 ? bytes.Length : throw new FormatException("Ungültiges Bild");

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
