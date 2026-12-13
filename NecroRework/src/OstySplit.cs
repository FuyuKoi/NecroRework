using System.Collections.Generic;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using NecroRework.Powers;

using NecroRework.Settings;
namespace NecroRework;

/// <summary>
/// 重做「为你而死」：奥斯提只吸收 50% 的未格挡攻击伤害，剩下的仍然打在玩家身上。
///
/// 实现思路（v0.4.7 重写，避免"伤害被算两次"）：
///   1. 原版会把「未格挡伤害」整包转给奥斯提。我们不让它转别处，而是在结算这一步把
///      这一发分成两半：**玩家那一半直接交给引擎原本的扣血调用**（格挡、易伤、数字、
///      孤注一掷全部走原版那条唯一路径），所以我们只返回 playerShare 当结果。
///   2. 奥斯提那一半在这次伤害整体结束后，由我们自己补一发真实的伤害调用，
///      并明确传入 ModifyDamageHookType.None —— 因为这一半的数值已经是"最终值"，
///      如果让力量/易伤再乘一次，玩家就会被打出远超预期的伤害（旧版本的问题）。
///
/// 注意：包装 Damage 必须防重入，否则会无限递归 → 栈溢出 → 游戏崩溃。
/// </summary>
internal static class OstySplit
{
    private struct Split
    {
        public Creature Osty;
        public Creature? Player;
        public decimal OstyShare;
        public decimal Original;
        public decimal Returned;
        public ValueProp Props;
        public Creature Dealer;
        public CardModel CardSource;
        public string HitVfx;
        public bool VfxOnCenter;
    }

    /// <summary>
    /// 应急开关：mod 目录下放一个 no_osty_split.flag 就整体关闭 50% 分摊（其它功能不受影响）。
    /// </summary>
    private static bool _disabledByFlag;

    /// <summary>设置页的「奥斯提分摊一半伤害」+ 应急 flag 文件共同决定是否生效。</summary>
    internal static bool Enabled
    {
        get => NecroSettings.OstySplit && !_disabledByFlag;
        set => _disabledByFlag = !value;
    }

    private static readonly List<Split> Pending = new();

    /// <summary>正在补结算我们自己的奥斯提伤害：禁止再次分摊。</summary>
    private static bool _applyingShare;

    /// <summary>Damage 包装的重入深度。>0 表示正处在自己的包装里，必须直接走原版。</summary>
    private static int _depth;

    /// <summary>
    /// 本次伤害里「已经被标记要分摊」的玩家生物。
    ///
    /// 多人局必须用集合而不是单个标记：`Hook.ModifyUnblockedDamageTarget` 会把**所有**监听者都调一遍，
    /// 而且两个玩家的奥斯提各有一个 `DieForYouPower`。以前这里是全局单个 `_armed`，第二个玩家的
    /// `DieForYouPower` 一进来就把标记清掉了 → 只有一个人的奥斯提会承伤。
    /// </summary>
    private static readonly HashSet<Creature> ArmedPlayers = new();

    /// <summary>
    /// 本次伤害里「负世」要求**全额**转移的玩家生物 → 真正该承伤的那只奥斯提。
    /// 注意承伤的通常是**施放负世那个人的**奥斯提（负世对全体玩家生效），
    /// 而不是受击玩家自己的奥斯提，所以这里要记下具体是哪一个。
    /// </summary>
    private static readonly Dictionary<Creature, Creature> FullAbsorb = new();

    /// <summary>本次伤害里每个目标原本的命中特效，用来让我们自己结算的那一段也播特效。</summary>
    private static Dictionary<Creature, (string Vfx, bool Center)> _vfxMap = new();
    private static ModifyDamageHookType _currentHookType = ModifyDamageHookType.All;

    // 同一发伤害可能被两条路径各送一次（整体列表 + 逐个目标）：
    // 不去重的话奥斯提会吃两次分摊（玩家 47→46、奥斯提 15→13→11）。
    private static readonly Dictionary<Creature, (decimal Amount, long Tick, decimal Share)> RecentSplit = new();

    // 一次攻击里引擎会把同一发伤害送两次（整体列表 + 逐个目标）；
    // 两次送达几乎同一刻，而多段攻击的每一段之间都有动画间隔，
    // 所以用「同量 + 60ms 内」来认定重复，不会把 5 连击吃成 1 下。
    private const int DuplicateWindowMs = 60;

    // 上一次送达算出的「玩家自己那份」：重复送达时原样交回去，
    // 但不能再向 Pending 里塞第二条奥斯提伤害。
    private static readonly Dictionary<Creature, decimal> LastShare = new();

