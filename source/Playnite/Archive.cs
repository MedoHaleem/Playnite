using Playnite.Common;
using SharpCompress.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite
{
    public static class Archive
    {
        // Compressing these again takes most of the time and doesn't make them any smaller.
        private static readonly HashSet<string> compressedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif", ".jxl",
            ".mp4", ".webm", ".mkv", ".mp3", ".ogg", ".m4a", ".flac",
            ".zip", ".7z", ".rar", ".gz"
        };

        public static List<string> GetArchiveFiles(string archivePath)
        {
            using (var archive = ArchiveFactory.Open(archivePath))
            {
                return archive.Entries.Where(a => !a.IsDirectory).Select(a => a.Key).ToList();
            }
        }

        public static Tuple<Stream, IDisposable> GetEntryStream(string archivePath, string entryName)
        {
            var archive = ArchiveFactory.Open(archivePath);
            var entry = archive.Entries.FirstOrDefault(a => a.Key == entryName);
            if (entry == null)
            {
                archive.Dispose();
                return null;
            }

            return new Tuple<Stream, IDisposable>(entry.OpenEntryStream(), archive);
        }

        private static CompressionLevel GetCompressionLevel(string file)
        {
            return compressedFiles.Contains(Path.GetExtension(file)) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
        }

        public static void CreateEntryFromDirectory(this ZipArchive archive, string directory, string entryName, CancellationToken cancelToken)
        {
            if (cancelToken.IsCancellationRequested)
            {
                return;
            }

            foreach (var file in Directory.GetFiles(directory))
            {
                if (cancelToken.IsCancellationRequested)
                {
                    return;
                }

                archive.CreateEntryFromFile(Paths.FixPathLength(file), Path.Combine(entryName, Path.GetFileName(file)), GetCompressionLevel(file));
            }

            if (cancelToken.IsCancellationRequested)
            {
                return;
            }

            foreach (var dir in Directory.GetDirectories(directory))
            {
                if (cancelToken.IsCancellationRequested)
                {
                    return;
                }

                CreateEntryFromDirectory(archive, dir, Path.Combine(entryName, Path.GetFileName(dir)), cancelToken);
            }
        }
    }
}
