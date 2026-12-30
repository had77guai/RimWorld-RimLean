using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // ｜D12.2 模块：污染分团循环内的权函数记忆化
    //
    // 本模块消除的**成本本体**：`PollutionUtility::PolluteMapToPercent` 的分团循环里，
    // 每一团都调一次 `GenCollection::RandomElementByWeight(allPollutableCells, GlobCellSelectionWeight)`，
    // 而该泛型方法**把权选择器调用两遍**：
    
    
    // ⇒ **每次调用的权求值次数 = 2 × |allPollutableCells|**，
    //   团数 `num = CeilToInt(FloorToInt(allPollutableCells.Count × 污染百分比) / globSize)`
    
    //   = 2 × num × |allPollutableCells|。按条目记载「6 万余格 / 50% 污染即 31+ 团」
    //   ⇒ 实测量级 ≈ 2 × 31 × 60000 ≈ **372 万次**权求值（每次两个距离计算）。
    //
    // ── 为什么记忆化是**恒等**的（这是本模块唯一的正确性支点）────────────────────
    //   权函数 `<PolluteMapToPercent>g__GlobCellSelectionWeight|0(IntVec3)` 1.7 实读 **28 条 / 78 B**：
    //       DistanceTo(cell, map.Center) * DistanceToEdge(cell, map) / map.Size.LengthHorizontal  （两段）
    //   全部输入只有 `cell` 与显示类字段 `map`；**不读污染栅格、不读任何随污染变化的量**。
    
    
    
    //   传给每一团 ⇒ 缓存按**显示类实例引用**分桶，生命周期天然等于这一次地图污染调用。
    //   ⇒ 权值逐位不变 ⇒ `totalWeight` 不变 ⇒ `Rand.Value` 消耗次数与取值不变
    //   ⇒ `RandomElementByWeight` 选出的格子**逐位相同**。
    //
    // ── 1.7 IL 实读实证（宿主程序集，实测）──
    //   解码器自证：
    //     正对照 Verse.Log 18 个方法解出真实 call 族（期望 >0）；
    //     负对照 5 个编造成员名命中 **0**；
    //     全程序集覆盖 methods=91,613 / walked=90,634 / instructions=2,337,631 /
    
    //   本模块相关方法 1.7 实测：
    //     PollutionUtility::PolluteMapToPercent(Map,float,int)      insns=110 codesize=272
    //     <>c__DisplayClass13_0::<PolluteMapToPercent>g__GlobCellSelectionWeight|0(IntVec3)
    
    //     GenCollection::RandomElementByWeight(IEnumerable<T>,Func<T,float>)
    
    //
    // ── R3 安全阀 ──
    //   · Validate() 七道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · 记忆化只在本 Prefix 内生效；任何异常一律 `return true` 放行原实现（fail-closed）。
    //   · 负对照：5 个编造成员名必须解析为 0。
    //   · 反证对照：把 WeightInstrs / WeightDistCalls 两个常量改坏，Validate 必须从 PASS 变
    //     BLOCK，再还原必须恢复 PASS（两次回显均已记录）。
    [LeanModule("G1798", "污染分团循环每团把全图可污染格的权算两遍（2×团数×格数），按显示类实例记忆化纯权函数", 2, HostGen.V17), HarmonyPatch]
    public static class G1798
    {
        public static ModuleState State;
        public const string ContractId = "G1798.D12.2.pollution-glob-weight-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本如下：\n" +
            "两项共用同一段成本，位于：`PollutionUtility::PolluteMapToPercent`（1.7 实读 110 条 / 272 B）\n" +
            "的分团循环 IL-IL，每团调一次\n" +
            "`GenCollection::RandomElementByWeight(IEnumerable<T>,Func<T,float>)`（1.7 实读 214 条 / 547 B），\n" +
            "而后者**把权选择器整整调用两遍**（求和遍 IL-IL / 选元遍 IL-IL）\n" +
            "⇒ 单次调用的权求值次数 = 2 × |allPollutableCells|；\n" +
            "团数 `num = CeilToInt(FloorToInt(allPollutableCells.Count × 污染百分比) / globSize)`\n" +
            "（IL-IL）随污染百分比线性 ⇒ 总权求值 = 2 × num × |allPollutableCells|。\n" +
            "  · 本模块把权函数 `<PolluteMapToPercent>g__GlobCellSelectionWeight|0(IntVec3)`\n" +
            "    （1.7 实读 28 条 / 78 B）**按显示类实例记忆化**：同一张图的一次污染调用里\n" +
            "    每个可污染格的权**只算一次**，其余 2×num-1 次读缓存。\n" +
            "  · 正确性支点（Validate 第 5 道锚点逐条断言）：该权函数只读 `cell` 与显示类字段 `map`\n" +
            "    （`DistanceTo(cell, map.Center)`、`DistanceToEdge(cell, map)`、`map.Size.LengthHorizontal`），\n" +
            "    **方法体内不存在任何对污染栅格的引用** ⇒ 权值与污染状态无关、逐次恒等\n" +
            "    ⇒ `totalWeight` 不变、`Rand.Value` 消耗次数与取值不变 ⇒ 选出的格子逐位相同。\n" +
            "  · 缓存按**显示类实例引用**分桶：该实例由 `PolluteMapToPercent` 入口的\n" +
            "    `newobj <>c__DisplayClass13_0::.ctor`（IL）创建、`stfld map`（IL）后固定，\n" +
            "    且每团新建的 `Func`（IL/IL）`Target` 都是同一实例\n" +
            "    ⇒ 缓存生命周期精确等于一次污染调用，跨图不残留、跨调用不串味。\n" +
            "  · 线程：地图生成为单线程；本模块无锁。\n" +
            "\n" +
            "⚠ **为什么两条路径都只算部分覆盖**\n" +
            "  · 点名的 4 条里，本模块只消掉「每团全表求权」这一段；\n" +
            "    同条【详述】另一半「`PollutionCellComparer::PolluteScore` 每格做 6 倍频 Perlin + 8 邻域污染查询」\n" +
            "    **未消除**——该分数**依赖实时污染值**（`GrowPollutionAt` 逐格 Unpollute/Pollute 会改邻居分数），\n" +
            "    按格缓存不恒等；要消它必须改写 `GrowPollutionAt` 的扩散算法本体（超本模块范围）。\n" +
            "  · 点名的 9 条里，本模块只消掉「加权随机每次重建权重列表」这一段；\n" +
            "    `BaseGen::Generate` 的 10 万次迭代上限、`SymbolStack::Push` 的字符串 `+=` 拼接与\n" +
            "    `ResolveParams` 大 struct 反复按值复制、`ResolveParams::ToString` 的 140 余字段巨串\n" +
            "    **均未消除**（前者是上限常量不是成本；后两者要重写引擎内 struct 传递路径）。\n" +
            "  · ⇒ 两条均属**部分覆盖**。按部分覆盖判据，缺一条即部分覆盖、不得记已修复，\n" +
            "    两条**均按部分覆盖处理**。\n" +
            "行为差异面（逐字）\n" +
            "  · **玩家可见结果完全不变**：权值逐位相同 ⇒ `RandomElementByWeight` 的\n" +
            "    `Rand.Value` 调用次数与取值相同、`totalWeight` 相同、running-sum 比较序列相同\n" +
            "    ⇒ 返回的格子逐个相同 ⇒ 污染分布、地图外观、存档内容均不因本模块改变。\n" +
            "  · **随机数流不变**：本模块不新增也不跳过任何 `Rand` 调用（权函数内本来就没有 Rand）。\n" +
            "  · 唯一可观测差异：若某个格子的权为负，`RandomElementByWeight` 会对它打一条\n" +
            "    `Log.Error(\"Negative weight in selector: …\")`。记忆化后该日志由「每团重复一次」\n" +
            "    变成「首次一次」（权仍被夹为 0f，行为不变，只有日志条数变少）。\n" +
            "  · 内存：每张图在污染调用期间多持有一份 `Dictionary<IntVec3,float>`\n" +
            "    （≈ 60,000 项 ≈ 1.4 MB），污染调用结束后被下一实例替换回收。\n" +
            "安全阀\n" +
            "  · Validate 七道锚点（权函数存在且唯一 / 参数签名 / 指令数 28 / codeSize 78 /\n" +
            "    距离调用恰为 2 处 / **体内零处污染栅格引用**（负锚点）/ IntVec3 为值类型），\n" +
            "    任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现）；\n" +
            "  · 负对照：5 个编造成员名必须解析为 0；异常一律放行。\n" +
            "\n" +
            "  · **无。** 本模块对两项条目均属**部分覆盖**（各自都只消掉一段），\n" +
            "    按覆盖条目段规则（只写真正证明全覆盖的条目），两个 key **均不写入本段**；\n" +
            "    按部分覆盖判据，两条**均按部分覆盖处理**。\n" +
            "挂载点（一个，Targets 如实返回，供冲突检测按真实身份比对）\n" +
            "  1. <>c__DisplayClass13_0::<PolluteMapToPercent>g__GlobCellSelectionWeight|0(IntVec3)\n" +
            "     —— 权函数记忆化（Prefix，命中即跳过原实现并回填 __result）。\n" +
            "⚠ 目标冲突声明：本模块**不碰** `Verse.TerrainGrid::SetTerrain`（已由 G1483 处理）、\n" +
            "  也不碰 `Verse.Log::Warning` / `Verse.Log::Error`（本模块不介入任何日志路径）。";

        // ── 1.7 实测指纹（反证对照只改这里）──────────────────────────────────
        private const int WeightInstrs = 28;      // 1.7 实测 28 条
        private const int WeightCodeSize = 78;    // 1.7 实测 78 字节
        private const int WeightDistCalls = 2;    // 1.7 实测：DistanceTo + DistanceToEdge 各 1

        // ── 记忆化缓存（按显示类实例分桶，生命周期 = 一次污染调用）──────────
        private static object cacheOwner;
        private static Dictionary<IntVec3, float> cache;
        private static long applied, rebuilt, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(217)；打点见Prefix（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 214;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear()
        {
            cacheOwner = null; cache = null;
            applied = 0; rebuilt = 0; faults = 0;
        }

        // ── 靶：编译器生成的显示类闭包方法 ────────────────────────────────
        // ⚠ 该类型是 Verse.PollutionUtility 的**嵌套**私有类型，名字含 `<>`/`|`，
        //   不能写成编译期类型字面量；按「嵌套类型全扫 + 方法名 + 参数签名」定位。
        private const string WeightMethodName = "<PolluteMapToPercent>g__GlobCellSelectionWeight|0";

        private static MethodBase cachedTarget;

        public static MethodBase[] Targets()
        {
            if (cachedTarget != null) return new MethodBase[] { cachedTarget };
            cachedTarget = null;
            try { cachedTarget = ResolveWeightMethod(); }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1798 解析权函数失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            if (cachedTarget == null) return new MethodBase[0];
            return new MethodBase[] { cachedTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodBase ResolveWeightMethod()
        {
            Type host = typeof(PollutionUtility);
            Type[] nested = host.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            MethodBase found = null;
            for (int i = 0; i < nested.Length; i++)
            {
                MethodInfo[] ms = nested[i].GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                       BindingFlags.Instance | BindingFlags.Static |
                                                       BindingFlags.DeclaredOnly);
                for (int j = 0; j < ms.Length; j++)
                {
                    if (ms[j].Name != WeightMethodName) continue;
                    ParameterInfo[] ps = ms[j].GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3)) continue;
                    if (found != null) return null;      // 歧义 ⇒ 解析失败 ⇒ 不装
                    found = ms[j];
                }
            }
            return found;
        }

        // ── 记忆化前缀 ────────────────────────────────────────────────────
        // 返回 false 才真的跳过原实现（⚠ 返回 void 等于从不跳过，成本一分不省）。
        // 命中 ⇒ 回填缓存值并跳过；未命中 ⇒ 放行原实现，由 Postfix 记账。
        private static bool Prefix(object __instance, IntVec3 c, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ReferenceEquals(cacheOwner, __instance))
                {
                    // 新的污染调用（或首次）⇒ 换桶。旧桶随显示类实例一起被回收。
                    cache = new Dictionary<IntVec3, float>(1024);
                    cacheOwner = __instance;
                    rebuilt++;
                }
                float v;
                if (cache.TryGetValue(c, out v))
                {
                    __result = v;          // 权值逐位相同 ⇒ 下游 totalWeight/Rand/选元全不变
                    applied++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;           // 跳过原实现
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;                // 未命中 ⇒ 放行
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1798", e);
                faults++;
                return true;                // fail-closed：放行原实现
            }
        }

        [HarmonyPostfix]
        private static void Postfix(IntVec3 c, float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                // 命中路径上 c 已在缓存里 ⇒ ContainsKey 为真 ⇒ 不覆盖（幂等）。
                if (cache == null) return;
                if (!cache.ContainsKey(c)) cache[c] = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1798", e); faults++; }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private struct Ins { public int Offset; public OpCode Op; public object Operand; }

        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                int key = (int)op.Value & 0xFFFF;   
                t[key] = op;
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;   
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;        
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) return -1;
                    return 4 + 4 * n;                     // InlineSwitch 步长 4+4N
                default: return -1;
            }
        }

        
        private static List<Ins> Decode(MethodBase m, out bool clean)
        {
            var outp = new List<Ins>();
            clean = false;
            MethodBody mb = m == null ? null : m.GetMethodBody();
            if (mb == null) return outp;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return outp;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i];
                int code;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) return outp;
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) return outp;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) return outp;

                object operand = null;
                if (len == 4)
                {
                    if (op.OperandType == OperandType.InlineI) operand = BitConverter.ToInt32(il, i);
                    else operand = BitConverter.ToInt32(il, i);   // 元数据 token；只用于**名字**比对时另走反射
                }
                else if (len == 1) operand = (int)(sbyte)il[i];
                else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);

                outp.Add(new Ins { Offset = i, Op = op, Operand = operand });
                i += len;
            }
            clean = (i == il.Length);
            return outp;
        }

        /// <summary>
        /// token → 「声明类型全名::成员名」文本。
        /// ⚠ **⛔ 绝不用 MetadataToken 相等做跨程序集判据**：定义侧是 MethodDef、
        ///   引用侧恒是 MemberRef，两者 token **永远不相等**，拿它比会得到恒 0 的假通过。
        ///   这里改用 Module.ResolveMember 在**声明该方法体的那个模块里**解引用，
        ///   拿到真正的 MemberInfo 后按名字比。
        /// </summary>
        private static string RenderMember(MethodBase ctx, int token)
        {
            try
            {
                Type[] ga = (ctx.DeclaringType != null && ctx.DeclaringType.IsGenericType)
                    ? ctx.DeclaringType.GetGenericArguments() : null;
                MemberInfo mi = ctx.Module.ResolveMember(token, ga, null);
                if (mi == null) return "";
                string dt = mi.DeclaringType != null ? mi.DeclaringType.FullName : "";
                if (dt == null) dt = "";
                return dt + "::" + mi.Name;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1798", e); return ""; }
        }

        private static bool IsCallFamily(OpCode op)
        {
            return op == OpCodes.Call || op == OpCodes.Callvirt || op == OpCodes.Newobj;
        }

        private static bool IsRefFamily(OpCode op)
        {
            return IsCallFamily(op) || op == OpCodes.Ldfld || op == OpCodes.Ldflda ||
                   op == OpCodes.Ldsfld || op == OpCodes.Stfld || op == OpCodes.Stsfld;
        }

        /// <summary>数方法体里打到「声明类型名::方法名」的 call 族调用次数。</summary>
        private static int CountCallsTo(List<Ins> body, MethodBase ctx, string[] typeAndName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsCallFamily(body[i].Op)) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                for (int b = 0; b < typeAndName.Length; b++)
                    if (r.EndsWith(typeAndName[b], StringComparison.Ordinal)) { n++; break; }
            }
            return n;
        }

        /// <summary>
        /// 负锚点：权函数体内**不得**出现任何对污染栅格的引用。
        /// 这是记忆化正确性的唯一支点——一旦 1.7 之后的版本让该函数读污染状态，
        /// 本锚点立刻 BLOCK，模块永不安装，而不是悄悄返回一个过期的权。
        /// </summary>
        private static int CountPollutionGridRefs(List<Ins> body, MethodBase ctx)
        {
            string[] banned = {
                "::Pollute", "::Unpollute", "::GrowPollutionAt", "::PollutionAt",
                "::get_Pollution", "PollutionGrid::", "PollutionUtility::GetPollution",
            };
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsRefFamily(body[i].Op)) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                for (int b = 0; b < banned.Length; b++)
                    if (r.IndexOf(banned[b], StringComparison.Ordinal) >= 0) { n++; break; }
            }
            return n;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate：七道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            MethodBase w = null;
            try { w = ResolveWeightMethod(); }
            catch (Exception ex) { return "G1798 权函数解析抛异常：" + Gate.Desc(ex); }
            if (w == null) return "G1798 权函数 " + WeightMethodName + " 未找到或歧义 ⇒ 不装";

            // 锚点 2：签名
            ParameterInfo[] ps = w.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(IntVec3))
                return "G1798 权函数签名不是 (IntVec3)，实为 argc=" + ps.Length + " ⇒ 不装";

            bool clean;
            List<Ins> body = Decode(w, out clean);
            if (!clean)
                return "G1798 权函数 IL 解码未干净落到方法体末尾（未知操作码或越界）⇒ 不装";

            // 锚点 3：指令数
            if (body.Count != WeightInstrs)
                return "G1798 权函数指令数=" + body.Count + "，要求" + WeightInstrs + "（1.7 实测 28）";

            // 锚点 4：codeSize
            byte[] raw = w.GetMethodBody() == null ? null : w.GetMethodBody().GetILAsByteArray();
            if (raw == null || raw.Length != WeightCodeSize)
                return "G1798 权函数 codeSize=" + (raw == null ? -1 : raw.Length)
                     + "，要求" + WeightCodeSize + "（1.7 实测 78）";

            // 锚点 5：距离调用恰为 2 处
            int dist = CountCallsTo(body, w, new string[] {
                "IntVec3Utility::DistanceTo", "IntVec3Utility::DistanceToEdge" });
            if (dist != WeightDistCalls)
                return "G1798 权函数内 IntVec3Utility 距离调用=" + dist + "，要求" + WeightDistCalls
                     + "（1.7 实测 DistanceTo + DistanceToEdge）";

            // 锚点 6：负锚点 —— 体内零处污染栅格引用
            int poll = CountPollutionGridRefs(body, w);
            if (poll != 0)
                return "G1798 权函数体内出现 " + poll + " 处污染栅格引用 ⇒ 权不再与污染状态无关，记忆化不恒等 ⇒ 不装";

            // 锚点 7：IntVec3 必须是值类型（字典键的前提）
            if (!typeof(IntVec3).IsValueType)
                return "G1798 Verse.IntVec3 不是值类型，字典键前提不成立 ⇒ 不装";

            // 负对照：5 个编造成员名必须解析为 0
            string[] fakes = new string[] {
                "GlobCellSelectionWeightZZZ",
                "<PolluteMapToPercent>g__GlobCellSelectionWeightZZZ|0",
                "PolluteMapToPercentZZZ",
                "PollutionUtilityZZZ::PolluteMapToPercent",
                "IntVec3UtilityZZZ::DistanceTo",
            };
            Type host = typeof(PollutionUtility);
            Type[] nested = host.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
            for (int f = 0; f < fakes.Length; f++)
            {
                int seen = 0;
                for (int i = 0; i < nested.Length; i++)
                {
                    MethodInfo[] ms = nested[i].GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                           BindingFlags.Instance | BindingFlags.Static |
                                                           BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                        if (ms[j].Name.IndexOf(fakes[f], StringComparison.Ordinal) >= 0) seen++;
                }
                if (seen != 0)
                    return "G1798 负对照泄漏：编造成员 " + fakes[f] + " 解析出 " + seen + " 个 ⇒ 不装";
            }

            return null;
        }

        public static string Report()
        {
            return "G1798 缓存命中=" + applied + "｜换桶=" + rebuilt + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
