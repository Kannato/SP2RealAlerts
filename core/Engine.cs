using System;
using System.Collections.Generic;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// GPWS / TAWS state machine.
    ///
    /// Two independent families of evidence:
    ///   1. reactive  — radio altitude, sink rate, gear/flaps (classic GPWS)
    ///   2. predictive — forward terrain corridor and time-to-impact (TAWS look-ahead)
    ///
    /// Neither one alone is enough. A level aircraft flying into a ridge has zero
    /// sink rate (mode 1 silent) and a healthy radio altitude until it is too late.
    /// </summary>
    internal sealed class Engine
    {
        internal const int PULL_UP = 100;
        internal const int TERRAIN_TERRAIN = 95;
        internal const int TERRAIN_AHEAD = 90;
        internal const int OVERSPEED = 85;
        internal const int OVER_G = 84;
        internal const int MAX_G = 82;
        internal const int MAX_AOA = 78;
        internal const int OVER_AOA = 79;
        internal const int SINK_RATE = 80;
        internal const int TOO_LOW_TERRAIN = 70;
        internal const int TOO_LOW_GEAR = 60;
        internal const int TOO_LOW_FLAPS = 55;
        internal const int GEAR_SPEED = 58;

        internal string Key;         // semantic id, shown on the panel
        internal string PhraseKey;   // audio clip key; null = visual-only alert
        internal string Display;     // English text that matches the spoken phrase
        internal string Reason;      // which rule fired, for the debug log
        internal int Priority;
        internal int Level;          // 0 clear, 1 caution, 2 warning
        internal float RepeatSeconds = 2.5f;
        internal float TtiSeconds = -1f;
        internal float MinClearanceFt = -1f;
        internal bool HasClearance;

        internal bool Inhibited;

        private readonly PathSample[] _buffer = new PathSample[Probe.RangeCount * 3];

        private float _now;
        private float _holdUntil;
        private bool _prevAutopilot;
        private float _apCooldown;

        private string _callout;

        internal string ConsumeCallout()
        {
            string c = _callout;
            _callout = null;
            return c;
        }

        internal void Reset()
        {
            Key = null;
            PhraseKey = null;
            Display = null;
            Reason = null;
            Priority = 0;
            Level = 0;
            TtiSeconds = -1f;
            MinClearanceFt = -1f;
            HasClearance = false;
            _callout = null;
            _holdUntil = 0f;
            _prevAutopilot = false;
            _apCooldown = 0f;
        }

        /// <summary>
        /// RWR lock / missile alerts outrank GPWS. Applied after Tick so the
        /// GPWS state machine keeps its own latch and just gets overridden for
        /// the frame.
        /// </summary>
        internal void Override(string key, string phrase, int level, float repeat, string reason)
        {
            Key = key;
            PhraseKey = phrase;
            Display = DisplayFor(phrase);
            Reason = reason;
            Level = level;
            RepeatSeconds = repeat;
            Priority = 300;
            _holdUntil = _now + 0.4f;
        }

        private struct Candidate
        {
            public int Priority;
            public int Level;
            public float Repeat;
            public string Key;
            public string Phrase;
            public string Reason;
        }

        private static Candidate Make(int priority, int level, float repeat, string key, string phrase, string reason)
        {
            return new Candidate
            {
                Priority = priority,
                Level = level,
                Repeat = repeat,
                Key = key,
                Phrase = phrase,
                Reason = reason
            };
        }

        private static Candidate Better(Candidate a, Candidate b)
        {
            return b.Priority > a.Priority ? b : a;
        }

        internal void Tick(Probe p, AlertPreset preset, float warnHeightFt, float dt)
        {
            _now += dt;

            if (p == null || !p.Valid || preset == null || Inhibited)
            {
                Reset();
                return;
            }

            float raFt = p.RaFt;
            bool onGround = p.OnGround || (p.RaValid && p.RaFt < 5f && Mathf.Abs(p.VsFpm) < 200f);


            // Autopilot disconnect is an advisory, not a warning: only for
            // presets that ship the Airbus callouts.
            if (preset.CalloutsEnabled && preset.ApDisconnectEnabled && !onGround)
            {
                if (_prevAutopilot && !p.AutopilotOn && string.IsNullOrEmpty(_callout) && _now >= _apCooldown)
                {
                    _callout = "betty_autopilot_fail";
                    _apCooldown = _now + 6f;
                }

                _prevAutopilot = p.AutopilotOn;
            }
            else
            {
                _prevAutopilot = p.AutopilotOn;
            }

            // Parked / taxiing: nothing to say.
            if (onGround && p.Vg < 5f)
            {
                Key = null;
                PhraseKey = null;
                Display = null;
                Priority = 0;
                Level = 0;
                        return;
            }

            // On the runway / rolling out: GPWS is inhibited in the real world.
            if (onGround)
            {
                Key = null;
                PhraseKey = null;
                Display = null;
                Priority = 0;
                Level = 0;
                        return;
            }

            // Takeoff / touchdown inhibit: below 30 ft with no real sink.
            if (p.RaValid && p.RaFt < 30f && p.VsFpm > -100f)
            {
                Key = null;
                PhraseKey = null;
                Display = null;
                Reason = null;
                Priority = 0;
                Level = 0;
                return;
            }

            Candidate best = default;

            // ---------------- predictive terrain ----------------
            float warnM = warnHeightFt / 3.28084f;
            float theta = preset.ThetaFloorDeg * Mathf.Deg2Rad;
            float slopeTan = Mathf.Tan(theta);

            int n = preset.GpwsEnabled ? p.SampleForward(preset, _buffer) : 0;
            float tti = -1f;
            float minClearance = float.MaxValue;
            bool clearanceAlert = false;
            bool lateralCaution = false;
            float ground0 = p.GroundY;
            bool haveGround0 = !float.IsNaN(ground0);

            for (int i = 0; i < n; i++)
            {
                PathSample s = _buffer[i];
                if (s.Clearance < minClearance)
                {
                    minClearance = s.Clearance;
                }

                // Look-ahead only matters for terrain that *rises* into the path.
                // A normal descent over flat ground would otherwise extrapolate
                // straight into the runway and fire PULL UP on every approach.
                bool terrainRise = haveGround0 && s.GroundY > ground0 + preset.TerrainRiseFt;
                if (!terrainRise)
                {
                    continue;
                }

                // Cap the climb-gradient term at one extra warn height so a
                // 60 s look-ahead does not demand a 3000 ft bubble.
                float required = warnM + Mathf.Min(p.Vg * slopeTan * s.T, warnM);

                if (s.Lateral == 0)
                {
                    // Only the centreline may escalate to PULL UP. Hills beside
                    // a runway must not trigger it on a normal approach.
                    if (s.Clearance <= 0f && tti < 0f)
                    {
                        tti = s.T;
                    }

                    if (s.Clearance < required)
                    {
                        clearanceAlert = true;
                    }
                }
                else if (s.Clearance < required * 0.5f)
                {
                    lateralCaution = true;
                }
            }

            HasClearance = n > 0;
            MinClearanceFt = minClearance == float.MaxValue ? -1f : minClearance * 3.28084f;
            TtiSeconds = tti;

            // Already climbing out of the way: do not nag.
            bool escaping = p.Vy > 0.5f;
            bool takeoffClimb = p.Vy > 1f && p.RaFt < 400f && !p.GearDown;
            bool predictiveAllowed = preset.GpwsEnabled && (!p.RaValid || p.RaFt > 50f) && !takeoffClimb
                && (!preset.PredictiveRequiresDescent || p.VsFpm < -100f);
            if (!escaping && predictiveAllowed && n > 0)
            {
                if (tti >= 0f && tti < preset.WarningTtiSeconds)
                {
                    best = Better(best, Make(PULL_UP, 2, 0.1f, "pull_up", preset.PhrasePullUp, "predictive-tti"));
                }
                else if (tti >= 0f && tti < preset.CautionTtiSeconds)
                {
                    best = Better(best, Make(TERRAIN_AHEAD, 1, 2.5f, "terrain_ahead", preset.PhraseTooLowTerrain, "predictive-tti-caution"));
                }
                else if (clearanceAlert || lateralCaution)
                {
                    best = Better(best, Make(TERRAIN_AHEAD, 1, 2.5f, "terrain_ahead", preset.PhraseTooLowTerrain, "predictive-clearance"));
                }
            }

            // ---------------- sink rate (GPWS mode 1) ----------------
            // A steep dive over flat ground has no terrain to look at, so the
            // only way to catch it is the barometric sink rate versus the table.
            if (p.RaValid && raFt < 2500f)
            {
                float limit = SinkLimit(raFt);
                float sink = -p.VsFpm;

                if (sink > limit * 1.30f && raFt < 1500f)
                {
                    best = Better(best, Make(PULL_UP, 2, 0.1f, "pull_up", preset.PhrasePullUp, "mode1-sink-pullup"));
                }
                else if (sink > limit && !string.IsNullOrEmpty(preset.PhraseSinkRate))
                {
                    best = Better(best, Make(SINK_RATE, 1, 2.0f, "sink_rate", preset.PhraseSinkRate, "mode1-sink"));
                }
            }


            // ---------------- configuration GPWS ----------------
            if (preset.GpwsEnabled && preset.ConfigWarningsEnabled && !onGround && p.HasGear)
            {
                // Gear not down close to the ground: "gear down". The flaps call
                // needs its own recording, otherwise it would borrow the gear clip.
                float kmh = p.Vg * 3.6f;
                bool slow = preset.GearDownMaxKph <= 0f || kmh < preset.GearDownMaxKph;

                if (p.RaValid && raFt < 500f && p.VsFpm < 300f && slow)
                {
                    if (!p.GearDown)
                    {
                        best = Better(best, Make(TOO_LOW_GEAR, 2, 1.5f, "too_low_gear", preset.PhraseTooLowGear, "mode4-gear"));
                    }
                    else if (p.Flaps < 0.05f &&
                             !string.IsNullOrEmpty(preset.PhraseTooLowFlaps) &&
                             !string.Equals(preset.PhraseTooLowFlaps, preset.PhraseTooLowGear, StringComparison.Ordinal))
                    {
                        best = Better(best, Make(TOO_LOW_FLAPS, 1, 2.0f, "too_low_flaps", preset.PhraseTooLowFlaps, "mode4-flaps"));
                    }
                }

                // Gear still hanging out at speed: "gear up", the post-takeoff
                // retract reminder. Independent of altitude.
                if (preset.GearUpSpeedKph > 0f && p.GearDown && kmh > preset.GearUpSpeedKph)
                {
                    best = Better(best, Make(GEAR_SPEED, 1, 3.0f, "gear_speed", preset.PhraseGearUp, "gear-speed"));
                }
            }

            // ---------------- speed ----------------
            if (preset.OverSpeedIasKt > 0f)
            {
                float iasKt = p.IasMs * 1.943844f;
                if (iasKt > preset.OverSpeedIasKt)
                {
                    best = Better(best, Make(OVERSPEED, 2, 2.0f, "overspeed", preset.PhraseOverSpeed, "overspeed"));
                }
            }

            // ---------------- load factor / angle of attack ----------------
            // 7 G announces "maximum G"; 8 G escalates to "over G". A repeat of 0
            // means the next call starts the moment the previous clip ends.
            if (preset.OverGLoad > 0f && p.GLoad > preset.OverGLoad)
            {
                best = Better(best, Make(OVER_G, 2, 0.1f, "over_g", preset.PhraseOverG, "g-load-over"));
            }
            else if (preset.MaxGLoad > 0f && p.GLoad > preset.MaxGLoad)
            {
                best = Better(best, Make(MAX_G, 2, 0.1f, "max_g", preset.PhraseMaxG, "g-load"));
            }

            if (preset.MaxAoaDeg > 0f && p.AoaDeg > preset.MaxAoaDeg && p.Vg > 20f)
            {
                if (preset.OverAoaDeg > 0f && p.AoaDeg > preset.OverAoaDeg)
                {
                    best = Better(best, Make(OVER_AOA, 2, 2.0f, "over_aoa", preset.PhraseOverAoa, "aoa-over"));
                }
                else
                {
                    best = Better(best, Make(MAX_AOA, 1, 2.0f, "max_aoa", preset.PhraseMaxAoa, "aoa"));
                }
            }

            // Already climbing: drop a latched terrain / PULL UP immediately
            // instead of waiting out the 3 s hold.
            if (escaping && (Key == "pull_up" || Key == "terrain_ahead" || Key == "terrain_terrain"))
            {
                Key = null;
                PhraseKey = null;
                Display = null;
                Reason = null;
                Priority = 0;
                Level = 0;
                _holdUntil = 0f;
            }

            // Load factor alerts are momentary: the instant the aircraft is back
            // below the threshold the call must stop, otherwise the 3 s hold keeps
            // replaying "maximum G" after the pull is over.
            if ((Key == "over_aoa" && preset.OverAoaDeg > 0f && p.AoaDeg < preset.OverAoaDeg) ||
                (Key == "max_aoa" && p.AoaDeg < preset.MaxAoaDeg) ||
                (Key == "max_g" && p.GLoad < preset.MaxGLoad) ||
                (Key == "over_g" && p.GLoad < preset.OverGLoad))
            {
                Key = null;
                PhraseKey = null;
                Display = null;
                Reason = null;
                Priority = 0;
                Level = 0;
                _holdUntil = 0f;
            }

            // ---------------- latch ----------------
            bool expired = _now > _holdUntil;

            if (best.Priority > 0)
            {
                if (Key == null || expired || best.Priority >= Priority)
                {
                    Key = best.Key;
                    PhraseKey = best.Phrase;
                    Display = DisplayFor(best.Phrase);
                    Reason = best.Reason;
                    Priority = best.Priority;
                    Level = best.Level;
                    RepeatSeconds = best.Repeat;
                    _holdUntil = _now + (best.Level == 2 ? 3f : 2f);
                }
            }
            else if (expired)
            {
                Key = null;
                PhraseKey = null;
                Display = null;
                Reason = null;
                Priority = 0;
                Level = 0;
            }
        }


        /// <summary>
        /// English text derived from the phrase key, so the panel and the
        /// annunciator always show exactly what is being spoken.
        /// </summary>
        internal static string DisplayFor(string phrase)
        {
            if (string.IsNullOrEmpty(phrase))
            {
                return null;
            }

            string p = phrase;
            if (p.StartsWith("warn_", StringComparison.Ordinal))
            {
                p = p.Substring(5);
            }
            else if (p.StartsWith("rwr_", StringComparison.Ordinal))
            {
                p = p.Substring(4);
            }
            else if (p.StartsWith("adv_", StringComparison.Ordinal))
            {
                p = p.Substring(4);
            }
            else if (p.StartsWith("cnt_", StringComparison.Ordinal))
            {
                return p.Substring(4);
            }

            p = p.Replace('_', ' ').ToUpperInvariant();

            if (p == "PULLUP")
            {
                return "PULL UP";
            }

            if (p == "MAX SPEED")
            {
                return "MAXIMUM SPEED";
            }

            if (p.StartsWith("MISSILE ", StringComparison.Ordinal))
            {
                p = p.Replace(" HIGH", " O'CLOCK HIGH").Replace(" LOW", " O'CLOCK LOW");
            }

            return p;
        }

        /// <summary>Classic mode-1 sink-rate envelope, fpm vs radio altitude in feet.</summary>
        internal static float SinkLimit(float raFt)
        {
            if (raFt > 2500f) return 6000f;
            if (raFt > 1000f) return Mathf.Lerp(2200f, 6000f, (raFt - 1000f) / 1500f);
            if (raFt > 500f) return Mathf.Lerp(1500f, 2200f, (raFt - 500f) / 500f);
            if (raFt > 200f) return Mathf.Lerp(1000f, 1500f, (raFt - 200f) / 300f);
            return Mathf.Lerp(800f, 1000f, Mathf.Clamp01(raFt / 200f));
        }
    }
}
