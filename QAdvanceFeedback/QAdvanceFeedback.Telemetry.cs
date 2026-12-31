using System;
using System.Threading;
using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.Telemetry;
using QAdvanceFeedback.Settings;
using QAdvanceFeedback.Ui.ViewModels;
using SimHub.Plugins;

namespace QAdvanceFeedback
{
    /// <summary>
    /// The game's own Lock / Slip telemetry (1.3.2, docs\telemetry-fallback-design.md): <see cref="TelemetrySourceRuntime"/>
    /// reads it each frame, Layer 3 decides per channel whether it is used, and what is used is published here for the
    /// learning keys, the page and the panels. A detected source is saved on a pool thread.
    /// </summary>
    public sealed partial class QAdvanceFeedback
    {
        private TelemetrySourceRuntime _telemetryRuntime;
        private volatile TelemetryInUse _telemetryInUse;
        // The game whose channel gave a value from SimHub's own slip data (FeedbackData.WheelSlip).
        private volatile string _simHubSlipLockGame, _simHubSlipSlipGame;
        private static readonly TimeSpan TelemetrySaveRetry = TimeSpan.FromSeconds(30);
        private long _telemetrySaveRetryAt;   // UTC ticks; 0 = the last save did not fail

        /// <summary>The sources Layer 3 read in the last frame of <see cref="Game"/>; null for a channel on its usual branch.</summary>
        private sealed class TelemetryInUse
        {
            public TelemetryInUse(string game, TelemetryChannelState lockState, TelemetryChannelState slipState)
            {
                Game = game;
                Lock = lockState;
                Slip = slipState;
            }

            public string Game { get; }
            public TelemetryChannelState Lock { get; }
            public TelemetryChannelState Slip { get; }
        }

        private void InitTelemetry(PluginManager pluginManager)
        {
            var evaluator = new SimHubExpressionEvaluator();
            _telemetryInUse = null;
            _telemetryRuntime = new TelemetrySourceRuntime(pluginManager.GetPropertyValue,
                (text, script) => evaluator.TryEvaluate(text, script, out double value) ? value : (double?)null);
            RawSourceFallback.TelemetryMarker = (isLock, ratioTier) =>
                ratioTier && CurrentGameHasRatioData() ? null : CurrentTelemetry(isLock)?.Marker;
        }

        /// <summary>The channel's source while Layer 3 reads it: of the running game, or the last one at the menu. Before the
        /// first driven frame of a game: what the file has for it, so the page already shows and edits the right key.</summary>
        private TelemetryChannelState CurrentTelemetry(bool isLock)
        {
            TelemetryInUse t = _telemetryInUse;
            string game = !string.IsNullOrEmpty(_currentGameId) ? _currentGameId : _lastGameIdForKeyData;
            if (string.IsNullOrEmpty(game)) return null;
            if (t == null || !string.Equals(t.Game, game, StringComparison.Ordinal))
                return TelemetryChannelState.FromFile(SlipAngleRawSourceTable.Catalog.Telemetry(game, isLock));
            return isLock ? t.Lock : t.Slip;
        }

        private TelemetryChannelInput ReadTelemetry(string gameId, TelemetrySample sample) =>
            _telemetryRuntime?.Update(gameId, SlipAngleRawSourceTable.Catalog, sample.New, sample.Old,
                sample.Dt.HasValue ? sample.Dt.Value.TotalSeconds : 0.0);

        /// <summary>Right after Layer 3: remembers what it read and saves a newly detected source.</summary>
        private void NoteTelemetry(string gameId, LegacyWheelLockSlipResult legacy)
        {
            TelemetrySourceRuntime runtime = _telemetryRuntime;
            if (runtime == null) return;
            bool onLock = legacy.SelectedLockBranch == WheelSlipBranchNames.Telemetry;
            bool onSlip = legacy.SelectedSlipBranch == WheelSlipBranchNames.Telemetry;
            TelemetryChannelState l = onLock ? runtime.State(true) : null, s = onSlip ? runtime.State(false) : null;

            _simHubSlipLockGame = NoteSimHubSlip(_simHubSlipLockGame, gameId, legacy.SelectedLockBranch, legacy.LockWheels);
            _simHubSlipSlipGame = NoteSimHubSlip(_simHubSlipSlipGame, gameId, legacy.SelectedSlipBranch, legacy.SlipWheels);

            TelemetryInUse before = _telemetryInUse;
            if (before == null || before.Game != gameId || !ReferenceEquals(before.Lock, l) || !ReferenceEquals(before.Slip, s))
            {
                _telemetryInUse = new TelemetryInUse(gameId, l, s);
                if (l != null || s != null || before?.Lock != null || before?.Slip != null) NotifyNativenessChanged();
            }

            long retryAt = Interlocked.Read(ref _telemetrySaveRetryAt);
            if (retryAt != 0 && DateTime.UtcNow.Ticks >= retryAt)
            {
                Interlocked.Exchange(ref _telemetrySaveRetryAt, 0);
                runtime.OfferAgain();
            }

            SlipAngleSourceStore store = _slipAngleSources;
            if (store == null || !runtime.TryTakeSave(onLock, onSlip, out TelemetrySourceDefinition lockSource, out TelemetrySourceDefinition slipSource)) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (store.SaveTelemetry(gameId, lockSource, slipSource) == SlipAngleSourceSaveResult.Failed)
                        Interlocked.Exchange(ref _telemetrySaveRetryAt, (DateTime.UtcNow + TelemetrySaveRetry).Ticks);
                }
                catch (Exception e) { LogWarning("QAdvanceFeedback: saving the detected Lock / Slip telemetry source failed - " + e.Message); }
            });
        }

        /// <summary>A branch can be chosen by the game's flags alone, so only a value counts.</summary>
        private string NoteSimHubSlip(string game, string gameId, string branch, Corners values)
        {
            bool reads = branch == WheelSlipBranchNames.PrecalibratedSlip || branch == WheelSlipBranchNames.SlipData;
            string next = !reads ? null
                : game == gameId || values[0] > 0.0 || values[1] > 0.0 || values[2] > 0.0 || values[3] > 0.0 ? gameId : null;
            if (game != next) NotifyNativenessChanged();
            return next;
        }

        /// <summary>The channel reads SimHub's own slip data for this game (any thread).</summary>
        internal bool ReadsSimHubSlip(bool isLock)
        {
            string game = !string.IsNullOrEmpty(_currentGameId) ? _currentGameId : _lastGameIdForKeyData;
            return !string.IsNullOrEmpty(game) && (isLock ? _simHubSlipLockGame : _simHubSlipSlipGame) == game;
        }

        /// <summary>For the page and the panels (any thread).</summary>
        internal TelemetryUiState TelemetryStateForDisplay(bool isLock)
        {
            TelemetryChannelState t = CurrentTelemetry(isLock);
            string game = !string.IsNullOrEmpty(_currentGameId) ? _currentGameId : _lastGameIdForKeyData;
            return t == null ? null : TelemetryUiState.Of(t, SlipAngleRawSourceTable.Catalog.Telemetry(game, isLock),
                inRatioTier: !CurrentGameHasRatioData());
        }

        internal bool SourceShadowsRaw(WheelChannelSettings channel, bool isLock) =>
            ShakeItSourceBlocked(channel, isLock) || ViperSourceBlocked(channel, CurrentGameId);

        internal SlipAngleSourceSaveResult SaveTelemetrySource(string gameId, bool isLock, TelemetrySourceDefinition source) =>
            _slipAngleSources?.SaveTelemetryChannel(gameId, isLock, source) ?? SlipAngleSourceSaveResult.Unavailable;
    }
}
