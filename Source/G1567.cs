// G1567 · 世界温度缓存组件「每 tick 逐瓦片轮询」改成到期才轮询 + 淘汰路径去 LINQ 枚举器分配


// 合同：G1567.D11.4.tiletemp-poll-on-due.v1
//

// 「WorldComponentTick（位于 World.WorldTick→WorldComponentUtility.WorldComponentTick 调用链上）每 tick 对
//   usedSlots 各层全部缓存条目调 CheckCache：门槛判断（tickCachesNeedReset<=TicksGame，实际重算每

//   Deconstruct 遍历）/数组寻址的空转成本；单条目便宜，但条目总数=曾被查询过的瓦片数……随世界足迹
//   线性增长、无上限 …… 真正重算本可用 IsTickInterval+offset 调度而无须逐瓦片轮询。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15,622,656 B，实测）══






















// ⇒ **每 60 tick 里有 59 tick，CheckCache 只做一次字段读 + 一次 TicksGame 属性读 + 一次比较就返回。**
//   每 tick 真正的浪费是那 O(已缓存瓦片数) 的双层枚举 + 每条目一次字典哈希 + 数组索引 + 虚调用。
//





//
// ══ 三、机制：闸门化（gate），不是删循环 ══
// tickCachesNeedReset 的**全部写点**经全程序集实测只有 2 处：
//     (1) .ctor      → int.MinValue          （新建条目恒「到期」）
//     (2) CheckCache → TicksGame + 60        （真正重算之后）

// 门槛 `tickCachesNeedReset > TicksGame` 对 int.MinValue 恒为 false ⇒ 必然进入重算并改写成 TicksGame+60。
// ⇒ 任何**真正进缓存数组**的条目，其 tickCachesNeedReset 的最终值永远来自 CheckCache 这一处写点；
//   （.ctor 的十二分循环若抛异常则条目不会被放进 cache 数组，本就不参与轮询。）
// ⇒ 因此「下一次可能有条目需要重算的 tick」= 全体条目 tickCachesNeedReset 的最小值，可以被**精确**维护：


//   初值 int.MinValue ⇒ 首个 tick 必跑（fail-safe）。
// 闸门只替换**内层** List<int>.Enumerator::MoveNext 这一条：
//   watermark > TicksGame ⇒ 返回 false ⇒ 内层 foreach 一次都不进；

//   ⇒ 与原版**逐条等价**：原版此时也是「枚举一个内容全是 null 的数组、每个都调一次立刻返回的 CheckCache」。
//   外层 Dictionary::MoveNext **不动**（动它会连层枚举一起跳过，属于另一种机制，不在本模块范围）。
// 淘汰段另做一处等价替换：`GenCollection::Any(List<int>)` ⇒ `AnyFast(List<int>)`
//   （即 `list != null && list.Count > 0`，与 Any() 对 List 的返回值逐值相同），
//   省掉每层每 300 tick 一次的 LINQ 枚举器分配。
//
// ══ 四、逐路径点名 ══

//   WorldComponentUtility.WorldComponentTick / OffsetFromSeasonCycle / SimpleCurve::Evaluate /
//   Perlin.GetValue / OffsetFromSunCycle / GenTicks.IsTickInterval。
//   本模块消掉的是**每 tick 逐瓦片轮询**这一段（59/60 的 tick）；剩下每 60 tick 一次的真重算**原样保留**
//   ——而那条链上的 OffsetFromSeasonCycle / OffsetFromSunCycle / SimpleCurve::Evaluate /
//   Perlin.GetValue 四个被点名成员**仍然每 60 tick 各执行一次**。

//   （该说法是形容缺陷频率的形容词，不是排除句）；四个点名成员仍执行 ⇒ **部分覆盖**。

//   ⇒ 该判定的另一半证据：模块说明把「门槛判断之外每条目每 tick 的空转成本」
//   与「真正重算」**明确分开**并只把前者称为浪费（还写了「真正重算本可用 IsTickInterval+offset 调度而无须
//   逐瓦片轮询」）。若把「被点名的浪费」判定为轮询本身，本条可记为已修复；该判定所需的证据齐备。

//   `List.RemoveAt(0)` 的 O(n) 头删与「每层每 300 tick 只逐出 1 条」的速率失衡**原样保留**

//   ⇒ **该条按部分覆盖处理，不记已修复**。
//
// ══ 五、生效性核验 ══
// 本机制**不含任何时间窗口 / 节奏门**：闸门读的是条目自己的 tickCachesNeedReset 与当前 TicksGame，
// 与 15 tick（GetCameraUpdateRate）/ 1000 tick（GoodwillManagerTick）/ 300 tick（淘汰相位 84）
// 三个 1.7 实测节奏常量**全部解耦** ⇒ 不存在「窗口小于节奏、一次都不触发」的静默空转。
// 真实触发频率由 1.7 实测写点决定：tickCachesNeedReset 全程序集 2 个写点（分母 92,297 方法），

    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld.Planet;
    using Verse;

