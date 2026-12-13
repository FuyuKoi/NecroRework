using System;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace NecroRework;

/// <summary>
/// 「伤害预览」守卫。
///
/// 卡牌浮层/悬停时，引擎会为每张牌重算伤害预览：
///   <c>NCard.UpdateVisuals</c> → <c>CardModel.UpdateDynamicVarPreview</c>
///   → <c>DamageVar.UpdateCardPreview</c> → <c>CreatureCmd.GetDamageResults</c>
///   → <c>Hook.ModifyHpLost</c>
/// 也就是说**预览也会走我们的分摊钩子**。以前没拦，结果是：
///   · 悬停牌面时把「负世/分摊」状态真的消耗掉了（FullAbsorb.Remove、RecentSplit 被写脏）；
///   · 真正挨打那一发进来时，被 60ms 的「重复送达」判定当成重复，直接返回 0 或者全额，
///     于是玩家吃满伤害、奥斯提那份照扣 —— 就是「掉血不减免」。
///
/// 这里在预览期间打开一个开关，分摊钩子看到就直接走原版，不碰任何状态。
/// </summary>
internal static class PreviewGuard
{
    private static int _depth;

    internal static bool InPreview => _depth > 0;

    internal static void Install(Harmony harmony)
    {
        try
        {
            var method = AccessTools.Method(typeof(DamageVar), "UpdateCardPreview");
            if (method == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 伤害预览守卫：找不到 DamageVar.UpdateCardPreview，跳过");
                return;
            }

            harmony.Patch(method,
                prefix: new HarmonyMethod(typeof(PreviewGuard), nameof(Enter)),
                finalizer: new HarmonyMethod(typeof(PreviewGuard), nameof(Exit)));
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 伤害预览守卫安装失败：{e.Message}");
        }
    }

    private static void Enter() => _depth++;

    private static Exception? Exit(Exception? __exception)
    {
        if (_depth > 0) _depth--;
        return __exception;
    }
}
