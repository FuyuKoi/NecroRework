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
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;

namespace NecroRework.Powers;

/// <summary>
/// 吞噬生命（重做）：每回合每打出 2 张「灵魂」，获得「层数」点费用。
/// 重复打出这张能力会叠层 → 每次触发给更多的费用。
/// </summary>
public sealed class DevourLifeReworkPower : PowerModel
{
    private const int SoulsPerTrigger = 2;

    private int _soulsThisTurn;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromCard<Soul>(),
        HoverTipFactory.Static(StaticHoverTip.Energy)
    ];

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>
    /// 卡面/侧栏的图标走 <see cref="Description"/>，这里保留一个 EnergyVar 当兜底
    /// （EnergyIconsFormatter 只吃 EnergyVar / 数字这类值，直接写 {Amount} 会输出纯数字）。
    /// </summary>
    protected override IEnumerable<DynamicVar> CanonicalVars => [new EnergyVar(1)];

    /// <summary>
    /// 说明文字按「本次实际获得多少费用」来画：把层数当成 Energy 的值交给
    /// EnergyIconsFormatter —— 它会自动 1~4 点画对应个数的能量图标、5 点及以上显示「N〔图标〕」。
    /// </summary>
    public override LocString Description
    {
        get
        {
            int total = Owner == null ? 1 : Math.Max(1, Amount);
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Energy", total);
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
        await PlayerCmd.GainEnergy(Amount, player);
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (side != CombatSide.Player) return Task.CompletedTask;

        _soulsThisTurn = 0;
        return Task.CompletedTask;
    }
}
