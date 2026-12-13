using System;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace NecroRework;

/// <summary>
/// 战斗房间初始化窗口的兼容层（默认开启，没有任何开关）。
///
/// 背景：联机进战斗房间时会崩在 Godot 原生
/// 「Parameter "delegate_handle.value" is null」（modules/mono/managed_callable.cpp:96），
/// 属于「临时 Callable 被排进延迟调用、委托先被回收」这类问题，栈里出现过 RitsuLib 的
/// RitsuMainThread.InvokeAsync。我们管不到别人的补丁，所以把自己的动作从这个窗口里让开：
/// 战斗房间刚创建的一小段时间内，我们不碰意图节点、也不向引擎排队延迟调用，
/// 画面稳定后再由既有的刷新路径补上。
/// </summary>
internal static class CompatWindow
{
    private const double WindowSeconds = 1.5;

    private static double _until;
    private static bool _logged;

    /// <summary>true = 正处在战斗房间初始化窗口里，我们的补丁应该退避。</summary>
    public static bool BackOff => Time.GetTicksMsec() * 0.001 < _until;

    public static void Install(Harmony harmony)
    {
        try
        {
            Type? room = FindRoomType();
            if (room == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 兼容层：没找到 NCombatRoom，退避不生效");
                return;
            }

            MethodInfo? hook = AccessTools.Method(room, "_Ready");
            if (hook == null) hook = AccessTools.Method(room, "SetupCombat");
            if (hook == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 兼容层：NCombatRoom 上没找到 _Ready/SetupCombat，退避不生效");
                return;
            }

            harmony.Patch(hook, postfix: new HarmonyMethod(typeof(CompatWindow), nameof(OnCombatRoomReady)));
            Main.Log.Info($"[{Main.ModId}] 兼容层已挂载：战斗房间初始化 {WindowSeconds:0.0}s 内我们的补丁退避（{room.FullName}.{hook.Name}）");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 兼容层挂载失败：{e.Message}");
        }
    }

    private static Type? FindRoomType()
    {
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch { continue; }

            foreach (Type t in types)
            {
                if (t.Name == "NCombatRoom") return t;
            }
        }

        return null;
    }

    private static void OnCombatRoomReady()
    {
        _until = Time.GetTicksMsec() * 0.001 + WindowSeconds;

        if (_logged) return;
        _logged = true;
        Main.Log.Info($"[{Main.ModId}] 兼容层：进入战斗房间初始化窗口，我们的意图/图标改动暂时让开 {WindowSeconds:0.0}s");
    }
}
