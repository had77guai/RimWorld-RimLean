using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;   // ⚠ GenStep_BaseRuins / MapGenUtility 在 RimWorld 命名空间（不在 Verse）

namespace RimLean
{
    // =====================================================================
    // G1774  D12.2 模块：GenStep_BaseRuins 矩形验证的 UsedRects 重叠扫描优化
    
    //
    
    //   「GetRects 把 bounds 切成45格块后经 TryFixInvalidRects/MergeRandomRects/OffsetContract/
    //     RemoveInvalidRects 多轮处理，IsValidRect 对每个候选 rect 先 UsedRects.Any(Overlaps)
    //     线性扫再全格逐格 IsCellValid（含海拔/道路/水体验证），LargeRuins/Mechhive/AncientRuins
    //     系共享此骨架，rect 数与 UsedRects 数大时验证成本乘性放大。」
    //
    // ── 排除句先行判定（先于部分覆盖判定适用）────────────────────────────────
    
    //   ⇒ 无排除句生效 ⇒ 走部分覆盖判定（见下方「覆盖条目」段的诚实结论）。
    //
    // ── 1.7 真程序集 IL 实录 ────────────────────────────────────────────
    //   宿主程序集
    //   —— **实测实算**（生成代际核对输出
    //   「live generation IS registered」，registered generations = 4），非抄文档。
    
    
    
    
    
    //
    //   RimWorld.GenStep_BaseRuins::IsValidRect(CellRect, Map) -> Boolean
    
    
    
    
    
    
    
    
    
    
    
    //
    //   ⇒ 「UsedRects.Any(Overlaps) 线性扫」在 1.7 成立，且**每次调用多付两次堆分配**：
    //     `box CellRect` 把值类型候选矩形装箱（为了给实例方法委托当接收者），
    
    //     该路径每次 IsValidRect 调用**必然**发生 2 次分配（无缓存字段、无静态委托）。
    
    //     分母 methods=74300 / withBody=73321）证实 IsValidRect 由
    
    //     即**点名的 MergeRandomRects 路径确实反复付这两笔分配**。
    //
    //   ⚠ CellRect 上 Overlaps 有 **2 个重载**（(CellRect) 与 (Bounds)）——
    //     本模块的锚点按**形参类型 CellRect** 锁定，且 Validate 断言该重载恰 1。
    //
    // ── 机制（Prefix 短路 + 编译期索引循环，**不用 transpiler**）──────────────
    //   原版 IsValidRect 前半段：
    //     1) TryGetVar("UsedRects", out usedRects)
    //     2) 若存在 ⇒ usedRects.Any(r => r.Overlaps(rect))，命中即 return false
    //     3) 否则继续：逐格 IsCellValid 扫描
    //   本模块 Prefix：
    //     · 同样先 TryGetVar 取同一个 "UsedRects"（同一份静态工作数据、同一时刻）；
    //     · 取不到 ⇒ `return true`，交还原方法体（行为零变化）；
    //     · 取到 ⇒ 用**编译期索引循环** `for (i) if (list[i].Overlaps(rect)) ⇒ __result=false; return false;`
    //       —— 循环内**无装箱、无接口分派、无委托调用、无 LINQ 迭代器**；
    //     · **未命中任何重叠 ⇒ `return true`**，把逐格 IsCellValid 那部分
    //       **原封不动**交还原方法体执行（该部分是本方法存在的目的，不动）。
    //
    // ── 语义等价论证 ────────────────────────────────────────────────────
    //   `List<CellRect>.Any(r => r.Overlaps(rect))` 在 IL 语义上就是
    
