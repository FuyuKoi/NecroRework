using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using NecroRework.Cards;
using NecroRework.Settings;

namespace NecroRework;

/// <summary>
/// Drag glows dark purple in hand while its doom condition is met,
/// using the same highlight the other custom cards use.
/// </summary>
internal static class DragGlow
{
    private static readonly Color GlowColor = new(0.42f, 0.13f, 0.62f, 0.98f);

    internal static void Install(Harmony harmony)
    {
        try
        {
            MethodInfo? target = AccessTools.Method(typeof(NHandCardHolder), "UpdateCard");

            if (target == null)
            {
                Main.Log.Warn($"[{Main.ModId}] Drag glow: NHandCardHolder.UpdateCard not found");
                return;
            }

            harmony.Patch(target, postfix: new HarmonyMethod(typeof(DragGlow), nameof(UpdateCardPostfix)));
            Main.Log.Info($"[{Main.ModId}] Drag glow: installed");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Drag glow: install failed: {e.Message}");
        }
    }

    private static void UpdateCardPostfix(NHandCardHolder __instance)
    {
        try
        {
            if (!NecroSettings.CardReworks) return;

            if (__instance.CardNode == null) return;
            if (__instance.CardModel is not Drag drag) return;
            if (!Drag.DoomThresholdReached(drag)) return;

            var highlight = __instance.CardNode.CardHighlight;
            if (highlight == null) return;

            highlight.Modulate = GlowColor;
            highlight.AnimShow();
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] Drag glow failed: {e.Message}");
        }
    }
}
