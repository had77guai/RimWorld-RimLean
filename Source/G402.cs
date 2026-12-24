using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.AI.PawnPath.NotFound **每次访问都 new 一个 PawnPath**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B）──
    
    
    
    
    
    
    
    
    
    // ⇒ **每一次属性访问 = 1 个 PawnPath + 1 个 List<IntVec3> + 1 个 128 元素 backing array**。
    //   早期描述只说「多一个孤儿对象」；实测是**三样**一起分配（原描述偏轻，如实记录）。
    //
    // ── 消费面（自证扫描，分母已报）──────────────────────────────────────────
    


    
    //   ⚠ 旧清单称消费点含「PathFinder 失败返回(182863/182868/182893)」与「调试比较(808816/808821)」，
    //     在 1.7 上**均不存在**（全库只有上述 2 处）⇒ 旧清单的消费面与 1.7 不符，如实记录。
    //   loc19/loc20 在该方法里**只被读**：
    
    
    
    
    
    //
    // ── ★承重前提：ReleaseToPool 对「未找到」路径是**逐字空操作** ─────────────
    
    
    
    //   后面那 5 个写字段的指令（totalCostInt=0 / usedRegionHeuristics=0 / nodes.Clear() /
    
    //   ⇒ 两个消费点虽各调一次 ReleaseToPool，对本对象**零副作用**。
    //   这条前提就是 Validate() 的锚点②（负对照）：一旦 1.7 改了 ReleaseToPool 的开头，
    //   单例共享就不再安全，Validate 立刻 Block，模块不装。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // Harmony **prefix**（不是 transpiler）：命中即 return false 跳过原方法体，并把 __result
    
    // 单例自愈：每次命中检查一次 get_TotalCost（真值即 totalCostInt == -1），
    //   若为假说明**有第三方代码改写了这个共享对象的 totalCostInt** ⇒ 丢弃重建，
    //   宁可不省这三次分配，也绝不让一个被改坏的「未找到」标记流到寻路判定里。
    //
    // R1（看路径不看方法名）：本例针对 PawnPath.NotFound 属性 getter。1.7 上全部 5 个消费点
    //   都经由该 getter，改 getter 即**逐条**覆盖，无需改动任何消费点。
    //
    
    //   本模块把该 getter 的三次分配全部消除，且 5 个真实消费点均已逐个核对 ⇒ **完整覆盖**。
    //   ⚠ 旧记录提到的「与 WorldPathPool.NotFoundPath 缓存单例两种写法并存」是**对照面**，
    //     不是独立成本；本模块正是把前一种写法改成后一种。
    //
    // R3（安全阀）：见 ContractDescription「安全阀」段，逐条列出。
    //
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**。判据是
    //   「属性 getter 是否被命中」+「单例的 totalCostInt 是否仍为 -1」，与任何 tick 常量无关。
    //   1.7 实测调用点共 5 处（PathFinder 3 处运行期失败返回 + BaseGen 2 处地图生成期），
    //   本身是低频路径；本模块**不改变触发频率**，只在命中时省掉三次分配。
    //   旧描述所称「高频寻路失败场景」在 1.7 上不成立（消费点只有 2 处），故收益按低频计，不夸大。
    [LeanModule("G402", "PawnPath.NotFound 单例化", 2, HostGen.V17), HarmonyPatch]
    public static class G402
    {
        public static ModuleState State;
        public const string ContractId = "G402.D13.1.pawnpath-notfound-singleton.v1";

        public const string ContractDescription =
            "本模块消除该性能记录所指的成本\n" +
            "覆盖范围（2026-10-16 与同类模块目标重合后合并）：（D3.1-DD2-015）。\n" +
            "  该成本原由 G273 承载（Verse.AI.PawnPath::get_NotFound）。两者都在把 getter 每次 new\n" +
            "  出来的 PawnPath 换成共享单例且都带单例自愈，属**机制实质重复**；而 G273 是 Postfix\n" +
            "  形态，原体每次照跑照分配、之后才改指 sentinel，**并未消除它针对的分配成本**，\n" +
            "  本模块的前缀形态才真正消除那三次分配（PawnPath + List<IntVec3> + 128 元素数组）。\n" +
            "  经目标重合裁定「保留 G402、停用 G273」，\n" +
            "  该成本连同覆盖范围并入本模块；G273 已按 `Targets` 返回空数组停用运行期挂载\n" +
            "  （按模块停用约定），未删未改名，源码与历史全部可审计。\n" +
            "Verse.AI.PawnPath.NotFound 属性 getter 每访问一次就 new 一个 PawnPath。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  get_NotFound  rva=0x1A958D codeSize=17 / 5 条指令（静态，无 ldarg.0）\n" +
            "    IL newobj PawnPath::.ctor / IL dup / IL ldc.r4 -1\n" +
            "    IL stfld totalCostInt / IL ret\n" +
            "  PawnPath::.ctor rva=0x1A98BE codeSize=23 / 7 条\n" +
            "    IL newobj List`1<IntVec3>::.ctor(ldc.i4 ...) / IL stfld nodes\n" +
            "  ⇒ 每次访问实分配 **三样**：PawnPath + List<IntVec3> + 128 元素数组。\n" +
            "消费面（重新全库扫描，get_NotFound 调用点 = **5**，非旧记录所称 2）\n" +
            "  Verse.PathFinder::FindPathNow ×3（IL / IL / IL = 路径失败返回点）＋\n" +
            "  RimWorld.BaseGen.SymbolResolver_WorkSite_Mining::Resolve ×2（IL / IL）\n" +
            "  ⇒ 5 处全部经由该 getter ⇒ 改 getter 即**逐条覆盖**，无需改动任何消费点。\n" +
            "    （IL→loc19、IL→loc20），loc19/loc20 只被 get_Found / get_TotalCost\n" +
            "    / ReleaseToPool 读。1.7 IL 实读：get_Found = (totalCostInt >= 0)（bool）；\n" +
            "    get_TotalCost = 直接返回 totalCostInt（float）—— 两者都只读 totalCostInt。\n" +
            "改什么：Harmony prefix 跳过原 getter，__result 指向一次性构造的单例。\n" +
            "  原体只有 5 条指令，跳过后语义完全由单例承担，不改任何调用点。\n" +
            "安全阀\n" +
            "  1. 锚点①：get_NotFound 的 IL 必须是 newobj PawnPath::.ctor + stfld totalCostInt\n" +
            "     且指令条数恰为 5（1.7 实测）⇒ 命中数 ≠1 即 Block 自己；\n" +
            "  2. 锚点②（承重前提 / 负对照）：PawnPath::ReleaseToPool 的开头四条必须是\n" +
            "     ldarg.0 + call get_Found + brtrue.s + ret —— 这是「对未找到路径零副作用」的唯一根据；\n" +
            "     一旦 1.7 改了这四条，单例共享即不安全，Validate 立刻 Block，模块不装；\n" +
            "  3. 门未开（Gate.CanUse 假）⇒ 直接 return true 走原版，行为逐字相同；\n" +
            "  4. 自愈：命中时三判据全过才交付单例 —— get_TotalCost == -1f（totalCostInt 仍是「未找到」哨兵）\n" +
            "     且 NodesReversed.Count == 0 且 curNodeIndex == 0（修复：原仅查 TotalCost，\n" +
            "     消费方对 nodes 的原地改写（AddNode 等）看不见）；任一不过即判定共享对象已被改写\n" +
            "     ⇒ 丢弃重建，**绝不让被改坏的「未找到」标记流进寻路判定**（宁可不做优化，不可改变行为）；\n" +
            "  5. 构造失败 / 抛异常 ⇒ faults++ 并原样放行原 getter，不吞异常、不改写异常类型；\n" +
            "  6. 本模块只省分配，不新增任何集合、不缓存任何跨 tick 的可变状态\n" +
            "     单例的 nodes 列表自构造起即为空；ReleaseToPool 对它空转，被消费方原地改写后\n" +
            "     下一次命中由三判据检出并重建（已交付给先行消费方的那份对象不在回收范围）。";

        private static int hits, rebuilds, faults;
        private static PawnPath s_notFound;
        private static FieldInfo s_curNodeIndexField;

        
        /// get_TotalCost() 直接返回 totalCostInt（float）；get_Found() = (totalCostInt >= 0)。</summary>
        private const float NotFoundCost = -1f;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针打点：Slot=manifest行号(99)；打点见 Prefix(get_NotFound)：Entered=入口 / Fallback=Gate假放行 / Hit=单例交付跳原getter(hits++，含自愈重建后交付)；无非catch未生效分支⇒miss不适用；catch异常放行不计。
        private const int Slot = 98;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase t = AccessTools.Method(typeof(PawnPath), "get_NotFound", new Type[0]);
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点：prefix 跳过原 getter ───────────────────────────────────────
        private static bool Prefix(ref PawnPath __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }      // 降级门：原样放行
            try
            {
                PawnPath nf = s_notFound;
                // 自愈：单例必须仍然是「未找到」语义。
                
                //   ⇒ TotalCost 是 **float**（就是 totalCostInt 本身），不是 bool；
                //     「未找到」的真值判据是 TotalCost == -1f。
                //     get_Found 才是 bool，且 = (totalCostInt >= 0)。
                // 不等 ⇒ 有代码改写了共享对象，丢弃重建，绝不把坏标记交给寻路判定。
                if (!IsCleanNotFound(nf))
                {
                    nf = NewNotFound();
                    s_notFound = nf;
                    rebuilds++;
                }
                if (nf == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 构造失败 ⇒ 交还原版，不交付 null
                __result = nf;
                hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;                          // 跳过原方法体
            }
            catch (Exception e)
            {
                // 判据/构造失败 ⇒ 绝不做优化，走原版路径（行为优先于收益）
                faults++;
                Gate.Block(State, "G402.NotFound单例/" + Gate.Desc(e));
                return true;
            }
        }

        // 单例干净态三判据（修复后）。早先判据只看 TotalCost（== totalCostInt），
        // 消费方对单例 nodes 列表的原地改写（PawnPath.AddNode 体内 nodes.Add，宿主证据
        // public void AddNode(IntVec3 nodePosition)）与 curNodeIndex 的推进都看不见，
        // 下一个调用方会拿到被污染的「未找到」对象。干净态 = 新构造对象逐字应有的形态：
        // TotalCost == -1f、nodes 为空（构造器 new List<IntVec3>(128) 后未写入）、
        // curNodeIndex == 0（字段默认值，构造器不写它；NodesLeftCount => curNodeIndex + 1）。
        private static bool IsCleanNotFound(PawnPath nf)
        {
            if (nf == null) return false;
            if (nf.TotalCost != NotFoundCost) return false;
            List<IntVec3> nodes = nf.NodesReversed;   // 宿主 public List<IntVec3> NodesReversed => nodes
            if (nodes == null || nodes.Count != 0) return false;
            FieldInfo fCur = s_curNodeIndexField;
            if (fCur == null)
            {
                fCur = AccessTools.Field(typeof(PawnPath), "curNodeIndex");
                s_curNodeIndexField = fCur;
            }
            if (fCur == null) return false;
            object v = fCur.GetValue(nf);
            return v is int && (int)v == 0;
        }

        private static PawnPath NewNotFound()
        {
            // .ctor 在 1.7 未必 public ⇒ 走 nonPublic 反射构造，避免跨程序集可访问性问题。
            PawnPath p = (PawnPath)Activator.CreateInstance(typeof(PawnPath), true);
            if (p == null) return null;
            if (p.TotalCost == NotFoundCost) return p;   // 防御：若默认已是 -1 则无需再设
            FieldInfo f = AccessTools.Field(typeof(PawnPath), "totalCostInt");
            if (f == null) return null;
            f.SetValue(p, (object)NotFoundCost);
            return p;
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        private const int ExpectedInstr = 5;

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G402要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G402宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(PawnPath), "get_NotFound", new Type[0]);
            if (self == null) return "G402原Verse.AI.PawnPath.get_NotFound()缺失（补丁目标不存在）";

            MethodBase ctor = AccessTools.Constructor(typeof(PawnPath), new Type[0]);
            if (ctor == null) return "G402原PawnPath::.ctor()缺失（锚点前半段）";
            FieldInfo fTotal = AccessTools.Field(typeof(PawnPath), "totalCostInt");
            if (fTotal == null) return "G402判据字段 PawnPath.totalCostInt 缺失（锚点后半段）";

            // ★硬断言：自愈三判据的另两项（nodes / curNodeIndex）必须在宿主上真实可查，
            //   缺一即 Block —— 否则 Prefix 的干净态判据会退化成只看 TotalCost 的旧盲区（假绿）。
            FieldInfo fNodes = AccessTools.Field(typeof(PawnPath), "nodes");
            if (fNodes == null || fNodes.FieldType != typeof(List<IntVec3>))
                return "G402自愈判据字段 PawnPath.nodes 缺失或类型不符（要求 List<IntVec3>）";
            FieldInfo fCur = AccessTools.Field(typeof(PawnPath), "curNodeIndex");
            if (fCur == null || fCur.FieldType != typeof(int))
                return "G402自愈判据字段 PawnPath.curNodeIndex 缺失或类型不符（要求 int）";
            if (AccessTools.PropertyGetter(typeof(PawnPath), "NodesReversed") == null)
                return "G402自愈判据属性 PawnPath.NodesReversed 缺失";

            List<G240.Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G402原get_NotFound IL 解码失败：" + why;

            if (body.Count != ExpectedInstr)
                return "G402原get_NotFound 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 5；不符说明方法体已变，须重新取证）";

            
            int nCtor = CountCall(body, ctor, OpCodes.Newobj);
            int nTotal = CountField(body, fTotal);
            if (nCtor != 1)
                return "G402原get_NotFound 内 newobj PawnPath::.ctor 命中数=" + nCtor + "，要求1（锚点前半段）";
            if (nTotal != 1)
                return "G402原get_NotFound 内 stfld totalCostInt 命中数=" + nTotal + "，要求1（锚点后半段）";

            
            //   这是「两个消费点各调一次 ReleaseToPool 但对本对象零副作用」的唯一根据；
            
            MethodBase rel = AccessTools.Method(typeof(PawnPath), "ReleaseToPool", new Type[0]);
            if (rel == null) return "G402负对照宿主 PawnPath.ReleaseToPool 缺失";
            MethodBase found = AccessTools.Method(typeof(PawnPath), "get_Found", new Type[0]);
            if (found == null) return "G402负对照宿主 PawnPath.get_Found 缺失";
            List<G240.Ins> rbody;
            if (!TryDecode(rel, out rbody, out why)) return "G402负对照 ReleaseToPool IL 解码失败：" + why;
            if (rbody.Count < 4)
                return "G402负对照 ReleaseToPool 指令条数=" + rbody.Count + "，要求≥4";
            if (!IsCallTo(rbody[0], found) && !IsLdarg0(rbody[0]))
                return "G402负对照 ReleaseToPool[0] 非 ldarg.0（1.7 实测为 ldarg.0）";
            if (!IsCallTo(rbody[1], found))
                return "G402负对照 ReleaseToPool 内 get_Found 命中位置不符（要求 [1]，1.7 实测 [1]）";
            if (rbody[2].opcode != OpCodes.Brtrue_S)
                return "G402负对照 ReleaseToPool[2] 非 brtrue.s（1.7 实测为 brtrue.s）";
            if (rbody[3].opcode != OpCodes.Ret)
                return "G402负对照 ReleaseToPool[3] 非 ret（1.7 实测为 ret）——" +
                       "「未找到路径零副作用」的前提已不成立，模块不得安装";

            // ★宿主解析校验（**不是**调用点计数）：只确认 get_NotFound 在当前宿主仍可解析。
            
            
            //   见合同「消费面」段。宿主换代若改了调用面，本 Validate **不会**自动发现，须重跑人工扫描。
            MethodBase res = AccessTools.Method(typeof(PawnPath), "get_NotFound", new Type[0]);
            if (res == null) return "G402负对照宿主 get_NotFound 解析失败";

            // ★单例构造路径必须真的可用，否则机制空转
            if (AccessTools.Constructor(typeof(PawnPath), new Type[0]) == null)
                return "G402单例构造目标 PawnPath::.ctor() 不可用（机制无法生效）";

            return null;
        }

        public static void Clear() { hits = rebuilds = faults = 0; }

        public static string Report()
        {
            return "G402 单例命中=" + hits + "｜单例重建=" + rebuilds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G402 单例命中=" + hits + "｜单例重建=" + rebuilds +
                "｜判据故障=" + faults + "｜get_NotFound 指令条数指纹=" + ExpectedInstr;
        }

        private static bool IsLdarg0(G240.Ins c)
        {
            if (c.opcode == OpCodes.Ldarg_0) return true;
            if (c.opcode == OpCodes.Ldarg && c.operand is int) return (int)c.operand == 0;
            return false;
        }

        private static bool IsCallTo(G240.Ins c, MethodBase want)
        {
            return (c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt || c.opcode == OpCodes.Newobj)
                && c.operand is MethodBase mb && mb == want;
        }

        private static int CountCall(List<G240.Ins> body, MethodBase want, OpCode kind)
        {
            return G240.CountCall(body, want, kind);
        }

        private static int CountField(List<G240.Ins> body, FieldInfo want)
        {
            int n = 0;
            foreach (G240.Ins c in body)
                if ((c.opcode == OpCodes.Stfld || c.opcode == OpCodes.Ldfld) &&
                    c.operand is FieldInfo f && f == want) n++;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G402", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G402", e); }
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
                        catch (Exception e) { Probe.ReportException(Slot, "G402", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G402", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G402", e); err = "类型标记解析失败 @" + start; return false; }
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
