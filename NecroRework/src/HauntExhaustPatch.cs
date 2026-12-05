using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework;

/// <summary>
/// 「纠缠」的触发口径改成**只看消耗**：
/// 原版 <see cref="HauntPower.AfterCardPlayed"/> 是「每当你打出一张灵魂时」结算，
/// 这里把原版那条路整个掐掉，改由 <c>Hook.AfterCardExhausted</c> 统一结算——
/// 打出灵魂时它自带「消耗」，一样会在那条路上算一次，所以观感是「打出也算一次」，
/// 但**不会**出现打出时算两次（原版一次 + 消耗一次）。
///
/// 两个坑（都踩过）：
/// 1. 消耗结算必须是 postfix：早先版本用 prefix 接管、再反射调用「原方法」把监听者跑一遍，
///    但反射拿到的还是同一个 MethodBase，Harmony 的 detour 会把它导回我们自己的 prefix →
///    无限递归 → StackOverflowException（进程直接消失、不留任何日志）。
/// 2. 掐掉原版那条路的 prefix 返回 false 时**必须**自己把 <c>__result</c> 设成
///    <c>Task.CompletedTask</c>；否则调用方 await 到 null Task → NullReferenceException
///    （表现就是「灵魂打不出去」，日志里 PlayCardAction ... completed with exception）。
/// </summary>
internal static class HauntExhaustPatch
{
    /// <summary>同一张灵魂只结算一次——防止同一次消耗被两条路径各算一遍。</summary>
    private static readonly HashSet<CardModel> Counted = new(ReferenceEqualityComparer.Instance);

    internal static void Install(Harmony harmony)
    {
        // ① 掐掉原版「打出一张灵魂就掉血」的那条路。
        MethodInfo? play = AccessTools.Method(typeof(HauntPower), "AfterCardPlayed",
            [typeof(PlayerChoiceContext), typeof(CardPlay)]);

        if (play == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 纠缠消耗结算：找不到 HauntPower.AfterCardPlayed，跳过（打出时可能仍按原版结算）");
        }
        else
        {
            harmony.Patch(play, prefix: new HarmonyMethod(typeof(HauntExhaustPatch), nameof(SkipPlayPrefix)));
        }

        // ② 所有伤害都在「牌真的被消耗」这一层结算。
        MethodInfo? exhaust = AccessTools.Method(typeof(Hook), "AfterCardExhausted",
            [typeof(ICombatState), typeof(PlayerChoiceContext), typeof(CardModel), typeof(bool)]);

        if (exhaust == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 纠缠消耗结算：找不到 Hook.AfterCardExhausted，跳过");
            return;
        }

        harmony.Patch(exhaust,
            postfix: new HarmonyMethod(typeof(HauntExhaustPatch), nameof(Postfix)) { priority = Priority.Last });

        Main.Log.Info($"[{Main.ModId}] 纠缠消耗结算：已挂载（只看消耗，打出灵魂按消耗算一次）");
    }

    /// <summary>
    /// 原版「打出灵魂就掉血」直接跳过，避免和消耗那条路重复结算。
    /// prefix 返回 false 时必须给出一个已完成的 Task，否则调用方 await 到 null 会 NRE。
    /// </summary>
    private static bool SkipPlayPrefix(ref Task __result)
    {
        __result = Task.CompletedTask;
        return false;
    }

    /// <summary>
    /// 原版那一串监听者（黑暗之拥、烧焦之灰之类）先照常跑完，再补我们这笔纠缠伤害。
    /// AfterCardExhausted 是 async 方法，postfix 拿到的只是未完成的 Task，所以要包一层。
    /// </summary>
    private static void Postfix(ICombatState combatState, PlayerChoiceContext choiceContext,
        CardModel card, bool causedByEthereal, ref Task __result)
    {
        __result = Chain(__result, combatState, choiceContext, card, causedByEthereal);
    }

    private static async Task Chain(Task original, ICombatState combatState,
        PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal)
    {
        await original;
        await DamageForExhaustedSoul(combatState, choiceContext, card, causedByEthereal);
    }

    private static async Task DamageForExhaustedSoul(ICombatState combatState,
        PlayerChoiceContext choiceContext, CardModel card, bool causedByEthereal)
    {
        try
        {
            if (card is not Soul) return;

            if (!Counted.Add(card))
            {
                Main.Log.Info($"[{Main.ModId}] 纠缠：{card.Id} 这张灵魂已经结算过，跳过重复的那一次");
                return;
            }

            Player? owner = card.Owner;
            if (owner?.Creature == null) return;

            HauntPower? haunt = owner.Creature.GetPower<HauntPower>();
            if (haunt == null || haunt.Amount <= 0) return;

            // HittableEnemies 永远是「玩家方的敌人」，所以敌人身上的纠缠要反过来打玩家，
            // 否则会出现「Boss 用自己的纠缠打自己」。
            IReadOnlyList<Creature> targets = owner.Creature.Side == CombatSide.Player
                ? combatState.HittableEnemies
                : combatState.PlayerCreatures.Where(c => c.IsHittable).ToList();
            if (targets.Count == 0) return;

            Creature victim = owner.RunState.Rng.CombatTargets.NextItem(targets);
            await CreatureCmd.Damage(choiceContext, new[] { victim }, haunt.Amount,
                ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);

            Main.Log.Info($"[{Main.ModId}] 纠缠：消耗灵魂 {card.Id}（自烧={causedByEthereal}），" +
                $"{victim.Name} 失去 {haunt.Amount} 点生命");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 纠缠消耗结算失败：{e.Message}");
        }
    }
}
