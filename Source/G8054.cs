// G8054 · Hediff_Level.TickInterval 每 interval 无条件 Severity=level 空跑完整 setter






//   但条目点名的成本主体唯一且完整落在 Hediff_Level.TickInterval 方法体内的无条件 Severity=level 写入；
//   StageAtSeverity 与 Notify_HediffChanged 是 setter 内部被调用的下游（值未变时 setter 根本不会触发
//   Notify_HediffChanged，StageAtSeverity 的两次调用是空跑 setter 的成本构成），并非独立并列成本面。
//   消掉主体即让全部下游受益，与 G8040/G8044/G8046/G8048 的「一平面全挂」处理一致（c12 取消机械上限后仍成立）。
//

//   setter（值未变也全额支付），Hediff_LightExposure 每 60 刻 Severity 写入同型」——句中「同型」为同一 setter
//   空跑机制在另一 hediff 子类的同类体现，Hediff_LightExposure 不在本条 1.7 点名方法内（点名清单只有
//   Hediff_Level.TickInterval 一个可执行方法），条目详述对其亦仅一句带过、无独立成本结构展开。
//   ⇒ 非「同一方法内两个独立成本面」的并列多成本（G8049 失败模式不适用）；唯一成本主体单一且完整落在本条
//   点名方法体内 ⇒ 可施工。
//
// 合同：G8054.D7.3.hedifflevel-tickinterval-noop-setter-skip.v1
//

//   条目逐字：「Hediff_Level.TickInterval 每 interval 无条件执行 Severity=level：setter 即使值未变也要做

//     无事发生（值不变时不触发 Notify_HediffChanged，浪费限于 setter 本身）；level 在两次 ChangeLevel 之间恒定，
//     绝大多数执行为纯空转……无值变化预检查属可短路而未短路的结构性重复。」
//   ⇒ 成本主体 = TickInterval 尾部无条件 Severity=level 调用；值未变时该 setter 除上述只读判定外无写入、
//     无 Notify，属可行为等价短路的结构性重复；唯一且完整落在 Hediff_Level.TickInterval 方法体内。
//



//   [1] Verse.Hediff_Level::TickInterval(int32) Public Virtual HideBySig, void(int32),















//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8023 全规避）：
//   匹配唯一 3 指令序列 [Ldfld(level), Conv_R_Un, Callvirt(set_Severity)]（本方法恰好 1 处）：
//     · codes[i]   = Ldfld，operand == FieldInfo level（Hediff_Level，int32）

//     · codes[i+2] = Callvirt，operand == MethodInfo set_Severity（Hediff，void(float32)）
//   改写：仅把 codes[i+2] 的 opcode 从 Callvirt 改为 Call、operand 换成 helper SetSeverityIfChanged；
//   codes[i]（Ldfld level）与 codes[i+1]（Conv_R_Un）原样保留。不删除任何 CodeInstruction、不改变指令

//   仍严格不裸删指令）。

//                 新 [this, level(int32)] --conv.r.un--> [this, level(float)] --call helper(Hediff_Level,float32)--> []。
//   峰值栈不增；helper 消耗 2 返回 0，与原 setter 完全一致。

//     helper 参数是 (Hediff_Level 引用类型, float32 值类型)，与 conv.r.un 之后栈顶的 this/level 静态类型逐字一致。
//   helper：若 h.Severity 与转换后的 level 数值相等（float32 位等）则直接返回，否则调用原 setter。

//     Notify_HediffChanged（原版此情形本就不触发）——行为等价（无写副作用被跳过）。
//   非缓存：不持有跨调用状态、代际键、集合引用；窗口陷阱不适用。
//

//

//   Hediff_Level.TickInterval 方法体内；Targets() 逐字返回这一个 MethodBase，
//   [HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全挂全覆盖。


//
// 六、R3 安全阀 / 五件：


