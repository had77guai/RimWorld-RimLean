using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // ============================================================================
    // S1_P094 · G9196 · Tier 1
    // 目标方法：Assembly-CSharp::RimWorld.MapGenUtility::TryGetClosestClearRectTo(
    //       ref Verse.CellRect, Verse.IntVec2, Verse.IntVec3, System.Func`2<Verse.CellRect,bool>, float, float, int)
    
    //
    
    //   · 挂载形态：静态方法（mdStatic=True）、返回 bool、7 个形参、fat 方法头（header_size=12）、
    
    //   · 形参名逐字：rect / size / position / rectValidator / minElevation / maxElevation / mapBorderPadding
    //     （位置绑定只用 __N，不依赖形参名）。
    //   · 方法体逐条等价于下面这段源码语义：
    
    
    
    
    
    
    
    //               .TryFindNearestInnerRectTo(size, display.position, out CellRect inner))
    
    
    
    //     · 键选择器 <TryGetClosestClearRectTo>b__0 的 IL 是
    
    
    //       ⇒ 每次调用都新分配一个委托；MinBy 本身还经 IEnumerable<T> 装箱 List<T>.Enumerator。
    //   ⇒ 本模块把「Empty 判定」与「MinBy 选取」换成等价定长循环，其余（同一 GetClearRects 调用、
    //     同一倒序 RemoveAt 过滤、同一 TryFindNearestInnerRectTo 调用与成功/失败分支）逐条照原序。
    // ============================================================================
    [LeanModule("G9196", "最近空矩形选取改用定长循环", 1, HostGen.V17)]
    public static class G9196
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(878)，四槽打点见Prefix（无 Miss 分支）（Probe.S2SlotsReady 门控）。
        private const int Slot = 877;

        public const string ContractId = "G9196.VC-W13R-MAP_GEN_RECT_CLUSTER_LINQ.min-by-to-loop.v1";

        public const string ContractDescription =
            "改什么：地图生成期 Verse.MapGenUtility::TryGetClosestClearRectTo 里对候选矩形做「空集」判定与 MinBy(距目标点平方距离) 选取这两处 LINQ。" + "\n" +
            "好处：每调用一次都要新分配一个捕获型 lambda 委托、装箱一个 List 枚举器、驱动一次 LINQ 迭代器状态机并逐元素走委托与默认比较器；改成等价定长循环后零堆分配、无接口分派。" + "\n" +
            "代价与边界：候选列表仍由同一 GetClearRects(size.x,size.z,-1,-1,minElevation,maxElevation,mapBorderPadding) 同参生成；仍按原序遍历、仍原地 RemoveAt 掉被谓词否决的元素；选取规则保持「键严格更小才换」＝并列取首个，与原 MinBy 逐元素一致；后续仍调用同一个 TryFindNearestInnerRectTo 并保持同一成功/失败分支与 ref 形参写入时机。" + "\n" +
            "安全网：模块未启用或非主线程时交还原版；任何异常 return true 回落原生执行；锚点不符则整个模块不挂载。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static string targetsFault;
        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            MethodInfo[] ms = typeof(MapGenUtility).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int sameName = 0;
            int exact = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "TryGetClosestClearRectTo") continue;
                sameName++;
                // 不按方法名假定单一重载：逐个核形参类型。
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 7) continue;
                if (ps[0].ParameterType != typeof(CellRect).MakeByRefType()) continue;
                if (ps[1].ParameterType != typeof(IntVec2)) continue;
                if (ps[2].ParameterType != typeof(IntVec3)) continue;
                if (ps[3].ParameterType != typeof(Func<CellRect, bool>)) continue;
                if (ps[4].ParameterType != typeof(float)) continue;
                if (ps[5].ParameterType != typeof(float)) continue;
                if (ps[6].ParameterType != typeof(int)) continue;
                hit = m;
                exact++;
            }
            if (exact == 1) targetMethod = hit;
            else targetsFault = "按精确形参签名匹配到 " + exact + " 个 TryGetClosestClearRectTo（同名重载共 " + sameName + " 个），要求恰好 1 个";
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 本类不挂 [HarmonyPatch] 目标特性，避免「有 Prefix 无目标」的 HarmonyException。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9196).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9196 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9196 目标方法缺失：" + (targetsFault == null ? "MapGenUtility::TryGetClosestClearRectTo 解析失败" : targetsFault);
            // 静态性决定位置绑定序位：静态方法的 __0 就是第一个形参；若是实例方法，__0 会顺位后移。
            if (!targetMethod.IsStatic)
                return "G9196 锚点失败：目标方法不是静态的（实读 mdStatic=True），__0..__6 位置绑定不再成立";
            if (targetMethod.ReturnType != typeof(bool))
                return "G9196 锚点失败：返回类型非 bool";

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 7
                || ps[0].ParameterType != typeof(CellRect).MakeByRefType()
                || ps[1].ParameterType != typeof(IntVec2)
                || ps[2].ParameterType != typeof(IntVec3)
                || ps[3].ParameterType != typeof(Func<CellRect, bool>)
                || ps[4].ParameterType != typeof(float)
                || ps[5].ParameterType != typeof(float)
                || ps[6].ParameterType != typeof(int))
                return "G9196 锚点失败：形参签名不符（要求 ref CellRect,IntVec2,IntVec3,Func<CellRect,bool>,float,float,int）";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9196 锚点失败：无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9196 锚点失败：IL 为空";

            Dictionary<string, int> counts;
            List<MethodBase> ldftn;
            string err;
            if (!TryDecode(il, targetMethod.Module, out counts, out ldftn, out err))
                return "G9196 IL 解码失败：" + err;

            
            string bad = Expect(counts, "Enumerable::MinBy", 1);
            if (bad == null) bad = Expect(counts, "MapGenUtility::GetClearRects", 1);
            if (bad == null) bad = Expect(counts, "Func\u00602::Invoke", 1);
            if (bad == null) bad = Expect(counts, "List\u00601::get_Item", 1);
            if (bad == null) bad = Expect(counts, "List\u00601::RemoveAt", 1);
            if (bad == null) bad = Expect(counts, "CellRect::TryFindNearestInnerRectTo", 1);
            if (bad != null) return bad;

            // 自校准不变式（从方法体本身推导，不是硬编码常量）：原版逐元素取列表元素再交给谓词，
            // 所以 get_Item 次数必须等于 Invoke 次数。
            int item, invoke;
            counts.TryGetValue("List\u00601::get_Item", out item);
            counts.TryGetValue("Func\u00602::Invoke", out invoke);
            if (item != invoke)
                return "G9196 IL 锚点失败：get_Item=" + item + " 与 Invoke=" + invoke + " 不相等（原版逐元素取元素再交谓词）";

            // 键选择器自校准：本模块的等价性建立在「MinBy 的键 = 到 position 的平方距离」上，
            
            if (ldftn.Count != 1)
                return "G9196 IL 锚点失败：方法体里 ldftn 目标数=" + ldftn.Count + "，要求恰好 1（键选择器 lambda）";
            MethodInfo keySel = ldftn[0] as MethodInfo;
            if (keySel == null) return "G9196 IL 锚点失败：键选择器不是方法";
            MethodBody kb = keySel.GetMethodBody();
            if (kb == null) return "G9196 IL 锚点失败：键选择器无方法体";
            Dictionary<string, int> kcounts;
            List<MethodBase> kldftn;
            if (!TryDecode(kb.GetILAsByteArray(), keySel.Module, out kcounts, out kldftn, out err))
                return "G9196 键选择器 IL 解码失败：" + err;
            if (kldftn.Count != 0)
                return "G9196 键选择器锚点失败：键选择器内部还有 ldftn 目标 " + kldftn.Count + " 个";
            bad = Expect(kcounts, "CellRect::get_CenterCell", 1);
            if (bad == null) bad = Expect(kcounts, "IntVec3Utility::DistanceToSquared", 1);
            if (bad != null) return bad.Replace("G9196 IL 锚点失败", "G9196 键选择器锚点失败");

            MethodInfo pre = typeof(G9196).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9196 Prefix 方法签名异常";
            return CheckPrefixBinding(pre);
        }

        // 形参绑定机械闸：补丁框架对普通形参只按名字绑定、没有位置回退，
        // 名字或类型任一不符都会静默不挂，而只查目标解析的 Validate 仍会 PASS。
        private static string CheckPrefixBinding(MethodInfo pre)
        {
            ParameterInfo[] host = targetMethod.GetParameters();
            ParameterInfo[] mine = pre.GetParameters();
            for (int i = 0; i < mine.Length; i++)
            {
                ParameterInfo p = mine[i];
                string n = p.Name ?? "";
                if (n == "__result")
                {
                    Type want = p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType;
                    if (want != targetMethod.ReturnType)
                        return "G9196 绑定失败：__result 类型=" + want.Name + " 与宿主返回类型=" + targetMethod.ReturnType.Name + " 不符";
                    continue;
                }
                if (!n.StartsWith("__", StringComparison.Ordinal))
                    return "G9196 绑定失败：Prefix 形参 " + n + " 不是 __N/__result 形式（普通形参按名绑定，不假定宿主形参名）";
                int idx;
                if (!int.TryParse(n.Substring(2), out idx))
                    return "G9196 绑定失败：无法解析位置绑定名 " + n;
                if (idx < 0 || idx >= host.Length)
                    return "G9196 绑定失败：位置绑定 " + n + " 越界（宿主形参 " + host.Length + " 个）";
                Type hostType = host[idx].ParameterType;
                if (p.ParameterType != hostType)
                    return "G9196 绑定失败：Prefix 形参 " + n + " 类型=" + p.ParameterType.Name
                           + " 与宿主第 " + idx + " 形参类型=" + hostType.Name + " 不符（类型不符与名字不符一样静默不挂）";
            }
            return null;
        }

        // 逐条对齐原版方法体（宿主 IL 实读）：
        //   ① 同一 GetClearRects(size.x, size.z, -1, -1, minElevation, maxElevation, mapBorderPadding)；
        //   ② rectValidator 非空时倒序过滤（原地 RemoveAt，和原版一样改同一个 List 实例）；
        //   ③ Empty 守卫与选取独立于过滤块：validator 为 null 时跳过过滤、以未过滤列表继续选取（原版 Empty() == Count == 0；空列表时 MinBy 本会抛异常）；
        //   ④ 选取规则与原 MinBy 一致：键严格更小才换 ⇒ 并列取首个；
        //   ⑤ 命中后仍调同一个 TryFindNearestInnerRectTo，成功写 out 结果并返回 true，
        //      失败或未命中则写 CellRect.Empty 并返回 false。
        // 被替换的只有两处成本：Empty 判定与 MinBy 迭代器/委托/比较器分派。
        private static bool Prefix(ref CellRect __0, IntVec2 __1, IntVec3 __2, Func<CellRect, bool> __3,
                                   float __4, float __5, int __6, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                List<CellRect> list = MapGenUtility.GetClearRects(__1.x, __1.z, -1, -1, __4, __5, __6);
                if (__3 != null)
                {
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        if (!__3(list[i])) list.RemoveAt(i);
                    }
                }
                if (list.Count != 0)
                {
                    CellRect nearest = list[0];
                    int bestKey = IntVec3Utility.DistanceToSquared(nearest.CenterCell, __2);
                    for (int i = 1; i < list.Count; i++)
                    {
                        CellRect cand = list[i];
                        int key = IntVec3Utility.DistanceToSquared(cand.CenterCell, __2);
                        if (key < bestKey) { bestKey = key; nearest = cand; }
                    }
                    CellRect inner;
                    if (nearest.TryFindNearestInnerRectTo(__1, __2, out inner))
                    {
                        __0 = inner;
                        __result = true;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                __0 = CellRect.Empty;
                __result = false;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9196", e);
                // fail-safe：任何异常都交还原生执行（原版会看到同一批实参，行为等价）。
                guardedFallbacks++;
                return true;
            }
        }

        // ------------------------------------------------------------------
        // IL 结构核验：用运行时权威 OpCodes 表（反射 System.Reflection.Emit.OpCodes）定操作数宽度，
        
        
        // ------------------------------------------------------------------
        private static Dictionary<int, OpCode> opcodeTable;

        private static Dictionary<int, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<int, OpCode> t = new Dictionary<int, OpCode>(256);
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                
                t[op.Value & 0xFFFF] = op;
            }
            OpCode probe;
            if (!t.TryGetValue(0x00, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0x28, out probe) || probe.OperandType != OperandType.InlineMethod) return null;
            if (!t.TryGetValue(0x2A, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0xFE01, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            opcodeTable = t;
            return t;
        }

        private static int OperandSize(int key, OperandType ot)
        {
            // 浮点常量的操作数宽度按 CIL 约定（ECMA-335 III.4.8）定死，不依赖枚举命名：
            
            if (key == 0x22) return 4;
            if (key == 0x23) return 8;
            if (key == 0x45) return 8;
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return -2;
            }
        }

        private static bool TryDecode(byte[] il, Module module, out Dictionary<string, int> counts,
                                      out List<MethodBase> ldftnTargets, out string err)
        {
            counts = new Dictionary<string, int>(StringComparer.Ordinal);
            ldftnTargets = new List<MethodBase>();
            err = null;
            Dictionary<int, OpCode> table = OpcodeTable();
            if (table == null) { err = "权威操作码表不可用或未通过自证"; return false; }
            int i = 0;
            while (i < il.Length)
            {
                int key;
                byte b = il[i];
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "指令流在 0xFE 前缀处截断"; return false; }
                    key = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else
                {
                    key = b;
                    i += 1;
                }
                OpCode op;
                if (!table.TryGetValue(key, out op)) { err = "未知操作码 0x" + key.ToString("X"); return false; }
                int nb = OperandSize(key, op.OperandType);
                if (nb == -2) { err = "未知操作数类型 " + op.OperandType; return false; }
                if (nb == -1)
                {
                    if (i + 4 > il.Length) { err = "switch 操作数截断"; return false; }
                    int n = BitConverter.ToInt32(il, i);
                    if (n < 0 || n > 65536) { err = "switch 分支数异常 " + n; return false; }
                    nb = 4 + 4 * n;
                }
                if (i + nb > il.Length) { err = "操作数越界（偏移 " + i + "）"; return false; }
                if (key == 0x28 || key == 0x6F || key == 0x73)
                {
                    int token = BitConverter.ToInt32(il, i);
                    string k;
                    try
                    {
                        MethodBase mb = module.ResolveMethod(token);
                        k = (mb == null || mb.DeclaringType == null) ? "UNRESOLVED" : mb.DeclaringType.Name + "::" + mb.Name;
                    }
                    catch (Exception e) {
                        Probe.ReportException(Slot, "G9196", e);
                        k = "UNRESOLVED";
                    }
                    int c;
                    counts.TryGetValue(k, out c);
                    counts[k] = c + 1;
                }
                else if (key == 0xFE06)
                {
                    
                    int token = BitConverter.ToInt32(il, i);
                    try
                    {
                        MethodBase mb = module.ResolveMethod(token);
                        if (mb != null) ldftnTargets.Add(mb);
                    }
                    catch (Exception e) {
                        Probe.ReportException(Slot, "G9196", e);
                        // 解析失败留给调用点的计数判据报错，不在这里吞掉结论。
                    }
                }
                i += nb;
            }
            
            if (i != il.Length) { err = "解码消耗 " + i + " 字节 != 方法体 " + il.Length + " 字节"; return false; }
            return true;
        }

        private static string Expect(Dictionary<string, int> counts, string key, int want)
        {
            int got;
            if (!counts.TryGetValue(key, out got)) got = 0;
            if (got != want) return "G9196 IL 锚点失败：" + key + " 调用数=" + got + "，要求 " + want;
            return null;
        }

        public static void Clear() { hits = 0; guardedFallbacks = 0; }

        public static string Report()
        {
            return "G9196 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
