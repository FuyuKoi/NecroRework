using System;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Nodes.Combat;
using NecroRework.Powers;
using NecroRework.Settings;

namespace NecroRework;

/// <summary>
/// 「死者苏生」生效期间，把敌人头顶**原版意图数字**染成青色。
///
/// 为什么用 Modulate 而不是往文本里塞 BBCode：
///  - 意图文字是引擎自己 `GetIntentLabel(...).GetFormattedText()` 出来的，
///    它本身可能带富文本标签，我们在外面再包一层 [color] 很容易把格式弄坏；
///  - `Modulate` 是乘算，白字乘青色 = 青色，数字/图标一起变色，且不影响其它 mod 的改写。
///
/// 死者苏生是玩家身上的能力，判定按**本机玩家**来（联机各看各的）；
/// 能力在身上时每次刷新都会重算，护佑结束后自然恢复白色（原版从不改这个属性，白色是安全默认值）。
/// 受设置页「意图伤害预判」开关控制：关掉后红字与这层青色一起消失。
/// </summary>
internal static class IntentWardTint
{
	/// <summary>与意图预判红字里那个「（0）」同色系的青，偏亮一点以便读出数字。</summary>
	private static readonly Color WardColor = new Color(0.35f, 0.92f, 1f);

	private static readonly AccessTools.FieldRef<NIntent, MegaRichTextLabel> ValueLabelRef =
		AccessTools.FieldRefAccess<NIntent, MegaRichTextLabel>("_valueLabel");

	private static readonly AccessTools.FieldRef<NIntent, Creature> OwnerRef =
		AccessTools.FieldRefAccess<NIntent, Creature>("_owner");

	internal static void Install(Harmony harmony)
	{
		MethodInfo? target = AccessTools.Method(typeof(NIntent), "UpdateVisuals");
		if (target == null)
		{
			Main.Log.Warn($"[{Main.ModId}] 意图染色：找不到 NIntent.UpdateVisuals，跳过");
			return;
		}

		harmony.Patch(target, postfix: new HarmonyMethod(typeof(IntentWardTint), nameof(Postfix)));
		Main.Log.Info($"[{Main.ModId}] 意图染色：已挂载（死者苏生期间敌人意图数字变青色）");
	}

	private static void Postfix(NIntent __instance)
	{
		if (CompatWindow.BackOff) return;
		try
		{
			MegaRichTextLabel? label = ValueLabelRef(__instance);
			if (label == null) return;

			Creature? owner = OwnerRef(__instance);

			// 和红字预判共用同一个开关：设置里关掉「意图伤害预判」后，
			// 红字和这层青色一起消失（不留下半套显示）。
			if (!NecroSettings.IntentPreview)
			{
				label.Modulate = Colors.White;
				return;
			}

			label.Modulate = IsWardActive(owner) ? WardColor : Colors.White;
		}
		catch (Exception ex)
		{
			Main.Log.Warn($"[{Main.ModId}] 意图染色失败：{ex.Message}");
		}
	}

	/// <summary>
	/// 本机玩家自己有没有「死者苏生」护佑。
	/// 联机时必须按**本机玩家**判断：同一个敌人意图数字，A 有护佑、B 没有，
	/// 两边应该各看各的，所以不能写成「场上有任何人带着就算」。
	/// </summary>
	private static bool IsWardActive(Creature? anyCreature)
	{
		ICombatState? state = anyCreature?.CombatState ?? CombatManager.Instance?.DebugOnlyGetState();
		if (state == null) return false;

		Player? me = LocalContext.GetMe(state) ?? state.Players.FirstOrDefault();
		return me?.Creature is { IsAlive: true } creature && creature.HasPower<ReanimateWardPower>();
	}
}
