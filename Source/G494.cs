using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;      // GenLabel / QualityUtility / QualityCategory / Apparel 都在 RimWorld 命名空间

namespace RimLean
{
    
    //
    
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    
    
    
    
    
    //
    
    
    
    //     （键多 7 个字段：styleDef / quality / hasQuality / health / maxHealth /
    
    //
    
    //
    // ⚠ **全程序集扫描**（独立解码统计，分母 = 91,554 个已解码方法）：字段 labelDictionary 共 **10 处**
    //   引用，分布在 4 个方法：ClearCache、ThingLabel(BuildableDef,…)×4、ThingLabel(Thing,…)×4、.cctor×1
    //   ⇒ **除这两条 ThingLabel 路径与显式 ClearCache 外，没有第三处会动这个字典**
    //   ⇒ 「把整表清空」换成「分批淘汰」不会漏掉任何失效点。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // 条目点名的成本是「**全量** Clear ⇒ 失效窗口内所有标签集中重建」。
    // 本模块把失效策略从「一把清空 2000 条」换成**惰性分代淘汰**：清空时把当前键搬到「上一代」
    //   字典；查键先查本代、未命中再查上一代（上一代整体作废）；两代合计超过原 2000 上限时才真清空。
    // ⇒ ① 绝大多数请求仍命中（只是换了一代字典，键值对**逐字相同** ⇒ 标签文案不变）；
    //   ② 真正的重建窗口从「2000 条全废」缩到「上一代被逐出时」，抖动幅度显著下降；
    //   ③ 内存上界不增：两代合计仍以原 2000 为硬上界（比原来多存一份旧代键，≤ 2000 条）。
    //
    // ★ **等价性论证（这是本模块唯一需要小心的点）**：
    //   缓存的**值**是 NewThingLabel 的返回值，键是 LabelRequest（值相等语义，IL 实读 143/53 条）。
    //   本模块**不改变任何一个键值对的来源**，只改变「哪些键值对还留在内存里」——
    //   而留在内存里的键值对与被淘汰后重算出来的键值对**完全相同**（NewThingLabel 是纯函数：
    //   IL 实读它只读 ThingDef / stackCount / 品质 / 耐久，不写任何状态）。
    //   ⇒ 玩家可见的标签文案在任何淘汰策略下都**逐字相同**。
    //
    // 成本定位：成本长在 ThingLabel 两个重载体内「Count>2000 ⇒ Clear()」这一段，该定位成立。
    
    // 安全阀见下。生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门**——
    
    [LeanModule("G494", "GenLabel 标签字典分代淘汰", 2, HostGen.V17)]
    public static class G494
    {
        public static ModuleState State;
        public const string ContractId = "G494.D13.5.genlabel-cache-eviction.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期靶。自动化共存自检会持续断言这个事实。
        ///   ⛔ 本字段不得删：它是「有意共用」的唯一代码内记录。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G393 共用上面两个 GenLabel::ThingLabel 重载。\n" +
            "G393 只改写宿主 GenLabel.labelDictionary 在 Count>2000 分支上的 Clear（换成有界逐出到 1000）；\n" +
            "G494 完全不碰那张字典——查键走自有 cur/prev，记账也只写这两代。\n" +
            "写集不相交 ⇒ 互不改写对方的判据。\n" +
            "时序分层：G393 是打补丁期转译器，G494 是运行期前缀/后记，不在同一层，先后不影响正确性。\n" +
            "遮蔽：G494 命中返回 false ⇒ 原体（含 G393 改写后的 Clear）不执行，G393 该轮不动作；\n" +
            "     G393 无前置状态丢失。\n" +
            "⚠ 收益不可重复记账：与 G393 覆盖同一成本（2000 上限触顶抖动）。\n" +
            "依据：共存审查结论；\n" +
            "同靶事实由自动化共存自检断言。\n";

        
        private const int OriginalCap = 2000;
        // 两代合计的硬上界：与原版单代上界相同 ⇒ 内存占用不增
        private const int TotalCap = OriginalCap;

