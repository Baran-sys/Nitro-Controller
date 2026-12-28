using System;
using System.IO;
using System.Text;
using System.Threading;

namespace NitroController.Core.Configuration;

/// <summary>Same-directory atomic JSON replacement with durable flush. No backup files.</summary>
internal static class AtomicJsonDocumentStore
{
    public static void WriteAtomic(string targetPath, string json, string tempNamePrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(json);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempNamePrefix);

        string? dir = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrWhiteSpace(dir))
            throw new InvalidOperationException($"Configuration path '{targetPath}' has no directory.");
        Directory.CreateDirectory(dir);

        CleanupOrphanTemps(dir, tempNamePrefix);

        string tempFile = Path.Combine(dir, $"{tempNamePrefix}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 4096,
                       FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            RetryWhileInUse(() =>
            {
                if (File.Exists(targetPath))
                    File.Replace(tempFile, targetPath, destinationBackupFileName: null);
                else
                    File.Move(tempFile, targetPath);
                return true;
            });
        }
        catch
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { /* best-effort */ }
            throw;
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { /* best-effort */ }
        }
    }

    public static string ReadAllText(string path) => RetryWhileInUse(() => File.ReadAllText(path));

    /// <summary>Virus scanners, indexers and backup tools hold a freshly written file open for a moment.</summary>
    private static T RetryWhileInUse<T>(Func<T> action)
    {
        const int maxAttempts = 5;
        for (int attempt = 1; ; attempt++)
        {
            try { return action(); }
            // Windows reports the same short lock as either of the two.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < maxAttempts) { Thread.Sleep(25 << (attempt - 1)); }
        }
    }

    public static void CleanupOrphanTemps(string directory, string tempNamePrefix)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            foreach (string path in Directory.EnumerateFiles(directory, $"{tempNamePrefix}.*.tmp"))
            {
                try { File.Delete(path); } catch { /* best-effort */ }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
