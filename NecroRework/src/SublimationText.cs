using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using NecroRework.Cards;

namespace NecroRework;

/// <summary>
/// Sublimation's printed hit count has to follow the real number of hits
/// (8 base, +4 per cost change, +6 when upgraded), but CardModel.Description
/// is not virtual, so we postfix the base getter and only touch our own card.
/// Values above the base are wrapped in [green] so the number turns green.
/// </summary>
internal static class SublimationText
{
    internal static void Install(Harmony harmony)
    {
        try
        {
            MethodInfo? getter = AccessTools.PropertyGetter(typeof(CardModel), "Description");
            if (getter == null)
            {
                Main.Log.Warn($"[{Main.ModId}] Sublimation: CardModel.Description getter not found");
                return;
            }

            harmony.Patch(getter, postfix: new HarmonyMethod(typeof(SublimationText), nameof(DescriptionPostfix)));
            Main.Log.Info($"[{Main.ModId}] Sublimation: hit count now follows cost changes");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Sublimation: install failed: {e.Message}");
        }
    }

    private static void DescriptionPostfix(CardModel __instance, ref LocString __result)
    {
        if (__instance is not Sublimation card || __result == null) return;

        try
        {
            int hits = Sublimation.HitsOf(card);
            __result.Add("HitCountStr", hits > Sublimation.BaseHits
                ? "[green]" + hits + "[/green]"
                : hits.ToString());
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Sublimation: inject hit count failed: {e.Message}");
        }
    }
}
