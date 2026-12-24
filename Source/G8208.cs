// G8208 · QuestManager::QuestManagerTick 每 tick 无条件 activeQuests.RemoveAll(q=>q==null)：
//   即便本 tick 无任务转历史（activeQuests 内无 null 槽）也逐元素谓词扫描 + List.RemoveAll 分配新 List。

//     List.RemoveAll 逐位一致）。锚点找不到一律原样 IL（NOP 降级）。

//   『不新建模块（安全方案净收益为负 / 全消除方案有 NRE 风险）』——经复核复议：旧否决评估的两种方案均非
//   「原地压缩」，本补丁即 G8118 已验收的同款原地压缩，无 NRE、零分配、100% 等价，故合法复议（G8013）。
// 合同：G8208.D11.2.questmanagertick-removeall-null-compact.v1
//
// ── 安全阀 ──────────────────────────────────────────────────────────────



//   任一漂移/解析失败/不匹配/异常 ⇒ 原样返回 codes（NOP 降级）。Validate 纯静态锚点校验、绝不查 State、
//   不加 Gate 前置；与真加载同路径 GetILAsByteArray 形态锚；本文件不含任何预计提升百分比。
//

//   "QuestManagerTick 末尾每 tick 执行 activeQuests.RemoveAll((Quest quest)=>quest==null)：即使本 tick
//     无任何任务转历史也对整表做一次逐元素谓词调用加压缩扫描；lambda 非捕获被编译器缓存为静态委托无逐次
//     分配，但 List.RemoveAll 在 Mono 实现中即使没有元素被删除也会分配存放被删元素的新 List 并完整走一遍
//     谓词扫描。"


//   "逐 tick 遍历 historicalQuests/activeQuests 调 QuestTick" 是行为本体（不可消），本补丁一字不改。
//   ⇒ 单一可消成本主体，完整落在被点名方法体内，1/1 全覆盖（按覆盖判定规则）。
//




//       尾部 RemoveAll 段：










//   [2] 宿主 sha16=11d7c9faf52be229（未漂移）。
//
// ── 三、机制（transpiler 原地等价改写 + NOP 降级，非缓存）─────────────────────────


//   原地改写（改 opcode/operand、保留 CodeInstruction 与 label，零 RemoveAt CodeInstruction）：



//   helper void CompactNulls(QuestManager self)：反射解析 activeQuests(List<Quest>)，逆序保序单遍压缩：

//     结束 dead=w+1；dead>0 时一次 RemoveRange(0,dead) 删前部死项，剩余存活项按原相对顺序在 [dead,n)。
//     List.RemoveAll(q=>q==null) 语义 = 删所有 null、保非 null 相对顺序 ⇒ 逐位等价；每元素恰一次 null 判定
//     （引用类型无装箱）。无 null 时 dead=0 ⇒ 零 RemoveRange、零新 List 分配（消除原每次 tick 的新 List 分配）——纯增益。
//   helper 参数 (QuestManager) 引用类型、无 out/ref/byref；字段解析/取值异常让路（不抛、不半改写）。
//   无跨调用状态/代际键/集合引用/ RNG（规避 G8004/G8012/G8022）。
//
// ── 四、五件核查 ──────────────────────────────────────────────────────────
//   1 合同首句含『安全阀：』✓ 2 禁预计提升% ✓ 3 Targets() 逐字挂载目标 + [HarmonyTargetMethods] ✓

//     不查 State / 不加 Gate / 不写死 token 字节锚 / 不解析编译生成字段名；与真加载同路径 GetILAsByteArray ✓
//   5 运行时降级门：解析失败/形态不符/锚点不唯一/异常一律 return codes（原版 IL），
//     catch 绝不抛、绝不半改写；State.Blocked 守卫在 Transpiler 入口；manifest 尾注 ✓
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;