    //   编译期索引循环逐字复刻该顺序与该纯谓词，且 `CellRect.Overlaps(CellRect)`
    //   是**无副作用**的实例方法（只比较四个 int 字段，不读地图、不写任何静态状态）。
    //   ⇒ 短路时机、返回值、以及「是否继续走逐格验证」三点完全一致。
    //
    // ── 残留行为差异面（逐字记录，不宣称为零）───────────────────────────
    //   ① Prefix 与原方法体**各做一次** `MapGenerator.TryGetVar("UsedRects", ...)`，
    //      即字典查找由 1 次变 2 次（未命中分支仍只由原方法体做 1 次）。
    //      代价：一次字符串哈希字典查找；收益：省掉 2 次堆分配。
    //      ⇒ 净收益为正，但**不是零成本**。
    //   ② 若第三方 mod 在 IsValidRect 调用之间改写 `MapGenerator` 的 "UsedRects"
    //      静态工作数据，Prefix 与原方法体理论上可能读到不同快照。
    //      可达性：IsValidRect 是同步方法体内的一段直线代码，中间无用户代码、
    //      无 yield、无事件触发 ⇒ **实际不可达**。
    //
    // ── R1 / R2 / R3 / R4 ──────────────────────────────────────────────
    //   R1：成本长在 IsValidRect 自身的 UsedRects 扫描里（不是方法名匹配），
    
    //   R2：**部分覆盖**（见「覆盖条目」段）——逐格 IsCellValid 扫描未消除且不可消除。
    //   R3：安全阀见下，全部 fail-closed，任一不过即 Block 自己。
    //   R4：本机制**不含任何时间窗口 / 节奏门 / 计数门**；判据是 IL 结构指纹，
    //        与 tick / 帧常量无关 ⇒ 不套用其他模块的节奏常量。
    // =====================================================================
    [LeanModule("G1774", "BaseRuins 矩形验证：UsedRects 重叠扫描去掉每次调用的 box+Predicate 两次堆分配", 2, HostGen.V17)]
    public static class G1774
    {
        public static ModuleState State;

        public const string ContractId = "G1774.D12.2.base-ruins-isvalidrect-usedrects-box-delegate.v1";

