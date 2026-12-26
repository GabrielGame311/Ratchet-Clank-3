using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Hämtar dropshipets riktiga idle-loop ur din egen ISO av Ratchet & Clank 3.
/// Exporten i Import/Sound/allrac3 klippte av alla loopade ljud efter första blocket (bank238_0.wav),
/// så här söks det blocket upp på skivan och resten av loopen packas upp.
/// </summary>
public static class DropshipSoundFromIso
{
    const string Target = "Assets/Import/Enemies/DropShipThyrra/dropship_idle_loop.wav";
    const int SampleRate = 22007; // Samma som bank238_0.wav

    // Första ljudblocket i bank238_0, räknat baklänges från wav-filen. Byte 2 (flaggan) är okänd.
    const byte Header = 0x11;
    static readonly byte[] Pattern =
        { 0xdd, 0xe6, 0x65, 0xee, 0x0b, 0xef, 0x11, 0x3e, 0x20, 0xd1, 0xeb, 0x53, 0xe4, 0xeb };

    const int BlockSize = 16;
    const int SamplesPerBlock = 28;
    const int MaxBlocks = 40000; // Cirka 50 sekunder, skydd mot felträff

    static readonly double[] F0 = { 0, 60 / 64.0, 115 / 64.0, 98 / 64.0, 122 / 64.0 };
    static readonly double[] F1 = { 0, 0, -52 / 64.0, -55 / 64.0, -60 / 64.0 };

    [MenuItem("Tools/Ratchet/Hämta dropship-ljud ur ISO")]
    static void Run()
    {
        string path = EditorUtility.OpenFilePanel("Välj ISO för Ratchet & Clank 3", "", "");
        if (string.IsNullOrEmpty(path)) return;

        string error;
        short[] loop;
        try
        {
            using (FileStream iso = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                loop = Extract(iso, p => EditorUtility.DisplayCancelableProgressBar("Dropship-ljud", "Letar i ISO-filen...", p), out error);
            }
        }
        catch (IOException e)
        {
            loop = null;
            error = "Kunde inte läsa filen: " + e.Message;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        if (loop == null)
        {
            EditorUtility.DisplayDialog("Dropship-ljud", error, "OK");
            return;
        }

        File.WriteAllBytes(Target, ToWav(loop, SampleRate));
        AssetDatabase.ImportAsset(Target, ImportAssetOptions.ForceUpdate);
        Selection.activeObject = AssetDatabase.LoadAssetAtPath<AudioClip>(Target);
        EditorUtility.DisplayDialog("Dropship-ljud",
            "Klart! Originalloopen (" + (loop.Length / (float)SampleRate).ToString("0.00") + " s) ligger nu i\n" + Target +
            "\n\nDropshipen använder den direkt.", "OK");
    }

    /// <summary>Letar upp ljudet och returnerar själva loopen, eller null och ett felmeddelande.</summary>
    public static short[] Extract(Stream iso, Func<float, bool> cancelled, out string error)
    {
        long from = 0;
        string found = null;
        while (true)
        {
            long at = Find(iso, from, cancelled, out bool stopped);
            if (stopped) { error = "Avbrutet."; return null; }
            if (at < 0) break;

            short[] loop = DecodeLoop(iso, at, out found);
            if (loop != null) { error = null; return loop; }
            from = at + BlockSize;
        }

        error = found ?? "Hittade inte ljudet i filen. Det måste vara en vanlig, okomprimerad ISO av spelet (inte .chd, .cso eller .zip).";
        return null;
    }

    /// <summary>Position för blockets första byte, eller -1.</summary>
    static long Find(Stream iso, long from, Func<float, bool> cancelled, out bool stopped)
    {
        stopped = false;
        byte[] buffer = new byte[4 * 1024 * 1024];
        int kept = 0;
        long bufferStart = from;
        iso.Position = from;

        while (true)
        {
            int read = iso.Read(buffer, kept, buffer.Length - kept);
            if (read <= 0) return -1;
            int length = kept + read;

            int i = 2;
            while (i <= length - Pattern.Length)
            {
                i = Array.IndexOf(buffer, Pattern[0], i, length - Pattern.Length - i + 1);
                if (i < 0) break;
                if (buffer[i - 2] == Header && Matches(buffer, i)) return bufferStart + i - 2;
                i++;
            }

            // Spara slutet, blocket kan ligga över gränsen mellan två läsningar
            kept = Math.Min(BlockSize - 1, length);
            Array.Copy(buffer, length - kept, buffer, 0, kept);
            bufferStart += length - kept;

            if (cancelled != null && cancelled(iso.Position / (float)iso.Length)) { stopped = true; return -1; }
        }
    }

    static bool Matches(byte[] buffer, int at)
    {
        for (int i = 1; i < Pattern.Length; i++)
            if (buffer[at + i] != Pattern[i]) return false;
        return true;
    }

    /// <summary>Följer PS2-flaggorna: 4 = loopen börjar, 1 = sista blocket, 2 = hoppa tillbaka.</summary>
    static short[] DecodeLoop(Stream iso, long start, out string error)
    {
        List<byte[]> blocks = new List<byte[]>();
        int loopStart = 0;
        bool ended = false;
        iso.Position = start;

        while (blocks.Count < MaxBlocks && !ended)
        {
            byte[] block = new byte[BlockSize];
            int got = 0, n;
            while (got < BlockSize && (n = iso.Read(block, got, BlockSize - got)) > 0) got += n;
            if (got < BlockSize || (block[0] >> 4) >= F0.Length || block[1] > 7) break;

            if ((block[1] & 4) != 0) loopStart = blocks.Count;
            ended = (block[1] & 1) != 0;
            blocks.Add(block);
        }

        if (!ended || blocks.Count - loopStart < 2)
        {
            error = "Hittade början av ljudet men inte resten av loopen (" + blocks.Count + " block, flagga " +
                    (blocks.Count > 0 ? blocks[0][1].ToString() : "-") + ").";
            return null;
        }

        // Kör loopen två varv och spara det andra, då är skarven likadan som på PS2
        double p = 0, q = 0;
        short[] pcm = new short[(blocks.Count - loopStart) * SamplesPerBlock];
        for (int i = 0; i < loopStart; i++) Decode(blocks[i], ref p, ref q, null, 0);
        for (int pass = 0; pass < 2; pass++)
            for (int i = loopStart; i < blocks.Count; i++)
                Decode(blocks[i], ref p, ref q, pcm, (i - loopStart) * SamplesPerBlock);

        error = null;
        return pcm;
    }

    static void Decode(byte[] block, ref double p, ref double q, short[] output, int offset)
    {
        int filter = block[0] >> 4, shift = block[0] & 15;
        for (int i = 0; i < SamplesPerBlock; i++)
        {
            int nibble = (block[2 + i / 2] >> (i % 2 * 4)) & 15;
            double sample = ((short)(nibble << 12) >> shift) + p * F0[filter] + q * F1[filter];
            sample = Math.Max(short.MinValue, Math.Min(short.MaxValue, sample));
            q = p;
            p = sample;
            if (output != null) output[offset + i] = (short)Math.Round(sample);
        }
    }

    public static byte[] ToWav(short[] pcm, int rate)
    {
        using (MemoryStream stream = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(stream))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + pcm.Length * 2);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length * 2);
            foreach (short s in pcm) w.Write(s);
            w.Flush();
            return stream.ToArray();
        }
    }
}
