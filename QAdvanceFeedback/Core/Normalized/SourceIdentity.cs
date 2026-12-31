using System.Text;

namespace QAdvanceFeedback.Core.Normalized
{
    /// <summary>
    /// Derives a stable, human-readable "which signal is currently feeding this channel" identity from
    /// one channel's four per-wheel source configurations - the third dimension
    /// <see cref="KeyedGripLearner"/> now keys its learners by (see that class's own remarks for the
    /// full "why"). Pure and SimHub-free: takes plain strings (never the <c>Settings.ScriptType</c>
    /// enum directly, so Core never has to reference the Settings layer above it) and a string name for
    /// each wheel's script type, produced by the caller via a plain <c>ToString()</c>.
    /// <para/>
    /// THE OWNER'S OWN SUGGESTION, taken literally: "the source property name acts as the category."
    /// A <see cref="ScriptType.Plain"/> source is used VERBATIM (the resolved property name itself -
    /// human-readable, exactly what the owner asked for: "ShakeIT...WheelLock.IRacing.FrontLeft" reads
    /// as itself in a diagnostic dump or a persisted JSON key, not an opaque hash). A scripted source
    /// (JavaScript/NCalc) is HASHED instead - the owner's own alternative for exactly this case - since
    /// an expression can be arbitrarily long, contain characters this class's key separator would
    /// collide with, or simply be unwieldy to embed verbatim in a persisted key.
    /// <para/>
    /// PER-CHANNEL, NOT PER-WHEEL (see <see cref="KeyedGripLearner"/>'s own remarks for the full
    /// justification): all four wheels' own identities are combined into ONE composite string for the
    /// channel, since the learner itself only ever tracks one scalar (a car-level G magnitude) per
    /// channel, not four independent per-wheel quantities. The four wheels ARE included independently
    /// (not reduced to e.g. "are all four the same" or just the first wheel) specifically because the
    /// brief flags they "could in principle point at different providers" - a change to ANY ONE wheel's
    /// source is a genuine change to what THIS CHANNEL'S composite signal is, and must isolate its own
    /// learning session accordingly.
    /// <para/>
    /// STABLE ACROSS RESTARTS: every input here is either a literal property name (already stable) or a
    /// deterministic hash of literal expression text (FNV-1a, a fixed, well-known, allocation-light
    /// non-cryptographic hash - stable for the SAME input on any machine/run, unlike
    /// <see cref="object.GetHashCode"/>, which .NET explicitly does not guarantee is stable across
    /// processes/versions).
    /// </summary>
    public static class SourceIdentity
    {
        private const string WheelSeparator = "~";

        /// <summary>
        /// 1.3.1: the marker a Raw Telemetry identity carries when its Start / End % window is not the shipped 5-100 -
        /// learning under another window never mixes (like ShakeIt's "#alg=" algorithm fingerprint).
        /// </summary>
        public const string WindowMarker = "#win=";

        /// <summary><paramref name="identity"/> with the window marker for a non-default window (unchanged at the default).</summary>
        public static string WithWindow(string identity, double startPercent, double endPercent)
        {
            if (string.IsNullOrEmpty(identity)) return identity;
            if (startPercent == DefaultWindowStartPercent && endPercent == DefaultWindowEndPercent) return identity;
            return identity + WindowMarker + Format(startPercent) + "-" + Format(endPercent);
        }

        /// <summary><paramref name="identity"/> without its window, ratio and telemetry markers - the source TYPE's base
        /// identity (the same instance when it has none).</summary>
        public static string WithoutWindow(string identity)
        {
            if (string.IsNullOrEmpty(identity)) return identity;
            int at = identity.IndexOf(WindowMarker, System.StringComparison.Ordinal);
            int ratio = identity.IndexOf(RatioMarker, System.StringComparison.Ordinal);
            if (ratio >= 0 && (at < 0 || ratio < at)) at = ratio;
            int telemetry = identity.IndexOf(TelemetryMarker, System.StringComparison.Ordinal);
            if (telemetry >= 0 && (at < 0 || telemetry < at)) at = telemetry;
            return at < 0 ? identity : identity.Substring(0, at);
        }

        /// <summary>
        /// 1.3.2: the marker an Internal identity carries while its values come from the game's own telemetry
        /// (docs\telemetry-fallback-design.md section 6). What follows it stands for the source and its range: another
        /// source or range is another signal, and none of them mixes with the estimate's learning.
        /// </summary>
        public const string TelemetryMarker = "#tel=";

