using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Combat;
using NecroRework.Powers;

namespace NecroRework;

/// <summary>
/// 能力图标。
/// 1) 自制能力没有自己的图标资源（游戏按 ID 去 atlases/power_atlas 里找，肯定找不到），
///    会把能力图标显示成空白，这里把路径重定向到原版同效果的能力图标上。
/// 2) 「为你而死」换成一张叠了 #99FF99、15% 不透明的自定义图标（mod 目录下的 die_for_you_icon.png）。
/// </summary>
internal static class PowerIcons
{
    private const string DieForYouIconFile = "die_for_you_icon.png";
    private const string DeathRhythmIconFile = "death_rhythm.png";
    private const string PullAggroIconFile = "pull_aggro_icon.png";
    private const string NecroMasteryBlockIconFile = "necro_mastery_block_icon.png";
    private const string SicEmCounterIconFile = "sic_em_counter_icon.png";
    private const string GazeNextTurnIconFile = "gaze_next_turn_icon.png";
    private const string PullFromBelowIconFile = "pull_from_below_icon.png";
    private const string FleetingMomentIconFile = "fleeting_moment_icon.png";
    private const string GhostLanternIconFile = "ghost_lantern_icon.png";
    private const string RiverOfOblivionIconFile = "river_of_oblivion_icon.png";
    private const string LifeAndDeathIconFile = "life_and_death_icon.png";
    private const string DoomWardIconFile = "doom_ward_icon.png";
    private const string BeginnerMindIconFile = "beginner_mind_icon.png";
    private const string SharedFateIconFile = "shared_fate_icon.png";
    private const string FleetingLifeIconFile = "fleeting_life_icon.png";
    private const string TurnToDustIconFile = "turn_to_dust_icon.png";
    private const string EnergyCarryIconFile = "energy_carry_icon.png";
    private const string SpilloverIconFile = "spillover_icon.png";
    private const string CaptureSpiritIconFile = "capture_spirit_icon.png";
    private const string ReanimateWardIconFile = "reanimate_ward_icon.png";
    private const string SoulGatherIconFile = "soul_gather_icon.png";
    private const string WorldBurdenIconFile = "world_burden_icon.png";
    private const string CheckAndBalanceIconFile = "check_and_balance_icon.png";

    private static Texture2D? _dieForYouIcon;
    private static bool _dieForYouIconTried;
    private static Texture2D? _deathRhythmIcon;
    private static bool _deathRhythmIconTried;
    private static Texture2D? _pullAggroIcon;
    private static bool _pullAggroIconTried;
    private static Texture2D? _necroMasteryBlockIcon;
    private static bool _necroMasteryBlockIconTried;
    private static Texture2D? _sicEmCounterIcon;
    private static bool _sicEmCounterIconTried;
    private static Texture2D? _gazeNextTurnIcon;
    private static bool _gazeNextTurnIconTried;
    private static Texture2D? _pullFromBelowIcon;
    private static bool _pullFromBelowIconTried;
    private static Texture2D? _fleetingMomentIcon;
    private static bool _fleetingMomentIconTried;
    private static Texture2D? _ghostLanternIcon;
    private static bool _ghostLanternIconTried;
    private static Texture2D? _riverOfOblivionIcon;
    private static bool _riverOfOblivionIconTried;
    private static Texture2D? _lifeAndDeathIcon;
    private static bool _lifeAndDeathIconTried;
    private static Texture2D? _worldBurdenIcon;
    private static bool _worldBurdenIconTried;
    private static Texture2D? _checkAndBalanceIcon;
    private static bool _checkAndBalanceIconTried;
    private static Texture2D? _soulGatherIcon;
    private static bool _soulGatherIconTried;
    private static Texture2D? _reanimateWardIcon;
    private static bool _reanimateWardIconTried;
    private static Texture2D? _captureSpiritIcon;
    private static bool _captureSpiritIconTried;
    private static Texture2D? _spilloverIcon;
    private static bool _spilloverIconTried;
    private static Texture2D? _doomWardIcon;
    private static Texture2D? _beginnerMindIcon;
    private static Texture2D? _sharedFateIcon;
    private static bool _doomWardIconTried;
    private static bool _beginnerMindIconTried;
    private static bool _sharedFateIconTried;
    private static Texture2D? _fleetingLifeIcon;
    private static bool _fleetingLifeIconTried;
    private static Texture2D? _turnToDustIcon;
    private static bool _turnToDustIconTried;
    private static Texture2D? _energyCarryIcon;
    private static bool _energyCarryIconTried;

