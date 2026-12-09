using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using NecroRework.Cards;

namespace NecroRework;

/// <summary>
/// Drag's floating targeting number has to include the conditional extra damage, but the card
/// face keeps printing the base value + the separate "extra" sentence.
///
/// The number comes from <see cref="DamageVar.UpdateCardPreview"/>, which reads <c>BaseValue</c>
/// and then runs the damage hooks. So during that single call we lift BaseValue by the bonus and
/// put it straight back afterwards - the preview (and every consumer inside the call) sees the
/// real total, while nothing outside the call is modified. The card face is rendered outside
/// this call, so it keeps showing the plain base number, which is what the text describes.
/// </summary>
internal static class DragPreviewEx
{
    private static readonly FieldInfo? BaseValueField =
        AccessTools.Field(typeof(DynamicVar), "<BaseValue>k__BackingField");

    public static void Install(Harmony harmony)
    {
        MethodInfo? target = AccessTools.Method(typeof(DamageVar), nameof(DamageVar.UpdateCardPreview));
        if (target == null)
        {
            Main.Log.Warn($"[{Main.ModId}] Drag preview: DamageVar.UpdateCardPreview not found");
            return;
        }

        if (BaseValueField == null)
        {
            Main.Log.Warn($"[{Main.ModId}] Drag preview: DynamicVar BaseValue backing field not found, preview stays at base value");
        }

        try
        {
            harmony.Patch(target,
                prefix: new HarmonyMethod(typeof(DragPreviewEx), nameof(Prefix)),
                postfix: new HarmonyMethod(typeof(DragPreviewEx), nameof(Postfix)));
            Main.Log.Info($"[{Main.ModId}] Drag preview: targeting number includes the conditional bonus");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Drag preview: install failed: {e.Message}");
        }
    }

    private static void Prefix(DynamicVar __instance, CardModel card, out decimal __state)
    {
        __state = 0m;

        try
        {
            if (BaseValueField == null) return;
            if (card is not Drag drag) return;
            if (__instance.Name != "Damage") return;
            if (!Drag.DoomThresholdReached(drag)) return;

            decimal bonus = Drag.BonusOf(drag);
            if (bonus <= 0m) return;

            decimal current = (decimal)BaseValueField.GetValue(__instance)!;
            __state = current;
            BaseValueField.SetValue(__instance, current + bonus);
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Drag preview: prefix failed: {e.Message}");
        }
    }

    private static void Postfix(DynamicVar __instance, decimal __state)
    {
        try
        {
            if (__state <= 0m || BaseValueField == null) return;
            BaseValueField.SetValue(__instance, __state);
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Drag preview: restore failed: {e.Message}");
        }
    }
}
