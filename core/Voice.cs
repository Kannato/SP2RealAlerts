using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Voice playback. Clips are pre-rendered WAVs under
    /// BepInEx/plugins/SP2RealAlerts/voice/&lt;pack&gt;/&lt;key&gt;.wav.
    ///
    /// No TTS, no network, no SimpleATC dependency. If a clip is missing the mod
    /// falls back to a synthetic aural warning instead of going silent.
    /// </summary>
    internal sealed class Voice
    {
        private readonly Dictionary<string, AudioClip> _cache = new Dictionary<string, AudioClip>();
        private readonly List<string> _dirs = new List<string>();
        private readonly List<string> _packs = new List<string>();

        private string _root;
        private AudioSource _source;
        private AudioClip _warnBeep;
        private AudioClip _cautionBeep;

        private float _lastPlay = -99f;
        private float _gpwsEndsAt = -99f;
        private string _lastGpwsKey;
        private string _lastRwrKey;
        private float _gpwsLastPlay = -99f;
        private float _rwrLastPlay = -99f;
        private int _currentPriority;
        private string _lastSource = "rwr";

        private readonly List<string> _testQueue = new List<string>();
        private int _testIndex;
        private bool _testing;
        private float _testNext;

        // Cues that are spoken twice ("nag" style: GEAR, GEAR). Patterns are
        // plain names or "prefix*" wildcards, matched against the clip key.
        private readonly List<string> _echoPatterns = new List<string>();
        private string _echoKey;
        private float _echoAt = -99f;
        private float _echoVolume = 0.85f;
        private float _echoGap = 0.22f;

        internal bool HasAnyClips { get; private set; }

        /// <summary>
        /// Sets which clips are announced twice. <paramref name="csv"/> is a
        /// comma separated list of clip keys or "prefix*" wildcards.
        /// </summary>
        internal void SetEchoPatterns(string csv, float gapSeconds)
        {
            _echoPatterns.Clear();
            _echoGap = Mathf.Clamp(gapSeconds, 0.05f, 1.5f);

            if (string.IsNullOrEmpty(csv))
            {
                return;
            }

            string[] parts = csv.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim();
                if (s.Length > 0)
                {
                    _echoPatterns.Add(s.ToLowerInvariant());
                }
            }
        }

        private bool ShouldEcho(string key)
        {
            if (string.IsNullOrEmpty(key) || _echoPatterns.Count == 0)
            {
                return false;
            }

            string k = key.ToLowerInvariant();
            for (int i = 0; i < _echoPatterns.Count; i++)
            {
                string p = _echoPatterns[i];
                if (p.EndsWith("*", StringComparison.Ordinal))
                {
                    if (k.StartsWith(p.Substring(0, p.Length - 1), StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                else if (string.Equals(k, p, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void ScheduleEcho(string key, float length, float volume)
        {
            if (!ShouldEcho(key))
            {
                return;
            }

            _echoKey = key;
            _echoVolume = volume;
            _echoAt = Time.unscaledTime + Mathf.Max(0.08f, length) + _echoGap;
        }

        internal void Init(Transform parent)
        {
            _root = Path.Combine(Paths.PluginPath, "SP2RealAlerts");

            GameObject go = new GameObject("SP2RealAlertsVoice");
            UnityEngine.Object.DontDestroyOnLoad(go);
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            _source = go.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = false;
            _source.spatialBlend = 0f;
            _source.dopplerLevel = 0f;
            _source.volume = 1f;
            _source.ignoreListenerPause = true;
        }

        internal void SetPacks(string[] packs)
        {
            _dirs.Clear();
            _packs.Clear();
            _cache.Clear();
            HasAnyClips = false;

            _testing = false;
            _testQueue.Clear();
            _testIndex = 0;

            if (packs != null)
            {
                for (int i = 0; i < packs.Length; i++)
                {
                    AddPack(packs[i]);
                }
            }

            VoicePackRegistry.ActivePacks = _packs.ToArray();
        }

        private void AddPack(string packId)
        {
            if (string.IsNullOrEmpty(packId) || _packs.Contains(packId))
            {
                return;
            }

            _packs.Add(packId);

            string dir = Path.Combine(_root, "voice", packId);
            if (Directory.Exists(dir))
            {
                _dirs.Add(dir);
                HasAnyClips = true;
            }
        }

        internal void Drive(Engine engine, IRwrModule rwr, float volume, bool enabled)
        {
            if (_source == null)
            {
                return;
            }

            if (_testing)
            {
                engine?.ConsumeCallout();

                if (_source.isPlaying || Time.unscaledTime < _testNext)
                {
                    return;
                }

                if (_testIndex >= _testQueue.Count)
                {
                    _testing = false;
                    _testQueue.Clear();
                    return;
                }

                float len = Play(_testQueue[_testIndex++], volume, 2, "test", 0);
                _testNext = Time.unscaledTime + Mathf.Max(0.15f, len) + 0.12f;
                return;
            }

            if (!enabled)
            {
                engine?.ConsumeCallout();
                StopAll();
                return;
            }

            float now = Time.unscaledTime;

            string gpwsKey = engine != null ? engine.PhraseKey : null;
            bool gpwsActive = !string.IsNullOrEmpty(gpwsKey);
            int gpwsPriority = gpwsActive ? engine.Priority : 0;
            bool gpwsReady = gpwsActive
                && (!string.Equals(gpwsKey, _lastGpwsKey, StringComparison.Ordinal)
                    || now >= _gpwsEndsAt + Mathf.Max(0f, engine.RepeatSeconds));

            string rwrKey = rwr != null ? rwr.GetPhrase() : null;
            bool rwrActive = !string.IsNullOrEmpty(rwrKey);
            int rwrPriority = RwrPriority(rwr);
            bool rwrReady = rwrActive
                && (!string.Equals(rwrKey, _lastRwrKey, StringComparison.Ordinal)
                    || now - _rwrLastPlay >= Mathf.Max(0.5f, rwr.GetRepeat()));

            if (!gpwsActive)
            {
                _lastGpwsKey = null;
            }

            if (!rwrActive)
            {
                _lastRwrKey = null;
            }

            // Only one clip at a time, and a clip is never cut short: the
            // current one must finish before the next warning starts. The
            // pending callout stays queued in the Engine/RWR state until then.
            if (_source.isPlaying)
            {
                return;
            }

            // Second half of a double callout ("GEAR, GEAR"): repeat the same
            // clip once nothing else is speaking.
            if (_echoKey != null)
            {
                if (Time.unscaledTime < _echoAt)
                {
                    return;
                }

                string repeat = _echoKey;
                _echoKey = null;
                Play(repeat, _echoVolume, 2, "echo", 0);
                return;
            }

            if (gpwsReady && rwrReady)
            {
                if (gpwsPriority > rwrPriority)
                {
                    PlayGpws(engine, gpwsKey, volume);
                }
                else if (rwrPriority > gpwsPriority)
                {
                    PlayRwr(rwr, rwrKey, volume);
                }
                else
                {
                    // GPWS and RWR are both top priority: alternate.
                    if (string.Equals(_lastSource, "gpws", StringComparison.Ordinal))
                    {
                        PlayRwr(rwr, rwrKey, volume);
                    }
                    else
                    {
                        PlayGpws(engine, gpwsKey, volume);
                    }
                }

                return;
            }

            if (gpwsReady)
            {
                PlayGpws(engine, gpwsKey, volume);
                return;
            }

            if (rwrReady)
            {
                PlayRwr(rwr, rwrKey, volume);
                return;
            }

            if (!gpwsActive && !rwrActive)
            {
                string callout = engine != null ? engine.ConsumeCallout() : null;
                if (!string.IsNullOrEmpty(callout))
                {
                    float len = Play(callout, volume, 0, "callout", 20);
                    ScheduleEcho(callout, len, volume);
                }
            }
            else
            {
                engine?.ConsumeCallout();
            }
        }

        private static int RwrPriority(IRwrModule rwr)
        {
            string key = rwr != null ? rwr.GetKey() : null;
            if (string.IsNullOrEmpty(key))
            {
                return 0;
            }

            if (key == "rwr_missile" || key == "rwr_lock")
            {
                return 100;
            }

            if (key == "rwr_search")
            {
                return 60;
            }

            return 50;
        }

        private void PlayGpws(Engine engine, string key, float volume)
        {
            float len = Play(key, volume, engine.Level, "gpws", engine.Priority);
            _lastGpwsKey = key;
            _gpwsLastPlay = Time.unscaledTime;
            // Repeat intervals count from the end of the clip, so a 0.1 s value
            // really is a 0.1 s gap and not a 0.1 s start-to-start interval.
            _gpwsEndsAt = Time.unscaledTime + Mathf.Max(0.05f, len);
            ScheduleEcho(key, len, volume);
        }

        private void PlayRwr(IRwrModule rwr, string key, float volume)
        {
            Play(key, volume, rwr.GetLevel(), "rwr", RwrPriority(rwr));
            _lastRwrKey = key;
            _rwrLastPlay = Time.unscaledTime;
        }

        internal void StopAll()
        {
            _testing = false;
            _testQueue.Clear();
            _testIndex = 0;
            _lastGpwsKey = null;
            _lastRwrKey = null;
            _currentPriority = 0;
            _echoKey = null;

            if (_source != null)
            {
                _source.Stop();
            }
        }

        internal void PlayTest(AlertPreset preset)
        {
            if (preset == null)
            {
                preset = Plugin.ActivePreset;
            }

            _testQueue.Clear();
            _testIndex = 0;
            _testNext = 0f;
            _testing = true;

            if (_source != null)
            {
                _source.Stop();
            }

            Enqueue(preset.PhrasePullUp);
            Enqueue(preset.PhraseSinkRate);
            Enqueue(preset.PhraseDontSink);
            Enqueue(preset.PhraseTooLowGear);
            Enqueue(preset.PhraseTooLowFlaps);
            Enqueue(preset.PhraseTooLowTerrain);
            Enqueue(preset.PhraseOverSpeed);

            if (preset.CalloutsEnabled)
            {
                Enqueue(preset.PhraseMinimums);
                Enqueue(preset.PhraseApproachingMinimums);
                Enqueue(preset.PhraseRetard);
                Enqueue("adv_ap_disconnect");

                for (int i = 0; i < CountKeys.Length; i++)
                {
                    Enqueue(CountKeys[i]);
                }
            }

            if (preset.RwrEnabled)
            {
                Enqueue(preset.PhraseRwrLock);
                Enqueue(preset.PhraseRwrSearch);
                Enqueue(preset.PhraseRwrMissile);

                if (preset.DirectionalRwr)
                {
                    for (int i = 0; i < ClockKeys.Length; i++)
                    {
                        Enqueue(ClockKeys[i]);
                    }
                }
            }
        }

        private static readonly string[] ClockKeys =
        {
            "rwr_missile_12_high", "rwr_missile_12_low",
            "rwr_missile_3_high", "rwr_missile_3_low",
            "rwr_missile_6_high", "rwr_missile_6_low",
            "rwr_missile_9_high", "rwr_missile_9_low"
        };

        private static readonly string[] CountKeys =
        {
            "cnt_2500", "cnt_1000", "cnt_500", "cnt_400", "cnt_300",
            "cnt_200", "cnt_100", "cnt_50", "cnt_40", "cnt_30",
            "cnt_20", "cnt_10", "cnt_5"
        };

        private void Enqueue(string key)
        {
            if (string.IsNullOrEmpty(key) || _testQueue.Contains(key))
            {
                return;
            }

            _testQueue.Add(key);
        }

        private float Play(string key, float volume, int level, string source, int priority)
        {
            AudioClip clip = GetClip(key);
            if (clip == null)
            {
                clip = level == 2 ? WarnBeep() : CautionBeep();
            }

            if (clip == null)
            {
                return 0f;
            }

            _source.Stop();
            _source.clip = clip;
            _source.volume = Mathf.Clamp01(volume);
            _source.Play();

            _currentPriority = priority;
            if (source == "gpws" || source == "rwr")
            {
                _lastSource = source;
            }

            _lastPlay = Time.unscaledTime;
            return clip.length;
        }

        /// <summary>
        /// Maps a twelve-sector missile key such as "rwr_missile_7_high" to the
        /// nearest recorded cardinal sector, e.g. "rwr_missile_6_high".
        /// Returns null when the key is not a directional missile call.
        /// </summary>
        private static string NearestCardinalMissileKey(string key)
        {
            const string prefix = "rwr_missile_";
            if (key == null || !key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }

            int i = prefix.Length;
            int clock = 0;
            bool digits = false;
            while (i < key.Length && key[i] >= '0' && key[i] <= '9')
            {
                clock = clock * 10 + (key[i] - '0');
                digits = true;
                i++;
            }

            if (!digits || clock < 1 || clock > 12)
            {
                return null;
            }

            string vertical = key.Substring(i);
            float bearing = (clock % 12) * 30f;
            int sector = Mathf.RoundToInt(bearing / 90f);
            int cardinal = (sector % 4) * 3;
            if (cardinal == 0)
            {
                cardinal = 12;
            }

            return prefix + cardinal + vertical;
        }

        private AudioClip GetClip(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            // The voice bank owns the wording. A cue such as "warn_pull_up" is
            // spoken as "rwr_pullup" by a Betty pack; a future DCS pack maps the
            // same cue to its own recording without touching the core.
            key = VoicePackRegistry.ResolveCue(key);

            if (_cache.TryGetValue(key, out AudioClip cached))
            {
                return cached;
            }

            AudioClip clip = null;
            for (int i = 0; i < _dirs.Count; i++)
            {
                string path = Path.Combine(_dirs[i], key + ".wav");
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    clip = WavLoader.Load(path);
                    if (clip != null)
                    {
                        break;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("voice clip failed: " + path + " (" + ex.Message + ")");
                }
            }

            // Built-in callouts. These are embedded in the DLL, so the plugin
            // still works with no data files at all.
            if (clip == null)
            {
                clip = GetEmbedded(key);
            }

            // Directional missile calls. The twelve-sector keys (rwr_missile_5_high ...)
            // exist on the scope, but the shipped packs only record the four cardinal
            // sectors, so snap to the nearest cardinal clip first and only then fall
            // back to the generic "MISSILE" callout.
            if (clip == null && key.StartsWith("rwr_missile_", StringComparison.Ordinal))
            {
                string cardinalKey = NearestCardinalMissileKey(key);
                if (cardinalKey != null && !string.Equals(cardinalKey, key, StringComparison.Ordinal))
                {
                    clip = GetClip(cardinalKey);
                }

                if (clip == null)
                {
                    clip = GetClip("rwr_missile");
                }
            }

            _cache[key] = clip;
            return clip;
        }

        private AudioClip GetEmbedded(string key)
        {
            IEmbeddedVoicePack pack = VoicePackRegistry.Pack;
            if (pack == null)
            {
                return null;
            }

            try
            {
                return pack.GetClip(key);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("embedded clip failed: " + key + " (" + ex.Message + ")");
                return null;
            }
        }

        private AudioClip WarnBeep()
        {
            if (_warnBeep == null)
            {
                _warnBeep = Tone(880f, 0.16f);
            }

            return _warnBeep;
        }

        private AudioClip CautionBeep()
        {
            if (_cautionBeep == null)
            {
                _cautionBeep = Tone(520f, 0.14f);
            }

            return _cautionBeep;
        }

        private static AudioClip Tone(float frequency, float seconds)
        {
            const int rate = 22050;
            int count = Mathf.Max(1, (int)(rate * seconds));
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float fadeIn = Mathf.Clamp01(i / (rate * 0.008f));
                float fadeOut = Mathf.Clamp01((count - i) / (rate * 0.02f));
                data[i] = Mathf.Sin(2f * Mathf.PI * frequency * i / rate) * 0.32f * fadeIn * fadeOut;
            }

            AudioClip clip = AudioClip.Create("sp2ra_beep", count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }

    /// <summary>Minimal RIFF/WAVE reader for 8/16/24-bit PCM and 32-bit float.</summary>
    internal static class WavLoader
    {
        internal static AudioClip Load(string path)
        {
            return Load(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path));
        }

        internal static AudioClip Load(byte[] bytes, string name)
        {
            if (bytes == null
                || bytes.Length < 44
                || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF"
                || Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE")
            {
                return null;
            }

            int channels = 0;
            int sampleRate = 0;
            int bits = 0;
            int format = 0;
            int dataOffset = -1;
            int dataLength = 0;

            int pos = 12;
            while (pos + 8 <= bytes.Length)
            {
                string id = Encoding.ASCII.GetString(bytes, pos, 4);
                int size = BitConverter.ToInt32(bytes, pos + 4);
                int body = pos + 8;

                if (id == "fmt " && body + 16 <= bytes.Length)
                {
                    format = BitConverter.ToInt16(bytes, body);
                    channels = BitConverter.ToInt16(bytes, body + 2);
                    sampleRate = BitConverter.ToInt32(bytes, body + 4);
                    bits = BitConverter.ToInt16(bytes, body + 14);
                }
                else if (id == "data")
                {
                    dataOffset = body;
                    dataLength = Math.Min(size, bytes.Length - body);
                }

                if (size < 0)
                {
                    break;
                }

                pos = body + size + (size & 1);
            }

            if (dataOffset < 0 || channels <= 0 || sampleRate <= 0 || bits <= 0)
            {
                return null;
            }

            int bytesPerSample = bits / 8;
            if (bytesPerSample <= 0)
            {
                return null;
            }

            int frameCount = dataLength / (channels * bytesPerSample);
            if (frameCount <= 0)
            {
                return null;
            }

            float[] data = new float[frameCount * channels];
            for (int i = 0; i < data.Length; i++)
            {
                int o = dataOffset + i * bytesPerSample;

                if (format == 3 && bits == 32)
                {
                    data[i] = BitConverter.ToSingle(bytes, o);
                }
                else if (bits == 16)
                {
                    data[i] = BitConverter.ToInt16(bytes, o) / 32768f;
                }
                else if (bits == 24)
                {
                    int v = bytes[o] | (bytes[o + 1] << 8) | (bytes[o + 2] << 16);
                    if ((v & 0x800000) != 0)
                    {
                        v |= unchecked((int)0xFF000000);
                    }

                    data[i] = v / 8388608f;
                }
                else if (bits == 8)
                {
                    data[i] = (bytes[o] - 128) / 128f;
                }
                else if (bits == 32)
                {
                    data[i] = BitConverter.ToInt32(bytes, o) / 2147483648f;
                }
            }

            AudioClip clip = AudioClip.Create(
                name,
                frameCount,
                channels,
                sampleRate,
                false);

            clip.SetData(data, 0);
            return clip;
        }
    }
}
