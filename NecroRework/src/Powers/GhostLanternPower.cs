using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace NecroRework.Powers;

/// <summary>
/// 冥灯（挂在玩家身上）：
/// Amount = 还要生效的回合数。生效期间每回合抽到的前两张[虚无]牌，各给予玩家 1 点费用。
/// 打出当回合不生效（打出的那个回合结束时只「上膛」，不递减）。
/// </summary>
public sealed class GhostLanternPower : PowerModel
{
    /// <summary>每回合最多触发的次数。</summary>
    private const int TriggersPerTurn = 2;

    /// <summary>每次触发给的能量。</summary>
    private const int EnergyPerTrigger = 1;

    private sealed class Data
    {
        /// <summary>本回合已经触发过几次。</summary>
        public int UsedThisTurn;

        /// <summary>是否已经进入生效期（打出当回合为 false）。</summary>
        public bool Armed;
    }

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>悬停里显示的读数 = 剩余回合数。</summary>
    public override int DisplayAmount => Amount;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromKeyword(CardKeyword.Ethereal),
        HoverTipFactory.Static(StaticHoverTip.Energy)
    ];

    /// <summary>
    /// 只为说明文字里能画出能量图标（EnergyIconsFormatter 只吃 EnergyVar 这类值，
    /// 直接写数字或 {Amount} 都画不出图标）。数值固定 1，实际给多少由 EnergyPerTrigger 决定。
    /// 范式同 <see cref="EnergyCarryPower"/>，那份实测能正常渲染图标。
    /// </summary>
    protected override IEnumerable<DynamicVar> CanonicalVars => [new EnergyVar(EnergyPerTrigger)];

    /// <summary>
    /// 说明文字自己注入变量：能力的 CanonicalVars 在某些实例上不会进 DynamicVars，
    /// 只在 json 里写 {Amount} / {Energy:energyIcons()} 会原样显示花括号（实测过），
    /// 所以跟 <see cref="SpiritOfAshReworkPower"/> 一样走覆写 + loc.Add。
    /// </summary>
    public override LocString Description
    {
        get
        {
            int turns = Owner == null ? 1 : Math.Max(1, Amount);
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Amount", turns);
            loc.Add("Energy", EnergyPerTrigger);
            return loc;
        }
    }

    protected override object InitInternalData() => new Data();

    public override async Task AfterCardDrawn(PlayerChoiceContext choiceContext, CardModel card, bool fromHandDraw)
    {
        if (Owner is not { IsAlive: true } me) return;

        var data = GetInternalData<Data>();
        if (!data.Armed) return;
        if (card.Owner != me.Player) return;
        if (!card.Keywords.Contains(CardKeyword.Ethereal)) return;
        if (data.UsedThisTurn >= TriggersPerTurn) return;

        data.UsedThisTurn++;
        Flash();
        await PlayerCmd.GainEnergy(EnergyPerTrigger, me.Player);
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player) return;
        if (Owner is not { IsAlive: true }) return;

        var data = GetInternalData<Data>();

        // 打出当回合：只上膛，不消耗持续回合数。
        if (!data.Armed)
        {
            data.Armed = true;
            data.UsedThisTurn = 0;
            return;
        }

        data.UsedThisTurn = 0;
        await PowerCmd.Decrement(this);
    }
}