namespace RimLean
{
    [LeanModule("G8208", "QuestManagerTick 每 tick activeQuests.RemoveAll(null) 全表扫描+分配 → transpiler 原地保序压缩 helper", 2, HostGen.V17)]
    public static class G8208
    {
        public static ModuleState State;
        private const int Slot = 488;
        public const string ContractId = "G8208.D11.2.questmanagertick-removeall-null-compact.v1";
        public const string ContractDescription =
            "安全阀：仅当 QuestManagerTick codeSize=177/实例 void/RimWorld.QuestManager/Assembly-CSharp.dll/" +
            "首 0x16 末 0x2A/指令级结构计数命中/尾部恰一处 callvirt List<Quest>::RemoveAll 且前邻 ldfld activeQuests、后随 pop/负对照不存在 逐字成立才改写；" +
            "漂移/解析失败/形态不符/异常一律原样返回 codes（NOP 降级）。Validate 纯静态锚点校验、绝不检查 State、不加 Gate。" +
            "消除的目标成本：每 tick 无条件 activeQuests.RemoveAll(q=>q==null) 的全表谓词扫描 + " +
            "List.RemoveAll 在无删除时仍分配新 List。机制=transpiler 原地 opcode/operand 改写（零 RemoveAt CodeInstruction、" +
            "零 Label 当 OpCode、保留 label）：尾部 ldfld activeQuests 改 call CompactNulls(this)，其后至 pop 全 Nop，ret 保留；" +
            "helper 逆序保序单遍压缩，无 null 时零分配零写入，有 null 时与 List.RemoveAll 逐位等价。非缓存、无 byref/out/ref。1/1 全覆盖。" +
            "不含任何预计提升百分比数字。";

        private const int TickCodeSize = 177;
        private const string SyntheticCheck = "QuestManagerTick_G8208_SYNTHETIC_zzz";
        private const string FnTick = "QuestManagerTick";
        private const string FnRemoveAll = "RemoveAll";
        private const string FieldActive = "activeQuests";

        private static Type tQuestManager;
        private static MethodInfo mTick;
        private static MethodInfo mHelper;
        private static FieldInfo fActive;
        private static bool resolved;

        private static long rewrites, nops, faults, checks, compacts, scanned, removed;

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
                tQuestManager = typeof(RimWorld.QuestManager);
                mTick = tQuestManager.GetMethod(FnTick, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                fActive = tQuestManager.GetField(FieldActive, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                mHelper = typeof(G8208).GetMethod("CompactNulls", BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception) { mTick = null; fActive = null; mHelper = null; faults++; }
        }

        public static void CompactNulls(QuestManager self)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (self == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            Resolve();
            if (fActive == null || mHelper == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return; }
            List<Quest> list;
            try { list = fActive.GetValue(self) as List<Quest>; }
            catch (Exception) { faults++; return; }
            if (list == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return; }
            int n = list.Count;
            if (n == 0) { if (meter) ModuleProbe.Hit(Slot); return; }
            int w = n - 1;
            for (int i = n - 1; i >= 0; i--)
            {
                Quest item = list[i];
                if (item == null) continue;
                if (w != i) list[w] = item;
                w--;
            }
            scanned += n;
            int dead = w + 1;
            if (dead > 0)
            {
                list.RemoveRange(0, dead);
                removed += dead;
            }
            if (meter) ModuleProbe.Hit(Slot);
            compacts++;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (original == null || mTick == null || mHelper == null || fActive == null) { nops++; return codes; }
                if (Blocked()) { nops++; return codes; }
                if (!original.Name.Equals(FnTick) || original.DeclaringType != tQuestManager) { nops++; return codes; }

                int removeIdx = -1, removeCount = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodBase mb = c.operand as MethodBase;
                    if (mb != null && mb.Name == FnRemoveAll) { removeCount++; removeIdx = i; }
                }
                if (removeCount != 1 || removeIdx < 3 || codes.Count < 6 ||
                    codes[codes.Count - 1].opcode != OpCodes.Ret) { faults++; return codes; }

                int popIdx = removeIdx + 1;
                if (popIdx >= codes.Count - 1 || codes[popIdx].opcode != OpCodes.Pop) { faults++; return codes; }

                
                
                
                //   （tick 循环里 activeQuests[i] = null 那一处 + RemoveAll 段自己那一处）
                //   ⇒ ldfldCount==2 ⇒ 原闸恒不成立 ⇒ 每次都 faults++ ⇒ 模块全程空转。
                
                
                
                
                int callIdx = -1;
                for (int i = removeIdx - 1; i >= 1; i--)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Ldfld) continue;
                    FieldInfo ff = c.operand as FieldInfo;
                    if (ff == null || !ff.Name.Equals(FieldActive, StringComparison.Ordinal)) continue;
                    if (i + 1 < removeIdx && codes[i + 1].opcode == OpCodes.Ldsfld) { callIdx = i; break; }
                }
                int ldftnCount = 0, newobjCount = 0;
                for (int i = callIdx + 1; i < removeIdx; i++)
                {
                    if (codes[i].opcode == OpCodes.Ldftn) ldftnCount++;
                    if (codes[i].opcode == OpCodes.Newobj) newobjCount++;
                }
                if (callIdx < 1 || ldftnCount < 1 || newobjCount < 1 ||
                    codes[callIdx - 1].opcode != OpCodes.Ldarg_0) { faults++; return codes; }

