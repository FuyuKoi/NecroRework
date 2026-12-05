using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework.Cards;

/// <summary>
/// 重塑：1 费稀有度「罕见」攻击（升级后获得「保留」）。
/// 造成 4 点伤害 3 次 → 从手牌中消耗 1 张牌 → 获得等同于「该牌与本牌费用差值」的能量。
/// 差值取绝对值：烧 0 费或 2 费都是 1 点能量，烧 1 费是 0。
/// </summary>
public sealed class Reshape : CardModel
{
    /// <summary>打几次。</summary>
    public const int HitCount = 3;

    public Reshape()
        : base(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
    {
    }

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new DamageVar(4m, ValueProp.Move),
        new CardsVar(1),
        // 卡面要把「能量」显示成图标：{Energy:energyIcons()} 只认名为 Energy 的变量。
        new EnergyVar(1)
    ];

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        try
        {
            Creature? target = cardPlay.Target;
            if (target == null) return;

            await DamageCmd.Attack(DynamicVars.Damage.BaseValue)
                .WithHitCount(HitCount)
                .FromCard(this, cardPlay)
                .Targeting(target)
                .WithHitFx("vfx/vfx_attack_slash", null, null)
                .Execute(choiceContext);

            CardPile hand = PileType.Hand.GetPile(Owner);
            if (hand.Cards.Count == 0)
            {
                Main.Log.Info($"[{Main.ModId}] 重塑：手里没有牌可消耗，跳过选牌");
                return;
            }

            var prefs = new CardSelectorPrefs(SelectionScreenPrompt, DynamicVars.Cards.IntValue);
            CardModel? chosen = (await CardSelectCmd.FromHand(choiceContext, Owner, prefs, null, this)).FirstOrDefault();
            if (chosen == null)
            {
                Main.Log.Info($"[{Main.ModId}] 重塑：没有选中任何牌，跳过消耗与能量");
                return;
            }

            // 费用都取「实际要付的」，这样被降过费的牌按降完的算。
            int chosenCost = (int)chosen.EnergyCost.GetWithModifiers(CostModifiers.Local);
            int thisCost = (int)EnergyCost.GetWithModifiers(CostModifiers.Local);

            // 特殊设定：烧掉的若是 X 费牌，「X」按你打出重塑之前手上的能量算。
            // 例：有 5 点能量、打出 1 费的重塑 → X 视为 5，差值 4，获得 4 点能量。
            if (chosen.EnergyCost.CostsX)
            {
                int energyNow = Owner.PlayerCombatState?.Energy ?? 0;
                int paidForThis = cardPlay.Resources.EnergySpent;
                chosenCost = energyNow + paidForThis;
                Main.Log.Info($"[{Main.ModId}] 重塑：烧的是 X 费牌，X 视为 {chosenCost}（当前能量 {energyNow} + 本牌已付 {paidForThis}）");
            }

            await CardCmd.Exhaust(choiceContext, chosen);

            int diff = System.Math.Abs(chosenCost - thisCost);
            Main.Log.Info($"[{Main.ModId}] 重塑：消耗 {chosen.Id}（费用 {chosenCost}），本牌费用 {thisCost}，获得 {diff} 点能量");

            if (diff > 0)
            {
                await PlayerCmd.GainEnergy(diff, Owner);
            }
        }
        catch (System.Exception e)
        {
            // 打出流程里抛异常会让牌停在 Play 堆（界面卡住），所以一律吞掉并记日志。
            Main.Log.Error($"[{Main.ModId}] 重塑打出失败: {e}");
        }
    }

    // 卡面写「消耗」「耗能」「能量」，把这三个词条挂到卡旁边。
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromKeyword(CardKeyword.Exhaust),
        HoverTipFactory.ForEnergy(this)
    ];

    protected override void OnUpgrade()
    {
        // 升级：获得「保留」（敲前没有保留）。
        AddKeyword(CardKeyword.Retain);
    }
}
