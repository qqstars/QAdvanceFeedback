using System;
using System.Collections.Generic;
using System.Linq;
using QAdvanceFeedback.Core;
using QAdvanceFeedback.Core.Telemetry;
using QAdvanceFeedback.Settings;
using Xunit;

namespace QAdvanceFeedback.Tests.Telemetry
{
    public class TelemetrySourceRuntimeTests
    {
        private const double Dt = 0.05;
        private readonly Dictionary<string, object> _props = new Dictionary<string, object>();
        private Func<string, ScriptType, double?> _evaluate = (e, t) => throw new InvalidOperationException("bad expression");
        private readonly TelemetrySourceRuntime _runtime;
        private SlipAngleSourceCatalog _catalog = SlipAngleSourceCatalog.Empty;
        private string _game = "G";

        public TelemetrySourceRuntimeTests() =>
            _runtime = new TelemetrySourceRuntime(p => _props.TryGetValue(p, out object v) ? v : null, (e, t) => _evaluate(e, t));

        private static string[] Paths(string field) => TelemetrySourceFileTests.Paths(field);
        private void Set(string field, object value) { foreach (string p in Paths(field)) _props[p] = value; }
        private void Remove(string field) { foreach (string p in Paths(field)) _props.Remove(p); }

        private TelemetryChannelInput Drive(double seconds, double brake = 0, double throttle = 0, double speed = 100)
        {
            TelemetryChannelInput r = null;
            for (int i = 0; i < Math.Round(seconds / Dt); i++)
                r = _runtime.Update(_game, _catalog, new TelemetryFrame(speedKmh: speed, brakePercent: brake, throttlePercent: throttle),
                    new TelemetryFrame(speedKmh: speed + (brake > 0 ? 1 : -1)), Dt);
            return r;
        }

        private void Save(TelemetrySourceDefinition l, TelemetrySourceDefinition s, string game = "G")
        {
            var g = new SlipAngleSourceGame { Id = game };
            g.SetTelemetry(true, l);
            g.SetTelemetry(false, s);
            var doc = new SlipAngleSourceDocument();
            doc.Games = new List<SlipAngleSourceGame> { g };
            _catalog = SlipAngleSourceCatalog.FromDocument(doc);
        }

        private static TelemetrySourceDefinition User(string[] sources, ScriptType type, double? min = null, double? max = null) =>
            new TelemetrySourceDefinition(sources, type, min, max, false);

        [Fact]
        public void Its_own_lock_is_preferred()
        {
            Set("WheelLock", 0.3);
            Set("WheelSlip", 0.4);
            var r = Drive(1);
            Assert.Equal(30, r.Lock.Value[0], 6);
            Assert.Equal(40, r.Slip.Value[0], 6);
            Assert.False(_runtime.State(true).Definition.BorrowsSlip);
            Assert.False(r.BrakeMutesSlip);
        }

        [Fact]
        public void A_missing_lock_borrows_slip_and_a_zero_lock_does_not()
        {
            Set("WheelSlip", 0.4f);
            var r = Drive(1);
            Assert.Equal(40, r.Lock.Value[0], 4);
            Assert.True(_runtime.State(true).Definition.BorrowsSlip);
            Assert.True(r.BrakeMutesSlip);
            _game = "H";
            Set("WheelLock", 0.0);
            Assert.Null(Drive(5).Lock);
            Assert.Null(_runtime.State(true));
        }

        [Fact]
        public void Signed_slip_gives_lock_the_negative_side_and_is_not_muted()
        {
            Set("WheelSlip", -0.5);
            Drive(2, brake: 60);
            var r = Drive(0.05, brake: 60);
            Assert.Equal(50, r.Lock.Value[0], 6);
            Assert.Equal(0, r.Slip.Value[0], 6);
            Assert.False(r.BrakeMutesSlip);
            Set("WheelSlip", 3.0);
            r = Drive(1, throttle: 80);
            Assert.Equal(0, r.Lock.Value[0], 6);
            Assert.Equal(100, r.Slip.Value[0], 6);
        }