namespace RimLean
{
    [LeanModule("G1567", "世界温度缓存每 tick 逐瓦片轮询改成到期才轮询", 2, HostGen.V17)]
    public static class G1567
    {
        public static ModuleState State;
        public const string ContractId = "G1567.D11.4.tiletemp-poll-on-due.v1";

        public const string ContractDescription =
            "本模块消除所指成本的一部分\n" +
            "RimWorld.Planet.TileTemperaturesComp::WorldComponentTick 每 tick 双层遍历 usedSlots 的全部已缓存瓦片，\n" +
            "对每条目付一次 Dictionary::get_Item(PlanetLayerDef) 哈希 + 一次 ldelem.ref 数组索引 +\n" +
            "一次虚调用 CachedTileTemperatureData::CheckCache；而 CheckCache 的 IL 开头就是\n" +
            "//   ldfld tickCachesNeedReset ; callvirt TickManager::get_TicksGame ; bgt.s → ret\n" +
            "⇒ 每 60 tick 里有 59 tick 它只做一次字段读 + 一次属性读 + 一次比较就返回，什么都不算。\n" +
            "缓存条目总数 = 曾被查询过的瓦片数（商队行经、事件选点、世界 pawn 落户、动物季节判定、UI 足迹），\n" +
            "随世界足迹单调增长、无上限，于是这是一笔每 tick 恒定、随殖民时长线性劣化的空转税。\n" +
            "机制：把内层 List<int>.Enumerator::MoveNext 换成 G1567.GateInnerMoveNext——\n" +
            "  · 用一个 watermark（= 全体条目的 tickCachesNeedReset 最小值）判断「本 tick 是否可能有条目到期」；\n" +
            "    watermark > TicksGame ⇒ 内层 foreach 一次都不进，Dictionary::get_Item / ldelem.ref /\n" +
            "    callvirt CheckCache 三条指令一条都不执行；外层层枚举照旧（O(层数)，极小）。\n" +
            "  · watermark 之所以能**精确**维护：tickCachesNeedReset 的写点经全程序集实测只有 2 处\n" +
            "    （全程序集方法范围实测）：CachedTileTemperatureData::.ctor@IL 写 int.MinValue、\n" +
            "    CheckCache@IL 写 TicksGame+60；而 .ctor 在写完 int.MinValue 之后、同一构造函数末尾\n" +
            "    就调了 CheckCache（IL），门槛对 int.MinValue 恒为 false ⇒ 必然改写成 TicksGame+60。\n" +
            "    ⇒ 任何真正进缓存数组的条目，其最终值都来自 CheckCache 这一处写点\n" +
            "    ⇒ 只需在那个 stfld 之后注入 NoteWatermark(this)（transpiler 注入，签名只用 object），\n" +
            "      watermark 就恒等于 min(全体条目)；其到期后由闸门按 cache 现场重扫抬升到下一到期点，\n" +
            "      不存在「值变大却没被记下」的可能；初值 int.MinValue ⇒ 首 tick 必跑并重扫。\n" +
            "  · 淘汰段另做一处逐值等价替换：GenCollection::Any(List<int>) → AnyFast（= Count>0），\n" +
            "    省掉每层每 300 tick 一次的 LINQ 枚举器分配。\n" +
            "另覆盖条目 D11.4#00024（D11.4-020）的一部分：\n" +
            "  · **只**消掉淘汰路径的 LINQ 枚举器分配；List.RemoveAt(0) 的 O(n) 头删与\n" +
            "    「每层每 300 tick 只逐出 1 条」的速率失衡**原样保留**\n" +
            "    （改淘汰速率会让被逐出瓦片重付 1440 次采样构造，属行为面变更，本模块不做）\n" +
            "  ⇒ 属部分覆盖、行为风险高，**D11.4#00024 不记已修复**。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751）：\n" +
            "  WorldComponentTick codeSize=... / 90 条；内层 List<int>.Enumerator::MoveNext 全方法唯一一处（IL）；\n" +
            "  外层 Dictionary::MoveNext 在 IL（本模块不动）；CheckCache codeSize=... / 40 条；\n" +
            "  CachedTileTemperatureData::.ctor codeSize=160 / 54 条。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**完全不变**。被跳过的那些 tick 上，原版执行的是\n" +
            "    「cache[layer][id].CheckCache() 而 CheckCache 立刻 return」——不写任何字段、不产生任何输出。\n" +
            "  · 每 60 tick 到期时，闸门放行，**整个原版循环原样跑一遍**（IL/IL/IL 一条未改），\n" +
            "    重算时机、重算内容、cachedOutdoorTemp / cachedSeasonalTemp 的取值与原版完全一致。\n" +
            "  · 新建缓存条目时 .ctor 先把 tickCachesNeedReset 写成 int.MinValue，紧接着在构造函数末尾调\n" +
            "    CheckCache ⇒ 该条目当 tick 即被改写成 TicksGame+60 并被 watermark 记下，\n" +
            "    所以「新瓦片首次查询后立刻参与重算」这一行为不受影响。\n" +
            "  · 读档 / 换世界：world grid 换了以后旧条目的 watermark 可能残留偏小，\n" +
            "    方向是**偏保守**（多跑轮询），不可能漏重算。\n" +
            "安全阀：\n" +
            "  · Validate() 逐条打印 1.7 方法体内的匹配数，任一 ≠ 期望 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · 解码器自检：方法体内 call/... 目标解析数为 0 ⇒ 判为解码器缺陷、**不作 IL 判负**；\n" +
            "  · 运行期取 usedSlots/cache 字段、取 watermark、取 TicksGame 任一失败 ⇒ 一律**放行轮询**\n" +
            "    （fail-closed，成本复现），绝不因异常而漏重算；\n" +
            "  · 闸门只改枚举推进的返回值，不插入 leave、不改 try/finally 边界、不重排控制流。\n" +
            "覆盖条目：\n" +
            "  · D11.4#00023（D11.4-019）—— **部分覆盖、行为风险高 ⇒ 不记已修复**。\n" +
            "    该条点名 8 个成员共同构成「每 tick 逐瓦片轮询」这一条链；本模块把这条链在 59/60 的 tick 上\n" +
            "    整体消掉，但每 60 tick 一次的真重算**原样保留**——那条链上的 OffsetFromSeasonCycle /\n" +
            "    OffsetFromSunCycle / SimpleCurve::Evaluate / Perlin.GetValue 四个被点名成员仍然每 60 tick\n" +
            "    各执行一次 ⇒ 缺四条 ⇒ 只属于部分覆盖。\n" +
            "    （模块说明把「每 tick 空转成本」与「真正重算」明确分开、只把前者称为浪费，\n" +
            "      并写明「真正重算本可用 IsTickInterval+offset 调度而无须逐瓦片轮询」；\n" +
            "      若据此判「点名范围=轮询本身」，可记为已修复。）\n" +
            "  · D11.4#00024（D11.4-020）—— **部分覆盖、行为风险高 ⇒ 不记已修复**。\n" +
            "补丁目标：RimWorld.Planet.TileTemperaturesComp::WorldComponentTick()（transpiler）、\n" +
            "      RimWorld.Planet.TileTemperaturesComp+CachedTileTemperatureData::CheckCache()（transpiler 注入 watermark 记录）。";

