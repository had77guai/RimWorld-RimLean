// ============================================================================
// G9173 · RimWorld.MainTabWindow_Architect::DoWindowContents(Rect)
//         建造设计窗口：搜索回调委托按窗口实例复用，消除每帧一次委托分配


//   关联契约族：VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ · 调用频率：每帧高频
//


//   形参：(UnityEngine.Rect)    返回 void

//   方法体要点（逐条核对 IL）：Text::set_Font → width/2 → curY=0 → IdeologyActive ? classicMode : false
//     → OpenTab() → KeyBindingDefOf.Accept.KeyDownEvent → quickSearchWidget.filter.Active
//     → for(i=0; i<desPanelsCached.Count; i+=2) { tab=[i]; next=[i+1]; 比较 PreferredColumn
//       → DoCategoryRow(...) } → rect.width → quickSearchWidget.OnGUI(Rect, Action, Action)
//     → didInitialUnfocus → UI::UnfocusCurrentControl → ButtonImage(ChangeStyleIcon)
//     → WindowStack.IsOpen<TryRemove>/Add(Dialog_StyleSelection)。
//   当前版本逐条核对的成本面：ArchitectCategoryTab::get_PreferredColumn cs=12/4 指令/**0 个调用**

//     MainTabWindow_Architect::OpenTab cs=124/47 指令（每次 DoWindowContents 只调 1 次）；

//


//   曾有一项建议写「消除重复 PreferredColumn/OpenTab 查询」。本模块按当前版本证据**不做**这两项缓存，理由：
//     ① PreferredColumn 当前版本只有 12 字节、4 条指令、零调用；一次字典/单槽缓存的键构造与查询本身
//        就比它贵（记忆里的判据：缓存开销大于被消除成本时不做），做了是负收益。
//     ② OpenTab 每次 DoWindowContents 只调 1 次；帧级缓存只在「同帧内被调多次」时命中，而它的结果
//        依赖 filter.Active / selectedDesPanel / desPanelsCached 及各 tab 的 AnySearchMatches，
//        在 IMGUI 的 Layout→Repaint 两次调用之间 filter 可能被输入事件改写，缓存会返回上一事件的值
//        （陈旧分支：搜索高亮 tab 错一帧）。收益不确定、行为风险真存在 ⇒ 不做，如实登记为未覆盖。
//   本模块因此只做一件可严格等价、且确定为正收益的事：把每帧新建的 Action 委托复用。
//
// ── 本模块做什么（严格等价的部分覆盖，不夸大）────────────────────────────────



//   GetCachedAction 按 owner 引用单槽复用同一个委托（委托绑定的是同一实例 + 同一方法，行为逐位相同）。
//   如实声明未覆盖：PreferredColumn/OpenTab/List 索引与 Count 查询、Rect 构造、quickSearchWidget.OnGUI
//   与 DoCategoryRow 的绘制成本均原样保留。
//
// ── 严格等价性 ──────────────────────────────────────────────────────────────

//   · 返回值：委托身份不影响 quickSearchWidget.OnGUI 的行为（它只调用回调）；Action 目标与方法均相同。
//   · 副作用：GetCachedAction 只写自身静态槽，不写宿主状态；零随机、零存档写入、仅主线程。
//   · 若替换处数与扫描到的总处数不等，整份原指令原样交回，绝不半改。
//   · 任何异常：Transpiler 内 catch 交还原指令；GetCachedAction 内 catch 回落现场新建。
//
// ── 安全阀 ─────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标方法唯一且为实例方法（不得按静态目标方法绑 __0） / 形参一个 Rect / 返回 void /
//   GetCachedAction 与 Action 逐字对齐 / CacheSearchState 为无参实例方法 /

