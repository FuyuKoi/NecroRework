using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework.Powers;

/// <summary>
/// 初心：每回合开始时，把上回合最先被动消耗的 3 张虚无牌放回手牌，并获得 5 点格挡。
/// 可叠加：每多一层就多捞 3 张，格挡也多 5 点。
/// </summary>
public sealed class BeginnerMindPower : PowerModel
{
    private const decimal BlockPerTurn = 5m;
    private const int RecallCount = 3;

    public override PowerType Type => PowerType.Buff;

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromKeyword(CardKeyword.Ethereal),
        HoverTipFactory.Static(StaticHoverTip.Block)
    ];

    /// <summary>
    /// 侧栏说明里的数字（张数/格挡）随层数变化，所以手动注入，
    /// 只改这里就能让描述跟着变，不用改 json 文本。
    /// </summary>
    public override LocString Description
    {
        get
        {
            int layers = Owner == null ? 1 : Math.Max(1, Amount);
            LocString loc = new("powers", Id.Entry + ".description");
            loc.Add("Recall", RecallCount * layers);
            loc.Add("Block", BlockPerTurn * layers);
            return loc;
        }
    }

    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side != CombatSide.Player) return;
        if (Owner is not { IsAlive: true } me) return;

        Player? player = me.Player;
        if (player == null) return;

        int layers = Math.Max(1, Amount);
        List<CardModel> recall = PassiveExhaustLog.TakeLastTurn(player, RecallCount * layers);

        if (recall.Count > 0)
        {
            Main.Log.Info($"[{Main.ModId}] 初心：回收上回合被动消耗的 {recall.Count} 张牌（{string.Join("/", recall.Select(c => c.Id.ToString()))}）");
            Flash();
            foreach (CardModel card in recall)
            {
                await CardPileCmd.Add(card, PileType.Hand, CardPilePosition.Bottom);
            }
        }
        else
        {
            Main.Log.Info($"[{Main.ModId}] 初心：上回合没有可回收的被动消耗虚无牌（{PassiveExhaustLog.Dump(player)}）");
        }

        decimal block = BlockPerTurn * layers;
        if (layers > 1)
        {
            Main.Log.Info($"[{Main.ModId}] 初心：{layers} 层，回收上限 {RecallCount * layers} 张，格挡 {block}");
        }

        await CreatureCmd.GainBlock(me, block, ValueProp.Move, null);
    }
}
