using System.Collections.Generic;
using Assets.Scripts.Flight;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Mutes alert-like AudioSources that do not belong to this mod.
    ///
    /// Verified against SimplePlanes 2's Game.dll: the stock game ships no
    /// GPWS/TAWS/stall/overspeed aural warnings at all, so on a clean install
    /// this finds nothing. It exists for builds or third-party plugins that add
    /// their own "PULL UP" and would otherwise talk over ours.
    /// </summary>
    internal static class VanillaAlertMute
    {
        private static readonly string[] Tokens =
        {
            "gpws", "taws", "pullup", "pull up", "pull_up",
            "terrain", "sinkrate", "sink rate", "sink_rate",
            "too low", "too_low", "masterwarning", "master warning",
            "mastercaution", "master caution", "overspeed"
        };

        private static readonly HashSet<int> Muted = new HashSet<int>();
        private static float _nextScan;

        internal static void Tick(float dt)
        {
            if (Plugin.SuppressVanillaAlerts == null || !Plugin.SuppressVanillaAlerts.Value)
            {
                RestoreAll();
                return;
            }

            _nextScan -= dt;
            if (_nextScan > 0f)
            {
                return;
            }

            _nextScan = 2f;

            FlightSceneScript scene = FlightSceneScript.Instance;
            if (scene == null || scene.AircraftContainer == null)
            {
                return;
            }

            AudioSource[] sources = scene.AircraftContainer.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                AudioSource source = sources[i];
                if (source == null)
                {
                    continue;
                }

                if (source.gameObject.name.StartsWith("SP2RealAlerts"))
                {
                    continue;
                }

                int id = source.GetInstanceID();
                bool matches = Matches(source);

                if (matches)
                {
                    source.mute = true;
                    Muted.Add(id);
                }
                else if (Muted.Remove(id))
                {
                    source.mute = false;
                }
            }
        }

        private static bool Matches(AudioSource source)
        {
            AudioClip clip = source.clip;
            if (clip == null)
            {
                return false;
            }

            string name = (clip.name + " " + source.gameObject.name).ToLowerInvariant();
            for (int i = 0; i < Tokens.Length; i++)
            {
                if (name.Contains(Tokens[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RestoreAll()
        {
            if (Muted.Count == 0)
            {
                return;
            }

            FlightSceneScript scene = FlightSceneScript.Instance;
            if (scene != null && scene.AircraftContainer != null)
            {
                AudioSource[] sources = scene.AircraftContainer.GetComponentsInChildren<AudioSource>(true);
                for (int i = 0; i < sources.Length; i++)
                {
                    AudioSource source = sources[i];
                    if (source != null && Muted.Contains(source.GetInstanceID()))
                    {
                        source.mute = false;
                    }
                }
            }

            Muted.Clear();
        }
    }
}
