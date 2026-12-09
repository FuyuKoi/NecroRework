using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework.Cards;

/// <summary>
/// 升华：1 费攻击（罕见/蓝卡），虚无。
/// 造成 2 点伤害 8 次；这张牌的耗能每变化一次（不论一次跳几点），本场战斗中的攻击段数 +4（升级 +6）。
/// 伤害不再成长，成长全部落在「段数」上。
/// 打出过一次之后，每次再抽到这张牌，它的耗能永久 +1。
/// </summary>
public sealed class Sublimation : CardModel
{
    public const decimal BaseDamage = 2m;

    public const int BaseHits = 8;

    public const decimal HitsPerCostStep = 4m;

    public const decimal HitsPerCostStepUpgraded = 6m;

    private static readonly ConditionalWeakTable<CardModel, StrongBox<int>> StepTable = new();

    private static readonly HashSet<CardModel> PlayedCards = new(ReferenceEqualityComparer.Instance);

    /// <summary>本场战斗里「进过手牌」的升华。用来支持「丢弃后再抽到 / 被消耗后用回眸捞回来」也加费。</summary>
    private static readonly HashSet<CardModel> EnteredHand = new(ReferenceEqualityComparer.Instance);

    public Sublimation()
        : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
    {
    }

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal];

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new DamageVar(BaseDamage, ValueProp.Move),
        new HitCountVar(BaseHits),
        // 只为让描述里的 {Energy:energyIcons()} 能画出能量图标（数值固定 1，卡面不显示）。
        new EnergyVar(1),
    ];

    /// <summary>这张牌累计「耗能变化」了多少次。</summary>
    public static int CostStepsOf(CardModel card)
    {
        return StepTable.TryGetValue(card, out StrongBox<int> box) ? box.Value : 0;
    }

    /// <summary>记录耗能变化次数（调用方按「一次变化」为单位记账）。</summary>
    public static void AddCostSteps(CardModel card, int steps)
    {
        if (steps <= 0) return;

        StrongBox<int> box = StepTable.GetValue(card, static _ => new StrongBox<int>(0));
        box.Value += steps;
    }

    public static bool HasBeenPlayed(CardModel card) => PlayedCards.Contains(card);

    /// <summary>记一次「这张牌进手牌了」。返回 true 表示它之前已经进过手牌（也就是这是再次抽到）。</summary>
    public static bool MarkEnteredHand(CardModel card) => !EnteredHand.Add(card);

    public static bool HasEnteredHand(CardModel card) => EnteredHand.Contains(card);

    /// <summary>这一下的攻击段数：基础 8 次，每次耗能变化 +4（升级 +6）。</summary>
    public static int HitsOf(CardModel card)
    {
        decimal perStep = card.IsUpgraded ? HitsPerCostStepUpgraded : HitsPerCostStep;
        return (int)(BaseHits + (CostStepsOf(card) * perStep));
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (cardPlay.Target is not { } target) return;

        PlayedCards.Add(this);

        await DamageCmd.Attack(DynamicVars.Damage.BaseValue)
            .WithHitCount(HitsOf(this))
            .FromCard(this, cardPlay)
            .Targeting(target)
            .WithHitFx("vfx/vfx_attack_slash")
            .Execute(choiceContext);
    }

    protected override void OnUpgrade()
    {
        // 升级只把「每次耗能变化 +4 段」提升到 +6 段，基础伤害与基础段数不变，
        // 这个差值由 HitsOf 里的 IsUpgraded 判断处理，这里不需要改任何 DynamicVar。
    }
}