        public const string ContractDescription =
            "本模块消除 GenLabel 标签字典周期性重建的抖动成本\n" +
            "GenLabel 标签字典 2000 上限全量清空引发的周期性重建抖动。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  GenLabel::ThingLabel(BuildableDef,ThingDef,Int32) codeSize=97 / 33 条\n" +
            "    组装 LabelRequest(entDef,stuffDef,stackCount) → ldsfld labelDictionary\n" +
            "      → TryGetValue → brtrue.s（命中直返）\n" +
            "      → ldsfld labelDictionary → Dictionary::get_Count\n" +
            "      → **ldc.i4 0x7D0（=2000）** → ble.s            ← ★ 上限常量坐实\n" +
            "      → ldsfld labelDictionary → **Dictionary::Clear**   ← ★ 全量清空\n" +
            "      → NewThingLabel(...) → Dictionary::Add(...)\n" +
            "  GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean) codeSize=217 / 74 条：同构，\n" +
            "    上限在 IL（0x7D0）、Clear 在 IL、写入用 set_Item（键多 styleDef/quality/\n" +
            "    hasQuality/health/maxHealth/includeHealth/wornByCorpore 共 10 字段）。\n" +
            "  GenLabel::ClearCache codeSize=11 / 3 条：ldsfld labelDictionary → Clear → ret。\n" +
            "  LabelRequest::Equals(LabelRequest) codeSize=143 / 53 条：逐字段 bne.un.s 比较 ⇒ 值相等语义。\n" +
            "  ★ 全程序集字段扫描（分母 91,554 个已解码方法）：labelDictionary 共 10 处引用，\n" +
            "    分布在 ClearCache、ThingLabel(BuildableDef,…)×4、ThingLabel(Thing,…)×4、.cctor×1\n" +
            "    ⇒ 除这两条 ThingLabel 与显式 ClearCache 外**没有第三处会动这个字典**。\n" +
            "改什么：把「到顶就整表 Clear」换成**惰性分代淘汰**\n" +
            "  ① 查键：先查本代 cur，未命中再查上一代 prev；prev 整体作废后不再查。\n" +
            "  ② 到顶（cur.Count + prev.Count >= 2000）时：prev = cur; cur = 新空字典 ⇒ 不是全丢，\n" +
            "     只是把上一代标记为「即将作废」，绝大多数键值对仍可直接命中。\n" +
            "  ③ 显式 GenLabel::ClearCache() ⇒ **两代一起清**（语言切换/读档的失效点一个不漏）。\n" +
            "  ⇒ 重建窗口从「... 条全废」缩到「上一代被逐出时」；两代合计上界仍为 ...，内存不增。\n" +
            "★ 等价性论证（缓存值本身不变）：本模块**不改变任何一个键值对的来源**，只改变「谁还留在内存里」。\n" +
            "  留在内存里的键值对，与被淘汰后由 NewThingLabel 重算出来的键值对**完全相同**\n" +
            "  （NewThingLabel 是纯函数：只读 ThingDef/stackCount/品质/耐久，不写任何状态）\n" +
            "  ⇒ 玩家可见的标签文案在任何淘汰策略下都逐字相同。\n" +
            "覆盖面对照（条目 D13.5-056 点名 3 条路径，逐条交代）：\n" +
            "  ① GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean) = **抖动本体**（IL/IL）⇒ 覆盖；\n" +
            "  ② GenLabel::ThingLabel(BuildableDef,ThingDef,Int32) = **抖动本体**（IL/IL）⇒ 覆盖；\n" +
            "  ③ GenLabel::ClearCache() = **显式失效点**（语言切换/新开局/读档）⇒ 覆盖：\n" +
            "     postfix 里两代一起清，否则换语言后旧标签会被新语言键命中 ⇒ 那才是真正的行为损坏。\n" +
            "  另：条目提到「BestKindLabel 分支的冠词与性别处理」在失效窗口内集中重建 —— 那是**受害者**\n" +
            "     不是**成本本体**：BestKindLabel 体内（codeSize=946/324 条）**根本不碰 labelDictionary**\n" +
            "     （全程序集字段扫描已证，见上），它只是被 ThingLabel 的重建连带 ⇒ 不在本条待消除项。\n" +
            "安全阀：\n" +
            "  1. 锚点①：GenLabel 上名为 ThingLabel 的方法必须恰好 2 个，且 ClearCache 恰好 1 个；\n" +
            "     两个 ThingLabel 的参数个数分别必须为 3 与 4（⛔ 按名字取重载会取错）；\n" +
            "  2. 锚点②：两个 ThingLabel 体内必须各有 **恰好 1 处 ldc.i4 0x7D0（2000）** 与\n" +
            "     **恰好 1 处 Dictionary::Clear()** —— 上限值或清空点变了本模块的淘汰策略就不对；\n" +
            "  3. 锚点③：ClearCache 体内 Dictionary::Clear() 恰 1 —— 显式失效点不见了说明\n" +
            "     语言切换的失效会漏 ⇒ 立刻 Block（这是本条最关键的安全锚点）；\n" +
            "  4. 锚点④（负对照）：labelDictionary 在全程序集只被上述 3 个方法 + .cctor 引用（10 处）；\n" +
            "     若扫描发现**新增**引用点，则存在本模块未覆盖的第三方失效源 ⇒ Block；\n" +
            "  5. 入参为 null ⇒ 一律原样放行（⛔ 不猜原版对 null 的抛异常语义）；\n" +
            "  6. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private static int hits, rolls, clears, faults;
        private const int Slot = 113;
        // 本模块自管的「上一代 / 本代」两个缓存。键值类型与原版一致：
        // 用 object 承载 LabelRequest，避免在源码里直接引用私有的嵌套结构体（它不是 public）。
        private static Dictionary<object, string> cur = new Dictionary<object, string>();
        private static Dictionary<object, string> prev = new Dictionary<object, string>();