    public static void Install(Harmony harmony)
    {
        var getter = AccessTools.PropertyGetter(typeof(PowerModel), "PackedIconPath");
        if (getter == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 PowerModel.PackedIconPath，自制能力将没有图标");
        }
        else
        {
            harmony.Patch(getter, postfix: new HarmonyMethod(typeof(PowerIcons), nameof(PackedIconPathPostfix)));
        }

        var iconGetter = AccessTools.PropertyGetter(typeof(PowerModel), "Icon");
        if (iconGetter == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 PowerModel.Icon，为你而死的自定义图标未生效");
        }
        else
        {
            harmony.Patch(iconGetter, postfix: new HarmonyMethod(typeof(PowerIcons), nameof(IconPostfix)));
        }

        var bigIconGetter = AccessTools.PropertyGetter(typeof(PowerModel), "BigIcon");
        if (bigIconGetter == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 找不到 PowerModel.BigIcon，为你而死的大图标未替换");
        }
        else
        {
            harmony.Patch(bigIconGetter, postfix: new HarmonyMethod(typeof(PowerIcons), nameof(BigIconPostfix)));
        }

        InstallNodeFallback(harmony);
    }

    /// <summary>
    /// 节点层兜底：有的 mod（RitsuLib / BaseLib / Act4Heart）也补了
    /// PowerModel.PackedIconPath / Icon，会把我们的前缀短路掉。
    /// 所以在能力图标节点 NPower.Reload 之后直接把贴图塞进 _icon / _powerFlash。
    /// </summary>
    private static void InstallNodeFallback(Harmony harmony)
    {
        try
        {
            var reload = AccessTools.Method(typeof(NPower), "Reload", Type.EmptyTypes);
            if (reload == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 找不到 NPower.Reload，能力图标只有模型层重定向");
                return;
            }

            _reloadMethod = reload;
            harmony.Patch(reload, postfix: new HarmonyMethod(typeof(PowerIcons), nameof(ReloadPostfix)));
            Main.Log.Info($"[{Main.ModId}] 能力图标节点层兜底已挂载");
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 能力图标节点层兜底挂载失败: {e}");
        }
    }

    private static MethodInfo? _reloadMethod;
    private static readonly HashSet<NPower> DeferredReload = new();

    // Callable 必须长期持有：以前每次 Callable.From(临时 lambda).CallDeferred()，
    // 委托句柄可能在延迟调用真正执行前就被 GC 回收，Godot 会报
    // 「Parameter "delegate_handle.value" is null」并直接崩进程。
    private static readonly Queue<NPower> PendingReload = new();
    private static Callable? _flushCallable;
    private static bool _flushQueued;

    private static AccessTools.FieldRef<NPower, TextureRect>? _iconField;
    private static AccessTools.FieldRef<NPower, CpuParticles2D>? _flashField;
    private static bool _reloadErrorLogged;

    private static void ReloadPostfix(NPower __instance)
    {
            if (!RecursionWatchdog.Enter("能力图标刷新")) return;
        PowerModel? model;
        try
        {
            model = __instance.Model;
        }
        catch (InvalidOperationException)
        {
            // 节点刚建出来就 Reload，模型还没绑上：延后一帧再来一次，不拿异常当兜底。
            DeferReload(__instance);
            return;
        }

        try
        {
            if (model == null) return;

            var icon = ResolveIcon(model);
            if (icon == null) return;

            _iconField ??= AccessTools.FieldRefAccess<NPower, TextureRect>("_icon");
            var rect = _iconField(__instance);
            if (rect != null && rect.Texture != icon) rect.Texture = icon;

            var big = ResolveBigIcon(model);
            if (big == null) return;

            _flashField ??= AccessTools.FieldRefAccess<NPower, CpuParticles2D>("_powerFlash");
            var flash = _flashField(__instance);
            if (flash != null && flash.Texture != big) flash.Texture = big;
        }
        catch (Exception e)
        {
            if (_reloadErrorLogged) return;
            _reloadErrorLogged = true;
            Main.Log.Error($"[{Main.ModId}] 能力图标节点层兜底失败（后续不再记录）: {e}");
        }
    }

    private static void DeferReload(NPower node)
    {
        if (!DeferredReload.Add(node)) return;

        PendingReload.Enqueue(node);
        if (_flushQueued) return;

        _flushQueued = true;

        // 兼容层：战斗房间初始化窗口里不向引擎排队 Callable，直接同步清队列
        if (CompatWindow.BackOff)
        {
            FlushReloads();
            return;
        }

        try
        {
            _flushCallable ??= Callable.From(FlushReloads);
            _flushCallable.Value.CallDeferred();
        }
        catch (Exception e)
        {
            _flushQueued = false;
            Main.Log.Warn($"[{Main.ModId}] 能力图标：延后刷新排队失败：{e.Message}");
        }
    }

