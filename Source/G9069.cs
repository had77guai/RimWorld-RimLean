// ============================================================================
// G9069 · 纪念碑放置校验 AllowsPlacing(...)：删掉第二趟实体遍历里已被
//          第一趟包围盒守卫保证成立的逐格越界复查
//   S1_P038（Tier_S1_Fast）· 原批 Batch_06 [089/174] · 频率 HOT_FRAME

//   ExactKey: Assembly-CSharp::RimWorld.PlaceWorker_MonumentMarker::

//

//   RimWorld.PlaceWorker_MonumentMarker::AllowsPlacing(...)

//     形参: (1) checkingDef (2) loc (3) rot (4) map (5) thingToIgnore (6) thing




//
// ---- 成本本体：第二趟实体遍历里的逐格越界复查 -------------------------------
//   方法结构（逐指令实读）：
//     第一趟 foreach (SketchEntity entity in marker.sketch.Entities)：
//       逐实体算 moved = entity.OccupiedRect().MovedBy(loc)，然后


//         foreach (cell in moved) if (!entity.CanBuildOnTerrain(cell, map)) -> return ...
//     中间段：tmpMonumentThings.Clear() 后遍历 sketch.Buildables 收集已生成的东西。
//     第二趟 foreach (SketchEntity entity in marker.sketch.Entities)：
//       若 entity.IsSameSpawnedOrBlueprintOrFrame(loc + entity.pos, map) 则 continue；
//       否则遍历同一个 moved 矩形（OccupiedRect().MovedBy(loc)，与第一趟逐字相同的表达式）：



//

//     第一趟守卫：





//     第二趟逐格复查：



//
// ---- 严格等价性论证 ---------------------------------------------------------
//   能走到第二趟的逐格循环，说明第一趟对所有实体都过了 InBounds 守卫




//        (uint)cell.x < size.x && (uint)cell.z < size.z（无符号比较，负数必然为 false）；



//        [minX..maxX] × [minZ..maxZ] 内产出格子（x 自增越过 maxX 即回 minX、z 自增；z > maxZ 结束），

//   由 ①③④ 得：矩形在界内 => 枚举出的每格 x∈[0,size.x)、z∈[0,size.z) => ② 恒为 true。
//   故删掉这 4 条指令不改变任何一次判定的取值，只去掉每格一次无符号比较。
//
// ---- 前提与如实声明（不夸大）------------------------------------------------
//   该推理依赖一条前提：两趟遍历之间 marker.sketch.Entities 的内容与各实体的
//   pos/rot 不被改动（两趟的 moved 是同一个值）。中间段与第二趟内的方法均为查询类：
//   GetSpawnedBlueprintOrFrame / GetSameSpawned / IsSameSpawnedOrBlueprintOrFrame /
//   GetFirstBuilding / FirstPermanentBlockerAt，都不写 sketch。
//   该前提无法从 IL 静态证明，故：补丁体一旦发现锚点不唯一、相邻指令不是预期的

//   一律原样放行指令流（fail-open）。
//

//   Prefix 只能整段放行或整段跳过：要跳过就必须在 Prefix 里把整条方法重算一遍，
//   而本方法返回 Verse.AcceptanceReport（含 TaggedString 文案与插值参数），实测 7 处

//   不是严格等价。另：按 (sketch, loc) 跨调用记忆化整条判定同样不可行——本方法的结果
//   依赖地形、地图上的建筑、sketch 内容等多张独立可变表，失效面无法在同一调用内闭合，
//   命中即可能返回过期判定（会让玩家在非法位置放下纪念碑）。
//   因此改为转译器只删一处已被证明恒真的复查，原方法其余 325 条指令一字未动。
//
// ---- 覆盖边界（不夸大）----------------------------------------------------
//   只删第二趟逐格循环里的 GenGrid::InBounds 复查；GetFirstBuilding、
//   tmpMonumentThings.Contains、FirstPermanentBlockerAt、第三趟的
//   GetFirstAdjacentBuilding / IsSpawningBlockedPermanently 全部保留原样。

