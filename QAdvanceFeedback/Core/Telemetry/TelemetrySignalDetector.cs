using System;

namespace QAdvanceFeedback.Core.Telemetry
{
    /// <summary>
    /// Finds the scale (0-1 or 0-100) and the lock / spin side of one raw per-wheel signal while driving
    /// (docs\telemetry-fallback-design.md section 4). A slip ratio built from wheel speed / car speed ends at 1 on the
    /// lock side but goes over 1 when a wheel spins, so -1..1, -N..1, -1..N and 0..N are all ratios. Every verdict needs
    /// accumulated driving time, never one frame.
    /// </summary>
    public sealed class TelemetrySignalDetector
    {
        public const double MovingSpeedKmh = 5.0;
        /// <summary>Seconds a value must be seen before it counts (non-zero, negative, over the scale).</summary>
        public const double EvidenceSeconds = 0.5;

        /// <summary>Over this a ratio is not believable. Only at <see cref="ScaleSpeedKmh"/> or more: at launch the car
        /// is slow and wheel speed / car speed is large.</summary>
        public const double RatioLimit = 5.0;
        public const double ScaleSpeedKmh = 30.0;

        /// <summary>A lock side that peaks here is a ratio's full lock (1), so the signal is not 0-100.</summary>
        public const double FullLockMin = 0.5, FullLockMax = 1.05;

        /// <summary>A value of this share of the scale has a sign that means something.</summary>
        public const double SignShare = 0.05;

        public const double BrakePercent = 10.0, BrakeMaxThrottlePercent = 10.0;
        public const double ThrottlePercent = 30.0, ThrottleMaxBrakePercent = 2.0;
        public const double PedalVoteSeconds = 1.0, PedalAgreement = 0.8;

        public const double ConcludeSeconds = 30.0, ConcludePedalSeconds = 2.0;

        /// <summary>The longest frame counted - a stall is not driving time.</summary>
        public const double MaxFrameSeconds = 0.25;

        private readonly bool _isLockSignal;
        private double _moving, _braking, _throttle;
        private double _nonZero, _overLimit;
        private double _negative1, _negative100;           // seconds clearly negative, on each scale
        private double _over1Positive, _over1Negative;
        private double _peakPositive, _peakNegative;
        private double _brakePositive, _brakeNegative, _throttlePositive, _throttleNegative;

        public TelemetrySignalDetector(bool isLockSignal) => _isLockSignal = isLockSignal;

        /// <summary>The signal has been non-zero long enough to be real.</summary>
        public bool HasSignal => _nonZero >= EvidenceSeconds;

        public bool Scale100 => _overLimit >= EvidenceSeconds && !LockSideEndsAt1;

        public bool HasNegative => (Scale100 ? _negative100 : _negative1) >= EvidenceSeconds;

        /// <summary>The lock side is known from the pedals or from which side goes over 1.</summary>
        public bool SignDecided => !HasNegative || LockNegativeVerdict().HasValue;

        /// <summary>Lock reads the negative values. Undecided: negative is lock (the usual slip ratio).</summary>
        public bool LockIsNegative => HasNegative && (LockNegativeVerdict() ?? true);

        /// <summary>Slip reads the negative values: the other side of <see cref="LockIsNegative"/>.</summary>
        public bool SlipIsNegative => HasNegative && !LockIsNegative;

        /// <summary>The side the values take under braking / on the throttle; null while unclear.</summary>
        public bool? BrakingIsNegative => Majority(_brakeNegative, _brakePositive);
        public bool? ThrottleIsNegative => Majority(_throttleNegative, _throttlePositive);

        /// <summary>Enough driving was seen to write the result to the file.</summary>
        public bool Concluded => HasSignal && _moving >= ConcludeSeconds && _braking >= ConcludePedalSeconds
            && _throttle >= ConcludePedalSeconds && SignDecided;

        private bool LockSideEndsAt1
        {
            get
            {
                if (_isLockSignal || _negative1 < EvidenceSeconds) return false;
                bool? lockNegative = PedalVerdict();
                if (!lockNegative.HasValue) return false;
                // By time, not by the peak: one bad frame must not make a ratio 0-100.
                double peak = lockNegative.Value ? _peakNegative : _peakPositive;
                double over = lockNegative.Value ? _over1Negative : _over1Positive;
                return peak >= FullLockMin && over < EvidenceSeconds;
            }
        }

        private bool? LockNegativeVerdict()
        {
            bool? pedals = PedalVerdict();
            if (pedals.HasValue || _isLockSignal || Scale100) return pedals;
            bool positiveOver = _over1Positive >= EvidenceSeconds, negativeOver = _over1Negative >= EvidenceSeconds;
            if (positiveOver && _over1Negative <= 0.0) return true;
            if (negativeOver && _over1Positive <= 0.0) return false;
            return null;
        }

        private bool? PedalVerdict()
        {
            bool? braking = BrakingIsNegative;
            if (braking.HasValue || _isLockSignal) return braking;
            bool? spinning = ThrottleIsNegative;
            return spinning.HasValue ? !spinning.Value : (bool?)null;
        }

        /// <summary>True = negative, false = positive, null = not enough or not clear.</summary>
        private static bool? Majority(double negative, double positive)
        {
            double total = negative + positive;
            if (total < PedalVoteSeconds) return null;
            if (negative >= PedalAgreement * total) return true;
            if (positive >= PedalAgreement * total) return false;
            return null;
        }

        public void Observe(Corners v, double? brake, double? throttle, double speedKmh, double? previousSpeedKmh, double dt)
        {
            if (!(speedKmh > MovingSpeedKmh) || !(dt > 0.0)) return;
            double seconds = Math.Min(dt, MaxFrameSeconds);

            double largest = 0.0;
            for (int i = 0; i < 4; i++)
            {
                if (!ClampMath.IsFinite(v[i])) return;
                if (Math.Abs(v[i]) > Math.Abs(largest)) largest = v[i];
            }
            double size = Math.Abs(largest);

            _moving += seconds;
            bool braking = brake >= BrakePercent && !(throttle >= BrakeMaxThrottlePercent);
            bool onThrottle = throttle >= ThrottlePercent && !(brake >= ThrottleMaxBrakePercent);
            if (braking) _braking += seconds;
            if (onThrottle) _throttle += seconds;

            if (size > 0.0) _nonZero += seconds;
            if (size > RatioLimit && speedKmh >= ScaleSpeedKmh) _overLimit += seconds;
            if (largest < -SignShare) _negative1 += seconds;
            if (largest < -SignShare * 100.0) _negative100 += seconds;
            if (largest > FullLockMax) _over1Positive += seconds;
            if (largest < -FullLockMax) _over1Negative += seconds;
            if (largest > _peakPositive) _peakPositive = largest;
            if (-largest > _peakNegative) _peakNegative = -largest;

            if (size <= SignShare * (Scale100 ? 100.0 : 1.0)) return;
            if (braking && previousSpeedKmh > speedKmh)
            {
                if (largest < 0.0) _brakeNegative += seconds; else _brakePositive += seconds;
            }
            else if (onThrottle)
            {
                if (largest < 0.0) _throttleNegative += seconds; else _throttlePositive += seconds;
            }
        }

        public void Reset()
        {
            _moving = _braking = _throttle = _nonZero = _overLimit = _negative1 = _negative100 = 0.0;
            _over1Positive = _over1Negative = _peakPositive = _peakNegative = 0.0;
            _brakePositive = _brakeNegative = _throttlePositive = _throttleNegative = 0.0;
        }
    }
}
