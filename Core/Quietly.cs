using System;
using System.Collections.Concurrent;
using System.Threading;

namespace UtilMaster3000;

// ======================================================
// QUIETLY  (small lookups away from the interface, one after the other, below a game's priority)
//   Quietly.Run(() => level = AppVolume.Get("spotify"));
// One thread for all of them: what plays, a program's volume, window titles. A thread each, several times a second, cost more
// than the work they did.
// ======================================================

internal static class Quietly
{
    private static readonly BlockingCollection<Action> waiting = new();

    static Quietly()
    {
        new Thread(() =>
        {
            foreach (Action what in waiting.GetConsumingEnumerable())
            {
                try
                {
                    what();
                }
                catch (Exception)
                {
                    // One lookup failing must not end the others.
                }
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Quiet lookups" }.Start();
    }

    public static void Run(Action what) => waiting.Add(what);
}
