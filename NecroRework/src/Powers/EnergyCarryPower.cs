using System.Collections.Generic;
﻿using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;

namespace NecroRework.Powers;

/// <summary>
/// 延续（挂在玩家身上，1 回合）：
/// 回合结束时剩余的费用不会重置，而是像「冰淇淋」一样原样带进下一回合；
/// 同时在回合结束时按剩余费用 × Amount 倍给玩家自己上灾厄。
///
/// Amount = 倍数（未升级 3、升级 2）；Turns = 还能生效几个回合（默认 1）。
/// 重复打出时「不叠倍数、只加回合」：第二张让效果多持续一个回合，
/// 倍数取第一次打出时的值（所以卡面 {Amount} 仍是当初那个数，文案不用改）。
/// 灾厄以「玩家自己作为施加者」的方式施加，会正常触发死亡之门 / 厄运之衣，不触发血肉戏法。
/// </summary>
public sealed class EnergyCarryPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.Static(StaticHoverTip.Energy)];

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>还能生效几个回合（每多打一张 +1）。第一张打出时是 1。</summary>
    public int Turns { get; private set; } = 1;

    /// <summary>
    /// 图标右下角的数字显示「还能生效几个回合」，而不是 Amount（那是灾厄倍数）。
    /// 引擎默认实现是 <c>DisplayAmount => Amount</c>（PowerModel.cs:193），所以必须覆写；
    /// 说明文字里的 {Amount} 仍取倍数，两处互不影响。
    /// </summary>
    public override int DisplayAmount => Turns > 0 ? Turns : 0;

    /// <summary>
    /// 重复打出「延续」时不让它叠倍数：把这一次施加吃掉，改成 +1 个回合。
    /// （Turns 只在这里增长，所以卡面 {Amount} 永远是最初那个倍数。）
    /// </summary>
    public override bool TryModifyPowerAmountReceived(PowerModel canonicalPower, Creature target,
        decimal amount, Creature? applier, out decimal modifiedAmount)
    {
        modifiedAmount = amount;

        if (target != Owner) return false;
        if (canonicalPower.Id != Id) return false;
        if (amount <= 0m) return false;

        Turns += 1;
        InvokeDisplayAmountChanged();
        modifiedAmount = 0m;
        return true;
    }

    /// <summary>
    /// 只为说明文字里能画出能量图标（EnergyIconsFormatter 只吃 EnergyVar 这类值，
    /// 直接写 {Amount} 会是纯数字）。数值固定 1，实际保留多少费用由引擎决定。
    /// </summary>
    protected override IEnumerable<DynamicVar> CanonicalVars => [new EnergyVar(1)];

    /// <summary>
    /// 说明文字自己注入变量：PowerModel.CanonicalVars 在实例上不一定会进 DynamicVars，
    /// 缺变量时格式化器会把整段原样吐出来（会看到 {Energy:energyIcons()} 这样的花括号）。
    /// Energy 固定 1 只为画一个能量图标；Amount 是层数（= 倍数）。
    /// </summary>
    public override LocString Description
    {
        get
        {
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Energy", 1);
            loc.Add("Amount", Owner == null ? 1 : Math.Max(1, Amount));
            return loc;
        }
    }

    /// <summary>本能力在场时，玩家的费用不做重置（引擎会改成「当前费用 + 本回合最大费用」）。</summary>
    public override bool ShouldPlayerResetEnergy(Player player)
    {
        if (Owner is not { IsAlive: true } me) return true;
        if (player != me.Player) return true;

        return Amount <= 0;
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player) return;
        if (Owner is not { IsAlive: true } me) return;

        // 此刻还没重置能量，所以这里读到就是「按下结束时剩下的费用」。
        var energy = me.Player?.PlayerCombatState?.Energy ?? 0;
        if (energy <= 0) return;

        await PowerCmd.Apply<DoomPower>(choiceContext, me, energy * Amount, me, null);
    }

    /// <summary>
    /// 每次费用重置点扣一个回合：还有剩余就继续生效（费用接着带下去），
    /// 用完才移除。第一张打出时 Turns = 1，所以默认就是「只管一个回合」。
    /// </summary>
    public override async Task AfterEnergyReset(Player player)
    {
        if (Owner is not { IsAlive: true } me) return;
        if (player != me.Player) return;

        Turns -= 1;
        InvokeDisplayAmountChanged();
        if (Turns > 0) return;

        await PowerCmd.Remove(this);
    }
}
