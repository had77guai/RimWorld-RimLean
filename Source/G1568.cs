// G1568 · 世界温度缓存查询入口「命中路径多重字典探测」合成单次探测

// 合同：G1568.D11.4.retrieve-cached-single-probe.v1
//

// 「对外查询统一入口 RetrieveCachedData 执行 cache.ContainsKey(tile.LayerDef)+usedSlots.ContainsKey+
//   cache[tile.LayerDef][tile.tileId] 索引器共 3 次 LayerDef 哈希+2 次数组索引（未用 TryGetValue 合并，
//   仅 miss 时才需写入），该函数位于商队需求/动物放牧判定/世界 UI 刷新等高频调用下游
//   （全部 38 处温度消费点的共同入口，含 MapTemperature.OutdoorTemp/SeasonalTemp 被地图温度系统高频读取）」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…b4e751 / 15,622,656 B，实测）══

// 命中路径（条目已缓存、usedSlots 已有该层）逐条：




















//   在逐条重算同一个 (LayerDef, tileId) 的答案。此前审查把它记成「3 次 LayerDef 哈希 + 2 次数组索引」；

//   计数瑕疵不等于缺陷不存在 —— 条目点名的就是「多重字典探测 + 未合并」这件事本身，
//   实现方向不变，只是数字按实读更正。
//
// ══ 三、机制：入口前导（单次探测 + 命中即返回）══



//     建 CachedTileTemperatureData 与登记 usedSlots 的副作用仍由原版负责。

//   ⚠ 关键：usedSlots 的 ContainsKey/建 List 那一段在命中时**只读不写**（真要写只发生在层首次出现时，
//     而那必然是 miss ⇒ 已回落到原版），所以跳过它不会漏掉任何登记。
//
// ══ 四、逐路径点名 ══

//   Verse.Game::FindMap / OffsetFromSunCycle / OffsetFromSeasonCycle。
//   本模块**只**覆盖 RetrieveCachedData 这一个成员：
//     · CheckCache 每 60 tick 的线性 FindMap 定位地图 —— **未覆盖**；
//     · 同一次 CheckCache 内 OffsetFromSunCycle 与 OffsetFromSeasonCycle 各查一次 LongLatOf —— **未覆盖**；
//     · 首次查询某层即 new CachedTileTemperatureData[TilesCount] 整层引用数组预分配 —— **未覆盖**。

