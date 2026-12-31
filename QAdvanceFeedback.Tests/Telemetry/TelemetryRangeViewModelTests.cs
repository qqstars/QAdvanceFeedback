using System.Collections.Generic;
using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.Telemetry;
using QAdvanceFeedback.Settings;
using QAdvanceFeedback.Tests.Ui;
using QAdvanceFeedback.Ui.ViewModels;
using Xunit;

namespace QAdvanceFeedback.Tests.Telemetry
{
    public class TelemetryRangeViewModelTests
    {
        private sealed class Host : FakeSettingsPageHost, ITelemetrySourceHost
        {
            public TelemetryUiState Lock, Slip;
            public bool Shadows, SimHubSlip;
            public bool ReadsSimHubSlip(bool isLock) => !isLock && SimHubSlip;
            public SlipAngleSourceSaveResult Result = SlipAngleSourceSaveResult.Saved;
            public List<(string Game, bool IsLock, TelemetrySourceDefinition Source)> Saves = new List<(string, bool, TelemetrySourceDefinition)>();

            public TelemetryUiState TelemetryState(bool isLock) => isLock ? Lock : Slip;
            public bool SourceShadowsRaw(WheelChannelSettings draftChannel, bool isLock) => Shadows;
            public SlipAngleSourceSaveResult SaveTelemetrySource(string gameId, bool isLock, TelemetrySourceDefinition source)
            {
                Saves.Add((gameId, isLock, source));
                return Result;
            }
        }

        private readonly Host _host = new Host();

        private static TelemetryUiState State(string field = "WheelSlip", double max = 1, bool raw = true, bool ratio = true) =>
            new TelemetryUiState(TelemetrySourceDefinition.Detected(TelemetrySourceFileTests.Paths(field), false, max > 1),
                new TelemetryRange(0, max), raw, ratio);

        private SettingsPageViewModel Page(SourceMode mode = SourceMode.InternalRawTelemetry)
        {
            _host.Settings.Lock.SourceMode = _host.Settings.Slip.SourceMode = mode;
            return new SettingsPageViewModel(_host, new ImmediateDispatcher(), new ManualTicker(), new FakeDialogService(), new FakeClipboard());
        }

        [Fact]
        public void The_hint_and_the_boxes_follow_the_source_in_use()
        {
            SettingsPageViewModel page = Page();
            SourcesViewModel l = page.LockTab.Sources, s = page.SlipTab.Sources;
            Assert.False(s.TelemetryRange.Show);
            _host.Lock = State();
            _host.Slip = State(max: 100);
            l.RefreshFallbackWarning();
            s.RefreshFallbackWarning();
            Assert.Contains("Borrowing", l.FallbackWarning.Text);
            Assert.True(l.FallbackWarning.IsWarning);
            Assert.Contains("telemetry as the source", s.FallbackWarning.Text);
            Assert.False(s.FallbackWarning.IsWarning);
            Assert.True(s.TelemetryRange.Show);
            Assert.Equal("0", s.TelemetryRange.Min);
            Assert.Equal("100", s.TelemetryRange.Max);
            Assert.False(page.IsDirty);
            _host.Slip = null;
            s.RefreshFallbackWarning();
            Assert.False(s.TelemetryRange.Show);
        }

        [Theory]
        [InlineData(SourceMode.InternalRawTelemetry, true, false, false, false)]
        [InlineData(SourceMode.InternalRawTelemetry, true, true, false, true)]
        [InlineData(SourceMode.Manual, true, false, false, true)]
        [InlineData(SourceMode.ShakeIt, true, true, false, false)]
        [InlineData(SourceMode.ShakeIt, true, true, true, true)]
        [InlineData(SourceMode.Viper, true, false, true, true)]
        public void It_shows_only_for_a_channel_that_really_reads_it(SourceMode mode, bool raw, bool ratio, bool shadows, bool shown)
        {
            _host.Slip = State(raw: raw, ratio: ratio);
            _host.Shadows = shadows;
            var ch = new WheelChannelSettings { SourceMode = mode };
            Assert.Equal(shown, TelemetryUiState.For(_host, ch, false) != null);
        }

        [Fact]
        public void SimHubs_own_slip_data_is_not_called_a_fallback()
        {
            _host.Lock = State("WheelLock");
            _host.SimHubSlip = true;
            SettingsPageViewModel page = Page();
            SourcesViewModel s = page.SlipTab.Sources;
            s.RefreshFallbackWarning();
            Assert.Contains("SimHub provides", s.FallbackWarning.Text);
            Assert.False(s.FallbackWarning.IsWarning);
            Assert.False(s.TelemetryRange.Show);
            _host.SimHubSlip = false;
            s.RefreshFallbackWarning();
            Assert.True(s.FallbackWarning.IsWarning);
        }

