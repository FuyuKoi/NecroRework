using STS2RitsuLib.Settings;

namespace NecroRework.Settings;

/// <summary>
/// RitsuLib 属性驱动的设置页。RitsuLib 会自动扫描已加载程序集里带 [ModSettingsPage] 的类，
/// 我们不需要手动注册；每个开关的取值通过 ModDataStore 持久化，改完立刻写回静态属性。
/// 全部默认开启（关掉「重置卡牌」= 原版卡原样，关掉「拓展卡牌」= 自制卡不进池）。
/// </summary>
[ModSettingsPage("NecroRework", ModDisplayName = "Fuyu的亡灵契约师重置", SortOrder = 100,
    Title = "Fuyu的亡灵契约师重置", Description = "骨妹的卡牌重制与新卡。所有开关默认开启，改动即时生效（少数需要重开一局战斗）。")]
[ModSettingsSection("player_cards", Title = "玩家方卡牌设置", Description = "对原版卡牌的改动与扩展，运行最重要的部分", SortOrder = 10, IsCollapsible = true, StartCollapsed = false)]
[ModSettingsSection("combat", Title = "战斗机制", Description = "会影响打法的机制开关。", SortOrder = 20, IsCollapsible = true, StartCollapsed = true)]
[ModSettingsSection("ui", Title = "界面", Description = "显示相关的内容", SortOrder = 30, IsCollapsible = true, StartCollapsed = true)]
[ModSettingsSection("multiplayer", Title = "联机", Description = "多人局相关的兼容选项。", SortOrder = 40, IsCollapsible = true, StartCollapsed = true)]
[ModSettingsSection("combo", Title = "联动", Description = "和其他 mod 一起安装时的隐藏内容。", SortOrder = 50, IsCollapsible = true, StartCollapsed = true)]
public static class NecroSettings
{
    /// <summary>重置卡牌：开启时原版卡按本 mod 的重制数值/效果运行；关闭则原版卡完全保持原样。</summary>
    [ModSettingsToggle("card_reworks", "player_cards", Order = 10,
        Label = "重置卡牌",
        Description = "开启后使用重置过的骨妹卡牌")]
    public static bool CardReworks { get; set; } = true;

    /// <summary>拓展卡牌：开启时 mod 新增的卡会进入亡灵契约师卡池。</summary>
    [ModSettingsToggle("extra_cards", "player_cards", Order = 20,
        Label = "拓展卡牌",
        Description = "开启后新增的卡牌会出现在卡牌奖励中")]
    public static bool ExtraCards { get; set; } = true;

    /// <summary>最高优先级：压过其他 mod 对骨妹原版卡的改动（别人新加的卡不受影响）。</summary>
    [ModSettingsToggle("force_override", "player_cards", Order = 30,
        Label = "覆盖其他Mod",
        Description = "开启后会覆盖其他Mod对骨妹原版卡牌的修改效果")]
    public static bool ForceOverride { get; set; } = true;

    /// <summary>奥斯提 50% 分摊：关闭后「为你而死」回到原版的全额吸收。</summary>
    [ModSettingsToggle("osty_split", "combat", Order = 10,
        Label = "奥斯提分摊一半伤害",
        Description = "开启之后，奥斯提只会吸收一半的未被格挡的攻击伤害。")]
    public static bool OstySplit { get; set; } = true;

    /// <summary>药水援助奥斯提：力量/仪式类药水可以扔给奥斯提（拿起药水后点奥斯提）。</summary>
    [ModSettingsToggle("potion_osty", "combat", Order = 20,
        Label = "单机时可以把部分药水丢给奥斯提",
        Description = "开启之后，在单机游戏中可以将各种提供力量的药水丢给奥斯提")]
    public static bool PotionAssist { get; set; } = true;

    /// <summary>联机安全模式：手动开启后，把可能不同步的实现换成保守做法（默认关闭，不再按人数自动启用）。</summary>
    [ModSettingsToggle("mp_safe", "multiplayer", Order = 10,
        Label = "联机安全模式",
        Description = "如果发生不同步后再考虑开启")]
    public static bool MultiplayerSafe { get; set; } = false;

    /// <summary>意图数字显示系统总开关：红字预判 + 奥斯提分色 + 死者苏生期间的整体青色。</summary>
    [ModSettingsToggle("intent_preview", "ui", Order = 10,
        Label = "意图伤害预判",
        Description = "开启之后，敌人的攻击意图旁会显示“较为智能”的数值预测")]
    public static bool IntentPreview { get; set; } = true;

    /// <summary>卡图替换：自制卡使用我们提供的卡面，关闭则用原版的占位图。</summary>
    [ModSettingsToggle("card_art", "ui", Order = 20,
        Label = "自制卡图",
        Description = "开启之后，新增卡牌会使用特有的潦草急就卡面")]
    public static bool CardArt { get; set; } = true;

    /// <summary>
    /// 申必梦幻联动？！—— 总开关。开启时：装了玩家角色 Boss mod 就给它那 6 个亡灵契约师 Boss
    /// 装「制衡」被动（见 <c>NecroRework.BossSynergy</c>）。没装对应 mod 时这一层等于不存在。
    /// </summary>
    [ModSettingsToggle("combo_teaser", "combo", Order = 10,
        Label = "申必梦幻联动？！",
        Description = "在和某些模组共同加载之后，会产生的额外单向联动神秘效果。\n目前已联动：初始遗物进化！ 、 玩家Boss 。")]
    public static bool ComboTeaser { get; set; } = true;
}
