using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NecroRework;

/// <summary>
/// Vanilla CalcifyPower keeps its damage bonus in Amount, so the icon used to
/// print the summed bonus (8, 12, ...). Amount stays untouched for the maths;
/// only the number on the icon changes to "how many Calcify cards were played".
/// </summary>
internal static class CalcifyIconCount
{
    internal static void Install(Harmony harmony)
    {
        try
        {
            MethodInfo? getter = AccessTools.PropertyGetter(typeof(PowerModel), "DisplayAmount");
            if (getter == null)
            {
                Main.Log.Warn($"[{Main.ModId}] Calcify: DisplayAmount getter not found");
                return;
            }

            harmony.Patch(getter, postfix: new HarmonyMethod(typeof(CalcifyIconCount), nameof(DisplayAmountPostfix)));
            Main.Log.Info($"[{Main.ModId}] Calcify: icon counter now shows how many were played");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Calcify: icon counter install failed: {e.Message}");
        }
    }

    private static void DisplayAmountPostfix(PowerModel __instance, ref int __result)
    {
        if (__instance is not CalcifyPower power) return;

        try
        {
            int plays = CalcifyGuard.PlayCountOf(power.Owner);
            if (plays > 0) __result = plays;
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Calcify: display amount failed: {e.Message}");
        }
    }
}
