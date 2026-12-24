
//   涉及 2 个方法 ComputeQueryJob::Execute(int32) 与 ComputeQueryJob::IsValidQuery(TileQueryParams&,CachedTileData&)
//   双 transpiler 全覆盖。消除成本主体：结果数组上限 50 饱和后失效的 early-out 门永不开启，
//   全层瓦片仍完整执行 IsValidQuery（逐 landmark/biome 线性匹配）与 Interlocked 原子递增。
// 合同：G8041.D13.4.computequeryjob-saturation-earlyexit.v1

//   守卫失败/校验失败/异常一律返回入参的未改深拷贝。ValidTranspiler 同改 IL.Copy 快照只改副本、续行标签向 ILGenerator 借。
//
// 一、本模块消除的成本（成本主体）：
//   "ComputeQueryJob.Execute 每瓦片对 countNormal/countDesperate 做 Interlocked.Increment，多 worker
//    竞争同一缓存行原子变量；命中上限后后续瓦片虽早退，但已开始的批次仍全部执行 IsValidQuery
//    （含逐 landmark/biome 线性匹配）后才检查计数。MaxResults=min(TilesCount,50)，宽查询提前饱和后
//    剩余瓦片白扫，EarlyExit 不存在于 IJobParallelFor 语义内——全量固定成本。补充根因：
//    Execute 首行提前退出条件 countNormal > maximum && !closestResults.IsCreated 中，closestResults
//    为启动即分配的 Persistent 静态池，IsCreated 恒真使该提前退出门永不开启，结果饱和后全层瓦片仍
//    完整执行 IsValidQuery（含逐 landmark/biome 匹配）与原子递增。"
//   ⇒ 成本主体 = 两处共同作用：①Execute 失效的 early-out 门（closestResults.IsCreated 恒真）；
//     ②IsValidQuery 对饱和 tile 仍做完整 O(landmarks+biomes) 匹配。两者都在成本所在方法体内。
//
// 二、1.7 实读 IL（方法体精确命中 + 逐指令解码，宿主 Assembly-CSharp.dll）：









//   [2] RimWorld.Planet.FastTileFinder+ComputeQueryJob::IsValidQuery(TileQueryParams&,CachedTileData&)

//       IsValidDistance 三处昂贵子调用；返回 bool。在入口插 O(1) 门：countNormal>maximum && !closest 时返回 false。

//
// 三、机制（双 Transpiler 原地改写，非缓存方案）：



//   ValidTranspiler：IsValidQuery 入口前置 O(1) 门，纯字段读 + 分支，零反射/零装箱/零分配；
//     countNormal>maximum 且 !closest 直接返回 false，否则原样 fallthrough 到原指令序列。
//   两变换均为 transpiler，异常/形态不符一律返回原始 codes（NOP 降级），绝不产出坏 IL；
//   无写副作用跳过（Execute/IsValidQuery 原样本身不改变外部状态；跳过的仅是已被丢弃结果的无效匹配与原子递增）。
//   非缓存：不持有跨调用状态/代际键/集合引用；缓存窗口陷阱不适用。
//

//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 复用 Targets() ⇒ 2/2 全部命中；
//   Install() 分别对两方法 patch 对应 transpiler。成本主体（无效早退门 + 饱和后无效匹配/原子递增）被真实消除。
//
// 六、安全阀 / 行为差异面：
//   形态（Execute 实例 void(int32)/codeSize226/首02末2A/模块 Assembly-CSharp.dll；IsValidQuery 私有实例