        [Fact]
        public void Lock_can_be_the_positive_side()
        {
            Set("WheelSlip", 0.5);
            Drive(2, brake: 60);
            Set("WheelSlip", -0.5);
            Drive(2, throttle: 80);
            Assert.EndsWith("1.0 * [DataCorePlugin.GameRawData.WheelSlipFrontLeft]))", _runtime.State(true).Definition.Sources[0]);
            Assert.DoesNotContain("-1.0", _runtime.State(true).Definition.Sources[0]);
            Assert.Contains("-1.0", _runtime.State(false).Definition.Sources[0]);
        }

        [Fact]
        public void Zero_fields_and_a_standing_car_never_become_a_source()
        {
            Set("WheelSlip", 0.0);
            Assert.Null(Drive(60).Slip);
            _game = "H";
            Set("WheelSlip", 0.4);
            Assert.Null(Drive(60, speed: 0).Slip);
        }

        [Fact]
        public void A_saved_source_works_from_the_first_frame()
        {
            Save(TelemetrySourceDefinition.Detected(Paths("WheelSlip"), true, false), TelemetrySourceDefinition.Detected(Paths("WheelSlip"), false, false));
            Set("WheelSlip", -0.2);
            var r = Drive(Dt);
            Assert.Equal(20, r.Lock.Value[0], 6);
            Assert.Equal(0, r.Slip.Value[0], 6);
        }

        [Fact]
        public void A_short_gap_holds_and_a_long_one_drops_the_channel()
        {
            Set("WheelSlip", 0.4);
            Drive(1);
            Remove("WheelSlip");
            Assert.Equal(40, Drive(0.4).Slip.Value[0], 6);
            Assert.Null(Drive(0.3).Slip);
            Set("WheelSlip", 0.4);
            Assert.Equal(40, Drive(Dt).Slip.Value[0], 6);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData("0.5")]
        [InlineData(true)]
        public void Something_that_is_not_a_number_is_not_used(object value)
        {
            Set("WheelSlip", 0.4);
            _props[Paths("WheelSlip")[2]] = value;
            Assert.Null(Drive(2).Slip);
        }

        [Fact]
        public void Two_wheels_are_not_used_and_are_not_a_reason_to_borrow()
        {
            Set("WheelSlip", 0.4);
            _props[Paths("WheelLock")[0]] = 0.5;
            _props[Paths("WheelLock")[1]] = 0.5;
            Assert.Null(Drive(3).Lock);
        }

        [Fact]
        public void Another_game_starts_from_nothing()
        {
            Set("WheelSlip", 60.0);
            Assert.Equal(60, Drive(2).Slip.Value[0], 6);
            _game = "H";
            Set("WheelSlip", 0.4);
            Assert.Null(Drive(Dt).Slip);
            Assert.Null(_runtime.State(false));
            Assert.Equal(40, Drive(1).Slip.Value[0], 6);
        }

        [Fact]
        public void The_drivers_range_is_used_and_never_replaced()
        {
            Save(null, User(Paths("WheelSlip"), ScriptType.Plain, -2, 0));
            Set("WheelSlip", -1.0);
            Assert.Equal(50, Drive(Dt).Slip.Value[0], 6);
            Set("WheelSlip", -40.0);
            Drive(20, brake: 50);
            Drive(20, throttle: 50);
            Assert.Equal(-2, _runtime.State(false).Range.Min);
            _runtime.TryTakeSave(true, true, out _, out TelemetrySourceDefinition slip);
            Assert.Null(slip);
        }

        [Fact]
        public void The_drivers_expression_without_a_range_is_detected_on_its_result()
        {
            Save(User(new[] { "a", "b", "c", "d" }, ScriptType.JavaScript), null);
            _evaluate = (e, t) => 60.0;
            Assert.Equal(60, Drive(1).Lock.Value[0], 6);
            Assert.Equal(100, _runtime.State(true).Range.Max);
        }

