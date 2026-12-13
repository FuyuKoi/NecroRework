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
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Random;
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

            // 飘摇不定：随机给手牌里的一张虚无牌减费，接进来让面板显示「减的是哪张」
            MethodInfo? mirrorWavering = typeof(RandomForeseerCompat)
                .GetMethod(nameof(MirrorWavering), BindingFlags.Static | BindingFlags.NonPublic);
            if (mirrorWavering != null)
            {
                TryRegister(registerOpen, registry, typeof(Wavering), mirrorWavering);
            }

            // 彼岸一瞥：随机附魔的灵魂也要接，面板才会显示「塞进去的灵魂是什么附魔」
            MethodInfo? mirrorGlimpse = typeof(RandomForeseerCompat)
                .GetMethod(nameof(MirrorGlimpse), BindingFlags.Static | BindingFlags.NonPublic);
            if (mirrorGlimpse != null)
            {
                TryRegister(registerOpen, registry,
                    typeof(MegaCrit.Sts2.Core.Models.Cards.GlimpseBeyond), mirrorGlimpse);
            }

            // 吞噬生命（X 费的攻击）：对方没有它的镜像时会抛 KeyNotFoundException 刷错误，
            // 这里补一个「不做任何模拟」的空镜像，让预测不再报错。
            MethodInfo? mirrorNoop = typeof(RandomForeseerCompat)
                .GetMethod(nameof(MirrorNoop), BindingFlags.Static | BindingFlags.NonPublic);
            if (mirrorNoop != null)
            {
                TryRegister(registerOpen, registry,
                    typeof(MegaCrit.Sts2.Core.Models.Cards.DevourLife), mirrorNoop);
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

    /// <summary>空镜像：只为了让随机数预测不再对这张卡抛 KeyNotFoundException。</summary>
    private static void MirrorNoop(object cardObject, object context)
    {
        if (_noopMirrorLogged) return;
        _noopMirrorLogged = true;
        Main.Log.Info($"[{Main.ModId}] 吞噬生命：已挂空镜像（预测不报错，但不额外推算）");
    }

    private static bool _noopMirrorLogged;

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

            Player? owner = card.Owner;
            if (owner == null) return;

            object? ownerState = context.GetType().GetProperty("OwnerState")?.GetValue(context);
            object? hand = ownerState?.GetType().GetProperty("Hand")?.GetValue(ownerState);
            object? cards = hand?.GetType().GetProperty("Cards")?.GetValue(hand);
            if (cards is not System.Collections.IEnumerable handCards) return;

            object? simulator = context.GetType().GetProperty("Simulator")?.GetValue(context);
            if (simulator == null) return;

            object? rng = context.GetType().GetProperty("Rng")?.GetValue(context)
                          ?? context.GetType().GetProperty("CardGenerationRng")?.GetValue(context);
            object? rngStream = rng?.GetType().GetProperty("CombatCardGeneration")?.GetValue(rng) ?? rng;
            if (rngStream is not Rng stream) return;

            _exhaust ??= simulator.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Exhaust" && m.GetParameters().Length == 2);
            if (_exhaust == null) return;

            // 先按真实结算把整手牌烧掉，同时统计「虚无几张 / 非虚无几张」
            int normalCount = 0;
            int etherealCount = 0;

            foreach (object predicted in handCards.Cast<object>().ToList())
            {
                CardModel? mutable = predicted.GetType().GetProperty("MutablePreview")?.GetValue(predicted) as CardModel;
                if (mutable != null)
                {
                    if (mutable.Keywords.Contains(CardKeyword.Ethereal)) etherealCount++;
                    else normalCount++;
                }

                _exhaust.Invoke(simulator, [predicted, true]);
            }

            // 随机池与顺序必须跟真实代码逐字一致：按角色卡池拆成虚无 / 非虚无两组，
            // 「烧掉非虚无 → 补虚无」「烧掉虚无 → 补非虚无（并附魔飘荡）」，
            // 且先抽虚无那批、再抽非虚无那批（顺序会改变随机流，顺序不同就对不上）。
            List<CardModel> pool = owner.Character.CardPool
                .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
                .ToList();

            List<CardModel> etherealPool = pool.Where(c => c.CanonicalKeywords.Contains(CardKeyword.Ethereal)).ToList();
            List<CardModel> normalPool = pool.Where(c => !c.CanonicalKeywords.Contains(CardKeyword.Ethereal)).ToList();

            List<CardModel> etherealSource = etherealPool.Count > 0 ? etherealPool : normalPool;
            List<CardModel> normalSource = normalPool.Count > 0 ? normalPool : etherealPool;

            List<CardModel> generated = [];
            int filledWithNormal = 0;

            if (normalCount > 0 && etherealSource.Count > 0)
            {
                generated.AddRange(CardFactory.GetForCombat(owner, etherealSource, normalCount, stream));
            }

            if (etherealCount > 0 && normalSource.Count > 0)
            {
                List<CardModel> normals = CardFactory.GetForCombat(owner, normalSource, etherealCount, stream).ToList();
                generated.AddRange(normals);
                filledWithNormal = normals.Count;
            }

            if (generated.Count == 0) return;

            // 真实顺序：先全部升级，再给「虚无换来的那几张」附魔飘荡。
            if (card.IsUpgraded)
            {
                foreach (CardModel generatedCard in generated)
                {
                    if (!generatedCard.IsUpgradable) continue;
                    generatedCard.UpgradeInternal(false);
                    generatedCard.FinalizeUpgradeInternal();
                }
            }

            if (filledWithNormal > 0)
            {
                for (int i = generated.Count - filledWithNormal; i < generated.Count; i++)
                {
                    EnchantWithDrift(generated[i]);
                }
            }

            List<object> predictedCards = [];
            foreach (CardModel generatedCard in generated)
            {
                object? entry = CreatePredicted(generatedCard, owner);
                if (entry != null) predictedCards.Add(entry);
            }

            if (predictedCards.Count == 0) return;

            _addGenerated ??= simulator.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "AddGeneratedCardsToCombat" && m.GetParameters().Length >= 3);
            if (_addGenerated == null) return;

            _addGenerated.Invoke(simulator, BuildArgsSmart(_addGenerated,
            [
                (predictedCards.GetType(), predictedCards),
                (typeof(PileType), PileType.Hand),
                (typeof(Player), owner),
                (typeof(CardPilePosition), CardPilePosition.Bottom)
            ]));
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 万事皆空预测镜像出错（忽略）：{ex.Message}");
        }
    }

    /// <summary>把一张预测牌附上「飘荡」（同步路径，结果与 CardCmd.Enchant 一致）。</summary>
    private static void EnchantWithDrift(CardModel card)
    {
        try
        {
            EnchantmentModel drift = ModelDb.Enchantment<NecroRework.Enchantments.DriftEnchantment>().ToMutable();
            if (!drift.CanEnchant(card)) return;
            card.EnchantInternal(drift, 1m);
            drift.ModifyCard();
            card.FinalizeUpgradeInternal();
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 预测：附魔飘荡失败（{ex.Message}），保留未附魔版本");
        }
    }

    /// <summary>把 CardModel 包成对方的 PredictedCard（反射，避免直接引用它的内部类型）。</summary>
    private static object? CreatePredicted(CardModel card, Player owner)
    {
        _predictedCreate ??= AccessTools.TypeByName("RandomForeseer.Common.PredictedCard") is { } predictedType
            ? AccessTools.Method(predictedType, "Create", [typeof(CardModel), typeof(Player)])
            : null;

        if (_predictedCreate == null)
        {
            if (!_predictedCreateWarned)
            {
                _predictedCreateWarned = true;
                Main.Log.Warn($"[{Main.ModId}] 预测镜像：找不到 PredictedCard.Create，无法把生成的牌摆进模拟");
            }

            return null;
        }

        try
        {
            return _predictedCreate.Invoke(null, [card, owner]);
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 预测镜像：PredictedCard.Create 调用失败（{ex.Message}）");
            return null;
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
            if (rngStream is not Rng stream) return;

            // 和真实代码逐字一致：同一份「已解锁的虚无牌池」+ 同一个 CardFactory.GetDistinctForCombat，
            // 这样随机流的消耗次数与真实结算相同，预测才不会偏。
            List<CardModel> pool = owner.Character.CardPool
                .GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint)
                .Where(c => c.CanonicalKeywords.Contains(CardKeyword.Ethereal))
                .ToList();

            if (pool.Count == 0) return;

            List<CardModel> picked = CardFactory.GetDistinctForCombat(owner, pool, 3, stream).ToList();
            if (picked.Count == 0) return;

            List<object> predictedCards = [];
            foreach (CardModel pickedCard in picked)
            {
                object? entry = CreatePredicted(pickedCard, owner);
                if (entry != null) predictedCards.Add(entry);
            }

            if (predictedCards.Count == 0) return;

            _addGenerated ??= simulator.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "AddGeneratedCardsToCombat" && m.GetParameters().Length >= 3);
            if (_addGenerated == null) return;

            _addGenerated.Invoke(simulator, BuildArgsSmart(_addGenerated,
            [
                (predictedCards.GetType(), predictedCards),
                (typeof(PileType), PileType.Hand),
                (typeof(Player), owner),
                (typeof(CardPilePosition), CardPilePosition.Bottom)
            ]));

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
    private static bool _predictedCreateWarned;
    private static bool _voidMirrorCalled;

    /// <summary>
    /// 飘摇不定的镜像：真实效果是「随机挑一张手牌里的虚无牌，让它下次打出前少 1 费」。
    /// 这里用对方的 <c>Rng.CombatCardSelection</c> 抽同一张，并把减费写进它的可变预览，
    /// 面板上就会看到「具体哪一张」被打折（副作用：这张牌的显示费用当场变低）。
    /// </summary>
    private static void MirrorWavering(object cardObject, object context)
    {
        try
        {
            if (context == null) return;

            object? ownerState = context.GetType().GetProperty("OwnerState")?.GetValue(context);
            object? hand = ownerState?.GetType().GetProperty("Hand")?.GetValue(ownerState);
            object? cards = hand?.GetType().GetProperty("Cards")?.GetValue(hand);
            if (cards is not System.Collections.IEnumerable handCards) return;

            List<CardModel> candidates = [];
            foreach (object predicted in handCards)
            {
                CardModel? mutable = predicted.GetType().GetProperty("MutablePreview")?.GetValue(predicted) as CardModel;
                if (mutable == null) continue;
                if (ReferenceEquals(mutable, cardObject as CardModel)) continue;
                if (!mutable.Keywords.Contains(CardKeyword.Ethereal)) continue;
                if (mutable.Keywords.Contains(CardKeyword.Unplayable)) continue;
                if (mutable.EnergyCost.GetWithModifiers(CostModifiers.Local) <= 0) continue;
                candidates.Add(mutable);
            }

            if (candidates.Count == 0) return;

            object? rng = context.GetType().GetProperty("Rng")?.GetValue(context)
                          ?? context.GetType().GetProperty("CardGenerationRng")?.GetValue(context);
            object? selectionRng = rng?.GetType().GetProperty("CombatCardSelection")?.GetValue(rng) ?? rng;
            if (selectionRng is not Rng stream) return;

            CardModel? chosen = MegaCrit.Sts2.Core.Extensions.IEnumerableExtensions
                .TakeRandom(candidates, 1, stream)
                .FirstOrDefault();
            if (chosen == null) return;

            chosen.EnergyCost.AddUntilPlayed(-1, false);
            chosen.InvokeEnergyCostChanged();

            if (!_waveringMirrorCalled)
            {
                _waveringMirrorCalled = true;
                Main.Log.Info($"[{Main.ModId}] 飘摇不定预测：镜像已被调用（会显示随机减费的是哪一张）");
            }
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 飘摇不定预测镜像出错（忽略）：{ex.Message}");
        }
    }

    private static bool _waveringMirrorCalled;

    /// <summary>
    /// 彼岸一瞥的镜像：真实效果是「给每个队友的抽牌堆塞 N 张随机附魔的灵魂」。
    /// 预测面板只模拟当前玩家，所以这里只给 owner 塞，附魔同样用
    /// <c>Rng.CombatCardGeneration</c> 抽，保证面板显示的附魔和实际一致。
    /// </summary>
    private static void MirrorGlimpse(object cardObject, object context)
    {
        try
        {
            if (cardObject is not MegaCrit.Sts2.Core.Models.Cards.GlimpseBeyond card || context == null) return;

            Player? owner = card.Owner;
            if (owner == null) return;

            object? simulator = context.GetType().GetProperty("Simulator")?.GetValue(context);
            if (simulator == null) return;

            object? rng = context.GetType().GetProperty("Rng")?.GetValue(context)
                          ?? context.GetType().GetProperty("CardGenerationRng")?.GetValue(context);
            object? generationRng = rng?.GetType().GetProperty("CombatCardGeneration")?.GetValue(rng) ?? rng;
            if (generationRng is not Rng stream) return;

            _predictedCreate ??= AccessTools.TypeByName("RandomForeseer.Common.PredictedCard") is { } predictedType
                ? AccessTools.Method(predictedType, "Create", [typeof(CardModel), typeof(Player)])
                : null;
            if (_predictedCreate == null)
            {
                if (!_glimpseMirrorWarned)
                {
                    _glimpseMirrorWarned = true;
                    Main.Log.Warn($"[{Main.ModId}] 彼岸一瞥预测：找不到 PredictedCard.Create，跳过预测");
                }

                return;
            }

            int count = card.DynamicVars.Cards.IntValue;
            if (count <= 0) return;

            CardModel canonicalSoul = ModelDb.Card<Soul>();
            List<object> predicted = [];

            for (int i = 0; i < count; i++)
            {
                CardModel soul = canonicalSoul.ToMutable();
                soul.Owner = owner;

                int index = stream.NextInt(SoulEnchantmentRoll.PoolSize);
                EnchantmentModel enchantment = SoulEnchantmentRoll.CanonicalAt(index).ToMutable();

                try
                {
                    if (enchantment.CanEnchant(soul))
                    {
                        soul.EnchantInternal(enchantment, 1m);
                        enchantment.ModifyCard();
                        soul.FinalizeUpgradeInternal();
                    }
                }
                catch (Exception ex)
                {
                    Main.Log.Warn($"[{Main.ModId}] 彼岸一瞥预测：附魔 {enchantment.Id} 失败（{ex.Message}），用未附魔的灵魂代替");
                }

                object? entry = _predictedCreate.Invoke(null, [soul, owner]);
                if (entry != null) predicted.Add(entry);
            }

            if (predicted.Count == 0) return;

            _addGenerated ??= simulator.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "AddGeneratedCardsToCombat" && m.GetParameters().Length >= 3);
            if (_addGenerated == null) return;

            _addGenerated.Invoke(simulator, BuildArgsSmart(_addGenerated,
            [
                (predicted.GetType(), predicted),
                (typeof(PileType), PileType.Draw),
                (typeof(Player), owner),
                (typeof(CardPilePosition), CardPilePosition.Bottom)
            ]));

            if (!_glimpseMirrorCalled)
            {
                _glimpseMirrorCalled = true;
                Main.Log.Info($"[{Main.ModId}] 彼岸一瞥预测：镜像已被调用（会显示抽牌堆里灵魂的附魔）");
            }
        }
        catch (Exception ex)
        {
            Main.Log.Warn($"[{Main.ModId}] 彼岸一瞥预测镜像出错（忽略）：{ex.Message}");
        }
    }

    private static MethodInfo? _predictedCreate;
    private static bool _glimpseMirrorWarned;
    private static bool _glimpseMirrorCalled;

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
    /// 按「形参类型」装配反射参数：给一组 (类型, 值)，每个形参取第一个类型能赋进去的值；
    /// 没有匹配的走默认值。这样对方改形参顺序也不怕。
    /// </summary>
    private static object?[] BuildArgsSmart(MethodInfo method, (Type Type, object? Value)[] values)
    {
        ParameterInfo[] parameters = method.GetParameters();
        object?[] args = new object?[parameters.Length];

        for (int i = 0; i < parameters.Length; i++)
        {
            Type parameterType = parameters[i].ParameterType;
            object? chosen = null;
            bool matched = false;

            foreach ((Type type, object? value) in values)
            {
                if (value == null) continue;
                if (!parameterType.IsAssignableFrom(type)) continue;

                chosen = value;
                matched = true;
                break;
            }

            if (!matched)
            {
                chosen = parameters[i].HasDefaultValue
                    ? parameters[i].DefaultValue
                    : (parameterType.IsValueType ? Activator.CreateInstance(parameterType) : null);

                Main.Log.Warn($"[{Main.ModId}] 预测镜像：{method.Name} 的第 {i + 1} 个参数（{parameterType.Name}）没有可用值，用默认值");
            }

            args[i] = chosen;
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