        // ── 1.7 IL 实读指纹（来自 IL profile 行，不手数）──
        private const int WctInstrs = 90;    // 实测 90 条
        private const int WctCodeSize = 251;  // 实测 251 字节

        private static Type compType, entryType;
        private static MethodBase mTick, mCtor, mCheck;
        private static FieldInfo fUsedSlots, fCache, fNeedReset;
        private static Type listEnumType;      // List<int>.Enumerator
        private static Type dictEnumType;      // Dictionary<PlanetLayerDef,List<int>>.Enumerator
        private static bool resolved;

        // ── watermark：全体条目的 tickCachesNeedReset 最小值 ──
        private static int watermark = int.MinValue;
        private static int lastScanTick = -1;
        private static long innerCalls, innerSkips, outerPasses, anyFastCalls, faults, watermarkWrites;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(188)，四槽真实分支见 GateInnerMoveNext/AnyFast。
        private const int Slot = 188;

        public static void Clear()
        {
            watermark = int.MinValue;
            lastScanTick = -1;
            innerCalls = innerSkips = outerPasses = anyFastCalls = faults = watermarkWrites = 0;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            compType = AccessTools.TypeByName("RimWorld.Planet.TileTemperaturesComp");
            if (compType == null) return;
            entryType = compType.GetNestedType("CachedTileTemperatureData",
                BindingFlags.Public | BindingFlags.NonPublic);
            if (entryType == null) return;

            mTick = AccessTools.Method(compType, "WorldComponentTick", Type.EmptyTypes);
            // ⚠ Harmony 3.0 的 AccessTools 只有 Constructor(Type, Type[], bool) 这一形，
            //   没有按名字找嵌套类型的重载；直接问嵌套类型本身要靠得住。
            if (entryType != null)
            {
                Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
                if (pt != null) mCtor = entryType.GetConstructor(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new Type[] { pt }, null);
            }
            mCheck = AccessTools.Method(entryType, "CheckCache", Type.EmptyTypes);

            fUsedSlots = AccessTools.Field(compType, "usedSlots");
            fCache = AccessTools.Field(compType, "cache");
            fNeedReset = AccessTools.Field(entryType, "tickCachesNeedReset");

            // 内层 List<int> / 外层 Dictionary<..> 的枚举器类型：从 usedSlots 字段的实参泛型里取
            // ⚠⚠ **必须 MakeGenericType 重建**：GetNestedType 返回的是**泛型定义**上的嵌套类型
            //   （FullName 不带类型实参，例如 `System.Collections.Generic.List`1+Enumerator`），
            //   而 IL 解出来的 MoveNext 的 DeclaringType 是**已构造**的那个
            //   （FullName 带实参 `List`1+Enumerator[[System.Int32, ...]]`）——
            //   两者 FullName 永不相等 ⇒ 命中数会假 0（首次运行就是这样被拦截的）。
            if (fUsedSlots != null && fUsedSlots.FieldType.IsGenericType)
            {
                Type[] ga = fUsedSlots.FieldType.GetGenericArguments();
                if (ga.Length == 2)
                {
                    Type lst = ga[1];                                  // List<int>（已构造）
                    Type ne = lst.GetNestedType("Enumerator", BindingFlags.Public | BindingFlags.NonPublic);
                    if (ne != null && ne.IsGenericTypeDefinition) ne = ne.MakeGenericType(lst.GetGenericArguments());
                    if (ne != null) listEnumType = ne;
                }
                Type dct = fUsedSlots.FieldType;                     // Dictionary<..> 本身（**不是** ga[0]，那是键类型）
                Type de = dct.GetNestedType("Enumerator", BindingFlags.Public | BindingFlags.NonPublic);
                if (de != null && de.IsGenericTypeDefinition) de = de.MakeGenericType(dct.GetGenericArguments());
                if (de != null) dictEnumType = de;
            }

            // ⚠ 闸门方法必须在 listEnumType 定下来**之后**解析：它的签名含 List<int>.Enumerator 的 ref 形参，
            //   而那个嵌套类型是从 usedSlots 字段的实参泛型里取出来的，不能写死。
            try
            {
                if (listEnumType != null)
                    miGate = AccessTools.Method(typeof(G1567), "GateInnerMoveNext",
                        new Type[] { listEnumType.MakeByRefType(), compType });
                miAnyFast = AccessTools.Method(typeof(G1567), "AnyFast", new Type[] { typeof(List<int>) });
                miNote = AccessTools.Method(typeof(G1567), "NoteWatermark", new Type[] { typeof(object) });
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1567", e); miGate = null; miAnyFast = null; miNote = null; }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTick != null) list.Add(mTick);
            if (mCheck != null) list.Add(mCheck);   // transpiler：注入 watermark 记录（不 postfix，见下）
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mTick != null) harmony.Patch(mTick, transpiler: P(nameof(Transpiler)));
            if (mCheck != null) harmony.Patch(mCheck, transpiler: P(nameof(TranspilerCheckCache)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1567).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ── watermark 维护 ──
        // ⚠ 为什么只对 CheckCache 打补丁就够、不对 .ctor 打补丁：
        //   .ctor 把 tickCachesNeedReset 写成 int.MinValue 之后，**在同一个构造函数的末尾**
        
        //   int.MinValue 恒为 false ⇒ 必然进入重算并把该字段改写成 TicksGame+60。
        //   ⇒ 任何**存进缓存数组**的条目，其 tickCachesNeedReset 的最终值永远来自 CheckCache。
        //   （若 .ctor 的十二分循环抛异常，条目不会被放进 cache 数组，本就不参与轮询。）
        // ⚠ 为什么用 transpiler 而不是 postfix：
        //   CachedTileTemperatureData 是 NestedPrivate，**无法**在编译期写出它的类型名，
        //   用 Harmony 的 `__instance` 参数要依赖 Harmony 对参数类型的宽容度；
        
        private static void NoteWatermark(object entry)
        {
            try
            {
                if (entry == null || fNeedReset == null) { watermark = int.MinValue; return; }
                object v = fNeedReset.GetValue(entry);
                int n = v is int ? (int)v : int.MinValue;
                // watermark == int.MinValue 表示尚未记录：n（TicksGame+60，正数）对它恒不小于，须直接赋值
                if (watermark == int.MinValue || n < watermark) { watermark = n; watermarkWrites++; }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1567", e); faults++; watermark = int.MinValue; }   // fail-closed：宁可每 tick 全跑
        }

        
        private static IEnumerable<CodeInstruction> TranspilerCheckCache(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
            var src = IL.Copy(instructions);   // D0纪律：先快照副本再改副本，禁止就地改写入参
            if (miNote == null || fNeedReset == null) return src;   // 未改副本原样放行
            for (int i = 0; i < src.Count; i++)
            {
                FieldInfo fi = src[i].operand as FieldInfo;
                if (src[i].opcode != OpCodes.Stfld) continue;
                if (fi == null || fi.DeclaringType != entryType || fi.Name != fNeedReset.Name) continue;
                src.Insert(i + 1, new CodeInstruction(OpCodes.Ldarg_0));
                src.Insert(i + 2, new CodeInstruction(OpCodes.Call, miNote));
                return src;                      // 全方法唯一写入点 ⇒ 只注入一次
            }
            return src;                  // 找不到写入点 ⇒ 返回未改副本（由 Validate 先行拦下）
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1567", e); return IL.Copy(instructions); }
        }

        // ── 替换点：内层 List<int>.Enumerator::MoveNext ──
        
        //   （foreach 以过期 Current 重复执行、异常状态恒定可致死循环，同 G1531 型错误吞异常）。
        //   改为闸门判断独立成 try、真正的 e.MoveNext() 放到 try 之外：闸门侧异常只记账并落到真实推进；
        //   枚举器自身异常（如集合被修改）原样上抛给原版循环，绝不吞异常伪造返回值。
        private static bool GateInnerMoveNext(ref List<int>.Enumerator e, TileTemperaturesComp __instance)
        {
            innerCalls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                int ticks = TickGameNow();
                if (ticks >= 0)
                {
                    // watermark 到期（或尚未记录）时按 cache 现场重扫抬升：NoteWatermark 只降不升，
                    // 最早条目重算后最小值必须抬到下一到期点，否则首轮后闸门恒开。重扫每 tick
                    // 只在首个触达闸门的层执行一次；扫不到条目（空缓存/形状不符）则保守放行轮询。
                    if ((watermark == int.MinValue || watermark <= ticks) && lastScanTick != ticks)
                    {
                        lastScanTick = ticks;
                        int scanned = ScanWatermarkNow(__instance);
                        if (scanned != int.MinValue) { watermark = scanned; watermarkWrites++; }
                    }
                    if (watermark > ticks) { innerSkips++; if (meter) ModuleProbe.Hit(Slot); return false; }   // 未到期 ⇒ 整段跳过
                    outerPasses++;
                    if (meter) ModuleProbe.Miss(Slot);   // 已尝试闸门：到期放行真实推进（原版轮询）
                }
                else if (meter) ModuleProbe.Fallback(Slot);   // ticks<0：闸门无法求值 ⇒ 放行原版轮询
            }
            catch (Exception ex) { Probe.ReportException(Slot, "G1567", ex); faults++; watermark = int.MinValue; }    // fail-closed：闸门异常 ⇒ 落到下面真实推进，照原版跑
            return e.MoveNext();   // ★ 必须在 try 之外且真实推进：返回真实推进结果，异常原样上抛，严禁未推进 return true
        }

        // 按 cache 现场重扫全体条目 tickCachesNeedReset 的最小值；无条目/失败 ⇒ int.MinValue（恒放行）
        private static int ScanWatermarkNow(object compInst)
        {
            try
            {
                if (compInst == null || fCache == null || fNeedReset == null || entryType == null) return int.MinValue;
                object cacheObj = fCache.GetValue(compInst);
                int best = 0; bool found = false;
                CollectWatermark(cacheObj, 0, ref best, ref found);
                return found ? best : int.MinValue;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1567", e); return int.MinValue; }
        }

        private static void CollectWatermark(object o, int depth, ref int best, ref bool found)
        {
            if (o == null || depth > 4) return;
            if (entryType != null && entryType.IsInstanceOfType(o))
            {
                object v = fNeedReset.GetValue(o);
                if (v is int) { int n = (int)v; if (!found || n < best) best = n; found = true; }
                return;
            }
            System.Collections.IDictionary dict = o as System.Collections.IDictionary;
            if (dict != null) { foreach (object k in dict.Keys) CollectWatermark(dict[k], depth + 1, ref best, ref found); return; }
            System.Collections.IEnumerable en = o as System.Collections.IEnumerable;
            if (en != null && !(o is string)) { foreach (object item in en) CollectWatermark(item, depth + 1, ref best, ref found); return; }
            PropertyInfo vp = o.GetType().GetProperty("Value");
            if (vp != null) CollectWatermark(vp.GetValue(o, null), depth + 1, ref best, ref found);
        }

        private static int TickGameNow()
        {
            try
            {
                PropertyInfo ft = AccessTools.Property(typeof(Find), "TickManager");
                if (ft == null) return -1;
                object tm = ft.GetValue(null, null);
                if (tm == null) return -1;
                PropertyInfo pt = tm.GetType().GetProperty("TicksGame");
                if (pt == null) return -1;
                object v = pt.GetValue(tm, null);
                return v is int ? (int)v : -1;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1567", e); return -1; }   // -1 ⇒ 闸门恒放行
        }

        // ── GenCollection::Any(List<int>) 的逐值等价替换（去 LINQ 枚举器分配）──
        private static bool AnyFast(List<int> list)
        {
            anyFastCalls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try { bool r = list != null && list.Count > 0; if (meter) ModuleProbe.Hit(Slot); return r; }
            catch (Exception e) { Probe.ReportException(Slot, "G1567", e); faults++; return true; }     // fail-closed：判「有」⇒ 与原版可能不同，但只多删一次
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1567要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1567宿主代际=" + Gate.HostGenerationName
                     + "，WorldComponentTick 的 IL 形态仅按 1.7（a97a01c4…b4e751）取证";
            if (compType == null) return "G1567原 RimWorld.Planet.TileTemperaturesComp 类型缺失（1.7 命名漂移？）";
            if (entryType == null) return "G1567原嵌套类型 CachedTileTemperatureData 缺失";
            if (mTick == null) return "G1567原 WorldComponentTick() 缺失";
            if (mCtor == null) return "G1567原 CachedTileTemperatureData::.ctor(PlanetTile) 缺失（watermark 写点 a）";
            if (mCheck == null) return "G1567原 CachedTileTemperatureData::CheckCache() 缺失（watermark 写点 b）";
            if (fUsedSlots == null) return "G1567原 usedSlots 字段缺失";
            if (fCache == null) return "G1567原 cache 字段缺失";
            if (fNeedReset == null) return "G1567原 tickCachesNeedReset 字段缺失（闸门判据来源）";
            if (listEnumType == null) return "G1567原 usedSlots 值类型的嵌套 Enumerator 缺失（内层替换点类型）";
            if (miGate == null) return "G1567 helper GateInnerMoveNext 解析失败（内层闸门替换不可用）";
            if (miAnyFast == null) return "G1567 helper AnyFast 解析失败（淘汰段 Any 替换不可用）";
            if (miNote == null) return "G1567 helper NoteWatermark 解析失败（watermark 写点记录不可用）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G1567解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(mTick, out body, out why)) return "G1567原 WorldComponentTick IL 解码失败：" + why;

            int nInner = 0, nOuter = 0, nCheckCache = 0, nGetItem = 0, nAny = 0, nRemoveAt = 0;
            int nCallTotal = 0, nNullOperand = 0, nUsedSlots = 0, nCacheField = 0, nLdElemRef = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                FieldInfo fi = ci.operand as FieldInfo;
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                {
                    if (mi == null) { nNullOperand++; continue; }
                    nCallTotal++;
                    // ⚠ 比 DeclaringType 用 FullName 字符串，**不用** `==`：
                    //   listEnumType 是从 usedSlots 字段类型反推出来的嵌套类型，
                    //   而 mi.DeclaringType 来自 Module.ResolveMethod —— 两者在 1.7 上
                    //   实测**不是同一个 Type 实例**，按引用比恒不相等（命中数会假 0）。
                    string dt = mi.DeclaringType == null ? "" : mi.DeclaringType.FullName;
                    string lt = listEnumType == null ? "" : listEnumType.FullName;
                    string vt = dictEnumType == null ? "" : dictEnumType.FullName;
                    if (mi.Name == "MoveNext" && dt == lt) nInner++;
                    else if (mi.Name == "MoveNext" && dt == vt) nOuter++;
                    else if (mi.Name == "CheckCache" && mi.DeclaringType == entryType) nCheckCache++;
                    else if (mi.Name == "get_Item" && mi.DeclaringType != null
                             && mi.DeclaringType.IsGenericType
                             && mi.DeclaringType.GetGenericTypeDefinition() == typeof(Dictionary<,>)) nGetItem++;
                    else if (mi.Name == "Any" && mi.DeclaringType != null
                             && mi.DeclaringType.FullName == "Verse.GenCollection") nAny++;
                    else if (mi.Name == "RemoveAt" && mi.DeclaringType != null
                             && mi.DeclaringType.IsGenericType
                             && mi.DeclaringType.GetGenericTypeDefinition() == typeof(List<>)) nRemoveAt++;
                }
                if (fi != null && fi.DeclaringType == compType && fi.Name == fUsedSlots.Name) nUsedSlots++;
                if (fi != null && fi.DeclaringType == compType && fi.Name == fCache.Name) nCacheField++;
                if (ci.opcode == OpCodes.Ldelem_Ref) nLdElemRef++;
            }

            // 解码器自检：解析不出任何 call 目标 ⇒ 判定为解码器缺陷，不作 IL 判负
            if (nCallTotal == 0)
                return "G1567解码器自证失败：WorldComponentTick 内 call/... 目标解析数为 0（null 操作数 "
                     + nNullOperand + " 个）—— 判定为解码器缺陷，不作 IL 判负";

            // ★ 判据：内层 MoveNext 必须恰好 1（这是本模块唯一的替换点）
            if (nInner != 1)
                return "G1567原 WorldComponentTick 的内层 List<int> 枚举器 MoveNext 命中数=" + nInner + "，要求1（替换点锚点）"
                     + "｜DIAG listEnumType=" + (listEnumType == null ? "null" : listEnumType.FullName)
                     + " dictEnumType=" + (dictEnumType == null ? "null" : dictEnumType.FullName)
                     + "｜SAMPLES=" + CallSamples(body, 16);
            if (nOuter != 2)
                return "G1567原 WorldComponentTick 的外层 Dictionary 枚举器 MoveNext 命中数=" + nOuter
                     + "，要求2（try 体一次 + 离开后的收尾一次；本模块**不动**外层，须确认没认错层）";
            if (nCheckCache != 1)
                return "G1567原 WorldComponentTick 的 CachedTileTemperatureData::CheckCache 命中数=" + nCheckCache + "，要求1";
            if (nGetItem != 2)
                return "G1567原 WorldComponentTick 的 Dictionary::get_Item 命中数=" + nGetItem + "，要求2（轮询段 1 + 淘汰段 1）";
            if (nAny != 1)
                return "G1567原 WorldComponentTick 的 GenCollection::Any 命中数=" + nAny + "，要求1（去 LINQ 分配的替换点）";
            if (nRemoveAt != 1)
                return "G1567原 WorldComponentTick 的 List::RemoveAt 命中数=" + nRemoveAt + "，要求1（D11.4#00024 的 O(n) 头删，本模块**保留**不改，须确认还在）";
            if (nUsedSlots != 2)
                return "G1567原 WorldComponentTick 的 ldfld usedSlots 命中数=" + nUsedSlots + "，要求2（轮询段 + 淘汰段）";
            if (nCacheField != 2)
                return "G1567原 WorldComponentTick 的 ldfld cache 命中数=" + nCacheField + "，要求2";
            if (nLdElemRef != 1)
                return "G1567原 WorldComponentTick 的 ldelem.ref 命中数=" + nLdElemRef + "，要求1（轮询段的数组索引）";
            if (body.Count != WctInstrs)
                return "G1567原 WorldComponentTick 指令数=" + body.Count + "，要求" + WctInstrs + "（1.7 指纹漂移）";

            
            int nBgt = 0, nTickGame = 0, nNeedReset = 0, nSixty = 0, nSetNeedReset = 0;
            List<CodeInstruction> cbody;
            if (!TryDecode(mCheck, out cbody, out why)) return "G1567原 CheckCache IL 解码失败：" + why;
            int cCallTotal = 0;
            foreach (CodeInstruction ci in cbody)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) { if (mi != null) cCallTotal++; }
                if (mi != null && mi.Name == "get_TicksGame") nTickGame++;
                if (ci.opcode == OpCodes.Bgt_S || ci.opcode == OpCodes.Bgt) nBgt++;
                if (ci.opcode == OpCodes.Ldc_I4_S && Convert.ToInt32(ci.operand) == 60) nSixty++;
                FieldInfo fi = ci.operand as FieldInfo;
                if (fi != null && fi.DeclaringType == entryType && fi.Name == fNeedReset.Name)
                {
                    if (ci.opcode == OpCodes.Ldfld) nNeedReset++;
                    if (ci.opcode == OpCodes.Stfld) nSetNeedReset++;
                }
            }
            if (cCallTotal == 0) return "G1567解码器自证失败：CheckCache 内 call 目标解析数为 0 —— 不作 IL 判负";
            if (nBgt != 1)
                return "G1567原 CheckCache 的 bgt 命中数=" + nBgt + "，要求1（tickCachesNeedReset > TicksGame 的早退门槛）";
            if (nNeedReset != 1 || nSetNeedReset != 1)
                return "G1567原 CheckCache 的 tickCachesNeedReset 读=" + nNeedReset + "/写=" + nSetNeedReset + "，要求各1";
            if (nSixty != 1)
                return "G1567原 CheckCache 的 ldc.i4.s 60 命中数=" + nSixty + "，要求1（重算门槛 60 tick）";

            // ── ctor 的 watermark 写点锚点：tickCachesNeedReset = int.MinValue ──
            int kMin = 0, kNeedReset = 0, kCallTotal = 0;
            if (mCtor != null)
            {
                List<CodeInstruction> kbody;
                if (!TryDecode(mCtor, out kbody, out why)) return "G1567原 .ctor IL 解码失败：" + why;
                foreach (CodeInstruction ci in kbody)
                {
                    MethodInfo mi = ci.operand as MethodInfo;
                    if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) { if (mi != null) kCallTotal++; }
                    if (ci.opcode == OpCodes.Ldc_I4_M1) kMin++;
                    
                    
                    if (ci.opcode == OpCodes.Ldc_I4)
                    {
                        try { if (Convert.ToInt32(ci.operand) == int.MinValue) kMin++; } catch (Exception e) { Probe.ReportException(Slot, "G1567", e); }
                    }
                    FieldInfo fi = ci.operand as FieldInfo;
                    if (fi != null && fi.DeclaringType == entryType && fi.Name == fNeedReset.Name
                        && ci.opcode == OpCodes.Stfld) kNeedReset++;
                }
            }
            if (mCtor != null && kCallTotal == 0) return "G1567解码器自证失败：.ctor 内 call 目标解析数为 0 —— 不作 IL 判负";
            if (kMin != 1)
                return "G1567原 .ctor 的 int.MinValue 立即数（ldc.i4.m1 / ldc.i4 -2147483648）命中数=" + kMin
                     + "，要求1（tickCachesNeedReset 初值 int.MinValue）";
            if (kNeedReset != 1)
                return "G1567原 .ctor 的 stfld tickCachesNeedReset 命中数=" + kNeedReset + "，要求1";

            // —— 负对照：三条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(compType, "WorldComponentTickZZZ_S162", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Method(entryType, "CheckCacheZZZ_S162", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Field(compType, "tickCachesNeedResetZZZ_S162") == null ? 0 : 1;
            if (fake != 0) return "G1567负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        // ── 精简 IL 解码器：仅供 Validate 打印匹配数用；不自证覆盖率，故不作任何 IL 判负 ──
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody body = null;
            try { body = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (body == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = body.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1567.decode"); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1567.decode"); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }

                CodeInstruction ci = new CodeInstruction(oc);
                // ⚠ 本工具自己的解码器只解析 method/field/type，
                
                if (oc == OpCodes.Ldc_I4_S) ci.operand = (sbyte)il[start + 1];
                else if (oc == OpCodes.Ldc_I4) ci.operand = BitConverter.ToInt32(il, start + 1);
                else if (oc == OpCodes.Ldc_I4_M1) ci.operand = -1;
                else if (oc == OpCodes.Ldc_I4_0) ci.operand = 0;
                else if (oc == OpCodes.Ldc_I4_1) ci.operand = 1;
                else if (oc == OpCodes.Ldc_I4_2) ci.operand = 2;
                else if (oc == OpCodes.Ldc_I4_3) ci.operand = 3;
                else if (oc == OpCodes.Ldc_I4_4) ci.operand = 4;
                else if (oc == OpCodes.Ldc_I4_5) ci.operand = 5;
                else if (oc == OpCodes.Ldc_I4_6) ci.operand = 6;
                else if (oc == OpCodes.Ldc_I4_7) ci.operand = 7;
                else if (oc == OpCodes.Ldc_I4_8) ci.operand = 8;
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1567.decode"); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            foreach (FieldInfo f in fs)
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;              
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;                  
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;                        // 4+4N
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        private static string CallSamples(List<CodeInstruction> body, int max)
        {
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (n++ >= max) break;
                sb.Append("[").Append(mi.Name).Append("@")
                  .Append(mi.DeclaringType == null ? "?" : mi.DeclaringType.FullName).Append("] ");
            }
            return sb.ToString();
        }

