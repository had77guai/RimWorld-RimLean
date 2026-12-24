using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：TempTerrainManager 每 tick 采样出的每一格，都会经
    // Verse.FreezeManager::DoCellSteadyEffects 进入冻结/融化链，而这条链在**温度判定之前**
    // 就把 GetRoom（RegionAndRoomQuery.RoomAt → regionGrid 有效区域查找）算了出来，
    // 算完立刻因为温度不达标而丢弃 ⇒ **绝大多数采样格的 Room 查询是纯白付支出**。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 解码器自校验，证据见文末）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    //     DoWaterFreezing 立即返回  ⇔  temp > -7   （NaN ⇒ unordered ⇒ 走 true 分支 ⇒ 不返回）
    //     DoIceMelting    立即返回  ⇔  temp <  2   （NaN ⇒ unordered ⇒ 走 true 分支 ⇒ 不返回）
    //   ⇒ 两者**都**立即返回 ⇔  temp > -7 && temp < 2。
    
    
    //
    
    
    
    
    
    //   ⇒ 挂在 DoCellSteadyEffects 上即**覆盖两条被点名方法的 1/1 调用面**，无需改动它们。
    
    //   ⇒ 非虚 ⇒ 不可能有 override ⇒ 覆盖 100%。
    //
    // ⚠ 1.7 命名修正（实读所得，不是照抄既有清单）：既有清单/既有文档写的是 `Verse.TempTerrainManager`，
    //   **1.7 上不存在该类型**（探测时记为 NOTFOUND_TYPE，不是「查不到就判不存在」的静默回退）。
    //   真实类型是 **RimWorld.TempTerrainManager**（Verse.Map 的 tempTerrain 字段类型实测即此），
    
    //
    // 机制：**prefix，只跳过「两条 callee 都必然立即返回」的那一段。**
    
    //     「两次纯读 + 一次温度比较」，没有任何写、没有日志、没有随机数消耗
    //     ⇒ 直接 **return false（跳原体）**，玩家可观察行为逐位不变。
    //   未命中 / 守卫不过 / 任何异常 ⇒ 一律 **return true（跑原体）**，绝不吐默认值。
    //   ⚠ 本方法返回 void ⇒ 没有 __result 可写，也**不需要**写；
    //     「跳体不写 __result ⇒ 调用方拿 default」这条坑对 void 返回类型不适用（无值可拿）。
    //   ⚠ ⚠ NaN 一律**不跳**：C# 的 `temp > -7f` 对 NaN 求值为 false，
    
    //     → 走 true 分支继续结冰/融冰。**两侧对 NaN 的判定完全一致**，不存在语义漂移。
    
    //     全在被跳过的早退**之后** ⇒ 跳过不消耗任何随机数 ⇒ **模组确定性/存档回放不受影响**。
    //     （既有审查在 DD1-009 批评扩散 Shuffle「破坏确定性」，本模块刻意不重蹈。）
    //
    // 为什么是 prefix 而不是 postfix（设计优先序：能观测就不改写、能改写就不动方法体，逐条交代如下）：
    //   ① 本条的成本是「**在判定之前**就把 Room 查了」，是**发生前**的浪费。
    //      postfix 只能在原体跑完之后做事，那时 GetRoom 早就已经付过钱了 ⇒ postfix 消灭不了它。
    //      ⇒ 这里 prefix 是**必需的最小手段**，不是偏好问题。（能不用 prefix 就不用，
    //      但「跳过前不发生」这件事只有 prefix 能表达。）
    //   ② 精确锚点：只挂 DoCellSteadyEffects 一个方法，Validate 逐条断言。
    //   ③ 目标方法不在第三方 Mod 的挂载范围内（见本文件末的兼容边界说明），未缩任何功能。
    //   ④ transpiler 一个都没写。
    //
    // 与既有活模块的关系（先查重结论）：
    //   逐条比对了本工程 Source 下全部 G*.cs 的补丁目标，**没有任何模块挂在**
    //   Verse.FreezeManager::DoCellSteadyEffects / DoWaterFreezing / DoIceMelting
    //   / RimWorld.TempTerrainManager::Tick 上 ⇒ 不是活重复，本项在 1.7 上仍是真空。
    //   相邻维度的 G2236（TerrainGrid::TopTerrainAt 合并双 CellToIndex）、
    //   G2237（DeepResourceGrid::GetCellBool 去 IndexToCell 往返）是**不同目标、不同机制**，
    //   由相邻模块各自承担，本模块既不覆盖它们也不改它们。
    //
    // R1（看路径不看方法名）：成本只发生在「每 tick 被采样到的格子进入冻结/融化链」这一条路径上。
    // R2（逐路径点名）：既有审查对 DD1-013 点名 11 个方法，本模块**只**消掉其中被这条早退浪费覆盖的
    //   那一部分，逐条交代见 ContractDescription「覆盖条目」段；**未全覆盖 ⇒ 记 D 级理由 ⇒ 条目终态 = 部分覆盖 / D**
    //   （判定规则：路径逐条都要覆盖，缺一条即部分覆盖，不得记「已修复」）。**模块建出来了 ≠ 条目已修复（终态 = 部分覆盖 / D）。**
    // R3（安全阀）：见 ContractDescription 末段与 Gate.CanUse/Block。
    // R4（生效性闸）：见 ContractDescription「R4」段，节奏常量取自实际 IL 实读。
    [LeanModule("G2251", "FreezeManager 结冰/融冰链：温度死区内跳过 GetRoom 白付查询", 2, HostGen.V17), HarmonyPatch]
    public static class G2251
    {
        public static ModuleState State;
        private const int Slot = 262;
        public const string ContractId = "G2251.D4.2.freeze-room-gate.v1";

        /// ⚠ 2026-10-18 补记：本方法曾经漏写（设计规格要求的五件套中以下一项
        ///   「接运行时降级门」的入口）。缺它 ⇒ `ModuleProbe` 登记行 `nameof(G2251.Bind)`
        ///   编译不过（CS0117）⇒ **整个 dll 编不出来**。
        /// 形状与全部既有模块一致，不引入任何新形态。
        public static void Bind(ModuleState state) { State = state; }

        
        /// Validate 锚点⑥会在真程序集上断言该常量仍在，形态一变即自我 Block。
        private const float FreezeGateC = -7f;

        
        private const float MeltGateC = 2f;

        // ── 运行期诊断计数 ──────────────────────────────────────────────────
        private static long gated;      // 被本模块判定为「两条 callee 必然立即返回」而跳过的次数
        private static long passed;     // 温度落在生效带内、照常回原体的次数
        private static long bypassed;   // Gate 降级放行次数
        private static long faults;     // 异常次数
        private static string targetsFault;

        /// 解析出来的唯一补丁目标。保留成字段是为了 Validate / 冲突检查能看到它到底是什么。
        public static MethodBase Target;

        /// Verse.FreezeManager::map 是 **private** 字段（反射实测 IsPrivate=True），
        ///   编译期拿不到 ⇒ 必须 AccessTools.Field 反射取，且**必须**在 Validate 里断言它还在、类型没变。
        ///   若哪天真拿不到，前缀一律 return true 回原版（绝不拿 null map 去算温度）。
        private static FieldInfo fMap;

        public const string ContractDescription =
            "本模块消除的成本（D4.2-DD1-013，校准 T3）中，\n" +
            "「温度判定之前就把 GetRoom 算出来又丢掉」这一段\n" +
            "  TempTerrainManager 每 tick 采样 ceil(area*0.0006) 格 → 每格进 FreezeManager::DoCellSteadyEffects\n" +
            "  → 购 Odyssey 时顺序调 DoWaterFreezing 与 DoIceMelting，而这两个方法都在**温度判定之前**\n" +
            "    先 GetTemperature、再 GetRoom（= RegionAndRoomQuery.RoomAt → regionGrid 有效区域查找），\n" +
            "    随后才用温度早退 ⇒ 早退分支里那次 GetRoom 的结果被整个丢弃。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  DoCellSteadyEffects(IntVec3)  codeSize=23  instructions=10\n" +
            "    IL get_OdysseyActive / brtrue.s IL / IL ret\n" +
            "    IL call DoWaterFreezing / IL call DoIceMelting / IL ret\n" +
            "  DoWaterFreezing(IntVec3)      codeSize=323 instructions=120\n" +
            "    IL GetTemperature→stloc.0 / IL GetRoom→stloc.1 ★白付\n" +
            "    IL ldloc.0 / IL ldc.r4 -7 / IL ble.un.s IL / IL ret\n" +
            "  DoIceMelting(IntVec3)         codeSize=249 instructions=93\n" +
            "    IL GetTemperature→stloc.0 / IL GetRoom→stloc.1 ★白付\n" +
            "    IL ldloc.0 / IL ldc.r4 2 / IL bge.un.s IL / IL ret\n" +
            "  精确语义（ble.un / bge.un 是 unordered 感知分支）\n" +
            "    DoWaterFreezing 立即返回 ⇔ temp > -7 ；DoIceMelting 立即返回 ⇔ temp < 2 ；\n" +
            "    两者都返回      ⇔ temp > -7 && temp < 2。NaN 在两侧都**不**满足 ⇒ 都不跳。\n" +
            "  静态边（分母 call=241,158 / callvirt=153,565 / newobj=38,560，方法分母 74,301）\n" +
            "    DoCellSteadyEffects call=0 callvirt=1（唯一面 TempTerrainManager::DoCellSteadyEffects）\n" +
            "    DoWaterFreezing    call=1 callvirt=0（唯一面 FreezeManager::DoCellSteadyEffects）\n" +
            "    DoIceMelting       call=1 callvirt=0（唯一面 FreezeManager::DoCellSteadyEffects）\n" +
            "    DoCellSteadyEffects IsVirtual=False / BaseDef=(self) / 同名声明总数=1 ⇒ 覆盖 1/1。\n" +
            "覆盖条目（R2 逐路径交代 —— 本模块只覆盖其中被「早退白付」覆盖的部分）\n" +
            "  ① Verse.Map::MapPostTick —— 未覆盖（逐图节拍本体，见 DD1-014，本模块不碰）。\n" +
            "  ② Verse.FreezeManager::DoCellSteadyEffects —— **已消除**：命中时整段早退被跳过，\n" +
            "     它的 10 条指令本体（1 次 OdysseyActive 读 + 2 次 callee 调用）被 1 次温度读取代。\n" +
            "  ③ Verse.FreezeManager::DoWaterFreezing —— **已消除「早退前的 GetRoom」**这一段成本；\n" +
            "     温度 ≤ -7℃ 的格仍进原体（那里的 GetRoom 是径向循环真需要的，见其 IL）。\n" +
            "  ④ Verse.FreezeManager::DoIceMelting —— 同 ③。\n" +
            "  ⑤ Verse.RegionAndRoomQuery::RoomAt —— **已消除**死区格上的调用\n" +
            "     （量级：每采样格 2 次、250×250 图约 38 采样格/tick ⇒ 约 76 次查询/tick）。\n" +
            "  ⑥ Verse.GenRadial::RadialCellsAround —— 未覆盖（仅命中区才走到，本模块不产生新调用面）。\n" +
            "  ⑦ FreezeManager::CanFreeze —— 未覆盖。 ⑧ FreezeManager::CanMelt —— 未覆盖。\n" +
            "  ⑨ Verse.TerrainGrid::SetTempTerrain —— 未覆盖。 ⑩ RemoveTempTerrain —— 未覆盖。\n" +
            "  ⑪ Verse.FreezeManager::SurroundedByIce —— 未覆盖。\n" +
            "  ⇒ 4/11 路径被消除、其余 7 条仍有真实成本 ⇒ 部分覆盖\n" +
            "    ⇒ **本条目记为 D 级理由（行为风险 HIGH）⇒ 终态 = 部分覆盖 / D，不得记「已修复」**（模块已建 ≠ 条目已修复）。\n" +
            "改什么：只在「原体的两个 callee 都必然立即返回」时跳掉原体。命中路径上原体只做\n" +
            "     「两次纯读 + 一次温度比较」，无写、无日志、**无随机数消耗**\n" +
            "     （两条 callee 的 Rand.Chance 分别在 IL / IL，都在被跳过的早退之后）\n" +
            "     ⇒ 末态逐位一致，唯一可观察差异是耗时；模组确定性与存档回放不受影响。\n" +
            "R3 安全阀：① Gate.CanUse(State) 不成立 ⇒ return true 回原版，并计 bypassed；\n" +
            "     ② 任何异常 ⇒ faults++ + Gate.Block，并 **return true 回原版**\n" +
            "     （⛔ 绝不在 catch 里 return false：一次异常不得把整条冻结链永久钉死成不结冰/不融化）；\n" +
            "     ③ Validate 九项锚点任一不符 ⇒ Gate.Block，永不安装；\n" +
            "     ④ Targets 解析异常 ⇒ 记 targetsFault 并暴露在 Diagnostics，\n" +
            "     ⛔ 不写 `catch { return new MethodBase[0]; }`（那会把原因吞掉、制造假零靶）。\n" +
            "R4 生效性闸：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏导致一次都不触发」。\n" +
            "     闸是「本格当前温度」这一纯函数，对每个被采样格恒定求值，与节奏完全解耦。\n" +
            "     节奏数字**取自 1.7 IL 实读**而非套用别处：RimWorld.TempTerrainManager::Tick\n" +
            "     含 ldc.r4 常量、mul 与 Mathf::CeilToInt 调用（共 87 条指令）\n" +
            "     ⇒ 每 tick 采样 ceil(area*0.0006) 格（250×250 ⇒ ceil(37.5)=38 格/tick ⇒ 上界 76 次 Room 查询/tick）。\n" +
            "     Validate 锚点⑨会断言该 0.0006 常量仍在：若 1.7 改了系数，机制本身依然成立，\n" +
            "     但本合同引用的量级已过期 ⇒ 自我 Block 要求人工复核（防「拿旧文案当已验证」）。\n" +
            "兼容边界：本目标 Verse.FreezeManager::DoCellSteadyEffects 不在\n" +
            "     任何第三方 Mod 的挂载清单内 ⇒ 无需让出，未缩任何功能，未改动对方任何代码。\n" +
            "先查重：Source 下全部 G*.cs 无任何模块挂在 FreezeManager/TempTerrainManager 这三个类型上\n" +
            "     ⇒ 1.7 上仍是真空，本模块非重复。效果评估一律「未验证」。";

        // ── Targets：typeof 强引用，不写 AccessTools.TypeByName ──────────────
        // ⚠⚠ 实测（本工程真踩过）：AccessTools.TypeByName("Verse.Xxx") 在**宿主程序集尚未加载**时返回 null，
        //   而 Targets() 可能早于程序集加载被调用 ⇒ `if (t == null) return new MethodBase[0];`
        
        //   Validate() 跑得晚（程序集已加载）所以照样 PASS —— 这正是它能完整骗过全部验证的原因。
        //   ⇒ 必须 typeof 强引用；且 catch 必须把原因记下来暴露出去，绝不静默返回空数组。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type tFm = typeof(FreezeManager);
                if (tFm == null) { targetsFault = "typeof(Verse.FreezeManager) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = tFm.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                MethodInfo hit = null;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "DoCellSteadyEffects") continue;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != typeof(IntVec3)) continue;
                    if (ms[i].ReturnType != typeof(void)) continue;
                    hit = ms[i];
                }
                Target = hit;
                if (Target == null)
                    targetsFault = "Verse.FreezeManager 上没有恰收 1 个 IntVec3 且返回 void 的 DoCellSteadyEffects";
            }
            catch (Exception ex)
            {
                // ⛔ 不用 `catch { return new MethodBase[0]; }`：那会吞掉原因、制造假零靶。
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：九项形状锚点，任一不符即自我 Block ─────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2251要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2251宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tFm = typeof(FreezeManager);
            if (tFm == null) return "G2251 Verse.FreezeManager 类型解析不到";

            int sameName = 0;
            MethodInfo entry = null;
            foreach (MethodInfo mi in tFm.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "DoCellSteadyEffects") continue;
                sameName++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(IntVec3) && mi.ReturnType == typeof(void)) entry = mi;
            }
            if (sameName != 1) return "G2251锚点①失败：FreezeManager 上名为 DoCellSteadyEffects 的方法数=" + sameName + "，要求恰好1";
            if (entry == null) return "G2251锚点①失败：DoCellSteadyEffects(IntVec3)->void 签名缺失";

            // 锚点②：非虚 ⇒ 不可能有 override ⇒ 挂本体即覆盖全部调用面。
            if (entry.IsVirtual)
                return "G2251锚点②失败：DoCellSteadyEffects 变成 virtual 了，可能存在派生 override（1.7 实测 IsVirtual=False）";

            // 锚点②b：map 字段必须还在且类型没变（它是 private，前缀要靠反射读它）。
            FieldInfo fmField = AccessTools.Field(tFm, "map");
            if (fmField == null) return "G2251锚点②b失败：Verse.FreezeManager::map 字段取不到（私有字段已消失）";
            if (fmField.FieldType != typeof(Map))
                return "G2251锚点②b失败：FreezeManager::map 字段类型=" + fmField.FieldType.FullName + "，要求 Verse.Map";

            List<DecodedInsn> entryBody; string why;
            if (!TryDecode(entry, out entryBody, out why)) return "G2251 DoCellSteadyEffects IL 解码失败：" + why;

            // 锚点③：指令数与字节数（1.7 实测 10 / 23）。
            if (entryBody.Count != 10)
                return "G2251锚点③失败：DoCellSteadyEffects 指令数=" + entryBody.Count + "，要求 10（1.7 实测形态已变）";
            if (CodeSizeOf(entry) != 23)
                return "G2251锚点③失败：DoCellSteadyEffects codeSize=" + CodeSizeOf(entry) + "，要求 23（1.7 实测形态已变）";

            // 锚点④：★ 入口本体形状 —— OdysseyActive 门 + 恰好各一次两个 callee。
            if (CountMethodFullName(entryBody, "Verse.ModsConfig", "get_OdysseyActive") != 1)
                return "G2251锚点④失败：DoCellSteadyEffects 内 get_OdysseyActive 调用数≠1（Odyssey 门形状已变）";
            if (CountMethodFullName(entryBody, "Verse.FreezeManager", "DoWaterFreezing") != 1)
                return "G2251锚点④失败：DoCellSteadyEffects 内 DoWaterFreezing 调用数≠1";
            if (CountMethodFullName(entryBody, "Verse.FreezeManager", "DoIceMelting") != 1)
                return "G2251锚点④失败：DoCellSteadyEffects 内 DoIceMelting 调用数≠1";

            List<DecodedInsn> waterBody, meltBody;
            if (!TryDecode(PickByName(tFm, "DoWaterFreezing"), out waterBody, out why))
                return "G2251 DoWaterFreezing IL 解码失败：" + why;
            if (!TryDecode(PickByName(tFm, "DoIceMelting"), out meltBody, out why))
                return "G2251 DoIceMelting IL 解码失败：" + why;

            // 锚点⑤：★ 缺陷本体与**顺序**（DoWaterFreezing / DoIceMelting 各查一遍）。
            //   若原版哪天自己把 GetRoom 挪到温度判定之后，本模块就没有成本可消了 ⇒ 拒绝安装。
            //   ⚠⚠ 这里的数字**全部是在真程序集上实测出来的**，不是照抄 IL 转储的观感：
            //     最初把 DoWaterFreezing 的 GetRoom 断言成「恰 1 次」⇒ Validate 报
            //     「GetRoom 调用数≠1」⇒ 反射诊断打出来真实值是 **2**
            
            //     这条教训与上文的判定要求同源：**别拿「读了方法体头部」当已验证**。
            //   实测指令序（索引:指令）：
            
            
            //   ⇒ GetRoom 在**温度门之前**（索引 8 < 12）就是本模块要消的那笔白付；
            //   ⇒ Rand::Chance 在**温度门之后** ⇒ 跳过该段不消耗任何随机数（机器化验证，见⑤d）。
            int wTemp = IndexOfCall(waterBody, "Verse.GridsUtility", "GetTemperature");
            int wRoom = IndexOfCall(waterBody, "Verse.GridsUtility", "GetRoom");
            int wGate = IndexOfFirstBranch(waterBody, 0, OpCodes.Ble_Un_S, OpCodes.Bge_Un_S, OpCodes.Ble_S, OpCodes.Bge_S);
            int wRet  = IndexOfRet(waterBody, 0);
            int wRng  = IndexOfCall(waterBody, "Verse.Rand", "Chance");
            if (CountMethodFullName(waterBody, "Verse.GridsUtility", "GetTemperature") != 1)
                return "G2251锚点⑤a失败：DoWaterFreezing 内 GetTemperature 调用数≠1";
            if (CountMethodFullName(waterBody, "Verse.GridsUtility", "GetRoom") != 2)
                return "G2251锚点⑤b失败：DoWaterFreezing 内 GetRoom 调用数=" +
                       CountMethodFullName(waterBody, "Verse.GridsUtility", "GetRoom") +
                       "，要求 2（早退前 1 次 + 径向循环内 1 次；形态已变，无成本可消）";
            if (!(wTemp >= 0 && wTemp < wRoom && wRoom < wGate && wGate < wRet))
                return "G2251锚点⑤c失败：DoWaterFreezing 指令序不符 GetTemperature[" + wTemp +
                       "] < GetRoom[" + wRoom + "] < 温度门[" + wGate + "] < ret[" + wRet +
                       "] —— GetRoom 已不在温度判定之前，本模块无成本可消，拒绝安装";
            if (wRng < 0 || wRng <= wGate)
                return "G2251锚点⑤d失败：DoWaterFreezing 的 Rand::Chance 索引=" + wRng +
                       "，未落在温度门[" + wGate + "] 之后 ⇒ 跳过该段会消耗随机数、破坏确定性，拒绝安装";

            int mTemp = IndexOfCall(meltBody, "Verse.GridsUtility", "GetTemperature");
            int mRoom = IndexOfCall(meltBody, "Verse.GridsUtility", "GetRoom");
            int mGate = IndexOfFirstBranch(meltBody, 0, OpCodes.Ble_Un_S, OpCodes.Bge_Un_S, OpCodes.Ble_S, OpCodes.Bge_S);
            int mRet  = IndexOfRet(meltBody, 0);
            int mRng  = IndexOfCall(meltBody, "Verse.Rand", "Chance");
            if (CountMethodFullName(meltBody, "Verse.GridsUtility", "GetTemperature") != 1)
                return "G2251锚点⑤a失败：DoIceMelting 内 GetTemperature 调用数≠1";
            if (CountMethodFullName(meltBody, "Verse.GridsUtility", "GetRoom") != 2)
                return "G2251锚点⑤b失败：DoIceMelting 内 GetRoom 调用数=" +
                       CountMethodFullName(meltBody, "Verse.GridsUtility", "GetRoom") +
                       "，要求 2（早退前 1 次 + 径向循环内 1 次；形态已变，无成本可消）";
            if (!(mTemp >= 0 && mTemp < mRoom && mRoom < mGate && mGate < mRet))
                return "G2251锚点⑤c失败：DoIceMelting 指令序不符 GetTemperature[" + mTemp +
                       "] < GetRoom[" + mRoom + "] < 温度门[" + mGate + "] < ret[" + mRet +
                       "] —— GetRoom 已不在温度判定之前，本模块无成本可消，拒绝安装";
            if (mRng < 0 || mRng <= mGate)
                return "G2251锚点⑤d失败：DoIceMelting 的 Rand::Chance 索引=" + mRng +
                       "，未落在温度门[" + mGate + "] 之后 ⇒ 跳过该段会消耗随机数、破坏确定性，拒绝安装";

            // 锚点⑥：门槛常量必须仍在两个 callee 的方法体里（本模块的 -7 / 2 逐字取自这里）。
            if (CountFloatOperand(waterBody, FreezeGateC) != 1)
                return "G2251锚点⑥失败：DoWaterFreezing 内立即数 " + FreezeGateC + " 出现次数≠1 —— 冻结门槛已变，本模块门槛值失去来源，拒绝安装";
            if (CountFloatOperand(meltBody, MeltGateC) != 1)
                return "G2251锚点⑥失败：DoIceMelting 内立即数 " + MeltGateC + " 出现次数≠1 —— 融化门槛已变，本模块门槛值失去来源，拒绝安装";

            // 锚点⑦：★ 解码器正对照 —— 同一方法体里另一个**已知非零**的调用必须读得出来。
            if (CountMethodFullName(waterBody, "Verse.FreezeManager", "CanFreeze") < 1)
                return "G2251锚点⑦（正对照）失败：DoWaterFreezing 内读不到 CanFreeze 调用 —— 判定为解码器缺陷，不作 IL 判负";
            if (CountMethodFullName(entryBody, "Verse.FreezeManager", "DoWaterFreezing") < 1)
                return "G2251锚点⑦（正对照）失败：DoCellSteadyEffects 内读不到 DoWaterFreezing 调用 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑧：★ 解码器负对照 —— 编造名必须精确为 0（否则说明匹配判据本身不可信）。
            int negEntry = CountMethodFullName(entryBody, "Verse.FreezeManager", "FabricatedMethodG2251");
            if (negEntry != 0)
                return "G2251锚点⑧（负对照）异常：DoCellSteadyEffects 内编造名命中=" + negEntry + " ≠ 0，匹配判据不可信";
            int negWater = CountMethodFullName(waterBody, "Verse.FreezeManager", "FabricatedMethodG2251");
            if (negWater != 0)
                return "G2251锚点⑧（负对照）异常：DoWaterFreezing 内编造名命中=" + negWater + " ≠ 0，匹配判据不可信";

            
            //   本模块与节奏解耦，此锚点只为保证「本合同引用的量级」与 1.7 实际一致（防拿旧文案当已验证）。
            Type tTtm = typeof(RimWorld.TempTerrainManager);
            if (tTtm == null) return "G2251 RimWorld.TempTerrainManager 类型解析不到（R4 节奏锚点无处安放）";
            MethodInfo ttmTick = PickByName(tTtm, "Tick") as MethodInfo;
            if (ttmTick == null) return "G2251 RimWorld.TempTerrainManager::Tick 取不到（R4 节奏锚点无处安放）";
            List<DecodedInsn> tickBody;
            if (!TryDecode(ttmTick, out tickBody, out why)) return "G2251 TempTerrainManager::Tick IL 解码失败：" + why;
            if (CountFloatOperand(tickBody, 0.0006f) < 1)
                return "G2251锚点⑨失败：TempTerrainManager::Tick 内不再有 0.0006 采样系数 —— 1.7 节奏已变，" +
                       "本模块机制本身仍成立但合同量级已过期，拒绝安装直到人工复核";

            return null;
        }

        // ── prefix：只在「两个 callee 都必然立即返回」时跳原体 ─────────────────
        // ⚠ 极性：本方法返回 void ⇒ 没有 __result 要写。
        //   **命中（要跳过）= return false**；守卫 / 未命中 / catch 一律 **return true（跑原体）**。
        //   ⛔ catch 里绝不 return false：一次异常不得把整条链永久钉死（那会让水永不结冰/冰永不化）。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(FreezeManager __instance, object[] __args, MethodBase __originalMethod)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || __args == null || __args.Length != 1) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!ModsConfig.OdysseyActive) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原体在未启用 Odyssey 时整体空跑 ⇒ 无需再读温度/房间

                // ⚠ 用 __args[0] 取格，不按**参数名**注入：参数名一旦在 1.7 改名，
                //   按名注入会静默拿到 default(IntVec3)=(0,0,0) ⇒ 对 (0,0) 判温度 ⇒ 误跳/误不跳。
                //   上一句的 __args.Length!=1 就是这条的兜底；Validate 锚点①已断言签名恰为 1 个 IntVec3。
                if (!(__args[0] is IntVec3)) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                IntVec3 c = (IntVec3)__args[0];

                // FreezeManager::map 是 private ⇒ 反射取；取不到就回原版，绝不拿 null map 算温度。
                if (fMap == null)
                {
                    fMap = AccessTools.Field(typeof(FreezeManager), "map");
                    if (fMap == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                }
                Map map = fMap.GetValue(__instance) as Map;
                if (map == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }     // 原版此刻也会 NRE ⇒ 放行保持原样

                float temp = GridsUtility.GetTemperature(c, map);

                // 与原体逐字同构：DoWaterFreezing 立即返回 ⇔ temp > FreezeGateC；
                //                  DoIceMelting    立即返回 ⇔ temp <  MeltGateC。
                // ⚠ NaN：两个比较对 NaN 都为 false ⇒ 不跳 ⇒ 回原体由原体自己的
                
                if (temp > FreezeGateC && temp < MeltGateC)
                {
                    gated++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 跳原体：这段只有两次纯读 + 一次比较，无写、无 RNG 消耗
                }

                passed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 温度在生效带内 ⇒ 原体的 GetRoom 是真需要的 ⇒ 照跑
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ 一律回原版：一次异常不得把该格的冻结/融化永久钉死。
                try { Gate.Block(State, "G2251.freeze-room-gate/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(FreezeManager), typeof(RimWorld.TempTerrainManager));
        }

        public static void Clear()
        {
            gated = passed = bypassed = faults = 0;
            targetsFault = null;
            Target = null;
            fMap = null;
        }

        public static string Report()
        {
            return "G2251 死区跳原体=" + gated + "｜生效带回原体=" + passed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2251 死区跳原体=" + gated +
                "｜生效带内回原体=" + passed +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜门槛=" + FreezeGateC + "℃.." + MeltGateC + "℃(开区间)·NaN不跳" +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        
        
        //    未知 OperandType 直接抛，绝不静默走默认值；未映射即 return false，不作 IL 判负）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛。
        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static int CodeSizeOf(MethodBase mb)
        {
            try
            {
                MethodBody b = mb == null ? null : mb.GetMethodBody();
                if (b == null) return -1;
                byte[] ilb = b.GetILAsByteArray();
                return ilb == null ? -1 : ilb.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2251", e); return -1; }
        }

        private static MethodBase PickByName(Type t, string name)
        {
            if (t == null) return null;
            MethodBase[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                           | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) return ms[i];
            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null;
            // 判据 9：抽象 / 接口方法 GetMethodBody() 返回 null ⇒ 解码前判空
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch (Exception e) { err = "GetMethodBody 抛异常: " + e.GetType().Name; return false; }
            if (body == null) { err = "GetMethodBody 返回 null（抽象/接口/无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "GetILAsByteArray 为空"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2251", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2251", e); }

            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];

                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int slot = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start]);
                int len = StepTable[slot];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }

                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                OperandType ot = standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                int opnd = opndRaw;
                switch (ot)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)ilb[opnd]; break;
                    case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)ilb[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.InlineString:
                        try { ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); } catch (Exception e) { err = "string 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineTok:
                        try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "tok 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineSig:
                        ci.operand = "<standalonesig:" + BitConverter.ToInt32(ilb, opnd) + ">";
                        break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(ilb, opnd);
                            int baseB = start + len;
                            List<int> tg = new List<int>();
                            for (int k = 0; k < n; k++) tg.Add(baseB + BitConverter.ToInt32(ilb, opnd + 4 + 4 * k));
                            ci.operand = tg.ToArray();
                            break;
                        }
                    default: throw new Exception("UNMAPPED OperandType in decoder: " + ot);
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度: " + i + " != " + ilb.Length; return false; }
            result = list;
            return true;
        }

        /// 按「声明类型全名 + 方法名」计数调用点。
        /// 跨程序集引用侧解析出的 DeclaringType 仍是定义侧类型，故该判据可跨程序集使用。
        private static int CountMethodFullName(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null) continue;
                if (got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        
        private static int CountFloatOperand(List<DecodedInsn> body, float value)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                object o = body[i].operand;
                if (o is float && (float)o == value) n++;
            }
            return n;
        }

        /// 锚点⑤用：第一个「声明类型全名 + 方法名」匹配的调用点的**指令索引**，找不到返 -1。
        private static int IndexOfCall(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                return i;
            }
            return -1;
        }

        /// 锚点⑤用：从 fromIndex 起第一个属于给定集合的分支指令的索引，找不到返 -1。
        
        private static int IndexOfFirstBranch(List<DecodedInsn> body, int fromIndex, params OpCode[] set)
        {
            if (body == null) return -1;
            for (int i = (fromIndex < 0 ? 0 : fromIndex); i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                for (int k = 0; k < set.Length; k++)
                {
                    if (o == set[k]) return i;
                }
            }
            return -1;
        }

        
        private static int IndexOfRet(List<DecodedInsn> body, int fromIndex)
        {
            if (body == null) return -1;
            for (int i = (fromIndex < 0 ? 0 : fromIndex); i < body.Count; i++)
            {
                if (body[i].opcode == OpCodes.Ret) return i;
            }
            return -1;
        }
    }
}
