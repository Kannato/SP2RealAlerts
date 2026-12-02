namespace SP2RealAlerts
{
    /// <summary>
    /// Runtime values supplied by an Alert Unit part.
    ///
    /// The part mod calls <see cref="Submit"/> every few frames while exactly one
    /// Alert Unit exists on the local craft. No unit (or more than one) means
    /// <see cref="HasUnit"/> stays false and the alert engine is muted.
    /// </summary>
    internal static class AlertGate
    {
        public static bool HasPart { get; private set; }
        public static bool HasUnit { get; private set; }
        public static AlertPreset UnitPreset { get; private set; }
        public static bool AlertsEnabled { get; private set; }
        public static bool RwrEnabled { get; private set; }
        public static float RwrRangeM { get; private set; } = 2500f;

        public static void Submit(AlertPreset preset, bool alertsEnabled, bool rwrEnabled, float rwrRangeM)
        {
            HasPart = true;
            HasUnit = true;
            UnitPreset = preset;
            AlertsEnabled = alertsEnabled;
            RwrEnabled = alertsEnabled && rwrEnabled;
            RwrRangeM = rwrRangeM > 0f ? rwrRangeM : 2500f;
        }

        /// <summary>No Alert Unit at all: fall back to the normal panel preset.</summary>
        public static void NoPart()
        {
            HasPart = false;
            HasUnit = false;
            UnitPreset = null;
            AlertsEnabled = false;
            RwrEnabled = false;
            RwrRangeM = 2500f;
        }

        /// <summary>Parts exist, but none (or more than one) is active: stay silent.</summary>
        public static void Inactive()
        {
            HasPart = true;
            HasUnit = false;
            UnitPreset = null;
            AlertsEnabled = false;
            RwrEnabled = false;
            RwrRangeM = 2500f;
        }

        public static void Clear()
        {
            HasPart = false;
            HasUnit = false;
            UnitPreset = null;
            AlertsEnabled = false;
            RwrEnabled = false;
            RwrRangeM = 2500f;
        }
    }
}
