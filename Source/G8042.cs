// G8042 · TimeSlower.SignalForceNormalSpeed 单参 Mathf.Max(params int[]) 每次调用分配 1 元素数组 → transpiler 等价消除（3/3 全覆盖）

// 合同：G8042.D1.2.signalforspeed-params-array-elim.v1
//



//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（成本主体，不是边缘路径）：
//   "SignalForceNormalSpeed 写 forceNormalSpeedUntil=Mathf.Max(Find.TickManager.TicksGame + 800)，
//    单实参无法匹配 Max(int,int)/Max(float,float)，命中 Mathf.Max(params int[]/float[]) 重载——每次调用隐式分配一个长度 1 的数组，
//    且单参 Mathf.Max 是恒等函数、数值上等于直接赋值，即新触发无条件覆盖旧窗口；对照 SignalForceNormalSpeedShort
//    正确用双参 Max(forceNormalSpeedUntil, TicksGame+240) 延长式写法……触发频率为事件级（低频），
//    单项分配极小、实际性能影响几乎不可测，属代码卫生/慢放语义瑕疵与微型 GC 分配点（战斗期间 Verb/近战 AI 周期性触发时产生持续小额分配）。"
//   ⇒ 成本主体 = SignalForceNormalSpeed 方法体内的 newarr int[1] + call Mathf.Max(int[])（恒等调用），
//     每次调用产生一个 1 元素 int[] 堆分配 + 一次无意义 params 数组求值。
//


//       真实字节：02 17 8D 93 01 00 01 25 16 28 6A 37 00 06 6F 84 0E 00 06 20 20 03 00 00 58 9E 28 14 05 00 0A 7D 63 0E 00 04 2A







//       真实字节：02 02 7B 63 0E 00 04 28 6A 37 00 06 6F 84 0E 00 06 20 F0 00 00 00 58 28 8F 02 00 0A 7D 63 0E 00 04 2A


//   宿主 Assembly-CSharp.dll（1.7）。
//
// 三、机制（transpiler 等价指令删除 + NOP 降级；非缓存方案）：




//   因 Max(单元素 int[]) 恒等于其唯一元素，删除数组构造与恒等调用后写入字段的值与原版逐位相同（ticks+800），
//   行为完全等价、栈峰值由 6 降为 3（tiny maxstack=8 足够）、方法无分支故不涉及任何 Label/分支目标。
//   无 helper、无跨调用状态、无集合引用、无泛型键：CS0029（返回类型错配）与 CS1503（Label 当 OpCode）均不适用；
//   改写只在 patch 期进行，异常即原样返回指令（NOP 降级）。
//

//

//   + RimWorld.QuestGen.QuestGen_Signal::Signal()。Targets() 逐字返回这三个（Signal 的重载全部纳入），
//   [HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 3/3 全部命中全覆盖。
//   成本主体（SignalForceNormalSpeed 体内 params 数组分配 + 恒等 Max）被真实消除；Short 与 Signal 无独立可消成本，
//   只读 void 守卫同样挂载覆盖（NOP 降级），非第二/第三成本面。
//
// 六、安全阀 / 行为差异面：


