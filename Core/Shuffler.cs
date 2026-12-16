using System.Security.Cryptography;

namespace UtilMaster3000;

// ======================================================
// SHUFFLING THAT FEELS RANDOM
// A pick "at random each time" repeats songs and leaves others unheard for ages. A shuffle is a deck: every song once, in a
// new order, then the deck is made again (never starting a round with the song that ended the last one).
//   Shuffler.Shuffle(list);   Shuffler.Again(list, lastPlayed);   int i = Shuffler.Below(n);
// ======================================================

internal static class Shuffler
{
    public static int Below(int count) => RandomNumberGenerator.GetInt32(count);

    public static void Shuffle<T>(IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Below(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    /// <summary>A new round: shuffled again, and not opening with the one just heard.</summary>
    public static void Again<T>(IList<T> list, T lastHeard)
    {
        Shuffle(list);

        if (list.Count > 1 && EqualityComparer<T>.Default.Equals(list[0], lastHeard))
        {
            int j = 1 + Below(list.Count - 1);
            (list[0], list[j]) = (list[j], list[0]);
        }
    }
}