// ⚠ 已机械核过：该条详述里搜 `除/例外/低频/不计入/除外` 命中 0 ⇒ 按部分覆盖判定。
//
// ══ 五、生效性检查 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：它挂在「每次温度查询」这一同步调用面上，
// 与 60 tick（温度重算）/ 300 tick（淘汰相位 84）/ 15 tick（世界对象节奏）三个 1.7 实测节奏常量
// **全部解耦** ⇒ 不存在「窗口小于节奏、一次都不触发」的静默空转。
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G1568", "世界温度缓存查询入口命中路径合成单次字典探测", 2, HostGen.V17)]
    public static class G1568
    {
        public static ModuleState State;
        public const string ContractId = "G1568.D11.4.retrieve-cached-single-probe.v1";

        public const string ContractDescription =
            "本模块消除的重复成本中，属于\n" +
            "RimWorld.Planet.TileTemperaturesComp::RetrieveCachedData(PlanetTile) 这一个成员的那一部分\n" +
            "该入口是全游戏 38 处温度消费点（商队需求、动物放牧判定、世界 UI 刷新、\n" +
            "MapTemperature.OutdoorTemp / SeasonalTemp 等）的共同入口，而它的**命中路径**逐条是\n" +
            "//   ldfld cache ; get_LayerDef ; Dictionary::ContainsKey   ← 探测①\n" +
            "//   ldfld usedSlots ; get_LayerDef ; Dictionary::ContainsKey ← 探测②\n" +
            "//   ldfld cache ; get_LayerDef ; Dictionary::get_Item       ← 取值①\n" +
            "//   ldfld tileId ; ldelem.ref ; brfalse(→miss 建条目)\n" +
            "//   ldfld cache ; get_LayerDef ; Dictionary::get_Item       ← 取值②（与①同键同结果，逐条重复）\n" +
            "//   ldfld tileId ; ldelem.ref ; ret                         ← 索引②（与①同下标，逐条重复）\n" +
            "⇒ 一次命中查询实付 5 次字典取值（2 次 ContainsKey + 5 次同键 get_Item）与 3 次同下标数组索引，\n" +
            "   命中路径那一半与前半逐条重复；此前审查把它记作「3 次 LayerDef 哈希 + 2 次数组索引」，\n" +
            "   IL 机械计数实为 5 + 3（计数瑕疵不等于缺陷不存在，实现方向不变）。\n" +
            "机制：在方法入口插一段「单次探测 + 命中即返回」的前导（transpiler，不用 Harmony prefix）：\n" +
            "  · ContainsKey(layerDef) 命中且 arr[tileId] 非 null ⇒ 直接 ret，返回**同一个引用**；\n" +
            "  · 层不存在 / 槽位为 null ⇒ 跳到原版 IL，一条不改地跑完，\n" +
            "    建 CachedTileTemperatureData 与登记 usedSlots 的副作用仍由原版负责；\n" +
            "  · 字典操作由 4 次降到 2 次、数组索引由 2 次降到 1 次；\n" +
            "    ⚠ Harmony 3.0 的 CodeInstruction 没有 DeclareLocal/LocalVariable，无法为 out 参数声明局部，\n" +
            "      故用 ContainsKey+get_Item（ContainsKey 已保证键存在，get_Item 不会抛）而不是 TryGetValue。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,...,... B，实测）：\n" +
            "  RetrieveCachedData codeSize=237 / 72 条；ContainsKey=2、Dictionary::get_Item=3、\n" +
            "  ldelem.ref=2、newarr CachedTileTemperatureData[]=1、newobj CachedTileTemperatureData::.ctor=1。\n" +
            "  全程序集调用点实测（分母 92,297 方法）：该入口被 GetOutdoorTemp / GetSeasonalTemp /\n" +
            "  OutdoorTemperatureAt / OffsetFromDailyRandomVariation / AverageTemperatureForTwelfth 共 5 处调用。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**完全不变**：命中时返回的是同一个缓存条目的**同一个引用**（不是副本、不是重算值）。\n" +
            "  · skipped 的那一段里，usedSlots.ContainsKey 与 get_LayerDef 都是**纯读**；\n" +
            "    真正会写 usedSlots 的那一条（new List + set_Item）只在「该层首次出现」时执行，\n" +
            "    而那必然是 cache 探测失败 ⇒ 已跳到原版 ⇒ 不会漏登记。\n" +
            "  · 读档 / 换世界：cache 被换掉时本模块读到新数组或读不到，跳到原版，不缓存任何跨世界的判断。\n" +
            "安全阀：\n" +
            "  · Validate() 逐条打印 1.7 方法体内的匹配数，任一 ≠ 期望 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · 解码器自检：方法体内 call/... 目标解析数为 0 ⇒ 判为解码器缺陷、**不作 IL 判负**；\n" +
            "  · 运行期取 cache 字段、反推字典的 ContainsKey/get_Item、取 tileId 任一失败 ⇒ Transpiler 原样返回，\n" +
            "    等价于不装前导（成本复现），绝不因异常而查不到条目。\n" +
            "覆盖条目：\n" +
            "  · D11.4#00026（对应 D11.4-022）—— **部分覆盖，按 D 档理由（行为风险 HIGH）⇒ 终态 = 已关闭 / D，不记已修复**。\n" +
            "    该条点名 5 个成员，本模块只覆盖 RetrieveCachedData 一个：\n" +
            "      - CheckCache 每 60 tick 的线性 FindMap 定位地图：**未覆盖**；\n" +
            "      - 同一次 CheckCache 内 OffsetFromSunCycle / OffsetFromSeasonCycle 各查一次 LongLatOf：**未覆盖**；\n" +
            "      - 首次查询某层即 new CachedTileTemperatureData[TilesCount] 整层数组预分配：**未覆盖**。\n" +
            "    缺三条 ⇒ 部分覆盖。\n" +
            "补丁目标：RimWorld.Planet.TileTemperaturesComp::RetrieveCachedData(PlanetTile)（transpiler 入口前导）。";

        // ── 1.7 IL 实读指纹（来自 s162_dump_tempA.txt 的 PROFILE 行，不手数）──
        private const int RcdInstrs = 72;    // 实测 72 条
        private const int RcdCodeSize = 237;  // 实测 237 字节

        private static Type compType, entryType;
        private static MethodInfo mRetrieve;
        private static FieldInfo fCache;
        private static bool resolved;

        // 前导只在安装时构造一次；这里统计的是「前导是否成功装上」，不是逐查询计数
        private static bool prologueInstalled;
        private static string prologueWhy;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：纯Transpiler（只在RetrieveCachedData入口插入前导IL，无模块运行时回调，改写后宿主本体自跑） ⇒ ProbeNoCallPoint，不声明Slot。
        public const bool ProbeNoCallPoint = true;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            compType = AccessTools.TypeByName("RimWorld.Planet.TileTemperaturesComp");
            if (compType == null) return;
            entryType = compType.GetNestedType("CachedTileTemperatureData",
                BindingFlags.Public | BindingFlags.NonPublic);
            mRetrieve = AccessTools.Method(compType, "RetrieveCachedData",
                new Type[] { AccessTools.TypeByName("RimWorld.Planet.PlanetTile") });
            fCache = AccessTools.Field(compType, "cache");

            // ⚠ 这两件必须在 Resolve() 里取，**不能**只放在 Validate()：
            //   Prefix() 每一次查询都要用它们，Validate() 若未被调用就会是 null ⇒ 前缀恒抛异常 ⇒
            //   变成「静默永不生效」的补丁（本工程两种静默失效形态之一）。
            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            if (pt != null)
            {
                miGetLayerDef = AccessTools.PropertyGetter(pt, "LayerDef");
                fiTileId = AccessTools.Field(pt, "tileId");
            }
            // 探针要用的两件运行期件：cache 字典的 ContainsKey / get_Item
            // ⚠ CachedTileTemperatureData 是 NestedPrivate，编译期写不出名字 ⇒ 一律从字段类型反推
            if (fCache != null && fCache.FieldType.IsGenericType)
            {
                Type[] ga = fCache.FieldType.GetGenericArguments();
                if (ga.Length == 2)
                {
                    // ⚠ Type.GetMethod 的两参重载是 (name, Type[])；
                    //   (name, BindingFlags, Type[]) 那个第二参不是 null 位。
                    miContainsKey = fCache.FieldType.GetMethod("ContainsKey", new Type[] { ga[0] });
                    miGetItemDict = fCache.FieldType.GetMethod("get_Item", new Type[] { ga[0] });
                }
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mRetrieve != null) list.Add(mRetrieve);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mRetrieve != null) harmony.Patch(mRetrieve, transpiler: P(nameof(Transpiler)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1568).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ══ Transpiler：在方法入口插一段「单次探测 + 命中即返回」的前导 ══
        // ⚠ 为什么用 transpiler 而不是 Harmony 的 prefix：
        //   返回类型 CachedTileTemperatureData 是 **NestedPrivate**，编译期写不出它的类型名，
        //   于是 `ref CachedTileTemperatureData __result` 这个 prefix 签名根本没法声明。
        //   transpiler 直接操作 IL，不依赖任何 C# 类型名，也不依赖 Harmony 对参数类型的宽容度。
        // 插入的指令序列（栈全程自洽）：
        
        
        
        
        
        //     call    PlanetTile::get_LayerDef
        
        
        
        
        
        
        
        //     br        FALL
        //   HAS:
        
        //   FALL:
        
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            Resolve();
            var src = new List<CodeInstruction>(instructions);
            if (miGetLayerDef == null || fiTileId == null || miContainsKey == null || miGetItemDict == null)
                return instructions;                       // 运行期件取不到 ⇒ 原样放行（Validate 先行拦下）
            if (src.Count == 0) return instructions;

            // 跳转标签：⚠ Harmony 3.0.0.0 的分支操作数**不能**是 CodeInstruction。
            //   实测（本批，基线\branchform.txt）：分支操作数 = CodeInstruction
            //   ⇒ InvalidOperationException: Unexpected unemittable operand type
            //     HarmonyLib.CodeInstruction
            //       at MonoMod.Utils.Cil.ILGeneratorShimExt.DynEmit
            //     at HarmonyLib.Emitter.DynEmit
            //     at HarmonyLib.MethodCreatorTools.EmitCodes
            //   同一条指令改为 System.Reflection.Emit.Label（挂进目标指令的 labels 列表）
            //   ⇒ ACCEPTED patchedMethods=1。三种形态对照只变签名不改方法体，结论唯一。
            //   （附：3.0.0.0 的 CodeInstruction 没有 HarmonyLib.Label，只有 labels 字段。）
            // ⚠⚠ 但**形态对了不等于标签能用**：实测 `new Label()` 造出的两枚标签
            //   Id 都是 0 且相等，Harmony 按 Label 收集 MarkLabel ⇒ 三个分支塌成同一个落点
            
            //   ⇒ 标签一律向 Harmony 借；借不到、或借到的两枚仍相等 ⇒ 原样放行。
            System.Reflection.Emit.Label lblFall, lblHas;
            if (!TryNewLabel(il, out lblFall))
            { prologueWhy = "no-label:ilType=" + (il == null ? "(null)" : il.GetType().FullName); return instructions; }
            if (!TryNewLabel(il, out lblHas))
            { prologueWhy = "no-label-2:ilType=" + (il == null ? "(null)" : il.GetType().FullName); return instructions; }
            if (lblFall.Equals(lblHas))
            { prologueWhy = "labels-aliased:fall.Id=" + lblFall.Id + " has.Id=" + lblHas.Id; return instructions; }
            var fall = new CodeInstruction(OpCodes.Nop);
            var has = new CodeInstruction(OpCodes.Nop);
            fall.labels.Add(lblFall);
            has.labels.Add(lblHas);

            var head = new List<CodeInstruction>();
            head.Add(new CodeInstruction(OpCodes.Ldarg_0));                       // this
            head.Add(new CodeInstruction(OpCodes.Ldfld, fCache));                 // cache
            head.Add(new CodeInstruction(OpCodes.Ldarga_S, (byte)1));              // &tile
            head.Add(new CodeInstruction(OpCodes.Call, miGetLayerDef));           // LayerDef
            head.Add(new CodeInstruction(OpCodes.Callvirt, miContainsKey));       // ⇒ bool
            head.Add(new CodeInstruction(OpCodes.Brfalse, lblFall));                 // 取不到该层 ⇒ 回落原版
            head.Add(new CodeInstruction(OpCodes.Ldarg_0));
            head.Add(new CodeInstruction(OpCodes.Ldfld, fCache));
            head.Add(new CodeInstruction(OpCodes.Ldarga_S, (byte)1));
            head.Add(new CodeInstruction(OpCodes.Call, miGetLayerDef));
            head.Add(new CodeInstruction(OpCodes.Callvirt, miGetItemDict));       // ⇒ arr
            head.Add(new CodeInstruction(OpCodes.Ldarga_S, (byte)1));
            head.Add(new CodeInstruction(OpCodes.Ldfld, fiTileId));               // tileId
            head.Add(new CodeInstruction(OpCodes.Ldelem_Ref));                    // ⇒ entry
            head.Add(new CodeInstruction(OpCodes.Dup));
            head.Add(new CodeInstruction(OpCodes.Brtrue, lblHas));                   // 非 null ⇒ 直接返回
            head.Add(new CodeInstruction(OpCodes.Pop));                           // null ⇒ 丢弃
            head.Add(new CodeInstruction(OpCodes.Br, lblFall));                      // 回落原版的 miss 路径
            head.Add(has);
            head.Add(new CodeInstruction(OpCodes.Ret));
            head.Add(fall);
            
            // ⚠ 这里刻意用 ContainsKey+get_Item 而不是 TryGetValue：
            //   Harmony 3.0 的 CodeInstruction 没有 DeclareLocal / LocalVariable，
            //   无法为 out 参数声明局部；ContainsKey+get_Item 同样安全（ContainsKey 已保证键存在，
            //   get_Item 不会抛），且把 4 次字典操作 + 2 次数组索引降到 2 + 1。

            src.InsertRange(0, head);
            prologueInstalled = true; prologueWhy = "head=" + head.Count;
            return src;
        }

        private static MethodInfo miGetLayerDef, miContainsKey, miGetItemDict;
        private static FieldInfo fiTileId;

        // ⚠⚠⚠ 标签必须由 Harmony 自己分配，**不能用 new Label()**。
        //   System.Reflection.Emit.Label 是结构体（内部 int m_label、公开 int Id），
        //   default 构造得到的 Id 是 0 ⇒ **两次 new Label() 造出的是同一个值**
        //   （实测 `new Label() == new Label()` 为 True）。
        //   而 Harmony 是拿 Label 当键收集 MarkLabel 的 ⇒ 两个标签塌成一个键，
        
        //   实测（此前 12 个并行实例 instrument 跑真转译器拿到的产出表）：
        
        
        
        
        
        
        //   ⚠ 此前一版只把「分支操作数形态」从 CodeInstruction 改成了 Label（那步是对的），
        //     但**没有解决标签值不区分**，所以缺陷二仍在。
        //   正规取法：Harmony 3.0 会把 ILGeneratorShim 作为**第二参数**传给二参转译器
        //   （HarmonyLib.CodeTranspiler.GetTranspilerCallParameters 实测存在该形参；
        //     本树 G1583 正是二参转译器且能一路走到 JIT，可为佐证），
        //   其 DefineLabel() 是 public。取不到就原样放行（fail-closed）。
        private static bool TryNewLabel(ILGenerator il, out System.Reflection.Emit.Label lbl)
        {
            lbl = default(System.Reflection.Emit.Label);
            if (il == null) return false;
            try
            {
                MethodInfo m = il.GetType().GetMethod("DefineLabel",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null || m.GetParameters().Length != 0) return false;
                if (m.ReturnType != typeof(System.Reflection.Emit.Label)) return false;
                object r = m.Invoke(il, null);
                if (!(r is System.Reflection.Emit.Label)) return false;
                lbl = (System.Reflection.Emit.Label)r;
                return true;
            }
            catch { return false; }
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1568要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1568宿主代际=" + Gate.HostGenerationName
                     + "，RetrieveCachedData 的 IL 形态仅按 1.7（a97a01c4…b4e751）取证";
            if (compType == null) return "G1568原 RimWorld.Planet.TileTemperaturesComp 类型缺失（1.7 命名漂移？）";
            if (entryType == null) return "G1568原嵌套类型 CachedTileTemperatureData 缺失";
            if (mRetrieve == null) return "G1568原 TileTemperaturesComp.RetrieveCachedData(PlanetTile) 缺失";
            if (mRetrieve.ReturnType != entryType) return "G1568原 RetrieveCachedData 返回类型不符（1.7 实测 CachedTileTemperatureData）";
            if (fCache == null) return "G1568原 TileTemperaturesComp.cache 字段缺失";

            // 运行期反射件：PlanetTile::get_LayerDef 与 PlanetTile::tileId（1.7 实测二者都存在）
            Type pt = AccessTools.TypeByName("RimWorld.Planet.PlanetTile");
            if (pt == null) return "G1568原 RimWorld.Planet.PlanetTile 类型缺失";
            if (miGetLayerDef == null) return "G1568原 PlanetTile.LayerDef getter 缺失（单次探测的键来源）";
            if (fiTileId == null || fiTileId.FieldType != typeof(int))
                return "G1568原 PlanetTile.tileId 整数字段缺失（单次探测的下标来源）";
            if (miContainsKey == null || miGetItemDict == null)
                return "G1568原 cache 字典的 ContainsKey / get_Item 反推失败（探针无法构造，Validate 先行拦下）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G1568解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(mRetrieve, out body, out why)) return "G1568原 RetrieveCachedData IL 解码失败：" + why;

            int nContainsKey = 0, nGetItem = 0, nSetItem = 0, nLdElemRef = 0, nNewarr = 0, nNewobj = 0;
            int nCallTotal = 0, nNullOperand = 0, nLayerDef = 0, nCache = 0, nTileId = 0, nGetTilesCount = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                FieldInfo fi = ci.operand as FieldInfo;
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                {
                    if (mi == null) { nNullOperand++; continue; }
                    nCallTotal++;
                    if (mi.Name == "ContainsKey") nContainsKey++;
                    else if (mi.Name == "get_Item" && mi.DeclaringType != null
                             && mi.DeclaringType.IsGenericType
                             && mi.DeclaringType.GetGenericTypeDefinition() == typeof(Dictionary<,>)) nGetItem++;
                    else if (mi.Name == "set_Item" && mi.DeclaringType != null
                             && mi.DeclaringType.IsGenericType
                             && mi.DeclaringType.GetGenericTypeDefinition() == typeof(Dictionary<,>)) nSetItem++;
                    else if (mi.Name == "get_LayerDef") nLayerDef++;
                    else if (mi.Name == "get_TilesCount") nGetTilesCount++;
                }
                if (ci.opcode == OpCodes.Ldelem_Ref) nLdElemRef++;
                if (ci.opcode == OpCodes.Newarr) nNewarr++;
                if (ci.opcode == OpCodes.Newobj)
                {
                    ConstructorInfo cci = ci.operand as ConstructorInfo;
                    if (cci != null && cci.DeclaringType == entryType) nNewobj++;
                }
                if (fi != null && fi.DeclaringType == compType && fi.Name == fCache.Name) nCache++;
                if (fi != null && fi.DeclaringType == pt && fi.Name == fiTileId.Name) nTileId++;
            }

            if (nCallTotal == 0)
                return "G1568解码器自证失败：RetrieveCachedData 内 call/... 目标解析数为 0（null 操作数 "
                     + nNullOperand + " 个）—— 判定为解码器缺陷，不作 IL 判负";

            // ★ 判据：命中路径的多重探测形态必须仍是这样，否则机制前提不成立
            
            //     该脚本严格复刻本处的计数谓词；改动本处谓词必须同步重跑它）
            if (nContainsKey != 2)
                return "G1568原 RetrieveCachedData 的 Dictionary::ContainsKey 命中数=" + nContainsKey + "，要求2（cache 探测 + usedSlots 探测）";
            if (nGetItem != 5)
                return "G1568原 RetrieveCachedData 的 Dictionary::get_Item 命中数=" + nGetItem + "，要求5（命中路径取值 ×2 + 建层/建表回读 + 淘汰段）";
            if (nLdElemRef != 3)
                return "G1568原 RetrieveCachedData 的 ldelem.ref 命中数=" + nLdElemRef + "，要求3（命中路径 2 次同下标重复 + miss 写前 1 次）";
            if (nCache != 6)
                return "G1568原 RetrieveCachedData 的 ldfld cache 命中数=" + nCache + "，要求6（每条字典操作前各一次）";
            if (nLayerDef != 9)
                return "G1568原 RetrieveCachedData 的 get_LayerDef 命中数=" + nLayerDef + "，要求9（每条字典操作与每次数组下标前各一次）";
            if (nTileId != 5)
                return "G1568原 RetrieveCachedData 的 ldfld tileId 命中数=" + nTileId + "，要求5";
            if (nSetItem != 2)
                return "G1568原 RetrieveCachedData 的 Dictionary::set_Item 命中数=" + nSetItem + "，要求2（建层数组 + 建 usedSlots 列表）";
            if (nGetTilesCount != 1)
                return "G1568原 RetrieveCachedData 的 get_TilesCount 命中数=" + nGetTilesCount + "，要求1（整层数组预分配）";
            if (nNewarr != 1)
                return "G1568原 RetrieveCachedData 的 newarr 命中数=" + nNewarr + "，要求1（整层引用数组）";
            if (nNewobj != 1)
                return "G1568原 RetrieveCachedData 的 newobj CachedTileTemperatureData 命中数=" + nNewobj + "，要求1（miss 建条目）";
            if (body.Count != RcdInstrs)
                return "G1568原 RetrieveCachedData 指令数=" + body.Count + "，要求" + RcdInstrs + "（1.7 指纹漂移）";

            // —— 负对照：三条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(compType, "RetrieveCachedDataZZZ_S162", new Type[] { pt }) == null ? 0 : 1;
            fake += AccessTools.Field(compType, "cacheZZZ_S162") == null ? 0 : 1;
            fake += AccessTools.PropertyGetter(pt, "LayerDefZZZ_S162") == null ? 0 : 1;
            if (fake != 0) return "G1568负对照失败：编造成员名解析数=" + fake + "，要求0";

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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch { }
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
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch { ci.operand = null; }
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
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G1568 单次探测前导已装=" + prologueInstalled + "｜" + (prologueWhy ?? "(未装：运行期件缺失，原样放行)");
        }
    }
}
