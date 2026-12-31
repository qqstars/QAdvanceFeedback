using System;
using QAdvanceFeedback.Core.Normalized;
using QAdvanceFeedback.Settings;
using Xunit;

namespace QAdvanceFeedback.Tests.Telemetry
{
    public class TelemetryIdentityTests : IDisposable
    {
        private readonly Func<bool, bool, string> _marker = RawSourceFallback.TelemetryMarker;
        private readonly Func<bool> _ratio = KnownSourceColdStartReference.CurrentGameHasRatioData;

        public void Dispose()
        {
            RawSourceFallback.TelemetryMarker = _marker;
            KnownSourceColdStartReference.CurrentGameHasRatioData = _ratio;
        }

        private static WheelChannelSettings Channel(bool isLock, SourceMode mode)
        {
            var ch = new WheelChannelSettings { SourceMode = mode };
            Func<string, string> name = w => mode == SourceMode.InternalRawTelemetry
                ? DefaultWheelSources.RawTelemetryPropertyName(isLock, w) : DefaultWheelSources.RawPropertyName(isLock, w);
            ch.SourceFrontLeft = name("FrontLeft");
            ch.SourceFrontRight = name("FrontRight");
            ch.SourceRearLeft = name("RearLeft");
            ch.SourceRearRight = name("RearRight");
            ch.ScriptTypeFrontLeft = ch.ScriptTypeFrontRight = ch.ScriptTypeRearLeft = ch.ScriptTypeRearRight = ScriptType.Plain;
            return ch;
        }

        [Theory]
        [InlineData(SourceMode.Manual)]
        [InlineData(SourceMode.InternalRawTelemetry)]
        public void The_engine_and_the_page_use_one_identity(SourceMode mode)
        {
            WheelChannelSettings l = Channel(true, mode), s = Channel(false, mode);
            string before = KeyDataPanelModel.Identity(l, true);
            Assert.Equal(before, RawSourceFallback.InternalIdentity(l, s, true));
            RawSourceFallback.TelemetryMarker = (isLock, ratio) => isLock ? "L" + ratio : null;
            string marked = KeyDataPanelModel.Identity(l, true);
            Assert.Equal(before + "#tel=L" + (mode == SourceMode.InternalRawTelemetry), marked);
            Assert.Equal(marked, RawSourceFallback.InternalIdentity(l, s, true));
            Assert.False(SourceIdentity.HasTelemetryMarker(KeyDataPanelModel.Identity(s, false)));
        }

        [Fact]
        public void A_shadowed_channel_uses_raws_marker_and_migrations_do_not()
        {
            RawSourceFallback.TelemetryMarker = (isLock, ratio) => ratio ? "ratio" : "raw";
            Assert.Equal(RawSourceFallback.RawIdentity(true) + "#tel=raw", RawSourceFallback.EffectiveRawIdentity(true));
            Assert.False(SourceIdentity.HasTelemetryMarker(RawSourceFallback.RawIdentity(true)));
        }

        [Theory]
        [InlineData(SourceMode.Manual, KnownFeedbackSource.QAdvanceFeedbackRaw)]
        [InlineData(SourceMode.InternalRawTelemetry, KnownFeedbackSource.QAdvanceFeedbackRawTelemetry)]
        public void It_is_still_the_same_source_type_with_raws_cold_start(SourceMode mode, KnownFeedbackSource type)
        {
            RawSourceFallback.TelemetryMarker = (isLock, ratio) => "123";
            foreach (bool isLock in new[] { true, false })
            {
                string id = KeyDataPanelModel.Identity(Channel(isLock, mode), isLock);
                Assert.Equal(type, KeyDataPointSettings.ClassifyExact(id, isLock));
                Assert.Equal(type, KnownSourceColdStartReference.Classify(id, isLock));
                Assert.True(KnownSourceColdStartReference.TryGetSMax(id, isLock, out double smax));
                Assert.Equal(isLock ? 66.0 : 64.0, smax);
                Assert.True(RawSourceFallback.MatchesShippedPreset(id, isLock));
            }
        }

        [Fact]
        public void Slip_borrows_from_lock_only_when_both_or_neither_read_telemetry()
        {
            string l = RawSourceFallback.RawIdentity(true), s = RawSourceFallback.RawIdentity(false);
            string lt = SourceIdentity.WithTelemetry(l, "1"), st = SourceIdentity.WithTelemetry(s, "2");
            Assert.Equal(l, CrossChannelSourcePairing.LockIdentityFor(s, l, s, l));
            Assert.Equal(lt, CrossChannelSourcePairing.LockIdentityFor(st, lt, st, lt));
            Assert.Null(CrossChannelSourcePairing.LockIdentityFor(st, l, st, l));
            Assert.Null(CrossChannelSourcePairing.LockIdentityFor(s, lt, s, lt));
        }

        [Fact]
        public void The_marker_strips_with_the_window_and_leaves_a_shakeit_identity_alone()
        {
            Assert.Equal("x", SourceIdentity.WithoutWindow(SourceIdentity.WithTelemetry(SourceIdentity.WithWindow("x", 10, 90), "1")));
            Assert.Equal("x#alg=1", SourceIdentity.WithoutWindow("x#alg=1"));
            Assert.Equal("x", SourceIdentity.WithTelemetry("x", null));
        }
    }
}
