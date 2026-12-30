// ============================================================================
// G9133 · 任务警报标签：译文与稳定器余量按版本戳缓存（命中即返回，未命中交还原版）
//

// 现版实读 : CODE_SIZE=84B | INSNS=25 | maxstack=3 | locals=1 | STATIC=False（实例属性 getter，0 参数）
//            调用 9 次：Translate×1、get_CoreComp×1、DefaultInterpolatedStringHandler::.ctor×1、
//                      AppendFormatted×3、AppendLiteral×2、ToStringAndClear×1

//            （读法：现版 Assembly-CSharp.dll 方法体，用运行时权威 System.Reflection.Emit.OpCodes 表逐指令解码，

// 调用方   : QuestPartActivable::get_CachedAlert()（每次取 Alert 都在 active 分支重算 label ⇒ 热路径逐帧）
// 模块簇   : VC-RH-ALERT_LABEL_EXPLANATION_BUILD

//


//
// ── 被调方源码摘录 ①：同一类型内的 CoreComp（AlertLabel 直接调用它）──────────
//   private CompCerebrexCore CoreComp

//       get








//   ⇒ coreComp 非空时该 getter 是纯字段返回；coreComp 为空时会去 TryGetComp（core 为空则抛 NRE）。
//














//   ⇒ 依赖面 = LanguageDatabase.activeLanguage / defaultLanguage（LoadedLanguage 静态字段）+ Prefs.DevMode。
//
// ── 被调方源码摘录 ③：CompCerebrexCore::stabilizersRemaining ────────────────

//   ⇒ 公开实例 int 字段，由 Notify_StabilizerDisabled() 递减；比对该值即可判失效。
//
// ── 为什么可以改（严格等价性）────────────────────────────────────────────
//   本模块只有在「coreComp 字段已非空」时才接管：此时原版 CoreComp 的 getter 必定原样返回该字段
//   （不做 TryGetComp、不改任何状态）；coreComp 为空时一律放行，原版的 TryGetComp 与 NRE 照常发生。
//   命中条件 = 同一实例 + 同一 stabilizersRemaining + 同一 activeLanguage/defaultLanguage 引用 + 同一 DevMode。
//   缓存值不是自己拼的：未命中时让原版跑一遍，Postfix 把它的**真实返回值**原样存下，
//   所以标签文本（含 TaggedString 的标签剥除、数字的本地化格式）逐字等价，不存在重写公式的偏差。

//
// ── L5 / L7 自检（逐条核对）────────────────────────────────────────────

