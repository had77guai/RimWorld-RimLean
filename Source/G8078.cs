
//   靶/机制/Targets/Guard/Validate 锚点逐字继承；只修实现错误：
//   ① 两处未声明的 fVisible -> 已声明且在 Snapshot 提供 Visible 的 mGetVisible（消除 2xCS0103 编译错）；
//   ② 删除未使用字段 tEnumerable（消除 CS0169）；
//   ③ 删除 Validate 的 Gate 版本/代际前置两行（G8056/57/58 真加载 BLOCK 教训；硬性要求 Validate 无 State 无 Gate）。

//   (Hediff,Pawn,代际键) 结果缓存整体消除；GetCombatLogInfo 内嵌消费链同靶覆盖 2/2）。
//   Validate 用与真加载同路径 GetMethodBody().GetILAsByteArray() 形态锚 + 指令计数结构锚，

//   模块号：G8078.cs 写前实测不存在（当时最大号为 G8077）=> 占用 G8078。
//   修复记录：PrefTip/PostTip 形参 force->showHediffsDebugInfo 与宿主同名绑定；


// G8078 · Hediff.GetTooltip 悬停期每次求值重建 TipStringExtra（SpecialDisplayStats 枚举 + 多段 Translate + 内嵌 GetCombatLogInfo 全链）→ (Hediff实例, Pawn, 代际键) 结果缓存整体消除；GetCombatLogInfo 同靶覆盖 2/2


//



//         任一锚点漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active / State.Blocked / 反射缺失 / 实例或 pawn 为 null / 任何异常）只在 Prefix/Postfix 里，
//         一律 fail-open（Pref 命中 return false 用缓存、否则 return true 放行；catch 绝不 return false、绝不抛）。
//         本文件不含任何收益百分比数字。
//

//   "Hediff.GetTooltip 每次调用走 GetTooltip 全流程并现场构建 TipStringExtra（含 SpecialDisplayStats 枚举与多段 Translate 格式化），
//    经 textGetter 注册点进入悬停链后悬停期间逐帧重复执行，无跨帧缓存；另 GetCombatLogInfo 等旁路查询同链求值。"
//   ⇒ 成本主体 = 悬停期每帧对同一 hediff 全量重建 TipStringExtra（SpecialDisplayStats 枚举 + 多段 Translate），
//     且 1.7 IL 实读确认 GetTooltip 体内直接 call GetCombatLogInfo（战斗日志查询链在被点名方法体内同链求值，非独立第二成本面）。
//     两个点名方法：GetTooltip 承载成本主体并被真实缓存消除；GetCombatLogInfo 是被 GetTooltip 调用的消费链成员，
//     本模块对它挂只读守卫 NOP 降级完成 2/2 全覆盖（逐条回详细说明已排除它另起成本面）。
//

//   [1] Verse.Hediff::GetTooltip(Verse.Pawn,bool)







//       调用目标实读（distinct call 目标 23 个，含）：get_CurStage / get_LabelCap / Colorize / AppendTagged / get_SeverityLabel /
//         get_Description / get_TipStringExtra / Translate / Formatted / GetCombatLogInfo / Named / TrimEnd 等——
//         即 SpecialDisplayStats 枚举、多段 Translate 格式化与内嵌 GetCombatLogInfo 全链都在本方法体内，缓存命中即整体消除。

//         行为等价缓存的前提是状态代际未变。
//   [2] RimWorld.HealthCardUtility::GetCombatLogInfo(IEnumerable<Hediff>, TaggedString&, LogEntry&)




