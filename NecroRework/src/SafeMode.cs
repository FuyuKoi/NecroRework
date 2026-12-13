using System;
using System.IO;

namespace NecroRework;

/// <summary>
/// 安全模式：mod 目录下放一个 <c>safe_no_combat_hooks.flag</c>，
/// 就整体关掉我们在「进入战斗房间」时做的界面类改动（意图预览 / 意图染色 / 战斗内读数 / 能力图标节点补丁）。
/// 用来在崩溃排查或联机时先保证能玩，其它内容（卡牌数值、能力逻辑）完全不受影响。
/// </summary>
internal static class SafeMode
{
    internal const string FlagFileName = "safe_no_combat_hooks.flag";

    private static bool? _noCombatHooks;

    internal static bool NoCombatHooks
    {
        get
        {
            if (!_noCombatHooks.HasValue) _noCombatHooks = Probe();
            return _noCombatHooks.Value;
        }
    }

    private static bool Probe()
    {
        try
        {
            string dir = Path.GetDirectoryName(typeof(SafeMode).Assembly.Location) ?? string.Empty;
            if (string.IsNullOrEmpty(dir)) return false;
            bool on = File.Exists(Path.Combine(dir, FlagFileName));
            Main.Log.Info($"[{Main.ModId}] 安全模式：{(on ? "已开启（已跳过进战斗房间的界面类改动）" : "未开启")} 目录={dir}");
            return on;
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[{Main.ModId}] 安全模式：探测失败，按未开启处理：{e.Message}");
            return false;
        }
    }
}
