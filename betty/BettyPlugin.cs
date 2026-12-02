using System;
using BepInEx;

namespace SP2RealAlerts.Betty
{
    /// <summary>
    /// Military package. Installs the cockpit voice-alert profile (Betty / Rita)
    /// on top of the shared runtime: pull up, sink rate, terrain, overspeed,
    /// altitude and gear/flaps warnings using the military phrase sets.
    /// The RWR is a separate package (SP2RealAlerts.Rwr.dll); this one works
    /// without it — you just never hear "missile".
    /// </summary>
    [BepInPlugin(Guid, "SP2 Real Alerts - Betty", "0.10.1")]
    [BepInDependency(Plugin.Guid)]
    public class BettyPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.sp2.realalerts.betty";

        private void Awake()
        {
            AlertProfileRegistry.Profile = new BettyProfile();
            Logger.LogInfo("Betty profile online (military presets: us / cn / ru).");
        }

        private void OnDestroy()
        {
            if (AlertProfileRegistry.Profile is BettyProfile)
            {
                AlertProfileRegistry.Profile = null;
            }
        }
    }

    internal sealed class BettyProfile : IAlertProfile
    {
        public string Id
        {
            get { return "betty"; }
        }

        public string Label
        {
            get { return "Betty / Rita"; }
        }

        public string DefaultPresetId
        {
            get { return "military-us"; }
        }

        public bool Accepts(string presetId)
        {
            return !string.IsNullOrEmpty(presetId)
                && presetId.StartsWith("military", StringComparison.OrdinalIgnoreCase);
        }
    }
}
