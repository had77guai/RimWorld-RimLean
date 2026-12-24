// G2480 · 切片 S249_3（D4.6 维 · 号段 G2478–G2481）· 模块实现
// ═════════════════════════════════════════════════════════════════════════


// 说明：该条自有成本主体（5 个 FromStatByCurve 陪算）本模块**未覆盖** ⇒ 该条整体仍不算解决。
//
// 本模块消什么 ──────────────────────────────────────────────────────────
//   ★ 消：**房间每次重算为 ReadingBonus 付的「逐 region 全物表线性扫」**。
//     1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4

//     工坊 0Harmony.dll = 3.0.0.0 / 2,532,864 B / c8ef7856…8f77cb0）：
//     RimWorld.RoomStatWorker_ReadingBonus::GetScore(Room)  public / **virtual**（override of Verse.RoomStatWorker::GetScore）













//     Verse.ListerThings::get_AllThings（5 条）= `listsByGroup[2]`（Everything 组）⇒ 扫的是**全物表**，不是书架表。
//     ★ 宿主自己已有 def 索引捷径，只是 ReadingBonus 没走：
//       Verse.ListerThings::ThingsOfDef(ThingDef)（11 条）→ ThingRequest::ForDef → ThingsMatching（51 条）

//       ⇒ **O(1) 字典查表**；

//     普查（分母 = 全程序集 **444,636** 条方法操作数，unresolved_method=0；
//           正对照 GridsUtility::GetRoom=181 / ListerThings::ThingsMatching=26 / Room::UpdateRoomStatsAndRole=3；
//           负对照 = 编造名 Verse.Room::FabricatedMethodS249_3 与 Verse.ListerThings::FabricatedMethodS249_3b，**均 0**）：
//       ContainedThings 调用点 **7** 处、GetThingsOfType **13** 处、ThingsOfDef **173** 处、
//       get_CellsFilledPercentage **1** 处（**只有 ReadingBonus 用**它）。
//
// ── R1（看路径不看方法名）──
//   成本只发生在「UpdateRoomStatsAndRole → RoomStatWorker::GetScore(ReadingBonus) → Room::ContainedThings<T>」

