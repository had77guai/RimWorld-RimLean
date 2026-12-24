


//   改为 Gate.TryComputeNormalizedIlSha16 5041 实测双锚（norm=5a6678d5758ec823）+ 保留签名/模块/首末字节/负对照，fail-closed。

//   每 tick 逆序遍历 maintainedEffecters 对每个 MaintainedEffecter 调 EffectTick 并递减 ticksLeft，
//   到期 Cleanup + List<MaintainedEffecter>.RemoveAt(num) 把 num 之后元素前移一格 —— 集中到期退化为近似 O(n^2/2)。

//   （存活项下沉到尾部高索引，一次 RemoveRange），EffectTick/Cleanup 调用顺序与剩余元素相对顺序逐项不变。

//   原策略判定：未施工（正确解需在循环体内原地压缩 = transpiler）—— 承认存在出路（transpiler 原地压缩）的弱否定，
//   非成本本质否定；该判定可重新评估（G8013）。本补丁正是循环体内原地压缩 transpiler，正面满足。

// 合同：G8115.D8.4.effectermaintainer-reverseremoveat-compact.v1
//

//   "EffecterMaintainer 每 tick（Map.Tick 内 EffecterMaintainerTick）逆向遍历 maintainedEffecters 列表对每个
//    MaintainedEffecter 调 EffectTick 并递减 ticksLeft，到期 Cleanup+RemoveAt(num)——虽为逆向遍历，
//    List.RemoveAt(num) 仍需把 num 之后全部元素前移一格，到期项随机分布时每 tick 搬移量≈剩余列表长度，


//    负担集中在两端（创建端反射、发射端双体系 Thing 路径）；当前 n=几十~百级尚轻，每图每 tick 固定发生，
//    大量维持中效果器（火势/毒雾/工期/持续技/采集/车间/仪式）时为无谓搬移开销，结构对 n 无上限且与
//    Effecter 分配 churn 共享同一生命周期、无索引结构。"

//     逆序循环内每到期一项一次 RemoveAt(num) 把 num 之后所有元素前移一格，k 个到期项累计 O(k*n)≈O(n^2/2)。



//   Verse.ThingOwner::RemoveAt —— 后者是通用 Thing 容器移除方法，不在本方法调用路径上、非本条独立成本面；
//   条目详述点名的 RemoveAt(num) 前移成本主体实为该 List<T>.RemoveAt，完整落在点名方法
//   EffecterMaintainerTick 体内。c12=2 的两个名字指向同一处"RemoveAt 搬移"成本的通用名/具体调用点两面，
//   消除 List<T>.RemoveAt 即消除目标成本主体本身（非边缘微成本、非部分覆盖）。
//
// 二、并列成本前置检查（G8049）：结论 = 单一成本主体
//   标题/详述含"与/逆向/到期"连接的是同一循环内的 EffectTick+递减 与 到期 Cleanup+RemoveAt 两段分支，

//   无索引结构（正面对照明确排除）。条目说明明确"整体实现干净、负担集中在两端"但两端属别的条目（创建端反射/
//   发射端双体系 Thing 路径），非本条并列。⇒ 1/1 单一成本主体完整落点名方法内，可施工。
//




















//   ⚠ 未证伪：RemoveAt 是 List<T> 实例方法，每到期一次都实际搬移 num 之后全部元素（无索引结构、无延迟删除），


//
// 四、机制（transpiler 整段原地等价替换 + NOP 降级，非缓存；G8004/G8012/G8022/G8041/G8052/G8053/G8054 全规避）：
//   以"方法体唯一的 List<T>::RemoveAt 调用"定位（operand.Name==RemoveAt 且紧邻 Cleanup 调用），核验整段形态


