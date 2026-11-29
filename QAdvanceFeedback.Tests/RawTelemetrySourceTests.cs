using System;
using System.IO;
using System.Linq;
using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.Localization;
using QAdvanceFeedback.Core.Normalized;
using QAdvanceFeedback.Core.Projection;
using QAdvanceFeedback.Core.RawCalculator;
using QAdvanceFeedback.Settings;
using QAdvanceFeedback.Tests.Ui.Page;
using QAdvanceFeedback.Ui.ViewModels;
using Xunit;

namespace QAdvanceFeedback.Tests
{
    /// <summary>
    /// 1.3.1 (owner, 2026-11-28): the "Internal (Lock / Slip Raw Telemetry)" source types - the wheel speed ratio
    /// tier with its Start / End % window (5-100 shipped), its fallback to the Raw port in a game without wheel speed /
    /// RPS, its own learning key (window marker off the default only), the per-game cold-start reference (SMax Lock 15 /
    /// Slip 10 with ratio data, Raw's 66 / 64 without), Lock / Slip kept in step while both are Internal, the one-time
    /// migration of a pre-1.3.1 config, and the curve's Max point at 95 / 100.
    /// </summary>
    public class RawTelemetrySourceTests
    {
        // ------------------------------------------------------------------ the ratio tier (engine)

        private static TelemetrySample Frame(double speedKmh, double brake, double throttle, double? oldSpeedKmh = null)
        {
            var now = new TelemetryFrame(speedKmh: speedKmh, rpm: 5000.0, gear: "3", brakePercent: brake, throttlePercent: throttle, clutchPercent: 0.0);
            var old = new TelemetryFrame(speedKmh: oldSpeedKmh ?? speedKmh, rpm: 5000.0, gear: "3");
            return new TelemetrySample(now, old, DateTime.UtcNow);
        }

        private static RawWheelTelemetrySnapshot WheelSpeeds(double fl, double fr, double rl, double rr) =>
            new RawWheelTelemetrySnapshot(
                wheelSpeedFrontLeft: fl, wheelSpeedFrontRight: fr, wheelSpeedRearLeft: rl, wheelSpeedRearRight: rr,
                capabilityWheelsSpeed: true, capabilityWheelsRPS: false, capabilityWheelsSlip: false);

        private static double Expected(double percent, double start = 5.0, double end = 100.0, double fade = 1.0) =>
            Math.Max(0.0, Math.Min(1.0, (percent - start) / (end - start))) * fade * 100.0;

        /// <summary>An engine on a game already confirmed to report wheel data (the plugin's saved answer).</summary>
        private static RawCalculatorEngine Confirmed() => new RawCalculatorEngine { RatioConfirmed = true };

        [Fact]
        public void Wheel_speed_game_locks_by_the_window_while_braking()
        {
            var engine = Confirmed();
            // FL at half the car's speed: 50 % lock -> (50 - 5) / (100 - 5) of the window.
            LegacyWheelLockSlipResult r = engine.Compute(Frame(80.0, brake: 90.0, throttle: 0.0), LegacyThresholds.Defaults,
                rawTelemetry: WheelSpeeds(40.0, 80.0, 80.0, 80.0));

            Assert.True(r.HasRatioData);
            Assert.NotNull(r.Ratio);
            Assert.Equal(Expected(50.0), r.Ratio.LockWheels.FrontLeft, 6);
            Assert.Equal(0.0, r.Ratio.LockWheels.FrontRight, 6);   // rolling freely
            Assert.Equal(0.0, r.Ratio.SlipWheels.FrontLeft, 6);    // no throttle: no spin reading
        }

        [Fact]
        public void Wheel_speed_game_spins_by_the_window_on_throttle_and_never_locks_off_the_brake()
        {
            var engine = Confirmed();
            LegacyWheelLockSlipResult r = engine.Compute(Frame(80.0, brake: 0.0, throttle: 80.0), LegacyThresholds.Defaults,
                rawTelemetry: WheelSpeeds(80.0, 80.0, 120.0, 40.0));

            Assert.Equal(Expected(50.0), r.Ratio.SlipWheels.RearLeft, 6);   // 1.5x the car's speed: 50 % spin
            Assert.Equal(0.0, r.Ratio.SlipWheels.RearRight, 6);              // slower is not spin
            Assert.Equal(0.0, r.Ratio.LockWheels.RearRight, 6);              // ... and not lock either: brake off
        }

        [Fact]
        public void A_narrower_window_scales_the_same_ratio_higher()
        {
            var engine = Confirmed();
            LegacyThresholds t = LegacyThresholds.Defaults;
            t.LockRatioStartPercent = 10.0;
            t.LockRatioEndPercent = 60.0;
            LegacyWheelLockSlipResult r = engine.Compute(Frame(80.0, 90.0, 0.0), t, rawTelemetry: WheelSpeeds(40.0, 80.0, 80.0, 80.0));

            Assert.Equal(Expected(50.0, 10.0, 60.0), r.Ratio.LockWheels.FrontLeft, 6);   // 80
        }

        [Fact]
        public void An_inverted_window_falls_back_to_the_shipped_5_to_100()
        {
            var engine = Confirmed();
            LegacyThresholds t = LegacyThresholds.Defaults;
            t.LockRatioStartPercent = 70.0;
            t.LockRatioEndPercent = 20.0;
            LegacyWheelLockSlipResult r = engine.Compute(Frame(80.0, 90.0, 0.0), t, rawTelemetry: WheelSpeeds(40.0, 80.0, 80.0, 80.0));

            Assert.Equal(Expected(50.0), r.Ratio.LockWheels.FrontLeft, 6);
        }

