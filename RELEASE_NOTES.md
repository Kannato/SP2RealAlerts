# SP2 Real Alerts — v0.12.1

Cockpit voice alerts (Betty / Rita) plus a War-Thunder-style RWR / MLWS scope
for **SimplePlanes 2**. Requires BepInEx 5.4.23.6 x64 (Mono).

## What's in the archive

| File | Purpose |
|---|---|
| `SP2RealAlerts.dll` | Voice alerts: terrain look-ahead, sink rate, gear/flap config, overspeed, G-load, AoA, gear-up overspeed. Semantic cues resolved through the active voice pack. |
| `SP2RealAlerts.RWR.dll` | RWR scope (`SRC` / `TRK` / `MSL`), MLWS band, `LAUNCH` / `MISSILE` annunciators, three independent audio channels. |
| `rwr\approach.png` / `.svg` | Optional custom MLWS icon (white, alpha channel; recoloured by `[RWR UI] Color`). |

**No voice samples are included.** The Chinese pack is DCS-derived audio and is
not redistributed. Supply your own clips as `voice\<pack>\<cue>.wav`
(44.1 kHz / 16-bit / mono) and point `VoicePacks` at the folder; missing cues
fall back to synthetic beeps.

## Changes in 0.12.1

* **RWR scope now scales with screen height.** New `[RWR UI] AutoScale`
  (default `true`) multiplies the 1080p layout by `screenHeight / 1080`
  (1440p ≈ 1.33x, 4K = 2x) and scales `OffsetX` / `OffsetY` with it, so the
  scope no longer renders half-size and off-position on 4K displays.
  Set `AutoScale = false` to use `Scale` literally. 1080p is unchanged.

## Highlights

* **RWR**: only radar-guided threats. `SRC` while being searched, `TRK` while
  tracked, `MSL` once an active-radar missile goes active (16 km) *and* its
  seeker actually points at you. Losing that lock fades the label out over
  one second.
* **MLWS**: any missile, but only inside the powered envelope, above the closure
  curve (100 m/s at 15 km rising to 1000 m/s at 40 km) and under 10°/s
  line-of-sight rate. Direction-only — the band tells you where, not how far.
* **Audio**: three channels play independently — RWR cue, LWS tone and the
  bearing callout — so a missile gives you the tone *and* "missile, three
  o'clock, high".
* **Stock alert tones are muted** so only these voices are heard.
* Everything is config-driven: scope position/scale, ring distance scales
  (74/9.25 km or 50/5 km), colours, cue file names, detection thresholds.

## Install

1. Copy both DLLs into `SimplePlanes 2\BepInEx\plugins\SP2RealAlerts\`.
2. (Optional) add `voice\<pack>\*.wav` in the same folder.
3. Start the game once — config files appear under `BepInEx\config\`.

Delete the plugin folder to uninstall.

## Notes

* Voice clips, if you supply them, are typically derived from DCS World cockpit
  audio or War Thunder cues — keep the distribution of those samples to
  yourself; this repository ships code only.
* Source: repository root (`build.ps1` builds both DLLs with the C# compiler
  shipped with .NET Framework 4.8 / Roslyn).
