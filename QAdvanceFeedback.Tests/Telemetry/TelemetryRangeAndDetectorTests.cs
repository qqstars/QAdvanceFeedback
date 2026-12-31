using System;
using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.Telemetry;
using Xunit;

namespace QAdvanceFeedback.Tests.Telemetry
{
    public class TelemetryRangeAndDetectorTests
    {
        [Theory]
        [InlineData(-2, 0, 0, 0)]
        [InlineData(-2, 0, -1, 50)]
        [InlineData(-2, 0, -2, 100)]
        [InlineData(-2, 0, 1, 0)]
        [InlineData(0, 100, 40, 40)]
        [InlineData(0, 100, 140, 100)]
        [InlineData(0, 1, -0.5, 0)]
        [InlineData(-1, 1, -0.5, 50)]
        [InlineData(-1, 1, 0.5, 50)]
        [InlineData(0.2, 1.2, 0.7, 50)]
        public void The_range_maps_to_0_100(double min, double max, double value, double expected) =>
            Assert.Equal(expected, new TelemetryRange(min, max).ToPercent(value), 9);

        [Theory]
        [InlineData(1, 1)]
        [InlineData(2, 1)]
        [InlineData(double.NaN, 1)]
        [InlineData(0, double.PositiveInfinity)]
        public void An_unusable_range_reads_0(double min, double max)
        {
            var r = new TelemetryRange(min, max);
            Assert.False(r.IsUsable);
            Assert.Equal(0.0, r.ToPercent(1));
        }

        [Fact]
        public void The_plugin_expression_round_trips_and_an_edited_one_does_not_parse()
        {
            Assert.Equal("Min(1.0, Max(0.0, -1.0 * [P]))", TelemetryExpression.Build("P", true, false));
            Assert.Equal("Min(100.0, Max(0.0, 1.0 * [P]))", TelemetryExpression.Build("P", false, true));
            Assert.True(TelemetryExpression.TryParse("Min(1.0, Max(0.0, -1.0 * [A.B]))", out string p, out bool neg, out bool s100));
            Assert.Equal("A.B", p);
            Assert.True(neg);
            Assert.False(s100);
            Assert.False(TelemetryExpression.TryParse("Min(1.0, Max(0.0, -2.0 * [A.B]))", out _, out _, out _));
            Assert.False(TelemetryExpression.TryParse("Min(1.0, Max(0.0, 1.0 * [A] + [B]))", out _, out _, out _));
            Assert.False(TelemetryExpression.TryParse(null, out _, out _, out _));
        }

        private const double Dt = 0.02;

        /// <summary>Drives <paramref name="seconds"/> with every wheel at <paramref name="value"/>.</summary>
        private static void Drive(TelemetrySignalDetector d, double value, double brake, double throttle, double seconds, double speed = 80, double speedStep = 0)
        {
            double v = speed;
            for (int i = 0; i < (int)Math.Round(seconds / Dt); i++)
            {
                double before = v;
                v += speedStep;
                d.Observe(new Corners(value, value, value, value), brake, throttle, v, before, Dt);
            }
        }

        private static TelemetrySignalDetector Slip() => new TelemetrySignalDetector(isLockSignal: false);

        private static void Brake(TelemetrySignalDetector d, double value, double seconds = 2.5) => Drive(d, value, 60, 0, seconds, 120, -0.1);
        private static void Throttle(TelemetrySignalDetector d, double value, double seconds = 2.5) => Drive(d, value, 0, 80, seconds, 60, 0.1);

        [Theory]
        [InlineData(-1.0, 1.0, true)]    // -1..1
        [InlineData(1.0, -1.0, false)]
        [InlineData(1.0, -4.0, false)]   // -N..1
        [InlineData(-1.0, 4.0, true)]    // -1..N
        public void A_signed_slip_ratio_finds_the_lock_side_and_keeps_scale_1(double braking, double spinning, bool lockNegative)
        {
            TelemetrySignalDetector d = Slip();
            Brake(d, braking);
            Throttle(d, spinning);
            Assert.False(d.Scale100);
            Assert.True(d.HasNegative);
            Assert.True(d.SignDecided);
            Assert.Equal(lockNegative, d.LockIsNegative);
            Assert.Equal(!lockNegative, d.SlipIsNegative);
        }