        [Fact]
        public void The_reading_fades_in_over_the_first_20_kmh()
        {
            var engine = Confirmed();
            LegacyWheelLockSlipResult r = engine.Compute(Frame(10.0, 90.0, 0.0), LegacyThresholds.Defaults, rawTelemetry: WheelSpeeds(5.0, 10.0, 10.0, 10.0));

            Assert.Equal(Expected(50.0, fade: 0.5), r.Ratio.LockWheels.FrontLeft, 6);
        }

        [Fact]
        public void Below_the_minimum_speed_the_ratio_reads_zero_not_the_fallback()
        {
            var engine = Confirmed();
            LegacyWheelLockSlipResult r = engine.Compute(Frame(3.0, 90.0, 0.0), LegacyThresholds.Defaults, rawTelemetry: WheelSpeeds(0.0, 0.0, 0.0, 0.0));

            Assert.True(r.HasRatioData);
            Assert.All(new[] { r.Ratio.LockWheels.FrontLeft, r.Ratio.LockWheels.FrontRight, r.Ratio.LockWheels.RearLeft, r.Ratio.LockWheels.RearRight },
                v => Assert.Equal(0.0, v, 9));
        }

        [Fact]
        public void A_game_without_wheel_speed_or_RPS_falls_back_to_the_Raw_values()
        {
            var engine = new RawCalculatorEngine();
            var noWheelData = new RawWheelTelemetrySnapshot(
                wheelSpeedFrontLeft: 40.0, wheelSpeedFrontRight: 40.0, wheelSpeedRearLeft: 40.0, wheelSpeedRearRight: 40.0,
                capabilityWheelsSpeed: false, capabilityWheelsRPS: false);
            LegacyWheelLockSlipResult r = engine.Compute(Frame(80.0, 90.0, 0.0, oldSpeedKmh: 85.0), LegacyThresholds.Defaults, rawTelemetry: noWheelData);

            Assert.False(r.HasRatioData);
            Assert.Equal(r.LockAll, r.Ratio.LockAll, 9);
            Assert.Equal(r.LockWheels.FrontLeft, r.Ratio.LockWheels.FrontLeft, 9);
            Assert.Equal(r.SlipAll, r.Ratio.SlipAll, 9);
        }

        [Fact]
        public void A_confirmed_RPS_game_reads_zero_until_the_cruise_ratio_is_learned()
        {
            var engine = Confirmed();
            var rps = new RawWheelTelemetrySnapshot(
                wheelRpsFrontLeft: 4.5, wheelRpsFrontRight: 9.0, wheelRpsRearLeft: 9.0, wheelRpsRearRight: 9.0,
                capabilityWheelsRPS: true, capabilityWheelSlipUseSimpleBraking: false,
                capabilityDetectLockFromWheelsSpeed: false, capabilityDetectLockFromWheelsRPSAndDummyRadius: false);
            LegacyWheelLockSlipResult r = engine.Compute(Frame(90.0, 90.0, 0.0), LegacyThresholds.Defaults, rawTelemetry: rps);

            Assert.True(r.HasRatioData);
            Assert.Equal(0.0, r.Ratio.LockWheels.FrontLeft, 9);
        }

        // ------------------------------------------------------------------ confirmation by evidence (owner, 2026-11-29)

        private static TelemetrySample Timed(double speedKmh, double brake, double throttle, double dtSeconds)
        {
            var now = new TelemetryFrame(speedKmh: speedKmh, rpm: 5000.0, gear: "3", brakePercent: brake, throttlePercent: throttle, clutchPercent: 0.0);
            var old = new TelemetryFrame(speedKmh: speedKmh, rpm: 5000.0, gear: "3");
            return new TelemetrySample(now, old, DateTime.UtcNow, TimeSpan.FromSeconds(dtSeconds));
        }

        /// <summary>Drives <paramref name="seconds"/> in 1/60 s frames; the last result.</summary>
        private static LegacyWheelLockSlipResult Drive(RawCalculatorEngine engine, double seconds, double speedKmh, RawWheelTelemetrySnapshot wheels,
            double brake = 0.0, double throttle = 30.0)
        {
            LegacyWheelLockSlipResult r = null;
            int frames = (int)Math.Round(seconds * 60.0);
            for (int i = 0; i < frames; i++) r = engine.Compute(Timed(speedKmh, brake, throttle, 1.0 / 60.0), LegacyThresholds.Defaults, rawTelemetry: wheels);
            return r;
        }

        [Fact]
        public void An_unconfirmed_game_reads_the_fallback_even_with_wheel_data()
        {
            var engine = new RawCalculatorEngine();
            LegacyWheelLockSlipResult r = engine.Compute(Timed(80.0, 90.0, 0.0, 1.0 / 60.0), LegacyThresholds.Defaults,
                rawTelemetry: WheelSpeeds(40.0, 80.0, 80.0, 80.0));

            Assert.False(r.HasRatioData);
            Assert.Equal(r.LockWheels.FrontLeft, r.Ratio.LockWheels.FrontLeft, 9);
            Assert.Equal(r.LockAll, r.Ratio.LockAll, 9);
        }

        [Fact]
        public void Three_seconds_of_believable_wheel_speeds_at_speed_confirm_the_game_and_the_ratio_takes_over()
        {
            var engine = new RawCalculatorEngine();
            engine.SetContext("WheelGame", "Track", "Car");
            RawWheelTelemetrySnapshot rolling = WheelSpeeds(80.0, 81.0, 79.0, 80.0);

            Assert.False(Drive(engine, 2.9, 80.0, rolling).HasRatioData);
            Assert.True(Drive(engine, 0.2, 80.0, rolling).HasRatioData);

            // Confirmed: the ratio is read from now on.
            LegacyWheelLockSlipResult r = engine.Compute(Timed(80.0, 90.0, 0.0, 1.0 / 60.0), LegacyThresholds.Defaults,
                rawTelemetry: WheelSpeeds(40.0, 80.0, 80.0, 80.0));
            Assert.True(r.HasRatioData);
            Assert.Equal(Expected(50.0), r.Ratio.LockWheels.FrontLeft, 6);
        }

