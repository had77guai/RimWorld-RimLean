// ============================================================================
// G9108 · 显存表页脚文本的变化检测与免重建

//   簇 VC-RH-VRAM_TABLE_SYNC_EXPORT · 频率 HOT_FRAME

//



//   局部变量 2 个：[0] System.Text.StringBuilder / [1] Waylith.Graphics.GpuMemorySummary（值类型）
//   被调者计数：StringBuilder::Append=10 · StringBuilder::Clear=1 · Object::ToString=1 ·
//     VramProfiler::FormatBytes=4 · VramProfiler::get_Root=2 · Node::get_TotalBytes=1 ·
//     Node::get_DeltaBytes=1 · ProfilerVramTable::get_HasBaseline=1 · ProfilerVramTable::AppendSignedBytes=1 ·
//     GpuMemoryReport::TryGetSummary=1 · GpuMemorySummary 的 get_DriverReported /
//     get_DeviceLocalDriverUsageBytes / get_DeviceLocalBudgetBytes / get_HostVmaAllocationBytes 各 1

//   字面量（用户串堆逐字）："tracked " / " / \u0394 since baseline " / " / driver " / " / VMA est. " /
//     " used / " / " budget" / " / sysmem "

//     ⇒ 同一个实例上两次 WriteFooter 之间若无人改写 footer，它必仍等于上次写入的串内容。
//

//   WriteFooter 每帧（HOT_FRAME，Refresh 末尾必调）无条件重建整条页脚：
//   · 4 次 VramProfiler::FormatBytes（每次新分配一个字符串）；
//   · 10 次 StringBuilder::Append（含 AppendSignedBytes 内部那 1 次）；
//   · 末尾 scratch.ToString() 再分配一个整串。
//   而这些输入（Root.TotalBytes / HasBaseline / Root.DeltaBytes / GPU 摘要四字段）多数帧不变，
//   重建出来的串与上一帧逐字相同 ⇒ 纯属重复劳动与重复分配。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 接管方法体（返回 false）：
//     ① 先按原版方式把输入全取一遍（Root.TotalBytes、HasBaseline、必要时 Root.DeltaBytes、
//        TryGetSummary 与四个摘要字段）——取值不能省，否则可能交出过期页脚；
//     ② 与同一实例上一次的键逐字段比较，全等即命中：不再 FormatBytes、不再 10 次 Append、
//        不再 ToString，只把共享 scratch 恢复成命中串（Clear + 一次 Append，零分配），footer 不动；
//     ③ 未命中才按原版逐条重建，并写回 footer。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 文本逐字一致：重建路径与原版同一批字面量、同一调用顺序、同一 FormatBytes 规则。
//   · 键完备：页脚文本只由这些输入决定（总字节、是否有基线、基线增量、有无摘要、摘要的
//     DriverReported 与 3 个字节数）——键包含全部它们，全等则文本必同。
//   · footer 字段：命中时不写；全类型扫描保证除 .ctor 与 WriteFooter 外无人写它。
//   · 共享 scratch：命中时 Clear + Append(命中串)，内容与原版跑完后的内容一致。
//   · 字符串身份：原版每帧新分配一个内容相同的串，本模块复用旧串；项目内无 ReferenceEquals 依赖。
//   · 多实例：命中要求 __instance 与上次同一对象，避免两个表互相串页脚。
//   · 前缀内任何异常一律 return true，交还原版执行（原版第一步就 Clear，看不到半截内容）。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一且声明类型 ProfilerVramTable / 实例极性 / 返回 void / 0 形参 /

//   字节形态锚 / StringBuilder::Append=10 / FormatBytes=4 / get_Root=2 / TryGetSummary=1 /
//   Object::ToString=1 / footer 全类型写入点=2 且目标内=1 / Prefix 签名 (ProfilerVramTable)。
//   任一条不成立 => 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse.ProfilerUI;
using Waylith.Graphics;
using Waylith.Profiling;

