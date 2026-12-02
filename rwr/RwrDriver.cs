using System;
using Assets.Scripts.Craft;
using Assets.Scripts.Flight;
using Assets.Scripts.Flight.UI.Targeting;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Drives the RWR scan and its audio. The RWR mod owns this loop: it does
    /// not need the alert engine, the Alert Unit part or any preset, so the mod
    /// is fully functional when installed on its own.
    ///
    /// Three cues are played on three independent channels, each with its own
    /// timer, so they overlap instead of replacing one another:
    ///   RWR  - what the scope labels show (SRC / TRK / MSL)
    ///   LWS  - the MISSILE box flashing
    ///   Rita - the Chinese bearing callout for the missile
    /// </summary>
    internal sealed class RwrDriver : MonoBehaviour
    {
        private Rwr _rwr;
        private RwrAudio _audio;
        private float _rangeM = 20000f;
        internal bool AudioOn = true;
        internal bool SuppressVanillaLock = true;
        internal bool SuppressVanillaTargetTone = true;

        // Everything the stock game uses to shout at you (GPWS, stall, overspeed,
        // gear, betty...) is silenced by clip name, so our own voices win.
        internal bool MuteVanillaAlerts = true;
        internal string MuteVanillaTokens =
            "warn,alert,caution,lock,missile,gpws,taws,terrain,pull,sink,stall,overspeed," +
            "beep,betty,rwr,tone,bingo,master,eject,too low,minimums,retard,gear";
        internal bool LogVanillaAudio = false;

        private readonly System.Collections.Generic.HashSet<string> _loggedClips =
            new System.Collections.Generic.HashSet<string>();
        internal bool DebugAudio;
        internal BepInEx.Logging.ManualLogSource Log;

        private float _muteAt;
        private float _rwrNextAt;
        private float _lwsNextAt;
        private float _ritaNextAt;
        private float _debugAt;

        internal void Configure(Rwr rwr, RwrAudio audio, float rangeM)
        {
            _rwr = rwr;
            _audio = audio;
            _rangeM = rangeM;
            if (Log != null) Log.LogInfo("[RWR] driver start");
        }

        internal void Clear()
        {
            if (_rwr != null) _rwr.Clear();
            _rwrNextAt = 0f;
            _lwsNextAt = 0f;
            _ritaNextAt = 0f;
        }

        private void Update()
        {
            if (_rwr == null) return;

            // Runs even without a craft: menu / designer screens have alert sounds too.
            MuteVanillaLockSounds();

            AircraftScript craft = null;
            FlightSceneScript scene = FlightSceneScript.Instance;
            if (scene != null && scene.LocalPlayer != null) craft = scene.LocalPlayer.Aircraft;
            if (craft == null || craft.MainCockpit == null)
            {
                _rwr.Clear();
                return;
            }

            _rwr.Tick(craft, Time.deltaTime, _rangeM);

            float now = Time.unscaledTime;

            if (DebugAudio && now > _debugAt)
            {
                _debugAt = now + 2f;
                Write("state key=" + (_rwr.GetKey() ?? "<null>")
                    + " threats=" + _rwr.Threats.Count
                    + " mlws=" + _rwr.MlwsActive
                    + " launch=" + _rwr.LaunchWarning
                    + " rita=" + (_rwr.GetRitaPhrase() ?? "<null>")
                    + " audio=" + AudioOn);
            }

            PlayChannel(now, ref _rwrNextAt, "rwr", RwrAudio.ChannelRwr,
                _rwr.GetKey(), _rwr.GetPhrase(), _rwr.GetLevel(), _rwr.GetRepeat());

            if (_rwr.MlwsActive)
            {
                PlayChannel(now, ref _lwsNextAt, "lws", RwrAudio.ChannelLws,
                    "rwr_lws", _rwr.GetLwsPhrase(), 2, 0f);
            }

            string rita = _rwr.GetRitaPhrase();
            if (!string.IsNullOrEmpty(rita))
            {
                PlayChannel(now, ref _ritaNextAt, "rita", RwrAudio.ChannelRita,
                    rita, rita, 2, 1.4f);
            }
        }

        private void PlayChannel(float now, ref float nextAt, string channel, int source,
            string key, string phrase, int level, float repeat)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(phrase)) return;
            if (now < nextAt) return;
            if (!AudioOn) return;

            float len = _audio.Play(phrase, level, source);
            if (DebugAudio) Write("play " + channel + " key=" + key + " phrase=" + phrase
                + " level=" + level + " len=" + len.ToString("0.00"));
            nextAt = now + Mathf.Max(0.15f, len) + Mathf.Max(0f, repeat);
        }

        /// <summary>
        /// The stock HUD plays two looped clips when we are searched or locked.
        /// They are loud enough to bury the RWR voice, so their sources are muted
        /// once a second: the on-screen text stays, the audio is ours.
        /// </summary>
        private void MuteVanillaLockSounds()
        {
            if (!SuppressVanillaLock && !SuppressVanillaTargetTone && !MuteVanillaAlerts)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (now < _muteAt)
            {
                return;
            }

            _muteAt = now + 1f;

            try
            {
                TargetingScript[] scripts = UnityEngine.Object.FindObjectsByType<TargetingScript>(FindObjectsSortMode.None);
                for (int i = 0; i < scripts.Length; i++)
                {
                    TargetingScript script = scripts[i];
                    if (script == null)
                    {
                        continue;
                    }

                    if (SuppressVanillaLock)
                    {
                        Silence(script.PlayerLockedSound);
                        Silence(script.PlayerWarningSound);
                    }

                    if (SuppressVanillaTargetTone)
                    {
                        // The acquiring tone loops for as long as a target stays "acquiring" -
                        // with a laser pod that is literally forever, so it has to go too.
                        Silence(script.TargetAcquiringSound);
                        Silence(script.TargetLockSound);
                    }
                }
            }
            catch (Exception)
            {
                // Muting is cosmetic: never break the scan for it.
            }

            if (MuteVanillaAlerts)
            {
                MuteByName();
            }
        }

        /// <summary>
        /// Mutes every stock sound whose clip or object name looks like an alert.
        /// Engine, wind, water and weapon sounds are deliberately left alone.
        /// </summary>
        private void MuteByName()
        {
            string[] tokens = (MuteVanillaTokens ?? string.Empty).Split(',');
            for (int t = 0; t < tokens.Length; t++)
            {
                tokens[t] = tokens[t].Trim().ToLowerInvariant();
            }

            try
            {
                AudioSource[] sources = UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
                for (int i = 0; i < sources.Length; i++)
                {
                    AudioSource source = sources[i];
                    if (source == null)
                    {
                        continue;
                    }

                    string objectName = source.gameObject != null ? source.gameObject.name : string.Empty;
                    if (objectName.StartsWith("SP2RealAlerts", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string clipName = source.clip != null ? source.clip.name : string.Empty;
                    string haystack = (clipName + " " + objectName).ToLowerInvariant();
                    if (haystack.Length <= 1)
                    {
                        continue;
                    }

                    if (LogVanillaAudio && _loggedClips.Count < 80 && _loggedClips.Add(haystack))
                    {
                        Log.LogInfo("[RWR] audio seen clip=" + clipName + " obj=" + objectName);
                    }

                    bool hit = false;
                    for (int t = 0; t < tokens.Length; t++)
                    {
                        if (tokens[t].Length > 0 && haystack.IndexOf(tokens[t], StringComparison.Ordinal) >= 0)
                        {
                            hit = true;
                            break;
                        }
                    }

                    if (!hit)
                    {
                        continue;
                    }

                    if (LogVanillaAudio && _loggedClips.Add(haystack))
                    {
                        Write("mute clip=" + clipName + " obj=" + objectName);
                    }

                    if (!source.mute)
                    {
                        Silence(source);
                    }
                }
            }
            catch (Exception)
            {
                // Same rule as above: never let a cosmetic sweep throw.
            }
        }

        private void Write(string message)
        {
            if (Log != null) Log.LogInfo("[RWR] " + message);
        }

        private static void Silence(AudioSource source)
        {
            if (source == null)
            {
                return;
            }

            source.mute = true;
            source.volume = 0f;
            source.Stop();
        }
    }
}
