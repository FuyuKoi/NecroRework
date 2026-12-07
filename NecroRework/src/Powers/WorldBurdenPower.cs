using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework.Powers;

/// <summary>
/// 负世（多人专属）的持续效果：**所有玩家**（含你自己）受到的伤害全部改由你的奥斯提承受。
///  · 非攻击伤害（灾厄、中毒等 debuff 掉血）：在扣格挡之前整笔转给奥斯提；
///  · 攻击伤害：照常先扣格挡，剩下的未被格挡部分整笔转给奥斯提（等同「吸引仇恨」的全额吸收，
///    但覆盖全体玩家）。
/// 你自己那份也因此不再走「为你而死」的 50% 分摊。
/// </summary>
public sealed class WorldBurdenPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Single;

    public override bool ShouldPlayVfx => false;

    /// <summary>非攻击伤害：扣格挡之前就整笔转给奥斯提（玩家自己的格挡因此挡不到这些伤害）。</summary>
    public override Creature? ModifyPreBlockDamageTarget(Creature originalTarget, Creature? target, decimal amount,
        ValueProp props, Creature? dealer)
    {
        if (props.IsPoweredAttack()) return target;

        // 只处理「玩家角色」受的伤害：宠物、召唤物不在此列
        Creature? victim = originalTarget.Player != null ? originalTarget : (target?.Player != null ? target : null);
        if (victim == null) return target;

        return Absorber(victim) ?? target;
    }

    /// <summary>
    /// 攻击伤害：照常先扣格挡，剩下的未被格挡部分整笔转给奥斯提。
    ///
    /// 特例：受击的是施放者本人时**不在这里处理**，交给 `OstySplit` 的「全额吸收」模式，
    /// 由它把这一发拆成「奥斯提能扛多少 + 溢出的部分回到自己身上」——否则原版整笔转移
    /// 会把超过奥斯提当前生命的溢出部分凭空吃掉。
    /// </summary>
    public override Creature ModifyUnblockedDamageTarget(Creature target, decimal amount, ValueProp props,
        Creature? dealer)
    {
        if (target.Player == null) return target;

        // 自己那份走 OstySplit 的分账
        if (Owner.Player?.Creature != null && ReferenceEquals(target, Owner.Player.Creature)) return target;

        return Absorber(target) ?? target;
    }

    /// <summary>该由哪个奥斯提承受；不该接（无奥斯提 / 已经是奥斯提 / 宠物）时返回 null。</summary>
    private Creature? Absorber(Creature victim)
    {
        Player? owner = Owner.Player;
        if (owner?.Osty is not { IsAlive: true } osty) return null;

        // 奥斯提自己受的伤不再转发（否则会套娃）
        if (ReferenceEquals(victim, osty)) return null;

        return osty;
    }
}
