using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NecroRework;

/// <summary>
/// 宠物（奥斯提）身上的「临时力量」回合结束不扣回的修复。
///
/// 原版 <c>TemporaryStrengthPower.AfterSideTurnEnd</c>（肌肉药水 / 屈肌药水一类）判断的是
/// <c>participants.Contains(Owner)</c>，而引擎在玩家回合结束时只把**玩家自己**的 Creature
/// 传给钩子（同 <see cref="PetRitualFix"/> 里记的那行 CombatManager.cs:1498），宠物不在名单里，
/// 于是挂在奥斯提身上的临时力量永远不衰减 —— 玩家自己用了会正常扣，喂给奥斯提就不扣。
///
/// 这里只补「能力确实挂在宠物身上、且原版名单里没有它」的情况：
/// 按原版同样的三步执行（Flash → 移除这个临时力量 → 扣掉等量力量），
/// 其余场景一律 return true 放行，不会重复结算。
/// </summary>
internal static class TempStrengthPetFix
{
    public static void Install(Harmony harmony)
    {
        MethodInfo? target = AccessTools.Method(typeof(TemporaryStrengthPower), "AfterSideTurnEnd");
        if (target is null)
        {
            Main.Log.Warn($"[{Main.ModId}] 宠物临时力量：找不到 TemporaryStrengthPower.AfterSideTurnEnd，跳过");
            return;
        }

        harmony.Patch(target, prefix: new HarmonyMethod(
            AccessTools.Method(typeof(TempStrengthPetFix), nameof(AfterSideTurnEndPrefix))));

        Main.Log.Info($"[{Main.ModId}] 宠物临时力量：已挂载（奥斯提身上的临时力量会在回合结束时扣回）");
    }

    private static bool AfterSideTurnEndPrefix(
        TemporaryStrengthPower __instance,
        PlayerChoiceContext choiceContext,
        CombatSide side,
        IEnumerable<Creature> participants,
        ref Task __result)
    {
        try
        {
            Creature? owner = __instance.Owner;
            if (owner is null || !owner.IsPet) return true;
            if (owner.Side != side) return true;
            if (participants.Contains(owner)) return true;   // 原版名单里有它 → 交给原版

            __result = RevertAsync(__instance, choiceContext);
            return false;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 宠物临时力量：判断失败，交回原版：{e.Message}");
            return true;
        }
    }

    private static async Task RevertAsync(TemporaryStrengthPower power, PlayerChoiceContext choiceContext)
    {
        Creature owner = power.Owner;
        decimal amount = power.Amount;

        // 正负号：TemporaryStrengthPower.Type 在正向时返回 Buff，反向（临时力量下降）返回 Debuff
        decimal sign = power.Type == PowerType.Buff ? 1m : -1m;

        await PowerCmd.Remove(power);
        await PowerCmd.Apply<StrengthPower>(choiceContext, owner, -sign * amount, owner, null);

        Main.Log.Info($"[{Main.ModId}] 宠物临时力量：{owner.Name} 回合结束扣回 {-sign * amount} 点力量");
    }
}