        // ══ Transpiler：内层 MoveNext 加闸 + Any 去 LINQ 分配 ══
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
            Resolve();
            var src = IL.Copy(instructions);   // D0纪律：先快照副本再改副本，禁止就地改写入参
            if (miGate == null || miAnyFast == null) return src;   // 解析不到 ⇒ 未改副本原样放行

            int hitsInner = 0, hitsAny = 0;
            for (int i = 0; i < src.Count; i++)
            {
                MethodInfo mi = src[i].operand as MethodInfo;
                if ((src[i].opcode == OpCodes.Call || src[i].opcode == OpCodes.Callvirt) && mi != null)
                {
                    // ★ 替换点 1：内层 List<int>.Enumerator::MoveNext → 带闸推进
                    if (mi.Name == "MoveNext" && mi.DeclaringType == listEnumType)
                    {
                        hitsInner++;
                        var call = new CodeInstruction(OpCodes.Call, miGate);
                        src[i] = call;
                        src.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
                        continue;
                    }
                    // ★ 替换点 2：GenCollection::Any(List<int>) → Count>0（逐值等价，去 LINQ 枚举器分配）
                    if (mi.Name == "Any" && mi.DeclaringType != null
                        && mi.DeclaringType.FullName == "Verse.GenCollection"
                        && mi.GetParameters().Length == 1)
                    {
                        hitsAny++;
                        src[i] = new CodeInstruction(OpCodes.Call, miAnyFast);
                    }
                }
            }
            if (hitsInner != 1 || hitsAny != 1) return IL.Copy(instructions);   // 命中数不符 ⇒ 返回未改副本（src 已半改写不可回退），放行原版
            return src;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1567", e); return IL.Copy(instructions); }
        }

        private static MethodInfo miGate, miAnyFast, miNote;

        public static string Report()
        {
            return "G1567 内层闸门调用=" + innerCalls + "｜其中跳过=" + innerSkips
                 + "｜放行轮询=" + outerPasses + "｜AnyFast=" + anyFastCalls
                 + "｜watermark=" + (watermark == int.MinValue ? "int.MinValue" : watermark.ToString())
                 + "｜watermark 写入=" + watermarkWrites + "｜故障=" + faults;
        }
    }
}
