// G2522 · 物件入册/出册的「82 组归属判定」按 def 预计算缓存
//
// 消除的目标成本（覆盖条目段）：


//
// ── 1.7 真程序集 IL 实际读取（本轮实算，仪器自证三门全过）────────────────────

//         15,632,896 B / sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4





//         正对照 7 条 >0（get_TicksGame=1127 / get_TickManager=1298 / AnyThingWithDef=11 /


//         负对照 4 条编造成员全部 =0（无 .ctor 静默回退）
//         ⚠ 第 8 条正对照 `Verse.ListerThings>GetThingsOfType` 读 0 —— 该成员是**泛型方法**，
//           本仪器的调用点索引按**开放的泛型定义**建键，而调用点是**构造后的泛型实例**
//           ⇒ 这是**仪器本身**的已知缺口（泛型方法族），不是「成员不存在」；
//           本模块的三个锚点**全部是非泛型方法**，不受该缺口影响。
//

//      Verse.ThingListGroupHelper::Includes(ThingRequestGroup, ThingDef)

//        AllGroups 长度 82、取值 0..81、与枚举一一对应）。
//        分支里做 def 级计算的（1.7 IL 实际读取）：
//          · 约二十组走 `Verse.ThingDef::HasAssignableCompFrom(Type)`

//          · 十余组走 `System.Type::IsAssignableFrom(def.thingClass)`
//          · PotentialBillGiver 组走 `def.get_AllRecipes()` → `GenList::NullOrEmpty`
//            （get_AllRecipes 自身带 `allRecipesCached` 字段缓存，IL 实际读取 157 B / 62 条指令）
//          · SubstructureFootprint 组走 `Verse.ModsConfig::get_OdysseyActive()`



//          ⇒ 每件物件生成/消失都要把 82 个组**逐个**判一遍。







//      ⇒ 原始缺陷条目那句「判定结果只依赖 (group,def) 却随每次物件增删重复计算，本可按 def 预计算缓存」
//        在 1.7 上**逐字成立**，而且该条目自己给出的修法方向就是本模块的做法。
//
//   ② 为什么「按 (group,def) 缓存」与原版**逐位等价**（缓存的是**纯函数**）：
//      `Includes(group, def)` 的全部输入只有 def 的静态状态 + 两个全局量：
//        · def.comps（HasAssignableCompFrom 的底料）—— 1.7 上 def 的 comps 在
//          ResolveReferences/PostLoad 期填好后**不再变**；本模块仍额外用
//          「comps 条数指纹」做失效判定（见下）。
//        · def.get_AllRecipes() —— 自身就是 `allRecipesCached` 一次性缓存

//          ⇒ 原版对这个输入**本来就是冻结**的，本模块缓存它不引入任何新的冻结。
//        · ModsConfig.OdysseyActive —— 启动期常量；本模块每次访问都读一次并比对指纹。
//        · 其余分支全是 def 上的静态字段/属性（category / alwaysHaulable / plant /
//          thingClass / filth / projectile / drawGUIOverlay / alwaysFlee /
//          hasCustomRectForSelector / thingCategories / GetCompProperties<T>）。
//      ⇒ 缓存命中时返回的值与原版**同一时刻**返回的值相同。
//      ⇒ 缓存未命中时**直接调用原版 Includes**（原版方法本身一个字都没动），
//        成本与原版**完全相同** ⇒ 不存在「先慢后快」的回归窗口。
//
//   ③ 安全阀（写进合同）：
//      · 锚点骨架命中数 ≠ 1 ⇒ **整个模块不安装**（Validate 返回非 null ⇒ Gate Block）。
//      · 转译器在方法里匹配到的 `call Includes` 数 ≠ 1 ⇒ **原样放行**（不改 IL）。
//      · 转译器发现该 `call` 之前的栈形状不是「(group, def)」⇒ **原样放行**。
//      · 缓存条目失效（comps 条数变了 / Odyssey 标志变了）⇒ 该 def 的缓存整体作废重算。
//      · 补丁体抛异常 ⇒ 退回原版 Includes（行为与原版逐位相同）。
//
//   ④ ⚠ 跨模块依赖（真挂载点解析实测，非推理）：**Verse.ThingListGroupHelper::Includes
//      这个方法本身，全库有两个模块把它声明为靶**——M03 与汇总模块 G1（G1.Targets() =
//      M01..M08 的靶并集）。逐条读过它们的补丁体：
//        · M03 = [HarmonyPrefix]（M03.cs:63-89）：对 17 个组（Corpse/MinifiedThing/
//          AttackTarget/Grave/ActiveTransporter/Fire/ResearchBench/MusicalInstrument/
//          Throne/ActionDelay/MechGestator/SubcoreScanner/MapPortal/BuildingGroundSpawner/
//          PassengerShuttle/CostProvider/ApparelSource）自己算
//          `Bases[i].IsAssignableFrom(def.thingClass)` 并 `return false` 短路原版；
//          其余 65 个组 `return true` 落回原版。
//        · G1  = 汇总计量模块：在同一目标上只做计时（`void` prefix，**不写 __result**），
//          `HarmonyPriority(Priority.First)`，不改任何返回值。
//      ⇒ 这两个模块**只改「谁算」，不改「答案」**：M03 那 17 组的谓词与 1.7 原版



