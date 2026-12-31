namespace QAdvanceFeedback.Core.Telemetry
{
    /// <summary>This frame's telemetry values, 0-100 per wheel; null: that channel has none it can use.</summary>
    public sealed class TelemetryChannelInput
    {
        public Corners? Lock { get; set; }
        public Corners? Slip { get; set; }

        /// <summary>Lock borrows Slip and both read the same side: a braking wheel must not also count as spinning.</summary>
        public bool BrakeMutesSlip { get; set; }
    }
}
