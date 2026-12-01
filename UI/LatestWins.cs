namespace UtilMaster3000;

// ======================================================
// LATEST WINS  (the "redraw while dragging" loop, written once)
// For work that is slower than the mouse (an ffmpeg picture, a preview, a scan): ask for it on every move and it runs one at a
// time, each run starting from the newest values, and the runs in between are skipped. Nothing queues up, nothing is stale.
//
//   private readonly LatestWins pictures;
//   pictures = new LatestWins(async token => { Bitmap? b = await MakePicture(From, To, token); if (!token.IsCancellationRequested) Show(b); });
//   slider.ValueChanged += (_, _) => pictures.Request();     // on every move
//   OnFormClosed: pictures.Stop();                          // cancels the run in flight
//
// The work runs on the interface thread up to its first await, so it can read controls and the project safely.
// ======================================================

internal sealed class LatestWins
{
    private readonly Func<CancellationToken, Task> work;
    private CancellationTokenSource? current;
    private bool dirty;
    private bool running;

    public LatestWins(Func<CancellationToken, Task> work)
    {
        this.work = work;
    }

    public bool Running => running;

    /// <summary>The values changed: run (now, or straight after the run in flight).</summary>
    public void Request()
    {
        dirty = true;

        if (!running)
            _ = Run();
    }

    /// <summary>Drop what is waiting and cancel what runs (a window closing, a drag ending).</summary>
    public void Stop()
    {
        dirty = false;
        current?.Cancel();
    }

    private async Task Run()
    {
        running = true;

        try
        {
            while (dirty)
            {
                dirty = false;
                current = new CancellationTokenSource();

                try
                {
                    await work(current.Token);
                }
                catch (Exception)
                {
                    // A picture that cannot be made is skipped; the next request tries again.
                }
            }
        }
        finally
        {
            running = false;
        }
    }
}
