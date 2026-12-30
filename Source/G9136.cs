// ============================================================================
// G9136 · 世界对象检视文本的整串记忆


//   频率/分类 : HOT_FRAME / VC-RH-BUILDING_ZONE_INSPECT_STRING

//






//








//        → AppendLiteral(": ") → AppendFormatted(Faction.Name) → ToStringAndClear() → sb.Append






//        → AppendLiteral(" CompInspectStringExtra ended with whitespace: ") → ToStringAndClear()
//        → Log::ErrorOnce(..., 25612) → GenText::TrimEndNewlines




//

//   WorldObject.comps ×3 · WorldObject.def ×1 · WorldObjectDef.requiresSignalJammerToReach ×1
//   WorldObject::get_Faction ×2 · WorldObject::get_AppendFactionToInspectString ×1
//   Faction::get_Name ×1 · Translator::Translate ×2 · StringBuilder::Append ×3
//   StringBuilder::AppendLine ×2 · StringBuilder::get_Length ×2 · StringBuilder::.ctor ×1
//   List<WorldObjectComp>::get_Item ×2 · List<WorldObjectComp>::get_Count ×1
//   WorldObjectComp::CompInspectStringExtra ×1 · QuestUtility::AppendInspectStringsFromQuestParts ×1
//   Prefs::get_DevMode ×1 · ModsConfig::get_OdysseyActive ×1 · GenText::NullOrEmpty ×1
//   GenText::TrimEndNewlines ×1 · Log::ErrorOnce ×1 · Char::IsWhiteSpace ×1
//   Object::GetType ×1 · Object::ToString ×1 · String::get_Length ×1 · String::get_Chars ×1
//
// ── 成本本体（按当前版本 IL 统计）───────────────────────────────────────────────────
//   每次调用：new StringBuilder + 2 个插值处理器 + 2 次 ToStringAndClear + 3 次 Append
//   + 2 次 AppendLine + 2 次 get_Length + 2 次翻译查表 + Faction.Name + 一遍 comps 遍历
//   （逐个虚调用 CompInspectStringExtra）+ 一遍全任务/全部件遍历并把串拼进主缓冲 + 最终 ToString。
//   检视面板每帧对选中对象反复取串，同一状态下的整串完全可复用。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────────
//   Prefix 比对 / Postfix 只读记录（两者都不写宿主业务态）：
//     ① Prefix 把方法体真正读过的每个可变态原位重读，与上次快照逐项精确比对
//        （字符串按序数逐字比较，不存哈希、不做近似）；
//     ② 全项相同 ⇒ 交出上次整串并返回 false，跳过整个方法体；
//     ③ 任一项不同 ⇒ 返回 true 交还原版跑，Postfix 只把本轮键与结果记下，不碰 __result。
//   记忆容器 ConditionalWeakTable<WorldObject, CachedState>：按实例绑定、随 GC 回收，不泄漏。
//   键分量严格按方法体的读取顺序（缺一即可能假命中）：
//     ModsConfig.OdysseyActive · def.requiresSignalJammerToReach · Faction 引用 ·
//     AppendFactionToInspectString · Faction.Name（仅当前两者成立时）· Prefs.DevMode ·
//     LanguageDatabase.activeLanguage 引用 · comps 列表引用与 Count · 每个 comp 的
//     CompInspectStringExtra() 原串 · QuestUtility 追加串。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────────
//   · 键的每一项都是方法体在同一位置读过的同一个成员（同一成员、同一实参、同一虚/非虚分派
//     形态）：读到的值相同 ⇒ 方法体每个分支取值相同 ⇒ 输出串必然相同。
//   · Faction 用私有字段 factionInt 直读：宿主在该处是 `call get_Faction()`（非虚调用），故直读等价。


//   · 命中路径仍会调用 comps 的 CompInspectStringExtra 与任务追加（不调用就无法证明它们
//     没变），因此**本模块消除的是整串拼装**（缓冲、插值处理器、翻译查表、Faction.Name、
//     DevMode 空白分支、任务串拼进主串、最终取串），**不消除** comps 与任务遍历本身。
//     这是如实登记的局限：只消除整串拼装，不消除这两段遍历。未命中时多付一遍这些读取，用退避把
//     额外开销摊到最多 1/9。
//   · 异常一律 return true；键读取期间发现重入则本轮不记忆（绝不用空串当键）。
//   · 影子校验：每 64 次命中真跑一次原版并逐字比对，不一致即当场作废该条记忆并计数
//     （那次返回的是原版结果，只暴露、不改行为）。

