// ============================================================================
// G9221 · RoadDefGenStep_Place::Place(Map, IntVec3, TerrainDef, IntVec3, GenStep_Roads.DistanceElement[,])
//   道路放置：邻格距离场取值与地形查询在单格检查内去重，地形写点后立即失效缓存
//   调用频率：冷启动期（地图生成阶段）

//   ExactKey: Assembly-CSharp::RimWorld.RoadDefGenStep_Place::
//             Place(Verse.Map,Verse.IntVec3,Verse.TerrainDef,Verse.IntVec3,

//


//   形参: (1) Verse.Map map (2) Verse.IntVec3 position (3) Verse.TerrainDef rockDef
//         (4) Verse.IntVec3 origin (5) RimWorld.GenStep_Roads+DistanceElement[,] distance
//   返回 void · codeSize 854 · 307 条指令 · fat 方法头 12 字节
//   嵌套类型 DistanceElement 当前为 tdNestedPublic + 四个 fdPublic 字段（fromRoad/alongPath/touched/origin），
//   故本模块可直接在 C# 里写它的类型名，无需反射取字段。
//






//   ⇒ 跨写点的缓存必然陈旧：缓存只允许落在相邻读写之间，写点之后一律失效重取。
//   ⇒ 本模块的做法：每个地形写点之后插入一次失效调用，缓存键＝(Map 身份, 格坐标)，
//     因此「写后重取」是结构保证，而不是靠人工记住顺序。
//
// ---- 成本本体 ---------------------------------------------------------------
//   4 邻格循环（i<4，每次 Place 都跑）内，同一格 c 的 distance[c.x,c.z] 被取值三次

//   （两次边界检查 + 乘法）；GridsUtility::GetTerrain(c, map) 同样被调两次。
//   两次取值之间只有只读调用（CanBuildOnTerrain / Evaluate），无任何写点。
//
// ---- 机制 -------------------------------------------------------------------
//   Transpiler 逐指令做三类改写（全部是就地替换，不新增局部变量、不重排控制流）：


//     ② call GridsUtility::GetTerrain  ⇒ call CachedTerrain(c, map)（单格缓存，键含 Map 身份）
//     ③ 每个地形写点（SetTerrain / SetFoundation / Bulldoze::Place / PlaceWorker）之后
//        插入 call InvalidateTerrain()（无参无栈效应），保证写后重取。
//   Prefix/Postfix 在调用前后清空缓存，使缓存生命期严格限定在单次 Place 之内。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 纯读与被调者一致：缓存 getter 只在首次取值时执行原表达式（distance[c.x,c.z] / GetTerrain），
//     命中时返回同一数组元素 / 同一地形对象的副本值；两者都是只读查询（不写宿主、不消耗 Rand）。
//   2 键完整：数组缓存键含 (数组身份, 格坐标)，地形缓存键含 (Map 身份, 格坐标)；身份不符即重取，
//     不会把另一个数组/地图的值当成当前的。
//   3 失效完备：方法内所有可能改地形的调用之后都插入了失效；跨调用由 Prefix/Postfix 清空。
//   4 空值与越界：数组为 null 或坐标越界时，原表达式与本模块的首次取值执行同一句，
//     抛出同型异常于同一点（缓存 getter 内不吞异常）。
//   5 形态闸：只有逐字匹配上述指令序列（且被吞掉的指令不是任何分支/异常块目标）才改写，
//     否则原样保留 ⇒ 宿主漂移时退化为未改写而不是改错。
//   6 不新增局部变量、不 new Label、不 yield，故不触碰分支目标与异常块边界。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   只消除同格重复的二维数组取值与 GetTerrain 查询；CanBuildOnTerrain、曲线求值、

