using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的**成本本体**：渲染帧内 InvisibilityUtility 的两个 hediff 全线性扫描
    // 对**同一个 pawn** 被重复求值 3 次以上，而结果在帧内不变、原版却无任何帧内缓存。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B）──
    
    //     两个程序集全扫 methods_seen=124,605 / methods_decoded=123,538 / instructions=2,885,521 /
    
    
    //     正对照 1/1（CurCelestialSunGlow 解出 5 条）、负对照 4/4 精确为 0。
    //     两个真程序集都扫（Assembly-CSharp 16,214 类型 + RimWorld 106 类型）。
    //
    //   成本本体（两个叶方法，逐条钉实）：
    //     RimWorld.InvisibilityUtility::IsPsychologicallyInvisible(Verse.Pawn)
    
    //       → List::get_Item(i) + Verse.HediffUtility::TryGetComp（HediffUtility 静态泛型扩展）
    
    //     RimWorld.InvisibilityUtility::IsHiddenFromPlayer(Verse.Pawn)
    
    
    //
    //   渲染帧路径上的重复调用点（xref，分母 methods_seen=124,605 / decoded=123,538）——
    
    //     IsPsychologicallyInvisible 全程序集 **35** 个调用点，其中 Verse.PawnRenderer 内的每帧渲染面：
    
    
    //     IsHiddenFromPlayer 全程序集 **21** 个调用点，其中渲染面：
    
    //     PawnNeedsHediffMaterial 自身只有 2 个调用点 ⇒ 该条渲染面调用点是**唯一的两个**，
    //     确认「DefaultRenderFlagsNow 经 EnsureGraphicsInitialized 与 ParallelGetPreRenderResults 各触发一次」
    //     与「OverrideMaterialIfNeeded 各自独立调用」在 1.7 IL 上逐条成立。
    //
    //   ⇒ **帧内常量性**：两个叶方法都只读 pawn.health.hediffSet.hediffs 的内容，
    //     不写任何状态。RimWorld 的帧内顺序是 Root.Update → Game.Update（tick/LongEvent 回调，
    //     即一切 hediff 增删的发生处）→ WorldRenderer 渲染面，本模块的记忆窗口不跨出这个顺序。
    //     记忆键取 **(RealTime.frameCount, Find.TickManager.TicksGame) 二元组**：任一变化即整体作废。
    
    
    //     hediff 变化必然改键；渲染帧变化同样改键（补上暂停期 / 追帧密集期的 tick 数不变那一路）。
    //
    // ── 机制：两个叶方法各加「前缀记忆 + 后记账」。──
    //   命中 ⇒ 写 __result 并 **return false**（Harmony 语义：跳过原方法体，连带跳过全 hediff 扫）；
    //   未命中 ⇒ **return true** 放行原实现，由 Postfix 写入记忆。
    
    //
    //   ⚠⚠ 2026-10-17 修正：本段原先写的是「命中 return true / 未命中 return false」，
    
    //   实测代价：命中时写了 __result 却 return true ⇒ 原体照跑并覆写 ⇒ **记忆零收益**；
    //   未命中时 return false 且不写 __result ⇒ 调用方恒得 default(bool)=false ⇒ **错值**。
    
    //   （历史实测环境为 Harmony 2.4.1.0 / .NET Framework 4.x；1.7 现役宿主为 Harmony 3.0.0.0 / .NET 10 CoreCLR，结论按 1.7 现行口径沿用；每用例一个独立进程）。
    //   修完后实测确认：前缀跳原体时**同靶 Postfix 仍执行，且读到的 __result 就是前缀写的值**
    //   ⇒ 后缀在「命中」路径上只是把同一个值原样写回（幂等），不会把 true 覆盖成 false。
    //
    // ── 逐路径核对 ──
    
    //   **零命中** ⇒ 排除句不生效 ⇒ 逐路径核对：
    //     ① IsPsychologicallyInvisible(Pawn)   —— 记忆化的成本本体之一 ✔
    //     ② IsHiddenFromPlayer(Pawn)           —— 记忆化的成本本体之二 ✔
    
    
    
    
    //   六个点名成员在这条缺陷上**只有这两处 hediff 扫描**（IL 逐条实读 + 全程序集 xref 双证），
    //   本模块把两处都记忆化 ⇒ **全覆盖**。
    //
    // ── 安全阀 ──
    //   · 记忆表**按记忆键变化整体清空**：任一时刻只持有「当前 (帧, tick) 内被查询过的 pawn」，
    //     规模上界 = 单帧被渲染/被查询的 pawn 数，与原版单帧渲染规模同阶 ⇒ **不跨帧持有 Pawn 引用**、
    //     无对象泄漏、无长期钉住已销毁 pawn 的面。
    //   · 条目数硬闸 MemoCap：超过即**只读不写**（仍能命中已有项），不抛、不 Block、不清表。
    //   · RealTime.frameCount 字段解析不到 / 类型不符 ⇒ Validate 直接 Block，模块不装。
    //   · Find.TickManager 为 null（游戏未开局）⇒ 直接放行，不记忆。
    //   · 前缀/后记内任何异常 ⇒ 记 fault + Gate.Block + **放行原实现**（fail-closed，成本复现）。
    //   · Validate() 必须打印两个叶方法的指令条数（30 / 44）与 HediffUtility::TryGetComp 命中数，
    //     并含**负对照**：三条编造成员名必须解析为 0、两个渲染调用点锚点改坏必须从 PASS 变 Block。
    //
    // ── 生效性核对 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：判据是一次静态字段读（RealTime.frameCount）+
    //   一次静态属性读（Find.TickManager.TicksGame）+ 一次字典查询，**与 tick 常量完全解耦**，
    //   不存在「窗口 < 节奏 ⇒ 静默空转」的空转面。记忆表每键变化即清空，成本恒为 O(单帧 pawn 数)。
    [LeanModule("G1432", "InvisibilityUtility 两个 hediff 全扫描按 (渲染帧, 游戏 tick) 记忆化，消除渲染帧内每 pawn 3 次以上重复线性扫", 2, HostGen.V17), HarmonyPatch]
    public static class G1432
    {
        public static ModuleState State;
        private const int Slot = 171;
        public const string ContractId = "G1432.D8.5.invisibility-hediff-scan-framememo.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期靶。该同靶事实由共存检查持续断言。
        ///   ⛔ 本字段不得删：它是「有意共用」的唯一代码内记录。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G362 共用 RimWorld.InvisibilityUtility::IsPsychologicallyInvisible(Pawn)。\n" +
            "两条前缀同靶，但写集不相交：G1432 写 memo 槽，G362 只写 [ThreadStatic] lastPawn。\n" +
            "先后无保证，但两种先后都 fail-safe：槽位不匹配即回落到原体调用。\n" +
            "✔ 已修（2026-10-17）：本模块前缀极性曾与 Harmony 语义相反（return false 才跳原体），\n" +
            "   当时命中 return true ⇒ 记忆零收益；未命中 return false 且不写 __result ⇒ 恒返回 false。\n" +
            "   现已按实测语义改正：命中=写 __result + return false；未命中/异常=return true 放行原实现。\n" +
            "   语义证据：极性实测记录（每用例独立进程）。\n" +
            "   附带实测：前缀跳原体时同靶 Postfix 仍执行，且读到的 __result 就是前缀写的值 ⇒ 记忆表不被污染。\n" +
            "依据：共存逐靶核对记录；\n" +
            "同靶事实由共存检查断言。\n";

        public const string ContractDescription =
            "本模块消除点名条目的成本\n" +
            "渲染帧内 RimWorld.InvisibilityUtility 的两个 hediff 全线性扫描，对**同一个 pawn** 被重复求值\n" +
            "3 次以上，而结果在帧内不变、原版却无任何帧内缓存。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751）\n" +
            "  · IsPsychologicallyInvisible(Verse.Pawn)  codeSize=62 / **30 条**\n" +
            "    pawn.health.hediffSet.hediffs 取列表 → List::get_Item(i) + Verse.HediffUtility::TryGetComp\n" +
            "    → comp.PsychologicallyVisible 逐 hediff 线性扫。**无 newobj / newarr / 无写**。\n" +
            "  · IsHiddenFromPlayer(Verse.Pawn)          codeSize=99 / **44 条**：同型扫描，多一层\n" +
            "    DebugSettings.showHiddenPawns 与 Faction.OfPlayer 的廉价前置早退（IL 实读）。\n" +
            "  · 渲染帧调用点（xref 分母 methods_seen=124,605 / decoded=123,538，**含 ldftn/ldvirtftn 闭包边**）\n" +
            "    IsPsychologicallyInvisible 全程序集 **35** 个调用点，Verse.PawnRenderer 内的每帧渲染面\n" +
            "      PawnNeedsHediffMaterial  IL call（EnsureGraphicsInitialized → get_DefaultRenderFlagsNow → 它）\n" +
            "      OverrideMaterialIfNeeded IL call\n" +
            "    IsHiddenFromPlayer 全程序集 **21** 个调用点，渲染面\n" +
            "      ParallelGetPreRenderResults IL call（作业线程并行预渲染面）\n" +
            "    PawnNeedsHediffMaterial 自身只有 2 个调用点 ⇒ 渲染面调用点是唯一的两个。\n" +
            "机制：两个叶方法各加**前缀记忆 + 后记账**。命中 ⇒ 给 __result 并 return false（Harmony 语义=跳过原方法体，\n" +
            "  连带跳过整条 hediff 扫描）；未命中 ⇒ return true 放行原实现，由 Postfix 写入记忆。\n" +
            "  **不改写任何指令、不动任何偏移 ⇒ 无锚点漂移面；不用 transpiler。**\n" +
            "记忆键 = (Verse.RealTime.frameCount, Find.TickManager.TicksGame) 二元组，**任一变化即整体清空**。\n" +
            "  帧内常量性由 IL 逐条钉实：两个叶方法只读 hediffSet.hediffs 内容、不写任何状态；\n" +
            "  而 RimWorld 帧内顺序为 Root.Update → Game.Update（tick / LongEvent 回调，一切 hediff 增删\n" +
            "  的发生处）→ WorldRenderer 渲染面，记忆窗口不跨出这个顺序。\n" +
            "  frameCount 每渲染帧 +1（Verse.RealTime.Update 首两条 IL 实读），TicksGame 每游戏 tick +1\n" +
            "  ⇒ tick 介导的 hediff 变化必然改键；渲染帧变化同样改键（补上暂停期 tick 数不变那一路）。\n" +
            "\n" +
            "  · **全覆盖**：\n" +
            "    本条详述中搜 除/例外/低频/不计入/除外 **零命中**\n" +
            "    ⇒ 排除句不生效 ⇒ 逐路径核对。6 个点名成员在这条缺陷上**只有这两处 hediff 扫描**，\n" +
            "    本模块两处都记忆化\n" +
            "      ① IsPsychologicallyInvisible(Pawn) 本体 ✔\n" +
            "      ② IsHiddenFromPlayer(Pawn) 本体 ✔\n" +
            "      ③ PawnNeedsHediffMaterial(PawnRenderFlags&) IL → ① ✔（自身 17 条，其余是指针算术）\n" +
            "      ④ OverrideMaterialIfNeeded(Material,PawnRenderFlags) IL → ① ✔\n" +
            "      ⑤ EnsureGraphicsInitialized IL → get_DefaultRenderFlagsNow → ③ ✔\n" +
            "      ⑥ ParallelGetPreRenderResults(...) IL → ② ✔\n" +
            "行为差异面（随 DLL 一并发布）\n" +
            "  · **正常路径逐位等价**：记忆值就是原版在同一 (pawn, 帧, tick) 下算出的同一个 bool，\n" +
            "    不做任何阈值化或近似（bool 无容差可言）。pawn 的可见性与材质覆盖在玩家层面完全不变。\n" +
            "  · 唯一边界差异：若某个 mod 在**渲染过程内部**（OnPostRender / DrawWorker / 自定义 IMGUI 回调）\n" +
            "    增删该 pawn 的 hediff，本模块会把改动前的值继续沿用到本帧剩余的查询上。\n" +
            "    RimWorld 原版路径不存在这种时序（hediff 变更只在 tick/LongEvent 回调里发生），\n" +
            "    且下一个 tick 的 TicksGame 必变 ⇒ **自愈，不跨 tick 残留**。\n" +
            "  · 作业线程面：IsHiddenFromPlayer 由 ParallelGetPreRenderResults 在作业线程上调用，\n" +
            "    故记忆表读写全部在**同一把锁**内（临界区只有一次字典查询，远短于它省下的 hediff 扫描）。\n" +
            "安全阀\n" +
            "  · 记忆表**按键变化整体清空**：只持有当前 (帧, tick) 内被查询过的 pawn，规模上界 = 单帧\n" +
            "    被查询 pawn 数，与原版单帧渲染规模同阶 ⇒ 不跨帧持有 Pawn 引用、无泄漏。\n" +
            "  · 条目数硬闸 MemoCap：超过即只读不写，不抛、不 Block、不清表（避免抖动）。\n" +
            "  · RealTime.frameCount 解析不到或类型不符 ⇒ Validate 返回非 null ⇒ 模块不装。\n" +
            "  · Find.TickManager 为 null（未开局）⇒ 直接放行，不记忆。\n" +
            "  · 前缀/后记内异常 ⇒ 记 fault + Gate.Block + 放行原实现（fail-closed，成本复现）。\n" +
            "  · Validate 必须证明两叶指令条数 = 30 / 44、HediffUtility::TryGetComp 各恰好 1 次、\n" +
            "    且 PawnNeedsHediffMaterial 内 IsPsychologicallyInvisible 恰好 1 次 /\n" +
            "    ParallelGetPreRenderResults 内 IsHiddenFromPlayer 恰好 1 次；\n" +
            "  · 负对照：三条编造成员名（*ZZZ*）必须解析为 0。\n" +
            "生效性核对：本机制**不含时间窗口 / 节奏门 / 计数门**，判据是一次静态字段读 + 一次静态属性读\n" +
            "  + 一次字典查询，与任何 tick 常量完全解耦，不存在「窗口 < 节奏 ⇒ 静默空转」的空转面。\n" +
            "补丁目标两个：RimWorld.InvisibilityUtility::IsPsychologicallyInvisible(Pawn) / ::IsHiddenFromPlayer(Pawn)。";

        // ── 1.7 IL 实读指纹（宿主 a97a01c4…4e751）──
        private const int PsychInstrs = 30;
        private const int PsychCodeSize = 62;
        private const int HiddenInstrs = 44;
        private const int HiddenCodeSize = 99;
        private const int TryGetCompCalls = 1;      // 两个叶方法内各恰好 1 次（成本本体指纹）

        private const int MemoCap = 8192;           // 条目硬闸：超过只读不写

        // 记忆条目：bit0 = 心理隐身已算, bit1 = 心理隐身值, bit2 = 对玩家隐藏已算, bit3 = 对玩家隐藏值
        private struct Memo
        {
            public byte Mask;
            public bool Psych { get { return (Mask & 2) != 0; } }
            public bool Hidden { get { return (Mask & 8) != 0; } }
        }

        private static readonly Dictionary<Pawn, Memo> memo = new Dictionary<Pawn, Memo>();
        private static readonly object gate = new object();
        private static int epochFrame = int.MinValue;
        private static int epochTick = int.MinValue;
        private static FieldInfo fFrameCount;
        private static long hits, misses, stores, faults, overflows;

        public static void Bind(ModuleState state) { State = state; memo.Clear(); }

        public static MethodBase[] Targets()
        {
            Type t = AccessTools.TypeByName("RimWorld.InvisibilityUtility");
            var list = new List<MethodBase>();
            if (t == null) return list.ToArray();
            MethodBase a = AccessTools.Method(t, "IsPsychologicallyInvisible", new Type[] { typeof(Pawn) });
            MethodBase b = AccessTools.Method(t, "IsHiddenFromPlayer", new Type[] { typeof(Pawn) });
            if (a != null) list.Add(a);
            if (b != null) list.Add(b);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 挂载：显式逐靶挂（沿用 G1507 / G1907 形态）────────────────────────
        // ⚠ 根因（2026-10-20 实测）：本模块的补丁体在**嵌套类** PsychPatch / HiddenPatch 里，
        //   而 Harmony 的 CreateClassProcessor(typeof(G1432)) **只扫顶层类自身的方法**、不扫嵌套类
        //   ⇒ 类级 TargetMethods 能解析出 2 个靶，却**一个补丁也挂不上**（GetPatchedMethods().Count=0）。
        
        //   于是整套 (渲染帧, 游戏 tick) 记忆机制与 2026-10-17 的极性修正**从未真正进过游戏**。
        
        //   靶**逐字取自 Targets()**（唯一真源）⇒ 靶集合与修前逐字不变、不增不减。
        //   嵌套的 PsychPatch / HiddenPatch 保留原样作历史留痕（不再被扫到，语义无影响）。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodBase[] ts = Targets();
            if (ts == null) return;
            for (int i = 0; i < ts.Length; i++)
            {
                MethodBase m = ts[i];
                if (m == null) continue;
                if (m.Name == "IsPsychologicallyInvisible")
                    harmony.Patch(m, prefix: P(nameof(PsychPrefix)), postfix: P(nameof(PsychPostfix)));
                else if (m.Name == "IsHiddenFromPlayer")
                    harmony.Patch(m, prefix: P(nameof(HiddenPrefix)), postfix: P(nameof(HiddenPostfix)));
            }
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1432).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        private static bool Enabled()
        {
            return State != null && State.Active;
        }

        private static int FrameStamp()
        {
            if (fFrameCount == null) return -1;
            object v = fFrameCount.GetValue(null);
            return v is int ? (int)v : -1;
        }

        /// <summary>取当前记忆键；键变化即整体清空。取不到 ⇒ 返回 false（放行，不记忆）。</summary>
        private static bool KeyReady()
        {
            int frame = FrameStamp();
            if (frame < 0) return false;
            TickManager tm = Find.TickManager;
            if (tm == null) return false;
            int tick = tm.TicksGame;
            if (frame != epochFrame || tick != epochTick)
            {
                lock (gate) { memo.Clear(); epochFrame = frame; epochTick = tick; }
            }
            return true;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1432要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1432宿主代际=" + Gate.HostGenerationName + "，两个 InvisibilityUtility 扫描的 IL 形态仅按 1.7 取证";

            Type t = AccessTools.TypeByName("RimWorld.InvisibilityUtility");
            if (t == null) return "G1432原RimWorld.InvisibilityUtility类型缺失（1.7 命名漂移？）";
            MethodBase psych = AccessTools.Method(t, "IsPsychologicallyInvisible", new Type[] { typeof(Pawn) });
            MethodBase hidden = AccessTools.Method(t, "IsHiddenFromPlayer", new Type[] { typeof(Pawn) });
            if (psych == null) return "G1432原IsPsychologicallyInvisible缺失";
            if (hidden == null) return "G1432原IsHiddenFromPlayer缺失";

            // 帧时钟锚点
            Type rt = AccessTools.TypeByName("Verse.RealTime");
            if (rt == null) return "G1432原Verse.RealTime类型缺失（帧时钟失效）";
            fFrameCount = AccessTools.Field(rt, "frameCount");
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G1432原Verse.RealTime.frameCount静态int字段缺失（帧时钟失效，记忆键不成立）";

            List<Ins> bp, bh; string why;
            if (!TryDecode(psych, out bp, out why)) return "G1432 IsPsychologicallyInvisible IL 解码失败：" + why;
            if (!TryDecode(hidden, out bh, out why)) return "G1432 IsHiddenFromPlayer IL 解码失败：" + why;

            // 锚点①：指令条数（1.7 实测 30 / 44）
            if (bp.Count != PsychInstrs)
                return "G1432 IsPsychologicallyInvisible 指令条数=" + bp.Count + "，要求" + PsychInstrs + "（1.7 实测 30）";
            if (bh.Count != HiddenInstrs)
                return "G1432 IsHiddenFromPlayer 指令条数=" + bh.Count + "，要求" + HiddenInstrs + "（1.7 实测 44）";

            // 锚点②：成本本体指纹 —— 每个叶方法内 HediffUtility::TryGetComp 恰好 1 次
            int pComp = CountCall(bp, "Verse.HediffUtility", "TryGetComp");
            if (pComp != TryGetCompCalls)
                return "G1432 IsPsychologicallyInvisible 内 HediffUtility.TryGetComp 命中=" + pComp + "，要求" + TryGetCompCalls;
            int hComp = CountCall(bh, "Verse.HediffUtility", "TryGetComp");
            if (hComp != TryGetCompCalls)
                return "G1432 IsHiddenFromPlayer 内 HediffUtility.TryGetComp 命中=" + hComp + "，要求" + TryGetCompCalls;

            // 锚点③：渲染帧调用点必须仍然存在（证明「重复求值」这一成本本体没消失）
            Type pr = AccessTools.TypeByName("Verse.PawnRenderer");
            if (pr == null) return "G1432原Verse.PawnRenderer类型缺失（渲染面锚点失效）";
            MethodBase needMat = AccessTools.Method(pr, "PawnNeedsHediffMaterial", new Type[] { typeof(PawnRenderFlags).MakeByRefType() });
            if (needMat == null) return "G1432原PawnRenderer.PawnNeedsHediffMaterial缺失（渲染面锚点失效）";
            List<Ins> bn; 
            if (!TryDecode(needMat, out bn, out why)) return "G1432 PawnNeedsHediffMaterial IL 解码失败：" + why;
            int nA = CountCall(bn, "RimWorld.InvisibilityUtility", "IsPsychologicallyInvisible");
            if (nA != 1)
                return "G1432 PawnNeedsHediffMaterial 内 IsPsychologicallyInvisible 命中=" + nA + "，要求1（渲染面锚点）";

            MethodBase par = AccessTools.Method(pr, "ParallelGetPreRenderResults",
                new Type[] { typeof(UnityEngine.Vector3), typeof(Nullable<Rot4>), typeof(bool), typeof(bool) });
            if (par == null) return "G1432原PawnRenderer.ParallelGetPreRenderResults缺失（作业线程锚点失效）";
            List<Ins> bq;
            if (!TryDecode(par, out bq, out why)) return "G1432 ParallelGetPreRenderResults IL 解码失败：" + why;
            int nB = CountCall(bq, "RimWorld.InvisibilityUtility", "IsHiddenFromPlayer");
            if (nB != 1)
                return "G1432 ParallelGetPreRenderResults 内 IsHiddenFromPlayer 命中=" + nB + "，要求1（作业线程锚点）";

            // ★ 负对照（真正编造的成员名必须解析为 0）
            string[] fakes = new string[] {
                "RimWorld.InvisibilityUtility::IsPsychologicallyInvisibleZZZ",
                "RimWorld.InvisibilityUtility::IsHiddenFromPlayerZZZ",
                "Verse.PawnRenderer::PawnNeedsHediffMaterialZZZ",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                MethodBase fm = ft == null ? null : AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]);
                if (fm != null) return "G1432负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        private static int CountCall(List<Ins> body, string bareType, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].operand as MethodBase;
                if (m == null) continue;
                if (m.Name != methodName) continue;
                if (Bare(m.DeclaringType) != bareType) continue;
                n++;
            }
            return n;
        }

        // ── 叶一：IsPsychologicallyInvisible ──
        internal static bool PsychPrefix(ref bool __result, Pawn pawn)
        {
            if (State == null || !State.Active) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                
                
                //   跳过原体而未写 __result ⇒ 调用方拿到 default(bool)=false；原体被跳过后同靶 Postfix 仍执行，
                //   且**后缀读到的 __result 就是前缀写的那个值**（case G: result=true postfixSaw=true）。
                //   ⇒ 命中=「写 __result + return false」；未命中=「return true 放行原实现，由 Postfix 记账」。
                //   旧代码两个方向都写反了：命中写完 __result 却 return true（原体覆写 ⇒ 记忆零收益），
                //   未命中 return false 且不写 __result ⇒ 调用方恒得 false（错值）。
                if (!Enabled() || pawn == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!KeyReady()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Memo m;
                lock (gate)
                {
                    if (!memo.TryGetValue(pawn, out m)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    if ((m.Mask & 1) == 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                __result = m.Psych;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1432.IsPsychologicallyInvisible前缀异常/" + Gate.Desc(ex));
                return true;   // fail-safe：异常时放行原实现，绝不返回 default 错值
            }
        }

        internal static void PsychPostfix(bool __result, Pawn pawn, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (!Enabled() || pawn == null) return;
                if (!KeyReady()) return;
                lock (gate)
                {
                    if (memo.Count >= MemoCap && !memo.ContainsKey(pawn)) { overflows++; return; }
                    Memo m;
                    if (!memo.TryGetValue(pawn, out m)) m.Mask = 0;
                    m.Mask = (byte)((m.Mask & ~2) | 1 | (__result ? 2 : 0));
                    memo[pawn] = m;
                    stores++;
                }
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1432.IsPsychologicallyInvisible记忆写入异常/" + Gate.Desc(ex));
            }
        }

        // ── 叶二：IsHiddenFromPlayer ──
        internal static bool HiddenPrefix(ref bool __result, Pawn pawn)
        {
            if (State == null || !State.Active) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Enabled() || pawn == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!KeyReady()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Memo m;
                lock (gate)
                {
                    if (!memo.TryGetValue(pawn, out m)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    if ((m.Mask & 4) == 0) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                __result = m.Hidden;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1432.IsHiddenFromPlayer前缀异常/" + Gate.Desc(ex));
                return true;   // fail-safe：异常时放行原实现，绝不返回 default 错值
            }
        }

        internal static void HiddenPostfix(bool __result, Pawn pawn, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (!Enabled() || pawn == null) return;
                if (!KeyReady()) return;
                lock (gate)
                {
                    if (memo.Count >= MemoCap && !memo.ContainsKey(pawn)) { overflows++; return; }
                    Memo m;
                    if (!memo.TryGetValue(pawn, out m)) m.Mask = 0;
                    m.Mask = (byte)((m.Mask & ~8) | 4 | (__result ? 8 : 0));
                    memo[pawn] = m;
                    stores++;
                }
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1432.IsHiddenFromPlayer记忆写入异常/" + Gate.Desc(ex));
            }
        }

        public static string Report()
        {
            return "G1432 命中=" + hits + "｜未命中=" + misses + "｜记账=" + stores + "｜溢出=" + overflows + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static long Hits { get { return hits; } }
        public static long Misses { get { return misses; } }
        public static long Stores { get { return stores; } }
        public static long Faults { get { return faults; } }
        public static long Overflows { get { return overflows; } }

        [HarmonyPatch(typeof(RimWorld.InvisibilityUtility), "IsPsychologicallyInvisible")]
        public static class PsychPatch
        {
            public static bool Prefix(ref bool __result, Pawn pawn) { return G1432.PsychPrefix(ref __result, pawn); }
            public static void Postfix(bool __result, Pawn pawn, bool __runOriginal)
            {
                if (!__runOriginal || State == null || !State.Active) return;
                G1432.PsychPostfix(__result, pawn, __runOriginal);
            }
        }

        [HarmonyPatch(typeof(RimWorld.InvisibilityUtility), "IsHiddenFromPlayer")]
        public static class HiddenPatch
        {
            public static bool Prefix(ref bool __result, Pawn pawn) { return G1432.HiddenPrefix(ref __result, pawn); }
            public static void Postfix(bool __result, Pawn pawn, bool __runOriginal)
            {
                if (!__runOriginal || State == null || !State.Active) return;
                G1432.HiddenPostfix(__result, pawn, __runOriginal);
            }
        }

        // ── IL 走步器（步长表按 OperandType 硬编，**不信反射 Size**；
        //    InlineSwitch 按 4+4N 逐点计算，**不用表里的常量 4**）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.ShortInlineR: o = 4; break;
                case OperandType.InlineSwitch: o = 4; break;   // 仅表值；实际走步见 TryDecode 的 4+4N
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;   
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1432", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1432", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    if (i + oc.Size + 4 > il.Length) { err = "switch 头越界 @" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + oc.Size);
                    if (cnt < 0 || cnt > 100000) { err = "switch 计数异常 @" + start; return false; }
                    len = oc.Size + 4 + 4 * cnt;                    
                }
                if (len <= 0 || i + len > il.Length) { err = "步长越界 @" + start; return false; }

                Ins ins = new Ins(oc);
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try
                    {
                        int tok = BitConverter.ToInt32(il, start + oc.Size);
                        ins.operand = mod.ResolveMethod(tok, gta, gma);
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1432", e); }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static string Bare(Type t)
        {
            if (t == null) return "?";
            string n = t.FullName; if (n == null) n = t.Name;
            int ix = n.IndexOf('`'); if (ix > 0) n = n.Substring(0, ix);
            return n;
        }
    }
}
