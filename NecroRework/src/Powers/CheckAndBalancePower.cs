using System.Collections.Generic;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework.Powers;

/// <summary>
/// 制衡（联动：玩家 Boss mod 里的亡灵契约师）。
///
/// 只挂在那些 Boss 身上，由 <c>NecroRework.BossSynergy</c> 在战斗开始时装上：
/// 她每失去 20 点生命值，就让「出击」的伤害减少 10 点，并失去 1 点力量。
/// 层数 = 已经触发过几次（可以一直叠下去）。
/// </summary>
public sealed class CheckAndBalancePower : PowerModel
{
    /// <summary>每累计失去这么多生命值，触发一次。</summary>
    public const decimal HpPerTrigger = 20m;

    /// <summary>每次触发让「出击」少打这么多点。</summary>
    public const decimal DamageReductionPerStack = 10m;

    private decimal _hpBuffer;

    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    /// <summary>侧栏：力量的解释（-1）+「出击」的卡牌展示。</summary>
    protected override IEnumerable<IHoverTip> ExtraHoverTips => new IHoverTip[2]
    {
        HoverTipFactory.FromPower<StrengthPower>(-1),
        HoverTipFactory.FromCard<Unleash>(),
    };

    /// <summary>
    /// 只统计她自己掉的血（攻击、非攻击、生命流失都会走到这里，delta 在掉血时是负数）。
    /// 攒够 20 的整数倍就各触发一次。
    /// </summary>
    public override async Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        if (delta >= 0m) return;
        if (Owner is not { IsAlive: true } me) return;
        if (!ReferenceEquals(creature, me)) return;

        _hpBuffer -= delta;

        int times = 0;
        while (_hpBuffer >= HpPerTrigger)
        {
            _hpBuffer -= HpPerTrigger;
            times++;
        }

        if (times <= 0) return;

        PlayerChoiceContext choice = new ThrowingPlayerChoiceContext();

        await PowerCmd.Apply<StrengthPower>(choice, me, -times, null, null);
        await PowerCmd.ModifyAmount(choice, this, times, null, null);

        Main.Log.Info($"[{Main.ModId}] 制衡触发 {times} 次：{me.Name} 力量 -{times}，出击伤害 -{DamageReductionPerStack * times}");
    }

    /// <summary>
    /// 只削「出击」这一张：施加者是她的本体、来源牌是出击卡时，每层少 10 点。
    /// </summary>
    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if (Owner is not { IsAlive: true } me) return amount;
        if (!ReferenceEquals(dealer, me)) return amount;
        if (cardSource is not Unleash) return amount;

        decimal reduction = DamageReductionPerStack * Amount;
        decimal modified = amount - reduction;

        return modified < 0m ? 0m : modified;
    }
}