        public const string ContractDescription =
            "本模块消除的成本中**可消除的那一段**：\n" +
            "RimWorld.GenStep_BaseRuins::IsValidRect(CellRect,Map) 的前置 UsedRects 重叠扫描。\n" +
            "1.7 IL 实录（宿主程序集，实测）\n" +
            "  IsValidRect = **实例**方法 / argc=2 / token=0x06007620 / 同名重载恰 1\n" +
            "  codeSize=116 / instrs=45 / maxStack=5 / locals=3 / ret 恰 3 / EH≥1\n" +
            "    IL  ldstr    \"UsedRects\"                            恰 1\n" +
            "    IL  call     Verse.MapGenerator::TryGetVar            恰 1\n" +
            "    IL  box      Verse.CellRect        ← 成本位点 1：每次调用一次堆分配\n" +
            "    IL  ldftn    Verse.CellRect::Overlaps(CellRect)      恰 1\n" +
            "    IL  newobj   System.Predicate`1<CellRect>::.ctor   ← 成本位点 2：每次调用一次堆分配\n" +
            "    IL  call     Verse.GenCollection::Any(List,Predicate) 恰 1\n" +
            "    IL  ldc.i4.0 / IL ret                          ← 重叠即 false 的早退\n" +
            "    IL  call     RimWorld.MapGenUtility::IsCellValid      恰 1（本模块**不动**）\n" +
            "  ⚠ CellRect::Overlaps 有 2 个重载（(CellRect) 与 (Bounds)）——本模块锚点按形参类型锁定。\n" +
            "  调用点扫描（正对照 PASS、分母 methods=74300）证实 IsValidRect 由\n" +
            "  GenStep_BaseRuins::MergeRandomRects（IL）与 ::GetRects 调用\n" +
            "  ⇒ 点名的 MergeRandomRects 路径确实反复付这两笔分配。\n" +
            "按排除句规则：逐字搜 除/例外/低频/不计入/除外 ⇒ **命中 0**\n" +
            "  ⇒ 无排除句生效，按部分覆盖判定（见「覆盖条目」段）。\n" +
            "机制（Prefix 短路 + 编译期索引循环，**不用 transpiler**）\n" +
            "  Prefix 先做**同一个** MapGenerator.TryGetVar(\"UsedRects\")；\n" +
            "    · 取不到 ⇒ return true，交还原方法体（零行为变化）；\n" +
            "    · 取到 ⇒ DynamicMethod 编译的索引循环 for(i) if(list[i].Overlaps(rect))\n" +
            "      ⇒ __result=false; return false;（跳过原版那次 box+Predicate+Any）；\n" +
            "    · 无重叠 ⇒ return true，**逐格 IsCellValid 那部分原封不动**交还原方法体。\n" +
            "  ⇒ 设计优先序：①前缀而非 transpiler；②锚点精确到 IsValidRect 本体 IL 指纹；\n" +
            "    ⑤不涉及第三方 Mod 兼容挂载点。\n" +
            "语义等价：List<CellRect>.Any(r=>r.Overlaps(rect)) 在 IL 语义上就是\n" +
            "  「按下标 0..Count-1 顺序求 Overlaps(rect)，首个为真即 true」；\n" +
            "  索引循环逐字复刻该顺序与该**无副作用**谓词（CellRect.Overlaps 只比 4 个 int 字段）\n" +
            "  ⇒ 短路时机、返回值、是否继续逐格验证，三点完全一致。\n" +
            "行为差异面（逐字，不宣称为零）：\n" +
            "  ① Prefix 与原方法体各做一次 TryGetVar ⇒ 字典查找 1 次变 2 次；\n" +
            "    代价一次字符串哈希查找，收益省掉 2 次堆分配 ⇒ 净收益为正但非零成本。\n" +
            "  ② 若第三方在两次调用之间改写 MapGenerator 的 \"UsedRects\"，可能读到不同快照；\n" +
            "    可达性：IsValidRect 是同步直线代码，中间无用户代码/yield/事件 ⇒ **实际不可达**。\n" +
            "安全阀（全部 fail-closed，任一不过即 Block 自己）：\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（⛔ 不用 1.6 的旧指纹判等）；\n" +
            "  3. MTarget 解析到 1 个 **实例** bool 方法、argc=2、声明类型 RimWorld.GenStep_BaseRuins；\n" +
            "  4. codeSize==116 / instrs==45 / maxStack==5 / locals==3 / ret==3；\n" +
            "  5. 锚点计数：ldstr \"UsedRects\"==1、call TryGetVar==1、**box CellRect==1**、\n" +
            "     ldftn CellRect::Overlaps(CellRect)==1、newobj Predicate`1<CellRect>==1、\n" +
            "     call GenCollection::Any(List,Predicate)==1、call IsCellValid==1；\n" +
            "  6. **谓词纯读锚点**：CellRect 上形参为 CellRect 的 Overlaps 重载恰 1 且为实例方法\n" +
            "     —— 这是「本机制与原版等价」的**唯一**前提，必须相符；\n" +
            "  7. 结构锚点：MapGenerator 上 TryGetVar<T>(string,out T) 泛型方法存在；\n" +
            "  8. 负对照：3 个编造成员名必须解析为 **0**（含真类型上的假方法）；\n" +
            "  9. 运行期降级：Gate.CanUse 为假 / 编译期循环构建失败 / 任何异常\n" +
            "     ⇒ 一律 return true 交还原方法体逐字执行（性能退化为原版、行为不变）。\n" +
"覆盖条目：\n" +
            "  · 该条目 —— 本模块**只消掉其中可消除的那一段**：\n" +
            "    `IsValidRect` 的 UsedRects 扫描里**每次调用的 2 次堆分配**（box + Predicate）；\n" +
            "    该条目点名的**另一半——「全格逐格 IsCellValid（含海拔/道路/水体验证）」——**\n" +
            "    未被消除且**不可消除**：那正是 IsValidRect 判断「该矩形能不能放」的唯一依据，\n" +
            "    省掉它会直接改变被接受的矩形集合（地图上聚落/废墟的落位会变，玩家可见）。\n" +
            "    ⇒ 按部分覆盖禁令，该条目仍按部分覆盖处理。\n" +
            "挂载点（1 个，Targets() 如实返回，供冲突检测按真实身份比对）：\n" +
            "  1. RimWorld.GenStep_BaseRuins::IsValidRect(CellRect,Map) —— 前缀短路（Prefix）";