    /// <summary>静态委托，保证 Callable 的句柄在整个进程内有效。</summary>
    private static void FlushReloads()
    {
        _flushQueued = false;

        while (PendingReload.Count > 0)
        {
            NPower node = PendingReload.Dequeue();
            DeferredReload.Remove(node);

            if (_reloadMethod == null) continue;
            if (!GodotObject.IsInstanceValid(node)) continue;

            try
            {
                _reloadMethod.Invoke(node, null);
            }
            catch (Exception e)
            {
                Main.Log.Warn($"[{Main.ModId}] 能力图标：延后刷新也没成功：{e.Message}");
            }
        }
    }

    /// <summary>自制能力 → 借用的原版能力实例；不是我们的能力就返回 null。</summary>
    private static PowerModel? VanillaPowerFor(PowerModel power) => power switch
    {
        DoomWardPower => ModelDb.Power<ArtifactPower>(),
        OstyGuardPower => ModelDb.Power<DieForYouPower>(),
        SpilloverPower => ModelDb.Power<DoomPower>(),
        EnergyCarryPower => ModelDb.Power<EnergyNextTurnPower>(),
        PullFromBelowPower => ModelDb.Power<HauntPower>(),
        RelentlessPower => ModelDb.Power<SicEmPower>(),
        CountdownReworkPower => ModelDb.Power<CountdownPower>(),
        GhostLanternPower => ModelDb.Power<SpiritOfAshPower>(),
        LifeAndDeathPower => ModelDb.Power<DoomPower>(),
        FleetingLifePower => ModelDb.Power<IntangiblePower>(),
        TurnToDustPower => ModelDb.Power<BarricadePower>(),
        CaptureSpiritStrengthDownPower => ModelDb.Power<MonarchsGazeStrengthDownPower>(),
        OstySharedFatePower => ModelDb.Power<StrengthPower>(),
        BeginnerMindPower => ModelDb.Power<CallOfTheVoidPower>(),
        DevourLifeReworkPower => ModelDb.Power<DevourLifePower>(),
        SpiritOfAshReworkPower => ModelDb.Power<SpiritOfAshPower>(),
        NecroMasteryGuardPower => ModelDb.Power<NecroMasteryPower>(),
        ReanimateWardPower => ModelDb.Power<IntangiblePower>(),
        SoulGatherPower => ModelDb.Power<ChainsOfBindingPower>(),
        RiverOfOblivionPower => ModelDb.Power<IntangiblePower>(),
        WorldBurdenPower => ModelDb.Power<DieForYouPower>(),
        CheckAndBalancePower => ModelDb.Power<CuriousPower>(),
        DeathRhythmPower => null,
        _ => null,
    };

    private static Texture2D? ResolveIcon(PowerModel power)
    {
        switch (power)
        {
            case DieForYouPower:
                return LoadDieForYouIcon();
            case DeathRhythmPower:
                return LoadCustomIcon(DeathRhythmIconFile, ref _deathRhythmIcon, ref _deathRhythmIconTried, "死亡律动");
            case OstyGuardPower:
                return LoadCustomIcon(PullAggroIconFile, ref _pullAggroIcon, ref _pullAggroIconTried, "吸引仇恨");
            case NecroMasteryGuardPower:
                return LoadCustomIcon(NecroMasteryBlockIconFile, ref _necroMasteryBlockIcon, ref _necroMasteryBlockIconTried, "亡灵精通格挡返还");
            case FleetingMomentPower:
                return LoadCustomIcon(FleetingMomentIconFile, ref _fleetingMomentIcon, ref _fleetingMomentIconTried, "飞逝");
            case PullFromBelowPower:
                return LoadCustomIcon(PullFromBelowIconFile, ref _pullFromBelowIcon, ref _pullFromBelowIconTried, "亡魂牵引");

            case SicEmCounterPower:
                return LoadCustomIcon(SicEmCounterIconFile, ref _sicEmCounterIcon, ref _sicEmCounterIconTried, "紧追不放计数器");
            case NeurosurgeNextTurnPower:
                return LoadCustomIcon(GazeNextTurnIconFile, ref _gazeNextTurnIcon, ref _gazeNextTurnIconTried, "凝望（待发）");
            case RiverOfOblivionPower:
                return LoadCustomIcon(RiverOfOblivionIconFile, ref _riverOfOblivionIcon, ref _riverOfOblivionIconTried, "相忘于川");
            case GhostLanternPower:
                return LoadCustomIcon(GhostLanternIconFile, ref _ghostLanternIcon, ref _ghostLanternIconTried, "冥灯");
            case LifeAndDeathPower:
                return LoadCustomIcon(LifeAndDeathIconFile, ref _lifeAndDeathIcon, ref _lifeAndDeathIconTried, "生与死");
            case FleetingLifePower:
                return LoadCustomIcon(FleetingLifeIconFile, ref _fleetingLifeIcon, ref _fleetingLifeIconTried, "此生渺渺");
            case TurnToDustPower:
                return LoadCustomIcon(TurnToDustIconFile, ref _turnToDustIcon, ref _turnToDustIconTried, "化作尘泥");
            case DoomWardPower:
                return LoadCustomIcon(DoomWardIconFile, ref _doomWardIcon, ref _doomWardIconTried, "灾厄免疫");
            case BeginnerMindPower:
                return LoadCustomIcon(BeginnerMindIconFile, ref _beginnerMindIcon, ref _beginnerMindIconTried, "初心");
            case OstySharedFatePower:
                return LoadCustomIcon(SharedFateIconFile, ref _sharedFateIcon, ref _sharedFateIconTried, "命运同担");
            case EnergyCarryPower:
                return LoadCustomIcon(EnergyCarryIconFile, ref _energyCarryIcon, ref _energyCarryIconTried, "延续");
            case SpilloverPower:
                return LoadCustomIcon(SpilloverIconFile, ref _spilloverIcon, ref _spilloverIconTried, "已死的维系者");
            case CaptureSpiritStrengthDownPower:
                return LoadCustomIcon(CaptureSpiritIconFile, ref _captureSpiritIcon, ref _captureSpiritIconTried, "捕捉灵魂力量下降");
            case ReanimateWardPower:
                return LoadCustomIcon(ReanimateWardIconFile, ref _reanimateWardIcon, ref _reanimateWardIconTried, "死者苏生");
            case SoulGatherPower:
                return LoadCustomIcon(SoulGatherIconFile, ref _soulGatherIcon, ref _soulGatherIconTried, "聚魂术");
            case WorldBurdenPower:
                return LoadCustomIcon(WorldBurdenIconFile, ref _worldBurdenIcon, ref _worldBurdenIconTried, "负世");
            case CheckAndBalancePower:
                return LoadCustomIcon(CheckAndBalanceIconFile, ref _checkAndBalanceIcon, ref _checkAndBalanceIconTried, "制衡");
        }

        return VanillaPowerFor(power)?.Icon;
    }

