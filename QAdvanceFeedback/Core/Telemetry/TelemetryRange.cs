using System;

namespace QAdvanceFeedback.Core.Telemetry
{
    /// <summary>
    /// The value range of a Lock / Slip telemetry source (docs\telemetry-fallback-design.md section 4), projected to
    /// 0-100: the end nearer 0 is no lock / slip, the other end is full. A range across 0 reads the magnitude, full at
    /// its larger end.
    /// </summary>
    public readonly struct TelemetryRange : IEquatable<TelemetryRange>
    {
        public TelemetryRange(double min, double max)
        {
            Min = min;
            Max = max;
        }

        public double Min { get; }
        public double Max { get; }

        public bool IsUsable => ClampMath.IsFinite(Min) && ClampMath.IsFinite(Max) && Min < Max;

        public double ToPercent(double value)
        {
            if (!IsUsable || !ClampMath.IsFinite(value)) return 0.0;
            if (Min < 0.0 && Max > 0.0) return ClampMath.To0100(Math.Abs(value) / Math.Max(-Min, Max) * 100.0);
            double none = Min >= 0.0 ? Min : Max;
            double full = Min >= 0.0 ? Max : Min;
            return ClampMath.To0100((value - none) / (full - none) * 100.0);
        }

        public bool Equals(TelemetryRange other) => Min.Equals(other.Min) && Max.Equals(other.Max);
        public override bool Equals(object obj) => obj is TelemetryRange r && Equals(r);
        public override int GetHashCode() => Min.GetHashCode() * 397 ^ Max.GetHashCode();
    }
}
