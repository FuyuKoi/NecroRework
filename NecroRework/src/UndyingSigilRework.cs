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
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework;

/// <summary>
/// 不死符文重做（商店遗物，原版 <c>UndyingSigil</c>）。
///
/// 原效果：你被「灾厄已叠满生命值」的敌人攻击时，该次攻击伤害 ×0.5。
/// 新效果：受到敌人的攻击后，你失去「伤害值一半（向下取整）」的灾厄，
/// 然后所有敌人获得等量的「消亡」（<c>DemisePower</c>，在它们各自的回合结束时掉血，
/// 因此会照常触发血肉戏法）。
///
/// 实现方式：
/// ① 把原版 <c>ModifyDamageMultiplicative</c> 拦成 1（旧效果彻底关掉）；
/// ② 在 <c>CreatureCmd.Damage</c> 的公共出口上挂 postfix，等这次伤害结算完，
///    按 <c>DamageResult.UnblockedDamage</c>（真正掉的血）算一半，扣自己的灾厄、给全体敌人消亡。
/// </summary>
internal static class UndyingSigilRework
{
    internal static void Install(Harmony harmony)
    {
        try
        {
            MethodInfo? multiply = AccessTools.Method(typeof(UndyingSigil), "ModifyDamageMultiplicative");
            if (multiply == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 不死符文：没找到 ModifyDamageMultiplicative，旧效果可能还在");
            }
            else
            {
                harmony.Patch(multiply, prefix: new HarmonyMethod(
                    typeof(UndyingSigilRework), nameof(DisableOldEffectPrefix)));
            }

            MethodInfo? damage = AccessTools.Method(typeof(CreatureCmd), "Damage",
            [
                typeof(PlayerChoiceContext),
                typeof(IEnumerable<Creature>),
                typeof(decimal),
                typeof(ValueProp),
                typeof(Creature),
                typeof(CardModel),
                typeof(CardPlay)
            ]);

            if (damage == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 不死符文：没找到 CreatureCmd.Damage(多目标) ，新效果不生效");
                return;
            }

            harmony.Patch(damage, postfix: new HarmonyMethod(
                typeof(UndyingSigilRework), nameof(DamagePostfix)));

            Main.Log.Info($"[{Main.ModId}] 不死符文：已改为「受攻击后按伤害一半扣灾厄 → 全体敌人获消亡」");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 不死符文：安装失败（忽略）：{e.Message}");
        }
    }

    /// <summary>旧效果：受灾厄叠满敌人的攻击时减伤 50% —— 直接废掉。</summary>
    private static bool DisableOldEffectPrefix(ref decimal __result)
    {
        __result = 1m;
        return false;
    }

    private static void DamagePostfix(PlayerChoiceContext choiceContext, ValueProp props, Creature? dealer,
        ref Task<IEnumerable<DamageResult>> __result)
    {
        __result = Chain(__result, choiceContext, props, dealer);
    }

    private static async Task<IEnumerable<DamageResult>> Chain(Task<IEnumerable<DamageResult>> original,
        PlayerChoiceContext choiceContext, ValueProp props, Creature? dealer)
    {
        IEnumerable<DamageResult> results = await original;

        List<DamageResult> list = results as List<DamageResult> ?? results?.ToList() ?? new List<DamageResult>();

        try
        {
            if (props.IsPoweredAttack() && dealer != null && dealer.Side != CombatSide.Player)
            {
                await Apply(list, choiceContext, dealer);
            }
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 不死符文：结算失败（忽略）：{e.Message}");
        }

        return list;
    }

    private static async Task Apply(List<DamageResult> results, PlayerChoiceContext choiceContext, Creature dealer)
    {
        foreach (DamageResult result in results)
        {
            Creature target = result.Receiver;
            if (target == null || target.Side != CombatSide.Player) continue;

            Player? player = target.Player;
            if (player == null) continue;
            if (!player.Relics.Any(r => r is UndyingSigil)) continue;

            int lost = result.UnblockedDamage;
            int half = lost / 2;             // 向下取整
            if (half <= 0) continue;

            int have = target.GetPowerAmount<DoomPower>();
            int remove = Math.Min(half, have);
            if (remove <= 0) continue;

            PowerModel? doom = target.Powers.FirstOrDefault(p => p is DoomPower);
            if (doom == null) continue;

            await PowerCmd.ModifyAmount(choiceContext, doom, -remove, target, null, false);

            ICombatState? combat = target.CombatState;
            if (combat == null) continue;

            await PowerCmd.Apply<DemisePower>(choiceContext, combat.HittableEnemies, remove, target, null, false);

            Main.Log.Info($"[{Main.ModId}] 不死符文：受 {dealer.Name} 攻击掉 {lost} 血 → 失去 {remove} 层灾厄，全体敌人获得 {remove} 层消亡");
        }
    }
}
