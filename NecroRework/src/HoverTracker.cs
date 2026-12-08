using System;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace NecroRework;

/// <summary>
/// 记录「鼠标当前指着的敌人」，给卡面预览用（例如拖拽的绿色括号伤害要按目标身上的
/// 易伤/虚弱算）。游戏本身没把「预览目标」传进 <c>DynamicVar.UpdateCardPreview</c>
/// （原版调用点都是 null），所以这里自己听 <c>NTargetManager</c> 的
/// <c>CreatureHovered</c> / <c>CreatureUnhovered</c> 两个事件。
/// </summary>
internal static class HoverTracker
{
    private static Creature? _hovered;

    /// <summary>当前指着的敌人；没指着时返回 null。</summary>
    internal static Creature? Hovered
    {
        get
        {
            try
            {
                return _hovered is { IsAlive: true } c ? c : null;
            }
            catch
            {
                return null;
            }
        }
    }

    internal static void Install(Harmony harmony)
    {
        Type? manager = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager");

        if (manager == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 悬停目标：找不到 NTargetManager，卡面预览将退回「第一个敌人」");
            return;
        }

        MethodInfo? ready = AccessTools.Method(manager, "_Ready");

        if (ready != null)
        {
            harmony.Patch(ready, postfix: new HarmonyMethod(
                AccessTools.Method(typeof(HoverTracker), nameof(ReadyPostfix))));
        }

        Main.Log.Info($"[{Main.ModId}] 悬停目标：已挂上 NTargetManager 的悬停事件");
    }

    private static void ReadyPostfix(object __instance)
    {
        Subscribe(__instance);
    }

    /// <summary>也可以在使用时补订阅（事件是 C# event，用反射 AddEventHandler）。</summary>
    internal static void EnsureSubscribed()
    {
        if (_subscribed) return;

        try
        {
            Type? manager = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Combat.NTargetManager");
            if (manager == null) return;

            object? instance = manager.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)
                ?.GetValue(null);

            if (instance != null) Subscribe(instance);
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 悬停目标：补订阅失败（忽略）：{e.Message}");
        }
    }

    private static bool _subscribed;

    private static void Subscribe(object manager)
    {
        if (_subscribed) return;

        try
        {
            EventInfo? hovered = manager.GetType().GetEvent("CreatureHovered");
            EventInfo? unhovered = manager.GetType().GetEvent("CreatureUnhovered");

            if (hovered != null)
            {
                hovered.AddEventHandler(manager, Delegate.CreateDelegate(
                    hovered.EventHandlerType!,
                    typeof(HoverTracker).GetMethod(nameof(OnHovered), BindingFlags.NonPublic | BindingFlags.Static)!));
            }

            if (unhovered != null)
            {
                unhovered.AddEventHandler(manager, Delegate.CreateDelegate(
                    unhovered.EventHandlerType!,
                    typeof(HoverTracker).GetMethod(nameof(OnUnhovered), BindingFlags.NonPublic | BindingFlags.Static)!));
            }

            _subscribed = true;
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 悬停目标：订阅事件失败（忽略）：{e.Message}");
        }
    }

    // 参数是 NCreature 节点，用 object 接住再反射取 Entity，避免直接引用节点类型。
    private static void OnHovered(object node)
    {
        _hovered = EntityOf(node);
    }

    private static void OnUnhovered(object node)
    {
        if (ReferenceEquals(EntityOf(node), _hovered)) _hovered = null;
    }

    private static Creature? EntityOf(object node)
    {
        try
        {
            return node.GetType().GetProperty("Entity")?.GetValue(node) as Creature;
        }
        catch
        {
            return null;
        }
    }
}