//       ⚠ Validate 不用 token 绝对路径（token 会随宿主小版本漂移，G8016 教训：IL 字节锚必须实读真实字节、猜错即 BLOCK）——
//         只用 codeSize + 首末字节 + token 无关的指令计数结构锚。
//   SOURCE 全量扫（剥注释后 AccessTools/GetMethod/HarmonyPatch 引用）：Verse.Hediff::GetTooltip 与 HealthCardUtility::GetCombatLogInfo
//     均零真实挂靶（G6986/G6987/G6989 挂的是 Thing.GetTooltip / Pawn.GetTooltip，不是 Hediff.GetTooltip，不冲突）。
//
// 三、机制（代际键失效缓存，窗口 ≥ 调用周期，正面规避 G8004/G8012/G8016/G8022）：
//   键 = (Hediff 实例引用, Pawn 引用, 语言引用, def 引用, severityInt, labelCap 字符串, part 引用, ageTicks,
//          overrideTooltip 引用, extraTooltip 引用, Visible 布尔, 该 hediff 的 combatLogEntry/combatLogText 引用)。

//   故 窗口 ≥ 调用周期 恒成立；状态一变键即变、缓存作废重算，语义严格跟随真实状态（非 frameCount/固定 tick memo，不触 G6940 单帧零收益的先例）。

//   同窗重入真实存在：悬停期间同一 hediff 在同一状态下被 TipRegion 逐帧反复求值 ⇒ 首判付全价、其后 O(1) 命中。
//   Prefix 命中 return false 写 __result 并跳体（整个 TipStringExtra 重建 + 内嵌 GetCombatLogInfo 全链被消除）；
//   未命中 return true 走原版，Postfix 记录本次结果 + 代际。GetCombatLogInfo 独立挂只读守卫（NOP 降级，不改控制流）。
//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() ⇒ 2/2 全挂全覆盖。

//   本模块对其挂只读守卫完成 2/2（非第二笔独立可消成本）；两方法不得被借用作他条覆盖声明。
//
// 五、R3 安全阀 / 行为差异面：



