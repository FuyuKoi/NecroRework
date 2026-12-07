using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using NecroRework.Cards;

namespace NecroRework;

/// <summary>
/// 与「随机数预测 / RandomForeseer」的联动：让「万事皆空」也能像添柴那样
/// 在出牌前把「会烧出什么牌」显示出来。
///
/// 对方没有对外注册接口（内部 <c>CardOnPlayMirrors.Registry</c> 是 private 的
/// <c>MethodMirrorRegistry&lt;CardModel, CardOnPlayMirrorContext&gt;</c>，逐张卡硬编码 Register），
/// 所以这里全走反射：
///   1. 取到 Registry 字段；
///   2. 用表达式树现造一个 <c>Action&lt;AllIsVoid, CardOnPlayMirrorContext&gt;</c> 委托，
///      指向本类的 <see cref="Mirror(object, object)"/>；
///   3. 通过 Registry.Register&lt;AllIsVoid&gt;(委托) 注册进去。
/// 任何一步失败只打日志、绝不抛异常（没装这个 mod 时完全没影响）。
/// </summary>
internal static class RandomForeseerCompat
{
    private const string MirrorsType = "RandomForeseer.InCombat.Mirrors.Cards.OnPlay.CardOnPlayMirrors";
    private const string GenerationExtType = "RandomForeseer.InCombat.Extensions.CombatCardGenerationExtensions";

    private static Type? _ctxType;
    private static MethodInfo? _getForCombat;
    private static MethodInfo? _getDistinctForCombat;
    private static MethodInfo? _exhaust;
    private static MethodInfo? _addGenerated;

    internal static bool Installed { get; private set; }

    private static bool _retryHooked;

    private static bool _mirrorCalled;

    private static Harmony? _harmony;

    /// <summary>
    /// 先试一次；没探测到就挂一个「战斗开始时再试」的补丁。
    /// RandomForeseer 的初始化比我们晚，启动时它的类型还不存在，所以必须延迟到能看见它的时候。
    /// </summary>
    public static void Install(Harmony harmony)
    {
        _harmony = harmony;
        if (TryInstall()) return;

        if (_retryHooked) return;
        try
        {
            MethodInfo? beforeStart = AccessTools.Method(typeof(Hook), "BeforeCombatStart");
            if (beforeStart != null)
            {
                harmony.Patch(beforeStart, postfix: new HarmonyMethod(typeof(RandomForeseerCompat), nameof(RetryPostfix)));
                _retryHooked = true;
                Main.Log.Info($"[{Main.ModId}] 随机数预测：本次启动没看到它，改为第一次战斗开始时再试一次");
            }
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 随机数预测：延迟探测挂载失败：{ex.Message}");
        }
    }

    /// <summary>战斗开始时再试一次；成功后就退休，不再重复。</summary>
    private static void RetryPostfix()
    {
        if (Installed) return;
        TryInstall();
    }

