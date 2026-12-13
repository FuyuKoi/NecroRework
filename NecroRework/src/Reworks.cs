using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.ValueProps;
using NecroRework.Cards;
using NecroRework.Enchantments;
using NecroRework.Powers;
using NecroRework.Stats;

namespace NecroRework;

internal static class Reworks
{
    // 本文件是「原版卡改造表」：Vars / Play / Upgrade / UpgradeReplace / Keywords / Types / Costs / Tips。
    // 约定：
    //   * Vars  = 整表替换原版的动态变量（同一张卡只能出现一次，重复键会在加载时抛异常）
    //   * Play  = 整段替换 OnPlay（prefix 返回 false，原版实现不再执行）
    //   * Upgrade = 原版 OnUpgrade 执行完之后再追加（原版读的键必须都还在）
    //   * UpgradeReplace = 整段替换 OnUpgrade（数值必须自己写满）
    //   * Keywords / Costs / Types = 整段替换关键词 / 费用 / 卡牌类型
    // 注意：所有在卡面上算数值的 lambda 必须先判 card.IsCanonical 短路，
    //       百科/图鉴里拿到的是 canonical 模型，读 Owner 会抛 CanonicalModelException。
    public static readonly Dictionary<Type, Func<CardModel, IEnumerable<DynamicVar>>> Vars = new Dictionary<Type, Func<CardModel, IEnumerable<DynamicVar>>>
    {
        [typeof(Bodyguard)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new SummonVar(8m) };
        },
        [typeof(Unleash)] = (CardModel _) =>
        {
            // Summon 只是「每几点召唤 +1 伤害」的步长，真正算伤害在 CombatStats.SummonDamageBonus 里读它。
            return new DynamicVar[4]
            {
                (DynamicVar)new CalculationBaseVar(6m),
                (DynamicVar)new ExtraDamageVar(1m).FromOsty(),
                (DynamicVar)new SummonVar(2m),
                (DynamicVar)((CalculatedVar)new CalculatedDamageVar((ValueProp)8).FromOsty()).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature val) => CombatStats.SummonDamageBonus(card)))
            };
        },
        [typeof(Protector)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new CalculationBaseVar(10m),
                (DynamicVar)new ExtraDamageVar(1m).FromOsty(),
                (DynamicVar)((CalculatedVar)new CalculatedDamageVar((ValueProp)8).FromOsty()).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature val) => ProtectorBonus(card)))
            };
        },
        // 剥夺：11(14) 单次伤害；CardsVar 是原版「将一张灵魂放入抽牌堆」的张数，整表替换时不能丢。
        [typeof(Reave)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new DamageVar(11m, ValueProp.Move),
                (DynamicVar)new CardsVar(1)
            };
        },
        [typeof(DanseMacabre)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new PowerVar<DanseMacabrePower>(4m),
                (DynamicVar)new EnergyVar(2)
            };
        },
        [typeof(Fetch)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new OstyDamageVar(4m, (ValueProp)8),
                (DynamicVar)new CardsVar(1)
            };
        },
        [typeof(GlimpseBeyond)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new CardsVar(4) };
        },
        [typeof(TheScythe)] = (CardModel card) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new DamageVar((decimal)((TheScythe)card).CurrentDamage, (ValueProp)8),
                (DynamicVar)new IntVar("Increase", 6m)
            };
        },
        [typeof(Squeeze)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new CalculationBaseVar(25m),
                (DynamicVar)new ExtraDamageVar(6m).FromOsty(),
                (DynamicVar)((CalculatedVar)new CalculatedDamageVar((ValueProp)8).FromOsty()).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature val) => SqueezeCount(card)))
            };
        },
        [typeof(Defile)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new DamageVar(13m, (ValueProp)8),
                (DynamicVar)new PowerVar<DoomPower>(12m)
            };
        },
        [typeof(BlightStrike)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new DamageVar(13m, (ValueProp)8) };
        },
        [typeof(Snap)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new OstyDamageVar(7m, (ValueProp)8),
                (DynamicVar)new CardsVar(1)
            };
        },
        [typeof(Poke)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new OstyDamageVar(7m, (ValueProp)8) };
        },
        [typeof(Flatten)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new OstyDamageVar(14m, (ValueProp)8) };
        },
        [typeof(SweepingGaze)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new OstyDamageVar(5m, (ValueProp)8) };
        },
        [typeof(NecroMastery)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new SummonVar(6m) };
        },
        [typeof(Eradicate)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new DamageVar(14m, (ValueProp)8) };
        },
        [typeof(Reap)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new DamageVar(33m, (ValueProp)8) };
        },
        [typeof(HighFive)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new OstyDamageVar(14m, (ValueProp)8),
                (DynamicVar)new PowerVar<VulnerablePower>(2m)
            };
        },
        [typeof(Rattle)] = (CardModel _) =>
        {
            return new DynamicVar[4]
            {
                (DynamicVar)new OstyDamageVar(5m, (ValueProp)8),
                (DynamicVar)new CalculationBaseVar(0m),
                (DynamicVar)new CalculationExtraVar(1m),
                (DynamicVar)((CalculatedVar)new CalculatedHitCountVar("CalculatedHits")).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature? val) => RattleHits(card)))
            };
        },
        [typeof(Sow)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new DamageVar(15m, (ValueProp)8) };
        },
        [typeof(Fear)] = (CardModel _) =>
        {
            return new DynamicVar[1]
            {
                (DynamicVar)new PowerVar<VulnerablePower>(2m)
            };
        },
        [typeof(Bury)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new DamageVar(59m, (ValueProp)8) };
        },
        [typeof(DeathMarch)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new CalculationBaseVar(6m),
                (DynamicVar)new ExtraDamageVar(3m),
                (DynamicVar)((CalculatedVar)new CalculatedDamageVar((ValueProp)8)).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature? val) => (!((AbstractModel)card).IsCanonical) ? CombatManager.Instance.History.Entries.OfType<CardDrawnEntry>().Count((CardDrawnEntry e) => ((CombatHistoryEntry)e).HappenedThisTurn(card.CombatState) && ((CombatHistoryEntry)e).Actor == card.Owner.Creature && !e.FromHandDraw) : 0))
            };
        },
        [typeof(DevourLife)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new PowerVar<DevourLifeReworkPower>(1m),
                (DynamicVar)new EnergyVar(1),
                (DynamicVar)new IntVar("Strength", 1m)
            };
        },
        // 灰烬之灵：保留原版键名 BlockOnExhaust（原版 OnUpgrade 会读它，缺了升级会抛
        // KeyNotFoundException），数值与能力里真正用的常量共用一份，卡面再引用这个键。
        [typeof(SpiritOfAsh)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                new DynamicVar("BlockOnExhaust", SpiritOfAshReworkPower.BlockPerLayer),
                (DynamicVar)new IntVar("PickCount", 1m)
            };
        },
        [typeof(Scourge)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new PowerVar<DoomPower>(15m),
                (DynamicVar)new CardsVar(2),
                (DynamicVar)new IntVar("Transfer", 10m)
            };
        },
        // 死亡之门：升级前后各 -1，等于回到原版数值 6(7)，所以这里不再覆盖。
        // [typeof(DeathsDoor)] = (CardModel _) =>
        // {
        //     return new DynamicVar[2]
        //     {
        //         (DynamicVar)new BlockVar(7m, (ValueProp)8),
        //         (DynamicVar)new RepeatVar(2)
        //     };
        // },
        [typeof(Delay)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new BlockVar(14m, (ValueProp)8),
                (DynamicVar)new EnergyVar(1)
            };
        },
        [typeof(Oblivion)] = (CardModel _) => new DynamicVar[1] { (DynamicVar)(object)new PowerVar<DoomPower>(5m) },
        [typeof(NegativePulse)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new BlockVar(9m, (ValueProp)8),
                (DynamicVar)new PowerVar<DoomPower>(12m),
                (DynamicVar)new IntVar("SelfDoom", 6m)
            };
        },
        [typeof(Invoke)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new SummonVar(4m),
                (DynamicVar)new EnergyVar(2)
            };
        },
        [typeof(Afterlife)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new SummonVar(10m) };
        },
        [typeof(PullAggro)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new SummonVar(8m),
                (DynamicVar)new IntVar("GuardTurns", 1m)
            };
        },
        [typeof(Veilpiercer)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new DamageVar(11m, (ValueProp)8) };
        },
        [typeof(SicEm)] = (CardModel _) =>
        {
            // Summon 只用于卡面展示：每次触发的召唤量固定 5（升级也不变，避免叠加）。
            return new DynamicVar[3]
            {
                (DynamicVar)new OstyDamageVar(8m, (ValueProp)8),
                (DynamicVar)new PowerVar<RelentlessPower>(1m),
                (DynamicVar)new SummonVar(RelentlessPower.SummonPerTrigger)
            };
        },
        [typeof(PullFromBelow)] = (CardModel _) =>
        {
            return new DynamicVar[4]
            {
                (DynamicVar)new DamageVar(4m, (ValueProp)8),
                (DynamicVar)new CalculationBaseVar(0m),
                (DynamicVar)new CalculationExtraVar(1m),
                (DynamicVar)((CalculatedVar)new CalculatedHitCountVar("CalculatedHits")).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature val) => (!((AbstractModel)card).IsCanonical) ? CombatManager.Instance.History.Entries.OfType<CardPlayFinishedEntry>().Count((CardPlayFinishedEntry e) => e.CardPlay.Player == card.Owner && e.WasEthereal) : 0))
            };
        },
        [typeof(Melancholy)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new BlockVar(12m, (ValueProp)8),
                (DynamicVar)new EnergyVar(1)
            };
        },
        [typeof(Parse)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new CardsVar(3),
                (DynamicVar)new PowerVar<DoomPower>(6m)
            };
        },
        [typeof(Dirge)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new SummonVar(5m) };
        },
        [typeof(Spur)] = (CardModel _) =>
        {
            return new DynamicVar[5]
            {
                (DynamicVar)new CalculationBaseVar(0m),
                (DynamicVar)new CalculationExtraVar(1m),
                (DynamicVar)new HealVar(9m),
                (DynamicVar)new SummonVar(0m),
                (DynamicVar)((CalculatedVar)new CalculatedBlockVar((ValueProp)8)).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature? val) => SpurBlockPreview(card)))
            };
        },
        [typeof(Putrefy)] = (CardModel _) =>
        {
            return new DynamicVar[1] { new DynamicVar("Power", 1m) };
        },
        [typeof(Countdown)] = (CardModel _) => new DynamicVar[1] { (DynamicVar)(object)new PowerVar<CountdownReworkPower>(7m) },
        // 血肉戏法：5 → 8（升级 +3 → 11）
        [typeof(SleightOfFlesh)] = (CardModel _) => new DynamicVar[1] { (DynamicVar)(object)new PowerVar<SleightOfFleshPower>(8m) },
        // 得力助手：4 → 5（升级 +2 → 7）
        // 得力助手：伤害 5（升级 7）。
        // 注意 EnergyVar(2) 必须保留——原版 AfterCardPlayedLate 里要读 DynamicVars.Energy
        // 来判断「本回合打出的能量 >= 2 就回手」，漏了它会在打出时抛 KeyNotFoundException 把战斗搞死。
        [typeof(RightHandHand)] = (CardModel _) => new DynamicVar[2]
        {
            (DynamicVar)new OstyDamageVar(5m, ValueProp.Move),
            (DynamicVar)new EnergyVar(2),
        },
        [typeof(Haunt)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new HpLossVar(8m) };
        },
        [typeof(Calcify)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new PowerVar<CalcifyPower>(4m),
                (DynamicVar)new BlockVar(3m, (ValueProp)4),
                (DynamicVar)new SummonVar(2m)
            };
        },
        [typeof(Cleanse)] = (CardModel _) =>
        {
            return new DynamicVar[4]
            {
                (DynamicVar)new CalculationBaseVar(0m),
                (DynamicVar)new CalculationExtraVar(1m),
                (DynamicVar)new PowerVar<DoomPower>(10m),
                (DynamicVar)((CalculatedVar)new CalculatedBlockVar((ValueProp)8)).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature? val) => CleanseBlockPreview(card)))
            };
        },
        [typeof(DrainPower)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new DamageVar(11m, (ValueProp)8),
                (DynamicVar)new CardsVar(3)
            };
        },
        [typeof(Debilitate)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new DamageVar(10m, (ValueProp)8),
                (DynamicVar)new PowerVar<DebilitatePower>(3m)
            };
        },
        [typeof(Shroud)] = (CardModel _) =>
        {
            // 厄运之衣：3 点格挡（升级 +2 → 5）
            return new DynamicVar[1] { (DynamicVar)new BlockVar(3m, (ValueProp)4) };
        },
        [typeof(Defy)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new BlockVar(9m, (ValueProp)8),
                (DynamicVar)new PowerVar<WeakPower>(1m)
            };
        },
        [typeof(Undeath)] = (CardModel _) =>
        {
            // 不死：原版 7 点格挡（升级 +2 → 9），这里两个数值都下调 1 → 6 / 8
            return new DynamicVar[1] { (DynamicVar)new BlockVar(6m, (ValueProp)4) };
        },
        [typeof(CaptureSpirit)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new DamageVar(3m, (ValueProp)14),
                (DynamicVar)new CardsVar(3),
                new DynamicVar("StrengthLoss", 3m)
            };
        },
        [typeof(EnfeeblingTouch)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                new DynamicVar("StrengthLoss", 12m),
                (DynamicVar)new PowerVar<DoomPower>(6m)
            };
        },
        [typeof(Sacrifice)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new CalculationBaseVar(0m),
                (DynamicVar)new CalculationExtraVar(1m),
                (DynamicVar)((CalculatedVar)new CalculatedBlockVar((ValueProp)8)).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature? val) => SacrificeBlockFrom(card)))
            };
        },
        [typeof(Deathbringer)] = (CardModel _) => new DynamicVar[2]
        {
            (DynamicVar)new PowerVar<DoomPower>(42m),
            (DynamicVar)new PowerVar<WeakPower>(2m)
        },
        [typeof(EndOfDays)] = (CardModel _) => new DynamicVar[1] { (DynamicVar)(object)new PowerVar<DoomPower>(35m) },
        [typeof(SoulStorm)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new CalculationBaseVar(12m),
                (DynamicVar)new ExtraDamageVar(6m),
                (DynamicVar)((CalculatedVar)new CalculatedDamageVar((ValueProp)8)).WithMultiplier((Func<CardModel, Creature, decimal>)((CardModel card, Creature val) => SoulStormFuel(card)))
            };
        },
        [typeof(Misery)] = (CardModel _) => new DynamicVar[1] { (DynamicVar)(object)new PowerVar<WeakPower>(1m) },
        [typeof(Hang)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new DamageVar(13m, (ValueProp)8) };
        },
        [typeof(Neurosurge)] = (CardModel _) =>
        {
            return new DynamicVar[3]
            {
                (DynamicVar)new PowerVar<NeurosurgePower>(5m),
                (DynamicVar)new EnergyVar(3),
                (DynamicVar)new CardsVar(2)
            };
        },
        [typeof(BansheesCry)] = (CardModel _) =>
        {
            return new DynamicVar[2]
            {
                (DynamicVar)new DamageVar(36m, (ValueProp)8),
                (DynamicVar)new EnergyVar(2)
            };
        },
        [typeof(LegionOfBone)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new SummonVar(8m) };
        },
        [typeof(Reanimate)] = (CardModel _) =>
        {
            return new DynamicVar[1] { (DynamicVar)new SummonVar(5m) };
        },
        [typeof(Wisp)] = (CardModel _) =>
        {
            // 鬼火：2 费（能量图标）+ 11 层自我灾厄；升级只加「保留」（走原版 OnUpgrade）。
            // 这张的 Vars 曾经在批量脚本事故里被整条吞掉，导致卡面花括号原样输出、OnPlay 读不到
            // DynamicVars.Energy / Doom 而直接抛异常 —— 别删这三个键。
            return new DynamicVar[2]
            {
                (DynamicVar)new EnergyVar(2),
                (DynamicVar)new PowerVar<DoomPower>(11m)
            };
        }
    };

    private const int HitsPerFifteen = 15;

    private const int HitsPerFourteen = 14;

    public static readonly Dictionary<Type, Func<CardModel, PlayerChoiceContext, CardPlay, Task>> Play = new Dictionary<Type, Func<CardModel, PlayerChoiceContext, CardPlay, Task>>
    {
        // 剥夺已改回 1 费单次攻击（用户 2026-12-12：X 费改回 1 费、移除保留、伤害 11(14)、灵魂不变），
        // 效果交回原版 OnPlay（伤害 + 生成一张灵魂放进抽牌堆）。原 X 次砍击写法备查：
        // [typeof(Reave)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) => { ... }
        // Fear: no damage, only Vulnerable
        [typeof(Fear)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target == null) return;
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            await PowerCmd.Apply<VulnerablePower>(ctx, target, ((DynamicVar)card.DynamicVars.Vulnerable).BaseValue, card.Owner.Creature, card, false);
        },
        [typeof(Defile)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await DamageCmd.Attack(((DynamicVar)card.DynamicVars.Damage).BaseValue).FromCard(card, play).Targeting(target)
                    .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                    .Execute(ctx);
                await DoomUtil.TransferToEnemy(ctx, card, target, ((DynamicVar)card.DynamicVars.Doom).BaseValue);
            }
        },
        [typeof(BlightStrike)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await DoomUtil.ApplyToSelf(ctx, card, 4m);
                int num = (await DamageCmd.Attack(((DynamicVar)card.DynamicVars.Damage).BaseValue).FromCard(card, play).Targeting(target)
                    .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                    .Execute(ctx)).Results.SelectMany((List<DamageResult> r) => r).Sum((DamageResult r) => r.TotalDamage);
                await PowerCmd.Apply<DoomPower>(ctx, target, (decimal)num, card.Owner.Creature, card, false);
            }
        },
        [typeof(Snap)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null && !Osty.CheckMissingWithAnim(card.Owner))
            {
                Creature osty = card.Owner.Osty;
                if (osty != null)
                {
                    await DamageCmd.Attack(((DynamicVar)card.DynamicVars.OstyDamage).BaseValue).FromOsty(osty, card, play).Targeting(target)
                        .WithHitFx("vfx/vfx_attack_blunt", (string)null, "blunt_attack.mp3")
                        .Execute(ctx);
                    int num = (int)((DynamicVar)card.DynamicVars.Cards).BaseValue;
                    if (num > 0)
                    {
                        CardSelectorPrefs val = new CardSelectorPrefs(new LocString("cards", "SNAP.selectionScreenPrompt"), num);
                        foreach (CardModel item in await CardSelectCmd.FromHand(ctx, card.Owner, val, (Func<CardModel, bool>)((CardModel c) => !c.Keywords.Contains((CardKeyword)5)), (AbstractModel)(object)card))
                        {
                            CardCmd.ApplyKeyword(item, new CardKeyword[1] { (CardKeyword)5 });
                        }
                    }
                }
            }
        },
        [typeof(PullFromBelow)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await PowerCmd.Apply<PullFromBelowPower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);
            Logger log = Main.Log;
            PullFromBelowPower power = card.Owner.Creature.GetPower<PullFromBelowPower>();
            log.Info("[NecroRework] 亡魂牵引：已施加，当前层数 = " + (((power != null) ? ((PowerModel)power).Amount.ToString() : null) ?? "无"), 1);
            Creature target = play.Target;
            if (target != null)
            {
                int num = (int)((CalculatedVar)card.DynamicVars["CalculatedHits"]).Calculate(target);
                if (num > 0)
                {
                    await DamageCmd.Attack(((DynamicVar)card.DynamicVars.Damage).BaseValue).WithHitCount(num).FromCard(card, play)
                        .Targeting(target)
                        .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                        .Execute(ctx);
                }
            }
        },
        [typeof(Wisp)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await PlayerCmd.GainEnergy((decimal)((DynamicVar)card.DynamicVars.Energy).IntValue, card.Owner);
            await DoomUtil.ApplyToSelf(ctx, card, ((DynamicVar)card.DynamicVars.Doom).BaseValue);
        },
        [typeof(Scourge)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                await DoomUtil.TransferToEnemy(ctx, card, target, card.DynamicVars["Transfer"].BaseValue);
                await PowerCmd.Apply<DoomPower>(ctx, target, ((DynamicVar)card.DynamicVars.Doom).BaseValue, card.Owner.Creature, card, false);
                await CardPileCmd.Draw(ctx, ((DynamicVar)card.DynamicVars.Cards).BaseValue, card.Owner, false);
            }
        },
        [typeof(NegativePulse)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            await DoomUtil.ApplyToSelf(ctx, card, card.DynamicVars["SelfDoom"].BaseValue);
            await CreatureCmd.GainBlock(card.Owner.Creature, card.DynamicVars.Block, play, false);
            foreach (Creature hittableEnemy in card.CombatState.HittableEnemies)
            {
                await PowerCmd.Apply<DoomPower>(ctx, hittableEnemy, ((DynamicVar)card.DynamicVars.Doom).BaseValue, card.Owner.Creature, card, false);
            }
        },
        [typeof(Afterlife)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature osty = card.Owner.Osty;
            bool wasAlive = osty != null && osty.IsAlive;
            await CreatureCmd.TriggerAnim(card.Owner.Creature, Necrobinder.GetSummonAnimIfApplicable(card.Owner.Character), Necrobinder.GetSummonDelayIfApplicable(card.Owner.Character));
            await OstyCmd.Summon(ctx, card.Owner, ((DynamicVar)card.DynamicVars.Summon).BaseValue, (AbstractModel)(object)card);
            if (wasAlive)
            {
                Creature osty2 = card.Owner.Osty;
                decimal num = ((osty2 != null && osty2.IsAlive) ? Math.Floor((decimal)osty2.CurrentHp / 14m) : 0m);
                if (!(num <= 0m))
                {
                    await PowerCmd.Apply<DoomWardPower>(ctx, card.Owner.Creature, num, card.Owner.Creature, card, false);
                }
            }
        },
        [typeof(GraveWarden)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            await CreatureCmd.GainBlock(card.Owner.Creature, card.DynamicVars.Block, play, false);
            IEnumerable<Soul> enumerable = Soul.Create(card.Owner, ((DynamicVar)card.DynamicVars.Cards).IntValue, card.CombatState);
            if (card.IsUpgraded)
            {
                foreach (Soul item2 in enumerable)
                {
                    CardCmd.Upgrade((CardModel)(object)item2, (CardPreviewStyle)1);
                }
            }
            CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardsToCombat((IEnumerable<CardModel>)enumerable, (PileType)1, card.Owner, (CardPilePosition)3), 1.2f, (CardPreviewStyle)1);
        },
        [typeof(Defy)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                await DoomUtil.ApplyToSelf(ctx, card, 9m);
                await CreatureCmd.GainBlock(card.Owner.Creature, card.DynamicVars.Block, play, false);
                await PowerCmd.Apply<WeakPower>(ctx, target, ((DynamicVar)card.DynamicVars.Weak).BaseValue, card.Owner.Creature, card, false);
            }
        },
        [typeof(PullAggro)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, Necrobinder.GetSummonAnimIfApplicable(card.Owner.Character), Necrobinder.GetSummonDelayIfApplicable(card.Owner.Character));
            await OstyCmd.Summon(ctx, card.Owner, ((DynamicVar)card.DynamicVars.Summon).BaseValue, (AbstractModel)(object)card);
            Creature osty = card.Owner.Osty;
            if (osty != null && osty.IsAlive)
            {
                decimal turns = card.DynamicVars["GuardTurns"].BaseValue;
                await PowerCmd.Apply<OstyGuardPower>(ctx, osty, turns, card.Owner.Creature, card, false);
                await PowerCmd.Apply<SpilloverPower>(ctx, card.Owner.Creature, turns, card.Owner.Creature, card, false);
            }
        },
        [typeof(SicEm)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                bool hadCounter = target.GetPower<SicEmCounterPower>() != null;
                RelentlessPower.BeginSuppress();
                try
                {
                    if (!Osty.CheckMissingWithAnim(card.Owner))
                    {
                        Creature osty = card.Owner.Osty;
                        if (osty != null)
                        {
                            await DamageCmd.Attack(((DynamicVar)card.DynamicVars.OstyDamage).BaseValue).FromOsty(osty, card, play).Targeting(target)
                                .WithHitFx("vfx/vfx_attack_blunt", (string)null, "blunt_attack.mp3")
                                .Execute(ctx);
                        }
                    }
                }
                finally
                {
                    RelentlessPower.EndSuppress();
                }
                await PowerCmd.Apply<RelentlessPower>(ctx, target, card.DynamicVars["RelentlessPower"].BaseValue, card.Owner.Creature, card, false);

                // 计数器只在「敌人真的挂上了紧追不放」时存在：
                // 被人工制品挡掉的话这里拿不到能力，就不要凭空造一个永远不消失的计数器。
                RelentlessPower power = target.GetPower<RelentlessPower>();
                if (power == null)
                {
                    if (target.GetPower<SicEmCounterPower>() is { } stale)
                    {
                        await PowerCmd.Remove(stale);
                    }
                }
                else if (!hadCounter)
                {
                    await PowerCmd.Apply<SicEmCounterPower>(ctx, target, 2m, card.Owner.Creature, card, false);
                }
                else
                {
                    await power.Advance(ctx);
                }
            }
        },
        [typeof(Parse)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await DoomUtil.ApplyToSelf(ctx, card, 6m);
            await CardPileCmd.Draw(ctx, ((DynamicVar)card.DynamicVars.Cards).BaseValue, card.Owner, false);
        },
        [typeof(Dirge)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            int x = card.ResolveEnergyXValue();
            for (int i = 0; i < x; i++)
            {
                await OstyCmd.Summon(ctx, card.Owner, ((DynamicVar)card.DynamicVars.Summon).BaseValue, (AbstractModel)(object)card);
            }
            List<Soul> list = Soul.Create(card.Owner, x + 2, card.CombatState).ToList();
            if (card.IsUpgraded)
            {
                foreach (Soul item3 in list)
                {
                    CardCmd.Upgrade((CardModel)(object)item3, (CardPreviewStyle)1);
                }
            }
            CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardsToCombat((IEnumerable<CardModel>)list, (PileType)1, card.Owner, (CardPilePosition)3), 1.2f, (CardPreviewStyle)1);
        },
        [typeof(Spur)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            // 玩家先固定获得 1 点力量（升级不改变），再走「回复奥斯提 → 按本回合已回复量给格挡」。
            await PowerCmd.Apply<StrengthPower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);

            Creature osty = card.Owner.Osty;
            if (osty != null && osty.IsAlive)
            {
                await CreatureCmd.Heal(osty, ((DynamicVar)card.DynamicVars.Heal).BaseValue, true);
                decimal num = OstyHpGainTracker.GainedThisTurn(card.Owner);
                if (!(num <= 0m))
                {
                    await CreatureCmd.GainBlock(card.Owner.Creature, num, (ValueProp)8, play, false);
                }
            }
        },
        [typeof(Putrefy)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                decimal amount = card.DynamicVars["Power"].BaseValue;
                for (int i = 0; i < 2; i++)
                {
                    await PowerCmd.Apply<WeakPower>(ctx, target, amount, card.Owner.Creature, card, false);
                }
                for (int i = 0; i < 2; i++)
                {
                    await PowerCmd.Apply<VulnerablePower>(ctx, target, amount, card.Owner.Creature, card, false);
                }
            }
        },
        [typeof(Countdown)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            await PowerCmd.Apply<CountdownReworkPower>(ctx, card.Owner.Creature, card.DynamicVars["CountdownReworkPower"].BaseValue, card.Owner.Creature, card, false);
        },
        [typeof(Haunt)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            await PowerCmd.Apply<HauntPower>(ctx, card.Owner.Creature, ((DynamicVar)card.DynamicVars.HpLoss).BaseValue, card.Owner.Creature, card, false);
            if (card.IsUpgraded)
            {
                CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardsToCombat((IEnumerable<CardModel>)Soul.Create(card.Owner, 1, card.CombatState), (PileType)2, card.Owner, (CardPilePosition)1), 1.2f, (CardPreviewStyle)1);
            }
        },
        [typeof(Calcify)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            CalcifyGuard.CountPlay(card.Owner.Creature);
            await PowerCmd.Apply<CalcifyPower>(ctx, card.Owner.Creature, card.DynamicVars["CalcifyPower"].BaseValue, card.Owner.Creature, card, false);
            CalcifyGuard.Add(card.Owner.Creature, ((DynamicVar)card.DynamicVars.Block).BaseValue);
            CalcifyGuard.AddSummon(card.Owner.Creature, ((DynamicVar)card.DynamicVars.Summon).BaseValue);
        },
        [typeof(Cleanse)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            int budget = (int)((DynamicVar)card.DynamicVars.Doom).BaseValue;
            int removed = 0;
            int fromSelf = Math.Min(DoomUtil.PlayerDoom(card), budget);
            if (fromSelf > 0)
            {
                await DoomUtil.RemoveDoom(ctx, card, card.Owner.Creature, fromSelf);
                removed += fromSelf;
            }
            if (removed < budget)
            {
                Creature osty = card.Owner.Osty;
                if (osty != null && osty.IsAlive)
                {
                    int fromOsty = Math.Min(DoomUtil.DoomOf(osty), budget - removed);
                    if (fromOsty > 0)
                    {
                        await DoomUtil.RemoveDoom(ctx, card, osty, fromOsty);
                        removed += fromOsty;
                    }
                }
            }
            if (removed > 0)
            {
                await CreatureCmd.GainBlock(card.Owner.Creature, (decimal)removed, (ValueProp)8, play, false);
            }
            CardPile pile = PileTypeExtensions.GetPile((PileType)1, card.Owner);
            CardModel picked = null;
            if (pile != null && pile.Cards.Count > 0)
            {
                try
                {
                    picked = (await CardSelectCmd.FromCombatPile(ctx, pile, card.Owner, new CardSelectorPrefs(CardSelectorPrefs.ExhaustSelectionPrompt, 1))).FirstOrDefault();
                }
                catch (Exception ex)
                {
                    Main.Log.Info("洁净：选牌跳过：" + ex.Message, 1);
                }
            }
            else
            {
                Main.Log.Info("洁净：抽牌堆为空，跳过消耗（灾厄与格挡照常结算）", 1);
            }
            if (picked != null)
            {
                await CardCmd.Exhaust(ctx, picked, false, false);
            }
        },
        [typeof(CaptureSpirit)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                await CreatureCmd.Damage(ctx, target, card.DynamicVars.Damage, card, play);
                CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardsToCombat((IEnumerable<CardModel>)Soul.Create(card.Owner, ((DynamicVar)card.DynamicVars.Cards).IntValue, card.CombatState).ToList(), (PileType)1, card.Owner, (CardPilePosition)3), 1.2f, (CardPreviewStyle)1);
                await PowerCmd.Apply<CaptureSpiritStrengthDownPower>(ctx, target, card.DynamicVars["StrengthLoss"].BaseValue, card.Owner.Creature, card, false);
            }
        },
        [typeof(EnfeeblingTouch)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                await DoomUtil.ApplyToSelf(ctx, card, ((DynamicVar)card.DynamicVars.Doom).BaseValue);
                await PowerCmd.Apply<EnfeeblingTouchPower>(ctx, target, card.DynamicVars["StrengthLoss"].BaseValue, card.Owner.Creature, card, false);
            }
        },
        [typeof(DevourLife)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            DevourLifeReworkPower power = await PowerCmd.Apply<DevourLifeReworkPower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);
            power?.AddStack(card.IsUpgraded);
        },
        [typeof(SpiritOfAsh)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            await PowerCmd.Apply<SpiritOfAshReworkPower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);
        },
        // 扫荡凝视：对所有敌人造成 5（9）点伤害两次。
        // 段数交给引擎的 Hook.ModifyAttackHitCount 处理（带「拇指夹」时会变 3 段），
        // 卡面文字由 src\SweepingGazeHits.cs 同步成 2 次 / 3 次。
        [typeof(SweepingGaze)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            if (Osty.CheckMissingWithAnim(card.Owner)) return;

            var command = DamageCmd.Attack(((DynamicVar)card.DynamicVars.OstyDamage).BaseValue)
                .FromOsty(card.Owner.Osty, card, play)
                .TargetingAllOpponents(card.CombatState)
                .WithHitCount(2)
                .WithHitFx("vfx/vfx_attack_blunt", (string)null, "blunt_attack.mp3");

            await command.Execute(ctx);
            Main.Log.Info($"[{Main.ModId}] 扫荡凝视：实际打出了 {command.Results?.Count() ?? 0} 段");
        },
        [typeof(NecroMastery)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            await OstyCmd.Summon(ctx, card.Owner, ((DynamicVar)card.DynamicVars.Summon).BaseValue, (AbstractModel)(object)card);
            await PowerCmd.Apply<NecroMasteryPower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);
            await PowerCmd.Apply<NecroMasteryGuardPower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);
        },
        [typeof(BoneShards)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            if (!Osty.CheckMissingWithAnim(card.Owner))
            {
                Creature osty = card.Owner.Osty;
                await DamageCmd.Attack(((DynamicVar)card.DynamicVars.OstyDamage).BaseValue).FromOsty(osty, card, play).TargetingAllOpponents(card.CombatState)
                    .WithHitFx("vfx/vfx_attack_blunt", (string)null, "blunt_attack.mp3")
                    .Execute(ctx);
                await CreatureCmd.GainBlock(card.Owner.Creature, card.DynamicVars.Block, play, false);
                await PowerCmd.Apply<WeakPower>(ctx, (IEnumerable<Creature>)card.CombatState.HittableEnemies, 1m, card.Owner.Creature, card, false);
                Creature osty2 = card.Owner.Osty;
                if (osty2 != null && osty2.IsAlive)
                {
                    decimal num = Math.Ceiling((decimal)osty2.CurrentHp / 2m);
                    if (num > 0m)
                    {
                        await CreatureCmd.Damage(ctx, osty2, num, (ValueProp)6, card, play);
                    }
                }
            }
        },
        // 雕琢打击：升级后除了原版的 +3 伤害，还能多选一张牌上虚无。
        [typeof(SculptingStrike)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            if (play.Target == null)
            {
                return;
            }

            await DamageCmd.Attack(card.DynamicVars.Damage.BaseValue)
                .FromCard(card, play)
                .Targeting(play.Target)
                .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                .Execute(ctx);

            int picks = card.IsUpgraded ? 2 : 1;

            LocString prompt = card.IsUpgraded
                ? new LocString("cards", "SCULPTING_STRIKE.selectionPromptUpgraded")
                : new LocString("cards", "SCULPTING_STRIKE.selectionScreenPrompt");

            IEnumerable<CardModel> chosen = await CardSelectCmd.FromHand(
                ctx,
                card.Owner,
                new CardSelectorPrefs(prompt, picks),
                (CardModel c) => !c.GetKeywordsWithSources(KeywordSources.Local).Contains(CardKeyword.Ethereal),
                card);

            foreach (CardModel pick in chosen)
            {
                CardCmd.ApplyKeyword(pick, CardKeyword.Ethereal);
            }
        },
        [typeof(DrainPower)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target == null)
            {
                return;
            }
            await DamageCmd.Attack(((DynamicVar)card.DynamicVars.Damage).BaseValue).FromCard(card, play).Targeting(target)
                .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                .Execute(ctx);
            List<CardModel> list = PileTypeExtensions.GetPile((PileType)3, card.Owner).Cards.Where((CardModel c) => c.IsUpgradable).ToList();
            IEnumerable<CardModel> source;
            if (!card.IsUpgraded)
            {
                source = IEnumerableExtensions.TakeRandom<CardModel>((IEnumerable<CardModel>)list, ((DynamicVar)card.DynamicVars.Cards).IntValue, card.Owner.RunState.Rng.CombatCardSelection);
            }
            else
            {
                IEnumerable<CardModel> enumerable = list;
                source = enumerable;
            }
            foreach (CardModel item4 in source.ToList())
            {
                CardCmd.Upgrade(item4, (CardPreviewStyle)1);
                CardCmd.Preview(item4, 1.2f, (CardPreviewStyle)1);
            }
        },
        [typeof(GlimpseBeyond)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            List<Creature> list = (from c in card.CombatState.GetTeammatesOf(card.Owner.Creature)
                where c != null && c.IsAlive && c.IsPlayer
                select c).ToList();
            foreach (Creature creature in list)
            {
                Player player = creature.Player;
                if (player != null)
                {
                    List<Soul> list2 = Soul.Create(player, ((DynamicVar)card.DynamicVars.Cards).IntValue, card.CombatState).ToList();
                    foreach (Soul item5 in list2)
                    {
                        SoulEnchantmentRoll.ApplyRandom((CardModel)(object)item5, card.Owner);
                    }
                    IReadOnlyList<CardPileAddResult> readOnlyList = await CardPileCmd.AddGeneratedCardsToCombat((IEnumerable<CardModel>)list2, (PileType)1, card.Owner, (CardPilePosition)3);
                    if (LocalContext.IsMe(creature))
                    {
                        CardCmd.PreviewCardPileAdd(readOnlyList, 1.2f, (CardPreviewStyle)1);
                    }
                }
            }
        },
        [typeof(HighFive)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            if (!Osty.CheckMissingWithAnim(card.Owner))
            {
                await DamageCmd.Attack(((DynamicVar)card.DynamicVars.OstyDamage).BaseValue).FromOsty(card.Owner.Osty, card, play).TargetingAllOpponents(card.CombatState)
                    .WithHitFx("vfx/vfx_attack_blunt", (string)null, "blunt_attack.mp3")
                    .Execute(ctx);
                await PowerCmd.Apply<VulnerablePower>(ctx, (IEnumerable<Creature>)card.CombatState.HittableEnemies, ((DynamicVar)card.DynamicVars.Vulnerable).BaseValue, card.Owner.Creature, card, false);
                int num = DoomUtil.PlayerDoom(card);
                if (num > 0)
                {
                    DoomUtil.TransferToOsty(ctx, card, (num + 1) / 2);
                }
            }
        },
        [typeof(Mend)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            await CreatureCmd.GainBlock(card.Owner.Creature, card.DynamicVars.Block, play, false);
            foreach (CardModel item6 in (await CardSelectCmd.FromHand(ctx, card.Owner, new CardSelectorPrefs(new LocString("cards", "MEND.selectionScreenPrompt"), 0, 3), (Func<CardModel, bool>)null, (AbstractModel)(object)card)).ToList())
            {
                item6.GiveSingleTurnRetain();
                if (item6.Keywords.Contains((CardKeyword)2))
                {
                    MendWard.SuppressEthereal(item6);
                }
            }
        },
        [typeof(SentryMode)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            SentryModePower val = await PowerCmd.Apply<SentryModePower>(ctx, card.Owner.Creature, card.DynamicVars["SentryModePower"].BaseValue, card.Owner.Creature, card, false);
            if (card.IsUpgraded && val != null)
            {
                SentryModePlus.Mark((PowerModel)(object)val);
            }
        },
        [typeof(Seance)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Player owner = card.Owner;
            List<CardModel> selection = (await CardSelectCmd.FromCombatPile(ctx, PileTypeExtensions.GetPile((PileType)1, owner), owner, new CardSelectorPrefs(CardSelectorPrefs.TransformSelectionPrompt, 1))).ToList();
            await CreatureCmd.TriggerAnim(owner.Creature, "Cast", owner.Character.CastAnimDelay);
            foreach (CardModel item7 in selection)
            {
                await CardCmd.TransformTo<Soul>(item7, (CardPreviewStyle)1);
            }
            // 按「节点横坐标」取最右边那张：CardPile.Cards 是插入顺序，
            // 打出别的牌之后列表顺序和玩家看到的左→右排布可能对不上。
            CardModel val = HandOrder.RightmostCard(owner)
                ?? PileTypeExtensions.GetPile((PileType)2, owner).Cards.LastOrDefault();
            if (val != null)
            {
                await CardCmd.TransformTo<Soul>(val, (CardPreviewStyle)1);
            }
        },
        [typeof(Sacrifice)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            if (!Osty.CheckMissingWithAnim(card.Owner))
            {
                Creature osty = card.Owner.Osty;
                decimal blockGain = SacrificeBlockFrom(card);
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                if (blockGain > 0m)
                {
                    await CreatureCmd.Damage(ctx, osty, blockGain, (ValueProp)14, card, play);
                }
                await CreatureCmd.GainBlock(card.Owner.Creature, blockGain, (ValueProp)8, play, false);
                int num = DoomUtil.PlayerDoom(card);
                if (num > 0)
                {
                    DoomUtil.TransferToOsty(ctx, card, num);
                }
            }
        },
        [typeof(Deathbringer)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            await DoomUtil.ApplyToSelf(ctx, card, 13m);
            if (card.CombatState == null) return;

            // 原版这张牌永远由玩家打出，HittableEnemies 就是「玩家的敌人」。
            // 但角色 Boss（玩家 Boss mod 里的亡灵契约师）也会打这张牌，那时它要打的是玩家方，
            // 再按 HittableEnemies 取就会打到自己人身上。这里按施法者阵营取目标。
            bool casterIsPlayer = card.Owner.Creature.Side == CombatSide.Player;
            List<Creature> targets = casterIsPlayer
                ? card.CombatState.HittableEnemies.ToList()
                : card.CombatState.PlayerCreatures.Where(c => c.IsHittable).ToList();

            // 敌方亡灵契约师打死亡使者时，奥斯提不吃这一发的灾厄与虚弱（其余来源照常）。
            if (!casterIsPlayer)
            {
                int before = targets.Count;
                targets = targets.Where(c => c.PetOwner == null).ToList();
                if (before != targets.Count)
                {
                    Main.Log.Info($"[{Main.ModId}] 敌方死亡使者：跳过奥斯提 {before - targets.Count} 只，只对玩家本体生效");
                }
            }

            if (targets.Count == 0) return;

            await PowerCmd.Apply<DoomPower>(ctx, (IEnumerable<Creature>)targets, ((DynamicVar)card.DynamicVars.Doom).BaseValue, card.Owner.Creature, card, false);
            await PowerCmd.Apply<WeakPower>(ctx, (IEnumerable<Creature>)targets, ((DynamicVar)card.DynamicVars.Weak).BaseValue, card.Owner.Creature, card, false);
        },
        [typeof(SharedFate)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                await PowerCmd.Apply<StrengthPower>(ctx, card.Owner.Creature, -card.DynamicVars["PlayerStrengthLoss"].BaseValue, card.Owner.Creature, card, false);
                await PowerCmd.Apply<StrengthPower>(ctx, target, -card.DynamicVars["EnemyStrengthLoss"].BaseValue, card.Owner.Creature, card, false);
                // 每次都叠一层（能力是 Counter）：叠 2 层时敌人涨 1 点力量，奥斯提拿 2 点。
                await PowerCmd.Apply<OstySharedFatePower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);
            }
        },
        [typeof(CallOfTheVoid)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "PowerUp", card.Owner.Character.PowerUpAnimDelay);
            await PowerCmd.Apply<CallOfTheVoidPower>(ctx, card.Owner.Creature, ((DynamicVar)card.DynamicVars.Cards).BaseValue, card.Owner.Creature, card, false);
            List<CardModel> list = (from c in card.Owner.Character.CardPool.GetUnlockedCards(card.Owner.UnlockState, card.Owner.RunState.CardMultiplayerConstraint)
                where c.CanonicalKeywords.Contains((CardKeyword)2)
                select c).ToList();
            if (list.Count == 0)
            {
                Main.Log.Info("[NecroRework] 虚空之唤：卡池里没有虚无牌，跳过选择", 1);
            }
            else
            {
                List<CardModel> list2 = CardFactory.GetDistinctForCombat(card.Owner, (IEnumerable<CardModel>)list, 3, card.Owner.RunState.Rng.CombatCardGeneration).ToList();
                if (list2.Count == 0)
                {
                    Main.Log.Info($"[{"NecroRework"}] 虚空之唤：抽不出可展示的虚无牌（候选 {list.Count} 张），跳过选择", 1);
                }
                else
                {
                    CardModel val = ((list2.Count != 1) ? (await CardSelectCmd.FromChooseACardScreen(ctx, (IReadOnlyList<CardModel>)list2, card.Owner, true)) : list2[0]);
                    CardModel val2 = val;
                    if (val2 != null)
                    {
                        CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardToCombat(val2, (PileType)2, card.Owner, (CardPilePosition)1), 1.2f, (CardPreviewStyle)1);
                    }
                }
            }
        },
        [typeof(Misery)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
                await PowerCmd.Apply<WeakPower>(ctx, target, ((DynamicVar)card.DynamicVars.Weak).BaseValue, card.Owner.Creature, card, false);
                Dictionary<PowerModel, int> debuffAmounts = target.Powers.Where((PowerModel p) =>
                {
                    return (int)p.TypeForCurrentAmount == 2;
                }).Select((PowerModel p) =>
                {
                    return (Power: (PowerModel)((AbstractModel)p).ClonePreservingMutability(), Amount: p.Amount);
                }).ToDictionary(((PowerModel Power, int Amount) x) => x.Power, ((PowerModel Power, int Amount) x) => x.Amount);
                foreach (KeyValuePair<PowerModel, int> item8 in debuffAmounts.ToList())
                {
                    PowerModel key = item8.Key;
                    ITemporaryPower temporary = (ITemporaryPower)(object)((key is ITemporaryPower) ? key : null);
                    if (temporary != null)
                    {
                        KeyValuePair<PowerModel, int> keyValuePair = debuffAmounts.FirstOrDefault((KeyValuePair<PowerModel, int> p) => ((AbstractModel)p.Key).Id == ((AbstractModel)temporary.InternallyAppliedPower).Id);
                        if (keyValuePair.Key != null)
                        {
                            debuffAmounts[keyValuePair.Key] += item8.Value;
                        }
                    }
                }
                foreach (Creature enemy in card.CombatState.HittableEnemies)
                {
                    if (enemy != target)
                    {
                        foreach (KeyValuePair<PowerModel, int> item9 in debuffAmounts)
                        {
                            if (item9.Value != 0)
                            {
                                PowerModel val = PowerCmd.FindExistingInstanceForStacking(item9.Key, enemy, item9.Key.Applier);
                                if (val != null)
                                {
                                    await PowerCmd.ModifyAmount(ctx, val, (decimal)item9.Value, item9.Key.Applier, card, false);
                                }
                                else
                                {
                                    PowerModel val2 = (PowerModel)((AbstractModel)item9.Key).ClonePreservingMutability();
                                    await PowerCmd.Apply(ctx, val2, enemy, (decimal)item9.Value, item9.Key.Applier, card, false);
                                }
                            }
                        }
                    }
                }
            }
        },
        // 末日降临：先移除所有敌人的人工制品，再上灾厄（用户 2026-12-04 要求）。
        [typeof(EndOfDays)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            foreach (Creature enemy in card.CombatState.HittableEnemies)
            {
                if (enemy.HasPower<ArtifactPower>())
                {
                    await PowerCmd.Remove<ArtifactPower>(enemy);
                }
            }
            foreach (Creature enemy2 in card.CombatState.HittableEnemies)
            {
                await PowerCmd.Apply<DoomPower>(ctx, enemy2, ((DynamicVar)card.DynamicVars.Doom).BaseValue, card.Owner.Creature, card, false);
            }
            await DoomPower.DoomKill(DoomPower.GetDoomedCreatures(card.CombatState.HittableEnemies));
        },
        [typeof(TimesUp)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await DamageCmd.Attack(card.DynamicVars.CalculatedDamage).FromCard(card, play).Targeting(target)
                    .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                    .Execute(ctx);
                if (target.IsAlive && DoomUtil.DoomOf(target) <= 0)
                {
                    await PowerCmd.Apply<NeurosurgePower>(ctx, target, 15m, card.Owner.Creature, card, false);
                }
            }
        },
        [typeof(Hang)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await PowerCmd.Apply<WeakPower>(ctx, target, 1m, card.Owner.Creature, card, false);
                await DamageCmd.Attack(((DynamicVar)card.DynamicVars.Damage).BaseValue).FromCard(card, play).Targeting(target)
                    .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                    .Execute(ctx);
                if (target.IsAlive)
                {
                    int powerAmount = target.GetPowerAmount<HangPower>();
                    int num = Math.Max(2, powerAmount);
                    if (powerAmount + num > 999999999)
                    {
                        num = Math.Max(0, 999999999 - powerAmount);
                    }
                    await PowerCmd.Apply<HangPower>(ctx, target, (decimal)num, card.Owner.Creature, card, false);
                }
            }
        },
        [typeof(Eidolon)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, "Cast", card.Owner.Character.CastAnimDelay);
            CardPile pile = PileTypeExtensions.GetPile((PileType)4, card.Owner);
            if (pile != null && pile.Cards.Count != 0)
            {
                List<CardModel> list = pile.Cards.Where((CardModel c) => c.Keywords.Contains((CardKeyword)2) && !c.Keywords.Contains((CardKeyword)4)).ToList();
                if (list.Count != 0)
                {
                    foreach (CardModel item10 in (await CardSelectCmd.FromCombatPile(ctx, pile, card.Owner, new CardSelectorPrefs(new LocString("cards", "EIDOLON.selectionScreenPrompt"), 0, list.Count), (Func<CardModel, bool>)((CardModel c) => c.Keywords.Contains((CardKeyword)2) && !c.Keywords.Contains((CardKeyword)4)))).ToList())
                    {
                        CardPile pile2 = item10.Pile;
                        if (pile2 != null && (int)pile2.Type == 4)
                        {
                            await CardCmd.AutoPlay(ctx, item10, (Creature)null, (AutoPlayType)1, false, false);
                        }
                    }
                }
            }
        },
        [typeof(Severance)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            Creature target = play.Target;
            if (target != null)
            {
                await DamageCmd.Attack(((DynamicVar)card.DynamicVars.Damage).BaseValue).FromCard(card, play).Targeting(target)
                    .WithHitFx("vfx/vfx_attack_slash", (string)null, (string)null)
                    .Execute(ctx);
                List<Soul> souls = Soul.Create(card.Owner, 3, card.CombatState).ToList();
                if (card.IsUpgraded)
                {
                    foreach (Soul item11 in souls)
                    {
                        ((CardModel)item11).UpgradeInternal(false);
                    }
                }
                CardPileAddResult drawResult = await CardPileCmd.AddGeneratedCardToCombat((CardModel)(object)souls[0], (PileType)1, card.Owner, (CardPilePosition)3);
                CardPileAddResult discardResult = await CardPileCmd.AddGeneratedCardToCombat((CardModel)(object)souls[1], (PileType)3, card.Owner, (CardPilePosition)1);
                await CardPileCmd.AddGeneratedCardToCombat((CardModel)(object)souls[2], (PileType)2, card.Owner, (CardPilePosition)1);
                CardCmd.PreviewCardPileAdd((IReadOnlyList<CardPileAddResult>)new CardPileAddResult[2] { drawResult, discardResult }, 1.2f, (CardPreviewStyle)1);
            }
        },
        [typeof(LegionOfBone)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, Necrobinder.GetSummonAnimIfApplicable(card.Owner.Character), Necrobinder.GetSummonDelayIfApplicable(card.Owner.Character));
            Creature osty = card.Owner.Osty;
            int ostySummon = ((osty != null && osty.IsAlive) ? osty.CurrentHp : 0);
            List<Creature> allies = card.CombatState.PlayerCreatures.Where((Creature c) => c != null && c.IsAlive).ToList();
            foreach (Creature item12 in allies)
            {
                await OstyCmd.Summon(ctx, item12.Player, ((DynamicVar)card.DynamicVars.Summon).BaseValue, (AbstractModel)(object)card);
            }
            if (ostySummon > 0)
            {
                foreach (Creature item13 in allies)
                {
                    if (item13 != card.Owner.Creature)
                    {
                        await OstyCmd.Summon(ctx, item13.Player, (decimal)ostySummon, (AbstractModel)(object)card);
                    }
                }
            }
        },
        [typeof(Reanimate)] = async (CardModel card, PlayerChoiceContext ctx, CardPlay play) =>
        {
            await CreatureCmd.TriggerAnim(card.Owner.Creature, Necrobinder.GetSummonAnimIfApplicable(card.Owner.Character), Necrobinder.GetSummonDelayIfApplicable(card.Owner.Character));
            await OstyCmd.Summon(ctx, card.Owner, ((DynamicVar)card.DynamicVars.Summon).BaseValue, (AbstractModel)(object)card);
            await PowerCmd.Apply<ReanimateWardPower>(ctx, card.Owner.Creature, 1m, card.Owner.Creature, card, false);
        }
    };

    public static readonly Dictionary<Type, Action<CardModel>> Upgrade = new Dictionary<Type, Action<CardModel>>
    {
        [typeof(Defile)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Doom).UpgradeValueBy(2m);
        },
        [typeof(Snap)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Cards).UpgradeValueBy(1m);
        },
        [typeof(Invoke)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Summon).UpgradeValueBy(1m);
        },
        // 扫荡凝视：升级数值改到 UpgradeReplace 里整段处理（5 → 8），
        // 因为 Upgrade 表是在原版 OnUpgrade 之后追加，原版 +5 再叠我们的 +4 会变成 14。
        // [typeof(SweepingGaze)] = (CardModel card) =>
        // {
        //     ((DynamicVar)card.DynamicVars.OstyDamage).UpgradeValueBy(4m);
        // },
        // 护卫：升级后变成 0 费，召唤数保持 8（原版升级会 +2，这里抵消掉）。
        [typeof(Bodyguard)] = (CardModel card) =>
        {
            card.EnergyCost.UpgradeBy(-1);
            ((DynamicVar)card.DynamicVars.Summon).UpgradeValueBy(-2m);
        },
        [typeof(NecroMastery)] = (CardModel card) =>
        {
            card.EnergyCost.UpgradeBy(-1);
        },
        [typeof(Seance)] = (CardModel card) =>
        {
            card.RemoveKeyword((CardKeyword)2);
        },
        [typeof(Defy)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Weak).UpgradeValueBy(1m);
        },
        [typeof(Deathbringer)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Weak).UpgradeValueBy(1m);
            ((DynamicVar)card.DynamicVars.Doom).UpgradeValueBy(11m);
        }
    };

    public static readonly Dictionary<Type, Action<CardModel>> UpgradeReplace = new Dictionary<Type, Action<CardModel>>
    {
        // Fear: Vulnerable 2 -> 3 (vanilla would also add damage, which is gone now)
        [typeof(Fear)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Vulnerable).UpgradeValueBy(1m);
        },
        // DeathMarch: base 6 -> 7, per-draw bonus 3 -> 5
        [typeof(DeathMarch)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.CalculationBase).UpgradeValueBy(1m);
            ((DynamicVar)card.DynamicVars.ExtraDamage).UpgradeValueBy(2m);
        },
        // Sow: base 15, upgrade +4 -> 19 (vanilla would be +3)
        [typeof(Sow)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Damage).UpgradeValueBy(4m);
        },
        // Oblivion: base 5, vanilla upgrade would add +1 (6). Replace it with +2 -> 7.
        [typeof(Oblivion)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Doom).UpgradeValueBy(2m);
        },
        // 灰烬之灵：整段替换（只降费）。原版 OnUpgrade 会读 BlockOnExhaust 再 +1，
        // 我们不想改格挡，所以必须整段接管，否则升级会变成 0 费 + 4 格挡。
        [typeof(SpiritOfAsh)] = (CardModel card) =>
        {
            card.EnergyCost.UpgradeBy(-1);
        },
        // 吸取生命：升级在下面统一处理（这个字典里同一张卡只能出现一次，
        // 重复键会让整个字典初始化抛 ArgumentException、所有升级补丁全部失效）。
        // [typeof(DevourLife)] = (CardModel card) =>
        // {
        //     ((DynamicVar)card.DynamicVars.Energy).UpgradeValueBy(1m);
        // },
        // 倒数计时：升级在下面统一处理（同样不能在同一字典里出现两次）。
        // [typeof(Countdown)] = (CardModel card) =>
        // {
        //     card.DynamicVars["CountdownReworkPower"].UpgradeValueBy(2m);
        // },
        // 紧追不放：原版读 SicEmPower（我们换成了 RelentlessPower），整段接管：
        // 伤害 +3、易伤 +1。
        [typeof(SicEm)] = (CardModel card) =>
        {
            // 召唤固定 5，升级不加；升级只加伤害（+3）和每次触发的易伤层数（+1）。
            ((DynamicVar)card.DynamicVars.OstyDamage).UpgradeValueBy(3m);
            card.DynamicVars["RelentlessPower"].UpgradeValueBy(1m);
        },

        // 扫荡凝视：5 → 8（+3，原版是 +5）
        [typeof(SweepingGaze)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.OstyDamage).UpgradeValueBy(3m);
        },
        // 厄运之衣：3 → 5（+2，原版是 +1）
        [typeof(Shroud)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Block).UpgradeValueBy(2m);
        },
        // 死亡之舞：基础 4 点格挡；升级 +2，即升级后 6。
        [typeof(DanseMacabre)] = (CardModel card) =>
        {
            card.DynamicVars["DanseMacabrePower"].UpgradeValueBy(2m);
        },
        // 命运同担：基础「自己 -2 力量 / 敌人 -2 力量」；升级只加敌人的那一半，
        // 2 → 4（原版是 +1 变 3）。
        [typeof(SharedFate)] = (CardModel card) =>
        {
            card.DynamicVars["EnemyStrengthLoss"].UpgradeValueBy(2m);
        },
        // 吞噬生命升级不再减费（敲前敲后都是 1 费），改为每次触发 1 → 2 费、1 → 2 力量。
        [typeof(DevourLife)] = (CardModel card) =>
        {
            card.DynamicVars.Energy.UpgradeValueBy(1m);
            card.DynamicVars["Strength"].UpgradeValueBy(1m);
        },
        // [typeof(SpiritOfAsh)] 升级改到 UpgradeReplace（原版 OnUpgrade 读 BlockOnExhaust 还会额外 +1，
        // 而我们只想降费），见下方 UpgradeReplace。
        [typeof(SentryMode)] = (CardModel _) =>
        {
        },
        [typeof(Scourge)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Doom).UpgradeValueBy(6m);
            card.DynamicVars["Transfer"].UpgradeValueBy(2m);
        },
        [typeof(PullAggro)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Summon).UpgradeValueBy(2m);
            card.DynamicVars["GuardTurns"].UpgradeValueBy(1m);
        },
        // 紧追不放的升级已整段搬到 UpgradeReplace（还要顺带给召唤 +2），这里保留原写法备查：
        // [typeof(SicEm)] = (CardModel card) =>
        // {
        //     ((DynamicVar)card.DynamicVars.OstyDamage).UpgradeValueBy(3m);
        //     card.DynamicVars["RelentlessPower"].UpgradeValueBy(1m);
        // },
        [typeof(Spur)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Heal).UpgradeValueBy(6m);
        },
        [typeof(CaptureSpirit)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Damage).UpgradeValueBy(1m);
            ((DynamicVar)card.DynamicVars.Cards).UpgradeValueBy(1m);
            card.DynamicVars["StrengthLoss"].UpgradeValueBy(1m);
        },
        [typeof(EnfeeblingTouch)] = (CardModel card) =>
        {
            card.DynamicVars["StrengthLoss"].UpgradeValueBy(4m);
        },
        [typeof(Countdown)] = (CardModel card) =>
        {
            card.DynamicVars["CountdownReworkPower"].UpgradeValueBy(4m);
        },
        [typeof(SleightOfFlesh)] = (CardModel card) =>
        {
            card.DynamicVars["SleightOfFleshPower"].UpgradeValueBy(3m);
        },
        [typeof(SoulStorm)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.ExtraDamage).UpgradeValueBy(1m);
            // 升级后 0 费（其它数值不动）。
            card.EnergyCost.UpgradeBy(-1);
        },
        [typeof(Haunt)] = (CardModel _) =>
        {
        },
        // 负能量脉冲：格挡 9 → 12（原版升级只 +1），灾厄仍按原版 +4。
        [typeof(NegativePulse)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Block).UpgradeValueBy(3m);
            card.DynamicVars.Doom.UpgradeValueBy(4m);
        },
        // 钙化：升级只减 1 费，数值不再增加，也不再额外给能力层数。
        [typeof(Calcify)] = (CardModel card) =>
        {
            card.EnergyCost.UpgradeBy(-1);
        },
        // 洁净：升级 12 → 18（+6）
        [typeof(Cleanse)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Doom).UpgradeValueBy(5m);
        },
        [typeof(DrainPower)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Damage).UpgradeValueBy(1m);
        },
        // 得力助手：升级 5 → 7
        [typeof(RightHandHand)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.OstyDamage).UpgradeValueBy(2m);
        },
                [typeof(BansheesCry)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Damage).UpgradeValueBy(8m);
        },
        [typeof(Misery)] = (CardModel card) =>
        {
            card.AddKeyword((CardKeyword)5);
        },
        [typeof(TimesUp)] = (CardModel card) =>
        {
            card.EnergyCost.UpgradeBy(-1);
        },
        [typeof(Hang)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Damage).UpgradeValueBy(2m);
        },
        [typeof(LegionOfBone)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Summon).UpgradeValueBy(3m);
        },
        [typeof(Reanimate)] = (CardModel card) =>
        {
            ((DynamicVar)card.DynamicVars.Summon).UpgradeValueBy(5m);
        }
    };

    public static readonly Dictionary<Type, CardKeyword[]> Keywords = new Dictionary<Type, CardKeyword[]>
    {
        [typeof(Putrefy)] = new CardKeyword[2]
        {
            (CardKeyword)1,
            (CardKeyword)2
        },
        [typeof(SleightOfFlesh)] = new CardKeyword[1] { (CardKeyword)2 },
        [typeof(Shroud)] = new CardKeyword[1] { (CardKeyword)2 },
        // 剥夺不再自带保留（用户 2026-12-12 要求移除）；保留原写法备查：
        // [typeof(Reave)] = new CardKeyword[1] { CardKeyword.Retain },
        [typeof(DeathsDoor)] = new CardKeyword[1] { (CardKeyword)5 },
        // 末日降临不再自带保留（用户 2026-12-04 要求移除）；保留原写法备查：
        // [typeof(EndOfDays)] = new CardKeyword[1] { (CardKeyword)5 },
        [typeof(Snap)] = new CardKeyword[1] { (CardKeyword)5 },
        // 猛晃不再自带保留（用户 2026-11-26 要求移除）；保留原写法备查：
        // [typeof(Rattle)] = new CardKeyword[1] { (CardKeyword)5 },
        [typeof(Undeath)] = new CardKeyword[1] { (CardKeyword)2 },
        [typeof(TimesUp)] = new CardKeyword[1] { (CardKeyword)5 },
        [typeof(Transfigure)] = new CardKeyword[2]
        {
            (CardKeyword)1,
            (CardKeyword)5
        },
        [typeof(Dirge)] = Array.Empty<CardKeyword>(),
        [typeof(Underworld)] = new CardKeyword[2]
        {
            (CardKeyword)1,
            (CardKeyword)5
        },
        [typeof(Reanimate)] = new CardKeyword[2]
        {
            (CardKeyword)1,
            (CardKeyword)5
        },
        // 灰烬之灵：卡面写的是「固有」，之前漏了这条关键词，导致第一回合不会上手。
        [typeof(SpiritOfAsh)] = new CardKeyword[1] { CardKeyword.Innate }
    };

    public static readonly Dictionary<Type, CardType> Types = new Dictionary<Type, CardType>
    {
        [typeof(Misery)] = (CardType)2,
        // Fear: Attack -> Skill (only applies Vulnerable now)
        [typeof(Fear)] = CardType.Skill
    };

    public static readonly Dictionary<Type, int> Costs = new Dictionary<Type, int>
    {
        [typeof(Seance)] = 0,
        [typeof(Shroud)] = 1,
        [typeof(Reanimate)] = 2,
        [typeof(SentryMode)] = 1,
        // 剥夺恢复原版 1 费（用户 2026-12-12：从 X 费改回 1 费）；原写法备查：
        // [typeof(Reave)] = 0,
        [typeof(Sow)] = 2,
        [typeof(DeathMarch)] = 0,
        // 钙化：原版 1 费 → 2 费（改强了，加一费）。
        [typeof(Calcify)] = 2,
        // 猛晃：原版 1 费 → 2 费（用户 2026-12-13，其它不动）。
        [typeof(Rattle)] = 2
    };

    public static readonly Dictionary<Type, Func<CardModel, IEnumerable<IHoverTip>>> Tips = new Dictionary<Type, Func<CardModel, IEnumerable<IHoverTip>>>
    {
        // 出击：卡面写「每召唤2」，把「召唤」的词条解释挂到卡旁边（数值取卡自己的 Summon 变量）。
        [typeof(Unleash)] = (CardModel card) => new IHoverTip[1]
        {
            HoverTipFactory.Static(StaticHoverTip.SummonDynamic, new DynamicVar[1] { (DynamicVar)card.DynamicVars.Summon })
        },
        // 紧追不放：卡面写「易伤」「召唤」。
        [typeof(SicEm)] = (CardModel card) => new IHoverTip[2]
        {
            HoverTipFactory.FromPower<VulnerablePower>(),
            HoverTipFactory.Static(StaticHoverTip.SummonDynamic, new DynamicVar[1] { (DynamicVar)card.DynamicVars.Summon })
        },
        // 增生：卡面写「格挡」。
        [typeof(Spur)] = (CardModel _) => new IHoverTip[2] { HoverTipFactory.Static(StaticHoverTip.Block), HoverTipFactory.FromPower<StrengthPower>() },
        [typeof(DevourLife)] = (CardModel card) => new IHoverTip[2]
        {
            HoverTipFactory.ForEnergy(card),
            HoverTipFactory.FromPower<StrengthPower>()
        },
        // 洁净：卡面写「灾厄」「格挡」「消耗」。
        [typeof(Cleanse)] = (CardModel card) => new IHoverTip[3]
        {
            HoverTipFactory.FromPower<DoomPower>(card.DynamicVars.Doom.IntValue),
            HoverTipFactory.Static(StaticHoverTip.Block),
            HoverTipFactory.FromKeyword(CardKeyword.Exhaust)
        },
        // 纠缠：卡面写「灵魂」「消耗」。
        [typeof(Haunt)] = (CardModel _) => new IHoverTip[2]
        {
            HoverTipFactory.FromCard<Soul>(),
            HoverTipFactory.FromKeyword(CardKeyword.Exhaust)
        },
        // 哨卫模式：卡面写「荡涤凝视」，按升级状态展示对应版本。
        [typeof(SentryMode)] = (CardModel card) => new IHoverTip[1]
        {
            HoverTipFactory.FromCard<SweepingGaze>(card.IsUpgraded)
        },
        // 大限已至：悬停时把「精神过载」的能力详情窗也列出来（15 层，和卡牌给的一致）。
        [typeof(EndOfDays)] = (CardModel _) => new IHoverTip[2]
        {
            HoverTipFactory.FromPower<DoomPower>(),
            HoverTipFactory.FromPower<ArtifactPower>()
        },
        [typeof(TimesUp)] = (CardModel _) => new IHoverTip[1] { HoverTipFactory.FromPower<NeurosurgePower>(15) },
        // 精神过载：卡面写「精神过载」「灾厄」「能量」。
        [typeof(Neurosurge)] = (CardModel card) => new IHoverTip[3]
        {
            HoverTipFactory.FromPower<NeurosurgePower>(card.DynamicVars["NeurosurgePower"].IntValue),
            HoverTipFactory.FromPower<DoomPower>(),
            HoverTipFactory.ForEnergy(card)
        },
        // 玷污：卡面写「灾厄」，挂灾厄词条（层数取卡自己的 Doom 变量）。
        [typeof(Defile)] = (CardModel card) => new IHoverTip[1]
        {
            HoverTipFactory.FromPower<DoomPower>(card.DynamicVars.Doom.IntValue)
        },
        // 鬼火：卡面写「灾厄」，挂灾厄词条。
        [typeof(Wisp)] = (CardModel card) => new IHoverTip[1]
        {
            HoverTipFactory.FromPower<DoomPower>(card.DynamicVars.Doom.IntValue)
        },
        // 守墓人：卡面写「灵魂」，升级后给的是灵魂+，所以提示跟着升级状态走。
        [typeof(GraveWarden)] = (CardModel card) => new IHoverTip[1]
        {
            HoverTipFactory.FromCard<Soul>(card.IsUpgraded)
        },
        // 碎骨：卡面写「格挡」「虚弱」。
        [typeof(BoneShards)] = (CardModel _) => new IHoverTip[2]
        {
            HoverTipFactory.Static(StaticHoverTip.Block),
            HoverTipFactory.FromPower<WeakPower>()
        },
        // 切断：卡面写「灵魂」，升级后全是灵魂+。
        [typeof(Severance)] = (CardModel card) => new IHoverTip[1]
        {
            HoverTipFactory.FromCard<Soul>(card.IsUpgraded)
        },
        // 捕捉灵魂：卡面写「灵魂」「力量」。
        [typeof(CaptureSpirit)] = (CardModel _) => new IHoverTip[2]
        {
            HoverTipFactory.FromCard<Soul>(),
            HoverTipFactory.FromPower<StrengthPower>()
        },
        // 守护者：卡面只写「消耗」（「召唤」在用户要求下不给侧栏解释）。
        [typeof(Protector)] = (CardModel _) => new IHoverTip[1]
        {
            HoverTipFactory.FromKeyword(CardKeyword.Exhaust)
        },
        // 亡灵精通：卡面写「召唤」「格挡」。
        [typeof(NecroMastery)] = (CardModel card) => new IHoverTip[2]
        {
            HoverTipFactory.Static(StaticHoverTip.SummonDynamic, new DynamicVar[1] { (DynamicVar)card.DynamicVars.Summon }),
            HoverTipFactory.Static(StaticHoverTip.Block)
        },
        // 灰烬之灵：卡面写「飘荡」「格挡」「虚无」。
        [typeof(SpiritOfAsh)] = (CardModel _) => new IHoverTip[3]
        {
            HoverTipFactory.FromEnchantment<DriftEnchantment>().First(),
            HoverTipFactory.Static(StaticHoverTip.Block),
            HoverTipFactory.FromKeyword(CardKeyword.Ethereal)
        },
        // 友谊：卡面写「力量」「能量」。
        [typeof(Friendship)] = (CardModel card) => new IHoverTip[2]
        {
            HoverTipFactory.FromPower<StrengthPower>(),
            HoverTipFactory.ForEnergy(card)
        },
        // 领会：卡面写「灾厄」，挂灾厄词条（层数取卡自己的 Doom 变量）。
        [typeof(Parse)] = (CardModel card) => new IHoverTip[1] { HoverTipFactory.FromPower<DoomPower>(card.DynamicVars.Doom.IntValue) },
        // 苦难：卡面写「虚弱」。
        [typeof(Misery)] = (CardModel _) => new IHoverTip[1] { HoverTipFactory.FromPower<WeakPower>() },
        // 钙化：卡面写「格挡」。
        [typeof(Calcify)] = (CardModel card) => new IHoverTip[3]
        {
            HoverTipFactory.Static(StaticHoverTip.Block),
            HoverTipFactory.FromKeyword(CardKeyword.Exhaust),
            HoverTipFactory.Static(StaticHoverTip.SummonDynamic, new DynamicVar[1] { (DynamicVar)card.DynamicVars.Summon })
        },
        // 死亡之舞：卡面写「格挡」。
        [typeof(DanseMacabre)] = (CardModel _) => new IHoverTip[1] { HoverTipFactory.Static(StaticHoverTip.Block) },
        // 灵魂风暴：卡面写「飘荡」，挂附魔词条。
        // Soul Storm prints the soul cards, so show both Soul and Soul+ next to Drift.
        [typeof(SoulStorm)] = (CardModel _) =>
        [
            HoverTipFactory.FromCard<Soul>(),
            HoverTipFactory.FromCard<Soul>(true),
            .. HoverTipFactory.FromEnchantment<DriftEnchantment>()
        ],
        // 吊杀：卡面写「虚弱」。
        [typeof(Hang)] = (CardModel _) => new IHoverTip[1] { HoverTipFactory.FromPower<WeakPower>() }
    };

    public static readonly HashSet<Type> NoGainsBlock = new HashSet<Type> { typeof(PullAggro) };

    private static decimal ProtectorBonus(CardModel card)
    {
        try
        {
            if (((AbstractModel)card).IsCanonical)
            {
                return 0m;
            }
            Player owner = card.Owner;
            if (((owner != null) ? owner.PlayerCombatState : null) == null)
            {
                return 0m;
            }
            // 守护者：每召唤 3 点 → 额外 +3；每消耗 2 张 → 额外 +3（用户 2026-12-13 改 3/2/3）
            decimal num = Math.Floor((decimal)CombatStats.TotalSummon(card) / 3m) * 3m;
            decimal num2 = Math.Floor((decimal)ExhaustCountTracker.TotalFor(card.Owner) / 2m) * 3m;
            return num + num2;
        }
        catch (Exception value)
        {
            Main.Log.Error($"[{"NecroRework"}] 守护者伤害计算失败: {value}", 1);
            return 0m;
        }
    }

    private static int RattleHits(CardModel card)
    {
        try
        {
            if (((AbstractModel)card).IsCanonical)
            {
                return 1;
            }
            Player owner = card.Owner;
            if (((owner != null) ? owner.PlayerCombatState : null) == null)
            {
                return 1;
            }
            int num = OstyDamageTracker.TotalFor(card.Owner);
            if (num <= 0)
            {
                return 1;
            }
            int num2 = (card.IsUpgraded ? 14 : 15);
            return 1 + num / num2;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    private static decimal SpurBlockPreview(CardModel card)
    {
        if (((AbstractModel)card).IsCanonical)
        {
            return 0m;
        }
        Player owner = card.Owner;
        if (owner == null)
        {
            return 0m;
        }
        decimal num = OstyHpGainTracker.GainedThisTurn(owner);
        Creature osty = owner.Osty;
        if (osty == null || !osty.IsAlive)
        {
            return num;
        }
        decimal val = Math.Max(0m, osty.MaxHp - osty.CurrentHp);
        decimal val2 = Math.Min(((DynamicVar)card.DynamicVars.Heal).BaseValue, val);
        return num + Math.Max(0m, val2);
    }

    private static decimal SacrificeBlockFrom(CardModel card)
    {
        if (((AbstractModel)card).IsCanonical)
        {
            return 0m;
        }
        if (!card.Owner.IsOstyAlive)
        {
            return 0m;
        }
        Creature osty = card.Owner.Osty;
        if (osty == null || !osty.IsAlive)
        {
            return 0m;
        }
        return Math.Floor((decimal)osty.CurrentHp * 0.75m);
    }

    private static decimal CleanseBlockPreview(CardModel card)
    {
        if (((AbstractModel)card).IsCanonical)
        {
            return 0m;
        }
        int num = (int)((DynamicVar)card.DynamicVars.Doom).BaseValue;
        if (num <= 0)
        {
            return 0m;
        }
        int num2 = DoomUtil.PlayerDoom(card);
        Creature osty = card.Owner.Osty;
        if (osty != null && osty.IsAlive)
        {
            num2 += DoomUtil.DoomOf(osty);
        }
        return Math.Min(num, Math.Max(0, num2));
    }

    private static int SqueezeCount(CardModel card)
    {
        if (((AbstractModel)card).IsCanonical)
        {
            return 0;
        }
        Player owner = card.Owner;
        PlayerCombatState val = ((owner != null) ? owner.PlayerCombatState : null);
        if (val == null)
        {
            return 0;
        }
        return val.AllCards.Count((CardModel c) => c != card && c.Tags.Contains((CardTag)4));
    }

    private static int SoulStormFuel(CardModel card)
    {
        if (((AbstractModel)card).IsCanonical)
        {
            return 0;
        }
        Player owner = card.Owner;
        object obj;
        if (owner == null)
        {
            obj = null;
        }
        else
        {
            PlayerCombatState playerCombatState = owner.PlayerCombatState;
            obj = ((playerCombatState != null) ? playerCombatState.ExhaustPile : null);
        }
        CardPile val = (CardPile)obj;
        if (val == null)
        {
            return 0;
        }
        // 消耗牌堆里：灵魂各算 1 张；附魔了飘荡的牌算 1 张；
        // 既是灵魂又带飘荡的（双重亡灵）算 2 张。
        int num = 0;
        foreach (CardModel card2 in val.Cards)
        {
            bool isSoul = card2 is Soul;
            bool isDrift = card2.Enchantment is DriftEnchantment;
            if (isSoul && isDrift)
            {
                num += 2;
            }
            else if (isSoul || isDrift)
            {
                num++;
            }
        }
        return num;
    }
}
