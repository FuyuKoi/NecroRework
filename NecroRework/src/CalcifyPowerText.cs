using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NecroRework;

/// <summary>
/// 钙化（重做）buff 的侧栏说明。
/// 原版 CalcifyPower 的文本只讲「额外伤害」，我们额外加了「攻击后给格挡」和
/// 「每消耗一张牌召唤」，所以覆写说明文本，数字从 CalcifyGuard 的实时账本里取
/// （取不到时按未升级的 4 / 2 显示）。
///
/// 注意：CalcifyPower 自己**没有覆写** PowerModel.Description，
/// 所以必须打在基类 PowerModel 的 getter 上（打 typeof(CalcifyPower) 会被 Harmony 拒绝：
/// "You can only patch implemented methods/constructors. Patch the declared method virtual ... PowerModel::get_Description"），
/// 再在 prefix 里判断实例类型，其它能力照常返回 true。
/// </summary>
internal static class CalcifyPowerText
{
    private const decimal FallbackBlock = 3m;
    private const decimal FallbackSummon = 2m;

    public static void Install(Harmony harmony)
    {
        try
        {
            MethodInfo? getter = AccessTools.PropertyGetter(typeof(PowerModel), "Description");
            if (getter == null)
            {
                Main.Log.Warn("[NecroRework] 钙化说明：没找到 PowerModel.Description，跳过");
                return;
            }

            harmony.Patch(getter, prefix: new HarmonyMethod(typeof(CalcifyPowerText), nameof(DescriptionPrefix)));

            MethodInfo? hover = AccessTools.PropertyGetter(typeof(PowerModel), "HoverTips");
            if (hover != null)
            {
                harmony.Patch(hover, prefix: new HarmonyMethod(typeof(CalcifyPowerText), nameof(HoverTipsPrefix)));
            }
            Main.Log.Info("[NecroRework] 钙化说明：已改为重做后的文本");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[NecroRework] 钙化说明挂载失败：{e.Message}");
        }
    }

    private static bool DescriptionPrefix(PowerModel __instance, ref LocString __result)
    {
        if (__instance is not CalcifyPower power)
        {
            return true;
        }

        Creature? owner = power.Owner;
        decimal block = CalcifyGuard.BlockOf(owner);
        decimal summon = CalcifyGuard.SummonOf(owner);

        // 层数即「额外伤害」：原版 CalcifyPower 每层 +1 伤害，打出 1 张给 4 层 = +4 伤害。
        decimal damage = power.Amount;

        LocString loc = new("powers", "CALCIFY_POWER.description");
        loc.Add("Amount", power.Amount);
        loc.Add("Damage", damage);
        loc.Add("Block", block > 0m ? block : FallbackBlock * power.Amount);
        loc.Add("Summon", summon > 0m ? summon : FallbackSummon * power.Amount);
        __result = loc;
        return false;
    }

    private static bool HoverTipsPrefix(PowerModel __instance, ref IEnumerable<IHoverTip> __result)
    {
        if (__instance is not CalcifyPower power)
        {
            return true;
        }

        Creature? owner = power.Owner;
        decimal summon = CalcifyGuard.SummonOf(owner);

        __result = new List<IHoverTip>
        {
            power.DumbHoverTip,
            HoverTipFactory.Static(StaticHoverTip.Block),
            HoverTipFactory.FromKeyword(CardKeyword.Exhaust),
            HoverTipFactory.Static(StaticHoverTip.SummonDynamic, new DynamicVar[1] { new SummonVar(summon > 0m ? summon : FallbackSummon) })
        };
        return false;
    }
}
