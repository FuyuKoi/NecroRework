using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using NecroRework.Settings;

namespace NecroRework;

/// <summary>
/// 把 localization/{语言}/{表名}.json 里的文本写进游戏对应的本地化表。
/// 文件名 = 表名：cards.json → cards 表，powers.json → powers 表，enchantments.json → enchantments 表。
/// key 用游戏的原始格式，例如 BLIGHT_STRIKE.title、DIE_FOR_YOU_POWER.description。
///
/// 另外挂一手 <see cref="LocTable.GetRawText"/> 的前缀：别的 mod（例如 Guida 卡牌拓展）
/// 也可能定义同名 key，谁最后合并谁生效，而合并时机不受我们控制——于是会出现
/// 「卡面文案是别人的、变量是我们自己的」，格式化直接失败并原样显示 {Damage:diff()}。
/// 所以只要「最高优先级」开着，我们自己的 key 一律用我们文件里的文本。
/// </summary>
[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.Init))]
internal static class LocOverrides
{
    /// <summary>key → 我们自己的文本（当前语言；缺 current 语言时用 zhs）。</summary>
    private static readonly Dictionary<string, string> Owned = new(StringComparer.Ordinal);

    /// <summary>
    /// 运行时覆盖（优先级高于 json）：给「只在装了某个联动 mod 时才换文案」的场景用，
    /// 例如初始遗物进化联动里 description 要变成 {Base}{Extra}{Evolution}。
    /// </summary>
    private static readonly Dictionary<string, string> Runtime = new(StringComparer.Ordinal);

    /// <summary>注册一条运行时文案覆盖（任何时候都能调，立刻生效）。</summary>
    internal static void SetRuntime(string key, string text)
    {
        if (string.IsNullOrEmpty(key)) return;

        Runtime[key] = text;
        Main.Log.Info($"[{Main.ModId}] 运行时文案覆盖：{key}");
    }

    private static readonly FieldInfo Translations =
        AccessTools.Field(typeof(LocTable), "_translations");

    private static readonly FieldInfo TableName =
        AccessTools.Field(typeof(LocTable), "_name");

    private static bool _preferredLoaded;

    [HarmonyPostfix]
    private static void Postfix()
    {
        try
        {
            Apply();
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 本地化注入失败: {e}");
        }

        try
        {
            InstallRawTextGuard();
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 本地化优先级补丁失败: {e}");
        }

        try
        {
            Diagnose();
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 本地化诊断失败: {e}");
        }

        try
        {
            InstallResilience();
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 本地化自愈补丁失败: {e}");
        }
    }

    /// <summary>
    /// 语言切换会整体重建 LocManager._tables（游戏在 mod 初始化之后才 SetLanguage），
    /// 我们早先写进旧表的文本会随之丢失，于是自制卡显示成 cards.XXX.title 这种原始 key。
    /// 这里在「切换语言」和「按名字取表」两处重新注入，保证任何时候表里都有我们的文本。
    /// </summary>
    private static void InstallResilience()
    {
        var harmony = new Harmony($"{Main.ModId}.locres");

        var setLanguage = AccessTools.Method(typeof(LocManager), nameof(LocManager.SetLanguage), [typeof(string)]);
        if (setLanguage != null)
            harmony.Patch(setLanguage, postfix: new HarmonyMethod(typeof(LocOverrides), nameof(SetLanguagePostfix)));

        var getTable = AccessTools.Method(typeof(LocManager), nameof(LocManager.GetTable), [typeof(string)]);
        if (getTable != null)
            harmony.Patch(getTable, postfix: new HarmonyMethod(typeof(LocOverrides), nameof(GetTablePostfix)));

        var formatted = AccessTools.Method(typeof(LocString), nameof(LocString.GetFormattedText));
        if (formatted != null)
            harmony.Patch(formatted, postfix: new HarmonyMethod(typeof(LocOverrides), nameof(GetFormattedTextPostfix)));

        Main.Log.Info($"[{Main.ModId}] 本地化自愈已挂载（语言切换/取表时重新注入）");
    }

    private static void SetLanguagePostfix()
    {
        try
        {
            Apply();
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 语言切换后重新注入失败: {e}");
        }
    }

    /// <summary>取表时自检：拿到的表实例不是我们注入过的那个，说明表被整体换过，重新注入一次。</summary>
    private static void GetTablePostfix(string name, LocTable __result)
    {
        if (_applying || __result == null) return;
        if (name is not ("cards" or "powers" or "enchantments" or "relics")) return;

        if (InjectedInto.TryGetValue(name, out var weak) && ReferenceEquals(weak.Target, __result)) return;

        try
        {
            Apply();
            Main.Log.Info($"[{Main.ModId}] 本地化自愈：{name} 表被重建，已重新注入");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 本地化自愈注入失败: {e}");
        }
    }



