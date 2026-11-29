using System;

namespace QAdvanceFeedback.Core.RawCalculator
{
    /// <summary>
    /// WHETHER A GAME REALLY REPORTS WHEEL SPEED / RPS (owner, 2026-11-29) - the "isFallback" switch of the Raw
    /// Telemetry source types.
    /// <para/>
    /// SimHub's capability flag alone is not proof: a game can set it and still send zeros (an FH6 capture showed its
    /// wheel arrays at zero for a whole session), which would turn the status line white and read 0 instead of the
    /// fallback. So the game is CONFIRMED only by evidence: <see cref="RequiredSeconds"/> of driving at
    /// <see cref="MinSpeedKmh"/> or more with at least <see cref="MinWheels"/> wheels whose speed ratio to the car is
    /// believable (<see cref="MinRatio"/> - <see cref="MaxRatio"/>: a zero, a wrong unit or garbage never is). The
    /// seconds need not be continuous. Until then the game is on the fallback.
    /// <para/>
    /// ONE WAY ONLY: once confirmed, a game stays confirmed (the plugin saves the answer per game); a later frame without
    /// data - the pits, a menu, a replay - never sends it back to the fallback.
    /// </summary>
    public sealed class RatioSupportEvidence
    {
        /// <summary>Only frames at or above this speed count (a slow wheel's ratio is noise).</summary>
        public const double MinSpeedKmh = 20.0;

        /// <summary>Seconds of believable frames needed (cumulative).</summary>
        public const double RequiredSeconds = 3.0;

        /// <summary>Wheels that must agree in one frame.</summary>
        public const int MinWheels = 2;

        /// <summary>A believable wheel / car speed ratio: a rolling wheel is close to 1.</summary>
        public const double MinRatio = 0.7, MaxRatio = 1.3;

        /// <summary>The longest frame counted - a stall or a pause never counts as seconds of driving.</summary>
        public const double MaxFrameSeconds = 0.25;

        private string _gameId;
        private double _seconds;

        /// <summary>Whether the current game is confirmed (this session).</summary>
        public bool Confirmed { get; private set; }

        /// <summary>Seconds of evidence gathered for the current game (for tests and diagnostics).</summary>
        public double Seconds => _seconds;

        /// <summary>Whether one wheel's ratio is believable at this speed.</summary>
        public static bool Believable(double? ratio, double speedKmh) =>
            ratio.HasValue && !double.IsNaN(ratio.Value) && !double.IsInfinity(ratio.Value)
            && speedKmh >= MinSpeedKmh && ratio.Value >= MinRatio && ratio.Value <= MaxRatio;

        /// <summary>
        /// One frame: <paramref name="believableWheels"/> wheels with a believable ratio. A different game starts again.
        /// Returns <see cref="Confirmed"/>.
        /// </summary>
        public bool Observe(string gameId, int believableWheels, double dtSeconds)
        {
            gameId = gameId ?? string.Empty;
            if (!string.Equals(gameId, _gameId, StringComparison.Ordinal))
            {
                _gameId = gameId;
                _seconds = 0.0;
                Confirmed = false;
            }
            if (Confirmed) return true;
            if (believableWheels >= MinWheels && dtSeconds > 0.0 && !double.IsNaN(dtSeconds) && !double.IsInfinity(dtSeconds))
            {
                _seconds += Math.Min(dtSeconds, MaxFrameSeconds);
                if (_seconds >= RequiredSeconds) Confirmed = true;
            }
            return Confirmed;
        }
    }
}