    private static Texture2D? ResolveBigIcon(PowerModel power)
    {
        switch (power)
        {
            case DieForYouPower:
                return LoadDieForYouIcon();
            case DeathRhythmPower:
                return LoadCustomIcon(DeathRhythmIconFile, ref _deathRhythmIcon, ref _deathRhythmIconTried, "死亡律动");
            case OstyGuardPower:
                return LoadCustomIcon(PullAggroIconFile, ref _pullAggroIcon, ref _pullAggroIconTried, "吸引仇恨");
            case NecroMasteryGuardPower:
                return LoadCustomIcon(NecroMasteryBlockIconFile, ref _necroMasteryBlockIcon, ref _necroMasteryBlockIconTried, "亡灵精通格挡返还");
            case FleetingMomentPower:
                return LoadCustomIcon(FleetingMomentIconFile, ref _fleetingMomentIcon, ref _fleetingMomentIconTried, "飞逝");
            case PullFromBelowPower:
                return LoadCustomIcon(PullFromBelowIconFile, ref _pullFromBelowIcon, ref _pullFromBelowIconTried, "亡魂牵引");

            case SicEmCounterPower:
                return LoadCustomIcon(SicEmCounterIconFile, ref _sicEmCounterIcon, ref _sicEmCounterIconTried, "紧追不放计数器");
            case NeurosurgeNextTurnPower:
                return LoadCustomIcon(GazeNextTurnIconFile, ref _gazeNextTurnIcon, ref _gazeNextTurnIconTried, "凝望（待发）");
            case RiverOfOblivionPower:
                return LoadCustomIcon(RiverOfOblivionIconFile, ref _riverOfOblivionIcon, ref _riverOfOblivionIconTried, "相忘于川");
            case GhostLanternPower:
                return LoadCustomIcon(GhostLanternIconFile, ref _ghostLanternIcon, ref _ghostLanternIconTried, "冥灯");
            case LifeAndDeathPower:
                return LoadCustomIcon(LifeAndDeathIconFile, ref _lifeAndDeathIcon, ref _lifeAndDeathIconTried, "生与死");
            case FleetingLifePower:
                return LoadCustomIcon(FleetingLifeIconFile, ref _fleetingLifeIcon, ref _fleetingLifeIconTried, "此生渺渺");
            case TurnToDustPower:
                return LoadCustomIcon(TurnToDustIconFile, ref _turnToDustIcon, ref _turnToDustIconTried, "化作尘泥");
            case DoomWardPower:
                return LoadCustomIcon(DoomWardIconFile, ref _doomWardIcon, ref _doomWardIconTried, "灾厄免疫");
            case BeginnerMindPower:
                return LoadCustomIcon(BeginnerMindIconFile, ref _beginnerMindIcon, ref _beginnerMindIconTried, "初心");
            case OstySharedFatePower:
                return LoadCustomIcon(SharedFateIconFile, ref _sharedFateIcon, ref _sharedFateIconTried, "命运同担");
            case EnergyCarryPower:
                return LoadCustomIcon(EnergyCarryIconFile, ref _energyCarryIcon, ref _energyCarryIconTried, "延续");
            case SpilloverPower:
                return LoadCustomIcon(SpilloverIconFile, ref _spilloverIcon, ref _spilloverIconTried, "已死的维系者");
            case CaptureSpiritStrengthDownPower:
                return LoadCustomIcon(CaptureSpiritIconFile, ref _captureSpiritIcon, ref _captureSpiritIconTried, "捕捉灵魂力量下降");
            case ReanimateWardPower:
                return LoadCustomIcon(ReanimateWardIconFile, ref _reanimateWardIcon, ref _reanimateWardIconTried, "死者苏生");
            case SoulGatherPower:
                return LoadCustomIcon(SoulGatherIconFile, ref _soulGatherIcon, ref _soulGatherIconTried, "聚魂术");
            case WorldBurdenPower:
                return LoadCustomIcon(WorldBurdenIconFile, ref _worldBurdenIcon, ref _worldBurdenIconTried, "负世");
            case CheckAndBalancePower:
                return LoadCustomIcon(CheckAndBalanceIconFile, ref _checkAndBalanceIcon, ref _checkAndBalanceIconTried, "制衡");
        }

        return VanillaPowerFor(power)?.BigIcon;
    }