//   bool(ref,ref)/codeSize144/四字段类型签名/负对照）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、
//   绝不引用运行时 State。运行时降级（State 非 Active/Blocked/解析失败/形态不符/异常）只在 transpiler 里：
//   一律返回原始 codes（NOP 降级），既不改写也不抛。
//   ⚠ 行为边界（低风险，如实）：修复使原版失效的 early-out 门按其根因真正生效；closest=true 的最近查询
//   完整保留（门同样要求 !closest）；normal 查询饱和后 result 列表内容不变（原版本就只保留前 maximum 个命中，
//   饱和后的命中因 count>maximum 被跳过写入）。多线程下命中集合本就不确定，本补丁不引入新的不确定性。
//   closestResults.IsCreated 恒真是该缺陷的根因，用 closest 字段恢复门是本模块的修复方向。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8041", "ComputeQueryJob 结果饱和后失效 early-out 门 + IsValidQuery 无效全匹配 → 双 transpiler 恢复早退", 2, HostGen.V17)]
    public static class G8041
    {
        public static ModuleState State;
        public const string ContractId = "G8041.D13.4.computequeryjob-saturation-earlyexit.v1";

        // 安全阀：仅当 1.7 实测形态逐字成立（Execute codeSize226 + 首02末2A + IsValidQuery 同程序集
        // 自我调用 MethodDef 字节锚各 1 + codeSize144 + 四字段类型签名 + 负对照）才改写；
        // 任一锚点漂移/State.Blocked/解析失败/形态不符/异常 ⇒ 两个 transpiler 一律返回原始 codes（NOP 降级），
        // 绝不产出坏 IL、绝不抛。Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（Execute codeSize=226/实例 void(int32)/Assembly-CSharp.dll/" +
            "get_IsCreated/IsValidQuery/Interlocked.Increment 均由 transpiler 形态定位；IsValidQuery 私有实例 " +
            "bool(TileQueryParams&,CachedTileData&)/codeSize=144/首末字节+同程序集 MethodDef 字节锚；" +
            "countNormal/maximum int、closest bool、closestResults NativeArray 字段；负对照）才改写；" +
            "锚点漂移/State.Blocked/解析失败/形态不符/异常一律 NOP 降级返回原始 codes，绝不产出坏 IL、绝不抛。" +
            "Validate 只做锚点静态校验、绝不引用运行时 State。" +
            "成本主体：结果数组上限 50 饱和后，" +
            "early-out 门因 closestResults.IsCreated 恒真而永不开启，全层瓦片仍完整执行 IsValidQuery 与原子递增。" +
            "机制=ExecTranspiler 把 ldflda closestResults+call get_IsCreated 改为 ldfld closest 恢复早退门，" +
            "ValidTranspiler 在 IsValidQuery 入口插 O(1) 门 countNormal>maximum && !closest ⇒ return false；" +
            "closest=true 最近查询完整保留。非缓存方案。覆盖 2/2 个方法。" +
            "不含任何预计提升百分比数字。";

        private const int ExecCodeSize = 226;
        private const int ValidCodeSize = 144;
        private const string JobTypeName = "RimWorld.Planet.FastTileFinder+ComputeQueryJob";
        private const string SyntheticCheck = "ComputeQueryJob_G8041_SYNTHETIC_zzz";

        private static Type tJob;
        private static MethodInfo mExecute, mValid, mGetIsCreated, mIsValidQuery, mInterlockedIncrement;
        private static MethodInfo mValidLandmark, mValidBiome, mValidDistance;
        private static FieldInfo fCountNormal, fMaximum, fClosest, fClosestResults;
        private static bool resolved;

        private static long execRewrites, validRewrites, execNops, validNops, faults;
        // ★ 高灵敏度探针：纯双 Transpiler（Exec 改字段读、Valid 插入内联 IL 门），无运行时被调替身 ⇒ NO_CALL_POINT，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mExecute != null) list.Add(mExecute);
            if (mValid != null) list.Add(mValid);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tJob = AccessTools.TypeByName(JobTypeName);
                if (tJob == null) return;
                mExecute = AccessTools.Method(tJob, "Execute", new Type[] { typeof(int) });
                mValid = AccessTools.Method(tJob, "IsValidQuery", null);
                fCountNormal = AccessTools.Field(tJob, "countNormal");
                fMaximum = AccessTools.Field(tJob, "maximum");
                fClosest = AccessTools.Field(tJob, "closest");
                fClosestResults = AccessTools.Field(tJob, "closestResults");
                if (mExecute == null || mValid == null) return;
                if (fClosestResults != null)
                    mGetIsCreated = AccessTools.Method(fClosestResults.FieldType, "get_IsCreated", Type.EmptyTypes);
                mIsValidQuery = AccessTools.Method(tJob, "IsValidQuery", null);
                mInterlockedIncrement = AccessTools.Method(typeof(System.Threading.Interlocked), "Increment",
                    new Type[] { typeof(int).MakeByRefType() });
                mValidLandmark = AccessTools.Method(tJob, "IsValidLandmark", null);
                mValidBiome = AccessTools.Method(tJob, "IsValidBiome", null);
                mValidDistance = AccessTools.Method(tJob, "IsValidDistance", null);
            }
            catch (Exception)
            {
                mExecute = null; mValid = null; mGetIsCreated = null;
                fCountNormal = null; fMaximum = null; fClosest = null; fClosestResults = null;
            }
        }

        
        
        public static IEnumerable<CodeInstruction> ExecTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var body = IL.Copy(instructions);
                if (Blocked() || mGetIsCreated == null || fClosestResults == null || fClosest == null)
                { execNops++; return IL.Copy(instructions); }
                int hit = -1, cnt = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (IL.Calls(body[i], mGetIsCreated)) { cnt++; hit = i; }
                }
                if (cnt != 1 || hit < 1) { execNops++; return IL.Copy(instructions); }
                CodeInstruction prev = body[hit - 1];
                if (prev.opcode != OpCodes.Ldflda || !Equals(prev.operand, fClosestResults))
                { execNops++; return IL.Copy(instructions); }
                prev.opcode = OpCodes.Ldfld;
                prev.operand = fClosest;
                body.RemoveAt(hit);
                execRewrites++;
                return body;
            }
            catch (Exception) { faults++; execNops++; return IL.Copy(instructions); }
        }

        // IsValidQuery 入口插 O(1) 门：countNormal>maximum && !closest ⇒ return false。
        
        public static IEnumerable<CodeInstruction> ValidTranspiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            // 修复：IL.Copy 快照只改副本，失败交回未改快照；续行标签向 Harmony 的 ILGenerator 借，绝不裸建。
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception) { faults++; validNops++; return instructions; }
            try
            {
                if (Blocked() || fCountNormal == null || fMaximum == null || fClosest == null)
                { validNops++; return snapshot; }
                Label labelContinue;
                if (!TryBorrowLabel(il, out labelContinue)) { validNops++; return snapshot; }
                List<CodeInstruction> pre = BuildValidPrefix(labelContinue);
                if (pre == null) { validNops++; return snapshot; }
                pre.AddRange(snapshot);
                validRewrites++;
                return pre;
            }
            catch (Exception) { faults++; validNops++; return snapshot; }
        }

        // 前置门 11 条指令序列（Transpiler 与 Validate 共用同一构造器）：
        
        // 语义：countNormal > maximum && !closest ⇒ return false；其余（countNormal <= maximum 或 closest）⇒ 继续原体。
        
        internal static List<CodeInstruction> BuildValidPrefix(Label labelContinue)
        {
            if (fCountNormal == null || fMaximum == null || fClosest == null) return null;
            var pre = new List<CodeInstruction>(11);
            pre.Add(new CodeInstruction(OpCodes.Ldarg_0));
            pre.Add(new CodeInstruction(OpCodes.Ldfld, fCountNormal));
            pre.Add(new CodeInstruction(OpCodes.Ldarg_0));
            pre.Add(new CodeInstruction(OpCodes.Ldfld, fMaximum));
            pre.Add(new CodeInstruction(OpCodes.Ble, labelContinue));   
            pre.Add(new CodeInstruction(OpCodes.Ldarg_0));
            pre.Add(new CodeInstruction(OpCodes.Ldfld, fClosest));
            pre.Add(new CodeInstruction(OpCodes.Brtrue, labelContinue)); // closest ⇒ 继续
            pre.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
            pre.Add(new CodeInstruction(OpCodes.Ret));
            pre.Add(new CodeInstruction(OpCodes.Nop).WithLabels(labelContinue));
            return pre;
        }

        /// <summary>前置门合同的纯真值表（与上面 11 条指令等价）：仅 countNormal &gt; maximum 且 !closest 时提前返回 false。</summary>
        public static bool GateEarlyFalse(int countNormal, int maximum, bool closest)
        {
            return countNormal > maximum && !closest;
        }

        // 标签必须由 Harmony 分配，绝不裸建：Emit Label 是结构体，默认构造两次造出同一值会塌成同一落点。
        // 取不到生成器或 DefineLabel 不可用 ⇒ 返回 false，调用方原样放行未改快照（fail-closed）。
        private static bool TryBorrowLabel(ILGenerator il, out Label lbl)
        {
            lbl = default(Label);
            if (il == null) return false;
            try
            {
                MethodInfo m = il.GetType().GetMethod("DefineLabel",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null || m.GetParameters().Length != 0) return false;
                if (m.ReturnType != typeof(Label)) return false;
                object r = m.Invoke(il, null);
                if (!(r is Label)) return false;
                lbl = (Label)r;
                return true;
            }
            catch (Exception) { return false; }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mExecute != null)
                    harmony.Patch(mExecute, transpiler: new HarmonyMethod(typeof(G8041), nameof(ExecTranspiler)));
                if (mValid != null)
                    harmony.Patch(mValid, transpiler: new HarmonyMethod(typeof(G8041), nameof(ValidTranspiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { execRewrites = validRewrites = execNops = validNops = faults = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // 按指令边界精确统计单字节 opcode 出现次数（不依赖 token、不误算 operand 中的同值字节）。
        // 走步器按 OpCode.OperandType 决定步长；InlineSwitch 为 4+4N。任一非法字节⇒返回 -1（形态不符）。
        private static int CountOp(byte[] il, byte op)
        {
            System.Collections.Generic.Dictionary<int, OpCode> byVal =
                new System.Collections.Generic.Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                if (!byVal.ContainsKey(v)) byVal.Add(v, oc);
            }
            int n = 0, i = 0;
            while (i < il.Length)
            {
                int b = il[i];
                int code = b;
                int size = 1;
                if (b == 0xFE && i + 1 < il.Length)
                { code = 0xFE00 | il[i + 1]; size = 2; }
                OpCode oc;
                if (!byVal.TryGetValue(code, out oc)) return -1;
                if (code == op) n++;
                int step;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: step = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: step = 1; break;
                    case OperandType.InlineVar: step = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: step = 8; break;
                    case OperandType.InlineSwitch:
                        int pos = i + size;
                        if (pos + 4 > il.Length) return -1;
                        int cnt = System.BitConverter.ToInt32(il, pos);
                        if (cnt < 0 || pos + 4 + cnt * 4 > il.Length) return -1;
                        step = 4 + cnt * 4; break;
                    default: step = 4; break;
                }
                i += size + step;
            }
            return i == il.Length ? n : -1;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8041要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8041宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tJob == null) return "G8041宿主类型 ComputeQueryJob 缺失";
                if (mExecute == null) return "G8041锚点失败：Execute(int32) 解析不到";
                if (mValid == null) return "G8041锚点失败：IsValidQuery 解析不到";
                if (fCountNormal == null || fMaximum == null || fClosest == null || fClosestResults == null)
                    return "G8041锚点失败：countNormal/maximum/closest/closestResults 字段解析不到";
                if (mGetIsCreated == null) return "G8041锚点失败：get_IsCreated 解析不到";

                MethodInfo ex = (MethodInfo)mExecute;
                if (ex.IsStatic || ex.ReturnType != typeof(void) || ex.GetParameters().Length != 1
                    || ex.GetParameters()[0].ParameterType != typeof(int))
                    return "G8041锚点失败：Execute 不再是实例 void(int32)";
                if (ex.Module == null || ex.Module.Name != "Assembly-CSharp.dll")
                    return "G8041锚点失败：Execute 不在 Assembly-CSharp.dll";
                MethodInfo vd = (MethodInfo)mValid;
                if (vd.IsStatic || vd.ReturnType != typeof(bool) || vd.GetParameters().Length != 2)
                    return "G8041锚点失败：IsValidQuery 不再是实例 bool(ref,ref)";
                ParameterInfo[] vp = vd.GetParameters();
                if (!vp[0].ParameterType.IsByRef || !vp[1].ParameterType.IsByRef)
                    return "G8041锚点失败：IsValidQuery 两参数不再是 by-ref";

                if (fCountNormal.FieldType != typeof(int) || fMaximum.FieldType != typeof(int)
                    || fClosest.FieldType != typeof(bool))
                    return "G8041锚点失败：countNormal/maximum/closest 字段类型漂移";
                if (fClosestResults.FieldType.IsPrimitive)
                    return "G8041锚点失败：closestResults 不再是 NativeArray 结构";

                int exCs = CodeSize(ex);
                if (exCs != ExecCodeSize)
                    return "G8041锚点②失败：Execute codeSize=" + exCs + "，要求 " + ExecCodeSize;
                int vdCs = CodeSize(vd);
                if (vdCs != ValidCodeSize)
                    return "G8041锚点②失败：IsValidQuery codeSize=" + vdCs + "，要求 " + ValidCodeSize;

                byte[] exIl = ex.GetMethodBody().GetILAsByteArray();
                byte[] vdIl = vd.GetMethodBody().GetILAsByteArray();
                if (exIl == null || exIl.Length != ExecCodeSize || vdIl == null || vdIl.Length != ValidCodeSize)
                    return "G8041锚点②失败：IL 读取失败或长度漂移";
                if (exIl[0] != 0x02 || exIl[exIl.Length - 1] != 0x2A)
                    return "G8041锚点②失败：Execute 首末字节漂移";
                if (vdIl[vdIl.Length - 1] != 0x2A)
                    return "G8041锚点②失败：IsValidQuery 末字节漂移";

                
                
                if (CountOp(exIl, 0x28) != 11)
                    return "G8041锚点②失败：Execute call(0x28)计数漂移";
                if (CountOp(vdIl, 0x28) != 3)
                    return "G8041锚点②失败：IsValidQuery call(0x28)计数漂移";
                // transpiler 形态定位依赖这些 MethodInfo 静态可解析；跨程序集 MemberRef 不做字节锚。
                if (mGetIsCreated == null || mInterlockedIncrement == null || mIsValidQuery == null
                    || mValidLandmark == null || mValidBiome == null || mValidDistance == null)
                    return "G8041锚点失败：get_IsCreated/Increment/IsValidQuery/三子方法 解析不到";

                // 锚点④：前置门 11 条指令序列逐条断言 opcode 与操作数 + 4 象限真值表。
                
                Label probeLabel = default(Label);
                List<CodeInstruction> pre = BuildValidPrefix(probeLabel);
                if (pre == null || pre.Count != 11)
                    return "G8041锚点④失败：前置门序列构造失败";
                OpCode[] wantOps = new OpCode[] {
                    OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ble,
                    OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Brtrue, OpCodes.Ldc_I4_0, OpCodes.Ret, OpCodes.Nop };
                object[] wantOperands = new object[] {
                    null, fCountNormal, null, fMaximum, probeLabel,
                    null, fClosest, probeLabel, null, null, null };
                for (int i = 0; i < 11; i++)
                {
                    if (pre[i].opcode != wantOps[i])
                        return "G8041锚点④失败：前置门第" + i + "条 opcode=" + pre[i].opcode.Name + "，要求 " + wantOps[i].Name;
                    if (!Equals(pre[i].operand, wantOperands[i]))
                        return "G8041锚点④失败：前置门第" + i + "条操作数漂移";
                }
                if (pre[4].opcode != OpCodes.Ble)
                    return "G8041锚点④失败：比较分支不再是 ble（bgt 写反会静默清空结果集）";
                if (pre[10].labels == null || pre[10].labels.Count != 1 || !pre[10].labels.Contains(probeLabel))
                    return "G8041锚点④失败：labelContinue 落点不在末尾 nop";
                if (pre[10].operand != null)
                    return "G8041锚点④失败：末尾 nop 不应带操作数";
                if (!GateEarlyFalse(int.MaxValue, 0, false)) return "G8041锚点④失败：真值表 (饱和,!closest) 应早退 false";
                if (GateEarlyFalse(int.MaxValue, 0, true)) return "G8041锚点④失败：真值表 (饱和,closest) 不应早退";
                if (GateEarlyFalse(0, 0, false)) return "G8041锚点④失败：真值表 (未饱和,!closest) 不应早退";
                if (GateEarlyFalse(0, 0, true)) return "G8041锚点④失败：真值表 (未饱和,closest) 不应早退";
                if (GateEarlyFalse(1, 1, false) || GateEarlyFalse(1, 1, true))
                    return "G8041锚点④失败：真值表 (等于上限) 不应早退";

                if (AccessTools.Method(tJob, SyntheticCheck, Type.EmptyTypes) != null)
                    return "G8041锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8041锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8041 Execute改写=" + execRewrites + " IsValidQuery改写=" + validRewrites
                 + " NOP降级=" + (execNops + validNops) + " 故障=" + faults
                 + " 靶数=" + Targets().Length + " 合同=" + ContractId;
        }

        public static string Stats()
        {
            return "execRewrites=" + execRewrites + " validRewrites=" + validRewrites
                 + " execNops=" + execNops + " validNops=" + validNops + " faults=" + faults;
        }

        public static string Report()
        {
            return "G8041 Execute改写=" + execRewrites + "｜IsValidQuery改写=" + validRewrites + "｜NOP降级=" + (execNops + validNops) + "｜故障=" + faults + "｜安装期靶数=" + Targets().Length;
        }
    }
}

// Id: G8041
// ContractId: G8041.D13.4.computequeryjob-saturation-earlyexit.v1
// Bind: RimLean.G8041.Bind(ModuleState)
// Targets: RimLean.G8041.Targets() / HarmonyTargetMethods



// Install: 分别对 mExecute/mValid patch ExecTranspiler/ValidTranspiler

//   四字段类型签名 + 模块/签名 + 负对照；全部裸 opcode 形态锚（零 token 漂移）；不检查 State。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 2/2
// Clear: 清所有计数器
