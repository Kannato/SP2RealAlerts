using System;
using System.Collections.Generic;

namespace SP2RealAlerts
{
    /// <summary>
    /// One selectable alert package: units, thresholds, phrase keys and voice packs.
    /// Kept in code so the mod is a single DLL with no data files required.
    /// The panel only exposes two things: which preset, and the terrain warning height.
    /// </summary>
    public sealed class AlertPreset
    {
        public string Id;
        public string Label;
        public bool Metric;

        /// <summary>
        /// Voice packs in priority order. Later entries are fallbacks, so the
        /// Chinese preset can borrow Russian clips for phrases it does not have yet.
        /// "a320" is always appended by the voice engine.
        /// </summary>
        public string[] VoicePacks;

        /// <summary>Unused by this mod now that the RWR is standalone.</summary>
        public bool RwrEnabled;

        /// <summary>True when the pack has 12/3/6/9 o'clock high/low missile calls.</summary>
        public bool DirectionalRwr;

        /// <summary>Civil altitude callouts (2500/1000/鈥?RETARD). Off for non-English cockpits.</summary>
        public bool CalloutsEnabled = true;

        /// <summary>
        /// Terrain look-ahead and gear/flap configuration warnings 鈥?i.e. the
        /// classic GPWS rule set. It was written for the civil package, so the
        /// military presets switch it off and rely on the cockpit voice instead.
        /// </summary>
        public bool GpwsEnabled = true;

        /// <summary>How much the ground must rise ahead before look-ahead cares (ft).</summary>
        public float TerrainRiseFt = 20f;

        /// <summary>Require an actual descent before the look-ahead speaks (military).</summary>
        public bool PredictiveRequiresDescent = false;

        /// <summary>Gear / flap configuration warnings (civil GPWS mode 4).</summary>
        public bool ConfigWarningsEnabled = true;

        /// <summary>Remind to retract the gear above this ground speed (km/h). 0 disables.</summary>
        public float GearUpSpeedKph = 500f;

        /// <summary>"Gear down" only below this ground speed (km/h); keeps the two
        /// gear callouts from fighting each other during retraction. 0 disables.</summary>
        public float GearDownMaxKph = 300f;

        /// <summary>Default terrain warning height, in feet (canonical storage unit).</summary>
        public float WarnHeightFt;
        public float MinimumsFt;

        public float LookAheadSeconds = 60f;
        public float CautionTtiSeconds = 45f;
        public float WarningTtiSeconds = 20f;

        /// <summary>Required climb-gradient floor used by the look-ahead clearance test.</summary>
        public float ThetaFloorDeg = 3f;

        public float CorridorHalfWidthM = 90f;

        /// <summary>IAS limit for the overspeed aural, in knots. 0 disables it.</summary>
        public float OverSpeedIasKt = 350f;

        /// <summary>Play AUTOPILOT DISCONNECT when the AP drops out in flight.</summary>
        public bool ApDisconnectEnabled = true;

        /// <summary>Load-factor limit for the MAX G aural, in g. 0 disables it.</summary>
        public float MaxGLoad = 7.5f;

        /// <summary>Angle-of-attack limit for the MAX AOA aural, in degrees. 0 disables it.</summary>
        public float OverGLoad = 8.5f;
        public float MaxAoaDeg = 25f;
        public float OverAoaDeg = 30f;

        // --- Alert cues. These are semantic names, not clip names: the voice
        // bank (SP2RealAlerts.Rita.dll) decides which clip a cue plays in each
        // pack, and WAVs on disk under voice/<pack>/ override that again. ---
        public string PhrasePullUp = "betty_pull_up";
        public string PhraseSinkRate = "";
        public string PhraseTooLowGear = "betty_gear_down";
        public string PhraseGearUp = "betty_gear_up";
        public string PhraseTooLowFlaps = "";
        public string PhraseTooLowTerrain = "betty_pull_up";
        public string PhraseDontSink = "";
        public string PhraseGlideslope = "";
        public string PhraseBankAngle = "";
        public string PhraseAltitude = "";
        public string PhraseMinimums = "";
        public string PhraseApproachingMinimums = "";
        public string PhraseRetard = "";
        public string PhraseOverSpeed = "betty_max_speed";
        public string PhraseMaxG = "betty_max_g";
        public string PhraseOverG = "betty_over_g";
        public string PhraseMaxAoa = "betty_max_aoa";
        public string PhraseOverAoa = "betty_aoa_over";

