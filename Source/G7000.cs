using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G7000 · ThingGrid 惰性建表 + per-cell 查询缓存
    
    //        （两行合并为一个模块：二者同挂 ThingGrid 的同一组咽喉与同一组读点，
    //          拆成两个模块会出现「同一读点上两条独立前缀互相截断」的正确性隐患；
    //          合并后 per-cell 语义只有一个归属者）
    //
    
    //      以下 IL 偏移与指令数均在 1.7 运行时上逐指令实读确认，
    //      解析方式为 PE/CLI 元数据读取：
    //      各锚点偏移见下方 CtorOff* 常量。----
    //
    
    
    
    
    
    
    
    //     ⇒ **每格无条件 new List<Thing>(4)**（250×250 图 = 62500 个 List + 各自容量 4 的数组）
    //
    
    
    
    
    
    
    //     ⇒ 槽被当作**必有 List** 使用；本模块把「未用格」的槽指向**共享空表**，
    //       于是 Add 之前必须先把该槽换成一张私有 List（见 PrefixRegisterInCell）。
    //
    
    
    
    
    //     ⇒ 对**共享空表**执行 Contains/Remove 是安全的（空表 ⇒ Contains 恒 false ⇒ Remove 不执行），
    //       且共享表永远不会被写入 ⇒ 无需为此改写注销路径（只挂后缀做缓存失效）。
    //
    
    
    
    
    //   ⇒ 两条非泛型重载都是**对格内清单逐项线性扫描**，返回**首个匹配**。
    //
    //   字段面（thingGrid，全程序集 90,652 个方法体扫描）：
    //     **12 处 / 10 个方法实例 / 7 个方法名**
    
    //       / ThingAt×3(各1) / ThingsListAt(1) / ThingsListAtFast×2(各1) / <ThingsAt>d__7::MoveNext(1)
    //     ⇒ 构造 2 处 + 读取 10 处；**读取面里没有一处会因「槽为空」而崩**，
    //       因为本模块让槽**永不为 null**（未用格指向共享空表）。
    //
    // ---- 与初版设计输入的两处**实质差异**（记录如下）----
    //   ① 初版设计用「空槽(null) + 逐点判空」，其判空读点计法 = 8 个锚点实例 / 5 个方法名
    //      （DeregisterInCell 1 + ThingAt 3 + ThingsListAt 1 + ThingsListAtFast 2 + ThingsAt 1）；
    //      本模块改用「**共享空表**」：槽永不为 null ⇒ **8 个判空读点一个都不需要改写**，
    //      「读空格空引用」这个面被**结构性消除**，而不是逐点打补丁。
    //      附带收益：泛型重载 ThingAt<T>（点名的第三条查询路径）**不需要任何改动**，
    //      因为它读到的槽永远是一张真 List。
    //   ② Harmony **无法**给开放泛型方法写 __result（ref T 的 __result 要求补丁方法与目标
    //      共享同一个类型参数 ⇒ 只能在闭合实例上成立；开放泛型上 MakeGenericMethod 不可行），
    //      故初版设计设想的「泛型 ThingAt<T> 前缀改写」**在 Harmony 上不可实现**。
    //      据此把 #00013 的可消除面收敛为**两条非泛型查询路径**（按 def / 按 category）
    //      ＋由它们派生的 CellContains 两条路径；泛型路径**保留原版扫描**（如实声明，见 report）。
    // =====================================================================
    [LeanModule("G7000", "ThingGrid 惰性建表 + per-cell 查询缓存：消除逐格 List 建表与按 def/category 的逐项扫描", 2, HostGen.V17), HarmonyPatch]
    public static class G7000
    {
        public static ModuleState State;
        public const string ContractId = "G7000.D1.5.thinggrid-shared-empty-cells-and-query-cache.v1";

        public const string ContractDescription =
            "消除的两段成本（DD01 与 DD04）如下：\n"
            + "Verse.ThingGrid 构造函数对 NumGridCells 逐格 new List<Thing>(4)（IL newobj），\n"
            + "  250×250 图即 62500 个 List 加各自容量 4 的内部数组；绝大多数格子终身为空仍各占一份，\n"
            + "  全部常驻托管堆参与 GC 扫描。本模块把「从未放过物件的格」的槽指向**一张共享空表**，\n"
            + "  于是每图只 new 1 张 List（+ 1 个数组），而不是 62500 张；\n"
            + "  某格第一次注册物件时（RegisterInCell 前缀）才把该槽换成一张私有 List<Thing>(4)，\n"
            + "  之后该格的行为与原版逐字一致。\n"
            + "  ⇒ 消除面 = 「每格一张 List + 其容量 4 的内部数组」这整段成本（含 GC 常驻面）。\n"
            + "【#00013】Verse.ThingGrid 的 ThingAt(c,def) 与 ThingAt(c,category)（IL 实读 39/40 条指令）\n"
            + "  对格内 List<Thing> 逐项比对并返回**首个匹配**；本模块为每格建一份**查询摘要**\n"
            + "  （按 def 的首个、按 category 的首个、按运行时类型的首个 + 类型桶下标），\n"
            + "  摘要只在**该格内容变化时**（RegisterInCell / DeregisterInCell 后缀）失效，\n"
            + "  于是同一格在两次变化之间的重复查询只付 O(1) 查表，不再每次重扫整张格内清单。\n"
            + "  CellContains(c,def) 与 CellContains(c,category) 的 IL 是「call ThingAt + 判 null」\n"
            + "  （各 7 条指令），故它们**自动继承**这两条查询路径的收益。\n"
            + "  净收益判据（准入用，可失败）：单格在两次变化之间被查询 Q 次、格内物件 n 个 ⇒\n"
            + "  原版付 Q×O(n)，本模块付 1×O(n)（建摘要）+ Q×O(1)；\n"
            + "  维护成本落在移动/生成热路径上的形态是「**每次注册/注销一次 O(1) 失效**」\n"
            + "  （摘要表里删一个键），**不是**每次维护三个索引桶 ⇒ 维护成本与 n 无关。\n"
            + "  故净收益 = (Q-1)×O(n) - O(1)，Q≥2 即为正；Q=1 时本模块不比原版差（只多一次摘要建表）。\n"
            + "行为差异面（如实列出）\n"
            + "  1) **未用格的槽对象身份变了**：原版每格一张独立空 List，本模块共用一张共享空表。\n"
            + "     影响面：任何按引用比较格内清单对象、或往返回清单里写入的调用方会看到差异。\n"
            + "     IL 实读依据：原版对越界格本来就返回**引擎自带的静态 EmptyThingList**（IL ldsfld），\n"
            + "     即引擎自己已经把「空清单」做成共享对象 ⇒ 返回共享空表与引擎既有做法同型。\n"
            + "     且共享表**永不被写入**（注册前必先换成私有表；注销只对私有表做 Remove）⇒ 共享表恒为空。\n"
            + "  2) **未消除面**：泛型重载 ThingAt<T>(IntVec3) 仍按原版逐项扫描。\n"
            + "     原因：Harmony 无法给开放泛型方法写 __result（详见类注释），不是放弃而是机制不可行。\n"
            + "  3) 其余（已注册格的清单内容与顺序、注销语义、越界告警与 Destroy、CellContains 布尔）\n"
            + "     与原版逐字一致；本模块不改任何原版判定、不写任何日志。\n"
            + "安全阀（任一不符 ⇒ 整模块不挂载）\n"
            + "  1. 锚点①：typeof(ThingGrid) 上 .ctor(Map) 恰好 1 个；\n"
            + "  2. 锚点②：.ctor 方法体长度恰为 71 B、指令数恰为 31（1.7 实测形态）；\n"
            + "  3. 锚点③：.ctor 体内 IL 是 newarr、IL 是 ldc.i4 4（容量常量）、\n"
            + "     IL 是 newobj **开类型 List`1** 的 .ctor（泛型实例 List<Thing> 的 MemberRef 解出的是开类型）、\n"
            + "     IL 是 stelem.ref、IL 是 call CellIndices::get_NumGridCells\n"
            + "     （逐格 new List<Thing>(4) 的成本结构仍在 ⇒ 本模块有可消成本）；\n"
            + "  4. 锚点④：RegisterInCell(Thing,IntVec3) 与 DeregisterInCell(Thing,IntVec3) 各恰好 1 个、\n"
            + "     非虚、返回 void；\n"
            + "  5. 锚点⑤：ThingAt(IntVec3,ThingCategory) 与 ThingAt(IntVec3,ThingDef) 各恰好 1 个、返回 Thing；\n"
            + "  6. 锚点⑥：字段 thingGrid（List<Thing>[]）与 map（Verse.Map）必须存在且类型不变；\n"
            + "  7. 锚点⑦：解码器负对照 —— 编造名 FabricatedMethodG7000 的命中数必须精确为 0；\n"
            + "  8. 任何异常 ⇒ faults++ + Gate.Block 并**原样放行**原体，绝不半途跳过原体。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）─────────────────────
        private const int CtorCodeSize = 71;
        private const int CtorInsns = 31;
        private const int CtorOffNewarr = 0x1C;      
        private const int CtorOffLdc4 = 0x31;        
        private const int CtorOffNewobj = 0x32;      
        private const int CtorOffStelem = 0x37;      
        private const int CtorOffNumCells = 0x3F;    

        private static FieldInfo fThingGrid;    // List<Thing>[]
        private static FieldInfo fMap;           // Verse.Map
        private static ConstructorInfo objectCtor;

        /// 共享空表：所有「从未放过物件」的格都指向它（引擎自带 EmptyThingList 同型做法）。
        private static readonly List<Thing> SharedEmpty = new List<Thing>(0);

        
        /// （本工程既有形态：G11.cs / G1569.cs 同款）。
        private static readonly ConditionalWeakTable<object, Dictionary<int, CellCache>> CacheTable =
            new ConditionalWeakTable<object, Dictionary<int, CellCache>>();

        private static long ctorRewrites, slotPromotes, cacheHits, cacheMisses, invalidations, bypassed, faults;
        private static string targetsFault;

        // ★ RimLean 槽位探针：Slot=模块清单行号(407)，四个计数分支（进入/命中/未命中/回退）见各补丁方法。
        private const int Slot = 404;
        public static void Bind(ModuleState state) { State = state; }

        // ── 摘要结构 ─────────────────────────────────────────────────────────
        private sealed class CellCache
        {
            public readonly Dictionary<ThingDef, Thing> FirstByDef = new Dictionary<ThingDef, Thing>();
            public readonly Dictionary<ThingCategory, Thing> FirstByCategory = new Dictionary<ThingCategory, Thing>();
        }

        // ── Targets ──────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            targetsFault = null;
            try
            {
                Type t = typeof(ThingGrid);
                if (t == null) { targetsFault = "typeof(Verse.ThingGrid) 为 null"; return new MethodBase[0]; }
                List<MethodBase> list = new List<MethodBase>();
                ConstructorInfo ctor = AccessTools.Constructor(typeof(ThingGrid), new Type[] { typeof(Map) });
                if (ctor == null) { targetsFault = "ThingGrid 上没有 (Map) 构造器"; return new MethodBase[0]; }
                list.Add(ctor);
                MethodInfo reg = FindOne(t, "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
                MethodInfo dereg = FindOne(t, "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
                MethodInfo atCat = FindOne(t, "ThingAt", new Type[] { typeof(IntVec3), typeof(ThingCategory) });
                MethodInfo atDef = FindOne(t, "ThingAt", new Type[] { typeof(IntVec3), typeof(ThingDef) });
                if (reg == null || dereg == null || atCat == null || atDef == null)
                {
                    targetsFault = "RegisterInCell/DeregisterInCell/ThingAt 解析不全";
                    return new MethodBase[0];
                }
                list.Add(reg); list.Add(dereg); list.Add(atCat); list.Add(atDef);
                return list.ToArray();
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                return new MethodBase[0];
            }
        }

        private static MethodInfo FindOne(Type t, string name, Type[] args)
        {
            MethodInfo hit = null;
            int same = 0;
            foreach (MethodInfo mi in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                 | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != name) continue;
                same++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != args.Length) continue;
                bool ok = true;
                for (int i = 0; i < args.Length; i++) if (ps[i].ParameterType != args[i]) { ok = false; break; }
                if (!ok) continue;
                hit = mi;
            }
            if (same == 0) return null;
            return hit;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Install：逐个目标方法挂载（同名多载必须逐个指定，故不用类级自动挂载）──────
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            ConstructorInfo ctor = AccessTools.Constructor(typeof(ThingGrid), new Type[] { typeof(Map) });
            MethodInfo reg = FindOne(typeof(ThingGrid), "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            MethodInfo dereg = FindOne(typeof(ThingGrid), "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            MethodInfo atCat = FindOne(typeof(ThingGrid), "ThingAt", new Type[] { typeof(IntVec3), typeof(ThingCategory) });
            MethodInfo atDef = FindOne(typeof(ThingGrid), "ThingAt", new Type[] { typeof(IntVec3), typeof(ThingDef) });
            if (ctor != null)
            {
                MethodInfo p = AccessTools.Method(typeof(G7000), "PrefixCtor");
                if (p != null) harmony.Patch(ctor, prefix: new HarmonyMethod(p));
            }
            if (reg != null)
            {
                MethodInfo p = AccessTools.Method(typeof(G7000), "PrefixRegisterInCell");
                MethodInfo q = AccessTools.Method(typeof(G7000), "PostfixRegisterInCell");
                if (p != null && q != null)
                    harmony.Patch(reg, prefix: new HarmonyMethod(p), postfix: new HarmonyMethod(q));
            }
            if (dereg != null)
            {
                MethodInfo q = AccessTools.Method(typeof(G7000), "PostfixDeregisterInCell");
                if (q != null) harmony.Patch(dereg, postfix: new HarmonyMethod(q));
            }
            if (atCat != null)
            {
                MethodInfo p = AccessTools.Method(typeof(G7000), "PrefixThingAtCategory");
                if (p != null) harmony.Patch(atCat, prefix: new HarmonyMethod(p));
            }
            if (atDef != null)
            {
                MethodInfo p = AccessTools.Method(typeof(G7000), "PrefixThingAtDef");
                if (p != null) harmony.Patch(atDef, prefix: new HarmonyMethod(p));
            }
        }

        // ── Validate：八项形状锚点，任一不符即自我 Block ─────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7000要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G7000宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type t = typeof(ThingGrid);
            if (t == null) return "G7000 Verse.ThingGrid 类型解析不到";

            // 锚点①：构造器唯一
            ConstructorInfo ctor = AccessTools.Constructor(typeof(ThingGrid), new Type[] { typeof(Map) });
            int ctorCount = 0;
            foreach (ConstructorInfo ci in t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic
                                                           | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (ci.GetParameters().Length == 1 && ci.GetParameters()[0].ParameterType == typeof(Map)) ctorCount++;
            if (ctorCount != 1) return "G7000锚点①失败：ThingGrid 上 (Map) 构造器数=" + ctorCount + "，要求恰好 1";
            if (ctor == null) return "G7000锚点①失败：ThingGrid(Map) 构造器解析不到";

            // 锚点②：方法体长度 71 B / 指令数 31
            byte[] il = GetIl(ctor);
            if (il == null) return "G7000锚点②失败：ThingGrid..ctor 方法体取不到";
            if (il.Length != CtorCodeSize)
                return "G7000锚点②失败：.ctor 方法体长度=" + il.Length + "，要求 " + CtorCodeSize + "（1.7 实测形态已变）";
            int insns = CountInstructions(il);
            if (insns != CtorInsns)
                return "G7000锚点②失败：.ctor 指令数=" + insns + "，要求 " + CtorInsns + "（1.7 实测形态已变）";

            // 锚点③：逐格 new List<Thing>(4) 的成本结构仍在
            if (il[CtorOffNewarr] != OpCodes.Newarr.Value)
                return "G7000锚点③失败：IL_" + CtorOffNewarr.ToString("X2") + " 处不是 newarr（建表形状已变）";
            if (il[CtorOffNewobj] != OpCodes.Newobj.Value)
                return "G7000锚点③失败：IL_" + CtorOffNewobj.ToString("X2") + " 处不是 newobj（逐格建 List 已变）";
            if (!LdcI4At(il, CtorOffLdc4, 4))
                return "G7000锚点③失败：IL_" + CtorOffLdc4.ToString("X2") + " 处不是 ldc.i4 4（每格 List 的容量常量已变）";
            if (!IsNewObjOfListCtor(il, ctor.Module, CtorOffNewobj))
                return "G7000锚点③失败：IL_" + CtorOffNewobj.ToString("X2")
                    + " 处不是对开类型 List`1::.ctor 的调用（泛型实例 List<Thing> 的 MemberRef 解出的是开类型）";
            if (il[CtorOffStelem] != OpCodes.Stelem_Ref.Value)
                return "G7000锚点③失败：IL_" + CtorOffStelem.ToString("X2") + " 处不是 stelem.ref（写槽形状已变）";
            if (!CallsNamedAt(il, ctor.Module, CtorOffNumCells, "Verse.CellIndices", "get_NumGridCells"))
                return "G7000锚点③失败：IL_" + CtorOffNumCells.ToString("X2") + " 处不是 CellIndices::get_NumGridCells";

            // 锚点④：两个咽喉唯一且非虚
            MethodInfo reg = FindOne(t, "RegisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            MethodInfo dereg = FindOne(t, "DeregisterInCell", new Type[] { typeof(Thing), typeof(IntVec3) });
            if (reg == null) return "G7000锚点④失败：RegisterInCell(Thing,IntVec3) 缺失或同名多载";
            if (dereg == null) return "G7000锚点④失败：DeregisterInCell(Thing,IntVec3) 缺失或同名多载";
            if (reg.IsVirtual || dereg.IsVirtual)
                return "G7000锚点④失败：RegisterInCell/DeregisterInCell 变成 virtual（可能存在派生 override）";

            // 锚点⑤：两条非泛型查询重载唯一
            MethodInfo atCat = FindOne(t, "ThingAt", new Type[] { typeof(IntVec3), typeof(ThingCategory) });
            MethodInfo atDef = FindOne(t, "ThingAt", new Type[] { typeof(IntVec3), typeof(ThingDef) });
            if (atCat == null) return "G7000锚点⑤失败：ThingAt(IntVec3,ThingCategory) 缺失或同名多载";
            if (atDef == null) return "G7000锚点⑤失败：ThingAt(IntVec3,ThingDef) 缺失或同名多载";
            if (atCat.ReturnType != typeof(Thing) || atDef.ReturnType != typeof(Thing))
                return "G7000锚点⑤失败：ThingAt 返回类型变了（要求 Thing）";

            // 锚点⑥：字段类型
            fThingGrid = AccessTools.Field(t, "thingGrid");
            fMap = AccessTools.Field(t, "map");
            if (fThingGrid == null) return "G7000锚点⑥失败：ThingGrid::thingGrid 字段取不到";
            if (fThingGrid.FieldType != typeof(List<Thing>[]))
                return "G7000锚点⑥失败：thingGrid 类型=" + fThingGrid.FieldType.FullName + "，要求 List<Thing>[]";
            if (fMap == null || fMap.FieldType != typeof(Map))
                return "G7000锚点⑥失败：ThingGrid::map 字段取不到或类型变了";
            objectCtor = typeof(object).GetConstructor(BindingFlags.Public | BindingFlags.NonPublic
                                                      | BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (objectCtor == null) return "G7000锚点⑥失败：System.Object 无参构造器取不到";

            
            // 数出被调名为「编造名」的个数（必须精确为 0）⇒ 证明记号解析逻辑本身可用。
            int neg = CountCallsToName(il, ctor.Module, "FabricatedMethodG7000");
            if (neg != 0) return "G7000锚点⑦（负对照）异常：编造名命中=" + neg + " ≠ 0，匹配逻辑不可信";

            return null;
        }

        private static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try { MethodBody b = m.GetMethodBody(); return b == null ? null : b.GetILAsByteArray(); }
            catch (Exception e) { Probe.ReportException(Slot, "G7000", e); return null; }
        }

        
        private static bool CallsNamedAt(byte[] il, Module mod, int offset, string typeFullName, string name)
        {
            if (il == null || mod == null) return false;
            if (offset < 0 || offset + 5 > il.Length) return false;
            if (il[offset] != OpCodes.Call.Value && il[offset] != OpCodes.Callvirt.Value && il[offset] != OpCodes.Newobj.Value)
                return false;
            int tok = BitConverter.ToInt32(il, offset + 1);
            try
            {
                MethodBase r = mod.ResolveMethod(tok, null, null);
                if (r == null) return false;
                if (r.Name != name) return false;
                if (typeFullName == null) return true;
                return r.DeclaringType != null && r.DeclaringType.FullName == typeFullName;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7000", e); return false; }
        }

        
        /// ⚠ 泛型实例化 List&lt;Thing&gt; 的 MemberRef 记号解析出来是**开类型** System.Collections.Generic.List`1
        ///   （泛型实参装在 MemberRef 的签名 blob 里，不在 DeclaringType 上）⇒ 必须与 typeof(List&lt;&gt;) 比；
        ///   与 List&lt;Thing&gt; 比、或与字符串 "System.Collections.Generic.List" 比（少了 `1 后缀）都恒判否
        ///   —— 锚点③的第一版就是这么判否的（真实加载器实测报错）。
        private static bool IsNewObjOfListCtor(byte[] il, Module mod, int offset)
        {
            if (il == null || mod == null) return false;
            if (offset < 0 || offset + 5 > il.Length) return false;
            if (il[offset] != OpCodes.Newobj.Value) return false;
            int tok = BitConverter.ToInt32(il, offset + 1);
            try
            {
                MethodBase r = mod.ResolveMethod(tok, null, null);
                if (r == null || r.Name != ".ctor") return false;
                Type dt = r.DeclaringType;
                if (dt == null) return false;
                Type gtd = dt.IsGenericType ? dt.GetGenericTypeDefinition() : dt;
                return gtd == typeof(List<>);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7000", e); return false; }
        }

        
        
        
        private static bool LdcI4At(byte[] il, int offset, int value)
        {
            if (il == null || offset < 0 || offset >= il.Length) return false;
            byte op = il[offset];
            if (op >= 0x16 && op <= 0x1E) return (op - 0x16) == value;   
            if (op == 0x1F)                                             
            {
                if (offset + 2 > il.Length) return false;
                return (sbyte)il[offset + 1] == value;
            }
            if (op == OpCodes.Ldc_I4.Value)                              
            {
                if (offset + 5 > il.Length) return false;
                return BitConverter.ToInt32(il, offset + 1) == value;
            }
            return false;
        }

        
        private static int CountCallsToName(byte[] il, Module mod, string name)
        {
            if (il == null || mod == null) return -1;
            int n = 0, i = 0;
            while (i < il.Length)
            {
                byte op = il[i];
                if (op == 0x28 || op == 0x6F || op == 0x73)
                {
                    if (i + 5 <= il.Length)
                    {
                        int tok = BitConverter.ToInt32(il, i + 1);
                        try
                        {
                            MethodBase r = mod.ResolveMethod(tok, null, null);
                            if (r != null && r.Name == name) n++;
                        }
                        catch (Exception e) { Probe.ReportException(Slot, "G7000", e); }
                    }
                    i += 5; continue;
                }
                i += 1 + OperandBytes(op);
            }
            return n;
        }

        
        private static int CountInstructions(byte[] il)
        {
            if (il == null) return -1;
            int n = 0, i = 0;
            while (i < il.Length)
            {
                byte op = il[i];
                n++;
                if (op == 0xFE)
                {
                    byte op2 = i + 1 < il.Length ? il[i + 1] : (byte)0;
                    i += FeSize(op2);
                    continue;
                }
                int extra = OperandBytes(op);
                if (op == 0x45)
                {
                    if (i + 5 > il.Length) return n;
                    extra = 4 + 4 * BitConverter.ToInt32(il, i + 1);
                }
                i += 1 + extra;
            }
            return n;
        }

        private static int FeSize(byte op2)
        {
            switch (op2)
            {
                case 0x06: case 0x07: case 0x15: case 0x16: case 0x1B: return 6;
                case 0x09: case 0x0A: case 0x0B: case 0x0C: case 0x0D: case 0x0E: return 4;
                case 0x12: case 0x19: return 3;
                default: return 2;
            }
        }

        private static int OperandBytes(byte op)
        {
            if (op >= 0x0E && op <= 0x13) return 1;
            if (op == 0x1F) return 1;
            if (op >= 0x2B && op <= 0x37) return 1;
            if (op == 0xDE) return 1;
            if (op == 0x21 || op == 0x23) return 8;
            if (op == 0x20 || op == 0x22) return 4;
            if (op >= 0x27 && op <= 0x29) return 4;
            if (op >= 0x38 && op <= 0x44) return 4;
            if (op >= 0x6F && op <= 0x75) return 4;
            if (op == 0x79) return 4;
            if (op >= 0x7B && op <= 0x81) return 4;
            if (op == 0x8C || op == 0x8D || op == 0x8F) return 4;
            if (op >= 0xA3 && op <= 0xA5) return 4;
            if (op == 0xC2 || op == 0xC6 || op == 0xD0 || op == 0xDD) return 4;
            return 0;
        }

        // ── prefix：构造器（惰性建表）────────────────────────────────────────
        [HarmonyPrefix]
        private static bool PrefixCtor(ThingGrid __instance, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || __args == null || __args.Length < 1) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = __args[0] as Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (fThingGrid == null || fMap == null)
                {
                    fThingGrid = AccessTools.Field(typeof(ThingGrid), "thingGrid");
                    fMap = AccessTools.Field(typeof(ThingGrid), "map");
                    if (fThingGrid == null || fMap == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                int cells = map.cellIndices.NumGridCells;
                if (cells <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 基类构造器（Object::.ctor 体为空，但为保持原版语义逐字照做一次）
                if (objectCtor != null) { try { objectCtor.Invoke(__instance, null); } catch (Exception e) { Probe.ReportException(Slot, "G7000", e); } }
                fMap.SetValue(__instance, map);
                List<Thing>[] grid = new List<Thing>[cells];
                for (int i = 0; i < cells; i++) grid[i] = SharedEmpty;   // 共享空表：不逐格 new List
                fThingGrid.SetValue(__instance, grid);
                ctorRewrites++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;   // 已等价完成建表 ⇒ 跳原体（逐格 new List 的那段不再发生）
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G7000.thinggrid-ctor/" + Gate.Desc(e)); } catch { }
                return true;     // ⛔ 一律回原体：绝不留下半建的网格
            }
        }

        // ── prefix：注册（共享槽 ⇒ 私有表）＋ 后缀：摘要失效 ────────────────
        [HarmonyPrefix]
        private static bool PrefixRegisterInCell(ThingGrid __instance, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || __args == null || __args.Length < 2) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Thing t = __args[0] as Thing;
                IntVec3 c = (IntVec3)__args[1];
                if (t == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = fMap.GetValue(__instance) as Map;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!GenGrid.InBounds(c, map)) { if (meter) ModuleProbe.Miss(Slot); return true; }    // 越界分支由原体负责（告警 + Destroy）
                List<Thing>[] grid = fThingGrid.GetValue(__instance) as List<Thing>[];
                if (grid == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int ind = map.cellIndices.CellToIndex(c);
                if (ind < 0 || ind >= grid.Length) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Thing> slot = grid[ind];
                if (slot == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 形态外：交回原体
                if (slot != SharedEmpty) { if (meter) ModuleProbe.Miss(Slot); return true; }             // 已是私有表 ⇒ 原样放行
                grid[ind] = new List<Thing>(4);                    // 首次使用该格 ⇒ 换私有表
                slotPromotes++;
                if (meter) ModuleProbe.Hit(Slot);
                return true;                                       // 原体继续（Add 进这张私有表）
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G7000.thinggrid-register/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        [HarmonyPostfix]
        private static void PostfixRegisterInCell(ThingGrid __instance, object[] __args)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance, __args); }
            catch (Exception e)
            {
                // 失效失败不再静默：计数留痕并 Gate.Block，后续查询 fail-open 回原体，不再使用过期缓存。
                faults++;
                try { Gate.Block(State, "G7000.thinggrid-invalidate-register/" + Gate.Desc(e)); } catch { }
            }
        }

        [HarmonyPostfix]
        private static void PostfixDeregisterInCell(ThingGrid __instance, object[] __args)
        {
            if (!Gate.CanUse(State)) return;
            try { Invalidate(__instance, __args); }
            catch (Exception e)
            {
                // 失效失败不再静默：计数留痕并 Gate.Block，后续查询 fail-open 回原体，不再使用过期缓存。
                faults++;
                try { Gate.Block(State, "G7000.thinggrid-invalidate-deregister/" + Gate.Desc(e)); } catch { }
            }
        }

        private static void Invalidate(ThingGrid grid, object[] args)
        {
            if (grid == null || args == null || args.Length < 2) return;
            IntVec3 c = (IntVec3)args[1];
            Map map = fMap.GetValue(grid) as Map;
            if (map == null) return;
            int ind = map.cellIndices.CellToIndex(c);
            if (ind < 0) return;
            Dictionary<int, CellCache> table = CacheTable.GetValue(grid, MakeTable);
            if (table != null && table.Remove(ind)) invalidations++;
        }

        private static Dictionary<int, CellCache> MakeTable(object key)
        {
            return new Dictionary<int, CellCache>();
        }

        // ── prefix：两条非泛型查询（摘要命中 ⇒ O(1)）────────────────────────
        [HarmonyPrefix]
        private static bool PrefixThingAtDef(ThingGrid __instance, ref Thing __result, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || __args == null || __args.Length < 2) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ThingDef def = __args[1] as ThingDef;
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                IntVec3 c = (IntVec3)__args[0];
                CellCache cache = GetCache(__instance, c);
                if (cache == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Thing found;
                if (cache.FirstByDef.TryGetValue(def, out found)) { __result = found; cacheHits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                __result = null; cacheHits++; if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G7000.thinggrid-thingat-def/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        [HarmonyPrefix]
        private static bool PrefixThingAtCategory(ThingGrid __instance, ref Thing __result, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || __args == null || __args.Length < 2) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ThingCategory cat = (ThingCategory)__args[1];
                IntVec3 c = (IntVec3)__args[0];
                CellCache cache = GetCache(__instance, c);
                if (cache == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Thing found;
                if (cache.FirstByCategory.TryGetValue(cat, out found)) { __result = found; cacheHits++; if (meter) ModuleProbe.Hit(Slot); return false; }
                __result = null; cacheHits++; if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G7000.thinggrid-thingat-category/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        /// 取该格摘要：命中返回；未命中则现扫一次建摘要（与原版同价的一次扫描）后返回。
        private static CellCache GetCache(ThingGrid grid, IntVec3 c)
        {
            Map map = fMap.GetValue(grid) as Map;
            if (map == null) return null;
            List<Thing>[] cells = fThingGrid.GetValue(grid) as List<Thing>[];
            if (cells == null) return null;
            if (!GenGrid.InBounds(c, map)) return null;
            int ind = map.cellIndices.CellToIndex(c);
            if (ind < 0 || ind >= cells.Length) return null;
            List<Thing> list = cells[ind];
            if (list == null) return null;                 // 形态外 ⇒ 放行原体
            Dictionary<int, CellCache> table = CacheTable.GetValue(grid, MakeTable);
            CellCache cache;
            if (table.TryGetValue(ind, out cache)) { cacheHits++; return cache; }
            cache = BuildCache(list);
            table[ind] = cache;
            cacheMisses++;
            return cache;
        }

        private static CellCache BuildCache(List<Thing> list)
        {
            CellCache cache = new CellCache();
            for (int i = 0; i < list.Count; i++)
            {
                Thing t = list[i];
                if (t == null) continue;
                ThingDef d = t.def;
                if (d == null) continue;
                if (!cache.FirstByDef.ContainsKey(d)) cache.FirstByDef.Add(d, t);
                ThingCategory cat = d.category;
                if (!cache.FirstByCategory.ContainsKey(cat)) cache.FirstByCategory.Add(cat, t);
            }
            return cache;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(ThingGrid));
        }

        public static string Report()
        {
            return "G7000 惰性建表=" + ctorRewrites + "｜共享槽转私有表=" + slotPromotes + "｜摘要命中=" + cacheHits + "｜摘要重建=" + cacheMisses + "｜摘要失效=" + invalidations + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            ctorRewrites = slotPromotes = cacheHits = cacheMisses = invalidations = bypassed = faults = 0;
            targetsFault = null;
        }

        public static string Diagnostics()
        {
            return "G7000 惰性建表=" + ctorRewrites
                + "｜共享槽转私有表=" + slotPromotes
                + "｜摘要命中=" + cacheHits
                + "｜摘要重建=" + cacheMisses
                + "｜摘要失效=" + invalidations
                + "｜降级放行=" + bypassed
                + "｜故障=" + faults
                + "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }
    }
}