        [Fact]
        public void A_broken_expression_only_stops_its_own_channel()
        {
            Save(User(new[] { "a(", "a(", "a(", "a(" }, ScriptType.NCalc, 0, 1), null);
            Set("WheelSlip", 0.4);
            var r = Drive(1);
            Assert.Null(r.Lock);
            Assert.Equal(40, r.Slip.Value[0], 6);
        }

        [Fact]
        public void A_result_is_offered_once_and_only_after_enough_driving()
        {
            Set("WheelSlip", 0.4);
            Drive(10, throttle: 50);
            Assert.False(_runtime.TryTakeSave(true, true, out _, out _));
            Drive(25, brake: 50);
            Assert.False(_runtime.TryTakeSave(false, false, out _, out _));
            Assert.True(_runtime.TryTakeSave(true, true, out TelemetrySourceDefinition l, out TelemetrySourceDefinition s));
            Assert.True(l.IsAuto && l.BorrowsSlip && s.IsAuto);
            Assert.False(_runtime.TryTakeSave(true, true, out _, out _));
            Save(l, s);
            Drive(1);
            Assert.False(_runtime.TryTakeSave(true, true, out _, out _));
        }

        [Fact]
        public void A_gentle_session_does_not_lower_a_saved_scale_or_flip_a_saved_sign()
        {
            Save(TelemetrySourceDefinition.Detected(Paths("WheelSlip"), true, true), TelemetrySourceDefinition.Detected(Paths("WheelSlip"), false, true));
            Set("WheelSlip", 0.02);
            Drive(30, throttle: 50);
            Drive(30, brake: 50);
            Assert.Equal(100, _runtime.State(false).Range.Max);
            Assert.Contains("-1.0", _runtime.State(true).Definition.Sources[0]);
            Assert.False(_runtime.TryTakeSave(true, true, out _, out _));
        }

        [Fact]
        public void A_saved_borrowed_source_moves_to_wheel_lock_when_the_game_gets_it()
        {
            Save(TelemetrySourceDefinition.Detected(Paths("WheelSlip"), false, false), null);
            Set("WheelSlip", 0.4);
            Set("WheelLock", 0.7);
            Drive(20, throttle: 50);
            Assert.Equal(70, Drive(20, brake: 50).Lock.Value[0], 6);
            Assert.True(_runtime.TryTakeSave(true, false, out TelemetrySourceDefinition l, out _));
            Assert.False(l.BorrowsSlip);
        }

        [Fact]
        public void Taking_the_source_out_of_the_file_detects_it_again_and_offers_it_again()
        {
            Set("WheelSlip", 0.4);
            Drive(20, throttle: 50);
            Drive(20, brake: 50);
            Assert.True(_runtime.TryTakeSave(false, true, out _, out TelemetrySourceDefinition s));
            Save(null, s.WithRange(0, 0.5, false));
            Assert.Equal(80, Drive(1).Slip.Value[0], 6);
            _catalog = SlipAngleSourceCatalog.Empty;
            Assert.Null(Drive(Dt).Slip);
            Assert.Equal(40, Drive(1).Slip.Value[0], 6);
            Drive(20, throttle: 50);
            Drive(20, brake: 50);
            Assert.True(_runtime.TryTakeSave(false, true, out _, out _));
        }

        [Theory]
        [InlineData(0, 100, 40, 40)]      // driven gently, taken for 0-1: the driver says 0-100
        [InlineData(0, 2, 1.5, 75)]       // a ratio over 1
        [InlineData(-2, 0, -1, 50)]       // the owner's example
        [InlineData(0, 0.5, 0.25, 50)]
        public void A_typed_range_is_not_cut_by_the_plugins_own_expression(double min, double max, double value, double percent)
        {
            Save(null, TelemetrySourceDefinition.Detected(Paths("WheelSlip"), false, false).WithDriverRange(min, max));
            Set("WheelSlip", value);
            Assert.Equal(percent, Drive(1).Slip.Value[0], 6);
        }

