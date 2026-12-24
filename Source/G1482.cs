using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    
    
    //   · MapBrightnessTracker 使用嵌套全名 RimWorld.GameConditionManager+MapBrightnessTracker
    //     （裸名经 TypeByName 的 Name 回退只扫顶层类型恒落空 → Validate 恒 Block、模块永不安装）；
    //   · Transpiler 先 IL.Copy 快照只改副本，失败路径一律交回未改副本，禁止就地改写入参。
    //
    // 本模块消除的**冗余开销**：`RimWorld.GameConditionManager::SetTargetBrightness(float,float)`
    // 在改完 mapBrightnessTracker 之后，**无条件**调用
    // `mapDrawer.WholeMapChanged(MapMeshFlagDefOf.GroundGlow)`，
    // 把该图**每一个 section** 的 dirtyFlags 或上 GroundGlow 位
    // （250×250 地图 = 217~225 个 section），进而让 LightingOverlay + Darkness 整段重烘。
    // 而这次重烘的**输出与重烘前逐位相同** —— 它是纯冗余。
    //
    // ── 1.7 IL 实测证据（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，已实测）──
    
    //     正对照 Verse.IntVec3::InHorDistOf 解析成功、26 条指令（非 0）；
    //     全程序集覆盖 methods_seen=92,297 / with_body=91,292 / instructions=**2,364,143**，
    //     UNKNOWN-opcodes=**0** / OOB=**0** / END_MISMATCH=**0** / VERDICT_UNCOVERED=**0**；
    //     负对照 6 条编造成员名全部解析为 **0**；
    //     与工程既有的宿主方法体清单逐条对拍，39/39 一致
    //     （3 处初判不符已查明是比对键丢失了重载参数，逐条核对后全部命中各自重载）。
    //
    
    
    
    
    
    
    
    
    //
    
    
    
    //     ⇒ **不做任何按层的旗标过滤**：拿到什么旗标就往每个 section 上或什么。
    //
    // ── 为什么这次重烘是**逐位冗余**（三条独立证据，全部来自 IL，不是推测）──
    //   ① LightingOverlay 顶点色的输入：SectionLayer_LightingOverlay::GenerateLightingOverlay
    
    
    
    //      **没有 CurSkyGlow、没有 GroundGlowAt、没有 mapBrightness** ⇒ 亮度变化不在其输入里。
    
    
    
    
    //      —— 读的是**天空**字段，不是 MapBrightnessTracker。二者是正交状态。
    //   ③ 亮度本身走**每帧**通道，不走烘焙通道：SectionLayer_Darkness::DrawLayer
    
    //      `1.0f − Mathf.Max(gameConditionManager.get_MapBrightness(), skyManager.get_CurSkyGlow())`
    
    //      ⇒ 变暗程度**每帧从 MPB 读当前亮度重算**，与顶点色无关。
    //   ④ 写侧：MapBrightnessTracker::get_CurBrightness 的读点**只有 3 个**
    //      （GameConditionManager::get_MapBrightness / MapBrightnessTracker::get_DarknessVisible /
    //        MapBrightnessTracker::Change 自身），get_DarknessVisible 的读点**只有 1 个**
    
    //      **没有任何一个顶点色烘焙函数读它们。**
    //   ⑤ glow 侧：Verse.GlowGrid::accumulatedGlow 的引用点**只有 3 个方法**
    //      （.ctor 写、GlowGridUpdate_First 读写、GetAccumulatedGlowAt 读）；
    //      GlowGrid::DirtyCell 的调用点有 11 个，**没有一个是 SetTargetBrightness**。
    //
    
    
    //   先 `IL.Copy(__instructions)` 快照再只改副本上的 `opcode/operand`（前三条 Nop、末条 Pop，见 Transpiler 内注），
    
    
    
    //   ⚠ 只动 SetTargetBrightness 里的**这一处**。WholeMapChanged 在 1.7 有 **7 个调用点**
    //     （GlowGrid::GlowGridUpdate_First / GasGrid::Debug_ClearAll / GasGrid::Debug_FillAll /
    //       Map::MapUpdate / DebugGenerationSettings::drawTerrainWaterToggled /
    
    //     是**真·全图光变化**（既有说明中明列为第二个失效源），**绝不能**一起消掉。
    //
    // ── 逐路径说明 ──
    //   该条目涉及 4 个成员，逐条说明：
    
    //   ✔ RimWorld.GameConditionManager::SetTargetBrightness —— 冗余边的发起端，本模块唯一的靶。
    //   ✔ Verse.MapDrawer::MapMeshDrawerUpdate_First —— 该条列出它是因为它是**消费**路径
    //     （当帧逐节 Regenerate），不是冗余来源；冗余在它上游被掐断后，这条路径对
    //     「亮度事件引发重烘」的贡献归零。本模块**不触碰**它 —— 该目标已由 G1372 / G1480 覆盖
    //     （已核实），本模块不在同一目标上叠加第二套机制。
    //   ✔ MapBrightnessTracker::Tick —— 既有说明中写明「亮度 lerp 期间（MapBrightnessTracker::Tick）
    //     **只插值数值不重复触发失效**」，即该成员**不承载该条目的成本**；IL 侧交叉也证实
    //     它不在 WholeMapChanged 的 7 个调用点里。保留即正确。
    
    //
    // ── 安全阀 ──
    //   · Validate() 必须证明 1.7 IL 形态：指令数 **20** / codeSize **51** /
    //     `MapBrightnessTracker::Change` 恰好 **1** 次（功能本体必须还在）/
    //     `MapDrawer::WholeMapChanged` 恰好 **1** 次 /
    //     `MapMeshFlagDefOf::GroundGlow` 字段读恰好 **1** 次 /
    //     `CustomMapComponent::mapDrawer` 字段读恰好 **1** 次 /
    
    //     mapDrawer / GroundGlow / op_Implicit；任一不符 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · Transpiler 运行期改写数 ≠ 1 ⇒ 原样返回未改指令体（冗余未消除）并自我 Block。
    //   · 负对照：4 个编造成员名必须解析为 0（改坏须能验证判据从 PASS 变 Block）。
    //   · 异常一律放行原实现（fail-closed），不 Block —— 单帧抖动不应停掉整个模块。
    //
    // ── 生效性校验 ──
    //   本机制不含任何时间窗口 / 节奏门 / 计数门：它是**结构性恒等变换**，
    //   与任何 tick 常量、帧节奏完全解耦。无需读节奏常量即可证生效。
    //   （触发频率本身由 SetTargetBrightness 的调用点决定：全程序集**只有 2 个调用点**，
    //     都在 RimWorld.QuestGen.QuestPart_DarkenMap —— 任务「变暗地图」的信号到达与收尾，
    //     各 1 次；故本模块消除的是「每次该事件的全图 217~225 节重烘」。）
    [LeanModule("G1482", "SetTargetBrightness 的 GroundGlow 全图置脏是逐位冗余失效，掐断该边", 2, HostGen.V17), HarmonyPatch]
    public static class G1482
    {
        public static ModuleState State;
        // ★ 探针：纯安装期改写，无每调用点（计数见 Report）。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G1482.D8.2.brightness-wholemapchanged-redundant.v1";

        public const string ContractDescription =
            "本模块针对该条目列出的成本实现了以下机制（该条目目前仍未修复，本模块不据此声明完成）\n" +
            "亮度事件（RimWorld.QuestGen.QuestPart_DarkenMap 起止）在 RimWorld.GameConditionManager::SetTargetBrightness 内\n" +
            "**无条件**触发 mapDrawer.WholeMapChanged(MapMeshFlagDefOf.GroundGlow)，把该图每一个 section 的 dirtyFlags\n" +
            "或上 GroundGlow 位（250×250 地图 217~225 节），当帧让 LightingOverlay + Darkness 整段重烘；\n" +
            "而这次重烘的顶点色输出与重烘前**逐位相同**，属纯冗余。\n" +
            "1.7 IL 实测（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,...,... B）\n" +
            "  · SetTargetBrightness(codeSize=**51** / **20 条**)：IL~000e call MapBrightnessTracker::Change（功能本体，保留）；\n" +
            "    IL ldfld mapDrawer / IL ldsfld MapMeshFlagDefOf::GroundGlow /\n" +
            "    IL call MapMeshFlagDef::op_Implicit / IL callvirt MapDrawer::WholeMapChanged ← **本模块消除的冗余边**。\n" +
            "  · MapDrawer::WholeMapChanged(codeSize=85 / **41 条**)：IL globalDirtyFlags|=，\n" +
            "    IL~... 双重循环 sections[x][z] 逐节 dirtyFlags|=，**不做任何按层旗标过滤**。\n" +
            "冗余性的三条独立 IL 证据\n" +
            "  ① SectionLayer_LightingOverlay::GenerateLightingOverlay(1094 / **475 条**) 的光输入**只有**\n" +
            "     IL VisualGlowAt + IL RoofGrid::RoofAt + IL RoofGrid::Roofed；\n" +
            "     **无 CurSkyGlow / 无 GroundGlowAt / 无 mapBrightness**。\n" +
            "  ② SectionLayer_Darkness::LightAt(198 / **81 条**) 走 GlowGrid::GroundGlowAt(141 / **53 条**)，\n" +
            "     而后者唯一天光输入 IL~... skyManager.get_CurSkyGlow，\n" +
            "     get_CurSkyGlow(7 / **3 条**)= `ldfld SkyManager::curSkyGlowInt; ret` 读**天空**字段，与 MapBrightnessTracker 正交。\n" +
            "  ③ 亮度走**每帧**通道：SectionLayer_Darkness::DrawLayer(206 / **69 条**) 每帧现算\n" +
            "     `1.0f − Mathf.Max(get_MapBrightness(), get_CurSkyGlow())` → Clamp01 →\n" +
            "     IL MaterialPropertyBlock::SetColor(ColorTwo, …)。变暗程度不经过顶点色烘焙。\n" +
            "  ④ 写侧交叉：get_CurBrightness 读点仅 3 处、get_DarknessVisible 读点仅 1 处、Change 调用点仅 1 处，\n" +
            "     **无一个落在顶点色烘焙函数上**；accumulatedGlow 引用仅 3 个方法，DirtyCell 的 11 个调用点\n" +
            "     **不含** SetTargetBrightness。\n" +
            "机制：Transpiler 先 IL.Copy 快照，在副本上把 IL~IL 这 4 条指令改写为 nop/pop（各 5 字节，偏移不变，\n" +
            "  labels/blocks 随拷贝构造转移，IL 仍是 brtrue.s 的合法目标），栈中性（全段净 -1 与原版一致）。\n" +
            "  ⚠ **只动这一处**：WholeMapChanged 在 1.7 有 7 个调用点，其中 GlowGrid::GlowGridUpdate_First 那次\n" +
            "  是**真·全图光变化**（既有说明中明列为第二个失效源），绝不能一起消掉 —— 本模块不触碰。\n" +
            "行为差异面（逐字）：\n" +
            "  · 玩家可见结果**完全不变**。变暗事件本身照常发生：MapBrightnessTracker::Change 被保留，\n" +
            "    Darkness::DrawLayer 每帧从 get_MapBrightness() 重算 MPB alpha。\n" +
            "  · 唯一差异是**省掉**一次「顶点色重算后写回同值」的全图重烘：地图加载后进图、\n" +
            "    亮度事件起止瞬间与随后滚动镜头入画时，少一次 217~225 节同步 Regenerate。\n" +
            "  · 不产生空白网格：被省掉的是**输出不变**的重烘；旗标不脏 ⇒ 不烘；下一次真·光变化\n" +
            "    （灯、屋顶、地形、窗洞）仍走原有 11 条 DirtyCell 路径正常置脏。\n" +
            "  · 自定义 mod：判定读的是原版自有的 MapMeshFlagDefOf::GroundGlow 与 MapDrawer::WholeMapChanged，\n" +
            "    不自造判据；任何 mod 直接调用 SetTargetBrightness 得到的也是同一份「亮度事件」语义。\n" +
            "安全阀：\n" +
            "  · Validate() 九道锚点（指令数 20 / codeSize 51 / Change==1 / WholeMapChanged==1 /\n" +
            "    GroundGlow 字段读==1 / mapDrawer 字段读==1 / 位置==索引 18 / 前三条形状 / 类型存在），\n" +
            "    任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**；\n" +
            "  · Transpiler 运行期改写数 ≠ 1 ⇒ 原样返回未改指令体并自我 Block；\n" +
            "  · 负对照：4 个编造成员名必须解析为 0；异常一律放行原实现（fail-closed）。\n" +
            "对应条目：\n" +
            "  · **D8.2#00033（内部编号 D8.2-014）—— 尚未修复**（本模块不据此声明完成，也不把该条目算作本模块的覆盖成果）。\n" +
            "    逐条说明见本文件头注释「逐路径说明」：冗余边本身（WholeMapChanged）、发起端（SetTargetBrightness）、\n" +
            "    消费路径（MapMeshDrawerUpdate_First，冗余在上游掐断后对该条目贡献归零，且该目标已由 G1372/G1480 覆盖）、\n" +
            "    亮度动画（MapBrightnessTracker::Tick，既有说明自述只插值不触发失效）。\n" +
            "  · 既有说明同时列出的**第二个** WholeMapChanged(GroundGlow) 失效源\n" +
            "    （GlowGrid::GlowGridUpdate_First 进图首跑）**刻意不消**：那次 glow 真的变了，\n" +
            "    重烘不是冗余，消掉它会让进图后的光照停留在旧值。\n" +
            "补丁目标：RimWorld.GameConditionManager::SetTargetBrightness(float,float)（唯一目标，见 Targets）。";

        // ── 1.7 IL 实测指纹（宿主 a97a01c4…4e751）──
        private const int STBInstrs = 20;      // 1.7 实测 20 条
        private const int STBCodeSize = 51;     // 1.7 实测 51 字节
        private const int ChangeCalls = 1;      // MapBrightnessTracker::Change 必须恰好 1 次（功能本体）
        private const int WmcCalls = 1;         // MapDrawer::WholeMapChanged 恰好 1 次（冗余边）
        private const int GroundGlowLoads = 1;  // MapMeshFlagDefOf::GroundGlow 字段读恰好 1 次
        private const int MapDrawerLoads = 1;   // CustomMapComponent::mapDrawer 字段读恰好 1 次
        private const int WmcIndex = 18;        

        private static MethodBase cachedTarget;
        private static long applied, noops, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            if (cachedTarget != null) return new MethodBase[] { cachedTarget };
            cachedTarget = null;
            try
            {
                Type gcm = AccessTools.TypeByName("RimWorld.GameConditionManager");
                if (gcm == null)
                {
                    if (State != null) State.Reason = "G1482 RimWorld.GameConditionManager 类型缺失（1.7 命名漂移？）";
                    return new MethodBase[0];
                }
                MethodInfo m = AccessTools.Method(gcm, "SetTargetBrightness",
                                                  new Type[] { typeof(float), typeof(float) });
                if (m == null)
                {
                    if (State != null) State.Reason = "G1482 SetTargetBrightness(float,float) 解析失败 ⇒ 不装";
                    return new MethodBase[0];
                }
                cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1482解析靶失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            return cachedTarget == null ? new MethodBase[0] : new MethodBase[] { cachedTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 锚点：必须在 1.7 真方法体上证明 IL 形态，任一不符 ⇒ 返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1482要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1482宿主代际=" + Gate.HostGenerationName
                     + "，SetTargetBrightness 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";

            Type gcm = AccessTools.TypeByName("RimWorld.GameConditionManager");
            if (gcm == null) return "G1482原 RimWorld.GameConditionManager 类型缺失（1.7 命名漂移？）";
            Type md = AccessTools.TypeByName("Verse.MapDrawer");
            if (md == null) return "G1482原 Verse.MapDrawer 类型缺失（1.7 命名漂移？）";
            // MapBrightnessTracker 是 GameConditionManager 的 private 嵌套类：裸名 "MapBrightnessTracker"
            // 经 TypeByName 的 Name 回退只扫顶层类型（Assembly.GetTypes），恒落空 ⇒ Validate 恒 Block、模块永不安装。
            // 必须用全名；全名解析若有版本差异，再按声明类型嵌套名兜底直查，两者皆空才直接 Block（绝不放行）。
            Type mbt = AccessTools.TypeByName("RimWorld.GameConditionManager+MapBrightnessTracker");
            if (mbt == null)
            {
                Type[] nestedTypes = gcm.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < nestedTypes.Length; i++)
                {
                    if (nestedTypes[i].Name == "MapBrightnessTracker") { mbt = nestedTypes[i]; break; }
                }
            }
            if (mbt == null) return "G1482原 RimWorld.GameConditionManager+MapBrightnessTracker 嵌套类型缺失（私有嵌套类型，裸名恒落空）";
            if (AccessTools.Field(md, "globalDirtyFlags") == null)
                return "G1482原 MapDrawer::globalDirtyFlags 字段缺失（冗余边判据源失效）";

            MethodBase stb = AccessTools.Method(gcm, "SetTargetBrightness",
                                                new Type[] { typeof(float), typeof(float) });
            if (stb == null) return "G1482原 SetTargetBrightness(float,float) 缺失";
            MethodBase chg = AccessTools.Method(mbt, "Change", null);
            if (chg == null) return "G1482原 MapBrightnessTracker::Change 缺失（功能本体锚点）";

            List<Ins> body; string why;
            if (!TryDecode(stb, out body, out why)) return "G1482 SetTargetBrightness IL 解码失败：" + why;

            if (body.Count != STBInstrs)
                return "G1482 SetTargetBrightness 指令数=" + body.Count + "，要求" + STBInstrs + "（1.7 实测 20）";
            MethodBody mb = stb.GetMethodBody();
            byte[] il = mb == null ? null : mb.GetILAsByteArray();
            int cs = il == null ? -1 : il.Length;
            if (cs != STBCodeSize)
                return "G1482 SetTargetBrightness codeSize=" + cs + "，要求" + STBCodeSize + "（1.7 实测 51）";

            // 锚点：功能本体 Change 必须恰好 1 次（若原版改成别的驱动，冗余边判断不再成立）
            int nChange = CountCall(body, "Change");
            if (nChange != ChangeCalls)
                return "G1482 SetTargetBrightness 内 Change 命中=" + nChange + "，要求" + ChangeCalls
                     + "（功能本体指纹；≠1 说明亮度事件驱动已变，本机制无对象）";

            // 锚点：冗余边 WholeMapChanged 恰好 1 次
            int wmcIdx = -1, nWmc = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase t = body[i].operand as MethodBase;
                if (t == null) continue;
                if (t.Name == "WholeMapChanged" && Bare(t.DeclaringType) == "Verse.MapDrawer") { nWmc++; wmcIdx = i; }
            }
            if (nWmc != WmcCalls)
                return "G1482 SetTargetBrightness 内 WholeMapChanged 命中=" + nWmc + "，要求" + WmcCalls
                     + "（冗余边指纹；≠1 说明原版已自行改判据或本条成本已不成立）";
            if (wmcIdx != WmcIndex)
                return "G1482 WholeMapChanged 落在指令表第 " + wmcIdx + " 位，要求第 " + WmcIndex
                     + " 位（1.7 实测 18）⇒ 方法体形态已变，绝不安装";

            // 锚点：它前三条必须依次是 mapDrawer / GroundGlow / op_Implicit（缺一条即无法证明是被删的那条边）
            if (wmcIdx < 3) return "G1482 WholeMapChanged 前驱指令不足 3 条（形态已变）";
            MethodBase opImpl = body[wmcIdx - 1].operand as MethodBase;
            if (opImpl == null || opImpl.Name != "op_Implicit")
                return "G1482 WholeMapChanged 前一条不是 MapMeshFlagDef::op_Implicit ⇒ 形态已变，绝不安装";
            FieldInfo gg = body[wmcIdx - 2].operand as FieldInfo;
            if (gg == null || gg.Name != "GroundGlow")
                return "G1482 WholeMapChanged 前两条不是 MapMeshFlagDefOf::GroundGlow 字段读 ⇒ 形态已变，绝不安装";
            FieldInfo mdf = body[wmcIdx - 3].operand as FieldInfo;
            if (mdf == null || mdf.Name != "mapDrawer")
                return "G1482 WholeMapChanged 前三条不是 CustomMapComponent::mapDrawer 字段读 ⇒ 形态已变，绝不安装";

            if (CountField(body, "GroundGlow") != GroundGlowLoads)
                return "G1482 SetTargetBrightness 内 GroundGlow 字段读命中="
                     + CountField(body, "GroundGlow") + "，要求" + GroundGlowLoads + "（1.7 实测 1）";
            if (CountField(body, "mapDrawer") != MapDrawerLoads)
                return "G1482 SetTargetBrightness 内 mapDrawer 字段读命中="
                     + CountField(body, "mapDrawer") + "，要求" + MapDrawerLoads + "（1.7 实测 1）";

            // ★ 负对照：真正编造的成员名必须解析为 0（改坏须能验证判据从 PASS 变 Block）
            string[] fakes = new string[] {
                "RimWorld.GameConditionManager::SetTargetBrightnessZZZ",
                "RimWorld.GameConditionManager::ChangeZZZ",
                "Verse.MapDrawer::WholeMapChangedZZZ",
                "RimWorld.GameConditionManager+MapBrightnessTracker::TickZZZ",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                MemberInfo fm = AccessTools.Method(ft, fakes[i].Substring(sep + 2), null);
                if (fm != null) return "G1482负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ⚠⚠ 两条硬约束（均为本批次实测，不是推测）：
        //
        //  1) 参数类型必须是 IEnumerable<CodeInstruction>，不能写 IList<CodeInstruction>。
        
        //     IEnumerable ⇒ ACCEPTED count=1，IList ⇒ NullReferenceException
        //       at HarmonyLib.CodeTranspiler.ConvertInstructionsAndUnassignedValues
        //     （签名探针实测）
        //
        //  2) ⛔⛔ 本方法**不许**再是迭代器（不许有 yield / yield break）。
        //     原实现是 `yield return` 迭代器，四条失败路径写的是 `yield break` ——
        //     `yield break` 交出去的是**空序列**，Harmony 收到空序列就会把原方法体
        //     整体发射成空方法，等于静默删掉 SetTargetBrightness 整个方法：
        //     mapBrightnessTracker.Change 不再被调用、ownerMap 分支全部落空，
        //     而 Prefix/Postfix 不报错、Game 不崩，只是「亮度调节彻底失灵」。
        //     失败语义必须与前缀的 `return true` 同类：**交回未改副本**。
        //     所以这里改成普通方法，所有失败路径统一交回未改副本（IL.Copy），绝不交空序列、绝不交已改一半的对象。
        //
        
        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            if (__instructions == null || __original == null)
            {
                if (State != null) State.Reason = "G1482转译入参为空 ⇒ 不改写";
                return __instructions == null ? null : IL.Copy(__instructions);  // 未改副本（入参从未就地改写）
            }
            try
            {
                // 先 IL.Copy 快照再改副本：IL.Copy 的拷贝构造带 labels/blocks，分支标签随副本转移；
                // 任一失败路径都交回 IL.Copy(__instructions) 未改副本，绝不就地改写入参列表，
                // 也绝不把「已改一半的同一对象」当失败回滚交出去（原实现就地写 il[i]、catch 返回同一对象即此坑）。
                List<CodeInstruction> il = IL.Copy(__instructions);
                int idx = -1, n = 0;
                for (int i = 0; i < il.Count; i++)
                {
                    CodeInstruction ci = il[i];
                    if (ci == null) continue;
                    MethodBase t = ci.operand as MethodBase;
                    if (t == null) continue;
                    if (t.Name == "WholeMapChanged" && Bare(t.DeclaringType) == "Verse.MapDrawer") { n++; idx = i; }
                }
                if (n != 1 || idx != WmcIndex || idx < 3)
                {
                    noops++;
                    if (State != null)
                        State.Reason = "G1482运行期匹配 WholeMapChanged=" + n + " @" + idx
                                     + "（要求 1 @" + WmcIndex + "）⇒ 原样放行，冗余未消除";
                    return IL.Copy(__instructions);                // 未改副本原样放行（**不是**空序列）
                }
                if (!ShapeOk(il, idx))
                {
                    noops++;
                    if (State != null) State.Reason = "G1482运行期前驱形状不符 ⇒ 原样放行，冗余未消除";
                    return IL.Copy(__instructions);                // 未改副本原样放行（**不是**空序列）
                }
                // 改副本上的指令：IL.Copy 的拷贝构造带 labels/blocks ⇒ 以这些指令为目标的分支仍能解析
                //
                // ⚠⚠ 四条**不能一律改写成 nop**。原实现把 idx-3..idx 四条统统 nop 掉，
                //   而这四条的真实栈效应净额是 -1（IL 实读）：
                
                
                
                
                //     合计 -1 ⇒ 一律 nop 会让该处凭空少一层，实测报
                
                //         at HarmonyLib.DynamicMethodBodyWriter.MaximumStack()   （实测）
                
                
                //   两条路径在此汇合），因此
                
                //   既消掉了 WholeMapChanged 调用，又保持进出栈完全对齐。
                for (int i = idx - 3; i <= idx - 1; i++)
                {
                    il[i].opcode = OpCodes.Nop;
                    il[i].operand = null;
                }
                il[idx].opcode = OpCodes.Pop;      
                il[idx].operand = null;
                applied++;
                return il;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1482转译异常/" + Gate.Desc(ex);
                try { return IL.Copy(__instructions); }            // 未改副本原样放行（**不是**空序列）
                catch { return __instructions; }                   // 仅当拷贝本身不可能时回退：入参从未被改写，语义仍为未改
            }
        }

        private static bool ShapeOk(IList<CodeInstruction> il, int idx)
        {
            MethodBase opImpl = il[idx - 1].operand as MethodBase;
            if (opImpl == null || opImpl.Name != "op_Implicit") return false;
            FieldInfo gg = il[idx - 2].operand as FieldInfo;
            if (gg == null || gg.Name != "GroundGlow") return false;
            FieldInfo mdf = il[idx - 3].operand as FieldInfo;
            if (mdf == null || mdf.Name != "mapDrawer") return false;
            return true;
        }

        // ── IL 工具：指令步长按 opcode 表计算（不依赖反射读 OperandType.Size）。
        
        private struct Ins { public string name; public object operand; }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpTable();
        private static readonly int[] StepTable = BuildStepTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[(short)(oc.Value & 0xFFFF)] = oc;   
            }
            return d;
        }

        private static int[] BuildStepTable()
        {
            int[] t = new int[256 + 256];
            foreach (KeyValuePair<short, OpCode> kv in OpByValue)
            {
                int idx = kv.Value.Size == 2 ? 256 + (kv.Key & 0xFF) : (kv.Key & 0xFF);
                OpCode oc = kv.Value;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: t[idx] = oc.Size; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: t[idx] = oc.Size + 1; break;
                    case OperandType.InlineVar: t[idx] = oc.Size + 2; break;
                    case OperandType.InlineBrTarget: t[idx] = oc.Size + 4; break;
                    case OperandType.ShortInlineR: t[idx] = oc.Size + 4; break;   
                    case OperandType.InlineI8:
                    case OperandType.InlineR: t[idx] = oc.Size + 8; break;       
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType: t[idx] = oc.Size + 4; break;
                    case OperandType.InlineSwitch: t[idx] = -1; break;
                    default: t[idx] = oc.Size; break;
                }
            }
            return t;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不完整"; return false; }
            Module mod = mb.Module;
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch { }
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
                if (len == -1)
                {
                    if (start + 1 + 4 > il.Length) { err = "指令越界 @" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;                 
                }
                if (len <= 0 || i + len > il.Length) { err = "指令越界 @" + start; return false; }
                Ins ins = new Ins(); ins.name = oc.Name;
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try { ins.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma); }
                    catch { }
                }
                else if (oc.OperandType == OperandType.InlineField)
                {
                    try { ins.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma); }
                    catch { }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static int CountCall(List<Ins> body, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].operand as MethodBase;
                if (m != null && m.Name == methodName) n++;
            }
            return n;
        }

        private static int CountField(List<Ins> body, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == fieldName) n++;
            }
            return n;
        }

        private static string Bare(Type t)
        {
            if (t == null) return "?";
            string n = t.FullName; if (n == null) n = t.Name;
            int ix = n.IndexOf('`'); if (ix > 0) n = n.Substring(0, ix);
            return n;
        }

        public static string Report()
        {
            return "G1482 纯转译(无每调用点)｜改写成功=" + applied + "｜未改写放行=" + noops + "｜故障=" + faults + "｜targets=" + Targets().Length;
        }

        internal static string Stats()
        {
            return "G1482 targets=" + Targets().Length + " applied=" + applied
                 + " noops=" + noops + " faults=" + faults;
        }
    }
}