        [Fact]
        public void A_strong_spin_with_a_full_lock_at_1_stays_a_ratio()
        {
            TelemetrySignalDetector d = Slip();
            Brake(d, -1.0);
            Throttle(d, 7.0);
            Assert.False(d.Scale100);
        }

        [Fact]
        public void Only_positive_values_use_the_positive_side_for_both()
        {
            TelemetrySignalDetector d = Slip();
            Brake(d, 0.8);
            Throttle(d, 3.0);
            Assert.False(d.HasNegative);
            Assert.False(d.LockIsNegative);
            Assert.False(d.SlipIsNegative);
            Assert.False(d.Scale100);
        }

        [Fact]
        public void Values_well_over_5_at_speed_are_0_to_100()
        {
            TelemetrySignalDetector d = Slip();
            Throttle(d, 40, 1.0);
            Assert.True(d.Scale100);
        }

        [Fact]
        public void A_signed_0_100_signal_is_scaled_and_signed()
        {
            TelemetrySignalDetector d = Slip();
            Brake(d, -60);
            Throttle(d, 50);
            Assert.True(d.Scale100);
            Assert.True(d.LockIsNegative);
        }

        [Fact]
        public void A_launch_spin_at_low_speed_is_not_a_0_100_signal()
        {
            TelemetrySignalDetector d = Slip();
            Drive(d, 9.0, 0, 100, 3.0, speed: 10);
            Assert.False(d.Scale100);
        }

        [Fact]
        public void A_short_spike_changes_nothing()
        {
            TelemetrySignalDetector d = Slip();
            Throttle(d, 40, 0.2);
            Brake(d, -0.5, 0.2);
            Assert.False(d.Scale100);
            Assert.False(d.HasNegative);
        }

        [Fact]
        public void One_known_side_gives_the_other()
        {
            TelemetrySignalDetector d = Slip();
            Brake(d, -0.6);
            Assert.True(d.SignDecided);
            Assert.True(d.LockIsNegative);
            Assert.False(d.SlipIsNegative);
        }

        [Fact]
        public void Without_pedal_evidence_the_side_over_1_is_the_spin()
        {
            TelemetrySignalDetector d = Slip();
            Drive(d, -3.0, 0, 15, 1.0);       // coasting throttle: no pedal vote
            Drive(d, 0.9, 0, 15, 1.0);
            Assert.True(d.SignDecided);
            Assert.False(d.LockIsNegative);
            Assert.True(d.SlipIsNegative);
        }

        [Fact]
        public void The_pedals_outrank_the_magnitude()
        {
            TelemetrySignalDetector d = Slip();
            Brake(d, -1.6);
            Throttle(d, 0.5);
            Assert.True(d.LockIsNegative);
        }

        [Fact]
        public void An_undecided_signed_signal_assumes_negative_is_lock()
        {
            TelemetrySignalDetector d = Slip();
            Drive(d, -0.5, 0, 15, 1.0);
            Assert.True(d.HasNegative);
            Assert.False(d.SignDecided);
            Assert.True(d.LockIsNegative);
        }

        [Fact]
        public void A_lock_signal_takes_the_sign_seen_while_braking()
        {
            var d = new TelemetrySignalDetector(isLockSignal: true);
            Brake(d, -0.8);
            Assert.True(d.LockIsNegative);
        }

        [Fact]
        public void It_concludes_after_30_seconds_with_both_pedals_used()
        {
            TelemetrySignalDetector d = Slip();
            Throttle(d, 0.2, 29);
            Brake(d, 0.3, 1.5);
            Assert.False(d.Concluded);
            Brake(d, 0.3, 1.0);
            Assert.True(d.Concluded);
            d.Reset();
            Assert.False(d.Concluded);
            Assert.False(d.HasSignal);
        }

        [Fact]
        public void A_standing_car_is_no_evidence()
        {
            TelemetrySignalDetector d = Slip();
            Drive(d, 50, 0, 80, 60, speed: 2);
            Assert.False(d.HasSignal);
            Assert.False(d.Scale100);
            Assert.False(d.Concluded);
        }

        [Fact]
        public void The_signal_exists_after_half_a_second_of_values()
        {
            TelemetrySignalDetector d = Slip();
            Drive(d, 0.0, 0, 50, 5);
            Assert.False(d.HasSignal);
            Drive(d, 0.1, 0, 50, 0.6);
            Assert.True(d.HasSignal);
        }
    }
}
