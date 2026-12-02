using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization;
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
    private const decimal FallbackBlock = 4m;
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

        LocString loc = new("powers", "CALCIFY_POWER.description");
        loc.Add("Amount", power.Amount);
        loc.Add("Block", block > 0m ? block : FallbackBlock);
        loc.Add("Summon", summon > 0m ? summon : FallbackSummon);
        __result = loc;
        return false;
    }
}
