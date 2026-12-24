// ============================================================================
// G9086 · Verse.ProfilerUI.ProfilerSettingsDrawer::RefreshTargetMatches()
//          目标匹配刷新：复用 List 缓冲、按值缓存计数文本，

//


//
























//             字段：targetsDraft=1 / targetsMatchText=1 / targetsUnmatchedText=1 / targetsDirty=3

//
// ── 成本本体 ────────────────────────────────────────────────────────────────

//   重新格式化成字符串。刷新是 ON_DEMAND，但一次刷新里这两笔都是可避免的重复分配。
//
// ── 机制（转译器：只做两处「栈形状守恒」的原地替换）──────────────────────────




//   两处替换都不新增/删除指令、不改跳转目标、不搬 Label，原控制流与两处回边原样保留；
//   原方法里的全部字符串字面量仍由原指令使用（本模块不复制也不改写任何字面量）。
//
// ── 严格等价性论证 ──────────────────────────────────────────────────────────
//   1 缓冲：matched 列表只在方法内被 Add / get_Count / String::Join 使用，从不逃逸

//   2 文本：FormatInt 返回的就是 value.ToString(format) 在同一区域下的同一结果，按值比较相等。
//   3 次序：其余指令逐条未改，写入字段的次序与值不变（targetsMatchText → targetsUnmatchedText → targetsDirty）。
//   4 主线程执行；无 Rand 调用点；无枚举序改动；无存档写入。
//   5 异常：转译器整体 try/catch，匹配数不符即整段返回原指令列表；运行期两个辅助方法各自兜底。
//
// ── 已知残差（如实声明）──────────────────────────────────────────────────────
//   · 只消除「List 分配」与「同一整数重复格式化」；String::Concat / String::Join 两处拼接仍照原样分配（部分覆盖，不夸大）。
//   · FormatInt 以区域名判失效：同一文化对象被就地改写时不会失效（与 G9085 同源残差）。
//   · 缓冲池按线程各自持有 4 个槽轮转，重入超过 4 层时退回新分配（不影响正确性）。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   模块未启用 / 成员缺失 / Validate 未过 / 转译锚点不符 / 任何异常 ⇒ 一律走原生路径。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9086", "目标匹配刷新的缓冲复用与计数文本缓存", 1, HostGen.V17)]
    public static class G9086
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(843)，四槽打点见 RentBuffer 与 FormatInt（Probe.S2SlotsReady 门控）。
        private const int Slot = 842;

        public const string ContractId = "G9086.VC-RH-PROFILER_SETTINGS_DRAWER.refresh-target-matches-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerSettingsDrawer::RefreshTargetMatches@0x06003E92"
            + "（1.7 实测：实例方法 / 无参 / 返回 void / codeSize=236 / 88 条指令 / 2 处回边）。"
            + "消除的成本：每次刷新新建 List<string> 及其内部数组，并把同一计数整数重复格式化成字符串。"
            + "做法：转译器做两处栈形状守恒的原地替换——newobj List<string>::.ctor 换成复用缓冲的静态方法，"
            + "Int32::ToString(string) 换成按（值, 格式, 区域）缓存的静态方法。"
            + "行为严格等价依据：缓冲列表在方法内不逃逸（IL 实读无写入字段、无返回、无捕获）；"
            + "缓存返回的是同一输入下 ToString 的同一结果；其余指令逐条未改、回边与跳转目标原样；"
            + "主线程、无 Rand、无存档写入。"
            + "安全阀：模块未启用、成员缺失、Validate 未过、转译锚点不符或任何异常 => 走原生路径。"
            + "触发条件：设置抽屉里手动刷新目标匹配时（ON_DEMAND）。";

        // ── 1.7 实测锚点（改坏任一 => Validate 由 PASS 转 BLOCKED）──
        private const int TargetCodeSize = 236;
        private const int TargetInsns = 88;
        private const int TargetNewobj = 1;
        private const int TargetRet = 1;
        private const int TargetListCtorCalls = 1;
        private const int TargetListAddCalls = 1;
        private const int TargetListItemCalls = 3;
        private const int TargetListCountCalls = 5;
        private const int TargetCountMatchesCalls = 1;
        private const int TargetSplitTargetsCalls = 1;
        private const int TargetIntToStringCalls = 1;
        private const int TargetConcatCalls = 2;
        private const int TargetJoinCalls = 1;
        private const int TargetTargetsGetterCalls = 1;
        private const int TargetStringInequalityCalls = 1;
        private const int TargetBlt = 1;
        private const int TargetBge = 1;
        private const int TargetStfld = 4;
        private const int TargetLdfld = 2;
        private const int TargetDraftFieldAccess = 1;
        private const int TargetMatchTextFieldAccess = 1;
        private const int TargetUnmatchedTextFieldAccess = 1;
        private const int TargetDirtyFieldAccess = 3;

        private const int PoolSize = 4;

        private static Type drawerType;
        private static MethodInfo targetMethod;
        private static MethodInfo rentBufferMethod;
        private static MethodInfo formatIntMethod;
        private static bool resolved;

        // ── 缓冲池：每线程 4 槽轮转，取用时必先清空 ──
        // [ThreadStatic] 字段不得带初始化器，故全部惰性创建（不生成 .cctor）。
        [ThreadStatic] private static List<string>[] rentPool;
        [ThreadStatic] private static int rentCursor;

        // ── 计数文本缓存：键 =（值, 格式串, 区域名）──
        private static bool fmtValid;
        private static int fmtValue;
        private static string fmtFormat;
        private static string fmtCulture;
        private static string fmtText;

        // ── 真实运行时读数（Report）──
        private static long rentHits;
        private static long rentMisses;
        private static long fmtHits;
        private static long fmtMisses;
        private static long transpiled;
        private static long transpileFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open
            try
            {
                drawerType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerSettingsDrawer");
                if (drawerType == null) return;
                targetMethod = AccessTools.Method(drawerType, "RefreshTargetMatches", Type.EmptyTypes);
                rentBufferMethod = typeof(G9086).GetMethod("RentBuffer", BindingFlags.Static | BindingFlags.NonPublic);
                formatIntMethod = typeof(G9086).GetMethod("FormatInt", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                rentBufferMethod = null;
                formatIntMethod = null;
                if (State != null) State.Reason = "G9086 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁（本类不写 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo trans = AccessTools.Method(typeof(G9086), "Transpiler", null, null);
            if (trans == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(trans));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9086 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            if (drawerType == null)
                return "G9086 目标类型缺失：Verse.ProfilerUI.ProfilerSettingsDrawer";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9086 目标方法缺失：ProfilerSettingsDrawer::RefreshTargetMatches()";
            if (t.DeclaringType != drawerType)
                return "G9086 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            // 1.7 实测 mdStatic=False：实例靶，本模块不注入 __instance（转译器不需要），但极性必须核对。
            if (t.IsStatic)
                return "G9086 目标极性错误：1.7 实测 RefreshTargetMatches 为实例方法（mdStatic=False）";
            if (t.ReturnType != typeof(void))
                return "G9086 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";
            if (t.GetParameters().Length != 0)
                return "G9086 目标形参数异常：" + t.GetParameters().Length + "，1.7 实测 0（无参）";

            if (rentBufferMethod == null) return "G9086 辅助方法缺失：RentBuffer()";
            if (!rentBufferMethod.IsStatic || rentBufferMethod.ReturnType != typeof(List<string>)
                || rentBufferMethod.GetParameters().Length != 0)
                return "G9086 RentBuffer 形态异常：要求 static List<string> RentBuffer()";
            if (formatIntMethod == null) return "G9086 辅助方法缺失：FormatInt(ref int, string)";
            ParameterInfo[] fp = formatIntMethod.GetParameters();
            if (!formatIntMethod.IsStatic || formatIntMethod.ReturnType != typeof(string)
                || fp.Length != 2 || fp[0].ParameterType != typeof(int).MakeByRefType() || fp[1].ParameterType != typeof(string))
                return "G9086 FormatInt 形态异常：要求 static string FormatInt(ref int, string)";

            // ── 宿主字段：非空 + 极性 + 类型 ──
            FieldInfo fDraft = drawerType.GetField("targetsDraft", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fDraft == null) return "G9086 宿主字段缺失：targetsDraft";
            if (fDraft.IsStatic || fDraft.FieldType != typeof(string)) return "G9086 targetsDraft 形态异常：应为实例 string";
            FieldInfo fMatch = drawerType.GetField("targetsMatchText", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fMatch == null) return "G9086 宿主字段缺失：targetsMatchText";
            if (fMatch.IsStatic || fMatch.FieldType != typeof(string)) return "G9086 targetsMatchText 形态异常：应为实例 string";
            FieldInfo fUnmatched = drawerType.GetField("targetsUnmatchedText", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fUnmatched == null) return "G9086 宿主字段缺失：targetsUnmatchedText";
            if (fUnmatched.IsStatic || fUnmatched.FieldType != typeof(string)) return "G9086 targetsUnmatchedText 形态异常：应为实例 string";
            FieldInfo fDirty = drawerType.GetField("targetsDirty", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (fDirty == null) return "G9086 宿主字段缺失：targetsDirty";
            if (fDirty.IsStatic || fDirty.FieldType != typeof(bool)) return "G9086 targetsDirty 形态异常：应为实例 bool";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9086 锚点：RefreshTargetMatches codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9086 锚点：指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int oNew = S062IlScan.CountOp(t, "newobj");
            if (oNew != TargetNewobj)
                return "G9086 锚点：newobj=" + oNew + "，1.7 实测 " + TargetNewobj;
            int oRet = S062IlScan.CountOp(t, "ret");
            if (oRet != TargetRet)
                return "G9086 锚点：ret=" + oRet + "，1.7 实测 " + TargetRet;
            int oBlt = S062IlScan.CountOp(t, "blt.s");
            if (oBlt != TargetBlt)
                return "G9086 锚点：blt.s=" + oBlt + "，1.7 实测 " + TargetBlt + "（第一处回边）";
            int oBge = S062IlScan.CountOp(t, "bge.s");
            if (oBge != TargetBge)
                return "G9086 锚点：bge.s=" + oBge + "，1.7 实测 " + TargetBge + "（第二处回边）";
            int cCtor = S062IlScan.CountCall(t, ".ctor", "List");
            if (cCtor != TargetListCtorCalls)
                return "G9086 锚点：List<string>::.ctor=" + cCtor + "，1.7 实测 " + TargetListCtorCalls;
            int cAdd = S062IlScan.CountCall(t, "Add", "List");
            if (cAdd != TargetListAddCalls)
                return "G9086 锚点：List::Add=" + cAdd + "，1.7 实测 " + TargetListAddCalls;
            // get_Item / get_Count 的声明类型跨 List 与 Targets 的容器类型，故按方法名计、不限声明类型。
            int cItem = S062IlScan.CountCall(t, "get_Item", null);
            if (cItem != TargetListItemCalls)
                return "G9086 锚点：get_Item=" + cItem + "，1.7 实测 " + TargetListItemCalls;
            int cCount = S062IlScan.CountCall(t, "get_Count", null);
            if (cCount != TargetListCountCalls)
                return "G9086 锚点：get_Count=" + cCount + "，1.7 实测 " + TargetListCountCalls;
            int cMatches = S062IlScan.CountCall(t, "CountMatches", "ProfilerInstrumentation");
            if (cMatches != TargetCountMatchesCalls)
                return "G9086 锚点：CountMatches=" + cMatches + "，1.7 实测 " + TargetCountMatchesCalls;
            int cSplit = S062IlScan.CountCall(t, "SplitTargets", "ProfilerSettingsDrawer");
            if (cSplit != TargetSplitTargetsCalls)
                return "G9086 锚点：SplitTargets=" + cSplit + "，1.7 实测 " + TargetSplitTargetsCalls;
            int cToStr = S062IlScan.CountCall(t, "ToString", "Int32");
            if (cToStr != TargetIntToStringCalls)
                return "G9086 锚点：Int32::ToString=" + cToStr + "，1.7 实测 " + TargetIntToStringCalls;
            int cConcat = S062IlScan.CountCall(t, "Concat", "String");
            if (cConcat != TargetConcatCalls)
                return "G9086 锚点：String::Concat=" + cConcat + "，1.7 实测 " + TargetConcatCalls;
            int cJoin = S062IlScan.CountCall(t, "Join", "String");
            if (cJoin != TargetJoinCalls)
                return "G9086 锚点：String::Join=" + cJoin + "，1.7 实测 " + TargetJoinCalls;
            int cTargets = S062IlScan.CountCall(t, "get_Targets", "ProfilerInstrumentation");
            if (cTargets != TargetTargetsGetterCalls)
                return "G9086 锚点：get_Targets=" + cTargets + "，1.7 实测 " + TargetTargetsGetterCalls;
            int cNe = S062IlScan.CountCall(t, "op_Inequality", "String");
            if (cNe != TargetStringInequalityCalls)
                return "G9086 锚点：String::op_Inequality=" + cNe + "，1.7 实测 " + TargetStringInequalityCalls;
            int fDraftN = S062IlScan.CountField(t, "targetsDraft", "ProfilerSettingsDrawer");
            if (fDraftN != TargetDraftFieldAccess)
                return "G9086 锚点：targetsDraft 访问=" + fDraftN + "，1.7 实测 " + TargetDraftFieldAccess;
            int fMatchN = S062IlScan.CountField(t, "targetsMatchText", "ProfilerSettingsDrawer");
            if (fMatchN != TargetMatchTextFieldAccess)
                return "G9086 锚点：targetsMatchText 访问=" + fMatchN + "，1.7 实测 " + TargetMatchTextFieldAccess;
            int fUnmatchN = S062IlScan.CountField(t, "targetsUnmatchedText", "ProfilerSettingsDrawer");
            if (fUnmatchN != TargetUnmatchedTextFieldAccess)
                return "G9086 锚点：targetsUnmatchedText 访问=" + fUnmatchN + "，1.7 实测 " + TargetUnmatchedTextFieldAccess;
            int fDirtyN = S062IlScan.CountField(t, "targetsDirty", "ProfilerSettingsDrawer");
            if (fDirtyN != TargetDirtyFieldAccess)
                return "G9086 锚点：targetsDirty 访问=" + fDirtyN + "，1.7 实测 " + TargetDirtyFieldAccess;
            int oStfld = S062IlScan.CountOp(t, "stfld");
            if (oStfld != TargetStfld)
                return "G9086 锚点：stfld=" + oStfld + "，1.7 实测 " + TargetStfld;
            int oLdfld = S062IlScan.CountOp(t, "ldfld");
            if (oLdfld != TargetLdfld)
                return "G9086 锚点：ldfld=" + oLdfld + "，1.7 实测 " + TargetLdfld;

            // ── 结构锚点：转译器要替换的那两条指令必须真的存在且形状吻合 ──
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9086 锚点：IL 解码失败（" + derr + "）";
            bool sawListCtor = false;
            bool sawIntToString = false;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase callee = decoded[i].Operand as MethodBase;
                if (callee == null) continue;
                if (decoded[i].Op.Equals(OpCodes.Newobj) && IsStringListCtor(callee)) sawListCtor = true;
                if (decoded[i].Op.Equals(OpCodes.Call) && IsIntToString(callee)) sawIntToString = true;
            }
            if (!sawListCtor)
                return "G9086 锚点：未找到 newobj List<string>::.ctor（转译器第一处替换会落空）";
            if (!sawIntToString)
                return "G9086 锚点：未找到 call Int32::ToString(string)（转译器第二处替换会落空）";

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            if (AccessTools.Method(drawerType, "RefreshTargetMatchesX", Type.EmptyTypes) != null)
                return "G9086 负对照失守：编造方法 RefreshTargetMatchesX 竟然存在（判据空转）";
            if (drawerType.GetField("targetsDirtyX", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null)
                return "G9086 负对照失守：编造字段 targetsDirtyX 竟然存在（判据空转）";

            // ── Transpiler 签名 ──
            MethodInfo tr = AccessTools.Method(typeof(G9086), "Transpiler", null, null);
            if (tr == null || !tr.IsStatic)
                return "G9086 Transpiler 方法缺失或非静态";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9086 Transpiler 返回类型必须为 IEnumerable<CodeInstruction>";
            ParameterInfo[] tp = tr.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9086 Transpiler 必须接收单个 IEnumerable<CodeInstruction> 参数";

            return null;
        }

        // =================================================================
        // 转译器：两处原地替换，锚点不符则整段放行（绝不半改）。
        // =================================================================
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                if (rentBufferMethod == null || formatIntMethod == null)
                {
                    transpileFallbacks++;
                    return original;
                }
                List<CodeInstruction> result = new List<CodeInstruction>(original.Count);
                int ctorSwaps = 0;
                int toStrSwaps = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    MethodBase callee = ci.operand as MethodBase;
                    if (callee != null && ci.opcode.Equals(OpCodes.Newobj) && IsStringListCtor(callee))
                    {
                        CodeInstruction rep = new CodeInstruction(OpCodes.Call, rentBufferMethod);
                        rep.labels.AddRange(ci.labels);
                        rep.blocks.AddRange(ci.blocks);
                        result.Add(rep);
                        ctorSwaps++;
                        continue;
                    }
                    if (callee != null && ci.opcode.Equals(OpCodes.Call) && IsIntToString(callee))
                    {
                        CodeInstruction rep = new CodeInstruction(OpCodes.Call, formatIntMethod);
                        rep.labels.AddRange(ci.labels);
                        rep.blocks.AddRange(ci.blocks);
                        result.Add(rep);
                        toStrSwaps++;
                        continue;
                    }
                    result.Add(ci);
                }
                if (ctorSwaps != TargetListCtorCalls || toStrSwaps != TargetIntToStringCalls)
                {
                    transpileFallbacks++;
                    return original;   // 锚点不符：整段放行
                }
                transpiled++;
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9086", e);
                transpileFallbacks++;
                return original;
            }
        }

        private static bool IsStringListCtor(MethodBase m)
        {
            return m.Name == ".ctor" && m.DeclaringType == typeof(List<string>);
        }

        private static bool IsIntToString(MethodBase m)
        {
            if (m.Name != "ToString") return false;
            if (m.DeclaringType != typeof(int)) return false;
            ParameterInfo[] ps = m.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == typeof(string);
        }

        // 取一个已清空的缓冲：每线程 4 槽轮转，重入超过槽数时退回新分配。
        private static List<string> RentBuffer()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return new List<string>(); }
            List<string>[] pool = rentPool;
            if (pool == null)
            {
                pool = new List<string>[PoolSize];
                rentPool = pool;
            }
            int idx = rentCursor;
            rentCursor = (idx + 1) % PoolSize;
            List<string> buf = pool[idx];
            if (buf == null)
            {
                buf = new List<string>();
                pool[idx] = buf;
                rentMisses++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            else
            {
                buf.Clear();
                rentHits++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            return buf;
        }

        // 按（值, 格式串, 区域名）缓存整数文本：同一输入必返回同一内容。
        private static string FormatInt(ref int value, string format)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return value.ToString(format); }
            if (format == null) { if (meter) ModuleProbe.Miss(Slot); return value.ToString(); }
            string culture = CultureInfo.CurrentCulture.Name;
            if (fmtValid && value == fmtValue
                && string.Equals(format, fmtFormat, StringComparison.Ordinal)
                && string.Equals(culture, fmtCulture, StringComparison.Ordinal))
            {
                fmtHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return fmtText;
            }
            string text = value.ToString(format);
            fmtValid = true;
            fmtValue = value;
            fmtFormat = format;
            fmtCulture = culture;
            fmtText = text;
            fmtMisses++;
            if (meter) ModuleProbe.Miss(Slot);
            return text;
        }

        public static void Clear()
        {
            rentHits = 0;
            rentMisses = 0;
            fmtHits = 0;
            fmtMisses = 0;
            transpiled = 0;
            transpileFallbacks = 0;
            fmtValid = false;
            fmtText = null;
            rentPool = null;
            rentCursor = 0;
        }

        public static string Report()
        {
            return "G9086 补丁成功=" + transpiled + "｜补丁放行=" + transpileFallbacks
                 + "｜缓冲复用=" + rentHits + "｜缓冲新建=" + rentMisses
                 + "｜文本命中=" + fmtHits + "｜文本未命中=" + fmtMisses
                 + "｜靶数=" + Targets().Length;
        }
    }
}