//   指令流 == codeSize）+ 负对照（quickSearchWidget::OnGUI 恰好 1 次、DoCategoryRow 至少 1 次）。
//   任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9173", "建造设计窗口搜索回调委托复用", 1, HostGen.V17)]
    public static class G9173
    {
        public static ModuleState State;

        private const int Slot = 747;

        public const string ContractId = "G9173.MainTabWindow_Architect.window-contents.v1";

        public const string ContractDescription =
            "承载目标方法：Assembly-CSharp::RimWorld.MainTabWindow_Architect::DoWindowContents(UnityEngine.Rect)。\n"
            + "消除的成本路径：每次重绘都通过 ldftn + newobj 新建一个 System.Action 委托（CacheSearchState 回调）的堆分配。\n"
            + "做法：局部调用替换型 Transpiler，把 newobj Action::.ctor 原地等长替换成按窗口实例单槽复用的 GetCachedAction，ldftn 换为 call、newobj 换为 nop，指令数与标签位置不变。\n"
            + "严格等价依据：委托的目标实例与方法完全相同，只复用身份；指令不增删重排、标签与异常块不动；零随机、零存档写入、仅主线程。\n"
            + "如实声明：PreferredColumn（当前版本 12 字节零调用）与 OpenTab（每次只调 1 次）的缓存因负收益/陈旧风险未做，quickSearchWidget.OnGUI 与 DoCategoryRow 绘制成本原样保留，属部分覆盖。\n"
            + "安全阀：目标指令带标签/异常块即整份放弃；替换处数不符即整份交还原指令；异常一律回落原生。\n"
            + "触发生效条件：建造设计窗口打开期间每帧调用。";

        private static MethodInfo targetMethod;
        private static MethodInfo cacheSearchStateMethod;
        private static bool resolved;

        // 惰性创建：静态构造不读任何运行态对象（存档中途启用安全）。
        private static Action cachedAction;
        private static object cachedOwner;

        private static long calls;
        private static long hits;
        private static long fallbacks;
        private static long lastReplaced;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(MainTabWindow_Architect), "DoWindowContents",
                    new Type[] { typeof(Rect) });
                cacheSearchStateMethod = AccessTools.Method(typeof(MainTabWindow_Architect), "CacheSearchState",
                    Type.EmptyTypes);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9173", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Core 安装序：有 Install(Harmony) 就只调它 ⇒ 本模块不带 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tp = typeof(G9173).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        // ── 替换体：按 owner 引用单槽复用委托（同一实例同一方法 ⇒ 行为逐位相同）────────
        public static Action GetCachedAction(MainTabWindow_Architect owner)
        {
            calls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (owner == null || cacheSearchStateMethod == null) { if (meter) ModuleProbe.Miss(Slot); return null; }
                if (cachedAction != null && ReferenceEquals(cachedOwner, owner)) { hits++; if (meter) ModuleProbe.Hit(Slot); return cachedAction; }
                if (meter) ModuleProbe.Miss(Slot);
                Action fresh = (Action)Delegate.CreateDelegate(typeof(Action), owner, cacheSearchStateMethod);
                cachedAction = fresh;
                cachedOwner = owner;
                return fresh;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9173", e);
                fallbacks++;
                try
                {
                    return owner == null || cacheSearchStateMethod == null
                        ? null
                        : (Action)Delegate.CreateDelegate(typeof(Action), owner, cacheSearchStateMethod);
                }
                catch (Exception ex) {
                    Probe.ReportException(Slot, "G9173", ex);
                    return null;
                }
            }
        }

        public static void Clear()
        {
            cachedAction = null;
            cachedOwner = null;
            calls = 0;
            hits = 0;
            fallbacks = 0;
            lastReplaced = 0;
        }

        public static string Report()
        {
            return "G9173 进入=" + calls + "｜委托复用=" + hits + "｜回落新建=" + fallbacks
                 + "｜上轮替换=" + lastReplaced;
        }

        private static bool IsActionCtor(MethodBase ctor)
        {
            if (ctor == null) return false;
            if (ctor.DeclaringType != typeof(Action)) return false;
            if (!string.Equals(ctor.Name, ".ctor", StringComparison.Ordinal)) return false;
            ParameterInfo[] p = ctor.GetParameters();
            return p.Length == 2 && p[0].ParameterType == typeof(object) && p[1].ParameterType == typeof(IntPtr);
        }

        private static bool SameMethod(MethodBase a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal)) return false;
            if (a.DeclaringType != b.DeclaringType) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 已修复：先 IL.Copy 快照（original，未改副本），改写只作用于另一份
            // IL.Copy 工作副本（src）；且 labels/blocks 全量校验前移到任何改写之前，
            // 任一候选对不合格即返回未改写的 original。禁止就地改写入参对象、禁止在
            // 改写途中 return 已部分改写的流（旧实现浅拷贝且在第二遍循环内 return instructions）。
            List<CodeInstruction> original = IL.Copy(instructions);
            List<CodeInstruction> src = IL.Copy(original);
            try
            {
                Resolve();
                if (targetMethod == null || cacheSearchStateMethod == null) return original;
                MethodInfo getter = typeof(G9173).GetMethod("GetCachedAction", BindingFlags.Static | BindingFlags.Public);
                if (getter == null) return original;

                int total = 0;
                for (int i = 1; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Newobj) continue;
                    if (!IsActionCtor(src[i].operand as MethodBase)) continue;
                    if (src[i - 1].opcode != OpCodes.Ldftn) continue;
                    if (!SameMethod(src[i - 1].operand as MethodBase, cacheSearchStateMethod)) continue;
                    total++;
                }
                if (total == 0) return original;

                // labels/blocks 全量校验前移到任何改写之前：等长替换的前提是候选对的
                // 两条指令都不是跳转目标、也不在异常块边界上；有一处不合格整份放弃。
                for (int i = 1; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Newobj) continue;
                    if (!IsActionCtor(src[i].operand as MethodBase)) continue;
                    if (src[i - 1].opcode != OpCodes.Ldftn) continue;
                    if (!SameMethod(src[i - 1].operand as MethodBase, cacheSearchStateMethod)) continue;
                    if (src[i].labels.Count > 0 || src[i - 1].labels.Count > 0) return original;
                    if (src[i].blocks.Count > 0 || src[i - 1].blocks.Count > 0) return original;
                }

                int done = 0;
                for (int i = 1; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Newobj) continue;
                    if (!IsActionCtor(src[i].operand as MethodBase)) continue;
                    if (src[i - 1].opcode != OpCodes.Ldftn) continue;
                    if (!SameMethod(src[i - 1].operand as MethodBase, cacheSearchStateMethod)) continue;
                    src[i - 1].opcode = OpCodes.Call;
                    src[i - 1].operand = getter;
                    src[i].opcode = OpCodes.Nop;
                    src[i].operand = null;
                    done++;
                }
                // 只要有一处该换没换（或数不对），整份交回未改写的 original 快照，绝不半改。
                if (done != total) return original;
                lastReplaced = done;
                return src;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9173", e);
                return original;
            }
        }

        
        private static readonly OpCode[] OneByteOps = new OpCode[256];
        private static readonly OpCode[] TwoByteOps = new OpCode[256];
        private static bool opsReady;
        private static string opsError;

        private static bool EnsureOps()
        {
            if (opsReady) return true;
            try
            {
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)f.GetValue(null);
                    if (op.Size == 0) continue;
                    
                    
                    int v = ((int)op.Value) & 0xFFFF;
                    if (v <= 0xFF) OneByteOps[v] = op;
                    else if ((v & 0xFF00) == 0xFE00) TwoByteOps[v & 0xFF] = op;
                    else { opsError = "操作码值超出已知段 0x" + v.ToString("X4"); return false; }
                }
                if (OneByteOps[0x00].Value != OpCodes.Nop.Value
                    || OneByteOps[0x28].Value != OpCodes.Call.Value
                    || TwoByteOps[0x01].Value != OpCodes.Ceq.Value)
                {
                    opsError = "操作码表自校准失败（nop/call/ceq 不对位）";
                    return false;
                }
                opsReady = true;
                return true;
            }
            catch (Exception e)
            {
                opsError = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        private static int LocalIndex(OpCode op, byte[] il, int operandPos)
        {
            int v = op.Value;
            if (v >= OpCodes.Ldloc_0.Value && v <= OpCodes.Ldloc_3.Value) return v - OpCodes.Ldloc_0.Value;
            if (v >= OpCodes.Stloc_0.Value && v <= OpCodes.Stloc_3.Value) return v - OpCodes.Stloc_0.Value;
            if (op.OperandType == OperandType.ShortInlineVar
                && (v == OpCodes.Ldloc_S.Value || v == OpCodes.Stloc_S.Value || v == OpCodes.Ldloca_S.Value))
                return il[operandPos];
            if (op.OperandType == OperandType.InlineVar
                && (v == OpCodes.Ldloc.Value || v == OpCodes.Stloc.Value || v == OpCodes.Ldloca.Value))
                return il[operandPos] | (il[operandPos + 1] << 8);
            return -1;
        }

        private sealed class Scan
        {
            public int Insns;
            public int MaxLocal = -1;
            public int ActionCtor;
            public int ActionCtorAfterLdftn;
            public int OnGui;
            public int CategoryRow;
        }

        private static string ScanIl(MethodBase m, Scan scan)
        {
            if (m == null) return "目标方法为空";
            MethodBody body = m.GetMethodBody();
            if (body == null) return "无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "IL 字节为空";
            Module module = m.Module;
            if (!EnsureOps()) return "操作码表不可用：" + opsError;
            OpCode prev = OpCodes.Nop;
            bool hasPrev = false;
            int pos = 0;
            int count = il.Length;
            while (pos < count)
            {
                int start = pos;
                byte first = il[pos];
                OpCode op;
                if (first == 0xFE)
                {
                    if (pos + 1 >= count) return "截断的双字节操作码 @IL_" + start.ToString("X4");
                    op = TwoByteOps[il[pos + 1]];
                    pos += 2;
                }
                else
                {
                    op = OneByteOps[first];
                    pos += 1;
                }
                if (op.Size == 0) return "未知操作码 @IL_" + start.ToString("X4");
                scan.Insns++;
                int operandPos = pos;
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.ShortInlineR:
                    case OperandType.InlineString:
                    case OperandType.InlineSig:
                    case OperandType.InlineMethod:
                    case OperandType.InlineField:
                    case OperandType.InlineType:
                    case OperandType.InlineTok: size = 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > count) return "switch 计数越界 @IL_" + start.ToString("X4");
                        int n = il[pos] | (il[pos + 1] << 8) | (il[pos + 2] << 16) | (il[pos + 3] << 24);
                        if (n < 0 || n > (count - pos - 4) / 4) return "switch 目标越界 @IL_" + start.ToString("X4");
                        size = 4 + n * 4;
                        break;
                    default:
                        return "未处理的操作数类型 " + op.OperandType + " @IL_" + start.ToString("X4");
                }
                if (pos + size > count) return "操作数越界 @IL_" + start.ToString("X4");
                int li = LocalIndex(op, il, operandPos);
                if (li > scan.MaxLocal) scan.MaxLocal = li;
                if ((op.Value == OpCodes.Newobj.Value || op.Value == OpCodes.Call.Value
                     || op.Value == OpCodes.Callvirt.Value) && size == 4)
                {
                    int token = il[operandPos] | (il[operandPos + 1] << 8) | (il[operandPos + 2] << 16) | (il[operandPos + 3] << 24);
                    MethodBase callee;
                    try
                    {
                        callee = module.ResolveMethod(token);
                    }
                    catch (Exception e)
                    {
                        return "解析调用 token 0x" + token.ToString("X8") + " 失败：" + e.GetType().Name;
                    }
                    if (callee == null || callee.DeclaringType == null)
                        return "调用 token 0x" + token.ToString("X8") + " 解析不到声明类型";
                    string name = callee.DeclaringType.Name + "::" + callee.Name;
                    if (op.Value == OpCodes.Newobj.Value && IsActionCtor(callee))
                    {
                        scan.ActionCtor++;
                        if (hasPrev && prev.Value == OpCodes.Ldftn.Value) scan.ActionCtorAfterLdftn++;
                    }
                    else if (name == "QuickSearchWidget::OnGUI") scan.OnGui++;
                    else if (name == "MainTabWindow_Architect::DoCategoryRow") scan.CategoryRow++;
                }
                pos += size;
                prev = op;
                hasPrev = true;
            }
            if (pos != count)
                return "指令流未对齐：consumed=" + pos + "，codeSize=" + count;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9173 仅在宿主代际 1.7（HostGen.V17）上验证过";
            MethodBase[] targets = Targets();
            if (targets.Length != 1) return "G9173 目标方法未解析到（数量=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType != typeof(MainTabWindow_Architect)) return "G9173 锚点声明类型异常";
            if (!string.Equals(t.Name, "DoWindowContents", StringComparison.Ordinal))
                return "G9173 锚点方法名异常：" + t.Name;
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9173 锚点不是方法";
            // 当前版本 mdStatic=False：实例目标方法，this 占 __instance、不占 __0；不得按静态目标方法绑 __0/__1。
            if (mi.IsStatic) return "G9173 锚点应为实例方法（当前版本 mdStatic=False），不得按静态目标方法绑 __0/__1";
            if (mi.ReturnType != typeof(void)) return "G9173 锚点返回类型异常：" + mi.ReturnType.FullName;
            ParameterInfo[] hp = mi.GetParameters();
            if (hp.Length != 1) return "G9173 锚点形参数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(Rect)) return "G9173 锚点形参0类型异常：" + hp[0].ParameterType;

            if (cacheSearchStateMethod == null) return "G9173 未解析到 MainTabWindow_Architect::CacheSearchState()";
            if (cacheSearchStateMethod.IsStatic) return "G9173 CacheSearchState 应为实例方法（当前版本 ldarg.0 + ldftn）";
            if (cacheSearchStateMethod.GetParameters().Length != 0) return "G9173 CacheSearchState 应为无参";
            if (cacheSearchStateMethod.ReturnType != typeof(void))
                return "G9173 CacheSearchState 返回类型异常：" + cacheSearchStateMethod.ReturnType;

            MethodInfo getter = typeof(G9173).GetMethod("GetCachedAction", BindingFlags.Static | BindingFlags.Public);
            if (getter == null) return "G9173 替换函数 GetCachedAction 缺失";
            if (getter.ReturnType != typeof(Action)) return "G9173 GetCachedAction 返回类型异常：" + getter.ReturnType;
            ParameterInfo[] gp = getter.GetParameters();
            if (gp.Length != 1 || gp[0].ParameterType != typeof(MainTabWindow_Architect))
                return "G9173 GetCachedAction 形参与设计不符（须为 (MainTabWindow_Architect)）";

            
            Scan scan = new Scan();
            string err = ScanIl(t, scan);
            if (err != null) return "G9173 锚点方法体解码失败：" + err;
            if (scan.ActionCtor < 1) return "G9173 锚点：方法体里已无 Action::.ctor 的 newobj（结构已变）";
            if (scan.ActionCtorAfterLdftn != scan.ActionCtor)
                return "G9173 锚点：Action::.ctor 共 " + scan.ActionCtor + " 处，紧跟 ldftn 的仅 "
                     + scan.ActionCtorAfterLdftn + " 处（形态已变，替换不安全）";
            MethodBody vb = t.GetMethodBody();
            int localCount = vb == null || vb.LocalVariables == null ? 0 : vb.LocalVariables.Count;
            if (scan.MaxLocal >= localCount)
                return "G9173 锚点：最高局部索引=" + scan.MaxLocal + "，不小于当前版本局部变量数 " + localCount;
            // 负对照：判据必须能失败，否则判据恒真、形同虚设。
            if (scan.OnGui != 1) return "G9173 负对照失守：QuickSearchWidget::OnGUI 调用应为 1，现=" + scan.OnGui;
            if (scan.CategoryRow < 1) return "G9173 负对照失守：DoCategoryRow 调用应至少 1，现=" + scan.CategoryRow;
            return null;
        }
    }
}
