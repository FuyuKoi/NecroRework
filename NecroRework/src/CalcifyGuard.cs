using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

using NecroRework.Settings;
namespace NecroRework;

/// <summary>
/// 钙化（重做）追加的「奥斯提每次攻击后给你格挡」。
/// 原版 CalcifyPower 只做伤害加成，改不了它的方法体，
/// 所以在 Hook.AfterAttack 上挂一拍：奥斯提替本玩家打了几段，就起几份格挡。
/// </summary>
internal static class CalcifyGuard
{
    /// <summary>每个玩家当前每段攻击的格挡量（随钙化层数累加，每场战斗独立）。</summary>
    private static readonly ConditionalWeakTable<Creature, StrongBox<decimal>> Blocks = new();

    /// <summary>每个玩家「每消耗一张牌召唤几张」（同样随钙化层数累加）。</summary>
    private static readonly ConditionalWeakTable<Creature, StrongBox<decimal>> Summons = new();

    /// <summary>Cards played this combat (the icon counter shows this).</summary>
    private static readonly ConditionalWeakTable<Creature, StrongBox<int>> Plays = new();

    public static void Add(Creature player, decimal block)
    {
        if (player == null || block <= 0m) return;

        var box = Blocks.GetOrCreateValue(player);
        box.Value += block;
    }

    public static void AddSummon(Creature player, decimal amount)
    {
        if (player == null || amount <= 0m) return;

        var box = Summons.GetOrCreateValue(player);
        box.Value += amount;
    }

    /// <summary>当前每段攻击的格挡量（没记过就是 0）。</summary>
    public static decimal BlockOf(Creature? creature)
    {
        return creature != null && Blocks.TryGetValue(creature, out StrongBox<decimal>? box) ? box.Value : 0m;
    }

    /// <summary>当前「每消耗一张牌召唤几张」（没记过就是 0）。</summary>
    public static decimal SummonOf(Creature? creature)
    {
        return creature != null && Summons.TryGetValue(creature, out StrongBox<decimal>? box) ? box.Value : 0m;
    }

    /// <summary>Called right before the power is applied, so the icon already shows the new count.</summary>
    public static void CountPlay(Creature? creature)
    {
        if (creature == null) return;
        Plays.GetOrCreateValue(creature).Value += 1;
    }

    /// <summary>How many Calcify cards were played this combat (0 when never played).</summary>
    public static int PlayCountOf(Creature? creature)
    {
        return creature != null && Plays.TryGetValue(creature, out StrongBox<int>? box) ? box.Value : 0;
    }

    /// <summary>
    /// 钙化：玩家每消耗一张牌就召唤一份。由 PassiveExhaustLog.Record 调用
    /// （那是「牌真的进消耗堆」的唯一公共口子，虚无自燃也走它）。
    /// </summary>
    internal static void SummonOnExhaust(CardModel card)
    {
        try
        {
            if (card?.Owner is not { } player) return;
            Creature? creature = player.Creature;
            if (creature == null || !creature.IsAlive) return;
            if (!creature.HasPower<CalcifyPower>()) return;
            if (!Summons.TryGetValue(creature, out StrongBox<decimal>? box) || box.Value <= 0m) return;

            _ = SummonAsync(player, box.Value, creature.GetPower<CalcifyPower>());
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 钙化召唤失败（忽略）: {e.Message}");
        }
    }

    private static async Task SummonAsync(Player player, decimal amount, CalcifyPower? source)
    {
        try
        {
            await OstyCmd.Summon(new ThrowingPlayerChoiceContext(), player, amount, source);
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 钙化召唤异常（忽略）: {e.Message}");
        }
    }

    public static void Install(Harmony harmony)
    {
        var target = AccessTools.Method(typeof(Hook), "AfterAttack",
            [typeof(ICombatState), typeof(PlayerChoiceContext), typeof(AttackCommand)]);
        if (target == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 Hook.AfterAttack，钙化格挡不会生效");
            return;
        }

        harmony.Patch(target, postfix: new HarmonyMethod(typeof(CalcifyGuard), nameof(AfterAttackPostfix)));

        // 每场战斗重新累积：ConditionalWeakTable 里的旧值不清会跨战斗残留。
        var combatStart = AccessTools.Method(typeof(Hook), "BeforeCombatStart");
        if (combatStart != null)
        {
            harmony.Patch(combatStart, postfix: new HarmonyMethod(typeof(CalcifyGuard), nameof(BeforeCombatStartPostfix)));
        }
    }

    private static void BeforeCombatStartPostfix()
    {
        Blocks.Clear();
        Summons.Clear();
        Plays.Clear();
    }

    private static void AfterAttackPostfix(AttackCommand command)
    {
        if (!NecroSettings.CardReworks) return;

        // Harmony 不会 await 返回值，这里自己起一个任务，异常自己吃掉
        _ = GrantAsync(command);
    }

    private static async Task GrantAsync(AttackCommand command)
    {
        try
        {
            if (command?.Attacker is not { Monster: Osty } osty) return;

            var owner = osty.PetOwner?.Creature;
            if (owner is not { IsAlive: true }) return;
            if (!owner.HasPower<CalcifyPower>()) return;
            if (!Blocks.TryGetValue(owner, out var box) || box.Value <= 0m) return;

            int hits = command.Results?.Count() ?? 0;
            if (hits <= 0) return;

            // 「打一段叠一次」：多段攻击要一段一段地起格挡，而不是一次性把总量加上去。
            for (int i = 0; i < hits; i++)
            {
                await CreatureCmd.GainBlock(owner, box.Value, ValueProp.Unpowered, null);
            }

            Main.Log.Info($"[{Main.ModId}] 钙化：{hits} 段攻击，每段 {box.Value} 点格挡，合计 {box.Value * hits} 点");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 钙化格挡结算异常: {e}");
        }
    }
}