    /// <summary>兜底重入守卫。</summary>
    private static bool _fixingText;

    /// <summary>
    /// 最后一道兜底：如果格式化结果里还残留「表名.key」这种原始 key（说明表里没有这个键），
    /// 就把我们文件里的文本临时塞进表，再格式化一次——这样变量（{Damage:diff()} 之类）照样会被替换。
    /// </summary>
    private static void GetFormattedTextPostfix(LocString __instance, ref string __result)
    {
        if (_fixingText) return;
        if (string.IsNullOrEmpty(__result)) return;

        string tableName = __instance.LocTable;
        string key = __instance.LocEntryKey;
        if (string.IsNullOrEmpty(tableName) || string.IsNullOrEmpty(key)) return;
        if (tableName is not ("cards" or "powers" or "enchantments" or "relics")) return;
        if (!__result.Contains(tableName + "." + key, StringComparison.Ordinal)) return;

        EnsurePreferred();
        if (!Owned.TryGetValue(key, out var text) && !Runtime.TryGetValue(key, out text)) return;

        try
        {
            var table = LocManager.Instance.GetTable(tableName);
            if (Translations?.GetValue(table) is not Dictionary<string, string> dict) return;

            dict[key] = text;
            _fixingText = true;
            try
            {
                __result = __instance.GetFormattedText();
            }
            finally
            {
                _fixingText = false;
            }

            Main.Log.Warn($"[{Main.ModId}] 文本兜底：{tableName}.{key} 原本显示原始 key，已用本地文本重排");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 文本兜底失败 {tableName}.{key}: {e.Message}");
        }
    }

    /// <summary>临时诊断：确认自制卡 key 在不在表里、GetRawText 到底返回什么。</summary>
    private static void Diagnose()
    {
        var manager = LocManager.Instance;
        if (manager == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 本地化诊断：LocManager.Instance 为空");
            return;
        }

        Main.Log.Info($"[{Main.ModId}] 本地化诊断：语言={manager.Language}，Owned 之前是否已加载={_preferredLoaded}");

        foreach (string tableName in new[] { "cards", "powers" })
        {
            try
            {
                LocTable table = manager.GetTable(tableName);
                string probeKey = tableName == "cards"
                    ? "WORLDS_APART.title"
                    : "NEUROSURGE_NEXT_TURN_POWER.title";
                bool hasWorld = table.HasEntry(probeKey);
                bool hasSoul = table.HasEntry("SOUL_BARRIER.title");
                string rawWorld = "（取不到）";
                try { rawWorld = table.GetRawText(probeKey); }
                catch (Exception e) { rawWorld = "抛异常：" + e.GetType().Name; }
                Main.Log.Info($"[{Main.ModId}] 本地化诊断：表 {tableName} HasEntry({probeKey})={hasWorld} HasEntry(SOUL_BARRIER.title)={hasSoul} GetRawText={rawWorld}");
            }
            catch (Exception e)
            {
                Main.Log.Error($"[{Main.ModId}] 本地化诊断：取表 {tableName} 失败: {e.Message}");
            }
        }

        try
        {
            if (Owned.TryGetValue("WORLDS_APART.title", out var own))
                Main.Log.Info($"[{Main.ModId}] 本地化诊断：Owned 里有 WORLDS_APART.title = {own}");
            else
                Main.Log.Warn($"[{Main.ModId}] 本地化诊断：Owned 里【没有】WORLDS_APART.title（Owned 共 {Owned.Count} 条）");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 本地化诊断：查 Owned 失败: {e.Message}");
        }
    }

    /// <summary>注入过程中为 true，避免 GetTable 后置补丁重入。</summary>
    private static bool _applying;

    /// <summary>每张表「上次被我们注入过」的那个实例（语言切换会换新实例）。</summary>
    private static readonly Dictionary<string, WeakReference> InjectedInto = new(StringComparer.Ordinal);

    private static void Apply()
    {
        if (_applying) return;
        _applying = true;
        try
        {
            ApplyCore();
        }
        finally
        {
            _applying = false;
        }
    }

