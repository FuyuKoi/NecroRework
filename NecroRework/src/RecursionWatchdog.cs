using System;
using System.Collections.Generic;

namespace NecroRework;

/// <summary>
/// 递归看门狗（诊断用）。
///
/// 崩溃 <c>0xC00000FD</c> 是「栈溢出」：某个补丁里形成了 A→B→A 的回环，几十万层之后栈被撑爆，
/// 而这种崩溃 .NET 无法 catch，日志里只会「静默消失」。
///
/// 这里不做 Enter/Leave 配对（补丁里分支多、容易漏 Leave 把计数搞脏），
/// 而是按「极短时间内同一入口被反复进入」来判定套娃：
/// 2ms 内连续进入超过 <see cref="Threshold"/> 次，就认为正在递归，
/// 打一次带调用栈的错误日志，并让调用方跳过自己的逻辑（等于强行断开回环）。
/// 正常游戏里同一个入口两次调用之间都隔着动画/帧，不可能 2ms 内几十次，所以不会误报。
/// </summary>
internal static class RecursionWatchdog
{
    private const int Threshold = 32;
    private const long WindowMs = 2;
    private const long ReportCooldownMs = 5000;

    private sealed class State
    {
        public long LastTick;
        public int Streak;
        public long LastReport;
    }

    private static readonly Dictionary<string, State> States = new();
    private static readonly object Gate = new();

    /// <summary>返回 false 表示「判定为递归，调用方应跳过本次逻辑」。</summary>
    internal static bool Enter(string name)
    {
        try
        {
            long now = Environment.TickCount64;
            int streak;
            bool report = false;

            lock (Gate)
            {
                if (!States.TryGetValue(name, out State? st))
                {
                    st = new State();
                    States[name] = st;
                }

                st.Streak = now - st.LastTick <= WindowMs ? st.Streak + 1 : 1;
                st.LastTick = now;
                streak = st.Streak;

                if (streak == Threshold && now - st.LastReport > ReportCooldownMs)
                {
                    st.LastReport = now;
                    report = true;
                }
            }

            if (report)
            {
                Main.Log.Error($"[{Main.ModId}] 递归嫌疑：{name} 在 {WindowMs}ms 内被进入 {streak} 次（已断开本次回环）");
                try
                {
                    string stack = Environment.StackTrace ?? string.Empty;
                    Main.Log.Error(stack.Length <= 4000 ? stack : stack.Substring(0, 4000));
                }
                catch
                {
                    // 取栈失败就算了，别把主流程搞崩
                }
            }

            return streak <= Threshold;
        }
        catch
        {
            return true;
        }
    }
}
