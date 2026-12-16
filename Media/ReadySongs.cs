using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace UtilMaster3000;

// ======================================================
// READY SONGS  (a playlist's neighbours, on disk before they are wanted)
// The two songs ahead and the two behind are kept as ordinary files, so going on or back has nothing to look up, download
// or convert at the moment of the switch. Everything further away is let go.
//   ready.Around(stay: ids, load: nearestFirst, loader);   string? file = ready.Find(id);
// One song is prepared at a time, a few seconds after the last switch. UI thread only.
// ======================================================

internal sealed class ReadySongs : IDisposable
{
    private const int SettleMs = 8000;      // the song that just started comes first

    private readonly Dictionary<string, string> files = new();
    private readonly List<string> unwanted = new();     // still open when let go: deleted when it can be
    private HashSet<string> wanted = new();
    private List<TubeVideo> waiting = new();
    private CancellationTokenSource? work;
    private string? loadingId;
    private long notBefore;
    private bool running, disposed;

    public string? Find(string id) => files.TryGetValue(id, out string? file) && File.Exists(file) ? file : null;

    public void Keep(string id, string file)
    {
        if (files.TryGetValue(id, out string? old) && old != file)
            unwanted.Add(old);

        files[id] = file;
    }

    public void Forget(string id)
    {
        if (files.Remove(id, out string? file))
            unwanted.Add(file);

        Sweep();
    }

    /// <summary>What may stay, and what to get ready (nearest first), with the way to get one.</summary>
    public void Around(HashSet<string> stay, List<TubeVideo> load, Func<TubeVideo, CancellationToken, Task<string?>> loader)
    {
        wanted = stay;

        foreach (string id in files.Keys.Where(k => !stay.Contains(k)).ToList())
            Forget(id);

        if (loadingId != null && !stay.Contains(loadingId))
            work?.Cancel();

        waiting = load.Where(v => Find(v.Id) == null && v.Id != loadingId).ToList();
        notBefore = Environment.TickCount64 + SettleMs;
        Sweep();

        if (!running)
            _ = RunAsync(loader);
    }

    private async Task RunAsync(Func<TubeVideo, CancellationToken, Task<string?>> loader)
    {
        running = true;

        try
        {
            while (waiting.Count > 0 && !disposed)
            {
                long wait = notBefore - Environment.TickCount64;

                if (wait > 0)
                {
                    await Task.Delay((int)wait);
                    continue;
                }

                TubeVideo video = waiting[0];
                waiting.RemoveAt(0);

                if (Find(video.Id) != null)
                    continue;

                loadingId = video.Id;
                work = new CancellationTokenSource();
                StreamLog.Write("player", "getting ready: " + video.Title);

                try
                {
                    string? file = await loader(video, work.Token);

                    if (file != null && !disposed && wanted.Contains(video.Id))
                    {
                        Keep(video.Id, file);
                        StreamLog.Write("player", "ready: " + video.Title);
                    }
                    else if (file != null)
                    {
                        unwanted.Add(file);
                    }
                }
                catch (Exception ex)        // (it is then loaded the ordinary way when its turn comes)
                {
                    if (ex is not OperationCanceledException)
                        StreamLog.Write("player", $"could not get {video.Title} ready: {ex.Message}");
                }
                finally
                {
                    loadingId = null;
                }
            }
        }
        finally
        {
            running = false;
        }
    }

    private void Sweep()
    {
        for (int i = unwanted.Count - 1; i >= 0; i--)
        {
            try
            {
                File.Delete(unwanted[i]);
                unwanted.RemoveAt(i);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The player still has it open.
            }
        }
    }

    public void Dispose()
    {
        disposed = true;
        waiting.Clear();
        work?.Cancel();
        unwanted.AddRange(files.Values);
        files.Clear();
        Sweep();
    }
}
