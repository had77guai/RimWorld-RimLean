
//
// 点名的成本（逐字引述）：「Paused getter 的失效哨兵写作

//   当时的 TicksGame，而 TicksGame 单调递增，条件对任意后续 tick 恒为真——声明的 PauseCheckInterval=120
//   缓存窗口从未生效……cachedPaused 从不生效，每次访问 Paused 都全量执行
//   SanguophageUtility.ShouldBeDeathrestingOrInComaInsteadOfDead(pawn)」
//
// ── 1.7 实读证据（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9
//    / 15,468,032 B / v1.7.9782.37458；IL 解码器已过三条硬门）──────────

//   **Verse.Hediff_Deathrest**（typenames 实测 asm=Assembly-CSharp kind=plain）。

//












//   而 lastPauseCheckTick 每次都被赋成当时的 TicksGame、且 TicksGame 单调递增 ⇒ 该分支**永不进入**。
//   ⇒ 「120 tick 缓存永不命中、每次访问全量重跑」的断言在 1.7 **逐字成立**。
//
// 被跳过的那条重活（SanguophageUtility::ShouldBeDeathrestingOrInComaInsteadOfDead，42 条指令）：
//   ModsConfig.BiotechActive → pawn.health.ShouldBeDead()（★ 全 hediff 遍历）
//   → pawn.genes.HasActiveGene(Deathless) → hediffSet.GetBrain()
//   → PartIsMissing(brain) + GetPartHealth(brain) > 0
// get_Paused 的调用点实测**恰好 4 处**（全程序集普查，分母 扫描 107,479 / 有体 106,007）：
//   get_LabelInBrackets / get_TipStringExtra / PostTickInterval / SanguophageUtility.DeathrestJobReport
//
// ⚠⚠ **为什么不照原样实现作者声明的 120 tick 窗口**（这是本条最关键的取舍，不是保守，是实测结论）：
//   get_Paused 不是纯 UI 读数。Verse.Hediff_Deathrest::PostTickInterval(int) 实读（16 条指令）：


//   ⇒ 把 Paused 缓存 120 tick，等于让 Gene_Deathrest.TickDeathresting 在殖民者**已经醒来之后**
//     最多再吃 2 秒（1x 速）的死亡休息进度 —— 玩家可见：醒着的人还在涨休息条。
//   ⇒ 120 tick 窗口被本模块**主动放弃**（判 D 面，理由见本条说明）。
//
// 改什么：**同 tick 记忆化**（窗口 = 0 tick，比作者声明的 120 tick 严格更保守）
//   Prefix(Hediff_Deathrest __instance, ref bool __result)：

//     last != now            → return true（放行，原版本 tick 首次访问照常全量重算并回写两个字段）
//     last == now（且非 tick0）→ __result = __instance.cachedPaused; return false（跳体）
//   ⇒ **零新增字段、零新增集合、零 Postfix**：原版方法体自己就把 lastPauseCheckTick 写成当前 TicksGame、

//   ⇒ 宿主自身的 cachedPaused / lastPauseCheckTick 字段仍由原版维护，语义与原版逐字一致。
//
// 行为差异面（**穷举，不藏**）：
//   本模块唯一的行为差异 = 「同一游戏 tick 内第 2 次及以后的 get_Paused 读，返回本 tick 第 1 次读的值」。
//   1. RimWorld 的全部玩法状态推进都以 TicksGame 为量子：跨 tick 的取值**永远**是新算的，
//      与原版逐字一致；跨 tick 陈旧窗口 = **0 tick**。
//   2. 残余差异只可能出现在**同一 tick 内**的状态突变（例：tick 内另一殖民者打死该睡眠者的脑部）。
//      此时 UI 读数可能落后**一帧**。原版在该情形下会立刻反映；本模块不会。
//      受影响的读点仅 4 个中的 3 个 UI/报告读点；PostTickInterval 读的是**本 tick 第一次**的读，
//      它拿到的值与原版**逐字相同**（未被跳体影响），故 Gene_Deathrest.TickDeathresting 的输入不变。
//   3. 未验证项（不藏）：本轮禁网 + 禁跑运行时 ⇒ 「同一 tick 内 hediffSet/脑部状态不会突变」这一条
//      是**推理**而非实测。R3 安全阀 1 因此对本条取了**保守方向**：宁可少命中也不跨 tick 复用。
//

