// ============================================================================
// G9062 · RimWorld.CompOrbitalScanner::ReceiveSignal() 提示串构造的单块 IL 替换
//   S1_P034（Tier_S1_Fast）· 原批 Batch_06 [062/174] · 频率 WARM_TICK


//


//   RimWorld.CompOrbitalScanner::ReceiveSignal()


//     局部变量 2 个：[0] Verse.IntRange  [1] System.Runtime.CompilerServices.DefaultInterpolatedStringHandler








//     7: 0018 add








































//     Messages.Message($"{ Key1.Translate() } ( { Key2.Translate(TicksUntilLocated.ToStringTicksToPeriod()) } ).",

//
// ---- 成本本体 -------------------------------------------------------------

//   两次 Translate 查表、两次 AppendFormatted<TaggedString> 逐字符拷入、ToStringAndClear 再复制出
//   一份新串并把缓冲归还。其中 "MessageOrbitalSignalDetected" 的译文只随语言变化，却每次信号都重查。

//

//   Prefix 只能在原体之前/之后动手，无法只替换方法体内的一段；整方法跳过（return false）则必须
//   自建 locateSignalTick 写入与消息发送，而 locateSignalTick 是 private 实例字段、

//   全得走反射（MethodInfo.Invoke 每次分配 object[] 并装箱 int），成本远超被消除的那一段，
//   且 locateSignalTick 的 Rand 取值段一旦由我重放就有 Rand 序列风险。


//
// ---- 严格等价性 -----------------------------------------------------------

//   2. 文本：原路径按序 AppendFormatted(first) / AppendLiteral(" (") / AppendFormatted(second)
//      / AppendLiteral(").")；Verse.TaggedString 未实现 IFormattable（当前 InterfaceImpl 无该行），
//      故 AppendFormatted<TaggedString>(v) 等价 v.ToString()；文本仍是同一批字符按同一顺序拼接。


