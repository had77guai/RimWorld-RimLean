// G2523 · 区域列表器的「全物表线性查重」改成「按 def 那一桶查重」
//
// 消除的目标成本（覆盖条目段）：


//
// ── 1.7 真程序集 IL 实际读取（本次实算，仪器自证三门全过）────────────────────

//         15,632,896 B / sha256 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4




//         正对照 7 条 >0；负对照 4 条编造成员全部 =0（无 .ctor 静默回退）。
//         ⚠ 仪器测量盲区（不影响本模块）：`Verse.ListerThings>GetThingsOfType` 读 0，
//           因为它是**泛型方法**（调用点是构造后的泛型实例，索引按开放泛型定义建键）。
//           本模块的锚点**是非泛型方法**，不受影响。
//






//      而 get_AllThings 本体只有 9 B / 5 条指令：

//        ⇒ **AllThings 就是 listsByGroup[2]（Everything 组）**，也就是**这个列表器的全物表**。
//      ⇒ 原版判重 = 对**全物表**做 List.Contains 线性扫（区域列表含植物，n 可达数百上千）。
//

//        Verse.ListerThings::Contains  **只有 2 个调用方**：


//        ⇒ 原始缺陷条目那句「Contains 全库唯一调用方就是这两个函数」在 1.7 上**逐字成立**。



//
//   ③ 等价性证明（本模块唯一要证明的事）：**AllThings.Contains(t) ≡ listsByDef[t.def].Contains(t)**
//      依据（全部 1.7 IL 实际读取）：
//      (a) `Everything` 组（枚举值 **2**，枚举实测 82 个成员 / AllGroups 长度 82 / 取值 0..81）

//          ⇒ **Includes(Everything, def) 恒为 true**（与 def 无关）。





//          ⇒ **无论 use 是几，Everything 组都会被收进去**。




//          ⇒ 凡进了 listsByGroup[2] 的，必先进了 listsByDef[t.def]。



//          ⇒ 桶与 Everything 组**同步**增删；且 t 能进桶必先过了 (d) 的门，
//            所以 TryGetValue 一定命中 ⇒ 不会出现「桶里有、Everything 组里没有」的状态。
//      (f) 桶是**按 def 分桶**的：Add 只会把 t 放进 `listsByDef[t.def]`，
//            而 t.def 之后不变 ⇒ `listsByDef[t.def].Contains(t)` 判的就是「t 在这个列表器里」。
//      ⇒ (a)+(b)+(c) 给出「进了列表器 ⇒ 必在 Everything 组」；(d)+(e)+(f) 给出
//        「Everything 组成员集合 ≡ 各 def 桶的并集」⇒ 两个判定**逐位等价**。
//
//   ④ 成本对比：原版 = O(区域全物表 n)；本模块 = O(该 def 的那一桶 k)，k 通常 ≪ n
//      （一个区域里几百上千件东西分属几十种 def）。
//
//   ⑤ 安全阀（写进合同）：
//      · 锚点骨架命中数 ≠ 1 ⇒ **整个模块不安装**（Validate 返回非 null ⇒ Gate Block）。
//      · 转译器在方法体里匹配不到那 5 条指令的形状 ⇒ **原样放行**（不改 IL）。
//      · 桶里查不到该物件 ⇒ 返回 false（由 (d)(e) 证明这与原版一致，**不是**「查不到就不确定」）。
    //      · 门关（Gate.CanUse=false：停用 / 已 Block / 非主线程 / 关机中）或 listsByDef 取不到 ⇒ 回退原版全表查 self.AllThings.Contains(thing)（修复：原实现此处恒答 false，会把已登记物误判成未登记，RegisterInRegions 据此重复 Add）。
    //      · 补丁体抛异常 ⇒ Gate.Block 后同样回退原版全表查 self.AllThings.Contains(thing)，不再恒答 false（回退方向与 G308/G298 同法）；回退本身抛的异常与原版同形向上抛（见行为差异面②）。
