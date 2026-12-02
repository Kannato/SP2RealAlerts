using System;
using Assets.Scripts.Craft;
using Assets.Scripts.Flight;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Standalone GPWS / TAWS mod.
    ///
    /// No dependency on SimpleATC, SP2Minimap or SP2CockpitInteract. The single
    /// outward hook is <see cref="ITrafficSource"/>, which an ATC bridge can
    /// register later to feed TCAS. Everything else is computed locally from the
    /// aircraft the player is actually flying.
    /// </summary>
    [BepInPlugin(Guid, "SP2 Real Alerts", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.sp2.realalerts";
        public const string Version = "0.10.1";

        internal static Plugin Instance;
        internal static ManualLogSource Log;

        // ---- config ----
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> PresetId;
        internal static ConfigEntry<float> WarnHeightFt;
        internal static ConfigEntry<bool> VoiceEnabled;
        internal static ConfigEntry<float> VoiceVolume;
        internal static ConfigEntry<string> EchoCues;

        // RWR only: how far away an incoming missile still shows on the scope.
        // 20 km matches how War Thunder reveals active-radar shots when the
        // seeker goes active; the Alert Unit part can still raise it further.
        internal static ConfigEntry<float> RwrMissileRangeM;

        // The RWR is its own module: it neither reads nor needs the Alert Unit
        // part, so its on/off switch lives here rather than in AlertGate.
        internal static ConfigEntry<bool> RwrEnabled;
        internal static ConfigEntry<float> EchoGapSeconds;
        internal static ConfigEntry<bool> SuppressVanillaAlerts;
        internal static ConfigEntry<bool> LogAlerts;
        internal static ConfigEntry<bool> DebugWarning;
        internal static ConfigEntry<string> DesignerCategory;

        // ---- runtime ----
        internal static bool Inhibited;

        internal static Probe ProbeInstance;
        internal static Engine EngineInstance;
        internal static Voice VoiceInstance;

        private Harmony _harmony;
        private float _accumulator;
        private int _errors;
        private string _lastAlertKey;
        private string _activePresetId;
        private float _lastAlertLog;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            Enabled = Config.Bind("General", "Enabled", true,
                "Run the alert engine at all.");

            PresetId = Config.Bind("Alerts", "Preset", "military-cn",
                "One of: military-cn, military-us, military-ru.");

            WarnHeightFt = Config.Bind("Alerts", "WarnHeightFt", -1f,
                "Terrain warning height in feet. -1 = use the preset default.");

            VoiceEnabled = Config.Bind("Audio", "Voice", true,
                "Play voice clips (falls back to a synthetic aural warning).");

            VoiceVolume = Config.Bind("Audio", "Volume", 0.85f,
                new ConfigDescription("Voice volume.", new AcceptableValueRange<float>(0f, 1f)));

            SuppressVanillaAlerts = Config.Bind("Audio", "SuppressVanillaAlerts", true,
                "Mute alert-like AudioSources that do not belong to this mod. "
                + "SP2 itself has no GPWS/TAWS/stall/overspeed audio, so this is inert "
                + "on a clean install; it exists for other alert mods.");

            RwrEnabled = Config.Bind("RWR", "Enabled", true,
                "Draw and play the RWR module. Independent of any Alert Unit part.");

            RwrMissileRangeM = Config.Bind("RWR", "MissileRangeM", 20000f,
                "Distance at which an incoming missile appears on the RWR, in metres. 20000 matches War Thunder's active-radar reveal range.");

            EchoCues = Config.Bind("Audio", "EchoCues", "",
                "Clips spoken twice in a row ('GEAR, GEAR'). Comma separated clip keys or "
                + "prefix* wildcards; empty (the default) plays each clip once.");

            EchoGapSeconds = Config.Bind("Audio", "EchoGapSeconds", 0.22f,
                new ConfigDescription("Silence between the two halves of a double callout.",
                    new AcceptableValueRange<float>(0.05f, 1.5f)));

            DebugWarning = Config.Bind("Debug", "DebugWarning", false,
                "Force the panel preset and enable alerts even without an Alert Unit part.");

            DesignerCategory = Config.Bind("Designer", "Category", "Gizmo",
                "Category shown for the Alert Unit in the designer part list.");

            LogAlerts = Config.Bind("Debug", "LogAlerts", false,
                "Write a line every 2 seconds and whenever the active alert changes "
                + "(reason, RA, VS, TTI, clearance, ground, gear, flaps, IAS).");

            ProbeInstance = new Probe();
            EngineInstance = new Engine();
            VoiceInstance = new Voice();
            VoiceInstance.Init(null);

            // A config from an older version may still say "custom"; fold it
            // into the first preset so the panel and the engine agree.
            if (!string.Equals(PresetId.Value, CurrentPreset.Id, StringComparison.OrdinalIgnoreCase))
            {
                PresetId.Value = CurrentPreset.Id;
            }

            VoiceInstance.SetPacks(CurrentPreset.VoicePacks);
            VoiceInstance.SetEchoPatterns(EchoCues.Value, EchoGapSeconds.Value);

            ApplyPatches();
            AlertPartHost.Init();

            Log.LogInfo("SP2 Real Alerts " + Version + " loaded. Preset="
                + CurrentPreset.Id + ", warn=" + EffectiveWarnFt.ToString("0") + " ft."
                + " (alert profile pending: install SP2RealAlerts.Gpws or SP2RealAlerts.Betty).");
        }

        private void ApplyPatches()
        {
            _harmony = new Harmony(Guid);
            int patched = 0;
            int failed = 0;

            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                if (type == null || !type.IsDefined(typeof(HarmonyPatch), false))
                {
                    continue;
                }

                try
                {
                    _harmony.CreateClassProcessor(type).Patch();
                    patched++;
                }
                catch (Exception ex)
                {
                    failed++;
                    Log.LogWarning("Patch " + type.Name + " skipped: "
                        + ex.GetBaseException().GetType().Name + ": "
                        + ex.GetBaseException().Message);
                }
            }

            Log.LogInfo("Harmony patches: " + patched + " applied, " + failed + " skipped.");
        }

        private void Update()
        {
            if (!Enabled.Value)
            {
                return;
            }

            try
            {
                AlertPartHost.Tick();

                if (PauseManager.Paused)
                {
                    return;
                }

                _accumulator += Time.deltaTime;
                if (_accumulator < 0.05f)
                {
                    return;
                }

                float dt = _accumulator;
                _accumulator = 0f;
                Tick(dt);
                _errors = 0;
            }
            catch (Exception ex)
            {
                _errors++;
                if (_errors <= 3)
                {
                    Log.LogWarning("Update failed: " + ex);
                }

                if (_errors >= 300)
                {
                    Enabled.Value = false;
                    Log.LogError("SP2 Real Alerts disabled itself after repeated errors.");
                }
            }
        }

        private void Tick(float dt)
        {
            Assets.Scripts.Scenes.SceneManager scenes =
                Assets.Scripts.Game.Instance != null ? Assets.Scripts.Game.Instance.SceneManager : null;

            if (scenes == null
                || !scenes.InFlightScene
                || scenes.InFlightDesigner
                || scenes.InMenuScene
                || scenes.InDesignerScene)
            {
                ProbeInstance.Clear();
                EngineInstance.Reset();
                VoiceInstance.StopAll();
                return;
            }

            FlightSceneScript scene = FlightSceneScript.Instance;
            AircraftScript craft = scene != null && scene.LocalPlayer != null
                ? scene.LocalPlayer.Aircraft
                : null;

            if (craft == null || craft.MainCockpit == null)
            {
                ProbeInstance.Clear();
                EngineInstance.Reset();
                VoiceInstance.StopAll();
                return;
            }

            AlertPreset preset = ActivePreset;
            bool alertsOn;
            bool rwrOn;

            if (DebugWarning != null && DebugWarning.Value)
            {
                alertsOn = true;
            }
            else if (!AlertGate.HasPart)
            {
                // No Alert Unit: the player wants the normal built-in behaviour.
                alertsOn = true;
            }
            else if (AlertGate.HasUnit)
            {
                alertsOn = AlertGate.AlertsEnabled;
            }
            else
            {
                // Parts exist but none/multiple are active.
                alertsOn = false;
            }

            // The RWR never consults the Alert Unit part: whatever instrument
            // wants to read our contacts does that on its own side.
            rwrOn = RwrEnabled == null || RwrEnabled.Value;

            if (!alertsOn)
            {
                ProbeInstance.Clear();
                EngineInstance.Reset();
                VoiceInstance.StopAll();
                return;
            }

            // The rule engine only speaks when a profile module (GPWS or Betty)
            // is installed. With only the RWR module the base still runs the
            // voice path so the RWR callouts are audible.
            bool engineOn = AlertProfileRegistry.AlertsAvailable;
            IRwrModule rwrModule = RwrRegistry.Module;
            bool rwrOnNow = rwrOn && rwrModule != null && !Inhibited;

            if (!engineOn && !rwrOnNow)
            {
                ProbeInstance.Clear();
                EngineInstance.Reset();
                VoiceInstance.StopAll();
                return;
            }

            if (!string.Equals(preset.Id, _activePresetId, StringComparison.OrdinalIgnoreCase))
            {
                _activePresetId = preset.Id;
                VoiceInstance.SetPacks(preset.VoicePacks);
                EngineInstance.Reset();

                if (rwrModule != null)
                {
                    rwrModule.Clear();
                }
            }

            float warn = DebugWarning != null && DebugWarning.Value
                ? (WarnHeightFt.Value > 0f ? WarnHeightFt.Value : preset.WarnHeightFt)
                : preset.WarnHeightFt;

            if (engineOn)
            {
                ProbeInstance.Read(craft, dt);
                EngineInstance.Inhibited = Inhibited;
                EngineInstance.Tick(ProbeInstance, preset, warn, dt);
            }
            else
            {
                ProbeInstance.Clear();
                EngineInstance.Reset();
            }

            if (rwrOnNow)
            {
                float missileRangeM = RwrMissileRangeM != null ? RwrMissileRangeM.Value : 20000f;
            rwrModule.Tick(craft, dt, missileRangeM);
            }

            VoiceInstance.Drive(
                engineOn ? EngineInstance : null,
                rwrOnNow ? rwrModule : null,
                VoiceVolume.Value,
                VoiceEnabled.Value);
            Traffic.Tick(dt);
            VanillaAlertMute.Tick(dt);

            if (LogAlerts != null && LogAlerts.Value)
            {
                string key = EngineInstance.Key;
                bool changed = !string.Equals(key, _lastAlertKey, StringComparison.Ordinal);
                if (changed || Time.unscaledTime - _lastAlertLog > 2f)
                {
                    _lastAlertKey = key;
                    _lastAlertLog = Time.unscaledTime;
                    Log.LogInfo(string.Format(
                        "ALERT {0} lvl={1} reason={2} ra={3:0}ft raOk={4} vs={5:0}fpm tti={6:0.0}s clr={7:0}ft gnd={8:0}ft gear={9} ext={10:0.00} flaps={11:0.00} ias={12:0}kt",
                        key ?? "clear",
                        EngineInstance.Level,
                        EngineInstance.Reason ?? "-",
                        ProbeInstance.RaValid ? ProbeInstance.RaFt : -1f,
                        ProbeInstance.RaValid,
                        ProbeInstance.VsFpm,
                        EngineInstance.TtiSeconds,
                        EngineInstance.MinClearanceFt,
                        ProbeInstance.GroundY,
                        ProbeInstance.GearDown,
                        ProbeInstance.GearExtension,
                        ProbeInstance.Flaps,
                        ProbeInstance.IasMs * 1.943844f));
                }
            }
        }

        internal static AlertPreset CurrentPreset
        {
            get
            {
                AlertPreset preset = PresetStore.Find(PresetId != null ? PresetId.Value : null);

                // A GPWS install must not end up on a military preset (and vice
                // versa): fall back to the profile's default when the configured
                // id belongs to the other family.
                if (!AlertProfileRegistry.Accepts(preset.Id))
                {
                    preset = PresetStore.Find(AlertProfileRegistry.DefaultPresetId);
                }

                return preset;
            }
        }

        internal static AlertPreset ActivePreset
        {
            get
            {
                if (DebugWarning != null && DebugWarning.Value)
                {
                    return CurrentPreset;
                }

                if (AlertGate.HasUnit && AlertGate.UnitPreset != null)
                {
                    return AlertGate.UnitPreset;
                }

                return CurrentPreset;
            }
        }

        internal static float EffectiveWarnFt
        {
            get
            {
                float value = WarnHeightFt != null ? WarnHeightFt.Value : -1f;
                return value > 0f ? value : CurrentPreset.WarnHeightFt;
            }
        }

    }
}
