using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace RimLean
{
    // =====================================================================
    // G9075 · 火焰图悬停提示文本缓存（Tier 1 · S1_P041 · 原批 Batch_06 [098/174]）
    //
    
    
    //
    
    //   两个早退分支（原样保留，一字不改）：
    
    
    
    
    
    
    //   之后 UpdateTooltip(lastMousePosition)、pauseBandVisible → Quad、
    //   hoverRectVisible → OutlineQuad、tooltipText != null → SetTooltip(tooltipText)。
    //
    // 成本本体：拖拽分支里 ProfilerGui.Scratch（复用 StringBuilder）在 AppendMs 之后
    
    //   堆分配只有这一条 ToString。
    //   ⚠ 旧值→新值（2026-12-14 订正）：旧值＝被调者是 StringBuilder::ToString()；
    
    //   依据＝1.7 版 Assembly-CSharp.dll 逐调用点元数据实读（同方法内 StringBuilder 只出现在 Clear/Append 上）
    
    //   同类陷阱：字面名命中不等于它就是真被调者，须回读调用点 operand 的声明类型。
    //
    
    //   call G9075.CachedText(StringBuilder)。其余 84 条指令逐条不动，
    //   两个早退分支的条件与顺序、Scratch 的 Clear/Append 序列全部一字不改。
    //
    // 等价性：CachedText 以「StringBuilder 当前内容」为键（长度相同且逐字符相同）
    //   复用上一个字符串实例；内容不同则照原样 ToString 并缓存。它不假设 AppendMs 的格式，
    //   也不跳过任何 Append ⇒ Scratch 内容与原生逐帧一致，Label/SetTooltip 收到的文本逐字相同
    
    //   模块未启用、缓冲为空、任何异常 ⇒ 一律回落 sb.ToString()，与原生完全一致。
    // =====================================================================
    [LeanModule("G9075", "火焰图悬停提示文本缓存", 1, HostGen.V17)]
    public static class G9075
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（833）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 832;

        public const string ContractId = "G9075.ProfilerFlamechart.PaintHover.TextCache.v1";

        public const string ContractDescription =
            "改什么：性能分析器火焰图控件每帧的悬停提示方法里，拖拽分支会把复用的字符串缓冲转成一个临时字符串再交给提示框；本模块把这一步换成一个按内容比对、内容未变即复用上一份字符串的取用方法。"
            + "好处：拖拽中鼠标不动或数值未变的帧不再产生新的字符串对象，减少每帧一次的托管堆分配与随后的垃圾回收压力。"
            + "证据：1.7 Assembly-CSharp.dll 逐指令实读，该方法 ... 字节 / 85 条指令 / newobj=0，全方法只有一条 ToString 虚调用（IL 层声明为 object::ToString），位于拖拽分支内。"
            + "等价性：只替换那一条指令，方法体其余指令与顺序完全不变；两个早退分支的条件与顺序、缓冲的清空与追加序列都保持原样；取用方法只在缓冲内容逐字符相同时复用旧实例，字符串不可变所以文本逐字相同。"
            + "降级：模块未启用、缓冲为空或取用过程中任何异常，一律回落到原生的缓冲转字符串，行为与原生完全一致。";

        // ── 1.7 实测常量（按权威程序集实读，见文件头）──
        private const int AnchorIlBytes = 276;
        private const int AnchorInsns = 85;
        private const int AnchorToStringCalls = 1;
        // 实测的声明类型：Object（不是 StringBuilder）。
        private const string AnchorToStringDeclType = "Object";
        private const int AnchorNewobj = 0;

        private static MethodInfo targetMethod;
        private static MethodInfo cachedTextMethod;
        private static bool resolved;
        private static string resolveFault;

        // 按内容复用的上一个字符串（只保留一份，容量天然有界）。
        private static string lastText;
        private static long hits;
        private static long allocs;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            cachedTextMethod = typeof(G9075).GetMethod("CachedText", BindingFlags.Public | BindingFlags.Static);
            Type t = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerFlamechartWidget");
            if (t == null)
            {
                resolveFault = "Verse.ProfilerUI.ProfilerFlamechartWidget 解析失败";
                return;
            }
            // 同名方法可能有重载：逐个核静态属性与参数表，不按方法名假定单一形态。
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int sameName = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "PaintHover") continue;
                sameName++;
                if (ms[i].IsStatic) continue;
                if (ms[i].GetParameters().Length != 0) continue;
                if (ms[i].ReturnType != typeof(void)) continue;
                hit = ms[i];
            }
            if (sameName != 1) resolveFault = "PaintHover 重载数=" + sameName + "，要求恰好 1";
            else if (hit == null) resolveFault = "PaintHover 不是「实例 / 无参 / 返回 void」的形态";
            else targetMethod = hit;
        }

        public static void Bind(ModuleState s) { State = s; }

        // 框架安装入口：本模块没有类级补丁标注，必须自己给出 Install，
        // 否则框架会走类处理器安装并因无补丁类标注而抛异常。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) throw new InvalidOperationException("G9075 安装前提缺失：Harmony 为空");
            if (targetMethod == null) throw new InvalidOperationException("G9075 安装前提缺失：目标方法为空（" + (resolveFault ?? "") + "）");
            MethodInfo tp = typeof(G9075).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) throw new InvalidOperationException("G9075 安装前提缺失：Transpiler 方法为空");
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 由被改写的那条指令调用：内容与上次相同则复用同一字符串，否则照原样取新串。
        public static string CachedText(object value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            StringBuilder sb = value as StringBuilder;
            
            // （null 时同样抛 NullReferenceException，不改行为）。
            if (sb == null) { if (meter) ModuleProbe.Miss(Slot); return value.ToString(); }
            if (State == null || !State.Active)
            {
                fallbacks++;
                if (meter) ModuleProbe.Fallback(Slot);
                return sb.ToString();
            }
            try
            {
                string prev = lastText;
                if (prev != null && prev.Length == sb.Length)
                {
                    int i = 0;
                    while (i < prev.Length && sb[i] == prev[i]) i++;
                    if (i == prev.Length)
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return prev;
                    }
                }
                string fresh = sb.ToString();
                lastText = fresh;
                allocs++;
                if (meter) ModuleProbe.Miss(Slot);
                return fresh;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9075", e);
                fallbacks++;
                return sb.ToString();
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> source = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (cachedTextMethod == null)
                {
                    fallbacks++;
                    return source;
                }
                List<CodeInstruction> result = new List<CodeInstruction>(source.Count);
                int replaced = 0;
                for (int i = 0; i < source.Count; i++)
                {
                    CodeInstruction c = source[i];
                    MethodBase callee = c.operand as MethodBase;
                    
                    // 两种声明类型都认（未来若编译器改回 StringBuilder::ToString 仍能命中），
                    // 唯一性由下方 replaced == 1 兜底。
                    if ((c.opcode == OpCodes.Callvirt || c.opcode == OpCodes.Call)
                        && callee != null && callee.Name == "ToString"
                        && callee.GetParameters().Length == 0
                        && (callee.DeclaringType == typeof(object) || callee.DeclaringType == typeof(StringBuilder)))
                    {
                        CodeInstruction n = new CodeInstruction(OpCodes.Call, cachedTextMethod);
                        n.labels.AddRange(c.labels);
                        n.blocks.AddRange(c.blocks);
                        result.Add(n);
                        replaced++;
                        continue;
                    }
                    result.Add(c);
                }
                // 锚点必须唯一：不是恰好一条就整段原样返回，模块零效果而不是改错地方。
                if (replaced != 1)
                {
                    fallbacks++;
                    return source;
                }
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9075", e);
                fallbacks++;
                return source;
            }
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9075 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            Resolve();
            if (targetMethod == null)
                return "G9075 目标方法缺失：" + (resolveFault == null ? "PaintHover 解析失败" : resolveFault);
            if (targetMethod.IsStatic)
                return "G9075 锚点失败：PaintHover 应为实例方法（实测 IsStatic=false）";
            if (targetMethod.GetParameters().Length != 0)
                return "G9075 锚点失败：PaintHover 参数个数=" + targetMethod.GetParameters().Length + "，要求 0";
            if (targetMethod.ReturnType != typeof(void))
                return "G9075 锚点失败：PaintHover 返回类型应为 void";

            int size = S062IlScan.CodeSize(targetMethod);
            if (size != AnchorIlBytes)
                return "G9075 IL 锚点已漂移（codeSize=" + size + "，预期 " + AnchorIlBytes + "），已自动安全停用该模块";
            List<S062IlScan.Ins> body;
            string why;
            if (!S062IlScan.TryDecode(targetMethod, out body, out why))
                return "G9075 IL 解码失败：" + why;
            if (body.Count != AnchorInsns)
                return "G9075 指令数=" + body.Count + "，要求 " + AnchorInsns;
            // 旧断言保留（不删、已订正）：旧值要求以 StringBuilder 为声明类型的 ToString 恰好 1 条；
            // 实测该值为 0（真被调者是 Object::ToString），故下一条改为对 Object 计数，
            // 同时保留对旧声明类型的 0 断言，防止形态再次漂移而模块静默零效果。
            int toStringCalls = S062IlScan.CountCall(targetMethod, "ToString", AnchorToStringDeclType);
            if (toStringCalls != AnchorToStringCalls)
                return "G9075 ToString 虚调用数（声明类型 " + AnchorToStringDeclType + "）=" + toStringCalls + "，要求恰好 " + AnchorToStringCalls + "（转译锚点不唯一）";
            int toStringOnSb = S062IlScan.CountCall(targetMethod, "ToString", "StringBuilder");
            if (toStringOnSb != 0)
                return "G9075 锚点订正失效：以 StringBuilder 为声明类型的 ToString 数=" + toStringOnSb + "，实测应为 0";
            int newobjs = S062IlScan.CountOp(targetMethod, "newobj");
            if (newobjs != AnchorNewobj)
                return "G9075 newobj 数=" + newobjs + "，要求 " + AnchorNewobj + "（成本面已变）";
            // 负对照：编造的成员必须 0 命中，否则计数判据区分不了真假成员。
            if (S062IlScan.CountCall(targetMethod, "ToString_fabricated_G9075", null) != 0)
                return "G9075 负对照失败：编造的被调者竟然命中";

            if (cachedTextMethod == null)
                return "G9075 取用方法缺失：CachedText";
            MethodInfo tr = typeof(G9075).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null)
                return "G9075 Transpiler 方法签名异常";
            return null;
        }

        public static void Clear()
        {
            lastText = null;
            hits = allocs = fallbacks = 0;
        }

        public static string Report()
        {
            return "G9075 hits=" + hits + " allocs=" + allocs + " fallbacks=" + fallbacks
                   + " cachedLen=" + (lastText == null ? 0 : lastText.Length);
        }
    }
}
