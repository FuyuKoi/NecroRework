using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework;

/// <summary>
/// 不死符文（商店遗物，原版 <c>UndyingSigil</c>）重做。
///
/// 说明文本：格挡敌人的攻击后，你失去等同于伤害值一半的灾厄，
/// 然后所有敌人获得等同于此次失去量的消亡。
///
/// 实现要点：
/// ① 旧效果（受灾厄叠满的敌人攻击时减伤 50%）在 <c>ModifyDamageMultiplicative</c> 里被拦成 1；
/// ② 新效果挂在 <c>CreatureCmd.Damage(ctx, IEnumerable&lt;DamageTargetData&gt;, …)</c> 这个
///    「所有伤害最终都会经过」的重载上（它的第 8 个参数是 <c>ModifyDamageHookType</c>，
///    那个枚举类型没导出，所以这里用反射扫描签名来定位，而不是写死参数类型）；
/// ③ 判定：攻击来自敌方 + 这次攻击确实被你挡掉了一部分（BlockedDamage &gt; 0）；
/// ④ 数值 = 这记攻击总伤害（挡下 + 漏过）的一半向下取整，上限是当前灾厄；
/// ⑤ 消亡给全体敌人，在它们回合结束时掉血，因此会照常触发血肉戏法。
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

            MethodInfo? funnel = typeof(CreatureCmd)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "Damage")
                .FirstOrDefault(IsTargetDataFunnel);

            funnel ??= typeof(CreatureCmd)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "Damage")
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] ps = m.GetParameters();
                    return ps.Length >= 6
                           && ps[0].ParameterType == typeof(PlayerChoiceContext)
                           && ps[1].ParameterType != typeof(Creature)
                           && ps[2].ParameterType == typeof(decimal)
                           && ps[3].ParameterType == typeof(ValueProp);
                });

            if (funnel == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 不死符文：没找到 CreatureCmd.Damage 的伤害汇聚点，新效果不生效");
                return;
            }

            harmony.Patch(funnel, postfix: new HarmonyMethod(
                typeof(UndyingSigilRework), nameof(DamagePostfix)));

            Main.Log.Info($"[{Main.ModId}] 不死符文：钩住 {funnel}（{funnel.GetParameters().Length} 参）");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 不死符文：安装失败（忽略）：{e.Message}");
        }
    }

    /// <summary>最底层的那个重载：第二个参数是 IEnumerable&lt;DamageTargetData&gt;，其它重载都汇聚到它。</summary>
    private static bool IsTargetDataFunnel(MethodInfo method)
    {
        ParameterInfo[] ps = method.GetParameters();
        if (ps.Length < 6) return false;
        if (ps[0].ParameterType != typeof(PlayerChoiceContext)) return false;
        if (ps[2].ParameterType != typeof(decimal)) return false;
        if (ps[3].ParameterType != typeof(ValueProp)) return false;

        Type second = ps[1].ParameterType;
        if (!second.IsGenericType) return false;

        Type arg = second.GetGenericArguments()[0];
        return arg.Name == "DamageTargetData";
    }

    /// <summary>旧效果：受灾厄叠满敌人的攻击时减伤 50% —— 直接废掉。</summary>
    private static bool DisableOldEffectPrefix(ref decimal __result)
    {
        __result = 1m;
        return false;
    }

    private static int _seenDamage;

    /// <summary>
    /// 同一次伤害结果只会被处理一次。
    /// 引擎里一记攻击可能被多个重载各转发一遍，用对象身份去重最稳。
    /// </summary>
    private static readonly HashSet<DamageResult> Handled = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 关键：**只读取 __result，绝不改写它**。
    /// Vantom 的 <c>DeferredDamageCommandPatch</c> 也挂在同一个 postfix 上、并且会接管 __result；
    /// 我们一旦把返回值换成自己的 Task，对方的帧状态就会变成 null，
    /// 结果是下一次敌人攻击时它抛 NullReferenceException，整场战斗卡死（日志里 Combat turn loop died）。
    /// 所以这里改成「挂一个 continuation 等结果出来」，返回值原样交还。
    /// </summary>
    private static void DamagePostfix(object[] __args, ref Task<IEnumerable<DamageResult>> __result)
    {
        try
        {
            Task<IEnumerable<DamageResult>>? task = __result;
            if (task == null) return;

            ValueProp props = (ValueProp)__args[3];
            Creature? dealer = __args[4] as Creature;

            if (!props.IsPoweredAttack() || dealer == null || dealer.Side == CombatSide.Player) return;

            // 任何一个玩家都没拿这个遗物时，整套判定直接不做（不排队、不日志）。
            if (!AnyPlayerHasSigil(dealer)) return;

            var choiceContext = (PlayerChoiceContext)__args[0];

            task.ContinueWith(t =>
            {
                try
                {
                    if (t.Status != TaskStatus.RanToCompletion) return;

                    List<DamageResult> results = t.Result?.ToList() ?? new List<DamageResult>();
                    if (results.Count > 0)
                    {
                        _ = Apply(results, choiceContext, props, dealer);
                    }
                }
                catch (Exception e)
                {
                    Main.Log.Error($"[{Main.ModId}] 不死符文：后续结算失败（忽略）：{e.Message}");
                }
            }, TaskContinuationOptions.ExecuteSynchronously);
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 不死符文：postfix 失败（忽略）：{e.Message}");
        }
    }

    /// <summary>队伍里有人带着不死符文吗？</summary>
    private static bool AnyPlayerHasSigil(Creature dealer)
    {
        ICombatState? combat = dealer.CombatState;
        if (combat == null) return false;

        foreach (Player player in combat.Players)
        {
            if (player.Relics.Any(r => r is UndyingSigil)) return true;
        }

        return false;
    }

    private static int _diagCount;

    private static async Task Apply(List<DamageResult> results, PlayerChoiceContext choiceContext,
        ValueProp props, Creature? dealer)
    {
        if (dealer == null || dealer.Side == CombatSide.Player) return;

        bool poweredAttack = props.IsPoweredAttack();

        foreach (DamageResult result in results)
        {
            Creature target = result.Receiver;
            if (target == null || target.Side != CombatSide.Player) continue;

            Player? player = target.Player;
            if (player == null) continue;

            bool hasRelic = player.Relics.Any(r => r is UndyingSigil);

            if (_diagCount < 8)
            {
                _diagCount++;
                Main.Log.Info($"[{Main.ModId}] 不死符文诊断：{dealer.Name} → {target.Name}，props={props}，攻击={poweredAttack}，" +
                              $"挡下 {result.BlockedDamage}、漏过 {result.UnblockedDamage}");
            }

            if (!hasRelic || !poweredAttack) continue;
            if (result.BlockedDamage <= 0) continue;

            // 同一次伤害只算一次
            if (!Handled.Add(result))
            {
                Main.Log.Info($"[{Main.ModId}] 不死符文：这次伤害已经结算过，跳过重复的那一次");
                continue;
            }

            if (Handled.Count > 512)
            {
                Handled.Clear();
                Handled.Add(result);
            }

            // 只算「被自己挡掉的那部分」：漏过去的伤害、非攻击伤害都不计入
            int half = result.BlockedDamage / 2;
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

            Main.Log.Info($"[{Main.ModId}] 不死符文：格挡掉 {dealer.Name} 的 {result.BlockedDamage} 点伤害 → 失去 {remove} 层灾厄，全体敌人获得 {remove} 层消亡");
        }
    }
}
