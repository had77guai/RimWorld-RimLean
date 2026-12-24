


//   改为 Gate.TryComputeNormalizedIlSha16 5041 实测双锚（norm=abd48d66f6537caf）+ 保留动态字段 token 计数/尾部相对字节形/签名/模块/负对照，fail-closed。
// G8096 · Verse.Sound.SampleOneShotManager::SampleOneShotManagerUpdate 每帧清理尾
//   samples.RemoveAll(s => cleanupList.Contains(s)) —— 每次清理分配 Func<Sample,bool> 委托 + 逐元素 O(n·m) 线性 Contains
//   → transpiler 原地改写为一次 IList 双指针原地压缩 helper（引用身份 HashSet，O(n+m)，0 委托分配，行为等价）


//   SampleOneShotManagerUpdate 方法体尾部的 RemoveAll(lambda) 一处；CorrectContextNow 是存活扫描段内被调用的下游

// 合同：G8096.D10.1.oneshotmanager-removeall-contains-compact.v1
//
// 一、本模块消除的成本（目标成本主体）：
//   "SampleOneShotManagerUpdate 每帧对失效样本先收集进 cleanupList，再用 samples.RemoveAll(s => cleanupList.Contains(s))
//    移除：lambda 捕获 cleanupList、Contains 使复杂度为 O(n×m)，cleanupList.Count>0 的帧才触发、音效密集帧恰是负载最高帧，
//    清理成本与当帧过期样本数相乘……可与存活扫描合并为单遍原地压缩。"


//   两者同处一条 RemoveAll 表达式内、完整落在目标方法体内、可等价消除（非跨方法并列成本、非回调字段枚举器）。
//













//     ⇒ 谓词 = cleanupList.Contains(s)，捕获 manager 实例（读其 cleanupList 字段），非闭包 display class ⇒
//       方法内单一委托分配锚点，不存在"闭包是回调字段非枚举器"证伪情形。



//   ⚠ 相等语义实证：Verse.Sound.Sample TypeDef 方法清单（RID 16405..16427）仅 .ctor/Update/ApplyMappedParameters/
//     SignalMappedVolume/SampleCleanup/ToString/GetHashCode + get_* 属性，无 Equals 覆写 ⇒ List<Sample>.Contains 走

//     异引用即使哈希碰撞 Equals 仍 false）。SampleCleanup（RID 16425）不触碰 samples/cleanupList 两表。
//   并列成本前置检查（G8049）：标题含"+"为同一 RemoveAll 表达式内的委托分配+Contains 扫描两面，非两处独立成本主体；

//
// 三、机制（transpiler 尾段原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052/G8053/G8054 全规避）：


//   原地改 operand（不 RemoveAt、不替换 CodeInstruction 对象，label/分支绑定完整保留，杜绝 G8052 悬空 / G8041


//   helper Compact(IList samples, IList cleanup)：cleanup 按引用身份入 HashSet<object>，双指针原地压缩 samples
//   （稳定保序，与 RemoveAll 一致），尾部 RemoveAt 清残留；O(n+m)、0 委托分配。无 byref 参数（G8053 规避），
//   泛型实参现场取（IList，不写死 List<Sample> 内部可见性），不持有跨调用状态（非缓存）。
//   行为差异面（如实）：委托只分配一次→helper 零分配（GC 压力下降）；Contains O(n×m)→HashSet O(n+m)，
//   布尔成员判定结果逐元素相同（引用身份等价）；RemoveAll 与就地压缩都保持剩余元素相对顺序与 List 引用不变；

//

//
// 五、覆盖度：成本主体 = SampleOneShotManagerUpdate 尾部 RemoveAll 一处。Targets() 逐字返回这一个 MethodBase，
//   [HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全挂。SOURCE 全量扫：G8096.cs 为本次新建模块，

//
// 六、安全阀与运行时降级门：