    private static bool TryInstall()
    {
        if (Installed) return true;
        try
        {
            Type? mirrors = AccessTools.TypeByName(MirrorsType);
            if (mirrors == null) return false;

            FieldInfo? registryField = mirrors.GetField("Registry", BindingFlags.Static | BindingFlags.NonPublic);
            object? registry = registryField?.GetValue(null);
            if (registry == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 随机数预测：拿不到 Registry 字段，联动关闭");
                return false;
            }

            Type registryType = registry.GetType();
            Type[] args = registryType.GetGenericArguments();
            if (args.Length != 2)
            {
                Main.Log.Warn($"[{Main.ModId}] 随机数预测：Registry 泛型参数不对（{registryType}），联动关闭");
                return false;
            }

            _ctxType = args[1];

            MethodInfo? registerOpen = registryType.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Register" && m.IsGenericMethodDefinition
                                     && m.GetParameters().Length == 1);
            if (registerOpen == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 随机数预测：Registry 没有 Register 方法，联动关闭");
                return false;
            }

            // (T card, TCtx ctx) => Mirror*((object)card, (object)ctx)
            MethodInfo? mirror = typeof(RandomForeseerCompat)
                .GetMethod(nameof(Mirror), BindingFlags.Static | BindingFlags.NonPublic);
            if (mirror == null) return false;

            if (!TryRegister(registerOpen, registry, typeof(AllIsVoid), mirror)) return false;

            // 虚空之唤：三选一那 3 张虚无牌也是随机抽的，一并接进来
            MethodInfo? mirrorVoid = typeof(RandomForeseerCompat)
                .GetMethod(nameof(MirrorVoid), BindingFlags.Static | BindingFlags.NonPublic);
            if (mirrorVoid != null)
            {
                TryRegister(registerOpen, registry,
                    typeof(MegaCrit.Sts2.Core.Models.Cards.CallOfTheVoid), mirrorVoid);
            }

            // 它在构造 Registry 时就把「哪张牌有镜像」缓存下来了，晚注册必须主动失效缓存，
            // 否则新注册的牌查不到（CanMirror 依旧 false，界面上就不显示预测）。
            try
            {
                MethodInfo? invalidate = mirrors.GetMethod("InvalidateLookupCache",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                invalidate?.Invoke(null, null);
            }
            catch (Exception ex)
            {
                Main.Log.Warn($"[{Main.ModId}] 随机数预测：失效镜像缓存失败：{ex.Message}");
            }

            Type? genExt = AccessTools.TypeByName(GenerationExtType);
            _getForCombat = genExt?.GetMethods(BindingFlags.Static | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "GetForCombat" && m.GetParameters().Length == 4);

            // 虚空之唤要的是「同池抽 3 张不重复」，优先用它扩展里的同名方法，其次用原版 CardFactory
            _getDistinctForCombat = genExt?.GetMethods(BindingFlags.Static | BindingFlags.Public)
                .Where(m => m.Name == "GetDistinctForCombat")
                .OrderByDescending(m => m.GetParameters().Length)
                .FirstOrDefault()
                ?? typeof(CardFactory).GetMethods(BindingFlags.Static | BindingFlags.Public)
                    .Where(m => m.Name == "GetDistinctForCombat" && m.GetParameters().Length == 4)
                    .FirstOrDefault();

            Installed = true;
            Main.Log.Info($"[{Main.ModId}] 随机数预测：已注册「万事皆空」的出牌镜像（会显示烧出什么牌）");

            // 顺手修卡面右下角那个「来源图标」：它取卡图的路子是
            // `ResourceLoader.Exists(card.PortraitPath)`，我们的自制卡 PortraitPath 指向图集里不存在的条目，
            // 于是 GetCardIcon 返回 null → 它兜底用「力量」图标（就是你在万事皆空角落看到的红剑）。
            PatchSourceIcon();
            return true;
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 随机数预测联动失败（不影响正常游戏）：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 修「预测来源图标」的卡图：对方 <c>PredictionSourceIcon.GetCardIcon(CardModel)</c> 先判
    /// <c>ResourceLoader.Exists(card.PortraitPath)</c>，我们的自制卡 PortraitPath 指向图集里不存在的条目
    /// （真图是运行时从 png 读的），于是它返回 null，最后兜底成 <c>StrengthPower</c> 的图标。
    /// 这里补一个 prefix：PortraitPath 不存在、但 <c>Portrait</c> 拿得到图时，直接返回我们那张图。
    /// </summary>
    private static void PatchSourceIcon()
    {
        Type? iconType = AccessTools.TypeByName("RandomForeseer.Common.PredictionSourceIcon");
        MethodInfo? getCardIcon = iconType == null ? null
            : AccessTools.Method(iconType, "GetCardIcon", [typeof(CardModel)]);
        if (getCardIcon == null)
        {
            Main.Log.Warn($"[{Main.ModId}] 随机数预测：没找到来源图标的取图方法，角落图标仍会是力量");
            return;
        }

        _harmony?.Patch(getCardIcon,
            prefix: new HarmonyMethod(typeof(RandomForeseerCompat), nameof(GetCardIconPrefix)));
        Main.Log.Info($"[{Main.ModId}] 随机数预测：来源图标改用自制卡图（不再兜底成力量图标）");
    }

    /// <summary>只在「原版那条路找不到图」时才接管，原版卡一律走原逻辑。</summary>
    private static bool GetCardIconPrefix(CardModel card, ref Texture2D? __result)
    {
        if (card == null) return true;
        if (ResourceLoader.Exists(card.PortraitPath, "")) return true;

        Texture2D? portrait = card.Portrait;
        if (portrait == null) return true;

        __result = portrait;
        return false;
    }

    /// <summary>
    /// 把「某张卡的出牌镜像」注册进对方的 Registry：
    /// 用表达式树现造 <c>Action&lt;TCard, TCtx&gt;</c>，body 里把两个参数装箱后转调
    /// <paramref name="mirror"/>（签名是 <c>(object card, object ctx)</c>）。
    /// </summary>
    private static bool TryRegister(MethodInfo registerOpen, object registry, Type cardType, MethodInfo mirror)
    {
        try
        {
            if (_ctxType == null) return false;

            var pCard = System.Linq.Expressions.Expression.Parameter(cardType, "card");
            var pCtx = System.Linq.Expressions.Expression.Parameter(_ctxType, "context");
            var body = System.Linq.Expressions.Expression.Call(
                mirror,
                System.Linq.Expressions.Expression.Convert(pCard, typeof(object)),
                System.Linq.Expressions.Expression.Convert(pCtx, typeof(object)));

            Type delegateType = typeof(Action<,>).MakeGenericType(cardType, _ctxType);
            Delegate del = System.Linq.Expressions.Expression
                .Lambda(delegateType, body, pCard, pCtx)
                .Compile();

            registerOpen.MakeGenericMethod(cardType).Invoke(registry, [del]);
            Main.Log.Info($"[{Main.ModId}] 随机数预测：已注册 {cardType.Name} 的出牌镜像");
            return true;
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 随机数预测：注册 {cardType.Name} 镜像失败（忽略）：{ex.Message}");
            return false;
        }
    }

    /// <summary>对方的出牌镜像回调：把「烧掉手牌 → 生成等量随机牌」这套结果喂给它的模拟器。</summary>
    private static void Mirror(object cardObject, object context)
    {
        try
        {
            if (cardObject is not AllIsVoid card || context == null) return;

            if (!_mirrorCalled)
            {
                _mirrorCalled = true;
                Main.Log.Info($"[{Main.ModId}] 万事皆空预测：镜像已被随机数预测调用（说明注册生效，后续只差界面显示）");
            }

            object? ownerState = context.GetType().GetProperty("OwnerState")?.GetValue(context);
            object? hand = ownerState?.GetType().GetProperty("Hand")?.GetValue(ownerState);
            object? cards = hand?.GetType().GetProperty("Cards")?.GetValue(hand);
            if (cards is not IEnumerable handCards) return;

            object? simulator = context.GetType().GetProperty("Simulator")?.GetValue(context);
            if (simulator == null) return;

            _exhaust ??= simulator.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Exhaust" && m.GetParameters().Length == 2);
            if (_exhaust == null) return;

            List<object> handList = handCards.Cast<object>().ToList();
            foreach (object predicted in handList)
            {
                _exhaust.Invoke(simulator, [predicted, true]);
            }

            int count = handList.Count;
            if (count <= 0) return;

            Player? owner = card.Owner;
            if (owner == null) return;

            // 生成等量的随机牌（走它自己的 GetForCombat 扩展，随机流才跟真实结算一致）
            object? rng = context.GetType().GetProperty("Rng")?.GetValue(context)
                          ?? context.GetType().GetProperty("CardGenerationRng")?.GetValue(context);
            object? rngStream = rng?.GetType().GetProperty("CombatCardGeneration")?.GetValue(rng) ?? rng;
            if (_getForCombat == null || rngStream == null) return;

            List<CardModel> pool = owner.Character.CardPool
                .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
                .ToList();

            object? generated = _getForCombat.Invoke(null, [pool, owner, count, rngStream]);
            if (generated == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 万事皆空预测：GetForCombat 返回空");
                return;
            }

            // 它要的是 IReadOnlyList<PredictedCard>，GetForCombat 给的是惰性 IEnumerable，必须先实体化
            generated = ToPredictedList(generated);
            if (generated == null) return;

            _addGenerated ??= simulator.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "AddGeneratedCardsToCombat" && m.GetParameters().Length >= 3);
            if (_addGenerated == null)
            {
                Main.Log.Warn($"[{Main.ModId}] 万事皆空预测：模拟器没有 AddGeneratedCardsToCombat");
                return;
            }

            _addGenerated.Invoke(simulator, BuildArgs(_addGenerated,
                [generated, PileType.Hand, owner, CardPilePosition.Bottom]));
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 万事皆空预测镜像出错（忽略）：{ex.Message}");
        }
    }

    /// <summary>
    /// 虚空之唤的镜像：真实效果是「从虚无牌池里随机抽 3 张不同牌让你挑一张」，
    /// 这里用对方的模拟随机流抽同样 3 张，并把它们摆进模拟手牌，让预测面板能看见。
    /// （预测面板没有「三选一」这个概念，所以按「3 张都进手牌」展示，属于近似。）
    /// </summary>
    private static void MirrorVoid(object cardObject, object context)
    {
        try
        {
            if (cardObject is not MegaCrit.Sts2.Core.Models.Cards.CallOfTheVoid card || context == null) return;

            Player? owner = card.Owner;
            if (owner == null) return;

            object? simulator = context.GetType().GetProperty("Simulator")?.GetValue(context);
            if (simulator == null) return;

            object? rng = context.GetType().GetProperty("Rng")?.GetValue(context)
                          ?? context.GetType().GetProperty("CardGenerationRng")?.GetValue(context);
            object? rngStream = rng?.GetType().GetProperty("CombatCardGeneration")?.GetValue(rng) ?? rng;

            if (_getDistinctForCombat == null || rngStream == null)
            {
                if (!_voidMirrorWarned)
                {
                    _voidMirrorWarned = true;
                    Main.Log.Warn($"[{Main.ModId}] 虚空之唤预测：对方没有可用的 GetDistinctForCombat 扩展，跳过预测");
                }

                return;
            }

            List<CardModel> pool = owner.Character.CardPool
                .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
                .Where(c => c.CanonicalKeywords.Contains(CardKeyword.Ethereal))
                .ToList();

            if (pool.Count == 0) return;

            object? picked = _getDistinctForCombat.Invoke(null,
                BuildArgs(_getDistinctForCombat, [owner, pool, 3, rngStream]));
            if (picked == null) return;

            object? generated = ToListOf(_getDistinctForCombat, picked);
            if (generated == null) return;

            _addGenerated ??= simulator.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "AddGeneratedCardsToCombat" && m.GetParameters().Length >= 3);
            if (_addGenerated == null) return;

            _addGenerated.Invoke(simulator, BuildArgs(_addGenerated,
                [generated, PileType.Hand, owner, CardPilePosition.Bottom]));

            if (!_voidMirrorCalled)
            {
                _voidMirrorCalled = true;
                Main.Log.Info($"[{Main.ModId}] 虚空之唤预测：镜像已被调用（会显示会抽到哪 3 张虚无牌）");
            }
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 虚空之唤预测镜像出错（忽略）：{ex.Message}");
        }
    }

