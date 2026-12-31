# Telemetry fallback (1.3.2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Lock and Slip read `DataCorePlugin.GameRawData.WheelLock* / WheelSlip*` when the game's own FeedbackData is not usable.

**Architecture:** A SimHub-free runtime reads and scales the raw properties each frame and hands 0-100 values to
`RawCalculatorEngine`, which decides per channel whether they replace the selected branch. The source and range live in
`QAdvanceFeedback.SlipAngleSource.json`; a marker on the learning identity keeps this data apart from the estimate's.

**Tech Stack:** C# / .NET Framework 4.8 plugin, WPF, Newtonsoft.Json; xUnit tests on net8.0 (source files link-compiled).

**Spec:** `docs/telemetry-fallback-design.md`

## Global Constraints

- Never commit, branch or run git write commands. Docs go directly in `docs\`.
- UI follows MVVM: state and rules in SimHub-free view models, the view only binds.
- Without usable Telemetry every existing branch keeps its output; the one exception is `DirectSlipFeedback`.
- No file access on the data thread.
- New published names, if any, are appended last.
- Every string exists in `StringTableEn` and `StringTableZhHans`.

## Review Focus

1. A hand-edited row has a typo in an expression: that channel goes back to its previous source; the other channel and Slip Angle keep working (Task 4).
2. The driver switches games mid-session: evidence, held values and range of the first game never reach the second (Task 4).
3. The mod sends NaN, a string or only two wheels: Telemetry is not used, nothing throws (Task 4).
4. A range is typed with a comma decimal or as text: refused with an error, file untouched (Task 7).
5. The file is read-only or invalid when detection concludes: output continues, no retry every frame (Tasks 3 and 6).

## Tasks

### Task 1: Range, expression and detector

**Files:** Create `QAdvanceFeedback/Core/Telemetry/TelemetryRange.cs`, `TelemetryExpression.cs`, `TelemetrySignalDetector.cs`;
test `QAdvanceFeedback.Tests/Telemetry/TelemetryRangeAndDetectorTests.cs`.

**Produces:**
- `struct TelemetryRange(double min, double max)`: `Min`, `Max`, `bool IsUsable`, `double ToPercent(double value)`.
- `static class TelemetryExpression`: `string Build(string property, bool negative, bool scale100)`,
  `bool TryParse(string text, out string property, out bool negative, out bool scale100)` (exact template only).
- `class TelemetrySignalDetector(bool isLockSignal)`: `void Observe(Corners v, double? brake, double? throttle, double speedKmh, double? previousSpeedKmh, double dt)`,
  `bool Scale100`, `bool HasNegative`, `bool SignDecided`, `bool LockIsNegative`, `bool SlipIsNegative`, `bool HasSignal`, `bool Concluded`, `Reset()`.

- [x] Test `ToPercent`: `(-2,0)`: 0 -> 0, -1 -> 50, -2 -> 100, 1 -> 0; `(0,100)`: 40 -> 40, 140 -> 100; `(-1,1)`: -0.5 -> 50. `(1,1)`, `(2,1)`, NaN are not usable.
- [x] Test `Build("P", true, false)` = `Min(1.0, Max(0.0, -1.0 * [P]))`; it round-trips; an edited text does not parse.
- [x] Test the detector on `-1..1`, `-6..1`, `-1..6`, `0..3`, `0..100`: scale and lock side. A launch spin of 9 at 10 km/h keeps scale 1.
  Only brake frames: lock side known, slip side opposite. Pedals outrank magnitude. `Concluded` needs 30 s with 2 s of each pedal.
- [x] Implement with the spec's section 4 thresholds as constants; run the tests.

### Task 2: Source file fields

**Files:** Create `QAdvanceFeedback/TelemetrySourceDefinition.cs`; modify `QAdvanceFeedback/SlipAngleSourceFile.cs`, the test csproj;
test `QAdvanceFeedback.Tests/Telemetry/TelemetrySourceFileTests.cs`.

**Produces:**
- `sealed class TelemetrySourceDefinition`: `IReadOnlyList<string> Sources`, `ScriptType Script`, `double? Min`, `double? Max`, `bool RangeAuto`,
  `bool IsPluginWritten` (all four parse), `bool IsAuto` (flag, plugin-written, range `0,1` or `0,100`), `bool BorrowsSlip`, `string Text` (canonical, for the key).
- `SlipAngleSourceGame`: `Lock`, `LockMin`, `LockMax`, `LockScriptType`, `LockRangeAuto` and the same for `Slip`; `TelemetrySourceDefinition Telemetry(bool isLock)`.
- `SlipAngleSourceCatalog.Telemetry(string gameId, bool isLock)`.
- `SlipAngleSourceStore.SaveTelemetry(string gameId, TelemetrySourceDefinition lockOrNull, TelemetrySourceDefinition slipOrNull)`; null leaves that channel as it is.

- [x] Tests: a new game gets its own row; a game inside `A|B` or `FH?` is split out with its other settings; equal games merge; `SettingsText` ignores the new fields;
  a Slip Angle Apply and Restore keep `lock` / `slip`; `CanRestore` ignores them; three sources, min without max, min >= max and an unknown script type are refused.
- [x] Implement; run these and the existing `SlipAngleSourceStoreTests`.

### Task 3: Raw engine

**Files:** Modify `Core/WheelSlipBranchNames.cs`, `Core/BranchNativeness.cs`, `Core/WheelSlipBranchSelector.cs`, `Core/RawCalculator/RawCalculatorEngine.cs`;
create `Core/Telemetry/TelemetryChannelInput.cs`; test `QAdvanceFeedback.Tests/Telemetry/TelemetryBranchTests.cs`.

**Produces:** `WheelSlipBranchNames.Telemetry`; `sealed class TelemetryChannelInput { Corners? Lock; Corners? Slip; bool BrakeMutesSlip; }`;
`Compute(..., TelemetryChannelInput telemetry = null)`.

- [x] Tests: V1 (flag set, slip all zero) and an estimate branch take Telemetry; a live slip array keeps its branch; liveness is per game; no Telemetry leaves output
  identical; `DirectSlipFeedback` takes Telemetry, else the next branch; a confirmed game keeps the ratio in the Raw Telemetry tier.
- [x] Test the pedal rule: only with both branches on Telemetry and `BrakeMutesSlip`, brake 2 or more gives Slip 0; Lock is unaffected.
- [x] Implement; run these and the existing engine and selector tests (update the one that pins the constant 0).

### Task 4: Runtime

**Files:** Create `QAdvanceFeedback/TelemetrySourceRuntime.cs`; test `QAdvanceFeedback.Tests/Telemetry/TelemetrySourceRuntimeTests.cs`.

**Produces:** `sealed class TelemetrySourceRuntime(Func<string, object> read, Func<string, ScriptType, double?> evaluate)`:
`TelemetryChannelInput Update(string gameId, SlipAngleSourceCatalog catalog, ITelemetryFrame now, ITelemetryFrame before, double dt)`,
`TelemetryChannelState State(bool isLock)` (`Definition`, `Range`, `Borrowed`, `Marker`),
`bool TryTakeSave(bool lockActive, bool slipActive, out TelemetrySourceDefinition lockDef, out TelemetrySourceDefinition slipDef)`.

- [x] Tests: own lock preferred; missing lock borrows; present but zero lock does not; zero fields never become available; a saved row works from the first frame;
  a gap up to 0.5 s holds, a longer one drops the channel; user ranges are never replaced; saved scale 100 is not lowered by a gentle session; plus Review Focus 1-3.
- [x] Implement; run the tests.

### Task 5: Learning identity

**Files:** Modify `Core/Normalized/SourceIdentity.cs`, `Core/Normalized/CrossChannelSourcePairing.cs`, `Settings/RawSourceFallback.cs`, `Settings/KeyDataPanelModel.cs`,
`Settings/KeyDataPointSettings.cs`, `KnownSourceColdStartReference.cs`, `Ui/ViewModels/SourcesViewModel.cs`, `Ui/ViewModels/KeyDataPageViewModel.cs`;
test `QAdvanceFeedback.Tests/Telemetry/TelemetryIdentityTests.cs`.

**Produces:** `SourceIdentity.TelemetryMarker = "#tel="`, `WithTelemetry(identity, marker)`, `HasTelemetryMarker`; `WithoutWindow` strips it too;
`RawSourceFallback.TelemetryMarker` (`Func<bool, bool, string>`: isLock, ratioTier) and `EffectiveRawIdentity(bool isLock)`.

- [x] Tests: engine, page and panel identities agree in both Internal types and while shadowed; the marker changes with range and source; classification and
  cold-start reference stay those of Raw; a marked key never borrows from an unmarked one; no marker leaves every identity as today.
- [x] Implement; `RawIdentity` stays unmarked for migrations. Run these and the existing identity tests.

### Task 6: Plugin wiring

**Files:** Create `QAdvanceFeedback/QAdvanceFeedback.Telemetry.cs`; modify `QAdvanceFeedback.cs`, `Integration/ShakeIt/PluginPageHost.cs`, `PluginPanelHost.cs`, the plugin csproj (1.3.2.0).

- [x] Call `Update` before `_legacyEngine.Compute`, publish the channel states and markers right after it, save on a pool thread. A failed save is not retried until the game changes.
- [x] Build the plugin and the tests: 0 warnings, 0 errors.

### Task 7: Page and panels

**Files:** Create `Ui/ViewModels/TelemetryRangeViewModel.cs`, `Ui/ViewModels/ITelemetrySourceHost.cs`; modify `FallbackWarningViewModel.cs`, `SourcesViewModel.cs`,
`WheelChannelEffectViewModel.cs`, `SettingsPageViewModel.cs`, `Ui/Views/WheelChannelPageView.xaml`, both string tables;
test `QAdvanceFeedback.Tests/Ui/TelemetryRangeViewModelTests.cs`.

**Produces:** `ITelemetrySourceHost { TelemetryUiState TelemetryState(bool isLock); SlipAngleSourceSaveResult SaveTelemetryRange(bool isLock, string gameId, double? min, double? max); }`;
`TelemetryUiState { bool InRaw; bool InRatioTier; bool Borrowed; double Min; double Max; }`.

- [x] Tests: hint text and colour per mode, shadowed channels included; boxes follow detection but not while edited; Apply saves, marks the page clean and refuses
  one box, min >= max and text; two empty boxes return to detection; the page is dirty while an edit is pending.
- [x] Implement; run these and the existing UI, MVVM and layout tests.

### Task 8: Mock host, docs and final check

**Files:** Modify `tools/mock-host/Sim/*`, `README.md`, `README.zh-Hans.md`, `docs/architecture.md`, `docs/architecture.zh-Hans.md`, `docs/mock-host.md`; create `docs/telemetry-fallback-report.md`.

- [x] Mock host: capability switches for V1 and V3; raw values come from its existing extra-properties box.
- [x] Drive the real plugin through the mock host for V1, V3, Slip only, 0-100 and negative values; check the output, the JSON and the page.
- [x] Update the docs; run the full suite; build the solution in Release.
- [x] One fresh reviewer reads the whole change; fix what it finds; delete scratch files this work created.
