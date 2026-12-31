using System;
using System.Globalization;
using QAdvanceFeedback.Core.Localization;
using QAdvanceFeedback.Core.Telemetry;
using QAdvanceFeedback.Settings;
using QAdvanceFeedback.Ui.Mvvm;

namespace QAdvanceFeedback.Ui.ViewModels
{
    /// <summary>The current game's telemetry source of one channel, while a tier reads it
    /// (docs\telemetry-fallback-design.md section 7). Immutable.</summary>
    public sealed class TelemetryUiState
    {
        public TelemetryUiState(TelemetrySourceDefinition source, TelemetryRange range, bool inRaw, bool inRatioTier)
        {
            Source = source;
            Range = range;
            InRaw = inRaw;
            InRatioTier = inRatioTier;
        }

        public TelemetrySourceDefinition Source { get; }
        public TelemetryRange Range { get; }
        /// <summary>Raw reads it: Sensitivity Window, and a ShakeIt / Viper channel that fell back.</summary>
        public bool InRaw { get; }
        /// <summary>The Raw Telemetry tier reads it (not a game confirmed to report wheel speed / RPS).</summary>
        public bool InRatioTier { get; }

        /// <summary>The source in use, with what the file says now: a range saved while the game is paused shows at once,
        /// before the next frame uses it. An unusable <see cref="Range"/>: not detected yet.</summary>
        public static TelemetryUiState Of(TelemetryChannelState used, TelemetrySourceDefinition saved, bool inRatioTier)
        {
            TelemetrySourceDefinition source = used.Definition;
            TelemetryRange range = used.Range;
            if (saved != null && !saved.IsAuto && saved.RowText != source.RowText)
            {
                source = saved;
                range = saved.Min.HasValue && saved.Max.HasValue ? new TelemetryRange(saved.Min.Value, saved.Max.Value) : default;
            }
            else if (saved == null && !source.IsAuto) range = default;   // the driver's range was just cleared
            return new TelemetryUiState(source, range, inRaw: true, inRatioTier: inRatioTier);
        }

        /// <summary>THE RULE for the page and the panels: the state while a channel set up as <paramref name="channel"/>
        /// really reads the game's telemetry; else null.</summary>
        public static TelemetryUiState For(ITelemetryStateHost host, WheelChannelSettings channel, bool isLock)
        {
            TelemetryUiState state = channel == null ? null : host?.TelemetryState(isLock);
            if (state == null) return null;
            bool custom = channel.SourceMode == SourceMode.Custom;
            if (channel.SourceMode == SourceMode.InternalRawTelemetry || (custom && RawSourceFallback.MatchesRawTelemetry(channel, isLock)))
                return state.InRatioTier ? state : null;
            bool raw = channel.SourceMode == SourceMode.Manual || (custom && RawSourceFallback.MatchesRaw(channel, isLock))
                || host.SourceShadowsRaw(channel, isLock);
            return raw && state.InRaw ? state : null;
        }
    }

    /// <summary>Optional host capability of the page and the ShakeIt panels: what the game's telemetry is used for.</summary>
    public interface ITelemetryStateHost
    {
        /// <summary>Null while no tier of the channel reads the current game's telemetry.</summary>
        TelemetryUiState TelemetryState(bool isLock);
        /// <summary>The channel's Raw value comes from SimHub's own slip data (FeedbackData), so its telemetry is not needed.</summary>
        bool ReadsSimHubSlip(bool isLock);
        /// <summary>The channel's source cannot work right now, so it reads Raw (see <see cref="IKeyDataPageHost"/>).</summary>
        bool SourceShadowsRaw(WheelChannelSettings draftChannel, bool isLock);
    }

    /// <summary>The page's: it can also save the source.</summary>
    public interface ITelemetrySourceHost : ITelemetryStateHost
    {
        /// <summary>Writes the game's source to QAdvanceFeedback.SlipAngleSource.json; null takes it out, so the plugin
        /// detects it again.</summary>
        SlipAngleSourceSaveResult SaveTelemetrySource(string gameId, bool isLock, TelemetrySourceDefinition source);
    }