//   实读实为两个不同实参（c 与 origin），不构成同参重复，故不缓存、也不改写。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9221", "道路放置：邻格距离场与地形查询单格去重，地形写点后立即失效", 1, HostGen.V17)]
    public static class G9221
    {
        public static ModuleState State;
        private const int Slot = 603;

        public const string ContractId = "G9221.VC-RH-MAPGEN_STEP_CELL_SCAN.roadplace-dedup.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.RoadDefGenStep_Place::Place(Verse.Map,Verse.IntVec3,Verse.TerrainDef,Verse.IntVec3,RimWorld.GenStep_Roads+DistanceElement[,])@0x060077D2"
            + "（1.7 实测：实例方法 mdStatic=False / 返回 void / codeSize 854 / 307 条指令 / 形参 map、position、rockDef、origin、distance）。"
            + "消除的成本：4 邻格循环内同一格的 distance[c.x,c.z] 被取值三次（fromRoad 一次、origin 两次）、GridsUtility::GetTerrain(c,map) 被调两次，其间只有只读调用、无写点。"
            + "做法：转译器把重复取值序列换成单格缓存 getter（键含数组/Map 身份），并在每个地形写点之后插入一次缓存失效。"
            + "行为严格等价依据：缓存只跳过同格同源的重复只读查询，首次取值仍执行原表达式；键含身份，身份不符即重取；写点后失效，跨调用由 Prefix/Postfix 清空；空值与越界在原表达式上抛出同型异常。"
            + "安全阀：宿主形态漂移、指令序列不逐字匹配、锚点自校准失败或转译器异常时一律原样返回指令（等于未打补丁）。"
            + "触发条件：地图生成期道路逐格铺设。";

        private static MethodInfo targetMethod;
        private static Type distanceElementType;
        private static MethodInfo fromRoadMethod;
        private static MethodInfo originMethod;
        private static MethodInfo cachedTerrainMethod;
        private static MethodInfo invalidateMethod;
        private static int distanceArgIndex = -1;
        private static bool resolved;

        // 单次调用内的缓存（按线程隔离）。全部无初始化器：不触碰运行态。
        [ThreadStatic] private static GenStep_Roads.DistanceElement elem;
        [ThreadStatic] private static GenStep_Roads.DistanceElement[,] elemArr;
        [ThreadStatic] private static IntVec3 elemCell;
        [ThreadStatic] private static bool elemReady;
        [ThreadStatic] private static TerrainDef terrainValue;
        [ThreadStatic] private static IntVec3 terrainCell;
        [ThreadStatic] private static Map terrainMap;
        [ThreadStatic] private static bool terrainReady;

        // 诊断读数（不参与行为）
        private static long elemHits;
        private static long elemMisses;
        private static long terrainHits;
        private static long terrainMisses;
        private static long invalidations;
        private static long guardedFallbacks;
        private static int addressSites;
        private static int terrainSites;
        private static int insertedInvalidations;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open
            try
            {
                distanceElementType = AccessTools.Inner(typeof(GenStep_Roads), "DistanceElement");
                if (distanceElementType == null) return;
                targetMethod = AccessTools.Method(typeof(RoadDefGenStep_Place), "Place",
                    new Type[] { typeof(Map), typeof(IntVec3), typeof(TerrainDef), typeof(IntVec3),
                                 distanceElementType.MakeArrayType(2) }, null);
                fromRoadMethod = AccessTools.Method(typeof(G9221), "FromRoad",
                    new Type[] { distanceElementType.MakeArrayType(2), typeof(IntVec3) }, null);
                originMethod = AccessTools.Method(typeof(G9221), "Origin",
                    new Type[] { distanceElementType.MakeArrayType(2), typeof(IntVec3) }, null);
                cachedTerrainMethod = AccessTools.Method(typeof(G9221), "CachedTerrain",
                    new Type[] { typeof(IntVec3), typeof(Map) }, null);
                invalidateMethod = AccessTools.Method(typeof(G9221), "InvalidateTerrain", Type.EmptyTypes, null);
                if (targetMethod != null)
                {
                    ParameterInfo[] ps = targetMethod.GetParameters();
                    for (int i = 0; i < ps.Length; i++)
                        if (ps[i].Name == "distance") distanceArgIndex = i + (targetMethod.IsStatic ? 0 : 1);
                }
            }
            catch (Exception)
            {
                targetMethod = null;
                distanceElementType = null;
                fromRoadMethod = null;
                originMethod = null;
                cachedTerrainMethod = null;
                invalidateMethod = null;
                distanceArgIndex = -1;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 显式 Install(Harmony) 手动逐靶挂载（Core 分派优先走它）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9221), "Prefix", null, null);
            MethodInfo post = AccessTools.Method(typeof(G9221), "Postfix", null, null);
            MethodInfo trans = AccessTools.Method(typeof(G9221), "Transpiler", null, null);
            if (trans == null) return;
            harmony.Patch(targetMethod,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post),
                transpiler: new HarmonyMethod(trans));
        }

        // 单格缓存：数组元素只读，命中即返回同一元素的副本字段。
        private static void Prime(GenStep_Roads.DistanceElement[,] arr, IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { elem = arr[c.x, c.z]; if (meter) ModuleProbe.Fallback(Slot); return; } // 禁用态：直取，不缓存
            if (elemReady && ReferenceEquals(arr, elemArr) && c.x == elemCell.x && c.z == elemCell.z)
            {
                elemHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return;
            }
            elem = arr[c.x, c.z]; // arr 为 null 或越界：与原调用点同点抛同型异常
            elemArr = arr;
            elemCell = c;
            elemReady = true;
            elemMisses++;
            if (meter) ModuleProbe.Miss(Slot);
        }

        private static float FromRoad(GenStep_Roads.DistanceElement[,] arr, IntVec3 c)
        {
            Prime(arr, c);
            return elem.fromRoad;
        }

        private static IntVec3 Origin(GenStep_Roads.DistanceElement[,] arr, IntVec3 c)
        {
            Prime(arr, c);
            return elem.origin;
        }

        private static TerrainDef CachedTerrain(IntVec3 c, Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return GridsUtility.GetTerrain(c, map); } // 禁用态：直取，不缓存
            if (terrainReady && ReferenceEquals(map, terrainMap) && c.x == terrainCell.x && c.z == terrainCell.z)
            {
                terrainHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return terrainValue;
            }
            TerrainDef v = GridsUtility.GetTerrain(c, map);
            terrainMap = map;
            terrainCell = c;
            terrainValue = v;
            terrainReady = true;
            terrainMisses++;
            if (meter) ModuleProbe.Miss(Slot);
            return v;
        }

        private static void InvalidateTerrain()
        {
            terrainReady = false;
            terrainMap = null;
            invalidations++;
        }

        [HarmonyPrefix]
        private static void Prefix()
        {
            elemReady = false;
            elemArr = null;
            terrainReady = false;
            terrainMap = null;
        }

        [HarmonyPostfix]
        private static void Postfix()
        {
            elemReady = false;
            elemArr = null;
            terrainReady = false;
            terrainMap = null;
        }

        private static CodeInstruction Clone(CodeInstruction src, OpCode op, object operand)
        {
            CodeInstruction ni = new CodeInstruction(op, operand);
            ni.labels.AddRange(src.labels);
            ni.blocks.AddRange(src.blocks);
            return ni;
        }

        private static bool IsLdfld(CodeInstruction ci, string fieldName, Type declType)
        {
            FieldInfo f = ci.operand as FieldInfo;
            return ci.opcode == OpCodes.Ldfld && f != null && f.Name == fieldName && f.DeclaringType == declType;
        }

        private static bool TryLdloc(CodeInstruction ci, out int idx)
        {
            idx = -1;
            if (ci.opcode == OpCodes.Ldloc_0) { idx = 0; return true; }
            if (ci.opcode == OpCodes.Ldloc_1) { idx = 1; return true; }
            if (ci.opcode == OpCodes.Ldloc_2) { idx = 2; return true; }
            if (ci.opcode == OpCodes.Ldloc_3) { idx = 3; return true; }
            if (ci.opcode == OpCodes.Ldloc_S || ci.opcode == OpCodes.Ldloc)
            {
                object o = ci.operand;
                if (o is LocalBuilder) { idx = ((LocalBuilder)o).LocalIndex; return true; }
                if (o is byte) { idx = (byte)o; return true; }
                if (o is sbyte) { idx = (sbyte)o; return true; }
                if (o is int) { idx = (int)o; return true; }
            }
            return false;
        }

        
        // helper 收到的就是栈上那个真实数组，且缓存键含数组身份（ReferenceEquals），
        // 取错数组也只会退化成未命中、不会返回错值。故当解码器未保留短格式操作数
        // （S062IlScan 只保存 InlineMethod/Field/Type/String/Tok，ShortInlineVar 为 null）时，
        // 按 opcode 形态放行；操作数可用时仍严格要求它就是 distance 对应的实参序号。
        private static bool IsLdarg(CodeInstruction ci, int idx)
        {
            if (idx < 0) return false;
            if (ci.opcode == OpCodes.Ldarg_0) return idx == 0;
            if (ci.opcode == OpCodes.Ldarg_1) return idx == 1;
            if (ci.opcode == OpCodes.Ldarg_2) return idx == 2;
            if (ci.opcode == OpCodes.Ldarg_3) return idx == 3;
            if (ci.opcode == OpCodes.Ldarg_S || ci.opcode == OpCodes.Ldarg)
            {
                object o = ci.operand;
                if (o == null) return true;
                if (o is byte) return (byte)o == idx;
                if (o is sbyte) return (sbyte)o == idx;
                if (o is int) return (int)o == idx;
                return false;
            }
            return false;
        }

        // 形态①：同一格的二维数组取值序列（含随后读取的字段）。只有逐字匹配才改写。
        private static bool TryMatchAddress(List<CodeInstruction> list, int i, out MethodInfo helper, out int consumed)
        {
            helper = null; consumed = 0;
            if (i + 6 >= list.Count) return false;
            int k, k2;
            if (!IsLdarg(list[i], distanceArgIndex)) return false;
            if (!TryLdloc(list[i + 1], out k)) return false;
            if (!IsLdfld(list[i + 2], "x", typeof(IntVec3))) return false;
            if (!TryLdloc(list[i + 3], out k2) || k2 != k) return false;
            if (!IsLdfld(list[i + 4], "z", typeof(IntVec3))) return false;
            MethodInfo addr = list[i + 5].operand as MethodInfo;
            if (list[i + 5].opcode != OpCodes.Call || addr == null || addr.Name != "Address") return false;
            if (addr.DeclaringType == null || !addr.DeclaringType.IsArray) return false;
            FieldInfo fld = list[i + 6].operand as FieldInfo;
            if (list[i + 6].opcode != OpCodes.Ldfld || fld == null || fld.DeclaringType != distanceElementType) return false;
            if (fld.Name == "fromRoad") helper = fromRoadMethod;
            else if (fld.Name == "origin") helper = originMethod;
            else return false;
            if (helper == null) return false;
            
            // 任何被吞指令若带分支标签或异常块边界，改写就会破坏控制流 ⇒ 放弃改写。
            for (int j = 2; j <= 6; j++)
            {
                if (list[i + j].labels.Count > 0 || list[i + j].blocks.Count > 0) return false;
            }
            consumed = 7;
            return true;
        }

        private static bool IsTerrainWrite(MethodInfo m)
        {
            if (m == null || m.DeclaringType == null) return false;
            string tn = m.DeclaringType.Name;
            if (m.Name == "SetTerrain" || m.Name == "SetFoundation") return tn == "TerrainGrid";
            if (m.Name == "Place") return tn == "RoadDefGenStep_Bulldoze";
            if (m.Name == "PlaceWorker") return tn == "RoadDefGenStep_DryWithFallback";
            return false;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                addressSites = 0;
                terrainSites = 0;
                insertedInvalidations = 0;
                if (fromRoadMethod == null || originMethod == null || cachedTerrainMethod == null || invalidateMethod == null)
                    return original;
                List<CodeInstruction> work = new List<CodeInstruction>(original.Count);
                int nAddr = 0, nTerr = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    MethodInfo helper;
                    int consumed;
                    if (TryMatchAddress(original, i, out helper, out consumed))
                    {
                        
                        
                        work.Add(original[i]);
                        work.Add(original[i + 1]);
                        work.Add(new CodeInstruction(OpCodes.Call, helper));
                        i += consumed - 1;
                        nAddr++;
                        continue;
                    }
                    CodeInstruction ci = original[i];
                    MethodInfo callee = ci.operand as MethodInfo;
                    if (ci.opcode == OpCodes.Call && callee != null && callee.Name == "GetTerrain"
                        && callee.DeclaringType != null && callee.DeclaringType.Name == "GridsUtility")
                    {
                        work.Add(Clone(ci, OpCodes.Call, cachedTerrainMethod));
                        nTerr++;
                        continue;
                    }
                    work.Add(ci);
                    if (IsTerrainWrite(callee))
                    {
                        work.Add(new CodeInstruction(OpCodes.Call, invalidateMethod));
                        insertedInvalidations++;
                    }
                }
                addressSites = nAddr;
                terrainSites = nTerr;
                return work;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9221", e);
                return original;
            }
        }

        private static Type ParamType(MethodInfo m, string name)
        {
            if (m == null) return null;
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++) if (ps[i].Name == name) return ps[i].ParameterType;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9221 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9221 目标方法缺失：RoadDefGenStep_Place::Place(Map, IntVec3, TerrainDef, IntVec3, DistanceElement[,])";
            if (t.DeclaringType != typeof(RoadDefGenStep_Place))
                return "G9221 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9221 目标极性错误：实测 Place 为实例方法（mdStatic=False）";
            if (t.ReturnType != typeof(void))
                return "G9221 目标返回类型异常：" + t.ReturnType.FullName + "，实测 void";
            if (distanceElementType == null)
                return "G9221 嵌套类型缺失：GenStep_Roads+DistanceElement";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 5
                || ps[0].ParameterType != typeof(Map)
                || ps[1].ParameterType != typeof(IntVec3)
                || ps[2].ParameterType != typeof(TerrainDef)
                || ps[3].ParameterType != typeof(IntVec3)
                || ps[4].ParameterType != distanceElementType.MakeArrayType(2))
                return "G9221 目标形参异常：要求 (Map, IntVec3, TerrainDef, IntVec3, DistanceElement[,])";
            if (ps[0].Name != "map" || ps[1].Name != "position" || ps[2].Name != "rockDef"
                || ps[3].Name != "origin" || ps[4].Name != "distance")
                return "G9221 形参名异常：" + ps[0].Name + "," + ps[1].Name + "," + ps[2].Name + "," + ps[3].Name + "," + ps[4].Name;
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9221 目标不在 Assembly-CSharp.dll";
            if (distanceArgIndex < 0)
                return "G9221 形参定位失败：distance 的 IL 实参序号未解析";

            
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9221 锚点失败：Place 方法体不可解码 " + err;
            int addressCalls = 0, getTerrainCalls = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodInfo callee = ins[i].Operand as MethodInfo;
                if (callee == null || callee.DeclaringType == null) continue;
                if (callee.Name == "Address" && callee.DeclaringType.IsArray) addressCalls++;
                else if (callee.Name == "GetTerrain" && callee.DeclaringType.Name == "GridsUtility") getTerrainCalls++;
            }
            if (addressCalls == 0)
                return "G9221 锚点失败：方法体内已无二维数组 Address 取值点（缓存对象消失，模块等于空转）";
            if (getTerrainCalls == 0)
                return "G9221 锚点失败：方法体内已无 GridsUtility::GetTerrain 调用点";
            int nAddr, nTerr, nInv;
            if (!DryRun(ins, out nAddr, out nTerr, out nInv))
                return "G9221 锚点失败：转译器在当前 IL 上抛异常";
            if (nAddr != addressCalls)
                return "G9221 锚点失败：Address 取值点 " + addressCalls + " 处，只有 " + nAddr + " 处符合可改写形态（形态已漂移，缓存不完整）";
            if (nTerr != getTerrainCalls)
                return "G9221 锚点失败：GetTerrain 调用点 " + getTerrainCalls + " 处，只改写 " + nTerr + " 处";
            if (nInv == 0)
                return "G9221 锚点失败：未识别到任何地形写点（缓存无失效点，等价性不成立）";

            // ── Prefix / Postfix / Transpiler 签名 ──
            MethodInfo pre = AccessTools.Method(typeof(G9221), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(void) || pre.GetParameters().Length != 0)
                return "G9221 Prefix 方法签名异常";
            MethodInfo post = AccessTools.Method(typeof(G9221), "Postfix", null, null);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void) || post.GetParameters().Length != 0)
                return "G9221 Postfix 方法签名异常";
            MethodInfo tr = AccessTools.Method(typeof(G9221), "Transpiler", null, null);
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9221 Transpiler 方法签名异常";
            if (ParamType(tr, "instructions") != typeof(IEnumerable<CodeInstruction>))
                return "G9221 Transpiler 形参异常：必须接收指令流";

            // ── 负对照：伪造方法名必须解析不到 ──
            if (AccessTools.Method(typeof(RoadDefGenStep_Place), "Place_G9221_FABRICATED",
                    new Type[] { typeof(Map), typeof(IntVec3), typeof(TerrainDef), typeof(IntVec3), distanceElementType.MakeArrayType(2) }, null) != null)
                return "G9221 负对照失败：伪造方法名被解析到";

            return null;
        }

        // 把真转译器跑在已解码的当前指令上，回读它改写/插入了多少处（不改宿主、不挂补丁）。
        private static bool DryRun(List<S062IlScan.Ins> ins, out int nAddr, out int nTerr, out int nInv)
        {
            nAddr = 0; nTerr = 0; nInv = 0;
            try
            {
                List<CodeInstruction> list = new List<CodeInstruction>(ins.Count);
                for (int i = 0; i < ins.Count; i++) list.Add(new CodeInstruction(ins[i].Op, ins[i].Operand));
                List<CodeInstruction> after = new List<CodeInstruction>(Transpiler(list));
                nAddr = addressSites;
                nTerr = terrainSites;
                nInv = insertedInvalidations;
                return after.Count > 0;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return false;
            }
        }

        public static string Report()
        {
            return "G9221 elemHits=" + elemHits + " elemMisses=" + elemMisses
                + " terrainHits=" + terrainHits + " terrainMisses=" + terrainMisses
                + " invalidations=" + invalidations + " fallbacks=" + guardedFallbacks
                + " addressSites=" + addressSites + " terrainSites=" + terrainSites
                + " targets=" + Targets().Length;
        }
    }
}