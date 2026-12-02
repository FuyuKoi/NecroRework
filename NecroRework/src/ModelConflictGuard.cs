using System;
using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace NecroRework;

/// <summary>
/// 撞 ID 兜底。
///
/// ModelDb.Init 会逐个 new 出所有模型；AbstractModel 的构造函数里如果发现同一个 ModelId
/// 已经注册过，就直接抛 DuplicateModelException，整个游戏卡在启动画面（玩家只能看到一只
/// 错误弹窗）。两个 mod 都很容易撞车：模型 ID 是从类名推出来的，`SharedFatePower` 这种
/// 通用名字谁都能起。
///
/// 这里在 ModelDb.Init 前把注入类型列表按 ID 去重：同一个 ID 只保留先出现的那个（保持
/// 加载顺序的确定性），其余跳过并打一条醒目的警告，游戏至少能启动。
/// 我们自己的模型应该起独一无二的名字（例如 OstySharedFatePower），不要依赖这个兜底。
/// </summary>
internal static class ModelConflictGuard
{
    public static void Install(Harmony harmony)
    {
        try
        {
            System.Reflection.MethodInfo? init = AccessTools.Method(typeof(ModelDb), nameof(ModelDb.Init), new[] { typeof(Type[]) });
            if (init == null)
            {
                Main.Log.Warn("[NecroRework] 撞 ID 兜底：没找到 ModelDb.Init，跳过");
                return;
            }

            harmony.Patch(init, prefix: new HarmonyMethod(typeof(ModelConflictGuard), nameof(InitPrefix)));
            Main.Log.Info("[NecroRework] 撞 ID 兜底：已挂载（重复 ID 会跳过后出现的那个，不再卡启动）");
        }
        catch (Exception e)
        {
            Main.Log.Warn($"[NecroRework] 撞 ID 兜底挂载失败：{e.Message}");
        }
    }

    private static bool InitPrefix(ref Type[]? injectedModelTypes)
    {
        if (injectedModelTypes == null || injectedModelTypes.Length == 0)
        {
            return true;
        }

        Dictionary<ModelId, Type> seen = new();
        List<Type> keep = new(injectedModelTypes.Length);
        int skipped = 0;

        foreach (Type type in injectedModelTypes)
        {
            ModelId id;
            try
            {
                id = ModelDb.GetId(type);
            }
            catch
            {
                keep.Add(type);
                continue;
            }

            if (seen.TryGetValue(id, out Type? first))
            {
                skipped++;
                Main.Log.Warn($"[NecroRework] 撞 ID：{id} 同时被 {Describe(first)} 和 {Describe(type)} 注册，跳过后者");
                continue;
            }

            seen[id] = type;
            keep.Add(type);
        }

        if (skipped > 0)
        {
            injectedModelTypes = keep.ToArray();
            Main.Log.Warn($"[NecroRework] 撞 ID 兜底：共跳过 {skipped} 个重复模型，游戏仍可启动（相关 mod 的内容会缺失一部分）");
        }

        return true;
    }

    private static string Describe(Type type)
    {
        try
        {
            return $"{type.FullName}（{type.Assembly.GetName().Name}）";
        }
        catch
        {
            return type.FullName ?? type.Name;
        }
    }
}
