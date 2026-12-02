using System;
using Assets.Scripts.Craft;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Optional radar-warning module. Implemented and registered by
    /// SP2RealAlerts.Rwr.dll. The core DLL works without it: with no module the
    /// plugin still does GPWS/TAWS/callouts, it just never says "missile".
    /// </summary>
    public interface IRwrModule
    {
        void Tick(AircraftScript craft, float dt, float rangeM);

        void Clear();

        string GetKey();

        string GetPhrase();

        int GetLevel();

        float GetRepeat();
    }

    /// <summary>Registration point: the RWR DLL installs itself here on Awake.</summary>
    public static class RwrRegistry
    {
        public static IRwrModule Module;
    }

    /// <summary>
    /// Optional embedded clip bank. Implemented and registered by
    /// SP2RealAlerts.Rita.dll. WAVs on disk under voice/&lt;pack&gt;/ always win;
    /// this is only the fallback baked into a DLL.
    /// </summary>
    public interface IEmbeddedVoicePack
    {
        AudioClip GetClip(string key);

        /// <summary>
        /// Translates a semantic alert cue (for example "warn_pull_up") into the
        /// clip name this voice bank actually recorded for the active packs.
        /// Returning null or the cue itself means "no preference".
        /// </summary>
        string Resolve(string cue);
    }

    /// <summary>
    /// Alert profile supplied by a functional module: SP2RealAlerts.Gpws.dll
    /// (airliner GPWS/TAWS) or SP2RealAlerts.Betty.dll (military cockpit voice).
    /// The core DLL keeps the probe + rule engine; without a profile it stays
    /// silent, so installing the base alone never double-beeps with a module.
    /// </summary>
    public interface IAlertProfile
    {
        /// <summary>"gpws" or "betty".</summary>
        string Id { get; }

        string Label { get; }

        /// <summary>Preset used when the configured one belongs to another profile.</summary>
        string DefaultPresetId { get; }

        /// <summary>True when this profile owns the preset id (civil vs military).</summary>
        bool Accepts(string presetId);
    }

    /// <summary>Registration point: the GPWS or Betty DLL installs itself here on Awake.</summary>
    public static class AlertProfileRegistry
    {
        public static IAlertProfile Profile;

        public static bool AlertsAvailable
        {
            get { return Profile != null; }
        }

        public static string DefaultPresetId
        {
            get { return Profile != null ? Profile.DefaultPresetId : "military-cn"; }
        }

        public static bool Accepts(string presetId)
        {
            IAlertProfile profile = Profile;
            return profile == null || profile.Accepts(presetId);
        }
    }

    /// <summary>Registration point for the voice pack DLL, plus the active pack list.</summary>
    public static class VoicePackRegistry
    {
        public static IEmbeddedVoicePack Pack;

        public static string[] ActivePacks = new string[0];

        /// <summary>Cue -> clip name, or the cue unchanged when no voice bank is loaded.</summary>
        public static string ResolveCue(string cue)
        {
            if (string.IsNullOrEmpty(cue))
            {
                return cue;
            }

            IEmbeddedVoicePack pack = Pack;
            if (pack == null)
            {
                return cue;
            }

            try
            {
                string mapped = pack.Resolve(cue);
                return string.IsNullOrEmpty(mapped) ? cue : mapped;
            }
            catch (Exception)
            {
                return cue;
            }
        }
    }
}