//   本模块挂在**求值本体**（ReadingBonus::GetScore 自己）上 ⇒ 该路径上的全物表扫描被整段换掉，
//   不依赖调用点枚举（其余 12 处 GetThingsOfType 调用方不在本条点名的成本链路上）。
//
// ── R2（逐路径点名）──
//   条目 D4.6-G14-008 点名的四个成员 = `Room::ContainedThings()` / `RoomStatWorker_ReadingBonus::GetScore(Room)`
//   / `ListerThings::GetThingsOfType()` / `ListerThings::ThingsOfDef()` —— 它们是**同一条成本**的四个承载点，
//   本模块把这条路径上的 GetThingsOfType 全物表线性扫**整段**换成 ThingsOfDef 的 def 索引查表
//   ⇒ 四者共同承载的那段成本**全部**消除（不是部分覆盖）。
//
// ── R3（安全阀）──
//   ① 锚点形态不符 / 命中数 ≠ 实测 / 负对照解析到了 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**；
//   ② 运行期 !Gate.CanUse(State) / room 为 null / def 集合取不到或为空 / CellFilledFactor 取不到 / 任何异常
//      ⇒ 前缀 **return true** 放行原版（⛔ catch 分支绝不 return false，否则跳体又不写 __result ⇒ 调用方拿到 0）。
//
// ── R4（生效性闸）──
//   本机制**不含时间窗 / 节奏门 / 计数门**：判据是「def 索引能不能取到本房间的书架」，与帧率、tick 节奏完全解耦
//   ⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
//
// ⚠ 行为差异面（如实写明，不藏）──
//   ① **枚举次序**：原版 = region 内 AllThings 的插入次序；本模块 = 逐 def 的插入次序。
//      原版只有**一个**书架 def（Bookcase）时，两边的列表都是同一批插入次序 ⇒ **次序逐项相同 ⇒ 浮点求和逐位相同、差异为 0**；
//      只有 mod 引入**第二个**书架 def 时次序才可能交错，差异上界 ≈1 ulp（≈6e-8），玩家不可见。
//   ② 本模块**不读、不写任何宿主状态**，也**不缓存任何数值**（每次都现算）⇒ 无陈旧窗口、无失效面。
//   ③ 被替换的只是「怎么找到书架」；找到之后每个书架仍逐格调 `get_CellsFilledPercentage()`，读数来源不变。
// ═════════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2480", "ReadingBonus 取书架改走 def 索引（ThingsOfDef）而不是每 region 全物表线性扫", 2, HostGen.V17)]
    public static class G2480
    {
        public static ModuleState State;

        public const string ContractId = "G2480.D4.6.readingbonus-thingssofdef-index.v1";

        public const string ContractDescription =
            "本模块消除的成本（D4.6-G14-008）\n" +
            "RoomStatWorker_ReadingBonus::GetScore 每次房间重算都要为 ReadingBonus 付一遍「逐 region 全物表线性扫」——\n" +
            "Room::ContainedThings<T> → 逐 region 调 ListerThings::GetThingsOfType<T> → 对该 region 的 AllThings 全列表做 isinst 过滤。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll，1.7 版本实测）\n" +
            "  RoomStatWorker_ReadingBonus::GetScore(Room) public/virtual/override、1 参(Room)、ret=Single、codeSize=202、83 条指令；\n" +
            "    IL callvirt Room::ContainedThings=1、IL callvirt get_CellsFilledPercentage=1、\n" +
            "    ldsfld CellFilledFactor=2、call Mathf::Min=2（int,int 索引档 + float,float 收益档）、callvirt List::get_Item=1；\n" +
            "  Room+<ContainedThings>d__112`1::MoveNext IL callvirt ListerThings::GetThingsOfType；\n" +
            "  ListerThings+<GetThingsOfType>d__18`1::MoveNext IL get_AllThings + IL isinst T ⇒ 全物表线性扫成立；\n" +
            "  宿主自己的 def 索引捷径：ListerThings::ThingsOfDef(ThingDef)（11 条）→ ThingsMatching（51 条）\n" +
            "    IL ldfld listsByDef + GetValueOrDefault ⇒ O(1) 字典查表；Room::ContainedThings(ThingDef) 走的正是这条。\n" +
            "  普查（分母 444,636 条方法操作数，unresolved=0；正对照 GetRoom=181 / ThingsMatching=26；负对照编造名=0）\n" +
            "    ContainedThings 7 处、GetThingsOfType 13 处、ThingsOfDef 173 处、get_CellsFilledPercentage 1 处。\n" +
            "机制：前缀命中 ⇒ 用 def 索引（ThingsOfDef）取回本房间的书架，逐字复刻原版的递减收益公式 ⇒ __result 写回并 return false；\n" +
            "  任何守卫不过 / 取不到 def 集合 / 取不到 CellFilledFactor / 任何异常 ⇒ 一律 return true 放行原版。\n" +
            "R1（看路径不看方法名）：成本只发生在「UpdateRoomStatsAndRole → RoomStatWorker.GetScore(ReadingBonus)」这一条路径上；\n" +
            "  本模块挂在 GetScore 本体 ⇒ 该路径上的全物表扫描被整段换掉，不依赖调用点枚举。\n" +
            "R2（逐路径点名）：点名的四个成员（Room::ContainedThings / ReadingBonus::GetScore / ListerThings::GetThingsOfType /\n" +
            "  ListerThings::ThingsOfDef）是同一条成本的四个承载点，本模块把这条路径上的 GetThingsOfType 全物表线性扫整段换成\n" +
            "  ThingsOfDef 的 def 索引查表 ⇒ 四者承载的那段成本全部消除，不是部分覆盖。\n" +
            "  其余 12 处 GetThingsOfType 调用方（BabyPlayGiver_PlayToys / LordJob_Ritual / ThoughtWorker_EntityInRoomBase /\n" +
            "  RoomRequirement_AllThingsAreGlowing / BookUtility / JoyUtility / ThingUtility / FireUtility / GenStep_Settlement /\n" +
            "  GenStep_Outpost / LayoutWorker / RegionProcessorClosestThingReachable）不在本条点名的成本链路上，本模块不动它们。\n" +
            "唯一偏差点 / 行为差异面（如实写明）\n" +
            "  ① 书架枚举次序可能与原版不同（原版＝region 内 AllThings 插入次序；本模块＝逐 def 插入次序）。\n" +
            "     原版只有一个书架 def 时两边列表是同一批插入次序 ⇒ 次序逐项相同 ⇒ 浮点求和逐位相同、差异为 0；\n" +
            "     只有 mod 引入第二个书架 def 时次序才可能交错，差异上界 ≈1 ulp（≈6e-8），玩家不可见。\n" +
            "  ② 本模块不读、不写任何宿主状态，也不缓存任何数值（每次现算）⇒ 无陈旧窗口、无失效面。\n" +
            "  ③ 被替换的只是「怎么找到书架」；找到之后每个书架仍逐格调 get_CellsFilledPercentage，读数来源不变。\n" +
            "安全阀：Gate 不可用 / room 为 null / def 集合取不到或为空 / CellFilledFactor 取不到 / 任何异常 ⇒ return true 放行原版，成本复现。\n" +
            "R4 生效性闸：本机制不含时间窗 / 节奏门 / 计数门，与帧率、tick 节奏完全解耦 ⇒ 不存在静默空转。\n" +
            "锚点：靶方法 public/virtual/override(Verse.RoomStatWorker::GetScore)/1 参(Room)/ret=Single/声明在 Assembly-CSharp.dll/\n" +
            "  codeSize=202/指令数=83，且体内 callvirt Room::ContainedThings=1、callvirt get_CellsFilledPercentage=1、\n" +
            "  ldsfld CellFilledFactor=2、call Mathf::Min=2、callvirt List::get_Item=1；\n" +
            "  ListerThings::ThingsOfDef / Region::get_ListerThings / Room::get_Regions / ThingDef::thingClass 必须都解析得到。\n" +
            "  负对照：① 编造名 GetScoreZZZ2480 必须解析不到；② 同一套 IL 计数器在 RoomStatWorker_FromStatByCurve::GetScore 上必须返回 0\n" +
            "  （证明计数器能返 0，不是恒真）。任一不过即 Block，永不安装。\n" +
            "\n" +
            "  （G05-006）——仅其 ReadingBonus 那半随本模块一并消除；该条自有成本主体（5 个 FromStatByCurve 陪算）\n" +
            "  未被本模块覆盖，该条整体仍不算解决。";

        /// <summary>⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2480.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（323）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 322;

        private static long hits, misses, faults;

        // ── 锚点常量（单一真源；改动这里必须同步改文件头的 IL 实测记录）──────────
        private const int ExpectedCodeSize = 202;   // 1.7 实测：GetScore 的 IL 字节数
        private const int ExpectedInsnCount = 83;    // 1.7 实测：GetScore 的指令条数
        private const int ExpectedContainedThingsCalls = 1;
        private const int ExpectedCellsFilledCalls = 1;
        private const int ExpectedCellFilledFactorReads = 2;
        private const int ExpectedMathfMinCalls = 2;
        private const int ExpectedListGetItemCalls = 1;
        private const int ExpectedNegInsnCount = 10;  // 1.7 实测：RoomStatWorker_FromStatByCurve::GetScore 的指令条数（负对照用）

        // ── 靶解析 ──
        private static MethodBase mGetScore;
        private static bool resolved;

        // ── 书架 def 集合（thingClass 可赋值给 Building_Bookcase 的全部 def）──
        private static List<ThingDef> bookcaseDefs;
        private static int bookcaseDefsGen = -1;

        
        private static FieldInfo cellFilledFactor;
        private static bool factorProbed;

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGetScore == null) return;
            harmony.Patch(mGetScore, prefix: new HarmonyMethod(
                typeof(G2480).GetMethod(nameof(Prefix), BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mGetScore = AccessTools.Method(typeof(RimWorld.RoomStatWorker_ReadingBonus), "GetScore",
                    new Type[] { typeof(Room) }, null);
            }
            catch (Exception) { mGetScore = null; }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mGetScore == null ? new MethodBase[0] : new MethodBase[] { mGetScore };
        }

        /// <summary>
        /// 命中 ⇒ 用 def 索引取书架 + 逐字复刻原版公式 ⇒ 写 __result 并 **return false**（跳原体的全物表扫描）。
        /// 任何守卫不过 / 任何异常 ⇒ **return true**（原版照跑，读数完全不变）。
        /// ⚠ 前缀极性：命中 = 写 __result + return false；未命中/守卫/catch = return true。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(RimWorld.RoomStatWorker_ReadingBonus __instance, Room __0, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                List<float> factor = Factor();
                if (factor == null || factor.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return true; }

                List<RimWorld.Building_Bookcase> bookcases = FastBookcases(__0);
                if (bookcases == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                float value = Score(bookcases, factor);
                if (float.IsNaN(value)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // ⛔ 算不出来就放行原版，绝不吐错值

                __result = value;   // ★ 命中 = 写 __result
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;      // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;       // ★ 出错一律回原体
            }
        }

        /// <summary>
        /// 用 def 索引（ThingsOfDef）取本房间的书架。
        /// ⚠ 语义与原版**逐项等价**：原版是「逐 room.Regions 逐 region 的 ListerThings 取该 region's 全部 Building_Bookcase」，
        ///   本模块是「逐 room.Regions 逐 region 的 ListerThings 按 def 查表取书架」——
        ///   同一批 region、同一个 lister、同一个 def ⇒ 集合相同（room 跨 region 的怪癖也照原样保留）。
        /// </summary>
        private static List<RimWorld.Building_Bookcase> FastBookcases(Room room)
        {
            List<ThingDef> defs = BookcaseDefs();
            if (defs == null || defs.Count == 0) return null;
            List<Region> regions = room.Regions;
            if (regions == null) return null;
            List<RimWorld.Building_Bookcase> outp = new List<RimWorld.Building_Bookcase>();
            for (int r = 0; r < regions.Count; r++)
            {
                Region reg = regions[r];
                if (reg == null) continue;
                ListerThings lister = reg.ListerThings;
                if (lister == null) continue;
                for (int d = 0; d < defs.Count; d++)
                {
                    List<Thing> list = lister.ThingsOfDef(defs[d]);
                    if (list == null) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        RimWorld.Building_Bookcase bc = list[i] as RimWorld.Building_Bookcase;
                        if (bc != null) outp.Add(bc);
                    }
                }
            }
            return outp;
        }

        /// <summary>
        
        ///   原版结构：sum = Σ 每个书架的每格填充率；然后
        
        
        
        
        ///   ⚠ 「先 CHECK 后 BODY」与「先 BODY 后 CHECK」只在 sum&lt;=0 的入口上不同，而那一支两边都返回 0 ⇒ 等价。
        /// </summary>
        private static float Score(List<RimWorld.Building_Bookcase> bookcases, List<float> factor)
        {
            float sum = 0f;
            for (int i = 0; i < bookcases.Count; i++)
            {
                RimWorld.Building_Bookcase bc = bookcases[i];
                if (bc == null) continue;
                IEnumerable<float> per;
                try { per = bc.CellsFilledPercentage; }
                catch (Exception) { return float.NaN; }
                if (per == null) continue;
                foreach (float f in per) sum += f;
            }

            float result = 0f;
            int idx = 0;
            int last = factor.Count - 1;
            while (true)
            {
                float f = (sum >= 1f) ? 1f : sum;
                sum -= f;
                int fi = idx < last ? idx : last;
                if (fi < 0) return float.NaN;
                result += f * factor[fi];
                idx++;
                if (sum <= 0f) { result += UnityEngine.Mathf.Min(1f, result * 0.2f); break; }
                if (result < 0.2f) continue;
                result += UnityEngine.Mathf.Min(1f, result * 0.2f);
                break;
            }
            return result;
        }

        /// <summary>
        /// 书架 def 集合：所有 thingClass 可赋值给 Building_Bookcase 的 ThingDef。
        
        /// 失效面：def 数量变化（DefDatabase 增长）⇒ 重建；其余情况 def 表加载后恒定。
        /// </summary>
        private static List<ThingDef> BookcaseDefs()
        {
            List<ThingDef> all;
            try { all = DefDatabase<ThingDef>.AllDefsListForReading; }
            catch (Exception) { return null; }
            if (all == null) return null;
            int gen = all.Count;
            if (bookcaseDefs != null && bookcaseDefsGen == gen) return bookcaseDefs;
            List<ThingDef> r = new List<ThingDef>();
            for (int i = 0; i < all.Count; i++)
            {
                ThingDef d = all[i];
                if (d == null) continue;
                Type tc = d.thingClass;
                if (tc == null) continue;
                if (!typeof(RimWorld.Building_Bookcase).IsAssignableFrom(tc)) continue;
                r.Add(d);
            }
            bookcaseDefs = r;
            bookcaseDefsGen = gen;
            return r;
        }

        private static List<float> Factor()
        {
            if (!factorProbed)
            {
                factorProbed = true;
                try { cellFilledFactor = AccessTools.Field(typeof(RimWorld.RoomStatWorker_ReadingBonus), "CellFilledFactor"); }
                catch (Exception) { cellFilledFactor = null; }
            }
            if (cellFilledFactor == null) return null;
            try { return cellFilledFactor.GetValue(null) as List<float>; }
            catch (Exception) { return null; }
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2480要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2480宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // ── 锚点①：靶方法本体 ────────────────────────────────────────────
            MethodInfo mi = AccessTools.Method(typeof(RimWorld.RoomStatWorker_ReadingBonus), "GetScore",
                new Type[] { typeof(Room) }, null);
            if (mi == null) return "G2480锚点①失败：RoomStatWorker_ReadingBonus::GetScore(Room) 解析不到";
            if (mi.DeclaringType != typeof(RimWorld.RoomStatWorker_ReadingBonus))
                return "G2480锚点①失败：GetScore 的 DeclaringType 是 " + mi.DeclaringType.FullName;
            if (!mi.IsPublic) return "G2480锚点①失败：GetScore 不再是 public";
            if (!mi.IsVirtual) return "G2480锚点①失败：GetScore 不再是 virtual，补丁可能挂错层";
            if (mi.IsStatic) return "G2480锚点①失败：GetScore 变成静态了";
            if (mi.ReturnType != typeof(float))
                return "G2480锚点①失败：GetScore 返回类型变成 " + mi.ReturnType.FullName + " 了（__result 类型会错）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Room))
                return "G2480锚点①失败：GetScore 的形参不再是单个 Room";
            if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                return "G2480锚点①失败：靶方法所属模块是 " + (mi.Module == null ? "?" : mi.Module.Name);
            int codeSize = -1;
            try { MethodBody body = mi.GetMethodBody(); if (body != null) codeSize = body.GetILAsByteArray().Length; }
            catch (Exception) { codeSize = -1; }
            if (codeSize != ExpectedCodeSize)
                return "G2480锚点①失败：GetScore 的 codeSize=" + codeSize + "，要求 " + ExpectedCodeSize + "（1.7 实测 202）；不符说明方法体已变";
            if (Targets().Length != 1) return "G2480锚点①失败：Targets() 必须恰好 1 个靶";

            // ── 锚点②：靶方法 IL 的形态（这条成本结构还在不在）──────────────
            List<CodeInstruction> il = Insns(mi);
            if (il == null) return "G2480锚点②失败：GetScore 的 IL 解码失败";
            if (il.Count != ExpectedInsnCount)
                return "G2480锚点②失败：GetScore 指令条数=" + il.Count + "，要求 " + ExpectedInsnCount + "（1.7 实测 83 条）；不符说明方法体已变";
            int cCt = CountMethod(il, "Verse.Room", "ContainedThings", 0);
            if (cCt != ExpectedContainedThingsCalls)
                return "G2480锚点②失败：GetScore 体内 callvirt Room::ContainedThings=" + cCt + "，要求 " + ExpectedContainedThingsCalls + "（1.7 实测 1）";
            int cCf = CountMethod(il, "RimWorld.Building_Bookcase", "get_CellsFilledPercentage", 0);
            if (cCf != ExpectedCellsFilledCalls)
                return "G2480锚点②失败：GetScore 体内 callvirt get_CellsFilledPercentage=" + cCf + "，要求 " + ExpectedCellsFilledCalls + "（1.7 实测 1）";
            int cFac = CountField(il, "RimWorld.RoomStatWorker_ReadingBonus", "CellFilledFactor");
            if (cFac != ExpectedCellFilledFactorReads)
                return "G2480锚点②失败：GetScore 体内 ldsfld CellFilledFactor=" + cFac + "，要求 " + ExpectedCellFilledFactorReads + "（1.7 实测 2）";
            int cMin = CountMathfMin(il);
            if (cMin != ExpectedMathfMinCalls)
                return "G2480锚点②失败：GetScore 体内 Mathf::Min=" + cMin + "，要求 " + ExpectedMathfMinCalls + "（1.7 实测 2：int,int 与 float,float 各一）";
            int cItem = CountMethod(il, "System.Collections.Generic.List`1", "get_Item", 1);
            if (cItem != ExpectedListGetItemCalls)
                return "G2480锚点②失败：GetScore 体内 callvirt List`1::get_Item=" + cItem + "，要求 " + ExpectedListGetItemCalls + "（1.7 实测 1）";

            // ── 锚点③：快路径要用到的成员必须都在 ───────────────────────────
            if (AccessTools.Method(typeof(ListerThings), "ThingsOfDef", new Type[] { typeof(ThingDef) }, null) == null)
                return "G2480锚点③失败：Verse.ListerThings::ThingsOfDef(ThingDef) 解析不到（快路径的 def 索引入口没了）";
            if (AccessTools.Method(typeof(Region), "get_ListerThings", new Type[0], null) == null)
                return "G2480锚点③失败：Verse.Region::get_ListerThings 解析不到";
            if (AccessTools.Method(typeof(Room), "get_Regions", new Type[0], null) == null)
                return "G2480锚点③失败：Verse.Room::get_Regions 解析不到";
            if (AccessTools.Field(typeof(ThingDef), "thingClass") == null)
                return "G2480锚点③失败：Verse.ThingDef::thingClass 解析不到（无法枚举书架 def）";
            FieldInfo fac = AccessTools.Field(typeof(RimWorld.RoomStatWorker_ReadingBonus), "CellFilledFactor");
            if (fac == null) return "G2480锚点③失败：RoomStatWorker_ReadingBonus::CellFilledFactor 解析不到（公式系数表没了）";
            if (!fac.IsStatic) return "G2480锚点③失败：CellFilledFactor 不再是静态字段";
            if (fac.FieldType != typeof(List<float>)) return "G2480锚点③失败：CellFilledFactor 类型变成 " + fac.FieldType.FullName + " 了";

            // ── 负对照①：编造的成员名必须解析不到（不是「同名不同参」）─────────
            string fake = "RimWorld.RoomStatWorker_ReadingBonus::GetScoreZZZ2480";
            int sep = fake.LastIndexOf("::");
            Type ft = AccessTools.TypeByName(fake.Substring(0, sep));
            if (ft != null && AccessTools.Method(ft, fake.Substring(sep + 2), new Type[0], null) != null)
                return "G2480负对照失败：编造方法 " + fake + " 竟然解析到了（判据空转）";

            
            MethodInfo neg = AccessTools.Method(typeof(RimWorld.RoomStatWorker_FromStatByCurve), "GetScore",
                new Type[] { typeof(Room) }, null);
            if (neg == null) return "G2480负对照失败：RoomStatWorker_FromStatByCurve::GetScore 解析不到";
            List<CodeInstruction> nil = Insns(neg);
            if (nil == null) return "G2480负对照失败：FromStatByCurve::GetScore 的 IL 解码失败";
            if (nil.Count != ExpectedNegInsnCount)
                return "G2480负对照失败：FromStatByCurve::GetScore 指令条数=" + nil.Count + "，要求 " + ExpectedNegInsnCount + "（1.7 实测 10）";
            if (CountMethod(nil, "Verse.Room", "ContainedThings", 0) != 0)
                return "G2480负对照失败：FromStatByCurve::GetScore 体内竟然有 Room::ContainedThings 调用（计数器恒真）";
            if (CountField(nil, "RimWorld.RoomStatWorker_ReadingBonus", "CellFilledFactor") != 0)
                return "G2480负对照失败：FromStatByCurve::GetScore 体内竟然读了 CellFilledFactor（计数器恒真）";

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static bool IsMethodOf(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (DeclTypeName(mb) != type) return false;
            return true;
        }

        /// <summary>
        /// 声明类型的**泛型定义**全名。
        /// ⚠ 泛型类型的 FullName **带类型实参**（System.Collections.Generic.List`1[[System.Single, ...]]），
        ///   直接拿它跟 "System.Collections.Generic.List`1" 比字符串**恒不相等** ⇒ 计数器会恒返 0
        ///   （初版就栽在这里：get_Item 命中数被读成 0，模块被误判 BLOCK）。
        ///   ⇒ 一律先取 GetGenericTypeDefinition() 再比 FullName。
        /// </summary>
        private static string DeclTypeName(MethodBase mb)
        {
            if (mb == null || mb.DeclaringType == null) return "?";
            Type d = mb.DeclaringType;
            if (d.IsGenericType)
            {
                try { d = d.GetGenericTypeDefinition(); }
                catch (Exception) { }
            }
            return d.FullName;
        }

        private static int CountMethod(List<CodeInstruction> il, string type, string name, int paramCount)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (!IsMethodOf(il[i], type, name)) continue;
                ParameterInfo[] ps;
                try { ps = (il[i].operand as MethodBase).GetParameters(); }
                catch (Exception) { continue; }
                if (ps == null) continue;
                if (ps.Length != paramCount) continue;
                n++;
            }
            return n;
        }

        private static int CountField(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldflda && il[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }

        /// <summary>数 UnityEngine.Mathf::Min 的调用数（int,int 与 float,float 两档都算）。</summary>
        private static int CountMathfMin(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != "Min") continue;
                if (mb.DeclaringType == null || mb.DeclaringType.FullName != "UnityEngine.Mathf") continue;
                n++;
            }
            return n;
        }

        /// <summary>IL 读数（Harmony 3.0：AccessTools 没有 GetInstructions，走 PatchProcessor）。</summary>
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2480_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static void Clear()
        {
            hits = misses = faults = 0;
            bookcaseDefs = null;
            bookcaseDefsGen = -1;
            cellFilledFactor = null;
            factorProbed = false;
        }

        public static string Report()
        {
            return "G2480 hits=" + hits + " faults=" + faults + " bookcaseDefs=" + (bookcaseDefs == null ? -1 : bookcaseDefs.Count) + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " bookcaseDefs=" + (bookcaseDefs == null ? -1 : bookcaseDefs.Count)
                 + " factorResolved=" + (cellFilledFactor != null)
                 + " targets=" + Targets().Length;
        }
    }
}