//   两次比较以及一次方法调用开销。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9069", "纪念碑放置校验：删去已被包围盒守卫保证的逐格越界复查", 1, HostGen.V17)]
    public static class G9069
    {
        public static ModuleState State;
        
        public const bool ProbeNoCallPoint = true;

        public const string ContractId =
            "G9069.VC-RH-PLACEMENT_BED_LIST_SCAN.monument-cell-inbounds-elide.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.PlaceWorker_MonumentMarker::"
            + "AllowsPlacing(BuildableDef,IntVec3,Rot4,Map,Thing,Thing)@0x0600B0B2"
            + "（1.7 实测：实例方法 / 纯代码 1050 字节 / 329 条指令 / maxstack 5 / 6 条回边）。"
            + "消除的成本：第二趟实体遍历的逐格循环里，对每个格子复查一次 GenGrid::InBounds(cell, map)。"
            + "做法：转译器删掉该复查的 4 条指令（ldloc 格子 / ldarg map / call InBounds / brfalse continue），"
            + "并在方法入口插入一次调用计数供 Report 出真实读数。"
            + "行为严格等价依据：第一趟已对每个实体的同一矩形执行 CellRect::InBounds(map) 并在失败时直接返回，"
            + "而 CellRect::InBounds(map) 蕴含其枚举出的每一格满足 GenGrid::InBounds(cell, map)"
            + "（两处同读 map.info.Size，枚举器只在 minX..maxX × minZ..maxZ 内产出格子）。"
            + "安全阀：锚点不唯一、相邻指令不是预期的 .../ldarg/条件分支、分支目标不是本格枚举器的 MoveNext、"
            + "被删指令带标签或异常块边界、或补丁体自身抛异常时，一律原样放行指令流。"
            + "触发条件：每次纪念碑放置校验调用 AllowsPlacing 时。";

        // ── 1.7 实测锚点（宿主换代或改版即失配，Validate 转 BLOCKED）──
        private const int TargetCodeSize = 1050;
        private const int TargetInsns = 329;
        private const int TargetNewobj = 1;
        private const int TargetGenGridInBounds = 1;
        private const int TargetCellRectInBounds = 1;
        private const int TargetMovedBy = 3;
        private const int TargetEntityOccupiedRect = 2;
        private const int TargetFindMyBlueprint = 1;
        private const int TargetGetFirstBuilding = 1;
        private const int TargetAdjacentBuilding = 1;
        private const int TargetThingListContains = 2;
        private const int TargetTmpThingsAccess = 10;
        private const int TargetSketchAccess = 5;

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static Type placeWorkerType;
        private static MethodInfo targetMethod;
        private static MethodInfo inlineBounds;
        private static FieldInfo callsField;
        private static bool resolved;

        // 运行时读数：本方法真实执行次数。必须是 public：注入到宿主方法体里的
        
        public static int Calls;

        // ── 真实读数（Report）───────────────────────────────────────────────
        private static long rewrites;
        private static long passthru;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径上重试反射
            try
            {
                placeWorkerType = AccessTools.TypeByName("RimWorld.PlaceWorker_MonumentMarker");
                if (placeWorkerType == null) return;
                targetMethod = AccessTools.Method(placeWorkerType, "AllowsPlacing", new Type[]
                {
                    typeof(BuildableDef), typeof(IntVec3), typeof(Rot4),
                    typeof(Map), typeof(Thing), typeof(Thing)
                });
                // GenGrid 有 4 个同名 InBounds 重载，必须按精确形参列表取，不能按方法名假定。
                inlineBounds = AccessTools.Method(typeof(GenGrid), "InBounds",
                    new Type[] { typeof(IntVec3), typeof(Map) });
                callsField = typeof(G9069).GetField("Calls", BindingFlags.Static | BindingFlags.Public);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                inlineBounds = null;
                callsField = null;
                if (State != null) State.Reason = "G9069 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G9069), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        // =================================================================
        // Transpiler：只删第二趟逐格循环里的越界复查
        
        //   改后：（四条一并删除；分支目标 MoveNext 仍由后续指令自然接上）
        // 锚点必须恰好命中 1 次且四周结构全部吻合，否则原样放行。
        // =================================================================
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> orig = null;
            try
            {
                orig = new List<CodeInstruction>(instructions);
                List<CodeInstruction> body = new List<CodeInstruction>(orig);
                Resolve();
                if (State != null && State.Blocked) { passthru++; return orig; }
                if (targetMethod == null || inlineBounds == null || callsField == null)
                { passthru++; return orig; }

                // (1) 全方法体必须恰有 1 处 GenGrid::InBounds(IntVec3, Map)
                int at = -1;
                int hits = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IsCallTo(body[i], inlineBounds)) continue;
                    hits++;
                    at = i;
                }
                if (hits != 1 || at < 2 || at + 1 >= body.Count) { passthru++; return orig; }

                // (2) 紧邻前两条必须正是 [取格子][取 map]
                if (!IsLocalLoad(body[at - 2]) || !IsArgLoad(body[at - 1])) { passthru++; return orig; }

                // (3) 紧随其后必须是条件分支，且目标正是本格枚举器的 MoveNext（continue 语义）
                CodeInstruction br = body[at + 1];
                if (br.opcode != OpCodes.Brfalse_S && br.opcode != OpCodes.Brfalse) { passthru++; return orig; }
                if (!(br.operand is Label)) { passthru++; return orig; }
                Label cont = (Label)br.operand;
                int contAt = -1;
                for (int i = 0; i < body.Count && contAt < 0; i++)
                {
                    if (body[i].labels == null) continue;
                    for (int j = 0; j < body[i].labels.Count; j++)
                        if (body[i].labels[j].Equals(cont)) { contAt = i; break; }
                }
                if (contAt < 0) { passthru++; return orig; }
                if (!IsCellRectEnumeratorMoveNext(body[contAt])) { passthru++; return orig; }

                // (4) 四条待删指令都不得带标签或异常块边界（否则别的分支/异常块还指着它们）
                for (int i = at - 2; i <= at + 1; i++)
                    if (HasLabelsOrBlocks(body[i])) { passthru++; return orig; }

                // 全部结构前提成立后才动指令：先删复查，再在入口插一次计数。
                body.RemoveRange(at - 2, 4);
                body.Insert(0, new CodeInstruction(OpCodes.Stsfld, callsField));
                body.Insert(0, new CodeInstruction(OpCodes.Add));
                body.Insert(0, new CodeInstruction(OpCodes.Ldc_I4_1));
                body.Insert(0, new CodeInstruction(OpCodes.Ldsfld, callsField));

                rewrites++;
                return body;
            }
            catch
            {
                guardedFallbacks++;
                return orig != null ? (IEnumerable<CodeInstruction>)orig : instructions;
            }
        }

        private static bool IsCallTo(CodeInstruction c, MethodInfo m)
        {
            if (c == null || m == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            return SameMethod(c.operand as MethodBase, m);
        }

        // 按名字 + 声明类型名 + 逐形参类型比对：IL 里的被调者可能是 MemberRef，
        // 其 MetadataToken 与 MethodInfo 的 MethodDef token 不在同一编号空间，绝不比裸数值。
        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            Type da = a.DeclaringType;
            Type db = b.DeclaringType;
            if (da == null || db == null) return false;
            if (da.Name != db.Name) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        private static bool IsCellRectEnumeratorMoveNext(CodeInstruction c)
        {
            if (c == null || (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt)) return false;
            MethodBase m = c.operand as MethodBase;
            if (m == null || m.Name != "MoveNext") return false;
            Type dt = m.DeclaringType;
            return dt != null && dt.Name.StartsWith("Enumerator", StringComparison.Ordinal);
        }

        private static bool IsLocalLoad(CodeInstruction c)
        {
            return c != null && (c.opcode == OpCodes.Ldloc_S || c.opcode == OpCodes.Ldloc);
        }

        private static bool IsArgLoad(CodeInstruction c)
        {
            return c != null && (c.opcode == OpCodes.Ldarg_S || c.opcode == OpCodes.Ldarg);
        }

        private static bool HasLabelsOrBlocks(CodeInstruction c)
        {
            if (c == null) return true;
            if (c.labels != null && c.labels.Count > 0) return true;
            if (c.blocks != null && c.blocks.Count > 0) return true;
            return false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9069 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (placeWorkerType == null)
                return "G9069 目标类型缺失：RimWorld.PlaceWorker_MonumentMarker";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9069 目标方法缺失：PlaceWorker_MonumentMarker::AllowsPlacing(BuildableDef,IntVec3,Rot4,Map,Thing,Thing)";
            if (t.DeclaringType != placeWorkerType)
                return "G9069 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9069 目标极性错误：1.7 实测 AllowsPlacing 为实例方法（mdStatic=False），须用 __instance";
            if (t.ReturnType != typeof(AcceptanceReport))
                return "G9069 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 Verse.AcceptanceReport";

            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 6)
                return "G9069 目标形参数=" + ps.Length + "，1.7 实测 6";
            if (ps[0].ParameterType != typeof(BuildableDef) || ps[0].Name != "checkingDef")
                return "G9069 形参0 异常：要求 Verse.BuildableDef checkingDef";
            if (ps[1].ParameterType != typeof(IntVec3) || ps[1].Name != "loc")
                return "G9069 形参1 异常：要求 Verse.IntVec3 loc";
            if (ps[2].ParameterType != typeof(Rot4) || ps[2].Name != "rot")
                return "G9069 形参2 异常：要求 Verse.Rot4 rot";
            if (ps[3].ParameterType != typeof(Map) || ps[3].Name != "map")
                return "G9069 形参3 异常：要求 Verse.Map map";
            if (ps[4].ParameterType != typeof(Thing) || ps[4].Name != "thingToIgnore")
                return "G9069 形参4 异常：要求 Verse.Thing thingToIgnore";
            if (ps[5].ParameterType != typeof(Thing) || ps[5].Name != "thing")
                return "G9069 形参5 异常：要求 Verse.Thing thing";

            MethodInfo ib = inlineBounds;
            if (ib == null)
                return "G9069 反射成员缺失：Verse.GenGrid::InBounds(IntVec3, Map)";
            if (!ib.IsStatic)
                return "G9069 GenGrid::InBounds 极性错误：1.7 实测为静态方法";
            ParameterInfo[] ips = ib.GetParameters();
            if (ips.Length != 2 || ips[0].ParameterType != typeof(IntVec3) || ips[1].ParameterType != typeof(Map))
                return "G9069 GenGrid::InBounds 签名异常：要求 (Verse.IntVec3, Verse.Map)";

            FieldInfo cf = callsField;
            if (cf == null) return "G9069 内部计数字段缺失：Calls";
            if (!cf.IsStatic) return "G9069 Calls 必须为静态字段";
            if (!cf.IsPublic) return "G9069 Calls 必须为 public：注入进宿主方法体的 ldsfld/stsfld 会撞可见性检查";
            if (cf.FieldType != typeof(int)) return "G9069 Calls 类型异常：" + cf.FieldType.FullName;

            MethodInfo tr = AccessTools.Method(typeof(G9069), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9069 Transpiler 方法签名异常";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9069 锚点：AllowsPlacing codeSize=" + cs + "，1.7 实测 " + TargetCodeSize
                     + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9069 锚点：AllowsPlacing 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int nobj = S062IlScan.CountOp(t, "newobj");
            if (nobj != TargetNewobj)
                return "G9069 锚点：newobj=" + nobj + "，1.7 实测 " + TargetNewobj;
            int gIn = S062IlScan.CountCall(t, "InBounds", "GenGrid");
            if (gIn != TargetGenGridInBounds)
                return "G9069 锚点：GenGrid::InBounds=" + gIn + "，1.7 实测 " + TargetGenGridInBounds;
            int rIn = S062IlScan.CountCall(t, "InBounds", "CellRect");
            if (rIn != TargetCellRectInBounds)
                return "G9069 锚点：CellRect::InBounds=" + rIn + "，1.7 实测 " + TargetCellRectInBounds;
            int mvb = S062IlScan.CountCall(t, "MovedBy", "CellRect");
            if (mvb != TargetMovedBy)
                return "G9069 锚点：CellRect::MovedBy=" + mvb + "，1.7 实测 " + TargetMovedBy;
            int orect = S062IlScan.CountCall(t, "get_OccupiedRect", "SketchEntity");
            if (orect != TargetEntityOccupiedRect)
                return "G9069 锚点：SketchEntity::get_OccupiedRect=" + orect + "，1.7 实测 " + TargetEntityOccupiedRect;
            int fmb = S062IlScan.CountCall(t, "FindMyBlueprint", "MonumentMarker");
            if (fmb != TargetFindMyBlueprint)
                return "G9069 锚点：MonumentMarker::FindMyBlueprint=" + fmb + "，1.7 实测 " + TargetFindMyBlueprint;
            int gfb = S062IlScan.CountCall(t, "GetFirstBuilding", "GridsUtility");
            if (gfb != TargetGetFirstBuilding)
                return "G9069 锚点：GridsUtility::GetFirstBuilding=" + gfb + "，1.7 实测 " + TargetGetFirstBuilding;
            int gab = S062IlScan.CountCall(t, "GetFirstAdjacentBuilding", "MonumentMarkerUtility");
            if (gab != TargetAdjacentBuilding)
                return "G9069 锚点：MonumentMarkerUtility::GetFirstAdjacentBuilding=" + gab + "，1.7 实测 " + TargetAdjacentBuilding;
            int cont = S062IlScan.CountCall(t, "Contains", "List");
            if (cont != TargetThingListContains)
                return "G9069 锚点：List::Contains=" + cont + "，1.7 实测 " + TargetThingListContains;
            
            //   现场实跑得 0 -> 新断言 CountField(t,"tmpMonumentThings","PlaceWorker_MonumentMarker")==10
            
            
            int tmp = S062IlScan.CountField(t, "tmpMonumentThings", "PlaceWorker_MonumentMarker");
            if (tmp != TargetTmpThingsAccess)
                return "G9069 锚点：tmpMonumentThings 访问=" + tmp + "，1.7 实测 " + TargetTmpThingsAccess;
            int sk = S062IlScan.CountField(t, "sketch", "MonumentMarker");
            if (sk != TargetSketchAccess)
                return "G9069 锚点：sketch 访问=" + sk + "，1.7 实测 " + TargetSketchAccess;

            // ── 结构锚点：逐格复查必须紧跟在 [取格子][取 map] 之后、且由更早的包围盒守卫保护 ──
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9069 锚点：AllowsPlacing IL 解码失败（" + derr + "）";
            int gAt = -1;
            int gHits = 0;
            int rAt = -1;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase callee = decoded[i].Operand as MethodBase;
                if (callee == null || callee.Name != "InBounds") continue;
                if (S062IlScan.TypeIs(callee.DeclaringType, "GenGrid")) { gHits++; gAt = i; }
                else if (S062IlScan.TypeIs(callee.DeclaringType, "CellRect")) { rAt = i; }
            }
            // 同族形态断言：tmpMonumentThings 是只读的 Clear 复用容器，方法体内不得被直接赋值
            
            int tmpWrites = 0;
            for (int i = 0; i < decoded.Count; i++)
            {
                FieldInfo fi = decoded[i].Operand as FieldInfo;
                if (fi == null || fi.Name != "tmpMonumentThings") continue;
                if (!S062IlScan.TypeIs(fi.DeclaringType, "PlaceWorker_MonumentMarker")) continue;
                string fop = decoded[i].Op.Name;
                if (fop == "stsfld" || fop == "stfld") tmpWrites++;
            }
            if (tmpWrites != 0)
                return "G9069 锚点：tmpMonumentThings 被直接赋值 " + tmpWrites + " 次，1.7 实测只读（ldsfld×10、零写）";
            if (gHits != 1)
                return "G9069 锚点：解码后 GenGrid::InBounds 命中=" + gHits + "，要求 1";
            if (rAt < 0 || rAt >= gAt)
                return "G9069 结构前置不成立：包围盒守卫（CellRect::InBounds）不在逐格复查之前，等价性依据失效";
            if (gAt < 2 || gAt + 1 >= decoded.Count)
                return "G9069 锚点：GenGrid::InBounds 位置异常（下标 " + gAt + "）";
            string prev2 = decoded[gAt - 2].Op.Name;
            if (prev2 != "ldloc.s" && prev2 != "ldloc")
                return "G9069 锚点：GenGrid::InBounds 前第二条不是 ldloc（实为 " + prev2 + "）";
            string prev1 = decoded[gAt - 1].Op.Name;
            if (prev1 != "ldarg.s" && prev1 != "ldarg")
                return "G9069 锚点：GenGrid::InBounds 前第一条不是 ldarg（实为 " + prev1 + "）";
            string next1 = decoded[gAt + 1].Op.Name;
            if (next1 != "brfalse.s" && next1 != "brfalse")
                return "G9069 锚点：GenGrid::InBounds 后一条不是 brfalse（实为 " + next1 + "）";

            // ── 负对照：判据必须能 fail，否则是恒真闸 ──────────────────────
            if (AccessTools.Method(typeof(GenGrid), "InBounds",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(int), typeof(int) }) != null)
                return "G9069 负对照失守：编造的重载 GenGrid::InBounds(IntVec3,Map,int,int) 竟然存在（判据空转）";
            if (AccessTools.Method(placeWorkerType, "AllowsPlacingX", new Type[] { typeof(Map) }) != null)
                return "G9069 负对照失守：编造方法 AllowsPlacingX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            rewrites = 0;
            passthru = 0;
            guardedFallbacks = 0;
            Calls = 0;
        }

        public static string Report()
        {
            return "G9069 调用=" + Calls + "｜重写=" + rewrites + "｜放行=" + passthru + "｜故障回落=" + guardedFallbacks;
        }
    }
}