    public static void PackedIconPathPostfix(object __instance, ref string __result)
    {
        try
        {
            switch (__instance)
            {
                case DoomWardPower:
                    __result = ModelDb.Power<ArtifactPower>().PackedIconPath;
                    break;
                case OstyGuardPower:
                    __result = ModelDb.Power<DieForYouPower>().PackedIconPath;
                    break;
                case SpilloverPower:
                    __result = ModelDb.Power<DoomPower>().PackedIconPath;
                    break;
                case PullFromBelowPower:
                    __result = ModelDb.Power<HauntPower>().PackedIconPath;
                    break;
                case RelentlessPower:
                    // 用原版「紧追不放」能力（SicEmPower）的图标
                    __result = ModelDb.Power<SicEmPower>().PackedIconPath;
                    break;
                case SicEmCounterPower:
                    // 用遗物「异蛇之眼？？？」的问号当计数器图标
                    __result = ModelDb.Relic<FakeSneckoEye>().PackedIconPath;
                    break;
                case CountdownReworkPower:
                    __result = ModelDb.Power<CountdownPower>().PackedIconPath;
                    break;
                case GhostLanternPower:
                    __result = ModelDb.Power<SpiritOfAshPower>().PackedIconPath;
                    break;
                case FleetingMomentPower:
                    // 飞逝：暂时借「灰烬之灵」的图标（都是「消耗时触发」的能力）
                    __result = ModelDb.Power<SpiritOfAshPower>().PackedIconPath;
                    break;
                // 捕捉灵魂力量下降：改用专属图标（见 ResolveIcon / IconPostfix）
                case OstySharedFatePower:
                    // 命运同担同步的是力量，直接用「力量」的图标
                    __result = ModelDb.Power<StrengthPower>().PackedIconPath;
                    break;
                case BeginnerMindPower:
                    // 初心借用「灾厄之种」这类回合开始型能力的外观，用原版「预谋」图标
                    __result = ModelDb.Power<CallOfTheVoidPower>().PackedIconPath;
                    break;
                case DevourLifeReworkPower:
                    __result = ModelDb.Power<DevourLifePower>().PackedIconPath;
                    break;
                case SpiritOfAshReworkPower:
                    __result = ModelDb.Power<SpiritOfAshPower>().PackedIconPath;
                    break;
                case FleetingLifePower:
                    // 此生渺渺给的是无实体，借用「无实体」的图标
                    __result = ModelDb.Power<IntangiblePower>().PackedIconPath;
                    break;
                case NecroMasteryGuardPower:
                    // 亡灵精通的附赠能力，和本体共用图标
                    __result = ModelDb.Power<NecroMasteryPower>().PackedIconPath;
                    break;

                // 死者苏生：改用专属图标（见 ResolveIcon / IconPostfix）

                // 聚魂术：改用专属图标（见 ResolveIcon / IconPostfix）

                case RiverOfOblivionPower:
                    // 相忘于川：借用「无实体」图标
                    __result = ModelDb.Power<IntangiblePower>().PackedIconPath;
                    break;

                // 负世：改用专属图标（见 ResolveIcon / IconPostfix）

                case TurnToDustPower:
                    // 化作尘泥：借「壁垒」的图标（都跟格挡有关）
                    __result = ModelDb.Power<BarricadePower>().PackedIconPath;
                    break;
            }
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 重定向能力图标失败: {e}");
        }
    }

