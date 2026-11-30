using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework;

/// <summary>
/// 与「初始遗物进化 / Stronger Starters」（工坊 3784599128）的联动。
/// <para>
/// 那个 mod 把骨妹两个命匣的召唤量、以及第 1/2 章 Boss 后的进化效果全都写死在它自己的
/// Harmony 前缀里（<c>StarterRelicHooks</c> / <c>ActEvolutionHooks</c> 的私有静态方法）。
/// 所以这里做两件事：
/// </para>
/// <list type="number">
/// <item>用前缀拦它的几个私有方法，把数值换成我们设计的版本：</item>
/// <item>它没有的规则（「奥斯提承受一切伤害与灾厄」「你的回合内奥斯提不掉血」）由我们自己挂引擎钩子补上。</item>
/// </list>
/// 探测不到那个 mod 时整个类不装任何补丁，本 mod 行为与以前完全一致。
/// </summary>
internal static class StrongerStartersCompat
{
    private const string StarterHooksType = "StrongerStarters.StrongerStartersCode.Patches.StarterRelicHooks";
    private const string EvolutionHooksType = "StrongerStarters.StrongerStartersCode.Patches.ActEvolutionHooks";
    private const string TierTrackerType = "StrongerStarters.StrongerStartersCode.Progression.ActTierTracker";

    // 我方数值
    private const decimal BoundSummon = 2m;
    private const decimal BoundSummonHighHp = 3m;
    private const decimal UnboundCombatStartSummon = 10m;
    private const decimal UnboundTurnSummon = 4m;
    private const decimal UnboundTurnSummonHighHp = 5m;

    /// <summary>是否检测到初始遗物进化 mod（没装时所有联动关闭）。</summary>
    internal static bool Detected { get; private set; }

    private static Type? _tierTracker;
    private static MethodInfo? _hasTier;

    private static Harmony? _harmony;

    public static void Install(Harmony harmony)
    {
        _harmony = harmony;
        TrySetup();

        if (Detected) return;

        // 对方可能比我们初始化得晚（mod 加载顺序不定），
        // 所以第一次战斗开始时再探测一次；探测到了再把「初始遗物加强」整体撤回。
        PatchHook(harmony, "BeforeCombatStart", postfix: nameof(RetryPostfix));
        Main.Log.Info($"[{Main.ModId}] 初始遗物进化：本次没探测到，将在第一次战斗开始时再试一次");
    }

    /// <summary>战斗开始时再探测一次（只在前几次尝试，探测到就停）。</summary>
    private static void RetryPostfix()
    {
        if (Detected) return;

        TrySetup();
        if (!Detected) return;

        StarterRelicRework.Uninstall();
    }

    private static void TrySetup()
    {
        if (Detected) return;

        Type? starterHooks = AccessTools.TypeByName(StarterHooksType);
        Type? evolutionHooks = AccessTools.TypeByName(EvolutionHooksType);
        _tierTracker = AccessTools.TypeByName(TierTrackerType);
        _hasTier = _tierTracker == null ? null : AccessTools.Method(_tierTracker, "HasTier", [typeof(Player), typeof(int)]);

        if (starterHooks == null || evolutionHooks == null || _hasTier == null)
        {
            Detected = false;
            Main.Log.Info($"[{Main.ModId}] 未检测到初始遗物进化 mod（稍后会在战斗开始时再试）");
            return;
        }

        Detected = true;
        Harmony harmony = _harmony!;

        // ① 每回合召唤量：2 / 3（缚魂），4 / 5（无界）
        Patch(harmony, starterHooks, "ResolveNecroTurnSummon", nameof(ResolveNecroTurnSummonPrefix));

        // ② 无界命匣：战斗开始召唤 10（它原本写死 5）
        Patch(harmony, starterHooks, "PhylacteryUnboundBeforeCombatStartReplacement",
            nameof(UnboundCombatStartPrefix));

        // ③ 占位符文案：description 改成 {Base}{Extra}{Evolution}，其余键由本 mod 的 relics.json 提供
        LocOverrides.SetRuntime("BOUND_PHYLACTERY.description", "{Base}{Extra}{Evolution}");
        LocOverrides.SetRuntime("PHYLACTERY_UNBOUND.description", "{Base}{Extra}{Evolution}");

        // ④ 第 1 章：格挡牌→等量召唤，去掉「本场它攻击过后」的门槛
        Patch(harmony, evolutionHooks, "TryGetNecroBlockConvert", nameof(BlockConvertPrefix));

        // ⑤ 第 1 章：奥斯提承受你受到的一切伤害（连格挡都不消耗）
        PatchHook(harmony, "ModifyPreBlockDamageTarget", postfix: nameof(PreBlockDamagePostfix));

        // ⑥ 第 1 章：你受到的灾厄全部转给奥斯提（它不掉血，只是攒着）
        PatchHook(harmony, "ModifyPowerAmountReceived", postfix: nameof(DoomRedirectPostfix));

        // ⑦ 第 2 章：你的回合内奥斯提不会失去任何生命
        PatchHook(harmony, "ModifyHpLost", postfix: nameof(OstyHpLossPostfix));

        Main.Log.Info($"[{Main.ModId}] 初始遗物进化联动已挂载（召唤 {BoundSummon}/{BoundSummonHighHp}、无界开战 {UnboundCombatStartSummon}／每回合 {UnboundTurnSummon}/{UnboundTurnSummonHighHp}）");
    }