//   4. Rand：IntRange::get_RandomInRange 调用点、次数、与 TicksGame 的先后次序均未改动。
//   5. 存档/线程：不写任何 Scribe 字段、只在主线程（WorldComponentTick）。
//   6. 异常：任何异常 catch 后交还原指令列表，且不返回半改结果。
//
// ---- 失效源 ---------------------------------------------------------------
//   缓存键 = LanguageDatabase.activeLanguage 实例引用；语言切换即重建（与 G9054/G9059 同一规则）。
//   已知残差（如实声明）：若语言在同一 LoadedLanguage 实例上原地重载，缓存不会自动失效；
//   另有 16 次上限的影子比对（缓存值与实时 Translate 逐值比对）把这种情况记进 Report 的影差计数。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9062", "轨道扫描器信号提示：缓存静态译文并消去插值处理器", 1, HostGen.V17)]
    public static class G9062
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（701）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 700;

        public const string ContractId =
            "G9062.VC-RH-LETTER_EVENT_TEXT_FORMAT.orbital-receive-signal-text-cache.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.CompOrbitalScanner::ReceiveSignal@0x0600A195"
            + "（1.7 实测：实例方法 / 无参数 / 返回 void / codeSize=148 / 45 条指令 / maxstack 8 / 局部 2 个）。"
            + "消除的成本：每次收到信号都重新构造轨道信号提示串——插值处理器 ctor 从 ArrayPool 租缓冲、"
            + "两次 Translate 查表（其中静态键的译文只随语言变）、两次 AppendFormatted<TaggedString> 逐字符拷贝、"
            + "ToStringAndClear 再复制出一份新串并归还缓冲。"
            + "做法：转译器把指令表 [9..37] 这 29 条提示串构造指令整块替换为「保留原 [22..29] 的取剩余时间计算段"
            + " + call G9062.BuildMessage(string)」，提示串由 BuildMessage 用与原文相同的表达式拼出，"
            + "静态键译文按 LanguageDatabase.activeLanguage 实例缓存、换语言即重建。"
            + "行为严格等价依据：替换块前空栈、后压一个 string，与块内净零一致，块内无分支/无标签/无异常块；"
            + "locateSignalTick 的 TicksGame + RandomInRange 段与 Messages::Message 段一字未动（Rand 调用点与序列不变）；"
            + "TaggedString 未实现 IFormattable ⇒ AppendFormatted<TaggedString> 等价于 ToString，拼接结果逐字符相同；"
            + "第二段仍走原扩展方法 Translate(string, NamedArgument)（显式强转 NamedArgument，防重载漂移）。"
            + "失效源：activeLanguage 实例变更即重建；另有 16 次上限的影子比对记入影差计数。"
            + "安全阀：锚点不唯一、形状不符、带标签或异常块、补丁体抛异常时一律原样放行指令流；"
            + "运行期缓存逻辑出错则回落逐字原表达式（原表达式自身抛异常时照原样抛出，不吞）。"
            + "部分覆盖自审：只消提示串构造这一段；Messages::Message 本体、GenDate 格式化、IntRange 取值未消。"
            + "触发条件：轨道扫描器收到信号时（WorldComponentTick 驱动）。";

        // ── 实读锚点（宿主换代或改版即失配，Validate 转 BLOCKED）──
        private const int TargetCodeSize = 148;
        private const int TargetInsns = 45;
        private const int BlockStart = 9;    
        private const int BlockLength = 29;  
        private const int HeadRel = 0;      
        private const int HeadLength = 13;   
        private const int TailRel = 21;      
        private const int TailLength = 8;    
        private const int ShadowLimit = 16;  // 影子比对次数上限（有界，不随游玩时长增长）

        private const string KeyFirst = "MessageOrbitalSignalDetected";
        private const string LiteralGap = " (";
        private const string KeySecond = "OrbitalScannerCompletesIn";
        private const string LiteralTail = ").";
        private const string HandlerName = "DefaultInterpolatedStringHandler";

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static Type compType;
        private static MethodInfo targetMethod;
        private static MethodInfo translateString;
        private static MethodInfo translateNamedArg;
        private static MethodInfo opImplicitNamedArg;
        private static MethodInfo getTicksUntilLocated;
        private static MethodInfo toStringTicksToPeriod;
        private static MethodInfo buildMessage;
        private static bool resolved;

        // ── 静态译文缓存（纯派生文本，不跨存档语义）─────────────────────────
        private static TaggedString cachedFirst;
        private static LoadedLanguage cachedLang;
        private static bool cachedValid;

        // ── 真实运行时读数（Report）─────────────────────────────────────────
        private static long hits;
        private static long rewrites;
        private static long passthru;
        private static long guardedFallbacks;
        private static long cacheHits;
        private static long cacheRebuilds;
        private static long shadowChecks;
        private static long shadowMismatch;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径上重试反射
            try
            {
                compType = AccessTools.TypeByName("RimWorld.CompOrbitalScanner");
                if (compType == null) return;
                targetMethod = AccessTools.Method(compType, "ReceiveSignal", Type.EmptyTypes);
                translateString = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                Type tfs = AccessTools.TypeByName("Verse.TranslatorFormattedStringExtensions");
                if (tfs != null)
                    translateNamedArg = AccessTools.Method(tfs, "Translate", new Type[] { typeof(string), typeof(NamedArgument) });
                opImplicitNamedArg = AccessTools.Method(typeof(NamedArgument), "op_Implicit", new Type[] { typeof(string) });
                getTicksUntilLocated = AccessTools.Method(compType, "get_TicksUntilLocated", Type.EmptyTypes);
                toStringTicksToPeriod = AccessTools.Method(typeof(GenDate), "ToStringTicksToPeriod",
                    new Type[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
                buildMessage = AccessTools.Method(typeof(G9062), "BuildMessage", new Type[] { typeof(string) });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                translateString = null;
                translateNamedArg = null;
                opImplicitNamedArg = null;
                getTicksUntilLocated = null;
                toStringTicksToPeriod = null;
                buildMessage = null;
                if (State != null) State.Reason = "G9062 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G9062), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        // =====================================================================
        // 单块 IL 替换：
        //   删 [at+9 .. at+21]（处理器 ctor、第一段格式化、字面量、第二键）
        
        
        // =====================================================================
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = null;
            try
            {
                body = new List<CodeInstruction>(instructions);
                Resolve();
                if (State != null && State.Blocked) { passthru++; return body; }
                if (buildMessage == null || translateString == null || translateNamedArg == null)
                { passthru++; return body; }

                int at = -1;
                int found = 0;
                for (int i = 0; i + BlockLength <= body.Count; i++)
                {
                    if (!MatchAt(body, i)) continue;
                    found++;
                    at = i;
                }
                if (found != 1 || at != BlockStart) { passthru++; return body; }

                // 在副本上改：body 保持原样，异常时可直接交还
                List<CodeInstruction> result = new List<CodeInstruction>(body);
                
                result.RemoveRange(at + TailRel, TailLength);
                result.Insert(at + TailRel, new CodeInstruction(OpCodes.Call, buildMessage));
                
                result.RemoveRange(at + HeadRel, HeadLength);

                rewrites++;
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9062", e);
                guardedFallbacks++;
                return body != null ? (IEnumerable<CodeInstruction>)body : instructions; // body 从未被改动
            }
        }

        
        private static bool MatchAt(List<CodeInstruction> body, int at)
        {
            if (body == null || at < 0 || at + BlockLength > body.Count) return false;
            for (int k = 0; k < BlockLength; k++)
                if (HasLabelsOrBlocks(body[at + k])) return false;

            if (!IsLocal(body[at + 0], 1) || body[at + 0].opcode != OpCodes.Ldloca_S) return false;
            if (body[at + 1].opcode != OpCodes.Ldc_I4_4) return false;
            if (body[at + 2].opcode != OpCodes.Ldc_I4_2) return false;
            if (!IsCallNamed(body[at + 3].operand, ".ctor", HandlerName)) return false;
            if (!IsLocal(body[at + 4], 1) || body[at + 4].opcode != OpCodes.Ldloca_S) return false;
            if (!IsLdstr(body[at + 5], KeyFirst)) return false;
            if (!IsCall(body[at + 6].operand, translateString)) return false;
            if (!IsCallNamed(body[at + 7].operand, "AppendFormatted", HandlerName)) return false;
            if (!IsLocal(body[at + 8], 1) || body[at + 8].opcode != OpCodes.Ldloca_S) return false;
            if (!IsLdstr(body[at + 9], LiteralGap)) return false;
            if (!IsCallNamed(body[at + 10].operand, "AppendLiteral", HandlerName)) return false;
            if (!IsLocal(body[at + 11], 1) || body[at + 11].opcode != OpCodes.Ldloca_S) return false;
            if (!IsLdstr(body[at + 12], KeySecond)) return false;
            if (body[at + 13].opcode != OpCodes.Ldarg_0) return false;
            if (!IsCall(body[at + 14].operand, getTicksUntilLocated)) return false;
            if (body[at + 15].opcode != OpCodes.Ldc_I4_1) return false;
            if (body[at + 16].opcode != OpCodes.Ldc_I4_0) return false;
            if (body[at + 17].opcode != OpCodes.Ldc_I4_1) return false;
            if (body[at + 18].opcode != OpCodes.Ldc_I4_1) return false;
            if (body[at + 19].opcode != OpCodes.Ldc_I4_0) return false;
            if (!IsCall(body[at + 20].operand, toStringTicksToPeriod)) return false;
            if (!IsCall(body[at + 21].operand, opImplicitNamedArg)) return false;
            if (!IsCall(body[at + 22].operand, translateNamedArg)) return false;
            if (!IsCallNamed(body[at + 23].operand, "AppendFormatted", HandlerName)) return false;
            if (!IsLocal(body[at + 24], 1) || body[at + 24].opcode != OpCodes.Ldloca_S) return false;
            if (!IsLdstr(body[at + 25], LiteralTail)) return false;
            if (!IsCallNamed(body[at + 26].operand, "AppendLiteral", HandlerName)) return false;
            if (!IsLocal(body[at + 27], 1) || body[at + 27].opcode != OpCodes.Ldloca_S) return false;
            if (!IsCallNamed(body[at + 28].operand, "ToStringAndClear", HandlerName)) return false;
            return true;
        }

        private static bool HasLabelsOrBlocks(CodeInstruction c)
        {
            if (c == null) return true;
            if (c.labels != null && c.labels.Count > 0) return true;
            if (c.blocks != null && c.blocks.Count > 0) return true;
            return false;
        }

        private static int LocalIndex(object op)
        {
            LocalBuilder lb = op as LocalBuilder;
            if (lb != null) return lb.LocalIndex;
            if (op is int) return (int)op;
            if (op is byte) return (int)(byte)op;
            if (op is short) return (int)(short)op;
            return -1;
        }

        // 操作数为 null = 该解码器未给局部操作数（Validate 侧用 S062IlScan 时如此），此时不据此项否决；
        // 转译器侧操作数非 null，逐字比对生效。
        private static bool IsLocal(CodeInstruction c, int want)
        {
            if (c == null) return false;
            object op = c.operand;
            if (op == null) return true;
            return LocalIndex(op) == want;
        }

        private static bool IsLdstr(CodeInstruction c, string want)
        {
            if (c == null || c.opcode != OpCodes.Ldstr) return false;
            string s = c.operand as string;
            return s != null && s == want;
        }

        private static bool IsCall(object operand, MethodInfo expected)
        {
            MethodBase mb = operand as MethodBase;
            return mb != null && expected != null && SameMethod(mb, expected);
        }

        private static bool IsCallNamed(object operand, string name, string declTypeName)
        {
            MethodBase mb = operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            return S062IlScan.TypeIs(mb.DeclaringType, declTypeName);
        }

        // 按名字 + 声明类型名 + 形参数比对：IL 里的被调者可能是 MemberRef / MethodSpec，
        // 其 MetadataToken 与 MethodInfo 的 MethodDef token 不在同一编号空间，绝不比裸数值。
        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            Type da = a.DeclaringType;
            Type db = b.DeclaringType;
            if (da == null || db == null) return false;
            if (da.Name != db.Name) return false;
            return a.GetParameters().Length == b.GetParameters().Length;
        }

        // 提示串构造：与原文同一批表达式，只是静态键译文来自缓存。
        public static string BuildMessage(string ticksUntilLocated)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            hits++;
            try
            {
                TaggedString first = FirstText();
                
                TaggedString second = TranslatorFormattedStringExtensions.Translate(KeySecond, (NamedArgument)ticksUntilLocated);
                if (meter) ModuleProbe.Hit(Slot);
                return first.ToString() + LiteralGap + second.ToString() + LiteralTail;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9062", e);
                // 缓存逻辑出错 ⇒ 回落逐字原表达式；原表达式自身抛异常时照原样抛出（不吞异常）
                guardedFallbacks++;
                return Translator.Translate(KeyFirst).ToString() + LiteralGap
                     + TranslatorFormattedStringExtensions.Translate(KeySecond, (NamedArgument)ticksUntilLocated).ToString()
                     + LiteralTail;
            }
        }

        private static TaggedString FirstText()
        {
            LoadedLanguage lang = LanguageDatabase.activeLanguage;
            if (!cachedValid || !ReferenceEquals(lang, cachedLang))
            {
                cachedFirst = Translator.Translate(KeyFirst);
                cachedLang = lang;
                cachedValid = true;
                cacheRebuilds++;
            }
            else
            {
                cacheHits++;
            }
            if (shadowChecks < ShadowLimit)
            {
                shadowChecks++;
                if (Translator.Translate(KeyFirst).ToString() != cachedFirst.ToString()) shadowMismatch++;
            }
            return cachedFirst;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9062 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (compType == null)
                return "G9062 目标类型缺失：RimWorld.CompOrbitalScanner";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9062 目标方法缺失：CompOrbitalScanner::ReceiveSignal()";
            if (t.DeclaringType != compType)
                return "G9062 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9062 目标极性错误：1.7 实测 ReceiveSignal 为实例方法（mdStatic=False）";
            if (t.ReturnType != typeof(void))
                return "G9062 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";
            if (t.GetParameters().Length != 0)
                return "G9062 目标签名异常：1.7 实测 ReceiveSignal 无参数";

            if (translateString == null) return "G9062 反射成员缺失：Translator::Translate(string)";
            if (translateNamedArg == null) return "G9062 反射成员缺失：TranslatorFormattedStringExtensions::Translate(string, NamedArgument)";
            if (opImplicitNamedArg == null) return "G9062 反射成员缺失：NamedArgument::op_Implicit(string)";
            if (getTicksUntilLocated == null) return "G9062 反射成员缺失：CompOrbitalScanner::get_TicksUntilLocated()";
            if (toStringTicksToPeriod == null) return "G9062 反射成员缺失：GenDate::ToStringTicksToPeriod(int,bool,bool,bool,bool,bool)";
            // 极性（实读）：Translate 系列 / op_Implicit / GenDate 均为静态；TicksUntilLocated 是实例 getter
            if (!translateString.IsStatic) return "G9062 Translator::Translate(string) 极性错误：1.7 实测为静态";
            if (!translateNamedArg.IsStatic) return "G9062 Translate(string,NamedArgument) 极性错误：1.7 实测为静态";
            if (!opImplicitNamedArg.IsStatic) return "G9062 NamedArgument::op_Implicit(string) 极性错误：1.7 实测为静态";
            if (!toStringTicksToPeriod.IsStatic) return "G9062 GenDate::ToStringTicksToPeriod 极性错误：1.7 实测为静态";
            if (getTicksUntilLocated.IsStatic) return "G9062 get_TicksUntilLocated 极性错误：1.7 实测为实例 getter（mdStatic=False）";
            MethodInfo bm = buildMessage;
            if (bm == null) return "G9062 内部辅助缺失：BuildMessage(string)";
            if (!bm.IsStatic) return "G9062 BuildMessage 必须为静态方法";
            if (bm.ReturnType != typeof(string)) return "G9062 BuildMessage 返回类型异常：" + bm.ReturnType.FullName;

            MethodInfo tr = AccessTools.Method(typeof(G9062), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9062 Transpiler 方法签名异常";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9062 锚点：ReceiveSignal codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9062 锚点：ReceiveSignal 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            if (S062IlScan.CountLdstr(t, KeyFirst) != 1) return "G9062 锚点：字面量 " + KeyFirst + " 命中数异常";
            if (S062IlScan.CountLdstr(t, LiteralGap) != 1) return "G9062 锚点：字面量 " + LiteralGap + " 命中数异常";
            if (S062IlScan.CountLdstr(t, KeySecond) != 1) return "G9062 锚点：字面量 " + KeySecond + " 命中数异常";
            if (S062IlScan.CountLdstr(t, LiteralTail) != 1) return "G9062 锚点：字面量 " + LiteralTail + " 命中数异常";
            if (S062IlScan.CountCall(t, "Translate", "Translator") != 1) return "G9062 锚点：Translator::Translate(string) 命中数异常";
            if (S062IlScan.CountCall(t, "Translate", "TranslatorFormattedStringExtensions") != 1) return "G9062 锚点：Translate(string,NamedArgument) 命中数异常";
            if (S062IlScan.CountCall(t, "AppendFormatted", HandlerName) != 2) return "G9062 锚点：AppendFormatted<T> 命中数异常";
            if (S062IlScan.CountCall(t, "AppendLiteral", HandlerName) != 2) return "G9062 锚点：AppendLiteral 命中数异常";
            if (S062IlScan.CountCall(t, "ToStringAndClear", HandlerName) != 1) return "G9062 锚点：ToStringAndClear 命中数异常";
            if (S062IlScan.CountCall(t, "get_TicksUntilLocated", "CompOrbitalScanner") != 1) return "G9062 锚点：get_TicksUntilLocated 命中数异常";
            if (S062IlScan.CountCall(t, "ToStringTicksToPeriod", "GenDate") != 1) return "G9062 锚点：GenDate::ToStringTicksToPeriod 命中数异常";
            if (S062IlScan.CountCall(t, "get_RandomInRange", "IntRange") != 1) return "G9062 锚点：IntRange::get_RandomInRange 命中数异常";
            if (S062IlScan.CountCall(t, "get_TicksGame", "TickManager") != 1) return "G9062 锚点：TickManager::get_TicksGame 命中数异常";
            if (S062IlScan.CountCall(t, "Message", "Messages") != 1) return "G9062 锚点：Messages::Message 命中数异常";
            if (S062IlScan.CountField(t, "locateSignalTick", "CompOrbitalScanner") != 1) return "G9062 锚点：locateSignalTick 写入点异常";

            // ── 结构锚点：目标块必须唯一且恰在 BlockStart ────────────────
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9062 锚点：ReceiveSignal IL 解码失败（" + derr + "）";
            List<CodeInstruction> asCi = new List<CodeInstruction>(decoded.Count);
            for (int i = 0; i < decoded.Count; i++) asCi.Add(new CodeInstruction(decoded[i].Op, decoded[i].Operand));
            int at = -1;
            int found = 0;
            for (int i = 0; i + BlockLength <= asCi.Count; i++)
            {
                if (!MatchAt(asCi, i)) continue;
                found++;
                at = i;
            }
            if (found != 1)
                return "G9062 锚点：目标块命中=" + found + "，要求 1";
            if (at != BlockStart)
                return "G9062 锚点：目标块起点=" + at + "，1.7 实测 " + BlockStart;

            // ── 负对照：判据必须能 fail，否则是恒真闸 ─────────────────────
            if (AccessTools.Method(compType, "ReceiveSignalX", Type.EmptyTypes) != null)
                return "G9062 负对照失守：编造方法 ReceiveSignalX 竟然存在（判据空转）";
            if (AccessTools.Field(compType, "locateSignalTickX") != null)
                return "G9062 负对照失守：编造字段 locateSignalTickX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            rewrites = 0;
            passthru = 0;
            guardedFallbacks = 0;
            cacheHits = 0;
            cacheRebuilds = 0;
            shadowChecks = 0;
            shadowMismatch = 0;
            cachedValid = false;
            cachedLang = null;
            cachedFirst = default(TaggedString);
        }

        public static string Report()
        {
            return "G9062 hits=" + hits + " fallbacks=" + guardedFallbacks
                + " rewrites=" + rewrites + " passthru=" + passthru
                + " textCacheHit=" + cacheHits + " textCacheRebuild=" + cacheRebuilds
                + " shadowChecked=" + shadowChecks + " shadowMismatch=" + shadowMismatch;
        }
    }
}
