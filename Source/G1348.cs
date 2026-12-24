using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**Snow / Sand / FogOfWar 三层纯色刷新对「零覆盖节」无早退**——
    // 整节逐格算完约 289 格的顶点色之后，才以 `disabled = true` 把结果整体丢弃。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…b940d4 / 15,632,896 B；
    
    //    当前 dll 与实读指纹逐锚点一致（codeSize 与指令数一致；
    
    //    GetOriginalInstructions 指令序列 1:1 吻合，总长=codeSize）──
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    //
    
    
    
    
    //
    //   ⇒ 三层的 `enabled` **只能在整个 289 格循环跑完之后**才可知，
    
    //     （本次写入的 Color32 全部丢弃、FinalizeMesh 不调用）。
    //
    // ── 等价性证明（为什么可以提前跳）──
    //   以 Snow 为例（Sand/Fog 同理）。原版逐格计算：
    
    
    
    //   其中 A = GenAdj.AdjacentCellsAndInsideForUV（3×3：自身 + 8 邻），
    
    //   ⇒ **充分条件**：若「节矩形外扩 1 圈」内**所有在界格的深度都 ≤ 0.01**，则
    //       ① 每个 adjValues[i] ≤ 0.01（含越界回退值 = 本格深度，本格在内扩矩形内）；
    //       ② 每个 avg_v ≤ 0.01（算术平均不越过最大值）；
    
    //   本模块只在满足该充分条件时才提前跳，**判据是单向保守的**（宁可少跳，绝不误跳）。
    //   ⚠ NaN：`avg > 0.01` 对 NaN 为假；本判据用 `!(d > 0.01)`，对 NaN 同样判「不覆盖」，
    //     两侧一致。
    
    //     返回 0，本模块判零覆盖并跳过；原版会在未创建的 NativeArray 上取项而抛。
    //     **该差异方向为「不再抛」。**
    //
    // ── 机制（Prefix 复刻零覆盖出口，不改写指令流）──
    //   挂 **Prefix** 于三个 Regenerate()：判据成立时，用与原版**逐条等价**的托管代码补齐
    //   「零覆盖出口」之前的所有步骤（GetSubMesh / 污纹贴图 / 顶点为空则建底盘 /
    //   Clear(Colors) / disabled = true），然后 `return false` 跳过原方法体。
    //   ⇒ **不做任何 IL 改写**：不改写指令流 ⇒ 无分支标签/异常子句边界/局部槽风险，
    //     也不依赖 coreclr JIT 下未经验证的 Transpiler。
    //   ⚠ 原版在 Skip 之前仍会执行的步骤**一条不少地复刻**（含 MakeBaseGeometry），
    //     因此 mesh 顶点数、subMesh 材质、colors List 容量语义与原版一致。
    //
    // ── 覆盖路径 ──
    //   本条涉及的正是三层 Regenerate 的逐格顶点色烘焙本体，方法名即路径。
    //
    
    //   · Verse.SectionLayer_Snow::Regenerate()    ✔ Prefix 覆盖（判据成立时整节跳过）
    //   · Verse.SectionLayer_Sand::Regenerate()    ✔ Prefix 覆盖（同构判据）
    //   · Verse.SectionLayer_FogOfWar::Regenerate()✔ Prefix 覆盖（雾位判据）
    //   三层复用 MakeBaseGeometry 建底盘、只刷新颜色，底盘逻辑本身不是本模块要消除的成本；
    //   本模块亦**不跳过** MakeBaseGeometry，
    //   仍按原版条件（vertexCount == 0）调用，底盘行为逐条不变。
    //   ⇒ 三条路径在判据成立时都走零覆盖提前出口。
    //
    // ── 安全阀 ── 逐条写进 ContractDescription。
    // ── 生效条件 ── 本机制**不含时间窗口 / 节奏门 / 计数门**：
    //   判据是「本节外扩一圈内是否存在超过阈值的深度/雾位」这一次性网格读取，
    //   与任何 tick 常量完全解耦，不存在「窗口 < 节奏 ⇒ 静默空转」。
    [LeanModule("G1348", "Snow/Sand/FogOfWar 零覆盖节提前出口：整节 289 格顶点色全丢弃前不再重算", 2,
        HostGen.V17), HarmonyPatch]
    public static class G1348
    {
        public static ModuleState State;
        private const int Slot = 168;
        public const string ContractId = "G1348.D8.1.color-only-layers-zero-coverage-earlyout.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期靶。
        ///   本字段记录该共用关系。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G1468 共用三个 SectionLayer_*::Regenerate() 重载：\n" +
            "SectionLayer_FogOfWar / SectionLayer_Sand / SectionLayer_Snow。\n" +
            "G1348 写 LayerSubMesh（G1468 在宿主侧零写入）；\n" +
            "两种先后都成立：要么保留脏标记，要么已被等价补齐。\n" +
            "G1348 与 G1468 挂载在同一方法的不同阶段，互不影响。\n";

        public const string ContractDescription =
            "本模块消除三层纯色刷新的零覆盖重复计算\n" +
            "Snow / Sand / FogOfWar 三层纯色刷新层对「零覆盖节」没有早退——\n" +
            "先按格把整节约 289 格的顶点色全部算完并压进 colors List，\n" +
            "然后才用 enabled 标志走 `LayerSubMesh.disabled = true` 把结果整体丢弃（不调 FinalizeMesh）。\n" +
            "1.7 IL 实读（宿主 a97a01c4…4e751）\n" +
            "  Snow::Regenerate：stloc.3 置 enabled=false，\n" +
            "      x 循环入口与阈值 `ldc.r4 0.01` 在循环内判断，\n" +
            "      出口据 enabled 跳转，enabled==false 时写 disabled=true 并返回\n" +
            "  Sand::Regenerate：与 Snow 同构。\n" +
            "  FogOfWar::Regenerate：同构，判据为 vertsCovered。\n" +
            "  ⇒ enabled 只在整节格循环跑完后才可知，enabled==false 时的唯一后果是 disabled=true。\n" +
            "改什么：挂 Prefix，判据成立时补齐「零覆盖出口」之前的全部步骤后 return false 跳过原方法体。\n" +
            "等价性（Snow 为例，A=GenAdj.AdjacentCellsAndInsideForUV 即 3×3）\n" +
            "  avg_v = 9 个「本格或 8 邻格」深度值的算术平均；\n" +
            "  若「节矩形外扩 1 圈」内所有在界格深度 ≤ 0.01，则每个 avg_v ≤ 0.01 ⇒ enabled 永不为真\n" +
            "  ⇒ 原版必走 disabled=true 出口。判据**单向保守**：宁可少跳，绝不误跳。\n" +
            "  越界邻格的回退值是本格深度，本格在该外扩矩形内，故回退值同样 ≤ 0.01。\n" +
            "为何不用 transpiler：跳过一段循环需要新增分支标签；本模块改用 Prefix 做托管等价复刻，\n" +
            "  完全不改写指令流 ⇒ 无分支标签/异常子句/局部槽风险，也不依赖 coreclr 下未验证的 Transpiler。\n" +
            "\n" +
            "行为差异面（逐条）\n" +
            "  ① 正常路径（节内有雪/沙/雾）：判据为假，**原方法体一字未改**，行为完全一致。\n" +
            "  ② 零覆盖节：终点状态与原版逐条相同（subMesh 已 GetSubMesh、污纹贴图已按原版条件设置、\n" +
            "     vertexCount==0 时已按原版条件建底盘、colors 已 Clear、disabled=true、不调 FinalizeMesh）。\n" +
            "  ③ colors List 的**容量**在零覆盖节不再被 2601 次 Add 撑大（原版会撑大后又丢弃）。\n" +
            "     该 List 只被 FinalizeMesh 读取，而 disabled 分支不调 FinalizeMesh ⇒ 无可观测差异。\n" +
            "  ④ 深度网格未创建（IsCreated 为假）：原版会在未创建的 NativeArray 上取项而抛异常；\n" +
            "     本模块此时判零覆盖并正常返回。差异方向为「不再抛」，不会新增玩家可见错误。\n" +
            "  ⑤ 本模块**不缩小任何功能**：覆盖节照旧全量重建，零覆盖节原本就不上传任何网格。\n" +
            "安全阀\n" +
            "  · 退避上限：无。本模块不持有集合或累计计数。\n" +
            "  · 超时熔断：判据是单次 O(外扩矩形面积) 的网格读取，与 tick 常量解耦。\n" +
            "  · 生效形态限制：仅对三个纯色刷新层的 Regenerate 生效（按实例类型分派）。\n" +
            "  · 锚点必须精确命中：指令条数/码长/CellRect::minX 读取数/disabled 写回数逐层锁死，\n" +
            "    任一不符即 Validate 返回原因 ⇒ Block 绝不安装（fail-closed）。\n" +
            "  · 运行期任何异常 ⇒ return true 放行原方法，成本复现，并计数。\n" +
            "生效条件：本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。";

        // ── 1.7 IL 实读指纹（宿主 a97a01c4…4e751）──
        private const int SnowInstr = 266, SnowCode = 740;
        private const int SandInstr = 272, SandCode = 755;
        private const int FogInstr = 346, FogCode = 767;
        private const int ExpectedMinXReads = 1;      // x 循环入口的 CellRect::minX
        // Snow/Sand/FogOfWar 的 disabled 写次数：Snow=2（上传分支 + 零覆盖出口）、
        
        
        private const int SnowDisabledWrites = 2, SandDisabledWrites = 3, FogDisabledWrites = 2;
        private const int ExpectedThresholdR4 = 1;     
        private const float CoverageThreshold = 0.01f;

        private const string TSnow = "Verse.SectionLayer_Snow";
        private const string TSand = "Verse.SectionLayer_Sand";
        private const string TFog = "Verse.SectionLayer_FogOfWar";

        private static MethodBase RegenSnow, RegenSand, RegenFog;

        // 反射面（Validate 解析一次，运行期复用）
        private static FieldInfo FSectionOfLayer;
        private static MethodInfo MGetMap;
        private static FieldInfo FMapSnowGrid, FMapSandGrid, FMapFogGrid;
        private static FieldInfo FSubMeshDisabled, FSubMeshMaterial, FSubMeshMesh;
        private static FieldInfo FMatBasesSnow, FMatBasesSand, FMatBasesFogOfWar;
        private static FieldInfo FPollutedSnowTex, FPollutedSandTex;
        private static MethodInfo MGetSubMesh, MClear, MMakeBaseGeometry, MGetVertexCount,
                                      MGetBiotechActive, MSetTexture, MPollutedGetTexture;

        // 扫描用的强类型委托缓存（避免每格一次反射 Invoke）
        private static object lastGridSnow, lastGridSand, lastGridFog;
        private static Func<IntVec3, float> delSnow, delSand;
        private static Func<IntVec3, bool> delFog;

        private static long skips, scans, notCover, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            RegenSnow = AccessTools.Method(AccessTools.TypeByName(TSnow), "Regenerate", new Type[0]);
            RegenSand = AccessTools.Method(AccessTools.TypeByName(TSand), "Regenerate", new Type[0]);
            RegenFog = AccessTools.Method(AccessTools.TypeByName(TFog), "Regenerate", new Type[0]);
            var list = new List<MethodBase>();
            if (RegenSnow != null) list.Add(RegenSnow);
            if (RegenSand != null) list.Add(RegenSand);
            if (RegenFog != null) list.Add(RegenFog);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 锚点判据（fail-closed）──────────────────────────────────────────────
        // 返回 null = 通过；返回非 null = Block（绝不安装）。
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1348要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1348宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type tSnow = AccessTools.TypeByName(TSnow);
            Type tSand = AccessTools.TypeByName(TSand);
            Type tFog = AccessTools.TypeByName(TFog);
            if (tSnow == null) return "G1348类型 " + TSnow + " 缺失";
            if (tSand == null) return "G1348类型 " + TSand + " 缺失";
            if (tFog == null) return "G1348类型 " + TFog + " 缺失";

            RegenSnow = AccessTools.Method(tSnow, "Regenerate", new Type[0]);
            RegenSand = AccessTools.Method(tSand, "Regenerate", new Type[0]);
            RegenFog = AccessTools.Method(tFog, "Regenerate", new Type[0]);
            if (RegenSnow == null) return "G1348 " + TSnow + ".Regenerate 缺失";
            if (RegenSand == null) return "G1348 " + TSand + ".Regenerate 缺失";
            if (RegenFog == null) return "G1348 " + TFog + ".Regenerate 缺失";

            string why;
            string r = AnchorsOk(RegenSnow, SnowInstr, SnowCode, SnowDisabledWrites, true, out why);
            if (r != null) return "G1348 " + TSnow + " 锚点：" + r + why;
            r = AnchorsOk(RegenSand, SandInstr, SandCode, SandDisabledWrites, true, out why);
            if (r != null) return "G1348 " + TSand + " 锚点：" + r + why;
            r = AnchorsOk(RegenFog, FogInstr, FogCode, FogDisabledWrites, false, out why);
            if (r != null) return "G1348 " + TFog + " 锚点：" + r + why;

            // ★ 负对照：同一锚据对**结构完全不同的**方法必须判否，
            //   证明本判据能失败，不是「怎么数都通过」。
            MethodBase neg = AccessTools.Method(typeof(MapDrawer), "RegenerateLayerNow", new Type[] { typeof(Type) });
            if (neg == null) return "G1348负对照：MapDrawer.RegenerateLayerNow 缺失";
            string negWhy;
            string negRes = AnchorsOk(neg, SnowInstr, SnowCode, SnowDisabledWrites, true, out negWhy);
            if (negRes == null)
                return "G1348负对照失败：MapDrawer.RegenerateLayerNow 竟通过了本层锚点判据（判据空转）";

            // 反射面解析
            string e = ResolveSurface();
            if (e != null) return e;
            return null;
        }

        // 锚点本体：指令数 / 码长 / minX 读取数 / disabled 写回数 / 阈值常数
        private static string AnchorsOk(MethodBase mb, int instr, int code, int disabledWrites, bool hasThreshold, out string why)
        {
            why = null;
            List<Ins> body;
            if (!TryDecode(mb, out body, out why)) return "IL 解码失败；";
            if (body.Count != instr)
                return "指令条数=" + body.Count + "，要求" + instr + "（1.7 实测值；不符说明方法体已变）";
            int codeSize = 0;
            for (int i = 0; i < body.Count; i++) codeSize += StepOf(body[i].opcode);
            if (codeSize != code)
                return "码长=" + codeSize + "，要求" + code + "（1.7 实测值）";
            int nMinX = CountFieldRead(body, "minX", "Verse.CellRect");
            if (nMinX != ExpectedMinXReads)
                return "CellRect::minX 读取数=" + nMinX + "，要求" + ExpectedMinXReads + "（x 循环入口指纹）";
            int nDis = CountFieldStore(body, "disabled", "Verse.LayerSubMesh");
            if (nDis != disabledWrites)
                return "LayerSubMesh::disabled 写次数=" + nDis + "，要求" + disabledWrites +
                       "（上传分支 + 零覆盖出口）";
            if (hasThreshold)
            {
                int nTh = CountConstR4(body, CoverageThreshold);
                if (nTh != ExpectedThresholdR4)
                    return "ldc.r4 " + CoverageThreshold + " 命中数=" + nTh + "，要求" + ExpectedThresholdR4 +
                           "（覆盖阈值指纹；阈值变了本判据的保守性证明即失效）";
            }
            return null;
        }

        private static string ResolveSurface()
        {
            Type tLayer = AccessTools.TypeByName("Verse.SectionLayer");
            if (tLayer == null) return "G1348 Verse.SectionLayer 类型缺失";
            FSectionOfLayer = AccessTools.Field(tLayer, "section");
            if (FSectionOfLayer == null) return "G1348 SectionLayer.section 字段缺失";
            MGetMap = AccessTools.PropertyGetter(typeof(MapDrawLayer), "Map");
            if (MGetMap == null) return "G1348 MapDrawLayer.Map 访问器缺失";
            FMapSnowGrid = AccessTools.Field(typeof(Map), "snowGrid");
            FMapSandGrid = AccessTools.Field(typeof(Map), "sandGrid");
            FMapFogGrid = AccessTools.Field(typeof(Map), "fogGrid");
            if (FMapSnowGrid == null) return "G1348 Map.snowGrid 字段缺失";
            if (FMapSandGrid == null) return "G1348 Map.sandGrid 字段缺失";
            if (FMapFogGrid == null) return "G1348 Map.fogGrid 字段缺失";
            FSubMeshDisabled = AccessTools.Field(typeof(LayerSubMesh), "disabled");
            if (FSubMeshDisabled == null) return "G1348 LayerSubMesh.disabled 字段缺失";
            FSubMeshMaterial = AccessTools.Field(typeof(LayerSubMesh), "material");
            if (FSubMeshMaterial == null) return "G1348 LayerSubMesh.material 字段缺失";
            FSubMeshMesh = AccessTools.Field(typeof(LayerSubMesh), "mesh");
            if (FSubMeshMesh == null) return "G1348 LayerSubMesh.mesh 字段缺失";
            FMatBasesSnow = AccessTools.Field(typeof(MatBases), "Snow");
            if (FMatBasesSnow == null || !FMatBasesSnow.IsStatic) return "G1348 MatBases.Snow 字段缺失或非静态";
            FMatBasesSand = AccessTools.Field(typeof(MatBases), "Sand");
            if (FMatBasesSand == null || !FMatBasesSand.IsStatic) return "G1348 MatBases.Sand 字段缺失或非静态";
            FMatBasesFogOfWar = AccessTools.Field(typeof(MatBases), "FogOfWar");
            if (FMatBasesFogOfWar == null || !FMatBasesFogOfWar.IsStatic) return "G1348 MatBases.FogOfWar 字段缺失或非静态";
            MGetSubMesh = AccessTools.Method(typeof(MapDrawLayer), "GetSubMesh");
            if (MGetSubMesh == null) return "G1348 MapDrawLayer.GetSubMesh 缺失";
            MClear = AccessTools.Method(typeof(LayerSubMesh), "Clear", new Type[] { typeof(MeshParts) });
            if (MClear == null) return "G1348 LayerSubMesh.Clear(MeshParts) 缺失";
            MMakeBaseGeometry = AccessTools.Method(typeof(SectionLayerGeometryMaker_Solid), "MakeBaseGeometry");
            if (MMakeBaseGeometry == null || !MMakeBaseGeometry.IsStatic) return "G1348 SectionLayerGeometryMaker_Solid.MakeBaseGeometry 缺失或非静态";

            // 顶点计数：mesh 字段的声明类型上取 get_vertexCount
            if (FSubMeshMesh != null && FSubMeshMesh.FieldType != null)
                MGetVertexCount = AccessTools.Method(FSubMeshMesh.FieldType, "get_vertexCount", new Type[0]);
            if (MGetVertexCount == null) return "G1348 Mesh.get_vertexCount 缺失";
            // 污纹贴图：材质字段声明类型上取 SetTexture(int,Texture)
            // ⚠ Material.SetTexture 有多个重载，AccessTools.Method(名字) 会抛 AmbiguousMatchException
            //   （真程序集验证实测抓到）⇒ 必须按参数类型精确选。
            if (FSubMeshMaterial != null && FSubMeshMaterial.FieldType != null)
            {
                foreach (MethodInfo mi in FSubMeshMaterial.FieldType.GetMethods(
                             BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (mi.Name != "SetTexture") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2) continue;
                    if (ps[0].ParameterType != typeof(int)) continue;
                    if (ps[1].ParameterType.Name != "Texture") continue;
                    MSetTexture = mi;
                    break;
                }
            }
            if (MSetTexture == null) return "G1348 Material.SetTexture(int,Texture) 缺失";
            MGetBiotechActive = AccessTools.Method(typeof(ModsConfig), "get_BiotechActive");
            if (MGetBiotechActive == null || !MGetBiotechActive.IsStatic) return "G1348 ModsConfig.BiotechActive 访问器缺失或非静态";
            Type tCached = AccessTools.TypeByName("Verse.CachedTexture");
            if (tCached == null) return "G1348 Verse.CachedTexture 类型缺失";
            MPollutedGetTexture = AccessTools.Method(tCached, "get_Texture", new Type[0]);
            if (MPollutedGetTexture == null) return "G1348 CachedTexture.Texture 访问器缺失";
            FPollutedSnowTex = AccessTools.Field(AccessTools.TypeByName(TSnow), "PollutedSnowTex");
            if (FPollutedSnowTex == null || !FPollutedSnowTex.IsStatic) return "G1348 SectionLayer_Snow.PollutedSnowTex 字段缺失或非静态";
            FPollutedSandTex = AccessTools.Field(AccessTools.TypeByName(TSand), "PollutedSandTex");
            if (FPollutedSandTex == null || !FPollutedSandTex.IsStatic) return "G1348 SectionLayer_Sand.PollutedSandTex 字段缺失或非静态";
            return null;
        }

        // ── Prefix：判据成立 ⇒ 复刻零覆盖出口并跳过原方法体 ────────────────────
        public static bool Prefix(object __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Type t = __instance.GetType();
                int layer = 0;
                if (t.FullName == TSnow) layer = 1;
                else if (t.FullName == TSand) layer = 2;
                else if (t.FullName == TFog) layer = 3;
                if (layer == 0) { if (meter) ModuleProbe.Fallback(Slot); return true; }                    // 不是本模块的三层 ⇒ 放行
                if (MGetSubMesh == null || FSubMeshDisabled == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                MapDrawLayer self = (MapDrawLayer)__instance;
                Map map = (Map)MGetMap.Invoke(self, null);
                if (map == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Section sec = (Section)FSectionOfLayer.GetValue(__instance);
                if (sec == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                scans++;
                if (!IsZeroCoverage(map, sec, layer)) { notCover++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 复刻「enabled==false」路径上、终点之前发生的全部副作用
                ApplyDisabledOutcome(self, sec, layer);

                skips++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                   // 跳过原方法体
            }
            catch (Exception e)
            {
                faults++;
                if (faults == 1) Gate.Block(State, "G1348.前缀异常/" + Gate.Desc(e));
                return true;                                    // fail-open：放行原方法，成本复现
            }
        }

        // 零覆盖判据：节矩形外扩 1 圈内不存在超过阈值的深度/雾位
        private static bool IsZeroCoverage(Map map, Section sec, int layer)
        {
            CellRect r = sec.CellRect;
            int x0 = r.minX - 1, x1 = r.maxX + 1;
            int z0 = r.minZ - 1, z1 = r.maxZ + 1;
            // 外框可能被节标签越界撑大，逐点由 Verse 的取样方法自行处理越界（返回 0 / false）
            if (x1 - x0 > 512 || z1 - z0 > 512) return false;   // 防御：异常大的矩形不判零覆盖
            for (int x = x0; x <= x1; x++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    IntVec3 c = new IntVec3(x, 0, z);
                    if (layer == 3)
                    {
                        Func<IntVec3, bool> f = FogProbe(map);
                        if (f == null) return false;
                        if (f(c)) return false;
                    }
                    else
                    {
                        Func<IntVec3, float> f = layer == 1 ? SnowProbe(map) : SandProbe(map);
                        if (f == null) return false;
                        if (f(c) > CoverageThreshold) return false;
                    }
                }
            }
            return true;
        }

        private static Func<IntVec3, float> SnowProbe(Map map)
        {
            object g = FMapSnowGrid.GetValue(map);
            if (g == null) return null;
            if (!ReferenceEquals(g, lastGridSnow))
            {
                MethodInfo m = AccessTools.Method(g.GetType(), "GetDepth", new Type[] { typeof(IntVec3) });
                if (m == null) return null;
                delSnow = (Func<IntVec3, float>)Delegate.CreateDelegate(typeof(Func<IntVec3, float>), g, m);
                lastGridSnow = g;
            }
            return delSnow;
        }

        private static Func<IntVec3, float> SandProbe(Map map)
        {
            object g = FMapSandGrid.GetValue(map);
            if (g == null) return null;
            if (!ReferenceEquals(g, lastGridSand))
            {
                MethodInfo m = AccessTools.Method(g.GetType(), "GetDepth", new Type[] { typeof(IntVec3) });
                if (m == null) return null;
                delSand = (Func<IntVec3, float>)Delegate.CreateDelegate(typeof(Func<IntVec3, float>), g, m);
                lastGridSand = g;
            }
            return delSand;
        }

        private static Func<IntVec3, bool> FogProbe(Map map)
        {
            object g = FMapFogGrid.GetValue(map);
            if (g == null) return null;
            if (!ReferenceEquals(g, lastGridFog))
            {
                MethodInfo m = AccessTools.Method(g.GetType(), "IsFogged", new Type[] { typeof(IntVec3) });
                if (m == null) return null;
                delFog = (Func<IntVec3, bool>)Delegate.CreateDelegate(typeof(Func<IntVec3, bool>), g, m);
                lastGridFog = g;
            }
            return delFog;
        }

        // 复刻原版在 enabled==false 情况下、走到出口之前已经发生的全部副作用
        private static void ApplyDisabledOutcome(MapDrawLayer self, Section sec, int layer)
        {
            FieldInfo matF = layer == 1 ? FMatBasesSnow : layer == 2 ? FMatBasesSand : FMatBasesFogOfWar;
            object mat = matF == null ? null : matF.GetValue(null);
            if (mat == null) throw new InvalidOperationException("G1348 材质字段未解析");
            object subMesh = MGetSubMesh.Invoke(self, new object[] { mat });
            if (subMesh == null) throw new InvalidOperationException("G1348 GetSubMesh 返回 null");

            // 污纹贴图（Snow/Sand 有此步；FogOfWar 无）
            if (layer == 1 || layer == 2)
            {
                if (MGetBiotechActive == null)
                    throw new InvalidOperationException("G1348 BiotechActive 未解析，拒绝提前出口");
                bool active = (bool)MGetBiotechActive.Invoke(null, null);
                if (active)
                {
                    // 该步是原版在此路径上必做的副作用；解析不到就**不敢跳**，抛出去走 fail-open。
                    if (FSubMeshMaterial == null || MSetTexture == null || MPollutedGetTexture == null)
                        throw new InvalidOperationException("G1348 污纹贴图路径未解析完整，拒绝提前出口");
                    object material = FSubMeshMaterial.GetValue(subMesh);
                    FieldInfo texF = layer == 1 ? FPollutedSnowTex : FPollutedSandTex;
                    // texF/cached/material 任一缺失都不得静默缺做 SetTexture 后跳体，须与 matF 同样抛异常走 fail-open。
                    if (texF == null) throw new InvalidOperationException("G1348 污纹贴图字段未解析，拒绝提前出口");
                    object cached = texF.GetValue(null);
                    if (material == null || cached == null)
                        throw new InvalidOperationException("G1348 污纹贴图复刻前置对象缺失，拒绝提前出口");
                    object texture = MPollutedGetTexture.Invoke(cached, null);
                    MSetTexture.Invoke(material, new object[] { (int)ShaderPropertyIDs.PollutedTex, texture });
                }
            }

            // 顶点为空才建底盘（原版条件逐条复刻；FogOfWar 的 AltitudeLayer=34，Snow/Sand=2）
            if (FSubMeshMesh != null && MGetVertexCount != null)
            {
                object mesh = FSubMeshMesh.GetValue(subMesh);
                int vc = mesh == null ? 0 : (int)MGetVertexCount.Invoke(mesh, null);
                if (vc == 0)
                {
                    int alt = layer == 3 ? 34 : 2;
                    MMakeBaseGeometry.Invoke(null, new object[] { sec, subMesh, (AltitudeLayer)alt });
                }
            }
            else
                // 反射面缺失不得静默跳过建底盘再跳体（Validate 已硬拦，此处为运行期纵深防线，走 fail-open）。
                throw new InvalidOperationException("G1348 顶点计数路径未解析完整，拒绝提前出口");

            
            MClear.Invoke(subMesh, new object[] { (MeshParts)4 });

            FSubMeshDisabled.SetValue(subMesh, true);
        }

        public static void Clear() { skips = scans = notCover = faults = 0; }

        public static string Report()
        {
            return "G1348 扫描=" + scans + "｜跳过原体=" + skips + "｜非零覆盖放行=" + notCover + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1348 判据扫描=" + scans + "｜零覆盖跳过=" + skips +
                "｜有覆盖放行=" + notCover + "｜故障=" + faults +
                "｜宿主指纹 Snow(" + SnowCode + "/" + SnowInstr + ") Sand(" + SandCode + "/" + SandInstr +
                ") FogOfWar(" + FogCode + "/" + FogInstr + ") 阈值=" + CoverageThreshold;
        }

        // ── IL 走步器（与 G1239 同形；含 ShortInlineR/InlineR 的正确步长）──────────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.ShortInlineR: o = 4; break;   
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;       
                case OperandType.InlineSwitch: o = 4; break;  // 4 + 4N（表内为头部长度）
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)((ushort)oc.Value & 0xFFFF)] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType && !mb.DeclaringType.IsGenericTypeDefinition) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1348", e); }
            try { if (mb.IsGenericMethod && !mb.IsGenericMethodDefinition) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1348", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len <= 0) { err = "步进表空洞 0x" + key.ToString("X4") + " @" + start; return false; }
                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(ci_op(oc));
                ci.raw = key;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(il, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long end = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || end > il.Length) { err = "switch 表越界 @" + start; return false; }
                            len = (int)end - start;
                            break;
                        }
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移 " + i + " != 方法体 " + il.Length; return false; }
            result = list;
            return true;
        }

        private static OpCode ci_op(OpCode oc) { return oc; }

        private static int CountFieldRead(List<Ins> body, string fieldName, string declaringTypeFullName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Ldfld && c.opcode != OpCodes.Ldflda) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }

        private static int CountFieldStore(List<Ins> body, string fieldName, string declaringTypeFullName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Stfld && c.opcode != OpCodes.Stsfld) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }

        private static int CountConstR4(List<Ins> body, float value)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Ldc_R4) continue;
                object o = c.operand;
                if (o is float && ((float)o) == value) n++;
            }
            return n;
        }
    }
}
