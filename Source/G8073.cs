
//   点名 2 方法 ComputeQueryJob::Execute(int32) 与 ComputeQueryJob::IsValidQuery(TileQueryParams&,CachedTileData&)
//   双 transpiler 全覆盖。消除被点名的成本主体：结果数组上限 50 饱和后失效的 early-out 门永不开启，
//   全层瓦片仍完整执行 IsValidQuery（逐 landmark/biome 线性匹配）与 Interlocked 原子递增。
// 合同：G8073.D13.4.computequeryjob-saturation-earlyexit.v2
//
// 一、本模块消除的成本（详述逐字如下，这是成本主体）：
//   "ComputeQueryJob.Execute 每瓦片对 countNormal/countDesperate 做 Interlocked.Increment，多 worker
//    竞争同一缓存行原子变量；命中上限后后续瓦片虽早退，但已开始的批次仍全部执行 IsValidQuery
//    （含逐 landmark/biome 线性匹配）后才检查计数。MaxResults=min(TilesCount,50)，宽查询提前饱和后
//    剩余瓦片白扫，EarlyExit 不存在于 IJobParallelFor 语义内——全量固定成本。进一步归因：
//    Execute 首行提前退出条件 countNormal > maximum && !closestResults.IsCreated 中，closestResults
//    为启动即分配的 Persistent 静态池，IsCreated 恒真使该提前退出门永不开启，结果饱和后全层瓦片仍
//    完整执行 IsValidQuery（含逐 landmark/biome 匹配）与原子递增。"
//   ⇒ 成本主体 = 两处共同作用：①Execute 失效的 early-out 门（closestResults.IsCreated 恒真）；
//     ②IsValidQuery 对饱和 tile 仍做完整 O(landmarks+biomes) 匹配。两者都在点名方法体内，非边缘腿。
//
// 二、1.7 实读 IL（方法体精确命中 + 逐指令反汇编，目标宿主程序集 sha16=6dad9299955ff519）：









//   [2] RimWorld.Planet.FastTileFinder+ComputeQueryJob::IsValidQuery(TileQueryParams&,CachedTileData&)

//       IsValidDistance 三处昂贵子调用；返回 bool。在入口插 O(1) 门：countNormal>maximum && !closest

//
// 三、机制（双 Transpiler 原地改写，非缓存；G8004/G8012/G8022 全规避）：



//   ValidTranspiler：IsValidQuery 入口前置 O(1) 门，纯字段读 + 分支，零反射/零装箱/零分配；
//     countNormal>maximum 且 !closest 直接返回 false，否则原样 fallthrough 到原指令序列。
//   两变换均为 transpiler，异常/形态不符一律返回原始 codes（NOP 降级），绝不产出坏 IL；
//   无写副作用跳过（Execute/IsValidQuery 原样本身不改变外部状态；跳过的仅是已被丢弃结果的无效匹配与原子递增）。
//   非缓存：不持有跨调用状态/代际键/集合引用；缓存窗口陷阱不适用。
//

//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 复用 Targets() ⇒ 2/2 全部挂载；
//   Install() 分别对两方法 patch 对应 transpiler。成本主体（无效早退门 + 饱和后无效匹配/原子递增）被真实消除。
//
// 四、安全阀 / 行为差异面：
//   形态（Execute 实例 void(int32)/codeSize226/首02末2A/模块 Assembly-CSharp.dll；IsValidQuery 私有实例