    private static void ApplyCore()
    {
        foreach (var lang in new[] { "zhs", "eng" })
        {
            var dir = Path.Combine(Main.ModDirectory, "localization", lang);
            if (!Directory.Exists(dir)) continue;

            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                var tableName = Path.GetFileNameWithoutExtension(file);
                var map = ReadMap(file);
                if (map is not { Count: > 0 }) continue;

                var table = LocManager.Instance.GetTable(tableName);
                if (table == null)
                {
                    Main.Log.Warn($"[{Main.ModId}] 找不到本地化表 {tableName}");
                    continue;
                }

                if (Translations?.GetValue(table) is not Dictionary<string, string> dict)
                {
                    Main.Log.Error($"[{Main.ModId}] 拿不到 {tableName} 表的 _translations 字段");
                    continue;
                }

                foreach (var kv in map)
                    dict[kv.Key] = kv.Value;

                InjectedInto[tableName] = new WeakReference(table);
                Main.Log.Info($"[{Main.ModId}] 写入 {lang}/{tableName} 文本 {map.Count} 条");
            }
        }
    }

    private static Dictionary<string, string>? ReadMap(string file)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 解析 {file} 失败: {e.Message}");
            return null;
        }
    }

    /// <summary>把当前语言的文本装进 Owned（惰性，一次性）。</summary>
    private static void EnsurePreferred()
    {
        if (_preferredLoaded) return;
        _preferredLoaded = true;

        string lang = LocManager.Instance?.Language ?? "zhs";
        var langs = new List<string> { lang };
        if (lang != "zhs") langs.Add("zhs");

        foreach (var candidate in langs)
        {
            var dir = Path.Combine(Main.ModDirectory, "localization", candidate);
            if (!Directory.Exists(dir)) continue;

            int count = 0;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                var map = ReadMap(file);
                if (map == null) continue;
                foreach (var kv in map)
                {
                    Owned[kv.Key] = kv.Value;
                    count++;
                }
            }

            if (count > 0)
            {
                Main.Log.Info($"[{Main.ModId}] 本地化优先表就绪（{candidate}，{count} 条）");
                return;
            }
        }
    }

    private static void InstallRawTextGuard()
    {
        var harmony = new Harmony($"{Main.ModId}.loc");
        var method = AccessTools.Method(typeof(LocTable), nameof(LocTable.GetRawText), [typeof(string)]);
        if (method == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 LocTable.GetRawText，跳过本地化优先补丁");
            return;
        }

        var prefix = new HarmonyMethod(typeof(LocOverrides), nameof(GetRawTextPrefix));
        // 后置补丁挂两份（最高/最低优先级各一），无论 Harmony 对 postfix 的排序方向如何，
        // 最后一个执行的一定是我们，值相同所以重复执行也无害——用来压过别的 mod 的 GetRawText postfix。
        var postfixTop = new HarmonyMethod(typeof(LocOverrides), nameof(GetRawTextPostfix)) { priority = 10000 };
        var postfixBottom = new HarmonyMethod(typeof(LocOverrides), nameof(GetRawTextPostfix)) { priority = -10000 };

        if (NecroSettings.ForceOverride)
        {
            prefix.priority = Priority.First;
            harmony.Patch(method, prefix, postfixTop);
            harmony.Patch(method, postfix: postfixBottom);
        }
        else
        {
            harmony.Patch(method, prefix);
        }

        Main.Log.Info($"[{Main.ModId}] 本地化优先补丁已挂载（priority={(NecroSettings.ForceOverride ? "First + 双向后置" : "Normal")}）");
    }

    /// <summary>我们自己的 key 一律返回我们的文本，避免被别的 mod 的本地化表盖掉。</summary>
    private static bool GetRawTextPrefix(LocTable __instance, string key, ref string __result)
    {
        if (!NecroSettings.CardReworks) return true;
        if (string.IsNullOrEmpty(key)) return true;

        // 只接管卡牌 / 能力 / 附魔 / 遗物这四张表，别的表不碰。
        var tableName = TableName?.GetValue(__instance) as string;
        if (tableName is not ("cards" or "powers" or "enchantments" or "relics")) return true;

        // 运行时覆盖优先（联动 mod 的文案在这里生效，不用改 json；不受「最高优先级」开关影响）
        if (Runtime.TryGetValue(key, out var runtimeText))
        {
            __result = runtimeText;
            return false;
        }

        if (!NecroSettings.ForceOverride) return true;

        EnsurePreferred();
        if (Owned.Count == 0) return true;
        if (!Owned.TryGetValue(key, out var text)) return true;

        __result = text;
        return false;
    }

    /// <summary>
    /// 兜住「别人用 postfix 覆盖了我们 prefix 的结果」这种情况（Guida 的卡牌拓展就是这么干的）。
    /// 两份不同优先级的同一个方法，保证其中一份最后执行。
    /// </summary>
    private static void GetRawTextPostfix(LocTable __instance, string key, ref string __result)
    {
        if (!NecroSettings.CardReworks) return;
        if (string.IsNullOrEmpty(key)) return;

        var tableName = TableName?.GetValue(__instance) as string;
        if (tableName is not ("cards" or "powers" or "enchantments" or "relics")) return;

        if (Runtime.TryGetValue(key, out var runtimeText))
        {
            __result = runtimeText;
            return;
        }

        if (!NecroSettings.ForceOverride) return;

        EnsurePreferred();
        if (Owned.Count == 0) return;
        if (!Owned.TryGetValue(key, out var text)) return;

        __result = text;
    }
}