        [Fact]
        public void A_range_typed_before_the_sign_is_known_does_not_freeze_the_sign()
        {
            Set("WheelSlip", 0.4);
            Drive(2, throttle: 50);
            Save(_runtime.State(true).Definition.WithDriverRange(0, 0.5), null);
            Assert.Equal(80, Drive(1, throttle: 50).Lock.Value[0], 6);
            Set("WheelSlip", -0.4);
            var r = Drive(3, brake: 50);
            Assert.Equal(80, r.Lock.Value[0], 6);
            Drive(30, brake: 50);
            Assert.True(_runtime.TryTakeSave(true, false, out TelemetrySourceDefinition l, out _));
            Assert.True(l.Wheels[0].Negative);
            Assert.True(l.SignAuto);
            Assert.Equal(0.5, l.Max);
            Save(l, null);
            Assert.Equal(80, Drive(1, brake: 50).Lock.Value[0], 6);
            Assert.False(_runtime.TryTakeSave(true, false, out _, out _));
        }

        [Fact]
        public void The_drivers_own_row_keeps_its_sign()
        {
            Save(null, TelemetrySourceDefinition.Detected(Paths("WheelSlip"), false, false).WithRange(0, 0.5, false));
            Set("WheelSlip", 0.4);
            Drive(3, brake: 50);
            Set("WheelSlip", -0.4);
            Assert.Equal(0, Drive(30, throttle: 50).Slip.Value[0], 6);
        }

        [Fact]
        public void Edited_property_names_make_the_row_the_drivers()
        {
            var d = TelemetrySourceDefinition.Detected(Paths("OtherSlip"), false, false);
            Assert.False(d.IsAuto);
            Save(null, d);
            Set("WheelSlip", 0.4);
            Set("OtherSlip", 0.7);
            Assert.Equal(70, Drive(1).Slip.Value[0], 6);
        }

        [Fact]
        public void A_failed_save_is_offered_again()
        {
            Set("WheelSlip", 0.4);
            Drive(20, throttle: 50);
            Drive(20, brake: 50);
            Assert.True(_runtime.TryTakeSave(false, true, out _, out _));
            Assert.False(_runtime.TryTakeSave(false, true, out _, out _));
            _runtime.OfferAgain();
            Assert.True(_runtime.TryTakeSave(false, true, out _, out _));
        }

        [Fact]
        public void One_bad_frame_does_not_make_a_ratio_0_to_100()
        {
            Set("WheelSlip", -0.9);
            Drive(3, brake: 50);
            Set("WheelSlip", -2.0);
            Drive(Dt);
            Set("WheelSlip", 8.0);
            Drive(2, throttle: 50);
            Assert.Equal(1.0, _runtime.State(false).Definition.Max);
        }

        [Fact]
        public void The_state_from_the_file_has_the_marker_driving_will_have()
        {
            Assert.Null(TelemetryChannelState.FromFile(null));
            Set("WheelSlip", 0.4);
            Save(null, TelemetrySourceDefinition.Detected(Paths("WheelSlip"), false, false));
            Drive(1);
            Assert.Equal(_runtime.State(false).Marker, TelemetryChannelState.FromFile(_catalog.Telemetry("G", false)).Marker);
        }

        [Fact]
        public void The_marker_follows_the_source_and_the_range()
        {
            Set("WheelSlip", 0.4);
            Drive(1);
            string first = _runtime.State(false).Marker;
            Save(null, _runtime.State(false).Definition);
            Drive(1);
            Assert.Equal(first, _runtime.State(false).Marker);
            Save(null, _runtime.State(false).Definition.WithRange(0, 0.5, false));
            Assert.Equal(80, Drive(1).Slip.Value[0], 6);
            Assert.NotEqual(first, _runtime.State(false).Marker);
        }
    }
}