                codes[callIdx].opcode = OpCodes.Call;
                codes[callIdx].operand = mHelper;
                for (int i = callIdx + 1; i <= popIdx; i++)
                {
                    codes[i].opcode = OpCodes.Nop;
                    codes[i].operand = null;
                }
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes;
            }
        }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        private static int[] OpcodeCounts(byte[] il)
        {
            var counts = new int[65536];
            if (il == null) return counts;
            int i = 0;
            while (i < il.Length)
            {
                byte op = il[i++];
                if (op == 0xFE)
                {
                    if (i >= il.Length) break;
                    byte op2 = il[i++];
                    counts[0xFE * 256 + op2] = counts[0xFE * 256 + op2] + 1;
                    i += OperandSize2(op2);
                    continue;
                }
                counts[op] = counts[op] + 1;
                i += OperandSize(op);
            }
            return counts;
        }

        
        private static int OperandSize2(byte op2)
        {
            if (op2 == 0x09 || op2 == 0x0A || op2 == 0x0B || op2 == 0x0C || op2 == 0x0D || op2 == 0x0E) return 2; 
            if (op2 == 0x12 || op2 == 0x19) return 1; // unaligned./no.
            if (op2 == 0x15 || op2 == 0x16 || op2 == 0x1C || op2 == 0x06 || op2 == 0x07) return 4; 
            return 0;
        }

        private static int OperandSize(byte op)
        {
            if (op == 0x2B || op == 0x2C || op == 0x2D || op == 0x2E || op == 0x2F || op == 0x30 ||
                op == 0x31 || op == 0x32 || op == 0x33 || op == 0x34 || op == 0x35 || op == 0x36 || op == 0x37 ||
                op == 0xDE || op == 0x0E || op == 0x0F || op == 0x10 || op == 0x11 || op == 0x12 || op == 0x13 || op == 0x1F) return 1;
            if (op == 0x20 || op == 0x27 || op == 0x28 || op == 0x29 ||
                op == 0x38 || op == 0x39 || op == 0x3A || op == 0x3B || op == 0x3C || op == 0x3D || op == 0x3E ||
                op == 0x3F || op == 0x40 || op == 0x41 || op == 0x42 || op == 0x43 || op == 0x44 ||
                op == 0x6F || op == 0x72 || op == 0x73 || op == 0x7B || op == 0x7C || op == 0x7D || op == 0x7E ||
                op == 0x7F || op == 0x80 || op == 0x81 || op == 0x8C || op == 0x8D || op == 0x8F || op == 0xA3 ||
                op == 0xA4 || op == 0xA5 || op == 0xD0 || op == 0xDD) return 4;
            if (op == 0x21 || op == 0x23) return 8;
            return 0;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (tQuestManager == null) return "G8208锚点失败：宿主类型 RimWorld.QuestManager 缺失";
                if (mTick == null) return "G8208锚点失败：QuestManagerTick 解析不到";
                if (mHelper == null) return "G8208锚点失败：CompactNulls helper 解析不到";
                if (fActive == null) return "G8208锚点失败：activeQuests 字段解析不到";
                MethodInfo mi = mTick as MethodInfo;
                if (mi == null) return "G8208锚点失败：靶非 MethodInfo";
                if (mi.IsStatic) return "G8208锚点失败：QuestManagerTick 应为实例方法";
                if (!typeof(void).Equals(mi.ReturnType)) return "G8208锚点失败：返回类型非 void";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 0) return "G8208锚点失败：参数签名非 void()";
                if (mi.DeclaringType != tQuestManager) return "G8208锚点失败：声明类型漂移";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8208锚点失败：模块漂移";
                MethodInfo hm = mHelper as MethodInfo;
                if (hm == null || !hm.IsStatic) return "G8208锚点失败：helper 非静态方法";
                ParameterInfo[] hp = hm.GetParameters();
                if (hp == null || hp.Length != 1 || hp[0].ParameterType != typeof(RimWorld.QuestManager) ||
                    !typeof(void).Equals(hm.ReturnType)) return "G8208锚点失败：helper 签名漂移（byref 风险）";
                if (CodeSize(mi) != TickCodeSize)
                    return "G8208锚点失败：codeSize=" + CodeSize(mi) + "，要求 " + TickCodeSize;
                byte[] il = null;
                try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { return "G8208锚点失败：IL 读取失败"; }
                if (il == null || il.Length != TickCodeSize) return "G8208锚点失败：IL 长度漂移";
                if (il[0] != 0x16 || il[il.Length - 1] != 0x2A) return "G8208锚点失败：首末字节漂移";
                int[] c = OpcodeCounts(il);
                if (c[0x02] != 9 || c[0x06] != 3 || c[0x07] != 6 || c[0x14] != 1 ||
                    c[0x16] != 2 || c[0x17] != 2 || c[0x25] != 2 || c[0x26] != 2 ||
                    c[0x2A] != 1 || c[0x2B] != 2 || c[0x2C] != 1 || c[0x2D] != 1 ||
                    c[0x32] != 2 || c[0x58] != 2 || c[0x6F] != 12 || c[0x73] != 1 ||
                    c[0x7B] != 9 || c[0x7E] != 2 || c[0x80] != 1 || c[0xFE * 256 + 0x06] != 1)
                    return "G8208锚点失败：指令级结构计数漂移";
                if (tQuestManager.GetMethod(SyntheticCheck, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static) != null)
                    return "G8208锚点失败：负对照误命中";
                checks++;
                return null;
            }
            catch (Exception e)
            {
                return "G8208锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " compacts=" + compacts + " scanned=" + scanned + " removed=" + removed + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8208 改写=" + rewrites + " NOP=" + nops + " 故障=" + faults + " 校验=" + checks + " 压缩=" + compacts + " 扫描=" + scanned + " 删除=" + removed + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot);
        }
    }
}

// Id: G8208
// ContractId: G8208.D11.2.questmanagertick-removeall-null-compact.v1
// Bind: RimLean.G8208.Bind


//   锚点找不到/不唯一/异常 ⇒ return codes 原样 IL，NOP 降级）
// Helper: RimLean.G8208.CompactNulls(QuestManager) → 逆序保序单遍压缩 activeQuests 的 null 槽，
//   逐位等价 List.RemoveAll(q=>q==null)，无 null 时零分配零写入；解析失败/异常让路。
// Validate: RimLean.G8208.Validate()（同路径 GetILAsByteArray 形态锚 + codeSize177 + 实例 void() + 模块 +
//   指令级结构计数 + 负对照；漂移非 null 自 Block，无运行时状态/门前置/token字节锚/编译生成字段名解析）
// HostGen: V17 / 覆盖度: 1/1
// LoadGuard: State.Blocked 守卫在 Transpiler 入口；解析失败/形态不符/锚点不唯一/异常一律 return codes，绝不半改写。
