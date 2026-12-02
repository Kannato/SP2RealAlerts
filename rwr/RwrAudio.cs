using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Self-contained audio for the RWR module. It never references the alert
    /// engine: it looks for the voice drops on disk (plugins\SP2RealAlerts\voice\*)
    /// and falls back to the two synthetic SPO-15 style tones when a cue is
    /// missing. That keeps the RWR mod usable on its own (no Betty/Rita needed)
    /// while still speaking the recorded bearing callouts as soon as the voice
    /// mod is installed.
    /// </summary>
    internal sealed class RwrAudio
    {
        private readonly Dictionary<string, AudioClip> _cache = new Dictionary<string, AudioClip>();
        private readonly string[] _dirs;
        private readonly AudioClip _warnBeep;
        private readonly AudioClip _cautionBeep;

        internal float Volume = 0.85f;

        /// <summary>One source per channel so RWR, LWS and Rita never cut each other off.</summary>
        internal const int ChannelRwr = 0;
        internal const int ChannelLws = 1;
        internal const int ChannelRita = 2;

        private readonly AudioSource[] _channels = new AudioSource[3];

        internal RwrAudio(Transform parent, string[] packs)
        {
            string[] names = { "SP2RealAlertsRwrVoice", "SP2RealAlertsLwsVoice", "SP2RealAlertsRitaVoice" };
            for (int c = 0; c < names.Length; c++)
            {
                GameObject go = new GameObject(names[c]);
                go.transform.SetParent(parent, false);
                AudioSource source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.dopplerLevel = 0f;
                source.ignoreListenerPause = true;
                _channels[c] = source;
            }

            string root = Path.Combine(Paths.PluginPath, "SP2RealAlerts", "voice");
            List<string> dirs = new List<string>();
            if (packs != null)
            {
                for (int i = 0; i < packs.Length; i++)
                {
                    if (string.IsNullOrEmpty(packs[i])) continue;
                    string d = Path.Combine(root, packs[i]);
                    if (Directory.Exists(d)) dirs.Add(d);
                }
            }
            if (Directory.Exists(root)) dirs.Add(root);
            _dirs = dirs.ToArray();

            _warnBeep = Tone("rwr_warn_beep", 880f, 0.16f);
            _cautionBeep = Tone("rwr_caution_beep", 520f, 0.14f);
        }

        /// <summary>Plays a cue and returns its length in seconds (0 when silent).</summary>
        internal float Play(string key, int level)
        {
            return Play(key, level, ChannelRwr);
        }

        internal float Play(string key, int level, int channel)
        {
            AudioClip clip = GetClip(key);
            if (clip == null) clip = level >= 2 ? _warnBeep : _cautionBeep;
            if (clip == null) return 0f;

            AudioSource source = _channels[Mathf.Clamp(channel, 0, _channels.Length - 1)];
            if (source == null) return 0f;
            source.PlayOneShot(clip, Mathf.Clamp01(Volume));
            return clip.length;
        }

        private AudioClip GetClip(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            AudioClip cached;
            if (_cache.TryGetValue(key, out cached)) return cached;

            AudioClip clip = null;
            for (int i = 0; i < _dirs.Length && clip == null; i++)
            {
                string path = Path.Combine(_dirs[i], key + ".wav");
                if (File.Exists(path)) clip = LoadWav(path);
            }
            _cache[key] = clip;
            return clip;
        }

        private static AudioClip LoadWav(string path)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length < 44) return null;
                if (bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F') return null;

                int channels = 1;
                int rate = 44100;
                int bits = 16;
                int dataOffset = -1;
                int dataLength = 0;

                int pos = 12;
                while (pos + 8 <= bytes.Length)
                {
                    string id = "" + (char)bytes[pos] + (char)bytes[pos + 1] + (char)bytes[pos + 2] + (char)bytes[pos + 3];
                    int size = BitConverter.ToInt32(bytes, pos + 4);
                    int body = pos + 8;
                    if (id == "fmt " && body + 16 <= bytes.Length)
                    {
                        channels = BitConverter.ToInt16(bytes, body + 2);
                        rate = BitConverter.ToInt32(bytes, body + 4);
                        bits = BitConverter.ToInt16(bytes, body + 14);
                    }
                    else if (id == "data")
                    {
                        dataOffset = body;
                        dataLength = size;
                        break;
                    }
                    if (size < 0) break;
                    pos = body + size + (size & 1);
                }

                if (dataOffset < 0 || bits != 16) return null;
                if (dataLength <= 0 || dataOffset + dataLength > bytes.Length) dataLength = bytes.Length - dataOffset;

                int frameCount = dataLength / (2 * Mathf.Max(1, channels));
                if (frameCount <= 0) return null;

                float[] samples = new float[frameCount];
                for (int i = 0; i < frameCount; i++)
                {
                    float sum = 0f;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        short s = BitConverter.ToInt16(bytes, dataOffset + (i * channels + ch) * 2);
                        sum += s / 32768f;
                    }
                    samples[i] = sum / channels;
                }

                AudioClip clip = AudioClip.Create(Path.GetFileNameWithoutExtension(path), frameCount, 1, rate, false);
                clip.SetData(samples, 0);
                return clip;
            }
            catch
            {
                return null;
            }
        }

        private static AudioClip Tone(string name, float hz, float seconds)
        {
            int rate = 44100;
            int count = Mathf.Max(1, (int)(rate * seconds));
            float[] data = new float[count];
            int fade = Mathf.Min(rate / 100, count / 4);
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / rate;
                float env = 1f;
                if (i < fade) env = (float)i / fade;
                else if (i > count - fade) env = (float)(count - i) / fade;
                data[i] = Mathf.Sin(2f * Mathf.PI * hz * t) * 0.6f * env;
            }
            AudioClip clip = AudioClip.Create(name, count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
