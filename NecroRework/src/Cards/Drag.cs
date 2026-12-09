using System;
using System.Linq;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework.Cards;

/// <summary>
/// 拖拽：2 费攻击（罕见/蓝卡），虚无。
/// 造成 21（升级 25）点伤害；如果自己身上至少有 19（升级 11）层灾厄，额外造成 15（升级 20）点伤害。
/// 阈值按打出瞬间的灾厄层数判断，两种情况都只打一发。
///
/// 伤害本身走 <see cref="CalculationBaseVar"/> + <see cref="ExtraDamageVar"/>，
/// 卡面显示用 <see cref="CalculatedDamageVar"/>：倍数由「灾厄够不够」决定（够 = 1，不够 = 0），
/// 所以卡面、指向敌人的浮动数字、实战三者读的是同一个式子，不需要在别处改基础值。
/// </summary>
public sealed class Drag : CardModel
{
    private const decimal BaseDamage = 21m;

    private const decimal ExtraDamage = 15m;

    private const decimal ExtraDamageUpgraded = 20m;

    private const int DoomThreshold = 19;

    private const int DoomThresholdUpgraded = 11;

    public Drag()
        : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
    {
    }

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new CalculationBaseVar(BaseDamage),
        new ExtraDamageVar(ExtraDamage),
        new IntVar("DoomThreshold", DoomThreshold),
        ((CalculatedVar)new CalculatedDamageVar(ValueProp.Move)).WithMultiplier(
            (Func<CardModel, Creature, decimal>)((CardModel card, Creature _) =>
                DoomThresholdReached(card) ? 1m : 0m))
    ];

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal];

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (cardPlay.Target is not { } target) return;

        decimal baseDamage = DynamicVars["CalculationBase"].BaseValue;
        decimal bonus = BonusOf(this);

        await DamageCmd.Attack(baseDamage + bonus)
            .FromCard(this, cardPlay)
            .Targeting(target)
            .WithHitFx("vfx/vfx_attack_slash")
            .Execute(choiceContext);
    }

    internal static decimal BonusOf(CardModel card)
    {
        if (!DoomThresholdReached(card)) return 0m;
        return card.IsUpgraded ? ExtraDamageUpgraded : ExtraDamage;
    }

    internal static bool DoomThresholdReached(CardModel card)
    {
        // 百科里拿到的是 canonical 模型，访问 Owner 会抛 CanonicalModelException
        if (card.IsCanonical) return false;
        if (card.Owner is null) return false;

        int threshold = card.IsUpgraded ? DoomThresholdUpgraded : DoomThreshold;
        return DoomUtil.PlayerDoom(card) >= threshold;
    }

    /// <summary>Upgrade raises the base damage and the bonus, and lowers the doom threshold.</summary>
    protected override void OnUpgrade()
    {
        DynamicVars["CalculationBase"].UpgradeValueBy(4m);
        DynamicVars["ExtraDamage"].UpgradeValueBy(5m);
        DynamicVars["DoomThreshold"].UpgradeValueBy(-8m);
    }
}
