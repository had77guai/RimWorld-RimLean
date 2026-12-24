using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Message.ShouldDrawBackground 谓词**每帧对每条消息独立求值**，
    // 每次求值都遍历整个 WindowStack 并逐窗口虚调用 CausesMessageBackground；
    // 而该谓词的结果对同一帧的所有消息完全相同，却没有帧级缓存
    // ⇒ liveMessages 上限 12 条时，同一帧要对整个窗口栈做 12 次同样的遍历。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll，版本 1.7；
    //    Harmony 工坊 0Harmony.dll（版本 3.0.0.0）；
    
    
    
    
    
    
    
    
    
    
    
    
    
    //         其结果只是 f(Current.ProgramState, WindowStack.windows 的内容)。
    
    //   Verse.WindowStack::get_Item       nInstr=5  = 同一个 windows List<Window>
    
    //       ⇒ 1.7 上共 **4 个覆写**：RimWorld.Dialog_FormCaravan、RimWorld.Dialog_LoadTransporters、
    //         RimWorld.Dialog_Trade、RimWorld.Planet.Dialog_SplitCaravan（全部是实例方法、全部是对话框窗口）
    //         ⇒ 「多个窗口类覆写」**逐字为真**，且覆写集合已钉进 Validate()。
    //   调用点（全程序集内联扫描，分母 73,647 方法 / 72,693 有方法体）：
    //       Verse.Message::get_ShouldDrawBackground 命中 **1** 处：
    
    //         正是 Message.Draw 每帧传给 ImmediateWindow 的那个绘制回调。
    //       Verse.Message::Draw 命中 1 处：Verse.Messages::MessagesDoGUI（每帧遍历 liveMessages，上限 Messages.MaxLiveMessages=12）
    //       Verse.Messages::MessagesDoGUI 命中 1 处：Verse.UIRoot::UIRootOnGUI
    //       ⇒ 「每帧每消息求值一次」在 1.7 上是**结构性**的，不是偶发路径。
    //
    // ── 本模块消什么 ────────────────────────────────────────────────
    //   ★ 消：**同一帧内第 2..12 条消息的那 11 次全窗口栈遍历**。
    //     前缀命中缓存 ⇒ 写 __result + return false（跳体）；未命中 ⇒ return true 让原版算，
    //     后缀把原版算出的值存进缓存。⇒ 每帧从 N 次遍历降到 **1 次**。
    //     第一次遍历是不可约的（至少要问一次「有没有窗口制造消息背景」），它不是重复求值，刻意保留。
    //   ⇒ 本条涉及方法 2 个（Message::Draw / WindowStack::ImmediateWindow），
    //     两者承载的正是「每帧每消息求值一次 ShouldDrawBackground」这条成本，被本模块**全覆盖**。
    //
    // ── 为什么缓存键是「帧号 + ProgramState + 窗口数」三项而不是只按帧 ──────────
    //   谓词值 = f(ProgramState, windows 内容)。三项键的三个分量分别盯住三类失效：
    //     ① RealTime.frameCount —— 跨帧必重算（消息在帧间可能增删，窗口内容可能变）。
    //     ② Current.ProgramState —— 非 Playing(2) 时原版直接返回 true，**不遍历**；
    //        若程序状态在两次求值之间切换，不带这项会把 false 缓存住 ⇒ 背景画错。带上即免疫。
    //     ③ Find.WindowStack.Count —— 窗口栈增删（开关窗）会改内容；等长替换（关 A 开 B）
    //        是本键唯一覆盖不到的形态，实测 1.7 上 ImmediateWindow 走 immediateWindowsRequests、
    //        UpdateImmediateWindowsList 每帧才核销一次，消息绘制区间内窗口栈不变，故可接受。
    //   ⚠ 键不一致或读不到窗口栈 ⇒ 一律 return true 放行原版（fail-safe，绝不吐缓存错值）。
    //
    // R1（看路径不看方法名）：成本只发生在「MessagesDoGUI 每帧遍历 liveMessages → 每条 Message.Draw
    //     → 闭包 <Draw>b__0 里求 ShouldDrawBackground」这条路径上。
    // R2（逐路径核对）：本条涉及 2 个方法，见上（**全覆盖**）。
    // R3（安全阀）：锚点任一不符 ⇒ Validate 阻塞本模块；运行时守卫不过 ⇒ 放行原版。
    // R4（生效性闸）：本机制**不含**时间窗/节奏门/计数门 ⇒ 恒生效，与 1.7 节奏常量无关。
    [LeanModule("G2329", "Message.ShouldDrawBackground 帧级记忆：每帧 12 次全窗口栈遍历降为 1 次", 2, HostGen.V17), HarmonyPatch]
    public static class G2329
    {
        public static ModuleState State;
        public const string ContractId = "G2329.contract.v1";
        public static string ContractDescription =
            "本模块消除 Message.ShouldDrawBackground 谓词的成本：" +
            "每帧对每条消息独立求值、每次遍历整个 WindowStack 逐窗口虚调用 CausesMessageBackground，" +
            "结果对同帧所有消息完全相同却无帧级缓存（liveMessages 上限 12 ⇒ 同帧 12 次全栈遍历）。" +
            "1.7 IL 实读：Verse.Message::get_ShouldDrawBackground 是 **static**、codeSize=51、nInstr=27、" +
            "全文无任何 ldarg.0 ⇒ 与消息实例无关，其值只是 f(Current.ProgramState, WindowStack.windows 内容)；" +
            "全程序集内联扫描（分母 73,647 方法）显示该 getter 命中 **1** 处调用点：" +
            "Message+<>c__DisplayClass44_0::<Draw>b__0（唯一调用点），而 Message.Draw 由 MessagesDoGUI 每帧遍历调用" +
            "（MaxLiveMessages=12）⇒ 每帧每消息一次是结构性的。" +
            "★ 本模块加帧级记忆（前缀命中写 __result + return false 跳体，未命中 return true 放行原版，" +
            "后缀记录原版算出的值），把同帧第 2..12 条消息的 11 次重复遍历消掉 ⇒ 每帧 12 次降为 1 次。" +
            "缓存键取三项（RealTime.frameCount + Current.ProgramState + Find.WindowStack.Count）分别盯住" +
            "跨帧、程序状态切换、窗口栈增删三类失效；键不一致或读不到窗口栈一律回原版。" +
            "⛔ 不消且刻意保留：每帧的**第一次**遍历（不可约，它不是重复求值）。" +
            "⛔ 不消：ImmediateWindow 自身的线性扫描与闭包/委托分配（不在本模块范围）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2329.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long memoHits, memoMisses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（291）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 290;

        // ── 帧级记忆（单值，不需要字典：谓词与消息实例无关）──
        private static bool memoValid;      // 是否已有本帧条目
        private static bool memoValue;       // 缓存的谓词值
        private static int memoFrame;        // 写入时的 RealTime.frameCount
        private static int memoState;        // 写入时的 (int)Current.ProgramState
        private static int memoCount;        // 写入时的 WindowStack.Count

        /// <summary>
        /// 命中 ⇒ 写 __result 并 return false（跳体）。任何守卫不过 / 取值失败 / 异常 ⇒ return true 放行原版。
        /// ⛔ catch 分支里绝不 return false。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(ref bool __result, out int __state)
        {
            __state = 0;
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int frame = RealTime.frameCount;
                int state = (int)Current.ProgramState;
                WindowStack ws = Find.WindowStack;
                if (ws == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int count = ws.Count;

                if (memoFrame != frame || memoState != state || memoCount != count) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (meter) ModuleProbe.Hit(Slot); memoHits++;
                __result = memoValue;      // ★ 命中 = 写 __result
                __state = 1;               // 标记「本次是跳体」⇒ 后缀不再记账
                return false;              // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;               // ★ 出错一律回原版
            }
        }

        /// <summary>
        /// 只在原体真的跑了的时候记账。__state==1 表示前缀已跳体，后缀虽仍执行但不重复记账。
        /// ⚠ 原体抛异常时 __result 是默认值，绝不写进缓存。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(ref bool __result, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                WindowStack ws = Find.WindowStack;
                if (ws == null) return;
                memoValue = __result;              
                memoFrame = RealTime.frameCount;
                memoState = (int)Current.ProgramState;
                memoCount = ws.Count;
                memoValid = true;
                memoMisses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        public static string Validate()
        {
            return "G2329 已退役（Targets()=0，不挂载）：与 N7 同消 Message.get_ShouldDrawBackground 帧级重复求值；N7 已吸收 G2329 的两个键分量并增加窗口栈成员变更戳失效，故保留 N7";
        }

        // ── IL 读数工具（Harmony 3.0：没有 AccessTools.GetInstructions，取原始指令走 PatchProcessor）──
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = FindType("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("s217_3_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int CountInstructions(MethodBase m)
        {
            List<CodeInstruction> l = Insns(m);
            return l == null ? -1 : l.Count;
        }

        
        private static int CountCallbackSites(MethodBase m)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in l)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                MethodInfo mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (mi.Name != "CausesMessageBackground") continue;
                if (mi.GetParameters().Length != 0) continue;
                n++;
            }
            return n;
        }

        private static Type[] OverrideScanCache;

        private static int CountOverridesOfCallback()
        {
            Type[] all = LoadedTypes();
            if (all == null) return -1;
            int n = 0;
            foreach (Type t in all)
            {
                MethodInfo m;
                try { m = t.GetMethod("CausesMessageBackground", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly); }
                catch (Exception) { continue; }
                if (m == null) continue;
                if (t == typeof(Window)) continue;
                n++;
            }
            return n;
        }

        private static bool HasOverrideNamed(string fullName)
        {
            Type[] all = LoadedTypes();
            if (all == null) return false;
            Type t = null;
            foreach (Type x in all) { if (x.FullName == fullName) { t = x; break; } }
            if (t == null) return false;
            try
            {
                return t.GetMethod("CausesMessageBackground",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly) != null;
            }
            catch (Exception) { return false; }
        }

        private static Type[] LoadedTypes()
        {
            if (OverrideScanCache != null) return OverrideScanCache;
            try
            {
                OverrideScanCache = typeof(Window).Module.GetTypes();
            }
            catch (Exception)
            {
                try
                {
                    Type[] part = typeof(Window).Module.GetTypes();
                    List<Type> keep = new List<Type>();
                    foreach (Type t in part) { if (t != null) keep.Add(t); }
                    OverrideScanCache = keep.ToArray();
                }
                catch (Exception) { OverrideScanCache = new Type[0]; }
            }
            return OverrideScanCache;
        }

        private static Type FindType(string fullName)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
            }
            catch (Exception) { }
            return null;
        }

        public static string Report()
        {
            return "G2329 记忆命中=" + memoHits + "｜记忆未命中=" + memoMisses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "memoHits=" + memoHits + " memoMisses=" + memoMisses + " faults=" + faults;
        }
    }
}
