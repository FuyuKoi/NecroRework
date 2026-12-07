using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace NecroRework.Cards;

/// <summary>
/// 阴阳两隔：0 费金卡（稀有攻击）。
/// 只有「手牌数 == 上回合消耗的牌数」时才能打出；
/// 打出后对所有敌人造成 12（13）点伤害，然后给予它们 6（9）层灾厄，重复 11 次。
/// </summary>
public sealed class WorldsApart : CardModel
{
    /// <summary>重复次数（卡面与逻辑共用）。</summary>
    private const int RepeatCount = 11;

    public WorldsApart()
        : base(0, CardType.Attack, CardRarity.Rare, TargetType.AllEnemies)
    {
    }

    protected override IEnumerable<DynamicVar> CanonicalVars =>
    [
        new DamageVar(12m, ValueProp.Move),
        new PowerVar<DoomPower>(6m),
        new IntVar("Times", RepeatCount)
    ];

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
    [
        HoverTipFactory.FromKeyword(CardKeyword.Exhaust),
        HoverTipFactory.FromPower<DoomPower>()
    ];

    /// <summary>上回合消耗掉的牌数（只在本场战斗里有意义）。</summary>
    public static int ExhaustedLastTurn(CardModel card) =>
        card.IsCanonical || card.Owner is not { } owner ? 0 : PassiveExhaustLog.ExhaustedLastTurn(owner);

    /// <summary>当前手牌数。</summary>
    public static int HandCount(CardModel card) =>
        card.IsCanonical || card.Owner?.PlayerCombatState is not { } state ? 0 : state.Hand.Cards.Count;

    /// <summary>
    /// 手牌数与上回合消耗的牌数相等才可以打出。
    /// 图鉴（canonical）里没有 Owner，直接返回 false。
    /// </summary>
    protected override bool IsPlayable
    {
        get
        {
            if (IsCanonical || Owner?.PlayerCombatState == null)
            {
                return false;
            }

            return HandCount(this) == ExhaustedLastTurn(this);
        }
    }

    protected override async Task OnPlay(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        await CreatureCmd.TriggerAnim(Owner.Creature, "Cast", Owner.Character.CastAnimDelay);

        decimal damage = DynamicVars.Damage.BaseValue;
        decimal doom = DynamicVars.Doom.BaseValue;
        int times = Math.Max(1, (int)DynamicVars["Times"].BaseValue);

        // 先在「所有敌人」上开一刀（AllEnemies 已经替我们选好目标，这里再打一次全体）。
        List<Creature> targets = CombatState.HittableEnemies.ToList();
        Main.Log.Info($"[{Main.ModId}] 阴阳两隔：对 {targets.Count} 个敌人造成 {damage} 点伤害，再施加 {doom} 层灾厄 × {times} 次");

        if (targets.Count > 0)
        {
            await DamageCmd.Attack(damage)
                .FromCard(this, cardPlay)
                .TargetingAllOpponents(CombatState)
                .WithHitFx("vfx/vfx_attack_slash")
                .Execute(choiceContext);
        }

        for (int i = 0; i < times; i++)
        {
            // 每次重新取快照：中途有敌人被打死就跳过它。
            foreach (Creature enemy in CombatState.HittableEnemies.ToList())
            {
                if (!enemy.IsAlive)
                {
                    continue;
                }

                await PowerCmd.Apply<DoomPower>(choiceContext, enemy, doom, Owner.Creature, this);
            }
        }
    }

    protected override void OnUpgrade()
    {
        // 伤害 12 → 13，每次施加的灾厄 6 → 9（重复次数不变）。
        ((DynamicVar)DynamicVars.Damage).UpgradeValueBy(1m);
        ((DynamicVar)DynamicVars.Doom).UpgradeValueBy(3m);
    }

    /// <summary>
    /// 战斗内最底下追加「（上回合消耗了？张牌）」；牌组/百科里为空。
    /// </summary>
    protected override void AddExtraArgsToDescription(LocString description)
    {
        bool inCombat = !IsCanonical
            && Owner?.PlayerCombatState != null
            && CombatManager.Instance.IsInProgress
            && Pile?.Type == PileType.Hand;

        if (!inCombat)
        {
            description.Add("ExhaustedReadout", string.Empty);
            return;
        }

        try
        {
            int exhausted = ExhaustedLastTurn(this);
            int hand = HandCount(this);
            string color = hand == exhausted ? "green" : "red";
            description.Add("ExhaustedReadout", $"\n[{color}]（上回合消耗了{exhausted}张牌）[/{color}]");
        }
        catch (Exception e)
        {
            description.Add("ExhaustedReadout", string.Empty);
            Main.Log.Warn($"[{Main.ModId}] 阴阳两隔读数计算失败（已忽略）：{e.Message}");
        }
    }
}