        /// <summary><paramref name="identity"/> with the telemetry marker of <paramref name="telemetry"/> (unchanged when
        /// that is empty).</summary>
        public static string WithTelemetry(string identity, string telemetry) =>
            string.IsNullOrEmpty(identity) || string.IsNullOrEmpty(telemetry) ? identity : identity + TelemetryMarker + telemetry;

        public static bool HasTelemetryMarker(string identity) =>
            !string.IsNullOrEmpty(identity) && identity.IndexOf(TelemetryMarker, System.StringComparison.Ordinal) >= 0;

        /// <summary>
        /// 1.3.1 (owner, 2026-11-29): the marker a Raw Telemetry identity carries once the game is CONFIRMED to report
        /// real wheel speed / RPS (the "isFallback = false" flag). An identity without it was learned on the fallback (the
        /// sensitivity calculation, Raw's scale); with it, on the real slip ratio (the 15 / 10 reference). The two never
        /// share a key, so learning and borrowing never mix the two scales - and every Raw Telemetry key written before
        /// this flag existed reads as the fallback, which is what it was until the game was confirmed.
        /// </summary>
        public const string RatioMarker = "#ratio";

        /// <summary><paramref name="identity"/> with the ratio marker when <paramref name="ratio"/> (unchanged otherwise, or
        /// when it already has it).</summary>
        public static string WithRatio(string identity, bool ratio)
        {
            if (!ratio || string.IsNullOrEmpty(identity) || HasRatioMarker(identity)) return identity;
            return identity + RatioMarker;
        }

        /// <summary>Whether <paramref name="identity"/> carries the ratio marker (learned on a confirmed wheel-data game).</summary>
        public static bool HasRatioMarker(string identity) =>
            !string.IsNullOrEmpty(identity) && identity.IndexOf(RatioMarker, System.StringComparison.Ordinal) >= 0;

        /// <summary>The shipped Raw Telemetry window: 5 % to 100 % slip (owner, 2026-11-28).</summary>
        public const double DefaultWindowStartPercent = 5.0;
        public const double DefaultWindowEndPercent = 100.0;

        private static string Format(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        private const string FieldSeparator = ":";

        /// <summary>Combines this channel's four per-wheel source configurations into one composite
        /// identity string. <paramref name="scriptTypeXxx"/> parameters are the plain string NAME of
        /// each wheel's <c>Settings.ScriptType</c> (e.g. "Plain", "JavaScript", "NCalc") - the caller's
        /// own <c>ToString()</c>, so Core has no upward dependency on the Settings layer.</summary>
        public static string Compute(
            string sourceFrontLeft, string scriptTypeFrontLeft,
            string sourceFrontRight, string scriptTypeFrontRight,
            string sourceRearLeft, string scriptTypeRearLeft,
            string sourceRearRight, string scriptTypeRearRight)
        {
            var sb = new StringBuilder(128);
            AppendWheel(sb, sourceFrontLeft, scriptTypeFrontLeft);
            sb.Append(WheelSeparator);
            AppendWheel(sb, sourceFrontRight, scriptTypeFrontRight);
            sb.Append(WheelSeparator);
            AppendWheel(sb, sourceRearLeft, scriptTypeRearLeft);
            sb.Append(WheelSeparator);
            AppendWheel(sb, sourceRearRight, scriptTypeRearRight);
            return sb.ToString();
        }

        private static void AppendWheel(StringBuilder sb, string source, string scriptType)
        {
            string type = string.IsNullOrEmpty(scriptType) ? "Plain" : scriptType;
            sb.Append(type).Append(FieldSeparator);

            if (string.IsNullOrWhiteSpace(source))
            {
                sb.Append("(empty)");
                return;
            }

            // "Plain" - a straight property reference - is kept human-readable verbatim (the owner's
            // own suggestion: the property name itself IS the category). Anything else (a script/
            // expression) is hashed - see this class's own remarks.
            if (string.Equals(type, "Plain", System.StringComparison.OrdinalIgnoreCase))
                sb.Append(source);
            else
                sb.Append(Fnv1aHex(source));
        }

        /// <summary>FNV-1a, 32-bit, rendered as 8 lowercase hex digits - a fixed, deterministic,
        /// non-cryptographic hash (not .NET's own <see cref="string.GetHashCode"/>, which is explicitly
        /// documented as unstable across processes) so the SAME expression text always produces the
        /// SAME identity, on any machine, across any restart.</summary>
        private static string Fnv1aHex(string text)
        {
            unchecked
            {
                const uint fnvOffsetBasis = 2166136261;
                const uint fnvPrime = 16777619;
                uint hash = fnvOffsetBasis;
                foreach (char c in text)
                {
                    hash ^= c;
                    hash *= fnvPrime;
                }
                return hash.ToString("x8");
            }
        }
    }
}