    /// <summary>
    /// "Source value range" under the four sources: the lowest and highest value of the game's telemetry (after the source's
    /// expression), projected to 0-100. Follows the detection until the driver types; the page's Apply saves it for the game
    /// it was typed for. Both boxes empty: detect again.
    /// </summary>
    public sealed class TelemetryRangeViewModel : ObservableObject
    {
        private readonly Func<ITelemetrySourceHost> _host;
        private readonly Func<string> _game;
        private readonly bool _isLock;
        private TelemetryUiState _state;
        private string _forGame;
        private string _loadedMin = string.Empty, _loadedMax = string.Empty;
        private string _min = string.Empty, _max = string.Empty, _error = string.Empty;
        private bool _show;

        public TelemetryRangeViewModel(Func<ITelemetrySourceHost> host, Func<string> game, bool isLock)
        {
            _host = host;
            _game = game;
            _isLock = isLock;
        }

        public string Label => Strings.Get("Source.Telemetry.Range");
        public string ToolTip => Strings.Get("Source.Telemetry.Range.Tip");

        public bool Show { get => _show; private set => SetProperty(ref _show, value); }
        public string Min { get => _min; set => Edit(ref _min, value, nameof(Min)); }
        public string Max { get => _max; set => Edit(ref _max, value, nameof(Max)); }
        public string Error { get => _error; private set { if (SetProperty(ref _error, value)) OnPropertyChanged(nameof(ShowError)); } }
        public bool ShowError => _error.Length > 0;

        /// <summary>The boxes hold something the page's Apply has not saved yet.</summary>
        public bool HasPending => !string.Equals(_min, _loadedMin, StringComparison.Ordinal) || !string.Equals(_max, _loadedMax, StringComparison.Ordinal);

        public event Action PendingChanged;

        private void Edit(ref string field, string value, string name)
        {
            if (!SetProperty(ref field, value ?? string.Empty, name)) return;
            Error = string.Empty;
            PendingChanged?.Invoke();
        }

        /// <summary>Follows the source in use, unless an edit is waiting.</summary>
        internal void Refresh(TelemetryUiState state)
        {
            if (HasPending) { Show = true; return; }
            _state = state;
            _forGame = _game();
            bool known = state != null && state.Range.IsUsable;
            Load(known ? Number(state.Range.Min) : string.Empty, known ? Number(state.Range.Max) : string.Empty);
            Show = state != null;
        }

        /// <summary>The page's Apply. A refused range stays in the boxes with the reason.</summary>
        public SlipAngleSourceSaveResult Apply()
        {
            ITelemetrySourceHost host = _host();
            if (!HasPending || _state == null || host == null) return SlipAngleSourceSaveResult.Unchanged;

            TelemetrySourceDefinition source;
            TelemetryRange shown;
            bool noMin = string.IsNullOrWhiteSpace(_min), noMax = string.IsNullOrWhiteSpace(_max);
            if (noMin && noMax)
            {
                // The driver's own expression stays; only its range is detected again.
                source = _state.Source.IsPluginWritten ? null : _state.Source.WithRange(null, null, false);
                shown = default;
            }
            else
            {
                if (!TryNumber(_min, out double min) || !TryNumber(_max, out double max) || !(shown = new TelemetryRange(min, max)).IsUsable)
                {
                    Error = Strings.Get("Source.Telemetry.Range.Invalid");
                    return SlipAngleSourceSaveResult.Incomplete;
                }
                source = _state.Source.WithDriverRange(min, max);
            }

            SlipAngleSourceSaveResult result = host.SaveTelemetrySource(_forGame, _isLock, source);
            if (result == SlipAngleSourceSaveResult.Failed || result == SlipAngleSourceSaveResult.Unavailable)
            {
                Error = Strings.Get("Source.Telemetry.Range.NotSaved");
                return result;
            }
            Load(noMin ? string.Empty : Number(shown.Min), noMax ? string.Empty : Number(shown.Max));
            Error = string.Empty;
            PendingChanged?.Invoke();
            return result;
        }

        /// <summary>Drops what was typed.</summary>
        internal void Discard()
        {
            if (!HasPending) return;
            Load(_loadedMin, _loadedMax);
            Error = string.Empty;
            PendingChanged?.Invoke();
        }

        private void Load(string min, string max)
        {
            _loadedMin = min;
            _loadedMax = max;
            SetProperty(ref _min, min, nameof(Min));
            SetProperty(ref _max, max, nameof(Max));
        }

        private static string Number(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

        /// <summary>A comma is refused, not read as a thousands separator.</summary>
        private static bool TryNumber(string text, out double value) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
