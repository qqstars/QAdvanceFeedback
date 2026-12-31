using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.Localization;
using QAdvanceFeedback.Settings;
using QAdvanceFeedback.Ui.Mvvm;

namespace QAdvanceFeedback.Ui.ViewModels
{
    /// <summary>
    /// The source status line of one Wheel Lock / Wheel Slip channel (docs\slip-angle-design.md section 7), on the
    /// tab and the ShakeIt panel alike (<see cref="Evaluate"/> is the one rule):
    /// <list type="bullet">
    /// <item>"Internal (Sensitivity Window)": the orange "not natively supported" warning while the selected branch is
    /// a speed/RPM estimate (as before);</item>
    /// <item>"Internal (Lock / Slip Raw Telemetry)" (1.3.1, owner 2026-11-28): ALWAYS shown - ORANGE while the game has
    /// not reported wheel speed / RPS (the fallback: the sensitivity calculation), WHITE once it has (the slip ratio
    /// with the Start / End window), or while it reads SimHub's own slip data (1.3.2: real data, not an estimate);</item>
    /// <item>Any source that really reads the game's own Lock / Slip telemetry (1.3.2): that, instead of the above -
    /// WHITE, or ORANGE while Lock borrows Slip;</item>
    /// <item>ShakeIt Built-in, Viper and Custom: nothing.</item>
    /// </list>
    /// </summary>
    public sealed class FallbackWarningViewModel : ObservableObject
    {
        private bool _show;
        private bool _isWarning = true;
        private string _text = string.Empty;

        public bool ShowWarning { get => _show; private set => SetProperty(ref _show, value); }
        public string Text { get => _text; private set => SetProperty(ref _text, value); }
        /// <summary>Orange (true) or white (false) - the view picks the brush.</summary>
        public bool IsWarning { get => _isWarning; private set => SetProperty(ref _isWarning, value); }

        /// <summary>
        /// THE RULE. <paramref name="text"/> empty = nothing shown. <paramref name="isWarning"/>: orange, else white.
        /// </summary>
        public static void Evaluate(SourceMode? mode, SourceNativeness nativeness, bool gameHasRatioData,
            out string text, out bool isWarning, TelemetryUiState telemetry = null, bool isLock = false, bool simHubSlip = false)
        {
            isWarning = true;
            text = string.Empty;
            if (telemetry != null)
            {
                isWarning = isLock && telemetry.Source.BorrowsSlip;
                text = Strings.Get(isWarning ? "Source.Telemetry.BorrowsSlip" : "Source.Telemetry.Active");
                return;
            }
            if (mode == SourceMode.InternalRawTelemetry)
            {
                if (gameHasRatioData)
                {
                    isWarning = false;
                    text = Strings.Get("Source.RawTelemetry.Active");
                    return;
                }
                if (simHubSlip)
                {
                    isWarning = false;
                    text = Strings.Get("Source.RawTelemetry.SimHubSlip");
                    return;
                }
                text = Strings.Get("Source.RawTelemetry.Fallback");
                if (nativeness == SourceNativeness.Fallback) text += " " + Message;
                return;
            }
            if (Applies(mode, nativeness)) text = Message;
        }

        /// <summary>True only for Plugin Internal with a fallback branch.</summary>
        public static bool Applies(SourceMode? mode, SourceNativeness nativeness) =>
            // 1.3.1: either Internal type - a game whose Raw branch is an estimate has no wheel data, so Raw Telemetry
            // falls back to that same estimate.
            mode.HasValue && WheelChannelSettings.IsInternal(mode.Value) && nativeness == SourceNativeness.Fallback;

        public static string Message => Strings.Get("Source.FallbackWarning.LockSlip");

        public void Refresh(SourceMode? mode, SourceNativeness nativeness, bool gameHasRatioData = false,
            TelemetryUiState telemetry = null, bool isLock = false, bool simHubSlip = false)
        {
            Evaluate(mode, nativeness, gameHasRatioData, out string text, out bool isWarning, telemetry, isLock, simHubSlip);
            Text = text;
            IsWarning = isWarning;
            ShowWarning = text.Length > 0;
        }
    }
}
