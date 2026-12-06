using System.IO;

namespace DiscImageStudio.Services;

/// <summary>What a selected on-disc folder looks like, independent of the filesystem writer.
/// The data guide uses this to label the content and to keep playable disc structures at the
/// start of the disc.</summary>
internal enum DiscDataContentKind
{
    /// <summary>Ordinary files and folders.</summary>
    Files,

    /// <summary>A folder containing a VIDEO_TS tree, i.e. a DVD-Video payload.</summary>
    DvdVideo,

    /// <summary>A folder whose top level consists only of audio files.</summary>
    AudioFiles,
}

/// <summary>A data folder together with the content kind found in it.</summary>
internal sealed record DiscDataContent(string Directory, DiscDataContentKind Kind);

/// <summary>Recognizes DVD-Video and audio-only folders and normalizes the folder a user
/// selected. Layout, export and burn still consume one ordinary source directory; this type
/// only decides how that directory is described and where it should sit on the disc.</summary>
internal static class DataContentInspector
{
    private const string VideoTsDirectoryName = "VIDEO_TS";
    private const string VideoTsIfoName = "VIDEO_TS.IFO";

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".aac", ".aif", ".aiff", ".ape", ".cue", ".flac", ".m4a", ".mp3", ".ogg", ".opus", ".wav", ".wma",
    };

    /// <summary>Selecting the VIDEO_TS folder itself is a common mistake: DVD players expect
    /// VIDEO_TS at the disc root. Return its parent so the authored tree keeps the standard
    /// shape.</summary>
    internal static string NormalizeSelection(string directory)
    {
        string fullPath = Path.GetFullPath(directory.Trim());
        if (IsVideoTsDirectory(fullPath) && Path.GetDirectoryName(fullPath) is { Length: > 0 } parent)
        {
            return Path.TrimEndingDirectorySeparator(parent);
        }

        return Path.TrimEndingDirectorySeparator(fullPath);
    }

    /// <summary>Never throws for an unusable path: the layout planner owns existence checks
    /// and reports them through the normal design-page error path.</summary>
    internal static DiscDataContent Inspect(string directory)
    {
        try
        {
            string fullPath = Path.GetFullPath(directory.Trim());
            if (IsVideoTsDirectory(fullPath) && Path.GetDirectoryName(fullPath) is { Length: > 0 } parent)
            {
                return new DiscDataContent(
                    Path.TrimEndingDirectorySeparator(parent), DiscDataContentKind.DvdVideo);
            }

            if (HasVideoTsChild(fullPath))
            {
                return new DiscDataContent(
                    Path.TrimEndingDirectorySeparator(fullPath), DiscDataContentKind.DvdVideo);
            }

            if (LooksLikeAudioFolder(fullPath))
            {
                return new DiscDataContent(
                    Path.TrimEndingDirectorySeparator(fullPath), DiscDataContentKind.AudioFiles);
            }

            return new DiscDataContent(
                Path.TrimEndingDirectorySeparator(fullPath), DiscDataContentKind.Files);
        }
        catch (Exception exception) when (exception is ArgumentException
                                              or IOException
                                              or NotSupportedException
                                              or UnauthorizedAccessException
                                              or System.Security.SecurityException)
        {
            return new DiscDataContent(directory, DiscDataContentKind.Files);
        }
    }

    /// <summary>DVD-Video players look for the video manager at the start of the disc, so
    /// the builder keeps this kind in the inner ring.</summary>
    internal static bool RequiresInnerStart(DiscDataContentKind kind)
        => kind == DiscDataContentKind.DvdVideo;

    private static bool IsVideoTsDirectory(string path)
    {
        if (!Directory.Exists(path)
            || !string.Equals(
                Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
                VideoTsDirectoryName,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
            .Any(file => string.Equals(Path.GetFileName(file), VideoTsIfoName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasVideoTsChild(string root)
    {
        string videoTs = Path.Combine(root, VideoTsDirectoryName);
        if (!Directory.Exists(videoTs))
        {
            return false;
        }

        bool hasIfo = false;
        bool hasVob = false;
        foreach (string file in Directory.EnumerateFiles(videoTs, "*", SearchOption.TopDirectoryOnly))
        {
            string extension = Path.GetExtension(file);
            hasIfo |= extension.Equals(".ifo", StringComparison.OrdinalIgnoreCase);
            hasVob |= extension.Equals(".vob", StringComparison.OrdinalIgnoreCase);
        }

        return hasIfo && hasVob;
    }

    private static bool LooksLikeAudioFolder(string root)
    {
        if (!Directory.Exists(root) || Directory.EnumerateDirectories(root).Any())
        {
            return false;
        }

        bool anyFile = false;
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly))
        {
            anyFile = true;
            if (!AudioExtensions.Contains(Path.GetExtension(file)))
            {
                return false;
            }
        }

        return anyFile;
    }
}
