using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using NecroRework.Powers;
using NecroRework.Settings;

namespace NecroRework;

/// <summary>
/// 与「玩家 Boss」mod 的联动：给对方的亡灵契约师 Boss 装「制衡」。
///
/// 做法是纯本地补丁——不改对方 DLL，只在战斗开始时扫一遍敌人，
/// 怪物 ID 里带 NECROBINDER 的（那 6 个变体 + 它们的基底类）挂上制衡。
/// 没装那个 mod 时一个都扫不到，等于完全不动作。
/// </summary>
internal static class BossSynergy
{
    private const string BossIdNeedle = "NECROBINDER";

    private static bool _reported;

    public static void Install(Harmony harmony)
    {
        MethodInfo? combatStart = AccessTools.Method(typeof(Hook), nameof(Hook.BeforeCombatStart),
            [typeof(IRunState), typeof(ICombatState)]);

        if (combatStart == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 角色Boss联动：找不到 Hook.BeforeCombatStart");
            return;
        }

        harmony.Patch(combatStart,
            postfix: new HarmonyMethod(typeof(BossSynergy), nameof(BeforeCombatStartPostfix)));
    }

    /// <summary>
    /// BeforeCombatStart 是 async 方法，postfix 拿到的只是「还没跑完的 Task」，
    /// 所以要包一层：先等原版跑完（那时敌人都在场上了），再挂制衡。
    /// </summary>
    private static void BeforeCombatStartPostfix(ref Task __result, ICombatState? combatState)
    {
        if (combatState == null) return;
        if (!NecroSettings.ComboTeaser) return;

        __result = Chain(__result, combatState);
    }

    private static async Task Chain(Task original, ICombatState combatState)
    {
        await original;
        await ApplyAsync(combatState);
    }

    private static async Task ApplyAsync(ICombatState combatState)
    {
        try
        {
            int applied = 0;

            foreach (Creature enemy in combatState.Enemies)
            {
                if (enemy.Monster is not { } monster) continue;
                if (!IsNecrobinderBoss(monster)) continue;
                if (enemy.HasPower<CheckAndBalancePower>()) continue;

                await PowerCmd.Apply<CheckAndBalancePower>(
                    new ThrowingPlayerChoiceContext(), enemy, 1m, null, null);

                applied++;
                Main.Log.Info($"[{Main.ModId}] 角色Boss联动：{monster.Id.Entry}（{enemy.Name}）获得制衡");
            }

            if (applied > 0)
            {
                _reported = true;
            }
            else if (!_reported)
            {
                Main.Log.Info($"[{Main.ModId}] 角色Boss联动：这场战斗没有亡灵契约师 Boss（没装玩家 Boss mod 时这是正常的）");
                _reported = true;
            }
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 角色Boss联动失败: {e}");
        }
    }

    private static bool IsNecrobinderBoss(MonsterModel monster)
    {
        string entry = monster.Id.Entry;

        return entry.Contains(BossIdNeedle, StringComparison.OrdinalIgnoreCase);
    }
}
