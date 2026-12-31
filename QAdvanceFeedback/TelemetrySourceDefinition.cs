using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using QAdvanceFeedback.Core.Telemetry;
using QAdvanceFeedback.Settings;

namespace QAdvanceFeedback
{
    /// <summary>
    /// One channel's telemetry source for one game: the <c>lock</c> / <c>slip</c> fields of a
    /// <c>QAdvanceFeedback.SlipAngleSource.json</c> row (docs\telemetry-fallback-design.md section 5). Immutable.
    /// </summary>
    public sealed class TelemetrySourceDefinition
    {
        private const string LockName = ".WheelLock", SlipName = ".WheelSlip";
        private const string Prefix = "DataCorePlugin.GameRawData.";
        private static readonly string[] WheelNames = { "FrontLeft", "FrontRight", "RearLeft", "RearRight" };

        /// <summary>The properties the plugin reads by itself, FL, FR, RL, RR.</summary>
        internal static readonly string[] LockPaths = WheelNames.Select(w => Prefix + "WheelLock" + w).ToArray();
        internal static readonly string[] SlipPaths = WheelNames.Select(w => Prefix + "WheelSlip" + w).ToArray();

        public TelemetrySourceDefinition(IEnumerable<string> sources, ScriptType script, double? min, double? max, bool rangeAuto, bool signAuto = false)
        {
            Sources = sources.Select(x => (x ?? string.Empty).Trim()).ToArray();
            Script = script;
            Min = min;
            Max = max;
            RangeAuto = rangeAuto;

            var wheels = new WheelExpression[Sources.Count];
            bool written = script == ScriptType.NCalc && Sources.Count == 4;
            for (int i = 0; written && i < 4; i++)
            {
                written = TelemetryExpression.TryParse(Sources[i], out string property, out bool negative, out bool scale100);
                wheels[i] = new WheelExpression(property, negative, scale100);
            }
            Wheels = written && wheels.All(w => w.Negative == wheels[0].Negative && w.Scale100 == wheels[0].Scale100) ? wheels : null;

            bool ownPaths = Wheels != null && (wheels.Select(w => w.Property).SequenceEqual(LockPaths) || wheels.Select(w => w.Property).SequenceEqual(SlipPaths));
            IsAuto = rangeAuto && ownPaths && min == 0.0 && max == (wheels[0].Scale100 ? 100.0 : 1.0);
            SignAuto = signAuto && !rangeAuto && ownPaths;

            Text = ScriptName(script) + "|" + string.Join("|", Sources) + "|" + Number(min) + "|" + Number(max);
            RowText = Text + (rangeAuto ? "|auto" : SignAuto ? "|sign" : string.Empty);
            BorrowsSlip = Sources.Count > 0 && Sources.All(s => Has(s, SlipName) && !Has(s, LockName));
        }

        /// <summary>FL, FR, RL, RR: property names or expressions, by <see cref="Script"/>.</summary>
        public IReadOnlyList<string> Sources { get; }
        public ScriptType Script { get; }
        /// <summary>The range of the source's RESULT; both null: detected.</summary>
        public double? Min { get; }
        public double? Max { get; }
        public bool RangeAuto { get; }

        /// <summary>The four expressions taken apart when they are the plugin's own form; else null.</summary>
        internal WheelExpression[] Wheels { get; }

        /// <summary>The plugin's own expression form (the driver did not edit it).</summary>
        public bool IsPluginWritten => Wheels != null;

        /// <summary>The plugin may update it: flagged, its own expressions over its own properties, and the range it writes
        /// with them.</summary>
        public bool IsAuto { get; }

        /// <summary>The driver set the range on the page, the rest is still the plugin's: it may only turn the sign round
        /// (<c>...RangeAuto: false</c>; no flag at all = all of it is the driver's).</summary>
        public bool SignAuto { get; }

        /// <summary>For a Lock source: it reads the game's WheelSlip values.</summary>
        public bool BorrowsSlip { get; }

        /// <summary>What is read and how (the learning key hashes this); not who set it.</summary>
        public string Text { get; }

        /// <summary><see cref="Text"/> plus the auto flag: equal = the same fields in the file.</summary>
        public string RowText { get; }

        public TelemetrySourceDefinition WithRange(double? min, double? max, bool auto) =>
            new TelemetrySourceDefinition(Sources, Script, min, max, auto);

        /// <summary>The range typed on the page. The plugin's own expression limits its result to 0-1 or 0-100, so it is
        /// widened when the range needs it; a negative end means the game's values as they are, so the expression goes.</summary>
        public TelemetrySourceDefinition WithDriverRange(double min, double max)
        {
            if (!IsPluginWritten) return WithRange(min, max, false);
            if (min < 0.0) return new TelemetrySourceDefinition(Wheels.Select(w => w.Property), ScriptType.Plain, min, max, false);
            return OwnForm(Wheels[0].Negative, Wheels[0].Scale100 || max > 1.0, min, max, IsAuto || SignAuto);
        }

        /// <summary>The same source reading the other sign.</summary>
        internal TelemetrySourceDefinition WithSign(bool negative) => OwnForm(negative, Wheels[0].Scale100, Min, Max, SignAuto);

        private TelemetrySourceDefinition OwnForm(bool negative, bool scale100, double? min, double? max, bool signAuto) =>
            new TelemetrySourceDefinition(Wheels.Select(w => TelemetryExpression.Build(w.Property, negative, scale100)),
                ScriptType.NCalc, min, max, rangeAuto: false, signAuto: signAuto);

        /// <summary>A detected source over four properties.</summary>
        public static TelemetrySourceDefinition Detected(IEnumerable<string> properties, bool negative, bool scale100) =>
            new TelemetrySourceDefinition(properties.Select(p => TelemetryExpression.Build(p, negative, scale100)),
                ScriptType.NCalc, 0.0, scale100 ? 100.0 : 1.0, rangeAuto: true);

        public static string ScriptName(ScriptType script) =>
            script == ScriptType.NCalc ? "ncalc" : script == ScriptType.JavaScript ? "javascript" : "property";

        /// <summary>A missing type is a property.</summary>
        public static bool TryParseScript(string text, out ScriptType script)
        {
            switch ((text ?? "property").Trim().ToLowerInvariant())
            {
                case "property": script = ScriptType.Plain; return true;
                case "javascript": script = ScriptType.JavaScript; return true;
                case "ncalc": script = ScriptType.NCalc; return true;
                default: script = ScriptType.Plain; return false;
            }
        }

        private static string Number(double? v) => v?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;
        private static bool Has(string text, string part) => text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal readonly struct WheelExpression
    {
        public WheelExpression(string property, bool negative, bool scale100)
        {
            Property = property;
            Negative = negative;
            Scale100 = scale100;
        }

        public string Property { get; }
        public bool Negative { get; }
        public bool Scale100 { get; }
    }
}
