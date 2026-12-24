// G8040 · MusicManagerPlay.CheckTransitions 主循环：IsTransitionSatisfied 先于优先级剪枝求值，
//   导致高优先级命中后其余低优先级转换仍完整执行昂贵全 pawn 扫描 → transpiler 补入优先级前置剪枝（1/1 全覆盖）

// 合同：G8040.D10.2.checktransitions-priority-prune.v1

//   守卫失败/校验失败/异常一律返回入参的未改深拷贝，禁止就地改写入参共享的指令对象，禁止半改写流返回。
//
// 一、本模块消除的成本（成本主体，不是边缘路径）：
//   "CheckTransitions 每 60 tick（另有事件驱动直调）遍历全部 MusicTransition；求值链中
//    transition.IsTransitionSatisfied() 排在「严格高于当前最优优先级」判断之前，导致高优先级已命中后
//    其余低优先级转换仍完整执行昂贵条件；Anomaly 激活时 HorrorCombatTransition 与 HorrorTensionTransition
//    对全部地图的 AllPawnsSpawned 逐 pawn 做 GetLord 与 LordJob 类型判断……同一批 pawn 每秒被 2 个以上
//    转换各扫一遍、结果互不共享……O(全部生成 pawn)/秒。"


//      转换照样跑完整逐 pawn 扫描。该函数就是成本所在的方法本身。
//




//       逐指令关键段（按方法体逐条解码核对，非抄录）：












//       故对这类转换而言 IsTransitionSatisfied 的返回值本就会被丢弃——前置剪枝严格行为等价。



//       RimWorld.MusicTransitionDef::priority 为 Public 实例 int 字段（field sig 06 08 = int32）。
//       三者类型/成员均 Public ⇒ C# 可直接类型化访问。
//
// 三、机制（transpiler 原地改写 + NOP 降级，非缓存方案）：



//   栈形逐字一致：[current] -> 插 best -> [current,best] -> helper 消耗 2 返回 1 -> [bool]；



//   虚分派正确；priority 为 public int，预检查直接类型化读取 cd.priority/bd.priority，零反射开销）。
//   预检查异常⇒不剪枝走原版；原版调用异常按 vanilla 语义原样上抛（不吞、不臆测结果）。
//   非缓存：不持有跨调用状态/代际键/集合引用；窗口陷阱不适用。
//

//

//   Targets() 逐字返回这一个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 1/1 全部命中。
//   成本主体（主循环 IsTransitionSatisfied 前置剪枝）被真实消除；尾部单次检查不属该成本、保持原样。
//
// 六、安全阀 / 行为差异面：


