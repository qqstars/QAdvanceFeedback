using System;
using QAdvanceFeedback.Core.Localization;
using QAdvanceFeedback.Settings;

namespace QAdvanceFeedback.Ui.ViewModels
{
    /// <summary>
    /// The Wheel Lock / Wheel Slip tab's "Trigger threshold" section (its own section ABOVE Sources - owner
    /// restructure, docs\lock-and-animation-report.md): the brake threshold on both channels, the throttle
    /// threshold on Slip only, and Lock's sensibility (SimHub's own <c>WheelsLockContainer.LockSensibility</c>:
    /// name, range 0-100, default 50) on Lock only. Each value reads and writes the draft; a cleared box keeps
    /// the value (the old save's <c>Value ?? current</c>); the settings clamp to 0-100.
    /// </summary>
    public sealed class TriggerThresholdViewModel : PageSectionViewModel
    {
        public TriggerThresholdViewModel(SettingsPageContext ctx, bool isLock) : base(ctx)
        {
            IsLock = isLock;
            Header = Strings.Get("Group.TriggerThreshold");
            BrakeLabel = Strings.Get(isLock ? "Sources.Threshold.LockBrake" : "Sources.Threshold.SlipBrake");
            ThrottleLabel = Strings.Get("Sources.Threshold.SlipThrottle");
            Note = Strings.Get(isLock ? "Sources.Threshold.Lock.Note" : "Sources.Threshold.Slip.Note");
            RatioStartLabel = Strings.Get("Sources.Threshold.RatioStart");
            RatioEndLabel = Strings.Get("Sources.Threshold.RatioEnd");
            RatioNote = Strings.Get(isLock ? "Sources.Threshold.Ratio.Lock.Note" : "Sources.Threshold.Ratio.Slip.Note");
        }

        /// <summary>1.3.1: the shown source type decides which of the window / the sensitivity is shown and how.</summary>
        private SourceMode Mode => Channel?.SourceMode ?? SourceMode.Manual;

        /// <summary>1.3.1: Start / End % - only for "Internal (Lock / Slip Raw Telemetry)".</summary>
        public bool ShowRatioWindow => Mode == SourceMode.InternalRawTelemetry;
        public string RatioStartLabel { get; }
        public string RatioEndLabel { get; }
        public string RatioNote { get; }

        private string _ratioError = string.Empty;
        /// <summary>A refused window edit (Start not below End).</summary>
        public string RatioError { get => _ratioError; private set { if (SetProperty(ref _ratioError, value ?? string.Empty)) OnPropertyChanged(nameof(ShowRatioError)); } }
        public bool ShowRatioError => !string.IsNullOrEmpty(_ratioError);

        /// <summary>The window changed: it is part of the channel's learning key, so the key data and the curve re-key.</summary>
        public event EventHandler WindowChanged;

        public double? RatioStart
        {
            get => Channel?.RatioStartPercent;
            set => SetWindow(value, isStart: true);
        }

        public double? RatioEnd
        {
            get => Channel?.RatioEndPercent;
            set => SetWindow(value, isStart: false);
        }

        private void SetWindow(double? value, bool isStart, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        {
            WheelChannelSettings ch = Channel;
            if (ch == null) return;
            if (!value.HasValue) { OnPropertyChanged(name); return; }
            double start = isStart ? value.Value : ch.RatioStartPercent;
            double end = isStart ? ch.RatioEndPercent : value.Value;
            if (!(start < end))
            {
                RatioError = Strings.Get("Sources.Threshold.Ratio.Invalid");
                OnPropertyChanged(name);   // the box shows the kept value again
                return;
            }
            RatioError = string.Empty;
            double before = isStart ? ch.RatioStartPercent : ch.RatioEndPercent;
            if (isStart) Edit(before, value.Value, v => ch.RatioStartPercent = v, name);
            else Edit(before, value.Value, v => ch.RatioEndPercent = v, name);
            if ((isStart ? ch.RatioStartPercent : ch.RatioEndPercent) != value.Value) OnPropertyChanged(name);   // clamped
            if ((isStart ? ch.RatioStartPercent : ch.RatioEndPercent) != before) WindowChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>The shown source type changed (or the draft reloaded): re-read every derived property.</summary>
        public void Refresh() => OnPropertyChanged(null);

        public bool IsLock { get; }
        public bool ShowThrottle => !IsLock;
        public bool ShowSensibility => IsLock;

        /// <summary>1.3.1: with Raw Telemetry the sensitivity is only the FALLBACK (games without wheel speed / RPS data).</summary>
        public string SensibilityLabel => Strings.Get(ShowRatioWindow ? "Sources.Threshold.LockSensibility.Fallback" : "Sources.Threshold.LockSensibility");
        public string SensibilityNote => Strings.Get(ShowRatioWindow ? "Sources.Threshold.LockSensibility.FallbackNote" : "Sources.Threshold.LockSensibility.Note");

        public string Header { get; }
        public string BrakeLabel { get; }
        public string ThrottleLabel { get; }
        /// <summary>The channel's note, also the tooltip of its threshold labels and editors.</summary>
        public string Note { get; }
        public string BrakeTooltip => Note;

        private WheelChannelSettings Channel => IsLock ? S.Lock : S.Slip;

        public double? BrakeThreshold
        {
            get => Channel?.BrakeThresholdPercent;
            set => SetClamped(value, () => Channel.BrakeThresholdPercent, v => Channel.BrakeThresholdPercent = v);
        }

        /// <summary>Slip only (Lock never reads it).</summary>
        public double? ThrottleThreshold
        {
            get => Channel?.ThrottleThresholdPercent;
            set => SetClamped(value, () => Channel.ThrottleThresholdPercent, v => Channel.ThrottleThresholdPercent = v);
        }

        /// <summary>Lock only (Slip never reads it).</summary>
        public double? LockSensibility
        {
            get => Channel?.LockSensibility;
            set => SetClamped(value, () => Channel.LockSensibility, v => Channel.LockSensibility = v);
        }

        private void SetClamped(double? value, Func<double> read, Action<double> write,
            [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        {
            if (Channel == null) return;
            if (!value.HasValue) { OnPropertyChanged(name); return; }
            Edit(read(), value.Value, write, name);
            if (read() != value.Value) OnPropertyChanged(name);   // the setter clamped it
        }
    }
}
