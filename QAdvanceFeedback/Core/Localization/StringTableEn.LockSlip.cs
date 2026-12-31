using System.Collections.Generic;

namespace QAdvanceFeedback.Core.Localization
{
    public static partial class StringTableEn
    {
        private static void AddLockSlip(Dictionary<string, string> d)
        {
            d["Source.RawTelemetry.SimHubSlip"] = "Using the wheel slip data SimHub provides for this game as the source data.";
            d["Source.Telemetry.Active"] = "Using this game's telemetry as the source data.";
            d["Source.Telemetry.BorrowsSlip"] = "This game reports no wheel lock. Borrowing its telemetry (Slip) as the source data.";
            d["Source.Telemetry.Range"] = "Source value range";
            d["Source.Telemetry.Range.Tip"] = "The lowest and highest value of this game's telemetry; the plugin projects it to 0-100. Detected automatically and saved for this game. Clear both boxes and Apply to detect it again.";
            d["Source.Telemetry.Range.Invalid"] = "Enter two numbers, the first below the second (use a point for decimals), or clear both to detect the range. The range was not saved.";
            d["Source.Telemetry.Range.NotSaved"] = "The range could not be saved to QAdvanceFeedback.SlipAngleSource.json. See the health list on the General tab.";
        }
    }
}