    public static void IconPostfix(object __instance, ref Texture2D __result)
    {
        switch (__instance)
        {
            case DieForYouPower:
            {
                var icon = LoadDieForYouIcon();
                if (icon != null) __result = icon;
                break;
            }
            case DeathRhythmPower:
            {
                var icon = LoadCustomIcon(DeathRhythmIconFile, ref _deathRhythmIcon, ref _deathRhythmIconTried, "死亡律动");
                if (icon != null) __result = icon;
                break;
            }
            case OstyGuardPower:
            {
                var icon = LoadCustomIcon(PullAggroIconFile, ref _pullAggroIcon, ref _pullAggroIconTried, "吸引仇恨");
                if (icon != null) __result = icon;
                break;
            }
            case NecroMasteryGuardPower:
            {
                var icon = LoadCustomIcon(NecroMasteryBlockIconFile, ref _necroMasteryBlockIcon, ref _necroMasteryBlockIconTried, "亡灵精通格挡返还");
                if (icon != null) __result = icon;
                break;
            }
            case FleetingMomentPower:
            {
                var icon = LoadCustomIcon(FleetingMomentIconFile, ref _fleetingMomentIcon, ref _fleetingMomentIconTried, "飞逝");
                if (icon != null) __result = icon;
                break;
            }
            case PullFromBelowPower:
            {
                var icon = LoadCustomIcon(PullFromBelowIconFile, ref _pullFromBelowIcon, ref _pullFromBelowIconTried, "亡魂牵引");
                if (icon != null) __result = icon;
                break;
            }

            case SicEmCounterPower:
            {
                var icon = LoadCustomIcon(SicEmCounterIconFile, ref _sicEmCounterIcon, ref _sicEmCounterIconTried, "紧追不放计数器");
                if (icon != null) __result = icon;
                break;
            }
            case NeurosurgeNextTurnPower:
            {
                var icon = LoadCustomIcon(GazeNextTurnIconFile, ref _gazeNextTurnIcon, ref _gazeNextTurnIconTried, "凝望（待发）");
                if (icon != null) __result = icon;
                break;
            }
            case RiverOfOblivionPower:
            {
                var icon = LoadCustomIcon(RiverOfOblivionIconFile, ref _riverOfOblivionIcon, ref _riverOfOblivionIconTried, "相忘于川");
                if (icon != null) __result = icon;
                break;
            }
            case GhostLanternPower:
            {
                var icon = LoadCustomIcon(GhostLanternIconFile, ref _ghostLanternIcon, ref _ghostLanternIconTried, "冥灯");
                if (icon != null) __result = icon;
                break;
            }
            case DoomWardPower:
            {
                var icon = LoadCustomIcon(DoomWardIconFile, ref _doomWardIcon, ref _doomWardIconTried, "灾厄免疫");
                if (icon != null) __result = icon;
                break;
            }
            case BeginnerMindPower:
            {
                var icon = LoadCustomIcon(BeginnerMindIconFile, ref _beginnerMindIcon, ref _beginnerMindIconTried, "初心");
                if (icon != null) __result = icon;
                break;
            }
            case OstySharedFatePower:
            {
                var icon = LoadCustomIcon(SharedFateIconFile, ref _sharedFateIcon, ref _sharedFateIconTried, "命运同担");
                if (icon != null) __result = icon;
                break;
            }
            case EnergyCarryPower:
            {
                var icon = LoadCustomIcon(EnergyCarryIconFile, ref _energyCarryIcon, ref _energyCarryIconTried, "延续");
                if (icon != null) __result = icon;
                break;
            }
            case SpilloverPower:
            {
                var icon = LoadCustomIcon(SpilloverIconFile, ref _spilloverIcon, ref _spilloverIconTried, "已死的维系者");
                if (icon != null) __result = icon;
                break;
            }
            case CaptureSpiritStrengthDownPower:
            {
                var icon = LoadCustomIcon(CaptureSpiritIconFile, ref _captureSpiritIcon, ref _captureSpiritIconTried, "捕捉灵魂力量下降");
                if (icon != null) __result = icon;
                break;
            }
            case ReanimateWardPower:
            {
                var icon = LoadCustomIcon(ReanimateWardIconFile, ref _reanimateWardIcon, ref _reanimateWardIconTried, "死者苏生");
                if (icon != null) __result = icon;
                break;
            }
            case SoulGatherPower:
            {
                var icon = LoadCustomIcon(SoulGatherIconFile, ref _soulGatherIcon, ref _soulGatherIconTried, "聚魂术");
                if (icon != null) __result = icon;
                break;
            }
            case WorldBurdenPower:
            {
                var icon = LoadCustomIcon(WorldBurdenIconFile, ref _worldBurdenIcon, ref _worldBurdenIconTried, "负世");
                if (icon != null) __result = icon;
                break;
            }
            case CheckAndBalancePower:
            {
                var icon = LoadCustomIcon(CheckAndBalanceIconFile, ref _checkAndBalanceIcon, ref _checkAndBalanceIconTried, "制衡");
                if (icon != null) __result = icon;
                break;
            }
            case LifeAndDeathPower:
            {
                var icon = LoadCustomIcon(LifeAndDeathIconFile, ref _lifeAndDeathIcon, ref _lifeAndDeathIconTried, "生与死");
                if (icon != null) __result = icon;
                break;
            }
            case FleetingLifePower:
            {
                var icon = LoadCustomIcon(FleetingLifeIconFile, ref _fleetingLifeIcon, ref _fleetingLifeIconTried, "此生渺渺");
                if (icon != null) __result = icon;
                break;
            }
            case TurnToDustPower:
            {
                var icon = LoadCustomIcon(TurnToDustIconFile, ref _turnToDustIcon, ref _turnToDustIconTried, "化作尘泥");
                if (icon != null) __result = icon;
                break;
            }
        }

        // 统一兜底（这是「图标动画用错/丢失图标」的修复点）：
        // 原版 getter 在找不到我们这张自制能力的图集时会返回 MissingIconPath 的「丢失图标」贴图，
        // 它**不是 null**，所以旧写法 `if (__result == null)` 永远不触发，
        // 于是打出能力时那段「大图标缩小消失」的动画就会显示成丢失图标（倒数计时就是典型）。
        // 现在不再看 null，而是：有自制图就用自制图；没有就整套借原版对应能力的图标。
        if (__instance is PowerModel model)
        {
            Texture2D? customIcon = ResolveIcon(model);
            if (customIcon != null)
            {
                __result = customIcon;
            }
            else
            {
                PowerModel? vanilla = VanillaPowerFor(model);
                if (vanilla != null && !ReferenceEquals(vanilla, model) && vanilla.Icon != null)
                {
                    __result = vanilla.Icon;
                }
            }
        }
    }