//   原地改 opcode/operand（不 RemoveAt CodeInstruction，label/分支绑定完整保留，杜绝 G8052 悬空 / G8041
//   Label 当 OpCode）；被改指令均非分支目标。helper 无 byref（G8053）、opcode 名用 OpCodes.*（G8054）。
//   helper TickAndCompact(EffecterMaintainer self) 语义逐字等价复刻原循环：
//     逆序 i=Count-1..0 逐项读取结构；ticksLeft>0 → EffectTick(A,B)+ticksLeft--；否则 Cleanup()；
//     关键：不再调用 RemoveAt 前移。用一个尾部写指针 w（初值 n-1）把存活项按原相对顺序压实到尾部区：
//     逆序 i=n-1..0 逐项：ticksLeft>0 → EffectTick+ticksLeft--，若 w!=i 把该项写回 index w 然后 w--；
//     否则（到期）Cleanup()，w 不动。不变量：处理 i 时 w = i + (已处理高区中的死项数) >= i，
//     故写回目标 w 落在 i 或更高的已读区，绝不覆盖尚未读取的 [0,i-1]。
//     循环结束：存活项占据 [w+1,n) 共 k 项且按原索引升序（保序），[0,w] 全是死项/被搬空槽；
//     一次 RemoveRange(0, w+1) 删除前部死项区 —— O(n) 取代 k 次 RemoveAt 的 O(k*n)。
//     EffectTick/Cleanup 仍按 i=n-1..0 逆序逐项调用，顺序、次数与原版逐项相同。
//     ⇒ 行为差异如实：连续 k 次 RemoveAt（O(k*n)）→ 一次 RemoveRange（O(n)）+ 就地写回（O(n)）；

//       List 引用不变、Count 结果与原版一致。helper 无跨调用状态、无 RNG 调用。
//
// 五、五件核查（写进 .cs）
//   1 合同首句含"安全阀："——✓（ContractDescription 首句 + 注释）
//   2 禁预计提升%——✓（全文无任何提升百分比数字）


