using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameLauncher.Services
{
    internal sealed class RemoteArtworkCache(string directory, long maxBytes)
    {
        private readonly object _writeLock = new();

        internal async Task<(byte[] Bytes, T Image)> LoadAsync<T>(
            Uri uri, Func<Uri, CancellationToken, Task<byte[]>> download,
            Func<byte[], T> decode, CancellationToken ct)
        {
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
            string path = Path.Combine(directory, key + ".image");
            try
            {
                byte[] cached = await File.ReadAllBytesAsync(path, ct);
                return (cached, await Task.Run(() => decode(cached), ct));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
            {
                // Fehlende oder beschädigte Dateien werden erst durch ein gültiges Bild ersetzt.
            }

            byte[] bytes = await download(uri, ct);
            T image = await Task.Run(() => decode(bytes), ct);
            ct.ThrowIfCancellationRequested();
            if (bytes.LongLength <= maxBytes)
            {
                await Task.Run(() => Store(path, bytes), ct);
            }
            return (bytes, image);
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
                                 .OrderByDescending(entry => entry.LastWriteTimeUtc))
                    {
                        if (entry.FullName.Equals(path, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (entry.Length > maxBytes - total)
                        {
                            entry.Delete();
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