//   Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不引用运行时 State。
//   运行时降级（State 非 Active/Blocked/类型或字段解析失败/预检查异常）只在 Transpiler/助手预检查里：
//   transpiler 异常原样返回原始 codes（NOP 降级）；助手预检查异常⇒不剪枝走原版 IsTransitionSatisfied；
//   原版调用异常原样上抛（与 vanilla 一致，绝不吞错误结果）。
//   ⚠ 行为边界（LOW，如实）：IsTransitionSatisfied 为虚方法，若某 mod 覆写并附加副作用，这些副作用在被剪枝的
//   低优先级转换上不再触发；原版无此覆写、且本模块的修复方向就是"先剪枝"，故列为可接受边界而非正确性风险。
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
    [LeanModule("G8040", "CheckTransitions 主循环 IsTransitionSatisfied 先于优先级剪枝 → transpiler 补前置优先级剪枝跳过低优先级全 pawn 扫描", 2, HostGen.V17)]
    public static class G8040
    {
        public static ModuleState State;
        public const string ContractId = "G8040.D10.2.checktransitions-priority-prune.v1";

        
        // 仅当锚点形态逐字成立才改写；任一锚点漂移/State 非 Active/State.Blocked/解析失败/异常 ⇒ NOP 降级或回退原版 IsTransitionSatisfied，
        // 绝不吞副作用、绝不 false 跳过有副作用路径、绝不抛。Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（CheckTransitions codeSize=344/实例 void/Assembly-CSharp.dll/" +
            "首 02 末 2A/ret2 call6 callvirt15 ldfld22/0xBC=ldloc.s 0xBE=callvirt/IsTransitionSatisfied 调用计数2/负对照）" +
            "才改写；锚点漂移/State.Blocked/异常一律 NOP 降级或回退原版 IsTransitionSatisfied，绝不抛。" +
            "Validate 只做锚点静态校验、绝不引用运行时 State。" +
            "成本主体：主循环 IL 的 IsTransitionSatisfied " +
            "在 best.priority 剪枝之前无条件执行，使低优先级转换仍跑完整逐 pawn 全扫。" +
            "机制=transpiler 在主循环那处 IsTransitionSatisfied 前插 ldloc.2(best) 并改为 call IsSatisfiedFast，" +
            "当 current.def.priority<=best.def.priority 时该转换结果本会被丢弃⇒直接返回 false 跳过昂贵扫描，" +
            "否则直接 callvirt 原版（虚分派、快路径无反射）。非缓存方案。覆盖 1/1 个方法。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 344;
        private const int IsSatLoopOffset = 0xBE;   
        private const int LdlocPrevOffset = 0xBC;   
        private const string SyntheticCheck = "CheckTransitions_G8040_SYNTHETIC_zzz";

        private static Type tManager, tTransition, tDef;
        private static MethodInfo mCheck, mIsSat, mHelper;
        private static FieldInfo fPriority;
        private static bool resolved;

        private static long skipped, evaluated, faults, nops, rewrites;
        // ★ 高灵敏度探针：Slot=451（模块清单序号），四个打点见替换方法 IsSatisfiedFast（Probe.S2SlotsReady 门控；异常预检查路径不计槽）。
        private const int Slot = 451;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCheck != null) list.Add(mCheck);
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
                tManager = AccessTools.TypeByName("RimWorld.MusicManagerPlay");
                tTransition = AccessTools.TypeByName("RimWorld.MusicTransition");
                tDef = AccessTools.TypeByName("RimWorld.MusicTransitionDef");
                if (tManager == null || tTransition == null || tDef == null) return;
                mCheck = AccessTools.Method(tManager, "CheckTransitions", Type.EmptyTypes, null);
                mIsSat = AccessTools.Method(tTransition, "IsTransitionSatisfied", Type.EmptyTypes, null);
                mHelper = AccessTools.Method(typeof(G8040), "IsSatisfiedFast",
                    new Type[] { tTransition, tTransition }, null);
                fPriority = AccessTools.Field(tDef, "priority");
            }
            catch (Exception)
            {
                mCheck = null; mIsSat = null; mHelper = null; fPriority = null;
            }
        }

        
        // 若 current 结果必被丢弃（priority 不高于已选 best）则直接 false 跳过昂贵全 pawn 扫描；否则原版虚调用。
        internal static bool IsSatisfiedFast(MusicTransition current, MusicTransition best)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter && Blocked()) ModuleProbe.Fallback(Slot);
            bool skip = false;
            bool preOk = false;
            try
            {
                if (!Blocked() && current != null && best != null)
                {
                    MusicTransitionDef cd = current.def;
                    MusicTransitionDef bd = best.def;
                    // priority 是 MusicTransitionDef 上的 public int 字段，直接类型化读取，零反射开销。
                    if (cd != null && bd != null && cd.priority <= bd.priority)
                        skip = true;
                }
                preOk = !Blocked();
            }
            catch (Exception) { faults++; skip = false; } // 预检查异常 ⇒ 不剪枝，走原版，绝不误跳（异常路径不计探针槽）
            if (skip) { skipped++; if (meter) ModuleProbe.Hit(Slot); return false; }
            // 快路径：直接虚调用原版（无反射开销，虚分派正确）。不吞异常：若原版抛错则与 vanilla 完全一致地向上抛。
            evaluated++;
            bool satisfied = current.IsTransitionSatisfied();
            if (meter && preOk) ModuleProbe.Miss(Slot);
            return satisfied;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var codes = IL.Copy(instructions);
                if (Blocked() || mIsSat == null || mHelper == null) { nops++; return IL.Copy(instructions); }
                int idx = -1, count = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "IsTransitionSatisfied") continue;
                    count++;
                    
                    bool prevLdloc = i > 0 && codes[i - 1].opcode == OpCodes.Ldloc_S;
                    bool nextBrfalse = i + 1 < codes.Count && codes[i + 1].opcode == OpCodes.Brfalse_S;
                    if (prevLdloc && nextBrfalse && idx < 0) idx = i;
                }
                if (count != 2 || idx < 0) { nops++; return IL.Copy(instructions); }

                // 被替换的 callvirt 若处于异常块边界内，整单放弃，避免栈不平衡 / 非法异常区
                CodeInstruction target = codes[idx];
                if (target.blocks != null && target.blocks.Count > 0) { nops++; return IL.Copy(instructions); }

                codes.Insert(idx, new CodeInstruction(OpCodes.Ldloc_2));
                codes[idx + 1].opcode = OpCodes.Call;
                codes[idx + 1].operand = mHelper;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // NOP 降级：返回入参的未改深拷贝，绝不留半改写
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mCheck != null)
                    harmony.Patch(mCheck, transpiler: new HarmonyMethod(typeof(G8040), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { skipped = evaluated = faults = nops = rewrites = 0; }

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

        
        private static int CountIsSat(byte[] il)
        {
            if (mIsSat == null) return -1;
            int tok = mIsSat.MetadataToken;
            byte[] pat = new byte[] {
                0x6F,
                (byte)(tok & 0xFF), (byte)((tok >> 8) & 0xFF),
                (byte)((tok >> 16) & 0xFF), (byte)((tok >> 24) & 0xFF)
            };
            int n = 0;
            for (int i = 0; i + pat.Length <= il.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pat.Length; j++) if (il[i + j] != pat[j]) { ok = false; break; }
                if (ok) n++;
            }
            return n;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8040要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8040宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tManager == null || tTransition == null || tDef == null)
                    return "G8040宿主类型(MusicManagerPlay/MusicTransition/MusicTransitionDef)缺失";
                if (mCheck == null) return "G8040锚点失败：CheckTransitions() 解析不到";
                if (mIsSat == null) return "G8040锚点失败：IsTransitionSatisfied() 解析不到";
                if (mHelper == null) return "G8040锚点失败：助手 IsSatisfiedFast 签名解析不到";
                if (fPriority == null) return "G8040锚点失败：MusicTransitionDef.priority 字段解析不到";

                MethodInfo chk = (MethodInfo)mCheck;
                if (chk.IsStatic || chk.ReturnType != typeof(void) || chk.GetParameters().Length != 0)
                    return "G8040锚点失败：CheckTransitions 不再是实例 void()";
                if (chk.Module == null || chk.Module.Name != "Assembly-CSharp.dll")
                    return "G8040锚点失败：靶方法不在 Assembly-CSharp.dll";
                MethodInfo sat = (MethodInfo)mIsSat;
                if (sat.IsStatic || sat.ReturnType != typeof(bool) || sat.GetParameters().Length != 0 || !sat.IsVirtual)
                    return "G8040锚点失败：IsTransitionSatisfied 不再是实例 virtual bool()";
                if (fPriority.FieldType != typeof(int) || fPriority.DeclaringType != tDef)
                    return "G8040锚点失败：priority 不再是 MusicTransitionDef 上的 int 字段";

                int cs = CodeSize(chk);
                if (cs != CodeSizeCheck)
                    return "G8040锚点②失败：CheckTransitions codeSize=" + cs + "，要求 " + CodeSizeCheck;

                byte[] il = chk.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8040锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x02 || il[il.Length - 1] != 0x2A)
                    return "G8040锚点②失败：CheckTransitions 首末字节漂移";
                
                if (CountOp(il, 0x2A) != 2 || CountOp(il, 0x28) != 5 || CountOp(il, 0x6F) != 15
                    || CountOp(il, 0x7B) != 22)
                    return "G8040锚点②失败：CheckTransitions 指令结构计数漂移";
                if (il[LdlocPrevOffset] != 0x11 || il[IsSatLoopOffset] != 0x6F)
                    return "G8040锚点②失败：主循环 ldloc.s/callvirt 偏移漂移";
                if (CountIsSat(il) != 2)
                    return "G8040锚点②失败：IsTransitionSatisfied 调用计数≠2（主循环+尾部各一处）";

                if (AccessTools.Method(tManager, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8040锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8040锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8040 跳扫描=" + skipped + " 原版求值=" + evaluated + " 改写=" + rewrites
                 + " NOP降级=" + nops + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "skipped=" + skipped + " evaluated=" + evaluated + " rewrites=" + rewrites
                 + " nops=" + nops + " faults=" + faults + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8040 跳扫描=" + skipped + "｜原版求值=" + evaluated + "｜改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8040
// ContractId: G8040.D10.2.checktransitions-priority-prune.v1
// Bind: RimLean.G8040.Bind(ModuleState)
// Targets: RimLean.G8040.Targets() / HarmonyTargetMethods


// Prefix: 无


//   尾部 IsTransitionSatisfied（前 Ldfld 后 Brtrue）不动。
// Postfix: 无

// Validate: IsSat 调用计数2 + 模块/签名/负对照；不检查 State。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 1/1
// Clear: 清所有计数器