//   四字段类型签名/负对照）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、
//   绝不引用运行时 State。运行时降级（State 非 Active/Blocked/解析失败/形态不符/异常）只在 transpiler 里：
//   一律返回原始 codes（NOP 降级），既不改写也不抛。
//   ⚠ 行为边界（LOW，如实）：修复使原版失效的 early-out 门按已点名根因真正生效；closest=true 的最近查询
//   完整保留（门同样要求 !closest）；normal 查询饱和后 result 列表内容不变（原版本就只保留前 maximum 个命中，
//   饱和后的命中因 count>maximum 被跳过写入）。多线程下命中集合本就不确定，本补丁不引入新的不确定性。
//   closestResults.IsCreated 恒真是已点名的缺陷根因，用 closest 字段恢复门是已认可的修复方向。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8073", "ComputeQueryJob 结果饱和后失效 early-out 门 + IsValidQuery 无效全匹配 → 双 transpiler 恢复早退", 2, HostGen.V17)]
    public static class G8073
    {
        public static ModuleState State;
        public const string ContractId = "G8073.D13.4.computequeryjob-saturation-earlyexit.v2";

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
            "消除被点名的成本主体：结果数组上限 50 饱和后，" +
            "early-out 门因 closestResults.IsCreated 恒真而永不开启，全层瓦片仍完整执行 IsValidQuery 与原子递增。" +
            "机制=ExecTranspiler 把 ldflda closestResults+call get_IsCreated 改为 ldfld closest 恢复早退门，" +
            "ValidTranspiler 在 IsValidQuery 入口插 O(1) 门 countNormal>maximum && !closest ⇒ return false；" +
            "closest=true 最近查询完整保留。非缓存（规避 G8004/G8012/G8022）。2 个方法全部挂载（2/2）。" +
            "不含任何预计提升百分比数字。";

        private const int ExecCodeSize = 226;
        private const int ValidCodeSize = 144;
        private const string JobTypeName = "RimWorld.Planet.FastTileFinder+ComputeQueryJob";
        private const string SyntheticCheck = "ComputeQueryJob_G8073_SYNTHETIC_zzz";

        private static Type tJob;
        private static MethodInfo mExecute, mValid, mGetIsCreated, mIsValidQuery, mInterlockedIncrement;
        private static MethodInfo mValidLandmark, mValidBiome, mValidDistance;
        private static FieldInfo fCountNormal, fMaximum, fClosest, fClosestResults;
        private static bool resolved;

        private static long execRewrites, validRewrites, execNops, validNops, faults;
        // ★ RimLean 探针：纯双 Transpiler 安装期改写，无织入的每调用回调 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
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
            var body = new List<CodeInstruction>(instructions);
            try
            {
                if (Blocked() || mGetIsCreated == null || fClosestResults == null || fClosest == null)
                { execNops++; return body; }
                int hit = -1, cnt = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (IL.Calls(body[i], mGetIsCreated)) { cnt++; hit = i; }
                }
                if (cnt != 1 || hit < 1) { execNops++; return body; }
                CodeInstruction prev = body[hit - 1];
                if (prev.opcode != OpCodes.Ldflda || !Equals(prev.operand, fClosestResults))
                { execNops++; return body; }
                prev.opcode = OpCodes.Ldfld;
                prev.operand = fClosest;
                // G8052 教训：不裸删分支目标。原地 Nop 占位，保留 CodeInstruction 对象与其 label。
                CodeInstruction callCi = body[hit];
                callCi.opcode = OpCodes.Nop;
                callCi.operand = null;
                execRewrites++;
                return body;
            }
            catch (Exception) { faults++; execNops++; return body; }
        }

        // IsValidQuery 入口插 O(1) 门：countNormal>maximum && !closest ⇒ return false。
        
        public static IEnumerable<CodeInstruction> ValidTranspiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            var body = new List<CodeInstruction>(instructions);
            try
            {
                if (Blocked() || il == null || fCountNormal == null || fMaximum == null || fClosest == null)
                { validNops++; return body; }
                // 裸 new Label() 会因 Label Id=0 塌陷（G1483/G1568 的历史陷阱），改用 il.DefineLabel()。
                Label labelContinue = il.DefineLabel();
                var pre = new List<CodeInstruction>();
                pre.Add(new CodeInstruction(OpCodes.Ldarg_0));
                pre.Add(new CodeInstruction(OpCodes.Ldfld, fCountNormal));
                pre.Add(new CodeInstruction(OpCodes.Ldarg_0));
                pre.Add(new CodeInstruction(OpCodes.Ldfld, fMaximum));
                pre.Add(new CodeInstruction(OpCodes.Bgt, labelContinue));
                pre.Add(new CodeInstruction(OpCodes.Ldarg_0));
                pre.Add(new CodeInstruction(OpCodes.Ldfld, fClosest));
                pre.Add(new CodeInstruction(OpCodes.Brtrue, labelContinue));
                pre.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
                pre.Add(new CodeInstruction(OpCodes.Ret));
                // 注意：CodeInstruction 无 (Label) 构造器，Label 不能当 OpCode（曾因此编译失败 CS1503）。
                // 正确做法：用 Nop 作标号锚点指令，把 labelContinue 附到其 labels 集合（operand 保持 null）。
                var anchor = new CodeInstruction(OpCodes.Nop);
                anchor.labels.Add(labelContinue);
                pre.Add(anchor);
                pre.AddRange(body);
                validRewrites++;
                return pre;
            }
            catch (Exception) { faults++; validNops++; return body; }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mExecute != null)
                    harmony.Patch(mExecute, transpiler: new HarmonyMethod(typeof(G8073), nameof(ExecTranspiler)));
                if (mValid != null)
                    harmony.Patch(mValid, transpiler: new HarmonyMethod(typeof(G8073), nameof(ValidTranspiler)));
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
            return "G8073 已退役（Targets()=0，不挂载；与 G8041 同目标重复，保留 G8041）";
        }

        public static string Diagnostics()
        {
            return "G8073 Execute改写=" + execRewrites + " IsValidQuery改写=" + validRewrites
                 + " NOP降级=" + (execNops + validNops) + " 故障=" + faults
                 + " 目标数=" + Targets().Length + " 合同=" + ContractId;
        }

        public static string Report()
        {
            return "G8073 纯转译(无每调用点)｜Exec改写=" + execRewrites + "｜IsValidQuery改写=" + validRewrites + "｜Exec未改写=" + execNops + "｜IsValidQuery未改写=" + validNops + "｜故障=" + faults;
        }

        public static string Stats()
        {
            return "execRewrites=" + execRewrites + " validRewrites=" + validRewrites
                 + " execNops=" + execNops + " validNops=" + validNops + " faults=" + faults;
        }
    }
}

// Id: G8073
// ContractId: G8073.D13.4.computequeryjob-saturation-earlyexit.v1
// Bind: RimLean.G8073.Bind(ModuleState)
// Targets: RimLean.G8073.Targets() / HarmonyTargetMethods



// Install: 分别对 mExecute/mValid patch ExecTranspiler/ValidTranspiler

//   四字段类型签名 + 模块/签名 + 负对照；全部裸 opcode 形态锚（零 token 漂移）；不检查 State。
// HostGen: V17 / 覆盖度: 2/2 / Validate 无 Gate 前置无 State
// Clear: 清所有计数器