        [Fact]
        public void Restore_defaults_drops_a_typed_range()
        {
            _host.Slip = State();
            SettingsPageViewModel page = Page();
            TelemetryRangeViewModel r = page.SlipTab.Sources.TelemetryRange;
            page.SlipTab.Sources.RefreshFallbackWarning();
            r.Max = "0.5";
            page.RestoreDefaultsCommand.Execute(null);
            Assert.Empty(_host.Saves);
            Assert.Equal("1", r.Max);
        }

        [Fact]
        public void An_edit_waits_for_apply_and_is_not_overwritten()
        {
            _host.Slip = State();
            SettingsPageViewModel page = Page();
            TelemetryRangeViewModel r = page.SlipTab.Sources.TelemetryRange;
            page.SlipTab.Sources.RefreshFallbackWarning();
            r.Min = "-2";
            r.Max = "0";
            Assert.True(page.IsDirty);
            Assert.True(page.ApplyCommand.CanExecute(null));
            _host.Slip = State(max: 100);
            _host.CurrentGameId = "Other";
            page.SlipTab.Sources.RefreshFallbackWarning();
            Assert.Equal("-2", r.Min);
            page.ApplyCommand.Execute(null);
            var save = Assert.Single(_host.Saves);
            Assert.Equal("TestGame", save.Game);
            Assert.False(save.IsLock);
            Assert.Equal(-2, save.Source.Min);
            Assert.Equal(0, save.Source.Max);
            Assert.False(save.Source.IsAuto);
            Assert.False(page.IsDirty);
        }

        [Theory]
        [InlineData("0", "")]
        [InlineData("1", "1")]
        [InlineData("2", "1")]
        [InlineData("0", "0,5")]
        [InlineData("0", "one")]
        [InlineData("0", "NaN")]
        public void A_bad_range_is_refused_and_stays(string min, string max)
        {
            _host.Slip = State();
            SettingsPageViewModel page = Page();
            TelemetryRangeViewModel r = page.SlipTab.Sources.TelemetryRange;
            page.SlipTab.Sources.RefreshFallbackWarning();
            r.Min = min;
            r.Max = max;
            page.ApplyCommand.Execute(null);
            Assert.Empty(_host.Saves);
            Assert.True(r.ShowError);
            Assert.True(page.IsDirty);
            Assert.Equal(max, r.Max);
        }

        [Fact]
        public void A_range_saved_while_paused_shows_before_the_next_frame()
        {
            TelemetrySourceDefinition auto = TelemetrySourceDefinition.Detected(TelemetrySourceFileTests.Paths("WheelSlip"), false, false);
            TelemetrySourceDefinition users = auto.WithRange(-2, 0, false);
            var used = new TelemetryChannelState(auto, new TelemetryRange(0, 1));
            Assert.Equal(-2, TelemetryUiState.Of(used, users, true).Range.Min);
            Assert.Equal(1, TelemetryUiState.Of(used, null, true).Range.Max);
            Assert.False(TelemetryUiState.Of(new TelemetryChannelState(users, new TelemetryRange(-2, 0)), null, true).Range.IsUsable);
        }

        [Fact]
        public void Two_empty_boxes_detect_again()
        {
            _host.Slip = State();
            SettingsPageViewModel page = Page();
            TelemetryRangeViewModel r = page.SlipTab.Sources.TelemetryRange;
            page.SlipTab.Sources.RefreshFallbackWarning();
            r.Min = r.Max = "";
            page.ApplyCommand.Execute(null);
            Assert.Null(Assert.Single(_host.Saves).Source);
            Assert.False(page.IsDirty);
        }

        [Fact]
        public void The_drivers_own_expression_is_kept_when_the_range_is_cleared()
        {
            var own = new TelemetrySourceDefinition(new[] { "a", "b", "c", "d" }, ScriptType.NCalc, 0, 5, false);
            _host.Slip = new TelemetryUiState(own, new TelemetryRange(0, 5), true, true);
            SettingsPageViewModel page = Page();
            TelemetryRangeViewModel r = page.SlipTab.Sources.TelemetryRange;
            page.SlipTab.Sources.RefreshFallbackWarning();
            r.Min = r.Max = " ";
            page.ApplyCommand.Execute(null);
            TelemetrySourceDefinition saved = Assert.Single(_host.Saves).Source;
            Assert.Equal("a", saved.Sources[0]);
            Assert.Null(saved.Min);
        }

        [Fact]
        public void A_failed_save_keeps_the_edit_and_says_so()
        {
            _host.Slip = State();
            _host.Result = SlipAngleSourceSaveResult.Failed;
            SettingsPageViewModel page = Page();
            TelemetryRangeViewModel r = page.SlipTab.Sources.TelemetryRange;
            page.SlipTab.Sources.RefreshFallbackWarning();
            r.Max = "3";
            page.ApplyCommand.Execute(null);
            Assert.True(r.ShowError);
            Assert.True(page.IsDirty);
            Assert.Equal(1, _host.ApplyCalls);   // the rest of the Apply went through
        }
    }
}