//   字段 level=int32 + get_Severity+set_Severity 签名/负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒
//   Gate Block，永不安装。Validate 只做锚点静态校验、绝不引用运行时 State。
//   transpiler 的 State.Blocked/解析失败/匹配数!=1/异常一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。
//   ⚠ 行为边界（如实）：以 h.Severity != level(float) 的等值判定替代 setter 的等值判定。conv.r.un 把 int32
//     level 按无符号转 float32（level 为 ChangeLevel 设定的非负等级，与有符号转换无差别）。对 Hediff_Level
//     常态：Severity 唯一写入口即 setter，故 Severity==level(float) 精确对应「值未变」。
//     若某 mod 使 Severity 越出 [0,1] 被 Clamp，则原 setter 写 Clamp 值、helper 因 Severity!=level 而仍调用
//     setter（行为一致）。极端配置 level 越界且 Severity 已 Clamp 到界内时，helper 因 Severity!=level 仍调用
//     setter（短路不生效但仍正确），不构成行为差异。原 setter 异常按 vanilla 原样上抛（不吞、不伪造）。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8054", "Hediff_Level.TickInterval 无条件 Severity=level 空跑 setter → transpiler 值未变短路行为等价消除", 2, HostGen.V17)]
    public static class G8054
    {
        public static ModuleState State;
        // RimLean 特敏探针：Slot=manifest行号（543），打点在改写织入的助手 SetSeverityIfChanged（真实每调用路径）。
        private const int Slot = 542;
        public const string ContractId = "G8054.D7.3.hedifflevel-tickinterval-noop-setter-skip.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 Hediff_Level.TickInterval codeSize=21/实例 void(int32)/Assembly-CSharp.dll/" +
            "首 0x02 末 0x2A/call1 conv.r.un(0x6B)=1 callvirt1 ldfld1 ret1/" +
            "字节锚 02 03 28 5e1e0006 02 02 7b 6d190004 6b 6f 501e0006 2a/" +
            "level 字段 int32 + get_Severity(float32) + set_Severity(void(float32)) + 负对照不存在 逐字成立才改写；" +
            "任一锚点漂移/State.Blocked/解析失败/匹配数!=1/异常一律原样 IL（NOP 降级），绝不半改写。" +
            "Validate 只做锚点静态校验、绝不检查 State。" +
            "消除的成本主体：TickInterval 尾部无条件 " +
            "Severity=level 空跑 setter（值未变也付 IsLethal+两次 CurStageIndex+Clamp+stage 比较）。" +
            "机制=transpiler 把 [ldfld level(int32), conv.r.un, callvirt set_Severity] 的 callvirt 改为 " +
            "call SetSeverityIfChanged(Hediff_Level,float32)，helper 先比 Severity 再决定是否写，" +
            "值未变跳过 setter（无副作用，行为等价）；不删任何指令、分支目标集合不变、无 byref operand。" +
            "成本主体 1/1 全挂。不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 21;
        private const string SyntheticCheck = "TickInterval_G8054_SYNTHETIC_zzz";
        private const string FieldLevel = "level";
        private const string GetSeverity = "get_Severity";
        private const string SetSeverity = "set_Severity";

        private static Type tLevel, tHediff;
        private static MethodInfo mTick, mSetSeverity, mGetSeverity, mHelper;
        private static FieldInfo fLevel;
        private static bool resolved;

        private static long rewrites, nops, faults, calls, skipped, written;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTick != null) list.Add(mTick);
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
                tLevel = AccessTools.TypeByName("Verse.Hediff_Level");
                tHediff = AccessTools.TypeByName("Verse.Hediff");
                if (tLevel == null || tHediff == null) return;
                mTick = AccessTools.Method(tLevel, "TickInterval", new Type[] { typeof(int) }, null);
                fLevel = AccessTools.Field(tLevel, FieldLevel);
                mGetSeverity = AccessTools.Method(tHediff, GetSeverity, Type.EmptyTypes, null);
                mSetSeverity = AccessTools.Method(tHediff, SetSeverity, new Type[] { typeof(float) }, null);
                // helper 第二参为 conv.r.un 之后栈上的 float32，与 set_Severity 入参静态类型逐字一致。
                mHelper = AccessTools.Method(typeof(G8054), "SetSeverityIfChanged",
                    new Type[] { typeof(Hediff_Level), typeof(float) }, null);
            }
            catch (Exception)
            {
                mTick = null; fLevel = null; mGetSeverity = null; mSetSeverity = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与实例 set_Severity(float32) 逐字一致（conv.r.un 之后）[this, level(float)] -> []。
        // 值未变时跳过 setter（该情形 setter 无写入、无 Notify，行为等价）；否则调用原 setter（异常原样上抛）。
        // 不持有跨调用状态；byref 核查：参数 (Hediff_Level 引用类型, float32 值类型) 与栈上静态类型逐字一致。
        internal static void SetSeverityIfChanged(Hediff_Level h, float level)
        {
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (h == null) { faults++; return; }
            float cur;
            try { cur = h.Severity; }
            catch (Exception) { faults++; mSetSeverity.Invoke(h, new object[] { level }); return; }
            if (cur == level) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }
            written++;
            if (meter) ModuleProbe.Miss(Slot);
            try { mSetSeverity.Invoke(h, new object[] { level }); }
            catch (TargetInvocationException tie)
            {
                faults++;
                if (tie.InnerException != null) throw tie.InnerException;
                throw;
            }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = IL.Copy(instructions); // D0修复 类别5: 先深拷贝快照, 只改副本
            try
            {
                if (Blocked() || mHelper == null || mSetSeverity == null || fLevel == null) { nops++; return codes; }
                // D0修复: 两遍扫描 — 第一遍只计数不改写(计数不符时副本逐字未改), 第二遍才改副本那一处。
                int replaced = 0, at = -1;
                for (int i = 0; i + 2 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldfld) continue;
                    if (codes[i].operand as FieldInfo != fLevel) continue;
                    
                    if (codes[i + 1].opcode != OpCodes.Conv_R_Un || codes[i + 1].operand != null) continue;
                    if (codes[i + 2].opcode != OpCodes.Callvirt) continue;
                    if (codes[i + 2].operand as MethodInfo != mSetSeverity) continue;
                    replaced++;
                    at = i + 2;
                    i += 2;
                }
                if (replaced != 1) { faults++; return IL.Copy(instructions); } // D0修复: 回退返回全新未改副本
                // 只在副本上原地换 opcode+operand, 不 RemoveAt、不改指令数 ⇒ 分支目标集合不变（G8052 规避）。
                codes[at].opcode = OpCodes.Call;
                codes[at].operand = mHelper;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // D0修复: 异常返回全新未改副本 // NOP 降级：异常一律原样 IL，绝不半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTick != null)
                    harmony.Patch(mTick, transpiler: new HarmonyMethod(typeof(G8054), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = skipped = written = 0; }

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

        private static int CountPattern(byte[] il, byte[] pat)
        {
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
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用）。
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8054要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8054宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tLevel == null) return "G8054宿主类型 Hediff_Level 缺失";
                if (tHediff == null) return "G8054宿主类型 Hediff 缺失";
                if (mTick == null) return "G8054锚点失败：TickInterval(int32) 解析不到";
                if (fLevel == null) return "G8054锚点失败：level 字段解析不到";
                if (mGetSeverity == null) return "G8054锚点失败：get_Severity 解析不到";
                if (mSetSeverity == null) return "G8054锚点失败：set_Severity 解析不到";
                if (mHelper == null) return "G8054锚点失败：SetSeverityIfChanged 助手解析不到";

                MethodInfo tk = mTick;
                if (tk.IsStatic || tk.ReturnType != typeof(void) || tk.GetParameters().Length != 1
                    || tk.GetParameters()[0].ParameterType != typeof(int))
                    return "G8054锚点失败：TickInterval 不再是实例 void(int32)";
                if (fLevel.FieldType != typeof(int) || fLevel.IsStatic)
                    return "G8054锚点失败：level 不再是实例 int32";
                MethodInfo gs = mGetSeverity, ss = mSetSeverity;
                if (gs.IsStatic || gs.ReturnType != typeof(float) || gs.GetParameters().Length != 0)
                    return "G8054锚点失败：get_Severity 不再是实例 float32()";
                if (ss.IsStatic || ss.ReturnType != typeof(void) || ss.GetParameters().Length != 1
                    || ss.GetParameters()[0].ParameterType != typeof(float))
                    return "G8054锚点失败：set_Severity 不再是实例 void(float32)";
                MethodInfo hp = mHelper;
                if (hp.ReturnType != typeof(void) || hp.GetParameters().Length != 2
                    || hp.GetParameters()[0].ParameterType != typeof(Hediff_Level)
                    || hp.GetParameters()[1].ParameterType != typeof(float))
                    return "G8054锚点失败：SetSeverityIfChanged 签名漂移";
                if (tk.Module == null || tk.Module.Name != "Assembly-CSharp.dll")
                    return "G8054锚点失败：靶方法不在 Assembly-CSharp.dll";

                int cs = CodeSize(mTick);
                if (cs != CodeSizeCheck) return "G8054锚点②失败：TickInterval codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mTick.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck) return "G8054锚点②失败：TickInterval IL 长度漂移";
                if (il[0] != 0x02 || il[il.Length - 1] != 0x2A) return "G8054锚点②失败：首末字节漂移";
                if (CountOp(il, 0x28) != 1 || CountOp(il, 0x6B) != 1 || CountOp(il, 0x6F) != 1
                    || CountOp(il, 0x7B) != 1 || CountOp(il, 0x2A) != 1)
                    return "G8054锚点②失败：结构计数漂移";
                
                byte[] full = new byte[] {
                    0x02,0x03,0x28,0x5E,0x1E,0x00,0x06,0x02,0x02,0x7B,0x6D,0x19,0x00,0x04,0x6B,0x6F,0x50,0x1E,0x00,0x06,0x2A
                };
                if (CountPattern(il, full) != 1) return "G8054锚点②失败：TickInterval 全字节锚数漂移（!=1）";
                
                byte[] tail = new byte[] { 0x7B, 0x6D, 0x19, 0x00, 0x04, 0x6B, 0x6F, 0x50, 0x1E, 0x00, 0x06 };
                if (CountPattern(il, tail) != 1) return "G8054锚点②失败：尾部 ldfld+conv.r.un+set_Severity 序列数漂移（!=1）";

                if (AccessTools.Method(tLevel, SyntheticCheck, new Type[] { typeof(int) }, null) != null)
                    return "G8054锚点③失败：负对照 TickInterval 命中伪造方法";
                return null;
            }
            catch (Exception e)
            {
                try { faults++; } catch (Exception) { }
                return "G8054锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Report()
        {
            return "G8054 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls + " skipped=" + skipped + " written=" + written + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls
                 + " skipped=" + skipped + " written=" + written + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }
    }
}

