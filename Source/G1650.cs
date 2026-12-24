using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // ── 本模块消除的成本：StorytellerUtility.GlobalPointsMin() 每次调用都重算一次
    //   「Rand.RangeSeeded(35f, difficulty.MinThreatPointsCeiling, TicksGame/2500)」，
    //   而同一 2500-tick 窗口内这三个输入全部恒定 ⇒ 逐次重复求值同一常量。──
    //
    // ── 1.7 IL 实读（宿主 sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751
    //                 / 15,622,656 B / Assembly-CSharp v1.7.9784.3272，当场 Get-FileHash 实算）
    
    
    
    //   ★ 交叉独立验证：本模块解码器独立数出 Storyteller::DebugString 的 1.7 指令数 = 419，
    //     与独立复核记录表里的 1.7 侧 419 完全一致（两台仪器互证）。
    //
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    
    //   ⇒ ★★ **等价性命门**：push 把当前压缩态入栈、seed 被换成 TicksGame/2500、
    
    //     ⇒ GlobalPointsMin 对全局随机数流的**净影响为零**，返回值只是 (35f, ceiling, TicksGame/2500)
    //     这三个量的纯函数。⇒ 记住返回值并跳过整条链，与每次重算**逐位一致**。
    
    //       当前为每次Clamp都重复求值（可memoize的微小重复）」。）
    //
    
    
    //     ⇒ max<=min 时**直接返回 min，不消费 Rand.Value**（实现时顺带实读到的事实，见 #00056 的报告）
    //
    // ── R4 生效性闸（窗口 vs 节奏，两个常量都是本模块在 1.7 上实读，不套用其他模块的数字）──
    
    
    
    //   ⇒ **窗口 2500 > 节奏 1000**，任何一个 2500-tick 窗口里必然落进 **2 或 3 次** interval 拍点。
    //   ⇒ GlobalPointsMin 的静态调用点全集 = **2 处**（对全程序集做了 call 边普查，穿透了 lambda 闭包体）：
    
    
    //     而 DefaultThreatPointsNow 的静态调用点全集 = **71 处 / 68 个方法**（含全部迭代器 MoveNext 体）。
    //   ⇒ 每个 interval 拍点至少触发 ①②，2~3 次拍点 ⇒ 每窗口 ≥4 次求值、≥3 次可命中 ⇒ **命中率 ≥75%**。
    //   ⇒ 机制不是「窗口 < 节奏 ⇒ 静默空转」那类失效形态；确实会触发。
    //
    // ── 为什么缓存键必须带 ceiling（不能只用 TicksGame/2500）──
    
    //   Storyteller 没有 set_difficulty，但存在 Notify_DefChanged() 与 ExposeData()
    //   （实读：set_difficulty present=False / Notify_DefChanged present=True / ExposeData present=True）
    //   ⇒ 难度可在游戏中途变化 ⇒ 只按 tick 窗口做键会返回**上一个难度的下界**。
    //   ⇒ 键 = (TicksGame/2500, MinThreatPointsCeiling) —— 恰好等于该表达式的**全部可变输入**
    
    //
    // ── fail-safe（比等价性本身更重要）──
    
    //     本模块此时**不短路**，原样放行让原版抛，**绝不吞异常**。
    //   · difficulty / TickManager 为 null ⇒ 放行。
    //   · ceiling 是 NaN ⇒ `ceil == keyCeiling` 恒假 ⇒ 永不命中 ⇒ 退化成「不做优化」，安全。
    //   · 任一异常 ⇒ Gate.Block 后放行。
    //   ⇒ 任何未预期情形都退化成「不优化」，绝不会退化成「返回错的下界」。
    [LeanModule("G1650", "StorytellerUtility.GlobalPointsMin 按 (TicksGame/2500, MinThreatPointsCeiling) 记忆化", 2, HostGen.V17)]
    public static class G1650
    {
        public static ModuleState State;
        public const string ContractId = "G1650.D11.1.globalpointsmin-memo.v1";

        public const string ContractDescription =
            "本模块消除的重复成本，即\n" +
            "「DefaultThreatPointsNow 的 Clamp 下界 GlobalPointsMin 每次调用都重算、\n" +
            "  而同一 ...-tick 窗口内值恒定」这一段重复成本。\n" +
            "改什么：GlobalPointsMin 的方法体在 1.7 上被实读为恰好 10 条指令 ——\n" +
            "  ldc.r4 35f / Find.Storyteller.difficulty.MinThreatPointsCeiling /\n" +
            "  Find.TickManager.TicksGame / ldc.i4 2500 / div / Rand.RangeSeeded(35f, ceiling, TicksGame/2500) / ret。\n" +
            "  它的返回值只是 (35f, ceiling, TicksGame/2500) 这三个量的**纯函数**；\n" +
            "  而 RangeSeeded 是「PushState(seed) → Range → PopState」，PopState 把 push 前的压缩态原样写回\n" +
            "  ⇒ 这条链对全局随机数流的**净影响为零**。\n" +
            "  本模块以 (TicksGame/2500, MinThreatPointsCeiling) 为键做单槽记忆化，命中即整段跳过。\n" +
            "  键覆盖该表达式的**全部可变输入**（35f 是被锚点钉死的 ldc.r4 常量），\n" +
            "  且 ceiling 必须在键里 —— 因为 IL 读的是**实例字段** Storyteller::difficulty，\n" +
            "  而 1.7 上难度可经 Notify_DefChanged / ExposeData 中途变化（实读 set_difficulty 不存在）。\n" +
            "怎么读缓存键：**全部走公开 API，热路径零反射**（实读可访问性 ——\n" +
            "  Storyteller::difficulty public=True、Difficulty::get_MinThreatPointsCeiling public=True、\n" +
            "  Find::get_Storyteller public=True、Find::get_TickManager public=True、TickManager::get_TicksGame public=True）。\n" +
            "好处：每个 ...-tick 窗口内，DefaultThreatPointsNow 侧的全部重复 Clamp 下界求值\n" +
            "  （含 PushState/PopState 的随机状态栈压弹 + 一次 Rand.Value 消费）压成「4 次公开属性读取 + 2 次比较」。\n" +
            "  未命中时额外开销为 0：这 4 个读取原版方法体自己也要付。\n" +
            "R4（生效性闸）：缓存窗口 ... tick（IL 实读）> 叙事者求值节奏 ... tick\n" +
            "  （StorytellerTick IL `ldc.i4 #...` + `rem` 实读）⇒ 任一窗口内落进 2~3 次 interval 拍点；\n" +
            "  且 GlobalPointsMin 的静态调用点全集只有 2 处（DefaultThreatPointsNow IL +\n" +
            "  DebugOutputsIncidents+<>c::<MinThreatPoints>b__5_3 lambda 闭包体），\n" +
            "  而 DefaultThreatPointsNow 的静态调用点是 71 处 / 68 个方法 ⇒ 每窗口命中率 ≥75%，机制确实会触发。\n" +
            "★ fail-safe：Storyteller / difficulty / TickManager 为 null ⇒ **放行**（原版该抛的异常照抛，绝不吞）；\n" +
            "  ceiling 为 NaN ⇒ 键比较恒假 ⇒ 永不命中 ⇒ 退化成不做优化；任一异常 ⇒ Gate.Block 后放行。\n" +
            "  守卫在所有方向上都只会退化成「不优化」，绝不会退化成「返回错的下界」。\n" +
            "安全阀：宿主不是 1.7（sha256=a97a01c4…b4e751）不放行；GlobalPointsMin 出现重载 / 签名漂移 /\n" +
            "  变成实例方法、codeSize≠42、指令数≠10、方法体 opcode 序列漂移、\n" +
            "  ldc.i4 除数≠2500 或 ldc.r4 下界≠35f、RangeSeeded 的 push/pop 形状漂移、\n" +
            "  方法体内出现任一写操作码，一律 Block 不装；运行期任何异常 ⇒ 原样放行。";

        // 覆盖条目段（只写真正证明全覆盖的条目）
        public const string CoveredEntries =
            "覆盖条目：D11.1#00055（对应条目 D11.1-051）—— **全覆盖**。\n" +
            "  该条点名 6 个方法：DefaultThreatPointsNow / GlobalPointsMin / Rand::RangeSeeded(f,f,int) /\n" +
            "  Rand::PushState / Rand::PopState / Rand::Range(f,f)。\n" +
            "  实读证明这 6 条**不是 6 段独立成本，而是同一条调用链上的 6 个环节**：\n" +
            "  DefaultThreatPointsNow IL 调 GlobalPointsMin → IL 调 RangeSeeded →\n" +
            "  IL 调 PushState(Int32)（→ PushState()）/ IL 调 Range(f,f)/ IL 调 PopState()。\n" +
            "  本模块整段跳过 GlobalPointsMin 的方法体 ⇒ 这 6 个环节在缓存命中时**一次都不再执行**，\n" +
            "  且因 PopState 会原样写回 push 前的压缩态，RNG 状态与逐位一致 ⇒ 6 条点名路径全部消除。\n" +
            "  ⚠ 与 R31 的关系（开工前查 resolved-targets.tsv 发现 Verse.Rand::PushState/PopState\n" +
            "    已被 R31 认领，已逐字读过 R31.cs 确认不冲突）：R31 的挂载点是**主线程纯放行**的诊断守卫\n" +
            "    （仅在 W1 自己的 worker 作用域内抛异常，主线程 return true 原样放行），\n" +
            "    与本模块**不共享补丁靶**（本模块只挂 GlobalPointsMin）；\n" +
            "    本模块命中时只是**不再调用** PushState/PopState，而它们本就是 push/pop 成对、净效果为零。\n" +
            "  ⇒ 唯一可观测差异：R31 的 ModuleProbe 调用点计数在命中时少记 Hit/Miss，\n" +
            "    那是 Tier2 默认关闭模块的仪表读数，不是游戏行为差异。\n";

        // ── 1.7 实测指纹（字节/指令，与任何解码器的解释无关）────────────────────
        private const int GlobalPointsMinCodeSize = 42;
        private const int GlobalPointsMinInsns = 10;
        private const int RangeSeededCodeSize = 19;
        private const int RangeSeededInsns = 7;
        private const int WindowDivisor = 2500;   
        private const float LowerBound = 35f;     
        private const int MaxFloatBytes = 4;

        // 单槽缓存
        private static bool hasValue;
        private static int keyWindow = int.MinValue;
        private static float keyCeiling = float.NaN;
        private static float cachedValue = float.NaN;

        // prefix 计算的键，供 postfix 回填（同线程、同一方法调用内，不可能跨窗口漂移）
        private static bool pendValid;
        private static int pendWindow;
        private static float pendCeiling;

        private static int served, hits, misses, stores, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(203)，四槽真实分支见 Prefix（Postfix仅回填不计槽）。
        private const int Slot = 202;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.StorytellerUtility), "GlobalPointsMin", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.StorytellerUtility)) return new MethodBase[0];
            if (!t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(float)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── 补丁点：键命中 ⇒ 返回与原版逐位一致的值并跳过整段 ───────────────────
        [HarmonyPatch(typeof(RimWorld.StorytellerUtility), "GlobalPointsMin", new Type[0])]
        private static bool Prefix(ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }      // 门未开 ⇒ 一个字节都不写
            served++;
            pendValid = false;
            try
            {
                
                //   不是额外成本；原版每次调用也要付这 4 次。
                Storyteller st = Find.Storyteller;
                if (st == null) { if (meter) ModuleProbe.Miss(Slot); return true; }            
                Difficulty diff = st.difficulty;
                if (diff == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                TickManager tm = Find.TickManager;
                if (tm == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int window = tm.TicksGame / WindowDivisor;
                float ceiling = diff.MinThreatPointsCeiling;

                // NaN 时 == 恒假 ⇒ 永不命中 ⇒ 退化成不做优化（安全）
                if (hasValue && window == keyWindow && ceiling == keyCeiling)
                {
                    __result = cachedValue;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                pendWindow = window;
                pendCeiling = ceiling;
                pendValid = true;
                return true;                             // 未命中 ⇒ 原样跑原版
            }
            catch (Exception e)
            {
                faults++;
                pendValid = false;
                Gate.Block(State, "G1650.GlobalPointsMin记忆化/" + Gate.Desc(e));
                return true;                             // 绝不吞异常、绝不改变原版行为
            }
        }

        // ── 回填：把原版算出的值按 prefix 记下的键存起来 ───────────────────────
        [HarmonyPatch(typeof(RimWorld.StorytellerUtility), "GlobalPointsMin", new Type[0])]
        private static void Postfix(float __result)
        {
            if (!Gate.CanUse(State)) return;
            if (!pendValid) return;
            try
            {
                hasValue = true;
                keyWindow = pendWindow;
                keyCeiling = pendCeiling;
                cachedValue = __result;
                pendValid = false;
                stores++;
            }
            catch (Exception e)
            {
                faults++;
                hasValue = false;                        // 回填失败 ⇒ 作废缓存，退化成不做优化
                pendValid = false;
                Gate.Block(State, "G1650.GlobalPointsMin回填/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1650要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1650宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            MethodInfo gpm = AccessTools.Method(typeof(RimWorld.StorytellerUtility), "GlobalPointsMin", new Type[0]);

            
            MethodInfo[] ms = typeof(RimWorld.StorytellerUtility).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int overloads = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == "GlobalPointsMin") overloads++;
            if (overloads != 1)
                return "G1650锚点①失败：StorytellerUtility 上名为 GlobalPointsMin 的成员数=" + overloads +
                       "，要求恰好1（重载漂移 ⇒ 本模块可能漏挂或多挂）";
            if (gpm == null) return "G1650锚点①失败：GlobalPointsMin() 缺失（签名漂移）";
            if (!gpm.IsStatic)
                return "G1650锚点①失败：GlobalPointsMin 变成实例方法 ⇒ 本模块的前缀签名（无 __instance）会失效，必须 Block";
            if (gpm.ReturnType != typeof(float) || gpm.GetParameters().Length != 0)
                return "G1650锚点①失败：GlobalPointsMin 的签名/返回类型漂移";

            // 锚点②（★判据自证 A）：正对照 + 负对照。先证明计数器是活的，再信下面的计数。
            MethodInfo qmt = AccessTools.Method(typeof(RimWorld.QuestManager), "QuestManagerTick", new Type[0]);
            if (qmt == null) return "G1650锚点②失败：正对照 QuestManagerTick 缺失（探针环境不对）";
            int nPos = S062IlScan.CountCall(qmt, "get_Item", "List");
            if (nPos <= 0)
                return "G1650锚点②失败（判据空转）：连已知非零的 List::get_Item 调用数都是 " + nPos +
                       " ⇒ S062_IlScan 计数器或类型短名匹配失效，本节其余计数不可信，必须 Block";
            int nNegCall = S062IlScan.CountCall(gpm, "G1650_SYNTHETIC_CALL", "Rand");
            int nNegField = S062IlScan.CountField(gpm, "g1650_synthetic_field", "Rand");
            int nNegOp = S062IlScan.CountOp(gpm, "g1650_synthetic_opcode");
            if (nNegCall != 0 || nNegField != 0 || nNegOp != 0)
                return "G1650锚点②失败（判据空转）：负对照不为 0（call=" + nNegCall + " field=" + nNegField +
                       " op=" + nNegOp + "）⇒ 计数器会把不存在的成员也算进去，本模块其余计数一律不可信，必须 Block";

            // 锚点③：形状指纹（codeSize / 指令数，与解码器的解释无关）
            int sz = S062IlScan.CodeSize(gpm);
            if (sz != GlobalPointsMinCodeSize)
                return "G1650锚点③失败：GlobalPointsMin 的 codeSize=" + sz + "，要求 " + GlobalPointsMinCodeSize +
                       "；方法体变了必须重新取证";
            int nIns = S062IlScan.CountInstructions(gpm);
            if (nIns != GlobalPointsMinInsns)
                return "G1650锚点③失败：GlobalPointsMin 的指令数=" + nIns + "，要求 " + GlobalPointsMinInsns +
                       "（正对照 nPos=" + nPos + "）；指令流变了必须 Block";

            // 锚点④（★等价性命门）：方法体的 opcode 序列必须逐条等于 1.7 实读的 10 条。
            //   任何一条换了位置或换了被调方 ⇒ 「返回值 = (35f, ceiling, TicksGame/2500) 的纯函数」这条论据失效。
            string sig;
            string seqErr;
            if (!SequenceSignature(gpm, out sig, out seqErr))
                return "G1650锚点④失败：GlobalPointsMin 方法体不可读 " + seqErr;
            if (sig != ExpectedSequence)
                return "G1650锚点④失败：GlobalPointsMin 的 opcode 序列漂移。\n  期望=" + ExpectedSequence + "\n  实测=" + sig;

            // 锚点⑤（★等价性命门，最关键的一条）：**立即数的值**。
            //   缓存键的除数 2500 与下界 35f 是从 IL 字节**实读**来的，不是猜的。
            //   若哪天原版把 2500 改成别的数而本模块仍按 2500 分窗口 ⇒ 会返回上一个窗口的旧下界。
            //   ⇒ 这里直接读字节把两个常量钉死。
            int divisor, lowerBoundRaw;
            string immErr;
            if (!ReadImmediates(gpm, out divisor, out lowerBoundRaw, out immErr))
                return "G1650锚点⑤失败：读 GlobalPointsMin 的数值立即数失败 " + immErr;
            if (divisor != WindowDivisor)
                return "G1650锚点⑤失败：GlobalPointsMin 的 ldc.i4 除数=" + divisor + "，要求 " + WindowDivisor +
                       "；★ 缓存窗口必须与原版一致，否则命中会返回过期下界，必须 Block";
            if (lowerBoundRaw != BitConverter.ToInt32(BitConverter.GetBytes(LowerBound), 0))
                return "G1650锚点⑤失败：GlobalPointsMin 的 ldc.r4 下界位型=" + lowerBoundRaw +
                       "，要求 " + LowerBound + "f 的位型；★ 下界常量变了，必须 Block";

            // 锚点⑥（★等价性命门 C）：RangeSeeded 必须仍是「PushState → Range → PopState」。
            //   PopState 把 push 前的压缩态写回，是「跳过整条链不改变 RNG 状态」这条论据的唯一支点。
            MethodInfo rs = AccessTools.Method(typeof(Rand), "RangeSeeded", new Type[] { typeof(float), typeof(float), typeof(int) });
            if (rs == null) return "G1650锚点⑥失败：Rand::RangeSeeded(Single,Single,Int32) 缺失（重载漂移）";
            if (S062IlScan.CodeSize(rs) != RangeSeededCodeSize)
                return "G1650锚点⑥失败：RangeSeeded(f,f,i) 的 codeSize=" + S062IlScan.CodeSize(rs) + "，要求 " + RangeSeededCodeSize;
            if (S062IlScan.CountInstructions(rs) != RangeSeededInsns)
                return "G1650锚点⑥失败：RangeSeeded(f,f,i) 的指令数=" + S062IlScan.CountInstructions(rs) + "，要求 " + RangeSeededInsns;
            int nPush = S062IlScan.CountCall(rs, "PushState", "Rand");
            int nPop = S062IlScan.CountCall(rs, "PopState", "Rand");
            int nRng = S062IlScan.CountCall(rs, "Range", "Rand");
            if (nPush != 1 || nPop != 1 || nRng != 1)
                return "G1650锚点⑥失败：RangeSeeded 体内 PushState=" + nPush + " / PopState=" + nPop +
                       " / Range=" + nRng + "，要求各 1（正对照 nPos=" + nPos + "）；" +
                       "★ push/pop 配对形状变了 ⇒ 跳过整条链可能改变 RNG 状态，必须 Block";
            MethodInfo pop = AccessTools.Method(typeof(Rand), "PopState", new Type[0]);
            if (pop == null) return "G1650锚点⑥失败：Rand::PopState() 缺失";
            if (S062IlScan.CountCall(pop, "set_StateCompressed", "Rand") != 1)
                return "G1650锚点⑥失败：Rand::PopState 体内 set_StateCompressed 调用数=" +
                       S062IlScan.CountCall(pop, "set_StateCompressed", "Rand") + "，要求1；" +
                       "★ 它不再写回原压缩态 ⇒ 等价性论据失效，必须 Block";

            
            
            List<S062IlScan.Ins> gIns;
            string gErr;
            if (!S062IlScan.TryDecode(gpm, out gIns, out gErr))
                return "G1650锚点⑦失败：GlobalPointsMin 方法体解码失败 " + gErr;
            for (int i = 0; i < gIns.Count; i++)
            {
                string op = gIns[i].Op.Name;
                if (op.StartsWith("stfld", StringComparison.Ordinal) ||
                    op.StartsWith("stsfld", StringComparison.Ordinal) ||
                    op.StartsWith("stobj", StringComparison.Ordinal) ||
                    op.StartsWith("stind", StringComparison.Ordinal) ||
                    op.StartsWith("stelem", StringComparison.Ordinal) ||
                    op == "initobj" || op == "cpobj")
                    return "G1650锚点⑦失败：GlobalPointsMin 体内出现写操作码 " + op +
                           " ⇒ 它不再是「纯计算 + Rand 的 push/pop」，跳过它可能丢失状态变更，必须 Block";
            }

            // 锚点⑧：归属、长度与合成成员负对照
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1650锚点⑧失败：本模块 Targets() 返回 " + tg.Length + " 个方法，要求恰好1";
            if (tg[0].DeclaringType != typeof(RimWorld.StorytellerUtility))
                return "G1650锚点⑧失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.StorytellerUtility";
            if (AccessTools.Method(typeof(RimWorld.StorytellerUtility), "GlobalPointsMin_SYNTHETIC", new Type[0]) != null)
                return "G1650锚点⑧失败：合成成员查找被匹配上了（探针失效，判据不可信）";

            return null;
        }

        // 1.7 实读的 opcode 序列（锚点④的期望值）
        private const string ExpectedSequence =
            "ldc.r4;call:Find.get_Storyteller;ldfld:Storyteller.difficulty;" +
            "callvirt:Difficulty.get_MinThreatPointsCeiling;call:Find.get_TickManager;" +
            "callvirt:TickManager.get_TicksGame;ldc.i4;div;call:Rand.RangeSeeded;ret";

        // 把方法体压成一条可比对的 opcode+被调方序列
        private static bool SequenceSignature(MethodBase mb, out string sig, out string err)
        {
            sig = null; err = null;
            List<S062IlScan.Ins> ins;
            if (!S062IlScan.TryDecode(mb, out ins, out err)) return false;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ins.Count; i++)
            {
                if (i > 0) sb.Append(';');
                sb.Append(ins[i].Op.Name);
                MethodBase g = ins[i].Operand as MethodBase;
                if (g != null) sb.Append(':').Append(g.DeclaringType.Name).Append('.').Append(g.Name);
                else
                {
                    FieldInfo f = ins[i].Operand as FieldInfo;
                    if (f != null) sb.Append(':').Append(f.DeclaringType.Name).Append('.').Append(f.Name);
                }
            }
            sig = sb.ToString();
            return true;
        }

        
        
        private static bool ReadImmediates(MethodBase mb, out int divisor, out int lowerBoundRaw, out string err)
        {
            divisor = 0; lowerBoundRaw = 0; err = null;
            byte[] il;
            try
            {
                MethodBody body = mb.GetMethodBody();
                if (body == null) { err = "no-body"; return false; }
                il = body.GetILAsByteArray();
            }
            catch (Exception e) { err = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { err = "il-empty"; return false; }

            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(mb, out ins, out derr)) { err = derr; return false; }

            int nI4 = 0, nR4 = 0, i4Off = -1, r4Off = -1;
            for (int i = 0; i < ins.Count; i++)
            {
                string op = ins[i].Op.Name;
                if (op == "ldc.i4") { nI4++; i4Off = ins[i].Offset; }
                else if (op == "ldc.r4") { nR4++; r4Off = ins[i].Offset; }
            }
            if (nI4 != 1) { err = "ldc.i4 条数=" + nI4 + "，要求1（除数必须唯一可定位）"; return false; }
            if (nR4 != 1) { err = "ldc.r4 条数=" + nR4 + "，要求1（下界必须唯一可定位）"; return false; }
            if (i4Off < 0 || i4Off + 1 + MaxFloatBytes > il.Length) { err = "ldc.i4 越界"; return false; }
            if (r4Off < 0 || r4Off + 1 + MaxFloatBytes > il.Length) { err = "ldc.r4 越界"; return false; }

            divisor = BitConverter.ToInt32(il, i4Off + 1);
            lowerBoundRaw = BitConverter.ToInt32(il, r4Off + 1);
            return true;
        }

        public static void Clear()
        {
            hasValue = false;
            keyWindow = int.MinValue;
            keyCeiling = float.NaN;
            cachedValue = float.NaN;
            pendValid = false;
            pendWindow = 0;
            pendCeiling = 0f;
            served = hits = misses = stores = faults = 0;
        }

        public static string Report()
        {
            return "G1650 受理=" + served + "｜命中=" + hits + "｜未命中=" + misses + "｜回填=" + stores + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1650 StorytellerUtility.GlobalPointsMin 记忆化｜已接管=" + served + "｜命中=" + hits +
                   "｜未命中=" + misses + "｜回填=" + stores + "｜判据故障=" + faults;
        }
    }
}
