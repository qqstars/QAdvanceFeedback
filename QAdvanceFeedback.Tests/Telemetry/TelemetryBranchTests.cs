using System;
using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.RawCalculator;
using QAdvanceFeedback.Core.Telemetry;
using Xunit;

namespace QAdvanceFeedback.Tests.Telemetry
{
    public class TelemetryBranchTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);

        private static TelemetrySample Sample(double brake = 0, double throttle = 0, double speed = 100)
        {
            var now = new TelemetryFrame(speedKmh: speed, rpm: 5000, gear: "3", brakePercent: brake, throttlePercent: throttle, clutchPercent: 0, lateralLocalVelocity: 0);
            var before = new TelemetryFrame(speedKmh: speed + 0.1, rpm: 5000, gear: "3");
            return new TelemetrySample(now, before, T0);
        }

        private static RawWheelTelemetrySnapshot V1(double slip = 0) => new RawWheelTelemetrySnapshot(
            wheelSlipRatioFrontLeft: slip, wheelSlipRatioFrontRight: slip, wheelSlipRatioRearLeft: slip, wheelSlipRatioRearRight: slip,
            capabilityWheelsSlip: true, capabilityWheelSlipCalibrationProviderSlipScale: 0.5, capabilitySpeed: true, capabilityRpm: true);

        private static RawWheelTelemetrySnapshot Direct() =>
            new RawWheelTelemetrySnapshot(capabilityWheelsSlipDirectMode: true, capabilitySpeed: true, capabilityRpm: true);

        private static TelemetryChannelInput Both(double lockValue, double slipValue, bool mute = false) => new TelemetryChannelInput
        {
            Lock = new Corners(lockValue, lockValue, lockValue, lockValue),
            Slip = new Corners(slipValue, slipValue, slipValue, slipValue),
            BrakeMutesSlip = mute,
        };

        private static LegacyWheelLockSlipResult Run(RawCalculatorEngine e, TelemetrySample s, RawWheelTelemetrySnapshot raw, TelemetryChannelInput t) =>
            e.Compute(s, null, null, null, raw, t);

        [Fact]
        public void A_flag_over_zeros_and_an_estimate_give_way_to_telemetry()
        {
            var r = Run(new RawCalculatorEngine(), Sample(brake: 1), V1(), Both(30, 40));
            Assert.Equal(WheelSlipBranchNames.Telemetry, r.SelectedLockBranch);
            Assert.Equal(WheelSlipBranchNames.Telemetry, r.SelectedSlipBranch);
            Assert.Equal(30, r.LockWheels[0], 6);
            Assert.Equal(40, r.SlipWheels[3], 6);
            Assert.Equal(40, r.Ratio.SlipWheels[3], 6);
        }

        [Fact]
        public void A_live_slip_array_keeps_its_branch_also_when_it_returns_to_zero()
        {
            var e = new RawCalculatorEngine();
            e.SetContext("A", "t", "c");
            Assert.Equal(WheelSlipBranchNames.Telemetry, Run(e, Sample(), V1(), Both(30, 40)).SelectedSlipBranch);
            Assert.Equal(WheelSlipBranchNames.PrecalibratedSlip, Run(e, Sample(), V1(0.2), Both(30, 40)).SelectedSlipBranch);
            Assert.Equal(WheelSlipBranchNames.PrecalibratedSlip, Run(e, Sample(), V1(), Both(30, 40)).SelectedSlipBranch);
            e.SetContext("B", "t", "c");
            Assert.Equal(WheelSlipBranchNames.Telemetry, Run(e, Sample(), V1(), Both(30, 40)).SelectedSlipBranch);
            e.SetContext("A", "t", "c");
            Assert.Equal(WheelSlipBranchNames.PrecalibratedSlip, Run(e, Sample(), V1(), Both(30, 40)).SelectedSlipBranch);
        }

        [Fact]
        public void Live_wheel_rps_keeps_lock_but_slip_can_still_use_telemetry()
        {
            var raw = new RawWheelTelemetrySnapshot(wheelRpsFrontLeft: 9, wheelRpsFrontRight: 9, wheelRpsRearLeft: 9, wheelRpsRearRight: 9,
                capabilityWheelsRPS: true, capabilitySpeed: true, capabilityRpm: true);
            var r = Run(new RawCalculatorEngine(), Sample(), raw, Both(30, 40));
            Assert.Equal(WheelSlipBranchNames.Rps, r.SelectedLockBranch);
            Assert.Equal(WheelSlipBranchNames.Telemetry, r.SelectedSlipBranch);
        }

        [Fact]
        public void Without_telemetry_the_branch_does_not_change()
        {
            var r = Run(new RawCalculatorEngine(), Sample(), V1(), new TelemetryChannelInput());
            Assert.Equal(WheelSlipBranchNames.PrecalibratedSlip, r.SelectedSlipBranch);
            Assert.Equal(0, r.SlipAll, 6);
        }

        [Fact]
        public void Direct_mode_reads_telemetry_or_the_next_branch_and_never_a_fixed_zero()
        {
            Assert.Equal(WheelSlipBranchNames.Telemetry, Run(new RawCalculatorEngine(), Sample(), Direct(), Both(30, 40)).SelectedLockBranch);
            var r = Run(new RawCalculatorEngine(), Sample(brake: 90), Direct(), null);
            Assert.Equal(WheelSlipBranchNames.RpmVsSpeedAssumedLegacy, r.SelectedLockBranch);
            Assert.Equal(WheelSlipBranchNames.RpmVsSpeedAssumedLegacy, r.SelectedSlipBranch);
        }

        [Fact]
        public void No_capability_snapshot_also_takes_telemetry()
        {
            var r = Run(new RawCalculatorEngine(), Sample(), null, Both(30, 40));
            Assert.Equal(WheelSlipBranchNames.Telemetry, r.SelectedLockBranch);
            Assert.Equal(40, r.SlipWheels[0], 6);
        }

        [Fact]
        public void One_channel_only()
        {
            var t = new TelemetryChannelInput { Slip = new Corners(40, 40, 40, 40) };
            var r = Run(new RawCalculatorEngine(), Sample(), V1(), t);
            Assert.NotEqual(WheelSlipBranchNames.Telemetry, r.SelectedLockBranch);
            Assert.Equal(WheelSlipBranchNames.Telemetry, r.SelectedSlipBranch);
        }

        [Theory]
        [InlineData(0, 40)]
        [InlineData(1.9, 40)]
        [InlineData(2, 0)]
        [InlineData(100, 0)]
        public void Braking_mutes_slip_only_while_lock_borrows_it(double brake, double expected)
        {
            var r = Run(new RawCalculatorEngine(), Sample(brake: brake, throttle: 60), V1(), Both(30, 40, mute: true));
            Assert.Equal(expected, r.SlipWheels[0], 6);
            Assert.Equal(30, r.LockWheels[0], 6);
            Assert.Equal(40, Run(new RawCalculatorEngine(), Sample(brake: brake, throttle: 60), V1(), Both(30, 40)).SlipWheels[0], 6);
        }

        [Fact]
        public void Braking_does_not_mute_slip_when_lock_reads_something_else()
        {
            var raw = new RawWheelTelemetrySnapshot(wheelRpsFrontLeft: 9, wheelRpsFrontRight: 9, wheelRpsRearLeft: 9, wheelRpsRearRight: 9,
                capabilityWheelsRPS: true, capabilitySpeed: true, capabilityRpm: true);
            Assert.Equal(40, Run(new RawCalculatorEngine(), Sample(brake: 50), raw, Both(30, 40, mute: true)).SlipWheels[0], 6);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(10, 20)]
        [InlineData(20, 40)]
        public void It_fades_in_from_0_to_20_kmh(double speed, double expected) =>
            Assert.Equal(expected, Run(new RawCalculatorEngine(), Sample(speed: speed), V1(), Both(30, 40)).SlipWheels[0], 6);

        [Fact]
        public void A_confirmed_game_keeps_its_ratios_in_the_raw_telemetry_tier()
        {
            var raw = new RawWheelTelemetrySnapshot(
                wheelSpeedFrontLeft: 50, wheelSpeedFrontRight: 50, wheelSpeedRearLeft: 50, wheelSpeedRearRight: 50,
                capabilityWheelsSpeed: true, capabilityWheelSlipCalibrationProviderSlipScale: 0.5, capabilitySpeed: true, capabilityRpm: true);
            var r = Run(new RawCalculatorEngine { RatioConfirmed = true }, Sample(brake: 50), raw, Both(30, 40));
            Assert.Equal(WheelSlipBranchNames.Telemetry, r.SelectedSlipBranch);
            Assert.True(r.HasRatioData);
            Assert.Equal(0, r.Ratio.SlipWheels[0], 6);
            Assert.True(r.Ratio.LockWheels[0] > 40);
        }

        [Fact]
        public void Telemetry_is_native_not_an_estimate()
        {
            Assert.Equal(SourceNativeness.Native, BranchNativeness.ForLock(WheelSlipBranchNames.Telemetry));
            Assert.Equal(SourceNativeness.Native, BranchNativeness.ForSlip(WheelSlipBranchNames.Telemetry));
        }
    }
}
