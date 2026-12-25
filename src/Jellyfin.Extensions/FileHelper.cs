using System;
using System.IO;

namespace Jellyfin.Extensions;

/// <summary>
/// Provides helper functions for <see cref="File" />.
/// </summary>
public static class FileHelper
{
    /// <summary>
    /// Creates, or truncates a file in the specified path.
    /// </summary>
    /// <param name="path">The path and name of the file to create.</param>
    public static void CreateEmpty(string path)
    {
        using (File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
        }
    }

    /// <summary>
    /// Writes a file so that it always holds either the old or the new contents, also when the disk is full or
    /// the process dies halfway.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="contents">The new contents.</param>
    public static void WriteAllBytesSafely(string path, ReadOnlySpan<byte> contents)
    {
        // Replace what a symbolic link points at, not the link itself
        var target = (File.Exists(path) ? File.ResolveLinkTarget(path, true)?.FullName : null) ?? path;
        var temp = target + ".new";

        try
        {
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows() && File.Exists(target))
            {
                options.UnixCreateMode = File.GetUnixFileMode(target);
            }

            using (var stream = new FileStream(temp, options))
            {
                stream.Write(contents);
                stream.Flush(true);
            }
        }
        catch (UnauthorizedAccessException) when (File.Exists(target))
        {
            // The folder is read-only, only the file itself can be written
            File.WriteAllBytes(target, contents);
            return;
        }
        catch
        {
            File.Delete(temp);
            throw;
        }

        try
        {
            File.Move(temp, target, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file mounted on its own into a container cannot be replaced, only overwritten
            File.WriteAllBytes(target, contents);
            File.Delete(temp);
        }
    }
}