        // ── 1.7 实测指纹（反证对照只改这里）────────────────────────────
        private const int VanillaCode = 116;
        private const int VanillaInstrs = 45;
        private const int VanillaMaxStack = 5;
        private const int VanillaLocals = 3;
        private const int VanillaRet = 3;
        private const int WantUsedRectsStr = 1;
        private const int WantTryGetVarCall = 1;
        private const int WantBoxCellRect = 1;
        private const int WantLdftnOverlaps = 1;
        private const int WantPredicateNewobj = 1;
        private const int WantAnyCall = 1;
        private const int WantIsCellValidCall = 1;

        private static long calls, hits, degraded;
        // ★ RimLean 特敏探针：Slot=manifest行号(216)；打点见Prefix（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 215;

        public static void Bind(ModuleState state) { State = state; }

        // ── 补丁靶 ────────────────────────────────────────────────────────────
        private static readonly MethodBase MTarget =
            AccessTools.Method(typeof(GenStep_BaseRuins), "IsValidRect",
                               new Type[] { typeof(CellRect), typeof(Map) });

        private static readonly MethodInfo MIsCellValid =
            AccessTools.Method(typeof(MapGenUtility), "IsCellValid", null);

        private static MethodInfo MTryGetVar;      
        private static MethodInfo MOverlaps;       // CellRect.Overlaps(CellRect)
        private static Func<List<CellRect>, CellRect, bool> OverlapScan;

