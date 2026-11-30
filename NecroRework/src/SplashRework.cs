using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;

namespace NecroRework;

/// <summary>
/// 原版无色卡「飞溅」（Splash）追加：召唤 1，并获得 2 点辉星。
/// <para>
/// 注意：<c>Splash</c> 自己没有实现 <c>CanonicalVars</c>（继承自 <see cref="CardModel"/>），
/// Harmony 不允许直接把补丁打在基类那份未实现的声明上，所以改成给
/// <see cref="CardModel"/> 的 getter 挂 postfix，并在里面只对 Splash 追加变量。
/// </para>
/// </summary>
internal static class SplashRework
{
    private const decimal SummonAmount = 1m;
    private const int StarAmount = 2;

    public static void Install(Harmony harmony)
    {
        try
        {
            MethodInfo? varsGetter = AccessTools.PropertyGetter(typeof(CardModel), "CanonicalVars");
            MethodInfo? play = AccessTools.Method(typeof(Splash), "OnPlay",
                [typeof(PlayerChoiceContext), typeof(CardPlay)]);

            if (varsGetter != null)
            {
                harmony.Patch(varsGetter, postfix: new HarmonyMethod(typeof(SplashRework), nameof(VarsPostfix)));
            }
            else
            {
                Main.Log.Warn($"[{Main.ModId}] 飞溅：找不到 CardModel.CanonicalVars，卡面数值可能不显示");
            }

            if (play != null)
            {
                harmony.Patch(play, postfix: new HarmonyMethod(typeof(SplashRework), nameof(OnPlayPostfix)));
            }
            else
            {
                Main.Log.Warn($"[{Main.ModId}] 飞溅：找不到 Splash.OnPlay，追加效果不会生效");
            }

            Main.Log.Info($"[{Main.ModId}] 飞溅：已追加「召唤 {SummonAmount}、获得 {StarAmount} 点辉星」");
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 飞溅改动失败：{ex.Message}");
        }
    }

    /// <summary>只给飞溅补 Stars 变量；别的卡原样返回（返回值没被我们动过就不碰）。</summary>
    private static void VarsPostfix(CardModel __instance, ref IEnumerable<DynamicVar> __result)
    {
        try
        {
            if (__instance is not Splash) return;
            if (__result != null && __result.Any(v => v.Name == "Stars")) return;

            List<DynamicVar> list = __result?.ToList() ?? [];
            list.Add(new StarsVar(StarAmount));
            __result = list;
        }
        catch
        {
            // 变量补不上也不影响原有结算
        }
    }

    private static void OnPlayPostfix(Splash __instance, PlayerChoiceContext choiceContext)
    {
        _ = AppendAsync(__instance, choiceContext);
    }

    private static async Task AppendAsync(Splash card, PlayerChoiceContext choiceContext)
    {
        try
        {
            if (card.Owner?.Creature == null) return;

            // 只有带奥斯提的角色才召唤；别的角色拿到这张无色卡时只给辉星。
            if (card.Owner.Osty != null)
            {
                await OstyCmd.Summon(choiceContext, card.Owner, SummonAmount, card);
            }

            await PlayerCmd.GainStars(StarAmount, card.Owner);
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 飞溅追加效果出错（忽略）：{ex.Message}");
        }
    }
}