//
// ── 失配退避（只影响性能，不影响正确性）──────────────────────────────────────────
//   连续未命中时按 missStreak 跳过若干次尝试（上限 8），避免「算一遍键 + 再跑一遍原版」
//   的双付；跳过期间一律跑原版。退避结束后键若仍与上次相同，照样命中（键是完备的）。
//
// ── 安全阀 ──────────────────────────────────────────────────────────────────────

//   方法体 codeSize（按操作码表走步守恒，自校准）/ 指令数 / 局部变量数 / 栈深 / 异常块数 /
//   首尾字节形态与首个/末个调用目标 / 关键成员引用计数 / 依赖成员与字段极性 /
//   Prefix·Postfix 签名与形参名逐字。任一条不成立 ⇒ 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G9136", "世界对象检视文本整串记忆", 2, HostGen.V17)]
    public static class G9136
    {
        public static ModuleState State;
        // ★ 探针：Slot = 模块清单行号（588）；打点见 Prefix（Entered=入口 / Fallback=未启用回落原版 / Hit=命中跳过原方法 / Miss=尝试未命中走原版；异常 catch 路径不计）。
        private const int Slot = 585;
        public const string ContractId = "G9136.WorldObject.inspect-string-memo.v1";
        public const string ContractDescription =
            "承载 RimWorld.Planet.WorldObject::GetInspectString@0x0600E532（当前版本 codeSize=349 / 118 条指令 / 实例方法 / 0 形参 / 返回 string）。\n"
            + "改什么：选中世界对象的检视面板每帧重拼整串文本——每次一个字符串缓冲、两个插值处理器、两次翻译查表、一次势力名查询、"
            + "一遍组件遍历、一遍任务部件遍历与最终取串。\n"
            + "怎么走：前缀把方法体真正读过的可变态逐个原位重读、与上次快照逐项精确比对（字符串逐字序数比较，不存哈希）；"
            + "全同就交出上次整串并跳过整个方法体，不同则让原版跑、由后置补丁只读记录；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：键相同则方法体每条分支取值相同、输出必然相同；成分全部是方法体自己读过的同一成员同一分派形态；"
            + "异常或重入一律不记忆并交还原版；每 64 次命中做一次影子校验，不一致即作废该条记忆。\n"
            + "如实登记：命中路径仍要调用组件的检视串与任务追加一次（否则无法证明它们没变），故消除的是整串拼装而非这两段遍历；"
            + "未命中时多付一遍，用退避摊薄。\n"
            + "安全阀：方法体长度、指令数、局部变量数、异常块数、栈深、首尾形态、关键成员引用计数、依赖成员极性、"
            + "补丁签名与形参名任一条不符即不挂载。";

        
        private const int AnchorIlBytes = 349;
        private const int AnchorInsns = 118;
        private const int AnchorLocals = 5;
        private const int AnchorMaxStack = 4;
        private const int AnchorEhClauses = 0;
        private const int BackoffCap = 8;
        private const int ShadowEvery = 64;

        private static MethodInfo targetMethod;
        private static FieldInfo compsField;
        private static FieldInfo factionField;
        private static FieldInfo languageField;
        private static MethodInfo compExtraMethod;
        private static MethodInfo questAppendMethod;
        private static bool resolved;
        private static string resolveFault;

        // 静态初始化器只建弱表：不读 Find.* / DefDatabase / Current.Game（Lazy 铁律）。
        private static readonly ConditionalWeakTable<WorldObject, CachedState> Memo =
            new ConditionalWeakTable<WorldObject, CachedState>();

        private static long calls, hits, misses, stores, fallbacks, skipped, shadowChecks, shadowMismatches;
        private static long callCounter, skipUntilCall;
        private static int missStreak;
        private static int memoEpoch;

        // 键读取期的重入守卫（任务追加会写共享静态缓冲）。
        private static bool inQuestProbe;
        private static bool keyFault;
        private static StringBuilder questProbe;

        // 未命中时把本轮的键交给 Postfix（主线程单线程执行）。
        private static bool hasPending;
        private static bool pendingShadow;
        private static WorldObject pendingInstance;
        private static CachedState pendingEntry;

        // opcode 表懒建：从运行时权威表反射（禁手搓），不读任何世界状态。
        private static Dictionary<int, OpCode> opcodeTable;

        /// <summary>一次记忆的全部键分量 + 结果。字符串分量按序数精确比较。</summary>
        private sealed class CachedState
        {
            // 显式 public 无参构造：弱表取默认值时走它，隐式构造的可见性随嵌套类、不能赌。
            public CachedState() { }

            public bool Ready;
            public int Epoch;
            public string Result;

            public bool OdysseyActive;
            public bool RequiresSignalJammer;
            public object FactionRef;
            public bool AppendFaction;
            public string FactionName;
            public bool DevMode;
            public object Language;

            public object CompsRef;
            public int CompCount;
            public string[] CompExtras;

            public string QuestText;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(WorldObject), "GetInspectString", Type.EmptyTypes);
                compsField = AccessTools.Field(typeof(WorldObject), "comps");
                factionField = AccessTools.Field(typeof(WorldObject), "factionInt");
                languageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
                compExtraMethod = AccessTools.Method(typeof(WorldObjectComp), "CompInspectStringExtra", Type.EmptyTypes);
                questAppendMethod = AccessTools.Method(typeof(QuestUtility), "AppendInspectStringsFromQuestParts",
                    new Type[] { typeof(StringBuilder), typeof(ISelectable) });
                if (targetMethod == null) resolveFault = "WorldObject::GetInspectString 未解析到";
                else if (compsField == null) resolveFault = "WorldObject.comps 未解析到";
                else if (factionField == null) resolveFault = "WorldObject.factionInt 未解析到";
                else if (languageField == null) resolveFault = "LanguageDatabase.activeLanguage 未解析到";
                else if (compExtraMethod == null) resolveFault = "WorldObjectComp::CompInspectStringExtra 未解析到";
                else if (questAppendMethod == null) resolveFault = "QuestUtility::AppendInspectStringsFromQuestParts 未解析到";
            }
            catch (Exception e)
            {
                targetMethod = null;
                compsField = null;
                factionField = null;
                languageField = null;
                compExtraMethod = null;
                questAppendMethod = null;
                resolveFault = "解析异常 " + e.GetType().Name;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 本模块经 Install(Harmony) 手动挂载，故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9136).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9136).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9136 仅支持 RimWorld 1.7（HostGen.V17），当前=" + Gate.HostGenerationName;
            Resolve();

            if (targetMethod == null)
                return "G9136 目标方法缺失：" + (resolveFault == null ? "WorldObject::GetInspectString 解析失败" : resolveFault);
            if (targetMethod.DeclaringType != typeof(WorldObject))
                return "G9136 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9136 锚点应为实例方法（当前版本 mdStatic=False），须用 __instance 绑定，不得按静态方法绑 __0";
            if (targetMethod.ReturnType != typeof(string) || targetMethod.GetParameters().Length != 0)
                return "G9136 锚点签名异常（要求 0 形参、返回 string）";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9136 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9136 锚点 IL 为空";
            if (il.Length != AnchorIlBytes)
                return "G9136 锚点方法体长度=" + il.Length + "，要求 " + AnchorIlBytes;
            int locals = body.LocalVariables == null ? -1 : body.LocalVariables.Count;
            if (locals != AnchorLocals)
                return "G9136 锚点局部变量数=" + locals + "，要求 " + AnchorLocals;
            if (body.MaxStackSize != AnchorMaxStack)
                return "G9136 锚点 max_stack=" + body.MaxStackSize + "，要求 " + AnchorMaxStack;
            int eh = body.ExceptionHandlingClauses == null ? 0 : body.ExceptionHandlingClauses.Count;
            if (eh != AnchorEhClauses)
                return "G9136 锚点异常处理块数=" + eh + "，要求 " + AnchorEhClauses;

            // 首尾形态：只钉结构位与调用目标，不钉具体 token 数值。
            if (il[0] != 0x73) return "G9136 形态漂移：首条不是 newobj（字符串缓冲构造）";
            if (il[5] != 0x0A || il[6] != 0x28 || il[11] != 0x2C)
                return "G9136 形态漂移：开头不是 stloc.0 + call + brfalse.s";
            if (il[il.Length - 6] != 0x6F || il[il.Length - 1] != 0x2A)
                return "G9136 形态漂移：结尾不是 callvirt（取串）+ ret";
            MethodBase firstCall = null;
            try { firstCall = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, 7)); }
            catch (Exception e) { Probe.ReportException(Slot, "G9136", e); firstCall = null; }
            if (firstCall == null || firstCall.Name != "get_OdysseyActive")
                return "G9136 形态漂移：首条 call 不再是 ModsConfig::get_OdysseyActive";
            MethodBase lastCall = null;
            try { lastCall = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, il.Length - 5)); }
            catch (Exception e) { Probe.ReportException(Slot, "G9136", e); lastCall = null; }
            if (lastCall == null || lastCall.Name != "ToString" || lastCall.DeclaringType != typeof(object))
                return "G9136 形态漂移：结尾 callvirt 不再是 Object::ToString";

            // 真实 IL 解码：走步必须恰好 consume 整个方法体（自校准），并逐成员计数。
            int insnCount;
            Dictionary<string, int> counts;
            string walk = WalkTargetIl(out insnCount, out counts);
            if (walk != null) return walk;
            if (insnCount != AnchorInsns)
                return "G9136 锚点指令数=" + insnCount + "，要求 " + AnchorInsns;

            string exp = null;
            exp = Expect(counts, "WorldObject::comps", 3); if (exp != null) return exp;
            exp = Expect(counts, "WorldObject::def", 1); if (exp != null) return exp;
            exp = Expect(counts, "WorldObjectDef::requiresSignalJammerToReach", 1); if (exp != null) return exp;
            exp = Expect(counts, "WorldObject::get_Faction", 2); if (exp != null) return exp;
            exp = Expect(counts, "WorldObject::get_AppendFactionToInspectString", 1); if (exp != null) return exp;
            exp = Expect(counts, "Faction::get_Name", 1); if (exp != null) return exp;
            exp = Expect(counts, "Translator::Translate", 2); if (exp != null) return exp;
            exp = Expect(counts, "StringBuilder::Append", 3); if (exp != null) return exp;
            exp = Expect(counts, "StringBuilder::AppendLine", 2); if (exp != null) return exp;
            exp = Expect(counts, "StringBuilder::get_Length", 2); if (exp != null) return exp;
            exp = Expect(counts, "StringBuilder::.ctor", 1); if (exp != null) return exp;
            exp = Expect(counts, "WorldObjectComp::CompInspectStringExtra", 1); if (exp != null) return exp;
            exp = Expect(counts, "QuestUtility::AppendInspectStringsFromQuestParts", 1); if (exp != null) return exp;
            exp = Expect(counts, "Prefs::get_DevMode", 1); if (exp != null) return exp;
            exp = Expect(counts, "ModsConfig::get_OdysseyActive", 1); if (exp != null) return exp;
            exp = Expect(counts, "GenText::NullOrEmpty", 1); if (exp != null) return exp;
            exp = Expect(counts, "GenText::TrimEndNewlines", 1); if (exp != null) return exp;
            exp = Expect(counts, "Log::ErrorOnce", 1); if (exp != null) return exp;
            exp = Expect(counts, "Char::IsWhiteSpace", 1); if (exp != null) return exp;

            // 依赖成员：非空 + 极性/类型逐项核（不按名字假定静态/实例）。
            if (compsField == null || compsField.IsStatic || compsField.FieldType != typeof(List<WorldObjectComp>))
                return "G9136 反射成员 WorldObject.comps 缺失/极性异常/类型不是 List<WorldObjectComp>";
            if (factionField == null || factionField.IsStatic || factionField.FieldType != typeof(Faction))
                return "G9136 反射成员 WorldObject.factionInt 缺失或极性异常（应为实例 Faction 字段）";
            if (languageField == null || !languageField.IsStatic || languageField.DeclaringType != typeof(LanguageDatabase))
                return "G9136 反射成员 LanguageDatabase.activeLanguage 缺失或极性异常（应为静态字段）";
            if (AccessTools.Field(typeof(WorldObject), "def") == null)
                return "G9136 反射成员 WorldObject.def 缺失";
            if (AccessTools.Field(typeof(WorldObjectDef), "requiresSignalJammerToReach") == null)
                return "G9136 反射成员 WorldObjectDef.requiresSignalJammerToReach 缺失";
            if (AccessTools.Method(typeof(WorldObject), "get_AppendFactionToInspectString", Type.EmptyTypes) == null)
                return "G9136 反射成员 WorldObject::get_AppendFactionToInspectString 缺失";
            if (compExtraMethod == null || compExtraMethod.IsStatic || !compExtraMethod.IsVirtual)
                return "G9136 反射成员 WorldObjectComp::CompInspectStringExtra 缺失或形态异常（应为实例虚方法）";
            if (questAppendMethod == null || !questAppendMethod.IsStatic)
                return "G9136 反射成员 QuestUtility::AppendInspectStringsFromQuestParts 缺失或形态异常（应为静态方法）";
            if (AccessTools.Method(typeof(Prefs), "get_DevMode", Type.EmptyTypes) == null)
                return "G9136 反射成员 Prefs::get_DevMode 缺失";
            if (AccessTools.Method(typeof(ModsConfig), "get_OdysseyActive", Type.EmptyTypes) == null)
                return "G9136 反射成员 ModsConfig::get_OdysseyActive 缺失";

            // 补丁签名 + 形参名逐字（名字是 Harmony 的绑定键，名字不符会静默挂 0 个）。
            MethodInfo pre = typeof(G9136).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9136 Prefix 方法签名异常（应返回 bool）";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(WorldObject) || pp[0].Name != "__instance"
                || pp[1].ParameterType != typeof(string).MakeByRefType() || pp[1].Name != "__result")
                return "G9136 Prefix 形参形态异常（要求 WorldObject __instance, ref string __result）";

            MethodInfo post = typeof(G9136).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void))
                return "G9136 Postfix 方法签名异常（应返回 void）";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 2 || qq[0].ParameterType != typeof(WorldObject) || qq[0].Name != "__instance"
                || qq[1].ParameterType != typeof(string).MakeByRefType() || qq[1].Name != "__result")
                return "G9136 Postfix 形参形态异常（要求 WorldObject __instance, ref string __result）";
            return null;
        }

        // ── IL 实读工具（运行时权威 OpCodes 表，禁手搓；不读任何世界状态）────────────────

        private static Dictionary<int, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<int, OpCode> t = new Dictionary<int, OpCode>(256);
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                t[(ushort)op.Value] = op;
            }
            opcodeTable = t;
            return t;
        }

        private static int OperandSize(OperandType ot, byte[] il, int pos)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI: return 4;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField: return 4;
                case OperandType.InlineMethod: return 4;
                case OperandType.InlineSig: return 4;
                case OperandType.InlineString: return 4;
                case OperandType.InlineTok: return 4;
                case OperandType.InlineType: return 4;
                case OperandType.InlineR: return 4;
                case OperandType.ShortInlineR: return 8;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
                default: return -1;
            }
        }

        /// <summary>逐指令走完目标方法体。返回 null 表示走步守恒；否则返回缺陷说明。
        /// 同时给出指令数与「声明类型::成员名」引用计数。</summary>
        private static string WalkTargetIl(out int insnCount, out Dictionary<string, int> memberCounts)
        {
            insnCount = 0;
            memberCounts = new Dictionary<string, int>();
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9136 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9136 锚点 IL 为空";
            Dictionary<int, OpCode> table = OpcodeTable();
            int pos = 0;
            while (pos < il.Length)
            {
                int key = il[pos];
                pos++;
                if (key == 0xFE)
                {
                    if (pos >= il.Length) return "G9136 IL 在双字节前缀处截断";
                    key = 0xFE00 | il[pos];
                    pos++;
                }
                OpCode op;
                if (!table.TryGetValue(key, out op))
                    return "G9136 未知操作码 0x" + key.ToString("X4") + " @" + (pos - 1);
                int size = OperandSize(op.OperandType, il, pos);
                if (size < 0) return "G9136 未知操作数类型 @" + (pos - 1);
                if (pos + size > il.Length) return "G9136 指令操作数越界 @" + (pos - 1).ToString("X4");
                if (op.OperandType == OperandType.InlineMethod
                    || op.OperandType == OperandType.InlineField
                    || op.OperandType == OperandType.InlineTok)
                {
                    int tok = BitConverter.ToInt32(il, pos);
                    MemberInfo mi = null;
                    try { mi = targetMethod.Module.ResolveMember(tok, null, null); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9136", e); mi = null; }
                    if (mi != null) CountMember(memberCounts, mi);
                }
                pos += size;
                insnCount++;
            }
            if (pos != il.Length)
                return "G9136 IL 走步未守恒：consumed=" + pos + " codeSize=" + il.Length;
            return null;
        }

        private static void CountMember(Dictionary<string, int> counts, MemberInfo mi)
        {
            Type dt = mi.DeclaringType;
            string owner = dt == null ? "?" : (dt.IsGenericType ? dt.GetGenericTypeDefinition().Name : dt.Name);
            string key = owner + "::" + mi.Name;
            int n;
            counts.TryGetValue(key, out n);
            counts[key] = n + 1;
        }

        private static string Expect(Dictionary<string, int> counts, string key, int want)
        {
            int got;
            counts.TryGetValue(key, out got);
            if (got != want)
                return "G9136 锚点成员引用数漂移：" + key + "=" + got + "，要求 " + want;
            return null;
        }

        // ── 补丁本体 ─────────────────────────────────────────────────────────────────

        // 宿主方法是实例方法，用 __instance 绑定（不用 __0）。
        private static bool Prefix(WorldObject __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            // 先清挂起标记：上一次原版抛异常时 Postfix 不会跑，标记会留到本轮，绝不能让陈旧键配新结果。
            hasPending = false;
            try
            {
                if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                callCounter++;
                if (callCounter < skipUntilCall) { skipped++; if (meter) ModuleProbe.Miss(Slot); return true; }

                CachedState st;
                if (!Memo.TryGetValue(__instance, out st))
                {
                    st = Memo.GetOrCreateValue(__instance);
                    st.Epoch = -1;
                }
                bool same = st.Ready && st.Epoch == memoEpoch;
                st.Ready = false;   // 先失效：本轮任何一步抛异常都不会留下「旧键配新结果」

                same &= Eq(ref st.OdysseyActive, ModsConfig.OdysseyActive);
                same &= Eq(ref st.RequiresSignalJammer, __instance.def.requiresSignalJammerToReach);
                Faction fac = factionField.GetValue(__instance) as Faction;
                same &= EqRef(ref st.FactionRef, fac);
                bool appendFac = __instance.AppendFactionToInspectString;
                same &= Eq(ref st.AppendFaction, appendFac);
                string facName = (fac != null && appendFac) ? fac.Name : null;
                same &= Eq(ref st.FactionName, facName);
                same &= Eq(ref st.DevMode, Prefs.DevMode);
                same &= EqRef(ref st.Language, LanguageDatabase.activeLanguage);

                List<WorldObjectComp> comps = compsField.GetValue(__instance) as List<WorldObjectComp>;
                if (comps == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 原版此处会 NRE：交还它自己抛
                same &= EqRef(ref st.CompsRef, comps);
                int count = comps.Count;
                same &= Eq(ref st.CompCount, count);
                if (count > 0)
                {
                    if (st.CompExtras == null || st.CompExtras.Length < count)
                        Array.Resize(ref st.CompExtras, count);
                    for (int i = 0; i < count; i++)
                    {
                        WorldObjectComp comp = comps[i];
                        string now = comp == null ? null : comp.CompInspectStringExtra();
                        same &= Eq(ref st.CompExtras[i], now);
                    }
                }

                same &= EqQuest(ref st.QuestText, __instance);
                if (keyFault) { keyFault = false; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                if (same)
                {
                    hits++;
                    missStreak = 0;
                    if (ShadowEvery > 0 && (hits % ShadowEvery) == 0)
                    {
                        // 影子校验：真跑一次原版，Postfix 逐字比对；本次返回的仍是原版结果。
                        pendingInstance = __instance;
                        pendingEntry = st;
                        pendingShadow = true;
                        hasPending = true;
                        st.Ready = false;   // 影子跑完由 Postfix 恢复：原版若抛异常，下一次必须照原样再抛
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    st.Ready = true;
                    __result = st.Result;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingInstance = __instance;
                pendingEntry = st;
                pendingShadow = false;
                hasPending = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                if (missStreak < BackoffCap) missStreak++;
                skipUntilCall = callCounter + missStreak;
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9136", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 只读记账：不写 __result、不写宿主状态。
        private static void Postfix(WorldObject __instance, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!hasPending) return;
            hasPending = false;
            try
            {
                CachedState st = pendingEntry;
                pendingEntry = null;
                if (st == null || __instance == null || !ReferenceEquals(pendingInstance, __instance)) return;
                pendingInstance = null;

                if (pendingShadow)
                {
                    pendingShadow = false;
                    shadowChecks++;
                    if (string.Equals(st.Result, __result, StringComparison.Ordinal))
                    {
                        st.Ready = true;   // 影子一致：恢复该条记忆
                    }
                    else
                    {
                        // 键相同却串不同 ⇒ 键不完备：当场作废（只暴露、不改行为）。
                        st.Ready = false;
                        shadowMismatches++;
                    }
                    return;
                }

                if (__result == null) return;
                st.Result = __result;
                st.Epoch = memoEpoch;
                st.Ready = true;
                stores++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9136", e);
                fallbacks++;
            }
        }

        private static bool EqQuest(ref string slot, WorldObject w)
        {
            if (inQuestProbe) { keyFault = true; return false; }
            inQuestProbe = true;
            try
            {
                if (questProbe == null) questProbe = new StringBuilder(256);
                else questProbe.Length = 0;
                QuestUtility.AppendInspectStringsFromQuestParts(questProbe, w);
            }
            finally
            {
                inQuestProbe = false;
            }
            return EqSb(ref slot, questProbe);
        }

        private static bool EqSb(ref string slot, StringBuilder now)
        {
            int len = now == null ? 0 : now.Length;
            string cur = slot;
            bool same = (cur == null ? 0 : cur.Length) == len;
            if (same && len > 0)
            {
                for (int i = 0; i < len; i++)
                {
                    if (cur[i] != now[i]) { same = false; break; }
                }
            }
            if (!same) slot = len == 0 ? null : now.ToString();
            return same;
        }

        private static bool Eq(ref string slot, string now)
        {
            bool same = string.Equals(slot, now, StringComparison.Ordinal);
            slot = now;
            return same;
        }

        private static bool Eq(ref int slot, int now)
        {
            bool same = slot == now;
            slot = now;
            return same;
        }

        private static bool Eq(ref bool slot, bool now)
        {
            bool same = slot == now;
            slot = now;
            return same;
        }

        private static bool EqRef(ref object slot, object now)
        {
            bool same = ReferenceEquals(slot, now);
            slot = now;
            return same;
        }

        public static void Clear()
        {
            calls = hits = misses = stores = fallbacks = skipped = 0;
            shadowChecks = shadowMismatches = 0;
            callCounter = 0;
            skipUntilCall = 0;
            missStreak = 0;
            hasPending = false;
            pendingShadow = false;
            pendingInstance = null;
            pendingEntry = null;
            inQuestProbe = false;
            keyFault = false;
            memoEpoch++;   // 旧记忆整体作废（键含 epoch）
            if (State != null) { State.Hits = 0; State.Misses = 0; }
        }

        public static string Report()
        {
            if (State != null) { State.Hits = hits; State.Misses = misses; }
            return "G9136 进入=" + calls + "｜命中=" + hits + "｜未命中=" + misses + "｜写入=" + stores
                 + "｜退避跳过=" + skipped + "｜影子校验=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                 + "｜异常回落=" + fallbacks;
        }
    }
}
