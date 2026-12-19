using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace YzyfBot
{
    /// <summary>文件管理器：浏览/上传/下载/删除/新建</summary>
    public class FileManager
    {
        // 失败原因落盘，避免 catch { return false/empty } 把错误原因全部吞掉
        private static readonly string ErrorLog = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "YzyfBot", "filemanager-errors.log");

        private static void LogError(string context, Exception ex)
        {
            try
            {
                var dir = Path.GetDirectoryName(ErrorLog);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(ErrorLog,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{context}] {ex.GetType().Name}: {ex.Message}\n");
            }
            catch { /* 日志本身失败不能再抛 */ }
        }

        public async Task<List<FileEntry>> ListAsync(string path)
        {
            return await Task.Run(() =>
            {
                var result = new List<FileEntry>();
                try
                {
                    var fullPath = path ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (!Directory.Exists(fullPath))
                    {
                        LogError("ListAsync(path=" + (path ?? "") + ")", new DirectoryNotFoundException("Directory not found: " + fullPath));
                        return result;
                    }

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
                catch (Exception ex) { LogError("ListAsync(path=" + (path ?? "") + ")", ex); }
                return result;
            });
        }

        public async Task<bool> UploadAsync(string remotePath, byte[] data)
        {
            return await Task.Run(() =>
            {
                try
                {
                    if (data == null || data.Length == 0)
                    {
                        LogError("UploadAsync", new ArgumentException("Upload data is empty"));
                        return false;
                    }
                    var dir = Path.GetDirectoryName(remotePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllBytes(remotePath, data);
                    return true;
                }
                catch (Exception ex) { LogError("UploadAsync(path=" + remotePath + ")", ex); return false; }
            });
        }

        public async Task<byte[]> DownloadAsync(string remotePath)
        {
            return await Task.Run(() =>
            {
                try { return File.ReadAllBytes(remotePath); }
                catch (FileNotFoundException) { return null; } // 文件不存在是正常状态，不算错误
                catch (Exception ex) { LogError("DownloadAsync(path=" + remotePath + ")", ex); return null; }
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
                    else
                    {
                        LogError("DeleteAsync", new FileNotFoundException("Nothing to delete: " + path));
                        return false;
                    }
                    return true;
                }
                catch (Exception ex) { LogError("DeleteAsync(path=" + path + ")", ex); return false; }
            });
        }

        public async Task<bool> CreateDirectoryAsync(string path)
        {
            return await Task.Run(() =>
            {
                try { Directory.CreateDirectory(path); return true; }
                catch (Exception ex) { LogError("CreateDirectoryAsync(path=" + path + ")", ex); return false; }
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
                    else
                    {
                        LogError("CopyAsync", new FileNotFoundException("Nothing to copy: " + src));
                        return false;
                    }
                    return true;
                }
                catch (Exception ex) { LogError("CopyAsync(src=" + src + ")", ex); return false; }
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
