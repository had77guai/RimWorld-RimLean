// ============================================================================
// G9110 · 星球道路移动成本查询单次取值


//   ExactKey: Assembly-CSharp::RimWorld.Planet.WorldGrid::
//             GetRoadMovementDifficultyMultiplier(RimWorld.Planet.PlanetTile,

//



//   返回 System.Single · 形参（Param 表逐字）：fromTile(PlanetTile) · toTile(PlanetTile)
//                                            · explanation(StringBuilder)


//   ⚠️订正：局部变量数 旧值「3」→ 新值「4」→ 依据：当前方法体元数据实读（插值处理器占第 4 个槽，










//

//   循环体每轮重新取 roads.Count，命中时又对同一元素取两次 roads[i]。这两笔都是纯读：
//   循环体内除它们之外只有字段读与 PlanetTile::op_Equality（纯结构比较），没有任何写 roads
//   的调用，也没有用户代码插进来 ⇒ Count 与元素各取一次，结果逐位不变。

//
// ── 机制（Prefix 严苛等价接管；只接管 explanation == null 的热路径）────────────
//   explanation != null ⇒ 立刻 return true，UI 拼串路径完全交还原生，逐字不变。
//   explanation == null ⇒ 按原体逐句重放，只把上述重复纯读收敛成单次，写 __result 后

//
// ── 严格等价性论证（6 维零差异）────────────────────────────────────────────
//   1 返回倍率：命中即 roads[i].road.movementCostMultiplier，未命中即 1f；与原体同值同点。
//   2 相邻格选择：!toTile.Valid 时调 FindMostReasonableAdjacentTileForDisplayedPathCost(fromTile)





//   另：List 在循环体内不会被改写，故 Count 快照与逐轮重读等价（中间无用户代码）。
//
// ── 部分覆盖自审 ───────────────────────────────────────────────────────────
//   只消掉「重复纯读」，没有消除 explanation 分支的插值串分配：要消它必须改写
//   TaggedString 的格式化路径，无宿主源码时无法证明逐字等价 ⇒ 如实不做，不凑数。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一 / 声明类型 / 实例极性 / 返回类型 / 三形参逐字 /


//   前缀整体 try/catch：异常即 return true 交还原生（此路径从不写 explanation，回落无副作用）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld.Planet;

namespace RimLean
{
    [LeanModule("G9110", "星球道路移动成本查询单次取值", 1, HostGen.V17)]
    public static class G9110
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（734）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 733;

        public const string ContractId = "G9110.VC-RH-WORLD_PLANET_GEN_TRAVERSAL.road-multiplier-single-fetch.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.Planet.WorldGrid::"
            + "GetRoadMovementDifficultyMultiplier(PlanetTile,PlanetTile,StringBuilder)@0x0600E040"
            + "（1.7 实测：实例方法 / codeSize=205 / 77 条指令 / 返回 Single / 4 个局部变量）。"
            + "成本依据（当前版本实读，非转述）：星球道路链按 List 线性扫描找相邻格，循环每轮重读 roads.Count，"
            + "命中时又对同一元素取两次 roads[i]；两者都是纯读，循环体内无任何写 roads 的调用。"
            + "做法：Prefix 只接管 explanation 为 null 的热路径，按原体逐句重放并把 Count 与元素各取一次；"
            + "explanation 非空时一律 return true 交还原生（拼串文本逐字不变）。"
            + "行为严格等价依据：返回倍率值、相邻格选择、道路链命中顺序、explanation 文本、ToStringPercent 格式、"
            + "Rand 调用点、存档字段与主线程执行均与原版一致（单次取值不改变纯读结果，List 在循环内不被改写）。"
            + "安全阀：模块未启用、成员缺失、Validate 未过或任何异常 => return true 走原生路径。"
            + "触发条件：星球路径成本查询 / 检查面板读取道路移动倍率（WARM_TICK）。";

        // ── 锚点常数（2026-12-14 在 Assembly-CSharp.dll 上只读实算）──────────
        private const int TargetCodeSize = 205;
        private const int TargetInsns = 77;
        private const int TargetRet = 3;
        private const int TargetCalls = 10;
        private const int TargetCallvirts = 9;
        private const int TargetLdflds = 4;
        private const int TargetLdcR4 = 2;
        private const int TargetBrtrueS = 2;
        private const int TargetBrfalseS = 2;
        private const int TargetBr = 1;
        private const int TargetBlt = 1;
        private const int TargetBleS = 1;
        private const int TargetNeighborReads = 1;
        private const int TargetRoadReads = 2;
        private const int TargetMultiplierReads = 1;

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static bool resolved;