//
// ── 为什么是 transpiler（方案优先序）────────────────────────────────
//   ① postfix 观测：观测不到「能不能不扫全表」；② prefix 改写：得把
//   `List<Thing>.Contains` 的语义重新实现一遍（还得自己取桶、自己判 def）⇒ 抄游戏逻辑；
//   ③ 精确锚点：成本在 `Contains` 这一处调用上，方法体只有 13 B ⇒ 精确可锚。

//
// ── 门分类 ────────────────────────────────────────────────────────────────
//   本模块是**主动改写**（transpiler）。**没有 prefix/postfix** ⇒ 不存在
//   「return false 跳体 + 忘写 __result」那类错用；转译器匹配数 ≠ 1 时**原样放行**。
//
// ── 行为差异面 ─────────────────────────────────────────────────────────────
//   **玩家能看到的：没有。** 判定结果与原版逐位相同（见 ③ 的证明），
//   区域列表器里「这件东西在不在这个区域」的答案不变，只是查得更快。
//   ⚠ 两处理论上的偏离（均为「不可能发生」类，列明以便复核）：
//     ① 若某个 mod 在物件**登记进列表器之后**改写了 `thing.def`（Thing.def 是 public 字段），
//        原版按全物表查仍能查到，本模块按新 def 去查桶就查不到 ⇒ 返回 false。
//        RimWorld 自身不改写已生成物件的 def。
//     ② 若 `self`（列表器本身）为 null：原版会在 `get_AllThings()` 上抛 NullReferenceException，
//        本模块显式抛同样的 NullReferenceException（不改成返回 false）。
//
// ── 与 G2522 的关系（两个模块同时装也不打架）────────────────────────────
//   · G2522 打的是 Verse.ListerThings::Remove（把里面的 `call Includes` 换成缓存版）；
//     本模块的等价性证明 (e) 依赖「Remove 先 TryGetValue(listsByDef, t.def) 再 RemoveSwap(桶)」。
//     ⇒ G2522 只替换了 Remove 里**那一条** `call Includes`（栈形状 (group,def)→bool 不变），
//       Remove 的其余 IL（含桶的增删）**一个字节都没动** ⇒ 证明 (e) 仍然成立。
//   · 本模块打的是 Verse.ListerThings::Contains；G2522 **不打** Contains
//     （G2522 只接管 GroupIncludes/Remove/Accepts 三个调用点）。
//   · 两个模块的靶**零重叠**（实际挂载点解析：Contains 只有 G2523 声明，
//     GroupIncludes/Remove/Accepts 只有 G2522 声明）⇒ 同装无冲突。
//   · 两者都只做「同答案、换查法」，不改任何被判定对象 ⇒ 合起来仍然无行为差异。
// =====================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    [LeanModule("G2523", "区域列表器：全物表线性查重改成按 def 那一桶查重", 1, HostGen.V17)]
    public static class G2523
    {
        public static ModuleState State;
        public const string ContractId = "G2523.D4.3-010.region-lister-contains-bydef-bucket.v1";

        public const string ContractDescription =
        "R2 补列（该条点名的其余成员，逐条点名）：Verse.GenMath::Position | Verse.AnimationWorker_RevenantSpasm::Rotation | Verse.Thing::SpawnSetup | Verse.RegionListersUpdater::GetTouchableRegions。\n" +
        "R1（看路径不看方法名）：成本只发生在「Verse.RegionListersUpdater::RegisterInRegions → callvirt Verse.ListerThings::Contains → 命中则跳过 IL Add」这条路径上；本模块的转译器挂在 Verse.ListerThings::Contains ⇒ 路径必经。\n" +
            "改什么：每件东西生成/消失/挪位置时，游戏要把它登记进（或从）它碰到的**每个区域**的清单。\n" +
            "登记前先问一句「它是不是已经在这一区的清单里了」——这一问原来是拿**整区的全部东西**\n" +
            "一张一张对（一个区域里几百上千件，还混着满地的草），问一次就是一次全表扫。\n" +
            "pawn 每走一格、每件东西每掉一次都要付一遍，区域里东西越多越贵。\n" +
            "本模块把这一问改成「去**同一种东西**的那一小桶里问」——桶里的东西必然就是同一种，\n" +
            "而这一区的全表恰好等于各桶的并集（1.7 IL 实际读取证明，见模块头 ③）。\n" +
            "\n" +
            "　　该条点名的成本公式「触碰 region 数×O(region 物件数)+各 region 的组循环」是两半\n" +
            "　　「O(region 物件数) 全表线性查重」这一半由本模块消掉，另一半「各 region 的组循环」由本片 G2522 消掉，\n" +
            "　　两个模块合起来对该条全覆盖。\n" +
            "　　（另：那一段的成本本体是「82 组遍历 + Includes 巨型 switch」，\n" +
            "　　　与本模块的靶（Contains 全表查重）不是同一段成本，由 G2522 承载；\n" +
            "　　　按「覆盖条目段只写真正证明全覆盖的条目」的原则，本模块不把该条写进本段。）\n" +
            "好处：登记/注销时的查重从「扫全区的表」变成「扫同一种东西的那一桶」；\n" +
            "省多少取决于区域里东西的种类分布，本机没有实测数字。\n" +
            "代价：无。答案是同一个答案，只是找得快。\n" +
            "安全网：锚点在真程序集上逐条核对，对不上或数量不是 1 即整模块不挂载；\n" +
            "转译器认不出那 5 条指令的形状时，一律**原样放行**（不改 IL）。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int ContainsIlBytes = 13;   // ListerThings::Contains 方法体长度
        private const int AnchorHits = 1;         // 锚点窗口命中数
        private const int NegHits = 0;            // 负对照（同形状但 call）命中数

        // ── 解析结果 ─────────────────────────────────────────────────────────
        private static Type listerType;            // Verse.ListerThings
        private static MethodInfo mContains;       // 靶
        private static MethodInfo mBucketContains; // 替换实现
        private static FieldInfo fListsByDef;      // Verse.ListerThings.listsByDef（private）
        private static bool resolved;

        // ★ RimLean 特敏探针：Slot=manifest行号（317）；打点见BucketContains（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 316;
        private static long calls, hits, misses, faults;
        private static int lastTransHits;
        public static int LastAnchorHits, LastNegAnchorHits;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;

            listerType = AccessTools.TypeByName("Verse.ListerThings");
            if (listerType == null) return;
            mContains = AccessTools.Method(listerType, "Contains", new Type[] { typeof(Thing) });
            mBucketContains = AccessTools.Method(typeof(G2523), "BucketContains", new Type[] { typeof(ListerThings), typeof(Thing) });
            fListsByDef = AccessTools.Field(listerType, "listsByDef");
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolve();
            if (mContains == null) return new MethodBase[0];
            return new MethodBase[] { mContains };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mContains == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G2523), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(mContains, transpiler: new HarmonyMethod(tr));
        }

        // ── 锚点骨架 ──────────────────────────────────────────────────────────
        // 整个方法体就是锚点（13 B）：
        
        
        
        private static int CountAnchor(byte[] il, bool negVariant)
        {
            if (il == null) return -1;
            int n = 0;
            for (int p = 0; p + 13 <= il.Length; p++)
            {
                if (il[p] != 0x02) continue;                                              
                if (il[p + 1] != 0x28) continue;                                          // call get_AllThings
                if (il[p + 6] != 0x03) continue;                                          
                if (il[p + 7] != (byte)(negVariant ? 0x28 : 0x6F)) continue;              
                if (il[p + 12] != 0x2A) continue;                                         
                if (!TokenIsMethod(il, p + 2, "Verse.ListerThings", "get_AllThings")) continue;
                if (!TokenIsListOfThingContains(il, p + 8)) continue;
                n++;
            }
            return n;
        }

        private static int TokenOf(byte[] il, int off)
        {
            return il[off] | (il[off + 1] << 8) | (il[off + 2] << 16) | (il[off + 3] << 24);
        }

        private static bool TokenIsMethod(byte[] il, int off, string declaringType, string methodName)
        {
            try
            {
                MethodInfo mi = mContains.Module.ResolveMethod(TokenOf(il, off)) as MethodInfo;
                if (mi == null) return false;
                return mi.Name == methodName && mi.DeclaringType != null
                       && mi.DeclaringType.FullName == declaringType;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2523", e); return false; }
        }

        // List<Thing>::Contains(Thing) —— 跨程序集成员，**不能用 MetadataToken 相等**计数，
        // 只能按「方法名 + 唯一参数类型 + 泛型定义」三重核对。
        private static bool TokenIsListOfThingContains(byte[] il, int off)
        {
            try
            {
                MethodInfo mi = mContains.Module.ResolveMethod(TokenOf(il, off)) as MethodInfo;
                if (mi == null) return false;
                if (mi.Name != "Contains") return false;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(Thing)) return false;
                Type dt = mi.DeclaringType;
                if (dt == null || !dt.IsGenericType) return false;
                return dt.GetGenericTypeDefinition() == typeof(List<>);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2523", e); return false; }
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2523", e); return null; }
        }

        // ── Validate：锚点断言（含负对照）────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2523要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2523仅在宿主代际 1.7 上验证过";

            Resolve();
            if (listerType == null) return "G2523 Verse.ListerThings 类型解析失败";
            if (mContains == null) return "G2523 Verse.ListerThings.Contains(Thing) 解析失败";
            if (mBucketContains == null) return "G2523 替换实现 BucketContains 反射取不到（模块自身形状变了）";
            if (fListsByDef == null) return "G2523 Verse.ListerThings.listsByDef 字段解析失败（等价性判据依赖它）";

            // 负对照：编造一个不存在的成员名必须解析不到（不用「同名不同参」当负对照）。
            MethodInfo fab = AccessTools.Method(listerType, "FabricatedContainsS259_2", new Type[] { typeof(Thing) });
            if (fab != null) return "G2523 负对照失效：编造名 FabricatedContainsS259_2 竟解析到了（判据空转）";
            MethodInfo pos = AccessTools.Method(listerType, "Contains", new Type[] { typeof(Thing) });
            if (pos == null) return "G2523 正对照失效：真名 Contains(Thing) 解析不到";

            byte[] il = IlBytes(mContains);
            if (il == null) return "G2523 取不到 Contains 的 IL";
            if (il.Length != ContainsIlBytes)
                return "G2523 Contains 方法体长度=" + il.Length + "，要求" + ContainsIlBytes;

            int a = CountAnchor(il, false);
            LastAnchorHits = a;
            if (a != AnchorHits) return "G2523 锚点骨架命中数=" + a + "，要求" + AnchorHits;
            int n = CountAnchor(il, true);
            LastNegAnchorHits = n;
            if (n != NegHits) return "G2523 负对照骨架命中数=" + n + "，要求" + NegHits + "（判据空转自检）";
            return null;
        }

        // ── Transpiler：把「取全表 + 全表 Contains」换成「按 def 那一桶 Contains」；先 IL.Copy 快照再改副本，命中数不符 / 异常时返回新鲜未改副本（Core.cs 的 IL.Copy 同款，入参永不就地改写）──
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);     // 快照在先：入参永不就地改写
            try
            {
                Resolve();
                lastTransHits = 0;
                if (mBucketContains == null) return body;          // 替换实现取不到 ⇒ 原样放行（未改副本）

                int hits = 0;
                for (int i = 0; i + 4 < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Ldarg_0) continue;
                    if (body[i + 1].opcode != OpCodes.Call) continue;
                    MethodInfo g = body[i + 1].operand as MethodInfo;
                    if (g == null || g.Name != "get_AllThings" || g.DeclaringType == null
                        || g.DeclaringType.FullName != "Verse.ListerThings") continue;
                    if (body[i + 2].opcode != OpCodes.Ldarg_1) continue;
                    if (body[i + 3].opcode != OpCodes.Callvirt) continue;
                    MethodInfo c = body[i + 3].operand as MethodInfo;
                    if (c == null || c.Name != "Contains" || !IsListOfThingContains(c)) continue;
                    if (body[i + 4].opcode != OpCodes.Ret) continue;

                    
                    
                    
                    var repl = new List<CodeInstruction>(4);
                    repl.Add(new CodeInstruction(OpCodes.Ldarg_0));       
                    repl.Add(new CodeInstruction(OpCodes.Ldarg_1));       
                    repl.Add(new CodeInstruction(OpCodes.Call, mBucketContains)); 
                    repl.Add(new CodeInstruction(OpCodes.Ret));           
                    IL.MoveMeta(body[i], repl[0]);
                    IL.MoveMeta(body[i + 1], repl[0]);
                    IL.MoveMeta(body[i + 2], repl[1]);
                    IL.MoveMeta(body[i + 3], repl[2]);
                    IL.MoveMeta(body[i + 4], repl[3]);
                    body.RemoveRange(i, 5);
                    body.InsertRange(i, repl);
                    hits++;
                    break;
                }
                if (hits != 1) return IL.Copy(instructions);       // 命中数 ≠ 1 ⇒ 返回新鲜未改副本，绝不产出半改写流
                lastTransHits = hits;
                return body;
            }
            catch (Exception ex)
            {
                try { if (State != null) Gate.Block(State, "G2523.转译改写/" + Gate.Desc(ex)); } catch { }
                return IL.Copy(instructions);                       // 失败 ⇒ 新鲜未改副本，绝不产出半改写流
            }
        }

        private static bool IsListOfThingContains(MethodInfo mi)
        {
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Thing)) return false;
            Type dt = mi.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            return dt.GetGenericTypeDefinition() == typeof(List<>);
        }

        // ── 运行期：按 def 桶查重 ───────────────────────────────────────────
        public static bool BucketContains(ListerThings self, Thing thing)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (self == null) throw new NullReferenceException();   // 与原版在 get_AllThings() 上的行为一致
                if (thing == null) { if (meter) ModuleProbe.Miss(Slot); return false; }                          // List<Thing>.Contains(null) == false
                
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return self.AllThings.Contains(thing); }

                ThingDef def = thing.def;
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return false; }                            // 见模块头行为差异面①

                object dictObj = fListsByDef.GetValue(self);
                Dictionary<ThingDef, List<Thing>> dict = dictObj as Dictionary<ThingDef, List<Thing>>;
                // 同上修复：listsByDef 取不到（字段未初始化/已置空）时回退原版全表查，而非恒答 false。
                if (dict == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return self.AllThings.Contains(thing); }

                List<Thing> bucket;
                if (!dict.TryGetValue(def, out bucket) || bucket == null)
                {
                    // 桶里没有 ⇒ 这件东西没被登记进这个列表器 ⇒ 原版全表查也查不到（模块头 ③(d)(e)）
                    misses++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return false;
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return bucket.Contains(thing);
            }
            catch (Exception ex)
            {
                faults++;
                try { Gate.Block(State, "G2523.按桶查重/" + Gate.Desc(ex)); } catch { }
                // 同上修复：异常路径回退原版全表查 self.AllThings.Contains(thing)（与 G308/G298 同法），不再恒答 false；回退本身抛异常时与原版同形向上抛（见模块头行为差异面②），不静默改回 false。
                return self.AllThings.Contains(thing);
            }
        }

        public static void Clear()
        {
            calls = hits = misses = faults = 0;
            lastTransHits = 0;
            LastAnchorHits = LastNegAnchorHits = 0;
        }

        public static string Report()
        {
            return "G2523 调用=" + calls + "｜桶命中=" + hits + "｜桶未命中(=未登记)=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2523 调用=" + calls + "｜桶命中=" + hits + "｜桶未命中(=未登记)=" + misses
                   + "｜故障=" + faults + "｜转译命中=" + lastTransHits
                   + "｜锚点骨架命中=" + LastAnchorHits + "｜负对照骨架命中=" + LastNegAnchorHits;
        }
    }
}