namespace RimLean
{
    [LeanModule("G9108", "显存表页脚文本的变化检测与免重建", 1, HostGen.V17)]
    public static class G9108
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（851）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 850;

        public const string ContractId = "G9108.VC-RH-VRAM_TABLE_SYNC_EXPORT.write-footer-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerVramTable::WriteFooter@0x06003F16"
            + "（1.7 当前版本实测 codeSize=212 / 59 条指令 / 实例方法 / 无参 / 返回 void / 0 个异常处理块）。\n"
            + "消除的成本：每帧无条件重建页脚文本——4 次字节格式化、10 次 StringBuilder 追加、末尾一次整串分配，"
            + "而多数帧的输入根本没变，重建结果与上一帧逐字相同。\n"
            + "做法：前缀先按原版方式取齐输入（总字节 / 有无基线 / 基线增量 / GPU 摘要四字段），"
            + "与同一实例上次的键全等即命中：跳过格式化与整串分配，只把共享 scratch 恢复成命中串；"
            + "未命中才按原版逐条重建并写回 footer。\n"
            + "严格等价依据：字面量与追加顺序与原版逐条一致；键由决定文本的全部输入组成；"
            + "footer 在整类型内只有 .ctor 与 WriteFooter 两处写入；命中要求同一实例。\n"
            + "安全阀：方法体长度、局部变量类型、异常处理块数、字节形态、成员引用计数、footer 写入点分布"
            + "任一条不符即不挂载；前缀内任何异常一律放行原版。";

        
        private const int AnchorIlBytes = 212;
        private const int AnchorAppendRefs = 10;
        private const int AnchorFormatBytesRefs = 4;
        private const int AnchorRootRefs = 2;
        private const int AnchorTryGetSummaryRefs = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo footerField;
        private static bool resolved;

        private static long calls, hits, rebuilds, gateOff, fallbacks;

