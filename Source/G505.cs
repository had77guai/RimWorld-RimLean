using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**Pawn 的六个代词/物主代词工具函数（Possessive / PossessiveCap / ProObj /
    //   ProObjCap / ProSubj / ProSubjCap）每次调用都走两次 Translator::Translate 字典查找加两次
    //   TaggedString 隐式转换，而结果只是「按性别取一个固定 key 的译文」——会话级静态值却每次重付。**
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    //     Possessive   → "Proher"   / "Prohis"
    //     PossessiveCap→ "ProherCap"/ "ProhisCap"
    //     ProObj       → "ProherObj"/"ProhimObj"
    //     ProObjCap    → "ProherObjCap"/"ProhimObjCap"
    //     ProSubj      → "Proshe"   / "Prohe"
    //     ProSubjCap   → "ProsheCap"/ "ProheCap"
    //   返回类型经反射逐个确认**均为 System.String**（静态扩展方法，各恰好 1 个重载）。
    //   ⇒ 返回值只由「哪一个方法 × pawn.gender」决定 ⇒ 最多 6×3 = 18 种可能取值，
    //     是**性别 × 方法**的纯函数，没有别的输入。
    //   原文说明：「代词翻译结果为会话级静态值却每次付两次字典查找+隐转扫描」—— 与 IL 实读一致。
    //
    // ── ⚠⚠ 切语言失效（本模块最关键的一条，与 G502/G503/G504 完全不同）──
    //   这六个方法的唯一真依赖是 **Translator::Translate**，而 Translate 的结果**依赖当前激活语言**。
    //   若照 G502 那样纯记忆化，玩家切一次语言就会拿到上一个语言的代词 ⇒ 玩家可见的文本错误。
    //   正解：**记忆键里不含语言，但每次入口先比对 Verse.LanguageDatabase.activeLanguage 的引用**，
    //   发现语言对象变了就**整表清空**。
    //   代价：每次 1 次静态字段读（FieldInfo 缓存、只读不写、无副作用、不触发类型初始化器）。
    
    //   ⚠ 取不到该字段 ⇒ Validate 失败 ⇒ 本模块不装（宁可不做，也不能返回过期译文）。
    //
    
    //   ① Verse.GenText::Possessive(Pawn)     ② PossessiveCap(Pawn)
    //   ③ Verse.GenText::ProObj(Pawn)         ④ ProObjCap(Pawn)
    //   ⑤ Verse.GenText::ProSubj(Pawn)        ⑥ ProSubjCap(Pawn)
    //   六个**全部**由本模块直挂（Targets() 恰好返回 6 个方法）⇒ 6/6 逐条覆盖，无缺口。
    //
    // ── 机制 ─────────────────────────────────────────────────────────────────
    //   以「方法序号 × gender」为键记忆化返回值，命中即跳体；语言变化时整表清空。
    //   ⚠ pawn 为 null ⇒ 原样放行（不猜原版抛异常语义）。
    //   ⚠ 只缓存非空结果。
    //
    // 安全阀：见 ContractDescription。
    // 生效性闸：无任何时间窗口 / 节奏门 / 计数门，**未套用其他模块的数值**。
    [LeanModule("G505", "Pawn 代词族按性别记忆化（含切语言失效）", 2, HostGen.V17)]
    public static class G505
    {
        public static ModuleState State;
        public const string ContractId = "G505.D13.5.pronoun-memo.v1";

        
        private static readonly string[] MethodOrder = {
            "Possessive", "PossessiveCap", "ProObj", "ProObjCap", "ProSubj", "ProSubjCap"
        };

        public const string ContractDescription =
            "本模块消除 Pawn 代词工具函数重复翻译的成本\n" +
            "Pawn.Possessive/ProObj/ProSubj 六个代词工具函数每次调用都走完整 Translate+TaggedString 转换，无缓存。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  六个方法形态完全同构，各 codeSize=41 / 12 条\n" +
            "    Translator::Translate x2 + TaggedString::op_Implicit x2 + 一对性别字面量 ldstr\n" +
            "    Possessive→Proher/Prohis  PossessiveCap→ProherCap/ProhisCap\n" +
            "    ProObj→ProherObj/ProhimObj  ProObjCap→ProherObjCap/ProhimObjCap\n" +
            "    ProSubj→Proshe/Prohe  ProSubjCap→ProsheCap/ProheCap\n" +
            "  返回类型经反射逐个确认**均为 System.String**（静态扩展方法，各恰好 1 个重载）。\n" +
            "  ⇒ 返回值只由「哪一个方法 × pawn.gender」决定 ⇒ 最多 6×3=18 种取值，是纯函数。\n" +
            "  原话：「代词翻译结果为会话级静态值却每次付两次字典查找+隐转扫描」。\n" +
            "改什么：以「方法序号×gender」为键记忆化，命中即跳体。\n" +
            "★★ 切语言失效处理（本模块与 G502/G503/G504 最大的不同）\n" +
            "  这六个方法唯一真依赖是 Translator::Translate，其结果**依赖当前激活语言**。\n" +
            "  故每次入口先比对 Verse.LanguageDatabase.activeLanguage（static 字段 LoadedLanguage）的引用，\n" +
            "  语言对象一变即**整表清空** —— 否则玩家切一次语言就会拿到上一个语言的代词（玩家可见错误）。\n" +
            "  取不到该字段 ⇒ Validate 失败 ⇒ 本模块不装（宁可不做，也不能返回过期译文）。\n" +
            "覆盖情况（6 条，6/6 覆盖）：六个方法全部直挂，Targets 恰好返回 6 个方法。\n" +
            "安全阀\n" +
            "  1. 锚点①：GenText 上 MethodOrder 六个名字各必须**恰好 1 个**重载，且都恰收 1 个 Pawn、\n" +
            "     返回 System.String、static（按参数类型逐位解析，绝不按名字取重载）；\n" +
            "  2. 锚点②：每个方法体内 Translator::Translate 恰 2（少一条说明「两次查找」的成本形态变了）；\n" +
            "  3. 锚点③：每个方法体内恰有 2 条 ldstr 且互不相同（性别两个字面量还在）——\n" +
            "     ⚠ 若两个 ldstr 字面量相同，本模块的性别键就失去区分度 ⇒ 必须拒绝安装；\n" +
            "  4. 锚点④（★ 语言身份）：Verse.LanguageDatabase 必须有一个名为 activeLanguage 的静态字段，\n" +
            "     且其类型必须是 Verse.LoadedLanguage —— 取不到 ⇒ 返回失败字符串 ⇒ 本模块不装；\n" +
            "  5. 锚点⑤（负对照）：Pawn 必须有可读的 gender 成员（Gender 枚举），否则性别键不成立；\n" +
            "  6. Targets.Length 必须恰为 6；pawn 为 null ⇒ 原样放行；只缓存非空结果；\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        // ★ RimLean 探针：Slot=模块清单行号(113)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 112;
        private static readonly Dictionary<int, string> memo = new Dictionary<int, string>();
        private static readonly FieldInfo activeLangField =
            AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
        private static object langSnapshot;
        private static int hits, misses, faults, flushes, skipped;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            for (int i = 0; i < MethodOrder.Length; i++)
            {
                // 按参数类型逐位解析：恰好收 1 个 Pawn
                MethodInfo t = AccessTools.Method(typeof(GenText), MethodOrder[i], new Type[] { typeof(Pawn) });
                if (t == null) return new MethodBase[0];               // 任一缺失 ⇒ 整个模块不装
                list.Add(t);
            }
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 切语言失效 ───────────────────────────────────────────────────────
        private static object ActiveLang()
        {
            try { return activeLangField == null ? null : activeLangField.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G505", e); return null; }
        }

        private static void SyncLanguage()
        {
            object cur = ActiveLang();
            if (langSnapshot == null) { langSnapshot = cur; return; }
            if (!ReferenceEquals(langSnapshot, cur))
            {
                memo.Clear();                                          // ★ 语言变了 ⇒ 译文作废
                langSnapshot = cur;
                flushes++;
            }
        }

        
        private static bool Prefix(Pawn p, MethodInfo __originalMethod, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (p == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                                   // 安全阀 6
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int idx = Array.IndexOf(MethodOrder, __originalMethod.Name);
            if (idx < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                SyncLanguage();
                int key = idx * 4 + (int)p.gender;
                string cached;
                if (memo.TryGetValue(key, out cached) && cached != null)
                {
                    __result = cached;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G505.代词记忆化/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(Pawn p, MethodInfo __originalMethod, string __result)
        {
            if (p == null) return;
            if (!Gate.CanUse(State)) return;
            int idx = Array.IndexOf(MethodOrder, __originalMethod.Name);
            if (idx < 0) return;
            try
            {
                if (__result == null) { skipped++; return; }           // 安全阀 6：只缓存非空
                SyncLanguage();
                int key = idx * 4 + (int)p.gender;
                memo[key] = __result;                                  // 最多 6×3=18 条，无需硬上界
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G505.代词记账/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G505 命中=" + hits + "｜未命中=" + misses + "｜切语言清表=" + flushes + "｜不缓存的空结果=" + skipped + "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G505要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G505宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点④（★ 语言身份）：先查这个——取不到就不能装
            if (activeLangField == null)
                return "G505锚点④失败：Verse.LanguageDatabase 上没有名为 activeLanguage 的静态字段" +
                       "（切语言失效无法判定 ⇒ 本模块会返回过期译文 ⇒ 拒绝安装）";
            if (activeLangField.FieldType != typeof(LoadedLanguage))
                return "G505锚点④失败：LanguageDatabase::activeLangauge 字段类型为 " +
                       activeLangField.FieldType.FullName + "，要求 Verse.LoadedLanguage";
            if (!activeLangField.IsStatic)
                return "G505锚点④失败：activeLanguage 不是静态字段（每实例一个 ⇒ 无法当语言身份）";

            // 锚点⑤（负对照）：Pawn.gender 必须可读
            FieldInfo gf = AccessTools.Field(typeof(Pawn), "gender");
            PropertyInfo gp = AccessTools.Property(typeof(Pawn), "gender");
            if (gf == null && gp == null)
                return "G505锚点⑤失败：Verse.Pawn 上找不到 gender 成员（性别键不成立）";

            // 锚点① / ② / ③
            for (int i = 0; i < MethodOrder.Length; i++)
            {
                string nm = MethodOrder[i];
                int n = 0; MethodInfo pick = null;
                MethodInfo[] ms = typeof(GenText).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                             BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                for (int j = 0; j < ms.Length; j++)
                {
                    if (ms[j].Name != nm) continue;
                    n++;
                    ParameterInfo[] ps = ms[j].GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(Pawn)) pick = ms[j];
                }
                if (n != 1)
                    return "G505锚点①失败：GenText 上名为 " + nm + " 的方法数=" + n + "，要求恰好1";
                if (pick == null)
                    return "G505锚点①失败：GenText::" + nm + "(Pawn) 缺失（目标方法不见了）";
                if (pick.ReturnType != typeof(string))
                    return "G505锚点①失败：GenText::" + nm + " 返回类型为 " + pick.ReturnType.FullName + "，要求 System.String";
                if (!pick.IsStatic)
                    return "G505锚点①失败：GenText::" + nm + " 不是静态方法（形态变了）";

                int nTr = S062IlScan.CountCall(pick, "Translate", "Translator");
                if (nTr < 0)
                    return "G505锚点②失败：" + nm + " 方法体不可读（IL 解码失败）";
                if (nTr != 2)
                    return "G505锚点②失败：" + nm + " 内 Translator::Translate 命中数=" + nTr + "，要求2（★ 成本形态变了）";

                // 锚点③：两个性别字面量必须在，且互不相同
                List<S062IlScan.Ins> ins; string err;
                if (!S062IlScan.TryDecode(pick, out ins, out err))
                    return "G505锚点③失败：" + nm + " 方法体不可读（IL 解码失败：" + err + "）";
                string a = null, b = null; int nLit = 0;
                for (int k = 0; k < ins.Count; k++)
                {
                    if (ins[k].Op.Name != "ldstr") continue;
                    string lit = ins[k].Operand as string;
                    if (lit == null) continue;
                    nLit++;
                    if (nLit == 1) a = lit; else if (nLit == 2) b = lit;
                }
                if (nLit != 2)
                    return "G505锚点③失败：" + nm + " 内 ldstr 字面量数=" + nLit + "，要求2（★ 两个性别 key 不见了）";
                if (a == b)
                    return "G505锚点③失败：" + nm + " 的两个字面量相同（\"" + a + "\"）" +
                           "⇒ 性别键失去区分度，本模块会返回错性别译文 ⇒ 拒绝安装";
            }

            if (Targets().Length != 6)
                return "G505锚点⑥失败：Targets() 返回 " + Targets().Length + " 个方法，要求恰好6";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = flushes = skipped = 0;
            langSnapshot = null;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G505 代词 命中=" + hits + "｜未命中=" + misses + "｜切语言清表=" + flushes +
                   "｜不缓存的空结果=" + skipped + "｜判据故障=" + faults +
                   "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜理论上限=18";
        }
    }
}
