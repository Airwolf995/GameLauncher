using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameLauncher.Services
{
    internal sealed class RemoteArtworkCache(string directory, long maxBytes)
    {
        internal static readonly TimeSpan MissingLifetime = TimeSpan.FromHours(24);
        private readonly object _writeLock = new();
        private readonly ConcurrentDictionary<string, DateTime> _memoryHits = new(StringComparer.OrdinalIgnoreCase);

        internal void RecordMemoryHit(Uri uri) => _memoryHits[GetImagePath(uri)] = DateTime.UtcNow;

        internal async Task<(byte[] Bytes, T Image)> LoadAsync<T>(
            Uri uri, Func<Uri, CancellationToken, Task<byte[]>> download,
            Func<byte[], T> decode, CancellationToken ct)
        {
            string path = GetImagePath(uri);
            try
            {
                byte[] cached = await File.ReadAllBytesAsync(path, ct);
                T cachedImage = await Task.Run(() =>
                {
                    T image = decode(cached);
                    MarkAsUsed(path);
                    return image;
                }, ct);
                return (cached, cachedImage);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
            {
                // Fehlende oder beschädigte Dateien werden erst durch ein gültiges Bild ersetzt.
            }

            string missingPath = Path.ChangeExtension(path, ".missing");
            DateTime? retryAfter = GetMissingRetryAfterUtc(missingPath);
            if (retryAfter is { } recorded)
            {
                throw new RememberedNotFoundException(recorded);
            }

            byte[] bytes;
            try
            {
                bytes = await download(uri, ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound && !ct.IsCancellationRequested)
            {
                await Task.Run(() => RememberMissing(missingPath), ct);
                throw;
            }
            T image = await Task.Run(() => decode(bytes), ct);
            ct.ThrowIfCancellationRequested();
            if (bytes.LongLength <= maxBytes)
            {
                await Task.Run(() => Store(path, bytes), ct);
            }
            return (bytes, image);
        }

        private string GetImagePath(Uri uri)
        {
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
            return Path.Combine(directory, key + ".image");
        }

        private static DateTime? GetMissingRetryAfterUtc(string path)
        {
            try
            {
                DateTime retryAfter = File.GetLastWriteTimeUtc(path).Add(MissingLifetime);
                return retryAfter > DateTime.UtcNow ? retryAfter : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static void MarkAsUsed(string path)
        {
            try
            {
                // Das Änderungsdatum dient im Bildcache als Zeitpunkt der letzten Verwendung.
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ein Bild bleibt verwendbar, wenn es parallel aus dem Cache entfernt wurde.
            }
        }

        private static void RememberMissing(string path)
        {
            try
            {
                WriteAtomically(path, []);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Models.Logger.Error("Fehlendes Bild konnte im Festplatten-Cache nicht vermerkt werden", ex);
            }
        }

        internal sealed class RememberedNotFoundException(DateTime retryAfterUtc)
            : HttpRequestException("Das Bild wurde zuletzt mit HTTP 404 beantwortet.", null, HttpStatusCode.NotFound)
        {
            internal DateTime RetryAfterUtc { get; } = retryAfterUtc;
        }

        private void Store(string path, byte[] bytes)
        {
            lock (_writeLock)
            {
                try
                {
                    WriteAtomically(path, bytes);
                    long total = bytes.LongLength;
                    foreach (FileInfo entry in new DirectoryInfo(directory).EnumerateFiles("*.image")
                                 .OrderByDescending(entry => _memoryHits.TryGetValue(entry.FullName, out DateTime used) &&
                                                             used > entry.LastWriteTimeUtc ? used : entry.LastWriteTimeUtc))
                    {
                        if (entry.FullName.Equals(path, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (entry.Length > maxBytes - total)
                        {
                            entry.Delete();
                            _memoryHits.TryRemove(entry.FullName, out _);
                        }
                        else
                        {
                            total += entry.Length;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Models.Logger.Error("Bildcache konnte nicht auf die Festplatte geschrieben oder bereinigt werden", ex);
                }
            }
        }

        internal static void WriteAtomically(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(tempPath, bytes);
                File.Move(tempPath, path, overwrite: true);
            }
            finally
            {
                File.Delete(tempPath);
            }
        }
    }
}
