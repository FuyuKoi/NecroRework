using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NecroRework.Powers;

/// <summary>
/// 延续（挂在玩家身上）：
/// 回合结束时剩余的费用不会重置，而是像「冰淇淋」一样原样带进下一回合；
/// 同时在回合结束时按剩余费用 × <see cref="DoomMultiplier"/> 倍给玩家自己上灾厄。
///
/// 层数（<c>Amount</c>）= **还能生效几个回合**，每多打一张「延续」就 +1 个回合。
/// 灾厄的倍数固定是 2，与层数无关（说明文字里也是固定写 2）。
/// 灾厄以「玩家自己作为施加者」的方式施加，会正常触发死亡之门 / 厄运之衣，不触发血肉戏法。
/// </summary>
public sealed class EnergyCarryPower : PowerModel
{
    /// <summary>灾厄倍数：固定 2 倍，与层数（回合数）无关。</summary>
    public const decimal DoomMultiplier = 2m;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.Static(StaticHoverTip.Energy),
        HoverTipFactory.FromPower<DoomPower>()
    ];

    /// <summary>
    /// 只为说明文字里能画出能量图标（EnergyIconsFormatter 只吃 EnergyVar 这类值）。
    /// 数值固定 1，实际保留多少费用由引擎决定。
    /// </summary>
    protected override IEnumerable<DynamicVar> CanonicalVars => [new EnergyVar(1)];

    /// <summary>
    /// 说明文字自己注入变量：PowerModel.CanonicalVars 在实例上不一定会进 DynamicVars，
    /// 缺变量时格式化器会把整段原样吐出来（会看到 {Energy:energyIcons()} 这样的花括号）。
    /// Energy 固定 1 只为画一个能量图标；Amount 这里固定写灾厄倍数（2），不随层数变。
    /// </summary>
    public override LocString Description
    {
        get
        {
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Energy", 1);
            loc.Add("Amount", (int)DoomMultiplier);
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

        await PowerCmd.Apply<DoomPower>(choiceContext, me, energy * DoomMultiplier, me, null);
    }

    /// <summary>
    /// 每次费用重置点扣一个回合：还有剩余就继续生效（费用接着带下去），用完才移除。
    /// </summary>
    public override async Task AfterEnergyReset(Player player)
    {
        if (Owner is not { IsAlive: true } me) return;
        if (player != me.Player) return;

        int left = Amount - 1;
        SetAmount(left);
        if (left > 0) return;

        await PowerCmd.Remove(this);
    }
}
