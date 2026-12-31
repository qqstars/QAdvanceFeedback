using System;
using System.Text.RegularExpressions;

namespace QAdvanceFeedback.Core.Telemetry
{
    /// <summary>
    /// The one NCalc form the plugin writes for a detected source: <c>Min(S, Max(0.0, sign * [property]))</c>, S 1.0 or
    /// 100.0, sign 1.0 or -1.0. Recognising it exactly lets the plugin compute it itself every frame (the same result
    /// without SimHub's expression engine) and tells a detected source from one the driver edited.
    /// </summary>
    public static class TelemetryExpression
    {
        private static readonly Regex Form = new Regex(
            @"^Min\((1|100)\.0, Max\(0\.0, (-?)1\.0 \* \[([^\[\]]+)\]\)\)$", RegexOptions.CultureInvariant);

        public static string Build(string property, bool negative, bool scale100) =>
            "Min(" + (scale100 ? "100.0" : "1.0") + ", Max(0.0, " + (negative ? "-1.0" : "1.0") + " * [" + property + "]))";

        public static bool TryParse(string text, out string property, out bool negative, out bool scale100)
        {
            Match m = Form.Match(text ?? string.Empty);
            property = m.Success ? m.Groups[3].Value : null;
            negative = m.Success && m.Groups[2].Length > 0;
            scale100 = m.Success && m.Groups[1].Value == "100";
            return m.Success;
        }

        /// <summary>What the expression gives for a property value.</summary>
        public static double Evaluate(double value, bool negative, bool scale100) =>
            Math.Min(scale100 ? 100.0 : 1.0, Math.Max(0.0, negative ? -value : value));
    }
}