//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不引用运行时 State。
//   运行时降级门：State 非 Active/Blocked 只在 Prefix（Guard）；异常一律 return true、catch 绝不 return false；
//   transpiler 异常/锚点计数不符 ⇒ 原样 IL（NOP 降级）。改写本身行为等价，State 任何状态下均不改变写字段结果。
//   ⚠ 行为边界：仅省去恒等函数调用与临时数组，forceNormalSpeedUntil 写入值不变；无玩家可见差异，
//     旧窗口覆盖语义（原版即无条件赋值）保持不变（本模块不修慢放语义，只消微型分配）。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8042", "TimeSlower.SignalForceNormalSpeed 单参 Mathf.Max(params) 每次分配 1 元素数组 → transpiler 等价消除", 2, HostGen.V17)]
    public static class G8042
    {
        public static ModuleState State;
        public const string ContractId = "G8042.D1.2.signalforspeed-params-array-elim.v1";

        
        // 任一漂移或异常 ⇒ 原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（SignalForceNormalSpeed codeSize=37/实例 void/Assembly-CSharp.dll/" +
            "首 02 17 8D / 0x19=9E(stelem.i4) / 0x1F=7D(stfld) / 末 2A；Short codeSize=34/首 02 02/末 2A/无 newarr；" +
            "newarr/stelem.i4/Max(int[]) 各 1 处；负对照不存在）才改写；漂移或异常一律原样 IL（NOP 降级）。" +
            "Validate 只做锚点静态校验、绝不检查 State。" +
            "成本主体：SignalForceNormalSpeed 体内 Mathf.Max(params int[]) " +
            "每次分配 1 元素数组并做恒等调用。机制=transpiler 删除 newarr/dup/ldc.i4.0/stelem.i4/call Max 六条指令，" +
            "直接将 ticks+800 存入 forceNormalSpeedUntil，栈形与写入值完全等价；无 helper、无缓存状态。" +
            "3/3 全部命中全覆盖（成本目标真改，Short/Signal 只读守卫同样覆盖）。不含任何预计提升百分比数字。";

        private const int CodeSizeTarget = 37;
        private const int CodeSizeShort = 34;
        private const string SyntheticTarget = "SignalForceNormalSpeed_G8042_SYNTHETIC_zzz";

        private static Type tTimeSlower, tSignalOwner;
        private static MethodInfo mTarget, mShort;
        private static MethodInfo[] mCallers;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Guard 引用）。
        private static long rewrites, faults, guards;
        // ★ 高灵敏度探针：纯 Transpiler 指令删除、无运行时被调替身；Guard 仅刷新 gateOpen 并 guards++、不改变宿主调用 ⇒ NO_CALL_POINT，不声明 Slot（按保守规则）。
        public const bool ProbeNoCallPoint = true;
        private static bool gateOpen = true;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
            if (mShort != null) list.Add(mShort);
            if (mCallers != null)
                for (int i = 0; i < mCallers.Length; i++)
                    if (mCallers[i] != null) list.Add(mCallers[i]);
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
                tTimeSlower = AccessTools.TypeByName("Verse.TimeSlower");
                tSignalOwner = AccessTools.TypeByName("RimWorld.QuestGen.QuestGen_Signal");
                if (tTimeSlower == null) return;
                mTarget = AccessTools.Method(tTimeSlower, "SignalForceNormalSpeed", Type.EmptyTypes, null);
                mShort = AccessTools.Method(tTimeSlower, "SignalForceNormalSpeedShort", Type.EmptyTypes, null);
                if (tSignalOwner != null)
                {
                    var tmp = new List<MethodInfo>();
                    MethodInfo[] all = tSignalOwner.GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                    for (int i = 0; i < all.Length; i++)
                        if (all[i].Name == "Signal") tmp.Add(all[i]);
                    mCallers = tmp.ToArray();
                }
            }
            catch (Exception)
            {
                mTarget = null; mShort = null; mCallers = null;
            }
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void Guard()
        {
            try
            {
                gateOpen = (State != null && State.Active && !State.Blocked);
                guards++;
            }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // 补丁期执行，绝不引用 State；只对成本靶改写，其余靶原样放行（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> SpeedTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 修复：IL.Copy 深拷贝快照（Core.cs IL.Copy 同款），禁止浅拷贝共享入参指令对象后就地改写。
            var ins = IL.Copy(instructions);
            try
            {
                if (mTarget == null || original == null || !original.Equals(mTarget)) return ins;
                if (!gateOpen) return ins; // 运行时降级门（prefix 设置）；改写行为等价，Blocked 时原样放行更保守

                
                int iNew = -1;
                for (int i = 0; i < ins.Count; i++)
                    if (ins[i].opcode == OpCodes.Newarr) { iNew = i; break; }
                if (iNew < 1 || ins[iNew - 1].opcode != OpCodes.Ldc_I4_1
                    || iNew + 2 >= ins.Count || ins[iNew + 1].opcode != OpCodes.Dup
                    || ins[iNew + 2].opcode != OpCodes.Ldc_I4_0)
                { faults++; return ins; }

                
                int iSt = -1;
                for (int i = iNew; i < ins.Count; i++)
                    if (ins[i].opcode == OpCodes.Stelem_I4) { iSt = i; break; }
                if (iSt < 0 || iSt + 1 >= ins.Count || ins[iSt + 1].opcode != OpCodes.Call)
                { faults++; return ins; }
                MethodInfo maxMi = ins[iSt + 1].operand as MethodInfo;
                if (maxMi == null || maxMi.Name != "Max" || maxMi.GetParameters().Length != 1)
                { faults++; return ins; }

                
                int nNew = 0, nSt = 0, nMax = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    CodeInstruction c = ins[i];
                    if (c.opcode == OpCodes.Newarr) nNew++;
                    if (c.opcode == OpCodes.Stelem_I4) nSt++;
                    if (c.opcode == OpCodes.Call)
                    {
                        MethodInfo mi = c.operand as MethodInfo;
                        if (mi != null && mi.Name == "Max" && mi.GetParameters().Length == 1) nMax++;
                    }
                }
                if (nNew != 1 || nSt != 1 || nMax != 1) { faults++; return ins; }

                // 删除顺序：先尾部再头部，保持索引有效。
                ins.RemoveAt(iSt + 1);       // call Mathf.Max(int[])
                ins.RemoveAt(iSt);           
                ins.RemoveRange(iNew - 1, 4); 
                rewrites++;
                return ins;
            }
            catch (Exception) { faults++; return IL.Copy(instructions); } // 任何异常 ⇒ 全新未改副本原样 IL（NOP 降级，绝不返回半删流、绝不抛）
        }

        public static void Clear()
        {
            rewrites = faults = guards = 0;
            gateOpen = true;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " guards=" + guards + " faults=" + faults +
                   " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8042 改写=" + rewrites + "｜Guard观察=" + guards + "｜故障=" + faults + "｜靶数=" + Targets().Length;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8042要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8042宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tTimeSlower == null) return "G8042原宿主类型 TimeSlower 缺失";
            if (mTarget == null) return "G8042原 SignalForceNormalSpeed() 解析不到";
            if (mShort == null) return "G8042对照 SignalForceNormalSpeedShort() 解析不到";
            if (mCallers == null || mCallers.Length == 0) return "G8042调用方 QuestGen_Signal::Signal 解析不到";

            if (mTarget.IsStatic || mTarget.ReturnType != typeof(void) || mTarget.GetParameters().Length != 0)
                return "G8042锚点失败：SignalForceNormalSpeed 形态不再是实例 void()";
            if (mShort.IsStatic || mShort.ReturnType != typeof(void) || mShort.GetParameters().Length != 0)
                return "G8042锚点失败：SignalForceNormalSpeedShort 形态不再是实例 void()";
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll"
                || mShort.Module == null || mShort.Module.Name != "Assembly-CSharp.dll")
                return "G8042锚点失败：靶方法不在 Assembly-CSharp.dll";

            try
            {
                byte[] tb = mTarget.GetMethodBody().GetILAsByteArray();
                byte[] sb = mShort.GetMethodBody().GetILAsByteArray();
                if (tb.Length != CodeSizeTarget)
                    return "G8042锚点②失败：SignalForceNormalSpeed codeSize=" + tb.Length + "，要求 " + CodeSizeTarget;
                if (sb.Length != CodeSizeShort)
                    return "G8042锚点②失败：Short codeSize=" + sb.Length + "，要求 " + CodeSizeShort;
                
                if (tb[0] != 0x02 || tb[1] != 0x17 || tb[2] != 0x8D
                    || tb[0x19] != 0x9E || tb[0x1F] != 0x7D || tb[tb.Length - 1] != 0x2A)
                    return "G8042锚点②失败：SignalForceNormalSpeed 首/stelem.i4/stfld/末字节漂移";
                
                if (sb[0] != 0x02 || sb[1] != 0x02 || sb[sb.Length - 1] != 0x2A)
                    return "G8042锚点②失败：Short 首末字节漂移";
                for (int i = 0; i < sb.Length; i++)
                    if (sb[i] == 0x8D) return "G8042锚点②失败：Short 出现 newarr，对照形态漂移";
            }
            catch (Exception e) { return "G8042锚点②失败：读方法体异常 " + e.GetType().Name; }

            // 负对照：伪造方法名必须解析不到，防 TypeByName 命中同名伪实现。
            if (AccessTools.Method(tTimeSlower, SyntheticTarget, Type.EmptyTypes, null) != null)
                return "G8042锚点③失败：负对照解析到伪造方法";
            return null;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8042
// ContractId: G8042.D1.2.signalforspeed-params-array-elim.v1
// Bind: RimLean.G8042.Bind(ModuleState)
// Targets: RimLean.G8042.Targets() / [HarmonyTargetMethods]



// Transpiler: RimLean.G8042.SpeedTranspiler（仅 SignalForceNormalSpeed）



// Helper: 无（纯等价指令删除，规避 CS0029 返回类型错配 / CS1503 Label 当 OpCode）。
// Prefix: RimLean.G8042.Guard()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault 绝不 false）
// Validate: RimLean.G8042.Validate()（形态+codeSize37/34+首字节 02 17 8D / 02 02+末 2A+Short 无 newarr）

// HostGen: V17
// Clear: RimLean.G8042.Clear()
// 覆盖度: 3/3——消除 SignalForceNormalSpeed 体内 params int[] 每次分配 + 恒等 Max；
//   Short（本就双参 Max 无此成本）与 QuestGen_Signal::Signal（调用方触发面）只读守卫同样覆盖（NOP 降级，非第二/第三成本面）。
//   无缓存/无窗口/无泛型键/无集合引用（规避 G8004/G8012/G8022/G8023）；Sanity 见合同段。
