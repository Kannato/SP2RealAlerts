using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace SP2RealAlerts
{
    /// <summary>
    /// Standalone RWR + MLWS mod.
    ///
    /// The display and its audio are self-contained: the mod reads recorded cues
    /// from plugins\SP2RealAlerts\voice\... when the Betty/Rita voice pack is
    /// installed, and falls back to two synthetic tones when it is not.
    /// </summary>
    [BepInPlugin(Guid, "SP2 Real Alerts - RWR", "0.12.0")]
    public class RwrPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.sp2.realalerts.rwr";

        private RwrDriver _driver;

        private void Awake()
        {
            Rwr rwr = new Rwr();

            ConfigEntry<bool> enabled = Config.Bind("RWR", "Enabled", true,
                "Master switch for the whole RWR/MLWS mod (display, scan and audio).\n本模组总开关（显示、扫描、音频全部受它控制）。");

            //--- RWR thresholds ----------------------------------------------
            ConfigEntry<float> missileRange = Config.Bind("RWR", "MissileRangeM", 20000f,
                "Radar contacts (SRC / TRK / MSL) are tracked out to this range, in metres.\n主屏（SRC / TRK / MSL）雷达接触的最远跟踪距离，单位米。");
            ConfigEntry<float> arhActiveRange = Config.Bind("RWR", "ArhActiveRangeM", 16000f,
                "An active-radar missile paints MSL once it is inside this range: its own seeker has gone active.\n主动雷达弹进入这个距离（米）才认为它自身导引头开机，主屏才会出现 MSL。");
            ConfigEntry<float> maxLosRate = Config.Bind("RWR", "MaxLosRateDeg", 10f,
                "Approach filter: the line-of-sight rate in the body frame must stay below this (deg/s).\n接近告警过滤——机体系视线角速度必须低于此值（度/秒）才判为逼近。");
            ConfigEntry<float> seekerFov = Config.Bind("RWR", "SeekerFovDeg", 90f,
                "MSL needs the missile to be locked on us *and* our aircraft inside this cone of its nose.\nMSL 标签判据——导弹必须锁定自机，且自机落在弹轴这个锥角（度）以内；90 度即弹体前半球。");

            //--- MLWS sensitivity ---------------------------------------------
            ConfigEntry<float> mlwsSensitivity = Config.Bind("RWR", "MlwsMinClosureMps", 100f,
                "MLWS sensitivity: closing rate (m/s) required at MlwsRefKm. Lower = more sensitive (earlier warning), higher = quieter.\n"
                + "MLWS 灵敏度——在 MlwsRefKm 处所需的接近率（米/秒）。数值越小越灵敏（报得越早），越大越安静。");
            ConfigEntry<float> mlwsRefKm = Config.Bind("RWR", "MlwsRefKm", 15f,
                "Distance the sensitivity above is quoted at, in km. The 100 m/s War Thunder baseline was measured at 15 km.\n"
                + "上面那个灵敏度对应的距离（km）。战雷的 100 米/秒基线是在 15 km 处测的。");
            ConfigEntry<float> mlwsFalloff = Config.Bind("RWR", "MlwsFalloff", 2f,
                "How fast the required signal grows with distance: 1 = linear, 2 = inverse-square fall-off of a point source (default).\n"
                + "所需接近率随距离增长的幂次：1 = 线性，2 = 点源距离平方衰减（默认）。远处导弹信号更小更模糊，所以需要更大的接近率才触发。");

            //--- display ------------------------------------------------------
            ConfigEntry<bool> uiEnabled = Config.Bind("RWR UI", "Enabled", true,
                "Show the on-screen RWR display.\n是否显示屏幕上的 RWR 界面。");
            ConfigEntry<float> uiScale = Config.Bind("RWR UI", "Scale", 1f,
                "Display size multiplier (0.4 - 3). 1 = 304 px outer ring at 1080p.\n界面缩放倍数（0.4–3）。1 表示 1080p 下外圈直径 304 像素。");
            ConfigEntry<bool> uiAutoScale = Config.Bind("RWR UI", "AutoScale", true,
                "Scale the display with screen height so 1080p and 4K look identical. Off = Scale is used literally.\n界面随屏幕高度自动缩放（1080p = 1 倍，4K = 2 倍），关掉后完全按 Scale 的数值。");
            ConfigEntry<int> uiOffsetX = Config.Bind("RWR UI", "OffsetX", -725,
                "Horizontal offset from screen centre, in pixels.\n相对屏幕中心的水平偏移（像素），负值向左。");
            ConfigEntry<int> uiOffsetY = Config.Bind("RWR UI", "OffsetY", 30,
                "Vertical offset from screen centre, in pixels.\n相对屏幕中心的垂直偏移（像素），正值向下。");
            ConfigEntry<bool> uiCockpitOnly = Config.Bind("RWR UI", "CockpitOnly", false,
                "Only draw while the camera is inside our own aircraft.\n只在座舱视角下显示（外部视角自动隐藏）；默认 false，外部视角也显示。");

            //Two built-in range scales, so the display matches either War Thunder style.
            //  A = 74 km outer / 9.25 km inner  (40 NM / 5 NM)
            //  B = 50 km outer /  5    km inner
            ConfigEntry<string> uiRingScale = Config.Bind("RWR UI", "RingScale", "A",
                "Main scope range scale, either A or B.\nA = outer ring 74 km (40 NM), inner ring 9.25 km (5 NM).\nB = outer ring 50 km, inner ring 5 km.\nCase-insensitive; anything else falls back to A.\n主屏距离刻度，填 A 或 B。A = 外圈 74 km（40 海里）/ 内圈 9.25 km（5 海里）；B = 外圈 50 km / 内圈 5 km。大小写不限，其他值一律按 A 处理。");
            bool scaleB = !string.IsNullOrEmpty(uiRingScale.Value)
                && uiRingScale.Value.Trim().StartsWith("B", System.StringComparison.OrdinalIgnoreCase);
            float ringInnerKm = scaleB ? 5f : 9.25f;
            float ringOuterKm = scaleB ? 50f : 74f;

            ConfigEntry<bool> uiSourceNames = Config.Bind("RWR UI", "UseSourceName", false,
                "Label lock/search contacts with the emitter's name instead of a fixed word.\n锁定/搜索接触是否直接显示辐射源机型名，而不是固定的 TRK / SRC。");
            ConfigEntry<string> uiColour = Config.Bind("RWR UI", "Color", "#FFFFFF",
                "Colour of the whole display, as #RRGGBB or #RRGGBBAA. Every element uses this one colour.\n整个界面的颜色，#RRGGBB 或 #RRGGBBAA；所有元素共用这一色，只靠闪烁和透明度区分。");
            ConfigEntry<float> uiFontSize = Config.Bind("RWR UI", "FontSize", 22f,
                "Size of every label on the scope, in pixels. All labels share this one value.\n屏幕上所有文字的字号（像素），全部统一用这一个值。");
            ConfigEntry<float> uiFontCondense = Config.Bind("RWR UI", "FontCondense", 0.7f,
                "Horizontal squeeze applied to the scope lettering (1 = normal, 0.7 = narrow).\n文字横向压缩比例（1 = 正常，0.7 = 窄体）。");
            ConfigEntry<float> uiIconSize = Config.Bind("RWR UI", "ApproachIconSize", 26f,
                "MLWS icon size in pixels at scale 1.\nMLWS 逼近图标的尺寸（像素，按 Scale = 1 计）。");
            ConfigEntry<string> uiIconPath = Config.Bind("RWR UI", "ApproachIcon", "",
                "Optional PNG for the MLWS icon. Absolute, or relative to the BepInEx plugins folder. Empty = plugins/SP2RealAlerts/rwr/approach.png.\n可选的自定义 PNG 图标路径（绝对路径，或相对 BepInEx plugins 目录）。留空则用 plugins/SP2RealAlerts/rwr/approach.png；都没有就画内置菱形。");

            //Free-text wording, so the display can be matched to any cockpit.
            ConfigEntry<string> uiContact = Config.Bind("RWR UI Text", "Missile", "MSL",
                "Label for an active-radar missile that has acquired us.\n主动雷达弹已经锁定我时显示的标签。");
            ConfigEntry<string> uiMlws = Config.Bind("RWR UI Text", "Mlws", "MISSILE",
                "Box lit while any missile passes the approach test.\n任意导弹通过接近判定时点亮的方框文字。");
            ConfigEntry<string> uiLaunch = Config.Bind("RWR UI Text", "Launch", "LAUNCH",
                "Box lit while a radar-guided weapon is guiding on us.\n有雷达制导武器正在制导我时点亮的方框文字。");
            ConfigEntry<string> uiLock = Config.Bind("RWR UI Text", "Lock", "TRK",
                "Label for a radar locked on us.\n敌方雷达锁定我时显示的标签。");
            ConfigEntry<string> uiSearch = Config.Bind("RWR UI Text", "Search", "SRC",
                "Label for a radar searching for us.\n敌方雷达搜索我时显示的标签。");
            ConfigEntry<string> uiUnknown = Config.Bind("RWR UI Text", "Unknown", "?",
                "Label used when an emitter is known but has no bearing.\n只知道有辐射源、却没有方位时用的标签。");

            //--- audio --------------------------------------------------------
            ConfigEntry<bool> audioEnabled = Config.Bind("RWR Audio", "Enabled", true,
                "Play the radar-warning sounds.\n是否播放雷达告警音。");
            ConfigEntry<float> audioVolume = Config.Bind("RWR Audio", "Volume", 0.85f,
                "Volume of the RWR sounds (0 - 1).\n告警音音量（0–1）。");
            ConfigEntry<bool> audioDirectional = Config.Bind("RWR Audio", "Directional", true,
                "Use the twelve-sector missile callout; false plays a single generic one.\n导弹方位是否用十二扇区播报；关掉则只播一条通用告警。");
            ConfigEntry<bool> debugAudio = Config.Bind("RWR Audio", "DebugLog", false,
                "Log every cue the mod plays (channel, key, phrase, level, length).\n调试用——把每次播放的通道/键名/短语/等级/时长写进日志。");
            ConfigEntry<bool> selfTest = Config.Bind("RWR Audio", "SelfTest", false,
                "Play every recorded cue once at startup, to check the audio path.\n调试用——启动时把每条录音依次播一遍，检查音频链路。");
            ConfigEntry<bool> suppressLockSound = Config.Bind("RWR Audio", "SuppressVanillaLockSound", true,
                "Mute the stock HUD locked/warning tones so the RWR voice can be heard.\n静音游戏原版的锁定/告警提示音，避免盖住 RWR 语音。");
            ConfigEntry<bool> suppressTargetTone = Config.Bind("RWR Audio", "SuppressVanillaTargetTone", true,
                "Mute the stock 'acquiring / locked' tone that plays while you hold a target (it loops forever with a laser pod).\n静音游戏原版“正在截获/已锁定”提示音——开激光吊舱时它会一直响。");
            ConfigEntry<bool> muteVanillaAlerts = Config.Bind("RWR Audio", "MuteVanillaAlerts", true,
                "Mute every stock alert sound (GPWS, stall, overspeed, gear, betty) so only our voices are heard.\n\u4e2d\u6587\uff1a\u5c4f\u853d\u6e38\u620f\u539f\u7248\u7684\u5168\u90e8\u544a\u8b66\u97f3\uff08GPWS\u3001\u5931\u901f\u3001\u8d85\u901f\u3001\u8d77\u843d\u67b6\u3001Betty \u7b49\uff09\uff0c\u53ea\u7559\u6211\u4eec\u81ea\u5df1\u7684\u8bed\u97f3\u3002");
            ConfigEntry<string> muteVanillaTokens = Config.Bind("RWR Audio", "MuteVanillaTokens",
                "warn,alert,caution,lock,missile,gpws,taws,terrain,pull,sink,stall,overspeed,beep,betty,rwr,tone,bingo,master,eject,too low,minimums,retard,gear",
                "Comma separated name fragments. A stock AudioSource is muted when its clip or object name contains one of them.\n\u4e2d\u6587\uff1a\u540d\u5b57\u5173\u952e\u5b57\u8868\uff08\u9017\u53f7\u5206\u9694\uff09\uff0c\u97f3\u9891\u6e90\u7684 clip \u6216\u7269\u4f53\u540d\u542b\u4efb\u4e00\u5173\u952e\u5b57\u5c31\u88ab\u9759\u97f3\u3002");
            ConfigEntry<bool> logVanillaAudio = Config.Bind("RWR Audio", "LogVanillaAudio", false,
                "Log every stock sound that got muted, once each. Turn on to tune MuteVanillaTokens.\n\u4e2d\u6587\uff1a\u628a\u88ab\u9759\u97f3\u7684\u539f\u7248\u97f3\u6548\u540d\u5b57\u8f93\u51fa\u5230\u65e5\u5fd7\uff08\u6bcf\u4e2a\u4e00\u6b21\uff09\uff0c\u7528\u6765\u6821\u51c6\u5173\u952e\u5b57\u8868\u3002");
            ConfigEntry<string> audioPacks = Config.Bind("RWR Audio", "VoicePacks", "zh-CN-military",
                "Comma separated folder names under plugins\\SP2RealAlerts\\voice to search for recorded cues.\nMissing cues fall back to the built-in tones.\n录音包目录名（在 plugins\\SP2RealAlerts\\voice 下），逗号分隔，按顺序查找；找不到的语音自动退回内置提示音。");
            ConfigEntry<string> audioCueMissile = Config.Bind("RWR Audio", "MissileCue", "rwr_missile_launch",
                "Cue for an active-radar missile that has acquired us (and the twelve rwr_missile_<clock>_<high|low> variants).\n主动弹锁定我时播放的键名（另有 rwr_missile_<时钟>_<high|low> 十二扇区变体）。");
            ConfigEntry<string> audioCueLock = Config.Bind("RWR Audio", "LockCue", "rwr_radar_lock",
                "Cue for a radar locked on us.\n敌方雷达锁定我时播放的键名。");
            ConfigEntry<string> audioCueSearch = Config.Bind("RWR Audio", "SearchCue", "rwr_contact",
                "Cue for a radar searching for us.\n敌方雷达搜索我时播放的键名。");
            ConfigEntry<string> audioCueMlws = Config.Bind("RWR Audio", "MlwsCue", "rwr_lws",
                "Cue played while the MISSILE box is flashing.\nMISSILE 框闪烁期间播放的键名。");

            GameObject host = new GameObject("SP2RealAlertsRwr");
            Object.DontDestroyOnLoad(host);

            string[] packs = string.IsNullOrEmpty(audioPacks.Value)
                ? new string[0]
                : audioPacks.Value.Split(new[] { ',' }, System.StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < packs.Length; i++) packs[i] = packs[i].Trim();

            RwrAudio audio = new RwrAudio(host.transform, packs);
            audio.Volume = audioVolume.Value;

            _driver = host.AddComponent<RwrDriver>();
            _driver.Configure(rwr, audio, missileRange.Value);
            _driver.enabled = enabled.Value;
            _driver.AudioOn = audioEnabled.Value;
            _driver.SuppressVanillaLock = suppressLockSound.Value;
            _driver.SuppressVanillaTargetTone = suppressTargetTone.Value;
            _driver.MuteVanillaAlerts = muteVanillaAlerts.Value;
            _driver.MuteVanillaTokens = muteVanillaTokens.Value;
            _driver.LogVanillaAudio = logVanillaAudio.Value;
            _driver.DebugAudio = debugAudio.Value;
            _driver.Log = Logger;

            if (selfTest.Value)
            {
                Logger.LogInfo("selftest enabled");
                RwrSelfTest probe = host.AddComponent<RwrSelfTest>();
                probe.Configure(audio);
            }

            RwrOverlay overlay = host.AddComponent<RwrOverlay>();
            overlay.Configure(rwr, uiScale.Value, uiAutoScale.Value, uiOffsetX.Value, uiOffsetY.Value,
                uiCockpitOnly.Value,
                uiEnabled.Value, uiSourceNames.Value, ringInnerKm, ringOuterKm,
                uiColour.Value, uiContact.Value, uiMlws.Value, uiLaunch.Value, uiLock.Value, uiSearch.Value,
                uiUnknown.Value, uiFontSize.Value, uiFontCondense.Value, uiIconSize.Value, uiIconPath.Value);

            rwr.MissileRangeM = missileRange.Value;
            rwr.ArhActiveRangeM = arhActiveRange.Value;
            rwr.MinClosureMps = mlwsSensitivity.Value;
            rwr.MlwsRefM = mlwsRefKm.Value * 1000f;
            rwr.MlwsFalloff = mlwsFalloff.Value;
            rwr.MaxLosRateDeg = maxLosRate.Value;
            rwr.SeekerFovDeg = seekerFov.Value;
            rwr.Directional = audioDirectional.Value;
            rwr.PhraseMissile = audioCueMissile.Value;
            rwr.PhraseLock = audioCueLock.Value;
            rwr.PhraseSearch = audioCueSearch.Value;
            rwr.PhraseLws = audioCueMlws.Value;

            Logger.LogInfo("RWR/MLWS online: MSL after " + arhActiveRange.Value.ToString("0")
                + " m, MLWS sensitivity " + mlwsSensitivity.Value.ToString("0") + " m/s, audio "
                + (audioEnabled.Value ? "on" : "off") + ".");
        }
    }
}
