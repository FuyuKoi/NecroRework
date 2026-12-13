using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;
using NecroRework.Powers;

namespace NecroRework;

/// <summary>
/// 奥斯提吸收伤害的兜底结算。
///
/// 引擎在「把伤害转移给奥斯提」之后还会按 HP 夹取再来一次余量伤害：
/// 3 点打到 2 血奥斯提 → 先扣 2、溢出 1，然后**再发一次 1 点**。
/// 那一次会打到已经 0 血的奥斯提身上（表现为多跳一个 1），
/// 或者在奥斯提死后落回玩家（负世单开时骨妹掉 1）。
///
/// 这里改成由我们一次性把伤害按在奥斯提身上：
/// 只要伤害来自「相忘于川 / 负世」覆盖的非攻击来源，就直接把这一笔
/// 原样打在奥斯提身上（引擎自己会按剩余血量夹取、溢出忽略），
/// 然后吞掉原始伤害，玩家不会掉血，也不会再有余量补刀。
/// </summary>
internal static class DamageDedupe
{
    private static readonly Dictionary<string, long> Recent = new();
    private static bool _absorbing;
    private static int _logged;

    internal static void Install(Harmony harmony)
    {
        MethodInfo? damage = AccessTools.Method(typeof(CreatureCmd), "Damage",
        [
            typeof(PlayerChoiceContext),
            typeof(IEnumerable<DamageTargetData>),
            typeof(decimal),
            typeof(ValueProp),
            typeof(Creature),
            typeof(CardModel),
            typeof(CardPlay),
            typeof(ModifyDamageHookType),
        ]);

        if (damage == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 吸收：没找到 CreatureCmd.Damage 八参重载，跳过");
            return;
        }

        harmony.Patch(damage,
            prefix: new HarmonyMethod(typeof(DamageDedupe), nameof(Prefix)),
            postfix: new HarmonyMethod(typeof(DamageDedupe), nameof(Postfix)));

        Main.Log.Info($"[{Main.ModId}] 吸收：奥斯提的承伤改为一次性结算，不再有余量补刀");
    }

    private static bool Prefix(object[] __args, ref Task<IEnumerable<DamageResult>> __result)
    {
        try
        {
            if (__args.Length < 8 || _absorbing) return true;

            if (TryAbsorb(__args, ref __result)) return false;

            if (__args[1] is IEnumerable<DamageTargetData> deadTargets)
            {
                bool anyAlive = deadTargets.Any(t => t.target != null && t.target.IsAlive && t.target.CurrentHp > 0);
                if (!anyAlive)
                {
                    __result = Task.FromResult<IEnumerable<DamageResult>>(Array.Empty<DamageResult>());
                    return false;
                }
            }

            return true;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 吸收：判断失败，交回原版：{e.Message}");
            return true;
        }
    }

    private static bool TryAbsorb(object[] args, ref Task<IEnumerable<DamageResult>> result)
    {
        if (args[1] is not IEnumerable<DamageTargetData> data) return false;

        ValueProp props = (ValueProp)args[3];
        if (props.IsPoweredAttack()) return false;

        List<DamageTargetData> targets = data.ToList();
        if (targets.Count != 1) return false;

        Creature? victim = targets[0].target;
        Player? player = victim?.Player;
        if (player == null) return false;

        bool covered = player.Creature.GetPower<RiverOfOblivionPower>() != null
                       || player.Creature.GetPower<WorldBurdenPower>() != null;
        if (!covered) return false;

        if (player.Osty is not { IsAlive: true, CurrentHp: > 0 } osty) return false;

        decimal amount = (decimal)args[2];
        var ctx = (PlayerChoiceContext)args[0];
        var dealer = args[4] as Creature;
        var card = args[5] as CardModel;
        var play = args[6] as CardPlay;
        var hook = (ModifyDamageHookType)args[7];

        try
        {
            _absorbing = true;
            result = CreatureCmd.Damage(ctx, [new DamageTargetData(osty)], amount, props, dealer, card, play, hook);
            Main.Log.Info($"[{Main.ModId}] 吸收：{amount} 点由奥斯提承担（props={props}，剩余 {osty.CurrentHp}）");
        }
        finally
        {
            _absorbing = false;
        }

        return true;
    }

    private static void Postfix(object[] __args, ref Task<IEnumerable<DamageResult>> __result)
    {
        __result = LogResults(__result, __args.Length > 3 ? __args[3] : null);
    }

    private static async Task<IEnumerable<DamageResult>> LogResults(Task<IEnumerable<DamageResult>> original, object? propsObj)
    {
        IEnumerable<DamageResult> results = await original;
        var list = results as List<DamageResult> ?? (results != null ? new List<DamageResult>(results) : new List<DamageResult>());

        try
        {
            foreach (DamageResult r in list)
            {
                Creature? target = r.Receiver;
                if (target == null) continue;
                if (target.Player == null && target.PetOwner == null) continue;
                if (_logged >= 400) break;

                _logged++;
                Main.Log.Info(
                    $"[{Main.ModId}] DMGLOG target={target.Name} pet={target.PetOwner != null} props={propsObj} " +
                    $"blocked={r.BlockedDamage} unblocked={r.UnblockedDamage} overkill={r.OverkillDamage} hp={target.CurrentHp}");
            }
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] DMGLOG 失败：{e.Message}");
        }

        return list;
    }
}