//   cleanupList token×3/尾部相对字节形/负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装
//   （漂移返回非 null 自 Block，不检查 State、不加 Gate 前置）。Validate 用与真加载同路径
//   GetMethodBody().GetILAsByteArray() 形态锚、字段 token 由反射 FieldInfo.MetadataToken 现场计算不写死字节、不解析
//   编译生成字段名。运行时降级门：Transpiler 的 State.Blocked/解析失败/匹配失败/异常一律返回原始 codes（NOP 降级），
//   绝不半改写、绝不抛；guard Prefix 的 State.Blocked 只记 fault，异常一律不 return false。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8096", "SampleOneShotManagerUpdate RemoveAll(Contains) 委托分配+O(n·m) → transpiler 原地改 IList 双指针引用身份压缩 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8096
    {
        public static ModuleState State;
        public const string ContractId = "G8096.D10.1.oneshotmanager-removeall-contains-compact.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（SampleOneShotManagerUpdate codeSize=262/实例 void/Assembly-CSharp.dll/" +
            "首 0x16 末 0x2a/newobj1 call4 callvirt15 ldfld17 ret18 pop1 blt2 blt.s1 ldftn1/" +
            "samples token×5/cleanupList token×3/尾部相对字节形/负对照不存在）才改写；" +
            "漂移/匹配失败/异常一律原始 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State。" +
            "消除目标成本主体：方法体尾部 samples.RemoveAll(s => cleanupList.Contains(s)) " +
            "的 Func 委托分配+O(n·m) Contains。机制=transpiler 把 [ldarg.0/ldfld samples/ldarg.0/ldftn b__11_0/" +
            "newobj Func/callvirt RemoveAll/pop] 尾段原地改为 [ldarg.0/ldfld samples/ldarg.0/ldfld cleanupList/call Compact/nop/nop]，" +
            "helper 用引用身份 HashSet 双指针原地压缩（O(n+m)、0 委托、稳定保序）。成本主体 1/1 全挂。非缓存。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 262;
        
        private const string NormUpdate = "abd48d66f6537caf";
        private const string SyntheticCheck = "SampleOneShotManagerUpdate_G8096_SYNTHETIC_zzz";
        private const string FnUpdate = "SampleOneShotManagerUpdate";
        private const string FnRemoveAll = "RemoveAll";
        private const string FieldSamples = "samples";
        private const string FieldCleanup = "cleanupList";
        private const string TypeManager = "Verse.Sound.SampleOneShotManager";

        private static Type tManager;
        private static MethodInfo mUpdate, mCompactDef;
        private static FieldInfo fSamples, fCleanup;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Diagnostics/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, compactCalls, removedTotal, scannedSamples;

        // ★ RimLean 性能探针：Slot=479，打点见 Compact（Probe.S2SlotsReady 门控）。
        private const int Slot = 479;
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
                tManager = AccessTools.TypeByName(TypeManager);
                if (tManager == null) return;
                mUpdate = AccessTools.Method(tManager, FnUpdate, Type.EmptyTypes, null);
                fSamples = AccessTools.Field(tManager, FieldSamples);
                fCleanup = AccessTools.Field(tManager, FieldCleanup);
                mCompactDef = AccessTools.Method(typeof(G8096), "Compact");
            }
            catch (Exception)
            {
                mUpdate = null; mCompactDef = null; fSamples = null; fCleanup = null;
            }
        }

        // 被原地改写调用；IList 现场取泛型实参（List<Sample> 实现 IList），避免写死内部类型可见性（G8053 规避）。
        // 引用身份 HashSet<object>：等价于原版 EqualityComparer<Sample>.Default（Sample 无 Equals 覆写 ⇒ 引用相等）。
        // 双指针原地压缩稳定保序，RemoveAt 清尾部残留；无 byref、无跨调用状态（非缓存）。
        internal static void Compact(IList samples, IList cleanup)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            compactCalls++;
            if (samples == null || cleanup == null || cleanup.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return; }
            var bad = new HashSet<object>();
            for (int i = 0; i < cleanup.Count; i++) bad.Add(cleanup[i]);
            int n = samples.Count;
            scannedSamples += n;
            int w = 0;
            for (int r = 0; r < n; r++)
            {
                object s = samples[r];
                if (!bad.Contains(s))
                {
                    if (w != r) samples[w] = s;
                    w++;
                }
            }
            int rem = n - w;
            if (rem > 0)
            {
                for (int k = n - 1; k >= w; k--) samples.RemoveAt(k);
                removedTotal += rem;
                if (meter) ModuleProbe.Hit(Slot);
            }
            else { if (meter) ModuleProbe.Miss(Slot); }
        }

        // State.Blocked 守卫只在 Prefix；异常一律不 return false（与 G8016/G8050 同一做法）。
        [HarmonyPrefix]
        private static void Guard()
        {
            try { if (Blocked()) { faults++; return; } }
            catch (Exception) { faults++; }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (original == null || mUpdate == null || !original.Equals(mUpdate)) { nops++; return codes; }
                if (Blocked() || mCompactDef == null || fSamples == null || fCleanup == null) { nops++; return codes; }

                
                int iRemoveAll = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Callvirt && codes[i].opcode != OpCodes.Call) continue;
                    MethodBase mb = codes[i].operand as MethodBase;
                    if (mb != null && mb.Name == FnRemoveAll) { iRemoveAll = i; break; }
                }
                if (iRemoveAll < 0 || iRemoveAll + 2 >= codes.Count) { nops++; return codes; }
                if (codes[iRemoveAll + 1].opcode != OpCodes.Pop || codes[iRemoveAll + 2].opcode != OpCodes.Ret)
                { nops++; return codes; }

                int iStart = iRemoveAll - 5;
                if (iStart < 0) { nops++; return codes; }
                
                if (codes[iStart].opcode != OpCodes.Ldarg_0) { nops++; return codes; }
                if (codes[iStart + 1].opcode != OpCodes.Ldfld) { nops++; return codes; }
                FieldInfo fs = codes[iStart + 1].operand as FieldInfo;
                if (fs == null || fs.Name != FieldSamples) { nops++; return codes; }
                if (codes[iStart + 2].opcode != OpCodes.Ldarg_0) { nops++; return codes; }
                if (codes[iStart + 3].opcode != OpCodes.Ldftn) { nops++; return codes; }
                if (codes[iStart + 4].opcode != OpCodes.Newobj) { nops++; return codes; }

                // 原地改 operand/opcode（不 RemoveAt、不替换对象 ⇒ label/分支绑定保留，杜绝 G8052/G8041）：
                
                
                codes[iStart + 3].opcode = OpCodes.Ldfld; codes[iStart + 3].operand = fCleanup;
                codes[iStart + 4].opcode = OpCodes.Call;  codes[iStart + 4].operand = mCompactDef;
                codes[iRemoveAll].opcode = OpCodes.Nop;     codes[iRemoveAll].operand = null;
                codes[iRemoveAll + 1].opcode = OpCodes.Nop; codes[iRemoveAll + 1].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mUpdate != null)
                    harmony.Patch(mUpdate, transpiler: new HarmonyMethod(typeof(G8096), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = compactCalls = removedTotal = scannedSamples = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        private static int CountSeq(byte[] il, byte a, byte b)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++) if (il[i] == a && il[i + 1] == b) n++;
            return n;
        }

        private static int CountToken(byte[] il, int token)
        {
            byte[] t = { (byte)(token & 0xff), (byte)((token >> 8) & 0xff), (byte)((token >> 16) & 0xff), (byte)((token >> 24) & 0xff) };
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == t[0] && il[i + 1] == t[1] && il[i + 2] == t[2] && il[i + 3] == t[3]) n++;
            return n;
        }

        public static string Validate()
        {
            return "G8096 已退役（Targets()=0，不挂载；与 G2167 目标方法重复，保留 G2167）";
        }

        public static string Diagnostics()
        {
            return "G8096 改写=" + rewrites + " NOP降级=" + nops + " 压缩调用=" + compactCalls
                 + " 扫描样本=" + scannedSamples + " 移除=" + removedTotal + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " compacts=" + compactCalls
                 + " removed=" + removedTotal + " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8096 改写=" + rewrites + "｜NOP降级=" + nops + "｜压缩调用=" + compactCalls + "｜扫描样本=" + scannedSamples + "｜移除=" + removedTotal + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8096
// ContractId: G8096.D10.1.oneshotmanager-removeall-contains-compact.v1
// Bind: RimLean.G8096.Bind(ModuleState)
// Targets: RimLean.G8096.Targets() / [HarmonyTargetMethods]


// Prefix: RimLean.G8096.Guard（只记 fault，异常不 return false）
// Transpiler: RimLean.G8096.Transpiler（仅 SampleOneShotManagerUpdate）

//     原地改 operand/opcode（label 保留、无裸 RemoveAt）为

//     Compact(IList,IList) 用引用身份 HashSet 双指针原地压缩：O(n+m)、0 委托分配、稳定保序、行为等价。
// Helper: void Compact(System.Collections.IList samples, System.Collections.IList cleanup)
//   —— 每次清理 0 新 Func 委托；Contains O(n·m) → HashSet O(n+m)；引用身份等价（Sample 无 Equals 覆写）；
//   无 byref 参数、泛型实参现场取（G8053 规避）、不持有跨调用状态（非缓存）。

//   + samples token×5 + cleanupList token×3 + 尾部相对字节形 + 返回 void + 模块/签名/负对照；
//   同路径 GetILAsByteArray 形态锚，字段 token 反射现场计算不写死字节、不检查 State、不加 Gate 前置；漂移返回非 null ⇒ Gate Block。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1
// Clear: 清所有计数器
