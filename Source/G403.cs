using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本（**该记录三项成本里的一项**）：
    //   FloatMenuMakerMap.GetProviderOptions 对**每个 provider** 都执行一次
    //   `context.ValidSelectedPawns.Any()`，经 System.Linq.Enumerable::Any(IEnumerable<Pawn>)
    
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B）──
    
    
    
    
    
    
    
    
    
    
    
    //
    // ── ⚠ 一处**不能**照抄旧记录的地方（实测，与直觉相反）──────────────────────
    //  旧记录建议的「换成 Verse.GenCollection.Any」在 1.7 **接不上**：
    //    FloatMenuContext.ValidSelectedPawns 的实返类型实测是
    //      **System.Collections.Generic.IEnumerable`1<Verse.Pawn>**（不是 List<Pawn>）；
    //    而 Verse.GenCollection.Any 的全部重载只收 List<T> / HashSet<T> / Stack<T> /
    //      List<T>+Predicate，**没有任何 IEnumerable<T> 重载**
    //      （1.7 IL 实测 List<T> 版本体就是 `get_Count > 0`，5 条指令，本身零分配）。
    //  ⇒ 栈上是一个 IEnumerable<Pawn>，直接 Redirect 到 GenCollection.Any 会类型不匹配。
    //    本模块改用**自带的等价判据** AnyNonEmpty：先 `as ICollection<Pawn>` 走 Count
    //    （List<T> 实现 ICollection ⇒ 零分配、零枚举器），否则退回一次 MoveNext。
    //    语义与 Enumerable.Any<T>(IEnumerable<T>) **逐字等价**
    //    （.NET 自己的 Any 内部也是「ICollection 看 Count，否则 MoveNext 一次即返回」）。
    //
    // R1（看路径不看方法名）：本例针对 FloatMenuMakerMap.GetOptions / GetProviderOptions。
    //   本模块只动 GetProviderOptions 内那**唯一一处** LINQ Any 调用点。
    //
    // R2（逐路径核对）：⚠ **本例是部分覆盖，记录终态仍按部分覆盖处理、尚未全部完成**。三项成本：
    
    //     ① LINQ Any 枚举器装箱   —— **本模块消除**
    //     ② provider.GetOptions 返回全新 List —— **未消除**：该 List 由各 provider 自行 new，
    //        在 RimWorld.FloatMenuOptionProvider 的子类里，mod 侧无法在不逐个改 provider
    //        的前提下消除；
    //     ③ GetOptionsFor 每选项携带捕获 context/thing 的 Action 闭包 —— **未消除**：
    //        闭包由各 provider 的实现 new，同样在子类里。
    //   ⇒ 缺 ②③ ⇒ 部分覆盖 ⇒ 条目仍按部分覆盖处理、尚未全部完成。
    //
    // R3（安全阀）：见 ContractDescription「安全阀」段，逐条列出。
    //
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**。判据是
    
    //     二指令锚点」。触发频率 = 右键次数 × provider 数（旧记录自述为「每次右键一次性爆发
    //     而非每帧，Gen0 可吸收」）⇒ 本模块**不改变触发频率**，只在命中时省掉一次装箱。
    //   与任何 tick 常量完全解耦，不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
    [LeanModule("G403", "右键浮菜单 LINQ Any 枚举器装箱消除", 2, HostGen.V17), HarmonyPatch]
    public static class G403
    {
        public static ModuleState State;
        public const string ContractId = "G403.D13.1.floatmenu-linq-any-boxing.v1";

        public const string ContractDescription =
            "本模块消除该记录三项成本中的**一项**\n" +
            "RimWorld.FloatMenuMakerMap.GetProviderOptions 对每个 provider 执行\n" +
            "  context.ValidSelectedPawns.Any，经 Enumerable::Any(IEnumerable<Pawn>) 装箱枚举器。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  GetProviderOptions rva=0x455ACC codeSize=615 / 207 条指令\n" +
            "    IL callvirt FloatMenuContext::get_ValidSelectedPawns\n" +
            "    IL call     System.Linq.Enumerable::Any(IEnumerable`1<!!0>)  ← 补丁点\n" +
            "    IL brtrue.s -> IL / IL leave -> IL\n" +
            "  方法内 Enumerable::Any 命中数 = 1（锚点唯一）。\n" +
            "⚠ 不能换成 Verse.GenCollection.Any（实测）：ValidSelectedPawns 实返类型是\n" +
            "  **IEnumerable<Pawn>**（不是 List<Pawn>），而 GenCollection.Any 的全部重载只收\n" +
            "  List<T>/HashSet<T>/Stack<T>/List<T>+Predicate，无 IEnumerable<T> 重载 ⇒ 类型接不上。\n" +
            "  （其 List<T> 版本体实测就是 get_Count>0，5 条指令，本身零分配。）\n" +
            "改什么：同宽 call(5) -> call(5) 替换，栈形逐槽相同（压 1 引用 / 弹 1 / 推 1 bool）。\n" +
            "  原：call Enumerable::Any(IEnumerable<Pawn>)\n" +
            "  新：call G403.AnyNonEmpty(IEnumerable<Pawn>)\n" +
            "  ⇒ 所有分支偏移与异常子句原样保留，不需要改块结构。\n" +
            "  AnyNonEmpty 先 `as ICollection<Pawn>` 走 Count（List<T> 实现 ICollection，\n" +
            "  零分配零枚举器），否则退回一次 MoveNext；语义与 Enumerable.Any **逐字等价**\n" +
            "  （.NET 的 Any 内部同样是「ICollection 看 Count，否则 MoveNext 一次即返回」）。\n" +
            "安全阀\n" +
            "  1. 锚点（callvirt get_ValidSelectedPawns + call Enumerable::Any<Pawn>）命中数 ≠1\n" +
            "     ⇒ Block 自己并**原样返回方法体**；\n" +
            "  2. 门未开（Gate.CanUse 假）⇒ 原样返回方法体，不做任何改写；\n" +
            "  3. 泛型方法解析**显式走 MakeGenericMethod**（Enumerable.Any<Pawn> 是泛型方法，\n" +
            "     直接按名取会拿到开放泛型定义而使 Transpiler 指向空气 ⇒ 模块永不安装）；\n" +
            "     Validate 断言解析结果非 null 且替换目标存在，任一为假即 Block；\n" +
            "  4. 替换目标 AnyNonEmpty 内任何异常都计数 + Gate.Block 后**原样向上抛**（修复\n" +
            "     原吞异常退化为 false 把枚举异常伪装成空集合，与原 Enumerable.Any 的抛异常语义不同）；\n" +
            "  4b. Transpiler 全程在 IL.Copy 副本上改写，异常时返回改写前的 pristine 副本并计数（修复：早先可能交回半改写流）；\n" +
            "  5. 本模块**不消除**另两项成本（provider 侧 new List、每选项 Action 闭包），\n" +
            "     故按条目规则仍记为部分覆盖、尚未全部完成，不记「已修复」。";

        private static int anchored, saved, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针打点：Slot=manifest行号(100)；打点见Transpiler运行时替身AnyNonEmpty：Entered=替身入口 / Hit=ICollection快路径(零分配) / Miss=源空返false与非集合走枚举器；替身内无Gate守卫(门只在Transpiler安装期判Blocked)⇒fallback不适用；枚举异常上抛(catch)不计。
        private const int Slot = 99;

        private static MethodBase MValid, MLinqAny, MGuard;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase t = AccessTools.Method(typeof(FloatMenuMakerMap), "GetProviderOptions",
                new Type[] { typeof(FloatMenuContext), typeof(List<FloatMenuOption>) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        /// <summary>AnyNonEmpty(IEnumerable&lt;Pawn&gt;) → bool。语义等价于 Enumerable.Any。</summary>
        public static bool AnyNonEmpty(IEnumerable<Pawn> src)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (src == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                ICollection<Pawn> col = src as ICollection<Pawn>;
                if (col != null) { if (meter) ModuleProbe.Hit(Slot); return col.Count > 0; }      // List<T> 命中此支：零分配
                if (meter) ModuleProbe.Miss(Slot);
                using (IEnumerator<Pawn> e = src.GetEnumerator()) return e.MoveNext();
            }
            catch (Exception ex)
            {
                // 修复：原 catch 吞异常 return false，把枚举异常伪装成集合为空
                // （当前 provider 被跳过），与原 Enumerable.Any 抛异常语义不同。
                
                faults++;
                try { Gate.Block(State, "G403.AnyNonEmpty/" + Gate.Desc(ex)); } catch { }
                throw;
            }
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        private const int ExpectedInstr = 207;

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G403要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G403宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(FloatMenuMakerMap), "GetProviderOptions",
                new Type[] { typeof(FloatMenuContext), typeof(List<FloatMenuOption>) });
            if (self == null)
                return "G403原RimWorld.FloatMenuMakerMap.GetProviderOptions(FloatMenuContext,List<FloatMenuOption>)缺失（补丁目标不存在）";

            MethodBase valid = AccessTools.Method(typeof(FloatMenuContext), "get_ValidSelectedPawns", new Type[0]);
            if (valid == null) return "G403锚点前半段 FloatMenuContext.get_ValidSelectedPawns 缺失";

            // ⚠ 泛型方法：必须显式 MakeGenericMethod（提醒 4：按名取会拿到开放泛型定义）
            MLinqAny = ResolveEnumerableAny();
            if (MLinqAny == null)
                return "G403泛型目标 System.Linq.Enumerable::Any<Pawn> 解析失败（开放泛型不得直接引用）";

            MGuard = AccessTools.Method(typeof(G403), "AnyNonEmpty", new Type[] { typeof(IEnumerable<Pawn>) });
            if (MGuard == null)
                return "G403转写目标 G403.AnyNonEmpty(IEnumerable<Pawn>) 缺失（Transpiler 指向空气）";

            // ★栈形自检：替换目标必须 1 参 1 返回值，与被替换的 call 同宽同形
            MethodInfo gi = MGuard as MethodInfo;
            if (gi == null || gi.ReturnType != typeof(bool) || gi.GetParameters().Length != 1)
                return "G403转写目标栈形不符（AnyNonEmpty 需 (IEnumerable<Pawn>) -> bool）";

            // ★记录（并锁住）实返类型：ValidSelectedPawns 是 IEnumerable<Pawn> 而非 List<Pawn>，
            //   这正是不能改用 GenCollection.Any 的原因；若 1.7 将来改成 List<Pawn>，
            //   本模块的 AnyNonEmpty 仍然等价且仍然零分配，故此处只记录不断言为死条件。
            MValid = valid;

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G403原GetProviderOptions IL 解码失败：" + why;

            if (body.Count != ExpectedInstr)
                return "G403原GetProviderOptions 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 207；不符说明方法体已变，须重新取证）";

            
            int pat = CountPattern(body, valid, MLinqAny);
            if (pat != 1)
                return "G403原GetProviderOptions 内「callvirt get_ValidSelectedPawns + call Enumerable::Any」" +
                       "序列命中数=" + pat + "，要求1（补丁锚点）";

            // ★负对照：确认解析到的确实是 GetProviderOptions 本体，而不是同名的别处成员
            //   （AccessTools.Method 按 (类型, 名, 形参) 三元组解析，理论上不会串，但这是补丁目标，
            //   必须钉死）。⚠ 这里**故意不再写第二个 AccessTools.Method(typeof(FloatMenuMakerMap), "GetOptions")**：
            //   初版用它做负对照，结果被目标冲突扫描误当成「补丁目标 GetOptions」记成
            //   一条真命中（假阳性——那是 Validate 里的只读参照，不是补丁目标）。
            //   改成对已解析出的 self 断言方法名，既保留护栏又不污染冲突面。
            if (self.Name != "GetProviderOptions")
                return "G403目标解析异常：补丁目标方法名=" + self.Name + "，要求 GetProviderOptions";
            if (self.DeclaringType != typeof(FloatMenuMakerMap))
                return "G403目标解析异常：补丁目标宿主=" +
                       (self.DeclaringType == null ? "null" : self.DeclaringType.FullName) +
                       "，要求 RimWorld.FloatMenuMakerMap";

            return null;
        }

        private static MethodBase ResolveEnumerableAny()
        {
            MethodInfo def = null;
            foreach (MethodInfo m in typeof(System.Linq.Enumerable).GetMethods(
                         BindingFlags.Public | BindingFlags.Static))
            {
                if (m.Name != "Any" || !m.IsGenericMethodDefinition) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 1) continue;
                // ⚠ 实测坑（初版就栽在这）：Any<TSource>(IEnumerable<TSource>) 的形参类型是
                //   **构造后的** IEnumerable<TSource>，既不等于 typeof(IEnumerable<>)，
                //   其 FullName 还因为含泛型形参而为 null。必须比 GetGenericTypeDefinition()。
                Type pt = ps[0].ParameterType;
                if (!pt.IsGenericType) continue;
                if (pt.GetGenericTypeDefinition() != typeof(IEnumerable<>)) continue;
                def = m; break;
            }
            if (def == null) return null;
            return def.MakeGenericMethod(typeof(Pawn));
        }

        // ── Transpiler：唯一一处二指令锚点 → 同宽 call 替换 ────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 修复：先 IL.Copy 快照 pristine（逐指令拷贝，未改副本），只在 body 副本上改写；
            // 任何异常都返回 pristine 并计数，绝不就地改写入参、绝不返回半改写流。
            List<CodeInstruction> body = IL.Copy(instructions);
            List<CodeInstruction> pristine = IL.Copy(body);
            try
            {
                if (MLinqAny == null || MGuard == null || (State != null && State.Blocked)) return body;   // 运行时降级门

                int hitAt = -1, count = 0;
                for (int i = 0; i + 1 < body.Count; i++)
                {
                    if (!IL.Calls(body[i], MValid)) continue;
                    if (!(body[i + 1].opcode == OpCodes.Call && Equals(body[i + 1].operand, MLinqAny))) continue;
                    count++; hitAt = i + 1;
                }
                // 命中数必须恰为 1：≠1 ⇒ Block 自己 + 原样放行（安全降级，不改写）
                if (!IL.One(State, count)) return body;
                if (hitAt < 0) return body;

                anchored++; saved++;
                IL.Redirect(body[hitAt], MGuard as MethodInfo);   // call(5) -> call(5)，同宽
                State.Hits++;
                return body;
            }
            catch (Exception ex)
            {
                faults++;
                try { Gate.Block(State, "G403.Transpiler/" + Gate.Desc(ex)); } catch { }
                return pristine;
            }
        }

        public static void Clear() { anchored = saved = faults = 0; }

        public static string Report()
        {
            return "G403 锚点改写(安装期)=" + anchored + "｜省装箱计数(安装期)=" + saved + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Diagnostics()
        {
            return "G403 锚点改写=" + anchored + "｜省掉装箱枚举器=" + saved +
                "｜判据故障=" + faults + "｜GetProviderOptions 指令条数指纹=" + ExpectedInstr;
        }

        private static bool IsCallTo(G240.Ins c, MethodBase want)
        {
            return (c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt || c.opcode == OpCodes.Newobj)
                && c.operand is MethodBase mb && mb == want;
        }

        private static int CountPattern(List<G240.Ins> body, MethodBase valid, MethodBase any)
        {
            int n = 0;
            for (int i = 0; i + 1 < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Callvirt) continue;
                if (!IsCallTo(body[i], valid)) continue;
                if (body[i + 1].opcode != OpCodes.Call) continue;
                if (!IsCallTo(body[i + 1], any)) continue;
                n++;
            }
            return n;
        }

        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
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

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G403", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G403", e); }
            List<G240.Ins> list = new List<G240.Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G403", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G403", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G403", e); err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}
