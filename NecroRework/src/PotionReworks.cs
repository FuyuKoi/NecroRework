using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models.Potions;

namespace NecroRework;

/// <summary>
/// 药水数值重做。
/// <para>
/// 目前只有「骨头酿」（<see cref="BoneBrew"/>）：召唤 15 → 25。
/// </para>
/// <para>
/// 原版把数值写在 <c>CanonicalVars</c> 的 <c>SummonVar(15m)</c> 里，
/// 而描述文本 <c>BONE_BREW.description</c> 是 <c>[gold]召唤[/gold][blue]{Summon}[/blue]。</c>，
/// 所以改这个变量就够了——卡面和悬停词条会自动跟着变成 25。
/// </para>
/// </summary>
internal static class PotionReworks
{
    /// <summary>骨头酿的召唤量。</summary>
    private const decimal BoneBrewSummon = 25m;

    internal static void Install(Harmony harmony)
    {
        var varsGetter = AccessTools.PropertyGetter(typeof(BoneBrew), "CanonicalVars");
        if (varsGetter == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 BoneBrew.CanonicalVars，骨头酿数值未改");
            return;
        }

        harmony.Patch(varsGetter, postfix: new HarmonyMethod(typeof(PotionReworks), nameof(BoneBrewVarsPostfix)));
        Main.Log.Info($"[{Main.ModId}] 骨头酿：召唤 15 → {BoneBrewSummon}");
    }

    /// <summary>把骨头酿的召唤量整表替换成 25。</summary>
    private static void BoneBrewVarsPostfix(ref IEnumerable<DynamicVar> __result)
    {
        __result = new DynamicVar[1] { (DynamicVar)new SummonVar(BoneBrewSummon) };
    }
}
