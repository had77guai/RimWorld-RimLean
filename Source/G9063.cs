// ============================================================================
// G9063 · 寻路任务回收去掉重复的取消判定（高风险的 IL 转译改写）


//   频率/簇   : WARM_TICK / VC-RH-PATHFINDER_DIAG_AND_JOB_SCAN

//

//   宿主：Verse.PathFinder::FinalizeRecyclePathJobData() 实例 private void / 0 形参


//   PathRequest::Resolve ×2、PathFinder::EmitPath ×1、Log::WarningOnce ×1、
//   HashCode::Combine<PathRequest,int> ×1（MethodSpec）、DefaultInterpolatedStringHandler::.ctor ×1 等。

//      RecipeDef 显示类方法同为 281/86），故 Validate 必须叠加调用多重集——
//      这正是本模块 Validate 多重集断言存在的原因（为什么这样加窄）。
//
// ── 本模块只做一件事（范围有意收窄）─────────────────────────────────────────


//   证据链：到达该块的两个入边分别携带 Cancelled=true（第一处判定为真）与



//   为 false 的入边保留原标签、块体改 nop 后顺序落入后续 EmitPath 段。
//   控制流与其余全部副作用（枚举序、Resolve/EmitPath 调用、两条入队、诊断日志）与原版一致。
//
// ── ⚠ 部分覆盖（如实登记，不暗示全部修复）──────────────────────────────────────

//   经当前宿主 IL 实读**不成立、且无法严格等价地改写**，故本模块一概不处理、全部放行原生：

//   ② HashCode.Combine<PathRequest,int> 两实参为引用类型与 int，不装箱（全方法 box=0）；
//   ③ List 枚举器是结构体，NativeList.get_Length 本就每 job 只读一次，无可缓存的重复读；
//   ④ 唯一堆分配是诊断分支的 ToStringAndClear 字符串，只在异常分支构造；跳过它必须先读
//      Log::WarningOnce 的私有去重集合 usedKeys 并绕开 logLock，锁语义不可等价复制。
//   本模块消除的只是「每 job 一次可被 JIT 内联的冗余虚调用」，收益量级为微优化。
//

//   ① 定位器：此前的骨架写「找首个四指令匹配」后要求块首带标签——当前宿主第一处 get_Cancelled
//      块与第二处同形且是顺序落入、无标签，首个匹配必先撞它而整体 miss。本模块改为
//      收集**全部**匹配、要求恰有 2 处、取第二处（第二处块首带标签、块内无标签）。