    private static bool _voidMirrorWarned;
    private static bool _voidMirrorCalled;

    /// <summary>按指定方法的返回类型把 <see cref="IEnumerable{T}"/> 实体化成 <c>List&lt;T&gt;</c>。</summary>
    private static object? ToListOf(MethodInfo method, object source)
    {
        Type? element = method.ReturnType.GetGenericArguments().FirstOrDefault();
        if (element == null) return source;

        if (element.Name != "PredictedCard" && element.Name != "CardModel")
        {
            Main.Log.Warn($"[{Main.ModId}] 虚空之唤预测：GetDistinctForCombat 返回的元素类型是 {element.Name}，无法喂给模拟器");
            return null;
        }

        try
        {
            MethodInfo toList = typeof(Enumerable).GetMethods(BindingFlags.Static | BindingFlags.Public)
                .First(m => m.Name == "ToList" && m.GetParameters().Length == 1)
                .MakeGenericMethod(element);
            return toList.Invoke(null, [source]);
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 虚空之唤预测：实体化失败：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 反射调用时把可选参数补齐：它的方法带默认值参数（比如 <c>resultKind</c>），
    /// 少传就会抛「Parameter count mismatch」。缺的按 <see cref="ParameterInfo.DefaultValue"/> 填。
    /// </summary>
    private static object?[] BuildArgs(MethodInfo method, object?[] supplied)
    {
        ParameterInfo[] parameters = method.GetParameters();
        object?[] args = new object?[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            if (i < supplied.Length)
            {
                args[i] = supplied[i];
            }
            else if (parameters[i].HasDefaultValue)
            {
                args[i] = parameters[i].DefaultValue;
            }
            else
            {
                args[i] = parameters[i].ParameterType.IsValueType
                    ? Activator.CreateInstance(parameters[i].ParameterType)
                    : null;
            }
        }

        return args;
    }

    /// <summary>
    /// 把 <c>IEnumerable&lt;PredictedCard&gt;</c> 实体化成 <c>List&lt;PredictedCard&gt;</c>。
    /// 元素类型从 GetForCombat 的返回类型里读，避免硬编码对方内部类型。
    /// </summary>
    private static object? ToPredictedList(object source)
    {
        try
        {
            Type? element = _getForCombat?.ReturnType.GetGenericArguments().FirstOrDefault();
            if (element == null) return source;

            MethodInfo toList = typeof(Enumerable).GetMethods(BindingFlags.Static | BindingFlags.Public)
                .First(m => m.Name == "ToList" && m.GetParameters().Length == 1)
                .MakeGenericMethod(element);
            return toList.Invoke(null, [source]);
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 万事皆空预测：实体化生成结果失败：{ex.Message}");
            return null;
        }
    }
}
