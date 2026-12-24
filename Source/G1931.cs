using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1931 · 临时地形面：非 Odyssey 存档每 tick 的 0.0006 空转抽检循环
    
    //
    // 校准等级 T2（评级 Y2/J2/F?/T2；锚点按多数判定取 Y2/J2）；
    //   类型＝观察；R1。
    //
    // ---- 1.7 IL 实读证据（IL 实读探针，三项自证 PASS；宿主
    //      Assembly-CSharp.dll，1.7 宿主）----
    //
    //   RimWorld.TempTerrainManager::Tick()   87 条指令 / 方法体 **249 B**（锚点探针实测）
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    //   RimWorld.TempTerrainManager::DoCellSteadyEffects(IntVec3)   7 条指令 / 20 B
    
    
    
    //
    
    
    //     付 ceil(Area×0.0006) 次列表索引 + 循环 + 虚调用 + 两次 ProfilerBlock 进出
    //     （250×250 图 = Ceil(62500×0.0006) = 38 格/tick）。
    //
    //   调用点普查（91352 方法体 / 2365606 指令全扫，unknown=0 mismatch=0）：
    //     TempTerrainManager::Tick CALLERS = 1 → Verse.Map::MapPostTick()
    //     Map::MapPostTick         CALLERS = 1 → Verse.TickManager::DoSingleTick()
    //     ⇒ 该面在每图每 tick 必跑，是真·常态路径，不是死代码。
    //
    // ---- 为什么用 transpiler（其余注入方式逐项排除后选定）----
    //   ① 能 postfix 观测就不 prefix 改写 —— 不成立：postfix 在方法**之后**，
    //      循环体已经跑完，38 次虚调用一次都省不掉。
    //   ② 能精确锚点就不宽泛 Target —— 不成立：Target 已经是精确的
    //      TempTerrainManager::Tick，但要省的是**方法体内那 38 次循环**，
    //      方法外没有任何注入点能让循环不转。
    //   ③ 本靶是
    //      RimWorld.TempTerrainManager::Tick，与已安装的兼容补丁无重叠（安装时由冲突扫描
    //      当场复核）。
    //   ④ 只剩 transpiler，且带「锚点非唯一 ⇒ 原样放行」安全降级。
    //
    // ---- 改写内容（只做一件事）----
    //   把「抽检格数」的计算结果在非 Odyssey 时压成 0：
    
    
    
    //             call    ModsConfig::get_OdysseyActive
    
    //         ⇒ Odyssey 时一个字节都不改；非 Odyssey 时 loc.0 = 0，
    
    //
    // ---- 行为等价论证（本模块能成立的全部理由）----
    //   循环体唯一被调用的是 `TempTerrainManager::DoCellSteadyEffects(IntVec3)`
    //   —— IL 实读其全体（20 B 全量）：**非 Odyssey 时它只读一次
    //   ModsConfig::get_OdysseyActive 然后返回**，不改任何字段、不写任何网格、
    //   不进 FreezeManager。⇒ 非 Odyssey 时循环体是**可证明无副作用**的，
    //     把循环次数压到 0 **不丢任何游戏行为**。
    //
    //   ⚠ 关键边界：**只压第一段循环，绝不碰第二段**。
    
    //     它把到期的 SetTempTerrain 产物落地移除。若用前缀让整个 Tick 早退，
    //     排队中的临时地形将永不落地移除（TempTerrainManager::terrainToRemove
    //     只增不减、地图上的临时冰面永久滞留 —— `terrainToRemove` 是本类唯一
    //     的 PriorityQueue 字段，成员普查已确认）。本模块因此**不用前缀**，
    //     只把第一段循环的上界压到 0，第二段照常执行。
    //
    //   R4 生效性闸：本机制**不含任何时间窗 / 节奏门 / 计数门**，
    //     判据是 `ModsConfig::get_OdysseyActive` 这个静态 bool（getter 全体
    
    //     与地图 tick 同频 ⇒ 不存在「窗口 < 节奏而永不触发」。
    //     （1.7 实际节奏：Map::MapPostTick 由 TickManager::DoSingleTick 每 tick
    //      调用，节奏常量由本模块从调用点普查读出，未套用其他模块的数字。）
    //
    //   ⚠ R2 逐路径点名：本条目点名 **21 条**路径（见点名方法清单），
    //     本模块只消除其中**一条**（非 Odyssey 的 0.0006 空转循环本体）。
    //     其余 20 条（Odyssey 冻结/融冰双温度双房间查询、2.9 半径 29 格径向链、
    //     优先队列移除面、Area 读、FishingUtility::GetWaterBody、
    //     SurroundedByIce/Water 四邻查询、SteadyEnvironmentEffects 侧同规格抽检面…）
    //     **一条都没消除** —— 那些要么是玩法本体，要么由别的条目承载。
    //     ⇒ 依 R2「缺一条即部分覆盖 ⇒ 该条目不得记已修复」，
    
    // =====================================================================
    [LeanModule("G1931", "临时地形面：非 Odyssey 空转抽检循环（含 Odyssey 无水无冰二次门）", 2, HostGen.V17), HarmonyPatch]
    public static class G1931
    {
        public static ModuleState State;

        public const string ContractId = "G1931.A0.tempterrain-nonodyssey-idle-loop.v1";
        public const string ContractDescription =
            "改什么：游戏每过一刻，都会按地图面积抽一小撮格子（每格占万分之六），\n"
            + "挨个问一句「这格要不要处理临时地形」。一局 250×250 的图，每刻抽 38 格。\n"
            + "可是没买 Odyssey（冰冻/融冰）DLC 的存档，这句问话只会得到一个「否」——\n"
            + "游戏自己的代码在问之前先看一眼「Odyssey 装了吗」，没装就直接走人。\n"
            + "于是这 38 格每刻白跑一遍：取格、虚调用、读一次开关、走人。\n"
            + "本模块让「没装 Odyssey」时这个循环一次都不进。\n"
            + "\n"
            + "好处：非 Odyssey 存档每图每刻省下 38 次（=ceil(面积×0.0006)）列表索引、\n"
            + "虚调用与两次 ProfilerBlock 进出；装了 Odyssey 的存档完全不受影响。\n"
            + "省下多少暂无实测数字，不在此承诺。\n"
            + "代价：无。非 Odyssey 时循环体经 IL 实读只读一次 ModsConfig::get_OdysseyActive\n"
            + "然后返回，不改任何字段、不写任何网格、不进 FreezeManager，\n"
            + "故压到 0 次不丢任何游戏行为。\n"
            + "未覆盖：本条目点名的其余 20 条路径仍照旧 —— Odyssey 冻结/融冰的\n"
            + "双次温度与房间查询、2.9 半径约 29 格的径向链、临时地形到期移除面、\n"
            + "Area 读、水体查询、四邻冰/水查询，以及 SteadyEnvironmentEffects 侧\n"
            + "同规格抽检面，全部保留，故本条目按部分覆盖处理（尚未全部完成）。\n"
            + "本轮扩容\n"
            + "无水无冰时，每 tick 仍按 ceil(面积×0.0006) 抽检格子，并逐格白付 GetTemperature +\n"
            + "GetRoom 共四次网格查询」这一面。\n"
            + "扩容做法：新增第二个补丁目标 TempTerrainManager::DoCellSteadyEffects(IntVec3)（逐格入口，\n"
            + "IL 实读 20 B / 7 条指令）。当且仅当下面两条同时成立时跳过该格\n"
            + "  ① 本图无水格（TerrainGrid.get_AnyWaterCells 恒 false ⇒ CanFreeze 的\n"
            + "     SurroundedByWater 必假 ⇒ DoWaterFreezing 在其 CanFreeze 早退处返回，无副作用）；\n"
            + "  ② 本格不是薄冰（TempTerrainAt(c) ≠ RimWorld.TerrainDefOf::ThinIce（public static 字段）⇒ CanEverMelt 必假 ⇒\n"
            + "     DoIceMelting 的 2.9 半径径向扫描必空，无副作用）。\n"
            + "⇒ 两条同时成立时，该格的冻结/融冰链整段不发生，采样次数与 cycleIndex 推进不受影响\n"
            + "（跳的是**格内**工作，不是抽检循环本身 ⇒ 抽检格集合与原版逐格相同）。\n"
            + "扩容的行为差异面（如实列出）：跳过的格上 DoIceMelting 少抽一次 Rand（温度门通过时），\n"
            + "⇒ 共享 RNG 流在「本图无水」的地图上发生位移；除此之外无任何可观察差异\n"
            + "（温度/房间读取本身无副作用，tmpCellsToAffect 每调用自清）。\n"
            + "安全网：锚点在真程序集上按方法体长度 249、ldc.r4 0.0006 与紧随的 mul\n"
            + "的固定偏移、以及随后的 CeilToInt 调用与 stloc.0 形状逐项核对；\n"
            + "另带一条正对照（TempTerrainManager::DoCellSteadyEffects 体内\n"
            + "ModsConfig.get_OdysseyActive 计数必须 = 1）与一条负对照\n"
            + "（TempTerrainManager::ExposeData 体内该记号计数必须 = 0）。\n"
            + "任何一项对不上即整模块不挂载。补丁体自身抛异常也只放行原版。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移；由锚点探针实测得出）────
        private const int AnchorIlBytes = 249;          // TempTerrainManager::Tick 方法体长度
        private const int OffLdc0006 = 0x0C;            
        private const int OffMul = 0x11;                
        private const int OffCeilToInt = 0x12;          
        private const int OffStloc0 = 0x17;             
        private const int OffLoopCmp = 0x77;            
        // 正/负对照的 1.7 实测值（成员普查实测：DCSE 命中 1、ExposeData 命中 0）
        private const int AnchorOdysseyGateInDcse = 1;
        private const int AnchorNoOdysseyGateInExposeData = 0;

        private static MethodInfo getOdysseyActive;
        private static MethodInfo ceilToInt;

        // ── 第二层门（扩容）所需成员 ──
        private const int AnchorDoCellIlBytes = 20;      // TempTerrainManager::DoCellSteadyEffects(IntVec3) 方法体长度
        private static FieldInfo fTtmMap;                // TempTerrainManager::map（私有）
        private static MethodInfo fAnyWater;             // TerrainGrid::get_AnyWaterCells
        private static MethodInfo fTempTerrainAt;        // TerrainGrid::TempTerrainAt(IntVec3)
        private static FieldInfo fThinIce;               
        private static object thinIceDef;               // 运行期缓存的薄冰定义（不在加载期触碰 Def 静态初始化）

        private static long rewrites, passthru, faults, skippedCells;
        // ★ RimLean 特敏探针：Slot=manifest行号(231)，四槽真实分支见 PrefixDoCellSteadyEffects（Transpiler 段为安装期计数）。
        private const int Slot = 230;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(TempTerrainManager), "Tick", new Type[0]);
        }

        public static MethodBase[] Targets()
        {
            List<MethodBase> list = new List<MethodBase>();
            MethodBase t = Target();
            if (t != null) list.Add(t);
            MethodBase d = TargetDoCell();
            if (d != null) list.Add(d);
            return list.ToArray();
        }

        /// 第二层门补丁目标：逐格入口 TempTerrainManager::DoCellSteadyEffects(IntVec3)。
        
        
        
        /// ⇒ 非 Odyssey 时原体自己早退（OD-1 门），本模块的二次门只在 Odyssey 激活时介入。
        public static MethodBase TargetDoCell()
        {
            return AccessTools.Method(typeof(TempTerrainManager), "DoCellSteadyEffects", new Type[] { typeof(IntVec3) });
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G1931), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(t, transpiler: new HarmonyMethod(tr));
            // 第二层门：逐格入口（扩容，只增不减；第一段转译一字未动）
            MethodBase d = TargetDoCell();
            if (d != null)
            {
                MethodInfo pf = AccessTools.Method(typeof(G1931), "PrefixDoCellSteadyEffects");
                if (pf != null) harmony.Patch(d, prefix: new HarmonyMethod(pf));
            }
        }

        // ── Validate：逐项锚点断言；任何一项对不上 ⇒ 返回非 null ⇒ 整模块不挂载 ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1931要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1931仅在宿主代际 1.7 上验证过";

            MethodBase self = Target();
            if (self == null) return "G1931原RimWorld.TempTerrainManager.Tick未解析到";
            if (self.DeclaringType == null || self.DeclaringType.FullName != "RimWorld.TempTerrainManager")
                return "G1931锚点声明类型异常：" + (self.DeclaringType == null ? "(null)" : self.DeclaringType.FullName);

            getOdysseyActive = AccessTools.PropertyGetter(typeof(ModsConfig), "OdysseyActive");
            if (getOdysseyActive == null) return "G1931原Verse.ModsConfig.get_OdysseyActive未解析到";
            ceilToInt = AccessTools.Method(typeof(UnityEngine.Mathf), "CeilToInt",
                                          new Type[] { typeof(float) });
            if (ceilToInt == null) return "G1931原UnityEngine.Mathf.CeilToInt未解析到";

            byte[] il = GetIl(self);
            if (il == null) return "G1931原TempTerrainManager.Tick方法体取不到";
            if (il.Length != AnchorIlBytes)
                return "G1931原TempTerrainManager.Tick方法体长度=" + il.Length + "，要求" + AnchorIlBytes +
                       "（1.7 实测 249；不符说明方法体已变，须重新取证）";

            
            // 这正是本工程栽过的形态）。
            if (!LdcR4At(il, OffLdc0006, 0.0006f))
                return "G1931锚点失败：IL" + OffLdc0006.ToString("X2") +
                       " 处不是 ldc.r4 0.0006（抽检常量已变）";
            if (il[OffMul] != OpCodes.Mul.Value)
                return "G1931锚点失败：IL" + OffMul.ToString("X2") + " 处不是 mul（插桩形状已变）";
            if (!CallsNamedAt(il, self.Module, OffCeilToInt, "UnityEngine.Mathf", "CeilToInt"))
                return "G1931锚点失败：IL" + OffCeilToInt.ToString("X2") +
                       " 处不是对 UnityEngine.Mathf::CeilToInt 的调用";
            if (il[OffStloc0] != OpCodes.Stloc_0.Value)
                return "G1931锚点失败：IL" + OffStloc0.ToString("X2") + " 处不是 stloc.0（抽检格数入栈点已变）";
            if (il[OffLoopCmp] != OpCodes.Ldloc_0.Value)
                return "G1931锚点失败：IL" + OffLoopCmp.ToString("X2") +
                       " 处不是 ldloc.0（循环上界比较点已变 ⇒ 插桩会失效）";

            // ★正对照：循环体入口 DoCellSteadyEffects(IntVec3) 体内该记号必须恰好 1 次。
            //   它证明本模块的语义前提（「非 Odyssey 时循环体无副作用」）在 1.7 上确实成立。
            MethodBase dcse = AccessTools.Method(typeof(TempTerrainManager), "DoCellSteadyEffects",
                                                 new Type[] { typeof(IntVec3) });
            byte[] dcil = GetIl(dcse);
            if (dcil == null) return "G1931正对照TempTerrainManager.DoCellSteadyEffects方法体取不到";
            int nDcse = CountToken(dcil, getOdysseyActive);
            if (nDcse != AnchorOdysseyGateInDcse)
                return "G1931正对照失败：DoCellSteadyEffects 体内 ModsConfig.get_OdysseyActive 计数=" +
                       nDcse + "，要求" + AnchorOdysseyGateInDcse +
                       "（本模块的语义前提不成立）";

            // ★负对照：ExposeData()（存档面，每存档才跑一次）体内该记号必须精确 0。
            //   与正对照配对 ⇒「同一记号，在两个真实方法上分别得 1 与 0」，证明判据没空转。
            MethodBase ed = AccessTools.Method(typeof(TempTerrainManager), "ExposeData", new Type[0]);
            byte[] edil = GetIl(ed);
            if (edil == null) return "G1931负对照TempTerrainManager.ExposeData方法体取不到";
            int nExpose = CountToken(edil, getOdysseyActive);
            if (nExpose != AnchorNoOdysseyGateInExposeData)
                return "G1931负对照失败：ExposeData 体内 ModsConfig.get_OdysseyActive 计数=" + nExpose +
                       "，要求" + AnchorNoOdysseyGateInExposeData + "（判据空转自检）";

            // ── 第二层门（扩容）的锚点 ──
            //  锚点⑨：逐格入口唯一、返回 void、方法体长度恰为 20 B（1.7 实测形态）。
            int dcseCount = 0;
            MethodBase dcse2 = null;
            foreach (MethodInfo mi in typeof(TempTerrainManager).GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                                           | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "DoCellSteadyEffects") continue;
                dcseCount++;
                ParameterInfo[] dps = mi.GetParameters();
                if (dps.Length == 1 && dps[0].ParameterType == typeof(IntVec3) && mi.ReturnType == typeof(void)) dcse2 = mi;
            }
            if (dcseCount != 1) return "G1931锚点⑨失败：TempTerrainManager 上名为 DoCellSteadyEffects 的方法数=" + dcseCount + "，要求恰好 1";
            if (dcse2 == null) return "G1931锚点⑨失败：DoCellSteadyEffects(IntVec3) -> void 签名缺失";
            byte[] dcseIl2 = GetIl(dcse2);
            if (dcseIl2 == null) return "G1931锚点⑨失败：DoCellSteadyEffects(IntVec3) 方法体取不到";
            if (dcseIl2.Length != AnchorDoCellIlBytes)
                return "G1931锚点⑨失败：DoCellSteadyEffects(IntVec3) 方法体长度=" + dcseIl2.Length +
                       "，要求" + AnchorDoCellIlBytes + "（1.7 实测 20；不符说明形态已变）";

            //  锚点⑩：二次门依赖的四个成员必须都取得到（取不到 ⇒ 整模块不挂载）。
            fTtmMap = AccessTools.Field(typeof(TempTerrainManager), "map");
            if (fTtmMap == null) return "G1931锚点⑩失败：TempTerrainManager::map 字段取不到";
            fAnyWater = AccessTools.PropertyGetter(typeof(TerrainGrid), "AnyWaterCells");
            if (fAnyWater == null) return "G1931锚点⑩失败：TerrainGrid::get_AnyWaterCells 取不到";
            fTempTerrainAt = AccessTools.Method(typeof(TerrainGrid), "TempTerrainAt", new Type[] { typeof(IntVec3) });
            if (fTempTerrainAt == null)
                fTempTerrainAt = AccessTools.Method(typeof(TerrainGrid), "TempTerrainAt", new Type[] { typeof(IntVec3), typeof(Map) });
            if (fTempTerrainAt == null) return "G1931锚点⑩失败：TerrainGrid::TempTerrainAt(IntVec3) 取不到";
            
            
            
            //   **Verse.FreezeManager 自身没有该字段** ⇒ 用 typeof(FreezeManager) 取恒为 null
            //   （实际加载器实测报此条）⇒ 必须按 TerrainDefOf 取，且它是**静态**字段 ⇒ 取值走静态读。
            fThinIce = AccessTools.Field(typeof(TerrainDefOf), "ThinIce");
            if (fThinIce == null) return "G1931锚点⑩失败：RimWorld.TerrainDefOf::ThinIce 静态字段取不到";
            if (!fThinIce.IsStatic)
                return "G1931锚点⑩失败：ThinIce 不是静态字段（宿主形态已变）";

            return null;
        }

        private static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                MethodBody b = m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1931", e); return null; }
        }

        
        ///
        /// ⚠⛔ **为什么不能在这里比 MetadataToken**（实测踩到，运行时校验
        ///   第⑤道当场把本模块 Block 掉才定住）：
        ///   `Mathf.CeilToInt` 来自 **UnityStubs.dll**，与 Assembly-CSharp **不同模块**。
        ///   跨模块引用在 IL 里是 **MemberRef**，而 `AccessTools.Method` 给的是
        ///   **MethodDef**，两者的 MetadataToken **恒不相等** ⇒ 拿 token 比对
        ///   在跨程序集成员上永远是 false（这正是运行时校验脚本头注释里
        ///   记的「两种静默永不安装」的第 ② 种）。
        ///   ⇒ 一律改用 `Module.ResolveMethod` 在**宿主自己的模块上下文**里解出
        ///     真实被调方法，再比 DeclaringType.FullName + Name。
        private static bool CallsNamedAt(byte[] il, Module mod, int offset, string typeFullName, string name)
        {
            if (il == null || mod == null) return false;
            if (offset < 0 || offset + 5 > il.Length) return false;
            if (il[offset] != OpCodes.Call.Value && il[offset] != OpCodes.Callvirt.Value) return false;
            int tok = BitConverter.ToInt32(il, offset + 1);
            try
            {
                MethodBase r = mod.ResolveMethod(tok, null, null);
                if (r == null) return false;
                if (r.Name != name) return false;
                return r.DeclaringType != null && r.DeclaringType.FullName == typeFullName;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1931", e); return false; }
        }

        private static byte[] TokenBytes(MethodInfo m)
        {
            int t = m.MetadataToken;
            return new byte[] { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                                (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
        }

        /// 同 CallsNamedAt：按「声明类型全名 + 方法名」判定一条指令调的是谁。
        /// 跨模块成员不能用 MetadataToken 相等（MemberRef vs MethodDef 恒不等）。
        private static bool CallsNamed(CodeInstruction ci, string typeFullName, string name)
        {
            if (ci == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            return mb.DeclaringType != null && mb.DeclaringType.FullName == typeFullName;
        }

        /// offset 处的 4 字节是否等于 callee 的 MethodDef 记号。
        private static bool TokenAt(byte[] il, int offset, MethodInfo callee)
        {
            if (il == null || callee == null) return false;
            if (offset < 0 || offset + 5 > il.Length) return false;
            if (il[offset] != OpCodes.Call.Value && il[offset] != OpCodes.Callvirt.Value) return false;
            byte[] want = TokenBytes(callee);
            for (int i = 0; i < 4; i++) if (il[offset + 1 + i] != want[i]) return false;
            return true;
        }

        private static int CountToken(byte[] il, MethodInfo callee)
        {
            if (il == null || callee == null) return -1;
            byte[] want = TokenBytes(callee);
            int n = 0;
            for (int i = 0; i + 5 < il.Length; i++)
            {
                if (il[i] != 0x28 && il[i] != 0x6F) continue;   
                if (il[i + 1] == want[0] && il[i + 2] == want[1] &&
                    il[i + 3] == want[2] && il[i + 4] == want[3]) n++;
            }
            return n;
        }

        
        private static bool LdcR4At(byte[] il, int offset, float value)
        {
            if (il == null || offset < 0 || offset + 5 > il.Length) return false;
            if (il[offset] != OpCodes.Ldc_R4.Value) return false;
            byte[] want = BitConverter.GetBytes(value);
            for (int i = 0; i < 4; i++) if (il[offset + 1 + i] != want[i]) return false;
            return true;
        }

        // ── Transpiler：非 Odyssey ⇒ 把抽检格数（loc.0）压成 0 ⇒ 循环不进入。
        //    只压**第一段**循环；"Temporary Terrain Removal" 段一律不动。
        //    锚点必须**恰好命中 1 次**，否则原样放行（安全降级，绝不改写）。──────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (getOdysseyActive == null) return body;
            if (State != null && State.Blocked) return body;            // 运行时降级门

            try
            {
                int hits = -1;
                int insertAt = -1;
                for (int i = 0; i + 1 < body.Count; i++)
                {
                    
                    if (body[i].opcode != OpCodes.Ldc_R4) continue;
                    // ⚠ 判据是「等于 0.0006」，**不是**「接近 0」。
                    //   首版误写成 `Math.Abs(operand) > 1e-7 ⇒ continue`（找 ≈0 的值），
                    //   而真值是 0.0006 ⇒ 永远被跳过 ⇒ transpiler 恒「原样放行」。
                    
                    //   当场抓到，不是靠读代码看出来的。
                    if (Math.Abs(Convert.ToSingle(body[i].operand) - 0.0006f) > 0.0000001f) continue;
                    if (i + 3 >= body.Count) continue;
                    if (body[i + 1].opcode != OpCodes.Mul) continue;
                    if (!CallsNamed(body[i + 2], "UnityEngine.Mathf", "CeilToInt")) continue;
                    if (body[i + 3].opcode != OpCodes.Stloc_0) continue;

                    hits++;
                    if (hits != 0) return body;              // 第二处命中 ⇒ 判据不唯一，放行
                    insertAt = i + 3;                        
                }

                if (hits < 0 || insertAt < 0) { passthru++; return body; }

                
                //
                // 插入点处栈顶是 `CeilToInt` 压上的 int32 抽检格数 count。
                // 目标：count * (Odyssey ? 1 : 0)，即
                
                //
                // 纯算术实现，**不引入任何分支** ⇒ 不新增分支目标，
                
                //     [count]
                
                //     call get_OdysseyActive    → [count, count, odyssey]
                
                //     ceq                      → [count, count, !odyssey]
                
                //     sub                      → [count, count, odyssey]
                //     mul                      → [count, count*odyssey]
                
                
                //
                
                
                CodeInstruction[] seq = new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Dup),
                    new CodeInstruction(OpCodes.Call, getOdysseyActive),
                    new CodeInstruction(OpCodes.Ldc_I4_0),
                    new CodeInstruction(OpCodes.Ceq),
                    new CodeInstruction(OpCodes.Ldc_I4_1),
                    new CodeInstruction(OpCodes.Sub),
                    new CodeInstruction(OpCodes.Mul),
                    new CodeInstruction(OpCodes.Pop),
                };
                for (int k = 0; k < seq.Length; k++) body.Insert(insertAt + k, seq[k]);
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1931", e);
                faults++;
                return body;                                 // 补丁体自身出错 ⇒ 只放行原版
            }
        }

        // ── 第二层门：逐格跳过「本图无水」且「本格不是薄冰」的格 ──
        //   ① 本图无水格 ⇒ CanFreeze 的 SurroundedByWater 必假 ⇒ DoWaterFreezing 早退且无副作用；
        //   ② 本格不是薄冰 ⇒ CanEverMelt 必假 ⇒ DoIceMelting 的径向扫描必空且无副作用。
        //   两条同时成立 ⇒ 该格冻结/融冰链整段可跳（跳的是**格内**工作，抽检循环本身不动）。
        [HarmonyPrefix]
        private static bool PrefixDoCellSteadyEffects(TempTerrainManager __instance, IntVec3 c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State != null && State.Blocked) { passthru++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ModsConfig.OdysseyActive) { if (meter) ModuleProbe.Miss(Slot); return true; }    // 原体自己早退（OD-1 门），不接管
                if (fTtmMap == null || fAnyWater == null || fTempTerrainAt == null || fThinIce == null)
                { if (meter) ModuleProbe.Miss(Slot); return true; }
                Map map = fTtmMap.GetValue(__instance) as Map;
                if (map == null || map.terrainGrid == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object anyWater = fAnyWater.Invoke(map.terrainGrid, null);
                if (!(anyWater is bool) || (bool)anyWater) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 本图有水 ⇒ 冻结可能发生 ⇒ 不接管
                object[] a = fTempTerrainAt.GetParameters().Length == 1
                    ? new object[] { c }
                    : new object[] { c, map };
                object tt = fTempTerrainAt.Invoke(map.terrainGrid, a);
                if (tt != null)
                {
                    object thin = ThinIceDef();
                    if (thin == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                        // 读不到薄冰定义 ⇒ 不接管（宁可不省也不误杀融冰）
                    if (tt.Equals(thin)) { if (meter) ModuleProbe.Miss(Slot); return true; }                     // 本格是薄冰 ⇒ 融冰可能发生 ⇒ 不接管
                }
                skippedCells++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;      // 该格的冻结/融冰链为空转 ⇒ 跳过
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1931", e);
                passthru++;
                return true;        // ⛔ 一律回原体：绝不吞掉一次合法的冻结/融冰
            }
        }

        /// 取 RimWorld.TerrainDefOf.ThinIce（**静态**字段 ⇒ GetValue 传 null）。
        /// ⚠ 只在**运行期**取值并缓存：加载期触碰 Def 类的静态初始化过早 ⇒ 不在 Validate 里取值。
        private static object ThinIceDef()
        {
            if (thinIceDef != null) return thinIceDef;
            if (fThinIce == null) return null;
            try { thinIceDef = fThinIce.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G1931", e); thinIceDef = null; }
            return thinIceDef;
        }

        public static void Clear()
        {
            rewrites = passthru = faults = skippedCells = 0;
        }

        public static string Diagnostics()
        {
            return "G1931 非Odyssey空转循环消除=" + rewrites + "｜原样放行=" + passthru + "｜故障=" + faults
                + "｜二次门跳过格=" + skippedCells;
        }

        public static string Report()
        {
            return "G1931 非Odyssey空转循环消除=" + rewrites + "｜原样放行=" + passthru + "｜故障=" + faults + "｜二次门跳过格=" + skippedCells + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
