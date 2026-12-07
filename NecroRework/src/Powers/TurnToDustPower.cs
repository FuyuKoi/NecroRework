using System.Collections.Generic;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;

namespace NecroRework.Powers;

/// <summary>
/// 化作尘泥：常驻 buff，可叠加。每个回合开始前（引擎清空格挡之前的那个时点），
/// 每层把当时剩余格挡值的 50%（向下取整）转化为等量的召唤：
/// 1 层 = 50%、2 层 = 100%、3 层 = 150%，以此类推。
/// 挂的是 <c>Hook.BeforeSideTurnStart</c>：它比清空格挡更早触发，
/// 所以这时候读到的 <see cref="Creature.Block"/> 正是「活过敌方回合之后剩下的格挡」。
/// </summary>
public sealed class TurnToDustPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.Static(StaticHoverTip.Block),
        HoverTipFactory.Static(StaticHoverTip.SummonStatic)
    ];

    /// <summary>说明里的百分比取「50% × 层数」：1 张 = 50%、2 张 = 100%、3 张 = 150%。</summary>
    public override LocString Description
    {
        get
        {
            int percent = Owner == null ? 50 : Math.Max(1, Amount) * 50;
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Percent", percent);
            return loc;
        }
    }

    public override bool ShouldPlayVfx => false;

    public override async Task BeforeSideTurnStart(PlayerChoiceContext choiceContext, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side != CombatSide.Player) return;
        if (!participants.Contains(Owner)) return;

        if (Owner.Player is not { } player) return;

        int leftover = Owner.Block;
        if (leftover <= 0) return;

        int layers = Math.Max(1, Amount);
        decimal summon = Math.Floor(leftover * layers / 2m);
        if (summon <= 0) return;

        await OstyCmd.Summon(choiceContext, player, summon, this);
        Main.Log.Info($"化作尘泥：{layers} 层，剩余 {leftover} 点格挡 → 转化为 {summon} 点召唤");
    }
}
