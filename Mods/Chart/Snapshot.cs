using System;
using System.IO;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Saves;

namespace Astrolabe.Chart;

/// <summary>
/// The character at one moment, written by the game's own save writer straight into memory. Unlike the game's
/// save this is never compressed and never touches the save file or its backups.
/// </summary>
sealed class Snapshot
{
    public byte[] Bytes { get; }
    public DateTime TakenUtc { get; }
    public string Character { get; }
    public int Id { get; }

    static int s_next;

    Snapshot(byte[] bytes, string character)
    {
        Bytes = bytes;
        Character = character;
        TakenUtc = DateTime.UtcNow;
        Id = System.Threading.Interlocked.Increment(ref s_next);
    }

    /// <summary>Call on the game's main thread, between ticks (any mod frame handler is).</summary>
    public static Snapshot Take(Game real)
    {
        SaveHeader header = real.GetSaveHeader(Guid.Empty);
        using var ms = new MemoryStream(4 << 20);
        using (var writer = new SaveWriter(ms, header.Version, null, real.Data))
        {
            writer.Write(header);
            writer.Write(real);
            writer.Flush();
        }
        return new Snapshot(ms.ToArray(), real.CharacterName);
    }

    public double AgeSeconds => (DateTime.UtcNow - TakenUtc).TotalSeconds;
}