    // ---------------- 1. 拦截转移，并标记这一发要分摊 ----------------

    [HarmonyPatch(typeof(DieForYouPower), nameof(DieForYouPower.ModifyUnblockedDamageTarget))]
    private static class MarkRedirect
    {
        [HarmonyPrefix]
        private static bool Prefix(DieForYouPower __instance, Creature target, ValueProp props, ref Creature __result)
        {
            if (!Enabled) return true;
            if (_applyingShare)
            {
                __result = target;
                return false;
            }

            var osty = __instance.Owner;
            if (osty == null || !osty.IsAlive) return true;

            // 玩家 Boss mod 里的亡灵契约师也带着「为你而死」，但她不是玩家：
            // 她的 Player 为空（或不是本机玩家），一旦被我们接管就会把伤害分到玩家这边去。
            if (osty.PetOwner == null) return true;
            if (target != osty.PetOwner?.Creature) return true;
            if (!props.IsPoweredAttack()) return true;

            // 「吸引仇恨」期间不分摊：让原版把整发伤害都交给奥斯提
            if (osty.HasPower<OstyGuardPower>()) return true;

            // 「负世」：全额转移，但溢出（超过奥斯提当前生命）那部分要回到受击玩家身上。
            // 承伤的是施放负世那个人的奥斯提，所以这里从能力上取 owner 的奥斯提。
            if (target.HasPower<WorldBurdenPower>())
            {
                Creature? burdenOsty = target.GetPower<WorldBurdenPower>()?.Owner?.Player?.Osty;
                if (burdenOsty is { IsAlive: true } && burdenOsty.PetOwner != null)
                {
                    FullAbsorb[target] = burdenOsty;
                    ArmedPlayers.Add(target);
                    __result = target;
                    return false;
                }
            }

            // 不交给原版转移：标记后由我们在 AfterOsty 阶段把这一发拆成两半。
            // 注意这里**不能**清空别人的标记（多人局里另一个玩家的奥斯提也会走到这个前缀）。
            ArmedPlayers.Add(target);
            __result = target;
            return false;
        }
    }

    // ---------------- 2. 把这一发拆成两半：玩家那半交回引擎，奥斯提那半记下来 ----------------