//      ⇒ 本模块缓存的值在 M03 开/关两种状态下**都是同一个布尔**，缓存不会被它带歪。
//      ⚠ 唯一未封闭的面：**若将来有别的模块给 Includes 挂上一个随运行期状态变化的前缀**，
//        本模块的缓存（失效指纹只有 comps 条数 + Odyssey 开关）就可能变陈旧。
//        这条已写进合同并如实记录，不做假装封闭。
//      ⚠ 本模块**不**给 Includes 打补丁（只接管 GroupIncludes/Remove/Accepts 三个调用点），
//        所以与 M03/G1 **不构成同靶**；同靶清点的唯一一对是 G1507，与本模块无关。
//
// ── 为什么是 transpiler（方案优先序）────────────────────────────────
//   ① postfix 观测：观测不到「这次 Includes 能不能省」；② prefix 改写：得把

//   ③ 精确锚点：成本在**三个不同方法**的调用点上，不是某一个方法体内。
//   ⇒ 只剩 transpiler，且只做一件事：把「`call Includes`」换成「`call IncludesCached`」，
//     **被调方一个字节都不改**（原版 Includes 仍然照跑，只是被缓存挡在前面）。
//
// ── 门分类 ────────────────────────────────────────────────────────────────
//   本模块是**主动改写**（transpiler，改的是「算不算」不是「算成什么」）。
//   门分类判据：命中 = 走缓存返回与原版相同的 bool；未命中 = 调用原版 Includes。
//   **没有 prefix/postfix ⇒ 不存在「return false 跳体 + 忘写 __result」那类错用**；
//   转译器自身在匹配数 ≠ 1 时**原样放行**（不改 IL），绝不半改。
//
// ── 行为差异面 ─────────────────────────────────────────────────────────────
//   **无。** 缓存的键是 (group, def)，值与原版同一时刻的计算结果逐位相同；
//   未命中时调用的是**原版方法本身**（未被本模块触碰）⇒ 输出 bool 序列完全一致。
//   唯一可观察的差别是**更快**（同一 def 的重复判定不再重跑反射）。
//   ⚠ 唯一可能偏离原版的窗口：若某个 mod 在**运行期**改写 `def.comps` 的**元素**
//     （增删会被指纹抓到并作废该 def 的缓存；**同数量换元素**抓不到）。
//     1.7 原版自身也没有对这种改写做任何防护，且 RimWorld 自身不在运行期改 comps。
// =====================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    [LeanModule("G2522", "物件入册出册：82 组归属判定按 def 预计算缓存", 2, HostGen.V17)]
    public static class G2522
    {
        public static ModuleState State;
        public const string ContractId = "G2522.D4.3-011.group-inclusion-perdef-cache.v1";

        public const string ContractDescription =
        "R2 补列（该条点名的其余成员，逐条点名）：Verse.GenMath::Position | Verse.AnimationWorker_RevenantSpasm::Rotation | Verse.RegionListersUpdater::DeregisterInRegions | Verse.Thing::SpawnSetup | Verse.RegionListersUpdater::GetTouchableRegions | Verse.ListerThings::Contains | Verse.ListerThings::EverListable。\n" +
        "R1（看路径不看方法名）：成本只发生在「Verse.ListerThings::Add（逐个 thing 落桶）→ call Verse.ListerThings::GroupIncludes(Thing,ThingRequestGroup) → call Verse.ThingListGroupHelper::Includes(group, def)」这条路径上；本模块的转译器挂在 GroupIncludes / Remove / Accepts 三个调用点 ⇒ 路径必经。\n" +
            "改什么：游戏每登记或注销一件东西（物件生成/消失/移动/拾取放下），都要把\n" +
            "**82 个清单组**一个一个问一遍「这一件算不算这一组」。\n" +
            "其中二十来组的判定要拿 def 的部件表逐个做类型反射检查，一件东西就是二十来次反射调用；\n" +
            "战斗弹幕、空投、商队卸货、机械量产一次生成几百上千件 ⇒ 一帧几万到十几万次反射调用。\n" +
            "而答案**只取决于（哪一组、哪一种东西）**——同一个种类反复登记时，答案每次都一样。\n" +
            "本模块把「每组每件重算」改成「同一个种类算一次就记住」，记住的是**原版自己的判定结果**。\n" +
            "\n" +
            "　　该条点名的成本本体就是「物件入册/出册时遍历全部 82 个 ThingRequestGroup 并逐组跑\n" +
            "　　Includes 巨型 switch」这一段，本模块把它整体消掉了。\n" +
            "\n" +
            "　　该条点名的成本公式「触碰 region 数×O(region 物件数)+各 region 的组循环」是两半\n" +
            "　　「各 region 的组循环」这一半由本模块消掉，另一半「O(region 物件数) 全表查重」由 G2523 消掉，\n" +
            "　　两个模块合起来对该条全覆盖。\n" +
            "好处：同一物种/同一零件反复生成时，登记与注销的判定不再重复做类型反射；\n" +
            "省多少取决于物件种类数与生成量，本机没有实测数字。\n" +
            "代价：无。判定本身一个字都没改——缓存没命中时走的**就是原版那个方法**。\n" +
            "另一个模块也挂在同一个判定上：兄弟模块 M03（汇总模块 G1 把它也算进自己的靶）对 17 个组\n" +
            "自己算「基类.IsAssignableFrom(物件的类)」——**与原版那 17 个分支的算法逐字相同**\n" +
            "（1.7 IL 实际读取：ldtoken 基类 / GetTypeFromHandle / ldfld thingClass / callvirt IsAssignableFrom），\n" +
            "G1 在同一目标上只计时不改结果 ⇒ 那个模块开或关，这个判定给出的**答案都一样**，\n" +
            "所以缓存里存的值不会因为它开或关而变（若将来有别的模块给这个判定加上随状态变化的结果，\n" +
            "本模块的缓存就会变陈旧——这是本模块唯一未封闭的依赖面，如实记录在此）。\n" +
            "安全网：只在「这一组 + 这一种东西」的判定被原版算过一次之后才记住；\n" +
            "部件表条数变了或 Odyssey 开关变了就整条作废重算；\n" +
            "锚点在真程序集上逐条核对，对不上或数量不是 1 即整模块不挂载；\n" +
            "转译器匹配数不是 1 或栈形状对不上时，一律**原样放行**（不改 IL）。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int GroupIncludesIlBytes = 32;   // ListerThings::GroupIncludes 方法体长度
        private const int RemoveIlBytes = 189;         // ListerThings::Remove 方法体长度
        private const int AcceptsIlBytes = 52;         // ThingRequest::Accepts 方法体长度
        private const int AnchorHits = 1;              // 锚点窗口命中数
        private const int NegHits = 0;                 

        // ── 解析结果 ─────────────────────────────────────────────────────────
        private static Type helperType;                // Verse.ThingListGroupHelper
        private static MethodInfo mIncludes;           // 原版 Includes（本模块不打它 ⇒ 委托即原版）
        private static Func<ThingRequestGroup, ThingDef, bool> realIncludes;
        private static MethodInfo mGroupIncludes;      // 靶 1
        private static MethodInfo mRemove;             // 靶 2
        private static MethodInfo mAccepts;            // 靶 3
        private static MethodInfo mIncludesCached;     // 替换实现
        private static Func<bool> odysseyActive;        // ModsConfig.OdysseyActive
        private static bool resolved;

        // ── 缓存 ────────────────────────────────────────────────────────────
        private sealed class DefEntry
        {
            public ulong knownLo, knownHi;   // 哪些 group 值已缓存（0..63 / 64..127）
            public ulong valLo, valHi;       // 对应的判定结果
            public int compsCount;           // 失效指纹①：def.comps 条数
            public bool odyssey;             // 失效指纹②：Odyssey 开关
        }
        private static readonly Dictionary<ThingDef, DefEntry> Cache = new Dictionary<ThingDef, DefEntry>();
        // 直接映射快表：命中省掉一次字典查找（Accepts 逐候选路径是热路径）
        private sealed class FastSlot { public ThingDef def; public DefEntry entry; }
        private static readonly FastSlot[] Fast = new FastSlot[512];

        // ★ RimLean 特敏探针：Slot=manifest行号（316）；打点见IncludesCached（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 315;
        private static long calls, hits, misses, invalidations, faults;
        private static int lastTransHits;
        public static int LastAnchorHits, LastNegAnchorHits, LastVerifiedHits, LastNegVerifiedHits;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;

            helperType = AccessTools.TypeByName("Verse.ThingListGroupHelper");
            Type listerType = AccessTools.TypeByName("Verse.ListerThings");
            Type reqType = AccessTools.TypeByName("Verse.ThingRequest");
            if (helperType == null || listerType == null || reqType == null) return;

            mIncludes = AccessTools.Method(helperType, "Includes", new Type[] { typeof(ThingRequestGroup), typeof(ThingDef) });
            mGroupIncludes = AccessTools.Method(listerType, "GroupIncludes", new Type[] { typeof(Thing), typeof(ThingRequestGroup) });
            mRemove = AccessTools.Method(listerType, "Remove", new Type[] { typeof(Thing) });
            mAccepts = AccessTools.Method(reqType, "Accepts", new Type[] { typeof(Thing) });
            mIncludesCached = AccessTools.Method(typeof(G2522), "IncludesCached", new Type[] { typeof(ThingRequestGroup), typeof(ThingDef) });

            // 原版 Includes 的**直接委托**（不是 MethodInfo.Invoke —— 反射调用比原版的
            // 直接 call 慢两个数量级，会把「未命中」这条路变成回归）。
            if (mIncludes != null)
            {
                try { realIncludes = (Func<ThingRequestGroup, ThingDef, bool>)Delegate.CreateDelegate(typeof(Func<ThingRequestGroup, ThingDef, bool>), mIncludes); }
                catch (Exception e) { Probe.ReportException(Slot, "G2522", e); realIncludes = null; }
            }

            // Odyssey 开关：引擎原生层全局量（只读），拿不到就整模块不装（fail-closed）
            Type modsType = AccessTools.TypeByName("Verse.ModsConfig");
            if (modsType != null)
            {
                MethodInfo getter = AccessTools.Method(modsType, "get_OdysseyActive", Type.EmptyTypes);
                if (getter == null)
                {
                    foreach (MethodInfo mi in modsType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                        if (mi.Name == "get_OdysseyActive") { getter = mi; break; }
                }
                if (getter != null)
                {
                    try { odysseyActive = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter); }
                    catch (Exception e) { Probe.ReportException(Slot, "G2522", e); odysseyActive = null; }
                }
            }
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolve();
            List<MethodBase> t = new List<MethodBase>();
            if (mGroupIncludes != null) t.Add(mGroupIncludes);
            if (mRemove != null) t.Add(mRemove);
            if (mAccepts != null) t.Add(mAccepts);
            return t.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGroupIncludes == null || mRemove == null || mAccepts == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G2522), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(mGroupIncludes, transpiler: new HarmonyMethod(tr));
            harmony.Patch(mRemove, transpiler: new HarmonyMethod(tr));
            harmony.Patch(mAccepts, transpiler: new HarmonyMethod(tr));
        }

        // ── 锚点骨架 ──────────────────────────────────────────────────────────
        
        
        
        
        
        // 三个靶的 `call Includes` 之前的栈形状都是 **(group, def)**，与替换实现的签名一致。
        private static readonly byte[] OpsGroupIncludes = { 0x04, 0x03, 0x7B, 0x28 };
        private static readonly bool[] TokGroupIncludes = { false, false, true, true };
        private static readonly string[] WantGroupIncludes = { null, null, "Verse.Thing:def", "Verse.ThingListGroupHelper:Includes" };
        private static readonly bool[] IsMGroupIncludes = { false, false, false, true };

        
        
        private static readonly byte[] OpsRemove = { 0x03, 0x7B, 0x28 };
        private static readonly bool[] TokRemove = { false, true, true };
        private static readonly string[] WantRemove = { null, "Verse.Thing:def", "Verse.ThingListGroupHelper:Includes" };
        private static readonly bool[] IsMRemove = { false, false, true };

        private static readonly byte[] OpsAccepts = { 0x02, 0x7B, 0x03, 0x7B, 0x28 };
        private static readonly bool[] TokAccepts = { false, true, false, true, true };
        private static readonly string[] WantAccepts = { null, "Verse.ThingRequest:group", null, "Verse.Thing:def", "Verse.ThingListGroupHelper:Includes" };
        private static readonly bool[] IsMAccepts = { false, false, false, false, true };

        private static bool TokenOk(byte[] il, int off, bool isMethod, string want, Module mod)
        {
            if (want == null) return true;
            int tok = il[off] | (il[off + 1] << 8) | (il[off + 2] << 16) | (il[off + 3] << 24);
            try
            {
                // 约定：want 写成 "Type:Name"（**单冒号**；类型名里本来就没有冒号）
                int c = want.IndexOf(':');
                string wantType = want.Substring(0, c), wantName = want.Substring(c + 1);
                if (isMethod)
                {
                    MethodInfo mi = mod.ResolveMethod(tok) as MethodInfo;
                    if (mi == null) return false;
                    return mi.Name == wantName && mi.DeclaringType != null && mi.DeclaringType.FullName == wantType;
                }
                FieldInfo fi = mod.ResolveField(tok);
                if (fi == null) return false;
                return fi.Name == wantName && fi.DeclaringType != null && fi.DeclaringType.FullName == wantType;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2522", e); return false; }
        }

        
        private static int CountPattern(byte[] il, byte[] ops, bool[] tokAfter, string[] tokWant, bool[] tokIsMethod, byte callOp, Module mod)
        {
            if (il == null) return -1;
            int patLen = ops.Length;
            for (int i = 0; i < tokAfter.Length; i++) if (tokAfter[i]) patLen += 4;
            int n = 0;
            for (int p = 0; p + patLen <= il.Length; p++)
            {
                int q = p; bool ok = true;
                for (int i = 0; i < ops.Length; i++)
                {
                    byte want = ops[i];
                    if (i == ops.Length - 1) want = callOp;      // 只替换最后那个 call
                    if (il[q] != want) { ok = false; break; }
                    q++;
                    if (tokAfter[i])
                    {
                        if (!TokenOk(il, q, tokIsMethod[i], tokWant[i], mod)) { ok = false; break; }
                        q += 4;
                    }
                }
                if (ok) n++;
            }
            return n;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2522", e); return null; }
        }

        // ── Validate：锚点断言（含负对照）────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2522要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2522仅在宿主代际 1.7 上验证过";

            Resolve();
            if (helperType == null) return "G2522 Verse.ThingListGroupHelper 类型解析失败";
            if (mIncludes == null || realIncludes == null) return "G2522 原版 Includes(ThingRequestGroup,ThingDef) 解析失败";
            if (mGroupIncludes == null || mRemove == null || mAccepts == null)
                return "G2522 三个锚点方法（GroupIncludes/Remove/Accepts）解析失败";
            if (mIncludesCached == null) return "G2522 替换实现 IncludesCached 反射取不到（模块自身形状变了）";
            if (odysseyActive == null) return "G2522 Verse.ModsConfig.OdysseyActive 解析失败（失效指纹②缺失 ⇒ 整模块不装）";

            // 负对照：编造一个不存在的成员名必须解析不到；正向：真名必须解析得到。
            MethodInfo fab = AccessTools.Method(helperType, "FabricatedIncludesS259_2",
                new Type[] { typeof(ThingRequestGroup), typeof(ThingDef) });
            if (fab != null) return "G2522 负对照失效：编造名 FabricatedIncludesS259_2 竟解析到了（判据空转）";

            // 靶1 GroupIncludes
            byte[] il1 = IlBytes(mGroupIncludes);
            if (il1 == null) return "G2522 取不到 GroupIncludes 的 IL";
            if (il1.Length != GroupIncludesIlBytes)
                return "G2522 GroupIncludes 方法体长度=" + il1.Length + "，要求" + GroupIncludesIlBytes;
            int a1 = CountPattern(il1, OpsGroupIncludes, TokGroupIncludes, WantGroupIncludes, IsMGroupIncludes, 0x28, mGroupIncludes.Module);
            int n1 = CountPattern(il1, OpsGroupIncludes, TokGroupIncludes, WantGroupIncludes, IsMGroupIncludes, 0x6F, mGroupIncludes.Module);
            if (a1 != AnchorHits) return "G2522 靶1 锚点骨架命中数=" + a1 + "，要求" + AnchorHits;
            if (n1 != NegHits) return "G2522 靶1 负对照骨架命中数=" + n1 + "，要求" + NegHits + "（判据空转自检）";

            // 靶2 Remove
            byte[] il2 = IlBytes(mRemove);
            if (il2 == null) return "G2522 取不到 Remove 的 IL";
            if (il2.Length != RemoveIlBytes)
                return "G2522 Remove 方法体长度=" + il2.Length + "，要求" + RemoveIlBytes;
            int a2 = CountPattern(il2, OpsRemove, TokRemove, WantRemove, IsMRemove, 0x28, mRemove.Module);
            int n2 = CountPattern(il2, OpsRemove, TokRemove, WantRemove, IsMRemove, 0x6F, mRemove.Module);
            if (a2 != AnchorHits) return "G2522 靶2 锚点骨架命中数=" + a2 + "，要求" + AnchorHits;
            if (n2 != NegHits) return "G2522 靶2 负对照骨架命中数=" + n2 + "，要求" + NegHits + "（判据空转自检）";

            // 靶3 Accepts
            byte[] il3 = IlBytes(mAccepts);
            if (il3 == null) return "G2522 取不到 Accepts 的 IL";
            if (il3.Length != AcceptsIlBytes)
                return "G2522 Accepts 方法体长度=" + il3.Length + "，要求" + AcceptsIlBytes;
            int a3 = CountPattern(il3, OpsAccepts, TokAccepts, WantAccepts, IsMAccepts, 0x28, mAccepts.Module);
            int n3 = CountPattern(il3, OpsAccepts, TokAccepts, WantAccepts, IsMAccepts, 0x6F, mAccepts.Module);
            if (a3 != AnchorHits) return "G2522 靶3 锚点骨架命中数=" + a3 + "，要求" + AnchorHits;
            if (n3 != NegHits) return "G2522 靶3 负对照骨架命中数=" + n3 + "，要求" + NegHits + "（判据空转自检）";

            LastAnchorHits = a1 + a2 + a3;
            LastNegAnchorHits = n1 + n2 + n3;
            LastVerifiedHits = LastAnchorHits;
            LastNegVerifiedHits = LastNegAnchorHits;
            return null;
        }

        // ── Transpiler：只把「call 原版 Includes」换成「call 缓存版 Includes」────
        // 修复（类别5）：先 IL.Copy 快照再改副本，禁止就地改写入参（Core.cs 的 IL.Copy 同款）；
        // 替换实现取不到 / 栈形状不符 / 命中数不符 / 改写中抛异常时，一律返回
        // IL.Copy(instructions) 的新鲜未改副本，丢弃已部分替换的副本，绝不返回半改写流；
        // 仅当连快照都取不到（枚举入参本身抛错）时才原样退回入参交贴补丁层响亮失败。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                var src = IL.Copy(instructions);
                lastTransHits = 0;
                if (mIncludesCached == null) return IL.Copy(instructions);      // 替换实现取不到 ⇒ 未改副本放行

                int hits = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "Includes" || mi.DeclaringType == null
                        || mi.DeclaringType.FullName != "Verse.ThingListGroupHelper") continue;

                    
                    if (!StackShapeOk(src, i)) return IL.Copy(instructions);    // 形状不符 ⇒ 未改副本放行

                    CodeInstruction repl = new CodeInstruction(OpCodes.Call, mIncludesCached);
                    if (src[i].labels != null && src[i].labels.Count > 0) repl.labels.AddRange(src[i].labels);
                    if (src[i].blocks != null && src[i].blocks.Count > 0) repl.blocks.AddRange(src[i].blocks);
                    src[i] = repl;
                    hits++;
                }
                if (hits != 1) return IL.Copy(instructions);                    // 命中数 ≠ 1 ⇒ 未改副本放行
                lastTransHits = hits;
                return src;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2522", e);
                lastTransHits = 0;
                try { return IL.Copy(instructions); }
                catch (Exception ex) { Probe.ReportException(Slot, "G2522", ex); return instructions; }
            }
        }

        
        private static bool StackShapeOk(List<CodeInstruction> src, int i)
        {
            if (i < 2) return false;
            CodeInstruction ldDef = src[i - 1];
            if (ldDef.opcode != OpCodes.Ldfld) return false;
            FieldInfo fi = ldDef.operand as FieldInfo;
            if (fi == null || fi.Name != "def" || fi.DeclaringType == null
                || fi.DeclaringType.FullName != "Verse.Thing") return false;
            CodeInstruction ldArg = src[i - 2];
            return ldArg.opcode == OpCodes.Ldarg_1;
        }

        // ── 运行期：缓存版 Includes ──────────────────────────────────────────
        public static bool IncludesCached(ThingRequestGroup group, ThingDef def)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return RealIncludes(group, def); }      // 原版会 NPE ⇒ 照原样抛
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return RealIncludes(group, def); }

                int g = (int)group;
                if (g < 0 || g >= 128) { misses++; if (meter) ModuleProbe.Miss(Slot); return RealIncludes(group, def); }

                DefEntry e = GetEntry(def);
                if (e != null)
                {
                    ulong bit = 1UL << (g & 63);
                    ulong known = (g < 64) ? e.knownLo : e.knownHi;
                    if ((known & bit) != 0)
                    {
                        ulong val = (g < 64) ? e.valLo : e.valHi;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return (val & bit) != 0;
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                bool r = RealIncludes(group, def);
                if (e != null) Put(e, g, r);
                return r;
            }
            catch (Exception ex)
            {
                faults++;
                try { Gate.Block(State, "G2522.组归属缓存/" + Gate.Desc(ex)); } catch { }
                return RealIncludes(group, def);
            }
        }

        private static bool RealIncludes(ThingRequestGroup group, ThingDef def)
        {
            // 原版方法本身**未被本模块 patch** ⇒ 这里的委托就是原版逻辑，一个字节都没改。
            if (realIncludes == null) return false;
            return realIncludes(group, def);
        }

        // 取 def 的缓存条目（不存在则建；并做失效指纹判定）
        private static DefEntry GetEntry(ThingDef def)
        {
            int h = RuntimeHelpers.GetHashCode(def) & 511;
            FastSlot s = Fast[h];
            DefEntry e = null;
            if (s != null && ReferenceEquals(s.def, def))
            {
                e = s.entry;
            }
            else
            {
                if (!Cache.TryGetValue(def, out e)) e = null;
                s = new FastSlot(); s.def = def; s.entry = e; Fast[h] = s;
            }
            if (e == null)
            {
                e = new DefEntry();
                e.compsCount = def.comps == null ? -1 : def.comps.Count;
                e.odyssey = odysseyActive == null ? false : odysseyActive();
                Cache[def] = e;
                s.entry = e;
                return e;
            }
            // 失效指纹①：def.comps 条数（1.7 上 comps 是 public 字段 ⇒ 直读，无反射）
            int cc = def.comps == null ? -1 : def.comps.Count;
            // 失效指纹②：Odyssey 开关（引擎原生层全局量）
            bool od = odysseyActive == null ? false : odysseyActive();
            if (cc != e.compsCount || od != e.odyssey)
            {
                invalidations++;
                e.knownLo = 0; e.knownHi = 0; e.valLo = 0; e.valHi = 0;
                e.compsCount = cc; e.odyssey = od;
            }
            return e;
        }

        // 记录一次 (group, def) 的判定结果
        private static void Put(DefEntry e, int g, bool value)
        {
            ulong bit = 1UL << (g & 63);
            if (g < 64) { e.knownLo |= bit; if (value) e.valLo |= bit; }
            else { e.knownHi |= bit; if (value) e.valHi |= bit; }
        }

        public static void Clear()
        {
            calls = hits = misses = invalidations = faults = 0;
            lastTransHits = 0;
            LastAnchorHits = LastNegAnchorHits = LastVerifiedHits = LastNegVerifiedHits = 0;
            Cache.Clear();
            for (int i = 0; i < Fast.Length; i++) Fast[i] = null;
        }

        public static string Report()
        {
            return "G2522 调用=" + calls + "｜缓存命中=" + hits + "｜未命中走原版=" + misses + "｜失效重算=" + invalidations + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2522 调用=" + calls + "｜缓存命中=" + hits + "｜未命中走原版=" + misses
                   + "｜失效重算=" + invalidations + "｜故障=" + faults + "｜转译命中=" + lastTransHits
                   + "｜锚点骨架命中=" + LastAnchorHits + "｜负对照骨架命中=" + LastNegAnchorHits
                   + "｜已缓存def数=" + Cache.Count;
        }
    }
}
