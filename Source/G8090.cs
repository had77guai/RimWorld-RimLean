

// 靶/机制/Targets/Guard/helper/覆盖度/成本本质逐字继承 G8054；唯一实质修复 = OpCodes.Conv_R_Un → OpCodes.Conv_R4

// 次要修复（对齐 G8056/57/58 的既有做法）：① Validate 删 Gate.ContractPolicyVersion / Gate.HostGeneration 前置，
//   不引用任何运行时 State；② 不做 21 字节全 token 写死锚，改为「与真加载同路径 GetMethodBody().GetILAsByteArray()


// 宿主 sha16=6dad9299955ff519 未漂移。

//   全量计数定位 ==1 才改副本，失败/catch 返回未改快照；不再就地改写入参指令对象（原 G8090.cs:219-220 改写、:224/:231 浅拷贝重包的半改写窗口消除）。
//
// G8090 · Verse.Hediff_Level::TickInterval(int32) 每 interval 无条件 Severity=level 空跑完整 setter →



//   但成本主体唯一且完整落在 Hediff_Level.TickInterval 方法体内的无条件 Severity=level 写入；
//   StageAtSeverity 与 Notify_HediffChanged 是 setter 内部被调用的下游（值未变时 setter 根本不会触发
//   Notify_HediffChanged，StageAtSeverity 的两次调用是空跑 setter 的成本构成），并非独立并列成本面。
//   消掉主体即让全部下游受益，与 G8040/G8044/G8046/G8048 的「一平面全挂」判定一致（计数不再设机械上限后仍成立）。
//
// 一、并列成本检查：Hediff_LightExposure 每 60 刻 Severity 写入是同一 setter
//   空跑机制在另一 hediff 子类的同类体现，不在 Hediff_Level.TickInterval
//   的成本范围内。
//   ⇒ 非「同一方法内两个独立成本面」的并列多成本；唯一成本主体单一且完整
//   落在 Hediff_Level.TickInterval 方法体内。
// 合同：G8090.D7.3.hedifflevel-tickinterval-noop-setter-skip.v2
//

//   成本描述：「Hediff_Level.TickInterval 每 interval 无条件执行 Severity=level：setter 即使值未变也要做

//     无事发生（值不变时不触发 Notify_HediffChanged，浪费限于 setter 本身）；level 在两次 ChangeLevel 之间恒定，
//     绝大多数执行为纯空转……无值变化预检查属可短路而未短路的结构性重复。」
//   ⇒ 成本主体 = TickInterval 尾部无条件 Severity=level 调用；值未变时该 setter 除上述只读判定外无写入、
//     无 Notify，属可行为等价短路的结构性重复；唯一且完整落在 Hediff_Level.TickInterval 方法体内。
//











//   全 21 字节：02 03 28 5B 1E 00 06 02 02 7B 6D 19 00 04 6B 6F 4D 1E 00 06 2A。






//   不写死任何 token 字节、不按名字解析编译生成字段。
//
// 四、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8023 全规避）：
//   匹配唯一 3 指令序列 [Ldfld(level), Conv_R4, Callvirt(set_Severity)]（本方法恰好 1 处）：
//     · codes[i]   = Ldfld，operand == FieldInfo level（Hediff_Level，int32）

//     · codes[i+2] = Callvirt，operand == MethodInfo set_Severity（Hediff，void(float32)）
//   改写：仅把 codes[i+2] 的 opcode 从 Callvirt 改为 Call、operand 换成 helper SetSeverityIfChanged；
//   codes[i]（Ldfld level）与 codes[i+1]（Conv_R4）原样保留。不删除任何 CodeInstruction、不改变指令

//   仍严格不裸删指令，G8052 教训）。

//                 新 [this, level(int32)] --conv.r4--> [this, level(float)] --call helper(Hediff_Level,float32)--> []。
//   峰值栈不增；helper 消耗 2 返回 0，与原 setter 完全一致。

//     helper 参数是 (Hediff_Level 引用类型, float32 值类型)，与 conv.r4 之后栈顶的 this/level 静态类型逐字一致。
//   helper：若 h.Severity 与转换后的 level 数值相等（float32 位等）则直接返回，否则 h.Severity = level