//      改用运行时权威 OpCodes 表逐指令解码走步守恒（consumed==codeSize 自校准）再计数。
//
// ── 安全阀：Gate 关闭 / 未解析 / 结构不符 / 任何异常 ⇒ 交还原 instructions（fail-open）；
//   Validate 任一条不符 ⇒ 模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9063", "寻路任务回收去掉重复取消判定", 3, HostGen.V17)]
    public static class G9063
    {
        public static ModuleState State;
        
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G9063.VC-RH-PATHFINDER_DIAG_AND_JOB_SCAN.redundant-cancelled-check.v1";
        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.PathFinder::FinalizeRecyclePathJobData@0x06001A89。" + "\n" +
            "部分覆盖（如实登记）：本模块只消除回收循环里第二处 get_Cancelled 的冗余虚调用（每 job 一次）；此前主张的诊断插值串、HashCode.Combine 装箱、List 与 NativeList.Length 缓存经当前宿主 IL 实读均不成立（handler 是结构体、无装箱、Length 本就只读一次；诊断串的消除需复制 WarningOnce 私有去重状态并绕开其锁，不可等价），故其余一律放行原生执行。" + "\n" +
            "严格等价依据：到达第二处判定块的两个入边已分别携带 Cancelled=true/false，getter 为纯字段读且其间无写点；为 true 的入边重定向至与原 brtrue 相同的入队标签，为 false 的入边经原标签顺序落入原后续段，控制流与全部副作用一致。" + "\n" +
            "安全阀：Gate 关闭、未解析、锚点或块结构不符、任何异常 => 交还原 instructions。" + "\n" +
            "触发条件：模块启用且宿主未被换代改动（Validate 以代码量+指令数+调用多重集硬校验，当前宿主 281 字节 / 86 指令 / get_Cancelled×2 / Resolve×2 / WarningOnce×1）。";

        // ── 当前宿主锚点常数（在 Assembly-CSharp.dll 上只读实算：281 字节 / 86 指令 / 5 局部 / 1 异常块）──
        private const int AnchorIlBytes = 281;
        private const int AnchorInsns = 86;
        private const int AnchorLocals = 5;
        private const int AnchorEhClauses = 1;

        private static MethodInfo targetMethod;
        private static Type jobType;
        private static FieldInfo requestField;
        private static MethodInfo getCancelled;
        private static Dictionary<int, OpCode> opcodeTable;
        private static string resolveFault;
        private static bool resolved;
        private static long hits, misses, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type host = AccessTools.TypeByName("Verse.PathFinder");
                if (host == null) { resolveFault = "Verse.PathFinder 未解析到"; return; }
                MethodInfo m = AccessTools.Method(host, "FinalizeRecyclePathJobData", Type.EmptyTypes);
                if (m == null) { resolveFault = "PathFinder::FinalizeRecyclePathJobData 未解析到"; return; }
                // ScheduledPathJob 是嵌套类型（可能 private），禁止直接 typeof(X.Y)，走反射取类型。
                jobType = AccessTools.Inner(host, "ScheduledPathJob");
                if (jobType == null) { resolveFault = "PathFinder+ScheduledPathJob 嵌套类型未解析到"; return; }
                requestField = AccessTools.Field(jobType, "request");
                Type requestType = AccessTools.TypeByName("Verse.PathRequest");
                getCancelled = requestType == null ? null : AccessTools.Method(requestType, "get_Cancelled", Type.EmptyTypes);
                if (requestField == null) { resolveFault = "ScheduledPathJob.request 字段未解析到"; return; }
                if (getCancelled == null) { resolveFault = "PathRequest::get_Cancelled 未解析到"; return; }
                targetMethod = m;
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9063 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：走自带 Install(Harmony) 手动挂载，
        // 不依赖 [HarmonyPatch] 目标特性——本补丁是 Transpiler，显式 Patch 单个目标方法最稳。
        public static void Install(Harmony harmony)
        {
            MethodBase[] ts = Targets();
            if (harmony == null || ts.Length != 1) return;
            MethodInfo tr = AccessTools.Method(typeof(G9063), "Transpiler");
            if (tr == null) return;
            harmony.Patch(ts[0], transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9063 仅支持 RimWorld 1.7（HostGen.V17），当前=" + Gate.HostGenerationName;
            Resolve();
            if (targetMethod == null)
                return "G9063 目标方法缺失：" + (resolveFault == null ? "PathFinder::FinalizeRecyclePathJobData 解析失败" : resolveFault);
            Type dt = targetMethod.DeclaringType;
            if (dt == null || dt.FullName != "Verse.PathFinder")
                return "G9063 锚点声明类型异常：" + (dt == null ? "(null)" : dt.FullName);
            if (targetMethod.IsStatic)
                return "G9063 锚点应为实例方法（当前宿主 mdStatic=False），不得按静态方法绑定";
            if (targetMethod.GetParameters().Length != 0 || targetMethod.ReturnType != typeof(void))
                return "G9063 锚点签名异常（要求 0 形参、返回 void）";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9063 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9063 锚点 IL 为空";
            if (il.Length != AnchorIlBytes)
                return "G9063 锚点方法体长度=" + il.Length + "，要求 " + AnchorIlBytes;
            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals)
                return "G9063 锚点局部变量数=" + locals + "，要求 " + AnchorLocals;
            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses)
                return "G9063 锚点异常处理块数=" + eh + "，要求 " + AnchorEhClauses;

            // 权威 OpCodes 表逐指令解码：走步必须恰好 consume 整个方法体（自校准），并逐成员计数。
            // 为什么必须叠加调用多重集：(281 字节, 86 指令) 在当前程序集命中 2 个方法，单用代码量+指令数会错锚；
            // 下列多重集（get_Cancelled×2 / Resolve×2 / WarningOnce×1 / EmitPath×1 / handler 构造×1）
            // 是本方法特有的结构指纹，与 281/86 叠加后唯一（已实测）。
            int insnCount;
            Dictionary<string, int> counts;
            string walk = WalkTargetIl(out insnCount, out counts);
            if (walk != null) return walk;
            if (insnCount != AnchorInsns)
                return "G9063 锚点指令数=" + insnCount + "，要求 " + AnchorInsns;
            string exp = null;
            exp = Expect(counts, "PathRequest::get_Cancelled", 2); if (exp != null) return exp;
            exp = Expect(counts, "PathRequest::Resolve", 2); if (exp != null) return exp;
            exp = Expect(counts, "Log::WarningOnce", 1); if (exp != null) return exp;
            exp = Expect(counts, "PathFinder::EmitPath", 1); if (exp != null) return exp;
            exp = Expect(counts, "DefaultInterpolatedStringHandler::.ctor", 1); if (exp != null) return exp;

            if (jobType == null)
                return "G9063 反射：ScheduledPathJob 嵌套类型缺失";
            if (requestField == null || requestField.IsStatic)
                return "G9063 反射：ScheduledPathJob.request 缺失或为静态（应为实例字段）";
            if (getCancelled == null || getCancelled.IsStatic)
                return "G9063 反射：PathRequest::get_Cancelled 缺失或为静态（应为实例属性 getter）";

            MethodInfo tr = typeof(G9063).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null || !typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9063 Transpiler 方法签名异常（应返回 IEnumerable<CodeInstruction>）";

            // 负对照：编造的成员必须解析不到，否则判据空转。
            Type host = AccessTools.TypeByName("Verse.PathFinder");
            if (host != null && AccessTools.Method(host, "FinalizeRecyclePathJobDataX", Type.EmptyTypes) != null)
                return "G9063 负对照失守：编造方法竟然存在（判据空转）";
            if (jobType != null && AccessTools.Field(jobType, "requestX") != null)
                return "G9063 负对照失守：编造字段竟然存在（判据空转）";
            return null;
        }

        // ── IL 实读工具（运行时权威 OpCodes 表，禁手搓opcode表）──────────────────────
        private static Dictionary<int, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<int, OpCode> t = new Dictionary<int, OpCode>(256);
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                t[(ushort)op.Value] = op;
            }
            opcodeTable = t;
            return t;
        }

        private static int OperandSize(OperandType ot, byte[] il, int pos)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI: return 4;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField: return 4;
                case OperandType.InlineMethod: return 4;
                case OperandType.InlineSig: return 4;
                case OperandType.InlineString: return 4;
                case OperandType.InlineTok: return 4;
                case OperandType.InlineType: return 4;
                case OperandType.InlineR: return 4;
                case OperandType.ShortInlineR: return 8;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                default: return -1;
            }
        }

        /// <summary>逐指令走完目标方法体。返回 null 表示走步守恒；否则返回缺陷说明。</summary>
        private static string WalkTargetIl(out int insnCount, out Dictionary<string, int> memberCounts)
        {
            insnCount = 0;
            memberCounts = new Dictionary<string, int>();
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9063 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9063 锚点 IL 为空";
            Dictionary<int, OpCode> table = OpcodeTable();
            int pos = 0;
            while (pos < il.Length)
            {
                int key = il[pos];
                pos++;
                if (key == 0xFE)
                {
                    if (pos >= il.Length) return "G9063 IL 在双字节前缀处截断";
                    key = 0xFE00 | il[pos];
                    pos++;
                }
                OpCode op;
                if (!table.TryGetValue(key, out op))
                    return "G9063 未知操作码 0x" + key.ToString("X4") + " @" + (pos - 1);
                int size = OperandSize(op.OperandType, il, pos);
                if (size < 0) return "G9063 未知操作数类型 @" + (pos - 1);
                if (pos + size > il.Length) return "G9063 指令操作数越界 @" + (pos - 1).ToString("X4");
                if (op.OperandType == OperandType.InlineMethod
                    || op.OperandType == OperandType.InlineField
                    || op.OperandType == OperandType.InlineTok)
                {
                    int tok = BitConverter.ToInt32(il, pos);
                    MemberInfo mi = null;
                    try { mi = targetMethod.Module.ResolveMember(tok, null, null); }
                    catch { mi = null; }
                    if (mi != null) CountMember(memberCounts, mi);
                }
                pos += size;
                insnCount++;
            }
            if (pos != il.Length)
                return "G9063 IL 走步未守恒：consumed=" + pos + " codeSize=" + il.Length;
            return null;
        }

        private static void CountMember(Dictionary<string, int> counts, MemberInfo mi)
        {
            Type dt = mi.DeclaringType;
            string owner = dt == null ? "?" : (dt.IsGenericType ? dt.GetGenericTypeDefinition().Name : dt.Name);
            string key = owner + "::" + mi.Name;
            int n;
            counts.TryGetValue(key, out n);
            counts[key] = n + 1;
        }

        private static string Expect(Dictionary<string, int> counts, string key, int want)
        {
            int got;
            counts.TryGetValue(key, out got);
            if (got != want)
                return "G9063 锚点成员引用数漂移：" + key + "=" + got + "，要求 " + want;
            return null;
        }

        // ── Transpiler 本体：只删第二处 get_Cancelled ────────────────────────────────
        
        
        // 携带两个入边的标签、块内其余指令无标签——此前的骨架「取首个匹配」会在第一处误判 miss，
        // 本模块改为「取第二处」并逐条复核标签结构，任一不符即整表交还原指令。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> orig = null; // 未改写快照（Core.cs IL.Copy 同款深拷贝）：入参指令对象此后绝不就地改
            List<CodeInstruction> list = null;
            try
            {
                orig = IL.Copy(instructions);
                list = IL.Copy(orig); // 改写只发生在克隆对象上，catch 交还必为未触碰快照
                if (State == null || !Gate.CanUse(State)) return orig;
                Resolve();
                if (targetMethod == null || requestField == null || getCancelled == null) return orig;

                // 1) 收集全部匹配块（不取首个：首个是第一处判定，顺序落入且无标签）。
                List<int> matches = new List<int>();
                for (int i = 0; i + 3 < list.Count; i++)
                {
                    if (list[i].opcode == OpCodes.Ldloc_1
                        && list[i + 1].opcode == OpCodes.Ldfld && Equals(list[i + 1].operand, requestField)
                        && list[i + 2].opcode == OpCodes.Callvirt && Equals(list[i + 2].operand, getCancelled)
                        && (list[i + 3].opcode == OpCodes.Brtrue || list[i + 3].opcode == OpCodes.Brtrue_S))
                    { matches.Add(i); }
                }
                if (matches.Count != 2) { misses++; return orig; }
                int start = matches[1];

                // 2) 标签结构：块首必须带标签（两个入边指向它），块内其余三条一律不许带标签。
                if (list[start].labels.Count == 0) { misses++; return orig; }
                for (int i = start + 1; i <= start + 3; i++)
                    if (list[i].labels.Count > 0) { misses++; return orig; }

                
                object enqueueLabel = list[start + 3].operand;
                if (!(enqueueLabel is Label)) { misses++; return orig; }

                // 4) 找指向块首的前驱分支：至少两条；只重定向最早那条（Cancelled=true 入边），
                //    保留其余入边（Cancelled=false 入边）指向原标签、经 nop 顺序落入后续段。
                int firstBranch = -1;
                int branchCount = 0;
                for (int i = 0; i < start; i++)
                {
                    if (list[i].opcode != OpCodes.Brtrue && list[i].opcode != OpCodes.Brtrue_S) continue;
                    if (!(list[i].operand is Label lb) || !list[start].labels.Contains(lb)) continue;
                    if (firstBranch < 0) firstBranch = i;
                    branchCount++;
                }
                if (firstBranch < 0 || branchCount < 2) { misses++; return orig; }

                list[firstBranch].operand = enqueueLabel;
                for (int i = start; i <= start + 3; i++) { list[i].opcode = OpCodes.Nop; list[i].operand = null; }
                hits++;
            }
            catch (Exception)
            {
                fallbacks++;
                return orig != null ? (IEnumerable<CodeInstruction>)orig : instructions; // Fail-safe：只交未改写快照，入参从未被就地改写
            }
            return list;
        }

        public static string Report()
        {
            if (State != null) { State.Hits = hits; State.Misses = misses + fallbacks; }
            return "G9063 已改写=" + hits + "｜结构不符放行=" + misses + "｜故障回落=" + fallbacks;
        }
    }
}
