using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3415 · StorytellerComp::UsableIncidentsInCategory 返回**未物化的 LINQ Where 序列**，
    //       消费方在同一次选择里把它枚举两遍 ⇒ 整条 CanUseIncident 谓词链（含
    //       Worker::CanFireNow 的百余条指令的完整前置链）被对每个候选 def 完整跑两遍。
    //   模块 G3415（D11.1 · 模块组 G3414-G3421）
    //
    // ⚠ 机制沿用**已退役**的 G2080（其源码已丢失）。
    //   本模块不复活 G2080（它的类体在 Source\G2080.cs 里已是零挂载退役壳），
    //   而是在本模块自己的编号范围内**独立重建同一机制**，并重新做全部取证
    
    //
    
    //   ① RimWorld.StorytellerComp::UsableIncidentsInCategory(IncidentCategoryDef, IncidentParms)
    //   ② RimWorld.StorytellerComp::TrySelectRandomIncident(IEnumerable<IncidentDef>, out IncidentDef, IIncidentTarget)
    //   ③ Verse.GenCollection::RandomElementByWeightWithFallback(IEnumerable<T>, Func<T,float>, T)
    //   ④ Verse.GenCollection::TryRandomElementByWeight(IEnumerable<T>, Func<T,float>, out T)
    //
    // ── 1.7 实读 IL（实测）──
    //   METHOD StorytellerComp::UsableIncidentsInCategory(IncidentCategoryDef, IncidentParms)
    
    
    
    
    
    
    //   METHOD StorytellerComp::UsableIncidentsInCategory(IncidentCategoryDef, Func<IncidentDef,IncidentParms>)
    
    
    
    
    
    
    
    //     ⇒ 谓词闭包引用**恰好 3 处**、Where 调用**恰好 3 处**（锚点断言用）。
    //
    //   别停在一层：重复求值发生在下一层
    //     Verse.GenCollection::TryRandomElementByWeight(IEnumerable,Func,out T)
    
    
    
    //          消费方传进来的是 LINQ 的 WhereEnumerableIterator，它**不实现 IList<T>** ⇒ 走不到 A。
    
    
    //     ⇒ CanUseIncident / Worker::CanFireNow 每个候选被跑 **2 遍**
    //       （再叠加 TrySelectRandomIncident 在两批都空时的第三次全量 fallback ⇒ 最坏 2~3 遍）。
    //
    // ── 全程序集调用点普查（分母 73,323 方法 / UNREADABLE_METHODS_SKIPPED=0）──
    //   UsableIncidentsInCategory 共 **6 条调用边**：
    
    //     ② StorytellerComp_OnOffCycle::GenerateIncident          → (cat, parms) 2 参重载
    
    
    
    
    
    //     ⇒ 在 2 参重载上挂一个后缀即覆盖全部 6 条边。
    //
    // ── 本模块的做法：后置包装成「首次枚举时缓冲、之后重放」的序列 ──
    //   **不重新实现谓词**（重新实现 CanUseIncident 等于把 vanilla 的 category 判等 +
    //   Anomaly 玩法判定 + PackageId 字符串比较整套抄一遍，抄错就改行为）。
    //   后缀拿到原版返回的那个惰性 Where 序列，用一个薄包装器接管枚举：
    //     · 第一次被枚举 ⇒ 原样驱动**原版自己的** Where 迭代器，边取边缓冲；
    //     · 之后每次枚举 ⇒ 直接重放缓冲，不再触碰原版迭代器。
    //   ⇒ 谓词仍然是 vanilla 那个闭包，调用次数由 2 降为 1，返回的元素集合逐元素相同。
    //
    // ── 为什么要后缀而不是前缀 ──
    
    //   前缀拿不到它，除非把原体整个重写 ⇒ 那就落进「重新实现 vanilla 逻辑」的高风险形态。
    //   按优先序原则也应优先后缀。
    //
    // ── 行为差异面（穷举，不掩饰）──
    //   · 元素集合不变：第一次枚举跑的就是原版 Where 迭代器本身，一个字节都没换。
    //   · 唯一差异是 **CanUseIncident / CanFireNow 的调用次数由每候选 2~3 次降为 1 次**。
    //     在 1.7 原版内部这是**零可见差异**，理由是实测（不是推断）：
    //     逐指令扫描 —— IncidentWorker::CanFireNow（335 条指令）对 Verse.Rand 的调用 = **0**；
    
    //     但那一次发生在**方法体里、每次调用一次**，与枚举次数无关 ⇒ 包装不改变它的次数。
    //     ⇒ 谓词链是纯函数，随机流不受调用次数影响。
    //   · **残留风险（不掩饰）**：若某个 mod 覆写了 `IncidentWorker.CanFireNow` 并让它带副作用或
    //     消耗 `Verse.Rand`，调用次数减半会让它的行为不同。本模块不声称对这类 mod 零风险 ——
    //     这是「省掉冗余求值」的固有代价，已写进合同。
    //   · 第二个差异：第二次及以后的枚举看到的是**冻结快照**而非重新过滤的结果。
    //     原版在两遍之间不改变世界状态（两遍之间只隔着一遍权重累加）⇒ 对原版而言两者等价。
    //   · 缓冲占用：每个被包装的返回值最多缓存一份**已过滤**结果（1.7 原版 138 条 IncidentDef
    //     声明，过滤后远小于此），生命周期随包装器被 GC 回收；消费方若从不枚举 ⇒ 一个元素都不缓冲。
    //   · 本模块**不写任何字段、不动 RNG 流**、不改控制流、不引入时间窗/计数门 ⇒ 完全无状态。
    //
    // ── 并发枚举的处置 ──
    //   若在缓冲尚未建完时又有人来枚举（两个枚举器同时活着），包装器**退回原版语义**：
    //   直接驱动原版 Where 迭代器（等于多付一遍）。这是兜底，不是常态 ——
    //   1.7 的两条真实消费路径（TryRandomElementByWeight 的两遍、Disease 的 TryRandomElementByWeight）
    //   都是**顺序**枚举，缓冲一次建好。
    //
    // ── IList 快路径的保全（重要）──
    
    //   因此**只包装「本来就不是 IList<T>」的源**（`if (__result is IList<IncidentDef>) 不包装`），
    
    //   （1.7 原版的源是 WhereEnumerableIterator，本来就不是 IList ⇒ 原版走 IEnumerable 路径。）
    //
    // ── 生效性判定 ──
    //   本机制**不含时间窗口 / 节奏门 / 计数门**：包装在每次调用返回时无条件施加，
    //   不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转形态。
    
    //   而 TrySelectRandomIncident 正是在那个 interval 里被调的 ⇒ 每 interval 至少包装一次。
    //
    // ── 安全阀 ──
    
    //     且 (cat, Func) 重载体内 Enumerable::Where 恰好 3 处、CanUseIncident 本地函数引用恰好 3 处，
    //     ≠ 即 Block 自己。
    //   · 原版返回 null ⇒ 后缀原样放行，不包装。
    //   · 包装器构造异常 ⇒ catch 内原样放行（__result 保持原版返回的序列）。
    // =====================================================================
    [LeanModule("G3415", "UsableIncidentsInCategory 惰性序列重放，CanUseIncident 不再跑两遍", 2, HostGen.V17)]
    public static class G3415
    {
        public static ModuleState State;
        public const string ContractId = "G3415.D11.1.usable-incidents-lazy-replay.v1";

        public const string ContractDescription =
            "本模块消除下列 4 条成本\n" +
            "  ① RimWorld.StorytellerComp::UsableIncidentsInCategory(IncidentCategoryDef, IncidentParms)\n" +
            "  ② RimWorld.StorytellerComp::TrySelectRandomIncident(IEnumerable<IncidentDef>, out IncidentDef, IIncidentTarget)\n" +
            "  ③ Verse.GenCollection::RandomElementByWeightWithFallback(IEnumerable<T>, Func<T,float>, T)\n" +
            "  ④ Verse.GenCollection::TryRandomElementByWeight(IEnumerable<T>, Func<T,float>, out T)\n" +
            "什么：1.7 IL 实读（对宿主程序集实测）\n" +
            "  ① 本体 codeSize=38 / insns=13，只做「浅拷贝 parms + callvirt 到 (cat, Func) 重载」；\n" +
            "  (cat, Func) 重载 codeSize=129 / insns=38，三个互斥分支各调一次 Enumerable::Where ⇒\n" +
            "  **它自己一遍都不枚举**，返回的是未物化的惰性序列。\n" +
            "  重复发生在下一层：TryRandomElementByWeight（codeSize=566 / insns=209）的 IEnumerable 路径\n" +
            "  （IL 起；消费方传的是 WhereEnumerableIterator，不实现 IList<T> ⇒ 走不到快路径）\n" +
            "  同样两遍：先累加 total，再逐个**再求一次权重** ⇒ CanUseIncident/CanFireNow 每候选跑 2 遍，\n" +
            "  再叠加 TrySelectRandomIncident 两批都空时的第三次 fallback ⇒ 最坏 2~3 遍。\n" +
            "怎么：Postfix 把原版返回的惰性序列包成「首次枚举缓冲、之后重放」的包装器。\n" +
            "  **不重新实现谓词** —— 第一次枚举驱动的就是原版自己的 Where 迭代器。\n" +
            "覆盖：全程序集调用点普查 = 6 条边，5 个外部调用点（OnOffCycle::GenerateIncident、\n" +
            "  CategoryMTB / DeepDrillInfestation / Disease / RandomMain 的 <MakeIntervalIncidents>d__N::MoveNext）\n" +
            "  **全部走 2 参重载**且用静态绑定的 call ⇒ 在 2 参重载上挂一个后缀即覆盖全部 6 条边。\n" +
            "安全阀：原版返回 null ⇒ 不包装；包装器构造异常 ⇒ catch 内原样放行。\n" +
            "  ⛔ 只包装「本来就不是 IList<T>」的源 ⇒ 消费者 TryRandomElementByWeight 的\n" +
            "  `isinst IList<T>` 分支判定与原版逐字一致，不会因包装改走分支。\n" +
            "安全阀（并发枚举）：缓冲未建完时的嵌套枚举退回原版语义（直接驱动原版迭代器）。\n" +
            "生效性：本模块不含时间窗口/节奏门/计数门 —— 包装在每次调用返回时无条件施加。\n" +
            "RNG 纯度：逐指令实测，IncidentWorker::CanFireNow（335 条指令）对 Verse.Rand 调用 = 0；\n" +
            "  UsableIncidentsInCategory 自身对 Verse.Rand 的 1 次调用在方法体里、每次调用一次，与枚举次数无关。\n" +
            "  ⇒ 谓词链是纯函数，随机流不受调用次数影响。\n" +
            "残留风险（写进合同不掩饰）：mod 若覆写 IncidentWorker.CanFireNow 并带副作用或消耗 Rand，\n" +
            "  调用次数减半会让它的行为不同。\n" +
            "锚点门：任一锚点判据不符 ⇒ 返回非 null ⇒ Gate Block，永不安装。";

        public const string CoveredEntries =
            "【覆盖范围】本模块覆盖 **D11.1#00018** 点名的成本——**4/4 逐条消除**。\n" +
            "  ① UsableIncidentsInCategory —— ✅ 消除：返回的惰性序列被包装成「首次枚举缓冲、之后重放」，\n" +
            "     谓词链（CanUseIncident / Worker::CanFireNow）由每候选 2~3 次降为 1 次。\n" +
            "  ② TrySelectRandomIncident —— ✅ 消除：它对返回序列做 Where 过滤后再交给 ③，\n" +
            "     序列源已物化 ⇒ 其 2~3 遍枚举不再重跑谓词。\n" +
            "  ③ RandomElementByWeightWithFallback —— ✅ 消除：两遍枚举的第二遍不再重新求值。\n" +
            "  ④ TryRandomElementByWeight —— ✅ 消除：同上（IList 快路径与 IEnumerable 路径都只付一遍谓词）。\n" +
            "  ⛔ 交叉引用：本模块同时覆盖 **D11.1#00019** 点名成员\n" +
            "    `StorytellerComp::TrySelectRandomIncident` 与 `Verse.GenCollection::RandomElementByWeightWithFallback`\n" +
            "    的**成本承载者**（该条点名 5 条，5/5 的全覆盖由 G3414 + G3415 + G3416 三者合力达成，\n" +
            "      其中本模块负责 ②③ 的**过滤链**部分，权重链部分由 G3416 负责）\n" +
            "    ⇒ 与 G3416 的合同分工一致，不重复覆盖。\n" +
            "  ⚠ 与 G2080 的关系：G2080 是同机制的**已退役零挂载壳**（源码已丢失），\n" +
            "    本模块是独立重建，宿主 dll 已换代 ⇒ 全部 IL 读数重新实测。";

        // ---- 1.7 实测指纹（实读）----
        private const int TwoArgCodeSize = 38;
        private const int TwoArgInsns = 13;
        private const int FuncArgCodeSize = 129;
        private const int FuncArgInsns = 38;
        private const int WhereCalls = 3;
        private const int CanUseIncidentRefs = 3;

        private const string SyntheticMember = "UsableIncidentsInCategory_G3415_SYNTHETIC_zzz";

        private static int served, wrapped, skipped, faults, blockedPath;

        public static void Bind(ModuleState state) { State = state; }
        // ★ 探针：Slot=manifest行号（353）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 352;

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(StorytellerComp), "UsableIncidentsInCategory",
                                             new Type[] { typeof(IncidentCategoryDef), typeof(IncidentParms) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(StorytellerComp)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.IsGenericMethod || t.IsGenericMethodDefinition) return new MethodBase[0];
            if (t.ReturnType != typeof(IEnumerable<IncidentDef>)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(IncidentCategoryDef)
                || ps[1].ParameterType != typeof(IncidentParms)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        // ── Postfix：把惰性序列包成重放缓冲 ─────────────────────────────────────
        [HarmonyPatch(typeof(StorytellerComp), "UsableIncidentsInCategory",
                      new Type[] { typeof(IncidentCategoryDef), typeof(IncidentParms) })]
        private static void Postfix(IncidentCategoryDef cat, IncidentParms parms, ref IEnumerable<IncidentDef> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            served++;
            try
            {
                IEnumerable<IncidentDef> src = __result;
                if (src == null) { if (meter) ModuleProbe.Miss(Slot); skipped++; return; }               // 原版返回 null ⇒ 原样放行
                if (src is ReplaySeq) { if (meter) ModuleProbe.Miss(Slot); skipped++; return; }           // 不重复包装
                if (src is IList<IncidentDef>) { if (meter) ModuleProbe.Miss(Slot); skipped++; return; }  // ⛔ 保全 IList 快路径分支判定
                __result = new ReplaySeq(src);
                if (meter) ModuleProbe.Hit(Slot);
                wrapped++;
            }
            catch (Exception e)
            {
                faults++;
                blockedPath++;
                Gate.Block(State, "G3415.UsableIncidentsInCategory/" + Gate.Desc(e));
                // 原样放行：__result 保持原版返回的序列
            }
        }

        // ── 重放包装器：首次枚举边驱动原版迭代器边缓冲，之后重放 ────────────────
        private sealed class ReplaySeq : IEnumerable<IncidentDef>
        {
            private readonly IEnumerable<IncidentDef> src;
            private List<IncidentDef> buf;      // 只有**完整枚举过**才发布
            private bool building;              // 正在建缓冲 ⇒ 嵌套枚举退回原版语义

            internal ReplaySeq(IEnumerable<IncidentDef> source) { src = source; }

            public IEnumerator<IncidentDef> GetEnumerator()
            {
                List<IncidentDef> b = buf;
                if (b != null)
                {
                    for (int i = 0; i < b.Count; i++) yield return b[i];
                    yield break;
                }
                if (building)
                {
                    // 并发枚举兜底：直接驱动原版迭代器（等于多付一遍），绝不返回半个缓冲
                    IEnumerator<IncidentDef> direct = src.GetEnumerator();
                    while (direct.MoveNext()) yield return direct.Current;
                    yield break;
                }
                building = true;
                List<IncidentDef> mine = new List<IncidentDef>();
                try
                {
                    IEnumerator<IncidentDef> e = src.GetEnumerator();
                    while (e.MoveNext())
                    {
                        mine.Add(e.Current);
                        yield return e.Current;
                    }
                }
                finally { building = false; }
                // 只有枚举完整走完才会执行到这里；被中途放弃 ⇒ buf 仍为 null ⇒ 下次重新枚举源
                buf = mine;
            }

            IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
        }

        // ── Validate：锚点断言（1.7 真程序集；不符即 Block 自己）────────────────
        public static string Validate()
        {
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G3415锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = (MethodInfo)tg[0];

            // ① 2 参重载形状
            if (S062IlScan.CodeSize(t) != TwoArgCodeSize || S062IlScan.CountInstructions(t) != TwoArgInsns)
                return "G3415锚点失败：UsableIncidentsInCategory(cat,parms) 形状已变（codeSize=" +
                       S062IlScan.CodeSize(t) + " insns=" + S062IlScan.CountInstructions(t) + "），要求 " +
                       TwoArgCodeSize + "/" + TwoArgInsns + "，必须 Block。";

            // ② 2 参重载 → (cat, Func) 重载的边恰好 1 处（这是「包装一次即覆盖两种入口」的根据）
            int nEdge = S062IlScan.CountCall(t, "UsableIncidentsInCategory", "StorytellerComp");
            if (nEdge != 1)
                return "G3415锚点失败：2 参重载内指向 (cat,Func) 重载的调用边=" + nEdge + "，要求 1，必须 Block。";

            // ③ (cat, Func) 重载：Where 恰好 3 处 + CanUseIncident 本地函数引用恰好 3 处
            MethodInfo f = AccessTools.Method(typeof(StorytellerComp), "UsableIncidentsInCategory",
                new Type[] { typeof(IncidentCategoryDef),
                             typeof(Func<,>).MakeGenericType(typeof(IncidentDef), typeof(IncidentParms)) });
            if (f == null)
                return "G3415锚点失败：(cat,Func) 重载解析不到，必须 Block。";
            if (S062IlScan.CodeSize(f) != FuncArgCodeSize || S062IlScan.CountInstructions(f) != FuncArgInsns)
                return "G3415锚点失败：(cat,Func) 重载形状已变（codeSize=" + S062IlScan.CodeSize(f) +
                       " insns=" + S062IlScan.CountInstructions(f) + "），要求 " + FuncArgCodeSize + "/" +
                       FuncArgInsns + "，必须 Block。";
            int nWhere = S062IlScan.CountCall(f, "Where", "Enumerable");
            if (nWhere != WhereCalls)
                return "G3415锚点失败：(cat,Func) 重载内 Enumerable::Where 命中=" + nWhere + "，要求 " +
                       WhereCalls + "（三条互斥分支），必须 Block。";
            // ⚠ 谓词是**编译生成的本地函数**（真名 `<UsableIncidentsInCategory>g__CanUseIncident|0`，
            
            
            int nRef = S062IlScan.CountOp(f, "ldftn");
            if (nRef != CanUseIncidentRefs)
                return "G3415锚点失败：(cat,Func) 重载内 ldftn（CanUseIncident 闭包引用）命中=" + nRef +
                       "，要求 " + CanUseIncidentRefs + "，必须 Block。";

            // ④ 消费方仍在（两遍枚举的那一层）：泛型方法用「按名 + 形参个数」定位，
            //    不用 open generic 形参（AccessTools.Method 解析 open generic 会返 null）
            MethodInfo trw = null;
            MethodInfo[] gms = typeof(GenCollection).GetMethods(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < gms.Length; i++)
                if (gms[i].Name == "TryRandomElementByWeight" && gms[i].GetParameters().Length == 3)
                { trw = gms[i]; break; }
            if (trw == null)
                return "G3415锚点失败：GenCollection::TryRandomElementByWeight 解析不到（两遍枚举的那一层消失了），必须 Block。";

            // ⑤ 全程序集同名方法只有 2 个（两个重载），无派生类覆写
            int sameName = 0;
            try
            {
                Type[] ts = typeof(StorytellerComp).Assembly.GetTypes();
                for (int i = 0; i < ts.Length; i++)
                {
                    Type tt = ts[i];
                    if (tt == null) continue;
                    MethodInfo[] ms = tt.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < ms.Length; j++)
                        if (ms[j].Name == "UsableIncidentsInCategory") sameName++;
                }
            }
            catch (Exception) { return "G3415锚点失败：枚举程序集类型失败，无法确认无覆写，必须 Block。"; }
            if (sameName != 2)
                return "G3415锚点失败：全程序集名为 UsableIncidentsInCategory 的方法=" + sameName +
                       " 个，要求 2（两个重载；出现覆写/隐藏则本补丁会挂在没人走的那个上），必须 Block。";

            // ⑥ 合成成员负对照
            if (AccessTools.Method(typeof(StorytellerComp), SyntheticMember, new Type[0]) != null)
                return "G3415锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear()
        {
            served = wrapped = skipped = faults = blockedPath = 0;
        }

        public static string Diagnostics()
        {
            return "G3415 UsableIncidentsInCategory 惰性序列重放：受理=" + served + "，已包装=" + wrapped +
                   "，未包装=" + skipped + "，异常=" + blockedPath + "，异常总数=" + faults;
        }

        public static string Report()
        {
            return "G3415 served=" + served + "wrapped=" + wrapped + "skipped=" + skipped + "faults=" + faults + "blockedPath=" + blockedPath + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
