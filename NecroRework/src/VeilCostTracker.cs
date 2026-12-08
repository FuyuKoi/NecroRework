using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using NecroRework.Cards;
using NecroRework.Settings;

namespace NecroRework;

/// <summary>
/// 刺破帷幕（<see cref="VeilpiercerPower"/>）：只要身上还有至少一层，手里的虚无牌耗能就是 0。
///
/// 对「升华」来说，这也是**一次耗能变化**：
///   - 获得的那一下（0 → 有），升华从付费变成 0 费；
///   - 最后那一层掉光（有 → 0），升华从 0 费变回付费。
/// 但牌在抽牌堆 / 弃牌堆里时，引擎其实不会去改它的耗能（刺破帷幕只作用于手牌和出牌区），
/// 玩家看不到「变化」，我们也就记不到账。按用户的口径，这两下都应当各记 1 步：
/// 「无论在何处」都要立刻加一次伤害累积。
///
/// 只处理「有 ↔ 无」的翻转；层数 3 → 2 这种不改变任何费用，不记。
/// </summary>
internal static class VeilCostTracker
{
    private static readonly PileType[] Piles =
    [
        PileType.Draw, PileType.Hand, PileType.Discard, PileType.Exhaust
    ];

    public static void Install(Harmony harmony)
    {
        MethodInfo? changed = AccessTools.Method(typeof(Hook), "AfterPowerAmountChanged");

        if (changed != null)
        {
            harmony.Patch(changed, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(VeilCostTracker), nameof(AmountPostfix))));
        }
        else
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 Hook.AfterPowerAmountChanged，刺破帷幕获得的这次升华记账不会生效");
        }

        // PowerCmd.Remove 不走 AfterPowerAmountChanged，最后一层被整层移除时要单独补一次。
        MethodInfo? remove = AccessTools.Method(typeof(PowerCmd), nameof(PowerCmd.Remove),
            [typeof(PowerModel)]);

        if (remove != null)
        {
            harmony.Patch(remove, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(VeilCostTracker), nameof(RemovePostfix))));
        }
        else
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 PowerCmd.Remove，刺破帷幕被移除时的升华记账不会生效");
        }

        Main.Log.Info($"[{Main.ModId}] 升华×刺破帷幕记账已挂载");
    }

    private static void AmountPostfix(PowerModel power, decimal amount)
    {
        if (!NecroSettings.CardReworks) return;

        try
        {
            if (power is not VeilpiercerPower) return;
            if (amount == 0m) return;

            Player? player = power.Owner?.Player;
            if (player == null) return;

            decimal after = power.Amount;
            decimal before = after - amount;

            bool wasActive = before > 0m;
            bool nowActive = after > 0m;

            // 只是层数增减（3 → 2）：费用没变，不算变化。
            if (wasActive == nowActive) return;

            Account(player, nowActive ? "获得" : "失去");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 刺破帷幕记账失败: {e.Message}");
        }
    }

    private static void RemovePostfix(PowerModel? power, ref Task __result)
    {
        if (!NecroSettings.CardReworks) return;

        try
        {
            if (power is not VeilpiercerPower veil) return;
            if (veil.Amount <= 0m) return;

            Player? player = veil.Owner?.Player;
            if (player == null) return;

            __result = Chain(__result, player);
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 刺破帷幕移除记账失败: {e.Message}");
        }
    }

    private static async Task Chain(Task original, Player player)
    {
        await original;
        Account(player, "被移除");
    }

    private static void Account(Player player, string reason)
    {
        try
        {
            int count = 0;
            int total = 0;
            int skipped = 0;

            foreach (PileType pile in Piles)
            {
                CardPile? cardPile = pile.GetPile(player);
                if (cardPile == null) continue;

                foreach (CardModel card in cardPile.Cards)
                {
                    if (card is not Sublimation sublimation) continue;

                    // 规则：本身（去掉刺破帷幕之后）就是 0 费的升华，不吃这次加伤。
                    int costWithoutVeil = sublimation.EnergyCost.GetWithModifiers(CostModifiers.Local);

                    if (costWithoutVeil <= 0)
                    {
                        skipped++;
                        continue;
                    }

                    Sublimation.AddCostSteps(sublimation, 1);
                    SublimationTracker.ResyncCost(sublimation);

                    count++;
                    total = Sublimation.CostStepsOf(sublimation);
                }
            }

            if (count > 0 || skipped > 0)
            {
                Main.Log.Info($"[{Main.ModId}] 升华：刺破帷幕{reason}，{count} 张升华各记 1 步（共 {total} 步），{skipped} 张因为本来就是 0 费被跳过");
            }
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 刺破帷幕记账失败: {e.Message}");
        }
    }
}
