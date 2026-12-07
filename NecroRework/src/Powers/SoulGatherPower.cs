using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using NecroRework.Enchantments;

namespace NecroRework.Powers;

/// <summary>
/// 聚魂术的持续效果：每个回合开始时，按层数生成「灵魂+」并各附魔「飘荡」放进手牌。
/// （打出 2 张聚魂术 = 2 层 = 每回合 2 张。）
/// </summary>
public sealed class SoulGatherPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        .. HoverTipFactory.FromEnchantment<DriftEnchantment>(),
        HoverTipFactory.FromCard<Soul>(true)
    ];

    /// <summary>说明里的数字取层数：打出几张聚魂术，每回合就给几张。</summary>
    public override LocString Description
    {
        get
        {
            int count = Owner == null ? 1 : Math.Max(1, Amount);
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Amount", count);
            return loc;
        }
    }

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState combatState)
    {
        if (side != CombatSide.Player) return;
        if (!participants.Contains(Owner)) return;

        Player? player = Owner.Player;
        if (player?.PlayerCombatState == null) return;

        try
        {
            int count = Math.Max(1, Amount);
            Flash();

            for (int i = 0; i < count; i++)
            {
                Soul soul = combatState.CreateCard<Soul>(player);
                soul.UpgradeInternal();
                CardCmd.Enchant(ModelDb.Enchantment<DriftEnchantment>().ToMutable(), soul, 1m);

                await CardPileCmd.AddGeneratedCardToCombat(soul, PileType.Hand, player);
            }
        }
        catch (System.Exception e)
        {
            Main.Log.Error($"[{Main.ModId}] 聚魂术生成灵魂失败: {e.Message}");
        }
    }
}
