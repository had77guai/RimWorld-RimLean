// ============================================================================
// G9073 · 火焰图区块绘制：时长标签文本按内容复用，免去每帧重复的临时串
//   S1_P040（Tier_S1_Fast）· 原批 Batch_06 [095/174] · 频率 HOT_FRAME

//   ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::


//


//   Verse.ProfilerUI.ProfilerFlamechartWidget::DrawZoneQuad(...)

//     形参名: colorIndex x0 x1 laneY h lane labelCount name nameId durationUs

//     calls: Quad x3 · Mathf::Max x2 · Mathf::Min x1 · NameWidth x1 ·
//            OverlapsDrawnLabel x1 · ProfilerGui::Width x1 ·
//            ProfilerTreeModel::AppendMs x1 · ProfilerFlamechartWidget::Text x3 ·
//            StringBuilder::Clear x1 · Object::ToString x1

//
// ---- 成本本体（逐指令读出）----------------------------------------------
//   标签确实可容纳时的尾段：






//   真正剩下的分配只有 StringBuilder::ToString() 那一次复制。
//




//   故改为：用「按内容校验的复用」替换这一次 ToString 调用（最小转译器改动，
//   原方法其余 203 条指令一字未动），只在内容逐字相同时复用上一次的串。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   CachedText 返回的串与 StringBuilder::ToString() 的串逐字符相同：
//   先算不分配的内容哈希，命中候选后用 sb[i] 与候选串逐字符比对，全部相等才复用；
//   任一字符不同（含哈希碰撞）就退回 ToString() 并覆盖该条目。
//   调用方只拿它做宽度测量与绘制，字符串内容相同即行为相同，不依赖引用身份。
//   缓存为 [ThreadStatic]、容量有界（满即清空），不跨线程、不跨存档、不持有宿主对象。
//   不改变 durationScratch 的内容与长度（Clear/AppendMs 照常执行），不改绘制、
//   不改标签重叠判定、不改 labelCount/laneLabelEnds/labelZone* 的任何写入。
//
// ---- 安全阀 ---------------------------------------------------------------
//   State 不可用、目标/字段解析失败、锚点不唯一、相邻指令不是预期的

