using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Security.Cryptography;
using Playnite.SDK;
using System.Diagnostics;
using Playnite.Native;
using System.Runtime.InteropServices;

namespace Playnite.Common
{
    public enum FileSystemItem
    {
        File,
        Directory
    }

    public static partial class FileSystem
    {
        private static ILogger logger = LogManager.GetLogger();

        public static void CreateDirectory(string path)
        {
            CreateDirectory(path, false);
        }

        public static void CreateDirectory(string path, bool clean)
        {
            var directory = Paths.FixPathLength(path);
            if (string.IsNullOrEmpty(directory))
            {
                return;
            }

            if (Directory.Exists(directory))
            {
                if (clean)
                {
                    DeleteDirectory(directory, true);
                }
                else
                {
                    return;
                }
            }

            Directory.CreateDirectory(directory);
        }

        public static void PrepareSaveFile(string path)
        {
            path = Paths.FixPathLength(path);
            CreateDirectory(Path.GetDirectoryName(path));
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        public static bool IsDirectoryEmpty(string path)
        {
            path = Paths.FixPathLength(path);
            if (Directory.Exists(path))
            {
                return !Directory.EnumerateFileSystemEntries(path).Any();
            }
            else
            {
                return true;
            }
        }

        public static void DeleteFile(string path)
        {
            path = Paths.FixPathLength(path);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        public static void CreateFile(string path)
        {
            path = Paths.FixPathLength(path);
            FileSystem.PrepareSaveFile(path);
            File.Create(path).Dispose();
        }

        public static void CopyFile(string sourcePath, string targetPath, bool overwrite = true)
        {
            sourcePath = Paths.FixPathLength(sourcePath);
            targetPath = Paths.FixPathLength(targetPath);
            logger.Debug($"Copying file {sourcePath} to {targetPath}");
            PrepareSaveFile(targetPath);
            File.Copy(sourcePath, targetPath, overwrite);
        }

        public static void DeleteDirectory(string path)
        {
            path = Paths.FixPathLength(path, true); // we need to force prefix because otherwise recursive delete will fail if some nested path is too long
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }

        public static void DeleteDirectory(string path, bool includeReadonly)
        {
            path = Paths.FixPathLength(path);
            if (!Directory.Exists(path))
            {
                return;
            }

            if (includeReadonly)
            {
                foreach (var s in Directory.GetDirectories(path))
                {
                    DeleteDirectory(s, true);
                }

                foreach (var f in Directory.GetFiles(path))
                {
                    var file = Paths.FixPathLength(f);
                    var attr = File.GetAttributes(file);
                    if ((attr & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                    {
                        File.SetAttributes(file, attr ^ FileAttributes.ReadOnly);
                    }

                    File.Delete(file);
                }

                var dirAttr = File.GetAttributes(path);
                if ((dirAttr & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                {
                    File.SetAttributes(path, dirAttr ^ FileAttributes.ReadOnly);
                }

                Directory.Delete(path, false);
            }
            else
            {
                DeleteDirectory(path);
            }
        }

        public static bool CanWriteToFolder(string folder)
        {
            folder = Paths.FixPathLength(folder);
            try
            {
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                using (var stream = File.Create(Path.Combine(folder, Path.GetRandomFileName()), 1, FileOptions.DeleteOnClose))
                {
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string ReadFileAsStringSafe(string path, int retryAttempts = 5)
        {
            path = Paths.FixPathLength(path);
            IOException ioException = null;
            for (int i = 0; i < retryAttempts; i++)
            {
                try
                {
                    return File.ReadAllText(path);
                }
                catch (IOException exc)
                {
                    logger.Debug($"Can't read from file, trying again. {path}");
                    ioException = exc;
                    Task.Delay(500).Wait();
                }
            }

            throw new IOException($"Failed to read {path}", ioException);
        }

        public static byte[] ReadFileAsBytesSafe(string path, int retryAttempts = 5)
        {
            path = Paths.FixPathLength(path);
            IOException ioException = null;
            for (int i = 0; i < retryAttempts; i++)
            {
                try
                {
                    return File.ReadAllBytes(path);
                }
                catch (IOException exc)
                {
                    logger.Debug($"Can't read from file, trying again. {path}");
                    ioException = exc;
                    Task.Delay(500).Wait();
                }
            }

            throw new IOException($"Failed to read {path}", ioException);
        }

        public static Stream CreateWriteFileStreamSafe(string path, int retryAttempts = 5)
        {
            path = Paths.FixPathLength(path);
            IOException ioException = null;
            for (int i = 0; i < retryAttempts; i++)
            {
                try
                {
                    return new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
                }
                catch (IOException exc)
                {
                    logger.Debug($"Can't open write file stream, trying again. {path}");
                    ioException = exc;
                    Task.Delay(500).Wait();
                }
            }

            throw new IOException($"Failed to read {path}", ioException);
        }

        public static Stream OpenReadFileStreamSafe(string path, int retryAttempts = 5)
        {
            path = Paths.FixPathLength(path);
            IOException ioException = null;
            for (int i = 0; i < retryAttempts; i++)
            {
                try
                {
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
                }
                catch (FileNotFoundException)
                {
                    throw;
                }
                catch (DirectoryNotFoundException)
                {
                    throw;
                }
                catch (IOException exc)
                {
                    logger.Debug($"Can't open read file stream, trying again. {path}");
                    ioException = exc;
                    Task.Delay(500).Wait();
                }
            }

            throw new IOException($"Failed to read {path}", ioException);
        }

        public static MemoryStream ReadFileToMemoryStreamSafe(string path, int retryAttempts = 5)
        {
            path = Paths.FixPathLength(path);
            IOException ioException = null;
            for (int i = 0; i < retryAttempts; i++)
            {
                MemoryStream memStream = null;
                try
                {
                    using (var fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan))
                    {
                        var length = fileStream.CanSeek ? fileStream.Length : 0;
                        memStream = length > 0 && length <= int.MaxValue
                            ? new MemoryStream((int)length)
                            : new MemoryStream();
                        fileStream.CopyTo(memStream, 65536);
                        memStream.Position = 0;
                        return memStream;
                    }
                }
                catch (FileNotFoundException)
                {
                    memStream?.Dispose();
                    throw;
                }
                catch (DirectoryNotFoundException)
                {
                    memStream?.Dispose();
                    throw;
                }
                catch (IOException exc)
                {
                    memStream?.Dispose();
                    logger.Debug($"Can't read file to memory stream, trying again. {path}");
                    ioException = exc;
                    Task.Delay(500).Wait();
                }
            }

            throw new IOException($"Failed to read {path}", ioException);
        }

        public static void WriteStringToFile(string path, string content)
        {
            path = Paths.FixPathLength(path);
            PrepareSaveFile(path);
            File.WriteAllText(path, content);
        }

        public static string ReadStringFromFile(string path)
        {
            path = Paths.FixPathLength(path);
            return File.ReadAllText(path);
        }

        public static void WriteStringToFileSafe(string path, string content, int retryAttempts = 5)
        {
            path = Paths.FixPathLength(path);
            IOException ioException = null;
            for (int i = 0; i < retryAttempts; i++)
            {
                try
                {
                    PrepareSaveFile(path);
                    File.WriteAllText(path, content);
                    return;
                }
                catch (IOException exc)
                {
                    logger.Debug($"Can't write to a file, trying again. {path}");
                    ioException = exc;
                    Task.Delay(500).Wait();
                }
            }

            throw new IOException($"Failed to write to {path}", ioException);
        }

        public static void DeleteFileSafe(string path, int retryAttempts = 5)
        {
            if (!File.Exists(path))
            {
                return;
            }

            IOException ioException = null;
            for (int i = 0; i < retryAttempts; i++)
            {
                try
                {
                    File.Delete(path);
                    return;
                }
                catch (IOException exc)
                {
                    logger.Debug($"Can't detele file, trying again. {path}");
                    ioException = exc;
                    Task.Delay(500).Wait();
                }
                catch (UnauthorizedAccessException exc)
                {
                    logger.Error(exc, $"Can't detele file, UnauthorizedAccessException. {path}");
                    return;
                }
            }

            throw new IOException($"Failed to delete {path}", ioException);
        }

        public static long GetFreeSpace(string drivePath)
        {
            var root = Path.GetPathRoot(drivePath);
            var drive = DriveInfo.GetDrives().FirstOrDefault(a => a.RootDirectory.FullName.Equals(root, StringComparison.OrdinalIgnoreCase)); ;
            if (drive != null)
            {
                return drive.AvailableFreeSpace;
            }
            else
            {
                return 0;
            }
        }

        public static long GetFileSize(string path)
        {
            path = Paths.FixPathLength(path);
            return GetFileSize(new FileInfo(path));
        }

        public static long GetFileSize(FileInfo fi)
        {
            return fi.Length;
        }

        public static long GetDirectorySize(string path, bool getSizeOnDisk)
        {
            uint clusterSize = 0;
            return GetDirectorySize(path, getSizeOnDisk, ref clusterSize);
        }

        private static long GetDirectorySize(string path, bool getSizeOnDisk, ref uint clusterSize)
        {
            long size = 0;
            FileSystemInfo[] content;
            try
            {
                // Getting files and directories separately would read the whole directory twice.
                content = new DirectoryInfo(Paths.FixPathLength(path)).GetFileSystemInfos();
            }
            catch (DirectoryNotFoundException)
            {
                // Directory not being found here means that directory is a symlink
                // with an invalid target path.
                // TODO Rework with proper symlinks handling with FileSystemInfo.ResolveLinkTarget
                // method after Net runtime upgrade
                return size;
            }

            foreach (var item in content)
            {
                if (item is FileInfo fileInfo)
                {
                    size += getSizeOnDisk ? GetFileSizeOnDisk(fileInfo, ref clusterSize) : GetFileSize(fileInfo);
                }
                else if (item is DirectoryInfo subdirInfo && IsDirectorySubdirSafeToRecurse(subdirInfo))
                {
                    size += GetDirectorySize(subdirInfo.FullName, getSizeOnDisk, ref clusterSize);
                }
            }

            return size;
        }

        public static long GetFileSizeOnDisk(string path)
        {
            return GetFileSizeOnDisk(new FileInfo(Paths.FixPathLength(path)));
        }

        public static long GetFileSizeOnDisk(FileInfo fileInfo)
        {
            uint clusterSize = 0;
            return GetFileSizeOnDisk(fileInfo, ref clusterSize);
        }

        // Cluster size is the same for all files from the same drive, it's detected if 0 is passed.
        private static long GetFileSizeOnDisk(FileInfo fileInfo, ref uint clusterSize)
        {
            // Method will fail if file is a symlink that has a target
            // that does not exist. To avoid, we can check its lenght before continuing
            if (fileInfo.Length == 0)
            {
                return 0;
            }

            // Method will fail when checking a file that's not valid on Windows,
            // for example files used by Proton containing a colon (:).
            // 'Directory' will be null when encountering such a file.
            if (fileInfo.Directory is null)
            {
                return 0;
            }

            // From https://stackoverflow.com/a/3751135
            if (clusterSize == 0)
            {
                int result = Kernel32.GetDiskFreeSpaceW(fileInfo.Directory.Root.FullName, out uint sectorsPerCluster, out uint bytesPerSector, out _, out _);
                if (result == 0)
                {
                    throw new System.ComponentModel.Win32Exception();
                }

                clusterSize = sectorsPerCluster * bytesPerSector;
            }

            uint losize = Kernel32.GetCompressedFileSizeW(Paths.FixPathLength(fileInfo.FullName), out uint hosize);
            int error = Marshal.GetLastWin32Error();
            if (losize == 0xFFFFFFFF && error != 0)
            {
                throw new System.ComponentModel.Win32Exception(error);
            }

            var size = (long)hosize << 32 | losize;
            return ((size + clusterSize - 1) / clusterSize) * clusterSize;
        }

        private static bool IsDirectorySubdirSafeToRecurse(DirectoryInfo childDirectory)
        {
            // Whitespace characters can cause confusion in methods, causing them to process
            // the parent directory instead and causing an infinite loop
            if (childDirectory.Name.IsNullOrWhiteSpace())
            {
                return false;
            }

            return true;
        }

        public static void CopyDirectory(string sourceDirName, string destDirName, bool copySubDirs = true, bool overwrite = true)
        {
            sourceDirName = Paths.FixPathLength(sourceDirName);
            destDirName = Paths.FixPathLength(destDirName);
            var dir = new DirectoryInfo(sourceDirName);
            if (!dir.Exists)
            {
                throw new DirectoryNotFoundException(
                    "Source directory does not exist or could not be found: "
                    + sourceDirName);
            }

            var dirs = dir.GetDirectories();
            if (!Directory.Exists(destDirName))
            {
                Directory.CreateDirectory(destDirName);
            }

            var files = dir.GetFiles();
            foreach (FileInfo file in files)
            {
                string temppath = Path.Combine(destDirName, file.Name);
                file.CopyTo(temppath, overwrite);
            }

            if (copySubDirs)
            {
                foreach (DirectoryInfo subdir in dirs)
                {
                    string temppath = Path.Combine(destDirName, subdir.Name);
                    CopyDirectory(subdir.FullName, temppath, copySubDirs);
                }
            }
        }

        public static bool FileExistsOnAnyDrive(string filePath, out string existringPath)
        {
            return PathExistsOnAnyDrive(filePath, path => File.Exists(path), out existringPath);
        }

        public static bool DirectoryExistsOnAnyDrive(string directoryPath, out string existringPath)
        {
            return PathExistsOnAnyDrive(directoryPath, path => Directory.Exists(path), out existringPath);
        }

        private static bool PathExistsOnAnyDrive(string originalPath, Predicate<string> predicate, out string existringPath)
        {
            originalPath = Paths.FixPathLength(originalPath);
            existringPath = null;
            try
            {
                if (predicate(originalPath))
                {
                    existringPath = originalPath;
                    return true;
                }

                if (!Paths.IsFullPath(originalPath))
                {
                    return false;
                }

                var rootPath = Path.GetPathRoot(originalPath);
                var availableDrives = DriveInfo.GetDrives().Where(d => d.IsReady);
                foreach (var drive in availableDrives)
                {
                    var pathWithoutDrive = originalPath.Substring(drive.Name.Length);
                    var newPath = Path.Combine(drive.Name, pathWithoutDrive);
                    if (predicate(newPath))
                    {
                        existringPath = newPath;
                        return true;
                    }
                }
            }
            catch (Exception ex) when (!Debugger.IsAttached)
            {
                logger.Error(ex, $"Error checking if path exists on different drive \"{originalPath}\"");
            }

            return false;
        }

        public static bool DirectoryExists(string path)
        {
            return Directory.Exists(Paths.FixPathLength(path));
        }

        public static bool FileExists(string path)
        {
            return File.Exists(Paths.FixPathLength(path));
        }

        public static DateTime DirectoryGetLastWriteTime(string path)
        {
            return Directory.GetLastWriteTime(Paths.FixPathLength(path));
        }

        public static DateTime FileGetLastWriteTime(string path)
        {
            return File.GetLastWriteTime(Paths.FixPathLength(path));
        }

        public static void ReplaceStringInFile(string path, string oldValue, string newValue, Encoding encoding = null)
        {
            encoding = encoding ?? Encoding.UTF8;
            var fileContent = File.ReadAllText(path, encoding);
            File.WriteAllText(path, fileContent.Replace(oldValue, newValue), encoding);
        }
    }
}
