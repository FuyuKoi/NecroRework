using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;

namespace NecroRework;

/// <summary>
/// 攻击结算的总闸门（<c>Hook.AfterAttack</c>）加一层「谁出错都不能拖死这一击」的保护。
///
/// 背景：引擎原版实现是
/// <code>
/// foreach (AbstractModel model in IterateCombatHookListeners(combatState))
/// {
///     await model.AfterAttack(choiceContext, command);
///     model.InvokeExecutionFinished();
/// }
/// </code>
/// 任何**一个**监听者抛异常，这个 Task 就直接失败，异常一路冒到 <c>PlayCardAction</c>，
/// 于是「出牌动作失败」——牌停在 Play 堆里不动，视觉上就是**一张牌卡在半空**，
/// 而且这张牌进不了弃牌堆/消耗堆，回合结束后还会继续干扰后续攻击的钩子遍历。
///
/// 我们把它整段接过来自己遍历：**逐个监听者 try/catch**，出错只记日志并跳过，
/// 主流程照常往下走；日志里会打出监听者的类型名，方便定位到底是谁在抛。
/// </summary>
internal static class HookAttackGuard
{
	private static MethodInfo? _iterateListeners;

	internal static void Install(Harmony harmony)
	{
		_iterateListeners = AccessTools.Method(typeof(Hook), "IterateCombatHookListeners",
			[typeof(ICombatState)]);

		MethodInfo? target = AccessTools.Method(typeof(Hook), "AfterAttack",
			[typeof(ICombatState), typeof(PlayerChoiceContext), typeof(AttackCommand)]);

		if (_iterateListeners == null || target == null)
		{
			Main.Log.Warn($"[{Main.ModId}] 攻击钩子保护：找不到 Hook.AfterAttack / IterateCombatHookListeners，跳过");
			return;
		}

		harmony.Patch(target,
			prefix: new HarmonyMethod(typeof(HookAttackGuard), nameof(Prefix)) { priority = Priority.First });

		Main.Log.Info($"[{Main.ModId}] 攻击钩子保护：已挂载（AfterAttack 里单个监听者出错不再让牌卡住）");
	}

	private static bool Prefix(ICombatState combatState, PlayerChoiceContext choiceContext,
		AttackCommand command, ref Task __result)
	{
		__result = RunSafe(combatState, choiceContext, command);
		return false;
	}

	private static async Task RunSafe(ICombatState combatState, PlayerChoiceContext choiceContext,
		AttackCommand command)
	{
		List<AbstractModel> listeners;
		try
		{
			// 先把监听者列表整体取出来：遍历本身出错（例如某个 creature 的 Monster 为空）
			// 也能被这里兜住，不会影响这一击的结算。
			listeners = new List<AbstractModel>(
				(IEnumerable<AbstractModel>)_iterateListeners!.Invoke(null, [combatState])!);
		}
		catch (Exception e)
		{
			Main.Log.Error($"[{Main.ModId}] 攻击钩子保护：遍历监听者失败，本次跳过 AfterAttack：{e}");
			return;
		}

		foreach (AbstractModel? model in listeners)
		{
			if (model == null) continue;

			try
			{
				await model.AfterAttack(choiceContext, command);
				model.InvokeExecutionFinished();
			}
			catch (Exception e)
			{
				// 只跳过这一个监听者：攻击本身已经结算完了，剩下的监听者继续跑。
				Main.Log.Error($"[{Main.ModId}] 攻击钩子保护：监听者 {model.GetType().FullName} 的 AfterAttack 抛异常，已跳过（否则整张牌会卡在 Play 堆）：{e}");
			}
		}
	}
}
