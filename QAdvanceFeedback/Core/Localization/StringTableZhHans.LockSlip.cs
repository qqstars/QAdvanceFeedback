using System.Collections.Generic;

namespace QAdvanceFeedback.Core.Localization
{
    public static partial class StringTableZhHans
    {
        private static void AddLockSlip(Dictionary<string, string> d)
        {
            d["Source.RawTelemetry.SimHubSlip"] = "正在使用SimHub为此游戏提供的车轮打滑数据作为源数据。";
            d["Source.Telemetry.Active"] = "正在使用此游戏的遥测数据作为源数据。";
            d["Source.Telemetry.BorrowsSlip"] = "此游戏未提供抱死数据，正在借用遥测（Slip）作为源数据。";
            d["Source.Telemetry.Range"] = "源数据数值范围";
            d["Source.Telemetry.Range.Tip"] = "此游戏遥测数据的最小值和最大值，插件会按此范围换算为0-100。自动检测，并按游戏保存。清空两个框并应用，即可重新检测。";
            d["Source.Telemetry.Range.Invalid"] = "请输入两个数字，第一个须小于第二个（小数点用“.”）；或清空两个框以自动检测。范围未保存。";
            d["Source.Telemetry.Range.NotSaved"] = "无法将范围保存到QAdvanceFeedback.SlipAngleSource.json。请查看常规选项卡的健康列表。";
        }
    }
}