    public static void BigIconPostfix(object __instance, ref Texture2D __result)
    {
        switch (__instance)
        {
            case DieForYouPower:
            {
                var icon = LoadDieForYouIcon();
                if (icon != null) __result = icon;
                break;
            }
            case DeathRhythmPower:
            {
                var icon = LoadCustomIcon(DeathRhythmIconFile, ref _deathRhythmIcon, ref _deathRhythmIconTried, "死亡律动");
                if (icon != null) __result = icon;
                break;
            }
            case OstyGuardPower:
            {
                var icon = LoadCustomIcon(PullAggroIconFile, ref _pullAggroIcon, ref _pullAggroIconTried, "吸引仇恨");
                if (icon != null) __result = icon;
                break;
            }
            case NecroMasteryGuardPower:
            {
                var icon = LoadCustomIcon(NecroMasteryBlockIconFile, ref _necroMasteryBlockIcon, ref _necroMasteryBlockIconTried, "亡灵精通格挡返还");
                if (icon != null) __result = icon;
                break;
            }
            case FleetingMomentPower:
            {
                var icon = LoadCustomIcon(FleetingMomentIconFile, ref _fleetingMomentIcon, ref _fleetingMomentIconTried, "飞逝");
                if (icon != null) __result = icon;
                break;
            }
            case PullFromBelowPower:
            {
                var icon = LoadCustomIcon(PullFromBelowIconFile, ref _pullFromBelowIcon, ref _pullFromBelowIconTried, "亡魂牵引");
                if (icon != null) __result = icon;
                break;
            }

            case SicEmCounterPower:
            {
                var icon = LoadCustomIcon(SicEmCounterIconFile, ref _sicEmCounterIcon, ref _sicEmCounterIconTried, "紧追不放计数器");
                if (icon != null) __result = icon;
                break;
            }
            case NeurosurgeNextTurnPower:
            {
                var icon = LoadCustomIcon(GazeNextTurnIconFile, ref _gazeNextTurnIcon, ref _gazeNextTurnIconTried, "凝望（待发）");
                if (icon != null) __result = icon;
                break;
            }
            case RiverOfOblivionPower:
            {
                var icon = LoadCustomIcon(RiverOfOblivionIconFile, ref _riverOfOblivionIcon, ref _riverOfOblivionIconTried, "相忘于川");
                if (icon != null) __result = icon;
                break;
            }
            case GhostLanternPower:
            {
                var icon = LoadCustomIcon(GhostLanternIconFile, ref _ghostLanternIcon, ref _ghostLanternIconTried, "冥灯");
                if (icon != null) __result = icon;
                break;
            }
            case DoomWardPower:
            {
                var icon = LoadCustomIcon(DoomWardIconFile, ref _doomWardIcon, ref _doomWardIconTried, "灾厄免疫");
                if (icon != null) __result = icon;
                break;
            }
            case BeginnerMindPower:
            {
                var icon = LoadCustomIcon(BeginnerMindIconFile, ref _beginnerMindIcon, ref _beginnerMindIconTried, "初心");
                if (icon != null) __result = icon;
                break;
            }
            case OstySharedFatePower:
            {
                var icon = LoadCustomIcon(SharedFateIconFile, ref _sharedFateIcon, ref _sharedFateIconTried, "命运同担");
                if (icon != null) __result = icon;
                break;
            }
            case EnergyCarryPower:
            {
                var icon = LoadCustomIcon(EnergyCarryIconFile, ref _energyCarryIcon, ref _energyCarryIconTried, "延续");
                if (icon != null) __result = icon;
                break;
            }
            case SpilloverPower:
            {
                var icon = LoadCustomIcon(SpilloverIconFile, ref _spilloverIcon, ref _spilloverIconTried, "已死的维系者");
                if (icon != null) __result = icon;
                break;
            }
            case CaptureSpiritStrengthDownPower:
            {
                var icon = LoadCustomIcon(CaptureSpiritIconFile, ref _captureSpiritIcon, ref _captureSpiritIconTried, "捕捉灵魂力量下降");
                if (icon != null) __result = icon;
                break;
            }
            case ReanimateWardPower:
            {
                var icon = LoadCustomIcon(ReanimateWardIconFile, ref _reanimateWardIcon, ref _reanimateWardIconTried, "死者苏生");
                if (icon != null) __result = icon;
                break;
            }
            case SoulGatherPower:
            {
                var icon = LoadCustomIcon(SoulGatherIconFile, ref _soulGatherIcon, ref _soulGatherIconTried, "聚魂术");
                if (icon != null) __result = icon;
                break;
            }
            case WorldBurdenPower:
            {
                var icon = LoadCustomIcon(WorldBurdenIconFile, ref _worldBurdenIcon, ref _worldBurdenIconTried, "负世");
                if (icon != null) __result = icon;
                break;
            }
            case CheckAndBalancePower:
            {
                var icon = LoadCustomIcon(CheckAndBalanceIconFile, ref _checkAndBalanceIcon, ref _checkAndBalanceIconTried, "制衡");
                if (icon != null) __result = icon;
                break;
            }
            case LifeAndDeathPower:
            {
                var icon = LoadCustomIcon(LifeAndDeathIconFile, ref _lifeAndDeathIcon, ref _lifeAndDeathIconTried, "生与死");
                if (icon != null) __result = icon;
                break;
            }
            case FleetingLifePower:
            {
                var icon = LoadCustomIcon(FleetingLifeIconFile, ref _fleetingLifeIcon, ref _fleetingLifeIconTried, "此生渺渺");
                if (icon != null) __result = icon;
                break;
            }
            case TurnToDustPower:
            {
                var icon = LoadCustomIcon(TurnToDustIconFile, ref _turnToDustIcon, ref _turnToDustIconTried, "化作尘泥");
                if (icon != null) __result = icon;
                break;
            }
        }

        // 同上：大图标也必须在「拿到的是丢失图标贴图」时照样换成可用图标，
        // 否则打出能力时的缩小动画就是一片丢失图标。
        if (__instance is PowerModel model)
        {
            Texture2D? customIcon = ResolveBigIcon(model);
            if (customIcon != null)
            {
                __result = customIcon;
            }
            else
            {
                PowerModel? vanilla = VanillaPowerFor(model);
                if (vanilla != null && !ReferenceEquals(vanilla, model) && vanilla.BigIcon != null)
                {
                    __result = vanilla.BigIcon;
                }
            }
        }
    }

    /// <summary>懒加载 mod 目录下的自定义图标；读不到就沿用原版图标。</summary>
    private static Texture2D? LoadDieForYouIcon()
    {
        return LoadCustomIcon(DieForYouIconFile, ref _dieForYouIcon, ref _dieForYouIconTried, "为你而死");
    }

    private static Texture2D? LoadCustomIcon(string fileName, ref Texture2D? cache, ref bool tried, string what)
    {
        Texture2D? embedded = EmbeddedAssets.TryLoad(fileName);
        if (embedded != null) return embedded;

        if (tried) return cache;
        tried = true;

        try
        {
            var path = Path.Combine(Main.ModDirectory, fileName);
            if (!File.Exists(path))
            {
                Main.Log.Warn($"[{Main.ModId}] 找不到 {path}，{what}继续用原版图标");
                return null;
            }

            var image = Image.LoadFromFile(path);
            if (image == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 读取 {path} 失败，{what}继续用原版图标");
                return null;
            }

            cache = ImageTexture.CreateFromImage(image);
        }
        catch (Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 加载{what}图标失败: {e}");
        }

        return cache;
    }
}
