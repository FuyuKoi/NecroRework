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

namespace NecroRework;

/// <summary>
/// 与《玩家角色 Boss》mod（CharacterBosses）的兼容层。
///
/// 对方在 <c>PetsDebuffGuard.IsProtected</c> 里把「任何奥斯提 / 瓦皮 / 带为你而死的宠物」
/// 都当成自己的 Boss 宠物，配合它们给 <c>PowerCmd.Apply</c> 挂的 prefix，
/// 让这些宠物**完全不吃任何 debuff**（连减层都拦）。
/// 副作用是玩家自己那只奥斯提也永远拿不到灾厄，我们的卡（触碰 / 掩护 / 牺牲 …）全废。
///
/// 另外它在 Boss 战开场会给所有召唤物发「无瑕」（<c>CharacterBosses.Powers.PetDebuffImmunityPower</c>），
/// 玩家奥斯提身上也会挂上，所以这里在两处一起处理：
/// ① <c>IsProtected</c> 对「玩家方宠物」返回 false；
/// ② <c>GrantAsync</c> 跑完后把玩家奥斯提身上的「无瑕」摘掉。
///
/// 没装那个 mod、或者它改了类名时，本补丁整段不生效（只在检测到类型时挂）。
/// </summary>
internal static class BossPetDebuffCompat
{
    private const string GuardTypeName = "CharacterBosses.Patches.PetsDebuffGuard";
    private const string ImmunityPowerTypeName = "CharacterBosses.Powers.PetDebuffImmunityPower";

    internal static void Install(Harmony harmony)
    {
        Type? guard = AccessTools.TypeByName(GuardTypeName);

        if (guard == null)
        {
            Main.Log.Info($"[{Main.ModId}] 玩家Boss联动：没检测到 CharacterBosses，跳过宠物 debuff 兼容");
            return;
        }

        MethodInfo? isProtected = AccessTools.Method(guard, "IsProtected", [typeof(Creature)]);

        if (isProtected == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 玩家Boss联动：找到了 {GuardTypeName} 但没找到 IsProtected(Creature)，跳过");
            return;
        }

        harmony.Patch(isProtected, prefix: new HarmonyMethod(
            AccessTools.Method(typeof(BossPetDebuffCompat), nameof(IsProtectedPrefix))));

        // ② 摘掉 Boss 战开场发给玩家奥斯提的「无瑕」。
        MethodInfo? grant = AccessTools.Method(guard, "GrantAsync",
            [typeof(ICombatState), typeof(PlayerChoiceContext)]);

        if (grant != null)
        {
            harmony.Patch(grant, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(BossPetDebuffCompat), nameof(GrantPostfix))));
        }
        else
        {
            Main.Log.Warn($"[{Main.ModId}] 玩家Boss联动：没找到 PetsDebuffGuard.GrantAsync，玩家奥斯提可能仍会显示「无瑕」");
        }

        Main.Log.Info($"[{Main.ModId}] 玩家Boss联动：玩家方奥斯提不再被 CharacterBosses 的「宠物免疫 debuff」挡住");
    }

    /// <summary>
    /// 玩家方宠物（含奥斯提）→ 认为「不受保护」，让它们的 debuff 拦截放行；
    /// 其它情况交回原方法（敌方 Boss 的宠物仍然免疫）。
    /// </summary>
    private static bool IsProtectedPrefix(Creature? creature, ref bool __result)
    {
        try
        {
            if (creature?.PetOwner == null) return true;
            if (creature.PetOwner.Creature.Side != CombatSide.Player) return true;

            __result = false;
            return false;
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 玩家Boss联动：IsProtected 判断失败，交回原版：{e.Message}");
            return true;
        }
    }

    /// <summary>GrantAsync 是 async，postfix 拿到的只是未完成的 Task，包一层等它跑完再清理。</summary>
    private static void GrantPostfix(ICombatState? combatState, ref Task __result)
    {
        __result = Chain(__result, combatState);
    }

    private static async Task Chain(Task original, ICombatState? combatState)
    {
        await original;
        await StripFromPlayerOsty(combatState);
    }

    private static async Task StripFromPlayerOsty(ICombatState? combatState)
    {
        try
        {
            if (combatState == null) return;

            int removed = 0;

            foreach (Player player in combatState.Players)
            {
                Creature? osty = player.Osty;
                if (osty == null) continue;

                List<PowerModel> hit = osty.Powers
                    .Where(p => p != null && p.GetType().FullName == ImmunityPowerTypeName)
                    .ToList();

                foreach (PowerModel power in hit)
                {
                    await PowerCmd.Remove(power);
                    removed++;
                }
            }

            if (removed > 0)
            {
                Main.Log.Info($"[{Main.ModId}] 玩家Boss联动：摘掉玩家奥斯提身上的「无瑕」{removed} 层");
            }
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 玩家Boss联动：摘「无瑕」失败：{e.Message}");
        }
    }
}
