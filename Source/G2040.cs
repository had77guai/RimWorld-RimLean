using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G2040 · 商队夜憩判定（WouldBeRestingAt）按「同 worldGrid + 同瓦片 + 同绝对 tick」记忆
    //   模块编号 G2040（号段 G2039-G2042）
    //
    
    // **RestingNowAt → WouldBeRestingAt 这一支**：
    
    //   它转调 WouldBeRestingAt(tile, GenTicks.TicksAbs)：
    
    
    
    
    //   LongLatOf 走 GetTileCenter + Atan2 + Asin（三角函数），这是本支的全部开销。
    //
    
    
    //    只看 RestingNowAt 会误判「便宜、无需处理」。
    //
    // ── 记忆「精确」（零行为差异）的完整论证链，逐环都有 1.7 IL 证据 ──
    //   ① WouldBeRestingAt(PlanetTile, Int64) 只读三样东西：两个入参 + Find.WorldGrid。
    //      方法体 16 条指令，无字段写入、无静态写入（IL 实读：WouldBeRestingAt）。
    //   ② GenDate::HourFloat(Int64,Single) = GenDate::DayPercent(...) * 24（6 条指令，纯算术）。
    //      GenDate::DayPercent(Int64,Single) = max(DayTick(...),1) / 60000f（13 条指令，纯算术）。
    //      ⇒ 不读任何可变静态（IL 实读：HourFloat / DayPercent）。
    //   ③ WorldGrid::LongLatOf(PlanetTile) **对有效瓦片**走 tile.Layer → PlanetLayer::LongLatOf，
    
    
    //      ⇒ 本模块**只对 tile.Valid == true 记忆**；无效瓦片一律 return true 放行原版。
    //   综上：固定 (WorldGrid 实例, 瓦片值, ticksAbs) 时返回值是常量 ⇒ 命中记忆与重跑原版同值。
    //
    // ── 「同一记忆窗口内确实重复求值」的证据（不是「两个调用点各调一次」）──
    //   Caravan.get_NightResting() 在全程序集有 **6 个静态调用点**
    //   （IL 调用点普查；分母 = 92,357 个方法 / 479,548 个 call-family 操作数；
    //     GetBaseDefinition()==自身、IsOverrideOrVirtual=False ⇒ 静态普查对 override 有效）：
    
    //     ② Caravan::get_LeftRestTicks()
    //     ③ Caravan::get_LeftNonRestTicks()
    //     ④ ForagedFoodPerDayCalculator::ForagedFoodPerDay
    //     ⑤ ForagedFoodPerDayCalculator::GetProgressPerTick
    //     ⑥ Caravan_NeedsTracker::TryGainPsyfocus  ← 每 psylink pawn 每 interval
    //   ①②⑥ 在同一个 tick 内都会各自走一遍 WouldBeRestingAt(caravan 当前瓦片, 当前 TicksAbs)，
    //   而 TicksAbs 在一 tick 内不变 ⇒ 同一记忆窗口内**同一入参对被求值 ≥2 次**。
    //
    // ── 覆盖判定（按覆盖判定规则与关闭理由 D，终态如实记为「部分覆盖·D 档」）──
    //   本条点名 4 个成员：
    //     ① Caravan_PathFollower::PatherTickInterval        —— 成本随 ③ 下降，**已覆盖**
    //     ② Caravan_PathFollower::IsValidFinalPushDestination —— **未覆盖**（见下）
    //     ③ CaravanNightRestUtility::RestingNowAt            —— **已覆盖**（本模块）
    //     ④ Caravan_NeedsTracker::TryGainPsyfocus           —— 成本随 ③ 下降，**已覆盖**
    //   第 ② 条未覆盖，且**已实证不存在更便宜的托管入口**：
    //     IsValidFinalPushDestination 本体就是 Find.WorldObjects.AllWorldObjects 的线性扫描
    //     （IL 实读，30 条指令，逐元素 List.get_Item + WorldObject.get_Tile
    //       + PlanetTile.op_Equality）。
    //     唯一看起来像索引的 WorldObjectsHolder::ObjectsAt(PlanetTile)，其迭代器本体
    //     <ObjectsAt>d__58::MoveNext **也是同一个线性扫描**
    //     （IL 实读：worldObjects[i].Tile == tileID 逐元素比较），
    //     并**没有**走 layerWorldObjects 字典 ⇒ 换过去是 O(N)→O(N) 且多一个迭代器分配。
    //   ⇒ 点名 4 条、覆盖 3 条、缺第 ② 条 ⇒ 按覆盖判定规则属部分覆盖 ⇒
    
    //
    // ── 行为差异面（逐字）──
    //   · 玩家可见结果**完全不变**：命中记忆时写回的 __result 与原版 WouldBeRestingAt
    //     在同一 (worldGrid, 瓦片, ticksAbs) 下**逐位相同**（论证链 ①②③）。
    //   · 无效瓦片、worldGrid 为 null、ticksAbs 回退（换档/重开档）三种情况一律放行原版。
    //   · 本模块只跳过**纯函数重算**，不改任何字段、不改任何控制流、不动 try/finally 边界。
    //   · 记忆表容量封顶 MaxEntries，超限即整表清空重算 ⇒ 内存有界。
    //
    // ── 安全阀 ──
    //   · Validate() 打印 1.7 方法体内 GenDate::HourFloat 锚点的匹配数，≠1 即 Block 自己。
    //   · 前缀任何一步取不到入参/网格/tile 有效性 ⇒ return true（放行原版，成本复现）。
    //   · catch 分支**必须 return true**（fail-safe）：若在 catch 里 return false 而不写 __result，
    //     同靶后记会把 false 当成原版真值写进记忆表 ⇒ 一次异常就永久钉死该瓦片
    //     （同工程 G1444 曾被抓到的残余缺陷）。
    // =====================================================================
    [LeanModule("G2040", "商队夜憩判定按同瓦片同 tick 记忆", 2, HostGen.V17)]
    public static class G2040
    {
        public static ModuleState State;
        public const string ContractId = "G2040.D11.4.would-beresting-memo.v1";
        public const string ContractDescription =
            "改什么：商队每被问一次「此刻算不算在休息」，原版都要把该瓦片的经纬度算出来 ——\n"
            + "GetTileCenter + Atan2 + Asin 三个三角函数，再折算成一天里的钟点，与 6 点 / 22 点比较。\n"
            + "同一 tick 内这条链被问 6 个不同地方（CantMove / LeftRestTicks / LeftNonRestTicks /\n"
            + "ForagedFoodPerDay / GetProgressPerTick / TryGainPsyfocus），而同一 tick 里绝对 tick 不变、\n"
            + "商队所在瓦片也不变 ⇒ 同一个 (瓦片, tick) 被反复重算同一个答案。\n"
            + "本模块把 WouldBeRestingAt 的结果按（worldGrid 实例, 瓦片, 绝对 tick）记住，问过的不再算三角函数。\n"
            + "\n"
            + "  点名 4 个成员，覆盖 3 个\n"
            + "    · CaravanNightRestUtility::RestingNowAt      —— 已消除（就是本模块的目标）；\n"
            + "    · Caravan_PathFollower::PatherTickInterval   —— 它每 interval 读的 CantMove 链走\n"
            + "      NightResting 末段，该段现已记忆命中 ⇒ 本条点名的成本降为 O(1) 查表；\n"
            + "    · Caravan_NeedsTracker::TryGainPsyfocus     —— 同上，它 IL 读的 get_NightResting\n"
            + "      与 CantMove 读的是同一个叶子，本 tick 内第二次命中记忆；\n"
            + "    · Caravan_PathFollower::IsValidFinalPushDestination —— **未覆盖**。\n"
            + "  第 4 条未覆盖的实证：该方法本体就是 Find.WorldObjects.AllWorldObjects 的线性扫描\n"
            + "  （30 条指令，逐元素 List.get_Item + WorldObject.get_Tile + PlanetTile.op_Equality）；\n"
            + "  唯一形似索引的 WorldObjectsHolder::ObjectsAt(PlanetTile)，其迭代器\n"
            + "  <ObjectsAt>d__58::MoveNext 实测同样是逐元素 worldObjects[i].Tile == tileID 线性扫描，\n"
            + "  并未走 layerWorldObjects 字典 ⇒ 替换是 O(N)→O(N) 且多一个迭代器分配。\n"
            + "  ⇒ 属部分覆盖且按理由 D 处理（行为风险 HIGH）⇒  终态 = 已关闭（D 档），不得记「已修复」。\n"
            + "为什么记忆是精确的（零行为差异）\n"
            + "  · WouldBeRestingAt 只读两个入参 + Find.WorldGrid（16 条指令，无任何字段写入）；\n"
            + "  · GenDate.HourFloat = DayPercent*24；DayPercent = max(DayTick,1)/60000f —— 全纯算术；\n"
            + "  · WorldGrid.LongLatOf **仅对有效瓦片**只依赖瓦片本身；对无效瓦片它会去问\n"
            + "    Find.AnyPlayerHomeMap（活的宿主查询）⇒ 本模块对无效瓦片一律不记忆、放行原版。\n"
            + "  ⇒ 固定 (worldGrid, 瓦片, 绝对 tick) 时返回值是常量，命中记忆与重跑原版同值。\n"
            + "省掉多少：每次命中省一次 LongLatOf（含 Atan2/Asin）+ 两次钟点算术。本机没有实测数字。\n"
            + "代价：多一张小哈希表（容量封顶，超限整表清空重算）。不改任何玩家可见结果。\n"
            + "安全网：Validate 锚点数≠1 即 Block 自己；取不到入参/网格或瓦片无效即放行原版；\n"
            + "任何异常一律 return true 放行，绝不吐默认值。";

        // ── 记忆键：三个输入全在里面，少一个都不够 ──
        private struct Key
        {
            public PlanetTile Tile;     // 值类型，自带 Equals/GetHashCode/op_Equality
            public long TicksAbs;       // WorldGrid.LongLatOf 的另一个输入
            public WorldGrid Grid;     // Find.WorldGrid，换世界后实例不同 ⇒ 旧记忆自然失效
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Tile.GetHashCode();
                    h = (h * 397) ^ TicksAbs.GetHashCode();
                    h = (h * 397) ^ (Grid == null ? 0 : Grid.GetHashCode());
                    return h;
                }
            }
        }
        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b)
            {
                return a.TicksAbs == b.TicksAbs && a.Grid == b.Grid && a.Tile == b.Tile;
            }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        private const int MaxEntries = 4096;

        private static readonly Dictionary<Key, bool> Memo = new Dictionary<Key, bool>(KeyEq.Instance);
        private static long calls, hits, misses, drops, overflows, resets, faults;
        private static long lastTicksAbs = long.MinValue;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(235)，打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 232;

        // ── 补丁目标：只挂 WouldBeRestingAt —— RestingNowAt 只是转发，挂了它省不到三角函数 ──
        private static MethodBase Target()
        {
            return AccessTools.Method(typeof(CaravanNightRestUtility), "WouldBeRestingAt",
                new[] { typeof(PlanetTile), typeof(long) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            harmony.Patch(t,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G2040), nameof(PrefixMemo))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G2040), nameof(PostfixMemo))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2040要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2040仅在宿主代际 1.7 上验证过";
            MethodBase t = Target();
            if (t == null) return "G2040原CaravanNightRestUtility.WouldBeRestingAt(PlanetTile,Int64)签名缺失";

            // ⚠ 锚点必须与宿主方法**同程序集**（Assembly-CSharp 内的 MethodDef）。
            //   若拿 corelib 侧成员（System.Math::Atan2 之类）的 MethodDef token 去比，
            //   IL 里嵌的是 MemberRef，记号恒不相等 ⇒ 匹配数恒 0（运行时校验抓过这种「静默永不安装」）。
            //   这里选 GenDate::HourFloat —— 与 WouldBeRestingAt 同在 Assembly-CSharp，
            
            MethodInfo hf = AccessTools.Method(typeof(GenDate), "HourFloat", new[] { typeof(long), typeof(float) });
            int n = MethodAnchor(t, hf);
            if (n != 1) return "G2040原WouldBeRestingAt的GenDate.HourFloat锚点数=" + n + "，要求1";

            // 解码器自检：锚点扫描本身若解析不出方法体，不能当作「锚点不存在」。
            if (t.GetMethodBody() == null || t.GetMethodBody().GetILAsByteArray() == null)
                return "G2040原WouldBeRestingAt取不到方法体，锚点判据不可用";
            return null;
        }

        internal static int MethodAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        // ── 前缀：命中记忆 ⇒ 写 __result 并跳体（return false）；其余一律 return true 放行原版 ──
        private static bool PrefixMemo(PlanetTile tile, long ticksAbs, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                // 无效瓦片：LongLatOf 会回落去问 Find.AnyPlayerHomeMap（活的宿主查询），
                // 不是纯函数 ⇒ 绝不记忆，直接放行原版。
                if (!tile.Valid) { drops++; if (meter) ModuleProbe.Miss(Slot); return true; }
                WorldGrid grid = Find.WorldGrid;
                if (grid == null) { drops++; if (meter) ModuleProbe.Miss(Slot); return true; }
                
                if (ticksAbs < lastTicksAbs) { Memo.Clear(); resets++; }
                lastTicksAbs = ticksAbs;

                bool v;
                if (Memo.TryGetValue(new Key { Tile = tile, TicksAbs = ticksAbs, Grid = grid }, out v))
                {
                    hits++;
                    __result = v; if (meter) ModuleProbe.Hit(Slot);      // ← 命中：先写 __result
                    return false;      // ← 再 return false = 跳过原体并采用 __result
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;           // ← 未命中：放行原版
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G2040.记忆门/" + Gate.Desc(e));
                // ⚠⚠ catch 必须 return true（放行）。写 false 会跳体且不写 __result，
                //    同靶后记会把这个 false 当原版真值写进记忆表 ⇒ 一次异常永久钉死该瓦片。
                return true;
            }
        }

        // ── 后缀：原版跑完 ⇒ 写入记忆 ──
        private static void PostfixMemo(PlanetTile tile, long ticksAbs, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (!tile.Valid) return;
                WorldGrid grid = Find.WorldGrid;
                if (grid == null) return;
                if (Memo.Count >= MaxEntries) { Memo.Clear(); overflows++; }
                Memo[new Key { Tile = tile, TicksAbs = ticksAbs, Grid = grid }] = __result;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G2040.记忆写入/" + Gate.Desc(e));
            }
        }

        public static void Clear() { Memo.Clear(); }

        public static string Report()
        {
            return "G2040 询问=" + calls + "｜记忆命中=" + hits + "｜原路重算=" + misses + "｜无效瓦片放行=" + drops + "｜表=" + Memo.Count + "｜容量溢出清表=" + overflows + "｜tick回退清表=" + resets + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2040 询问=" + calls + "｜记忆命中=" + hits + "｜原路重算=" + misses +
                "｜无效瓦片放行=" + drops + "｜表=" + Memo.Count +
                "｜容量溢出清表=" + overflows + "｜tick 回退清表=" + resets + "｜故障=" + faults;
        }
    }
}
