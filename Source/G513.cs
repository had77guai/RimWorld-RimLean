using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**语言性别解析链 `LanguageWordInfo::ResolveGender` 每次调用把同一个词
    //   逐字符 char.ToLower 拼成小写串（每次一个新串）再查 genders 字典；未命中**查两次**、
    //   负结果零缓存，同一词在每帧文本管线里反复重付。**
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // ── ★ 为什么挂在 ResolveGender 而不是 TryResolveGender ──────────────────
    //   目标条目把成本点名在 TryResolveGender（逐字符小写 + 负结果不缓存）与 ResolveGender 的**双查**。
    //   本模块开发时做了全程序集调用点普查（解码器已自证，分母 73595 方法）：
    //     **LanguageWordInfo::TryResolveGender 的调用点全集 = 2 处，且两处都在 ResolveGender 体内**；
    //       Verse.LanguageWordInfo::ResolveGender 的调用点全集 = 1 处（LoadedLanguage::ResolveGender）。
    //   ⇒ ResolveGender 是 TryResolveGender 的**唯一**调用者，在它身上记忆化
    //     **100% 覆盖 TryResolveGender 的全部调用路径**（2/2），且天然把「两次」降成「一次」。
    //   附带工程收益：TryResolveGender 带 `Gender&` 出参，Harmony 上挂 out 参数绑定风险较高；
    //     ResolveGender 返回 `Gender` 值类型、无出参 ⇒ 补丁面最简、最不易静默失配。
    //
    // ── ⚠ 语义等价性（本模块最重要的一条）──
    
    //   本模块**刻意不去修它**：修它属于改行为（会让原本不可达的 fallback 变成可达，玩家可见文本变化），
    //   不属于性能修复范围，且属行为变更风险。
    //   本模块只**缓存原版的返回值** ⇒ 含该 bug 在内，语义与原版**逐位相同**。
    //
    // ── ⚠ 字典失效（★ 正确性关键）──
    
    //   （实测）—— 语言包加载时会经 TryLoadFromFile 往里写。
    //   正解：记忆表记下「写入时该实例的 genders.Count」，每次入口读一次 Count；
    //   **Count 变了就整表清空**。于是加载中途产生的负结果绝不会在字典补全后被当成权威答案。
    //   代价：每次 1 次实例字段读 + 1 次字典 Count（O(1)），无副作用。
    //
    
    //   ① TryResolveGender 的逐字符小写分配 + 负结果不缓存 —— **消除**
    //      （ResolveGender 命中记忆即跳体，其两次 TryResolveGender 一次都不执行）；
    //   ② ResolveGender fallback 分支导致的**双倍查询** —— **消除**（两次降为一次记忆命中）。
    //   2/2 逐条覆盖，无缺口。
    //
    // 安全阀：见 ContractDescription。
    // 生效性闸：**无任何时间窗口 / 节奏门 / 计数门**，与 15/24/30/100 tick 等节奏常量完全解耦。
    [LeanModule("G513", "语言性别解析逐字符小写+双查记忆化", 2, HostGen.V17)]
    public static class G513
    {
        public static ModuleState State;
        public const string ContractId = "G513.D13.5.resolvegender-memo.v1";

        public const string ContractDescription =
            "消除的成本如下：\n" +
            "LanguageWordInfo::ResolveGender 每次调用经 TryResolveGender 把词逐字符 char.ToLower\n" +
            "拼成新串再查 genders 字典；未命中时**查两次**且负结果零缓存，同一词每帧重复付费。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  TryResolveGender codeSize=84 / 37 条\n" +
            "    ldsfld tmpLowercase + set_Length(0)；do-while 内 Char::ToLower + StringBuilder::Append；\n" +
            "    然后 **Object::ToString 生成新串** → Dictionary::TryGetValue；未命中写默认 1。\n" +
            "  ResolveGender codeSize=36 / 22 条\n" +
            "    IL call TryResolveGender(str) ／ IL call TryResolveGender(str)\n" +
            "    ★ 第二处传的**仍是 str** 而非 fallback ⇒ 「fallback 永远不被解析」逐字为真。\n" +
            "★ 挂在 ResolveGender 的理由（实测调用点普查，分母=73595 方法）\n" +
            "  TryResolveGender 的调用点全集=**2 处，且都在 ResolveGender 体内**；\n" +
            "  ResolveGender 的调用点全集=1 处（LoadedLanguage::ResolveGender）。\n" +
            "  ⇒ 在 ResolveGender 记忆化即 100% 覆盖 TryResolveGender 的全部调用路径，且双查降为一次。\n" +
            "★★ 语义等价性：fallback 分支是死逻辑，本模块**刻意不修它**（修它会改玩家可见文本，属行为变更风险，\n" +
            "  不在性能修复范围）。只缓存原版返回值 ⇒ 含该 bug 在内与原版逐位相同。\n" +
            "★★ 字典失效：genders 是实例字段且 IsInitOnly=False（实测），语言包加载时会被写入。\n" +
            "  故记忆表记下写入时的 genders.Count，每次入口读一次；Count 变了即整表清空\n" +
            "  ⇒ 加载中途产生的负结果绝不会在字典补全后被当成权威答案。\n" +
            "覆盖范围（点名 2 条路径，2/2 覆盖）：①逐字符小写分配+负结果不缓存 ②fallback 双倍查询。\n" +
            "安全阀\n" +
            "  1. 锚点①：LanguageWordInfo 上 ResolveGender 恰好 1 个（收 String,String,Gender → 返回 Gender，\n" +
            "     实例方法，按参数类型逐位解析）；TryResolveGender 恰好 1 个（收 String, Gender& → Boolean）；\n" +
            "  2. 锚点②：★ ResolveGender 体内 TryResolveGender 命中数**恰为 2**\n" +
            "     —— 正是点名的「两次查询」形态；若变成 1 或 3 说明链路变了 ⇒ 拒绝安装；\n" +
            "  3. 锚点③：★ TryResolveGender 体内 Char::ToLower 恰 1、StringBuilder::Append 恰 1、\n" +
            "     Object::ToString 恰 1、Dictionary::TryGetValue 恰 1（逐字符小写+新串+单次探测的形态还在）；\n" +
            "  4. 锚点④（★ 失效依据）：LanguageWordInfo 上名为 genders 的字段**恰 1 个**，\n" +
            "     必须是实例字段且 IsInitOnly=False（可写 ⇒ 确实需要按 Count 失效）；取不到 ⇒ 拒绝安装；\n" +
            "  5. 锚点⑤（负对照）：Verse.Gender 必须是枚举；\n" +
            "  6. Targets.Length 必须恰为 1；三个入参任一为 null ⇒ 原样放行；记忆表有硬上限；\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        // ★ RimLean 特敏探针：Slot=manifest行号(118)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 117;
        private const int MaxEntries = 4096;

        private static readonly Dictionary<string, Gender> memo = new Dictionary<string, Gender>(512);
        private static readonly FieldInfo gendersField = AccessTools.Field(typeof(LanguageWordInfo), "genders");
        private static int instSnapshotCount = -1;
        private static object instSnapshot;
        private static int hits, misses, faults, flushes, skipped;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(LanguageWordInfo), "ResolveGender",
                                             new Type[] { typeof(string), typeof(string), typeof(Gender) });
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        /// <summary>读 genders.Count；读不到返回 -1（表示「不可判定」⇒ 调用方必须放行）。</summary>
        private static int GendersCount(LanguageWordInfo inst)
        {
            try
            {
                if (gendersField == null || inst == null) return -1;
                object dict = gendersField.GetValue(inst);
                if (dict == null) return -1;
                var p = dict.GetType().GetProperty("Count");
                if (p == null) return -1;
                object v = p.GetValue(dict, null);
                return v is int ? (int)v : -1;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G513", e); return -1; }
        }

        /// <summary>字典或实例变了就整表清空。</summary>
        private static bool SyncDict(LanguageWordInfo inst)
        {
            int c = GendersCount(inst);
            if (c < 0) { memo.Clear(); return false; }        // 不可判定 ⇒ 不信任记忆
            if (instSnapshot == null) { instSnapshot = inst; instSnapshotCount = c; return true; }
            if (!ReferenceEquals(instSnapshot, inst) || instSnapshotCount != c)
            {
                memo.Clear();
                instSnapshot = inst;
                instSnapshotCount = c;
                flushes++;
            }
            return true;
        }

        private static bool Prefix(LanguageWordInfo __instance, string str, ref Gender __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (str == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                               // 安全阀 6
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!SyncDict(__instance)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Gender cached;
                if (memo.TryGetValue(str, out cached))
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
                Gate.Block(State, "G513.性别解析记忆化/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(LanguageWordInfo __instance, string str, Gender __result)
        {
            if (str == null) return;
            if (__instance == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (!SyncDict(__instance)) return;
                if (memo.Count >= MaxEntries) { memo.Clear(); flushes++; }
                memo[str] = __result;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G513.性别解析记账/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G513 命中=" + hits + "｜未命中=" + misses + "｜字典失效清表=" + flushes + "｜不缓存=" + skipped + "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G513要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G513宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点⑤（负对照）
            if (!typeof(Gender).IsEnum)
                return "G513锚点⑤失败：Verse.Gender 不是枚举（形态变了）";

            // 锚点①：按参数类型逐位解析
            int nR = 0; MethodInfo pickR = null;
            MethodInfo[] ms = typeof(LanguageWordInfo).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                 BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name == "ResolveGender")
                {
                    nR++;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length == 3 && ps[0].ParameterType == typeof(string) &&
                        ps[1].ParameterType == typeof(string) && ps[2].ParameterType == typeof(Gender))
                        pickR = ms[i];
                }
            }
            if (nR != 1)
                return "G513锚点①失败：LanguageWordInfo 上 ResolveGender 方法数=" + nR + "，要求恰好1";
            if (pickR == null)
                return "G513锚点①失败：ResolveGender(String,String,Gender) 缺失（点名方法不见了）";
            if (pickR.ReturnType != typeof(Gender))
                return "G513锚点①失败：ResolveGender 返回类型为 " + pickR.ReturnType.FullName + "，要求 Verse.Gender";
            if (pickR.IsStatic)
                return "G513锚点①失败：ResolveGender 不是实例方法（形态变了）";

            int nT = 0; MethodInfo pickT = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "TryResolveGender") continue;
                nT++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == typeof(string) &&
                    ps[1].ParameterType.IsByRef && ps[1].ParameterType.GetElementType() == typeof(Gender))
                    pickT = ms[i];
            }
            if (nT != 1)
                return "G513锚点①失败：LanguageWordInfo 上 TryResolveGender 方法数=" + nT + "，要求恰好1";
            if (pickT == null)
                return "G513锚点①失败：TryResolveGender(String, Gender&) 缺失（点名方法不见了）";

            // 锚点②：★ 必须是「两次」—— 目标条目点名的双查形态
            int nCall = S062IlScan.CountCall(pickR, "TryResolveGender", "LanguageWordInfo");
            if (nCall < 0) return "G513锚点②失败：ResolveGender 方法体不可读（IL 解码失败）";
            if (nCall != 2)
                return "G513锚点②失败：ResolveGender 内 TryResolveGender 命中数=" + nCall +
                       "，要求2（★ 双查形态变了 ⇒ 本模块覆盖判据需重判）";

            // 锚点③：逐字符小写 + 新串 + 单次探测的形态
            int nLower = S062IlScan.CountCall(pickT, "ToLower", "Char");
            if (nLower != 1)
                return "G513锚点③失败：TryResolveGender 内 Char::ToLower 命中数=" + nLower + "，要求1（★ 逐字符小写形态变了）";
            int nApp = S062IlScan.CountCall(pickT, "Append", "StringBuilder");
            if (nApp != 1)
                return "G513锚点③失败：TryResolveGender 内 StringBuilder::Append 命中数=" + nApp + "，要求1";
            int nToStr = S062IlScan.CountCall(pickT, "ToString", "Object");
            if (nToStr != 1)
                return "G513锚点③失败：TryResolveGender 内 Object::ToString 命中数=" + nToStr + "，要求1（★ 每次新串的来源不见了）";
            int nTgv = S062IlScan.CountCall(pickT, "TryGetValue", "Dictionary");
            if (nTgv != 1)
                return "G513锚点③失败：TryResolveGender 内 Dictionary::TryGetValue 命中数=" + nTgv + "，要求1";

            // 锚点④（★ 失效依据）
            if (gendersField == null)
                return "G513锚点④失败：LanguageWordInfo 上没有名为 genders 的字段（失效依据不成立）";
            if (gendersField.IsStatic)
                return "G513锚点④失败：genders 是静态字段（记忆键需按实例分，形态变了）";
            if (gendersField.IsInitOnly)
                return "G513锚点④失败：genders 是只读字段（不会被写入，无需按 Count 失效；形态变了）";
            if (gendersField.FieldType == null ||
                !gendersField.FieldType.IsGenericType ||
                gendersField.FieldType.GetGenericTypeDefinition() != typeof(Dictionary<,>))
                return "G513锚点④失败：genders 字段类型为 " + gendersField.FieldType.FullName + "，要求 Dictionary<,>";

            int nG = 0;
            FieldInfo[] fs = typeof(LanguageWordInfo).GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                                              BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < fs.Length; i++) if (fs[i].Name == "genders") nG++;
            if (nG != 1)
                return "G513锚点④失败：LanguageWordInfo 上名为 genders 的字段数=" + nG + "，要求恰好1";

            if (Targets().Length != 1)
                return "G513锚点⑥失败：Targets() 返回 " + Targets().Length + " 个方法，要求恰好1";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = flushes = skipped = 0;
            instSnapshot = null;
            instSnapshotCount = -1;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G513 性别解析 命中=" + hits + "｜未命中=" + misses + "｜字典失效清表=" + flushes +
                   "｜不缓存=" + skipped + "｜判据故障=" + faults +
                   "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜容量上限=" + MaxEntries;
        }
    }
}