        // ── 真实运行时读数（Report）──
        private static long hits;
        private static long nativePass;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open
            try
            {
                targetMethod = AccessTools.Method(typeof(WorldGrid), "GetRoadMovementDifficultyMultiplier",
                    new[] { typeof(PlanetTile), typeof(PlanetTile), typeof(StringBuilder) });
                prefixMethod = AccessTools.Method(typeof(G9110), "Prefix", null, null);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                prefixMethod = null;
                if (State != null) State.Reason = "G9110 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：目标方法在此处显式解析后逐个挂载（本类不写 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9110 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9110 目标方法缺失：WorldGrid::GetRoadMovementDifficultyMultiplier(PlanetTile,PlanetTile,StringBuilder)";
            if (t.DeclaringType != typeof(WorldGrid))
                return "G9110 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            // 当前版本 mdStatic=False：实例目标方法，补丁必须用 __instance，不得照抄静态目标方法的 __0/__1。
            if (t.IsStatic)
                return "G9110 目标极性错误：实测 GetRoadMovementDifficultyMultiplier 为实例方法（mdStatic=False），须用 __instance";
            if (t.ReturnType != typeof(float))
                return "G9110 目标返回类型异常：" + t.ReturnType.FullName + "，实测 System.Single";
            ParameterInfo[] tp = t.GetParameters();
            if (tp.Length != 3
                || tp[0].ParameterType != typeof(PlanetTile) || tp[0].Name != "fromTile"
                || tp[1].ParameterType != typeof(PlanetTile) || tp[1].Name != "toTile"
                || tp[2].ParameterType != typeof(StringBuilder) || tp[2].Name != "explanation")
                return "G9110 目标形参形态异常：实测 (PlanetTile fromTile, PlanetTile toTile, StringBuilder explanation)";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9110 锚点：codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主已漂移，本模块自停用）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9110 锚点：指令数=" + ins + "，1.7 实测 " + TargetInsns;
            if (S062IlScan.CountOp(t, "ret") != TargetRet)
                return "G9110 锚点：ret=" + S062IlScan.CountOp(t, "ret") + "，1.7 实测 " + TargetRet;
            if (S062IlScan.CountOp(t, "call") != TargetCalls)
                return "G9110 锚点：call=" + S062IlScan.CountOp(t, "call") + "，1.7 实测 " + TargetCalls;
            if (S062IlScan.CountOp(t, "callvirt") != TargetCallvirts)
                return "G9110 锚点：callvirt=" + S062IlScan.CountOp(t, "callvirt") + "，1.7 实测 " + TargetCallvirts;
            if (S062IlScan.CountOp(t, "ldfld") != TargetLdflds)
                return "G9110 锚点：ldfld=" + S062IlScan.CountOp(t, "ldfld") + "，1.7 实测 " + TargetLdflds;
            if (S062IlScan.CountOp(t, "ldc.r4") != TargetLdcR4)
                return "G9110 锚点：ldc.r4=" + S062IlScan.CountOp(t, "ldc.r4") + "，1.7 实测 " + TargetLdcR4;
            if (S062IlScan.CountOp(t, "brtrue.s") != TargetBrtrueS)
                return "G9110 锚点：brtrue.s=" + S062IlScan.CountOp(t, "brtrue.s") + "，1.7 实测 " + TargetBrtrueS;
            if (S062IlScan.CountOp(t, "brfalse.s") != TargetBrfalseS)
                return "G9110 锚点：brfalse.s=" + S062IlScan.CountOp(t, "brfalse.s") + "，1.7 实测 " + TargetBrfalseS;
            if (S062IlScan.CountOp(t, "br") != TargetBr)
                return "G9110 锚点：br=" + S062IlScan.CountOp(t, "br") + "，1.7 实测 " + TargetBr;
            if (S062IlScan.CountOp(t, "blt") != TargetBlt)
                return "G9110 锚点：blt=" + S062IlScan.CountOp(t, "blt") + "，1.7 实测 " + TargetBlt;
            if (S062IlScan.CountOp(t, "ble.s") != TargetBleS)
                return "G9110 锚点：ble.s=" + S062IlScan.CountOp(t, "ble.s") + "，1.7 实测 " + TargetBleS;
            if (S062IlScan.CountField(t, "neighbor", "RoadLink") != TargetNeighborReads)
                return "G9110 锚点：RoadLink::neighbor 读取=" + S062IlScan.CountField(t, "neighbor", "RoadLink") + "，1.7 实测 " + TargetNeighborReads;
            if (S062IlScan.CountField(t, "road", "RoadLink") != TargetRoadReads)
                return "G9110 锚点：RoadLink::road 读取=" + S062IlScan.CountField(t, "road", "RoadLink") + "，1.7 实测 " + TargetRoadReads;
            if (S062IlScan.CountField(t, "movementCostMultiplier", "RoadDef") != TargetMultiplierReads)
                return "G9110 锚点：RoadDef::movementCostMultiplier 读取=" + S062IlScan.CountField(t, "movementCostMultiplier", "RoadDef") + "，1.7 实测 " + TargetMultiplierReads;

            // ── 结构锚点（自校准）──
            
            
            
            //      后一条必为 RoadLink 字段读；
            //   ③ 取值点总数必须与 RoadLink 字段读总数相等（每个字段读都紧跟在一次取值之后）。
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9110 锚点：IL 解码失败（" + derr + "）";
            if (decoded.Count == 0)
                return "G9110 锚点：解码出 0 条指令";
            S062IlScan.Ins last = decoded[decoded.Count - 1];
            if (!IsOp(last, OpCodes.Ret) || last.Offset != cs - 1)
                return "G9110 锚点：末条指令不是落在 codeSize-1 的 ret（实际 " + last.Op.Name + " @" + last.Offset + "，codeSize=" + cs + "）";
            int itemSites = 0, linkFieldReads = 0, badShape = 0;
            for (int i = 0; i < decoded.Count; i++)
            {
                if (IsRoadLinkFieldRead(decoded[i])) linkFieldReads++;
                if (!IsListGetItem(decoded[i])) continue;
                itemSites++;
                if (i < 2 || i + 1 >= decoded.Count) { badShape++; continue; }
                if (!IsOp(decoded[i - 2], OpCodes.Ldloc_0) || !IsOp(decoded[i - 1], OpCodes.Ldloc_1)) { badShape++; continue; }
                if (!IsRoadLinkFieldRead(decoded[i + 1])) badShape++;
            }
            if (itemSites == 0)
                return "G9110 锚点：方法体内找不到任何 List 元素取值点（目标形态已变）";
            if (badShape != 0)
                return "G9110 锚点：List 元素取值点前后指令形态异常 " + badShape + " 处（期望前置 ldloc.0+ldloc.1、后继 RoadLink 字段读）";
            if (itemSites != linkFieldReads)
                return "G9110 锚点：List 元素取值点=" + itemSites + " 与 RoadLink 字段读=" + linkFieldReads + " 不配对";

            MethodBody body = t.GetMethodBody();
            if (body == null)
                return "G9110 锚点：目标方法无 IL 方法体";
            // 局部变量（自校准）：不写死总数，只断言前缀逻辑真正依赖的结构性质——
            
            IList<LocalVariableInfo> lv = body.LocalVariables;
            if (lv == null || lv.Count < 3)
                return "G9110 锚点：局部变量不足 3 个（实际 " + (lv == null ? -1 : lv.Count) + "），前缀依赖 roads/index/multiplier 三槽";
            if (!lv[0].LocalType.IsGenericType || lv[0].LocalType.GetGenericTypeDefinition() != typeof(List<>))
                return "G9110 锚点：局部变量 0 不是 List<T>（实际 " + lv[0].LocalType.Name + "）";
            if (lv[1].LocalType != typeof(int))
                return "G9110 锚点：局部变量 1 不是 Int32（实际 " + lv[1].LocalType.Name + "）";
            if (lv[2].LocalType != typeof(float))
                return "G9110 锚点：局部变量 2 不是 Single（实际 " + lv[2].LocalType.Name + "）";
            for (int i = 3; i < lv.Count; i++)
                if (!lv[i].LocalType.IsValueType)
                    return "G9110 锚点：第 " + i + " 个局部变量是引用类型 " + lv[i].LocalType.Name + "，可能别名 roads，单次取值等价性前提不成立";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != TargetCodeSize)
                return "G9110 锚点：IL 字节长度=" + (il == null ? -1 : il.Length) + "，1.7 实测 " + TargetCodeSize;
            if (il[0x15] != 0x22 || BitConverter.ToSingle(il, 0x16) != 1f)
                return "G9110 锚点：IL 的内联常量已漂移（期望 ldc.r4 1.0f）";
            if (il[0xc7] != 0x22 || BitConverter.ToSingle(il, 0xc8) != 1f)
                return "G9110 锚点：IL 的内联常量已漂移（期望 ldc.r4 1.0f）";
            if (il[0x2b] != 0x10 || il[0x2c] != 0x02)
                return "G9110 锚点：IL 不再是 starg.s toTile（相邻格回写形态已漂移）";
            int backRel = BitConverter.ToInt32(il, 0xc3);
            if (il[0xc2] != 0x3f || 0xc7 + backRel != 0x34)
                return "G9110 锚点：回边形态已漂移（期望 IL blt → IL，实测相对量 " + backRel + "）";