        [Theory]
        [InlineData(0.0)]      // the capability flag set, but zeros (the FH6 capture)
        [InlineData(22.2)]     // another unit (m/s against km/h)
        [InlineData(400.0)]    // garbage
        public void Zeros_a_wrong_unit_or_garbage_never_confirm_the_game(double wheelSpeed)
        {
            var engine = new RawCalculatorEngine();
            engine.SetContext("FlagOnlyGame", "Track", "Car");
            LegacyWheelLockSlipResult r = Drive(engine, 30.0, 80.0, WheelSpeeds(wheelSpeed, wheelSpeed, wheelSpeed, wheelSpeed));

            Assert.False(r.HasRatioData);
            Assert.Equal(r.LockAll, r.Ratio.LockAll, 9);
            Assert.Equal(r.SlipAll, r.Ratio.SlipAll, 9);
        }

        [Fact]
        public void Slow_driving_or_a_single_wheel_never_confirms_the_game()
        {
            var engine = new RawCalculatorEngine();
            engine.SetContext("SlowGame", "Track", "Car");
            Assert.False(Drive(engine, 30.0, RatioSupportEvidence.MinSpeedKmh - 1.0, WheelSpeeds(19.0, 19.0, 19.0, 19.0)).HasRatioData);

            var oneWheel = new RawWheelTelemetrySnapshot(wheelSpeedFrontLeft: 80.0, capabilityWheelsSpeed: true, capabilityWheelsRPS: false);
            Assert.False(Drive(engine, 30.0, 80.0, oneWheel).HasRatioData);
        }

        [Fact]
        public void An_RPS_game_is_confirmed_only_once_its_cruise_ratio_is_learned_and_its_wheels_turn()
        {
            var engine = new RawCalculatorEngine();
            engine.SetContext("RpsGame", "Track", "Car");
            RawWheelTelemetrySnapshot Rps(double v) => new RawWheelTelemetrySnapshot(
                wheelRpsFrontLeft: v, wheelRpsFrontRight: v, wheelRpsRearLeft: v, wheelRpsRearRight: v,
                capabilityWheelsRPS: true, capabilityWheelSlipUseSimpleBraking: false,
                capabilityDetectLockFromWheelsSpeed: false, capabilityDetectLockFromWheelsRPSAndDummyRadius: false);

            // Zero RPS for a long time: the cruise ratio learns 0, nothing is believable.
            Assert.False(Drive(engine, 30.0, 90.0, Rps(0.0)).HasRatioData);

            var turning = new RawCalculatorEngine();
            turning.SetContext("RpsGame2", "Track", "Car");
            Assert.True(Drive(turning, 15.0, 90.0, Rps(9.0)).HasRatioData);
        }

        [Fact]
        public void Confirmation_is_one_way_and_another_game_starts_again()
        {
            var engine = new RawCalculatorEngine();
            engine.SetContext("WheelGame", "Track", "Car");
            Assert.True(Drive(engine, 3.5, 80.0, WheelSpeeds(80.0, 80.0, 80.0, 80.0)).HasRatioData);

            // The pits, a menu, a replay: no data, standing still - still confirmed.
            Assert.True(Drive(engine, 5.0, 0.0, WheelSpeeds(0.0, 0.0, 0.0, 0.0)).HasRatioData);
            Assert.True(Drive(engine, 1.0, 80.0, RawWheelTelemetrySnapshot.Empty).HasRatioData);

            engine.SetContext("OtherGame", "Track", "Car");
            Assert.False(Drive(engine, 1.0, 80.0, WheelSpeeds(80.0, 80.0, 80.0, 80.0)).HasRatioData);
        }

        [Fact]
        public void A_stalled_frame_never_counts_as_seconds_of_driving()
        {
            var evidence = new RatioSupportEvidence();
            Assert.False(evidence.Observe("G", 4, 60.0));
            Assert.Equal(RatioSupportEvidence.MaxFrameSeconds, evidence.Seconds, 9);
            Assert.False(evidence.Observe("G", 1, 1.0));    // one wheel: not counted
            Assert.False(evidence.Observe("G", 4, double.NaN));
            Assert.Equal(RatioSupportEvidence.MaxFrameSeconds, evidence.Seconds, 9);
        }

        [Fact]
        public void An_RPS_game_locks_against_the_learned_cruise_ratio()
        {
            var engine = Confirmed();
            var cruise = new RawWheelTelemetrySnapshot(
                wheelRpsFrontLeft: 9.0, wheelRpsFrontRight: 9.0, wheelRpsRearLeft: 9.0, wheelRpsRearRight: 9.0,
                capabilityWheelsRPS: true, capabilityWheelSlipUseSimpleBraking: false,
                capabilityDetectLockFromWheelsSpeed: false, capabilityDetectLockFromWheelsRPSAndDummyRadius: false);
            for (int i = 0; i < 600; i++) engine.Compute(Frame(90.0, 0.0, 0.0), LegacyThresholds.Defaults, rawTelemetry: cruise);

            var halfSpeedFrontLeft = new RawWheelTelemetrySnapshot(
                wheelRpsFrontLeft: 4.5, wheelRpsFrontRight: 9.0, wheelRpsRearLeft: 9.0, wheelRpsRearRight: 9.0,
                capabilityWheelsRPS: true, capabilityWheelSlipUseSimpleBraking: false,
                capabilityDetectLockFromWheelsSpeed: false, capabilityDetectLockFromWheelsRPSAndDummyRadius: false);
            LegacyWheelLockSlipResult r = engine.Compute(Frame(90.0, 90.0, 0.0), LegacyThresholds.Defaults, rawTelemetry: halfSpeedFrontLeft);

            Assert.InRange(r.Ratio.LockWheels.FrontLeft, Expected(50.0) - 1.0, Expected(50.0) + 1.0);
            Assert.InRange(r.Ratio.LockWheels.FrontRight, 0.0, 1.0);
        }

