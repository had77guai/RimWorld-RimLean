using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    // ｜批 B39 / D12.1 维内第 1 片
    //
    // 本模块消除的**成本本体**：`Verse.DirectXmlCrossRefLoader::RegisterObjectWantsCrossRef`
    
    // `wanter.GetType().GetField(fieldName, …)` 的**无缓存反射查找**。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll，1.7）──
    
    //     正对照 Verse.Pawn::ExposeData 解出 659 条（期望 >100，clean=True）；
    //     负对照 4 个编造成员名命中 **0**；正对照配对（真名确实可见）4/4；
    //     全程序集覆盖 Assembly-CSharp：methods=91,613 / walked=90,634 / instructions=2,337,631 /
    
    //     ⚠ 该组数字与 G1834 在同一宿主上的自证数字**逐个相等** ⇒ 跨仪器交叉一致。
    //   三个同名重载 1.7 实测（clean=True 全部）：
    
    
    
    //   逐指令：
    
    
    
    
    
    
    
    //                                                       ← 本模块唯一改写点，**恰好 1 处**
    //     #0  **零处** Type::GetField —— 既有判断「IL 生成路径虽传 FieldInfo 避开」在 1.7 成立。
    
    //
    // ── 为什么按 (Type 实例, 字段名, BindingFlags) 记忆化是**恒等**的（本模块唯一的正确性支点）──
    //   `Type.GetField(name, flags)` 是 (已加载 Type 的元数据, name, flags) 的**纯函数**。
    //   · **.NET 无法给一个已加载的 Type 增删字段**：字段集在类型装载时即固定，
    //     `System.Reflection.Emit` 产生的是**新** Type 对象，不是往既有对象上加字段。
    //   · 程序集被卸载并重新装载（mod DLL 热重载）时，同名类型得到的是**新 Type 实例**；
    //     本缓存以 **Type 对象引用**为键 ⇒ 新实例必然未命中 ⇒ 不会读到旧值。
    //     泛型封闭实例（`Foo<Bar>`）亦按其**具体 Type 对象**分键，不同实例互不串味。
    //   ⇒ **不可能返回过期值。**（与 G1834 依赖「列表实例引用 + Count」的支点同类，但本条更强：
    //     这里连「原地改内容」的场景都不存在。）
    //   ⚠ 已声明的残余假设（写入合同）：若有 mod 用 `TypeDelegator` 之类**包装器**充当
    //     `wanter.GetType()` 的返回值并让其 `GetField` 语义与被包装类型不同，本模块会照其首查结果缓存。
    //     原版 1.7 与本模块全程序集检索范围内**无此写法**（注册点 1.7 实读全部是
    
    //
    
    
    
    
    
    
    
    //   的 DeepProfiler 段标注、值类型误用的插值报错分支（`Cannot use value types for object cross
    //   reference. …`，逐字保留）、`WantedRefForObject::.ctor` 与 `wantedRefs.Add` 均未触碰。
    //
    // ── R4 生效性核对 ──
    //   本机制**不含任何时间窗口 / 节奏门 / 计数门**：缓存键是 (Type 实例, 字段名, BindingFlags)，
    //   由**调用参数**本身决定 ⇒ 与游戏 tick 节奏完全解耦，不存在「窗口 < 节奏 ⇒ 一次都不触发」
    
    //   且每个 Def 类对每个字段反复注册 ⇒ 第 2 次起全部命中。
    //
    // ── R3 安全阀 ──
    //   · Validate() 十一道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · Transpiler 内**命中数 ≠ 1 ⇒ 原样返回指令流**（NOP 放行，成本复现），并 Block 自己。
    //   · 改写过程中任何异常 ⇒ 记故障并原样返回（fail-closed）。
    //   · 替换体内部：name 为 null ⇒ 直接回原版 `GetField`（保住 ArgumentNullException 原样抛出）。
    [LeanModule("G1846", "跨引用注册 string 变体每条重做无缓存 GetField 反射，按 Type 实例+字段名+BindingFlags 记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G1846
    {
        public static ModuleState State;
        public const string ContractId = "G1846.D12.1.crossref-getfield-memo.v1";

        public const string ContractDescription =
            "本模块消除所点名条目的**那一段**成本\n" +
            "**`Verse.DirectXmlCrossRefLoader::RegisterObjectWantsCrossRef` 的两个 string 变体，\n" +
            "对每一条跨引用注册都重做一次 `wanter.GetType.GetField(fieldName, …)` 的无缓存反射查找。**\n" +
            "  · 1.7 实读：#1 `(object,string,string,string,string,Type)` 76 条 / 220 B，\n" +
            "    IL `callvirt Type::GetField(fieldName, 52)`；\n" +
            "    #2 `(object,string,XmlNode,string,string,Type)` 97 条 / 268 B，\n" +
            "    IL `callvirt Type::GetField(fieldName)`（1 参，默认 Public|Instance|Static）。\n" +
            "    两个变体**各自恰好 1 处**改写点；同名第三个重载 #0 `(object,FieldInfo,…)` 实读**零处** GetField。\n" +
            "  · 本模块把这一次反射换成按 **(Type 实例, 字段名, BindingFlags)** 的记忆化查询；\n" +
            "    命中即返回首查所得的同一个 FieldInfo，未命中才回落真反射。\n" +
            "\n" +
            "覆盖条目（**本段只列真正证明全覆盖的条目**）\n" +
            "  · **（空）** —— 本模块**未使任何条目达到全覆盖**。理由见下面「部分覆盖」段。\n" +
            "    按部分覆盖判据，在项目记录中记「**尚未处理**」。\n" +
            "\n" +
            "部分覆盖（⚠ **以下不计入上面那段「覆盖条目」**，项目记录中记「尚未处理」）\n" +
            "  · 共点名 4 个方法，本模块只消掉其中 1 个的成本本体\n" +
            "    - `RegisterObjectWantsCrossRef` —— **已消**（无缓存 GetField 反射，本模块唯一机制）；\n" +
            "    - `ResolveAllWantedCrossReferences` —— **未消**。1.7 实读 51 条 / 167 B\n" +
            "      IL-IL 先 `volatile.` 写 DeepProfiler.enabled=false，IL 调\n" +
            "      `GenThreading::ParallelForEach(wantedRefs, …, -1)`（**第三参实读 ldc.i4.m1 = -1**），\n" +
            "      随后 IL-IL **串行** foreach 逐条 `WantedRef::Apply`，末尾 RemoveAll。\n" +
            "      点名的「解析段并行但 Apply 串行」属实，而**串行 Apply 是就地改写 def 字段的本体**、\n" +
            "      按等价性要求属改变语义不做；且该目标方法**已由 N9 负责**（resolved-targets.tsv 实证\n" +
            "      N9 → Verse.DirectXmlCrossRefLoader::ResolveAllWantedCrossReferences）\n" +
            "      ⇒ 按避免目标重叠的原则**不在同一目标方法上新建第二套机制**，本模块**不碰**它；\n" +
            "    - `GenThreading::ParallelForEach` —— 是 Verse 全局并行原语（跨面共享），\n" +
            "      本条点名的成本不在它身上，本模块**不碰**；\n" +
            "    - `GenDefDatabase::GetDefSilentFail` —— 只说它「有委托缓存但每次调用过一道\n" +
            "      lock+字典查」，1.7 实读 48 条 / 135 B，属委托缓存命中路径的固定开销，\n" +
            "      **无可消的重复求值**，本模块**未对它做任何机制**。\n" +
            "    ⇒ 4 条点名路径 3 条未消除 ⇒ **部分覆盖，记「尚未处理」，不记已修复。**\n" +
            "\n" +
            "行为差异面（逐字）\n" +
            "  · **玩家可见结果完全不变**：缓存返回的就是首查时 `Type.GetField` 返回的那一个\n" +
            "    `FieldInfo`（值语义的字段描述符）；下游 `WantedRefForObject::.ctor` 与之后的\n" +
            "    `WantedRef::Apply` 看到的字段对象与反射直查**逐位相同**。\n" +
            "  · **随机数流不变**：本模块新增的代码路径里**零个 `Rand` 调用**，\n" +
            "    也不跳过任何原版 `Rand` ⇒ 世界种子下加载结果相同。\n" +
            "  · **日志不变**：值类型误用分支的插值报错串（`Cannot use value types for object cross\n" +
            "    reference. …`，逐字）由 DeepProfiler 段包裹的**原指令流**产出，本模块一个字节都没改；\n" +
            "    DeepProfiler 的 `ldstr \"RegisterObjectWantsCrossRef (object,string,string)\"` 等段标注\n" +
            "    同样原样保留 ⇒ **DeepProfiler 输出逐条不变**。\n" +
            "  · **查不到字段（GetField 返回 null）的情形照旧**：`null` 会被一并记忆化并原样返回，\n" +
            "    `WantedRefForObject` 仍拿到 `null` 形参，与原版逐位一致。\n" +
            "  · **内存**：新增一张 `Dictionary<FieldKey,FieldInfo>`（256 起），键数 = 实际出现过的\n" +
            "    (类型 × 字段名 × 标志) 组合数，**只增不减**（该面是一次性加载期，键空间有界）。\n" +
            "  · **线程**：本工程 `build-17.rsp` 未引用 `System.Collections.Concurrent`（G682/G672 已留档），\n" +
            "    故用**单一 `lock` 守卫的 `Dictionary`** 取代 ConcurrentDictionary：无竞争锁约 20ns，\n" +
            "    仍比一次 `Type.GetField` 反射低一到两个数量级；多线程逐条注册下**不会读到写坏的表**。\n" +
            "  · ⚠ **已声明的残余假设**：见上方「按 Type 实例记忆化是恒等的」段的 TypeDelegator 一条。\n" +
            "安全阀\n" +
            "  · Validate 十一道锚点（目标解析且两个签名逐个核验 / 各自 IL 干净落尾 /\n" +
            "    指令数 76 与 97 / codeSize 220 与 268 / 两个目标方法各恰 1 处 `Type::GetField` 且元数分别 2 与 1 /\n" +
            "    **负锚点：FieldInfo 重载实读 0 处 GetField** / 两个替换体方法必须存在且签名逐字正确 /\n" +
            "    负对照 4 个编造成员名必须解析为 0 / 正对照配对真名必须可见），任一不过 ⇒ 非 null\n" +
            "    ⇒ Gate Block，**永不安装**；\n" +
            "  · Transpiler 命中数 ≠ 1 ⇒ **原样返回指令流**（NOP 放行，成本复现）+ Block 自己；\n" +
            "  · 替换体：name 为 null ⇒ 直接回原版 `GetField`；任何异常 ⇒ 记故障并回原版反射。\n" +
            "挂载点（两个，Targets 如实返回，供 b27 冲突检查按真实身份比对）\n" +
            "  1. Verse.DirectXmlCrossRefLoader::RegisterObjectWantsCrossRef\n" +
            "     (System.Object, System.String, System.String, System.String, System.String, System.Type)\n" +
            "     —— 把 IL 的 `callvirt Type::GetField(string,BindingFlags)` 换成记忆化查询（同宽同栈型）。\n" +
            "  2. Verse.DirectXmlCrossRefLoader::RegisterObjectWantsCrossRef\n" +
            "     (System.Object, System.String, System.Xml.XmlNode, System.String, System.String, System.Type)\n" +
            "     —— 把 IL 的 `callvirt Type::GetField(string)` 换成记忆化查询（同宽同栈型）。\n" +
            "⚠ 目标重叠声明：本模块**不碰** `Verse.DirectXmlCrossRefLoader::ResolveAllWantedCrossReferences`\n" +
            "  （已由 **N9** 负责）、`Verse.LoadedModManager::ParseAndProcessXML`（已由 **R18** 负责）、\n" +
            "  `Verse.LoadedModManager::ApplyPatches`（已由 **R18** 负责）、\n" +
            "  `RimWorld.GenLabel::ClearCache`（已由 **G494** 负责）、\n" +
            "  `Verse.GenTypes::IsMethodOverriden` / `Verse.GenTypes::ClearCache`（已由 **G07** 负责），\n" +
            "  也**不碰** `Verse.GenThreading::ParallelForEach` / `Verse.GenThreading::SliceWork`\n" +
            "  （Verse 全局并行原语，跨面共享）。上述归属均以 `build\\resolved-targets.tsv`\n" +
            "  （运行期真值，434 行）逐行核对。";

        // ── 1.7 实测指纹（毒丸对照只改这里）─────────────────────────────────────
        private const int VarStrInstrs = 76;      
        private const int VarStrCodeSize = 220;   // 1.7 实测 220 字节
        private const int VarXmlInstrs = 97;      
        private const int VarXmlCodeSize = 268;   // 1.7 实测 268 字节
        private const int FieldInfoOverloadInstrs = 58;  // #0 (object,FieldInfo,…) 负锚点
        private const int FieldInfoOverloadCodeSize = 188;
        private static readonly int GetFieldBindingFlags = 52;   

        // ── 记忆化表 ──────────────────────────────────────────────────────────
        /// <summary>缓存键：(Type **实例**引用, 字段名, BindingFlags)。Type 实例入键是失效正确性的支点。</summary>
        private struct FieldKey : IEquatable<FieldKey>
        {
            public readonly Type Type;
            public readonly string Name;
            public readonly int Flags;
            public FieldKey(Type t, string n, int f) { Type = t; Name = n; Flags = f; }
            public bool Equals(FieldKey o)
            {
                return ReferenceEquals(Type, o.Type) && Flags == o.Flags && string.Equals(Name, o.Name, StringComparison.Ordinal);
            }
            public override bool Equals(object o) { return (o is FieldKey) && Equals((FieldKey)o); }
            public override int GetHashCode()
            {
                int h = (Type != null) ? Type.GetHashCode() : 0;
                h = (h * 397) ^ (Name != null ? Name.GetHashCode() : 0);
                h = (h * 397) ^ Flags;
                return h;
            }
        }

        // ⚠ 不用 ConcurrentDictionary：本工程 `build-17.rsp` 的引用集里**没有**
        //   `System.Collections.Concurrent.dll`（G682 / G672 两个模块已各自踩过并留档），
        //   用了直接 CS0246 编不过。⇒ 改用 `Dictionary` + 单一 `lock` 守卫。
        //   无竞争锁约 20ns，仍比一次 `Type.GetField` 反射（数百 ns ~ 数 µs）低一到两个数量级。
        private static Dictionary<FieldKey, FieldInfo> cache =
            new Dictionary<FieldKey, FieldInfo>(256);
        private static readonly object cacheLock = new object();

        private static long lookups, hits, misses, faults;
        // ★ RimLean 探针：Slot=manifest行号(217)；打点见Memo（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。（T21 2B 订正：常量 217 为真值）
        private const int Slot = 217;
        private static MethodBase cachedA, cachedB;
        private static MethodInfo helperFlags, helperDefault;
        private static MethodInfo mGetFieldFlags, mGetFieldDefault;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear()
        {
            lock (cacheLock) { cache = new Dictionary<FieldKey, FieldInfo>(256); }
            lookups = hits = misses = faults = 0;
        }

        // T21 2B 口径：尾追加与 Report() 同款槽段使细行/导出对账；name==null 旁路直呼 GetField 不计 lookups/槽（保留 ArgumentNullException 语义，只登记不改行为）。
        public static string Diagnostics()
        {
            int n;
            lock (cacheLock) { n = cache != null ? cache.Count : 0; }
            return "G1846 缓存查询=" + lookups + "｜命中=" + hits + "｜未命中回落真反射=" + misses +
                   "｜故障=" + faults + "｜键数=" + n +
                   "｜指令数指纹 " + VarStrInstrs + "/" + VarXmlInstrs +
                   "｜codeSize 指纹 " + VarStrCodeSize + "/" + VarXmlCodeSize +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        // ── 记忆化核心：命中即返回首查所得的同一个 FieldInfo（未命中才回落真反射）────────
        //   入参 method 供两个替换体按元数分派；flags==-1 是「1 参 GetField 形式」的保留位。
        private static FieldInfo Memo(Type t, string name, int flags)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            lookups++;
            FieldKey k = new FieldKey(t, name, flags);
            lock (cacheLock)
            {
                FieldInfo fi;
                if (cache.TryGetValue(k, out fi)) { hits++; if (meter) ModuleProbe.Hit(Slot); return fi; }   // 含 null 值（字段不存在）也算命中
                fi = (flags == -1) ? t.GetField(name) : t.GetField(name, (BindingFlags)flags);
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                // Dictionary 允许 null **值**（禁的只是 null 键），故「查不到」也能被记住。
                cache[k] = fi;
                return fi;
            }
        }

        
        /// <summary>
        
        
        /// </summary>
        public static FieldInfo LookupFlags(Type t, string name, int flags)
        {
            try
            {
                // ⚠ name 为 null 时**绕开缓存**直呼原版，保住原版抛 ArgumentNullException 的行为不变。
                if (t == null) throw new NullReferenceException();   
                if (name == null) return t.GetField(name, (BindingFlags)flags);   // 绕开缓存：保住原版 ArgumentNullException
                return Memo(t, name, flags);
            }
            catch (Exception e)
            {
                faults++;
                if (State != null && State.Reason != null && State.Reason.Length == 0)
                    State.Reason = "G1846 LookupFlags 故障/" + Gate.Desc(e);
                try { return t.GetField(name, (BindingFlags)flags); } catch (Exception ex) { Probe.ReportException(Slot, "G1846", ex); return null; }   // fail-closed：回原版反射
            }
        }

        /// <summary>
        
        
        /// </summary>
        public static FieldInfo LookupDefault(Type t, string name)
        {
            try
            {
                if (t == null) throw new NullReferenceException();   
                if (name == null) return t.GetField(name);
                return Memo(t, name, -1);            // -1 = 「1 参 GetField 形式」的保留位，不与 52 撞键
            }
            catch (Exception e)
            {
                faults++;
                if (State != null && State.Reason != null && State.Reason.Length == 0)
                    State.Reason = "G1846 LookupDefault 故障/" + Gate.Desc(e);
                try { return t.GetField(name); } catch (Exception ex) { Probe.ReportException(Slot, "G1846", ex); return null; }
            }
        }

        // ── 目标方法 ────────────────────────────────────────────────────────────────
        private const string DXL = "Verse.DirectXmlCrossRefLoader";

        public static MethodBase[] Targets()
        {
            if (cachedA != null && cachedB != null)
                return new MethodBase[] { cachedA, cachedB };
            cachedA = null; cachedB = null;
            try
            {
                Type dxl = AccessTools.TypeByName(DXL);
                if (dxl == null) return new MethodBase[0];
                MethodInfo a = AccessTools.Method(dxl, "RegisterObjectWantsCrossRef",
                    new Type[] { typeof(object), typeof(string), typeof(string), typeof(string), typeof(string), typeof(Type) });
                MethodInfo b = AccessTools.Method(dxl, "RegisterObjectWantsCrossRef",
                    new Type[] { typeof(object), typeof(string), typeof(System.Xml.XmlNode), typeof(string), typeof(string), typeof(Type) });
                if (a != null) cachedA = a;
                if (b != null) cachedB = b;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1846 解析靶失败/" + Gate.Desc(ex);
                return new MethodBase[0];
            }
            var outp = new List<MethodBase>();
            if (cachedA != null) outp.Add(cachedA);
            if (cachedB != null) outp.Add(cachedB);
            return outp.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (helperFlags == null) helperFlags = AccessTools.Method(typeof(G1846), "LookupFlags",
                new Type[] { typeof(Type), typeof(string), typeof(int) });
            if (helperDefault == null) helperDefault = AccessTools.Method(typeof(G1846), "LookupDefault",
                new Type[] { typeof(Type), typeof(string) });
            if (helperFlags == null || helperDefault == null) return body;
            if (mGetFieldFlags == null) mGetFieldFlags = AccessTools.Method(typeof(Type), "GetField",
                new Type[] { typeof(string), typeof(BindingFlags) });
            if (mGetFieldDefault == null) mGetFieldDefault = AccessTools.Method(typeof(Type), "GetField",
                new Type[] { typeof(string) });
            if (mGetFieldFlags == null || mGetFieldDefault == null) return body;

            try
            {
                int nFlags = 0, nDefault = 0, atFlags = -1, atDefault = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction c = body[i];
                    if (IsGetFieldCall(c, true)) { nFlags++; atFlags = i; }
                    else if (IsGetFieldCall(c, false)) { nDefault++; atDefault = i; }
                }
                // ⚠ 两个重载各恰好一处；**多于一处即原样放行**（成本复现），不许"顺手多改"。
                if (nFlags + nDefault != 1) { IL.One(State, nFlags + nDefault); return body; }
                if (nFlags == 1)
                {
                    
                    // 的猜测形状。1.7（net10/Roslyn）实读为：
                    
                    
                    
                    // 与本模块 Validate() 锚点 6 的判据逐字同源（那段本来就是对的，只有转译器写错）。
                    if (atFlags < 2
                        || body[atFlags - 2].opcode != OpCodes.Ldarg_1
                        || body[atFlags - 1].opcode != OpCodes.Ldc_I4_S) { IL.One(State, 0); return body; }
                    IL.Redirect(body[atFlags], helperFlags);
                }
                else
                {
                    
                    
                    if (atDefault < 1 || body[atDefault - 1].opcode != OpCodes.Ldarg_1) { IL.One(State, 0); return body; }
                    IL.Redirect(body[atDefault], helperDefault);
                }
                if (State != null) State.Hits++;
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G1846.改写/" + Gate.Desc(e));
            }
            return body;
        }

        
        //   `Equals(c.operand, mGetFieldFlags)` 依赖两边解析出**同一个** MethodBase 对象；
        //   1.7 是 net10 宿主，Type 在 System.Private.CoreLib，跨程序集引用与 AccessTools 取到的实例
        //   不保证引用相等（G308 对泛型方法已实测过同类坑）。按 (DeclaringType, Name, 形参表) 认，
        //   语义等价且不依赖对象身份；认不出就返回 false ⇒ 上层计数为 0 ⇒ 原样放行并 Block（fail-closed）。
        private static bool IsGetFieldCall(CodeInstruction c, bool withFlags)
        {
            if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null || mi.Name != "GetField" || mi.DeclaringType != typeof(Type)) return false;
            ParameterInfo[] ps = mi.GetParameters();
            if (withFlags)
                return ps.Length == 2 && ps[1].ParameterType == typeof(BindingFlags);
            return ps.Length == 1;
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
                
                t[(int)op.Value & 0xFFFF] = op;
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
                if (b == 0xFE) { if (i + 1 >= il.Length) return outp; code = 0xFE00 | il[i + 1]; i += 2; }
                else { code = b; i += 1; }
                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) return outp;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) return outp;
                object operand = null;
                if (len == 4) operand = BitConverter.ToInt32(il, i);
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
        /// ⚠ **⛔ 绝不用 MetadataToken 相等做跨程序集判据**（定义侧 MethodDef / 引用侧 MemberRef 恒不等）。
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
            catch (Exception e) { Probe.ReportException(Slot, "G1846", e); return ""; }
        }

        private static int CountGetField(List<Ins> body, MethodBase ctx)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != OpCodes.Callvirt && body[i].Op != OpCodes.Call) continue;
                if (!(body[i].Operand is int)) continue;
                if (RenderMember(ctx, (int)body[i].Operand) == "System.Type::GetField") n++;
            }
            return n;
        }

        private static int CodeSize(MethodBase m)
        {
            if (m == null || m.GetMethodBody() == null) return -1;
            byte[] raw = m.GetMethodBody().GetILAsByteArray();
            return raw == null ? -1 : raw.Length;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate：十一道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            Type dxl = AccessTools.TypeByName(DXL);
            if (dxl == null) return "G1846 类型 " + DXL + " 未解析到 ⇒ 不装";

            const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic |
                                     BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

            MethodInfo a = AccessTools.Method(dxl, "RegisterObjectWantsCrossRef",
                new Type[] { typeof(object), typeof(string), typeof(string), typeof(string), typeof(string), typeof(Type) });
            MethodInfo b = AccessTools.Method(dxl, "RegisterObjectWantsCrossRef",
                new Type[] { typeof(object), typeof(string), typeof(System.Xml.XmlNode), typeof(string), typeof(string), typeof(Type) });
            MethodInfo f = AccessTools.Method(dxl, "RegisterObjectWantsCrossRef",
                new Type[] { typeof(object), typeof(FieldInfo), typeof(string), typeof(string), typeof(string), typeof(Type) });

            
            if (a == null || b == null) return "G1846 两个 string 重载未同时解析到 ⇒ 不装";
            if (!a.IsStatic || !b.IsStatic) return "G1846 string 重载非 static（1.7 实读为静态）⇒ 不装";
            if (a.ReturnType != typeof(void) || b.ReturnType != typeof(void))
                return "G1846 string 重载返回类型非 void ⇒ 不装";

            // 锚点 2：第三个 FieldInfo 重载必须存在（负锚点的对象）
            if (f == null) return "G1846 FieldInfo 重载缺失（负锚点对象）⇒ 不装";

            bool clean;
            List<Ins> ab = Decode(a, out clean);
            if (!clean) return "G1846 #1 IL 解码未干净落尾 ⇒ 不装";
            List<Ins> bb = Decode(b, out clean);
            if (!clean) return "G1846 #2 IL 解码未干净落尾 ⇒ 不装";

            // 锚点 3/4：指令数 + codeSize
            if (ab.Count != VarStrInstrs)
                return "G1846 #1 指令数=" + ab.Count + "，要求" + VarStrInstrs + "（1.7 实测 76）⇒ 不装";
            if (CodeSize(a) != VarStrCodeSize)
                return "G1846 #1 codeSize=" + CodeSize(a) + "，要求" + VarStrCodeSize + "（1.7 实测 220）⇒ 不装";
            if (bb.Count != VarXmlInstrs)
                return "G1846 #2 指令数=" + bb.Count + "，要求" + VarXmlInstrs + "（1.7 实测 97）⇒ 不装";
            if (CodeSize(b) != VarXmlCodeSize)
                return "G1846 #2 codeSize=" + CodeSize(b) + "，要求" + VarXmlCodeSize + "（1.7 实测 268）⇒ 不装";

            // 锚点 5：两个目标方法各恰好 1 处 Type::GetField —— 这是改写点的唯一性锚点
            int na = CountGetField(ab, a), nb = CountGetField(bb, b);
            if (na != 1)
                return "G1846 #1 体内 Type::GetField=" + na + "，要求恰好 1（改写点唯一性）⇒ 不装";
            if (nb != 1)
                return "G1846 #2 体内 Type::GetField=" + nb + "，要求恰好 1（改写点唯一性）⇒ 不装";

            
            //        —— 两个变体的绑定标志不同（52 vs 1 参默认），缓存键必须因此分开
            int at = -1;
            for (int i = 0; i < ab.Count; i++)
            {
                if (ab[i].Op == OpCodes.Callvirt || ab[i].Op == OpCodes.Call)
                    if (RenderMember(a, (int)ab[i].Operand) == "System.Type::GetField") { at = i; break; }
            }
            if (at < 2 || ab[at - 2].Op != OpCodes.Ldarg_1)
                return "G1846 #1 GetField 前不是 ldarg.1（字段名）⇒ 栈型与假定不符 ⇒ 不装";
            if (ab[at - 1].Op != OpCodes.Ldc_I4_S)
                return "G1846 #1 GetField 前不是 ldc.i4.s（绑定标志）⇒ 该重载改用 1 参形式，"
                     + "本模块的 LookupFlags 不适用 ⇒ 不装";
            if (!(ab[at - 1].Operand is int) || (int)ab[at - 1].Operand != GetFieldBindingFlags)
                return "G1846 #1 绑定标志=" + ab[at - 1].Operand + "，要求" + GetFieldBindingFlags
                     + "（1.7 实测 IL ldc.i4.s 52 = Public|NonPublic|Instance）⇒ 不装";
            
            int at2 = -1;
            for (int i = 0; i < bb.Count; i++)
            {
                if (bb[i].Op == OpCodes.Callvirt || bb[i].Op == OpCodes.Call)
                    if (RenderMember(b, (int)bb[i].Operand) == "System.Type::GetField") { at2 = i; break; }
            }
            if (at2 < 1 || bb[at2 - 1].Op != OpCodes.Ldarg_1)
                return "G1846 #2 GetField 前不是 ldarg.1（字段名）⇒ 栈型与假定不符 ⇒ 不装";

            // 锚点 7（负锚点）：FieldInfo 重载体内 **0 处** GetField
            //   —— 证明「IL 生成路径传 FieldInfo 避开反射」在 1.7 成立，也证明我没有漏掉第三个成本点
            bool fclean;
            List<Ins> fb = Decode(f, out fclean);
            if (!fclean) return "G1846 #0(FieldInfo) IL 解码未干净落尾 ⇒ 不装";
            if (fb.Count != FieldInfoOverloadInstrs)
                return "G1846 #0 指令数=" + fb.Count + "，要求" + FieldInfoOverloadInstrs + "（1.7 实测 58）⇒ 不装";
            if (CodeSize(f) != FieldInfoOverloadCodeSize)
                return "G1846 #0 codeSize=" + CodeSize(f) + "，要求" + FieldInfoOverloadCodeSize + "（1.7 实测 188）⇒ 不装";
            int nf = CountGetField(fb, f);
            if (nf != 0)
                return "G1846 #0(FieldInfo 重载) 体内 Type::GetField=" + nf + "，要求 0"
                     + "（既有判断『IL 生成路径虽传 FieldInfo 避开』在 1.7 已不成立 ⇒ 成本面判断需重做）⇒ 不装";

            // 锚点 8：两个替换体必须存在且签名逐字正确，否则改写后的 call 指向空气（G252 的教训）
            if (AccessTools.Method(typeof(G1846), "LookupFlags",
                    new Type[] { typeof(Type), typeof(string), typeof(int) }) == null)
                return "G1846 替换体 LookupFlags(Type,string,int) 缺失（改写后的 call 会指向空气）";
            if (AccessTools.Method(typeof(G1846), "LookupDefault",
                    new Type[] { typeof(Type), typeof(string) }) == null)
                return "G1846 替换体 LookupDefault(Type,string) 缺失（改写后的 call 会指向空气）";
            if (AccessTools.Method(typeof(Type), "GetField",
                    new Type[] { typeof(string), typeof(BindingFlags) }) == null)
                return "G1846 System.Type::GetField(string,BindingFlags) 缺失 ⇒ 锚点无法成立";
            if (AccessTools.Method(typeof(Type), "GetField",
                    new Type[] { typeof(string) }) == null)
                return "G1846 System.Type::GetField(string) 缺失 ⇒ 锚点无法成立";

            // 锚点 9：负对照 —— 4 个编造成员名必须精确 0 命中（谓词锚定编造串本身）
            const string Z = "ZZZS193";
            string[] fake = { "RegisterObjectWantsCrossRef" + Z, "LookupFlags" + Z,
                              "WantedRefForObject" + Z, "LookupDefault" + Z };
            for (int f2 = 0; f2 < fake.Length; f2++)
            {
                int seen = 0;
                foreach (MethodInfo mi in dxl.GetMethods(All))
                    if (mi.Name.IndexOf(fake[f2], StringComparison.Ordinal) >= 0) seen++;
                foreach (FieldInfo fi in dxl.GetFields(All))
                    if (fi.Name.IndexOf(fake[f2], StringComparison.Ordinal) >= 0) seen++;
                foreach (MethodInfo mi in typeof(G1846).GetMethods(All))
                    if (mi.Name.IndexOf(fake[f2], StringComparison.Ordinal) >= 0) seen++;
                if (seen != 0)
                    return "G1846 负对照泄漏：编造 token " + fake[f2] + " 命中 " + seen + " 个 ⇒ 判据空转 ⇒ 不装";
            }
            // 锚点 10：正对照配对 —— 真名必须确实可见，否则上面那组 0 只是「因为连真的都找不到」
            int byName = 0;
            foreach (MethodInfo mi in dxl.GetMethods(All))
                if (mi.Name == "RegisterObjectWantsCrossRef") byName++;
            if (byName != 3)
                return "G1846 正对照失败：RegisterObjectWantsCrossRef 实解析到 " + byName
                     + " 个（1.7 实测 3 个重载）⇒ 不装";

            // 锚点 11：缓存键里 BindingFlags 的区分位不得与实测撞键
            if (GetFieldBindingFlags == -1)
                return "G1846 绑定标志常量与 LookupDefault 的 -1 保留位撞键 ⇒ 不装";

            return null;
        }

        public static string Report()
        {
            return "G1846 查询=" + lookups + "｜命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
