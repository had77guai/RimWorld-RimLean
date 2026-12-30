// G2511 · 家区污物表重建：把「全图每格一次 O(F) 反扫」收窄为「只有家区内的格才做事」
//

//   ⚠ 本模块**不**把该条目记为已修复：本条点名的三段成本里，本模块消掉一段
//     （RebuildAll 的全图逐格重建），另两段（污物移除 O(n) 线性查找、
//     家区缩小/重绘对每格反向全表扫描）本模块没有消除、也不打算在本轮消除
//     （理由与预分支方案见下文成本说明）⇒ 只算部分覆盖（其余部分尚未处理），模块仍为 G2511。
//
// ── 1.7 真程序集 IL 核对（工具：自写 IL 探针，自检三项全过）──────────────────────


//   探针自检：methods_total=74302 / methods_with_body=73323 / decode_fail=0 /


//              正对照 8 条全部 >0（get_TicksGame=1127 / get_TickManager=1298 /


//              负对照 4 条全部 =0（编造成员查不到，无 .ctor 回退）。
//



//      ⇒ 本条点名的「RebuildAll 遍历 map.AllCells 对每格调 Notify_HomeAreaChanged」在 1.7 上成立。



//      ⇒ 本条点名的「反向遍历整个列表逐个比对 Position」只对**家区外**那半边成立。

//      只有 Home[filth.Position] 为真时才把污物放进 filthInHomeArea
//      ⇒ 表里每一件的 Position 都在家区内。
//
// ── 机制（只改「做不做」，不改任何判定）──────────────────────────────────────
//   RebuildAll 的转译：逐格调用换成「只有该格在家区内才通知」。
//   家区外的格在 RebuildAll 上下文里**必然是空操作**，逐步证明：

