using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 注意：**本模块的定位来自一个实测结论：原断言与 1.7 IL 不符** —— 先读这段。
    //
    
    //
    //   断言①「两遍全字典遍历均以 foreach 遍历 Dictionary 产生装箱枚举器分配」
    //        => IL 实证不成立。1.7 编译器生成的是值类型枚举器：
    //          DrawActiveTips 的局部变量类型是
    //            Dictionary<int,ActiveTip>+ValueCollection+Enumerator（值类型）
    
    //          CleanActiveTooltips 的局部是 Dictionary<int,ActiveTip>+Enumerator（值类型）。
    //          => 栈上枚举器，零装箱。这是原断言对 IL 的误读，但按
    //            「清单瑕疵不等于缺陷不存在」的原则，本模块不据此判为无缺陷。
    //
    //   断言②「drawingTips.Any() LINQ 调用」
    //        => IL 实证不成立。GenCollection::Any[T](List[T]) 只有 5 条指令：
    
    //            => 它就是 Count > 0，不是 LINQ 迭代，无枚举器、无枚举成本。
    //
    //   断言③「多 tip 时每帧 SortStable 排序」
    //        => 成立（DrawActiveTips 每帧在 drawingTips 非空时确实 call SortStable）。
    //
    //   断言④「逐 tip 独立 ImmediateWindow / 每 tip 独立测量+独立窗口」
    //        => 成立，但那是逐 tip 绘制本体，省掉等于 tooltip 不显示（行为差异面致命）。
    //
    // => 本模块只处理断言③的一部分：SortStable 在「列表已按同一比较器排好序」时是纯浪费。
    // => 不处理：逐 tip 绘制（④）、双遍历本体（①的遍历事实仍在）。
    //
    
    //   原前缀按 Comparison<ActiveTip> 强转读取该字段的静态值（原第 142 行的写法，问题就在此处）；
    //   宿主字段实测（对 Verse.TooltipHandler 的成员
    //   compareTooltipsByPriorityCached 回显）：
    
    //   Func<ActiveTip,ActiveTip,int> 与 Comparison<ActiveTip> 是两个不同委托类型，
    
    //   且原命中分支也只记账不跳体 => 静默空转的假通过。
    
    //   但原体入口先 drawingTips.Clear() 并按 activeTips.Values 字典序重建列表，
    //   之后才在 Any 守卫内 sort，绘制后再 Clear。入口处的列表与真正被排序的列表
    //   不是同一内容 => 入口扫描就算修对委托类型也证明不了排序点状态。
    //   => 本修复删除前缀，改 Transpiler 在 SortStable 调用点本身做门控。
    //
    // ── 等价性证明（已核对 1.7 Assembly-CSharp.dll） ──────────────────
    
    
    //      TipSignal.priority 的类型 TooltipPriority 底层为 byte（Default/Pawn/Ideo，已核枚举定义），
    //      否定值域 -255..0，无溢出；结果只取决于每元素整型键 k = -(int)priority，
    //      是传递的全预序；函数无分配、无写入、不调用用户代码（仅 int.CompareTo），不可重入。
    //   2) Verse.GenCollection.SortStable[T](IList[T], Func[T,T,int]) 本体（已核）：
    
    
    
    
    //      回填逐位不变。故「已序时跳过该次 SortStable」与真排序逐位等价。
    //   3) 被跳过副作用审计：共享临时表 SortStableTempList[T].working 成功路径 finally 复位为 false，
    //      跳过后调用前后同为 false，下次真排序入口先 Clear 临时表；原表 Clear+回填会递增
    //      List 版本戳，但排序点无存活枚举器（activeTips.Values 的 foreach 已结束，
    //      其后 CalculateInitialTipPosition 与绘制循环均为新建索引访问），容量不变；
    //      比较器调用次数减少不改变任何状态（纯整型读取）。
    //      门控扫描若抛异常（元素为 null 等）：记 faults 后原样调用 SortStable 复现原行为，
    //      此时原表与原体一致地未被回填（SortStable 在临时表排序成功前不 Clear 原表）。
    //   4) 委托身份运行时复核：门控收到的就是宿主该次调用压栈的委托实例；
    //      仅当 Target 为 null 且 Method 与宿主 CompareTooltipsByPriority 同模块同 token 时才允许短路，
    //      字段被反射换绑或换成其他 lambda 即回落真排序。Validate 另锚定该字段类型与值、枚举底层类型。
    //      前提：宿主 CompareTooltipsByPriority 本体未被其他改装替换（全工程同前提，Validate 锚其签名）。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    //   Transpiler 只把唯一的 SortStable<ActiveTip> call 的操作数换成同签名门控 helper
    //   SortStableGated(IList<ActiveTip>, Func<ActiveTip,ActiveTip,int>)，
    //   指令数（76 不变）、栈形状、标签与异常块全不变，
    //   与同靶共存模块的 IL 指纹读数互不影响。先把入参指令逐条克隆快照，
    //   锚点不唯一 / 栈形状不符 / 任何异常 => 返回未改快照并 Block 自己，禁止就地改写入参。
    //
    // 路径判定（看路径不看方法名）：成本只发生在「drawingTips 非空 且 已排好序」这条路径。
    
    // 逐路径覆盖：见下方逐条说明（本条明确是部分覆盖）。
    // 安全阀：锚点不符 => Validate 返回非 null、或 Transpiler 返回未改快照并 Block 自己。
    // 生效性：本机制不含时间窗/节奏门/计数门 => 恒生效（State.Active 与主线程门除外，与原前缀一致）。
    [LeanModule("G2310", "TooltipHandler.DrawActiveTips 每帧 SortStable 幂等短路", 2, HostGen.V17), HarmonyPatch]
    public static class G2310
    {
        public static ModuleState State;
        public const string ContractId = "G2310.TooltipHandler.DrawActiveTips.sortstable-skip.v1";
        public const string ContractDescription =
            "改什么：TooltipHandler.DrawActiveTips 每帧在 drawingTips 非空时调用 GenCollection.SortStable<ActiveTip> 排序。本模块的转译器只把该唯一 SortStable 调用点的操作数换成同签名门控 helper SortStableGated：调用前做相邻对扫描，列表已按宿主比较器 CompareTooltipsByPriority 排好序时跳过该次排序，未排好序仍真排序。稳定排序对已序输入幂等，故跳过与真排序逐位等价。" +
            "好处：列表已排好序时省去一次 SortStable 的临时 Pair 表建立、排序与 Clear 回填；未排好序时行为与原版完全相同，仅多一次线性邻对扫描。" +
            "代价：每次排序调用多一次 O(n) 相邻对比较与比较器身份复核；跳过排序时 List 版本戳不递增（排序点已无存活枚举器，见文件头证明）；比较器键仅为 -(int)priority（byte 底层，无溢出）。计数小于等于 1 或比较器非宿主本体时不扫描、直接真排序。" +
            "安全网：锚点不符时 Validate 返回失败原因，或转译器返回未改动的指令快照并 Block 本模块；门控扫描抛异常时记账后原样回落真 SortStable；委托被反射换绑或换成其他 lambda 即回落真排序；SortStable 本身的异常原样上抛、不重试。";

        /// 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2310.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long shortCircuits, fellThrough, faults, fallbacks;
        // ★ 性能探针：Slot=模块清单行号（288）；打点在补丁决策方法自身内（Entered=入口 / Fallback=guard 放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 287;
        private static string targetsFault;
        public static MethodBase Target;

        // 宿主比较器本体（CompareTooltipsByPriority），惰性解析并缓存；解析失败时短路关闭（回落真排序）。
        private static MethodInfo hostCompareMethod;

        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                MethodInfo hit = AccessTools.Method(typeof(TooltipHandler), "DrawActiveTips", new Type[0]);
                if (hit == null)
                { targetsFault = "Verse.TooltipHandler 上没有 DrawActiveTips()"; return new MethodBase[0]; }
                Target = hit;
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 门控排序（替换 SortStable 调用，签名逐字同形） ──────────────────────
        // 只有「已按宿主比较器排好序」才跳过；其余一切路径原样调用 GenCollection.SortStable。
        // 扫描中的任何异常只记 faults 并回落真排序复现原行为，SortStable 自身的异常不经此地重试、原样上抛。
        public static void SortStableGated(IList<ActiveTip> list, Func<ActiveTip, ActiveTip, int> comparator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active || !Gate.MainThread)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                GenCollection.SortStable<ActiveTip>(list, comparator);
                return;
            }

            bool sorted = false;
            bool scanFaulted = false;
            try
            {
                if (list != null && comparator != null && list.Count > 1 && IsHostComparator(comparator))
                {
                    sorted = true;
                    int n = list.Count;
                    for (int i = 1; i < n; i++)
                    {
                        if (comparator(list[i - 1], list[i]) > 0)
                        {
                            fellThrough++;
                            sorted = false;
                            break;
                        }
                    }
                }
            }
            catch (Exception)
            {
                faults++;
                scanFaulted = true;
                sorted = false;
            }

            if (sorted) { if (meter) ModuleProbe.Hit(Slot); shortCircuits++; return; }
            if (!scanFaulted) { if (meter) ModuleProbe.Miss(Slot); }
            GenCollection.SortStable<ActiveTip>(list, comparator);
        }

        
        private static bool IsHostComparator(Func<ActiveTip, ActiveTip, int> cmp)
        {
            if (cmp == null) return false;
            try
            {
                if (hostCompareMethod == null)
                {
                    hostCompareMethod = AccessTools.Method(typeof(TooltipHandler), "CompareTooltipsByPriority",
                        new Type[] { typeof(ActiveTip), typeof(ActiveTip) });
                }
                if (hostCompareMethod == null) return false;
                return cmp.Target == null && SameMethod(cmp.Method, hostCompareMethod);
            }
            catch (Exception) { return false; }
        }

        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            return a.Module == b.Module && a.MetadataToken == b.MetadataToken;
        }

        // ── 转译：只换 SortStable 调用点的操作数（先克隆快照，锚点唯一+栈形状核对后才改）──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body;
            try
            {
                body = CopyInstructions(instructions);
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G2310 转译快照异常/" + Gate.Desc(e));
                return instructions;
            }
            if (body == null)
            {
                fallbacks++;
                return instructions;
            }
            if (State != null && State.Blocked) return body;
            try
            {
                MethodInfo gated = AccessTools.Method(typeof(G2310), "SortStableGated",
                    new Type[] { typeof(IList<ActiveTip>), typeof(Func<ActiveTip, ActiveTip, int>) });
                if (gated == null)
                {
                    fallbacks++;
                    Gate.Block(State, "G2310 SortStableGated 解析失败");
                    return body;
                }

                // 先数后改：SortStable 调用点必须恰好 1 处，绝不改一半。
                int at = -1, n = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (IsSortStableCall(body[i])) { n++; at = i; }
                }
                if (n != 1 || at < 2)
                {
                    fallbacks++;
                    Gate.Block(State, "G2310 SortStable 调用点=" + n);
                    return body;
                }

                
                if (!IsFieldLoad(body[at - 2], "drawingTips", typeof(List<ActiveTip>))
                    || !IsFieldLoad(body[at - 1], "compareTooltipsByPriorityCached", typeof(Func<ActiveTip, ActiveTip, int>)))
                {
                    fallbacks++;
                    Gate.Block(State, "G2310 SortStable 调用点栈形状不符");
                    return body;
                }

                body[at] = CloneCall(body[at], gated);
                return body;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G2310 转译异常/" + Gate.Desc(e));
                return body;
            }
        }

        // 逐条克隆：新指令对象 + 标签/异常块引用搬移，入参指令对象不被就地改写。
        private static List<CodeInstruction> CopyInstructions(IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) return null;
            List<CodeInstruction> list = new List<CodeInstruction>();
            foreach (CodeInstruction c in instructions)
            {
                CodeInstruction copy = new CodeInstruction(c.opcode, c.operand);
                copy.labels.AddRange(c.labels);
                copy.blocks.AddRange(c.blocks);
                list.Add(copy);
            }
            return list;
        }

        private static CodeInstruction CloneCall(CodeInstruction src, MethodInfo replacement)
        {
            CodeInstruction dst = new CodeInstruction(OpCodes.Call, replacement);
            dst.labels.AddRange(src.labels);
            dst.blocks.AddRange(src.blocks);
            return dst;
        }

        private static bool IsSortStableCall(CodeInstruction c)
        {
            if (c == null || c.opcode != OpCodes.Call) return false;
            MethodBase mb = c.operand as MethodBase;
            if (mb == null || mb.Name != "SortStable" || mb.DeclaringType == null) return false;
            if (mb.DeclaringType.Name != "GenCollection" || !mb.IsGenericMethod) return false;
            Type[] args = mb.GetGenericArguments();
            return args.Length == 1 && args[0] == typeof(ActiveTip);
        }

        private static bool IsFieldLoad(CodeInstruction c, string name, Type fieldType)
        {
            if (c == null || c.opcode != OpCodes.Ldsfld) return false;
            FieldInfo fi = c.operand as FieldInfo;
            if (fi == null || fi.Name != name || !fi.IsStatic) return false;
            if (fi.DeclaringType == null || fi.DeclaringType.Name != "TooltipHandler") return false;
            return fi.FieldType == fieldType;
        }

        public static string Report()
        {
            return "G2310 已序跳过排序=" + shortCircuits + "｜逆序真排序=" + fellThrough + "｜故障=" + faults + "｜转译回退=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2310要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2310宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            MethodInfo draw = AccessTools.Method(typeof(TooltipHandler), "DrawActiveTips", new Type[0]);
            if (draw == null) return "G2310锚点①失败：DrawActiveTips() 缺失";
            if (!draw.IsStatic) return "G2310锚点①失败：DrawActiveTips 不再是 static";
            if (draw.ReturnType != typeof(void))
                return "G2310锚点①失败：返回值是 " + draw.ReturnType.Name + "，要求 Void";

            // 锚点②：drawingTips 字段必须存在、是静态字段且类型为 List<ActiveTip>。
            FieldInfo tips = AccessTools.Field(typeof(TooltipHandler), "drawingTips");
            if (tips == null) return "G2310锚点②失败：TooltipHandler.drawingTips 字段缺失";
            if (!tips.IsStatic) return "G2310锚点②失败：drawingTips 不是静态字段";
            if (tips.FieldType != typeof(List<ActiveTip>))
                return "G2310锚点②失败：drawingTips 类型是 " + tips.FieldType.Name + "，要求 List<ActiveTip>";

            // 锚点③：比较器必须是**静态 Func<ActiveTip,ActiveTip,int> 字段**，且值就是宿主比较器本体。
            //   修复要点：只查存在与 IsStatic、不查 FieldType，是原先假通过的成因之一——
            //   字段真实类型 Func<,> 与按 Comparison<> 取值时 as 恒为 null，扫描段永不可达还照常放行。
            //   故此处类型不符即 BLOCK，并要求值委托本体与 CompareTooltipsByPriority 同源。
            FieldInfo cmp = AccessTools.Field(typeof(TooltipHandler), "compareTooltipsByPriorityCached");
            if (cmp == null) return "G2310锚点③失败：compareTooltipsByPriorityCached 缺失（幂等前提①失效）";
            if (!cmp.IsStatic) return "G2310锚点③失败：比较器不是静态字段（幂等前提①失效）";
            if (cmp.FieldType != typeof(Func<ActiveTip, ActiveTip, int>))
                return "G2310锚点③失败：compareTooltipsByPriorityCached 类型是 " + cmp.FieldType.FullName
                     + "，要求 Func<ActiveTip,ActiveTip,int>（Func 与 Comparison 是不同委托类型，类型不符即假通过）";
            MethodInfo hostCmp = AccessTools.Method(typeof(TooltipHandler), "CompareTooltipsByPriority",
                new Type[] { typeof(ActiveTip), typeof(ActiveTip) });
            if (hostCmp == null || !hostCmp.IsStatic || hostCmp.ReturnType != typeof(int))
                return "G2310锚点③失败：CompareTooltipsByPriority(ActiveTip,ActiveTip) 解析或签名不符（幂等前提①失效）";
            hostCompareMethod = hostCmp;
            Func<ActiveTip, ActiveTip, int> cmpValue = cmp.GetValue(null) as Func<ActiveTip, ActiveTip, int>;
            if (cmpValue == null) return "G2310锚点③失败：compareTooltipsByPriorityCached 值为 null";
            if (cmpValue.Target != null || !SameMethod(cmpValue.Method, hostCmp))
                return "G2310锚点③失败：比较器值不是宿主 CompareTooltipsByPriority 本体（等价性证明前提失效）";
            if (typeof(TooltipPriority).GetEnumUnderlyingType() != typeof(byte))
                return "G2310锚点③失败：TooltipPriority 底层类型是 " + typeof(TooltipPriority).GetEnumUnderlyingType().Name
                     + "，要求 Byte（比较器键无溢出证明失效）";

            // 锚点④：指令数与调用次数必须与 1.7 实测基线逐字对上（自带反例对照）。
            
            int n = CountInstructions(draw);
            if (n != 76) return "G2310锚点④失败：DrawActiveTips 指令数=" + n + "，要求 76";
            int nSort = CountCall(draw, "SortStable");
            if (nSort != 1) return "G2310锚点④失败：SortStable 次数=" + nSort + "，要求 1";
            int nAny = CountCall(draw, "Any");
            if (nAny != 1) return "G2310锚点④失败：Any 次数=" + nAny + "，要求 1";
            int nGI = CountCall(draw, "get_Item");
            if (nGI != 1) return "G2310锚点④失败：get_Item 次数=" + nGI + "，要求 1";

            // 锚点④补强：唯一 SortStable 调用点的操作数签名必须逐字对上门控替换的前提：
            //   GenCollection.SortStable<ActiveTip>(IList<ActiveTip>, Func<ActiveTip,ActiveTip,int>)。
            List<CodeInstruction> drawIns = Insns(draw);
            if (drawIns != null)
            {
                int nDetail = 0;
                bool detailOk = true;
                foreach (CodeInstruction ci in drawIns)
                {
                    if (!IsSortStableCall(ci)) continue;
                    nDetail++;
                    MethodBase mb = ci.operand as MethodBase;
                    ParameterInfo[] ps = mb == null ? null : mb.GetParameters();
                    if (mb == null || mb.DeclaringType != typeof(GenCollection)
                        || ps == null || ps.Length != 2
                        || ps[0].ParameterType != typeof(IList<ActiveTip>)
                        || ps[1].ParameterType != typeof(Func<ActiveTip, ActiveTip, int>))
                    {
                        detailOk = false;
                    }
                }
                if (nDetail != 1 || !detailOk)
                    return "G2310锚点④失败：SortStable 调用点签名不符（次数=" + nDetail + "，须为 GenCollection.SortStable<ActiveTip>(IList<ActiveTip>, Func<ActiveTip,ActiveTip,int>)）";
            }

            // 锚点⑤：证伪断言②：Any(List) 必须只有 5 条指令且无枚举器。
            //   这条判据把「原断言说它是 LINQ」钉成「它在 1.7 上不是 LINQ」——
            //   若哪天 Any 真的变成 LINQ 迭代，本模块的「无可消对象」结论就失效，必须重判。
            
            //     => 解析不到（Any 是泛型定义 Any[T]，参数是 List[T] 不是 List<ActiveTip>）
            //     => Validate FAIL、模块 WILL-NOT-INSTALL。由第⑤道验证真抓出，已改成 MakeGenericMethod。
            MethodInfo anyDef = null;
            foreach (MethodInfo cand in typeof(GenCollection).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (cand.Name != "Any" || !cand.IsGenericMethodDefinition) continue;
                ParameterInfo[] ps = cand.GetParameters();
                if (ps.Length != 1) continue;
                if (!ps[0].ParameterType.IsGenericType) continue;
                if (ps[0].ParameterType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                anyDef = cand; break;
            }
            if (anyDef == null) return "G2310锚点⑤失败：GenCollection 里找不到 Any[T](List[T]) 泛型定义";
            MethodInfo anyList;
            try { anyList = anyDef.MakeGenericMethod(typeof(ActiveTip)); }
            catch (Exception) { return "G2310锚点⑤失败：Any[T](List[T]).MakeGenericMethod(ActiveTip) 抛异常"; }
            if (anyList == null) return "G2310锚点⑤失败：Any[ActiveTip](List<ActiveTip>) 构造失败";
            int nAny2 = CountInstructions(anyList);
            if (nAny2 != 5) return "G2310锚点⑤失败：GenCollection.Any(List) 指令数=" + nAny2
                 + "，要求 5（1.7 上它就是 Count>0，不是 LINQ 迭代）";
            int nEnum = CountCall(anyList, "GetEnumerator");
            if (nEnum != 0) return "G2310锚点⑤失败：Any(List) 里出现 GetEnumerator=" + nEnum
                 + " 次 —— 若已改成 LINQ 迭代，「断言②不成立」的结论失效，须重判";

            return null;
        }

        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = FindType("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                System.Reflection.Emit.DynamicMethod dm =
                    new System.Reflection.Emit.DynamicMethod("s216_3_il10", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int CountInstructions(MethodBase m)
        {
            var l = Insns(m);
            return l == null ? -1 : l.Count;
        }

        private static int CountCall(MethodBase m, string name)
        {
            var l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (var ci in l)
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    && ci.operand is MethodBase mb && mb.Name == name) n++;
            return n;
        }

        private static Type FindType(string fullName)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
