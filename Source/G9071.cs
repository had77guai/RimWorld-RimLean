// ============================================================================
// G9071 · 剖析器程序集行文本按行缓存（Tier 2 · 模块编号 G9071）
// 精确键：Assembly-CSharp::Verse.ProfilerUI.Dialog_ProfilerAssemblies::DrawRow(UnityEngine.Rect, Row)

// 频率 / 主题 : HOT_FRAME / VC-RH-PROFILER_ASSEMBLIES_REFLECTION_UI
// 分类      : CANDIDATE_A_EXEC（候选档）

//

//   目标方法：Verse.ProfilerUI.Dialog_ProfilerAssemblies::DrawRow(UnityEngine.Rect rect, Row row)



//   嵌套类型 Row 为 private（tdNestedPrivate · sealed），其字段却是 public 实例字段：
//     group / assembly / patchLines，均非 initonly（故本模块不假设 assembly 恒定）。
//   本方法的关键被调方：



//     · Widgets::CheckboxLabeled(...) ×2（UI 绘制，本模块不碰）
//
//   ── IL 摘录（按当前宿主解码实读，节选决定性窗口；?:: = 解码器未解析父类型）──────












//   ...















//   ...






//
//   ── 被调方语义摘录（判等价要用，同样按当前宿主实读）─────────────────────────────

//     从 getDraft() 按分隔符切开逐条 Add；再对 toggled 的每个元素 RemoveAll(按内容相等)、
//     若 on 为真再 Add(该元素)；最后 setDraft(String.Join("\n", 集合))。
//     ⇒ 它只按【内容】使用传入的字符串，从不保存数组本身，也不做引用身份比较。

//     读 this.lines 并 Contains；任一不在即返回 false。⇒ 只读 lines，不写。
//
// ── 2. 要消除的成本 ────────────────────────────────────────────────────────
//   DrawRow 每绘制一行、每帧都无条件执行 row.assembly + "!*"：

//   而同一行的 assembly 值在整帧、乃至整个窗口生命周期内几乎恒定。
//   ⇒ 每行每帧一次纯浪费的托管堆分配，行数越多分配越多，并转成 GC 压力。
//
// ── 3. 严格等价论证 ───────────────────────────────────────────────────────
//   · 本模块只把「拼接」这一步换成带缓存的同义调用，前后指令序列与栈形不变：



//   · GetRowText 的返回值恒等于原拼接结果：
//       - 缓存未命中 / 来源或后缀变了 ⇒ 当场执行 src + suffix（就是原来的 Concat）。
//       - 命中 ⇒ 只在「Source 与当前 assembly 逐字相等 且 Suffix 逐字相等」时返回上次结果；
//         同样的两个操作数做同样的拼接必然得到内容相同的字符串。
//   · 返回的字符串只被两处消费：lines.Contains(text)（字符串集合按内容查找）与
//     SetLines(new[]{text}, checkOn)（集合按内容增删、Join 成文本）。两处都不比较引用身份，
//     因此「复用旧实例」与「每帧新建」在观测上不可区分。
//   · Row::assembly 不是 readonly，本模块不假设它恒定：每次调用都读当前值并与缓存来源比对，
//     一变即重建（不做「行对象测过一次就永远信」的假设）。
//   · 勾选态、SetLines 的调用参数与调用序、AllPresent 的只读遍历、两处 CheckboxLabeled
//     的绘制参数全部逐字不动。
//   · 缓存条目挂在行对象上（弱键），行对象被回收即整条消失：不跨窗口、不跨存档残留。
//
// ── 4. 覆盖边界（不夸大）──────────────────────────────────────────────────

