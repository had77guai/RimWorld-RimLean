// ============================================================================
// G9147 · 新殖民地选物行：标签串与插值按帧复用

//   成本分组：对话框 OnGUI 翻译与布局 · 频率：HOT_FRAME（每帧热点）
//   ExactKey : Assembly-CSharp::RimWorld.Dialog_ChooseThingsForNewColony::DoRow(

//


//   形参：(1,'rect' Rect) (2,'t' Thing) (3,'index' int) (4,'isItem' bool) · 返回 void


//   与标签有关的三处生产者（其余 400+ 条是 Widgets/GUI/Rect 绘制本体）：





//        ... AppendLiteral(" (") / AppendFormatted(GetGenderLabel(p)) / AppendLiteral(", ")
//            / AppendFormatted<int>(FloorToInt(ageTracker.AgeBiologicalYearsFloat)) / AppendLiteral(")")





//
// ── 成本本体 ────────────────────────────────────────────────────────────────
//   本方法是 OnGUI 绘制链的一环：同一行在同一帧里会被 Layout / Repaint / 事件多次重绘，三处标签

//

//   方法体 1553B / 476 条指令，绝大多数是 Widgets/GUI/Rect 绘制本体。用 Prefix 整体重放要逐条
//   复刻十余次绘制调用、颜色两侧赋值与全部 Rect 算术，任何一处偏差都是可见 UI 变化，收益却只在
//   三处字符串。故只改这三段 IL：其余指令（含分支、绘制、颜色、闭包）逐条保持原样。
//


//   等于没省。本模块改为「按帧的身份缓存」：键 = 对象引用（ReferenceEquals 比较器），
//   int 帧号变即整表清空。正确性依据是结构性事实而非猜测：同一帧内游戏状态不发生推进
//   （tick 在 Update 阶段、OnGUI 多次重绘之间不推进），故同一对象同一帧的标签恒等。

//   下一帧自愈（暂态外观差异，非持续功能错误）。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────

//     不改任何分支目标、不改绘制调用、不改 GUI.color、不改闭包与 TipSignal（红线 1：闭包含可变捕获，禁池化）。

//   · 转译器全有或全无：任一站点形态不符（缺锚、带标签/异常块、结构错位）⇒ 原样返回输入，一个字节都不改。
//   · 任何异常一律交还原指令列表。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────

