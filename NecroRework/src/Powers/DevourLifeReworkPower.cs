using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NecroRework.Powers;

/// <summary>
/// 吞噬生命（重做）：每回合每打出 2 张「灵魂」，获得 1（升级 2）点费用和 1（升级 2）点力量。
/// 重复打出这张能力会叠层 → 每次触发给得更多（每叠一张按那张牌自己的数值累加）。
/// </summary>
public sealed class DevourLifeReworkPower : PowerModel
{
    private const int SoulsPerTrigger = 2;

    private int _energyPerTrigger;
    private int _strengthPerTrigger;
    private int _soulsThisTurn;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>每次触发给多少费用（叠层累加，至少 1）。</summary>
    public int EnergyPerTrigger => _energyPerTrigger <= 0 ? 1 : _energyPerTrigger;

    /// <summary>每次触发给多少力量（叠层累加，至少 1）。</summary>
    public int StrengthPerTrigger => _strengthPerTrigger <= 0 ? 1 : _strengthPerTrigger;

    /// <summary>卡牌每次施加一层时调用：按「施加它的那张牌」是否升级来累加每次触发给多少。</summary>
    public void AddStack(bool upgraded)
    {
        int inc = upgraded ? 2 : 1;
        _energyPerTrigger += inc;
        _strengthPerTrigger += inc;
    }

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromCard<Soul>(),
        HoverTipFactory.Static(StaticHoverTip.Energy),
        HoverTipFactory.FromPower<StrengthPower>()
    ];

    /// <summary>
    /// 卡面/侧栏的图标走 <see cref="Description"/>，这里保留一个 EnergyVar 当兜底
    /// （EnergyIconsFormatter 只吃 EnergyVar / 数字这类值，直接写 {Amount} 会输出纯数字）。
    /// </summary>
    protected override IEnumerable<DynamicVar> CanonicalVars => [new EnergyVar(1)];

    /// <summary>
    /// 说明文字按「本次实际获得多少」来画：费用交给 EnergyIconsFormatter（1~4 点画图标），
    /// 力量直接显示数字。
    /// </summary>
    public override LocString Description
    {
        get
        {
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Energy", EnergyPerTrigger);
            loc.Add("Strength", StrengthPerTrigger);
            return loc;
        }
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (Owner is not { IsAlive: true } owner) return;
        if (Owner.Player is not { } player) return;

        if (cardPlay.Card is not Soul soul) return;
        if (soul.Owner?.Creature != owner) return;

        _soulsThisTurn++;
        // 每回合只在「第 2 张灵魂」那一刻触发一次；第 3、4 张不再重复触发。
        if (_soulsThisTurn != SoulsPerTrigger) return;

        Flash();
        await PlayerCmd.GainEnergy(EnergyPerTrigger, player);
        await PowerCmd.Apply<StrengthPower>(choiceContext, owner, StrengthPerTrigger, owner, null, false);
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (side != CombatSide.Player) return Task.CompletedTask;

        _soulsThisTurn = 0;
        return Task.CompletedTask;
    }
}