        // --- RWR phrase keys ---
        public string PhraseRwrLock = "rwr_lock";
        public string PhraseRwrSearch = "rwr_waterfall";
        public string PhraseRwrMissile = "rwr_missile";

        internal AlertPreset Clone() => (AlertPreset)MemberwiseClone();
    }

    internal static class PresetStore
    {
        internal static readonly AlertPreset[] All =
        {
            new AlertPreset
            {
                Id = "military-us",
                Label = "MILITARY US",
                Metric = false,
                VoicePacks = new[] { "en-US-military" },
                RwrEnabled = true,
                DirectionalRwr = true,
                CalloutsEnabled = true,
                GpwsEnabled = true,
                // Same blunt military rule set as the Chinese preset.
                TerrainRiseFt = 120f,
                PredictiveRequiresDescent = true,
                ConfigWarningsEnabled = true,
                WarnHeightFt = 300f,
                MinimumsFt = 100f,
                LookAheadSeconds = 20f,
                CautionTtiSeconds = 16f,
                WarningTtiSeconds = 8f,
                ThetaFloorDeg = 10f,
                CorridorHalfWidthM = 45f,
                OverSpeedIasKt = 0f,
                PhraseSinkRate = ""
            },
            new AlertPreset
            {
                Id = "military-cn",
                Label = "MILITARY CN",
                Metric = true,
                VoicePacks = new[] { "zh-CN-military", "ru-RU-military" },
                RwrEnabled = true,
                // Chinese directional RWR is not available yet; use the Russian
                // 8-way missile calls for now.
                DirectionalRwr = true,
                CalloutsEnabled = true,
                GpwsEnabled = true,
                // Military terrain warning is deliberately blunter than the civil
                // GPWS: shorter look-ahead, a much bigger "ground rises" gate, and
                // it only speaks while actually descending.
                TerrainRiseFt = 120f,
                PredictiveRequiresDescent = true,
                ConfigWarningsEnabled = true,
                WarnHeightFt = 492f,   // 150 m
                MinimumsFt = 197f,     // 60 m
                LookAheadSeconds = 20f,
                CautionTtiSeconds = 16f,
                WarningTtiSeconds = 8f,
                ThetaFloorDeg = 10f,
                CorridorHalfWidthM = 45f,
                OverSpeedIasKt = 0f,
                PhraseSinkRate = ""
            },
            new AlertPreset
            {
                Id = "military-ru",
                Label = "MILITARY RU",
                Metric = true,
                VoicePacks = new[] { "ru-RU-military" },
                RwrEnabled = true,
                DirectionalRwr = true,
                CalloutsEnabled = true,
                GpwsEnabled = true,
                // Military terrain warning is deliberately blunter than the civil
                // GPWS: shorter look-ahead, a much bigger "ground rises" gate, and
                // it only speaks while actually descending.
                TerrainRiseFt = 120f,
                PredictiveRequiresDescent = true,
                ConfigWarningsEnabled = true,
                WarnHeightFt = 492f,   // 150 m
                MinimumsFt = 197f,     // 60 m
                LookAheadSeconds = 20f,
                CautionTtiSeconds = 16f,
                WarningTtiSeconds = 8f,
                ThetaFloorDeg = 10f,
                CorridorHalfWidthM = 45f,
                OverSpeedIasKt = 0f,
                PhraseSinkRate = ""
            },
        };

        internal static AlertPreset Find(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < All.Length; i++)
                {
                    if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        return All[i];
                    }
                }
            }

            return All[0];
        }

        internal static int IndexOf(string id)
        {
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        internal static List<AlertPreset> List() => new List<AlertPreset>(All);
    }
}
