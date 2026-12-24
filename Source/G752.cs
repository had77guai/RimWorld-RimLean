using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Xml;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //   三个调用点在**只有 `DeepProfiler.enabled` 守卫（默认恒 true）**的情况下，
    //   于 `DeepProfiler::Start(String)` 之前**无条件**构造段名：
    //     ① RimWorld.QuestGen.QuestNode::Run()            → this.ToString()            （每次新建字符串）
    //     ② Verse.PatchOperation::Apply(XmlDocument)       → GetType().FullName + " Worker"（2 次分配）
    //     ③ Verse.DirectXmlToObjectNew::DefFromNodeNew(..) → $"ParseValueAndReturnDef (for {type})"
    //                                                      （DefaultInterpolatedStringHandler 2 次分配）
    //   真正拦住工作的 `Prefs.LogVerbose`（默认 false）在 `DeepProfiler::Start` **方法体内**，
    //   而 C# 实参先求值后调用 ⇒ 默认配置下这些分配 100% 白付，产出标签直接被丢弃。
    //
    // ── 1.7 IL 实证（自建解码探针；三项自校验通过）──
    //   游戏根 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15,468,032 B（与基线逐字一致）
    
    
    //
    //   ★ 全库「DeepProfiler::Start(String)」调用点普查（两程序集，分母 92,291 个方法）：
    
    //       **19 处实参为计算式**；**带 enabled 守卫的仅 7 处**，其中实参为计算式的**仅 2 处**，
    //       **带 LogVerbose 守卫的 0 处**。⇒ 本模块攻的正是「守卫选错层」的那一批。
    //
    //   ① Verse.PatchOperation::Apply(XmlDocument) = 109 字节 / 46 条指令
    
    
    
    
    
    
    
    
    //
    //   ② RimWorld.QuestGen.QuestNode::Run() = 130 字节 / 54 条指令
    
    
    
    
    
    //
    //   ③ Verse.DirectXmlToObjectNew::DefFromNodeNew(XmlNode,LoadableXmlAsset) = 139 条指令
    //        （⚠ 1.7 命名漂移：早期文档写的 `Verse.DirectXmlToObject` 在 1.7 已是 `Verse.DirectXmlToObjectNew`；
    //          按「搜真名重新核成本」的要求，成本结构原样成立，未据此关闭本条）
    
    
    
    
    
    
    
    
    
    //
    // ── 为什么非要 transpiler（合同约定的前三项都做不到）──
    //   ① postfix 观测：分配发生在**原方法体内部、调用之前**，postfix 跑在原体之后，够不着。
    //   ② 精确锚点：锚点解决「挂哪个方法」，不解决「方法体内那次分配」——不改写体就消不掉。
    //   ③ 既有第三方兼容挂载面：已逐项核对挂载清单，
    //      DeepProfiler / QuestNode / PatchOperation / DirectXmlToObject / LongEventHandler /
    //      ProfilerBlock **全部 0 命中** ⇒ 三个目标均不在其挂载面。
    //   ⇒ 只剩 ④ transpiler，且按要求强制带「锚点找不到 → 原样放行」安全降级。
    //
    // ── 为什么是「重定向到托管 helper」而不是「原地插分支」──
    
    //   因此块可以整体替换而不需要搬运任何 Label；替换件是「原样的接收者压栈 + 一次 helper 调用」，
    //   栈效应与原块完全一致：
    
    
    
    //   helper 内部先查 enabled && LogVerbose，为假直接 return null ⇒ IL 流里不造任何分支。
    //
    // ── MakeTag* 与原实参求值**逐条等价**的论证 ──
    
    
    //   · 门为假：原实参照样算完再传给 Start，Start 第一件事就是 return，字符串**从未被读取**
    //     ⇒ 传 null 与传真串在 Start 内部**完全不可区分** ⇒ 行为按位相同。
    //   · 门为真：helper 走与原表达式**逐字相同**的拼接，标签串照常出现在 profiler 里。
    //   Start/End 配对未被触碰（三处 End 均在原样的 IL 流里）⇒ 嵌套栈不会失衡。
    //
    // 路径核查：命中的就是「任务节点执行 / XML patch 应用 / 每 def 解析」这三条路径。
    
    //   DeepProfiler::Start 的门）。本模块逐条判定并全部消除，见审查记录「覆盖表」。
    //   注：`Verse.DeepProfiler::Start` 本身**故意不改**——它是门所在处，改它等于改门的语义，
    //   而本缺陷的成本在**调用点的实参求值**，不在门内。
    // 安全阀（fail-closed，完整写入 ContractDescription）：
    //   任一目标解析失败 / Decode 失败 / 锚点命中数 ≠ 1 / 块形状与 1.7 不符 / 负对照失效 /
    //   Gate 不可用 ⇒ 一律 `return body`（**原样放行 = NOP 放行**）并 Gate.Block。
    // 生效性检查：本机制**不含**任何时间窗/节奏门/计数门（无帧预算、无 tick 间隔、
    
    //   本模块不读也不改任何节奏常量 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」。
    [LeanModule("G752", "DeepProfiler 调用点段名的 enabled-only 守卫下开关前求值消除", 2, HostGen.V17), HarmonyPatch]
    public static class G752
    {
        public static ModuleState State;
        public const string ContractId = "G752.D13.7.deepprofiler-tag-preeval.v1";

        public const string ContractDescription =
            "⚠ 覆盖条目（机制缺口订正）：**** 与 ****。\n" +
            "   是  的**超集**（6 条点名路径 = G432 侧的 3 条 LongEventHandler 路径\n" +
            "  + 本模块这 3 条 Apply/Run/Start）。记录中该条记在承载模块 G432 名下，\n" +
            "  但**本模块直挂的 3 条正是该条点名面里此前没人覆盖的那一半** ⇒ 跨模块共同承载。\n" +
            "  ⚠ 此前本模块的合同只声明 、从未提及 ，\n" +
            "    而覆盖条目的记录只列 G432、也没列本模块 ⇒ **模块自述与记录互相脱节**。\n" +
            "    实测出这一点后已两侧对齐：记录中的模块列改为 `G432,G752`，本段补此声明。\n" +
            "\n" +
            "消除的成本如下：\n" +
            "三个 DeepProfiler::Start(String) 调用点在**只有 DeepProfiler.enabled 守卫（默认恒 true）**\n" +
            "的情况下于调用之前无条件构造段名，而真正拦住工作的 Prefs.LogVerbose（默认 false）在\n" +
            "Start 方法体内 ⇒ C# 实参先求值后调用 ⇒ 默认配置下这些堆分配 100% 白付\n" +
            "  ① RimWorld.QuestGen.QuestNode::Run              → this.ToString\n" +
            "  ② Verse.PatchOperation::Apply(XmlDocument)         → GetType.FullName + \" Worker\"\n" +
            "  ③ Verse.DirectXmlToObjectNew::DefFromNodeNew(..)   → $\"ParseValueAndReturnDef (for {t})\"\n" +
            "  1.7 IL 实证（Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15,...,... B）\n" +
            "  ① 46 条指令，待消除块为 5 条指令（2 次分配）\n" +
            "  ② 54 条指令，待消除块为 2 条指令（1 次分配）\n" +
            "  ③ 待消除块为 15 条指令（2 次分配）\n" +
            "  三块内部均无任何分支目标 ⇒ 可整体替换且无需搬运 Label。\n" +
            "全库普查（两程序集，分母 92,291 个方法）：Start 调用点 152 处，计算式实参 19 处，\n" +
            "  带 enabled 守卫者 7 处（其中计算式仅 2 处），**带 LogVerbose 守卫者 0 处**。\n" +
            "机制：transpiler 把每块替换成「原样压栈接收者 + 一次托管 helper 调用」；helper 先查\n" +
            "  enabled && LogVerbose，为假 return null，为真走与原表达式逐字相同的拼接。\n" +
            "  栈效应逐条与原块一致（进 1 出 1）；IL 流里不造任何分支。\n" +
            "等价性：Start 的门在方法体内，门为假时字符串从未被读取 ⇒ 传 null 与传真串不可区分。\n" +
            "为什么只能 transpiler：postfix 跑在原体之后够不着体内分配；精确锚点只解决挂哪个方法；\n" +
            "  已核对第三方兼容挂载清单，六个相关标识全部 0 命中。\n" +
            "安全阀（fail-closed）：任一目标解析失败 / Decode 失败 / 锚点命中数 ≠ 1 / 块形状不符 /\n" +
            "  负对照失效 / Gate 不可用 ⇒ 一律原样 return body（NOP 放行）并 Gate.Block。\n" +
            "本机制不含任何时间窗/节奏门/计数门，故不存在「窗口 < 节奏 ⇒ 静默空转」。\n" +
            "Start/End 配对未被触碰，profiler 嵌套栈不会失衡。";

        // ── 计数器 ──
        private static int anchored, redirected, skipped, faults;
        // ★ RimLean 探针：Slot=manifest行号(136)，打点见 MakeTag1/2/3 运行时 helper（Probe.S2SlotsReady 门控；Fallback 不适用）。
        private const int Slot = 135;

        public static MethodBase TPatchApply, TQuestRun, TDefFromNode;
        public static MethodInfo MTag1, MTag2, MTag3;

        // ── 待消除块长度（1.7 实测）──
        private const int BlockPatchApply = 5;
        private const int BlockQuestRun = 2;
        private const int BlockDefFromNode = 15;
        
        private const int DefFromNodeRecvIdx = 8;

        // ── 1.7 实测指令数（Validate 锚点之一，负向测试就打在它身上）──
        private const int PatchApplyInstrs = 46;
        private const int QuestRunInstrs = 54;
        private const int DefFromNodeInstrs = 139;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets()：逐字挂载点，任一解析失败即返回空数组 ⇒ 模块不装 ──
        public static MethodBase[] Targets()
        {
            List<MethodBase> t = new List<MethodBase>();

            MethodBase a = AccessTools.Method(typeof(PatchOperation), "Apply", new Type[] { typeof(XmlDocument) });
            if (a == null) return new MethodBase[0];
            t.Add(a);

            Type qn = FindType("RimWorld.QuestGen.QuestNode");
            MethodBase b = (qn == null) ? null : AccessTools.Method(qn, "Run", new Type[0]);
            if (b == null) return new MethodBase[0];
            t.Add(b);

            // ⚠ 1.7 命名漂移：早期文档写的 Verse.DirectXmlToObject 在 1.7 已是 Verse.DirectXmlToObjectNew
            Type dxn = FindType("Verse.DirectXmlToObjectNew");
            Type lax = FindType("Verse.LoadableXmlAsset");
            MethodBase c = (dxn == null || lax == null)
                ? null : AccessTools.Method(dxn, "DefFromNodeNew", new Type[] { typeof(XmlNode), lax });
            if (c == null) return new MethodBase[0];
            t.Add(c);

            TPatchApply = a; TQuestRun = b; TDefFromNode = c;
            return t.ToArray();
        }

        /// <summary>
        /// 按全名跨程序集找类型。⚠ 本工程的 Harmony 版本没有 AccessTools.Type，
        /// 且「名字解析不到」绝不等于「类型不存在」——找不到时返回 null 让 Targets() 整体不装，
        /// 由 Validate() 报出真实原因，而不是静默放过。
        /// </summary>
        private static Type FindType(string fullName)
        {
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type ty;
                try { ty = asm.GetType(fullName, false); }
                catch (Exception e) { Probe.ReportException(Slot, "G752", e); continue; }
                if (ty != null) return ty;
            }
            return null;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 托管侧 helper：把「门」搬进托管，IL 流里不造分支 ──
        /// <summary>等价替代 QuestNode.Run 里的 <c>this.ToString()</c>。</summary>
        public static string MakeTag1(object node)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                
                if (!DeepProfiler.enabled) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (!Prefs.LogVerbose) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (node == null) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (meter) ModuleProbe.Hit(Slot); return node.ToString();
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G752.MakeTag1/" + Gate.Desc(e));
                return null;
            }
        }

        /// <summary>等价替代 PatchOperation.Apply 里的 <c>GetType().FullName + " Worker"</c>。</summary>
        public static string MakeTag2(object patchOp)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!DeepProfiler.enabled) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (!Prefs.LogVerbose) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (patchOp == null) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (meter) ModuleProbe.Hit(Slot); return patchOp.GetType().FullName + " Worker";
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G752.MakeTag2/" + Gate.Desc(e));
                return null;
            }
        }

        /// <summary>
        /// 等价替代 DefFromNodeNew 里的
        /// <c>$"ParseValueAndReturnDef (for {type})"</c>。
        /// ⚠ 原式是 DefaultInterpolatedStringHandler 的 AppendLiteral/AppendFormatted/ToStringAndClear，
        ///   对 null 实参追加的是空串而**不是 "null"**，故此处照此语义复刻。
        /// </summary>
        public static string MakeTag3(Type type)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!DeepProfiler.enabled) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (!Prefs.LogVerbose) { skipped++; if (meter) ModuleProbe.Miss(Slot); return null; }
                if (meter) ModuleProbe.Hit(Slot); return "ParseValueAndReturnDef (for " + (type == null ? "" : type.ToString()) + ")";
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G752.MakeTag3/" + Gate.Desc(e));
                return null;
            }
        }

        // ── Validate()：锚点断言 + 自带负对照 ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G752要求合同策略v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G752宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MTag1 = AccessTools.Method(typeof(G752), "MakeTag1", new Type[] { typeof(object) }) as MethodInfo;
            MTag2 = AccessTools.Method(typeof(G752), "MakeTag2", new Type[] { typeof(object) }) as MethodInfo;
            MTag3 = AccessTools.Method(typeof(G752), "MakeTag3", new Type[] { typeof(Type) }) as MethodInfo;
            if (MTag1 == null) return "G752托管侧 helper G752.MakeTag1(Object) 解析失败，无替代目标";
            if (MTag2 == null) return "G752托管侧 helper G752.MakeTag2(Object) 解析失败，无替代目标";
            if (MTag3 == null) return "G752托管侧 helper G752.MakeTag3(Type) 解析失败，无替代目标";

            MethodBase[] ts = Targets();
            if (ts.Length != 3) return "G752目标解析数=" + ts.Length + "，要求3（任一缺失即不装）";

            MethodInfo dpStart = AccessTools.Method(typeof(DeepProfiler), "Start", new Type[] { typeof(string) }) as MethodInfo;
            if (dpStart == null) return "G752无法解析 Verse.DeepProfiler::Start(String)";

            MethodBase mPatch = ts[0], mQuest = ts[1], mDef = ts[2];
            TPatchApply = mPatch; TQuestRun = mQuest; TDefFromNode = mDef;

            List<Ins> bPatch, bQuest, bDef; string why;

            // ── 目标 ① Verse.PatchOperation::Apply ──
            if (!TryDecode(mPatch, out bPatch, out why)) return "G752原 PatchOperation::Apply IL 解码失败：" + why;
            if (bPatch.Count != PatchApplyInstrs)
                return "G752原 PatchOperation::Apply 指令数=" + bPatch.Count + "，要求" + PatchApplyInstrs +
                       "（1.7 实测 46 条；说明本版本漂移，模块自校验不通过）";
            int cPatch = CountCall(bPatch, dpStart);
            int iPatch = IndexOfCall(bPatch, dpStart);
            if (cPatch != 1 || iPatch < 0)
                return "G752锚点：PatchOperation::Apply 里 DeepProfiler::Start 命中数=" + cPatch + "，要求1";
            int pStart = iPatch - BlockPatchApply;
            if (pStart < 0) return "G752锚点：PatchOperation::Apply 的 Start 之前不足 " + BlockPatchApply + " 条指令";
            if (!(bPatch[pStart].opcode == OpCodes.Ldarg_0))
                return "G752锚点：PatchOperation::Apply 待消除块首不是 ldarg.0（实测 " + bPatch[pStart].opcode.Name + "）";
            if (!IsCallNamed(bPatch, iPatch - 1, "Concat", "System.String", 2))
                return "G752锚点：PatchOperation::Apply 块尾不是 String::Concat(String,String)";
            
            if (!IsCallNamed(bPatch, iPatch - 3, "get_FullName", "System.Type", 0))
                return "G752锚点：PatchOperation::Apply 块内缺 Type::get_FullName()";
            if (!IsCallNamed(bPatch, iPatch - 4, "GetType", "System.Object", 0))
                return "G752锚点：PatchOperation::Apply 块内缺 Object::GetType()，该块不是反射名构造";

            // ── 目标 ② RimWorld.QuestGen.QuestNode::Run ──
            if (!TryDecode(mQuest, out bQuest, out why)) return "G752原 QuestNode::Run IL 解码失败：" + why;
            if (bQuest.Count != QuestRunInstrs)
                return "G752原 QuestNode::Run 指令数=" + bQuest.Count + "，要求" + QuestRunInstrs +
                       "（1.7 实测 54 条；说明本版本漂移，模块自校验不通过）";
            int cQuest = CountCall(bQuest, dpStart);
            int iQuest = IndexOfCall(bQuest, dpStart);
            if (cQuest != 1 || iQuest < 0)
                return "G752锚点：QuestNode::Run 里 DeepProfiler::Start 命中数=" + cQuest + "，要求1";
            int qStart = iQuest - BlockQuestRun;
            if (qStart < 0) return "G752锚点：QuestNode::Run 的 Start 之前不足 " + BlockQuestRun + " 条指令";
            if (!(bQuest[qStart].opcode == OpCodes.Ldarg_0))
                return "G752锚点：QuestNode::Run 待消除块首不是 ldarg.0";
            if (!(bQuest[iQuest - 1].opcode == OpCodes.Callvirt &&
                  (bQuest[iQuest - 1].operand as MethodInfo) == AccessTools.Method(typeof(object), "ToString", new Type[0])))
                return "G752锚点：QuestNode::Run 块尾不是 callvirt Object::ToString()";

            // ── 目标 ③ Verse.DirectXmlToObjectNew::DefFromNodeNew ──
            if (!TryDecode(mDef, out bDef, out why)) return "G752原 DefFromNodeNew IL 解码失败：" + why;
            if (bDef.Count != DefFromNodeInstrs)
                return "G752原 DefFromNodeNew 指令数=" + bDef.Count + "，要求" + DefFromNodeInstrs +
                       "（1.7 实测 139 条；说明本版本漂移，模块自校验不通过）";
            int cDef = CountCall(bDef, dpStart);
            int iDef = IndexOfCall(bDef, dpStart);
            if (cDef != 1 || iDef < 0)
                return "G752锚点：DefFromNodeNew 里 DeepProfiler::Start 命中数=" + cDef + "，要求1";
            int dStart = iDef - BlockDefFromNode;
            if (dStart < 0) return "G752锚点：DefFromNodeNew 的 Start 之前不足 " + BlockDefFromNode + " 条指令";
            if (!IsCallNamed(bDef, iDef - 1, "ToStringAndClear", null, 0))
                return "G752锚点：DefFromNodeNew 块尾不是 DefaultInterpolatedStringHandler::ToStringAndClear()";
            
            Ins recvDef = bDef[dStart + DefFromNodeRecvIdx];
            if (recvDef.opcode != OpCodes.Ldloc_3 && !(recvDef.opcode == OpCodes.Ldloc && (int)recvDef.operand == 3))
                return "G752锚点：DefFromNodeNew 块内接收者不是 ldloc.3（实测 " + recvDef.opcode.Name + "）";
            int nAppendLit = 0, nAppendFmt = 0;
            for (int k = dStart; k < iDef; k++)
            {
                if (IsCallNamed(bDef, k, "AppendLiteral", null, 1)) nAppendLit++;
                if (IsCallNamed(bDef, k, "AppendFormatted", null, 1)) nAppendFmt++;
            }
            if (nAppendLit != 2 || nAppendFmt != 1)
                return "G752锚点：DefFromNodeNew 块内 AppendLiteral=" + nAppendLit + "（要求2）、AppendFormatted=" +
                       nAppendFmt + "（要求1），块形状与 1.7 不符";

            // ── ★自带负对照：判据必须按目标区分开，不是「见 Start 就算」──
            
            //   两者在同一程序集内必须**互不命中**，否则判据已退化成「见调用就算」。
            int qConcat2 = CountConcat2(bQuest);
            if (qConcat2 != 0)
                return "G752负对照失效：QuestNode::Run 里 String::Concat(String,String) 命中数=" + qConcat2 +
                       "，要求0；说明 ① 的判据会串到 ②，模块自校验不通过";
            int qGetFullName = CountByName(bQuest, "get_FullName");
            if (qGetFullName != 0)
                return "G752负对照失效：QuestNode::Run 里 Type::get_FullName 命中数=" + qGetFullName + "，要求0";
            int pToStringVirt = CountCallvirt(bPatch, AccessTools.Method(typeof(object), "ToString", new Type[0]));
            if (pToStringVirt != 0)
                return "G752负对照失效：PatchOperation::Apply 里 callvirt Object::ToString 命中数=" + pToStringVirt +
                       "，要求0；说明 ② 的判据会串到 ①，模块自校验不通过";
            int pTsc = CountByName(bPatch, "ToStringAndClear");
            if (pTsc != 0)
                return "G752负对照失效：PatchOperation::Apply 里 ToStringAndClear 命中数=" + pTsc + "，要求0";

            return null;
        }

        // ── Transpiler ──
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                                                             MethodBase __originalMethod)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (MTag1 == null || MTag2 == null || MTag3 == null) return body;
            if (State != null && State.Blocked) return body;             // 运行时降级门（不可用 ⇒ 原样放行）
            if (__originalMethod == null) return body;

            List<CodeInstruction> old = null;
            CodeInstruction recv = null;
            MethodInfo helper = null;
            int at = -1;                       

            if (Equals(__originalMethod, TPatchApply))
            {
                int i = FindStart(body);
                if (i < 0) return body;
                at = i - BlockPatchApply;
                if (at < 0) return body;
                if (!(body[at].opcode == OpCodes.Ldarg_0)) return body;
                if (!IsCallNamed(body, i - 1, "Concat", "System.String", 2)) return body;
                old = body.GetRange(at, BlockPatchApply);
                recv = old[0]; helper = MTag2;
            }
            else if (Equals(__originalMethod, TQuestRun))
            {
                int i = FindStart(body);
                if (i < 0) return body;
                at = i - BlockQuestRun;
                if (at < 0) return body;
                if (!(body[at].opcode == OpCodes.Ldarg_0)) return body;
                MethodInfo objToString = AccessTools.Method(typeof(object), "ToString", new Type[0]) as MethodInfo;
                if (objToString == null) return body;
                if (!(body[i - 1].opcode == OpCodes.Callvirt && (MethodInfo)body[i - 1].operand == objToString)) return body;
                old = body.GetRange(at, BlockQuestRun);
                recv = old[0]; helper = MTag1;
            }
            else if (Equals(__originalMethod, TDefFromNode))
            {
                int i = FindStart(body);
                if (i < 0) return body;
                at = i - BlockDefFromNode;
                if (at < 0) return body;
                if (!IsCallNamed(body, i - 1, "ToStringAndClear", null, 0)) return body;
                CodeInstruction r = body[at + DefFromNodeRecvIdx];
                if (r.opcode != OpCodes.Ldloc_3 && !(r.opcode == OpCodes.Ldloc && (int)r.operand == 3)) return body;
                old = body.GetRange(at, BlockDefFromNode);
                recv = old[DefFromNodeRecvIdx]; helper = MTag3;
            }
            else return body;

            anchored++;

            // 异常块边界锚点：被删除/替换区间内若指令挂有 try/catch 块结构，放弃改写（避免破坏异常结构）
            for (int k = 0; k < old.Count; k++)
                if (old[k].blocks != null && old[k].blocks.Count > 0) { faults++; return body; }

            CodeInstruction c0 = new CodeInstruction(recv); c0.labels.Clear();
            CodeInstruction call = new CodeInstruction(OpCodes.Call, helper); call.labels.Clear();
            List<CodeInstruction> rep = new List<CodeInstruction> { c0, call };

            // 三块的实测 IL 内部都没有分支目标；仍按 G432 的纪律搬运可能存在的 Label，
            // 保证「万一某个 1.7 补丁版本把标签打进来」也不会产出悬空标签。
            List<Label> moved = new List<Label>();
            for (int k = 0; k < old.Count; k++)
                if (old[k].labels != null && old[k].labels.Count > 0) { moved.AddRange(old[k].labels); old[k].labels.Clear(); }
            foreach (Label l in moved) rep[0].labels.Add(l);

            body.RemoveRange(at, old.Count);
            body.InsertRange(at, rep);

            redirected++;
            State.Hits++;
            return body;
        }

        private static int FindStart(List<CodeInstruction> body)
        {
            MethodInfo dpStart = AccessTools.Method(typeof(DeepProfiler), "Start", new Type[] { typeof(string) }) as MethodInfo;
            if (dpStart == null) return -1;
            int n = 0, hit = -1;
            for (int i = 0; i < body.Count; i++)
                if (IL.Calls(body[i], dpStart)) { n++; hit = i; }
            return n == 1 ? hit : -1;      // 命中数必须恰为 1
        }

        public static void Clear() { anchored = redirected = skipped = faults = 0; }

        public static string Report()
        {
            return "G752 锚点命中=" + anchored + "｜改写=" + redirected + "｜门跳过=" + skipped + "｜异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G752 锚点命中=" + anchored + " 改写=" + redirected + " 门跳过=" + skipped + " 异常=" + faults;
        }

        // ── 工具 ──
        private static bool IsCallNamed(List<Ins> body, int i, string name, string declTypePrefix, int argc)
        {
            if (i < 0 || i >= body.Count) return false;
            return IsCallNamedAt(body[i], name, declTypePrefix, argc);
        }

        private static bool IsCallNamed(List<CodeInstruction> body, int i, string name, string declTypePrefix, int argc)
        {
            if (i < 0 || i >= body.Count) return false;
            CodeInstruction c = body[i];
            if (!(c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt)) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null || mi.Name != name) return false;
            if (declTypePrefix != null)
            {
                string tn = mi.DeclaringType == null ? "" : mi.DeclaringType.FullName;
                if (tn == null || !tn.StartsWith(declTypePrefix)) return false;
            }
            return mi.GetParameters().Length == argc;
        }

        private static bool IsCallNamedAt(Ins ins, string name, string declTypePrefix, int argc)
        {
            MethodInfo mi = ins.operand as MethodInfo;
            if (mi == null || mi.Name != name) return false;
            if (declTypePrefix != null)
            {
                string tn = mi.DeclaringType == null ? "" : mi.DeclaringType.FullName;
                if (tn == null || !tn.StartsWith(declTypePrefix)) return false;
            }
            return mi.GetParameters().Length == argc;
        }

        
        //    硬转抛 InvalidCastException。本模块首版栽在这里，由真实程序集验证抓出。
        private static int IndexOfCall(List<Ins> body, MethodInfo want)
        {
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Call && body[i].opcode != OpCodes.Callvirt) continue;
                if ((body[i].operand as MethodInfo) == want) return i;
            }
            return -1;
        }

        private static int CountCall(List<Ins> body, MethodInfo want)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Call && body[i].opcode != OpCodes.Callvirt) continue;
                if ((body[i].operand as MethodInfo) == want) n++;
            }
            return n;
        }

        private static int CountCallvirt(List<Ins> body, MethodInfo want)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Callvirt && (body[i].operand as MethodInfo) == want) n++;
            return n;
        }

        private static int CountConcat2(List<Ins> body)
        {
            MethodInfo c2 = AccessTools.Method(typeof(string), "Concat", new Type[] { typeof(string), typeof(string) }) as MethodInfo;
            if (c2 == null) return -1;
            return CountCall(body, c2);
        }

        private static int CountByName(List<Ins> body, string name)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodInfo mi = body[i].operand as MethodInfo;
                if (mi != null && mi.Name == name) n++;
            }
            return n;
        }

        
        
        
        
        internal sealed class Ins
        {
            public OpCode opcode;
            public object operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            return d;
        }

        private static int OperandBytes(OpCode oc, byte[] il, int opnd)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI: return 4;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineR: return 8;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField: return 4;
                case OperandType.InlineMethod: return 4;
                case OperandType.InlineSig: return 4;
                case OperandType.InlineString: return 4;
                case OperandType.InlineTok: return 4;
                case OperandType.InlineType: return 4;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, opnd);
                default: throw new InvalidOperationException("MISSING-OPERAND-TYPE " + oc.OperandType);
            }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G752", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G752", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key; int opnd;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码被截断 @" + start; return false; }
                    key = (short)(((ushort)0xFE00 | (ushort)il[i + 1]) & 0xFFFF);
                    opnd = start + 2;
                }
                else { key = (short)(((ushort)il[i]) & 0xFFFF); opnd = start + 1; }

                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[start].ToString("X2") + "@" + start; return false; }

                int olen;
                try { olen = OperandBytes(oc, il, opnd); }
                catch (Exception e) { err = e.Message + "@" + start; return false; }
                int len = (oc.Size == 2 ? 2 : 1) + olen;
                if (len <= 0 || start + len > il.Length) { err = "指令越界 @" + start; return false; }

                Ins ci = new Ins();
                ci.opcode = oc;
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                        case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                        case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                        case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                        case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                        case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                        case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(il, opnd); break;
                        case OperandType.InlineR: ci.operand = BitConverter.ToDouble(il, opnd); break;
                        case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(il, opnd); break;
                        case OperandType.InlineString: ci.operand = mod.ResolveString(BitConverter.ToInt32(il, opnd)); break;
                        case OperandType.InlineSig: ci.operand = mod.ResolveSignature(BitConverter.ToInt32(il, opnd)); break;
                        case OperandType.InlineMethod: ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineField: ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineType: ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineTok: ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, ma); break;
                    }
                }
                catch (Exception e) { err = "操作数解析失败 @" + start + ":" + e.GetType().Name; return false; }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }
    }
}
