# Internal (Raw Telemetry) source types - 1.3.1 report

Owner request, 2026-11-28. Design details for maintainers are in `docs/architecture.md`, section "Wheel Lock/Slip
"Internal (Raw Telemetry)" source types (1.3.1)".

## Why

The "Internal" source was an exact port of ShakeIt's Lock / Slip calculation. ShakeIt's Lock sensitivity *moves*
a narrow window (50: 50-80 % slip ratio, 100: 5-15 %); it never widens it. In a game that reports wheel speed or
wheel RPS, the plugin can read the real slip ratio directly and map it onto a wide window the driver chooses, the
way Viper's slip-ratio source does.

## What shipped

| Area | Change |
|---|---|
| Source types | "Internal" renamed **Internal (Sensitivity Window)**. New **Internal (Lock Raw Telemetry)** / **Internal (Slip Raw Telemetry)**, the new default, listed first on the tabs and the ShakeIt panels. |
| Calculation | Lock = how much slower the wheel turns than the car, while braking; Slip = how much faster, on throttle. Mapped linearly from **Start %** to **End %** (default 5 % - 100 %) and faded in over the first 20 km/h. Wheel speed games: wheel speed / ground speed. RPS games: \|RPS\| / speed / the learned cruise ratio. |
| Fallback | A game without wheel speed / RPS reads the Sensitivity Window (Raw) value; Lock sensitivity is then labelled **Fallback sensitivity**. |
| Status line | Above the Source dropdown, on the tab and the ShakeIt panel: **orange** "using the fallback" until the game is confirmed to report wheel speed / RPS, then **white** "reads the slip ratio". |
| Properties | 18 new published properties `QAdvanceFeedback.WheelLock.RawTelemetry.*` / `WheelSlip.RawTelemetry.*`, after every earlier name (existing indices and CSV columns unchanged). |
| Learning | Each type learns under its own key; a non-default window adds `#win=start-end`. Lock / Slip borrowing pairs only the same Internal type. |
| Sync | While both channels are on an Internal type, switching one switches the other. ShakeIt / Viper / Custom are never touched. |
| Reference / defaults | The learning key's own flag: a key learned on a confirmed game uses cold-start SMax **Lock 15 / Slip 10** (Viper-like); an unmarked (fallback) key Raw's 66 / 64. Manual defaults follow the current game. The confirmed games are saved (`RatioConfirmedByGame` in the parameters file), so the menu shows the right defaults. |
| Curve | Lock and Slip Curve presets: Max point **95 / 100** (was 100 / 100). |
| Lock sensitivity text | Now lists the windows: 0: 90-100 %, 25: 70-100 %, 50: 50-80 %, 75: 27.5-47.5 %, 100: 5-15 % (RPS games; wheel-speed games don't use it). |
| Migration | Config `Version` 2. Once, at start: a channel on Internal with the shipped rows moves to Raw Telemetry (it relearns); an unedited Curve preset gets Max point 95. Edited rows, other types and edited curves are kept. |
| Mock host | Game Simulation tab: untick both "Wheel speed" and "Wheel rotation (RPS)" for the fallback, tick either for the ratio tier. A bold line shows the plugin's answer and reference SMax. |
| Version | 1.3.1.0. |

## Fix round (owner, 2026-11-29)

Two field reports on the first 1.3.1 build:

1. **SMax stayed above 60 after the status line turned white** (critical). The reference did switch to 15 / 10, but
   the minutes learned on the fallback sat under the SAME learning key, and that learned SMax (60+) outweighed the
   new reference. Borrowing could also hand the fallback scale to a new car.
2. **Forza Horizon 6 turned white.** Detection trusted SimHub's capability flag: any finite value, zero included,
   counted - and an older FH6 capture showed all-zero wheel arrays. A frame without the flag also flipped the answer
   back.

| Area | Change |
|---|---|
| Confirmation | A game is **confirmed** only by evidence (`RatioSupportEvidence`): 3 s (cumulative) at 20 km/h or more with at least two wheels whose speed ratio to the car is 0.7 - 1.3. Zeros, a wrong unit, garbage, slow driving or one wheel never count; an RPS game with zero RPS never learns a cruise ratio. Until confirmed, every wheel reads the fallback. **One way:** a confirmed game stays confirmed (saved per game). The first build's `RatioSupportByGame` is not read, so every game is confirmed again once. |
| isFallback flag | A Raw Telemetry key learned on a confirmed game carries the **`#ratio`** marker (after any window marker); an unmarked key was learned on the fallback. Learning, borrowing (same source identity only) and the cold-start reference all follow the flag; a key written before the flag reads as the fallback, which is what it was. A marker was chosen over a separate stored field because the stored source part is hashed: an older key cannot be inspected, but it is recognised as unmarked. |
| Delete on confirmation | The first confirmed frame deletes every unmarked Raw Telemetry key of that game (any car, track, surface, window) from the grip, scale (evidence, cold reference, latches) and Lock-anchor learners, in memory, and saves at once so the parameters file loses them too. From then on the game learns only marked keys (reference 15 / 10). |
| Borrowing | **Never across games** - Lock, Slip, Slip Angle, Clutch. The cold-start resolver skips other games (Tier 2 is no longer resolved; an older file's Tier 2 latch is dropped), the game-less legacy grip import no longer seeds new keys, and the "Borrowed from another game" label is gone. Same game, other car / other surface and Slip <- Lock stay. Slip Angle was already same-game only; the Clutch learner never borrows. |
| Mock host | New **Wheel speed / RPS read 0 (flags still set)** switch: such a game is never confirmed. The bold line reads "confirmed" / "not confirmed yet" with the evidence needed. |

FH6: if its wheel data is real, it is confirmed after a few seconds of driving and the white line is correct; if
SimHub sets the flag but sends zeros, it now stays orange on the fallback. To look at the raw values while driving,
watch `QAdvanceFeedback.Diag.Capabilities.WheelsRPS` / `WheelsSpeed` and `QAdvanceFeedback.Diag.Telemetry.WheelRPS.*` /
`WheelSpeed.*`.

## Not affected

- ShakeIt Built-in (legacy iRacing algorithm and the others): untouched. It is used only by the ShakeIt source.
- Internal (Sensitivity Window) values: identical to before (same key, same calculation).

## Verification

- 3670 tests pass (56 new for 1.3.1 in `QAdvanceFeedback.Tests/RawTelemetrySourceTests.cs`: ratio math, window,
  fade-in, fallback, RPS cruise ratio, identity / window marker, classification and per-game defaults, sync,
  migration, curve, Trigger section, status line colour on both surfaces, views, strings; and from the fix round:
  confirmation by evidence (zeros / wrong unit / garbage / slow / one wheel never confirm, one way, per game, stalled
  frames capped), the `#ratio` flag, the reference following the key's flag, deleting only the game's fallback keys,
  no borrowing across the flag or across games). The cold-start resolver tests now pin same-game-only borrowing; the
  frozen equivalence oracle is unchanged and compared per game.
- Plugin, tests and mock host build with 0 warnings.