//   （label 生产者与消费者关系式，见 Validate 内注释）/ Prefix 与 Transpiler 签名 / 辅助方法已解析。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9147", "选物行标签串按帧复用", 1, HostGen.V17)]
    public static class G9147
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号（737）；打点见本模块的补丁与替代方法（Entered=入口 / Fallback=guard 放行原版 / Hit=生效 / Miss=尝试未命中；异常路径不计）。
        private const int Slot = 736;

        public const string ContractId = "G9147.Dialog_ChooseThingsForNewColony.do-row-label.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Dialog_ChooseThingsForNewColony::DoRow("
            + "UnityEngine.Rect,Verse.Thing,int,bool)@0x0600BB7C。\n"
            + "消除的成本路径：OnGUI 多次重绘下每帧重复的 t.LabelCap / p.LabelCap、动物分支插值与 "
            + "ThingLabel+CapitalizeFirst 三处字符串构建。\n"
            + "本模块以精确 Transpiler 只替换这三段字符串计算，改调按帧的身份缓存；其余 400+ 条绘制指令逐条不动。\n"
            + "严格等价依据：栈高度与类型不变、不改分支目标与绘制序列、不改闭包与 TipSignal；缓存只存不可变 string；"
            + "同帧内游戏状态不推进，故同对象同帧标签恒等；只读宿主状态、零 RNG、零存档写入。\n"
            + "安全阀：形参名与类型逐字核、当前版本 IL 生产者/消费者关系自校准、站点带标签或结构错位即整体放行；"
            + "缓存有界、帧号变化即清空；任一异常交还原指令。\n"
            + "触发生效条件：HOT_FRAME，新殖民地选物对话框打开期间每行每帧。";

        private const int CacheLimit = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo labelCapGetter;
        private static MethodInfo concatMethod;
        private static MethodInfo thingLabelMethod;
        private static MethodInfo capitalizeFirstMethod;
        private static MethodInfo labelCapCachedMethod;
        private static MethodInfo animalLabelMethod;
        private static MethodInfo itemLabelMethod;
        private static bool resolved;

        // 惰性创建（静态构造不读运行态对象 ⇒ 存档中途启用安全）。
        private static Dictionary<object, string> labelCapCache;
        private static Dictionary<object, string> animalLabelCache;
        private static Dictionary<object, string> itemLabelCache;
        private static int cacheFrame = int.MinValue;

        private static long hits;
        private static long misses;
        private static long patchedSites;
        private static long passthrough;
        private static long guardedFallbacks;

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            // 显式实现接口：语义上就是 IEqualityComparer<object> 的逐对象引用相等，
            // 不写成 public 方法是为了不隐藏 object.Equals(object, object)（CS0108）。
            bool IEqualityComparer<object>.Equals(object a, object b) { return ReferenceEquals(a, b); }
            int IEqualityComparer<object>.GetHashCode(object o) { return RuntimeHelpers.GetHashCode(o); }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Dialog_ChooseThingsForNewColony), "DoRow",
                    new Type[] { typeof(Rect), typeof(Thing), typeof(int), typeof(bool) });
                labelCapGetter = AccessTools.Method(typeof(Entity), "get_LabelCap");
                concatMethod = AccessTools.Method(typeof(string), "Concat", new Type[] { typeof(string), typeof(string) });
                thingLabelMethod = AccessTools.Method(typeof(GenLabel), "ThingLabel",
                    new Type[] { typeof(Thing), typeof(int), typeof(bool), typeof(bool) });
                capitalizeFirstMethod = AccessTools.Method(typeof(GenText), "CapitalizeFirst", new Type[] { typeof(string) });
                labelCapCachedMethod = AccessTools.Method(typeof(G9147), "LabelCapCached", new Type[] { typeof(Entity) });
                animalLabelMethod = AccessTools.Method(typeof(G9147), "AnimalLabel", new Type[] { typeof(Pawn) });
                itemLabelMethod = AccessTools.Method(typeof(G9147), "ItemLabel", new Type[] { typeof(Thing) });
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9147", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Core 的安装序：模块有 Install(Harmony) 就调用它 ⇒ 本模块不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            try
            {
                MethodInfo tr = AccessTools.Method(typeof(G9147), "Transpiler",
                    new Type[] { typeof(IEnumerable<CodeInstruction>) });
                if (tr == null) { guardedFallbacks++; return; }
                harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9147", e);
                guardedFallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9147 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9147 目标未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(Dialog_ChooseThingsForNewColony))
                return "G9147 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9147 锚点不是方法";
            // 当前程序集 mdStatic=False：实例方法，必须用 __instance 语义；不得按静态方法绑定 __0/__1。
            if (mi.IsStatic)
                return "G9147 锚点应为实例方法（当前 mdStatic=False），不得按静态方法绑定 __0/__1";
            if (mi.ReturnType != typeof(void))
                return "G9147 锚点返回类型异常：" + mi.ReturnType.FullName;

            ParameterInfo[] hostParams = mi.GetParameters();
            if (hostParams.Length != 4)
                return "G9147 锚点形参数=" + hostParams.Length + "，要求4（重载或签名已变）";
            string[] wantNames = new string[] { "rect", "t", "index", "isItem" };
            Type[] wantTypes = new Type[] { typeof(Rect), typeof(Thing), typeof(int), typeof(bool) };
            for (int i = 0; i < 4; i++)
            {
                if (hostParams[i].Name != wantNames[i])
                    return "G9147 锚点形参" + i + "名=" + hostParams[i].Name + "，期望 " + wantNames[i];
                if (hostParams[i].ParameterType != wantTypes[i])
                    return "G9147 锚点形参" + i + "类型=" + hostParams[i].ParameterType + "，期望 " + wantTypes[i];
            }

            if (labelCapGetter == null || concatMethod == null || thingLabelMethod == null
                || capitalizeFirstMethod == null || labelCapCachedMethod == null
                || animalLabelMethod == null || itemLabelMethod == null)
                return "G9147 被调方/辅助方法解析不全（宿主成员可能已改名）";

            // ── 当前程序集 IL 结构自校准（不钉历史计数；判的是关系式是否仍成立）──────────────
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9147 锚点方法体解码失败：" + err;

            int labelCap = 0, handlerCtor = 0, concat = 0, toStringClear = 0;
            int thingLabel = 0, capitalize = 0, widgetLabel = 0, funcCtors = 0, tipCtors = 0, labelStores = 0;
            int labelReads = 0, labelReadAt = -1;
            FieldInfo labelField = null, pawnField = null, thingField = null;
            bool fieldShapesOk = true;
            for (int i = 0; i < ins.Count; i++)
            {
                S062IlScan.Ins x = ins[i];
                MethodBase mb = x.Operand as MethodBase;
                if (x.Op == OpCodes.Callvirt && mb != null && mb.Name == "get_LabelCap" && mb.DeclaringType == typeof(Entity))
                    labelCap++;
                if (mb is ConstructorInfo)
                {
                    ConstructorInfo ci = (ConstructorInfo)mb;
                    // 值类型在地址上构造时 IL 是 call，故不按 opcode 过滤。
                    if (IsHandlerCtor(ci)) handlerCtor++;
                    if (x.Op == OpCodes.Newobj && ci.DeclaringType == typeof(Func<string>)) funcCtors++;
                    if (x.Op == OpCodes.Newobj && ci.DeclaringType == typeof(TipSignal)) tipCtors++;
                }
                if (x.Op == OpCodes.Call && mb != null)
                {
                    if (mb.Name == "Concat" && mb.DeclaringType == typeof(string)) concat++;
                    if (mb.Name == "ToStringAndClear" && mb.DeclaringType != null
                        && mb.DeclaringType.Name == "DefaultInterpolatedStringHandler") toStringClear++;
                    if (mb.Name == "ThingLabel" && mb.DeclaringType == typeof(GenLabel)) thingLabel++;
                    if (mb.Name == "CapitalizeFirst" && mb.DeclaringType == typeof(GenText)) capitalize++;
                    if (mb.Name == "Label" && mb.DeclaringType == typeof(Widgets)) widgetLabel++;
                }
                if (x.Op == OpCodes.Stfld)
                {
                    FieldInfo fi = x.Operand as FieldInfo;
                    if (fi != null && fi.Name == "label")
                    {
                        labelStores++;
                        if (labelField == null) labelField = fi;
                        else if (!SameField(labelField, fi)) fieldShapesOk = false;
                        if (fi.FieldType != typeof(string)) fieldShapesOk = false;
                    }
                }
                if (x.Op == OpCodes.Ldfld)
                {
                    FieldInfo fi = x.Operand as FieldInfo;
                    if (fi != null && fi.Name == "p") { if (pawnField == null) pawnField = fi; else if (!SameField(pawnField, fi)) fieldShapesOk = false; }
                    if (fi != null && fi.Name == "t") { if (thingField == null) thingField = fi; else if (!SameField(thingField, fi)) fieldShapesOk = false; }
                    if (fi != null && fi.Name == "label") { labelReads++; labelReadAt = i; }
                }
            }
            if (!fieldShapesOk)
                return "G9147 锚点 label/p/t 字段形态不一致（同一字段名绑到多个字段或类型已变）";
            if (labelField == null || pawnField == null || thingField == null)
                return "G9147 锚点缺 label/p/t 字段访问（结构已变）";
            if (pawnField.FieldType != typeof(Pawn) || thingField.FieldType != typeof(Thing))
                return "G9147 锚点 p/t 字段类型异常：" + pawnField.FieldType + " / " + thingField.FieldType;

            // 关系式（每条都从方法体自身推出，不是历史计数）：
            //   ① CapitalizeFirst 只作用在 ThingLabel 的结果上 ⇒ 两者计数必相等且各 1；
            //   ② 一个插值块 = 一次 handler 构造 = 一次 ToStringAndClear = 一次 String::Concat；
            //   ③ 每处 label 赋值恰好由一个生产者喂：初始 LabelCap(1) + 插值块 + ThingLabel 链；
            //   ④ labelCap 调用 = 初始 1 次 + 插值块内 1 次；
            //   ⑤ 标签只被 Widgets::Label 消费一次；
            
            if (thingLabel < 1 || capitalize != thingLabel)
                return "G9147 锚点 ThingLabel=" + thingLabel + " CapitalizeFirst=" + capitalize + "，要求相等且≥1";
            if (handlerCtor < 1 || concat != handlerCtor || toStringClear != handlerCtor)
                return "G9147 锚点 handler 构造=" + handlerCtor + " Concat=" + concat + " ToStringAndClear=" + toStringClear + "，要求相等且≥1";
            if (labelStores != 1 + handlerCtor + thingLabel)
                return "G9147 锚点 label 赋值=" + labelStores + "，要求 1+插值块+ThingLabel=" + (1 + handlerCtor + thingLabel);
            if (labelCap != 1 + handlerCtor)
                return "G9147 锚点 LabelCap 调用=" + labelCap + "，要求 1+插值块=" + (1 + handlerCtor);
            // label 字段读取 == 1 且其下一条必须是 Label 调用。
            
            // 与 label 缓存无关；按 Label 总调用数断言会把无关绘制点算成消费点。缓存结果必须恰好被消费一次。
            if (widgetLabel < 1)
                return "G9147 锚点 Widgets::Label 调用数=" + widgetLabel + "，要求≥1（绘制链已变）";
            if (labelReads != 1 || labelReadAt < 0)
                return "G9147 锚点 label 字段读取=" + labelReads + "，要求1（缓存结果必须恰好被消费一次）";
            if (labelReadAt + 1 >= ins.Count || !IsWidgetsLabelCall(ins[labelReadAt + 1]))
                return "G9147 锚点 label 读取后不是 Widgets::Label 消费点（结构已变）";
            if (tipCtors < 1 || funcCtors != tipCtors)
                return "G9147 锚点 TipSignal 构造=" + tipCtors + " Func 构造=" + funcCtors + "，要求相等且≥1";
            // 本模块的转译器是单站点替换：插值块与 ThingLabel 链必须各恰好一处，多于一处即说明
            // 宿主已新增同类站点、单站点补丁会变成部分覆盖 ⇒ 宁可 Block。
            if (handlerCtor != 1 || thingLabel != 1)
                return "G9147 锚点插值块=" + handlerCtor + " ThingLabel 链=" + thingLabel + "，要求各为1";

            // ── Prefix/Transpiler 签名 + 辅助方法静态性 ──────────────────────────
            MethodInfo tr2 = typeof(G9147).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public);
            if (tr2 == null || tr2.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9147 Transpiler 方法签名异常";
            ParameterInfo[] tp = tr2.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9147 Transpiler 必须接收 IEnumerable<CodeInstruction>";
            if (!labelCapCachedMethod.IsStatic || !animalLabelMethod.IsStatic || !itemLabelMethod.IsStatic)
                return "G9147 辅助方法必须是静态方法";
            return null;
        }

        // 只替换三处字符串构段；任一站点形态不符即整体放行（全有或全无）。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = null;
            try
            {
                body = IL.Copy(instructions);
                if (State != null && State.Blocked) { passthrough++; return body; }
                Resolve();
                if (animalLabelMethod == null || itemLabelMethod == null || labelCapCachedMethod == null)
                { passthrough++; return body; }

                // ── 站点 B（动物分支插值块）：[h-6 .. Concat] ───────────────────────
                int h = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    
                    if (!IsHandlerCtor(body[i].operand as ConstructorInfo)) continue;
                    h = i;
                    break;
                }
                if (h < 7) { passthrough++; return body; }
                if (body[h - 1].opcode != OpCodes.Ldc_I4_2 || body[h - 2].opcode != OpCodes.Ldc_I4_5)
                { passthrough++; return body; }
                if (!IsLdloc(body[h - 3]) || !IsCall(body[h - 4], labelCapGetter))
                { passthrough++; return body; }
                if (!IsLdfld(body[h - 5], "p") || !IsLdloc(body[h - 6]) || !IsLdloc(body[h - 7]))
                { passthrough++; return body; }
                int bStart = h - 6;
                int s = -1;
                for (int i = h + 1; i < body.Count; i++)
                {
                    MethodBase mb = body[i].operand as MethodBase;
                    if (body[i].opcode == OpCodes.Call && mb != null && mb.Name == "ToStringAndClear")
                    { s = i; break; }
                }
                if (s < 0 || s + 1 >= body.Count) { passthrough++; return body; }
                if (!IsCall(body[s + 1], concatMethod)) { passthrough++; return body; }
                int bEnd = s + 1;

                // ── 站点 C（物品分支）：[cp-4 .. CapitalizeFirst] ───────────────────
                int cp = -1;
                for (int i = 0; i < body.Count; i++) if (IsCall(body[i], capitalizeFirstMethod)) { cp = i; break; }
                if (cp < 5) { passthrough++; return body; }
                if (!IsCall(body[cp - 1], thingLabelMethod)) { passthrough++; return body; }
                if (body[cp - 2].opcode != OpCodes.Ldc_I4_1 || body[cp - 3].opcode != OpCodes.Ldc_I4_0
                    || body[cp - 4].opcode != OpCodes.Ldc_I4_1) { passthrough++; return body; }
                if (!IsLdfld(body[cp - 5], "t")) { passthrough++; return body; }
                int cStart = cp - 4;
                int cEnd = cp;

                if (bEnd >= cStart) { passthrough++; return body; }
                if (!RangeIsPlain(body, bStart, bEnd) || !RangeIsPlain(body, cStart, cEnd))
                { passthrough++; return body; }

                // 先替换靠后的站点 C，再替换站点 B（索引不互相影响）。
                CodeInstruction callItem = new CodeInstruction(OpCodes.Call, itemLabelMethod);
                body.RemoveRange(cStart, cEnd - cStart + 1);
                body.Insert(cStart, callItem);
                CodeInstruction ldloc0 = new CodeInstruction(body[bStart].opcode, body[bStart].operand);
                CodeInstruction ldfldP = new CodeInstruction(body[bStart + 1].opcode, body[bStart + 1].operand);
                CodeInstruction callAnimal = new CodeInstruction(OpCodes.Call, animalLabelMethod);
                body.RemoveRange(bStart, bEnd - bStart + 1);
                body.InsertRange(bStart, new CodeInstruction[] { ldloc0, ldfldP, callAnimal });

                // ── 站点 A：余下的 LabelCap 调用点一律改缓存 ────────────────────────
                int redirected = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Callvirt) continue;
                    if (!Equals(body[i].operand, labelCapGetter)) continue;
                    body[i].opcode = OpCodes.Call;
                    body[i].operand = labelCapCachedMethod;
                    redirected++;
                }
                if (redirected < 1) { guardedFallbacks++; return body; }
                patchedSites += 3;
                return body;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9147", e);
                guardedFallbacks++;
                return instructions;
            }
        }

        private static bool IsCall(CodeInstruction c, MethodBase m)
        {
            return (c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt) && Equals(c.operand, m);
        }

        private static bool IsLdloc(CodeInstruction c)
        {
            return c.opcode.Name.StartsWith("ldloc", StringComparison.Ordinal);
        }

        private static bool IsLdfld(CodeInstruction c, string fieldName)
        {
            FieldInfo f = c.operand as FieldInfo;
            return c.opcode == OpCodes.Ldfld && f != null && f.Name == fieldName;
        }

        private static bool IsWidgetsLabelCall(S062IlScan.Ins x)
        {
            if (x.Op != OpCodes.Call) return false;
            MethodBase mb = x.Operand as MethodBase;
            return mb != null && mb.Name == "Label" && mb.DeclaringType == typeof(Widgets);
        }

        // 字段身份按 (模块, 元数据 token) 比，不靠 FieldInfo 实例的引用相等（反射对象不保证规范化）。
        private static bool SameField(FieldInfo a, FieldInfo b)
        {
            return a.Module == b.Module && a.MetadataToken == b.MetadataToken;
        }

        private static bool IsHandlerCtor(ConstructorInfo ci)
        {
            return ci != null && ci.DeclaringType != null
                && ci.DeclaringType.Name == "DefaultInterpolatedStringHandler"
                && ci.GetParameters().Length == 2;
        }

        // 被替换区间必须「素」：无分支标签、无异常块（否则会拆掉跳转目标或 try 边界）。
        private static bool RangeIsPlain(List<CodeInstruction> body, int start, int end)
        {
            for (int i = start; i <= end; i++)
            {
                if (body[i].labels != null && body[i].labels.Count > 0) return false;
                if (body[i].blocks != null && body[i].blocks.Count > 0) return false;
            }
            return true;
        }

        private static void EnsureFrame()
        {
            int f = UnityEngine.Time.frameCount;
            if (f == cacheFrame) return;
            cacheFrame = f;
            if (labelCapCache == null)
            {
                labelCapCache = new Dictionary<object, string>(ReferenceComparer.Instance);
                animalLabelCache = new Dictionary<object, string>(ReferenceComparer.Instance);
                itemLabelCache = new Dictionary<object, string>(ReferenceComparer.Instance);
                return;
            }
            labelCapCache.Clear();
            animalLabelCache.Clear();
            itemLabelCache.Clear();
        }

        private static string LabelCapCached(Entity e)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            EnsureFrame();
            if (e == null) return e.LabelCap;   // 原体在 null 上会抛 NRE：保持同一异常行为
            string v;
            if (labelCapCache.TryGetValue(e, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            v = e.LabelCap;
            if (labelCapCache.Count >= CacheLimit) labelCapCache.Clear();
            labelCapCache[e] = v;
            return v;
        }

        private static string AnimalLabel(Pawn p)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            EnsureFrame();
            if (p == null) return LabelCapCached(p);   // 该分支上游已判 p != null，此处只为保持异常语义
            string v;
            if (animalLabelCache.TryGetValue(p, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            v = LabelCapCached(p) + " (" + GenderUtility.GetGenderLabel(p) + ", "
                + Mathf.FloorToInt(p.ageTracker.AgeBiologicalYearsFloat) + ")";
            if (animalLabelCache.Count >= CacheLimit) animalLabelCache.Clear();
            animalLabelCache[p] = v;
            return v;
        }

        private static string ItemLabel(Thing t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            EnsureFrame();
            if (t == null) { if (meter) ModuleProbe.Miss(Slot); return GenText.CapitalizeFirst(GenLabel.ThingLabel(t, 1, false, true)); }
            string v;
            if (itemLabelCache.TryGetValue(t, out v)) { hits++; if (meter) ModuleProbe.Hit(Slot); return v; }
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            v = GenText.CapitalizeFirst(GenLabel.ThingLabel(t, 1, false, true));
            if (itemLabelCache.Count >= CacheLimit) itemLabelCache.Clear();
            itemLabelCache[t] = v;
            return v;
        }

        public static void Clear()
        {
            labelCapCache = null;
            animalLabelCache = null;
            itemLabelCache = null;
            cacheFrame = int.MinValue;
            hits = misses = patchedSites = passthrough = guardedFallbacks = 0;
        }

        public static string Report()
        {
            return "G9147 缓存命中=" + hits + "｜未命中=" + misses + "｜已改站点=" + patchedSites
                 + "｜透传=" + passthrough + "｜回落=" + guardedFallbacks;
        }
    }
}
