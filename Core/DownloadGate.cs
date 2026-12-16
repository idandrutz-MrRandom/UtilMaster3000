using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace UtilMaster3000;

// ======================================================
// DOWNLOAD GATE  (one speed limit for all downloads together)
// yt-dlp can only limit each download by itself, so two at once took twice the limit, and it cannot change one that is running.
// Downloads are pointed at this little relay on this computer instead, which passes their bytes on at one shared pace:
// a single download gets all of it, five get a fifth each, and the shares follow as they start and end.
//   DownloadGate.Limit(args, parallel);      // adds what yt-dlp needs (nothing when there is no limit)
// ======================================================

internal static class DownloadGate
{
    private static readonly object Starting = new();
    private static readonly object Pacing = new();
    private static string? address;
    private static string key = "";
    private static long nextFree;

    /// <summary>Adds the download limit to yt-dlp's arguments. <paramref name="parallel"/> is used only where the relay cannot be.</summary>
    public static void Limit(List<string> args, int parallel)
    {
        // Nothing to hold to now or later (the ceiling for "in another program" may start to apply while it runs).
        if (NetworkLimiter.OwnLimitKb <= 0 && NetworkLimiter.LimitMbps <= 0)
            return;

        if (!BehindAProxy() && Address() is string relay)
        {
            args.Add("--proxy");
            args.Add(relay);
            return;
        }

        // Behind the network's own proxy (or no relay): an even share of the limit each, fixed at the start.
        int total = NetworkLimiter.TotalDownloadKb;

        if (total > 0)
        {
            args.Add("-r");
            args.Add(Math.Max(20, total / Math.Max(1, parallel)) + "K");
        }
    }

    private static bool BehindAProxy()
    {
        Uri site = new("https://www.youtube.com/");
        IWebProxy system = HttpClient.DefaultProxy;
        return system.GetProxy(site) is Uri through && through != site && !system.IsBypassed(site);
    }

    /// <summary>The relay's address for yt-dlp (with its password), started on first use; null if it cannot listen.</summary>
    public static string? Address()
    {
        lock (Starting)
        {
            if (address != null)
                return address;

            try
            {
                TcpListener listener = new(IPAddress.Loopback, 0);
                listener.Start();
                key = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));      // (only this program's downloads may use it)
                address = $"http://um:{key}@127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
                _ = AcceptAsync(listener);
                return address;
            }
            catch (SocketException)
            {
                return null;
            }
        }
    }

    private static async Task AcceptAsync(TcpListener listener)
    {
        while (true)
        {
            try
            {
                TcpClient client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _ = Task.Run(() => ServeAsync(client));
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
        }
    }

    // "CONNECT host:port" (a secure site: the bytes are passed through unread) or an ordinary request for a plain one.
    private static async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                NetworkStream down = client.GetStream();

                if (await ReadHeadAsync(down).ConfigureAwait(false) is not (string head, byte[] early))
                    return;

                List<string> lines = head.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).ToList();
                string[] first = lines[0].Split(' ');

                if (first.Length < 3)
                    return;

                string pass = Convert.ToBase64String(Encoding.ASCII.GetBytes("um:" + key));

                if (!lines.Any(l => l.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase) && l.Contains(pass)))
                {
                    await Say(down, "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic\r\nContent-Length: 0\r\nConnection: close\r\n\r\n").ConfigureAwait(false);
                    return;
                }

                bool tunnel = first[0] == "CONNECT";
                Uri target = new(tunnel ? "https://" + first[1] : first[1]);

                using TcpClient server = new();
                await server.ConnectAsync(target.Host, target.Port).ConfigureAwait(false);
                NetworkStream up = server.GetStream();

                if (tunnel)
                {
                    await Say(down, "HTTP/1.1 200 Connection established\r\n\r\n").ConfigureAwait(false);
                }
                else
                {
                    // (one request to a connection, so the next one cannot be for another site)
                    lines[0] = $"{first[0]} {target.PathAndQuery} {first[2]}";
                    lines.RemoveAll(l => l.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) || l.StartsWith("Connection:", StringComparison.OrdinalIgnoreCase));
                    lines.Add("Connection: close");
                    await Say(up, string.Join("\r\n", lines) + "\r\n\r\n").ConfigureAwait(false);
                }

                if (early.Length > 0)
                    await up.WriteAsync(early).ConfigureAwait(false);

                Task sending = down.CopyToAsync(up);
                Task coming = PaceAsync(up, down);
                await Task.WhenAny(sending, coming).ConfigureAwait(false);

                // What came from the site is delivered in full before the connection is closed.
                if (sending.IsCompleted && !coming.IsCompleted && !tunnel)
                    await coming.ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or UriFormatException or InvalidOperationException)
        {
            // Either end went away: yt-dlp asks again by itself.
        }
    }

    // What comes back is handed on no faster than the shared limit; the site waits while it is not read.
    private static async Task PaceAsync(Stream from, Stream to)
    {
        byte[] piece = new byte[32 * 1024];
        int read;

        while ((read = await from.ReadAsync(piece).ConfigureAwait(false)) > 0)
        {
            await to.WriteAsync(piece.AsMemory(0, read)).ConfigureAwait(false);

            int kb = NetworkLimiter.TotalDownloadKb;

            if (kb <= 0)
                continue;

            long cost = (long)(read / (kb * 1024.0) * Stopwatch.Frequency), wait;

            lock (Pacing)
            {
                long now = Stopwatch.GetTimestamp();

                if (nextFree < now)
                    nextFree = now;         // (no saving up: a pause is not a licence to burst)

                nextFree += cost;
                wait = nextFree - now - Stopwatch.Frequency / 10;
            }

            if (wait > 0)
                await Task.Delay(TimeSpan.FromSeconds(wait / (double)Stopwatch.Frequency)).ConfigureAwait(false);
        }
    }

    private static Task Say(Stream to, string text) => to.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask();

    // The request's head (to the empty line), and anything that already followed it.
    private static async Task<(string Head, byte[] Early)?> ReadHeadAsync(Stream from)
    {
        byte[] buffer = new byte[16 * 1024];
        int have = 0;

        while (have < buffer.Length)
        {
            int read = await from.ReadAsync(buffer.AsMemory(have)).ConfigureAwait(false);

            if (read == 0)
                return null;

            have += read;
            int end = buffer.AsSpan(0, have).IndexOf("\r\n\r\n"u8);

            if (end >= 0)
                return (Encoding.ASCII.GetString(buffer, 0, end), buffer.AsSpan(end + 4, have - end - 4).ToArray());
        }

        return null;
    }
}
