using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G08 · 思考树属性链的三级回退记忆（R1 批 B01 · 子维度 D2.1）
    //
    // 消除的成本：
    
    //                 pawn.mutant?.GetThinkTrees()（每次 new 一个 ThinkTrees 结构体填 main/constant
    //                 两字段）、ageTracker.CurLifeStage?.thinkTreeOverride、
    //                 RaceProps.thinkTreeMain 的三级空条件回退，无任何记忆化；
    //                 变种类单位（异常实体/尸变体等成群刷新场景）每轮思考重复构造短命小对象
    //
    // 补丁目标：Verse.AI.Pawn_Thinker::get_MainThinkTree() 与 get_ConstantThinkTree()（各返回 ThinkTreeDef）。
    //   两个读法的参数表与返回类型都相同，但**语义不同**（主树 vs 常驻树），所以不能用同一个补丁体
    //   —— 注解发现会把同一个 Prefix 挂到两个方法上，无法区分是谁在调用。本模块因此改用显式
    //   Install(Harmony)，挂两对彼此独立的补丁体，一张表对一张，杜绝串味。
    
    //   call RimWorld.Pawn_MutantTracker::GetThinkTrees x1（= 被点名的短命结构体构造）、
    //   call Verse.Pawn_AgeTracker::get_CurLifeStage x1、call Verse.Pawn::get_RaceProps x1；
    
    //   LifeStageDef::thinkTreeMainOverride / thinkTreeConstantOverride、RaceProperties 同名字段。
    //   两者均无随机数调用、无静态写。
    //
    // 机制：按「该 getter 的全部输入」逐项校验的记忆。输入 = (变异体定义, 当前生命阶段, 种族属性)。
    //   三项逐项与记忆比对，全部相同 ⇒ 直接给记忆里的答案；任一不同（或读不到）⇒ 放行原版并在
    //   后缀刷新记忆。
    //
    // 行为等价论证：记忆键**就是**原方法读的那三个值本身（变异体定义、生命阶段、种族属性），
    
    //   同键 ⇒ 同一分支、同一输出对象；变种/生命阶段/种族三者任一变化 ⇒ 键变 ⇒ 重算。
    //   ⇒ 本模块在语义上是恒等改写，差异只在省掉 GetThinkTrees() 每次新建的那个短命结构体。
    // =====================================================================
    [LeanModule("G08", "思考树属性链三级回退记忆", 2, HostGen.V17)]
    public static class G08
    {
        public static ModuleState State;
        public const string ContractId = "G08.A2.think-tree-property-memo.v1";
        public const string ContractDescription =
            "改什么：小人身上的\"主思考树\"与\"常驻思考树\"是每次读都现算的属性——先问变异体、\n"
            + "再问当前生命阶段、最后落到种族默认值，三级回退，每次读都重走一遍；变种单位每次读\n"
            + "还会现造一个临时结构体把两个树塞进去。本模块把结果按（变异体定义，生命阶段，种族属性）\n"
            + "记住，三项都和上次一样就直接给记住的答案，任一项变了就重算并刷新记忆。\n"
            + "对应问题：\"两属性每次 get 都重算 mutant→生命阶段→种族三级空条件回退，\n"
            + "无任何记忆化…变种类单位每轮思考重复构造短命小对象\"。\n"
            + "好处：省掉每次读属性时的三级回退判断与变种分支的临时结构体构造（异常实体、尸变体等\n"
            + "成群刷新的场景收益明显）。普通人类因为变异体为空、原本就是几个空检查，收益接近零。\n"
            + "省下多少取决于变种单位数量与思考频率，本机没有实测数字。\n"
            + "代价：无。三项输入任一变化都立刻重算，读不到输入时一律放行原版。\n"
            + "安全网：记忆键就是原方法读的三个值本身，同键必同分支同输出；主树与常驻树各用一张表、\n"
            + "两对补丁体互不通用；记忆表容量封顶，超出即整表清空重算；被销毁的小人按周期剔除。";

        private const int CapEntries = 20000;
        private const int PruneEvery = 256;

        private struct Key
        {
            public MutantDef MDef;
            public LifeStageDef Stage;
            public RaceProperties Props;
            public bool Same(Key o) { return MDef == o.MDef && Stage == o.Stage && Props == o.Props; }
            public override int GetHashCode()
            {
                return (MDef == null ? 0 : MDef.GetHashCode())
                     ^ (Stage == null ? 0 : Stage.GetHashCode())
                     ^ (Props == null ? 0 : Props.GetHashCode());
            }
        }

        private struct Rec { public Key K; public ThinkTreeDef Tree; }

        private static readonly Dictionary<Pawn, Rec> MainTable = new Dictionary<Pawn, Rec>(RefEq.Instance);
        private static readonly Dictionary<Pawn, Rec> ConstTable = new Dictionary<Pawn, Rec>(RefEq.Instance);
        [ThreadStatic] private static Key pendingKey;
        [ThreadStatic] private static bool pendingValid;
        private static long calls, hits, misses, faults;
        // 探针槽位：Slot = 模块清单行号（67）；记录位置见本模块的补丁决策方法（Entered=门控前入口 / Fallback=门控未启用而放行原方法 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 64;

        private sealed class RefEq : IEqualityComparer<Pawn>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(Pawn a, Pawn b) { return ReferenceEquals(a, b); }
            public int GetHashCode(Pawn p) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p); }
        }

        public static void Bind(ModuleState state) { State = state; }

        private static MethodBase MainGetter() { return AccessTools.PropertyGetter(typeof(Pawn_Thinker), "MainThinkTree"); }
        private static MethodBase ConstGetter() { return AccessTools.PropertyGetter(typeof(Pawn_Thinker), "ConstantThinkTree"); }

        public static MethodBase[] Targets()
        {
            MethodBase a = MainGetter(), b = ConstGetter();
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            harmony.Patch(MainGetter(),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G08), nameof(PrefixMain))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G08), nameof(PostfixMain))));
            harmony.Patch(ConstGetter(),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G08), nameof(PrefixConst))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G08), nameof(PostfixConst))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G08要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G08仅在宿主代际 1.7 上验证过";
            MethodBase a = MainGetter(), b = ConstGetter();
            if (a == null || b == null) return "G08原Pawn_Thinker思考树属性读取器签名缺失";
            MethodInfo gt = AccessTools.Method(typeof(Pawn_MutantTracker), "GetThinkTrees");
            int na = MethodAnchor(a, gt), nb = MethodAnchor(b, gt);
            if (na != 1 || nb != 1)
                return "G08原思考树读取器的GetThinkTrees锚点数=" + na + "/" + nb + "，要求1/1";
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

        // 读出该 getter 的全部输入。任一读不到 ⇒ pendingValid=false ⇒ 一律放行原版。
        private static bool ReadKey(Pawn p, out Key k)
        {
            k = default(Key);
            if (p == null) return false;
            MutantDef mdef = p.mutant == null ? null : p.mutant.Def;
            LifeStageDef stage = p.ageTracker == null ? null : p.ageTracker.CurLifeStage;
            RaceProperties props = p.RaceProps;
            if (p.ageTracker != null && stage == null) return false;   // 阶段读不出来 ⇒ 不猜
            k = new Key { MDef = mdef, Stage = stage, Props = props };
            return true;
        }

        private static bool PrefixCommon(Pawn pawn, Dictionary<Pawn, Rec> table, ref ThinkTreeDef __result)
        {
            pendingValid = false;
            pendingKey = default(Key);
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (!ReadKey(pawn, out pendingKey)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                pendingValid = true;
                Rec r;
                if (table.TryGetValue(pawn, out r) && r.K.Same(pendingKey)) { hits++; __result = r.Tree; if (meter) ModuleProbe.Hit(Slot); return false; }
                misses++;
                { if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception e) { faults++; pendingValid = false; Gate.Block(State, "G08.属性记忆门/" + Gate.Desc(e)); return true; }
        }

        private static void PostfixCommon(Pawn pawn, Dictionary<Pawn, Rec> table, ThinkTreeDef __result, bool __runOriginal)
        {
            if (!__runOriginal || !pendingValid || !Gate.CanUse(State)) { pendingValid = false; return; }
            try
            {
                if (pawn == null) return;
                if (table.Count >= CapEntries) table.Clear();
                table[pawn] = new Rec { K = pendingKey, Tree = __result };
                if ((misses & (PruneEvery - 1)) == 0) Prune();
            }
            catch (Exception e) { faults++; Gate.Block(State, "G08.落账/" + Gate.Desc(e)); }
            finally { pendingValid = false; }
        }

        private static bool PrefixMain(Pawn ___pawn, ref ThinkTreeDef __result) { return PrefixCommon(___pawn, MainTable, ref __result); }
        private static void PostfixMain(Pawn ___pawn, ThinkTreeDef __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) { pendingValid = false; return; }
            PostfixCommon(___pawn, MainTable, __result, __runOriginal);
        }
        private static bool PrefixConst(Pawn ___pawn, ref ThinkTreeDef __result) { return PrefixCommon(___pawn, ConstTable, ref __result); }
        private static void PostfixConst(Pawn ___pawn, ThinkTreeDef __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) { pendingValid = false; return; }
            PostfixCommon(___pawn, ConstTable, __result, __runOriginal);
        }

        private static void Prune()
        {
            List<Pawn> dead = null;
            foreach (Pawn p in MainTable.Keys)
            {
                bool gone = p == null || p.Destroyed;
                if (gone) { if (dead == null) dead = new List<Pawn>(); dead.Add(p); }
            }
            if (dead != null) for (int i = 0; i < dead.Count; i++) { MainTable.Remove(dead[i]); ConstTable.Remove(dead[i]); }
        }

        public static void Clear() { MainTable.Clear(); ConstTable.Clear(); }

        public static string Report()
        {
            return "G08 读属性=" + calls + "｜记忆命中=" + hits + "｜重算=" + misses + "｜主树表=" + MainTable.Count + "｜常驻树表=" + ConstTable.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G08 读属性=" + calls + "｜记忆命中=" + hits + "｜重算=" + misses +
                "｜主树表=" + MainTable.Count + "｜常驻树表=" + ConstTable.Count + "｜故障=" + faults;
        }
    }
}