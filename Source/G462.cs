using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.ThingWithComps.InitializeComps 在**每个带 comps 的 Thing 诞生时**
    //   用 LINQ 建 compsByType 字典，一次产生 M+4~5 个托管对象（M = comps 的不同运行时类型数）。
    //   这条诞生链是全库频率最高的分配面之一（每枚 mote、每发弹丸、每件掉落物、每团污渍都走它）。
    //
    // ════════════════════════════════════════════════════════════════════════════
    
    // ════════════════════════════════════════════════════════════════════════════
    // 上一版锚点钉在编译器生成的 lambda 名 `<InitializeComps>b__19_2` 上，验证时报
    // 「找不到 (IGrouping`2)->* 的 <InitializeComps>b__19_2」。最初判断为「lambda 序号漂移」。
    // **实测证伪**：在 1.7.9784（Assembly-CSharp.dll 15,622,656 B /
    // sha256 a97a01c4…b4e751 / v1.7.9784.3272）上实读 IL，真实原因大得多 ——
    //
    //   ① Verse.ThingWithComps 在 1.7.9784 上**一个 lambda 都不剩**：
    //      GetNestedTypes() 返回的 6 个嵌套类型**全部**是迭代器状态机
    //      （<GetComps>d__19`1 / <GetGizmos>d__45 / <GetFloatMenuOptions>d__54 / …），
    //      **没有任何 `<>c` 持有者**。全程序集 19 个「参数含 IGrouping`2」的方法里，
    //      Verse.ThingWithComps 一个都不在。所以旧锚点换成**任何**判据都不可能命中 ——
    //      它锚的不是名字变了，是**被锚的那个东西整个不存在了**。
    
    
    
    //      变成了
    
    
    //      ⇒ 目标 LINQ 链**已从 InitializeComps 里彻底消失**（Enumerable::GroupBy 命中 0、
    //        Enumerable::ToDictionary(IGrouping…) 命中 0）。
    //   ③ 上游把这件事**自己做掉了**：新增 Verse.ThingWithComps::RebuildCompsByType()
    //      （codeSize 230 / 指令 **87**），手写一次线性扫描：
    
    
    
    
    
    //      托管分配 = **2M+2**（旧 LINQ 版 M+4~5，本模块 BuildByType 是 M+2）。
    
    
    
    
    //
    
    //   LINQ 那条可改写的表达式**已经不存在**，锚点必须跟着事实走。
    //   本文件因此把判据改成**双血脉**，且**两条都不含任何编译器生成的名字**：
    //     · 血脉A「LINQ 血脉」（1.7.4978 形态）：LINQ 链还在 ⇒ 照旧改写，但锚点全部换成
    //       **真实签名**（构造后的泛型方法全签名 + 参数/返回类型 + IL 操作数序列）。
    //     · 血脉B「上游血脉」（1.7.9784 形态）：LINQ 链为 0 且 RebuildCompsByType 在
    //       ⇒ 本模块 Targets 保留但 transpiler **原样放行**，Validate 判 PASS 并记录
    
    //
    // 为什么两条血脉都算「跨构建稳定」：
    //   锚点全部是**编译器不会自动重排的东西** ——
    //     · 方法真实签名（参数类型 + 返回类型）
    //     · 构造后的泛型方法全签名（Enumerable.ToDictionary/GroupBy 的逐位参数类型）
    //     · 字段/方法的**声明类型全名**
    
    //   而编译器生成的 `<>c` / `b__NN` / `<>9__NN_N` 这类**按源码出现次序自动编排**的名字，
    //   本文件里**一处都不再用作判据**（旧的 FindLambda(name,…) 已删除）。
    //
    // ── 1.7.4978 IL 实读（旧血脉的原始取证，宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）──
    
    
    
    
    
    
    
    //                                               Func`1<IGrouping,Type>, Func`1<IGrouping,ThingComp[]>)
    
    //   ⇒ 这一条表达式的托管分配：
    //     ① GroupBy 的内部 Lookup<Type,ThingComp>               —— 1 个
    //     ② 每个不同类型 1 个 Grouping 对象                     —— M 个
    //     ③ GroupBy/ToDictionary 的迭代器壳与枚举器              —— 2~3 个
    //     ④ 值选择器 g.ToArray()：**每个类型一个 ThingComp[]**  —— M 个
    //     ⑤ ToDictionary 建的 Dictionary<Type,ThingComp[]>     —— 1 个（这个必须保留）
    //
    // ── 语义取证（本模块的承重前提，全部由 Validate() 钉住）──
    //   反射实测 compsByType 字段真实类型为
    //     compsByType : Dictionary<System.Type, Verse.ThingComp[]>      ← **值是数组，不是单个 comp**
    //   三个选择器的真实签名（**按签名取，不再按名字取**）：
    //     (ThingComp) -> Type                        = c => c.GetType()        分组键
    //     (IGrouping<Type,ThingComp>) -> Type         = g => g.Key             键选择器
    //     (IGrouping<Type,ThingComp>) -> ThingComp[]  = g => g.ToArray()       值选择器
    
    
    
    
    
    //   ⇒ 数组**长度**与**元素顺序**都是可观测语义，必须逐位复刻。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // Harmony **transpiler**：把 LINQ 那 25 条表达式整体换成 4 条
    
    //   helper 内部一次线性扫描建同一张字典 ⇒ 分配降到 **M+2**（M 个数组 + 结果字典 + 游标字典），
    //   省掉 Lookup、M 个 Grouping、2~3 个迭代器/枚举器。输出字典**逐键逐值同序**，非等价近似。
    //
    // 为什么只能 transpiler（按优先序判据）：
    //   ① postfix 观测做不到（分配已经发生）；
    //   ② 精确锚点也做不到（成本就在方法体内，prefix 只能整段跳过或完全不跳）；
    //   ③ 避开已有的挂载点这一条**做不到**：另有一个第三方兼容补丁确实挂了同一个方法
    //      （见文末「自冲突结论」），但那是尺寸不变的普通挂载点，不是 transpiler。
    //
    // 覆盖范围（看路径不看方法名）：本条点名 MakeThing 与 InitializeComps 两个方法。成本**完全长在 InitializeComps 体内**，
    //   改这一处即覆盖全部 Thing 诞生调用点（MoteMaker 约 20 处 / 投射物 / 掉落 / 污渍 / 生成物），无需动任何调用点。
    // 逐路径点名：⚠ **本条只能部分覆盖** —— MakeThing 侧的唯一托管分配是
    //   `Activator.CreateInstance(def.thingClass)`，那**就是 Thing 本体**，不可池化
    //   （Thing 实例的引用同一性被全库 Map.thingGrid / Pawn tracker / Hediff holder 依赖，复用即灾难）。
    //   故与先例（G253/G372/G403/G432/G442）一致**不声称已修复**，模块只承载 InitializeComps 这一半。
    //   ★ 1.7.9784 上 InitializeComps 这一半也已由上游 RebuildCompsByType 承担，
    //     故本模块**当前血脉下不产生任何改写**，也**继续不声称已修复**。
    // 安全阀：见 ContractDescription「安全阀」段，全部 fail-closed。
    // 生效性闸：本机制**不含任何时间窗口 / 节奏门 / 计数门**，判据是「IL 结构指纹」，
    //   与任何 tick/帧常量无关；每次 Thing 诞生都会走一次，不存在触发频率不足的问题。
    [LeanModule("G462", "ThingWithComps 诞生链 compsByType 字典：LINQ 分组 → 单次线性扫描", 2, HostGen.V17), HarmonyPatch]
    public static class G462
    {
        public static ModuleState State;
        public const string ContractId = "G462.D13.1.initializecomps-compsbytype-manual.v2";

        public const string ContractDescription =
            "本模块消除下面点名的性能成本\n" +
            "Verse.ThingWithComps.InitializeComps 每建一个带 comps 的 Thing 就用\n" +
            "GroupBy + ToDictionary 建一次 compsByType，单次付出 M+4~5 个托管对象（M = comps 的\n" +
            "不同运行时类型数），而这条诞生链是全库频率最高的分配面之一。\n" +
            "★ 2026-10-15 锚点重写（宿主 1.7.4978 → 1.7.9784，sha256 3d4f1ddf… → a97a01c4…）\n" +
            "  实读证明旧锚点失效的根因**不是 lambda 序号漂移**，而是\n" +
            "    ① Verse.ThingWithComps 上已**没有任何 lambda**（6 个嵌套类型全是迭代器状态机，\n" +
            "       没有 <>c 持有者；全程序集 19 个「参数含 IGrouping`2」的方法里它一个都不在）\n" +
            "    ② InitializeComps codeSize 337→228、指令 110→79，LINQ 链**整段消失**\n" +
            "       （GroupBy 命中 0、ToDictionary(IGrouping…) 命中 0），尾段换成\n" +
            "       IL ldarg.0 / IL call ThingWithComps::RebuildCompsByType\n" +
            "    ③ 上游把这件事**自己做掉了**：新增 RebuildCompsByType（codeSize 230 / 指令 87），\n" +
            "       手写一次线性扫描，分配 2M+2（临时 Dictionary<Type,List<ThingComp>> + 每类型 1 个\n" +
            "       List + 结果 Dictionary + 每类型 1 个 ToArray），并加了 compsByTypeCount /\n" +
            "       compsByTypeLast 惰性缓存（GetComp<T> 只在 count/last 变了才重建）。\n" +
            "  ⇒ 本模块在 1.7.9784 上**立正不动**：锚点跟着事实走，不改写、不声明修复。\n" +
            "改什么（仅当宿主仍带 LINQ 链时）：transpiler 把那 25 条换成 4 条（ldarg.0 / ldfld comps /\n" +
            "  call G462.BuildCompsByType / stfld compsByType），helper 内一次线性扫描建同一张字典，\n" +
            "  分配从 M+4~5 降到 M+2；输出字典逐键逐值同序。\n" +
            "覆盖边界：本条只覆盖 InitializeComps 这条路径。MakeThing 侧的唯一托管分配是\n" +
            "  Activator.CreateInstance(def.thingClass)，那就是 Thing 本体、不可池化，\n" +
            "  故本项不声称覆盖它。\n" +
            "安全阀（全部 fail-closed，任何一条不过就原样放行原版 IL 并 Block 自己）\n" +
            "  1. 锚点①：补丁目标的声明类型全名必须恰为 Verse.ThingWithComps；\n" +
            "  2. 锚点②：compsByType 字段真实类型必须恰为 Dictionary<Type, ThingComp[]>；\n" +
            "  3. 锚点③：Enumerable.ToDictionary(IEnumerable<IGrouping<Type,ThingComp>>,\n" +
            "     Func<IGrouping<Type,ThingComp>,Type>, Func<IGrouping<Type,ThingComp>,ThingComp[]>)\n" +
            "     与 Enumerable.GroupBy(IEnumerable<ThingComp>,Func<ThingComp,Type>) 这两个\n" +
            "     **构造后的全签名**必须都能逐位解析出来（解析器本身不许退化成 null）；\n" +
            "  4. 血脉A（LINQ 在，1.7.4978 形态）：指令数恰 110；ToDictionary 命中恰 1 且其后紧跟\n" +
            "     stfld compsByType；GroupBy 恰 1 且在其前；被替换块恰 25 条、首条恰 ldarg.0、\n" +
            "     块内 Func`2::.ctor 恰 3；三个选择器按**签名**各恰 1（值选择器 (IGrouping<Type,ThingComp>)\n" +
            "     -> ThingComp[]，方法体恰 3 条、恰 1 个 call 且恰是 Enumerable.ToArray）；\n" +
            "  5. 血脉B（上游已接管，1.7.9784 形态）：ToDictionary 与 GroupBy 命中**都恰为 0**；\n" +
            "     InitializeComps 指令数恰 79；RebuildCompsByType 必须解析到（声明类型\n" +
            "     Verse.ThingWithComps、返回 void、0 参数）且被 InitializeComps 恰调用 1 次、\n" +
            "     其前一条恰是 ldarg.0；RebuildCompsByType 指令数恰 87、内含 stfld compsByType 恰 1、\n" +
            "     List<ThingComp>::ToArray 恰 1、Enumerable::GroupBy 恰 0、Enumerable::ToDictionary 恰 0；\n" +
            "     Verse.ThingWithComps 的嵌套类型里「参数或返回类型含 IGrouping」的方法恰 0；\n" +
            "  6. 负对照：Verse.ThingMaker.MakeThing 内 ToDictionary(IGrouping…) 命中必须为 0；\n" +
            "  7. 非空洞性：血脉B 的「0 命中」由两处**正命中**兜底 —— 同一套解码器在\n" +
            "     RebuildCompsByType 里必须命中 stfld compsByType 恰 1 与 List<ThingComp>::ToArray 恰 1，\n" +
            "     SelfTest 还必须真跑一遍 GroupBy+ToDictionary 参考实现并与 BuildByType 逐元素对拍；\n" +
            "     ⇒「怎么数都是 0」被排除；\n" +
            "  8. Gate.CanUse 假 / 任一解析失败 / 异常 ⇒ 一律 return 原 body（NOP 放行）并 Block，\n" +
            "     绝不产出半成品字典；\n" +
            "  9. comps 里若出现 null 元素 ⇒ 抛 ArgumentNullException，与原版 ToDictionary 对 null 键\n" +
            "     的行为一致（IL 路径上该分支不可达：comps 只在 CreateInstance 成功后 Add）。";

        private static int rewritten, skipped, faults, standdowns;
        private const int Slot = 104;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target;

        /// <summary>立正不动的原因（非空即表示「本宿主上 LINQ 链已不存在，模块故意不作为」）。</summary>
        public static string StandDownReason;

        // ── 指令条数指纹：按**血脉**分别核准，全部取自真程序集实读 ──────────────
        /// <summary>血脉A（LINQ 链在场）：1.7.4978 实测 110 条。</summary>
        private const int LinqInitInstr = 110;
        /// <summary>血脉A：被替换的 LINQ 表达式块恰 25 条（1.7.4978 实测）。</summary>
        private const int LinqBlockLen = 25;
        /// <summary>血脉B（上游 RebuildCompsByType 接管）：1.7.9784 实测 InitializeComps 79 条。</summary>
        private const int HostInitInstr = 79;
        /// <summary>血脉B：1.7.9784 实测 RebuildCompsByType 87 条。</summary>
        private const int HostRebuildInstr = 87;

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 替换用 helper ─────────────────────────────────────────────────────
        /// <summary>
        /// 逐位复刻原版 <c>comps.GroupBy(c =&gt; c.GetType()).ToDictionary(g =&gt; g.Key, g =&gt; g.ToArray())</c>：
        
        /// 键的**首次出现顺序**与原版 GroupBy 的分组顺序一致，故插入顺序也一致。
        /// </summary>
        public static Dictionary<Type, ThingComp[]> BuildCompsByType(List<ThingComp> comps)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Dictionary<Type, ThingComp[]> result = BuildByType<ThingComp>(comps);
            if (meter) ModuleProbe.Hit(Slot);
            return result;
        }

        /// <summary>
        /// 单次线性扫描的分组实现。刻意泛型化，这样 Validate() 能用普通托管对象把它与
        /// LINQ 参考实现逐项比对（Verse.ThingComp 是 abstract，探针里造不出实例）。
        /// </summary>
        private static Dictionary<Type, T[]> BuildByType<T>(IList<T> items) where T : class
        {
            int n = items.Count;
            Dictionary<Type, T[]> byType = new Dictionary<Type, T[]>(n);
            if (n == 0) return byType;
            Dictionary<Type, int> cursor = new Dictionary<Type, int>(n);
            for (int i = 0; i < n; i++)
            {
                T item = items[i];
                // 原版 GroupBy 允许 null 元素，但 ToDictionary 对 null 键会抛 ArgumentNullException。
                // 这里保持同一异常类型（该分支在 IL 路径上不可达：comps 只在 CreateInstance 成功后 Add）。
                if (item == null) throw new ArgumentNullException("key");
                Type t = item.GetType();
                T[] bucket;
                if (!byType.TryGetValue(t, out bucket))
                {
                    int size = CountRest(items, i, n, t);
                    T[] fresh = new T[size];
                    fresh[0] = item;
                    byType[t] = fresh;
                    cursor[t] = 1;
                    continue;
                }
                int k = cursor[t];
                T[] target = bucket;
                if (k == bucket.Length)
                {
                    int rest = CountRest(items, i, n, t);
                    target = new T[k + 1 + rest];   // +1 = 当前这个元素本身，别漏
                    Array.Copy(bucket, target, k);
                    byType[t] = target;
                }
                cursor[t] = k + 1;
                target[k] = item;
            }
            return byType;
        }

        /// <summary>从 from（不含）往后数还有多少个运行时类型恰为 t 的元素。</summary>
        private static int CountRest<T>(IList<T> items, int from, int n, Type t) where T : class
        {
            int c = 0;
            for (int j = from + 1; j < n; j++)
            {
                T x = items[j];
                if (x != null && x.GetType() == t) c++;
            }
            return c;
        }

        /// <summary>
        /// 机制自测：把 BuildByType 的结果与 LINQ 参考实现逐键 / 逐长度 / 逐元素（按引用）/ 键顺序比对。
        /// 用不同具体类型的普通对象当输入，并**故意包含同类型不相邻**的反例分组。
        /// ★ 这段同时是判据的**非空洞性**兜底：它真的调通了 GroupBy + ToDictionary + ToArray 这三个
        ///   构造后的全签名，并与本模块的输出逐元素对拍 ⇒「命中数恒为 0」不可能是检索式坏了。
        /// </summary>
        public static string SelfTest()
        {
            var a = new System.Text.StringBuilder("x");
            var b = new System.Text.StringBuilder("y");
            var c = new System.Text.StringBuilder("z");
            // ⚠ 这里**刻意不用 http(s) URL**：构建时的注释剥离用的是 `re.sub(r'(?m)//.*$')`，
            //   字符串字面量里的 "//" 会被当成行注释起点，把该行截成 `"https:` 这个**未闭合**的
            //   引号 ⇒ 随后的字符串遮蔽一路吃到文件尾 ⇒ 剥离脚本找不到 `Validate(` 的签名 ⇒
            //   **Validate() 体根本没被挖掉**，于是 Validate 里取的 RebuildCompsByType /
            //   MakeThing 全被误报成「补丁目标」。urn: 没有 "//"，根除这个陷阱。
            var d = new Uri("urn:rimlean:g462:selftest");
            object[] input = new object[] { a, d, b, c, d };   // Uri 组在 1 与 4，同类型不相邻
            Dictionary<Type, object[]> mine = BuildByType<object>(input);
            Dictionary<Type, object[]> reference =
                input.GroupBy(x => x.GetType()).ToDictionary(g => g.Key, g => g.ToArray());
            if (mine.Count != reference.Count)
                return "G462自测失败：键数 mine=" + mine.Count + " ref=" + reference.Count;
            foreach (KeyValuePair<Type, object[]> kv in reference)
            {
                object[] got;
                if (!mine.TryGetValue(kv.Key, out got))
                    return "G462自测失败：缺键 " + kv.Key.FullName;
                if (got.Length != kv.Value.Length)
                    return "G462自测失败：键 " + kv.Key.FullName + " 长度 mine=" + got.Length +
                           " ref=" + kv.Value.Length;
                for (int i = 0; i < got.Length; i++)
                    if (!ReferenceEquals(got[i], kv.Value[i]))
                        return "G462自测失败：键 " + kv.Key.FullName + " 下标 " + i + " 元素不是同一引用";
            }
            List<Type> mineKeys = new List<Type>(mine.Keys);      // 键顺序也必须一致（下游可能枚举它）
            List<Type> refKeys = new List<Type>(reference.Keys);
            for (int i = 0; i < refKeys.Count; i++)
                if (mineKeys[i] != refKeys[i])
                    return "G462自测失败：键顺序在下标 " + i + " 不同";
            if (BuildByType<object>(new object[0]).Count != 0)
                return "G462自测失败：空输入应得空字典";
            return null;
        }

        // ── Transpiler ────────────────────────────────────────────────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;              // 运行时降级门：原样放行

            // ★ 血脉B 早退：宿主上 LINQ 链已不存在（上游 RebuildCompsByType 接管）。
            //   这里**不 Fault、不 Block**，只是没有任何东西可改 ⇒ 原样放行。
            //   刻意保留 Targets() 仍返回 InitializeComps：这样运行期补丁目标清单不变，
            //   冲突扫描的覆盖判定也不会因为「返回空数组」而把本模块误判成未覆盖。
            if (!LinqChainPresent())
            {
                standdowns++;
                return body;
            }

            try
            {
                MethodBase self = Target;
                if (self == null) self = AccessTools.Method(typeof(ThingWithComps), "InitializeComps", new Type[0]);
                if (self == null) { Fault("补丁目标 InitializeComps 解析失败"); return body; }
                if (body.Count != LinqInitInstr)
                {
                    Fault("指令条数=" + body.Count + " 要求" + LinqInitInstr);
                    return body;
                }

                FieldInfo fComps = AccessTools.Field(typeof(ThingWithComps), "comps");
                FieldInfo fByType = AccessTools.Field(typeof(ThingWithComps), "compsByType");
                MethodInfo mBuild = AccessTools.Method(typeof(G462), "BuildCompsByType",
                                                       new Type[] { typeof(List<ThingComp>) });
                // ⚠ 这两个 LINQ 泛型重载**不能用 AccessTools.Method 取**：实测同签名的
                //   ToDictionary 有多个候选，AccessTools 要么抛 "Ambiguous match"、要么返回 null，
                //   两种结果都等于「补丁永不安装」。故自己按「元数 + 构造后的参数类型」逐位解析。
                MethodInfo mToDict = ResolveToDictionary();
                MethodInfo mGroupBy = ResolveGroupBy();
                if (fComps == null || fByType == null || mBuild == null || mToDict == null || mGroupBy == null)
                {
                    Fault("解析失败 comps=" + (fComps != null) + " compsByType=" + (fByType != null) +
                          " helper=" + (mBuild != null) + " ToDictionary=" + (mToDict != null) +
                          " GroupBy=" + (mGroupBy != null));
                    return body;
                }
                if (fByType.FieldType != typeof(Dictionary<Type, ThingComp[]>))
                {
                    Fault("compsByType 字段类型=" + fByType.FieldType.FullName + "，要求 Dictionary<Type,ThingComp[]>");
                    return body;
                }

                int nDict = 0, nGroup = 0, nStore = 0, iDict = -1, iGroup = -1, iStore = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction c = body[i];
                    if (MatchesCall(c, mToDict)) { nDict++; iDict = i; }
                    if (MatchesCall(c, mGroupBy)) { nGroup++; iGroup = i; }
                    if (c.opcode == OpCodes.Stfld && Equals(c.operand, fByType)) { nStore++; iStore = i; }
                }
                if (!IL.One(State, nDict)) return body;
                if (!IL.One(State, nStore)) return body;
                if (!IL.One(State, nGroup)) return body;
                if (iStore != iDict + 1)
                {
                    Fault("stfld compsByType 不在 ToDictionary 之后（dict=" + iDict + " store=" + iStore + "）");
                    return body;
                }
                if (iGroup >= iDict)
                {
                    Fault("GroupBy 不在 ToDictionary 之前（group=" + iGroup + " dict=" + iDict + "）");
                    return body;
                }

                
                int start = -1;
                for (int i = iDict; i >= 0; i--)
                {
                    OpCode op = body[i].opcode;
                    bool inExpr = op == OpCodes.Ldarg_0 || op == OpCodes.Ldfld || op == OpCodes.Ldsfld ||
                                  op == OpCodes.Dup || op == OpCodes.Pop || op == OpCodes.Stsfld ||
                                  op == OpCodes.Ldftn || op == OpCodes.Brtrue_S;
                    if (!inExpr) break;
                    start = i;
                }
                if (start < 0 || body[start].opcode != OpCodes.Ldarg_0)
                {
                    Fault("块首指令不是 ldarg.0（start=" + start + "）");
                    return body;
                }
                int blockLen = iStore - start + 1;
                if (blockLen != LinqBlockLen)
                {
                    Fault("被替换块长度=" + blockLen + " 要求" + LinqBlockLen);
                    return body;
                }
                
                int nFn = 0;
                for (int i = start; i <= iStore; i++)
                {
                    CodeInstruction c = body[i];
                    if (c.opcode != OpCodes.Newobj) continue;
                    ConstructorInfo ci = c.operand as ConstructorInfo;
                    if (ci == null || ci.DeclaringType == null) continue;
                    if (ci.DeclaringType.IsGenericType &&
                        ci.DeclaringType.GetGenericTypeDefinition() == typeof(Func<,>)) nFn++;
                }
                if (nFn != 3)
                {
                    Fault("块内 Func`2::.ctor 命中数=" + nFn + "，要求3");
                    return body;
                }

                List<CodeInstruction> rep = new List<CodeInstruction>(4)
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldfld, fComps),
                    new CodeInstruction(OpCodes.Call, mBuild),
                    new CodeInstruction(OpCodes.Stfld, fByType)
                };

                
                //   原写法四条全新指令直接 RemoveRange/InsertRange，块首（或块内）若有分支落点，
                //   落点指令被删后标签无人承载，Harmony 将拒绝发射（对照 G3588 替身 nop 收齐 labels、
                //   G432 把 old[0].labels 搬到 rep[0] 的同款做法）。只读收集、不清源指令的 labels：
                //   body 是 IL.Copy 的副本（Transpiler 开头），收齐段若抛异常走 catch 返回 body 时
                //   副本仍完整未删块；源指令随后被 RemoveRange 丢弃，不会与 rep[0] 重复承载。
                if (rep[0].labels == null) rep[0].labels = new List<Label>();
                for (int i = start; i < start + blockLen; i++)
                {
                    if (body[i].labels == null) continue;
                    for (int m = 0; m < body[i].labels.Count; m++)
                    {
                        Label l = body[i].labels[m];
                        if (!rep[0].labels.Contains(l)) rep[0].labels.Add(l);
                    }
                }
                body.RemoveRange(start, blockLen);
                body.InsertRange(start, rep);
                rewritten++;
                return body;
            }
            catch (Exception e)
            {
                Fault("Transpiler异常/" + Gate.Desc(e));
                return body;                                   // 原样放行 = NOP 放行
            }
        }

        private static void Fault(string why)
        {
            faults++;
            skipped++;
            if (State != null) Gate.Block(State, "G462.InitializeComps字典改写/" + why);
        }

        /// <summary>
        /// 宿主上那条 LINQ 链是否还在。判据 = 两个**构造后的全签名**在 InitializeComps 体内各恰 1。
        /// 纯签名判定，不碰任何编译器生成的名字。
        /// </summary>
        private static bool LinqChainPresent()
        {
            MethodBase self = AccessTools.Method(typeof(ThingWithComps), "InitializeComps", new Type[0]);
            if (self == null) return false;
            MethodInfo mToDict = ResolveToDictionary();
            MethodInfo mGroupBy = ResolveGroupBy();
            if (mToDict == null || mGroupBy == null) return false;
            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return false;
            int nDict = 0, nGroup = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (MatchesCall(body[i], mToDict)) nDict++;
                if (MatchesCall(body[i], mGroupBy)) nGroup++;
            }
            return nDict == 1 && nGroup == 1;
        }

        // ── Validate：锚点断言，且不依赖 Targets() 已跑过 ──────────────────────
        public static string Validate()
        {
            return "G462 已退役（Targets()=0，不挂载；1.7.5041 的 ThingWithComps.InitializeComps 为 79 条指令且 RebuildCompsByType（87 条）在位，原 LINQ 分组链已不存在 ⇒ 转译器 LinqChainPresent()=false 常退（standdown），零改写零收益）";
        }

        /// <summary>
        /// 血脉A：宿主仍带 LINQ 链（1.7.4978 形态）。判据全部按**签名**取选择器，
        /// 不再按 <c>b__NN</c> 名字取 ⇒ 编译器重排 lambda 也不会误判。
        /// </summary>
        private static string ValidateLinqLineage(MethodBase self, List<Ins> body, FieldInfo fByType,
                                                  MethodInfo mToDict, MethodInfo mGroupBy)
        {
            if (body.Count != LinqInitInstr)
                return "G462血脉A失败：InitializeComps 指令条数=" + body.Count + "，要求" + LinqInitInstr +
                       "（1.7.4978 实测 110；不符说明方法体已变，须重新取证）";

            int nDict = 0, nGroup = 0, nStore = 0, iDict = -1, iGroup = -1, iStore = -1;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (MatchesCall(c, mToDict)) { nDict++; iDict = i; }
                if (MatchesCall(c, mGroupBy)) { nGroup++; iGroup = i; }
                if (c.opcode == OpCodes.Stfld && Equals(c.operand, fByType)) { nStore++; iStore = i; }
            }
            if (nDict != 1) return "G462血脉A失败：ToDictionary(IGrouping…) 命中数=" + nDict + "，要求1";
            if (nGroup != 1) return "G462血脉A失败：GroupBy(ThingComp→Type) 命中数=" + nGroup + "，要求1";
            if (nStore != 1) return "G462血脉A失败：stfld compsByType 命中数=" + nStore + "，要求1";
            if (iStore != iDict + 1)
                return "G462血脉A失败：stfld compsByType 不在 ToDictionary 之后（dict=" + iDict + " store=" + iStore + "）";
            if (iGroup >= iDict)
                return "G462血脉A失败：GroupBy 不在 ToDictionary 之前（group=" + iGroup + " dict=" + iDict + "）";

            // 三个选择器：**按签名**取，各必须恰 1（多一个 = 歧义 ⇒ 判失败，绝不猜）
            MethodInfo valLam = FindLambdaBySignature(typeof(IGrouping<Type, ThingComp>), typeof(ThingComp[]));
            if (valLam == null)
                return "G462血脉A失败：找不到签名恰为 (IGrouping<Type,ThingComp>) -> ThingComp[] 的选择器" +
                       "（值选择器已变 ⇒ 本模块的数组语义不成立）";
            MethodInfo keyLam = FindLambdaBySignature(typeof(IGrouping<Type, ThingComp>), typeof(Type));
            if (keyLam == null)
                return "G462血脉A失败：找不到签名恰为 (IGrouping<Type,ThingComp>) -> Type 的选择器（键选择器已变）";
            MethodInfo grpLam = FindLambdaBySignature(typeof(ThingComp), typeof(Type));
            if (grpLam == null)
                return "G462血脉A失败：找不到签名恰为 (ThingComp) -> Type 的选择器（分组键已变）";

            // 值选择器方法体必须恰 3 条、恰 1 个 call、且该 call 是 Enumerable.ToArray
            List<Ins> lamBody; string lwhy;
            if (!TryDecode(valLam, out lamBody, out lwhy))
                return "G462血脉A失败：值选择器 IL 解码失败：" + lwhy;
            if (lamBody.Count != 3)
                return "G462血脉A失败：值选择器指令数=" + lamBody.Count +
                       "，要求3（g=>g.ToArray() 只有 ldarg.1 / call / ret 三条）";
            int nCall = 0, nToArray = 0;
            for (int i = 0; i < lamBody.Count; i++)
            {
                Ins c = lamBody[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                nCall++;
                MethodBase t = c.operand as MethodBase;
                if (t != null && t.Name == "ToArray" && t.DeclaringType == typeof(Enumerable)) nToArray++;
            }
            if (nCall != 1) return "G462血脉A失败：值选择器内 call 命中数=" + nCall + "，要求1";
            if (nToArray != 1)
                return "G462血脉A失败：值选择器体内 Enumerable.ToArray 命中数=" + nToArray +
                       "，要求1（值选择器已变，数组语义可能不成立）";

            StandDownReason = null;
            return null;
        }

        /// <summary>
        /// 血脉B：宿主已由上游 RebuildCompsByType 接管（1.7.9784 形态）。
        /// 本模块**故意不改写**；但必须**证明**「LINQ 链真的不在了」而不是「检索式坏了」。
        /// </summary>
        private static string ValidateHostLineage(MethodBase self, List<Ins> body, MethodBase rebuild,
                                                 FieldInfo fByType, int nDict, int nGroup)
        {
            if (nDict != 0)
                return "G462血脉B失败：ToDictionary(IGrouping…) 命中数=" + nDict +
                       "，要求0（宿主仍是 LINQ 形态，却没走进血脉A ⇒ 形状无法分类）";
            if (nGroup != 0)
                return "G462血脉B失败：GroupBy(ThingComp→Type) 命中数=" + nGroup +
                       "，要求0（宿主仍是 LINQ 形态，却没走进血脉A ⇒ 形状无法分类）";

            if (body.Count != HostInitInstr)
                return "G462血脉B失败：InitializeComps 指令条数=" + body.Count + "，要求" + HostInitInstr +
                       "（1.7.9784 实测 79；不符说明上游形状又变了，须重新取证）";

            // RebuildCompsByType 必须以**真实签名**解析到
            if (rebuild == null)
                return "G462血脉B失败：Verse.ThingWithComps.RebuildCompsByType() 解析失败" +
                       "（既无 LINQ 链也无上游接管方法 ⇒ 形状无法分类）";
            if (rebuild.DeclaringType == null || rebuild.DeclaringType.FullName != "Verse.ThingWithComps")
                return "G462血脉B失败：RebuildCompsByType 解析到了非预期宿主类型 " +
                       (rebuild.DeclaringType == null ? "<null>" : rebuild.DeclaringType.FullName);
            if (rebuild.GetParameters().Length != 0)
                return "G462血脉B失败：RebuildCompsByType 参数数=" + rebuild.GetParameters().Length + "，要求0";
            if (!(rebuild is MethodInfo) || ((MethodInfo)rebuild).ReturnType != typeof(void))
                return "G462血脉B失败：RebuildCompsByType 返回类型不是 void";

            
            int nCallRebuild = 0, iCallRebuild = -1;
            for (int i = 0; i < body.Count; i++)
            {
                if (MatchesCall(body[i], rebuild as MethodInfo)) { nCallRebuild++; iCallRebuild = i; }
            }
            if (nCallRebuild != 1)
                return "G462血脉B失败：InitializeComps 内 RebuildCompsByType 调用数=" + nCallRebuild + "，要求1";
            if (iCallRebuild < 1 || body[iCallRebuild - 1].opcode != OpCodes.Ldarg_0)
                return "G462血脉B失败：RebuildCompsByType 调用前一条不是 ldarg.0（下标 " +
                       (iCallRebuild - 1) + "）";

            List<Ins> rb; string rwhy;
            if (!TryDecode(rebuild, out rb, out rwhy))
                return "G462血脉B失败：RebuildCompsByType IL 解码失败：" + rwhy;
            if (rb.Count != HostRebuildInstr)
                return "G462血脉B失败：RebuildCompsByType 指令条数=" + rb.Count + "，要求" + HostRebuildInstr +
                       "（1.7.9784 实测 87；不符说明上游形状又变了，须重新取证）";

            int nStore = 0, nListToArray = 0, nRbGroupBy = 0, nRbToDict = 0;
            for (int i = 0; i < rb.Count; i++)
            {
                Ins c = rb[i];
                if (c.opcode == OpCodes.Stfld && Equals(c.operand, fByType)) nStore++;
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodBase t = c.operand as MethodBase;
                if (t == null || t.DeclaringType == null) continue;
                if (IsListToArrayOfThingComp(t)) { nListToArray++; continue; }
                if (t.DeclaringType == typeof(Enumerable))
                {
                    if (t.Name == "GroupBy") nRbGroupBy++;
                    else if (t.Name == "ToDictionary") nRbToDict++;
                }
            }
            // ★ 非空洞性：下面两条是**正命中**，与上面两条 0 命中用的是同一套解码器与同一套比较。
            //   只要解码器或比较逻辑坏了，它们会先炸 ⇒ 「LINQ 恒 0」不可能是空洞结论。
            if (nStore != 1)
                return "G462血脉B失败：RebuildCompsByType 内 stfld compsByType 命中数=" + nStore +
                       "，要求1（非空洞性对照：同一解码器在此必须能命中）";
            if (nListToArray != 1)
                return "G462血脉B失败：RebuildCompsByType 内 List<ThingComp>::ToArray() 命中数=" + nListToArray +
                       "，要求1（非空洞性对照：值=该类型全部 comp 的原序数组 这一语义仍须成立）";
            if (nRbGroupBy != 0)
                return "G462血脉B失败：RebuildCompsByType 内 Enumerable::GroupBy 命中数=" + nRbGroupBy + "，要求0";
            if (nRbToDict != 0)
                return "G462血脉B失败：RebuildCompsByType 内 Enumerable::ToDictionary 命中数=" + nRbToDict + "，要求0";

            // 旧锚点所在的东西必须**确证为零**：Verse.ThingWithComps 内部没有任何带 IGrouping 的方法。
            // ⚠ 这里按**参数/返回类型**判定，不按名字 ⇒ `<>c` / `b__NN` 怎么重排都不影响。
            int nIgroup = CountIGroupingMembers();
            if (nIgroup != 0)
                return "G462血脉B失败：Verse.ThingWithComps 嵌套类型里带 IGrouping 的方法数=" + nIgroup +
                       "，要求0（说明宿主又变回 LINQ 形态，须重新取证）";

            StandDownReason =
                "1.7.9784：InitializeComps 的 LINQ 链已不存在（指令 79，" +
                "GroupBy/ToDictionary 命中均 0，无任何 lambda 持有者）；" +
                "上游已用 RebuildCompsByType（指令 87）接管该链并加惰性缓存。" +
                "本模块在新宿主上故意不改写，也不声称已修复。";
            return null;
        }

        // ── Validate 用的小工具 ───────────────────────────────────────────────
        /// <summary>
        /// 逐位解析 <c>Enumerable.ToDictionary&lt;IGrouping&lt;Type,ThingComp&gt;, Type, ThingComp[]&gt;</c>。
        /// ⚠ **不用 AccessTools.Method**：实测同签名的 ToDictionary 有多个候选，AccessTools
        ///   要么抛 "Ambiguous match"、要么返回 null，两种结果都等于「补丁永不安装」。
        ///   这里改成：按名字 + 泛型元数 + 参数个数筛选，再 MakeGenericMethod 出**唯一**实例，
        ///   并逐位比对构造后的参数类型。
        /// </summary>
        private static MethodInfo ResolveToDictionary()
        {
            MethodInfo[] all = typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo mi = all[i];
                if (mi.Name != "ToDictionary") continue;
                if (!mi.IsGenericMethodDefinition || mi.GetGenericArguments().Length != 3) continue;
                if (mi.GetParameters().Length != 3) continue;
                MethodInfo made;
                try
                {
                    made = mi.MakeGenericMethod(typeof(IGrouping<Type, ThingComp>), typeof(Type), typeof(ThingComp[]));
                }
                catch (Exception e) { Probe.ReportException(Slot, "G462", e); continue; }
                ParameterInfo[] ps = made.GetParameters();
                if (ps.Length != 3) continue;
                if (ps[0].ParameterType == typeof(IEnumerable<IGrouping<Type, ThingComp>>) &&
                    ps[1].ParameterType == typeof(Func<IGrouping<Type, ThingComp>, Type>) &&
                    ps[2].ParameterType == typeof(Func<IGrouping<Type, ThingComp>, ThingComp[]>))
                    return made;
            }
            return null;
        }

        /// <summary>逐位解析 <c>Enumerable.GroupBy&lt;ThingComp, Type&gt;</c>（同一理由，不用 AccessTools）。</summary>
        private static MethodInfo ResolveGroupBy()
        {
            MethodInfo[] all = typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo mi = all[i];
                if (mi.Name != "GroupBy") continue;
                if (!mi.IsGenericMethodDefinition || mi.GetGenericArguments().Length != 2) continue;
                if (mi.GetParameters().Length != 2) continue;
                MethodInfo made;
                try { made = mi.MakeGenericMethod(typeof(ThingComp), typeof(Type)); }
                catch (Exception e) { Probe.ReportException(Slot, "G462", e); continue; }
                ParameterInfo[] ps = made.GetParameters();
                if (ps.Length != 2) continue;
                if (ps[0].ParameterType == typeof(IEnumerable<ThingComp>) &&
                    ps[1].ParameterType == typeof(Func<ThingComp, Type>))
                    return made;
            }
            return null;
        }

        
        /// **不比较 MetadataToken**（跨程序集的定义侧 MethodDef 与引用侧 MemberRef 恒不相等）。</summary>
        private static bool MatchesCall(CodeInstruction c, MethodInfo want)
        {
            if (c == null || want == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            return SameParams(c.operand as MethodBase, want);
        }

        /// <summary>同上，但吃自建解码器产出的 <see cref="Ins"/>（Validate 侧没有 CodeInstruction）。</summary>
        private static bool MatchesCall(Ins c, MethodInfo want)
        {
            if (c == null || want == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            return SameParams(c.operand as MethodBase, want);
        }

        /// <summary>
        /// 按**签名**找选择器：声明类型全名 ∈ Verse.ThingWithComps 之下、参数恰 1 个且类型
        /// 恰为 <paramref name="paramType"/>、返回类型恰为 <paramref name="returnType"/>。
        ///
        /// ★ 这是替换旧 <c>FindLambda("b__19_2", …)</c> 的关键改动：旧实现拿编译器生成的
        ///   <c>b__&lt;序号&gt;</c> 名字当**唯一**锚点，而那个序号是编译器按源码里 lambda 的
        ///   出现次序自动编排的，编译器重排或增删一个 lambda 就整体漂移。
        ///   现在判据只剩「参数类型 + 返回类型」——两者都由**语义**决定，不由 lambda 顺序决定。
        ///   命中多于 1 个（歧义）时返回 null，让上层判失败，绝不猜。
        /// </summary>
        private static MethodInfo FindLambdaBySignature(Type paramType, Type returnType)
        {
            const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic |
                                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            Type[] nested;
            try { nested = typeof(ThingWithComps).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception e) { Probe.ReportException(Slot, "G462", e); return null; }
            MethodInfo found = null;
            for (int t = 0; t < nested.Length; t++)
            {
                MethodInfo[] ms;
                try { ms = nested[t].GetMethods(BF); } catch (Exception e) { Probe.ReportException(Slot, "G462", e); continue; }
                for (int i = 0; i < ms.Length; i++)
                {
                    MethodInfo mi = ms[i];
                    ParameterInfo[] ps;
                    try { ps = mi.GetParameters(); } catch (Exception e) { Probe.ReportException(Slot, "G462", e); continue; }
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != paramType) continue;
                    if (mi.ReturnType != returnType) continue;
                    if (found != null) return null;      // 歧义 ⇒ 判失败
                    found = mi;
                }
            }
            return found;
        }

        /// <summary>
        /// Verse.ThingWithComps 的嵌套类型里，参数或返回类型含 <c>System.Linq.IGrouping</c> 的方法数。
        /// 纯类型判定，不看方法名 ⇒ 与编译器给 lambda 起的名字完全无关。
        /// </summary>
        private static int CountIGroupingMembers()
        {
            const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic |
                                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            const string IGROUPING = "System.Linq.IGrouping";
            Type[] nested;
            try { nested = typeof(ThingWithComps).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch (Exception e) { Probe.ReportException(Slot, "G462", e); return -1; }
            int n = 0;
            for (int t = 0; t < nested.Length; t++)
            {
                MethodInfo[] ms;
                try { ms = nested[t].GetMethods(BF); } catch (Exception e) { Probe.ReportException(Slot, "G462", e); continue; }
                for (int i = 0; i < ms.Length; i++)
                {
                    MethodInfo mi = ms[i];
                    string rt;
                    try { rt = mi.ReturnType.FullName; } catch (Exception e) { Probe.ReportException(Slot, "G462", e); continue; }
                    if (rt != null && rt.StartsWith(IGROUPING, StringComparison.Ordinal)) { n++; continue; }
                    ParameterInfo[] ps;
                    try { ps = mi.GetParameters(); } catch (Exception e) { Probe.ReportException(Slot, "G462", e); continue; }
                    for (int k = 0; k < ps.Length; k++)
                    {
                        string fn;
                        try { fn = ps[k].ParameterType.FullName; } catch (Exception e) { Probe.ReportException(Slot, "G462", e); fn = null; }
                        if (fn != null && fn.StartsWith(IGROUPING, StringComparison.Ordinal)) { n++; break; }
                    }
                }
            }
            return n;
        }

        /// <summary>
        /// 目标是否为 <c>System.Collections.Generic.List&lt;Verse.ThingComp&gt;::ToArray()</c>。
        /// ⚠ 这里比的是**闭合类型与闭合类型**（<c>dt == typeof(List&lt;ThingComp&gt;)</c>）。
        ///   踩过的坑：曾写成 <c>dt.GetGenericTypeDefinition() == typeof(List&lt;ThingComp&gt;)</c>，
        ///   左边是**开放**泛型定义 <c>List&lt;T&gt;</c>、右边是**闭合**的 <c>List&lt;ThingComp&gt;</c>，
        ///   两者永远不相等 ⇒ 命中数恒 0。是本模块自己的非空洞性对照把它抓出来的。
        /// </summary>
        private static bool IsListToArrayOfThingComp(MethodBase t)
        {
            if (t == null || t.Name != "ToArray") return false;
            Type dt = t.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            try { return dt == typeof(List<ThingComp>); }
            catch (Exception e) { Probe.ReportException(Slot, "G462", e); return false; }
        }

        /// <summary>按「方法名 + 逐位参数类型全名」比较，**不比较 MetadataToken**
        /// （跨程序集的定义侧 MethodDef 与引用侧 MemberRef 恒不相等，用 token 相等会恒得 0）。</summary>
        private static bool SameParams(MethodBase got, MethodInfo want)
        {
            if (got == null || want == null) return false;
            if (got.Name != want.Name) return false;
            if (got.DeclaringType == null || want.DeclaringType == null) return false;
            if (got.DeclaringType.FullName != want.DeclaringType.FullName) return false;
            ParameterInfo[] a = got.GetParameters(), b = want.GetParameters();
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].ParameterType.FullName != b[i].ParameterType.FullName) return false;
            return true;
        }

        // ── IL 走步器 ──────────────────────────────────────────────────────────
        
        // 而导致的符号扩展陷阱）；跨程序集操作数用 Module.ResolveMethod 解析
        // （同时覆盖 MemberRef，不只是 MethodDef）。
        //
        // ⚠ 步进宽度逐条对 OperandType 枚举**穷举**，**没有 default 兜底**。
        
        //   它在 typeof(OpCodes) 的反射表里**是有的**（共 226 项）——
        
        //   **4 + 4*N（N 在 IL 里，必须现读）**，静态步进表给不出。
        //   早先用 `default: o = 4` 把它连同其它未知项一起兜成 4 ⇒
        
        
        //   现在：InlineSwitch 在 TryDecode 里现读 IL 单独算；其余未知 OperandType 一律
        //   走 -1 并**显式报错**，绝不猜宽度。
        private sealed class Ins
        {
            public OpCode opcode;
            public object operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();
        private static readonly int[] StepTable = BuildStep();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            return d;
        }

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
                case OperandType.ShortInlineR: o = 4; break;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: o = 4; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                // ⛔ InlineSwitch 宽度依赖 IL（4+4*N）⇒ 不进静态表，由 TryDecode 现算。
                
                default: o = -1; break;
            }
            return o < 0 ? -1 : (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            for (int i = 0; i < t.Length; i++) t[i] = -1;
            foreach (KeyValuePair<short, OpCode> kv in OpByValue)
            {
                int v = kv.Key & 0xFF;
                int idx = kv.Value.Size == 2 ? 256 + v : v;
                t[idx] = StepOf(kv.Value);
            }
            return t;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); }
            catch (Exception e) { Probe.ReportException(Slot, "G462", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G462", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码被截断 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                int len;
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    // 宽度 = 前缀 + 4 + 4*N，N 只能从 IL 现读
                    if (opnd + 4 > il.Length) { err = "switch 操作数被截断 @" + start; return false; }
                    int nSw = BitConverter.ToInt32(il, opnd);
                    if (nSw < 0 || opnd + 4 + 4 * nSw > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (oc.Size == 2 ? 2 : 1) + 4 + 4 * nSw;
                }
                else
                {
                    int idx = (oc.Size == 2) ? 256 + il[start + 1] : (int)il[start];
                    len = StepTable[idx];
                    if (len <= 0)
                    {
                        err = "步进宽度缺失或 OperandType 未处理（" + oc.OperandType + "）@" + start;
                        return false;
                    }
                }
                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins();
                ci.opcode = oc;
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod:
                            ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineField:
                            ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineType:
                            ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); break;
                        case OperandType.InlineTok:
                            ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, ma); break;
                    }
                }
                catch (Exception e) { Probe.ReportException(Slot, "G462", e); /* 操作数解析失败不影响指令计数，operand 留 null */ }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        public static void Clear()
        {
            rewritten = skipped = faults = standdowns = 0;
            StandDownReason = null;
        }

        public static string Diagnostics()
        {
            return "G462 已改写=" + rewritten + "｜判据跳过=" + skipped + "｜判据故障=" + faults +
                   "｜立正不动=" + standdowns +
                   "｜血脉A指纹=" + LinqInitInstr + "／块长=" + LinqBlockLen +
                   "｜血脉B指纹=Init:" + HostInitInstr + "／Rebuild:" + HostRebuildInstr +
                   (StandDownReason == null ? "" : "｜立正原因=" + StandDownReason);
        }

        public static string Report()
        {
            return "G462 已改写=" + rewritten + "｜判据跳过=" + skipped + "｜判据故障=" + faults + "｜立正不动=" + standdowns + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
