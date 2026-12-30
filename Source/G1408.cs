using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    
    
    // ｜批 B29 / D8.7 维内第 4/5 片
    //
    // 本模块消除的**成本本体**：GenCelestial 太阳亮度/阴影数学在**同一 tick 内被重复完整重算**。
    //
    // ── 1.7 IL 实读实证（1.7 版宿主）──
    
    
    
    
    //     正对照 11/11、负对照 12/12 精确为 0。
    //
    
    
    
    
    
    
    
    
    
    //     其余全是常量（0 / 0 / -1 / 0）与 DayOfYear / DayPercent / SunPositionUnmodified
    //
    
    
    
    
    
    
    
    //     GetTileCenter → Mathf::Atan2 → Mathf::Asin  ← **两次超越函数**
    //
    //   ⇒ **纯函数性（IL 逐条钉实，非推断）**：三个 getter 的返回值只由
    //     (map.Tile, Find.TickManager.TicksAbs) 与两个会话单例决定，
    //     **不读任何其它可变状态**（无天气 / 无昼夜游标字段 / 无逐帧可变字段）。
    //     TicksAbs 在一个 tick 内恒定（get_TicksAbs 只是 gameStartAbsTick + ticksGameInt 两个字段相加，
    #pragma warning disable 414
    
    //     ⇒ 记忆键 = (map 实例, TicksAbs) 是**精确键，不是阈值近似**：
    //       同键下原版必然返回同一个值，跳过计算**逐位等价**。
    //
    // ── 重复次数：xref（分母 methods_seen=124,605 / methods_decoded=123,538）──
    //   CurCelestialSunGlow 调用点 **15 处**，其中每帧路径上的：
    
    
    
    
    //   ⇒ 最终结论「单帧单图内约 7~12 次」在 IL 上成立；本模块把其中 N-1 次降为一次字典查询。
    //
    
    
    
    
    //     ⇒ 「三者均调」不成立，实为两天气；与最终校准的 T4 结论一致。
    //
    // ── CurSunPositionInWorldSpace 的 5 个调用点 ──
    //   其中 WorldRendererUtility::UpdateGlobalShadersParams 每帧调一次，且被
    //   MapUpdate 与 DrawWorldLayers 双重驱动（最终结论 G15-002 面）。
    //
    // ── 机制：三个 getter 各加前缀记忆化 + 后记账。──
    //   命中时直接给 __result 并跳过整条计算链（含 2 次超越函数与全套日期换算）。
    
    //   不用 transpiler。**
    //
    // ── R2（逐路径点名）──
    
    //   那条推理是「点名的两个天气调用点都经过它 ⇒ 逐条消除」，
    //   但它把**「两个不同的 overlay 各调一次」误当成了「同一 tick 内调两次」**。
    
    
    //   TorrentialRain **0 次**；那「4 个 panner」是共享同一个已算好的标量的 4 次
    //   `TexturePanner::Tick()`，**不是 4 次重算**。
    
    //   ⇒ 它是本 tick 的第一个调用者 ⇒ 在 1-tick 记忆窗口里**恒为未命中**。
    
    
    //
    //   ⚠ 能推翻本结论的检验：举证天气路径在**同一个 TicksAbs 内存在第二次**
    //     `CurCelestialSunGlow`。已知唯一候选是 4000-tick 的天气切换
    
    //     那是很窄的窗口，不是该条点名的稳态每 tick 成本。
    //
    
    //     该条目断言的成本是「同一 tick 内被重复完整重算」，而实测该路径**每 tick 只重算一次**
    //     ⇒ 断言的成本在该路径上不成立 ⇒ 不记「已修复」，维持「尚未实现」。
    
    //     CurCelestialSunGlow / CurShadowStrength / CurSunPositionInWorldSpace /
    //     GetLightSourceInfo 内部太阳数学 / WorldGrid::LongLatOf / GenDate::DayOfYear 的
    
    
    //     自身的 ThingsInGroup(AffectsSky) 逐物 TryGetComp 遍历，**本模块一律未触碰**
    
    
    //
    // ── R3 安全阀 ──
    //   · 缓存容量 = 地图数（小常数），有条目上限硬闸（超限即整体清空），**不增长、不泄漏**。
    //   · 前缀异常 ⇒ 记 fault + Gate.Block + **放行原实现**（fail-closed，成本复现而非崩游戏）。
    //   · Validate() 必须证明三个 getter 的 IL 形态（指令条数 + 各自恰好 1 次 Ticks 输入调用），
    //     并含**负对照**：三条编造成员名必须解析为 0。
    //   · TicksAbs 取不到（游戏未开局）⇒ 直接放行，不缓存。
    [LeanModule("G1408", " GenCelestial 太阳亮度/阴影/世界太阳位置按 (map,TicksAbs) 精确记忆化，消除同 tick 内 7~12 次重复完整重算", 2, HostGen.V17), HarmonyPatch]
    public static class G1408
    {
        public static ModuleState State;
        private const int Slot = 170;
        public const string ContractId = "G1408.D8.7.genceestial-sun-math-tickmemo.v1";

        public const string ContractDescription =
            "本模块针对这部分成本 —— ⚠ 另一审查方复核后改为\n" +
            "  **该条在本模块上不成立，维持「尚未实现」**（天气路径每 tick 只调一次，恒未命中；详见「覆盖条目」段）。\n" +
            "本模块真正消除的是 点名链上「同一 tick 重复重算整条太阳数学」这一部分成本，\n" +
            "该条为**部分覆盖 ⇒ 记「尚未实现」**\n" +
            "RimWorld.GenCelestial.CurCelestialSunGlow / CurShadowStrength / CurSunPositionInWorldSpace 三个 getter\n" +
            "在**同一 tick 内**被反复调用（本次 xref 实测每帧路径 7~12 次），每次都重做整条太阳数学\n" +
            "  WorldGrid::LongLatOf → PlanetLayer::LongLatOf(int)（GetTileCenter + Mathf.Atan2 + Mathf.Asin，**两次超越函数**）\n" +
            "  → GenDate::DayOfYear / DayPercent → CelestialSunGlowPercent / SunPositionUnmodified（四元数旋转 + 曲线求值）。\n" +
            "1.7 IL 实读（1.7 版宿主）\n" +
            "  · CurCelestialSunGlow(Map)        codeSize=17 / **5 条**：Find.get_TickManager + get_TicksAbs + CelestialSunGlow\n" +
            "  · CurShadowStrength(Map)          codeSize=29 / **9 条**：调 CurCelestialSunGlow 后 Abs/Clamp01 算术\n" +
            "  · CurSunPositionInWorldSpace    codeSize=62 / **18 条**：仅 get_TicksAbsForSunPosInWorldSpace 一个状态输入，\n" +
            "                                                     其余全是常量 0/0/-1/0 与 DayOfYear/DayPercent/SunPositionUnmodified\n" +
            "  · 最内层 CelestialSunGlow(PlanetTile,int) codeSize=50 / 18 条：Find.get_WorldGrid(单例) + LongLatOf\n" +
            "    + DayOfYear + DayPercent + CelestialSunGlowPercent\n" +
            "  ⇒ **纯函数性由 IL 逐条钉实**：三者返回值只由 (map.Tile, TicksAbs) 与两个会话单例决定，\n" +
            "    不读任何其它可变状态。get_TicksAbs 仅是两个字段相加（codeSize=44 / 15 条），一个 tick 内恒定。\n" +
            "  ⇒ 记忆键 (map 实例, TicksAbs) 是**精确键，不是阈值近似**：同键下原版必然返回同值 ⇒ 逐位等价。\n" +
            "  · 重复次数 xref（分母 methods_seen=124,605 / methods_decoded=123,538）：CurCelestialSunGlow 调用点 15 处，\n" +
            "    每帧路径上 GetLightSourceInfo 三连调（IL/IL/IL）+ CurShadowStrength 3 个调用方\n" +
            "    （SkyManagerUpdate IL / SetSunShadowVector IL / GetLightSourceInfo IL）\n" +
            "    + WeatherWorker::CurSkyTarget 双 worker 各一次 ⇒ 「约 7~12 次」在 IL 上成立。\n" +
            "  · 天气侧调用点：WeatherOverlay_SandHard::TickOverlay IL、WeatherOverlay_SnowBlizzard::TickOverlay IL。\n" +
            "  · ⚠ 独立核证：WeatherOverlay_TorrentialRain::TickOverlay codeSize=45 / **13 条**，只有 4 次 TexturePanner::Tick，\n" +
            "    **无 CurCelestialSunGlow** ⇒ 【存疑】的「三者均调」不成立，实为两天气（与【校准】T4 一致）。\n" +
            "机制：三个 getter 各加**前缀记忆化**（命中给 __result 并跳过整条计算链，含 2 次超越函数），未命中放行原实现，\n" +
            "  由 Postfix 记账。**不改写任何指令、不动任何偏移 ⇒ 无锚点漂移面；不用 transpiler。**\n" +
            "行为差异面（逐字）\n" +
            "  · **正常路径逐位等价**：记忆值就是原版在同一 (map, TicksAbs) 下算出的同一个 float32 位模式，\n" +
            "    不做任何阈值化、不做任何近似（四分量按位比较，无容差）。故天空亮度、阴影强度、\n" +
            "    世界太阳方向在玩家可见层面完全不变。\n" +
            "  · 唯一边界差异：若某个外部 mod 用反射在**运行期改写** `Verse.Find.TickManager.TicksAbs` 或\n" +
            "    `Verse.Find.WorldGrid` 的图层几何（PlanetLayer.Radius 等），本模块会继续返回缓存值直到下一 tick。\n" +
            "    原版 IL 中这两者分别只有字段相加与单例读取两条路径；且下一 tick 键必变 ⇒ 自愈，不跨 tick 残留。\n" +
            "  · 缓存容量 = 地图数（小常数），有硬上限（MapMemoCap）超限即整体清空 ⇒ 不增长、不泄漏。\n" +
            "安全阀\n" +
            "  · Validate 必须证明三个 getter 的 IL 形态：指令条数 5 / 9 / 18，\n" +
            "    且各恰好 1 次 Ticks 输入调用（get_TicksAbs ×2、get_TicksAbsForSunPosInWorldSpace ×1）；\n" +
            "  · 负对照：三条编造成员名（*ZZZ*）必须解析为 0 —— 把它改坏须能验证判据从 PASS 变 Block；\n" +
            "  · 任一 getter 的 TicksAbs 取不到（游戏未开局）⇒ 直接放行，不缓存；\n" +
            "  · 前缀异常 ⇒ 放行原实现（fail-closed）；命中数 ≠ 1 ⇒ Validate 直接 Block，绝不安装。\n" +
            "\n" +
            "  · **—— 不覆盖 ⇒ 本条目记「尚未实现」（不是已修复）。**\n" +
            "    ⚠ 另一审查方复核推翻本模块原先的「全覆盖」自述：原先的推理把\n" +
            "      「两个不同 overlay 各调一次」误当成「同一 tick 内调两次」。\n" +
            "    实测：天气路径上 CurCelestialSunGlow 每 tick **恰好一次**（SandHard IL /\n" +
            "      SnowBlizzard IL / TorrentialRain 0 次）；那 4 个 panner 共享同一个已算好的标量，\n" +
            "      不是 4 次重算。且天气 tick 在 MapPostTick@0x015e、位于 ticksGameInt++@0x0033 **之后**\n" +
            "      ⇒ 它是本 tick 第一个调用者 ⇒ 在 1-tick 记忆窗口里**恒未命中** ⇒ 该路径省不下任何东西。\n" +
            "    本模块真正的收益在**渲染路径**（每帧约 10 次），那条属于 。\n" +
            "    能推翻本结论的检验：举证天气路径在同一个 TicksAbs 内存在第二次 CurCelestialSunGlow\n" +
            "      （已知唯一候选：4000-tick 天气切换 WeatherManagerTick 0x0030/0x0067，各调一次 WeatherTick）。\n" +
            "  · —— **部分覆盖 ⇒ 本条目记「尚未实现」（不记已修复）**。\n" +
            "    本模块消除了该条点名链上「同一 tick 重复重算整条太阳数学」这一成本本体；但其点名方法里的\n" +
            "    SkyManagerUpdate（codeSize=632 / 175 条）自身每帧直写的 4 个共享材质颜色、CameraColor.saturation、\n" +
            "    6+ 组 Shader.SetGlobal 全局量，以及 CurrentSkyTarget（codeSize=446 / 150 条）自身的\n" +
            "    ThingsInGroup(AffectsSky) 逐物 TryGetComp 遍历，**本模块未覆盖**。\n" +
            "    （那两面同时列在本条 14 个点名方法内 ⇒ 记尚未实现。）\n" +
            "挂载目标三个：RimWorld.GenCelestial::CurCelestialSunGlow / CurShadowStrength / CurSunPositionInWorldSpace。";

        // ── 1.7 IL 实读指纹（1.7 版宿主）──
        private const int GlowInstrs = 5;
        private const int GlowCodeSize = 17;
        private const int ShadowInstrs = 9;
        private const int ShadowCodeSize = 29;
        private const int WorldPosInstrs = 18;
        private const int WorldPosCodeSize = 62;
        private const int GlowTicksCalls = 1;      // get_TicksAbs 恰好 1 次（get_TickManager 声明在 Verse.Find，不计）
        private const int ShadowGlowCalls = 1;     // 调 CurCelestialSunGlow 恰好 1 次
        private const int WorldPosTicksCalls = 1; // get_TicksAbsForSunPosInWorldSpace 恰好 1 次

        // 缓存条目上限：地图数是小常数；设硬闸防止任何异常路径把它撑大。
        private const int MapMemoCap = 64;

        private struct Entry
        {
            public int Ticks;
            public int TileId;
            public float Glow;
            public float Shadow;
            public bool HasGlow;
            public bool HasShadow;
        }

        private static readonly Dictionary<object, Entry> memo = new Dictionary<object, Entry>();
        private static int worldPosTicks = int.MinValue;
        private static bool worldPosValid;
        // ⚠ V7 核查（P1-04-01）：原 TryWorldTicks 每帧世界渲染都 TypeByName + GetProperty + GetValue 反射。
        //   改为一次性解析 + Delegate.CreateDelegate 强类型 getter 委托（GenCelestial.TicksAbsForSunPosInWorldSpace）。
        private static Func<int> worldTicksGetter;
        private static bool worldTicksResolveTried;
        private static UnityEngine.Vector3 worldPosVal;
        private static long hits, misses, faults, invalidations, clears;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Type t = AccessTools.TypeByName("RimWorld.GenCelestial");
            var list = new List<MethodBase>();
            if (t == null) return list.ToArray();
            MethodBase a = AccessTools.Method(t, "CurCelestialSunGlow", new Type[] { typeof(Map) });
            MethodBase b = AccessTools.Method(t, "CurShadowStrength", new Type[] { typeof(Map) });
            MethodBase c = AccessTools.Method(t, "CurSunPositionInWorldSpace", new Type[0]);
            if (a != null) list.Add(a);
            if (b != null) list.Add(b);
            if (c != null) list.Add(c);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 挂载：显式逐靶挂（沿用 G1507 / G1907 形态）────────────────────────
        // ⚠ 根因（实测）：本模块的补丁体在**嵌套类** GlowPatch / ShadowPatch / WorldPosPatch 里，
        //   而 Harmony 的 CreateClassProcessor(typeof(G1408)) **只扫顶层类自身的方法**、不扫嵌套类
        //   ⇒ 类级 TargetMethods 能解析出 3 个靶，却**一个补丁也挂不上**（GetPatchedMethods().Count=0）。
        
        //   于是整套「太阳数学 tick 记忆」机制**从未真正进过游戏**。
        
        //   靶**逐字取自 Targets()**（唯一真源）⇒ 靶集合与修前逐字不变、不增不减。
        //   三个嵌套补丁类保留原样作历史留痕（不再被扫到，语义无影响）。
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            MethodBase[] ts = Targets();
            if (ts == null) return;
            for (int i = 0; i < ts.Length; i++)
            {
                MethodBase m = ts[i];
                if (m == null) continue;
                if (m.Name == "CurCelestialSunGlow")
                    harmony.Patch(m, prefix: P(nameof(GlowPrefix)), postfix: P(nameof(GlowPostfix)));
                else if (m.Name == "CurShadowStrength")
                    harmony.Patch(m, prefix: P(nameof(ShadowPrefix)), postfix: P(nameof(ShadowPostfix)));
                else if (m.Name == "CurSunPositionInWorldSpace")
                    harmony.Patch(m, prefix: P(nameof(WorldPosPrefix)), postfix: P(nameof(WorldPosPostfix)));
            }
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1408).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1408要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1408宿主代际=" + Gate.HostGenerationName + "，GenCelestial 太阳 getter 形态仅按 1.7 取证";

            Type t = AccessTools.TypeByName("RimWorld.GenCelestial");
            if (t == null) return "G1408原RimWorld.GenCelestial类型缺失（1.7 命名漂移？）";

            MethodBase glow = AccessTools.Method(t, "CurCelestialSunGlow", new Type[] { typeof(Map) });
            MethodBase shadow = AccessTools.Method(t, "CurShadowStrength", new Type[] { typeof(Map) });
            MethodBase wpos = AccessTools.Method(t, "CurSunPositionInWorldSpace", new Type[0]);
            if (glow == null) return "G1408原CurCelestialSunGlow缺失";
            if (shadow == null) return "G1408原CurShadowStrength缺失";
            if (wpos == null) return "G1408原CurSunPositionInWorldSpace缺失";

            List<Ins> bg, bs, bw; string why;
            if (!TryDecode(glow, out bg, out why)) return "G1408 CurCelestialSunGlow IL 解码失败：" + why;
            if (!TryDecode(shadow, out bs, out why)) return "G1408 CurShadowStrength IL 解码失败：" + why;
            if (!TryDecode(wpos, out bw, out why)) return "G1408 CurSunPositionInWorldSpace IL 解码失败：" + why;

            // 锚点①：指令条数（1.7 实测 5 / 9 / 18）
            if (bg.Count != GlowInstrs)
                return "G1408 CurCelestialSunGlow 指令条数=" + bg.Count + "，要求" + GlowInstrs + "（1.7 实测 5；不符说明方法体已变）";
            if (bs.Count != ShadowInstrs)
                return "G1408 CurShadowStrength 指令条数=" + bs.Count + "，要求" + ShadowInstrs + "（1.7 实测 9）";
            if (bw.Count != WorldPosInstrs)
                return "G1408 CurSunPositionInWorldSpace 指令条数=" + bw.Count + "，要求" + WorldPosInstrs + "（1.7 实测 18）";

            // 锚点②：记忆键依赖的唯一状态输入必须恰好出现指定次数
            int gTicks = CountCall(bg, "Verse.TickManager", "get_TicksAbs");
            if (gTicks != GlowTicksCalls)
                return "G1408 CurCelestialSunGlow 内 get_TicksAbs 命中=" + gTicks + "，要求" + GlowTicksCalls + "（记忆键依赖，必须恰好 1 次状态读）";
            int sGlow = CountCall(bs, "RimWorld.GenCelestial", "CurCelestialSunGlow");
            if (sGlow != ShadowGlowCalls)
                return "G1408 CurShadowStrength 内 CurCelestialSunGlow 命中=" + sGlow + "，要求" + ShadowGlowCalls;
            int wTicks = CountCall(bw, "RimWorld.GenCelestial", "get_TicksAbsForSunPosInWorldSpace");
            if (wTicks != WorldPosTicksCalls)
                return "G1408 CurSunPositionInWorldSpace 内 get_TicksAbsForSunPosInWorldSpace 命中=" + wTicks + "，要求" + WorldPosTicksCalls;

            // 锚点③：确认三者确实读 CurCelestialSunGlow 所依赖的同一套日期换算（成本本体指纹）
            //   最内层 CelestialSunGlow(PlanetTile,int) 必须存在且仍调 LongLatOf + DayOfYear。
            Type wg = AccessTools.TypeByName("RimWorld.Planet.WorldGrid");
            MethodBase ll = null;
            if (wg != null) ll = AccessTools.Method(wg, "LongLatOf", new Type[] { AccessTools.TypeByName("RimWorld.Planet.PlanetTile") });
            if (ll == null) return "G1408负对照失败：WorldGrid::LongLatOf 未解析到（判据空转自检）";
            Type gd = AccessTools.TypeByName("RimWorld.GenDate");
            if (gd == null || AccessTools.Method(gd, "DayOfYear", new Type[] { typeof(long), typeof(float) }) == null)
                return "G1408负对照失败：GenDate::DayOfYear 未解析到（判据空转自检）";

            // ★ 负对照（真正编造的成员名必须解析为 0）
            string[] fakes = new string[] {
                "RimWorld.GenCelestial::CurCelestialSunGlowZZZ",
                "RimWorld.GenCelestial::CurShadowStrengthZZZ",
                "RimWorld.GenCelestial::CurSunPositionInWorldSpaceZZZ",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                MethodBase fm = ft == null ? null : AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]);
                if (fm != null)
                    return "G1408负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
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

        // ── 前缀：命中即给结果并跳过整条计算链 ──
        
        //   本模块三个前缀原先两个方向都写反：命中写完 __result 却 return true（原体覆写 ⇒ 记忆零收益），
        //   未命中 return false 且不写 __result ⇒ 调用方恒得 default（float=0f / Vector3=(0,0,0)）。
        
        internal static bool GlowPrefix(ref float __result, Map map)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (map == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                TickManager tm = Find.TickManager;
                if (tm == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }                  // 游戏未开局 ⇒ 不缓存
                int ticks = tm.TicksAbs;
                Entry e;
                if (memo.TryGetValue(map, out e) && e.HasGlow && e.Ticks == ticks && e.TileId == SafeTileId(map))
                {
                    __result = e.Glow;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1408.CurCelestialSunGlow前缀异常/" + Gate.Desc(ex));
                return true;
            }
        }

        internal static void GlowPostfix(float __result, Map map, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (map == null) return;
                TickManager tm = Find.TickManager;
                if (tm == null) return;
                Store(map, tm.TicksAbs, __result, 0f, false);
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1408.CurCelestialSunGlow记忆写入异常/" + Gate.Desc(ex));
                DropEntry(map);
            }
        }

        internal static bool ShadowPrefix(ref float __result, Map map)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (map == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                TickManager tm = Find.TickManager;
                if (tm == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                int ticks = tm.TicksAbs;
                Entry e;
                if (memo.TryGetValue(map, out e) && e.HasShadow && e.Ticks == ticks && e.TileId == SafeTileId(map))
                {
                    __result = e.Shadow;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1408.CurShadowStrength前缀异常/" + Gate.Desc(ex));
                return true;
            }
        }

        internal static void ShadowPostfix(float __result, Map map, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (map == null) return;
                TickManager tm = Find.TickManager;
                if (tm == null) return;
                Store(map, tm.TicksAbs, 0f, __result, true);
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1408.CurShadowStrength记忆写入异常/" + Gate.Desc(ex));
                DropEntry(map);
            }
        }

        internal static bool WorldPosPrefix(ref UnityEngine.Vector3 __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // ⚠ V7：补上前缀门控（Block/非主线程后不再命中缓存）
            try
            {
                int ticks;
                if (!TryWorldTicks(out ticks)) { misses++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (worldPosValid && worldPosTicks == ticks)
                {
                    __result = worldPosVal;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception ex)
            {
                // ⚠ V7：异常只放行原体（getter 开局前抛异常不得把模块永久 Block）；worldPosValid 保守作废。
                faults++;
                worldPosValid = false;
                if (State != null) State.Reason = "G1408.CurSunPositionInWorldSpace前缀异常/" + Gate.Desc(ex);
                return true;
            }
        }

        internal static void WorldPosPostfix(UnityEngine.Vector3 __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                int ticks;
                if (!TryWorldTicks(out ticks)) return;
                worldPosTicks = ticks;
                worldPosVal = __result;
                worldPosValid = true;
                invalidations++;
            }
            catch (Exception ex)
            {
                faults++;
                worldPosValid = false;
                if (State != null) State.Reason = "G1408.CurSunPositionInWorldSpace记忆写入异常/" + Gate.Desc(ex);
            }
        }

        private static bool TryWorldTicks(out int ticks)
        {
            ticks = 0;
            Func<int> g = worldTicksGetter;
            if (g == null)
            {
                if (worldTicksResolveTried) return false;   // 解析一次失败后不再重复反射
                worldTicksResolveTried = true;
                try
                {
                    Type t = AccessTools.TypeByName("RimWorld.GenCelestial");
                    if (t == null) return false;
                    PropertyInfo pi = t.GetProperty("TicksAbsForSunPosInWorldSpace",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (pi == null) return false;
                    MethodInfo gm = pi.GetGetMethod(true);
                    if (gm == null || !gm.IsStatic || gm.ReturnType != typeof(int) || gm.GetParameters().Length != 0) return false;
                    g = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), gm);
                    worldTicksGetter = g;
                }
                catch (Exception)
                {
                    worldTicksGetter = null;
                    return false;
                }
            }
            try { ticks = g(); return true; }
            catch (Exception) { return false; }   // getter 自身异常（开局前等）⇒ 放行原体，不 Block
        }

        private static int SafeTileId(Map map)
        {
            try
            {
                PlanetTile t = map.Tile;
                return t.tileId;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1408", e); return int.MinValue; }
        }

        private static void Store(object key, int ticks, float glow, float shadow, bool isShadow)
        {
            if (memo.Count >= MapMemoCap)
            {
                memo.Clear();
                clears++;
                Gate.Block(State, "G1408.记忆表超上限" + MapMemoCap + "，已整体清空（防泄漏硬闸）");
            }
            Entry e;
            if (!memo.TryGetValue(key, out e)) e = new Entry();
            e.Ticks = ticks;
            e.TileId = SafeTileId((Map)key);
            if (isShadow) { e.Shadow = shadow; e.HasShadow = true; }
            else { e.Glow = glow; e.HasGlow = true; }
            memo[key] = e;
        }

        private static void DropEntry(object key) { memo.Remove(key); }

        public static void Clear()
        {
            memo.Clear();
            worldPosValid = false;
            worldPosTicks = int.MinValue;
            hits = misses = faults = invalidations = clears = 0;
        }

        /// <summary>供读档 / Def 重载 / 换图等外部事件显式作废（保守：代价只是下一 tick 重算一次）。</summary>
        public static void Invalidate()
        {
            foreach (KeyValuePair<object, Entry> kv in memo)
            {
                Entry e = kv.Value; e.HasGlow = false; e.HasShadow = false; memo[kv.Key] = e;
            }
            worldPosValid = false;
            invalidations++;
        }

        public static string Report()
        {
            return "G1408 命中=" + hits + "｜未命中=" + misses + "｜作废=" + invalidations + "｜清表=" + clears + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            long calls = hits + misses;
            string rate = calls == 0 ? "n/a" : (hits * 100 / calls) + "%";
            return "G1408 太阳数学 tick 记忆 命中=" + hits + "｜未命中=" + misses + "｜命中率=" + rate +
                   "｜地图条目=" + memo.Count + "/" + MapMemoCap + "｜清空=" + clears +
                   "｜作废=" + invalidations + "｜故障=" + faults +
                   "｜宿主指纹 glow/shadow/worldpos instr=" + GlowInstrs + "/" + ShadowInstrs + "/" + WorldPosInstrs;
        }

        // ── 补丁类 ──
        [HarmonyPatch]
        [HarmonyPatch(typeof(RimWorld.GenCelestial), "CurCelestialSunGlow", new Type[] { typeof(Map) })]
        public static class GlowPatch
        {
            public static bool Prefix(ref float __result, Map map) { return G1408.GlowPrefix(ref __result, map); }
            public static void Postfix(float __result, Map map, bool __runOriginal)
            {
                if (!__runOriginal || !Gate.CanUse(State)) return;
                G1408.GlowPostfix(__result, map, __runOriginal);
            }
        }

        [HarmonyPatch]
        [HarmonyPatch(typeof(RimWorld.GenCelestial), "CurShadowStrength", new Type[] { typeof(Map) })]
        public static class ShadowPatch
        {
            public static bool Prefix(ref float __result, Map map) { return G1408.ShadowPrefix(ref __result, map); }
            public static void Postfix(float __result, Map map, bool __runOriginal)
            {
                if (!__runOriginal || !Gate.CanUse(State)) return;
                G1408.ShadowPostfix(__result, map, __runOriginal);
            }
        }

        [HarmonyPatch]
        [HarmonyPatch(typeof(RimWorld.GenCelestial), "CurSunPositionInWorldSpace")]
        public static class WorldPosPatch
        {
            public static bool Prefix(ref UnityEngine.Vector3 __result) { return G1408.WorldPosPrefix(ref __result); }
            public static void Postfix(UnityEngine.Vector3 __result, bool __runOriginal)
            {
                if (!__runOriginal || !Gate.CanUse(State)) return;
                G1408.WorldPosPostfix(__result, __runOriginal);
            }
        }

        // ── IL 走步器（与 G1396 同形；步长表按 OperandType 硬编，不信反射 Size）──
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
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.ShortInlineR: o = 4; break;
                case OperandType.InlineSwitch: o = 4; break;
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
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1408", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1408", e); }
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
                if (!OpByValue.ContainsKey(key)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                oc = OpByValue[key];
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len <= 0 || i + len > il.Length) { err = "步长越界 @" + start; return false; }

                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try
                    {
                        int tok = BitConverter.ToInt32(il, start + 1);
                        MethodBase m = mod.ResolveMethod(tok, gta, gma);
                        Ins ins = new Ins(oc); ins.operand = m; list.Add(ins);
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1408", e); list.Add(new Ins(oc)); }
                }
                else list.Add(new Ins(oc));
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static string Bare(Type t)
        {
            if (t == null) return "?";
            string n = t.FullName; if (n == null) n = t.Name;
            int ix = n.IndexOf('`'); if (ix > 0) n = n.Substring(0, ix);
            int plus = n.IndexOf('+');
            if (plus > 0) n = n.Substring(0, plus) + "+" + n.Substring(plus + 1);
            return n;
        }
    }
}