        // 记忆键：决定页脚文本的全部输入（外加实例身份，防多实例互串）
        private static object lastInstance;
        private static bool keyReady;
        private static long keyTotal;
        private static bool keyHasBaseline;
        private static long keyDelta;
        private static bool keyHasSummary;
        private static bool keyDriver;
        private static long keyDriverUsage;
        private static long keyBudget;
        private static long keySysmem;
        private static string lastFooter = "";

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(ProfilerVramTable), "WriteFooter", Type.EmptyTypes);
                footerField = AccessTools.Field(typeof(ProfilerVramTable), "footer");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9108", e);
                targetMethod = null;
                footerField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9108).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9108 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9108 原 WriteFooter() 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.ProfilerUI.ProfilerVramTable")
                return "G9108 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9108 锚点不是方法";
            if (mi.IsStatic)
                return "G9108 锚点应为实例方法（当前版本 mdStatic=False），须用 __instance 绑定";
            if (mi.ReturnType != typeof(void)) return "G9108 锚点返回类型异常（应为 void）";
            if (mi.GetParameters().Length != 0) return "G9108 锚点形参形态异常（应为 0 个形参）";

            if (footerField == null) return "G9108 反射成员 footer 缺失";
            if (footerField.IsStatic) return "G9108 footer 极性异常（应为实例字段）";
            if (footerField.FieldType != typeof(string)) return "G9108 footer 类型异常：" + footerField.FieldType.FullName;

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9108 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9108 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != 2)
                return "G9108 锚点局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求2";
            if (locals[0].LocalType != typeof(StringBuilder)) return "G9108 局部变量0应为 StringBuilder";
            if (locals[1].LocalType != typeof(GpuMemorySummary)) return "G9108 局部变量1应为 GpuMemorySummary";

            IList<ExceptionHandlingClause> ehs = body.ExceptionHandlingClauses;
            if (ehs != null && ehs.Count != 0)
                return "G9108 锚点异常处理块数=" + ehs.Count + "，要求0";

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            string refErr =
                CheckRefs(t, typeof(StringBuilder), "Append", AnchorAppendRefs, "StringBuilder.Append")
                ?? CheckRefs(t, typeof(VramProfiler), "FormatBytes", AnchorFormatBytesRefs, "VramProfiler.FormatBytes")
                ?? CheckRefs(t, typeof(VramProfiler), "get_Root", AnchorRootRefs, "VramProfiler.get_Root")
                ?? CheckRefs(t, typeof(StringBuilder), "Clear", 1, "StringBuilder.Clear")
                ?? CheckRefs(t, typeof(GpuMemoryReport), "TryGetSummary", AnchorTryGetSummaryRefs, "GpuMemoryReport.TryGetSummary")
                ?? CheckRefs(t, typeof(object), "ToString", 1, "Object.ToString");
            if (refErr != null) return refErr;

            string writerErr = CheckFooterWriters();
            if (writerErr != null) return writerErr;

            MethodInfo pre = typeof(G9108).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9108 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 1 || pp[0].ParameterType != typeof(ProfilerVramTable))
                return "G9108 Prefix 形参形态异常（要求 ProfilerVramTable __instance）";
            return null;
        }

        // 当前版本 mdStatic=False => 实例方法，用 __instance 绑定（绝不用 __0）。
        private static bool Prefix(ProfilerVramTable __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); gateOff++; return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }

                // ① 与锁定实例不同 => 键作废，按未命中处理（防两个表互串页脚）
                bool sameInstance = ReferenceEquals(__instance, lastInstance);

                long total = VramProfiler.Root.TotalBytes;
                bool hasBaseline = __instance.HasBaseline;
                long delta = hasBaseline ? VramProfiler.Root.DeltaBytes : 0L;

                GpuMemorySummary summary;
                bool hasSummary = GpuMemoryReport.TryGetSummary(out summary);
                bool driver = false;
                long driverUsage = 0L;
                long budget = 0L;
                long sysmem = 0L;
                if (hasSummary)
                {
                    driver = summary.DriverReported;
                    driverUsage = summary.DeviceLocalDriverUsageBytes;
                    budget = summary.DeviceLocalBudgetBytes;
                    sysmem = summary.HostVmaAllocationBytes;
                }

                // ② 键全等即命中：不格式化、不追加、不分配
                if (sameInstance && keyReady
                    && total == keyTotal && hasBaseline == keyHasBaseline && delta == keyDelta
                    && hasSummary == keyHasSummary
                    && (!hasSummary || (driver == keyDriver && driverUsage == keyDriverUsage
                                        && budget == keyBudget && sysmem == keySysmem)))
                {
                    StringBuilder scratchHit = ProfilerGui.Scratch;
                    scratchHit.Clear();
                    scratchHit.Append(lastFooter);
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }

                // ③ 未命中：按原版逐条重建
                StringBuilder scratch = ProfilerGui.Scratch;
                scratch.Clear();
                scratch.Append("tracked ").Append(VramProfiler.FormatBytes(total));
                if (hasBaseline)
                {
                    scratch.Append(" / \u0394 since baseline ");
                    AppendSignedBytes(scratch, delta);
                }
                if (hasSummary)
                {
                    scratch.Append(driver ? " / driver " : " / VMA est. ")
                        .Append(VramProfiler.FormatBytes(driverUsage)).Append(" used / ")
                        .Append(VramProfiler.FormatBytes(budget))
                        .Append(" budget").Append(" / sysmem ")
                        .Append(VramProfiler.FormatBytes(sysmem));
                }
                string text = scratch.ToString();
                footerField.SetValue(__instance, text);

                lastInstance = __instance;
                lastFooter = text;
                keyTotal = total;
                keyHasBaseline = hasBaseline;
                keyDelta = delta;
                keyHasSummary = hasSummary;
                keyDriver = driver;
                keyDriverUsage = driverUsage;
                keyBudget = budget;
                keySysmem = sysmem;
                keyReady = true;
                if (meter) ModuleProbe.Hit(Slot);
                rebuilds++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9108", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 与原版 ProfilerVramTable::AppendSignedBytes 逐条同构（同一 FormatBytes 规则、同一符号规则）
        private static void AppendSignedBytes(StringBuilder builder, long bytes)
        {
            if (bytes == 0L)
            {
                builder.Append('0');
            }
            else
            {
                builder.Append(bytes > 0 ? '+' : '-').Append(VramProfiler.FormatBytes(System.Math.Abs(bytes)));
            }
        }

        public static void Clear()
        {
            calls = hits = rebuilds = gateOff = fallbacks = 0;
            lastInstance = null;
            keyReady = false;
            keyTotal = 0L;
            keyHasBaseline = false;
            keyDelta = 0L;
            keyHasSummary = false;
            keyDriver = false;
            keyDriverUsage = 0L;
            keyBudget = 0L;
            keySysmem = 0L;
            lastFooter = "";
        }

        public static string Report()
        {
            return "G9108 进入=" + calls + "｜命中=" + hits + "｜重建=" + rebuilds
                 + "｜门控关闭=" + gateOff + "｜异常回落=" + fallbacks;
        }

        // 当前版本结构锚：把关键字节逐位钉死（索引全部来自当前版本 dump）。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9108 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x7E) return "G9108 形态漂移：开头不是 ldsfld Scratch";
            if (il[5] != 0x0A) return "G9108 形态漂移：不是 stloc.0";
            if (il[6] != 0x06) return "G9108 形态漂移：不是 ldloc.0";
            if (il[7] != 0x6F) return "G9108 形态漂移：Clear 不是 callvirt";
            if (il[12] != 0x26) return "G9108 形态漂移：Clear 之后不是 pop";
            if (il[14] != 0x72) return "G9108 形态漂移：首段文本不是 ldstr";
            if (il[206] != 0x7D) return "G9108 形态漂移：结尾不是 stfld footer";
            if (il[211] != 0x2A) return "G9108 形态漂移：结尾不是 ret";
            return null;
        }

        // footer 的写入面：全类型必须恰好 2 处（.ctor 初值 + WriteFooter），且目标内恰好 1 处。
        // 这是命中路径「不写 footer 也仍然正确」的前提。
        private static string CheckFooterWriters()
        {
            Type host = typeof(ProfilerVramTable);
            const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Instance
                                     | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            List<MethodBase> methods = new List<MethodBase>();
            methods.AddRange(host.GetMethods(all));
            methods.AddRange(host.GetConstructors(all));

            int total = 0;
            int inTarget = 0;
            for (int i = 0; i < methods.Count; i++)
            {
                int n = CountFieldStores(methods[i]);
                total += n;
                if (methods[i].Equals(targetMethod)) inTarget += n;
            }
            if (total != 2)
                return "G9108 footer 全类型写入点数=" + total + "，要求2（.ctor 初值 + WriteFooter）";
            if (inTarget != 1)
                return "G9108 WriteFooter 内 footer 写入点数=" + inTarget + "，要求1";
            return null;
        }

        private static int CountFieldStores(MethodBase host)
    {
        if (host == null) return 0;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return 0;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x7D) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
            FieldInfo f = m as FieldInfo;
            if (f != null && f.Name == "footer" && f.DeclaringType == footerField.DeclaringType) n++;
        }
        return n;
    }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9108 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        // 统计方法体内解析到 (owner, member) 的 token 数。
        
        private static int CountRefs(MethodBase host, Type owner, string member)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
if (m == null || m.Name != member) continue;
                Type dt = m.DeclaringType;
                if (dt == null) continue;
                if (dt == owner) { n++; continue; }
                if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
        }
        return n;
    }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9108", e); return null; }
        }
    }
}
