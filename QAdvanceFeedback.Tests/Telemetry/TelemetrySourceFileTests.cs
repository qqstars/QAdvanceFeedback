using System;
using System.IO;
using System.Linq;
using QAdvanceFeedback.Settings;
using Xunit;

namespace QAdvanceFeedback.Tests.Telemetry
{
    public class TelemetrySourceFileTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "qaf-telemetry-" + Guid.NewGuid().ToString("N"));
        public TelemetrySourceFileTests() => Directory.CreateDirectory(_dir);
        public void Dispose() => Directory.Delete(_dir, true);

        private static readonly string[] Wheels = { "FrontLeft", "FrontRight", "RearLeft", "RearRight" };
        internal static string[] Paths(string field) => Wheels.Select(w => "DataCorePlugin.GameRawData." + field + w).ToArray();
        private static TelemetrySourceDefinition Borrowed() => TelemetrySourceDefinition.Detected(Paths("WheelSlip"), true, false);
        private static TelemetrySourceDefinition Slip() => TelemetrySourceDefinition.Detected(Paths("WheelSlip"), false, false);

        private const string Angle = "\"slipAngle\":[\"a\",\"b\",\"c\",\"d\"]";

        private SlipAngleSourceStore Store(string games)
        {
            string path = Path.Combine(_dir, SlipAngleSourceStore.FileName);
            File.WriteAllText(path, "{\"version\":1,\"games\":[" + games + "]}");
            var store = new SlipAngleSourceStore(path, null, _ => { });
            store.Load();
            Assert.False(store.IsBroken, store.BrokenReason);
            return store;
        }

        private static SlipAngleSourceDocument Doc(SlipAngleSourceStore s) => SlipAngleSourceDocument.FromJson(File.ReadAllText(s.Path));

        [Fact]
        public void A_game_with_no_row_gets_its_own_and_reads_back()
        {
            SlipAngleSourceStore s = Store("{\"id\":\"X\"," + Angle + "}");
            Assert.Equal(SlipAngleSourceSaveResult.Saved, s.SaveTelemetry("External_1", Borrowed(), Slip()));
            SlipAngleSourceGame row = Doc(s).Games.Single(g => g.Id == "External_1");
            Assert.Equal("Min(1.0, Max(0.0, -1.0 * [DataCorePlugin.GameRawData.WheelSlipFrontLeft]))", row.Lock[0]);
            Assert.Equal("ncalc", row.LockScriptType);
            Assert.Equal(0.0, row.LockMin);
            Assert.Equal(1.0, row.LockMax);
            Assert.True(row.LockRangeAuto);
            TelemetrySourceDefinition d = s.Current("External_1").Telemetry(true);
            Assert.True(d.IsAuto);
            Assert.True(d.BorrowsSlip);
            Assert.Equal(SlipAngleSourceSaveResult.Unchanged, s.SaveTelemetry("External_1", Borrowed(), null));
        }

        [Theory]
        [InlineData("A|B")]
        [InlineData("?")]
        public void A_shared_row_is_split_and_the_other_settings_are_kept(string id)
        {
            SlipAngleSourceStore s = Store("{\"id\":\"" + id + "\"," + Angle + ",\"unit\":\"radians\"}");
            s.SaveTelemetry("A", null, Slip());
            Assert.Equal(new[] { "a", "b", "c", "d" }, s.Current("A").SlipAngle);
            Assert.Equal("radians", s.Current("A").Unit);
            Assert.Null(s.Current("A").Lock);
            Assert.NotNull(s.Current("A").Slip);
            Assert.Null(s.Current("B").Slip);
        }

        [Fact]
        public void Equal_games_share_a_row_until_one_changes()
        {
            SlipAngleSourceStore s = Store("");
            s.SaveTelemetry("A", null, Slip());
            s.SaveTelemetry("B", null, Slip());
            Assert.Equal("A|B", Doc(s).Games.Single().Id);
            s.SaveTelemetry("B", null, Slip().WithRange(0, 0.5, false));
            Assert.Equal(1.0, s.Current("A").SlipMax);
            Assert.Equal(0.5, s.Current("B").SlipMax);
            Assert.Null(s.Current("B").SlipRangeAuto);
        }

        [Fact]
        public void A_detected_source_never_replaces_what_the_driver_wrote_meanwhile()
        {
            SlipAngleSourceStore s = Store("");
            string row = "{\"id\":\"A\",\"slip\":[\"a\",\"b\",\"c\",\"d\"],\"slipMin\":0,\"slipMax\":0.5}";
            File.WriteAllText(s.Path, "{\"version\":1,\"games\":[" + row + "]}");
            s.SaveTelemetry("A", Borrowed(), Slip());
            Assert.Equal("a", Doc(s).Games.Single().Slip[0]);
            Assert.Equal(0.5, Doc(s).Games.Single().SlipMax);
            Assert.NotNull(Doc(s).Games.Single().Lock);
        }

        [Fact]
        public void A_page_range_is_flagged_false_and_only_its_sign_may_be_updated()
        {
            SlipAngleSourceStore s = Store("");
            TelemetrySourceDefinition mine = Slip().WithDriverRange(0, 0.5);
            s.SaveTelemetryChannel("A", false, mine);
            Assert.False(Doc(s).Games.Single().SlipRangeAuto);
            Assert.True(s.Current("A").Telemetry(false).SignAuto);
            s.SaveTelemetry("A", null, Slip());
            Assert.Equal(0.5, s.Current("A").SlipMax);
            s.SaveTelemetry("A", null, mine.WithSign(true));
            Assert.Contains("-1.0", s.Current("A").Slip[0]);
            Assert.Equal(0.5, s.Current("A").SlipMax);
        }

        [Fact]
        public void A_games_own_row_keeps_its_note_and_unknown_fields()
        {
            SlipAngleSourceStore s = Store("{\"id\":\"A\"," + Angle + ",\"note\":\"mine\",\"myField\":1},{\"id\":\"B\"," + Angle + ",\"unit\":\"radians\"}");
            s.SaveTelemetry("A", null, Slip());
            SlipAngleSourceGame first = Doc(s).Games[0];
            Assert.Equal("A", first.Id);
            Assert.Equal("mine", first.Note);
            Assert.Equal(1, (int)first.Extra["myField"]);
            Assert.NotNull(first.Slip);
        }

        [Fact]
        public void The_slip_angle_key_does_not_see_the_new_fields()
        {
            SlipAngleSourceStore s = Store("{\"id\":\"A\"," + Angle + "}");
            string before = SlipAngleSourceGame.SettingsText(s.Current("A"));
            s.SaveTelemetry("A", Borrowed(), Slip());
            Assert.Equal(before, SlipAngleSourceGame.SettingsText(s.Current("A")));
        }

        [Fact]
        public void A_slip_angle_apply_keeps_the_telemetry()
        {
            SlipAngleSourceStore s = Store("{\"id\":\"A\"," + Angle + "}");
            s.SaveTelemetry("A", Borrowed(), Slip());
            s.Save("A", new SlipAngleSourceEdit { Type = SlipAngleTelemetryType.None });
            Assert.Null(s.Current("A").SlipAngle);
            Assert.NotNull(s.Current("A").Lock);
            Assert.NotNull(s.Current("A").Slip);
        }

        [Fact]
        public void Restore_keeps_the_telemetry_and_ignores_it_when_comparing()
        {
            SlipAngleSourceStore s = Store("");
            Assert.Equal(SlipAngleSourceSaveResult.Saved, s.Save("LFS", new string[0], restoreCompiled: true));
            Assert.False(s.CanRestore("LFS"));
            s.SaveTelemetry("LFS", null, Slip());
            Assert.False(s.CanRestore("LFS"));
            s.Save("LFS", new[] { "a", "b", "c", "d" });
            Assert.True(s.CanRestore("LFS"));
            s.Save("LFS", new string[0], restoreCompiled: true);
            Assert.NotNull(s.Current("LFS").Slip);
        }

        [Theory]
        [InlineData("\"lock\":[\"a\",\"b\",\"c\"]")]
        [InlineData("\"lock\":[\"a\",\"b\",\"c\",\"d\"],\"lockMin\":0")]
        [InlineData("\"slip\":[\"a\",\"b\",\"c\",\"d\"],\"slipMin\":1,\"slipMax\":1")]
        [InlineData("\"slip\":[\"a\",\"b\",\"c\",\"d\"],\"slipScriptType\":\"python\"")]
        public void A_bad_source_is_refused(string fields) =>
            Assert.Throws<FormatException>(() => SlipAngleSourceCatalog.Parse("{\"games\":[{\"id\":\"A\"," + fields + "}]}"));

        [Fact]
        public void A_hand_written_source_is_the_drivers_own()
        {
            SlipAngleSourceCatalog c = SlipAngleSourceCatalog.Parse(
                "{\"games\":[{\"id\":\"A*\",\"lock\":[\"a\",\"b\",\"c\",\"d\"],\"lockScriptType\":\"JavaScript\",\"lockRangeAuto\":true}]}");
            TelemetrySourceDefinition d = c.Telemetry("ABC", true);
            Assert.Equal(ScriptType.JavaScript, d.Script);
            Assert.False(d.IsAuto);
            Assert.False(d.IsPluginWritten);
            Assert.Null(c.Telemetry("ABC", false));
        }

        [Fact]
        public void A_broken_file_is_not_written()
        {
            SlipAngleSourceStore s = Store("");
            File.WriteAllText(s.Path, "{ nope");
            Assert.Equal(SlipAngleSourceSaveResult.Unavailable, s.SaveTelemetry("A", null, Slip()));
            Assert.Equal("{ nope", File.ReadAllText(s.Path));
        }
    }
}
