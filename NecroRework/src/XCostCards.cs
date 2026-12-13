using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;

namespace NecroRework;

/// <summary>
/// 让「根除」变成 X 费。
/// 原版卡的费用 X 标记是构造函数里通过 <c>CardModel.HasEnergyCostX</c> 传给
/// <c>CardEnergyCost</c> 的，改不了构造函数，就只能拦这个受保护虚拟属性的 getter。
/// 只对列在 <see cref="XCostTypes"/> 里的卡返回 true，其它卡完全不受影响。
/// </summary>
internal static class XCostCards
{
    // 剥夺 2026-12-12 已改回普通 1 费，目前没有卡需要 X 费；留空备查。
    private static readonly HashSet<Type> XCostTypes = new();

    internal static void Install(Harmony harmony)
    {
        if (XCostTypes.Count == 0) return;

        MethodInfo? getter = AccessTools.PropertyGetter(typeof(CardModel), "HasEnergyCostX");

        if (getter == null)
        {
            Main.Log.Warn($"[{Main.ModId}] X 费：没找到 CardModel.HasEnergyCostX，根除仍是普通费用");
            return;
        }

        harmony.Patch(getter, postfix: new HarmonyMethod(typeof(XCostCards), nameof(Postfix)));
        Main.Log.Info($"[{Main.ModId}] X 费：已接管 {string.Join("/", XCostTypes)}");
    }

    private static void Postfix(CardModel __instance, ref bool __result)
    {
        if (__instance != null && XCostTypes.Contains(__instance.GetType())) __result = true;
    }
}
