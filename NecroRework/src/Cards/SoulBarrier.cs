using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using NecroRework.Enchantments;

namespace NecroRework.Cards;

/// <summary>
/// 灵魂屏障：3（2）费技能，虚无。
/// 获得 16 点格挡；从抽牌堆把灵魂一张张拿进手牌直到手牌填满；
/// 然后为手牌里所有灵魂附魔「飘荡」；最后获得 1 层残影（格挡回合末不清空）。
/// </summary>
public sealed class SoulBarrier : CardModel
{
    private const decimal BaseBlock = 16m;

    private const decimal BlurStacks = 1m;

    public SoulBarrier()
        : base(3, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
    {
    }

    public override bool GainsBlock => true;

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal];

    // 卡面写「飘荡」「灵魂」「残影」，挂附魔词条、灵魂卡牌展示与残影说明。
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        .. HoverTipFactory.FromEnchantment<DriftEnchantment>(),
        HoverTipFactory.FromCard<Soul>(),
        HoverTipFactory.FromPower<BlurPower>((int)BlurStacks)
    ];

    protected override IEnumerable<DynamicVar> CanonicalVars => [new BlockVar(BaseBlock, ValueProp.Move)];

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        await CreatureCmd.TriggerAnim(Owner.Creature, "Cast", Owner.Character.CastAnimDelay);
        await CreatureCmd.GainBlock(Owner.Creature, DynamicVars.Block, cardPlay);

        // 从抽牌堆把灵魂拿进手牌，直到手牌填满（10 张上限）。
        List<CardModel> soulsInDraw = PileType.Draw.GetPile(Owner).Cards
            .Where(c => c is Soul)
            .ToList();

        foreach (CardModel soul in soulsInDraw)
        {
            int inHand = PileType.Hand.GetPile(Owner).Cards.Count;
            if (inHand >= CardPile.MaxCardsInHand) break;

            await CardPileCmd.Add(soul, PileType.Hand);
        }

        // 手牌里所有灵魂都附魔飘荡（刚拿进来的也在内）。
        foreach (CardModel card in PileType.Hand.GetPile(Owner).Cards.ToList())
        {
            if (card is not Soul) continue;
            if (card.Enchantment != null) continue;

            CardCmd.Enchant(ModelDb.Enchantment<DriftEnchantment>().ToMutable(), card, 1m);
        }

        await PowerCmd.Apply<BlurPower>(choiceContext, Owner.Creature, BlurStacks, Owner.Creature, this, false);
    }

    protected override void OnUpgrade()
    {
        // 升级只降费：3 → 2。
        EnergyCost.UpgradeBy(-1);
    }
}
