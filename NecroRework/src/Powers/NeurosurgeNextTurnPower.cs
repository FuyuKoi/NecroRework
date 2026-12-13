using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;

namespace NecroRework.Powers;

/// <summary>
/// 凝望的「下回合获得精神过载」：和费用/抽牌一样延后到下回合开始时生效，
/// 把 Amount 层精神过载给自己，然后自身消失。
/// </summary>
public sealed class NeurosurgeNextTurnPower : PowerModel
{
    public override PowerType Type => PowerType.Buff;

    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (Owner is not { IsAlive: true } owner) return;
        if (player.Creature != owner) return;

        decimal layers = Amount;
        if (layers <= 0m) return;

        Main.Log.Info($"[{Main.ModId}] 凝望：下回合结算 {layers} 层精神过载");
        await PowerCmd.Apply<NeurosurgePower>(choiceContext, owner, layers, owner, null);
        await PowerCmd.Remove(this);
    }
}