//     · 之后只有 Notify_HomeAreaChanged 的**家区内**分支会往表里 Add，
//       而 Add 进去的污物就落在**那个家区格**上（GetThingList(cell,map) 给出该格的东西）；
//     ⇒ 任意时刻表里每一件的 Position 都是**家区格**；
//     ⇒ 对一个**非家区格** c，Notify_HomeAreaChanged(c) 的家区外分支
//       （反向整表扫描找 Position==c 的并 RemoveAt）**必然一件都找不到** ⇒ 纯空转。
//   ⇒ 跳过它**逐位等价**：表的**内容与顺序都不变**（家区格仍按原顺序处理），
//     成本从「O(全图格数 × 污物表长度)」降到「O(全图格数)」。
//
// ── 行为差异面（玩家能看到什么变了）─────────────────────────────────────────
//   **无。** 清洁工看到的污物清单（内容与顺序）、清扫优先级、区域范围判定全部与原版相同；
//   唯一可观察的差别是**速度**（地图初始化 / 引力船降落 / 整表重建时更快）。
// =====================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G2511", "家区污物表重建：全图逐格 O(F) 反扫收窄为只做家区内的格", 2, HostGen.V17)]
    public static class G2511
    {
        public static ModuleState State;
        public const string ContractId = "G2511.D4.3-023.lister-filth-in-home-area-rebuild-local.v1";

        public const string ContractDescription =
            "改什么：游戏有一张「家区里的脏东西」清单。地图刚建好、引力船降落时，它会**重建**这张表\n" +
            "先把整张地图每格过一遍，而每一格里又有一次对整张脏东西表的反向扫描\n" +
            "⇒ 地图大、脏东西多时是平方级的，落地会明显卡一下。\n" +
            "本模块让重建只对**家区内的格**做事：家区外的格在重建时本来就是白扫\n" +
            "（表刚被清空过，之后只有家区内的格会往里塞东西 ⇒ 那些格的脏东西不可能在非家区格上）。\n" +
            "\n" +
            "本条**不记为已修复**（部分覆盖），因为同时点名的「污物移除 O(n) 线性查找」与\n" +
            "「家区缩小/重绘对每格反向全表扫描」两段本模块没有消除\n" +
            "① 污物销毁时那张表是 List<Thing>，找一件东西只能整表扫；要做到 O(1) 定位就得给它另建一份\n" +
            "   位置索引，而索引一旦与原表失同步就会**静默改变清洁工看到的污物范围**（比慢更糟），\n" +
            "   且 Verse.Area 有 Clear（家区可被整体清空而不逐格通知）⇒ 不变量并非无条件成立；\n" +
            "② 家区缩小/重绘那条同理。⇒ 只算部分覆盖（其余部分尚未处理），模块仍为 G2511。\n" +
            "路径判据（看路径不看方法名）：成本路径 = 地图初始化/引力船降落 → ListerFilthInHomeArea.RebuildAll\n" +
            "→ Notify_HomeAreaChanged（家区外分支）→ 反向整表扫描。\n" +
            "本模块挂在成本实际发生的 RebuildAll 本体上，不是挂在调用方名字上。\n" +
            "逐路径点名：本条点名的七个成员里，成本主体是 RebuildAll 的全图逐格重建这一段；\n" +
            "Notify_HomeAreaChanged 的家区外反扫与 Notify_FilthDespawned 的整表查找是**另两段**成本（本模块未覆盖）；\n" +
            "GetThingList（13 B / 5 条指令）与 GenMath::Position（14 B / 5 条指令）是叶子、\n" +
            "PlaceGravship 与 Area_Home.Set 是触发方 ⇒ 后四者不是成本主体。\n" +
            "1.7 IL 核对读数：RebuildAll codeSize=65 / 25 条指令（Clear 后遍历 map.get_AllCells 逐格调\n" +
            "Notify_HomeAreaChanged）；Notify_HomeAreaChanged codeSize=145 / 62 条指令，**分两条路**\n" +
            "家区内走 GetThingList 逐件 isinst Filth 后 Add（增量），家区外（IL 起）才做\n" +
            "**反向整表扫描**（逐个 get_Position 比对）并 RemoveAt；Notify_FilthSpawned codeSize=42 / 13 条指令\n" +
            "证明**不变量**「只有 Home[污物.Position] 为真才入表」⇒ 表里每一件的 Position 都在家区内。\n" +
            "安全网：锚点在 1.7 真程序集上逐条核对 —— RebuildAll 方法体长度与 Notify_HomeAreaChanged 的调用点数\n" +
            "必须对上；同形的兄弟方法调用点与编造的方法名两个负对照必须全为 0；任一不符即整模块不挂载。\n" +
            "补丁体自身抛异常、或判不出家区归属 ⇒ 一律原样退回原版的逐格通知，行为与原版逐位相同。";

        // ── 1.7 实测常量（宿主二进制决定）────────────────────────
        private const int AnchorRebuildIlBytes = 65;   // RebuildAll 方法体长度
        private const int AnchorRebuildCall = 1;       // RebuildAll 里 Notify_HomeAreaChanged 的调用点数
        private const int NegWindow = 0;               // 负对照命中数

        // ── 解析结果 ─────────────────────────────────────────────────────────
        private static MethodInfo mRebuildAll, mNotifyInRebuild;
        private static FieldInfo fListerMap;
        private static FieldInfo fMapAreaManager;
        private static bool resolved;

        private static long calls, skippedNonHome, faults;
        // T21 存疑埋点细行（只计数、不改决策路径）：运行期拆分 runtimeHome=家区内格走原版通知次数、
        // runtimeUnknown=判不出归属（lister 为空/家区为 null）走原版通知次数（与 skippedNonHome 合计应约等于 calls，
        // 异常在分支判定前抛出时差额记入 faults）；静态安装 transRuns=转译器实际运行次数、
        // transReplacedTotal=历次替换的调用点累计数（lastTransHits 仅为末次结果、非累计）。
        private static long runtimeHome, runtimeUnknown, transRuns, transReplacedTotal;

        // ★ RimLean 特敏探针：Slot=manifest行号（312）；打点见 Transpiler 运行时替换体 NotifyHomeAreaChangedInRebuild（Entered=替换体入口 / Hit=家区外格跳过原通知生效 / Miss=家区内或判不出归属或入参空走原版通知；替换体内无Gate守卫⇒fallback不适用；异常catch不计）。
        private const int Slot = 309;
        private static int lastTransHits;

        public static int LastAnchorHits, LastNegAnchorHits, LastVerifiedHits, LastNegVerifiedHits;
        public static int LastNegSiblingHits, LastFabricatedNameHits, LastScanDenominator;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;

            Type listerType = AccessTools.TypeByName("RimWorld.ListerFilthInHomeArea");
            if (listerType == null) return;
            mRebuildAll = AccessTools.Method(listerType, "RebuildAll", Type.EmptyTypes);
            fListerMap = AccessTools.Field(listerType, "map");
            fMapAreaManager = AccessTools.Field(typeof(Map), "areaManager");
            mNotifyInRebuild = typeof(G2511).GetMethod("NotifyHomeAreaChangedInRebuild", BindingFlags.Static | BindingFlags.NonPublic);
        }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Resolve();
            if (mRebuildAll == null) return new MethodBase[0];
            return new MethodBase[] { mRebuildAll };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mRebuildAll == null) return;
            harmony.Patch(mRebuildAll, transpiler: new HarmonyMethod(
                typeof(G2511).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // ── RebuildAll 的转译：逐格通知 → 只有家区内的格才通知 ─────────────────
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            Resolve();
            transRuns++;   // 细行：静态安装计数（转译器实际运行次数）
            var src = new List<CodeInstruction>(instructions);
            if (mRebuildAll == null || mNotifyInRebuild == null)
            {
                lastTransHits = 0;
                return instructions;
            }
            lastTransHits = 0;
            try
            {
                var outp = new List<CodeInstruction>();
                int hits = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    CodeInstruction ci = src[i];
                    if (ci.opcode == OpCodes.Call
                        && IsCall(ci, "RimWorld.ListerFilthInHomeArea", "Notify_HomeAreaChanged", "Verse.IntVec3"))
                    {
                        // 被替换指令若带分支标签或异常块边界，整单放弃，避免无主 label / 破坏异常区
                        if ((ci.labels != null && ci.labels.Count > 0) ||
                            (ci.blocks != null && ci.blocks.Count > 0))
                        { lastTransHits = 0; return instructions; }
                        hits++;
                        outp.Add(new CodeInstruction(OpCodes.Call, mNotifyInRebuild));
                        continue;
                    }
                    outp.Add(ci);
                }
                if (hits != AnchorRebuildCall)
                {
                    lastTransHits = 0;
                    return instructions;            // 命中数不符 ⇒ 原样放行
                }
                lastTransHits = hits;
                transReplacedTotal += hits;   // 细行：静态安装累计替换数（与末次值 lastTransHits 区分）
                return outp;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2511.转译失败/" + Gate.Desc(e)); } catch { }
                lastTransHits = 0;
                return instructions;
            }
        }

        // 替代点：家区外的格在 RebuildAll 上下文里必然是空操作 ⇒ 跳过
        private static void NotifyHomeAreaChangedInRebuild(ListerFilthInHomeArea lister, IntVec3 cell)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            try
            {
                if (lister == null) { runtimeUnknown++; if (meter) ModuleProbe.Miss(Slot); return; }
                Area home = HomeArea(lister);
                if (home == null || home[cell])
                {
                    // 家区内的格 ⇒ 原样走原版（增量 Add）；判不出家区归属 ⇒ 也原样走原版
                    if (home == null) runtimeUnknown++; else runtimeHome++;   // 细行：运行期分支拆分
                    if (meter) ModuleProbe.Miss(Slot);
                    lister.Notify_HomeAreaChanged(cell);
                    return;
                }
                skippedNonHome++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2511.重建跳过失败/" + Gate.Desc(e)); } catch { }
                try { if (lister != null) lister.Notify_HomeAreaChanged(cell); } catch (Exception ex) { Probe.ReportException(Slot, "G2511", ex); }
            }
        }

        private static Area HomeArea(ListerFilthInHomeArea lister)
        {
            if (lister == null || fListerMap == null) return null;
            object mapObj = fListerMap.GetValue(lister);
            Map map = mapObj as Map;
            if (map == null || fMapAreaManager == null) return null;
            object amObj = fMapAreaManager.GetValue(map);
            AreaManager am = amObj as AreaManager;
            if (am == null) return null;
            return am.Home;
        }

        private static bool IsCall(CodeInstruction ci, string declType, string name, string firstParam)
        {
            MethodInfo mi = ci.operand as MethodInfo;
            if (mi == null) return false;
            if (mi.Name != name) return false;
            if (mi.DeclaringType == null || mi.DeclaringType.FullName != declType) return false;
            ParameterInfo[] ps = mi.GetParameters();
            if (firstParam == null) return ps.Length == 0;
            if (ps.Length == 0) return false;
            return ps[0].ParameterType.FullName == firstParam;
        }

        // ── 锚点判据：边界推进解码 + token 身份校验 ───────────────────────────────

        // （解析不出方法或方法身份不符 ⇒ 不计数）⇒ 命中数不会因假阳性而虚高。
        private static List<MethodInfo> CallTargets(MethodBase host, out int denominator)
        {
            var list = new List<MethodInfo>();
            denominator = 0;
            if (host == null) return list;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return list;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x28 && ins.OpCode != 0x6F) continue;
                denominator++;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, null, null, out member, out error)) continue;
                MethodInfo mi = member as MethodInfo;
                if (mi != null) list.Add(mi);
            }
            return list;
        }

        private static int CountCalls(List<MethodInfo> calls, string declType, string name, string firstParam)
        {
            int n = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                MethodInfo mi = calls[i];
                if (mi == null) continue;
                if (mi.Name != name) continue;
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != declType) continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (firstParam == null) { if (ps.Length == 0) n++; continue; }
                if (ps.Length == 0) continue;
                if (ps[0].ParameterType.FullName == firstParam) n++;
            }
            return n;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2511", e); return null; }
        }

        // ── Validate：锚点断言（含负对照）─────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2511要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2511仅在宿主代际 1.7 上验证过";

            Resolve();
            if (mRebuildAll == null) return "G2511未解析到 RimWorld.ListerFilthInHomeArea::RebuildAll（方法可能改名或不存在）";
            if (fListerMap == null || fMapAreaManager == null)
                return "G2511未解析到 ListerFilthInHomeArea.map / Map.areaManager（家区判定依赖这两个字段）";

            byte[] il = IlBytes(mRebuildAll);
            if (il == null) return "G2511取不到 RebuildAll 的 IL";
            if (il.Length != AnchorRebuildIlBytes)
                return "G2511 RebuildAll 方法体长度=" + il.Length + "，要求" + AnchorRebuildIlBytes;

            List<MethodInfo> calls;
            int denom;
            calls = CallTargets(mRebuildAll, out denom);
            LastScanDenominator = denom;

            int anchor = CountCalls(calls, "RimWorld.ListerFilthInHomeArea", "Notify_HomeAreaChanged", "Verse.IntVec3");
            LastAnchorHits = anchor;
            if (anchor != AnchorRebuildCall)
                return "G2511 RebuildAll 里 Notify_HomeAreaChanged 的调用点数=" + anchor + "，要求" + AnchorRebuildCall;

            // 负对照 1：同类的兄弟方法 Notify_FilthSpawned 在 RebuildAll 里必须 0
            int negSibling = CountCalls(calls, "RimWorld.ListerFilthInHomeArea", "Notify_FilthSpawned", "RimWorld.Filth");
            LastNegSiblingHits = negSibling;
            if (negSibling != NegWindow)
                return "G2511 负对照（兄弟方法调用点）命中数=" + negSibling + "，要求" + NegWindow + "（判据空转自检）";

            // 负对照 2：编造的方法名必须解析不到（正向断言：真名必须解析得到）
            MethodInfo real = AccessTools.Method(typeof(ListerFilthInHomeArea), "RebuildAll", Type.EmptyTypes);
            if (real == null) return "G2511 正向断言失败：RebuildAll 解析不到";
            MethodInfo fabricated = null;
            try { fabricated = AccessTools.Method(typeof(ListerFilthInHomeArea), "RebuildAllG2511Fabricated", Type.EmptyTypes); }
            catch (Exception e) { Probe.ReportException(Slot, "G2511", e); fabricated = null; }
            LastFabricatedNameHits = fabricated == null ? 0 : 1;
            if (fabricated != null)
                return "G2511 负对照失败：编造的方法名竟然解析到了（判据空转自检）";

            LastNegAnchorHits = negSibling + LastFabricatedNameHits;
            LastVerifiedHits = anchor;
            LastNegVerifiedHits = LastNegAnchorHits;
            return null;
        }

        public static void Clear()
        {
            calls = skippedNonHome = faults = 0;
            runtimeHome = runtimeUnknown = transRuns = transReplacedTotal = 0;
            lastTransHits = 0;
            LastAnchorHits = LastNegAnchorHits = LastVerifiedHits = LastNegVerifiedHits = 0;
            LastNegSiblingHits = LastFabricatedNameHits = LastScanDenominator = 0;
        }

        public static string Report()
        {
            return "G2511 调用=" + calls + "｜重建跳过非家区格=" + skippedNonHome + "｜故障=" + faults + "｜转译命中=" + lastTransHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Diagnostics()
        {
            return "G2511 调用=" + calls + "｜重建跳过非家区格=" + skippedNonHome + "｜故障=" + faults
                   + "｜转译命中=" + lastTransHits
                   + "｜锚点命中=" + LastAnchorHits
                   + "｜负对照(兄弟方法)=" + LastNegSiblingHits + "｜负对照(编造名)=" + LastFabricatedNameHits
                   + "｜扫描分母=" + LastScanDenominator
                   + "｜细行[静态安装:转译运行=" + transRuns + " 累计替换=" + transReplacedTotal + " 末次替换=" + lastTransHits + "]｜细行[运行期:家区内原版=" + runtimeHome + " 判不出原版=" + runtimeUnknown + " 跳过非家区=" + skippedNonHome + "]";
        }
    }
}
