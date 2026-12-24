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
    
    //   「ThingsAt 以 yield 迭代器逐次分配枚举器，带检查版 ThingsListAt/GetThingList
    //     被热路径沿用而 ThingsListAtFast 未覆盖」
    //
    // 成本面（逐字，禁写「预计提升 X%」）：
    
    //   『带检查版 ThingsListAt 的重复越界串构造 + ErrorOnce 加锁』成本面。
    //
    // ── 1.7 宿主现场（IL 实读）──
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // ── 消除手段（两处，均不改宿主语义）──
    //   ① 存档路径零分配化：MapFileCompressor::HashValueForSquare 的前缀整体复刻宿主算法。
    
    //     ⇒ 每格少 1 个 yield 迭代器状态机分配（宿主每次调用 ThingsAt 都 new 一个）。
    //     宿主对越界格的行为（ThingsAt 不产出任何元素 ⇒ num 恒 0）逐字复刻。
    //   ② 越界告警去重化：ThingGrid::ThingsListAt 的越界分支里，
    //     「拼串 + Log.ErrorOnce(text,495287)」换成一次调用 G7020.ErrorOnceOutOfBounds(IntVec3)：
    //     先查 Log.usedKeys 是否已含 495287（含 ⇒ 宿主的 ErrorOnce 必然 Add 返回 false ⇒ 必然无输出）
    //     ⇒ 直接返回，不拼串、不加锁；不含 ⇒ 原样拼同一串并调宿主 Log.ErrorOnce ⇒ 与宿主逐字一致。
    //     ⇒ 重复越界调用不再每次付出一次字符串分配 + 一次 Monitor 锁 + 一次 HashSet.Add。
    //
    // ── 不得改变项 ──
    //   (1) 存档哈希的取值、遍历顺序、shortHash 赋值与「Found two compressible things」日志文本逐字不变；
    //   (2) 越界日志的文本、ErrorOnce 的 key、首次必打、后续必不打这三件事逐字不变；
    //   (3) Log.usedKeys 的内容与宿主一致（首次仍走宿主 Log.ErrorOnce ⇒ key 仍被登记）；
    //   (4) ThingsListAt 的返回值（界内＝该格物表 / 界外＝宿主 EmptyThingList 同一实例）不变；
    //   (5) ThingsListAtFast / GetThingList / TryGetDirectAirTemperatureForCell 一律不改。
    //
    // ── 残留差异（behavior_risk = LOW）──
    //   (a) 宿主 ThingsAt 的 yield 迭代器在**非存档**调用点（多在 UI/调试路径，
    //       且不在本模块目标方法清单内）仍然每次分配 ⇒ 本模块不认领那部分收益；
    //   (b) GetThingList / ThingsListAt 的**界内 InBounds 检查**是语义相关（界外必须走
    //       ErrorOnce + EmptyThingList），故保留不动 ⇒ 不可消除，已如实登记；
    //   (c) Log.PreventLogging 为真时，首次越界仍会拼一次串（与宿主同量）⇒ 与宿主一致；
    //   (d) coreclr JIT 下前缀与转译的运行期行为尚未验证 ⇒ 运行期生效需由真实加载器确认。
    // =====================================================================
    [LeanModule("G7020", "ThingGrid 物表读取：存档路径零分配化 + 越界告警重复串构造消除", 2, HostGen.V17)]
    public static class G7020
    {
        public static ModuleState State;
        public const string ContractId = "G7020.D1.5.00015.thinggrid-read-alloc.v1";

        public const string ContractDescription =
            "本模块消除『存档路径每格一次 yield 迭代器分配』与\n" +
            "『带检查版 ThingsListAt 的重复越界串构造 + ErrorOnce 加锁』成本面。\n" +
            "How（两处）\n" +
            "  ① MapFileCompressor::HashValueForSquare(IntVec3 curSq) 的前缀整体复刻宿主算法，\n" +
            "     但枚举改用 ThingsListAtFast 的 List<Thing> + 下标循环（for i<list.Count）\n" +
            "     ⇒ 每格少 1 个 yield 迭代器状态机分配；宿主对越界格不产出元素的行为逐字复刻。\n" +
            "  ② ThingGrid::ThingsListAt(IntVec3 c) 的越界分支里，「拼串 + Log::ErrorOnce(text,495287)」\n" +
            "     换成 G7020.ErrorOnceOutOfBounds(IntVec3)：先查 Log.usedKeys 是否已含 495287\n" +
            "     （含 ⇒ 宿主 ErrorOnce 必然 Add 返回 false ⇒ 必然无输出 ⇒ 直接返回，不拼串、不加锁）；\n" +
            "     不含 ⇒ 原样拼同一串并调宿主 Log.ErrorOnce ⇒ 与宿主逐字一致。\n" +
            "Why 等价\n" +
            "  ① ThingsAt(curSq) 产出的是 thingGrid[CellToIndex(curSq)] 的元素，且仅在界内产出；\n" +
            "     本模块用 ThingsListAtFast 取同一个 List<Thing>，并按宿主同样的下标序、同样的\n" +
            "     IsSaveCompressible 判定、同样的 Log.Error 文案、同样的 num = item.def.shortHash 赋值 ⇒\n" +
            "     取值与顺序逐字相同，只少了迭代器分配。\n" +
            "  ② Log.ErrorOnce(text,key) 的可观察效果是「同一 key 至多打印一次」；重复越界时\n" +
            "     usedKeys 已含 495287 ⇒ 宿主那次调用必然 Add 返回 false ⇒ 必然无输出 ⇒ 跳过它\n" +
            "     不产生任何可观察差异；首次仍原样调用宿主 Log.ErrorOnce ⇒ key 仍被登记、\n" +
            "     日志文本与时机不变。\n" +
            "不得改变：存档哈希取值/顺序/日志文本；越界日志文本、ErrorOnce 的 key、首次必打后续必不打；\n" +
            "  Log.usedKeys 的内容；ThingsListAt 的返回值（界外为宿主 EmptyThingList 同一实例）。\n" +
            "残留差异（behavior_risk = LOW）：非存档调用点的 ThingsAt 迭代器分配仍在（自陈多在 UI/调试路径，\n" +
            "  且不在本模块目标方法清单内）⇒ 不认领该部分收益；界内 InBounds 检查属语义相关，保留不动；\n" +
            "  JIT 未实机验证。\n" +
            "边界： D1.5 交付产物；未编译、未部署、未落账（编译与四道验证另行统一执行）。";

        public const string CoveredEntries =
            "【覆盖条目】D1.5#00015（DD05）—— 覆盖成本面两处：\n" +
            "  (A) 存档路径每格一次 yield 迭代器分配：\n" +
            "      目标方法 Verse.MapFileCompressor::HashValueForSquare(IntVec3) 体内\n" +
            "      IL callvirt ThingGrid::ThingsAt(IntVec3)（yield ⇒ 每调用 1 个状态机对象）\n" +
            "      ⇒ 本模块改用 Verse.ThingGrid::ThingsListAtFast(IntVec3) 的 List<Thing>\n" +
            "         + 下标循环 ⇒ 每格分配数由「1 个迭代器」降为 0。\n" +
            "  (B) 带检查版 ThingsListAt / GridsUtility::GetThingList 的越界重复开销：\n" +
            "      目标方法 Verse.ThingGrid::ThingsListAt(IntVec3) 越界分支\n" +
            "      IL ldstr \"Got ThingsListAt out of bounds: \" + IL String::Concat\n" +
            "      + IL Log::ErrorOnce(string,int32)（内含 Monitor 加锁与 usedKeys.Add 去重）\n" +
            "      ⇒ 重复越界调用每次仍付出一次字符串分配 + 一次锁 + 一次 HashSet.Add；\n" +
            "         本模块在 key 已登记时整体跳过 ⇒ 该重复开销归零。\n" +
            "      GridsUtility::GetThingList(IntVec3,Map) 唯一实现即委托 ThingsListAt ⇒ 继承 (B) 的收益。\n" +
            "  不可消除面（不认领）：界内 InBounds 检查（语义相关：界外必须 ErrorOnce + EmptyThingList）；\n" +
            "  非存档调用点的 ThingsAt 迭代器分配（多在 UI/调试路径，不在目标方法清单内）。";

        public const string BehaviorRisk = "LOW";

        // ── 宿主形状指纹（1.7 实测；不符即 Block）──
        private const int CsThingsListAt = 80;
        private const int InsThingsListAt = 25;
        private const int CsHashValueForSquare = 127;
        private const int InsHashValueForSquare = 49;
        private const int ThingsListAtErrorKey = 495287;
        private const string ThingsListAtOobText = "Got ThingsListAt out of bounds: ";
        private const string SyntheticMember = "ThingsListAt_G7020_SYNTHETIC_zzz";

        private static MethodBase mThingsListAt, mHashValueForSquare;
        private static FieldInfo fUsedKeys, fCompressorMap;
        private static MethodInfo mErrorOnceOutOfBounds;
        private static int resolved;
        private static string resolveDiagnostic = "";
        private static long savedCells, oobSkips, oobReports, rewrites, faults;

        private static readonly ConditionalWeakTable<MapFileCompressor, Map> MapCache =
            new ConditionalWeakTable<MapFileCompressor, Map>();

        private const int Slot = 424;
        public static void Bind(ModuleState state) { State = state; }

        // ── Targets（冲突检测按本方法枚举真实补丁目标）──
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            mThingsListAt = AccessTools.Method(typeof(ThingGrid), "ThingsListAt", new Type[] { typeof(IntVec3) });
            mHashValueForSquare = AccessTools.Method(typeof(MapFileCompressor), "HashValueForSquare", new Type[] { typeof(IntVec3) });
            if (mThingsListAt != null) list.Add(mThingsListAt);
            if (mHashValueForSquare != null) list.Add(mHashValueForSquare);
            return list.ToArray();
        }

        private static bool EnsureResolved()
        {
            if (resolved == 1) return true;
            if (resolved == 2) return false;
            try
            {
                fUsedKeys = AccessTools.Field(typeof(Log), "usedKeys");
                fCompressorMap = AccessTools.Field(typeof(MapFileCompressor), "map");
                mErrorOnceOutOfBounds = AccessTools.Method(typeof(G7020), "ErrorOnceOutOfBounds", new Type[] { typeof(IntVec3) });
                if (fUsedKeys == null || fCompressorMap == null || mErrorOnceOutOfBounds == null)
                {
                    resolveDiagnostic = "成员缺失（Log.usedKeys / MapFileCompressor.map / G7020.ErrorOnceOutOfBounds）";
                    resolved = 2; return false;
                }
                resolved = 1; return true;
            }
            catch (Exception ex)
            {
                resolveDiagnostic = ex.GetType().Name + ": " + ex.Message;
                resolved = 2; return false;
            }
        }

        private static Map FetchMap(MapFileCompressor compressor)
        {
            if (compressor == null || fCompressorMap == null) return null;
            return fCompressorMap.GetValue(compressor) as Map;
        }

        private static Map MapOf(MapFileCompressor compressor)
        {
            if (compressor == null) return null;
            // ConditionalWeakTable.GetValue 的工厂回调返回 null 时 .NET 会抛 ArgumentNullException
            // => 宿主 MapFileCompressor.map 为 null 时本模块会抛异常并被前缀 catch 接住 => Gate.Block（模块降级）；
            // 而宿主自身在 map 为 null 时会先在 this.map.thingGrid 处 NRE（同样失败，只是位置不同）。
            // 现改为：先取到真实 Map 判空；取不到就返回 null => 前缀走 return true 放行宿主原体（行为与宿主一致，不降级）。
            //
            // 注意：上一版这里写成 delegate(MapFileCompressor _k) { return m; } —— 闭包捕获 m
            //   => **每次调用都新建 1 个闭包显示类 + 1 个委托**（2 个托管分配），
            //   => 存档路径每格的托管分配数由宿主的 1 变成 2，与本模块「零分配化」的卖点**方向相反**。
            // 现改为：把**静态方法组** FetchMap 直接传给 GetValue —— C# 对无状态静态方法组的委托转换
            
            //   同时先做一次判空早退，避免工厂回调返回 null 触发 ArgumentNullException。
            Map m = FetchMap(compressor);
            if (m == null) return null;
            return MapCache.GetValue(compressor, FetchMap);
        }

        // ── 补丁 1：存档路径零分配化（HashValueForSquare 前缀，整体复刻宿主算法）──
        [HarmonyPatch(typeof(MapFileCompressor), "HashValueForSquare", new Type[] { typeof(IntVec3) })]
        [HarmonyPrefix]
        private static bool Prefix_HashValueForSquare(MapFileCompressor __instance, IntVec3 curSq, ref ushort __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureResolved()) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = MapOf(__instance);
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                ushort num = 0;
                List<Thing> list = null;
                // 宿主 ThingsAt：界内 ⇒ 产出 thingGrid[CellToIndex(curSq)] 的元素；界外 ⇒ 不产出任何元素。
                if (GenGrid.InBounds(curSq, map)) list = map.thingGrid.ThingsListAtFast(curSq);
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        Thing item = list[i];
                        if (CompressibilityDeciderUtility.IsSaveCompressible(item))
                        {
                            if (num != 0)
                                Log.Error("Found two compressible things in " + curSq.ToString() + ". The last was " + item?.ToString());
                            num = item.def.shortHash;
                        }
                    }
                }
                __result = num;
                savedCells++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7020.存档哈希前缀/" + Gate.Desc(e));
                return true;   // 原样放行（宿主原体逐字保留）
            }
        }

        // ── 补丁 2：越界告警去重化（ThingsListAt 转译）──
        [HarmonyPatch(typeof(ThingGrid), "ThingsListAt", new Type[] { typeof(IntVec3) })]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler_ThingsListAt(IEnumerable<CodeInstruction> instructions)
        {
            var body = new List<CodeInstruction>(instructions);
            if (!EnsureResolved()) return body;

            int callIdx = -1;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.DeclaringType != typeof(Log)) continue;
                if (mb.Name != "ErrorOnce") continue;
                if (body[i].opcode != OpCodes.Call) continue;
                callIdx = i;
                break;
            }
            if (callIdx < 0) return body;

            int start = -1;
            for (int i = callIdx; i >= 0; i--)
            {
                if (body[i].opcode != OpCodes.Ldstr) continue;
                string s = body[i].operand as string;
                if (s == ThingsListAtOobText) { start = i; break; }
            }
            if (start < 0) return body;
            if (callIdx - start < 2) return body;

            
            if (body[callIdx - 1].opcode != OpCodes.Ldc_I4) return body;
            object keyOperand = body[callIdx - 1].operand;
            if (!(keyOperand is int) || (int)keyOperand != ThingsListAtErrorKey) return body;

            // 安全闸：被删区间内不得有跳转落点（否则删指令会留下悬空分支目标）
            for (int i = start + 1; i < callIdx; i++)
            {
                object op = body[i].operand;
                if (op is CodeInstruction)
                {
                    CodeInstruction target = (CodeInstruction)op;
                    for (int j = start + 1; j < callIdx; j++)
                    {
                        if (ReferenceEquals(body[j], target)) return body;
                    }
                }
            }

            
            body[start].opcode = OpCodes.Ldarg_1;
            body[start].operand = null;
            body[callIdx].opcode = OpCodes.Call;
            body[callIdx].operand = mErrorOnceOutOfBounds;
            body.RemoveRange(start + 1, callIdx - start - 1);
            rewrites++;
            return body;
        }

        /// <summary>宿主 ThingsListAt 越界分支的等价替身：key 已登记 ⇒ 宿主 ErrorOnce 必然无输出 ⇒ 直接跳过。</summary>
        public static void ErrorOnceOutOfBounds(IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);

            // 修订说明：
            // (1) 原实现把「读 usedKeys」与「调宿主 Log::ErrorOnce」包在同一个 try 里，catch 再拼一次串并吞掉
            //     宿主 ErrorOnce 抛出的异常 => 与宿主不等价（宿主让异常原样传播）。
            //     现改为两段分离：读 usedKeys 失败 => 记故障 + 退回「按宿主原样调 ErrorOnce」；
            //     调宿主 ErrorOnce 抛出的异常不再捕获，按宿主原样传播。
            // (2) 读 usedKeys 失败时计 faults++ 并 Gate.Block => 该降级在探针读数上可辨（与同文件另两条 catch 路径同一处理）。
            bool known = false;
            try
            {
                HashSet<int> used = fUsedKeys == null ? null : fUsedKeys.GetValue(null) as HashSet<int>;
                known = (used != null && used.Contains(ThingsListAtErrorKey));
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "G7020.越界去重查询失败/" + Gate.Desc(e));
                known = false;
            }
            if (known)
            {
                oobSkips++;
                if (meter) ModuleProbe.Hit(Slot);
                return;
            }
            oobReports++; if (meter) ModuleProbe.Miss(Slot);
            // 不 catch：宿主 ErrorOnce 的异常按原样传播，与宿主逐字一致。
            Log.ErrorOnce(ThingsListAtOobText + c.ToString(), ThingsListAtErrorKey);
        }

        // ── Validate：锚点断言；任一不符即 Block（不装）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G7020要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G7020仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 2)
                return "G7020 anchor fail: Targets()=" + tg.Length + "，要求2（ThingGrid::ThingsListAt / MapFileCompressor::HashValueForSquare）";
            if (!EnsureResolved()) return "G7020 anchor fail: " + resolveDiagnostic + "，Block.";

            
            if (S062IlScan.CodeSize(mThingsListAt) != CsThingsListAt)
                return "G7020 anchor fail: ThingsListAt codeSize=" + S062IlScan.CodeSize(mThingsListAt) + "，要求" + CsThingsListAt + "，Block.";
            if (S062IlScan.CountInstructions(mThingsListAt) != InsThingsListAt)
                return "G7020 anchor fail: ThingsListAt 指令数=" + S062IlScan.CountInstructions(mThingsListAt) + "，要求" + InsThingsListAt + "，Block.";
            if (S062IlScan.CountCall(mThingsListAt, "InBounds", "GenGrid") != 1)
                return "G7020 anchor fail: ThingsListAt 体内 GenGrid::InBounds≠1，Block.";
            if (S062IlScan.CountCall(mThingsListAt, "ErrorOnce", "Log") != 1)
                return "G7020 anchor fail: ThingsListAt 体内 Log::ErrorOnce≠1，Block.";
            if (S062IlScan.CountLdstr(mThingsListAt, ThingsListAtOobText) != 1)
                return "G7020 anchor fail: ThingsListAt 体内越界文案常量≠1，Block.";
            if (S062IlScan.CountCall(mThingsListAt, "CellToIndex", "CellIndices") != 1)
                return "G7020 anchor fail: ThingsListAt 体内 CellIndices::CellToIndex≠1，Block.";

            
            if (S062IlScan.CodeSize(mHashValueForSquare) != CsHashValueForSquare)
                return "G7020 anchor fail: HashValueForSquare codeSize=" + S062IlScan.CodeSize(mHashValueForSquare) + "，要求" + CsHashValueForSquare + "，Block.";
            if (S062IlScan.CountInstructions(mHashValueForSquare) != InsHashValueForSquare)
                return "G7020 anchor fail: HashValueForSquare 指令数=" + S062IlScan.CountInstructions(mHashValueForSquare) + "，要求" + InsHashValueForSquare + "，Block.";
            if (S062IlScan.CountCall(mHashValueForSquare, "ThingsAt", "ThingGrid") != 1)
                return "G7020 anchor fail: HashValueForSquare 体内 ThingGrid::ThingsAt≠1，Block.";
            if (S062IlScan.CountCall(mHashValueForSquare, "IsSaveCompressible", "CompressibilityDeciderUtility") != 1)
                return "G7020 anchor fail: HashValueForSquare 体内 IsSaveCompressible≠1，Block.";
            if (S062IlScan.CountCall(mHashValueForSquare, "Error", "Log") != 1)
                return "G7020 anchor fail: HashValueForSquare 体内 Log::Error≠1，Block.";
            if (S062IlScan.CountField(mHashValueForSquare, "shortHash", "Def") != 1)
                return "G7020 anchor fail: HashValueForSquare 体内 Def::shortHash 触达≠1，Block.";

            // 负对照：编造成员名必须解析不到（判据空转检测）
            if (AccessTools.Method(typeof(ThingGrid), SyntheticMember, new Type[0]) != null)
                return "G7020 anchor fail: 编造成员名居然解析到了（判据空转），Block.";

            return null;
        }

        public static string Report()
        {
            return "G7020 存档格数=" + savedCells + "｜越界跳过=" + oobSkips + "｜越界首报=" + oobReports + "｜转译改写=" + rewrites + "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            savedCells = oobSkips = oobReports = rewrites = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G7020 存档格数=" + savedCells + "｜越界跳过=" + oobSkips +
                   "｜越界首报=" + oobReports + "｜转译改写=" + rewrites +
                   "｜故障=" + faults + "｜resolved=" + resolved + "｜diag=" + resolveDiagnostic;
        }

        // 集成登记（本模块不改 Core.cs / ModuleProbe.cs / build-17.rsp）
        //  1) ModuleProbe.cs manifest 追加行：
        //     new ManifestRow("G7020", typeof(G7020), nameof(G7020.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7020.Bind"),
        //  2) build-17.rsp 追加行：
        
        //  3) Core.cs 共存豁免：**无需新增行** —— 本模块两个补丁目标
        //     （Verse.ThingGrid::ThingsListAt / Verse.MapFileCompressor::HashValueForSquare）
        //     与已安装模块**无相同补丁目标**（冲突检测实测见工程记录）；
        //     G7007 只读 ThingsListAtFast、G1724 只把 HashValueForSquare 当负对照基准，均非补丁目标。
        //  4) behavior_risk = LOW（见 BehaviorRisk 常量）。
    }
}