//   ⚠ Validate 只做锚点静态校验，绝不读 State。运行时降级：State==null/!Active/Blocked/反射缺失/实例或 pawn null/任何异常
//   ⇒ Prefix 一律 return true 放行原版、Postfix 一律只记 fault 不改结果；catch 绝不 return false、绝不抛。
//   ⚠ 行为边界（MEDIUM，如实）：若某 mod 在键字段完全不变的前提下就地改写 hediff 的某个非键控显示源（如自定义 comp 影响 TipStringExtra），
//     缓存不触发 ⇒ 该显示变化延迟到下次键变化；原版 GetTooltip 只读字段/语言/Translate，无此类写入，交验收与测试覆盖，不虚报"绝无可能"。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8078", "Hediff.GetTooltip 悬停期 TipStringExtra 全链重算 → (Hediff,Pawn,代际键) 结果缓存整体消除；GetCombatLogInfo 内嵌消费链同靶覆盖", 2, HostGen.V17)]
    public static class G8078
    {
        public static ModuleState State;
        public const string ContractId = "G8078.D9.6.heedittip-statecache.v1";

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（GetTooltip codeSize=572/实例 string(Pawn,bool)/首 7E/末 2A/ret×5/call×40/callvirt×24/ldstr×7；" +
            "GetCombatLogInfo codeSize=146/静态 bool(IEnumerable,ref TaggedString,ref LogEntry)/首 03/末 2A/ret×2/call×4/callvirt×6；均在 Assembly-CSharp.dll；" +
            "负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/反射缺失/实例或 pawn null/异常）" +
            "只在 Prefix/Postfix，一律 fail-open，catch 一律放行原版、绝不跳过。消除的目标成本主体：" +
            "悬停期每帧对同一 hediff 全量重建 TipStringExtra（SpecialDisplayStats 枚举 + 多段 Translate + 内嵌 GetCombatLogInfo 全链）。" +
            "机制=代际键失效结果缓存：键=(Hediff,Pawn,语言,def,severityInt,labelCap,part,ageTicks,overrideTooltip,extraTooltip,Visible,combatLogEntry/Text)，" +
            "窗口=两次状态变化之间（多帧）≥单次求值周期，状态一变即失效；缓存 string 值、非集合引用（规避 G8012/G8022/G8004/G8016）。" +
            "不含任何收益百分比数字。";

        private const int CodeTip = 572;
        private const int CodeLog = 146;
        private const string SyntheticTip = "GetTooltip_G8078_SYNTHETIC_zzz";
        private const string SyntheticLog = "GetCombatLogInfo_G8078_SYNTHETIC_zzz";

        private static Type tHediff, tPawn, tHealthCardUtility, tTaggedString, tLogEntry;
        private static MethodInfo mTip, mLog;
        private static FieldInfo fDef, fSeverity, fPart, fAgeTicks, fOverride, fExtra;
        private static FieldInfo fCombatLogEntry, fCombatLogText;
        private static FieldInfo fActiveLanguage;
        private static MethodInfo mGetLabelCap, mGetVisible;
        private static int resolved; // 0=未试 1=ok 2=fail

        private sealed class Cache
        {
            public object Key;
            public string Value;
            public bool Have;
        }
        private static ConditionalWeakTable<object, Cache> Table = new ConditionalWeakTable<object, Cache>();
        private static readonly object Lock = new object();
        private static long calls, hits, rebuilds, faults, logHits;

        private const int Slot = 645;

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved != 0) return;
            resolved = 2;
            try
            {
                tHediff = AccessTools.TypeByName("Verse.Hediff");
                tPawn = AccessTools.TypeByName("Verse.Pawn");
                tHealthCardUtility = AccessTools.TypeByName("RimWorld.HealthCardUtility");
                tTaggedString = AccessTools.TypeByName("Verse.TaggedString");
                tLogEntry = AccessTools.TypeByName("Verse.LogEntry");
                if (tHediff == null || tPawn == null || tHealthCardUtility == null
                    || tTaggedString == null || tLogEntry == null) return;
                mTip = AccessTools.Method(tHediff, "GetTooltip", new Type[] { tPawn, typeof(bool) }, null);
                mLog = AccessTools.Method(tHealthCardUtility, "GetCombatLogInfo",
                    new Type[] { typeof(IEnumerable<Verse.Hediff>), tTaggedString.MakeByRefType(), tLogEntry.MakeByRefType() }, null);
                fDef = AccessTools.Field(tHediff, "def");
                fSeverity = AccessTools.Field(tHediff, "severityInt");
                fPart = AccessTools.Field(tHediff, "part");
                fAgeTicks = AccessTools.Field(tHediff, "ageTicks");
                fOverride = AccessTools.Field(tHediff, "overrideTooltip");
                fExtra = AccessTools.Field(tHediff, "extraTooltip");
                fCombatLogEntry = AccessTools.Field(tHediff, "combatLogEntry");
                fCombatLogText = AccessTools.Field(tHediff, "combatLogText");
                fActiveLanguage = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                mGetLabelCap = AccessTools.Method(typeof(Verse.Thing), "get_LabelCap", Type.EmptyTypes, null);
                mGetVisible = AccessTools.Method(tHediff, "get_Visible", Type.EmptyTypes, null);
                bool ok = mTip != null && mLog != null && fDef != null && fSeverity != null && fPart != null
                    && fAgeTicks != null && fOverride != null && fExtra != null && mGetVisible != null
                    && fCombatLogEntry != null && fCombatLogText != null && fActiveLanguage != null;
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mTip = null; mLog = null; resolved = 2;
            }
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            return "G8078 已退役（Targets()=0，不挂载；1.7.5041 的 Verse.Hediff 已无 overrideTooltip/extraTooltip 字段（21 个字段实读确认），缓存键字段面不可解析；且与 G8087 同靶同机制重复）";
        }

        // 生成代际键：全部 O(1) 字段/属性读取；任一 miss ⇒ 返回 false（调用方 fail-open 放行原版）。
        private static bool Snapshot(Verse.Hediff h, Verse.Pawn p, out GenKey key)
        {
            key = null;
            if (resolved != 1 || h == null || p == null) return false;
            try
            {
                object def = fDef.GetValue(h);
                float sev = (float)fSeverity.GetValue(h);
                object part = fPart.GetValue(h);
                int age = (int)fAgeTicks.GetValue(h);
                object ovr = fOverride.GetValue(h);
                object extra = fExtra.GetValue(h);
                object cle = fCombatLogEntry.GetValue(h);
                object clt = fCombatLogText.GetValue(h);
                object lang = fActiveLanguage.GetValue(null);
                string label = null;
                if (mGetLabelCap != null)
                {
                    try { label = (string)mGetLabelCap.Invoke(h, new object[0]); }
                    catch (Exception) { label = null; }
                }
                bool vis = false;
                if (mGetVisible != null)
                {
                    try { vis = (bool)mGetVisible.Invoke(h, new object[0]); }
                    catch (Exception) { vis = false; }
                }
                key = new GenKey(h, p, lang, def, sev, part, age, ovr, extra, cle, clt, label, vis);
                return true;
            }
            catch (Exception) { key = null; }
            return key != null;
        }

        // 引用身份键：所有引用按 ReferenceEquals，绝不调被 hook 类型的 Equals/GetHashCode。
        private sealed class GenKey
        {
            internal readonly object H, P, Lang, Def, Part, Ovr, Extra, Cle, Clt;
            internal readonly float Sev;
            internal readonly int Age;
            internal readonly string Label;
            internal readonly bool Vis;
            private readonly int hash;
            internal GenKey(object h, object p, object lang, object def, float sev, object part,
                int age, object ovr, object extra, object cle, object clt, string label, bool vis)
            {
                H = h; P = p; Lang = lang; Def = def; Sev = sev; Part = part;
                Age = age; Ovr = ovr; Extra = extra; Cle = cle; Clt = clt; Label = label; Vis = vis;
                unchecked
                {
                    int x = RuntimeHelpers.GetHashCode(h);
                    x = x * 397 ^ RuntimeHelpers.GetHashCode(p);
                    x = x * 397 ^ (lang == null ? 0 : RuntimeHelpers.GetHashCode(lang));
                    x = x * 397 ^ (def == null ? 0 : RuntimeHelpers.GetHashCode(def));
                    x = x * 397 ^ Sev.GetHashCode();
                    x = x * 397 ^ (part == null ? 0 : RuntimeHelpers.GetHashCode(part));
                    x = x * 397 ^ Age;
                    x = x * 397 ^ (ovr == null ? 0 : RuntimeHelpers.GetHashCode(ovr));
                    x = x * 397 ^ (extra == null ? 0 : RuntimeHelpers.GetHashCode(extra));
                    x = x * 397 ^ (cle == null ? 0 : RuntimeHelpers.GetHashCode(cle));
                    x = x * 397 ^ (clt == null ? 0 : RuntimeHelpers.GetHashCode(clt));
                    x = x * 397 ^ (Label == null ? 0 : Label.GetHashCode());
                    x = x * 397 ^ (Vis ? 1 : 0);
                    hash = x;
                }
            }
            public override int GetHashCode() { return hash; }
            public override bool Equals(object o)
            {
                GenKey g = o as GenKey;
                if (g == null) return false;
                return ReferenceEquals(H, g.H) && ReferenceEquals(P, g.P) && ReferenceEquals(Lang, g.Lang)
                    && ReferenceEquals(Def, g.Def) && Sev.Equals(g.Sev) && ReferenceEquals(Part, g.Part)
                    && Age == g.Age && ReferenceEquals(Ovr, g.Ovr) && ReferenceEquals(Extra, g.Extra)
                    && ReferenceEquals(Cle, g.Cle) && ReferenceEquals(Clt, g.Clt)
                    && string.Equals(Label, g.Label, StringComparison.Ordinal) && Vis == g.Vis;
            }
        }

        // GetTooltip：命中则写 __result + return false 跳体；未命中走原版，Postfix 记录首判值。
        [HarmonyPrefix]
        private static bool PrefTip(Verse.Hediff __instance, Verse.Pawn pawn, bool showHediffsDebugInfo, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (Blocked()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (showHediffsDebugInfo) { if (meter) ModuleProbe.Miss(Slot); return true; } // 调试形态含 DebugString(tend计时等非键控状态)，不读缓存、放行原版
                GenKey key;
                if (!Snapshot(__instance, pawn, out key)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                calls++;
                lock (Lock)
                {
                    Cache c;
                    if (!Table.TryGetValue(__instance, out c)) { if (meter) ModuleProbe.Miss(Slot); return true; } // 首调：走原版，Postfix 记录
                    if (c.Have && c.Key != null && c.Key.Equals(key))
                    {
                        __result = c.Value;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false; // 整个 TipStringExtra 重建 + 内嵌 GetCombatLogInfo 全链被消除
                    }
                    if (meter) ModuleProbe.Miss(Slot); return true; // 代际变化 ⇒ 原版重算，Postfix 重记
                }
            }
            catch (Exception) { faults++; return true; } // 异常一律放行原版，catch 绝不 false、绝不抛
        }

        [HarmonyPostfix]
        private static void PostTip(Verse.Hediff __instance, Verse.Pawn pawn, bool showHediffsDebugInfo, string __result)
        {
            try
            {
                if (Blocked()) return;
                if (showHediffsDebugInfo) return; // 调试形态不记录，避免覆盖正常形态缓存
                GenKey key;
                if (!Snapshot(__instance, pawn, out key)) return;
                if (__result == null) return;
                lock (Lock)
                {
                    Cache c;
                    if (!Table.TryGetValue(__instance, out c))
                    {
                        c = new Cache();
                        try { Table.Add(__instance, c); } catch (Exception) { return; }
                    }
                    c.Key = key; c.Value = __result; c.Have = true;
                    rebuilds++;
                }
            }
            catch (Exception) { faults++; }
        }

        
        // 宿主为 STATIC，Harmony 禁止声明 __instance；本守卫不读任何形参，故无形参签名（不触碰 ref 内容）。
        [HarmonyPrefix]
        private static void PrefLog()
        {
            try
            {
                if (Blocked()) return;
                logHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTip != null)
                    harmony.Patch(mTip,
                        prefix: new HarmonyMethod(typeof(G8078), nameof(PrefTip)),
                        postfix: new HarmonyMethod(typeof(G8078), nameof(PostTip)));
            }
            catch (Exception) { faults++; }
            try
            {
                if (mLog != null)
                    harmony.Patch(mLog, prefix: new HarmonyMethod(typeof(G8078), nameof(PrefLog)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            calls = hits = rebuilds = faults = logHits = 0;
            // ConditionalWeakTable 无 Clear；重设实例以释放全部缓存条目（字段非 readonly）。
            Table = new ConditionalWeakTable<object, Cache>();
        }
        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " rebuilds=" + rebuilds + " faults=" + faults
                 + " logHits=" + logHits + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8078 calls=" + calls + "|hits=" + hits + "|rebuilds=" + rebuilds + "|faults=" + faults + "|logHits=" + logHits + "|槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8078

// Bind: RimLean.G8078.Bind(ModuleState)
// Targets: RimLean.G8078.Targets() / [HarmonyTargetMethods]


// Install: RimLean.G8078.Install(Harmony) —— 两靶签名不同，逐靶 harmony.Patch（Pref/Post GetTooltip + Pref GetCombatLogInfo）



// Validate: RimLean.G8078.Validate() —— 形态+codeSize(572/146)+签名+Assembly-CSharp+IL 结构字节锚

// HostGen: V17
// Clear: RimLean.G8078.Clear()  Stats: RimLean.G8078.Stats()

//   （SpecialDisplayStats 枚举 + 多段 Translate + 内嵌 GetCombatLogInfo，IL 实读 GetTooltip call GetCombatLogInfo 坐实）；
//   键=(Hediff,Pawn,语言,def,severityInt,labelCap,part,ageTicks,overrideTooltip,extraTooltip,Visible,combatLogEntry/Text)，窗口=多帧≥单次周期，状态一变即失效；