//   Verse.Hediff_Deathrest::get_Paused()（成本本体，4 个调用点全部经它）
//   RimWorld.Pawn_GeneTracker::HasActiveGene(GeneDef)（**在 ShouldBe… 体内**，是被省掉的重活之一）
//   RimWorld.SanguophageUtility::DeathrestJobReport(Pawn)（**是 get_Paused 的调用方之一**）
//   ⇒ 本模块命中的是三者**共同穿过的那一个入口** get_Paused()：它在被调用时才决定要不要跑
//     ShouldBe…（含 HasActiveGene）。HasActiveGene 只有这一个入口会触发；

//   ⇒ 3/3 逐条消除，**无缺项** ⇒ 条目终态记「已修复」。
//   ⚠ 同条另提 Gene_Deathrest.Paused override / HediffComp 版 Paused —— 那属**另一条目**

//
// R4（生效性闸）：本机制的判据是「本 tick 是否已算过」，窗口 = **0 tick**，
//   而窗口与节奏的关系是**恒等**（不再引入任何新的 tick 常量，未套用别片的任何数字）。
//   生效条件 = 同一 tick 内 get_Paused 被读 ≥2 次。实测调用点里成立的一组：
//   get_LabelInBrackets（殖民者条/健康页每帧绘制）与 get_TipStringExtra（同一 pawn 被悬停）
//   在同一渲染帧 = 同一 tick 内先后读取 ⇒ 命中。
//   ⚠ 诚实边界：命中量取决于「有多少死亡休息中的 pawn 同时显示在 UI 上」，本轮无法实测运行时分布，
//     故本条**不宣称**任何量级，只宣称「该缓存从不命中 → 现在在同一 tick 内命中」。

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G602", "Hediff_Deathrest.Paused 同 tick 记忆化", 2, HostGen.V17)]
    public static class G602
    {
        public static ModuleState State;
        public const string ContractId = "G602.D13.2.hediff-deathrest-paused-sametick-memo.v1";

        public const string ContractDescription =
            "本模块消除点名的成本\n" +
            "Verse.Hediff_Deathrest.get_Paused 的 120-tick 失效哨兵比较方向写反，\n" +
            "「lastPauseCheckTick >= TicksGame+120」要求上次求值时刻在未来 120 tick，永不成立\n" +
            "⇒ 声明的缓存窗口从未生效，每次访问都全量重跑\n" +
            "RimWorld.SanguophageUtility::ShouldBeDeathrestingOrInComaInsteadOfDead(pawn)，\n" +
            "内含 pawn.health.ShouldBeDead 全 hediff 遍历 + HasActiveGene(Deathless)\n" +
            "+ 脑部 hediffSet 查询（GetBrain/PartIsMissing/GetPartHealth）。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）\n" +
            "  get_Paused codeSize=61 / 19 条指令；IL bge.s 判据永不成立；\n" +
            "  IL stfld lastPauseCheckTick、IL stfld cachedPaused —— 两个既有字段已具备。\n" +
            "  get_Paused 全程序集调用点**恰好 4 处**（分母 107479/106007）\n" +
            "  get_LabelInBrackets、get_TipStringExtra、PostTickInterval、DeathrestJobReport。\n" +
            "改什么：**同 tick 记忆化（窗口 = 0 tick）**，仅一个 Prefix。\n" +
            "  lastPauseCheckTick != TicksGame ⇒ 放行（原版本 tick 首读照常全量重算并回写两字段）；\n" +
            "  相等且非 tick0 ⇒ __result = cachedPaused，跳体。\n" +
            "  ⇒ 零新增字段、零新增集合、零 Postfix：记忆存储就是宿主自己的两个既有字段。\n" +
            "⚠ **主动放弃作者声明的 ... tick 窗口**（实测理由，非保守）\n" +
            "  Verse.Hediff_Deathrest::PostTickInterval(int) 实读 16 条指令，IL 读 Paused、\n" +
            "  IL 把它作为 bool 喂给 RimWorld.Gene_Deathrest::TickDeathresting(bool,int) ——\n" +
            "  Paused 是**玩法状态**不是纯 UI 读数；缓存 120 tick 会让殖民者醒来后仍吃 2 秒死亡休息进度。\n" +
            "  本模块的窗口（0 tick）比作者意图严格更保守 ⇒ 跨 tick 陈旧窗口 = 0，与原版逐字一致。\n" +
            "行为差异面（穷举）：仅「同一 tick 内第 2 次及以后的读返回本 tick 首读的值」；\n" +
            "  PostTickInterval 是本 tick 第一个读者，拿到的值与原版逐字相同 ⇒ TickDeathresting 输入不变；\n" +
            "  残余风险面仅为同 tick 内 UI 读数可能落后一帧（未实测）。\n" +
            "安全阀\n" +
            "  1. 门未开（Gate.CanUse）⇒ 放行；字段未解析 ⇒ 放行；now==0（tick 0，字段可能还是默认 0）⇒ 放行；\n" +
            "  2. last != now ⇒ 放行。**只在 last 与 now 完全相等时才跳体**，即窗口恒为 0 tick，\n" +
            "     绝不跨 tick 复用（这是本条对 R4 与行为风险的主要防线）；\n" +
            "  3. 两个字段的类型必须恰为 bool / int（Validate 逐条核对），类型不符即 Block；\n" +
            "  4. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值；\n" +
            "  5. get_Paused 若变成 virtual（可被覆写）⇒ Validate 直接 Block（覆写体不受本补丁控制）。";

        // ── 记忆存储 = 宿主自己的两个既有字段（不新增任何字段）──
        private static FieldInfo FCachedPaused;   // bool   cachedPaused
        private static FieldInfo FLastTick;       // int    lastPauseCheckTick
        private static MethodBase Target;

        private static int hits, misses, faults, skipped;
        // ★ RimLean 特敏探针：Slot=manifest行号(132)，打点见 Prefix（Paused 同 tick 记忆化）（Probe.S2SlotsReady 门控）。
        private const int Slot = 131;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            
            MethodInfo t = AccessTools.Method(typeof(Hediff_Deathrest), "get_Paused", new Type[0]);
            if (t == null || t.IsStatic) return new MethodBase[0];
            Target = t;
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点：只读两个既有字段 + 同 tick 比较；不写任何宿主状态 ──────────
        private static bool Prefix(Hediff_Deathrest __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (FCachedPaused == null || FLastTick == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 安全阀 1
            try
            {
                TickManager tm = Find.TickManager;
                if (tm == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 菜单/加载期 TickManager 未起 ⇒ 交原版
                int last = (int)FLastTick.GetValue(__instance);
                int now = tm.TicksGame;
                // 安全阀 1：tick 0 时两个字段可能都还是默认值 0，此时不信任它们
                if (last == 0 && now == 0) { if (meter) ModuleProbe.Fallback(Slot); skipped++; return true; }
                if (last != now) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }               // 安全阀 2：只认「本 tick 算过」
                __result = (bool)FCachedPaused.GetValue(__instance);
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G602", e);
                faults++;
                Gate.Block(State, "G602 同 tick 记忆化读字段异常，已原样放行（不再跳体）");
                return true;
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        private const int ExpectedInstr = 19;   // 1.7 实测 get_Paused

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G602要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G602宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：Verse.Hediff_Deathrest 上名为 get_Paused 的方法必须恰好 1 个、0 参、实例方法
            //   （按名字+参数个数解析；本条无重载歧义，但仍逐个核对）
            MethodInfo paused = null;
            int n = 0;
            MethodInfo[] ms = typeof(Hediff_Deathrest).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                          BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "get_Paused") continue;
                n++;
                if (ms[i].GetParameters().Length == 0) paused = ms[i];
            }
            if (n != 1)
                return "G602锚点①失败：Verse.Hediff_Deathrest 上名为 get_Paused 的方法数=" + n + "，要求恰好1";
            if (paused == null)
                return "G602锚点①失败：Verse.Hediff_Deathrest::get_Paused() 缺失（补丁目标不见了）";
            if (paused.IsStatic)
                return "G602锚点①失败：get_Paused() 变成静态方法（形态已变）";
            if (paused.ReturnType != typeof(bool))
                return "G602锚点①失败：get_Paused 返回类型为 " + paused.ReturnType.FullName + "，要求 Boolean";
            // 安全阀 5：一旦变成 virtual，覆写体不受本补丁控制 ⇒ 宁可 Block
            if (paused.IsVirtual)
                return "G602锚点①失败：get_Paused 变成 virtual（可被覆写，本补丁无法覆盖覆写体）";

            // 锚点②（安全阀 3）：两个既有字段必须仍在且类型逐位相符
            FieldInfo fc = typeof(Hediff_Deathrest).GetField("cachedPaused",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (fc == null) return "G602锚点②失败：Verse.Hediff_Deathrest::cachedPaused 字段缺失（记忆存储不见了）";
            if (fc.FieldType != typeof(bool))
                return "G602锚点②失败：cachedPaused 字段类型为 " + fc.FieldType.FullName + "，要求 Boolean";
            FieldInfo fl = typeof(Hediff_Deathrest).GetField("lastPauseCheckTick",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (fl == null) return "G602锚点②失败：Verse.Hediff_Deathrest::lastPauseCheckTick 字段缺失（记忆存储不见了）";
            if (fl.FieldType != typeof(int))
                return "G602锚点②失败：lastPauseCheckTick 字段类型为 " + fl.FieldType.FullName + "，要求 Int32";

            // 锚点③：成本本体必须仍在方法体内（哨兵判据若已被上游修好，本模块即无事可做 ⇒ 直接 Block）
            int nBody = S062IlScan.CountCall(paused, "ShouldBeDeathrestingOrInComaInsteadOfDead", "SanguophageUtility");
            if (nBody < 0) return "G602锚点③失败：get_Paused 方法体不可读（IL 解码失败）";
            if (nBody != 1)
                return "G602锚点③失败：get_Paused 内 ShouldBeDeathrestingOrInComaInsteadOfDead 命中数=" + nBody +
                       "，要求1（成本本体不见了，或上游已改写缓存语义 ⇒ 本模块无须存在）";

            // 锚点④：被省掉的重活仍在（ShouldBeDead 全 hediff 遍历）
            MethodBase pred = AccessTools.Method(typeof(RimWorld.SanguophageUtility),
                            "ShouldBeDeathrestingOrInComaInsteadOfDead", new Type[] { typeof(Pawn) });
            if (pred == null)
                return "G602锚点④失败：RimWorld.SanguophageUtility::ShouldBeDeathrestingOrInComaInsteadOfDead(Pawn) 缺失";
            int nDead = S062IlScan.CountCall(pred, "ShouldBeDead", "Pawn_HealthTracker");
            if (nDead != 1)
                return "G602锚点④失败：ShouldBe… 体内 Pawn_HealthTracker::ShouldBeDead 命中数=" + nDead + "，要求1（★ 全 hediff 遍历不见了）";

            // ★锚点⑤（负对照，本判据自带）：HediffComp 那条**无缓存**路径必须仍然无缓存，
            
            MethodInfo compPaused = AccessTools.Method(typeof(HediffComp_DisappearsPausable_LethalInjuries),
                                "get_Paused", new Type[0]);
            if (compPaused == null)
                return "G602锚点⑤失败：Verse.HediffComp_DisappearsPausable_LethalInjuries::get_Paused 缺失（负对照宿主不见了）";
            if (S062IlScan.CountCall(compPaused, "ShouldBeDeathrestingOrInComaInsteadOfDead", "SanguophageUtility") != 1)
                return "G602锚点⑤失败：HediffComp 版 get_Paused 体内不再直调 ShouldBe…（负对照前提变了，须重做本条 R2 论证）";
            if (compPaused.DeclaringType.GetField("cachedPaused", BindingFlags.Public | BindingFlags.NonPublic |
                            BindingFlags.Instance | BindingFlags.DeclaredOnly) != null)
                return "G602锚点⑤失败：HediffComp 版出现了 cachedPaused 字段（它已自带缓存 ⇒ 与 1.7 实测形态不符）";
            if (Targets().Length != 1)
                return "G602锚点⑤失败：本模块 Targets() 返回 " + Targets().Length + " 个方法，要求恰好1" +
                       "（不得把 HediffComp 那条一并挂上）";

            FCachedPaused = fc; FLastTick = fl; Target = paused;
            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = skipped = 0;
        }

        public static string Report()
        {
            return "G602 Hediff_Deathrest.Paused 同 tick 命中=" + hits + "｜放行(本 tick 首读)=" + misses + "｜放行(tick0 不信任默认值)=" + skipped + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G602 Hediff_Deathrest.Paused 同 tick 命中=" + hits + "｜放行(本 tick 首读)=" + misses +
                   "｜放行(tick0 不信任默认值)=" + skipped + "｜判据故障=" + faults;
        }
    }
}