// Id: G8054
// ContractId: G8054.D7.3.hedifflevel-tickinterval-noop-setter-skip.v1
// Bind: RimLean.G8054.Bind(ModuleState)
// Targets: RimLean.G8054.Targets() / [HarmonyTargetMethods]

//      成本主体 1/1 全挂（尾部无条件 Severity=level 空跑 setter）
// Transpiler: RimLean.G8054.Transpiler（仅 TickInterval）

//      [call SetSeverityIfChanged(Hediff_Level,float32)]；Ldfld/Conv_R_Un 原样保留；
//      不删任何 CodeInstruction、指令数不变、分支目标集合不变（无 br 指令）。
// Helper: void SetSeverityIfChanged(Hediff_Level, float32)
//   -> Severity==level 时跳过 setter；否则调用原 set_Severity（异常原样上抛）；
//      参数 (引用类型, 值类型) 与 conv.r.un 之后栈上 this/level 静态类型逐字一致，无 byref operand（G8053 规避）。

//   (call1/conv.r.un1/callvirt1/ldfld1/ret1) + 21 字节全序列锚 + 尾部三指令序列恰好1处 + 负对照；
//   漂移返回非 null 自 Block；只做锚点静态校验，绝不检查 State。
// Prefix: 无（运行时降级门 State.Blocked/非 Active/解析失败/匹配失败/异常只在 Transpiler，一律原样 IL，catch 绝不 return false）
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1、1/1 方法全挂
// Clear: RimLean.G8054.Clear()
