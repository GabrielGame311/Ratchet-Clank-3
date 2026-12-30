using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace RatchetImport
{
    /// <summary>
    /// The sound of cutscenes: speech (.xvag, which is MPEG audio behind a small header) and
    /// the sound banks (.bnk) of the loading transitions. Neither is in the game's archive;
    /// they are loose files in its ps3data folder.
    /// </summary>
    internal static class RCSound
    {
        /// <summary>
        /// The sound files of a scene: one per language for speech. Looked for next to the
        /// scene and at the same place below <paramref name="soundFolder"/>.
        /// </summary>
        public static List<string> Find(RCCutsceneRef scene, string soundFolder)
        {
            var result = new List<string>();
            if (scene.kind == RCCutsceneKind.Dropoff || scene.kind == RCCutsceneKind.Takeoff)
                return result;

            var folders = new List<string> { scene.path };
            if (!string.IsNullOrEmpty(soundFolder))
                folders.Add(Path.Combine(soundFolder, Path.GetFileName(Path.GetDirectoryName(scene.path)), Path.GetFileName(scene.path)));

            string pattern = scene.kind == RCCutsceneKind.Transition ? "sound" + scene.segment + ".bnk" : "speech*.xvag";

            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder))
                    continue;

                result.AddRange(Directory.GetFiles(folder, pattern));
                if (result.Count == 0)
                    continue;

                result.Sort(StringComparer.OrdinalIgnoreCase);
                return result;
            }

            return result;
        }

        /// <summary>What to call a sound file in a menu: speech_e.xvag is English.</summary>
        public static string Label(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            int split = name.LastIndexOf('_');
            if (split < 0)
                return name;

            string variant = name.StartsWith("speech_r_", StringComparison.OrdinalIgnoreCase) ? " (version r)" : "";
            switch (name.Substring(split + 1).ToLowerInvariant())
            {
                case "e": return "English" + variant;
                case "f": return "French" + variant;
                case "g": return "German" + variant;
                case "i": return "Italian" + variant;
                case "s": return "Spanish" + variant;
                case "j": return "Japanese" + variant;
                default: return name;
            }
        }

        /// <summary>Looks for the game's own folder where RPCS3 usually keeps it. Null when there is none.</summary>
        public static string GuessFolder()
        {
            var places = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            };

            foreach (string drive in Directory.GetLogicalDrives())
                places.Add(drive);

            foreach (string place in places)
            {
                foreach (string folder in Folders(place))
                {
                    foreach (string game in Folders(Path.Combine(folder, "dev_hdd0", "game")))
                    {
                        string data = Path.Combine(game, "USRDIR", "rc3", "ps3data");
                        if (Directory.Exists(data))
                            return data;
                    }
                }
            }

            return null;
        }

        private static string[] Folders(string path)
        {
            try
            {
                return Directory.Exists(path) ? Directory.GetDirectories(path) : new string[0];
            }
            catch (Exception)
            {
                return new string[0]; // no access, or an empty disc drive
            }
        }

        /// <summary>
        /// Writes a sound file as something Unity can import, .mp3 for speech and .wav for
        /// banks, and returns its path. Null when there is nothing playable in it.
        /// </summary>
        public static string Convert(string source, string targetWithoutExtension)
        {
            byte[] data = File.ReadAllBytes(source);

            if (source.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase))
            {
                byte[] wav = BankToWav(data);
                if (wav == null)
                    return null;
                File.WriteAllBytes(targetWithoutExtension + ".wav", wav);
                return targetWithoutExtension + ".wav";
            }

            int start = MpegStart(data);
            if (start < 0)
                return null;

            using (var file = new FileStream(targetWithoutExtension + ".mp3", FileMode.Create))
                file.Write(data, start, data.Length - start);
            return targetWithoutExtension + ".mp3";
        }

        private static int MpegStart(byte[] data)
        {
            if (data.Length < 0x20 || data[0] != 'X' || data[1] != 'V' || data[2] != 'A' || data[3] != 'G')
                return -1;

            // The size of the header is little-endian here, unlike everything else.
            int header = data[4] | data[5] << 8 | data[6] << 16 | data[7] << 24;
            if (IsMpegFrame(data, header))
                return header;

            for (int i = 0x20; i < Math.Min(data.Length, 0x1000); i++)
            {
                if (IsMpegFrame(data, i))
                    return i;
            }

            return -1;
        }

        private static bool IsMpegFrame(byte[] data, int o)
        {
            return o > 0 && o + 1 < data.Length && data[o] == 0xFF && (data[o + 1] & 0xE0) == 0xE0;
        }

        // --------------------------------------------------------- sound banks

        /// <summary>
        /// The first sound of a bank. Bank header: 0x08 block offset, 0x10 sample data
        /// offset. Block: 0x16 sound count, 0x1C sounds (0x0C each: 0x04 grain count, 0x08
        /// first grain), 0x20 grains, 0x34 grain data (0x02 note, 0x03 fine tuning, 0x10
        /// sample offset, 0x14 sample size). Stereo is two samples in one sound.
        /// </summary>
        private static byte[] BankToWav(byte[] data)
        {
            int block = RCBinary.I32(data, 0x08);
            int samples = RCBinary.I32(data, 0x10);
            int count = RCBinary.U16(data, block + 0x16);
            int sounds = block + RCBinary.I32(data, block + 0x1C);
            int grains = block + RCBinary.I32(data, block + 0x20);
            int grainData = block + RCBinary.I32(data, block + 0x34);

            for (int i = 0; i < count; i++)
            {
                int sound = sounds + i * 0x0C;
                int first = grains + RCBinary.I32(data, sound + 0x08);
                var channels = new List<short[]>();
                int rate = 0;

                for (int g = 0; g < data[sound + 0x04] && channels.Count < 2; g++)
                {
                    uint grain = RCBinary.U32(data, first + g * 8);
                    if (grain >> 16 != 0x0100)
                        continue;

                    int o = grainData + (int) (grain & 0xFFFF);
                    channels.Add(DecodeAdpcm(data, samples + RCBinary.I32(data, o + 0x10), RCBinary.I32(data, o + 0x14)));
                    if (rate == 0)
                        rate = SampleRate(data[o + 0x02], data[o + 0x03]);
                }

                if (channels.Count > 0)
                    return Wav(channels, rate);
            }

            return null;
        }

        /// <summary>One recording in a bank. A sound can have several, for instance different shots.</summary>
        internal sealed class Sample
        {
            public int sound;
            public int variant;
            public int variants;
            public int start;
            public int length;
            public int rate;

            public float Seconds { get { return rate > 0 ? length / 16 * 28 / (float) rate : 0f; } }
        }

        /// <summary>Every recording in a bank; the layout is described at BankToWav.</summary>
        internal static List<Sample> Samples(byte[] data)
        {
            var result = new List<Sample>();
            int block = RCBinary.I32(data, 0x08);
            int samples = RCBinary.I32(data, 0x10);
            int count = RCBinary.U16(data, block + 0x16);
            int sounds = block + RCBinary.I32(data, block + 0x1C);
            int grains = block + RCBinary.I32(data, block + 0x20);
            int grainData = block + RCBinary.I32(data, block + 0x34);

            for (int i = 0; i < count; i++)
            {
                int sound = sounds + i * 0x0C;
                int first = grains + RCBinary.I32(data, sound + 0x08);
                var own = new List<Sample>();

                for (int g = 0; g < data[sound + 0x04]; g++)
                {
                    uint grain = RCBinary.U32(data, first + g * 8);
                    if (grain >> 16 != 0x0100)
                        continue;

                    int o = grainData + (int) (grain & 0xFFFF);
                    var sample = new Sample
                    {
                        sound = i, variant = own.Count, start = samples + RCBinary.I32(data, o + 0x10), length = RCBinary.I32(data, o + 0x14),
                        rate = SampleRate(data[o + 0x02], data[o + 0x03])
                    };

                    if (sample.length > 0 && sample.start < data.Length && !own.Exists(s => s.start == sample.start && s.rate == sample.rate))
                        own.Add(sample);
                }

                own.ForEach(s => s.variants = own.Count);
                result.AddRange(own);
            }

            return result;
        }

        /// <summary>Writes one recording as .wav and returns the path.</summary>
        internal static string WriteSample(byte[] data, Sample sample, string targetWithoutExtension)
        {
            var channel = new List<short[]> { DecodeAdpcm(data, sample.start, sample.length) };
            File.WriteAllBytes(targetWithoutExtension + ".wav", Wav(channel, sample.rate));
            return targetWithoutExtension + ".wav";
        }

        /// <summary>
        /// The rate follows from which note plays the sample at its own speed: note 60 is
        /// middle C and an octave doubles it. A note above 127 means the 48000 Hz scale.
        /// </summary>
        private static int SampleRate(int note, int fine)
        {
            bool high = note > 127;
            if (high)
                note = 256 - note;

            double pitch = Math.Min(4.0, Math.Pow(2.0, (60 - note + fine / 128.0) / 12.0));
            return (int) Math.Round((high ? 48000 : 44100) * pitch);
        }

        private static readonly double[,] Filters =
        {
            { 0, 0 }, { 60 / 64.0, 0 }, { 115 / 64.0, -52 / 64.0 }, { 98 / 64.0, -55 / 64.0 }, { 122 / 64.0, -60 / 64.0 }
        };

        /// <summary>Sony's 4-bit ADPCM: blocks of 16 bytes holding 28 samples each.</summary>
        private static short[] DecodeAdpcm(byte[] data, int start, int length)
        {
            var result = new List<short>(length / 16 * 28);
            double last = 0;
            double before = 0;

            for (int o = start; o + 16 <= Math.Min(data.Length, start + length); o += 16)
            {
                int filter = data[o] >> 4;
                int shift = data[o] & 0x0F;
                if (filter > 4)
                    filter = 0;

                for (int i = 0; i < 28; i++)
                {
                    int nibble = data[o + 2 + i / 2] >> (i % 2 * 4) & 0x0F;
                    double value = ((short) (nibble << 12) >> shift) + last * Filters[filter, 0] + before * Filters[filter, 1];
                    before = last;
                    last = value;
                    result.Add((short) Math.Max(short.MinValue, Math.Min(short.MaxValue, Math.Round(value))));
                }

                if ((data[o + 1] & 1) != 0)
                    break;
            }

            return result.ToArray();
        }

        private static byte[] Wav(List<short[]> channels, int rate)
        {
            int frames = 0;
            foreach (short[] channel in channels)
                frames = Math.Max(frames, channel.Length);

            int size = frames * channels.Count * 2;
            var stream = new MemoryStream(44 + size);
            var writer = new BinaryWriter(stream);
            writer.Write(new[] { 'R', 'I', 'F', 'F' });
            writer.Write(36 + size);
            writer.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            writer.Write(16);
            writer.Write((short) 1);
            writer.Write((short) channels.Count);
            writer.Write(rate);
            writer.Write(rate * channels.Count * 2);
            writer.Write((short) (channels.Count * 2));
            writer.Write((short) 16);
            writer.Write(new[] { 'd', 'a', 't', 'a' });
            writer.Write(size);

            for (int i = 0; i < frames; i++)
            {
                foreach (short[] channel in channels)
                    writer.Write(i < channel.Length ? channel[i] : (short) 0);
            }

            writer.Flush();
            return stream.ToArray();
        }
    }

    /// <summary>
    /// Plays a sound file outside play mode, the way the Inspector does for audio clips. That
    /// player is internal to the editor, so it is reached by name; without it the scenes
    /// simply play silently.
    /// </summary>
    internal sealed class RCSoundPlayer : IDisposable
    {
        private static readonly Type Player = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
        private static readonly MethodInfo PlayMethod = Player == null ? null : Player.GetMethod("PlayPreviewClip",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);
        private static readonly MethodInfo StopMethod = Player == null ? null : Player.GetMethod("StopAllPreviewClips",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);

        private UnityWebRequest request;
        private string file;
        private bool sounding;

        public AudioClip Clip { get; private set; }

        public static bool Available
        {
            get { return PlayMethod != null && StopMethod != null; }
        }

        /// <summary>Starts reading a sound file; <see cref="Update"/> tells when it is ready.</summary>
        public void Load(string source)
        {
            Load(source == null ? (Func<string, string>) null : target => RCSound.Convert(source, target), source);
        }

        /// <summary>The same for a sound that <paramref name="write"/> writes; it gets a path without extension.</summary>
        public void Load(Func<string, string> write, string source)
        {
            Dispose();
            if (write == null || !Available)
                return;

            string folder = Path.Combine(Application.temporaryCachePath, "RatchetImport");
            Directory.CreateDirectory(folder);

            try
            {
                file = write(Path.Combine(folder, "preview_" + Guid.NewGuid().ToString("N")));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Moby Importer] Could not read " + source + ": " + e.Message);
            }

            if (file == null)
                return;

            request = UnityWebRequestMultimedia.GetAudioClip(new Uri(file).AbsoluteUri,
                file.EndsWith(".wav") ? AudioType.WAV : AudioType.MPEG);
            request.SendWebRequest();
        }

        /// <summary>True once, when the sound has just become ready to play.</summary>
        public bool Update()
        {
            if (request == null || !request.isDone)
                return false;

            if (request.result == UnityWebRequest.Result.Success)
            {
                Clip = DownloadHandlerAudioClip.GetContent(request);
                if (Clip != null)
                    Clip.hideFlags = HideFlags.HideAndDontSave;
            }
            else
            {
                Debug.LogWarning("[Moby Importer] The sound could not be opened: " + request.error);
            }

            request.Dispose();
            request = null;
            return Clip != null;
        }

        public void Play(float time)
        {
            Stop();
            if (Clip == null || time < 0f || time >= Clip.length)
                return;

            PlayMethod.Invoke(null, new object[] { Clip, (int) (time * Clip.frequency), false });
            sounding = true;
        }

        public void Stop()
        {
            // Leaves other previews alone, such as a clip playing in the Inspector.
            if (sounding)
                StopMethod.Invoke(null, null);
            sounding = false;
        }

        public void Dispose()
        {
            Stop();

            if (request != null)
            {
                request.Abort();
                request.Dispose();
                request = null;
            }

            if (Clip != null)
                UnityEngine.Object.DestroyImmediate(Clip);
            Clip = null;

            if (file != null)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // Still open somewhere; it is in the temporary folder anyway.
                }
            }

            file = null;
        }
    }
}