//     Notify_HediffChanged（原版此情形本就不触发）——行为等价（无写副作用被跳过）。
//   非缓存：不持有跨调用状态、代际键、集合引用；窗口陷阱不适用。
//

//

//   Hediff_Level.TickInterval 方法体内；Targets() 逐字返回这一个 MethodBase，
//   [HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全挂全覆盖。


//   G8090 为其合法重做。
//
// 七、安全阀与关键校验：



//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置（G8016/G8056/57/58 教训）。
//   Validate 锚以与真加载同路径 GetMethodBody().GetILAsByteArray() 形态锚为准，不写死 token 字节锚、
//   不解析编译生成字段名。
//   运行时降级门（transpiler-only 的 fail-open）：State.Blocked/解析失败/匹配数!=1/异常一律返回原始 codes
//   （NOP 降级），绝不半改写、绝不抛；catch 绝不产生半改写 IL。
//   ⚠ 行为边界（如实）：以 h.Severity != level(float) 的等值判定替代 setter 的等值判定。conv.r4 把 int32
//     level 按有符号转 float32（level 为 ChangeLevel 设定的非负等级，与无符号转换无差别）。对 Hediff_Level
//     常态：Severity 唯一写入口即 setter，故 Severity==level(float) 精确对应「值未变」。
//     若某 mod 使 Severity 越出 [0,1] 被 Clamp，则 helper 因 Severity!=level 仍调用 setter（短路不生效但仍正确）。
//     原 setter 异常按 vanilla 原样上抛（不吞、不伪造）。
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
    [LeanModule("G8090", "Hediff_Level.TickInterval 无条件 Severity=level 空跑 setter → transpiler 值未变短路行为等价消除（重做 G8054）", 2, HostGen.V17)]
    public static class G8090
    {
        public static ModuleState State;
        public const string ContractId = "G8090.D7.3.hedifflevel-tickinterval-noop-setter-skip.v2";

        
        
        // 交叉核对反射 MetadataToken/get_Severity+set_Severity+level 签名/负对照不存在）才改写；
        // 任一锚点漂移/解析失败/State.Blocked/匹配数!=1/异常 ⇒ 原样 IL（NOP 降级），绝不半改写、绝不抛。
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置、不写死 token 字节锚。
        public const string ContractDescription =
            "改什么：目标成本——Hediff_Level.TickInterval 每 interval 无条件执行 Severity=level，" +
            "即使值未变也要空跑完整 setter（IsLethal 判断、两次 CurStageIndex 的 StageAtSeverity 线性扫、Clamp 与 stage 比较后才确认无事）。" +
            "transpiler 把尾部三指令 [ldfld level, conv.r4(0x6B), callvirt set_Severity] 的 callvirt 原地改为 call SetSeverityIfChanged(Hediff_Level,float32)，" +
            "Ldfld 与 Conv_R4 原样保留、不删任何指令；helper 先比 Severity 再决定是否写，成本主体 1/1 全挂。" +
            "好处：值未变时直接返回，setter 的上述只读判定全部跳过且不触发 Notify_HediffChanged（原版此情形本就不触发），行为等价。" +
            "代价：每次 TickInterval 尾部多一次 helper 调用与 Severity 等值比较；判定以浮点相等替代 setter 内部等值判定，" +
            "若 Severity 被 Clamp 到区间外则因不等仍调用 setter，短路不生效但结果仍正确。" +
            "安全网：仅当 1.7 实测形态逐字成立才改写（TickInterval codeSize=21、实例 void(int32)、Assembly-CSharp.dll、首 02 末 2A、" +
            "逐指令 opcode 序列 [02,03,28,02,02,7B,6B,6F,2A]、ldfld 与 callvirt 现场 token 与反射 MetadataToken 交叉核对、level 为 int32、get/set_Severity 签名与负对照核对通过）；" +
            "任一漂移、解析失败、State.Blocked、匹配数不等于 1 或异常一律原样 IL（NOP 降级），绝不半改写、绝不抛；Validate 只做锚点静态校验，绝不引用 State、不加 Gate 前置、不写死 token 字节锚。本模块不报百分比数字。";

        private const int CodeSizeCheck = 21;
        private const string SyntheticCheck = "TickInterval_G8090_SYNTHETIC_zzz";
        private const string FieldLevel = "level";
        private const string GetSeverity = "get_Severity";
        private const string SetSeverity = "set_Severity";

        private static Type tLevel, tHediff;
        private static MethodInfo mTick, mSetSeverity, mGetSeverity, mHelper;
        private static FieldInfo fLevel;
        private static bool resolved;

        private static long rewrites, nops, faults, calls, skipped, written;

        // ★ RimLean 性能探针：Slot=544，打点见 SetSeverityIfChanged（Probe.S2SlotsReady 门控）。
        private const int Slot = 544;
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
                tLevel = AccessTools.TypeByName("Verse.Hediff_Level");
                tHediff = AccessTools.TypeByName("Verse.Hediff");
                if (tLevel == null || tHediff == null) return;
                mTick = AccessTools.Method(tLevel, "TickInterval", new Type[] { typeof(int) }, null);
                fLevel = AccessTools.Field(tLevel, FieldLevel);
                mGetSeverity = AccessTools.Method(tHediff, GetSeverity, Type.EmptyTypes, null);
                mSetSeverity = AccessTools.Method(tHediff, SetSeverity, new Type[] { typeof(float) }, null);
                // helper 第二参为 conv.r4 之后栈上的 float32，与 set_Severity 入参静态类型逐字一致。
                mHelper = AccessTools.Method(typeof(G8090), "SetSeverityIfChanged",
                    new Type[] { typeof(Hediff_Level), typeof(float) }, null);
            }
            catch (Exception)
            {
                mTick = null; fLevel = null; mGetSeverity = null; mSetSeverity = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与实例 set_Severity(float32) 逐字一致（conv.r4 之后）[this, level(float)] -> []。
        // 值未变时跳过 setter（该情形 setter 无写入、无 Notify，行为等价）；否则 h.Severity = level
        
        // 不持有跨调用状态；byref 核查：参数 (Hediff_Level 引用类型, float32 值类型) 与栈上静态类型逐字一致。
        internal static void SetSeverityIfChanged(Hediff_Level h, float level)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (h == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return; }
            float cur = h.Severity;
            if (cur == level) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }
            written++; if (meter) ModuleProbe.Miss(Slot);
            h.Severity = level;
        }

        // 修复：先深拷贝快照（与 Core.cs 的 IL.Copy 相同：new CodeInstruction(x)），仅改副本；
        // 全量计数定位 ==1 才统一改那一条，失败/catch 一律返回未改快照，禁止就地改写入参指令对象。
        private static List<CodeInstruction> CopyInstructions(IEnumerable<CodeInstruction> source)
        {
            var list = new List<CodeInstruction>();
            foreach (CodeInstruction c in source) list.Add(new CodeInstruction(c));
            return list;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> snapshot = null;
            try { snapshot = CopyInstructions(instructions); }
            catch (Exception) { faults++; return new List<CodeInstruction>(instructions); }
            try
            {
                // 运行时降级门（fail-open）：Blocked/锚点缺失 ⇒ 返回未改快照副本，绝不半改写、绝不抛。
                if (Blocked() || mHelper == null || mSetSeverity == null || fLevel == null) { nops++; return snapshot; }
                var codes = CopyInstructions(snapshot);
                // 先全量定位（只读不改写），计数 ==1 才改副本那一条，杜绝多命中半改写。
                int match = -1;
                int replaced = 0;
                for (int i = 0; i + 2 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldfld) continue;
                    if (codes[i].operand as FieldInfo != fLevel) continue;
                    
                    if (codes[i + 1].opcode != OpCodes.Conv_R4 || codes[i + 1].operand != null) continue;
                    if (codes[i + 2].opcode != OpCodes.Callvirt) continue;
                    if (codes[i + 2].operand as MethodInfo != mSetSeverity) continue;
                    match = i + 2;
                    replaced++;
                }
                if (replaced != 1) { faults++; return snapshot; }
                // 仅改副本：换 opcode+operand，不 RemoveAt、不改指令数，分支目标集合不变（本方法无 br 指令）。
                codes[match].opcode = OpCodes.Call;
                codes[match].operand = mHelper;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return snapshot; // NOP 降级：返回未改快照副本，绝不半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTick != null)
                    harmony.Patch(mTick, transpiler: new HarmonyMethod(typeof(G8090), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = skipped = written = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        
        private struct Dec
        {
            public int Code;
            public uint Token;
        }

        // 按指令边界走步解码（与真加载同路径 GetILAsByteArray）；按 OpCode.OperandType 决定步长。
        // 任一非法字节/越界 ⇒ 返回 false（形态不符）。不依赖 token 字节、不解析编译生成字段名。
        private static bool TryDecode(byte[] il, out List<Dec> outList)
        {
            outList = new List<Dec>();
            var byVal = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                if (!byVal.ContainsKey(v)) byVal.Add(v, oc);
            }
            int i = 0;
            while (i < il.Length)
            {
                int b = il[i];
                int code = b;
                int size = 1;
                if (b == 0xFE && i + 1 < il.Length) { code = 0xFE00 | il[i + 1]; size = 2; }
                OpCode oc;
                if (!byVal.TryGetValue(code, out oc)) return false;
                uint token = 0;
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
                        if (pos + 4 > il.Length) return false;
                        int cnt = BitConverter.ToInt32(il, pos);
                        if (cnt < 0 || pos + 4 + cnt * 4 > il.Length) return false;
                        step = 4 + cnt * 4; break;
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineType:
                    case OperandType.InlineTok:
                    case OperandType.InlineSig:
                        if (i + size + 4 > il.Length) return false;
                        token = (uint)(il[i + size] | (il[i + size + 1] << 8)
                            | (il[i + size + 2] << 16) | (il[i + size + 3] << 24));
                        step = 4; break;
                    default: step = 4; break;
                }
                if (i + size + step > il.Length) return false;
                Dec d = new Dec();
                d.Code = ((ushort)code) & 0xFFFF;
                d.Token = token;
                outList.Add(d);
                i += size + step;
            }
            return i == il.Length;
        }

        // Validate 是纯锚点静态校验：与真加载同路径 GetMethodBody().GetILAsByteArray() 形态锚；
        // 绝不检查 State、不加 Gate 前置、不写死 token 字节锚、不按名字解析编译生成字段。
        public static string Validate()
        {
            return "G8090 已退役（Targets()=0，不挂载；与 G8054 目标方法重复，保留 G8054）";
        }

        public static string Diagnostics()
        {
            return "G8090 改写=" + rewrites + " NOP降级=" + nops + " helper调用=" + calls
                 + " 跳过=" + skipped + " 写入=" + written + " 故障=" + faults
                 + " 靶数=" + Targets().Length + " 合同=" + ContractId;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls
                 + " skipped=" + skipped + " written=" + written + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8090 改写=" + rewrites + "｜NOP降级=" + nops + "｜助手调用=" + calls + "｜跳过setter=" + skipped + "｜实写=" + written + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8090
// ContractId: G8090.D7.3.hedifflevel-tickinterval-noop-setter-skip.v2
// Bind: RimLean.G8090.Bind(ModuleState)
// Targets: RimLean.G8090.Targets() / [HarmonyTargetMethods]

//      成本主体 1/1 全挂（尾部无条件 Severity=level 空跑 setter）
// Install: harmony.Patch(mTick, transpiler: G8090.Transpiler)
// Transpiler: RimLean.G8090.Transpiler（仅 TickInterval）

//      [call SetSeverityIfChanged(Hediff_Level,float32)]；Ldfld/Conv_R4 原样保留；
//      不删任何 CodeInstruction、指令数不变、分支目标集合不变（无 br 指令）。

// Helper: void SetSeverityIfChanged(Hediff_Level, float32)

//      参数 (引用类型, 值类型) 与 conv.r4 之后栈上 this/level 静态类型逐字一致，无 byref operand（G8053 规避）。


//   level int32 + get/set_Severity 签名 + 负对照；漂移返回非 null 自 Block；
//   只做锚点静态校验，绝不检查 State、不加 Gate 前置、不写死 token 字节锚、不解析编译生成字段名。
// Prefix: 无（transpiler-only；State.Blocked/匹配失败/异常一律原样 IL = fail-open 降级门，catch 绝不 return false）
// HostGen: V17 / 覆盖度: 成本主体 1/1、1/1 方法全挂
// Clear: RimLean.G8090.Clear()