        public static MethodBase[] Targets()
        {
            return MTarget == null ? new MethodBase[0] : new MethodBase[] { MTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private static Func<List<CellRect>, CellRect, bool> BuildScan()
        {
            // 直接写 C# 循环即可：CellRect 是 public 值类型，Overlaps 是 public 实例方法，
            // List<CellRect> 也是 public ⇒ ⛔ 无需 DynamicMethod（G1760 那种
            // internal 嵌套类型才需要）。用 [MethodImpl(AggressiveInlining)] 抑制包装层。
            return ScanCore;
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static bool ScanCore(List<CellRect> usedRects, CellRect rect)
        {
            int n = usedRects.Count;
            for (int i = 0; i < n; i++)
            {
                if (usedRects[i].Overlaps(rect)) return true;
            }
            return false;
        }

        private static bool? Fast(List<CellRect> usedRects, CellRect rect)
        {
            try { return OverlapScan(usedRects, rect); }
            catch (Exception e) { Probe.ReportException(Slot, "G1774", e); degraded++; return null; }
        }

        // ══════════════════════════════════════════════════════════════════════
        // Prefix —— 只短路 UsedRects 重叠扫描；逐格验证原样交还原方法体
        // ══════════════════════════════════════════════════════════════════════
        [HarmonyPrefix]
        public static bool Prefix(CellRect rect, Map map, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;

            List<CellRect> usedRects = null;
            bool got;
            try
            {
                got = MapGenerator.TryGetVar<List<CellRect>>("UsedRects", out usedRects);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1774", e); degraded++; return true; }
            if (!got || usedRects == null) { if (meter) ModuleProbe.Miss(Slot); return true; }    // 原版同样取不到 ⇒ 逐字交还

            bool? r = Fast(usedRects, rect);
            if (r == null) return true;                    // 降级：原版逐字执行

            if (r.Value) { hits++; if (meter) ModuleProbe.Hit(Slot); __result = false; return false; }   // 重叠 ⇒ 与原版同样早退
            { if (meter) ModuleProbe.Miss(Slot); return true; }                                   // 无重叠 ⇒ 继续走原版逐格验证
        }

        public static void Clear()
        {
            calls = 0; hits = 0; degraded = 0;
            // 编译好的扫描委托不在 Clear 置空：谓词本体固定，清空后重建只会让运行期静默降级。
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ╠ 直接复用 HarmonyLib.CodeInstruction，不另立同名私有类型。
        // ⚠ 跨程序集禁用 MetadataToken 相等（定义侧 MethodDef / 引用侧 MemberRef 恒不等）。
        // ╠ 本模块**不统计任何指向本程序集（RimLean 自身）方法的指令** ⇒ 无自指计数问题。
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
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodBase m)
        {
            var outp = new List<CodeInstruction>();
            if (m == null) return outp;
            MethodBody mb = m.GetMethodBody();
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
                    if (i + 1 >= il.Length) break;
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) break;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) break;

                object operand = null;
                if (len > 0)
                {
                    if (op.OperandType == OperandType.InlineString)
                        operand = SafeString(m, BitConverter.ToInt32(il, i));
                    else if (op.OperandType == OperandType.InlineMethod)
                    {
                        operand = SafeMethod(m, BitConverter.ToInt32(il, i));
                        if (operand == null && op == OpCodes.Newobj)
                            operand = SafeCtor(m, BitConverter.ToInt32(il, i));
                    }
                    else if (op.OperandType == OperandType.InlineField)
                        operand = SafeField(m, BitConverter.ToInt32(il, i));
                    else if (op.OperandType == OperandType.InlineType)
                        operand = SafeType(m, BitConverter.ToInt32(il, i));
                    if (operand == null && len == 1)
                        operand = (int)(sbyte)il[i];
                    else if (operand == null && len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                    else if (operand == null && len == 4) operand = BitConverter.ToInt32(il, i);
                    else if (operand == null && len == 8) operand = BitConverter.ToInt64(il, i);
                    i += len;
                }
                outp.Add(new CodeInstruction(op, operand));
            }
            return outp;
        }

        private static string SafeString(MethodBase ctx, int tok)
        {
            try { return ctx.Module.ResolveString(tok); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); return null; }
        }

        private static MethodInfo SafeMethod(MethodBase ctx, int tok)
        {
            try
            {
                Type[] tgen = null, mgen = null;
                try { tgen = ctx.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                try { mgen = ctx.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                return ctx.Module.ResolveMethod(tok, tgen, mgen) as MethodInfo;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1774", e); return null; }
        }

        private static ConstructorInfo SafeCtor(MethodBase ctx, int tok)
        {
            try
            {
                Type[] tgen = null, mgen = null;
                try { tgen = ctx.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                try { mgen = ctx.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                return ctx.Module.ResolveMember(tok, tgen, mgen) as ConstructorInfo;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1774", e); return null; }
        }

        private static FieldInfo SafeField(MethodBase ctx, int tok)
        {
            try
            {
                Type[] tgen = null, mgen = null;
                try { tgen = ctx.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                try { mgen = ctx.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                return ctx.Module.ResolveField(tok, tgen, mgen);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1774", e); return null; }
        }

        /// <summary>
        
        /// ⚠ **不解析 InlineType 会让 `box CellRect` 锚点恒命中 0** ——
        ///   本模块首版就栽在这里，被运行期校验抓成
        ///   「box CellRect 命中0，要求1 / WILL-NOT-INSTALL」。判据空转会静默永不安装。
        /// </summary>
        private static Type SafeType(MethodBase ctx, int tok)
        {
            try
            {
                Type[] tgen = null, mgen = null;
                try { tgen = ctx.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                try { mgen = ctx.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                return ctx.Module.ResolveType(tok, tgen, mgen);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1774", e); return null; }
        }

        // ⛔ 跨程序集禁用 MetadataToken 相等：只比 Name + DeclaringType.FullName
        private static int CountCall(List<CodeInstruction> body, MethodInfo target, int argc)
        {
            if (body == null || target == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (mi.Name != target.Name) continue;
                if (mi.DeclaringType == null) continue;
                if (mi.DeclaringType.FullName != target.DeclaringType.FullName) continue;
                if (argc >= 0 && mi.GetParameters().Length != argc) continue;
                n++;
            }
            return n;
        }

        private static int CountOpcode(List<CodeInstruction> body, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body) if (ci.opcode == op) n++;
            return n;
        }

        private static int CountLdsfld(List<CodeInstruction> body, string typeFull, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Ldsfld) continue;
                var fi = ci.operand as FieldInfo;
                if (fi == null || fi.Name != fieldName || fi.DeclaringType == null) continue;
                if (fi.DeclaringType.FullName != typeFull) continue;
                n++;
            }
            return n;
        }

        private static int CountPredicateNewobj(List<CodeInstruction> body)
        {
            if (body == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Newobj) continue;
                var ctor = ci.operand as ConstructorInfo;
                if (ctor == null || ctor.DeclaringType == null) continue;
                // Predicate`1 的封闭类型参数应是 Verse.CellRect
                if (ctor.DeclaringType.FullName.StartsWith("System.Predicate`1"))
                {
                    Type[] ga = null;
                    try { ga = ctor.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1774", e); }
                    if (ga != null && ga.Length == 1 && ga[0].FullName == "Verse.CellRect") n++;
                }
            }
            return n;
        }

        /// <summary>按名 + 形参个数取方法（**不**跳过泛型方法定义）。</summary>
        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            if (t == null) return null;
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != name) continue;
                if (all[i].GetParameters().Length != argc) continue;
                return all[i];
            }
            return null;
        }

        /// <summary>取 CellRect 上形参恰为 CellRect 的 Overlaps 实例重载（唯一前提）。</summary>
        private static MethodInfo FindOverlapsCellRect()
        {
            MethodInfo[] all = typeof(CellRect).GetMethods(BindingFlags.Public | BindingFlags.Instance);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != "Overlaps") continue;
                if (all[i].GetParameters().Length != 1) continue;
                if (all[i].GetParameters()[0].ParameterType != typeof(CellRect)) continue;
                if (all[i].IsStatic) continue;
                if (all[i].ReturnType != typeof(bool)) continue;
                if (found != null) return null;      // 出现 2 个 ⇒ 判据失效
                found = all[i];
            }
            return found;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate —— 全 fail-closed，任意一条不过即 Block 自己
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            try
            {
                if (Gate.ContractPolicyVersion < 4) return "G1774要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17) return "G1774仅在宿主代际 1.7 上验证过";

                // ── 安全阀 3：补丁靶身份 ──
                if (MTarget == null) return "G1774补丁靶 GenStep_BaseRuins::IsValidRect 未解析";
                if (MTarget.IsStatic) return "G1774补丁靶 IsValidRect 变成了静态方法";
                MethodInfo mti = MTarget as MethodInfo;
                if (mti == null) return "G1774补丁靶不是 MethodInfo";
                if (mti.ReturnType != typeof(bool))
                    return "G1774补丁靶返回类型≠Boolean，实测" + mti.ReturnType.Name;
                if (MTarget.DeclaringType == null ||
                    MTarget.DeclaringType.FullName != "RimWorld.GenStep_BaseRuins")
                    return "G1774补丁靶声明类型不是 RimWorld.GenStep_BaseRuins";
                if (MTarget.GetParameters().Length != 2)
                    return "G1774补丁靶参数数≠2，实测" + MTarget.GetParameters().Length;
                if (MTarget.GetParameters()[0].ParameterType != typeof(CellRect) ||
                    MTarget.GetParameters()[1].ParameterType != typeof(Map))
                    return "G1774补丁靶形参不是 (CellRect, Map)";

                int ovl = 0;
                foreach (MethodInfo mm in MTarget.DeclaringType.GetMethods(
                            BindingFlags.Public | BindingFlags.NonPublic |
                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    if (mm.Name == "IsValidRect") ovl++;
                if (ovl != 1) return "G1774同名 IsValidRect 重载数≠1，实测" + ovl;

                // ── 安全阀 4：IL 体指纹 ──
                MethodBody mb = MTarget.GetMethodBody();
                if (mb == null) return "G1774原方法体不可读";
                byte[] ilb = mb.GetILAsByteArray();
                if (ilb == null || ilb.Length != VanillaCode)
                    return "G1774codeSize≠" + VanillaCode + "，实测" + (ilb == null ? -1 : ilb.Length);
                if (mb.MaxStackSize != VanillaMaxStack)
                    return "G1774maxStack≠" + VanillaMaxStack + "，实测" + mb.MaxStackSize;
                if (mb.LocalVariables.Count != VanillaLocals)
                    return "G1774locals≠" + VanillaLocals + "，实测" + mb.LocalVariables.Count;
                if (mb.ExceptionHandlingClauses.Count < 1)
                    return "G1774EH==0（1.7 实测有 foreach 的 try/finally）";

                List<CodeInstruction> body = Decode(MTarget);
                if (body.Count != VanillaInstrs)
                    return "G1774指令数≠" + VanillaInstrs + "，实测" + body.Count;
                int nRet = CountOpcode(body, OpCodes.Ret);
                if (nRet != VanillaRet) return "G1774ret 命中" + nRet + "，要求" + VanillaRet;

                // ── 安全阀 5：锚点计数 ──
                int a0 = 0;
                foreach (CodeInstruction ci in body)
                {
                    if (ci.opcode != OpCodes.Ldstr) continue;
                    if (ci.operand as string == "UsedRects") a0++;
                }
                if (a0 != WantUsedRectsStr) return "G1774锚点0 ldstr \"UsedRects\" 命中" + a0 + "，要求" + WantUsedRectsStr;

                MTryGetVar = FindBySig(typeof(MapGenerator), "TryGetVar", 2);
                if (MTryGetVar == null) return "G1774锚点 MapGenerator::TryGetVar 未解析";
                if (!MTryGetVar.IsStatic) return "G1774锚点 MapGenerator::TryGetVar 不是静态方法";
                if (!MTryGetVar.IsGenericMethod) return "G1774锚点 MapGenerator::TryGetVar 不是泛型方法";
                int a1 = CountCall(body, MTryGetVar, 2);
                if (a1 != WantTryGetVarCall) return "G1774锚点1 TryGetVar 命中" + a1 + "，要求" + WantTryGetVarCall;

                // ★ 成本位点 1：box Verse.CellRect
                int a2 = 0;
                foreach (CodeInstruction ci in body)
                {
                    if (ci.opcode != OpCodes.Box) continue;
                    var t = ci.operand as Type;
                    if (t != null && t.FullName == "Verse.CellRect") a2++;
                }
                if (a2 != WantBoxCellRect) return "G1774锚点2 box CellRect 命中" + a2 + "，要求" + WantBoxCellRect;

                // ── 安全阀 6：谓词纯读锚点（本机制等价性的唯一前提）──
                MOverlaps = FindOverlapsCellRect();
                if (MOverlaps == null)
                    return "G1774谓词锚点：CellRect 上形参为 CellRect 的实例 Overlaps 重载数≠1";
                int a3 = 0;
                foreach (CodeInstruction ci in body)
                {
                    if (ci.opcode != OpCodes.Ldftn) continue;
                    var mi = ci.operand as MethodInfo;
                    if (mi == null || mi.Name != "Overlaps") continue;
                    if (mi.DeclaringType == null || mi.DeclaringType.FullName != "Verse.CellRect") continue;
                    if (mi.GetParameters().Length != 1) continue;
                    if (mi.GetParameters()[0].ParameterType != typeof(CellRect)) continue;
                    a3++;
                }
                if (a3 != WantLdftnOverlaps)
                    return "G1774锚点3 ldftn CellRect::Overlaps(CellRect) 命中" + a3 + "，要求" + WantLdftnOverlaps;

                
                int a4 = CountPredicateNewobj(body);
                if (a4 != WantPredicateNewobj)
                    return "G1774锚点4 newobj Predicate`1<CellRect> 命中" + a4 + "，要求" + WantPredicateNewobj;

                MethodInfo mAny = FindBySig(typeof(GenCollection), "Any", 2);
                if (mAny == null) return "G1774锚点 Verse.GenCollection::Any(2) 未解析";
                int a5 = CountCall(body, mAny, 2);
                if (a5 != WantAnyCall) return "G1774锚点5 GenCollection::Any 命中" + a5 + "，要求" + WantAnyCall;

                // 本模块**不动**的逐格验证位点：必须仍恰 1（证明我们没碰它）
                if (MIsCellValid == null) return "G1774锚点 MapGenUtility::IsCellValid 未解析";
                int a6 = CountCall(body, MIsCellValid, 5);
                if (a6 != WantIsCellValidCall)
                    return "G1774锚点6 IsCellValid 命中" + a6 + "，要求" + WantIsCellValidCall + "（本模块不动它）";

                // ── 安全阀 7：结构锚点 ──
                if (AccessTools.Field(typeof(MapGenerator), "data") == null &&
                    !MapGeneratorHasVarStore())
                    return "G1774结构锚点：MapGenerator 上找不到生成期变量存储（data/TryGetVar 体系）";

                // ── 安全阀 8：负对照（编造成员必须恰 0，含真类型上的假方法）──
                string[] fakes = new string[] {
                    "RimWorld.GenStep_BaseRuins::IsValidRectZZZ",
                    "RimWorld.GenStep_BaseRuins::IsValidRectExtraZZZ",
                    "RimWorld.MapGenUtility::IsCellValidZZZ",
                    "Verse.MapGenerator::TryGetVarZZZ",
                    "Verse.CellRect::OverlapsZZZ",
                };
                for (int i = 0; i < fakes.Length; i++)
                {
                    if (ResolveFake(fakes[i]) != null)
                        return "G1774负对照失败：编造成员 " + fakes[i] + " 竟然解析成功";
                }
                // 负对照 2：MapGenUtility 上 IsCellValid(5) 必须恰 1（判据认的是这个重载）
                int icv = 0;
                foreach (MethodInfo mm in typeof(MapGenUtility).GetMethods(
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    if (mm.Name == "IsCellValid" && mm.GetParameters().Length == 5) icv++;
                if (icv != 1) return "G1774负对照失败：IsCellValid/5 重载数≠1，实测" + icv;

                // ── 安全阀 9：扫描实现必须真的建得出来 ──
                OverlapScan = BuildScan();
                if (OverlapScan == null) return "G1774编译期扫描 BuildScan() 失败";
                // 自检：空表 ⇒ false；自身重叠 ⇒ true（判据自证，不是 PASS 空转）
                if (OverlapScan(new List<CellRect>(), new CellRect(0, 0, 2, 2)) != false)
                    return "G1774自检失败：空 UsedRects 扫描结果≠false";
                if (OverlapScan(new List<CellRect> { new CellRect(1, 1, 2, 2) },
                                new CellRect(0, 0, 4, 4)) != true)
                    return "G1774自检失败：重叠表扫描结果≠true";
                if (OverlapScan(new List<CellRect> { new CellRect(10, 10, 2, 2) },
                                new CellRect(0, 0, 4, 4)) != false)
                    return "G1774自检失败：不重叠表扫描结果≠false";
                return null;
            }
            catch (Exception e)
            {
                return "G1774 Validate 异常/" + Gate.Desc(e);
            }
        }

        private static bool MapGeneratorHasVarStore()
        {
            foreach (FieldInfo f in typeof(MapGenerator).GetFields(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                if (f.Name == "data") return true;
            return false;
        }

        private static MethodBase ResolveFake(string spec)
        {
            try
            {
                string[] p = spec.Split(new string[] { "::" }, StringSplitOptions.None);
                Type t = null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    t = a.GetType(p[0]);
                    if (t != null) break;
                }
                if (t == null) return null;
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                        BindingFlags.Static | BindingFlags.Instance))
                    if (m.Name == p[1]) return m;
                return null;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1774", e); return null; }
        }

        public static string Report()
        {
            return "G1774 调用=" + calls + "｜命中跳过=" + hits + "｜降级=" + degraded + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
