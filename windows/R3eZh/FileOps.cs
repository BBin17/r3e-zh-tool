using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace R3eZh;

internal static class FileOps
{
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    internal static string? HashFile(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(input));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static string Direct(string path)
    {
        for (var parent = path; parent is not null; parent = Path.GetDirectoryName(parent))
        {
            try
            {
                if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"检测到文件或目录重定向：{parent}");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }

    internal static void Write(string path, byte[] data, Action? beforeCommit = null, bool overwrite = true)
    {
        using var input = new MemoryStream(data, writable: false);
        Write(path, input, beforeCommit, overwrite);
    }

    internal static void Write(string path, Stream input, Action? beforeCommit = null, bool overwrite = true,
        TimeSpan? waitForUnlock = null)
    {
        var folder = Path.GetDirectoryName(path)!;
        var stage = Path.Combine(folder, $".r3e-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            beforeCommit?.Invoke();
            if (waitForUnlock is { } timeout)
                MoveWhenAvailable(stage, path, overwrite, timeout);
            else
                File.Move(stage, path, overwrite);
        }
        finally { File.Delete(stage); }
    }

    // A Python one-file launcher can still hold its executable after its UI process exits.
    // Retry only the atomic rename. The verified payload stays staged throughout the wait.
    private static void MoveWhenAvailable(string stage, string path, bool overwrite, TimeSpan timeout)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                File.Move(stage, path, overwrite);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) &&
                (ex.HResult & 0xffff) is 5 or 32 or 33)
            {
                if (elapsed.Elapsed >= timeout || !File.Exists(path) ||
                    (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                    throw new IOException($"无法替换更新文件：{path}。请退出旧工具，确认安装目录可写，再运行安装包覆盖安装。", ex);
                Thread.Sleep(250);
            }
        }
    }

    internal static void ReplaceChecked(string path, byte[] bytes, string? previous)
    {
        var directory = Path.GetDirectoryName(Direct(path))!;
        Directory.CreateDirectory(directory);
        Write(path, bytes, () =>
        {
            Steam.RequireClosed();
            if (HashFile(Direct(path)) != previous)
                throw new IOException($"文件在操作期间发生变化：{path}");
        }, overwrite: previous is not null);
    }
}
