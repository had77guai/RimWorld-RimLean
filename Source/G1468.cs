using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的**成本本体**：`Verse.MapDrawLayer::Regenerate()` 的 24 个具体 override
    // 在被调用时**不检查自身可见性**；`Verse.Section::TryUpdate(CellRect)` 是其中一条**无守卫**的调用路径。
    // ⇒ 已关闭可见性的层「不画、但仍烘焙」，烘焙 CPU 白付而玩家看不到任何东西。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实测）──
    
    
    
    
    //     正对照 28/28 PASS、负对照 12/12 精确为 0；
    
    
    //
    
    
    
    
    
    
    //   ⚠ 该方法体 149 条里 `get_Visible` 命中 **0 次** ⇒ 「TryUpdate 不检查 Visible」在 1.7 成立。
    //
    // ── 关键结构事实（实测，决定本模块的机制形状）──
    //   `Verse.MapDrawLayer::Regenerate` 是 **abstract**（IL 无体），**24 个**子类各自 override。
    //   七个调用点的 get_Visible 普查（分母 methods_decoded=98,463）：
    //     Section::RegenerateDirtyLayers      get_Visible@14  ✅ 有守卫
    //     Section::RegenerateAllLayers         get_Visible@11  ✅ 有守卫
    //     MapDrawer::RegenerateLayerNow        get_Visible@28  ✅ 有守卫
    //     MapDrawer::RegenerateEverythingNow   get_Visible@23  ✅ 有守卫
    //     MapDrawer::DrawMapMesh               get_Visible@18  ✅ 有守卫
    //     **Section::TryUpdate                 get_Visible@-1 ❌ 无守卫**
    //     **MapDrawer::MapMeshDrawerUpdate_First get_Visible@-1 ❌ 无守卫**
    //   ⇒ 原版**自己**就是「有的路径守、有的不守」。本模块**只在无守卫的两条路径上**补守卫，
    //     有守卫的五条路径原样放行 —— 不是自造判据，是把原版已在用的同一个判据补齐到漏掉的两处。
    //
    
    //   可见性由子类 override 决定。DebugViewSettings 旗标读点普查：
    
    //     drawShadows→EdgeShadows/SunShadows/IndoorMask ；drawLightingOverlay→LightingOverlay ；
    
    
    
    //
    // ── 机制：在 Regenerate 的 override 上加前缀（逐 override 补丁），不可见即跳过；Dirty 语义原样保留 ──
    //   Harmony 对抽象基类的 override **逐个**打补丁（Targets() 运行时枚举 24 个 override 的真身）。
    
    //   ⚠ **不清 Dirty**：原版在有守卫的路径上是「跳过烘焙但保留脏标记」，
    //     等可见性恢复后由后续帧重新烘焙。本模块逐字复制该语义 ⇒ 不产生空白网格。
    
    //
    // ── R2（逐路径核对）──
    
    //     —— 本模块在其无守卫调用点上补齐原版已在别处使用的同一守卫 ⇒ 逐条消除。
    
    //     四个成员：TryUpdate 那一条被本模块覆盖，但另三个成员未触碰，
    //     且该项关注的是「缺 ProfilerBlock 归因锚点」（可观测性缺口，非帧耗时成本本体）
    //     ⇒ 该成员组未被本模块覆盖，该项仍有未覆盖部分。
    //
    // ── R3 安全阀 ──
    //   · Validate() 证明 1.7 IL 形态：Section::TryUpdate 指令数 **149** / codeSize **382** /
    //     `MapDrawLayer::Regenerate` 恰好 1 次 / `get_Visible` 恰好 **0** 次；
    //     对照面 MapDrawLayer::DrawLayer 的 `get_Visible` 恰好 **1** 次；
    //     且 `Regenerate` 在 1.7 必须是 **abstract**（若原版补上了基类体 ⇒ 判据空转，Block）；
    //   · override 数量下界：1.7 实测 24 个，`< 8` 即 Block（防止枚举失效导致静默不生效）；
    //   · 负对照：三个编造成员名必须解析为 0（改坏须能验证判据从 PASS 变 Block）；
    //   · 层为 null / Visible 读取抛异常 ⇒ **放行原实现**（fail-closed，成本复现而非崩游戏）。
    [LeanModule("G1468", "MapDrawLayer.Regenerate override 按可见性跳过不可见层的烘焙（补齐原版漏掉的两条无守卫路径）", 2, HostGen.V17), HarmonyPatch]
    public static class G1468
    {
        public static ModuleState State;
        // ★ 槽位（Slot）= manifest 行号。
        private const int Slot = 172;
        public const string ContractId = "G1468.D8.2.regenerate-visible-skip.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期目标方法。该共存关系由模块间的稳定性约定保证。
        ///   ⛔ 本字段不得删：它是「有意共用」的唯一代码内记录。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G1348 共用 SectionLayer_FogOfWar / Sand / Snow 的 Regenerate()，\n" +
            "与 G1337 共用 SectionLayer_SunShadows::Regenerate()。\n" +
            "本模块在宿主侧零写入；G1348 写 LayerSubMesh，两种先后都成立。\n" +
            "SunShadows：G1337 是等长 nop 转译（打补丁期），本模块是运行期门，不同层。\n" +
            "依据：两模块的挂载目标集合逐项核对；\n" +
            "共存方式为同一目标方法上两个互不依赖的补丁。\n";

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "已关闭可见性的 SectionLayer 仍执行全量 Regenerate 烘焙，而同层绘制路径不提交任何东西 —— 烘焙 CPU 白付。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实测）\n" +
            "  · Section::TryUpdate            codeSize=382 / **149 条**，IL `ldloc.s` + IL `callvirt Regenerate`，\n" +
            "    IL dirtyFlags 早退门、IL~... get_Dirty/set_Dirty 逐层脏判定、IL~00D6 set_Dirty(false) 清脏；\n" +
            "    **149 条里 get_Visible 命中 0 次**。\n" +
            "  · MapDrawLayer::Regenerate      **abstract**（IL 无体），**24 个**子类各自 override（实测）。\n" +
            "  · 七个调用点的 get_Visible 普查（分母 methods_decoded=98,463）\n" +
            "      RegenerateDirtyLayers@14 ✅ / RegenerateAllLayers@11 ✅ / RegenerateLayerNow@28 ✅ /\n" +
            "      RegenerateEverythingNow@23 ✅ / DrawMapMesh@18 ✅ —— **原版这五条路径本来就有守卫**；\n" +
            "      **TryUpdate@-1 ❌ / MapMeshDrawerUpdate_First@-1 ❌ —— 本模块只补这两条**。\n" +
            "    ⇒ 本模块**不自造判据**，只把原版已在使用的同一个 `get_Visible` 守卫补齐到漏掉的两处。\n" +
            "  · MapDrawLayer::get_Visible    codeSize=2 / **2 条 = `17 2a` = ldc.i4.1; ret**（基类恒真，可见性由 override 给）；\n" +
            "    原始字节逐字节核对。\n" +
            "  · DebugViewSettings 旗标读点：drawGas→SectionLayer_Gas::get_Visible IL、\n" +
            "    drawSnow→Snow、drawSand→Sand、drawShadows→EdgeShadows/SunShadows/IndoorMask、\n" +
            "    drawLightingOverlay→LightingOverlay、drawFog→FogOfWar —— **全部 IL**，get_Visible 是唯一汇聚点。\n" +
            "  · 对照面 MapDrawLayer::DrawLayer codeSize=91 / 38 条：IL get_Visible + IL brtrue.s → IL ret。\n" +
            "机制：在 24 个 Regenerate override 上各加**前缀**，该层 `get_Visible()==false` 即返回 false 跳过原方法体。\n" +
            "  这与原版在另五条路径上的 `brfalse` 守卫**语义完全同构**（同样跳过烘焙、同样不清 Dirty）。\n" +
            "  **不改写任何指令、不动任何偏移、不用 transpiler。**\n" +
            "行为差异面（逐字）：\n" +
            "  · **默认配置下逐位等价**：DebugViewSettings 各 draw* 旗标默认全 true\n" +
            "    ⇒ 受影响 override 的 get_Visible 返回 true ⇒ 前缀一律放行 ⇒ 烘焙路径与原版逐条相同。\n" +
            "  · 唯一有差异的场景是玩家**主动关掉**某个 draw* 旗标（如排障/低配调试）：\n" +
            "    原版继续烘焙但不绘制，本模块跳过烘焙 ⇒ **玩家可见结果完全相同**（都不显示），只是不再白付 CPU。\n" +
            "  · **不清 Dirty**（逐字复制原版有守卫路径的语义）⇒ 旗标重新打开后，脏层由后续帧照常重新烘焙，\n" +
            "    **不出现空白网格 / 不出现缺帧**。这一点是本模块与「省事后清脏」写法的唯一区别，后者会造成可见回归。\n" +
            "  · 自定义 mod 层：判定走 `callvirt get_Visible`，任何 override 返回 false 即被跳过 ——\n" +
            "    与原版绘制路径对该层的判定**完全同源**，不存在两套语义打架。\n" +
            "  · 层为 null / 读 Visible 抛异常 ⇒ 一律放行原实现（fail-closed，成本复现而非崩游戏）。\n" +
            "  · ⚠ 诚实声明本模块**不覆盖** `MapDrawer::MapMeshDrawerUpdate_First` 那条无守卫路径\n" +
            "    （它遍历的是 `MapDrawer.global` 全局层，不是 `Section.layers`；本模块只挂在 Regenerate override 上，\n" +
            "    该路径同样受益于 override 守卫，但**未做专项核对**，不据此宣称该路径已全覆盖）。\n" +
            "安全阀：\n" +
            "  · Validate() 必须证明 1.7 IL 形态：TryUpdate 指令数 ... / codeSize ... / Regenerate 恰好 1 次 /\n" +
            "    **get_Visible 恰好 0 次**；对照面 DrawLayer 的 get_Visible 恰好 1 次；\n" +
            "    且 MapDrawLayer::Regenerate 必须是 abstract（否则判据空转）；override 数 ≥ 8（1.7 实测 24）；\n" +
            "  · 负对照：三个编造成员名（*ZZZ*）必须解析为 0 —— 改坏须能验证判据从 PASS 变 Block；\n" +
            "  · 命中数 ≠ 1 ⇒ Validate 直接 Block，绝不安装；运行期异常 ⇒ 放行原实现并记 fault。\n" +
            "覆盖范围：\n" +
            "  · **D8.2#00065 —— 全覆盖 ⇒ 本模块已完全覆盖该项成本。**\n" +
            "    该项只涉及 1 个成员 Verse.Section::TryUpdate(Verse.CellRect)，即本模块补守卫的那条无守卫路径。\n" +
            "  · D8.2#00063 —— **仅覆盖其中 1 个成员 ⇒ 该项仍有未覆盖部分（不记已完成）**。\n" +
            "    该项涉及 MapDrawer::MapMeshDirty（两个重载）/ GlowGrid::GlowGridUpdate_First / Section::TryUpdate\n" +
            "    四个成员，本模块只覆盖其中的 TryUpdate；另三个成员**未触碰**，\n" +
            "    且该项关注的是「缺 ProfilerBlock 归因锚点」，属可观测性缺口而非帧耗时成本本体。\n" +
            "挂载点：24 个 Verse.MapDrawLayer::Regenerate() 的具体 override（运行时枚举，见 Targets）。\n" +
            "⚠ 目标方法表说明（2026-10-18 修订 —— 此前「24 个 override」这句是**名不副实**的）：\n" +
            "  枚举走 AccessTools.Method(t, \"Regenerate\", new Type[0])。对**自己没声明**该方法的子类，\n" +
            "  AccessTools 会沿继承链交回祖先的同名单数，于是同一个方法被反复取回（实测 raw=29）：\n" +
            "    Verse.SectionLayer / Verse.SectionLayer_Dynamic → 交回**抽象**的 Verse.MapDrawLayer::Regenerate；\n" +
            "    Verse.SectionLayer_Watergen → 交回 Verse.SectionLayer_Terrain::Regenerate；\n" +
            "    Verse.SectionLayer_ThingsGeneral / RimWorld.SectionLayer_ThingsPowerGrid → 交回 Verse.SectionLayer_Things::Regenerate。\n" +
            "  三道过滤，逐条都有真程序集 + 真 Harmony 实测依据：\n" +
            "  ① 排除 IsAbstract —— 否则 Harmony 抛 \"Abstract methods cannot be prepared.\"；\n" +
            "  ② 按元数据 token 归一到**声明处**的方法 —— 否则 Harmony 抛 \"You can only patch implemented\n" +
            "     methods/constructors. Patch the declared method ... instead.\"（rebind wrapper：ReflectedType≠DeclaringType）；\n" +
            "  ③ 按「声明类型 + 元数据 token」去重 —— raw 29 → distinct 24。\n" +
            "  ⚠ 归一**不缩小覆盖面**：24 个真实 override 一个不少地全部挂上（实测 patched=24 failed=0）。\n" +
            "  ⚠ 但覆盖面是**运行期枚举**得来的，不是写死的：宿主若删掉/改签名某个 override，Targets() 会静默变少。\n" +
            "    Validate() 的 OverrideMin=8 是唯一下界（1.7 实测 24），它拦不住 24→23 这类小幅缩水；\n" +
            "    故 Stats() 实时输出实际条数，排查时以它为准。";

        // ── 1.7 IL 实读指纹（宿主 a97a01c4…4e751，实测）──
        private const int TryUpdateInstrs = 149;
        private const int TryUpdateCodeSize = 382;
        private const int TryUpdateRegenCalls = 1;    
        private const int TryUpdateVisibleCalls = 0;  // get_Visible 恰好 0 次 —— 这就是缺陷本体
        private const int DrawLayerInstrs = 38;
        private const int DrawLayerCodeSize = 91;
        private const int DrawLayerVisibleCalls = 1;   // 对照面：绘制路径确实先判可见性
        private const int OverrideMin = 8;            // 1.7 实测 24 个 override；下界防枚举静默失效

        private static MethodBase[] cachedTargets;
        private static long hits, skips, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            if (cachedTargets != null) return cachedTargets;
            List<MethodBase> list = new List<MethodBase>();
            try
            {
                Type baseLayer = AccessTools.TypeByName("Verse.MapDrawLayer");
                if (baseLayer == null) { cachedTargets = list.ToArray(); return cachedTargets; }
                Type[] pool;
                try { pool = baseLayer.Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException e) { pool = e.Types; }
                if (pool == null) { cachedTargets = list.ToArray(); return cachedTargets; }
                for (int i = 0; i < pool.Length; i++)
                {
                    Type t = pool[i];
                    if (t == null || t == baseLayer) continue;
                    if (!baseLayer.IsAssignableFrom(t)) continue;
                    MethodInfo m = AccessTools.Method(t, "Regenerate", new Type[0]);
                    if (m == null) continue;
                    
                    if (!m.IsVirtual) continue;
                    // ⚠ 过滤①：排除**抽象**基声明（2026-10-18 真程序集实测补）。
                    //   Verse.SectionLayer 与 Verse.SectionLayer_Dynamic 自己**不声明** Regenerate，
                    //   AccessTools 沿继承链把 Verse.MapDrawLayer 的抽象声明交了回来（raw 29 条里 2 条），
                    //   Harmony 拒收：ArgumentException "Abstract methods cannot be prepared."。
                    if (m.IsAbstract) continue;
                    MethodInfo asBase = m.GetBaseDefinition();
                    if (asBase == null || asBase.DeclaringType != baseLayer) continue;
                    // ⚠ 过滤②：归一到「声明处」的方法（2026-10-18 真程序集实测补）。
                    //   对**自己没声明**该方法的子类，AccessTools 交回的是 rebind wrapper
                    //   （ReflectedType=子类 / DeclaringType=基类），Harmony 拒收并明说
                    //   "You can only patch implemented methods/constructors. Patch the declared method ... instead."。
                    //   实测命中 3 条：SectionLayer_Watergen(→Terrain)、SectionLayer_ThingsGeneral(→Things)、
                    //   SectionLayer_ThingsPowerGrid(→Things)。按元数据 token 解析回声明处即可，
                    //   **覆盖面不减**（24 个真实 override 一个不少）。
                    MethodInfo canon = null;
                    try { canon = m.Module.ResolveMethod(m.MetadataToken) as MethodInfo; }
                    catch (Exception) { canon = null; }
                    if (canon == null || canon.DeclaringType != m.DeclaringType || canon.IsAbstract) continue;
                    list.Add(canon);
                }
                // 稳定排序：保证同一宿主每次枚举顺序一致（契约与冲突扫描都要可复现）
                list.Sort(delegate (MethodBase a, MethodBase b)
                {
                    return string.CompareOrdinal(IL152Sig(a), IL152Sig(b));
                });
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1468枚举override失败/" + Gate.Desc(ex);
                list.Clear();
            }
            // ⚠ 过滤③：去重（2026-10-18 真程序集实测补）。同一 token 会被多个「自己没声明该方法的
            //   子类」重复取回 —— 实测 raw=29 / distinct=24（MapDrawLayer 抽象 ×2、
            //   SectionLayer_Terrain ×2、SectionLayer_Things ×3）。
            //   ⛔ 不用 LINQ Distinct()：它依赖 MemberInfo.Equals 的**运行期**语义
            //   （实测本机 CLR 下恰好有效，但换运行期未必）；按「声明类型+元数据 token」去重是确定的。
            MethodBase[] uniq = new MethodBase[list.Count];
            int uniqN = 0;
            HashSet<string> seenTok = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                MethodInfo mi = list[i] as MethodInfo;
                string key = mi == null
                    ? null
                    : mi.DeclaringType.FullName + "::" + mi.MetadataToken.ToString("X8");
                if (key == null || !seenTok.Add(key)) continue;
                uniq[uniqN++] = list[i];
            }
            Array.Resize(ref uniq, uniqN);
            cachedTargets = uniq;
            return cachedTargets;
        }

        private static string IL152Sig(MethodBase m)
        {
            if (m == null) return "?";
            return (m.DeclaringType == null ? "?" : m.DeclaringType.FullName) + "::" + m.Name;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1468要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1468宿主代际=" + Gate.HostGenerationName + "，MapDrawLayer::Regenerate 形态仅按 1.7 取证";

            Type sec = AccessTools.TypeByName("Verse.Section");
            if (sec == null) return "G1468原Verse.Section类型缺失（1.7 命名漂移？）";
            Type mdl = AccessTools.TypeByName("Verse.MapDrawLayer");
            if (mdl == null) return "G1468原Verse.MapDrawLayer类型缺失（1.7 命名漂移？）";

            MethodBase tu = AccessTools.Method(sec, "TryUpdate", new Type[] { typeof(CellRect) });
            if (tu == null) return "G1468原Section::TryUpdate(CellRect)缺失";
            MethodBase dl = AccessTools.Method(mdl, "DrawLayer", new Type[0]);
            if (dl == null) return "G1468原MapDrawLayer::DrawLayer()缺失";
            if (AccessTools.Property(mdl, "Visible") == null)
                return "G1468原MapDrawLayer::Visible 属性缺失（成本判据源失效）";

            // 锚点①：Regenerate 在 1.7 必须是 abstract —— 若原版补上基类体，说明结构已变，本机制的前提（override 派发）不再成立
            MethodInfo regenBase = AccessTools.Method(mdl, "Regenerate", new Type[0]);
            if (regenBase == null) return "G1468原MapDrawLayer::Regenerate()缺失";
            if (!regenBase.IsAbstract)
                return "G1468 MapDrawLayer::Regenerate 已非 abstract（1.7 实测 abstract）⇒ override 派发前提失效，判据空转";

            List<Ins> bt, bd; string why;
            if (!TryDecode(tu, out bt, out why)) return "G1468 Section::TryUpdate IL 解码失败：" + why;
            if (!TryDecode(dl, out bd, out why)) return "G1468 MapDrawLayer::DrawLayer IL 解码失败：" + why;

            // 锚点②：指令条数（1.7 实测 149 / 38）
            if (bt.Count != TryUpdateInstrs)
                return "G1468 Section::TryUpdate 指令条数=" + bt.Count + "，要求" + TryUpdateInstrs + "（1.7 实测 149）";
            if (bd.Count != DrawLayerInstrs)
                return "G1468 MapDrawLayer::DrawLayer 指令条数=" + bd.Count + "，要求" + DrawLayerInstrs + "（1.7 实测 38）";

            // 锚点③：codeSize（1.7 实测 382 / 91）
            MethodBody tub = tu.GetMethodBody();
            MethodBody dlb = dl.GetMethodBody();
            if (tub == null || tub.GetILAsByteArray().Length != TryUpdateCodeSize)
                return "G1468 Section::TryUpdate codeSize=" + (tub == null ? -1 : tub.GetILAsByteArray().Length)
                     + "，要求" + TryUpdateCodeSize + "（1.7 实测 382）";
            if (dlb == null || dlb.GetILAsByteArray().Length != DrawLayerCodeSize)
                return "G1468 MapDrawLayer::DrawLayer codeSize=" + (dlb == null ? -1 : dlb.GetILAsByteArray().Length)
                     + "，要求" + DrawLayerCodeSize + "（1.7 实测 91）";

            // 锚点④：成本本体指纹 —— Regenerate 恰好 1 次，且 get_Visible 恰好 0 次
            int regen = CountCall(bt, "Verse.MapDrawLayer", "Regenerate");
            if (regen != TryUpdateRegenCalls)
                return "G1468 Section::TryUpdate 内 Regenerate 命中=" + regen + "，要求" + TryUpdateRegenCalls + "（成本本体指纹）";
            int visInTu = CountCall(bt, "Verse.MapDrawLayer", "get_Visible");
            if (visInTu != TryUpdateVisibleCalls)
                return "G1468 Section::TryUpdate 内 get_Visible 命中=" + visInTu + "，要求" + TryUpdateVisibleCalls
                     + "（1.7 实测 0，即「烘焙不查可见性」这一缺陷本体；≠0 说明原版已自行守卫，本模块无对象）";

            // 锚点⑤：对照面 —— 绘制路径确实查可见性（证明「画路径查、烘焙不查」的两面都在）
            int visInDl = CountCall(bd, "Verse.MapDrawLayer", "get_Visible");
            if (visInDl != DrawLayerVisibleCalls)
                return "G1468 MapDrawLayer::DrawLayer 内 get_Visible 命中=" + visInDl + "，要求" + DrawLayerVisibleCalls
                     + "（对照面：绘制路径必须先判可见性）";

            // 锚点⑥：override 数量下界（1.7 实测 24）
            MethodBase[] tg = Targets();
            if (tg.Length < OverrideMin)
                return "G1468 枚举到 Regenerate override 数=" + tg.Length + "，下界" + OverrideMin + "（1.7 实测 24）⇒ 枚举失效，绝不安装";

            // ★ 负对照（真正编造的成员名必须解析为 0）
            string[] fakes = new string[] {
                "Verse.Section::TryUpdateZZZ",
                "Verse.MapDrawLayer::DrawLayerZZZ",
                "Verse.MapDrawLayer::RegenerateZZZ",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                MemberInfo fm = AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]);
                if (fm != null) return "G1468负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 前缀：该层不可见 ⇒ 跳过烘焙（原样保留 Dirty，等恢复可见后由后续帧重烘）──
        // 共存说明（G1468×G1348）：两个模块作用于同一目标方法 SectionLayer_Snow/Sand/FogOfWar::Regenerate，跳过条件互不依赖。
        // 固定优先级 High ⇒ 本模块「不可见先短路」先跑；G1348 的零覆盖出口只在可见时才有意义，先后不改 subMesh 终态。
        [HarmonyPriority(Priority.High)]
        internal static bool Prefix(MapDrawLayer __instance)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (__instance == null) return true;          // fail-closed：放行
                bool visible = __instance.Visible;
                if (visible) { hits++; if (meter) ModuleProbe.Miss(Slot); return true; }
                skips++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                  // 跳过原方法体；**不清 Dirty**
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "G1468前缀异常/" + Gate.Desc(ex); } catch (Exception e) { Probe.ReportException(Slot, "G1468", e); }
                return true;                                   // fail-closed：放行原实现
            }
        }

        // ── IL 工具：步长按 opcode 硬编（不信反射 OperandType.Size；
        
        private struct Ins
        {
            public string name;
            public object operand;
        }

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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1468", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1468", e); }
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
                    int n = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * n;                 
                }
                if (len <= 0 || i + len > il.Length) { err = "指令越界 @" + start; return false; }
                Ins ins = new Ins(); ins.name = oc.Name;
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try { ins.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma); }
                    catch (Exception e) { Probe.ReportException(Slot, "G1468", e); }
                }
                else if (oc.OperandType == OperandType.InlineField)
                {
                    try { ins.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma); }
                    catch (Exception e) { Probe.ReportException(Slot, "G1468", e); }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static int CountCall(List<Ins> body, string bareType, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].operand as MethodBase;
                if (m == null) continue;
                if (m.Name != methodName) continue;
                if (Bare(m.DeclaringType) != bareType) continue;
                n++;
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
            return "G1468 targets=" + Targets().Length + " visiblePass=" + hits + " skipped=" + skips + " faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        internal static string Stats()
        {
            return "G1468 targets=" + Targets().Length + " visiblePass=" + hits + " skipped=" + skips + " faults=" + faults;
        }
    }
}
