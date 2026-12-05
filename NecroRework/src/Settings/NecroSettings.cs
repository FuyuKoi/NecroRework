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
[ModSettingsSection("ui", Title = "界面", Description = "只影响显示，不影响平衡。", SortOrder = 30, IsCollapsible = true, StartCollapsed = true)]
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
        Description = "开启：奥斯提只吸收 50% 未被格挡的伤害（向上取整），剩下的由你承受。关闭：回到原版全额吸收。")]
    public static bool OstySplit { get; set; } = true;

    /// <summary>药水援助奥斯提：力量/仪式类药水可以扔给奥斯提（拿起药水后点奥斯提）。</summary>
    [ModSettingsToggle("potion_osty", "combat", Order = 20,
        Label = "药水可以喂奥斯提",
        Description = "开启：力量药水、仪式药水一类（会给予力量或仪式的药水）拿起后会进入选目标状态，可以点自己，也可以点奥斯提。关闭：药水回到原版用法。")]
    public static bool PotionAssist { get; set; } = true;

    /// <summary>联机安全模式：多人局里把可能不同步的实现换成保守做法。</summary>
    [ModSettingsToggle("mp_safe", "multiplayer", Order = 10,
        Label = "联机安全模式",
        Description = "多人局里自动启用：亡魂牵引不再自行重打被别的补丁跳过的牌、忧郁降费按回合去重、多重侵蚀只保留第一层。单人局不受影响。")]
    public static bool MultiplayerSafe { get; set; } = true;

    /// <summary>意图数字显示系统总开关：红字预判 + 奥斯提分色 + 死者苏生期间的整体青色。</summary>
    [ModSettingsToggle("intent_preview", "ui", Order = 10,
        Label = "意图伤害预判",
        Description = "开启：在敌人意图上显示你实际会吃到的伤害（红色）、奥斯提会吃到的部分（青色），死者苏生生效期间整个数字变青色。关闭：意图恢复原版显示。")]
    public static bool IntentPreview { get; set; } = true;

    /// <summary>卡图替换：自制卡使用我们提供的卡面，关闭则用原版的占位图。</summary>
    [ModSettingsToggle("card_art", "ui", Order = 20,
        Label = "自制卡图",
        Description = "开启：mod 新增卡使用专属卡面。关闭：显示原版的占位图（BETA）。")]
    public static bool CardArt { get; set; } = true;

    /// <summary>
    /// 申必梦幻联动？！—— 目前**没有任何实际效果**，纯粹是给后续「联动」功能占位的开关。
    /// 等某条联动真正实装后，再让它参与判定（或者直接改成按检测到的 mod 自动启用）。
    /// </summary>
    [ModSettingsToggle("combo_teaser", "combo", Order = 10,
        Label = "申必梦幻联动？！",
        Description = "和以下 mod 一起安装时，会解锁隐藏的重做与加强：《初始遗物进化！》。后续还会加入更多联动对象。目前只是个预告，开关暂时不改变任何东西。")]
    public static bool ComboTeaser { get; set; } = true;

    /// <summary>角色 Boss 联动：给玩家 Boss mod 的亡灵契约师装「制衡」被动。</summary>
    [ModSettingsToggle("boss_synergy", "combo", Order = 20,
        Label = "角色Boss联动：制衡",
        Description = "安装《玩家角色Boss》mod 时，对方的 6 个亡灵契约师 Boss 会获得「制衡」：每当她失去 20 点生命值，出击的伤害就减少 10 点并失去 1 点力量。没装那个 mod 时这个开关不起作用。")]
    public static bool BossSynergy { get; set; } = true;
}