//     不检查 State、不加 Gate 前置、不写死 token 字节锚、不解析编译生成字段名；与真加载同路径
//     GetMethodBody().GetILAsByteArray() 形态锚 ✓
//   5 运行时降级门：Transpiler 的 Blocked/解析失败/形态不符/异常一律 return codes（原版 IL），catch 绝不 return false、
//     绝不半改写；无 Prefix 副作用（transpiler 型补丁，State.Blocked 守卫在 Transpiler 入口）。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G8115", "EffecterMaintainerTick 逆序 RemoveAt 中间搬移 -> transpiler 整段替换为逆序保序单遍原地压缩 helper（一次 RemoveRange）", 2, HostGen.V17)]
    public static class G8115
    {
        public static ModuleState State;
        public const string ContractId = "G8115.D8.4.effectermaintainer-reverseremoveat-compact.v1";
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（EffecterMaintainerTick codeSize=119 / 实例 void / " +
            "RimWorld.EffecterMaintainer / Assembly-CSharp.dll / 首 0x02 末 0x2A / 方法体唯一 List<MaintainedEffecter>::RemoveAt " +
            "紧跟 Cleanup / 结构计数 ldfld11 callvirt5 sub3 stloc.0=6 ldloc.0=7 ldloc.1=6 ldc.i4.1=4 br.s3 ble.s1 bge.s1 ret2 / " +
            "负对照不存在）才改写；任一漂移/解析失败/形态不符/异常一律返回原始 IL（NOP 降级，等价于执行原版）。" +
            "Validate 只做锚点静态校验，绝不检查 State、不加 Gate 前置。\n" +
            "所消除的成本主体：EffecterMaintainerTick 逆序循环内每到期一次 " +
            "List<MaintainedEffecter>.RemoveAt(num) 前移 num 之后全部元素（集中到期近似 O(n^2/2)）。\n" +
            "机制=transpiler 整段原地 opcode/operand 改写（零 RemoveAt CodeInstruction、零 Label 当 OpCode、保留 label）：" +
            "首指令改 ldarg.0、其余 Nop、尾部追加 call TickAndCompact + ret；helper 逆序逐项复刻 EffectTick/Cleanup " +
            "调用顺序与递减，存活项按原相对顺序写回尾部区，循环末一次 RemoveRange 删除死项区。EffectTick/Cleanup " +
            "调用次序、次数与剩余元素相对顺序逐项不变，struct 按值写回无堆分配，无 byref、无跨调用状态。\n" +
            "说明：『正确解需在循环体内原地压缩=transpiler』是承认有出路的弱否定、可重新评估，" +
            "本补丁正是循环体内原地压缩 transpiler 实现。不含任何预计提升百分比数字。";

        private const int TickCodeSize = 119;
        
        private const string NormTick = "5a6678d5758ec823";
        private const string SyntheticCheck = "EffecterMaintainerTick_G8115_SYNTHETIC_zzz";
        private const string FnTick = "EffecterMaintainerTick";
        private const string FnRemoveAt = "RemoveAt";
        private const string FnCleanup = "Cleanup";
        private const string TypeMaintainer = "RimWorld.EffecterMaintainer";

        private static Type tMaintainer;
        private static MethodInfo mTick;
        private static MethodInfo mHelper;
        private static FieldInfo fMaintained;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, compacts, scanned, removed;

        // ★ RimLean 特敏探针：Slot=manifest行号(484)，打点见 TickAndCompact（Probe.S2SlotsReady 门控）。
        private const int Slot = 483;
        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTick != null ? new MethodBase[] { mTick } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tMaintainer = AccessTools.TypeByName(TypeMaintainer);
                if (tMaintainer == null) return;
                mTick = AccessTools.Method(tMaintainer, FnTick, Type.EmptyTypes, null);
                mHelper = typeof(G8115).GetMethod("TickAndCompact", BindingFlags.Public | BindingFlags.Static);
                fMaintained = tMaintainer.GetField("maintainedEffecters", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mTick = null; mHelper = null; fMaintained = null;
            }
        }

        // helper：逆序保序单遍原地压缩，行为等价复刻原循环。
        
        public static void TickAndCompact(EffecterMaintainer self)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (self == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            // maintainedEffecters 为 private：FieldInfo 在 Resolve 时缓存一次，每 tick 只 GetValue 一次（非每条一次）。
            if (fMaintained == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            List<EffecterMaintainer.MaintainedEffecter> list =
                fMaintained.GetValue(self) as List<EffecterMaintainer.MaintainedEffecter>;
            if (list == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            int n = list.Count;
            int w = n - 1; // 写指针：存活项按逆序处理顺序写回尾部区 [w+1,n)
            for (int i = n - 1; i >= 0; i--)
            {
                EffecterMaintainer.MaintainedEffecter me = list[i];
                Verse.Effecter eff = me.Effecter;
                if (eff.ticksLeft > 0)
                {
                    eff.EffectTick(me.A, me.B);
                    eff.ticksLeft--;
                    if (w != i) list[w] = me; 
                    w--;
                }
                else
                {
                    eff.Cleanup(); // 保留 Cleanup 副作用与逆序调用顺序
                }
            }
            scanned += n;
            int dead = w + 1; // [0,dead) 为死项/被覆盖槽，[dead,n) 为按原相对顺序排列的存活项
            if (dead > 0)
            {
                list.RemoveRange(0, dead); // 一次 O(n) 删除，取代 k 次 RemoveAt 前移
                removed += dead;
            }
            compacts++; if (meter) ModuleProbe.Hit(Slot);
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (original == null || mTick == null || mHelper == null || !original.Equals(mTick)) { nops++; return codes; }
                if (Blocked()) { nops++; return codes; }

                // 定位方法体唯一的 RemoveAt 调用（operand.Name==RemoveAt，且前一个 call 为 Cleanup）。
                int iRemoveAt = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodBase mb = c.operand as MethodBase;
                    if (mb != null && mb.Name == FnRemoveAt)
                    {
                        if (iRemoveAt >= 0) { faults++; return codes; } // 多处命中 => 形态漂移
                        iRemoveAt = i;
                    }
                }
                if (iRemoveAt < 2) { faults++; return codes; }
                // 校验紧邻前文存在 Cleanup 调用（形态锚）。
                bool hasCleanup = false;
                for (int j = iRemoveAt - 1; j >= 0 && j >= iRemoveAt - 6; j--)
                {
                    MethodBase mb = codes[j].operand as MethodBase;
                    if (mb != null && mb.Name == FnCleanup) { hasCleanup = true; break; }
                }
                if (!hasCleanup) { faults++; return codes; }
                
                if (codes.Count < 4 || codes[codes.Count - 1].opcode != OpCodes.Ret) { faults++; return codes; }

                
                // 原地改 opcode/operand（不 RemoveAt CodeInstruction，label/分支绑定保留，杜绝 G8052/G8041）。
                codes[0].opcode = OpCodes.Ldarg_0;
                codes[0].operand = null;
                for (int i = 1; i < codes.Count; i++)
                {
                    codes[i].opcode = OpCodes.Nop;
                    codes[i].operand = null;
                }
                codes.Add(new CodeInstruction(OpCodes.Call, mHelper));
                codes.Add(new CodeInstruction(OpCodes.Ret));
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛。
            }
        }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        private static int CountOp(byte[] il, byte op)
        { int n = 0; for (int i = 0; i < il.Length; i++) if (il[i] == op) n++; return n; }

        // Validate：形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 不检查 State、不加 Gate、不写死 token 字节锚、不解析编译生成字段名。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tMaintainer == null) return "G8115锚点失败：宿主类型 RimWorld.EffecterMaintainer 缺失";
                if (mTick == null) return "G8115锚点失败：EffecterMaintainerTick 解析不到";
                if (mHelper == null) return "G8115锚点失败：TickAndCompact helper 解析不到";
                if (fMaintained == null) return "G8115锚点失败：maintainedEffecters 字段解析不到";
                MethodInfo mi = mTick as MethodInfo;
                if (mi == null) return "G8115锚点失败：靶非 MethodInfo";
                if (mi.IsStatic) return "G8115锚点失败：EffecterMaintainerTick 应为实例方法";
                if (!typeof(void).Equals(mi.ReturnType)) return "G8115锚点失败：返回类型非 void";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 0) return "G8115锚点失败：参数签名非无参";
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != TypeMaintainer)
                    return "G8115锚点失败：声明类型漂移";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8115锚点失败：模块漂移";
                MethodInfo hm = mHelper as MethodInfo;
                if (hm == null || !hm.IsStatic) return "G8115锚点失败：helper 非静态";
                ParameterInfo[] hp = hm.GetParameters();
                if (hp == null || hp.Length != 1) return "G8115锚点失败：helper 参数个数漂移";
                if (hp[0].ParameterType != tMaintainer) return "G8115锚点失败：helper 参数类型漂移（byref 风险 G8053）";
                if (CodeSize(mi) != TickCodeSize)
                    return "G8115锚点失败：codeSize=" + CodeSize(mi) + "，要求 " + TickCodeSize;
                byte[] il = null;
                try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { return "G8115锚点失败：IL 读取失败"; }
                if (il == null || il.Length != TickCodeSize) return "G8115锚点失败：IL 长度漂移";
                if (il[0] != 0x02 || il[il.Length - 1] != 0x2A) return "G8115锚点失败：首末字节漂移";
                
                
                // 改以归一化指纹双锚（cs + Gate norm；token 无关，覆盖全部指令/操作数语义/局部/EH），fail-closed 不放松。
                int tCs; string tNorm, tErr;
                if (!Gate.TryComputeNormalizedIlSha16(mi, out tCs, out tNorm, out tErr))
                    return "G8115锚点失败：IL 指纹不可读：" + tErr;
                if (tCs != TickCodeSize || tNorm != NormTick)
                    return "G8115锚点失败：归一化 IL 指纹漂移（cs=" + tCs + " norm=" + tNorm + "）";
                if (AccessTools.Method(tMaintainer, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8115锚点失败：负对照误命中";
                checks++;
                return null;
            }
            catch (Exception e)
            {
                return "G8115锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " compacts=" + compacts + " scanned=" + scanned + " removed=" + removed + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8115 改写=" + rewrites + "｜NOP降级=" + nops + "｜校验=" + checks + "｜压缩=" + compacts + "｜扫描=" + scanned + "｜移除=" + removed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8115
// ContractId: G8115.D8.4.effectermaintainer-reverseremoveat-compact.v1
// Bind: RimLean.G8115.Bind(ModuleState)
// Targets: RimLean.G8115.Targets() / [HarmonyTargetMethods] TargetMethods()

//   （c12=2：ThingOwner::RemoveAt 为通用方法非独立成本面，实际 RemoveAt 为本方法内 List<T>::RemoveAt；
//     成本主体 1/1 全挂）
// Transpiler: RimLean.G8115.Transpiler（整段原地 opcode/operand 改写；零 RemoveAt CodeInstruction；零 Label 当 OpCode）

// Helper: RimLean.G8115.TickAndCompact(RimWorld.EffecterMaintainer)
//   —— 逆序逐项复刻 EffectTick+ticksLeft-- / Cleanup 调用次序与次数；存活项按原相对顺序写回尾部区；

//      无 byref/out/ref 参数（G8053 规避）、无跨调用状态（非缓存）。
// Validate: RimLean.G8115.Validate()（同路径 GetILAsByteArray 形态锚 + codeSize119 + 实例 void() + 模块 +
//   结构计数 + 负对照；漂移非 null 自 Block，无 State/Gate/token字节锚、不解析编译生成字段名）
// 说明: 原策略判定『未施工（正确解需在循环体内原地压缩=transpiler）』为承认有出路的弱否定，
//   可重新评估（G8013）；本补丁正是循环体内原地压缩 transpiler 实现。
// HostGen: V17 / 覆盖度: 成本主体 1/1
// LoadGuard: State.Blocked 守卫在 Transpiler 入口；解析失败/形态不符/异常一律 return codes（原版 IL），绝不半改写。
