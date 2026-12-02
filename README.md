# SP2 Real Alerts

Two independent BepInEx mods for **SimplePlanes 2**: a cockpit voice-alert system
(Betty / Rita) and a War-Thunder-style **RWR / MLWS** display with its own audio.

Both drop into `BepInEx\plugins\SP2RealAlerts\` and can be installed separately.

| Assembly | What it does | Can be used alone |
|---|---|---|
| `SP2RealAlerts.dll` | Rule engine, probe, voice playback, Alert Unit part, Betty/Rita voice packs, GPWS-style ground logic | yes |
| `SP2RealAlerts.RWR.dll` | RWR scope (SRC / TRK / MSL), MLWS band, annunciators, three independent audio channels | yes |

## Requirements

* SimplePlanes 2 (Unity 6, Mono x64)
* [BepInEx 5.4.23.6 x64](https://github.com/BepInEx/BepInEx/releases) — the game install used here was already BepInEx-ready

## Install

```
SimplePlanes 2\
└─ BepInEx\
   ├─ plugins\
   │  └─ SP2RealAlerts\
   │     ├─ SP2RealAlerts.dll
   │     ├─ SP2RealAlerts.RWR.dll          (optional, RWR scope)
   │     ├─ rwr\approach.png               (optional, custom MLWS icon)
   │     └─ voice\zh-CN-military\*.wav     (voice clips, see below)
   └─ config\
      ├─ com.sp2.realalerts.cfg
      └─ com.sp2.realalerts.rwr.cfg
```

Voice clips are **not** shipped in this repository (they are DCS-derived audio).
Grab the release archive, or drop your own `<cue>.wav` files (44.1 kHz / 16-bit /
mono) into `voice\zh-CN-military\`. Missing cues fall back to synthetic beeps.

## Voice alerts (`SP2RealAlerts.dll`)

Sliders/keys: `BepInEx\config\com.sp2.realalerts.cfg`

```ini
[Alerts]
Preset = military-cn        ; military-cn / military-us / military-ru
WarnHeightFt = 492

[Audio]
Volume = 0.85
Voice = zh-CN-military
EchoCues =                  ; empty = every warning is played once
EchoGapSeconds = 0.22
```

Behaviour highlights:

* terrain look-ahead, sink-rate, gear/flap configuration, overspeed, G-load,
  AoA (two tiers), gear-up overspeed
* Betty/Rita phrases are semantic cues (`betty_max_g`, `betty_pull_up`, …) and are
  resolved through the active voice pack
* one clip at a time — a warning is never cut short

## RWR / MLWS (`SP2RealAlerts.RWR.dll`)

```ini
[RWR]
Enabled = true
MissileRangeM = 200000

[RWR UI]
Enabled = true
Scale = 1
OffsetX = -725            ; 1080p reference position of the scope centre
OffsetY = 30
CockpitOnly = false
RingScale = A             ; A = 74 km / 9.25 km, B = 50 km / 5 km
ApproachRangeM = 3000
Color = #FFFFFF

[RWR Audio]
Enabled = true
Volume = 0.85
Directional = true
VoicePacks = zh-CN-military
MissileCue = rwr_missile_launch
LockCue = rwr_radar_lock
SearchCue = rwr_contact
MlwsCue = rwr_lws
SuppressVanillaLockSound = true
SuppressVanillaTargetTone = true
MuteVanillaAlerts = true
```

Three audio channels play independently:

| Channel | Cue | When |
|---|---|---|
| RWR | `rwr_contact` / `rwr_radar_lock` / `rwr_missile_launch` | a new search, a track, or an active-radar missile |
| LWS | `rwr_lws` | MLWS trigger (the `MISSILE` annunciator blinks) |
| Rita | `rwr_missile_<clock>_<high\|low>` | MLWS trigger with a bearing |

Detection model:

* **RWR**: only radar-guided threats. `SRC` = being searched, `TRK` = being tracked,
  `MSL` = an active-radar missile has gone active (16 km) and its seeker points at you.
  Losing that lock fades the label out over one second.
* **MLWS**: any missile, but only inside the powered envelope, above the closure-rate
  curve (100 m/s at 15 km, rising to 1000 m/s at 40 km) and below 10°/s line-of-sight rate.
  The band between ring 2 and ring 3 is direction-only — no range.
* Stock alert tones are muted (configurable) so only these voices are heard.

## Build from source

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1          # build
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Install # build + copy into BepInEx
```

`build.ps1` compiles against the assemblies inside the game folder and needs a
C# compiler (Roslyn `csc.exe` is enough; no SDK required).

## Known limitations

* The scope is only drawn inside the flight scene.
* The RWR scope needs about 300 px of screen height at 1080p; use `Scale` to shrink.
* Voice packs are Chinese only by default; add your own WAVs for other languages.
* Do not install this next to another mod that replaces the same HUD sounds.

## Credits

* Voice clips derived from DCS World (J-11A cockpit voice) — used for private
  testing only, not redistributed with the source.
* War Thunder RWR/MLWS cue samples are used as reference tones.

## License

MIT — see [LICENSE](LICENSE).