//   或补丁体自身抛异常 => 原样放行整条指令流（fail-open），并计入「放行/故障回落」。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9073", "火焰图区块绘制：时长标签文本按内容复用免临时串", 1, HostGen.V17)]
    public static class G9073
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（831）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 830;

        public const string ContractId =
            "G9073.VC-RH-PROFILER_FLAMECHART_TEXT_FORMAT.duration-text-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::"
            + "DrawZoneQuad(int,float,float,float,float,int,ref int,string,Waylith.Profiling.ProfilerLabelId,float)@0x06003D47"
            + "（1.7 实读：实例方法 / 493 字节 / 207 条指令 / maxstack 7）。"
            + "消除的成本：标签可容纳时对 durationScratch 调 StringBuilder::ToString，每次标签复制一份新串，"
            + "随后同一串被 ProfilerGui::Width 与 Text 各用一次。"
            + "做法：转译器只把这 1 条 callvirt Object::ToString 换成对 CachedText(StringBuilder) 的静态调用；"
            + "该方法按内容哈希+逐字符比对复用上一次的同内容串，内容不同则照旧 ToString。"
            + "行为严格等价依据：返回串与 ToString 逐字符相同（复用前逐字符校验，碰撞也退回），"
            + "调用方只用其内容做宽度测量与绘制；durationScratch 的 Clear/AppendMs 照常执行，内容不变；"
            + "不改绘制、不改标签重叠判定、不改任何绘制状态写入。"
            + "安全阀：State 不可用、解析失败、锚点不唯一、相邻指令或标签不符、任何异常 => 原样放行指令流。"
            + "触发条件：每次绘制一个可容纳标签的区块时。";

        // ── 1.7 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转阻断）──
        private const int TargetCodeSize = 493;
        private const int TargetInsns = 207;
        private const int TargetObjectToString = 1;
        private const int TargetDurationScratchAccess = 3;
        private const int TargetQuadCalls = 3;
        private const int TargetOverlapsCalls = 1;
        private const int TargetNameWidthCalls = 1;
        private const int TargetGuiWidthCalls = 1;
        private const int TargetAppendMsCalls = 1;
        private const int TargetTextCalls = 3;
        private const int TargetScratchClear = 1;
        private const int MemoCapacity = 1024;

        private static Type widgetType;
        private static MethodInfo targetMethod;
        private static FieldInfo durationScratchField;
        private static MethodInfo cachedTextMethod;
        private static bool resolved;

        // 每线程一份：主线程绘制用；容量有界，不跨存档、不持有宿主对象。
        [ThreadStatic] private static Dictionary<int, string> textMemo;

        private static long memoHits;
        private static long memoMisses;
        private static long memoClears;
        private static long rewrites;
        private static long passthru;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径上重试反射
            try
            {
                widgetType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerFlamechartWidget");
                if (widgetType == null) return;
                targetMethod = FindTarget();
                durationScratchField = AccessTools.Field(widgetType, "durationScratch");
                cachedTextMethod = AccessTools.Method(typeof(G9073), "CachedText",
                    new Type[] { typeof(StringBuilder) });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                durationScratchField = null;
                cachedTextMethod = null;
                if (State != null) State.Reason = "G9073 解析失败/" + Gate.Desc(ex);
            }
        }

        // 方法名相同不等于唯一：逐个核形参签名与 STATIC 极性，重载歧义一律不认。
        private static MethodInfo FindTarget()
        {
            if (widgetType == null) return null;
            MethodInfo[] all = widgetType.GetMethods(BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m.Name != "DrawZoneQuad") continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 10) continue;
                if (p[0].ParameterType != typeof(int)) continue;
                if (p[1].ParameterType != typeof(float)) continue;
                if (p[2].ParameterType != typeof(float)) continue;
                if (p[3].ParameterType != typeof(float)) continue;
                if (p[4].ParameterType != typeof(float)) continue;
                if (p[5].ParameterType != typeof(int)) continue;
                if (p[6].ParameterType != typeof(int).MakeByRefType()) continue;
                if (p[7].ParameterType != typeof(string)) continue;
                if (p[8].ParameterType.FullName != "Waylith.Profiling.ProfilerLabelId") continue;
                if (p[9].ParameterType != typeof(float)) continue;
                if (found != null) return null; // 重载歧义：不猜
                found = m;
            }
            return found;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 本模块不带 [HarmonyPatch] 类级目标，必须自己给出安装入口（Core 的安装序第一条）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G9073), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        // =================================================================
        // Transpiler：只把 durationScratch 的那一次 Object::ToString 换成
        // CachedText(StringBuilder)。锚点必须恰好命中 1 次且四周结构吻合，
        // 否则原样放行。
        
        
        // =================================================================
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> orig = null;
            try
            {
                orig = new List<CodeInstruction>(instructions);
                List<CodeInstruction> body = new List<CodeInstruction>(orig);
                Resolve();
                if (State != null && State.Blocked) { passthru++; return orig; }
                if (targetMethod == null || durationScratchField == null || cachedTextMethod == null)
                { passthru++; return orig; }

                // (1) 全方法体必须恰有 1 处 Object::ToString
                int at = -1;
                int hits = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IsObjectToString(body[i])) continue;
                    hits++;
                    at = i;
                }
                if (hits != 1 || at < 2 || at + 1 >= body.Count) { passthru++; return orig; }

                
                if (!IsThisLoad(body[at - 2])) { passthru++; return orig; }
                CodeInstruction fld = body[at - 1];
                if (fld.opcode != OpCodes.Ldfld) { passthru++; return orig; }
                FieldInfo fi = fld.operand as FieldInfo;
                if (fi == null || fi.Name != "durationScratch") { passthru++; return orig; }
                if (!S062IlScan.TypeIs(fi.DeclaringType, "ProfilerFlamechartWidget")) { passthru++; return orig; }

                
                if (!IsLocalStore(body[at + 1])) { passthru++; return orig; }

                // (4) 被替换的那条不得带标签或异常块边界
                if (HasLabelsOrBlocks(body[at])) { passthru++; return orig; }

                body[at] = new CodeInstruction(OpCodes.Call, cachedTextMethod);
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9073", e);
                guardedFallbacks++;
                return orig != null ? (IEnumerable<CodeInstruction>)orig : instructions;
            }
        }

        private static bool IsObjectToString(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) return false;
            MethodBase m = c.operand as MethodBase;
            return m != null && m.Name == "ToString" && m.DeclaringType == typeof(object)
                && m.GetParameters().Length == 0;
        }

        private static bool IsThisLoad(CodeInstruction c)
        {
            return c != null && (c.opcode == OpCodes.Ldarg_0 || c.opcode == OpCodes.Ldarg);
        }

        private static bool IsLocalStore(CodeInstruction c)
        {
            if (c == null) return false;
            return c.opcode == OpCodes.Stloc || c.opcode == OpCodes.Stloc_S || c.opcode == OpCodes.Stloc_0
                || c.opcode == OpCodes.Stloc_1 || c.opcode == OpCodes.Stloc_2 || c.opcode == OpCodes.Stloc_3;
        }

        private static bool HasLabelsOrBlocks(CodeInstruction c)
        {
            if (c == null) return true;
            if (c.labels != null && c.labels.Count > 0) return true;
            if (c.blocks != null && c.blocks.Count > 0) return true;
            return false;
        }

        // =================================================================
        // 文本复用：返回值与 sb.ToString() 逐字符相同。
        //   命中判据 = 内容哈希相同 AND 长度相同 AND 逐字符相同（碰撞也退回）。
        //   不读文化设置、不解析内容语义，故不受语言切换影响。
        // =================================================================
        public static string CachedText(StringBuilder sb)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int len = sb.Length; // sb 为 null 时与原版 ToString() 一样抛 NullReferenceException
            int hash = 17;
            for (int i = 0; i < len; i++) hash = unchecked(hash * 31 + sb[i]);

            Dictionary<int, string> memo = textMemo;
            if (memo != null)
            {
                string prev;
                if (memo.TryGetValue(hash, out prev) && prev != null && prev.Length == len && SameContent(sb, prev))
                {
                    memoHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return prev;
                }
            }

            string text = sb.ToString();
            memoMisses++;
            if (meter) ModuleProbe.Miss(Slot);
            if (memo == null) { memo = new Dictionary<int, string>(64); textMemo = memo; }
            if (memo.Count >= MemoCapacity) { memo.Clear(); memoClears++; }
            memo[hash] = text;
            return text;
        }

        private static bool SameContent(StringBuilder sb, string s)
        {
            for (int i = 0; i < s.Length; i++)
                if (sb[i] != s[i]) return false;
            return true;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9073 要求 G0 合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9073 仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (widgetType == null)
                return "G9073 目标类型缺失：Verse.ProfilerUI.ProfilerFlamechartWidget";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9073 目标方法缺失或重载歧义：DrawZoneQuad(int,float,float,float,float,int,ref int,string,ProfilerLabelId,float)";
            if (t.DeclaringType != widgetType)
                return "G9073 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9073 目标极性错误：1.7 实测为实例方法（mdStatic=False），须按实例方法绑定";
            if (t.ReturnType != typeof(void))
                return "G9073 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 Void";

            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 10) return "G9073 目标形参数=" + ps.Length + "，1.7 实测 10";
            if (ps[6].ParameterType != typeof(int).MakeByRefType() || ps[6].Name != "labelCount")
                return "G9073 形参6 异常：要求 ref int labelCount（实测 " + ps[6].ParameterType + " " + ps[6].Name + "）";
            if (ps[7].ParameterType != typeof(string) || ps[7].Name != "name")
                return "G9073 形参7 异常：要求 string name";
            if (ps[8].ParameterType.FullName != "Waylith.Profiling.ProfilerLabelId")
                return "G9073 形参8 异常：要求 Waylith.Profiling.ProfilerLabelId，实测 " + ps[8].ParameterType;
            if (ps[9].ParameterType != typeof(float) || ps[9].Name != "durationUs")
                return "G9073 形参9 异常：要求 float durationUs";

            FieldInfo f = durationScratchField;
            if (f == null) return "G9073 锚点：durationScratch 字段缺失";
            if (f.IsStatic) return "G9073 锚点：durationScratch 为静态字段，1.7 实测为实例字段";
            if (f.FieldType != typeof(StringBuilder))
                return "G9073 锚点：durationScratch 类型=" + f.FieldType.FullName + "，1.7 实测 System.Text.StringBuilder";

            MethodInfo ct = cachedTextMethod;
            if (ct == null) return "G9073 补丁方法缺失：CachedText(StringBuilder)";
            if (!ct.IsStatic) return "G9073 CachedText 必须为静态方法";
            if (!ct.IsPublic) return "G9073 CachedText 必须为 public：注入宿主方法体的调用会撞可见性检查";
            if (ct.ReturnType != typeof(string)) return "G9073 CachedText 返回类型异常：" + ct.ReturnType.FullName;

            MethodInfo tr = AccessTools.Method(typeof(G9073), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9073 Transpiler 方法签名异常";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9073 锚点：DrawZoneQuad codeSize=" + cs + "，1.7 实测 " + TargetCodeSize
                     + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9073 锚点：DrawZoneQuad 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int tostr = S062IlScan.CountCall(t, "ToString", "Object");
            if (tostr != TargetObjectToString)
                return "G9073 锚点：Object::ToString=" + tostr + "，1.7 实测 " + TargetObjectToString;
            int scratch = S062IlScan.CountField(t, "durationScratch", "ProfilerFlamechartWidget");
            if (scratch != TargetDurationScratchAccess)
                return "G9073 锚点：durationScratch 访问=" + scratch + "，1.7 实测 " + TargetDurationScratchAccess;
            int quad = S062IlScan.CountCall(t, "Quad", "ProfilerFlamechartWidget");
            if (quad != TargetQuadCalls)
                return "G9073 锚点：Quad 调用=" + quad + "，1.7 实测 " + TargetQuadCalls;
            int ov = S062IlScan.CountCall(t, "OverlapsDrawnLabel", "ProfilerFlamechartWidget");
            if (ov != TargetOverlapsCalls)
                return "G9073 锚点：OverlapsDrawnLabel=" + ov + "，1.7 实测 " + TargetOverlapsCalls;
            int nw = S062IlScan.CountCall(t, "NameWidth", "ProfilerFlamechartWidget");
            if (nw != TargetNameWidthCalls)
                return "G9073 锚点：NameWidth=" + nw + "，1.7 实测 " + TargetNameWidthCalls;
            int gw = S062IlScan.CountCall(t, "Width", "ProfilerGui");
            if (gw != TargetGuiWidthCalls)
                return "G9073 锚点：ProfilerGui::Width=" + gw + "，1.7 实测 " + TargetGuiWidthCalls;
            int am = S062IlScan.CountCall(t, "AppendMs", "ProfilerTreeModel");
            if (am != TargetAppendMsCalls)
                return "G9073 锚点：AppendMs=" + am + "，1.7 实测 " + TargetAppendMsCalls;
            int tx = S062IlScan.CountCall(t, "Text", "ProfilerFlamechartWidget");
            if (tx != TargetTextCalls)
                return "G9073 锚点：Text 调用=" + tx + "，1.7 实测 " + TargetTextCalls;
            int clr = S062IlScan.CountCall(t, "Clear", "StringBuilder");
            if (clr != TargetScratchClear)
                return "G9073 锚点：StringBuilder::Clear=" + clr + "，1.7 实测 " + TargetScratchClear;

            
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9073 锚点：DrawZoneQuad IL 解码失败（" + derr + "）";
            int at = -1;
            int hits = 0;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase callee = decoded[i].Operand as MethodBase;
                if (callee == null || callee.Name != "ToString") continue;
                if (callee.DeclaringType != typeof(object)) continue;
                hits++;
                at = i;
            }
            if (hits != 1 || at < 2 || at + 1 >= decoded.Count)
                return "G9073 锚点：解码后 Object::ToString 位置异常（命中 " + hits + "，下标 " + at + "）";
            string prev2 = decoded[at - 2].Op.Name;
            if (prev2 != "ldarg.0" && prev2 != "ldarg")
                return "G9073 锚点：Object::ToString 前第二条不是 ldarg.0（实为 " + prev2 + "）";
            FieldInfo pf = decoded[at - 1].Operand as FieldInfo;
            if (decoded[at - 1].Op.Name != "ldfld" || pf == null || pf.Name != "durationScratch")
                return "G9073 锚点：Object::ToString 前一条不是 ldfld durationScratch";
            string next1 = decoded[at + 1].Op.Name;
            if (next1 != "stloc.s" && next1 != "stloc")
                return "G9073 锚点：Object::ToString 后一条不是 stloc（实为 " + next1 + "）";

            // ── 负对照：判据必须能 fail，否则是恒真闸 ──────────────────────
            if (AccessTools.Method(widgetType, "DrawZoneQuadX", new Type[] { typeof(int) }) != null)
                return "G9073 负对照失守：编造方法 DrawZoneQuadX 竟然存在（判据空转）";
            if (AccessTools.Field(widgetType, "durationScratchX") != null)
                return "G9073 负对照失守：编造字段 durationScratchX 竟然存在（判据空转）";

            // ── 文本复用自校准：命中与不命中两向都必须成立 ────────────────
            StringBuilder sb = new StringBuilder();
            sb.Append("1.2");
            string a = CachedText(sb);
            if (a != "1.2")
                return "G9073 自校准失败：内容 \"1.2\" 返回 \"" + a + "\"";
            string b = CachedText(sb);
            if (!object.ReferenceEquals(a, b))
                return "G9073 自校准失败：同内容第二次未复用同一串（复用未生效）";
            sb.Clear();
            sb.Append("1.3");
            string c = CachedText(sb);
            if (c != "1.3" || object.ReferenceEquals(a, c))
                return "G9073 自校准失败：内容变化后仍返回旧串（会画出错的时长）";
            return null;
        }

        public static void Clear()
        {
            widgetType = null;
            targetMethod = null;
            durationScratchField = null;
            cachedTextMethod = null;
            resolved = false;
            textMemo = null;
            memoHits = 0;
            memoMisses = 0;
            memoClears = 0;
            rewrites = 0;
            passthru = 0;
            guardedFallbacks = 0;
        }

        public static string Report()
        {
            Dictionary<int, string> memo = textMemo;
            return "G9073 文本命中=" + memoHits + "｜新建=" + memoMisses + "｜清库=" + memoClears
                 + "｜重写=" + rewrites + "｜放行=" + passthru + "｜故障回落=" + guardedFallbacks
                 + "｜缓存条目=" + (memo == null ? 0 : memo.Count);
        }
    }
}
