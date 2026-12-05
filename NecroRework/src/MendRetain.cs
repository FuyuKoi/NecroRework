using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace NecroRework;

/// <summary>
/// 让「弥合」点名保留的牌一定能吃到「书签」（<see cref="Bookmark"/>）的减费。
///
/// 原版书签在回合结束结算保留牌时，从「所有被保留的牌」里随机挑一张减 1 费。
/// 弥合每回合会额外点名 3 张牌临时保留，一旦牌堆里本来就有保留牌，
/// 随机挑中弥合那张的概率就被稀释了，体感是「弥合的保留吃不到书签」。
/// 这里加一层偏好：只要这一批保留牌里有弥合点名的，就只在它们里面随机挑。
/// 没有弥合牌时原样交回原版逻辑。
/// </summary>
internal static class MendRetain
{
    private static readonly HashSet<CardModel> Marked = new(ReferenceEqualityComparer.Instance);

    internal static void Mark(CardModel card) => Marked.Add(card);

    internal static bool IsMarked(CardModel card) => Marked.Contains(card);

    internal static void Clear() => Marked.Clear();

    internal static void Install(Harmony harmony)
    {
        MethodInfo? afterFlush = AccessTools.Method(typeof(Bookmark), nameof(Bookmark.AfterFlush),
            [typeof(PlayerChoiceContext), typeof(Player), typeof(IReadOnlyCollection<CardModel>),
                typeof(IReadOnlyCollection<CardModel>)]);

        if (afterFlush == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 书签联动：找不到 Bookmark.AfterFlush，跳过");
            return;
        }

        harmony.Patch(afterFlush, prefix: new HarmonyMethod(
            AccessTools.Method(typeof(MendRetain), nameof(AfterFlushPrefix))));

        MethodInfo? turnStart = AccessTools.Method(typeof(Hook), "AfterPlayerTurnStart");
        if (turnStart != null)
        {
            harmony.Patch(turnStart, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(MendRetain), nameof(TurnStartPostfix))));
        }

        Main.Log.Info($"[{Main.ModId}] 书签联动：弥合点名的保留牌优先被书签减费");
    }

    /// <summary>
    /// 返回 false 表示我们自己结算了这一下（把减费给了弥合点名的牌）。
    /// </summary>
    private static bool AfterFlushPrefix(Bookmark __instance, Player player,
        IReadOnlyCollection<CardModel> retainedCards)
    {
        try
        {
            if (Marked.Count == 0) return true;
            if (player != __instance.Owner) return true;

            List<CardModel> eligible = retainedCards
                .Where(c => !c.EnergyCost.CostsX && c.EnergyCost.GetWithModifiers(CostModifiers.Local) > 0)
                .ToList();

            if (eligible.Count == 0) return true;

            List<CardModel> preferred = eligible.Where(IsMarked).ToList();
            if (preferred.Count == 0) return true;

            __instance.Flash();
            player.RunState.Rng.CombatCardSelection.NextItem(preferred)?.EnergyCost.AddUntilPlayed(-1);
            return false;
        }
        catch (System.Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 书签联动结算失败：{e.Message}");
            return true;
        }
    }

    private static void TurnStartPostfix() => Clear();
}