    // ───────────────────────── 私有方法前缀 ─────────────────────────

    private static bool ResolveNecroTurnSummonPrefix(Player owner, decimal baseAmount, decimal ostyAmount,
        ref decimal __result)
    {
        try
        {
            // 缚魂命匣调用时 baseAmount = 1、无界命匣 baseAmount = 2，靠这个区分两张遗物
            bool bound = baseAmount <= 1.5m;
            bool highHp = owner.Osty is { IsAlive: true } osty && osty.CurrentHp * 2m > osty.MaxHp;

            if (bound)
            {
                __result = highHp ? BoundSummonHighHp : BoundSummon;
            }
            else
            {
                __result = highHp ? UnboundTurnSummonHighHp : UnboundTurnSummon;
            }

            return false;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·召唤量计算失败，回退原版: {e}");
            return true;
        }
    }

    private static bool UnboundCombatStartPrefix(PhylacteryUnbound self, ref Task __result)
    {
        try
        {
            __result = SummonAsync(self, UnboundCombatStartSummon);
            return false;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·无界命匣开战召唤失败，回退原版: {e}");
            return true;
        }
    }

    private static bool BlockConvertPrefix(Creature creature, ref Player owner, ref RelicModel relic,
        ref bool __result)
    {
        try
        {
            Player? player = creature.Player;
            if (player == null || creature != player.Creature) return true;
            if (!HasTier(player, 1)) return true;

            RelicModel? found = (RelicModel?)player.GetRelic<BoundPhylactery>()
                                ?? player.GetRelic<PhylacteryUnbound>();
            if (found == null) return true;

            // 与原版唯一的差别：不再要求「本场奥斯提攻击过」。
            owner = player;
            relic = found;
            __result = true;
            return false;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·格挡转召唤判定失败，回退原版: {e}");
            return true;
        }
    }

    // ───────────────────────── 引擎钩子 ─────────────────────────

    /// <summary>第 1 章：你受到的一切伤害都由奥斯提承受（在扣格挡之前转移）。</summary>
    private static void PreBlockDamagePostfix(Creature originalTarget, ref Creature? __result)
    {
        try
        {
            Player? player = originalTarget.Player;
            if (player == null || originalTarget != player.Creature) return;
            if (!HasTier(player, 1)) return;
            if (player.Osty is not { IsAlive: true } osty) return;

            __result = osty;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·伤害转移失败: {e}");
        }
    }

    /// <summary>第 1 章：你获得的灾厄整笔转给奥斯提（applier 传 null，不触发厄运之衣）。</summary>
    private static void DoomRedirectPostfix(PowerModel canonicalPower, Creature target, decimal amount,
        ref decimal __result)
    {
        try
        {
            if (canonicalPower is not DoomPower || amount <= 0m) return;

            Player? player = target.Player;
            if (player == null || target != player.Creature) return;
            if (!HasTier(player, 1)) return;
            if (player.Osty is not { IsAlive: true } osty) return;

            __result = 0m;
            _ = TransferDoomAsync(osty, amount);
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·灾厄转移失败: {e}");
        }
    }

    /// <summary>第 2 章：你的回合内奥斯提不会失去任何生命（不碰死亡判定）。</summary>
    private static void OstyHpLossPostfix(ICombatState? combatState, Creature target, ref decimal __result)
    {
        try
        {
            if (combatState == null || combatState.CurrentSide != CombatSide.Player) return;
            if (target.PetOwner is not { } owner) return;
            if (!HasTier(owner, 2)) return;

            __result = 0m;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·奥斯提免伤失败: {e}");
        }
    }

    // ───────────────────────── 工具 ─────────────────────────

    private static bool HasTier(Player? player, int minTier)
    {
        if (player == null || _hasTier == null) return false;

        try
        {
            return _hasTier.Invoke(null, [player, minTier]) is true;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·读取进化层数失败: {e.Message}");
            return false;
        }
    }

    private static async Task SummonAsync(RelicModel relic, decimal amount)
    {
        if (relic.Owner == null) return;

        await OstyCmd.Summon(new ThrowingPlayerChoiceContext(), relic.Owner, amount, relic);
    }

    private static async Task TransferDoomAsync(Creature osty, decimal amount)
    {
        try
        {
            await PowerCmd.Apply<DoomPower>(new ThrowingPlayerChoiceContext(), osty, amount, null, null);
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动·把 {amount} 层灾厄转给奥斯提失败: {e}");
        }
    }

    private static void Patch(Harmony harmony, Type type, string methodName, string prefixName)
    {
        MethodInfo? target = AccessTools.Method(type, methodName);
        if (target == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 联动：{type.Name}.{methodName} 没找到，跳过");
            return;
        }

        try
        {
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(StrongerStartersCompat), prefixName));
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动：补丁 {methodName} 失败: {e}");
        }
    }

    private static void PatchHook(Harmony harmony, string methodName, string postfix)
    {
        MethodInfo? target = AccessTools.Method(typeof(Hook), methodName);
        if (target == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 联动：Hook.{methodName} 没找到，跳过");
            return;
        }

        try
        {
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(StrongerStartersCompat), postfix));
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 联动：补丁 Hook.{methodName} 失败: {e}");
        }
    }
}