            // ── 负对照：判据必须能失败，否则是恒真闸 ──
            try
            {
                if (AccessTools.Method(typeof(WorldGrid), "GetRoadMovementDifficultyMultiplierX",
                        new[] { typeof(PlanetTile), typeof(PlanetTile), typeof(StringBuilder) }) != null)
                    return "G9110 负对照失守：编造方法竟然存在（判据空转）";
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9110", e); }

            // ── Prefix 签名：形参名与类型逐字（Harmony 按名绑定，名字不符会静默挂 0 个）──
            MethodInfo pre = prefixMethod;
            if (pre == null || !pre.IsStatic)
                return "G9110 Prefix 方法缺失或非静态";
            if (pre.ReturnType != typeof(bool))
                return "G9110 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 5
                || pp[0].ParameterType != typeof(WorldGrid) || pp[0].Name != "__instance"
                || pp[1].ParameterType != typeof(PlanetTile) || pp[1].Name != "fromTile"
                || pp[2].ParameterType != typeof(PlanetTile) || pp[2].Name != "toTile"
                || pp[3].ParameterType != typeof(StringBuilder) || pp[3].Name != "explanation"
                || pp[4].ParameterType != typeof(float).MakeByRefType() || pp[4].Name != "__result")
                return "G9110 Prefix 形参形态异常：要求 (WorldGrid __instance, PlanetTile fromTile, PlanetTile toTile, StringBuilder explanation, ref float __result)";
            return null;
        }

        /// <summary>
        /// 只接管 explanation == null 的热路径：按原体逐句重放，把 List 的 Count 与元素
        /// 由「每轮重读 / 同元素取两次」收敛为单次取值（纯读，结果逐位不变）。
        /// explanation 非空、模块未启用或任何异常 ⇒ return true 交还原生。
        /// </summary>
        private static bool Prefix(WorldGrid __instance, PlanetTile fromTile, PlanetTile toTile,
                                   StringBuilder explanation, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (explanation != null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                nativePass++;
                return true;
            }
            try
            {
                var roads = ((SurfaceTile)__instance[fromTile]).Roads;
                if (roads == null)
                {
                    __result = 1f;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (!toTile.Valid)
                    toTile = __instance.FindMostReasonableAdjacentTileForDisplayedPathCost(fromTile);
                int count = roads.Count;
                for (int i = 0; i < count; i++)
                {
                    var link = roads[i];
                    if (link.neighbor == toTile)
                    {
                        __result = link.road.movementCostMultiplier;
                        if (meter) ModuleProbe.Hit(Slot);
                        hits++;
                        return false;
                    }
                }
                __result = 1f;
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9110", e);
                guardedFallbacks++;
                return true;
            }
        }

        private static bool IsOp(S062IlScan.Ins ins, OpCode want)
        {
            return ins != null && ins.Op.Value == want.Value;
        }

        private static bool IsListGetItem(S062IlScan.Ins ins)
        {
            MethodBase callee = ins == null ? null : ins.Operand as MethodBase;
            return callee != null && callee.Name == "get_Item" && S062IlScan.TypeIs(callee.DeclaringType, "List");
        }

        private static bool IsRoadLinkFieldRead(S062IlScan.Ins ins)
        {
            FieldInfo f = ins == null ? null : ins.Operand as FieldInfo;
            return f != null && S062IlScan.TypeIs(f.DeclaringType, "RoadLink");
        }

        public static void Clear()
        {
            hits = 0;
            nativePass = 0;
            guardedFallbacks = 0;
        }

        public static string Report()
        {
            return "G9110 接管=" + hits + "｜原生放行(explanation非空)=" + nativePass
                 + "｜回退=" + guardedFallbacks + "｜目标数=" + Targets().Length;
        }
    }
}