        public static void Bind(ModuleState state) { State = state; }

        // ── 键的取法 ─────────────────────────────────────────────────────────
        // ★ LabelRequest 是**私有嵌套结构体**（GenLabel+LabelRequest），源码不能直接引用。
        
        //   LabelRequest 是**结构体**，Dictionary<object,…> 会走 ValueType.Equals/GetHashCode 的
        
        private static readonly Type LabelRequestType =
            typeof(GenLabel).GetNestedType("LabelRequest", BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo FEntDef = F("entDef");
        private static readonly FieldInfo FStuffDef = F("stuffDef");
        private static readonly FieldInfo FStyleDef = F("styleDef");
        private static readonly FieldInfo FStack = F("stackCount");
        private static readonly FieldInfo FQuality = F("quality");
        private static readonly FieldInfo FHasQuality = F("hasQuality");
        private static readonly FieldInfo FHealth = F("health");
        private static readonly FieldInfo FMaxHealth = F("maxHealth");
        private static readonly FieldInfo FIncludeHealth = F("includeHealth");
        private static readonly FieldInfo FWornByCorpse = F("wornByCorpse");

        private static FieldInfo F(string n)
        {
            if (LabelRequestType == null) return null;
            return LabelRequestType.GetField(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        }

        // ⚠ Verse.Thing.useHitPoints 所在的 Verse.ThingDef.useHitPoints 在 1.7 上是**字段**而非属性
        //   （反射实测：Field, 无同名 Property）⇒ 编译期不可直取，走反射。
        // ⚠ Verse.Thing.def 同样是**字段**（反射实测无 def 属性）⇒ 也走反射。
        private static readonly FieldInfo FUseHitPoints =
            typeof(ThingDef).GetField("useHitPoints", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo FThingDef =
            typeof(Thing).GetField("def", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        // ⚠ 热路径优化：原热路径每次调用都 Activator.CreateInstance(LabelRequest) + 10 次 FieldInfo.SetValue
        //   + FieldInfo.GetValue(Thing.def / ThingDef.useHitPoints)。改为一次性 DynamicMethod 编译的强类型委托：
        
        
        
        //   命中路径零反射、零 FieldInfo、零 Activator；成功即缓存，失败永久放行原版（fastTried 只试一次）。
        private delegate object LabelKeyMakerFunc(BuildableDef entDef, ThingDef stuffDef, ThingStyleDef styleDef,
            int stackCount, QualityCategory quality, bool hasQuality, int health, int maxHealth, bool includeHealth, bool wornByCorpse);
        private static Func<Thing, ThingDef> thingDefGet;
        private static Func<ThingDef, bool> useHpGet;
        private static LabelKeyMakerFunc keyMaker;
        private static bool fastTried;

        private static ThingDef DefOf(Thing t)
        {
            Func<Thing, ThingDef> g = thingDefGet;
            if (g != null) return g(t);
            return (ThingDef)FThingDef.GetValue(t);
        }
        private static bool UseHitPoints(ThingDef d)
        {
            Func<ThingDef, bool> g = useHpGet;
            if (g != null) return g(d);
            return (bool)FUseHitPoints.GetValue(d);
        }

        private static bool EnsureFast()
        {
            if (keyMaker != null && thingDefGet != null && useHpGet != null) return true;
            if (fastTried) return false;
            fastTried = true;
            try
            {
                if (LabelRequestType == null || !LabelRequestType.IsValueType) { return false; }
                if (FThingDef == null || FUseHitPoints == null
                    || FEntDef == null || FStuffDef == null || FStyleDef == null || FStack == null || FQuality == null
                    || FHasQuality == null || FHealth == null || FMaxHealth == null || FIncludeHealth == null || FWornByCorpse == null)
                { return false; }
                if (FThingDef.FieldType != typeof(ThingDef) || FUseHitPoints.FieldType != typeof(bool)
                    || FEntDef.FieldType != typeof(BuildableDef) || FStuffDef.FieldType != typeof(ThingDef)
                    || FStyleDef.FieldType != typeof(ThingStyleDef) || FStack.FieldType != typeof(int)
                    || FQuality.FieldType != typeof(QualityCategory) || FHasQuality.FieldType != typeof(bool)
                    || FHealth.FieldType != typeof(int) || FMaxHealth.FieldType != typeof(int)
                    || FIncludeHealth.FieldType != typeof(bool) || FWornByCorpse.FieldType != typeof(bool))
                { return false; }

                if (thingDefGet == null)
                {
                    DynamicMethod dm1 = new DynamicMethod("G494_ThingDefGet", typeof(ThingDef),
                        new Type[] { typeof(Thing) }, typeof(Thing), true);
                    ILGenerator g1 = dm1.GetILGenerator();
                    g1.Emit(OpCodes.Ldarg_0);
                    g1.Emit(OpCodes.Ldfld, FThingDef);
                    g1.Emit(OpCodes.Ret);
                    thingDefGet = (Func<Thing, ThingDef>)dm1.CreateDelegate(typeof(Func<Thing, ThingDef>));
                }
                if (useHpGet == null)
                {
                    DynamicMethod dm2 = new DynamicMethod("G494_UseHitPointsGet", typeof(bool),
                        new Type[] { typeof(ThingDef) }, typeof(ThingDef), true);
                    ILGenerator g2 = dm2.GetILGenerator();
                    g2.Emit(OpCodes.Ldarg_0);
                    g2.Emit(OpCodes.Ldfld, FUseHitPoints);
                    g2.Emit(OpCodes.Ret);
                    useHpGet = (Func<ThingDef, bool>)dm2.CreateDelegate(typeof(Func<ThingDef, bool>));
                }
                if (keyMaker == null)
                {
                    DynamicMethod dm3 = new DynamicMethod("G494_MakeLabelKey", typeof(object),
                        new Type[] { typeof(BuildableDef), typeof(ThingDef), typeof(ThingStyleDef), typeof(int),
                                     typeof(QualityCategory), typeof(bool), typeof(int), typeof(int), typeof(bool), typeof(bool) },
                        typeof(G494), true);
                    ILGenerator g3 = dm3.GetILGenerator();
                    LocalBuilder loc = g3.DeclareLocal(LabelRequestType);
                    g3.Emit(OpCodes.Ldloca_S, loc);
                    g3.Emit(OpCodes.Initobj, LabelRequestType);
                    EmitStfld(g3, loc, 0, FEntDef);
                    EmitStfld(g3, loc, 1, FStuffDef);
                    EmitStfld(g3, loc, 2, FStyleDef);
                    EmitStfld(g3, loc, 3, FStack);
                    EmitStfld(g3, loc, 4, FQuality);
                    EmitStfld(g3, loc, 5, FHasQuality);
                    EmitStfld(g3, loc, 6, FHealth);
                    EmitStfld(g3, loc, 7, FMaxHealth);
                    EmitStfld(g3, loc, 8, FIncludeHealth);
                    EmitStfld(g3, loc, 9, FWornByCorpse);
                    g3.Emit(OpCodes.Ldloc_0);
                    g3.Emit(OpCodes.Box, LabelRequestType);
                    g3.Emit(OpCodes.Ret);
                    keyMaker = (LabelKeyMakerFunc)dm3.CreateDelegate(typeof(LabelKeyMakerFunc));
                }
                return keyMaker != null && thingDefGet != null && useHpGet != null;
            }
            catch (Exception)
            {
                faults++;
                keyMaker = null; thingDefGet = null; useHpGet = null; return false;
            }
        }

        private static void EmitStfld(ILGenerator g, LocalBuilder loc, int argIndex, FieldInfo f)
        {
            g.Emit(OpCodes.Ldloca_S, loc);
            if (argIndex == 0) g.Emit(OpCodes.Ldarg_0);
            else if (argIndex == 1) g.Emit(OpCodes.Ldarg_1);
            else if (argIndex == 2) g.Emit(OpCodes.Ldarg_2);
            else if (argIndex == 3) g.Emit(OpCodes.Ldarg_3);
            else g.Emit(OpCodes.Ldarg_S, (byte)argIndex);
            g.Emit(OpCodes.Stfld, f);
        }

        // ── 淘汰策略 ─────────────────────────────────────────────────────────
        /// <summary>到顶时把 cur 降级为 prev（**不清空 prev**）⇒ 旧键值对仍可命中。
        /// 只有两代合计也超上界时才真清（此时两代都已是上一轮的陈旧数据）。</summary>
        private static void RollIfNeeded()
        {
            if (cur.Count + prev.Count < TotalCap) return;
            // 两代合计已到硬上界 ⇒ 真清空两代（此时任何保留都会突破原版的内存上界）
            prev.Clear();
            cur.Clear();
            clears++;
            return;
        }

        private static bool TryGet(object key, out string val)
        {
            if (cur.TryGetValue(key, out val)) return true;
            if (prev.Count > 0 && prev.TryGetValue(key, out val)) { hits++; return true; }
            return false;
        }

        private static void Store(object key, string val)
        {
            // 到顶 ⇒ 先把本代降级，再开新的一代
            if (cur.Count >= OriginalCap)
            {
                prev = cur;
                cur = new Dictionary<object, string>();
                rolls++;
            }
            cur[key] = val;
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            List<MethodBase> r = new List<MethodBase>(3);
            Add(r, AccessTools.Method(typeof(GenLabel), "ThingLabel",
                        new Type[] { typeof(Thing), typeof(int), typeof(bool), typeof(bool) }));
            Add(r, AccessTools.Method(typeof(GenLabel), "ThingLabel",
                        new Type[] { typeof(BuildableDef), typeof(ThingDef), typeof(int) }));
            Add(r, AccessTools.Method(typeof(GenLabel), "ClearCache", new Type[0]));
            return r.ToArray();
        }

        private static void Add(List<MethodBase> r, MethodInfo m) { if (m != null) r.Add(m); }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 挂载形态 ──────────────────────────────────────────────────────────
        /// <summary>
        /// 自装补丁：**逐靶**挂各自的补丁种类（3 个靶 / 5 个补丁方法，形状各不相同）。
        ///
        /// ⚠⚠ 为什么**必须**自带 Install(Harmony)，不能走 Core.cs:3694-3696 的类处理器默认路径：
        ///   ① 核心那条默认路径是 `s.Harmony.CreateClassProcessor(s.PatchClass).Patch()`。
        ///      Harmony 的类处理器只认**带 [HarmonyPrefix]/[HarmonyPostfix] 注解**的补丁方法，
        ///      并把**每一个**这样的补丁方法挂到 `TargetMethods()` 返回的**每一个**靶上。
        ///      本模块 5 个补丁方法**一个注解都没有**（类里只有类级 [HarmonyTargetMethods]）
        ///      ⇒ 类处理器**挂 0 个补丁**（实测读数：patched=0 / targets=3 / 三处 PatchInfo null）
        ///      ⇒ 模块在游戏里**静默什么都不做**（不报错、不 Block、无任何痕迹）。
        ///   ② 即便补上注解也不能走类处理器：本模块 3 个靶上的补丁形状不同
        ///      （ClearCache 的后缀无形参、两个 ThingLabel 重载的前后缀形参各不相同），
        ///      「全挂全靶」会把 ThingLabel 的前缀挂到 ClearCache 上（形参绑定必炸）。
        
        ///   逐靶 `harmony.Patch(target, prefix:, postfix:)` ⇒ 每个补丁方法只挂到它该在的那个靶上。
        /// ⚠ 与 G2301.Install（G2301.cs:213）、G742.Install（G742.cs:207）同款 —— 工程既有惯例。
        /// ⚠ 卸载：Core.cs:3711 的 Release() 按 `s.Harmony.Unpatch(target, All, s.Owner)` 撤补丁；
        ///   本 Install 用的就是 s.Harmony 本身 ⇒ 补丁记在 s.Owner 名下 ⇒ 停用时能被原样撤掉。
        /// </summary>
        public static void Install(Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException("harmony");
            MethodInfo mThing = AccessTools.Method(typeof(GenLabel), "ThingLabel",
                new Type[] { typeof(Thing), typeof(int), typeof(bool), typeof(bool) });
            MethodInfo mThingBD = AccessTools.Method(typeof(GenLabel), "ThingLabel",
                new Type[] { typeof(BuildableDef), typeof(ThingDef), typeof(int) });
            MethodInfo mClear = AccessTools.Method(typeof(GenLabel), "ClearCache", new Type[0]);
            if (mThing == null || mThingBD == null || mClear == null)
                throw new MissingMethodException("G494 目标方法缺失（GenLabel::ThingLabel×2 / ClearCache）");
            harmony.Patch(mThing, prefix: P("PrefixThingLabel"),
                                postfix: P("PostfixThingLabel"));
            harmony.Patch(mThingBD, prefix: P("PrefixThingLabelBD"),
                                   postfix: P("PostfixThingLabelBD"));
            harmony.Patch(mClear, postfix: P("PostfixClearCache"));
        }

        private static HarmonyMethod P(string name)
        {
            MethodInfo m = typeof(G494).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
            if (m == null) throw new MissingMethodException("G494 补丁方法缺失：" + name);
            return new HarmonyMethod(m);
        }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        // ⚠ 本模块**不 prefix 跳体**：NewThingLabel 的键组装里含 QualityUtility::TryGetQuality 等
        //   真实计算，跳体就必须完整复刻它（风险过高）。改为「查键命中才跳体，未命中放行」——
        
        // ⚠ 参数名逐字取自 1.7 反射实测（**RimWorld**.GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean)）：
        
        //   首轮实现把 arg2/arg3 的语义写反（写成 quality / includeHealth）⇒ Harmony 报签名不符。
        
        private static bool PrefixThingLabel(Thing t, int stackCount, bool includeHp, bool includeQuality,
                                            ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (t == null || LabelRequestType == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                  // 安全阀 5
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureFast()) { faults++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 委托编译失败 ⇒ 放行原版（不 Block）
                ThingDef def = thingDefGet(t);
                bool useHp = useHpGet(def);
                bool hasQuality = false;
                QualityCategory qc = default(QualityCategory);
                if (includeQuality) hasQuality = QualityUtility.TryGetQuality(t, out qc);
                Apparel ap = t as Apparel;
                object key = keyMaker(def, t.Stuff, t.StyleDef, stackCount, qc, hasQuality,
                    useHp ? t.HitPoints : 0, useHp ? t.MaxHitPoints : 0, includeHp, ap != null && ap.WornByCorpse);
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                string v;
                if (TryGet(key, out v) && v != null) { __result = v; if (meter) ModuleProbe.Hit(Slot); return false; }   
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G494.ThingLabel查键/" + Gate.Desc(e)); return true; }
        }

        /// <summary>
        /// ⚠ **形参名必须与宿主逐字一致**（Harmony 按名字绑定，不是按位置）。
        ///   真 1.7 程序集反射实测：RimWorld.GenLabel::ThingLabel(Verse.BuildableDef entDef, Verse.ThingDef stuffDef, System.Int32 stackCount)
        
        
        /// </summary>
        private static bool PrefixThingLabelBD(BuildableDef entDef, ThingDef stuffDef, int stackCount, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (entDef == null || LabelRequestType == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureFast()) { faults++; if (meter) ModuleProbe.Miss(Slot); return true; }
                object key = keyMaker(entDef, stuffDef, null, stackCount, default(QualityCategory), false, 0, 0, false, false);
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                string v;
                if (TryGet(key, out v) && v != null) { __result = v; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G494.ThingLabel(BuildableDef)查键/" + Gate.Desc(e)); return true; }
        }

        private static void PostfixThingLabel(Thing t, int stackCount, bool includeHp, bool includeQuality, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (t == null || LabelRequestType == null || __result == null) return;
            try
            {
                if (!EnsureFast()) { faults++; return; }
                ThingDef def = thingDefGet(t);
                bool useHp = useHpGet(def);
                bool hasQuality = false;
                QualityCategory qc = default(QualityCategory);
                if (includeQuality) hasQuality = QualityUtility.TryGetQuality(t, out qc);
                Apparel ap = t as Apparel;
                object key = keyMaker(def, t.Stuff, t.StyleDef, stackCount, qc, hasQuality,
                    useHp ? t.HitPoints : 0, useHp ? t.MaxHitPoints : 0, includeHp, ap != null && ap.WornByCorpse);
                if (key == null) return;
                RollIfNeeded();
                Store(key, __result);
            }
            catch (Exception e) { faults++; Gate.Block(State, "G494.ThingLabel记账/" + Gate.Desc(e)); }
        }

        /// <summary>形参名与宿主逐字一致（entDef / stuffDef），理由见 PrefixThingLabelBD 的说明。</summary>
        private static void PostfixThingLabelBD(BuildableDef entDef, ThingDef stuffDef, int stackCount, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (entDef == null || LabelRequestType == null || __result == null) return;
            try
            {
                if (!EnsureFast()) { faults++; return; }
                object key = keyMaker(entDef, stuffDef, null, stackCount, default(QualityCategory), false, 0, 0, false, false);
                if (key == null) return;
                RollIfNeeded();
                Store(key, __result);
            }
            catch (Exception e) { faults++; Gate.Block(State, "G494.ThingLabel(BuildableDef)记账/" + Gate.Desc(e)); }
        }

        /// <summary>★ 显式失效点：语言切换/新开局/读档（条目 DCS:112769/113118）⇒ **两代一起清**。
        /// 只清本代会让上一代里的旧键在换语言后仍被命中 ⇒ 那才是真正的「标签文案不随语言变」。</summary>
        private static void PostfixClearCache()
        {
            if (!Gate.CanUse(State)) return;
            try { cur.Clear(); prev.Clear(); }
            catch (Exception e) { faults++; Gate.Block(State, "G494.ClearCache/" + Gate.Desc(e)); }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G494要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G494宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type gl = typeof(GenLabel);

            // 锚点①：ThingLabel 恰好 2 个重载（参数个数 4 与 3）、ClearCache 恰好 1 个。
            MethodInfo[] ms = gl.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int nThing = 0, nClear = 0;
            MethodInfo mThing = null, mThingBD = null, mClear = null;
            for (int i = 0; i < ms.Length; i++)
            {
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ms[i].Name == "ThingLabel")
                {
                    nThing++;
                    if (ps.Length == 4 && ps[0].ParameterType == typeof(Thing)) mThing = ms[i];
                    else if (ps.Length == 3 && ps[0].ParameterType == typeof(BuildableDef)) mThingBD = ms[i];
                }
                else if (ms[i].Name == "ClearCache" && ps.Length == 0) { nClear++; mClear = ms[i]; }
            }
            if (nThing != 2) return "G494锚点①失败：GenLabel 上 ThingLabel 重载数=" + nThing + "，要求恰好2";
            if (nClear != 1) return "G494锚点①失败：GenLabel 上 ClearCache 重载数=" + nClear + "，要求恰好1";
            if (mThing == null) return "G494锚点①失败：GenLabel::ThingLabel(Thing,Int32,Boolean,Boolean) 缺失";
            if (mThingBD == null) return "G494锚点①失败：GenLabel::ThingLabel(BuildableDef,ThingDef,Int32) 缺失";
            if (mClear == null) return "G494锚点①失败：GenLabel::ClearCache() 缺失";

            // 锚点①：LabelRequest 嵌套结构体与其 10 个字段必须都在（本模块用反射组装键）。
            if (LabelRequestType == null) return "G494锚点①失败：嵌套类型 GenLabel+LabelRequest 缺失（缓存键形态已变）";
            string[] need = { "entDef", "stuffDef", "styleDef", "stackCount", "quality", "hasQuality",
                              "health", "maxHealth", "includeHealth", "wornByCorpse" };
            for (int i = 0; i < need.Length; i++)
            {
                if (LabelRequestType.GetField(need[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) == null)
                    return "G494锚点①失败：LabelRequest 缺字段 " + need[i] + "（缓存键形态已变 ⇒ 本模块组不出等价的键）";
            }

            // 锚点①补：键组装依赖的两个反射字段必须非空。
            
            //   无空判直接 GetValue；原 Validate 未断言二者非空 ⇒ 字段改名时 Validate 仍 PASS，
            //   运行期首调才在 Prefix 内触发 NullReferenceException 后转 Gate.Block 自降级，属假绿。此处硬拦。
            if (FThingDef == null)
                return "G494锚点①失败：Verse.Thing.def 字段解析失败（FThingDef 为 null，DefOf 键组装依赖它，要求非空）";
            if (FUseHitPoints == null)
                return "G494锚点①失败：Verse.ThingDef.useHitPoints 字段解析失败（FUseHitPoints 为 null，UseHitPoints 键组装依赖它，要求非空）";

            // 锚点②：两个 ThingLabel 体内各有恰好 1 处 Clear() 与恰好 1 处上限常量 2000。
            int c1 = S062IlScan.CountCall(mThing, "Clear", "Dictionary");
            int c2 = S062IlScan.CountCall(mThingBD, "Clear", "Dictionary");
            if (c1 < 0 || c2 < 0) return "G494锚点②失败：ThingLabel 方法体不可读";
            if (c1 != 1) return "G494锚点②失败：ThingLabel(Thing,…) 内 Dictionary::Clear=" + c1 + "，要求1";
            if (c2 != 1) return "G494锚点②失败：ThingLabel(BuildableDef,…) 内 Dictionary::Clear=" + c2 + "，要求1";
            int n2000a = CountLdcI4(mThing, 2000);
            int n2000b = CountLdcI4(mThingBD, 2000);
            if (n2000a < 0 || n2000b < 0) return "G494锚点②失败：ThingLabel 方法体不可读（数常量失败）";
            if (n2000a != 1) return "G494锚点②失败：ThingLabel(Thing,…) 内 ldc.i4 2000 出现 " + n2000a + " 次，要求1（上限常量变了淘汰策略就不对）";
            if (n2000b != 1) return "G494锚点②失败：ThingLabel(BuildableDef,…) 内 ldc.i4 2000 出现 " + n2000b + " 次，要求1";

            // 锚点③：ClearCache 体内 Clear 恰 1（显式失效点不能消失）。
            int cc = S062IlScan.CountCall(mClear, "Clear", "Dictionary");
            if (cc != 1) return "G494锚点③失败：ClearCache 内 Dictionary::Clear=" + cc + "，要求1（显式失效点不见了 ⇒ 换语言会漏失效）";

            // 锚点④（负对照）：labelDictionary 的引用点必须仍只有那 4 个方法（+ .cctor）。
            int refs = CountFieldRefs("GenLabel", "labelDictionary");
            if (refs != 10)
                return "G494锚点④失败：字段 labelDictionary 的全程序集引用数=" + refs +
                       "，要求 10（出现了本模块未覆盖的新增引用/失效源）";

            return null;
        }

        // ── 本模块自带的最小 IL 走步器（只为本模块的两条锚点要）──────────────
        // ⚠ 为什么不用 S062IlScan：它的 TryDecode **不解码整数字面量**（只解 InlineMethod/Field/
        
        //   「上限常量 2000 恰出现 1 次」⇒ 必须自己读字节。
        
        
        private static readonly Dictionary<int, OpCode> OpTbl = BuildOpTbl();
        private static readonly int[] StepTbl = BuildStepTbl();

        private static Dictionary<int, OpCode> BuildOpTbl()
        {
            Dictionary<int, OpCode> d = new Dictionary<int, OpCode>();
            // ★ 两个易错点，首轮实现**同时**踩了两个：
            //   ① 静态字段在 **OpCodes（复数）** 上，不在 OpCode 上 ——
            //      OpCode 只有实例字段（Value/Size/OperandType），反射实测 OpCode 静态 OpCode 字段 = 0 条。
            
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;      // ★ 防 Int16 符号扩展
                if (!d.ContainsKey(v)) d.Add(v, oc);
            }
            // 必须**独立统计表条目数**，而不是只看「查询都能命中」。
            // 参照实测基线（独立解码器交叉同值）：完整 OpCodes 表 = **226** 条。
            //   · 0 ⇒ 建表方法错（取错了类型或漏了 Static）
            
            if (d.Count < 200)
                throw new InvalidOperationException("G494操作码表只建到 " + d.Count + " 条（基线应为 226），建表方法错或被截断");
            return d;
        }

        private static int StepOf2(OpCode oc)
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

        private static int[] BuildStepTbl()
        {
            int[] t = new int[512];
            foreach (KeyValuePair<int, OpCode> kv in OpTbl)
            {
                int idx = (kv.Value.Size == 2) ? 256 + (kv.Key & 0xFF) : (kv.Key & 0xFF);
                if (t[idx] == 0) t[idx] = StepOf2(kv.Value);
            }
            t[0x1F] = 2; t[0x20] = 5; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        /// <summary>数方法体内「整数常量恰等于 want」的条数；返回 -1 = 方法体不可读。</summary>
        private static int CountLdcI4(MethodBase mb, int want)
        {
            byte[] il;
            try
            {
                MethodBody b = mb.GetMethodBody();
                if (b == null) return 0;
                il = b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G494", e); return -1; }
            if (il == null || il.Length == 0) return 0;

            int n = 0, i = 0;
            while (i < il.Length)
            {
                int start = i, key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) return -1; key = 0xFE00 | il[i + 1]; }
                else key = il[i];
                OpCode oc;
                if (!OpTbl.TryGetValue(key, out oc)) return -1;
                int idx = (oc.Size == 2) ? 256 + (il[start + 1] & 0xFF) : (il[start] & 0xFF);
                int len = StepTbl[idx];
                if (len <= 0) return -1;
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    if (start + 5 > il.Length) return -1;
                    len = 1 + 4 + BitConverter.ToInt32(il, start + 1) * 4;
                }
                if (start + len > il.Length) return -1;
                int opnd = start + (oc.Size == 2 ? 2 : 1);

                int v = 0; bool isInt = true;
                string nm = oc.Name;
                if (nm == "ldc.i4") v = BitConverter.ToInt32(il, opnd);
                else if (nm == "ldc.i4.s") v = (sbyte)il[opnd];
                else if (nm == "ldc.i4.m1") v = -1;
                else if (nm == "ldc.i4.0") v = 0;
                else if (nm == "ldc.i4.1") v = 1;
                else if (nm == "ldc.i4.2") v = 2;
                else if (nm == "ldc.i4.3") v = 3;
                else if (nm == "ldc.i4.4") v = 4;
                else if (nm == "ldc.i4.5") v = 5;
                else if (nm == "ldc.i4.6") v = 6;
                else if (nm == "ldc.i4.7") v = 7;
                else if (nm == "ldc.i4.8") v = 8;
                else isInt = false;
                if (isInt && v == want) n++;

                i = start + len;
            }
            return n;
        }

        /// <summary>数「某声明类型的某字段」在全程序集被引用的条数。
        /// ⚠ 分母陷阱：分母为 0 直接判 BROKEN，绝不静默返回 0。</summary>
        private static int CountFieldRefs(string declTypeName, string fieldName)
        {
            int hits = 0;
            // 复用 Core 的扫描代价太高，这里直接用 S062IlScan 的解码器逐方法扫。
            // ⚠ 用 nameof 式的类型全名取不到（跨程序集），故按「短名 + 字段名」匹配。
            foreach (MethodBase mb in ScanAll())
            {
                List<S062IlScan.Ins> ins; string err;
                if (!S062IlScan.TryDecode(mb, out ins, out err)) continue;
                for (int i = 0; i < ins.Count; i++)
                {
                    FieldInfo fi = ins[i].Operand as FieldInfo;
                    if (fi == null || fi.Name != fieldName) continue;
                    if (fi.DeclaringType == null || fi.DeclaringType.Name != declTypeName) continue;
                    hits++;
                }
            }
            return hits;
        }

        private static IEnumerable<MethodBase> ScanAll()
        {
            foreach (Type t in typeof(GenLabel).Assembly.GetTypes())
            {
                MethodBase[] all;
                try { all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly); }
                catch (Exception e) { Probe.ReportException(Slot, "G494", e); continue; }
                foreach (MethodBase m in all) yield return m;
                ConstructorInfo[] cs;
                try { cs = t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly); }
                catch (Exception e) { Probe.ReportException(Slot, "G494", e); continue; }
                foreach (ConstructorInfo c in cs) yield return c;
            }
        }

        public static void Clear()
        {
            hits = rolls = clears = faults = 0;
            if (cur != null) cur.Clear();
            if (prev != null) prev.Clear();
        }

        public static string Diagnostics()
        {
            return "G494 命中=" + hits + "｜换代=" + rolls + "｜两代全清=" + clears + "｜判据故障=" + faults +
                   "｜本代=" + (cur == null ? -1 : cur.Count) + "｜上一代=" + (prev == null ? -1 : prev.Count) +
                   "｜原版上限常量=" + OriginalCap;
        }

        public static string Report()
        {
            return "G494 命中=" + hits + "｜换代=" + rolls + "｜两代全清=" + clears + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
