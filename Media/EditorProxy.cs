using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace UtilMaster3000;

// ======================================================
// SMOOTH PREVIEW COPIES
// Playing a big video in the editor needs a lot of memory (the decoder holds frames of the full size) and a lot of CPU.
// So a small 480p copy of each big clip is made in the background (ffmpeg, once, kept in the temp folder) and the editor's
// player plays that copy. The picture shown while paused and the export always use the original file.
// ======================================================

internal static class EditorProxy
{
    /// <summary>Every clip gets a copy (the player's colours are only right for a copy written in its own colour range); the copy is never bigger than the clip.</summary>
    private const int NeedsCopyAbove = 0;
    private const int CopyHeight = 480;

    private static readonly object Gate = new();
    private static readonly HashSet<string> Making = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Failed = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public static string Folder => Path.Combine(Path.GetTempPath(), "UtilMaster3000-preview");

    private static string CopyPath(string source)
    {
        FileInfo info = new(source);
        // "v4": the copies made before every clip got one are made again.
        string key = $"v4|{info.FullName.ToLowerInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        string hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(Folder, hash + ".mp4");
    }

    /// <summary>The small copy to play in place of the file, or the file itself when there is no copy (yet).</summary>
    public static string PlayablePath(EditItem item)
    {
        if (item.Info is not { HasVideo: true } info || info.Height <= NeedsCopyAbove || !File.Exists(item.Path))
            return item.Path;

        try
        {
            string copy = CopyPath(item.Path);
            return File.Exists(copy) ? copy : item.Path;
        }
        catch
        {
            return item.Path;
        }
    }

    /// <summary>Starts making the copy of a clip (once, one at a time, at low priority). Nothing happens for small clips.</summary>
    public static void Ensure(string ffmpeg, EditItem item)
    {
        if (item.Kind != ItemKind.Video || item.Info is not { HasVideo: true } info || info.Height <= NeedsCopyAbove || !File.Exists(item.Path))
            return;

        string source = item.Path, target;
        bool hd = info.Height >= 720;
        string matrix = hd ? "bt709" : "bt601";

        try
        {
            target = CopyPath(source);
        }
        catch
        {
            return;
        }

        lock (Gate)
        {
            if (File.Exists(target) || Failed.Contains(source) || !Making.Add(source))
                return;
        }

        _ = Task.Run(async () =>
        {
            await OneAtATime.WaitAsync();

            try
            {
                Directory.CreateDirectory(Folder);
                string partial = target + ".part";

                using Process process = new()
                {
                    StartInfo = new ProcessStartInfo(ffmpeg)
                    {
                        Arguments = $"-hide_banner -loglevel error -nostdin -y -i \"{source}\" -map 0:v:0 -map 0:a:0? " +
                                    // The editor's player (WPF's MediaElement) reads every video as FULL-range BT.601 and ignores the tags, so a normal
                                    // limited-range HD picture looks washed out while it plays (measured: the paused picture is right, the player is lighter
                                    // and paler). The copy is therefore written the way the player reads it: full range, BT.601 matrix, tagged as such.
                                    $"-vf scale=-2:min({CopyHeight}\\,ih):in_color_matrix={matrix}:out_range=pc:out_color_matrix=bt601,format=yuv420p " +
                                    "-color_range pc -colorspace smpte170m -color_primaries smpte170m -color_trc smpte170m " +
                                    "-c:v libx264 -preset ultrafast -crf 28 -g 30 " +
                                    "-c:a aac -b:a 96k -f mp4 -movflags +faststart \"" + partial + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    }
                };

                process.Start();

                try
                {
                    process.PriorityClass = ProcessPriorityClass.BelowNormal;
                }
                catch
                {
                    // Priority is a courtesy.
                }

                await process.WaitForExitAsync();

                if (process.ExitCode == 0 && File.Exists(partial))
                    File.Move(partial, target, true);
                else
                    lock (Gate)
                        Failed.Add(source);

                try { File.Delete(partial); } catch { }
            }
            catch
            {
                lock (Gate)
                    Failed.Add(source);
            }
            finally
            {
                lock (Gate)
                    Making.Remove(source);

                OneAtATime.Release();
            }
        });
    }

    /// <summary>Deletes copies nobody has used for two days (called when the editor opens).</summary>
    public static void Tidy()
    {
        try
        {
            if (!Directory.Exists(Folder))
                return;

            foreach (string file in Directory.GetFiles(Folder))
                if (DateTime.UtcNow - File.GetLastAccessTimeUtc(file) > TimeSpan.FromDays(2) &&
                    DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(2))
                    File.Delete(file);
        }
        catch
        {
            // Left behind: harmless.
        }
    }
}
