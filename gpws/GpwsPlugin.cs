using System;
using BepInEx;

namespace SP2RealAlerts.Gpws
{
    /// <summary>
    /// Civil package. Installs the GPWS / TAWS alert profile on top of the
    /// shared runtime (SP2RealAlerts.dll): radio-altitude callouts, sink-rate and
    /// terrain warnings, minimums, RETA RD, overspeed — the airliner phrase set.
    /// </summary>
    [BepInPlugin(Guid, "SP2 Real Alerts - GPWS", "0.10.1")]
    [BepInDependency(Plugin.Guid)]
    public class GpwsPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.sp2.realalerts.gpws";

        private void Awake()
        {
            AlertProfileRegistry.Profile = new GpwsProfile();
            Logger.LogInfo("GPWS profile online (civil presets: commercial-us).");
        }

        private void OnDestroy()
        {
            if (AlertProfileRegistry.Profile is GpwsProfile)
            {
                AlertProfileRegistry.Profile = null;
            }
        }
    }

    internal sealed class GpwsProfile : IAlertProfile
    {
        public string Id
        {
            get { return "gpws"; }
        }

        public string Label
        {
            get { return "GPWS / TAWS"; }
        }

        public string DefaultPresetId
        {
            get { return "commercial-us"; }
        }

        public bool Accepts(string presetId)
        {
            if (string.IsNullOrEmpty(presetId))
            {
                return false;
            }

            return presetId.StartsWith("commercial", StringComparison.OrdinalIgnoreCase)
                || string.Equals(presetId, "a320", StringComparison.OrdinalIgnoreCase);
        }
    }
}
