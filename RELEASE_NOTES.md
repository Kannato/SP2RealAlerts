# SP2 Real Alerts — v0.12.0

First public build: a cockpit voice-alert system (Betty / Rita) plus a
War-Thunder-style RWR / MLWS scope for **SimplePlanes 2**.

## What's inside

| File | Purpose |
|---|---|
| `SP2RealAlerts.dll` | Voice alerts: terrain look-ahead, sink rate, gear/flap config, overspeed, G-load, AoA, gear-up overspeed. Semantic cues resolved through the active voice pack. |
| `SP2RealAlerts.RWR.dll` | RWR scope (`SRC` / `TRK` / `MSL`), MLWS band, `LAUNCH` / `MISSILE` annunciators, three independent audio channels. |
| `rwr\approach.png` | Optional custom MLWS icon (white, alpha channel; recoloured by `[RWR UI] Color`). |
| `voice\zh-CN-military\*.wav` | Chinese voice bank: 48 Betty/Rita phrases, 24 missile-bearing calls, 4 RWR/MLWS cues. |

## Highlights

* **RWR**: only radar-guided threats. `SRC` while being searched, `TRK` while tracked,
  `MSL` once an active-radar missile goes active (16 km) *and* its seeker actually
  points at you. Losing that lock fades the label out over one second.
* **MLWS**: any missile, but only inside the powered envelope, above the closure
  curve (100 m/s at 15 km rising to 1000 m/s at 40 km) and under 10°/s line-of-sight
  rate. Direction-only — the band tells you where, not how far.
* **Audio**: three channels play independently — RWR cue, LWS tone, and the Chinese
  bearing callout — so a missile gives you the tone *and* "导弹，三点钟，上方".
* **Stock alert tones are muted** so only these voices are heard.
* Everything is config-driven: scope position/scale, ring distance scales (74/9.25 km
  or 50/5 km), colours, cue file names, detection thresholds.

## Install

1. Copy both DLLs into `SimplePlanes 2\BepInEx\plugins\SP2RealAlerts\`.
2. Copy the `voice` folder next to them (same folder).
3. Start the game once — config files appear under `BepInEx\config\`.

Requires BepInEx 5.4.23.6 x64 (Mono). Delete the folder to uninstall.

## Notes

* The voice audio is derived from DCS World's J-11A cockpit voice and from
  War Thunder RWR/MLWS cues, packaged here for private testing only.
* Source code: see the repository root (`build.ps1` rebuilds both DLLs).