    [HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.ModifyHpLostAfterOsty))]
    private static class SplitHpLoss
    {
        [HarmonyPrefix]
        private static bool Prefix(AbstractModel __instance, Creature target, decimal amount, ValueProp props,
                                   Creature dealer, CardModel cardSource, ref decimal __result)
        {
            // 预览只影响「要不要补奥斯提那一刀」，绝不能影响返回给玩家的份额——
            // 否则只有一边在悬停预览时，两端的扣血结果就会分叉。
            bool inPreview = PreviewGuard.InPreview;
            // 只有「正在补奥斯提那一刀」才必须放手。
            // _depth 是我们自己 Damage 包的深度：正常一击的 ModifyHpLost 就发生在包里，
            // 拿它当重入判据会把所有正常伤害都挡掉（= 奥斯提完全不帮忙）。
            if (_applyingShare) return true;
            // 注意：这里**不能**用「短时间内进入多次」的判断来防重入。
            // 悬停卡牌时引擎会在同一毫秒里反复跑预览流水线（NCard.UpdateVisuals →
            // DamageVar.UpdateCardPreview → ModifyHpLost → 这里），那是正常行为；
            // 一旦把它当成递归放手，而原版转移又被 MarkRedirect 屏蔽了，就会谁都不承担伤害。
            if (!Enabled) return true;
            if (!props.IsPoweredAttack()) return true;

            // 这个钩子有时拿到的是「受击玩家」，有时拿到的直接就是宠物本身，
            // 两种形态都要认，否则会出现「奥斯提完全不分摊」。
            var player = target;
            Creature? osty = null;

            if (player.Player != null)
            {
                osty = player.Player.Osty;
            }
            else if (player.PetOwner != null)
            {
                osty = player;
                player = player.PetOwner.Creature;
            }

            if (player == null || player.Player == null) return true;
            if (osty is not { IsAlive: true }) return true;
            if (osty.PetOwner?.Creature != player) return true;
            if (!osty.HasPower<DieForYouPower>()) return true;
            if (osty.HasPower<OstyGuardPower>()) return true;

            bool fullAbsorb = player.HasPower<WorldBurdenPower>();
            if (fullAbsorb)
            {
                Creature? caster = player.GetPower<WorldBurdenPower>()?.Owner?.Player?.Osty;
                if (caster is { IsAlive: true } && caster.PetOwner != null) osty = caster;
                else fullAbsorb = false;
            }

            // ---------- 同一发伤害会被引擎送两次（整体列表 + 逐个目标）----------
            // 只查本次 Damage 调用里已经排过的账（Pending 由包装层每次调用清空），
            // 因此判据完全确定、不依赖本机时钟。
            foreach (var queued in Pending)
            {
                if (queued.Player != player) continue;

                // 完全同样的一发：返回同样的份额，奥斯提不重复记账
                if (queued.Original == amount)
                {
                    __result = queued.Returned;
                    return false;
                }

                // 比原发更小的「余量」：那是玩家这一半被再次送达，直接交回引擎，
                // 绝不能再让奥斯提掏钱（否则会看到「我该掉的 1 点被转到奥斯提头上」）。
                if (amount < queued.Original)
                {
                    __result = amount;
                    return false;
                }
            }

            // ---------- 分账 ----------
            var whole = (int)Math.Floor(amount);
            if (whole <= 0)
            {
                __result = amount;
                return true;
            }

            decimal ostyShare = 0m;
            if (osty is { IsAlive: true })
            {
                var quota = fullAbsorb
                    ? Math.Min(whole, osty.CurrentHp)
                    : Math.Min(Math.Ceiling(whole / 2m), whole);

                ostyShare = Math.Max(0m, Math.Min(quota, osty.CurrentHp));
            }

            if (ostyShare < 0m) ostyShare = 0m;

            var playerShare = whole - ostyShare;

            if (ostyShare > 0m && osty != null && !inPreview)
            {
                _vfxMap.TryGetValue(player, out var vfx);

                Pending.Add(new Split
                {
                    Osty = osty,
                    Player = player,
                    OstyShare = ostyShare,
                    Original = amount,
                    Returned = playerShare,
                    Props = props,
                    Dealer = dealer,
                    CardSource = cardSource,
                    HitVfx = vfx.Vfx,
                    VfxOnCenter = vfx.Center,
                });

                Main.Log.Info(
                    $"[{Main.ModId}] 分摊：未格挡 {amount}（有效 {whole}）→ 奥斯提 {ostyShare}（HP {osty.CurrentHp}→{osty.CurrentHp - (int)ostyShare}）" +
                    $"／玩家 {playerShare}（HP {player.CurrentHp}→{player.CurrentHp - (int)playerShare}）");
            }

            __result = playerShare;
            return false;
        }
    }

    // ---------------- 3. 整次伤害结束后，补一发只打奥斯提的伤害 ----------------

    [HarmonyPatch]
    private static class ApplyPendingAfterDamage
    {
        private static System.Reflection.MethodBase TargetMethod()
        {
            // 所有 Damage 重载最终都会汇到这一个
            var exact = AccessTools.Method(typeof(CreatureCmd), "Damage", new[]
            {
                typeof(PlayerChoiceContext),
                typeof(IEnumerable<DamageTargetData>),
                typeof(decimal),
                typeof(ValueProp),
                typeof(Creature),
                typeof(CardModel),
                typeof(CardPlay),
                typeof(ModifyDamageHookType),
            });

            if (exact != null) return exact;

            var fallback = AccessTools.GetDeclaredMethods(typeof(CreatureCmd))
                .FirstOrDefault(m => m.Name == "Damage" && m.GetParameters().Length == 8);

            if (fallback == null)
                Main.Log.Error($"[{Main.ModId}] 找不到 CreatureCmd.Damage 的 8 参数重载，奥斯提 50% 分摊不会生效");

            return fallback;
        }

        // 关键：优先级放到最低，保证别的 mod（例如此处的 Vantom DeferredDamageCommandPatch）的
        // prefix 先跑、把它们的 Frame 状态填好；我们再返回 false 跳过原方法，才不会让它们的
        // postfix 拿到空状态后抛 NullReferenceException 把战斗回合循环打死。
        // One attack can be forwarded twice (Vantom / RitsuLib hit hooks).
        // Dedupe by dealer + amount + props inside a short window, swallow the second copy.
        private static readonly System.Collections.Generic.Dictionary<string, long> RecentHits = new();

        private static bool IsDuplicateHit(object[] args)
        {
            try
            {
                if (args[1] is not IEnumerable<DamageTargetData>) return false;

                var dealer = args[4] as Creature;
                // 同一笔伤害被转发两次时，两趟拿到的是**同一个目标列表对象**；
                // 而多段攻击（2×3、3×3 之类）每一段都是一份新列表。
                // 所以把列表的引用身份也算进去，不会再把后面几段当成「重复」吞掉
                // （实测 TERROR_EEL 多段只生效第一段就是这个原因）。
                int listId = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(args[1]);
                string key = (dealer == null ? "-" : dealer.GetHashCode().ToString())
                             + "|" + ((decimal)args[2]).ToString() + "|" + args[3].ToString()
                             + "|" + listId;

                long now = System.Environment.TickCount64;
                if (RecentHits.TryGetValue(key, out long last) && now - last < 120)
                {
                    RecentHits.Remove(key);   // 只吞一次，不能让同一招的后续段被连带
                    return true;
                }

                RecentHits[key] = now;
                if (RecentHits.Count > 64) RecentHits.Clear();
                return false;
            }
            catch
            {
                return false;
            }
        }

        [HarmonyPriority(-10000)]
        private static bool Prefix(object[] __args, ref Task<IEnumerable<DamageResult>> __result)
        {
            if (PreviewGuard.InPreview) return true;
if (!RecursionWatchdog.Enter("分摊补刀")) return true;
            if (!Enabled) return true;
            // 重入保护：自己的包装执行期间，一律直接走原版
            if (_depth > 0 || _applyingShare) return true;
            if (!HasOstyPlayer(__args)) return true;

            if (IsDuplicateHit(__args))
            {
                Main.Log.Info($"[{Main.ModId}] OstySplit: duplicate hit of the same attack swallowed");
                __result = Task.FromResult<IEnumerable<DamageResult>>(System.Array.Empty<DamageResult>());
                return false;
            }

            __result = Run(__args);
            return false;
        }

        private static bool HasOstyPlayer(object[] args)
        {
            if (args.Length < 8) return false;
            if (args[1] is not IEnumerable<DamageTargetData> targetData) return false;
            if (args[3] is not ValueProp props || !props.IsPoweredAttack()) return false;

            foreach (var d in targetData)
            {
                var c = d.target;
                if (c?.Player?.Osty is { IsAlive: true }) return true;
            }
            return false;
        }

        private static Dictionary<Creature, (string Vfx, bool Center)> BuildVfxMap(IEnumerable<DamageTargetData> targetData)
        {
            var map = new Dictionary<Creature, (string, bool)>();
            if (targetData == null) return map;

            foreach (var d in targetData)
            {
                if (d.target == null) continue;
                map[d.target] = (d.hitVfx, d.playVfxOnCreatureCenter);
            }
            return map;
        }

        private static async Task<IEnumerable<DamageResult>> Run(object[] args)
        {
            _depth++;
            try
            {
                var ctx = (PlayerChoiceContext)args[0];
                var targetData = (IEnumerable<DamageTargetData>)args[1];
                var amount = (decimal)args[2];
                var props = (ValueProp)args[3];
                var dealer = (Creature)args[4];
                var cardSource = (CardModel)args[5];
                var cardPlay = (CardPlay)args[6];
                var hookType = (ModifyDamageHookType)args[7];

                var previousVfx = _vfxMap;
                var previousHookType = _currentHookType;

                _vfxMap = BuildVfxMap(targetData);
                _currentHookType = hookType;
                ArmedPlayers.Clear();
                FullAbsorb.Clear();
                Pending.Clear();
                RecentSplit.Clear();
                LastShare.Clear();

                IEnumerable<DamageResult> result;
                try
                {
                    // _depth > 0，这次调用会直接命中重入保护，走原版实现
                    result = await CreatureCmd.Damage(ctx, targetData, amount, props, dealer, cardSource, cardPlay, hookType);
                }
                finally
                {
                    _vfxMap = previousVfx;
                    _currentHookType = previousHookType;
                }

                if (Pending.Count == 0) return result;

                var splits = new List<Split>(Pending);
                Pending.Clear();

                _applyingShare = true;
                try
                {
                    foreach (var s in splits)
                    {
                        if (s.OstyShare <= 0m || s.Osty is not { IsAlive: true }) continue;

                        var ostyData = new DamageTargetData(s.Osty)
                        {
                            hitVfx = s.HitVfx,
                            playVfxOnCreatureCenter = s.VfxOnCenter,
                        };

                        // 数值已经是最终值，不能再让力量／易伤乘一次，所以传 None
                        await CreatureCmd.Damage(ctx, new[] { ostyData }, s.OstyShare,
                            s.Props, s.Dealer, s.CardSource, null, ModifyDamageHookType.None);
                    }
                }
                catch (Exception e)
                {
                    Main.Log.Error($"[{Main.ModId}] 结算奥斯提分摊伤害失败: {e}");
                }
                finally
                {
                    _applyingShare = false;
                }

                return result;
            }
            catch (Exception e)
            {
                Main.Log.Error($"[{Main.ModId}] 奥斯提伤害分摊失败: {e}");
                return Array.Empty<DamageResult>();
            }
            finally
            {
                _depth--;
            }
        }
    }
}
