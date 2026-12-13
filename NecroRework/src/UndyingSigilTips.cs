using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;

namespace NecroRework;

/// <summary>
/// 不死符文的侧栏说明：遗物说明里出现了「灾厄」和「消亡」，两者都该有词条解释。
/// UndyingSigil 是原版遗物，没法覆写 ExtraHoverTips，
/// 所以拦 RelicModel.HoverTips 的 getter，只对本遗物追加两条。
/// </summary>
internal static class UndyingSigilTips
{
    internal static void Install(Harmony harmony)
    {
        try
        {
            MethodInfo? getter = AccessTools.PropertyGetter(typeof(RelicModel), "HoverTips");
            if (getter == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 不死符文：没找到 RelicModel.HoverTips，侧栏不加说明");
                return;
            }

            harmony.Patch(getter, postfix: new HarmonyMethod(typeof(UndyingSigilTips), nameof(HoverTipsPostfix)));
            Main.Log.Info($"[{Main.ModId}] 不死符文：侧栏补「灾厄」「消亡」");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 不死符文：侧栏注入失败（忽略）：{e.Message}");
        }
    }

    private static void HoverTipsPostfix(RelicModel __instance, ref IEnumerable<IHoverTip> __result)
    {
        if (__instance is not UndyingSigil) return;

        try
        {
            List<IHoverTip> tips = (__result ?? Enumerable.Empty<IHoverTip>()).ToList();
            tips.Add(HoverTipFactory.FromPower<DoomPower>());
            tips.Add(HoverTipFactory.FromPower<DemisePower>());
            __result = tips;
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 不死符文：侧栏注入失败（忽略）：{e.Message}");
        }
    }
}