//   Concat）、Contains 的整串哈希、两处 Rect 构造与 UI 绘制一条都没动；
//   勾选变更时的 newarr String 也保留原样（它只在状态真变时发生，且要传给 SetLines）。
//   按部分覆盖计：本模块不记为已修复，只减少这部分重复计算。
//
// ── 5. 安全网 ─────────────────────────────────────────────────────────────
//   锚点必须恰 1 处；方法体带异常区、窗口三条指令带跳转标签、任一反射件缺失、
//   解码失败 ⇒ 一律原样返回全部原指令（fail-closed，不装空补丁）。
//   补丁体自身抛异常时：查表路径回落原生拼接，转译器回落原指令列表。
//   模块未启用（State 为空或非 Active）时直接走原生拼接，行为与原版逐字相同。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse.ProfilerUI;

namespace RimLean
{
    [LeanModule("G9071", "剖析器程序集行文本按行缓存", 2, HostGen.V17)]
    public static class G9071
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（703）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 702;

        public const string ContractId = "G9071.VC-RH-PROFILER_ASSEMBLIES_REFLECTION_UI.rowtext-cache.v1";
        public const string ContractDescription =
            "改什么：剖析器的程序集列表每画一行，都会把「程序集名 + 固定后缀」重新拼成一个新字符串，" +
            "哪怕这一行的程序集名从行对象建立起就没变过。" +
            "好处：同一行对象第二次以后直接复用上次拼好的文本，省掉每行每帧一次字符串分配与复制。" +
            "代价：每次多一次按身份查表、一次字段读取、一次来源串比对；缓存条目每行一份、随行对象一起被回收。" +
            "等价依据：只在来源串与后缀都与当初拼接时逐字相同才命中，命中结果与重新拼接内容完全相等；" +
            "该文本只被用作集合查找键与写回集合的元素，两处都按内容比较、不依赖字符串实例身份。" +
            "安全网：锚点不唯一、方法体带异常区、成员解析不全或补丁体自身异常时一律保留原指令；" +
            "模块未启用时直接走原生拼接。";

        // ── 反射件：全部在 Resolve() 里按当前宿主元数据解析，Validate() 逐项硬校验 ──
        private static MethodInfo targetMethod;
        private static Type rowType;
        private static FieldInfo assemblyField;
        private static MethodInfo helperMethod;
        private static bool resolved;

        // ── 缓存：按行对象身份绑定（弱键）⇒ 行对象被回收即整条消失，不跨存档残留 ──
        private static ConditionalWeakTable<object, RowText> rowTexts =
            new ConditionalWeakTable<object, RowText>();

        // ── 读数：全部在 Unity 主线程 OnGUI 内递增，故不加锁 ──
        private static long calls;
        private static long hits;
        private static long misses;
        private static long rebuilds;
        private static long fallbacks;
        private static long anchorMatches;
        private static long transpileFallbacks;

