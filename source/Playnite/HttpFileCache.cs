using Playnite.Common;
using Playnite.Common.Web;
using Playnite.SDK;
using Playnite.Settings;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace Playnite
{
    public class HttpFileCache
    {
        private static ILogger logger = LogManager.GetLogger();
        private static readonly ConcurrentDictionary<string, object> serverLocks = new ConcurrentDictionary<string, object>();

        public static string CacheDirectory { get; set; } = PlaynitePaths.ImagesCachePath;

        private static string GetFileNameFromUrl(string url)
        {
            var uri = new Uri(url);
            var extension = Path.GetExtension(uri.Segments[uri.Segments.Length - 1]);
            var md5 = url.MD5();
            return md5 + extension;
        }

        // Slow server must not block access to images from other places, but only one image is downloaded from each server at the same time.
        // The number of connections to one server is limited and waiting for a free one counts towards the time limit of a request.
        private static object GetServerLock(string url)
        {
            return serverLocks.GetOrAdd(new Uri(url).Authority, _ => new object());
        }

        private static bool IsCached(string url, string cacheFile)
        {
            var file = new FileInfo(cacheFile);
            if (file.Exists && file.Length != 0)
            {
                logger.Debug($"Returning {url} from file cache {cacheFile}.");
                return true;
            }

            return false;
        }

        public static string GetWebFile(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return string.Empty;
            }

            var cacheFile = Path.Combine(CacheDirectory, GetFileNameFromUrl(url));
            if (IsCached(url, cacheFile))
            {
                return cacheFile;
            }

            lock (GetServerLock(url))
            {
                if (IsCached(url, cacheFile))
                {
                    return cacheFile;
                }
                else
                {
                    FileSystem.CreateDirectory(CacheDirectory);

                    // The file must not be visible to others until it's complete, not even when Playnite is closed during the download.
                    var tempFile = cacheFile + ".tmp";
                    try
                    {
                        HttpDownloader.DownloadFile(url, tempFile);
                        File.Delete(cacheFile);
                        File.Move(tempFile, cacheFile);
                        return cacheFile;
                    }
                    catch (WebException e)
                    {
                        if (e.Response == null)
                        {
                            throw;
                        }

                        var response = (HttpWebResponse)e.Response;
                        if (response.StatusCode != HttpStatusCode.NotFound)
                        {
                            throw;
                        }
                        else
                        {
                            return string.Empty;
                        }
                    }
                }
            }
        }

        public static void ClearCache(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return;
            }

            var cacheFile = Path.Combine(CacheDirectory, GetFileNameFromUrl(url));
            lock (GetServerLock(url))
            {
                if (File.Exists(cacheFile))
                {
                    logger.Debug($"Removing {url} from file cache: {cacheFile}");
                    try
                    {
                        FileSystem.DeleteFileSafe(cacheFile);
                    }
                    catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                    {
                        logger.Error(e, $"Failed to remove {url} from cache.");
                    }
                }
            }
        }
    }
}
