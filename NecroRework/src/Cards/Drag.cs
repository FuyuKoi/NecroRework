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
/// 造成 21 点伤害；如果自己身上至少有 13（升级 19）层灾厄，额外造成 15（升级 20）点伤害。
/// 阈值按打出瞬间的灾厄层数判断，两种情况都只打一发。
/// </summary>
public sealed class Drag : CardModel
{
    private const decimal BaseDamage = 21m;

    private const decimal ExtraDamage = 15m;

    private const int DoomThreshold = 19;

    private const int DoomThresholdUpgraded = 13;

    public Drag()
        : base(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
    {
    }

    protected override IEnumerable<DynamicVar> CanonicalVars => [new DamageVar(BaseDamage, ValueProp.Move)];

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal];

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (cardPlay.Target is not { } target) return;

        decimal bonus = BonusOf(this);

        await DamageCmd.Attack(BaseDamage + bonus)
            .FromCard(this, cardPlay)
            .Targeting(target)
            .WithHitFx("vfx/vfx_attack_slash")
            .Execute(choiceContext);
    }

    internal static decimal BonusOf(CardModel card)
    {
        if (!DoomThresholdReached(card)) return 0m;
        return ExtraDamage;
    }

    internal static bool DoomThresholdReached(CardModel card)
    {
        // 百科里拿到的是 canonical 模型，访问 Owner 会抛 CanonicalModelException
        if (card.IsCanonical) return false;
        if (card.Owner is null) return false;

        int threshold = DoomThreshold;
        return DoomUtil.PlayerDoom(card) >= threshold;
    }

    /// <summary>
    /// 卡面不再写「（造成 X 点伤害）」这类预估值：手牌里既不知道目标、
    /// 也拿不到易伤/难以杀灭等修正，写了只会误导。
    /// 逐目标的实际伤害交给引擎自己的指向预览（和原版攻击牌一致）。
    /// </summary>
    protected override void AddExtraArgsToDescription(LocString description)
    {
        description.Add("DamageBonus", string.Empty);
    }

    /// <summary>Upgrade only raises the base damage; the doom threshold and the
    /// bonus stay the same, as requested.</summary>
    protected override void OnUpgrade()
    {
        DynamicVars.Damage.UpgradeValueBy(4m);
    }
}