        // 缓存条目：来源串 + 后缀 + 拼好的文本。三项一起校验，任一不符即就地重建。
        private sealed class RowText
        {
            public string Source;
            public string Suffix;
            public string Text;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            MethodInfo target = null;
            Type row = null;
            FieldInfo field = null;
            MethodInfo helper = null;
            try
            {
                // Row 是目标类型的 private 嵌套类型：用 GetNestedType 反射取，不在源码里写 typeof(X.Y)。
                row = typeof(Dialog_ProfilerAssemblies).GetNestedType(
                    "Row", BindingFlags.Public | BindingFlags.NonPublic);
                if (row != null)
                {
                    // 不按名字假定唯一：命中多于一个即判不可信；STATIC 极性与字段类型由 Validate() 硬校验。
                    FieldInfo[] fs = row.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Instance | BindingFlags.Static);
                    for (int i = 0; i < fs.Length; i++)
                    {
                        if (fs[i] == null || fs[i].Name != "assembly") continue;
                        if (field != null) { field = null; break; }
                        field = fs[i];
                    }
                }
                if (row != null)
                {
                    // 同名方法可能有多个重载：按「名字 + 形参个数 + 形参类型」三重定位，命中多于一个即放弃。
                    MethodInfo[] ms = typeof(Dialog_ProfilerAssemblies).GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                    for (int i = 0; i < ms.Length; i++)
                    {
                        MethodInfo m = ms[i];
                        if (m == null || m.Name != "DrawRow") continue;
                        ParameterInfo[] ps = m.GetParameters();
                        if (ps.Length != 2) continue;
                        if (ps[0].ParameterType != typeof(Rect)) continue;
                        if (ps[1].ParameterType != row) continue;
                        if (target != null) { target = null; break; }
                        target = m;
                    }
                }
                helper = typeof(G9071).GetMethod("GetRowText", BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception)
            {
                target = null;
                row = null;
                field = null;
                helper = null;
            }
            targetMethod = target;
            rowType = row;
            assemblyField = field;
            helperMethod = helper;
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
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = typeof(G9071).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        // ── Validate：宿主锚点与 IL 结构锚点双门；任一漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9071 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (rowType == null)
                return "G9071 嵌套类型 Verse.ProfilerUI.Dialog_ProfilerAssemblies+Row 未解析到";
            if (targetMethod == null)
                return "G9071 目标方法缺失：Dialog_ProfilerAssemblies::DrawRow(UnityEngine.Rect, Row)";
            if (targetMethod.IsStatic)
                return "G9071 目标极性异常：DrawRow 应为实例方法（this 承载 lines 与 SetLines）";
            if (targetMethod.ReturnType != typeof(void))
                return "G9071 目标返回类型=" + targetMethod.ReturnType.Name + "，期望 void";
            if (targetMethod.Module == null || targetMethod.Module.Name != "Assembly-CSharp.dll")
                return "G9071 目标不在 Assembly-CSharp.dll";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Rect) || ps[1].ParameterType != rowType)
                return "G9071 目标方法形参形态异常：期望 (UnityEngine.Rect, Row)";
            if (assemblyField == null)
                return "G9071 Row::assembly 字段缺失（或同名成员不唯一）";
            if (assemblyField.IsStatic)
                return "G9071 Row::assembly 极性异常：期望实例字段";
            if (assemblyField.FieldType != typeof(string))
                return "G9071 Row::assembly 类型=" + assemblyField.FieldType.Name + "，期望 string";
            if (assemblyField.DeclaringType != rowType)
                return "G9071 Row::assembly 的声明类型不是 Row";
            if (helperMethod == null)
                return "G9071 辅助方法 GetRowText(object,string) 缺失";
            MethodInfo tr = typeof(G9071).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null)
                return "G9071 Transpiler 方法签名异常";

            MethodBody body;
            try { body = targetMethod.GetMethodBody(); }
            catch (Exception) { return "G9071 读方法体异常"; }
            if (body == null) return "G9071 方法体不可读";
            // 有异常区时跳转可能跨越保护区，本模块一律不碰（与 Transpiler 内的判断同源）。
            if (body.ExceptionHandlingClauses.Count > 0)
                return "G9071 方法体出现异常处理区：本模块不改写带异常区的方法";

            List<DecodedInsn> il;
            string why;
            if (!TryDecode(targetMethod, out il, out why))
                return "G9071 目标方法 IL 解码失败：" + why;

            
            int anchors = 0;
            int k = -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (!IsStringConcat(il[i].operand as MethodBase)) continue;
                if (!AnchorAt(il, i)) continue;
                anchors++;
                k = i;
            }
            if (anchors != 1)
                return "G9071 锚点数=" + anchors + "，要求恰 1 处（ldarg.2; ldfld Row::assembly; ldstr; call String::Concat(string,string)）";
            // 负对照：把锚点窗口里的字段操作数抹掉，判据必须不再命中（证明它真的在判字段）。
            object keep = il[k - 2].operand;
            il[k - 2].operand = null;
            bool stillMatches = AnchorAt(il, k);
            il[k - 2].operand = keep;
            if (stillMatches)
                return "G9071 负对照失败：抹掉字段操作数后锚点仍命中";
            return null;
        }

        public static string Report()
        {
            return "G9071 calls=" + calls + " hits=" + hits + " misses=" + misses
                 + " rebuilds=" + rebuilds + " fallbacks=" + fallbacks
                 + " anchor-matches=" + anchorMatches + " transpile-fallbacks=" + transpileFallbacks;
        }

        // Core 在换存档时调用（ModuleState.Clear）；弱键表整体换新即可。
        public static void Clear()
        {
            rowTexts = new ConditionalWeakTable<object, RowText>();
        }

        // ── 补丁体：等价代换 row.assembly + suffix，命中缓存则复用上次结果 ──
        public static string GetRowText(object row, string suffix)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            
            if (row == null) throw new NullReferenceException();
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return PlainText(row, suffix); }
            try
            {
                FieldInfo f = assemblyField;
                if (f == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return suffix; }   // 理论不可达：转译器只在已解析时改写
                string src = (string)f.GetValue(row);
                ConditionalWeakTable<object, RowText> table = rowTexts;
                RowText entry;
                if (table.TryGetValue(row, out entry))
                {
                    if (Same(entry.Source, src) && Same(entry.Suffix, suffix))
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return entry.Text;
                    }
                    entry.Source = src;
                    entry.Suffix = suffix;
                    entry.Text = src + suffix;
                    rebuilds++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return entry.Text;
                }
                entry = new RowText();
                entry.Source = src;
                entry.Suffix = suffix;
                entry.Text = src + suffix;
                table.Add(row, entry);
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return entry.Text;
            }
            catch (Exception)
            {
                fallbacks++;
                return PlainText(row, suffix);
            }
        }

        // 原生拼接：与未打补丁时的表达式逐字相同（row.assembly + suffix）。
        private static string PlainText(object row, string suffix)
        {
            FieldInfo f = assemblyField;
            if (f == null) return suffix;
            return ((string)f.GetValue(row)) + suffix;
        }

        private static bool Same(string a, string b)
        {
            if (ReferenceEquals(a, b)) return true;
            return string.Equals(a, b, StringComparison.Ordinal);
        }

        
        
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                if (instructions == null) { transpileFallbacks++; return instructions; }
                List<CodeInstruction> src = new List<CodeInstruction>(instructions);
                if (src.Count == 0) { transpileFallbacks++; return src; }
                if (assemblyField == null || helperMethod == null) { transpileFallbacks++; return src; }
                MethodBody body = targetMethod == null ? null : targetMethod.GetMethodBody();
                if (body != null && body.ExceptionHandlingClauses.Count > 0) { transpileFallbacks++; return src; }

                int k = -1;
                int matches = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (!AnchorAt(src, i)) continue;
                    matches++;
                    k = i;
                }
                anchorMatches = matches;
                if (matches != 1 || k < 3) { transpileFallbacks++; return src; }

                // 被删掉的三条指令若有跳转标签，说明别处会跳进窗口中部 ⇒ 一律不碰。
                for (int i = k - 2; i <= k; i++)
                {
                    if (src[i] == null || src[i].labels.Count > 0) { transpileFallbacks++; return src; }
                }

                List<CodeInstruction> dst = new List<CodeInstruction>(src.Count - 1);
                for (int i = 0; i <= k - 3; i++) dst.Add(src[i]);          
                dst.Add(new CodeInstruction(src[k - 1].opcode, src[k - 1].operand)); 
                dst.Add(new CodeInstruction(OpCodes.Call, helperMethod));  
                for (int i = k + 1; i < src.Count; i++) dst.Add(src[i]);
                return dst;
            }
            catch (Exception)
            {
                transpileFallbacks++;
                return instructions;
            }
        }

        private static bool AnchorAt(List<CodeInstruction> s, int k)
        {
            if (s == null || k < 3 || k >= s.Count) return false;
            CodeInstruction call = s[k];
            if (call == null || call.opcode != OpCodes.Call) return false;
            if (!IsStringConcat(call.operand as MethodBase)) return false;
            CodeInstruction ldstr = s[k - 1];
            if (ldstr == null || ldstr.opcode != OpCodes.Ldstr) return false;
            CodeInstruction ldfld = s[k - 2];
            if (ldfld == null || ldfld.opcode != OpCodes.Ldfld) return false;
            if (!object.Equals(ldfld.operand, assemblyField)) return false;
            return IsLdarg(s[k - 3], 2);
        }

        private static bool IsStringConcat(MethodBase mb)
        {
            if (mb == null || mb.Name != "Concat" || mb.DeclaringType != typeof(string)) return false;
            ParameterInfo[] ps = mb.GetParameters();
            if (ps.Length != 2) return false;
            return ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(string);
        }

        private static bool IsLdarg(CodeInstruction c, int index)
        {
            if (c == null) return false;
            OpCode op = c.opcode;
            if (index == 0 && op == OpCodes.Ldarg_0) return true;
            if (index == 1 && op == OpCodes.Ldarg_1) return true;
            if (index == 2 && op == OpCodes.Ldarg_2) return true;
            if (index == 3 && op == OpCodes.Ldarg_3) return true;
            if (op != OpCodes.Ldarg_S && op != OpCodes.Ldarg) return false;
            if (c.operand == null) return false;
            try { return Convert.ToInt32(c.operand) == index; }
            catch (Exception) { return false; }
        }

        private static bool IsLdargAt(List<DecodedInsn> s, int k, int index)
        {
            if (s == null || k < 0 || k >= s.Count) return false;
            OpCode op = s[k].opcode;
            if (index == 0 && op == OpCodes.Ldarg_0) return true;
            if (index == 1 && op == OpCodes.Ldarg_1) return true;
            if (index == 2 && op == OpCodes.Ldarg_2) return true;
            if (index == 3 && op == OpCodes.Ldarg_3) return true;
            if (op != OpCodes.Ldarg_S && op != OpCodes.Ldarg) return false;
            object o = s[k].operand;
            if (o == null) return false;
            try { return Convert.ToInt32(o) == index; }
            catch (Exception) { return false; }
        }

        private static bool AnchorAt(List<DecodedInsn> il, int k)
        {
            if (il == null || k < 3 || k >= il.Count) return false;
            if (il[k].opcode != OpCodes.Call) return false;
            if (!IsStringConcat(il[k].operand as MethodBase)) return false;
            if (il[k - 1].opcode != OpCodes.Ldstr) return false;
            if (il[k - 2].opcode != OpCodes.Ldfld) return false;
            if (!object.Equals(il[k - 2].operand, assemblyField)) return false;
            return IsLdargAt(il, k - 3, 2);
        }

        // ── IL 走步器：按 OpCodes 反射建表，不手抄 opcode 名表；操作数宽度按 OperandType 定 ──
        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public object operand;
        }

        private static readonly int[] StepTable = BuildStepTable();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStepTable()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int operand;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch: operand = -1; break;
                    default: operand = 4; break;
                }
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = (oc.Size == 2 ? 2 : 1) + operand;
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null;
            err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < il.Length)
            {
                int st = i;
                OpCode oc;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out oc)) { err = "未知双字节操作码 @" + st; return false; }
                }
                else
                {
                    if (!OpByValue.TryGetValue((short)il[i], out oc)) { err = "未知单字节操作码 @" + st; return false; }
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[st + 1] : il[st]];
                if (len <= 0 || st + len > il.Length) { err = "长度越界 @" + st; return false; }
                DecodedInsn di = new DecodedInsn();
                di.opcode = oc;
                int opnd = st + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.InlineMethod:
                        try { di.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), null, null); }
                        catch (Exception) { err = "方法标记解析失败 @" + st; return false; }
                        break;
                    case OperandType.InlineField:
                        try { di.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), null, null); }
                        catch (Exception) { err = "字段标记解析失败 @" + st; return false; }
                        break;
                    case OperandType.InlineType:
                        try { di.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), null, null); }
                        catch (Exception) { err = "类型标记解析失败 @" + st; return false; }
                        break;
                    case OperandType.InlineVar:
                        di.operand = BitConverter.ToUInt16(il, opnd);
                        break;
                    case OperandType.ShortInlineVar:
                        di.operand = (int)il[opnd];
                        break;
                    default:
                        break;
                }
                list.Add(di);
                i = st + len;
            }
            result = list;
            return true;
        }
    }
}