        [Fact]
        public void The_Raw_Telemetry_names_are_published_after_every_earlier_product_name()
        {
            string[] names = AllPublishedProperties.ProductNames().ToArray();
            Assert.Equal("SlipAngle.Projected.All", names[65]);
            string[] ratio = names.Skip(66).ToArray();
            Assert.Equal(18, ratio.Length);
            Assert.Contains("WheelLock.RawTelemetry.FrontLeft", ratio);
            Assert.Contains("WheelLock.RawTelemetry.All", ratio);
            Assert.Contains("WheelSlip.RawTelemetry.RearRight", ratio);
            Assert.Contains("WheelSlip.RawTelemetry.All", ratio);
        }

        // ------------------------------------------------------------------ identity / learning key

        [Fact]
        public void The_window_is_in_the_key_only_off_the_shipped_5_to_100()
        {
            WheelChannelSettings ch = WheelChannelSettings.CreateLockDefaults();
            string atDefault = KeyDataPanelModel.Identity(ch, isLockChannel: true);
            Assert.Equal(RawSourceFallback.RawTelemetryBaseIdentity(true), atDefault);
            Assert.DoesNotContain(SourceIdentity.WindowMarker, atDefault);

            ch.RatioStartPercent = 10.0;
            ch.RatioEndPercent = 60.0;
            string narrowed = KeyDataPanelModel.Identity(ch, isLockChannel: true);
            Assert.EndsWith(SourceIdentity.WindowMarker + "10-60", narrowed);
            Assert.Equal(RawSourceFallback.RawTelemetryIdentity(true, 10.0, 60.0), narrowed);
            Assert.Equal(atDefault, SourceIdentity.WithoutWindow(narrowed));
        }

        [Fact]
        public void Each_Internal_type_learns_under_its_own_key()
        {
            WheelChannelSettings window = WheelChannelSettings.CreateSlipDefaults();
            window.SwitchSourceMode(SourceMode.Manual, isLockChannel: false);
            WheelChannelSettings telemetry = WheelChannelSettings.CreateSlipDefaults();

            Assert.Equal(RawSourceFallback.RawIdentity(false), KeyDataPanelModel.Identity(window, false));
            Assert.NotEqual(KeyDataPanelModel.Identity(window, false), KeyDataPanelModel.Identity(telemetry, false));
        }

        [Fact]
        public void The_shared_internal_type_follows_whichever_channel_is_Internal()
        {
            var s = QAdvanceFeedbackSettings.CreateDefault();
            Assert.Equal(SourceMode.InternalRawTelemetry, RawSourceFallback.SharedInternalType(s.Lock, s.Slip));
            Assert.Equal(RawSourceFallback.RawTelemetryBaseIdentity(false), RawSourceFallback.InternalIdentity(s.Lock, s.Slip, false));

            s.Lock.SwitchSourceMode(SourceMode.ShakeIt, true);
            s.Slip.SwitchSourceMode(SourceMode.Manual, false);
            Assert.Equal(SourceMode.Manual, RawSourceFallback.SharedInternalType(s.Lock, s.Slip));
            Assert.Equal(RawSourceFallback.RawIdentity(true), RawSourceFallback.InternalIdentity(s.Lock, s.Slip, true));

            s.Slip.SwitchSourceMode(SourceMode.Viper, false);
            Assert.Equal(SourceMode.InternalRawTelemetry, RawSourceFallback.SharedInternalType(s.Lock, s.Slip));
        }

        [Fact]
        public void Raw_Telemetry_rows_are_recognised_as_a_shipped_preset()
        {
            WheelChannelSettings ch = WheelChannelSettings.CreateLockDefaults();
            Assert.True(RawSourceFallback.MatchesRawTelemetry(ch, true));
            Assert.False(RawSourceFallback.MatchesRaw(ch, true));
            Assert.False(RawSourceFallback.MatchesRawTelemetry(WheelChannelSettings.CreateSlipDefaults(), true));   // the other channel's
        }

        // ------------------------------------------------------------------ per-game cold start / defaults

