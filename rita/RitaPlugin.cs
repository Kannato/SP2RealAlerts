using BepInEx;

namespace SP2RealAlerts
{
    /// <summary>
    /// Voice bank half of the mod. The DLL carries no audio: every clip is read
    /// from plugins\SP2RealAlerts\voice\&lt;pack&gt;\&lt;cue&gt;.wav at load time, so the
    /// pack can be swapped, extended or replaced without a rebuild. This class
    /// only installs the cue-name table and the disk reader; delete it and the
    /// mod still runs, falling back to the synthetic beeps.
    /// </summary>
    [BepInPlugin(Guid, "SP2 Real Alerts - Rita Voice Bank", "0.10.1")]
    [BepInDependency(Plugin.Guid)]
    public class RitaPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.sp2.realalerts.rita";

        private void Awake()
        {
            VoicePackRegistry.Pack = new RitaVoicePack(Logger);
            Logger.LogInfo("Rita voice bank online (disk packs only, no embedded audio).");
        }

        private void OnDestroy()
        {
            if (VoicePackRegistry.Pack is RitaVoicePack)
            {
                VoicePackRegistry.Pack = null;
            }
        }
    }
}
