using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NecroRework.Powers;

/// <summary>
/// 命运同担的附加效果：本场战斗中，每当有敌人获得力量，奥斯提也获得等量力量。
/// 由 <see cref="SharedFateRework"/> 在 <c>Hook.AfterPowerAmountChanged</c> 里驱动。
///
/// 类名刻意不叫 SharedFatePower：模型 ID 是从类名推出来的（<c>POWER.OSTY_SHARED_FATE_POWER</c>），
/// 而 CharacterBosses 等第三方 mod 也有自己的 <c>SharedFatePower</c>，撞 ID 会让 ModelDb 初始化时
/// 抛 DuplicateModelException 直接崩在启动画面。加个前缀就彻底避开。
/// （<c>ModelConflictGuard</c> 还会在别的 mod 撞 ID 时兜底，不再让游戏起不来。）
/// </summary>
public sealed class OstySharedFatePower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    // 可叠加：每多打一张命运同担，敌人下一次涨力量时奥斯提就拿双倍。
    public override PowerStackType StackType => PowerStackType.Counter;

    public override int DisplayAmount => Amount;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<StrengthPower>()];
}
