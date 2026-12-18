using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace YzyfBot
{
    /// <summary>文件管理器：浏览/上传/下载/删除/新建</summary>
    public class FileManager
    {
        public async Task<List<FileEntry>> ListAsync(string path)
        {
            return await Task.Run(() =>
            {
                var result = new List<FileEntry>();
                try
                {
                    var fullPath = path ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (!Directory.Exists(fullPath)) return result;

                    var di = new DirectoryInfo(fullPath);
                    foreach (var d in di.GetDirectories())
                    {
                        if (d.Attributes.HasFlag(FileAttributes.Hidden)) continue;
                        result.Add(new FileEntry
                        {
                            Name = "[DIR] " + d.Name,
                            Size = 0,
                            IsDir = true,
                            Modified = d.LastWriteTime
                        });
                    }
                    foreach (var f in di.GetFiles())
                    {
                        if (f.Attributes.HasFlag(FileAttributes.Hidden)) continue;
                        result.Add(new FileEntry
                        {
                            Name = f.Name,
                            Size = f.Length,
                            IsDir = false,
                            Modified = f.LastWriteTime
                        });
                    }
                    result.Sort((a, b) => b.IsDir.CompareTo(a.IsDir) != 0 ? b.IsDir.CompareTo(a.IsDir) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                }
                catch (Exception ex) { /* return empty on error */ }
                return result;
            });
        }

        public async Task<bool> UploadAsync(string remotePath, byte[] data)
        {
            return await Task.Run(() =>
            {
                try
                {
                    var dir = Path.GetDirectoryName(remotePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllBytes(remotePath, data);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<byte[]> DownloadAsync(string remotePath)
        {
            return await Task.Run(() =>
            {
                try { return File.ReadAllBytes(remotePath); }
                catch { return null; }
            });
        }

        public async Task<bool> DeleteAsync(string path)
        {
            return await Task.Run(() =>
            {
                try
                {
                    if (Directory.Exists(path)) Directory.Delete(path, true);
                    else if (File.Exists(path)) File.Delete(path);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<bool> CreateDirectoryAsync(string path)
        {
            return await Task.Run(() =>
            {
                try { Directory.CreateDirectory(path); return true; }
                catch { return false; }
            });
        }

        public async Task<bool> CopyAsync(string src, string dst)
        {
            return await Task.Run(() =>
            {
                try
                {
                    if (Directory.Exists(src)) DirectoryCopy(src, dst);
                    else if (File.Exists(src)) File.Copy(src, dst, true);
                    return true;
                }
                catch { return false; }
            });
        }

        private static void DirectoryCopy(string srcDir, string destDir)
        {
            Directory.CreateDirectory(destDir);
            foreach (var file in Directory.GetFiles(srcDir))
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
            foreach (var dir in Directory.GetDirectories(srcDir))
                DirectoryCopy(dir, Path.Combine(destDir, Path.GetFileName(dir)));
        }
    }
}