//     BindingFlags.Static 取字段集合并逐字段 f.IsStatic 再筛；coreComp 是实例字段（Validate 显式判
//     !IsStatic），经 DynamicMethod 委托按实例取值，绝不当静态靶读写；未对 Find 类做任何反射。
//   L7（Lazy 防线）：本类无静态构造函数；静态字段初始化器只有 entries（new ConditionalWeakTable）、
//     CreateEntryCallback（方法组）、shadowRemaining / callsUntilVerify（字面量常量），
//     均不读 Find.* / DefDatabase / Current.Game；[ThreadStatic] 字段全部无初始化器。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   · 锚点不合格（代际/极性/类型/IL 结构）⇒ Validate 非 null ⇒ 整模块不挂载（fail-closed）。
//   · coreComp 为空、补丁体异常 ⇒ 一律 return true 交还原版。
//   · 影子抽检：前 512 次命中与之后每 8192 次命中，让原版照跑并逐字比对，不一致立即停用。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9133", "任务警报标签：译文与余量缓存", 2, HostGen.V17)]
    public static class G9133
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（707）；打点见 Prefix（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效跳原体 / Miss=尝试未生效走原版；异常catch路径不计）。
        private const int Slot = 704;
        public const string ContractId = "G9133.VC-RH-ALERT_LABEL_EXPLANATION_BUILD.alert-label-memo.v1";
        public const string ContractDescription =
            "改什么：任务警报的标签文本（「稳定器剩余：N/3」）每次刷新都在重新查译文、重建字符串。\n"
            + "怎么走：原版每次都调 Translate 查一次译文表，再用插值处理器拼出整串、分配一个新 string。\n"
            + "为什么白跑：只要（稳定器剩余数、当前语言、开发模式）没变，拼出来的就是同一个字符串。\n"
            + "好处：本模块把「每帧重拼」改成「版本戳不变直接返回上次的串」，变了才让原版重算一次。\n"
            + "不改变什么：返回值永远是原版自己算出的那个串（本模块从不自己拼字符串）；\n"
            + "取不到核心组件时一律交还原版，原版该抛的异常照抛。\n"
            + "安全网：挂载前核对代际、成员极性、目标方法 IL 结构（权威操作码表逐条解码并自校准）；\n"
            + "前 512 次命中与之后每 8192 次命中做影子比对，不一致立即停用；补丁体抛异常一律放行原版。";

        // ── 现版实读的证词数字：只作记录与 Report 展示，不作放行硬门（结构断言才是门）──
        private const int EvidenceCodeSize = 84;      // 记录用：84 B / 25 条指令
        private const int EvidenceInsnCount = 25;     // 记录用
        private const int EvidenceAppendFormatted = 3;
        private const int ShadowCalls = 512;          // 挂载后前 N 次命中逐次影子比对
        private const int VerifyEvery = 8192;         // 之后每 N 次命中再抽一次

        private static Type hostType;
        private static MethodInfo targetMethod;
        private static FieldInfo coreCompField;
        private static Func<object, object> coreCompGetter;
        private static FieldInfo stabilizersField;
        private static bool resolved;

        // 锚点实测读数（只读展示，不参与放行判定）
        private static int anchorCodeSize = -1;
        private static int anchorInsnCount = -1;
        private static int anchorTranslateCalls = -1;
        private static int anchorCoreCompCalls = -1;
        private static int anchorStabilizerLoads = -1;
        private static int anchorToStringCalls = -1;
        private static int anchorAppendFormatted = -1;

        private static long calls, hits, misses, fallbacks, faults, stores, shadowChecks, shadowMismatches;
        private static int shadowRemaining = ShadowCalls;
        private static int callsUntilVerify = VerifyEvery;
        private static bool fastDisabled;

        private sealed class Entry
        {
            public string Label;
            public int Remaining;
            public object ActiveLanguage;
            public object DefaultLanguage;
            public bool DevMode;
        }

        private static ConditionalWeakTable<object, Entry> entries = new ConditionalWeakTable<object, Entry>();
        private static readonly ConditionalWeakTable<object, Entry>.CreateValueCallback CreateEntryCallback = CreateEntry;

        // 跨 Prefix/Postfix 的配对状态：按线程隔离，避免并发写入互相串味
        [ThreadStatic] private static bool pendingArmed;
        [ThreadStatic] private static string pendingShadow;
        [ThreadStatic] private static int pendingRemaining;
        [ThreadStatic] private static object pendingActiveLanguage;
        [ThreadStatic] private static object pendingDefaultLanguage;
        [ThreadStatic] private static bool pendingDevMode;

        private static Entry CreateEntry(object key) { return new Entry(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            hostType = typeof(QuestPart_StabilizersRemainingAlert);
            targetMethod = AccessTools.Method(hostType, "get_AlertLabel", Type.EmptyTypes);
            coreCompField = AccessTools.Field(hostType, "coreComp");
            coreCompGetter = BuildFieldGetter(hostType, coreCompField);
            stabilizersField = AccessTools.Field(typeof(CompCerebrexCore), "stabilizersRemaining");
        }

        /// <summary>把私有实例字段读成无装箱的委托；失败返回 null（Validate 会拒绝挂载）。</summary>
        private static Func<object, object> BuildFieldGetter(Type owner, FieldInfo field)
        {
            if (owner == null || field == null || field.IsStatic) return null;
            try
            {
                DynamicMethod dm = new DynamicMethod("G9133_Get_" + field.Name, typeof(object),
                    new Type[] { typeof(object) }, typeof(G9133).Module, true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, owner);
                il.Emit(OpCodes.Ldfld, field);
                il.Emit(OpCodes.Ret);
                return (Func<object, object>)dm.CreateDelegate(typeof(Func<object, object>));
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9133", e); return null; }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodBase t = targetMethod;
            if (t == null || harmony == null) return;
            MethodInfo pre = typeof(G9133).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9133).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(t,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9133 仅支持 RimWorld 1.7";
            if (hostType == null) return "G9133 找不到 QuestPart_StabilizersRemainingAlert";
            if (targetMethod == null) return "G9133 目标方法 QuestPart_StabilizersRemainingAlert::get_AlertLabel 缺失";
            if (targetMethod.IsStatic) return "G9133 目标方法应为实例方法（属性 getter，this 不占 __0）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9133 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(string)) return "G9133 目标返回类型=" + mi.ReturnType.FullName + "，要求 System.String";
            if (mi.GetParameters().Length != 0) return "G9133 目标参数个数=" + mi.GetParameters().Length + "，要求 0（属性 getter）";

            // 反射成员：非空 + 极性 + 类型（实例字段绝不可当静态靶）
            if (coreCompField == null) return "G9133 读不到 QuestPart_StabilizersRemainingAlert.coreComp";
            if (coreCompField.IsStatic) return "G9133 coreComp 字段不应是静态";
            if (coreCompField.FieldType != typeof(CompCerebrexCore))
                return "G9133 coreComp 字段类型=" + coreCompField.FieldType + "，要求 CompCerebrexCore";
            if (coreCompGetter == null) return "G9133 无法为 coreComp 建立取值委托";
            if (stabilizersField == null) return "G9133 读不到 CompCerebrexCore.stabilizersRemaining";
            if (stabilizersField.IsStatic) return "G9133 stabilizersRemaining 不应是静态字段";
            if (stabilizersField.FieldType != typeof(int))
                return "G9133 stabilizersRemaining 类型=" + stabilizersField.FieldType + "，要求 System.Int32";

            
            string ilError = ScanIl(targetMethod);
            if (ilError != null) return "G9133 " + ilError;
            if (anchorTranslateCalls != 1)
                return "G9133 目标体内 Translator::Translate 调用=" + anchorTranslateCalls + "，要求 1";
            if (anchorCoreCompCalls != 1)
                return "G9133 目标体内 get_CoreComp 调用=" + anchorCoreCompCalls + "，要求 1";
            if (anchorStabilizerLoads != 1)
                return "G9133 目标体内 stabilizersRemaining 读取=" + anchorStabilizerLoads + "，要求 1";
            if (anchorToStringCalls != 1)
                return "G9133 目标体内 ToStringAndClear 调用=" + anchorToStringCalls + "，要求 1";
            if (anchorAppendFormatted < 2)
                return "G9133 目标体内 AppendFormatted 调用=" + anchorAppendFormatted + "，要求>=2";

            MethodInfo mPre = typeof(G9133).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9133 Prefix 方法缺失";
            MethodInfo mPost = typeof(G9133).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null) return "G9133 Postfix 方法缺失";
            return null;
        }

        // ── 补丁体：实例靶必须用 __instance；命中即给结果并跳过原版，其余一律放行 ──────
        private static bool Prefix(QuestPart_StabilizersRemainingAlert __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            pendingArmed = false;
            pendingShadow = null;
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (fastDisabled) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Func<object, object> getter = coreCompGetter;
                if (getter == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                CompCerebrexCore comp = getter(__instance) as CompCerebrexCore;
                if (comp == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原版将走 TryGetComp（可能 NRE）⇒ 交还原版

                int remaining = comp.stabilizersRemaining;
                object activeLanguage = LanguageDatabase.activeLanguage;
                object defaultLanguage = LanguageDatabase.defaultLanguage;
                bool devMode = Prefs.DevMode;

                Entry e;
                if (entries.TryGetValue(__instance, out e) && e != null && e.Label != null
                    && e.Remaining == remaining
                    && ReferenceEquals(e.ActiveLanguage, activeLanguage)
                    && ReferenceEquals(e.DefaultLanguage, defaultLanguage)
                    && e.DevMode == devMode)
                {
                    if (shadowRemaining > 0 || callsUntilVerify <= 0)
                    {
                        if (shadowRemaining > 0) shadowRemaining--; else callsUntilVerify = VerifyEvery;
                        pendingArmed = true;
                        pendingShadow = e.Label;
                        pendingRemaining = remaining;
                        pendingActiveLanguage = activeLanguage;
                        pendingDefaultLanguage = defaultLanguage;
                        pendingDevMode = devMode;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;                       // 影子模式：原版照跑，Postfix 比对
                    }
                    callsUntilVerify--;
                    __result = e.Label;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingArmed = true;
                pendingRemaining = remaining;
                pendingActiveLanguage = activeLanguage;
                pendingDefaultLanguage = defaultLanguage;
                pendingDevMode = devMode;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                fastDisabled = true;
                try { if (State != null) Gate.Block(State, "G9133.警报标签缓存/" + Gate.Desc(ex)); } catch { }
                return true;                           // Fail-safe：任何异常必回落原生
            }
        }

        private static void Postfix(QuestPart_StabilizersRemainingAlert __instance, string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (pendingShadow != null)
            {
                string expected = pendingShadow;
                pendingShadow = null;
                shadowChecks++;
                if (!string.Equals(expected, __result, StringComparison.Ordinal))
                {
                    shadowMismatches++;
                    fastDisabled = true;
                    try { if (State != null) Gate.Block(State, "G9133.影子校验不一致：缓存与重算不等"); } catch { }
                }
            }
            if (!pendingArmed) return;
            pendingArmed = false;
            if (__instance == null || __result == null) return;
            try
            {
                Entry e = entries.GetValue(__instance, CreateEntryCallback);
                if (e == null) return;
                e.Label = __result;
                e.Remaining = pendingRemaining;
                e.ActiveLanguage = pendingActiveLanguage;
                e.DefaultLanguage = pendingDefaultLanguage;
                e.DevMode = pendingDevMode;
                stores++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9133", e); }
        }

        
        private static string ScanIl(MethodBase host)
        {
            MethodBody body = host.GetMethodBody();
            if (body == null) return "目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "目标方法 IL 为空";
            Dictionary<int, OpCode> table = BuildOpTable();
            if (table.Count < 200) return "操作码表条目数=" + table.Count + "，权威表读取不完整";
            Module module = host.Module;
            int pos = 0;
            int insns = 0;
            int translate = 0, coreComp = 0, stabLoads = 0, toStringAndClear = 0, appendFormatted = 0;
            while (pos < il.Length)
            {
                int at = pos;
                int b = il[pos++];
                int key = b;
                if (b == 0xFE)
                {
                    if (pos >= il.Length) return "双字节前缀不完整@IL_" + at.ToString("X4");
                    key = 0xFE00 | il[pos++];
                }
                OpCode op;
                if (!table.TryGetValue(key, out op)) return "未知操作码 0x" + key.ToString("X4") + "@IL_" + at.ToString("X4");
                insns++;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                    case OperandType.ShortInlineBrTarget:
                        pos += 1;
                        break;
                    case OperandType.InlineVar:
                        pos += 2;
                        break;
                    case OperandType.ShortInlineR:
                    case OperandType.InlineI:
                    case OperandType.InlineBrTarget:
                        pos += 4;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        pos += 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > il.Length) return "InlineSwitch 越界@IL_" + at.ToString("X4");
                        int n = BitConverter.ToInt32(il, pos);
                        if (n < 0 || pos + 4 + 4L * n > il.Length) return "InlineSwitch 计数异常@IL_" + at.ToString("X4");
                        pos += 4 + 4 * n;
                        break;
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineString:
                    case OperandType.InlineSig:
                    case OperandType.InlineTok:
                    {
                        if (pos + 4 > il.Length) return "操作数越界@IL_" + at.ToString("X4");
                        int tok = BitConverter.ToInt32(il, pos);
                        pos += 4;
                        if (op.OperandType == OperandType.InlineMethod)
                        {
                            MethodBase callee = null;
                            try { callee = module.ResolveMethod(tok, null, null); } catch (Exception e) { Probe.ReportException(Slot, "G9133", e); callee = null; }
                            if (callee != null)
                            {
                                Type decl = callee.DeclaringType;
                                string declName = decl == null ? "" : decl.Name;
                                if (callee.Name == "Translate" && declName == "Translator") translate++;
                                else if (callee.Name == "get_CoreComp" && decl == hostType) coreComp++;
                                else if (callee.Name == "ToStringAndClear" && declName == "DefaultInterpolatedStringHandler") toStringAndClear++;
                                else if (callee.Name == "AppendFormatted") appendFormatted++;
                            }
                        }
                        else if (op.OperandType == OperandType.InlineField)
                        {
                            FieldInfo f = null;
                            try { f = module.ResolveField(tok, null, null); } catch (Exception e) { Probe.ReportException(Slot, "G9133", e); f = null; }
                            if (f != null && f.DeclaringType == typeof(CompCerebrexCore) && f.Name == "stabilizersRemaining") stabLoads++;
                        }
                        break;
                    }
                    default:
                        return "未处理的操作数类型 " + op.OperandType + "@IL_" + at.ToString("X4");
                }
                if (pos > il.Length) return "操作数越过方法体末尾@IL_" + at.ToString("X4");
            }
            if (pos != il.Length) return "IL 自校准失败 consumed=" + pos + " codeSize=" + il.Length;
            anchorCodeSize = il.Length;
            anchorInsnCount = insns;
            anchorTranslateCalls = translate;
            anchorCoreCompCalls = coreComp;
            anchorStabilizerLoads = stabLoads;
            anchorToStringCalls = toStringAndClear;
            anchorAppendFormatted = appendFormatted;
            return null;
        }

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            Dictionary<int, OpCode> table = new Dictionary<int, OpCode>(512);
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo f = fields[i];
                if (f.FieldType != typeof(OpCode)) continue;
                if (!f.IsStatic) continue;
                OpCode op = (OpCode)f.GetValue(null);
                table[op.Value & 0xFFFF] = op;
            }
            return table;
        }

        // ── 诊断 ─────────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G9133 调用=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜放行原版=" + fallbacks
                + "｜故障=" + faults + "｜写入=" + stores
                + "｜影子比对=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                + "｜影子余额=" + shadowRemaining + "｜快速路径=" + (fastDisabled ? "已停用" : "启用")
                + "｜锚点 codeSize=" + anchorCodeSize + " insns=" + anchorInsnCount
                + " Translate=" + anchorTranslateCalls + " get_CoreComp=" + anchorCoreCompCalls
                + " ldfld:stabilizersRemaining=" + anchorStabilizerLoads
                + " ToStringAndClear=" + anchorToStringCalls + " AppendFormatted=" + anchorAppendFormatted
                + "（证词 " + EvidenceCodeSize + "B/" + EvidenceInsnCount + " 指令/AppendFormatted " + EvidenceAppendFormatted + "）";
        }

        public static void Clear()
        {
            calls = hits = misses = fallbacks = faults = stores = shadowChecks = shadowMismatches = 0;
            shadowRemaining = ShadowCalls;
            callsUntilVerify = VerifyEvery;
            fastDisabled = false;
            pendingArmed = false;
            pendingShadow = null;
            entries = new ConditionalWeakTable<object, Entry>();
        }
    }
}