        private static void WithRatioGame(bool ratio, Action body)
        {
            Func<bool> before = KnownSourceColdStartReference.CurrentGameHasRatioData;
            KnownSourceColdStartReference.CurrentGameHasRatioData = () => ratio;
            try { body(); }
            finally { KnownSourceColdStartReference.CurrentGameHasRatioData = before; }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Raw_Telemetry_is_classified_as_its_own_source_with_or_without_a_window(bool isLock)
        {
            Assert.Equal(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry,
                KnownSourceColdStartReference.Classify(RawSourceFallback.RawTelemetryBaseIdentity(isLock), isLock));
            Assert.Equal(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry,
                KnownSourceColdStartReference.Classify(RawSourceFallback.RawTelemetryIdentity(isLock, 10, 60), isLock));
            Assert.Equal(KnownFeedbackSource.QAdvanceFeedbackRaw,
                KnownSourceColdStartReference.Classify(RawSourceFallback.RawIdentity(isLock), isLock));
            Assert.Equal(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry,
                KeyDataPointSettings.ClassifyExact(RawSourceFallback.RawTelemetryIdentity(isLock, 10, 60), isLock));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_cold_start_reference_follows_the_keys_own_flag_not_the_current_game(bool currentGameIsRatio) =>
            WithRatioGame(currentGameIsRatio, () =>
            {
                // Marked (learned on a confirmed wheel-data game): the ratio reference 15 / 10 - with or without a window.
                Assert.True(KnownSourceColdStartReference.TryGetSMax(RawSourceFallback.RawTelemetryIdentity(true, 5, 100, ratio: true), true, out double lockSMax));
                Assert.True(KnownSourceColdStartReference.TryGetSMax(RawSourceFallback.RawTelemetryIdentity(false, 10, 60, ratio: true), false, out double slipSMax));
                Assert.Equal(15.0, lockSMax);
                Assert.Equal(10.0, slipSMax);
                // Unmarked (learned on the fallback): Raw's reference.
                Assert.True(KnownSourceColdStartReference.TryGetSMax(RawSourceFallback.RawTelemetryBaseIdentity(true), true, out double l));
                Assert.True(KnownSourceColdStartReference.TryGetSMax(RawSourceFallback.RawTelemetryIdentity(false, 10, 60), false, out double s));
                Assert.Equal(KnownSourceColdStartReference.LockRawSMax, l);
                Assert.Equal(KnownSourceColdStartReference.SlipRawSMax, s);
            });

        [Fact]
        public void A_confirmed_game_marks_the_Raw_Telemetry_key_and_its_type_stays_Raw_Telemetry()
        {
            WheelChannelSettings ch = WheelChannelSettings.CreateLockDefaults();
            ch.RatioStartPercent = 10.0;
            ch.RatioEndPercent = 60.0;
            WithRatioGame(false, () => Assert.False(SourceIdentity.HasRatioMarker(KeyDataPanelModel.Identity(ch, true))));
            WithRatioGame(true, () =>
            {
                string marked = KeyDataPanelModel.Identity(ch, true);
                Assert.True(SourceIdentity.HasRatioMarker(marked));
                Assert.Equal(RawSourceFallback.RawTelemetryIdentity(true, 10, 60, ratio: true), marked);
                Assert.Equal(RawSourceFallback.RawTelemetryBaseIdentity(true), SourceIdentity.WithoutWindow(marked));
                Assert.Equal(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry, KnownSourceColdStartReference.Classify(marked, true));
                Assert.Equal(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry, KeyDataPointSettings.ClassifyExact(marked, true));
                Assert.True(RawSourceFallback.MatchesShippedPreset(marked, true));
                Assert.Equal(marked, RawSourceFallback.InternalIdentity(ch, WheelChannelSettings.CreateSlipDefaults(), true));
                // Sensitivity Window and the other types never carry it.
                WheelChannelSettings manual = WheelChannelSettings.CreateLockDefaults();
                manual.SwitchSourceMode(SourceMode.Manual, isLockChannel: true);
                Assert.False(SourceIdentity.HasRatioMarker(KeyDataPanelModel.Identity(manual, true)));
                Assert.False(SourceIdentity.HasRatioMarker(RawSourceFallback.InternalIdentity(manual, WheelChannelSettings.CreateSlipDefaults(), true)));
            });
        }

        [Fact]
        public void Only_an_unmarked_Raw_Telemetry_identity_is_the_fallback()
        {
            Assert.True(RawSourceFallback.IsFallbackRawTelemetry(RawSourceFallback.RawTelemetryBaseIdentity(true)));
            Assert.True(RawSourceFallback.IsFallbackRawTelemetry(RawSourceFallback.RawTelemetryIdentity(false, 10, 60)));
            Assert.False(RawSourceFallback.IsFallbackRawTelemetry(RawSourceFallback.RawTelemetryIdentity(true, 5, 100, ratio: true)));
            Assert.False(RawSourceFallback.IsFallbackRawTelemetry(RawSourceFallback.RawTelemetryIdentity(false, 10, 60, ratio: true)));
            Assert.False(RawSourceFallback.IsFallbackRawTelemetry(RawSourceFallback.RawIdentity(true)));
            Assert.False(RawSourceFallback.IsFallbackRawTelemetry(null));
        }

        [Fact]
        public void Confirming_a_game_forgets_only_its_fallback_Raw_Telemetry_learning()
        {
            var engine = new NormalizedWheelLockSlipEngine();
            string fallback = RawSourceFallback.RawTelemetryBaseIdentity(true);
            string fallbackWindow = RawSourceFallback.RawTelemetryIdentity(true, 10, 60);
            string ratio = RawSourceFallback.RawTelemetryIdentity(true, 5, 100, ratio: true);
            string raw = RawSourceFallback.RawIdentity(true);
            void Teach(string game, string car, string source)
            {
                for (int i = 0; i < 40; i++)
                {
                    engine.LockScaleLearner.ObserveAtPhysicalLimit(game, car, source, 70.0);
                    engine.LockScaleLearner.ObserveGeneral(game, car, source, 70.0);
                    engine.LockLearners.Observe(game, car, 1.2, source);
                }
            }
            Teach("G", "CarA", fallback);
            Teach("G", "CarB", fallbackWindow);
            Teach("G", "CarA", ratio);
            Teach("G", "CarA", raw);
            Teach("Other", "CarA", fallback);

            int forgotten = engine.ForgetSources("G", RawSourceFallback.IsFallbackRawTelemetry);

            Assert.True(forgotten > 0);
            Assert.False(engine.LockScaleLearner.HasOwnEvidence("G", "CarA", fallback));
            Assert.False(engine.LockScaleLearner.HasOwnEvidence("G", "CarB", fallbackWindow));
            Assert.Equal(0, engine.LockLearners.Samples("G", "CarA", fallback));
            Assert.DoesNotContain(engine.LockScaleLearner.ExportAll().Keys, k => k == KeyedGripLearner.MakeKey("G", "CarA", fallback));
            Assert.DoesNotContain(engine.LockScaleLearner.ExportEvidence().Keys, k => k == KeyedGripLearner.MakeKey("G", "CarA", fallback));
            // Kept: the confirmed (marked) key, another source, and another game.
            Assert.True(engine.LockScaleLearner.HasOwnEvidence("G", "CarA", ratio));
            Assert.True(engine.LockScaleLearner.HasOwnEvidence("G", "CarA", raw));
            Assert.True(engine.LockScaleLearner.HasOwnEvidence("Other", "CarA", fallback));
        }

        [Fact]
        public void A_marked_key_never_borrows_from_an_unmarked_one_or_another_game()
        {
            var learner = new KeyedScaleLearner();
            string fallback = RawSourceFallback.RawTelemetryBaseIdentity(true);
            string ratio = RawSourceFallback.RawTelemetryIdentity(true, 5, 100, ratio: true);
            for (int i = 0; i < 40; i++)
            {
                learner.ObserveAtPhysicalLimit("G", "CarA", fallback, 70.0);
                learner.ObserveAtPhysicalLimit("Other", "CarA", ratio, 12.0);
            }
            Assert.Equal(ColdStartTier.Tier1, learner.ResolveTier("G", "CarB", ratio));
            Assert.Equal(ColdStartTier.Tier3, learner.ResolveTier("G", "CarB", fallback));
            for (int i = 0; i < 40; i++) learner.ObserveAtPhysicalLimit("G", "CarA", ratio, 12.0);
            Assert.Equal(ColdStartTier.Tier3, learner.ResolveTier("G", "CarB", ratio));
        }

        [Fact]
        public void The_manual_defaults_follow_the_game_too()
        {
            KeyDataPointDefaults d = KeyDataPointDefaults.CreateShipped();
            WithRatioGame(true, () =>
            {
                Assert.True(d.TryResolve(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry, true, out double sMax, out double s90, out double s75));
                Assert.Equal(15.0, sMax);
                Assert.True(s90 < sMax && s75 < s90);
                Assert.True(d.TryResolve(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry, false, out sMax, out _, out _));
                Assert.Equal(10.0, sMax);
            });
            WithRatioGame(false, () =>
            {
                Assert.True(d.TryResolve(KnownFeedbackSource.QAdvanceFeedbackRawTelemetry, true, out double sMax, out double s90, out double s75));
                Assert.True(d.TryResolve(KnownFeedbackSource.QAdvanceFeedbackRaw, true, out double rawMax, out double raw90, out double raw75));
                Assert.Equal((rawMax, raw90, raw75), (sMax, s90, s75));
            });
        }

        // ------------------------------------------------------------------ Lock / Slip kept in step (hub)

        [Fact]
        public void Switching_one_channel_between_Internal_types_switches_the_other_when_it_is_Internal()
        {
            var s = new QAdvanceFeedbackSettings();
            var hub = new SettingsHub(() => s, _ => { });

            hub.Set(SettingField.LockSourceMode, SourceMode.Manual, SettingsOrigin.ShakeItPanel);
            Assert.Equal(SourceMode.Manual, s.Slip.SourceMode);
            Assert.Equal(RawSourceFallback.RawIdentity(false), KeyDataPanelModel.Identity(s.Slip, false));

            hub.Set(SettingField.SlipSourceMode, SourceMode.InternalRawTelemetry, SettingsOrigin.ShakeItPanel);
            Assert.Equal(SourceMode.InternalRawTelemetry, s.Lock.SourceMode);
        }

        [Fact]
        public void A_channel_on_ShakeIt_Viper_or_Custom_is_never_synced()
        {
            var s = new QAdvanceFeedbackSettings();
            var hub = new SettingsHub(() => s, _ => { });
            hub.Set(SettingField.LockSourceMode, SourceMode.ShakeIt, SettingsOrigin.ShakeItPanel);
            Assert.Equal(SourceMode.InternalRawTelemetry, s.Slip.SourceMode);

            hub.Set(SettingField.SlipSourceMode, SourceMode.Manual, SettingsOrigin.ShakeItPanel);
            Assert.Equal(SourceMode.ShakeIt, s.Lock.SourceMode);
        }

        [Fact]
        public void The_partner_channels_source_mode_field_is_broadcast_when_it_followed()
        {
            var s = new QAdvanceFeedbackSettings();
            var hub = new SettingsHub(() => s, _ => { });
            SettingsChangedEventArgs got = null;
            hub.Changed += (o, e) => got = e;

            hub.Set(SettingField.LockSourceMode, SourceMode.Manual, SettingsOrigin.ShakeItPanel);

            Assert.Contains(SettingField.LockSourceMode, got.Fields);
            Assert.Contains(SettingField.SlipSourceMode, got.Fields);
        }

        // ------------------------------------------------------------------ one-time migration (config Version 2)

        private static QAdvanceFeedbackSettings PreRelease131()
        {
            var s = QAdvanceFeedbackSettings.CreateDefault();
            s.Version = 1;
            s.Lock.SwitchSourceMode(SourceMode.Manual, true);
            s.Slip.SwitchSourceMode(SourceMode.Manual, false);
            s.Lock.Projector.EndInput = 100.0;   // the pre-1.3.1 shipped Curve Max point
            s.Slip.Projector.EndInput = 100.0;
            return s;
        }

        [Fact]
        public void A_pre_131_config_on_Internal_moves_to_Raw_Telemetry_and_the_curve_Max_point_to_95()
        {
            QAdvanceFeedbackSettings s = PreRelease131();

            Assert.True(s.MigrateToCurrent());

            Assert.Equal(QAdvanceFeedbackSettings.CurrentVersion, s.Version);
            Assert.Equal(SourceMode.InternalRawTelemetry, s.Lock.SourceMode);
            Assert.Equal(SourceMode.InternalRawTelemetry, s.Slip.SourceMode);
            Assert.True(RawSourceFallback.MatchesRawTelemetry(s.Lock, true));
            Assert.Equal(95.0, s.Lock.Projector.EndInput);
            Assert.Equal(95.0, s.Slip.Projector.EndInput);
            Assert.False(s.MigrateToCurrent());   // once only
        }

        [Fact]
        public void The_migration_leaves_edited_rows_other_types_and_an_edited_curve_alone()
        {
            QAdvanceFeedbackSettings s = PreRelease131();
            s.Lock.SourceFrontLeft = "MyPlugin.LockFL";
            s.Slip.SwitchSourceMode(SourceMode.ShakeIt, false);
            s.Lock.Projector.StartInput = 25.0;

            s.MigrateToCurrent();

            Assert.Equal(SourceMode.Manual, s.Lock.SourceMode);
            Assert.Equal("MyPlugin.LockFL", s.Lock.SourceFrontLeft);
            Assert.Equal(SourceMode.ShakeIt, s.Slip.SourceMode);
            Assert.Equal(100.0, s.Lock.Projector.EndInput);
        }

        [Fact]
        public void A_current_config_is_not_migrated()
        {
            var s = QAdvanceFeedbackSettings.CreateDefault();
            s.Lock.SwitchSourceMode(SourceMode.Manual, true);
            Assert.False(s.MigrateToCurrent());
            Assert.Equal(SourceMode.Manual, s.Lock.SourceMode);
        }

        [Fact]
        public void The_window_persists_and_is_clamped()
        {
            var s = QAdvanceFeedbackSettings.CreateDefault();
            s.Lock.RatioStartPercent = 12.5;
            s.Lock.RatioEndPercent = 80.0;
            var back = Newtonsoft.Json.JsonConvert.DeserializeObject<QAdvanceFeedbackSettings>(Newtonsoft.Json.JsonConvert.SerializeObject(s));
            Assert.Equal(12.5, back.Lock.RatioStartPercent);
            Assert.Equal(80.0, back.Lock.RatioEndPercent);
            Assert.Equal(SourceIdentity.DefaultWindowStartPercent, back.Slip.RatioStartPercent);
            Assert.Equal(SourceIdentity.DefaultWindowEndPercent, back.Slip.RatioEndPercent);

            s.Lock.RatioStartPercent = -5.0;
            s.Lock.RatioEndPercent = 500.0;
            Assert.Equal(0.0, s.Lock.RatioStartPercent);
            Assert.Equal(200.0, s.Lock.RatioEndPercent);
        }

        [Fact]
        public void The_Curve_preset_Max_point_is_95_100()
        {
            Assert.Equal(95.0, ProjectorSettings.CurveEndInput);
            foreach (ProjectionChannel c in new[] { ProjectionChannel.Lock, ProjectionChannel.Slip })
            {
                var p = new OutputProjector(ProjectorSettings.CreateShippedDefault(c));
                Assert.Equal(100.0, p.Project(95.0), 6);
                Assert.Equal(100.0, p.Project(100.0), 6);
                Assert.True(p.Project(90.0) < 100.0);
            }
        }
    }

    /// <summary>1.3.1: the Wheel Lock / Wheel Slip tabs - the Trigger section's window and the Lock / Slip sync.</summary>
    public class RawTelemetryPageTests
    {
        private readonly WheelChannelPageSourcesTests _t = new WheelChannelPageSourcesTests();

        private TriggerThresholdViewModel Trigger(bool isLock) => _t.Tab(isLock).Trigger;

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_window_shows_for_Raw_Telemetry_only(bool isLock)
        {
            Assert.True(Trigger(isLock).ShowRatioWindow);
            Assert.Equal(5.0, Trigger(isLock).RatioStart);
            Assert.Equal(100.0, Trigger(isLock).RatioEnd);

            _t.Sources(isLock).Mode = SourceMode.Manual;

            Assert.False(Trigger(isLock).ShowRatioWindow);
        }

        [Fact]
        public void The_sensitivity_is_labelled_the_fallback_under_Raw_Telemetry_only()
        {
            Assert.Equal(Strings.Get("Sources.Threshold.LockSensibility.Fallback"), Trigger(true).SensibilityLabel);
            _t.Sources(true).Mode = SourceMode.Manual;
            Assert.Equal(Strings.Get("Sources.Threshold.LockSensibility"), Trigger(true).SensibilityLabel);
            Assert.Equal(Strings.Get("Sources.Threshold.LockSensibility.Note"), Trigger(true).SensibilityNote);
        }

        [Fact]
        public void A_window_edit_is_a_draft_edit_that_re_keys_and_a_start_not_below_end_is_refused()
        {
            TriggerThresholdViewModel t = Trigger(true);
            int changed = 0;
            t.WindowChanged += (s, e) => changed++;

            t.RatioStart = 10.0;
            t.RatioEnd = 60.0;
            Assert.Equal(2, changed);
            Assert.True(_t.Page.IsDirty);
            Assert.Equal(10.0, _t.Draft.Lock.RatioStartPercent);
            Assert.Equal(60.0, _t.Draft.Lock.RatioEndPercent);
            Assert.False(t.ShowRatioError);

            t.RatioStart = 60.0;
            Assert.True(t.ShowRatioError);
            Assert.Equal(Strings.Get("Sources.Threshold.Ratio.Invalid"), t.RatioError);
            Assert.Equal(10.0, _t.Draft.Lock.RatioStartPercent);
            Assert.Equal(2, changed);

            t.RatioStart = 20.0;
            Assert.False(t.ShowRatioError);
        }

        [Fact]
        public void A_page_switch_between_Internal_types_brings_the_other_tab_along()
        {
            _t.Sources(true).Mode = SourceMode.Manual;
            Assert.Equal(SourceMode.Manual, _t.Draft.Slip.SourceMode);
            Assert.Equal(SourceMode.Manual, _t.Sources(false).Mode);
            Assert.False(Trigger(false).ShowRatioWindow);

            _t.Sources(false).Mode = SourceMode.ShakeIt;
            _t.Sources(true).Mode = SourceMode.InternalRawTelemetry;
            Assert.Equal(SourceMode.ShakeIt, _t.Draft.Slip.SourceMode);
        }

        // ---- the Raw Telemetry status line (orange on the fallback, white with wheel data)

        [Theory]
        [InlineData(SourceNativeness.Native)]
        [InlineData(SourceNativeness.Fallback)]
        [InlineData(SourceNativeness.Unknown)]
        public void Raw_Telemetry_always_shows_its_status_orange_on_the_fallback_white_with_wheel_data(SourceNativeness n)
        {
            FallbackWarningViewModel.Evaluate(SourceMode.InternalRawTelemetry, n, false, out string text, out bool warn);
            Assert.True(warn);
            Assert.StartsWith(Strings.Get("Source.RawTelemetry.Fallback"), text);
            Assert.Equal(n == SourceNativeness.Fallback, text.Contains(FallbackWarningViewModel.Message));

            FallbackWarningViewModel.Evaluate(SourceMode.InternalRawTelemetry, n, true, out text, out warn);
            Assert.False(warn);
            Assert.Equal(Strings.Get("Source.RawTelemetry.Active"), text);
        }

        [Fact]
        public void The_other_types_keep_their_rule_and_never_turn_white()
        {
            FallbackWarningViewModel.Evaluate(SourceMode.Manual, SourceNativeness.Fallback, true, out string text, out bool warn);
            Assert.Equal(FallbackWarningViewModel.Message, text);
            Assert.True(warn);
            FallbackWarningViewModel.Evaluate(SourceMode.Manual, SourceNativeness.Native, true, out text, out _);
            Assert.Equal(string.Empty, text);
            foreach (SourceMode m in new[] { SourceMode.ShakeIt, SourceMode.Viper, SourceMode.Custom })
            {
                FallbackWarningViewModel.Evaluate(m, SourceNativeness.Fallback, false, out text, out _);
                Assert.Equal(string.Empty, text);
            }
        }

        [Fact]
        public void The_tab_turns_white_once_the_game_reports_wheel_data()
        {
            _t.Tab(true).Activate();
            FallbackWarningViewModel w = _t.Sources(true).FallbackWarning;
            Assert.True(w.ShowWarning);
            Assert.True(w.IsWarning);
            Assert.Equal(Strings.Get("Source.RawTelemetry.Fallback"), w.Text);

            _t.Host.CurrentGameHasRatioData = true;
            _t.Ticker.Advance(TimeSpan.FromSeconds(1));   // the tab's 1 s refresh

            Assert.True(w.ShowWarning);
            Assert.False(w.IsWarning);
            Assert.Equal(Strings.Get("Source.RawTelemetry.Active"), w.Text);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_effect_panel_turns_white_once_the_game_reports_wheel_data(bool isLock)
        {
            var host = new QAdvanceFeedback.Tests.Ui.FakePanelHost();
            var ticker = new QAdvanceFeedback.Tests.Ui.ManualTicker();
            var vm = new WheelChannelEffectViewModel(isLock, new QAdvanceFeedback.Tests.Ui.FakeRouting(), host, ticker, new QAdvanceFeedback.Tests.Ui.ImmediateDispatcher());
            vm.Activate();
            Assert.True(vm.ShowFallbackWarning);
            Assert.True(vm.FallbackWarningIsWarning);

            host.CurrentGameHasRatioData = true;
            ticker.Advance(TimeSpan.FromSeconds(1));

            Assert.True(vm.ShowFallbackWarning);
            Assert.False(vm.FallbackWarningIsWarning);
            Assert.Equal(Strings.Get("Source.RawTelemetry.Active"), vm.FallbackWarning);
            vm.Deactivate();
        }

        [Fact]
        public void Both_views_colour_the_status_line_by_binding()
        {
            string root = AppContext.BaseDirectory;
            while (root != null && !File.Exists(Path.Combine(root, "QAdvanceFeedback.sln"))) root = Path.GetDirectoryName(root);
            string page = File.ReadAllText(Path.Combine(root, "QAdvanceFeedback", "Ui", "Views", "WheelChannelPageView.xaml"));
            string panel = File.ReadAllText(Path.Combine(root, "QAdvanceFeedback", "Ui", "Views", "WheelChannelEffectView.xaml"));
            Assert.Contains("<DataTrigger Binding=\"{Binding IsWarning}\" Value=\"True\">", page);
            Assert.Contains("<DataTrigger Binding=\"{Binding FallbackWarningIsWarning}\" Value=\"True\">", panel);
        }

        [Fact]
        public void The_view_lists_the_new_type_and_the_window_editors()
        {
            string dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "QAdvanceFeedback.sln"))) dir = Path.GetDirectoryName(dir);
            Assert.NotNull(dir);
            string xaml = File.ReadAllText(Path.Combine(dir, "QAdvanceFeedback", "Ui", "Views", "WheelChannelPageView.xaml"));
            Assert.Contains("Tag=\"InternalRawTelemetry\"", xaml);
            Assert.Contains("RatioStartEditor", xaml);
            Assert.Contains("RatioEndEditor", xaml);
            Assert.Contains("ShowRatioWindow", xaml);
        }

        [Fact]
        public void The_new_strings_exist_in_both_languages()
        {
            string[] keys =
            {
                "Sources.Mode.Manual", "Sources.Mode.InternalRawTelemetry.Lock", "Sources.Mode.InternalRawTelemetry.Slip",
                "Sources.Threshold.RatioStart", "Sources.Threshold.RatioEnd", "Sources.Threshold.Ratio.Invalid",
                "Sources.Threshold.LockSensibility.Fallback", "Sources.Threshold.LockSensibility.FallbackNote",
            };
            foreach (string k in keys) Assert.NotEqual(k, Strings.Get(k));
            Assert.Equal("Internal (Sensitivity Window)", Strings.Get("Sources.Mode.Manual"));
            Assert.Equal("Internal (Lock Raw Telemetry)", Strings.Get("Sources.Mode.InternalRawTelemetry.Lock"));
            Assert.Equal("Internal (Slip Raw Telemetry)", Strings.Get("Sources.Mode.InternalRawTelemetry.Slip"));
        }
    }
}
