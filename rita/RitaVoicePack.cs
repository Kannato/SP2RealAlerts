using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Embedded clip bank, split out of the core DLL so the voice assets can be
    /// swapped without rebuilding the logic. Resources are named
    /// SP2RealAlerts.voice.&lt;pack&gt;.&lt;key&gt;.wav and are looked up in the
    /// preset's pack order, exactly like the old in-core lookup.
    ///
    /// Files on disk under BepInEx/plugins/SP2RealAlerts/voice/&lt;pack&gt;/ are
    /// still checked first by the core, so dropping a DCS rip there overrides
    /// everything here.
    /// </summary>
    internal sealed class RitaVoicePack : IEmbeddedVoicePack
    {
        private const string Prefix = "SP2RealAlerts.voice.";

        private readonly ManualLogSource _log;
        private int _hits;

        internal RitaVoicePack(ManualLogSource log)
        {
            _log = log;
        }

        internal int Hits
        {
            get { return _hits; }
        }

        internal static int EmbeddedClipCount
        {
            get
            {
                string[] names = typeof(RitaVoicePack).Assembly.GetManifestResourceNames();
                int count = 0;
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].StartsWith(Prefix, StringComparison.Ordinal))
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>
        /// Cue -> recording, per voice pack. The core only knows semantic cues
        /// ("warn_pull_up"); this table is where each bank's actual wording is
        /// decided, so swapping in a DCS pack never touches the core DLL.
        /// A cue with no entry keeps its own name as the clip name.
        /// </summary>
        private static readonly Dictionary<string, Dictionary<string, string>> Cues =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
            {
                {
                    "en-US-military", Map(
                        "warn_pull_up=rwr_pullup",
                        "warn_overspeed=rwr_max_speed",
                        "warn_sink_rate=rwr_warning",
                        "warn_dont_sink=rwr_warning",
                        "warn_too_low_gear=rwr_gear_up",
                        "warn_too_low_flaps=rwr_warning",
                        "warn_too_low_terrain=rwr_warning",
                        "rwr_lock=rwr_warning")
                },
                {
                    "ru-RU-military", Map(
                        "warn_pull_up=rwr_pullup",
                        "warn_overspeed=rwr_max_speed",
                        "warn_sink_rate=rwr_warning",
                        "warn_dont_sink=rwr_warning",
                        "warn_too_low_gear=rwr_warning",
                        "warn_too_low_flaps=rwr_warning",
                        "warn_too_low_terrain=rwr_warning",
                        "rwr_lock=rwr_warning")
                },
                {
                    // The Chinese pack now ships real Rita audio under the cue
                    // clip names themselves (betty_pull_up.wav, betty_max_speed.wav, ...),
                    // so the Chinese bank needs no redirection at all. Airliner-style
                    // GPWS cues (warn_*/adv_*) belong to the separate GPWS mod, not here.
                    "zh-CN-military", Map()
                }
            };

        private static Dictionary<string, string> Map(params string[] pairs)
        {
            Dictionary<string, string> table = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < pairs.Length; i++)
            {
                int split = pairs[i].IndexOf('=');
                if (split <= 0)
                {
                    continue;
                }

                table[pairs[i].Substring(0, split)] = pairs[i].Substring(split + 1);
            }

            return table;
        }

        public string Resolve(string cue)
        {
            if (string.IsNullOrEmpty(cue))
            {
                return cue;
            }

            string[] packs = VoicePackRegistry.ActivePacks;
            if (packs == null)
            {
                return cue;
            }

            for (int i = 0; i < packs.Length; i++)
            {
                Dictionary<string, string> table;
                if (string.IsNullOrEmpty(packs[i]) || !Cues.TryGetValue(packs[i], out table) || table == null)
                {
                    continue;
                }

                // The first pack that has a table owns the wording for the whole
                // call. Falling through to the next pack here used to leak that
                // pack's language: with packs { zh-CN-military, ru-RU-military }
                // a cue missing from the Chinese table was resolved by the Russian
                // table and spoken in Russian.
                string mapped;
                if (table.TryGetValue(cue, out mapped) && !string.IsNullOrEmpty(mapped))
                {
                    return mapped;
                }

                return cue;
            }

            return cue;
        }

        public AudioClip GetClip(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return null;
            }

            string[] packs = VoicePackRegistry.ActivePacks;
            if (packs == null || packs.Length == 0)
            {
                return null;
            }

            for (int i = 0; i < packs.Length; i++)
            {
                if (string.IsNullOrEmpty(packs[i]))
                {
                    continue;
                }

                string name = Prefix + packs[i] + "." + key + ".wav";
                try
                {
                    using (Stream stream = typeof(RitaVoicePack).Assembly.GetManifestResourceStream(name))
                    {
                        if (stream == null)
                        {
                            continue;
                        }

                        byte[] bytes = new byte[stream.Length];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int n = stream.Read(bytes, read, bytes.Length - read);
                            if (n <= 0)
                            {
                                break;
                            }

                            read += n;
                        }

                        AudioClip clip = WavLoader.Load(bytes, name);
                        if (clip != null)
                        {
                            _hits++;
                            return clip;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _log.LogWarning("embedded clip failed: " + name + " (" + ex.Message + ")");
                }
            }

            return null;
        }
    }
}
