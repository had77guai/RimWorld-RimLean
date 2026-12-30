// ============================================================================
// G9277 · 地板蚀刻提示文本整串记忆


//   调用形态   : ON_DEMAND / VC-RH-GIZMO_TOOLTIP_STRING_BUILD
//




//   方法体逐条指令核对：


//     已破译分支：DefaultInterpolatedStringHandler::.ctor(2,2) →

//       AppendFormatted<TaggedString> → AppendLiteral ": " →


//   字段引用（令牌解析到声明类型）：deciphered ×1（RimWorld.CompFloorEtchingRambling
//     的 public 实例 bool 字段，本 override 经继承读取）、direction ×1
//     （CompFloorEtching 的 private 实例 Rot4 字段）；无其他字段读取。
//   调用 7 处：handler .ctor ×1、Translator::Translate ×1、
//     AppendFormatted<TaggedString>（MethodSpec）×1、AppendLiteral ×1、
//     Rot4::ToStringHuman ×1、AppendFormatted ×1、ToStringAndClear ×1；



//     指纹分量由此决定）。Rot4 为 Verse 值类型，direction 字段签名即该类型。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 版本戳记忆 / Postfix 只读记账（两段都只读宿主、不写任何业务态）：
//     ① Prefix 原位重读指纹四分量（deciphered、direction、当前语言对象、
//        DevMode）；
//     ② 四分量与上次缓存完全相同 ⇒ 直接交出上次的整串并返回 false，跳过
//        整个方法体（未破译时缓存串即空串，命中同样返回 false；未命中时
//        由原版自己返回空串，两条路输出一致）；
//     ③ 未命中 ⇒ 返回 true 让原版跑，Postfix 在执行后复读四分量仍与 Prefix
//        时相同才把（指纹 → 整串）记下，不碰 __result。
//   记忆容器 ConditionalWeakTable<CompFloorEtching, CachedState>：按实例绑定、
//   随 GC 回收，不强持已卸载存档中的对象。
//
// ── 指纹完备性 ────────────────────────────────────────────────────────────────
//   原方法体读到的全部可变态只有 deciphered 与 direction 两个字段（Validate
//   以「字段引用集合恰为这两个字段」断言封口）；已破译分支的输出文本由
//   Translate 结果与 direction 的方向文本拼成，前者由当前语言与 DevMode
//   决定，故四分量构成完备失效源。语言项折对象身份（同一 LoadedLanguage
//   实例在运行期键值文本不变）。任一分量变化即重建，绝不给陈旧串。
//
// ── 严格等价性 ────────────────────────────────────────────────────────────────

//     逐字符等价，未破译分支的空串同理。
//   · RNG 零变化（方法体无随机调用，Validate 断言封口）；渲染顺序、主线程
//     时序不变；不写宿主任何字段、不参与存档。
//   · 异常一律 return true 交还原版；影子校验：每 32 次命中真跑一次原版并
//     逐字比对，不一致即当场作废该条记忆并计数（影子那次返回原版结果）。
//


//      一次（DevMode 为真时同样覆盖，且常态下也能跑到，校验不依赖开关）。
//   ② 安装形态走 Install(Harmony) 手动 Patch（由 Core 统一安装），不写
//      [HarmonyPatch] 目标特性；与属性形态等价，二选一不重复注册。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9277", "地板蚀刻提示文本整串记忆", 2, HostGen.V17)]
    public static class G9277
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号（726）；记录点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=四分量命中交串 / Miss=放行原版含指纹读失败与影子抽检；异常 catch 路不计）。
        private const int Slot = 723;
        public const string ContractId = "G9277.CompFloorEtching.TipStringMemo.v1";
        public const string ContractDescription =
            "承载 RimWorld.CompFloorEtching::CompTipStringExtra@0x06009DA3（当前 codeSize=78 / 指令 24 条 / 实例虚方法 / 0 形参 / 返回 string）。\n"
            + "改什么：地板蚀刻组件每次被检视取提示串都要构造插值处理器、查一次翻译字典、调用方向文本转换再拼串，未破译时直接返回空串。\n"
            + "怎么走：前缀原位重读（破译状态、方向、当前语言对象、DevMode）四分量与上次缓存比对，完全相同即交出上次的整串并跳过整个方法体；未命中则让原版跑、由后置补丁在复读指纹仍相同后记账；记忆按实例绑在弱表里，随对象回收。\n"
            + "严格等价：方法体读到的可变态只有破译状态与方向两个字段（校验以字段引用集合封口），输出文本的另一决定量即当前语言与 DevMode；命中串即原版产出的同一不可变字符串，方法体无随机调用。\n"
            + "安全阀：字段极性与类型、调用分类计数、分支与返回成对关系、随机调用为零任一条不符即不挂载；任何异常一律放行原版；每 32 次命中做一次影子校验，不一致即作废该条记忆。";

        // 影子校验频率：每 N 次命中真跑一次原版并比对（0 = 关闭）
        private const int ShadowEvery = 32;

        private static MethodInfo targetMethod;
        private static FieldInfo decipheredField;
        private static FieldInfo directionField;
        private static bool resolved;

        private static long hits;
        private static long misses;
        private static long stores;
        private static long guardedFallbacks;
        private static long shadowChecks;
        private static long shadowMismatches;
        private static long hitCounter;

        private static readonly ConditionalWeakTable<CompFloorEtching, CachedState> Memo =
            new ConditionalWeakTable<CompFloorEtching, CachedState>();

        private sealed class CachedState
        {
            public bool Ready;
            public bool Deciphered;
            public object Direction;
            public object Language;
            public bool DevMode;
            public string Text;
        }

        // Prefix 未命中（或影子抽查）时把指纹交给 Postfix，保证 Postfix
        // 不会把别的路径短路出来的结果当成自己的缓存写入。
        private sealed class PendingState
        {
            public bool Shadow;
            public bool Deciphered;
            public object Direction;
            public object Language;
            public bool DevMode;
            public string ExpectedText;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(CompFloorEtching), "CompTipStringExtra", Type.EmptyTypes);
                decipheredField = AccessTools.Field(typeof(CompFloorEtchingRambling), "deciphered");
                directionField = AccessTools.Field(typeof(CompFloorEtching), "direction");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9277", e);
                targetMethod = null;
                decipheredField = null;
                directionField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 安装走 Install(Harmony)，故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9277).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9277).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9277 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9277 原 CompFloorEtching::CompTipStringExtra() 未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.CompFloorEtching")
                return "G9277 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo tm = t as MethodInfo;
            if (tm == null)
                return "G9277 锚点不是方法";
            if (tm.IsStatic)
                return "G9277 目标方法应为实例方法（补丁须用 __instance）";
            if (!tm.IsVirtual)
                return "G9277 目标方法应为虚方法（override）";
            if (tm.ReturnType != typeof(string))
                return "G9277 目标方法返回类型不是 string";
            if (tm.GetParameters().Length != 0)
                return "G9277 目标方法应无参数";

            if (decipheredField == null || decipheredField.IsStatic)
                return "G9277 deciphered 字段缺失或为静态";
            if (decipheredField.FieldType != typeof(bool))
                return "G9277 deciphered 字段类型不是 bool（实际=" + (decipheredField.FieldType == null ? "null" : decipheredField.FieldType.FullName) + "）";
            if (directionField == null || directionField.IsStatic)
                return "G9277 direction 字段缺失或为静态";
            if (directionField.FieldType != typeof(Rot4))
                return "G9277 direction 字段类型不是 Verse.Rot4（实际=" + (directionField.FieldType == null ? "null" : directionField.FieldType.FullName) + "）";

            MethodInfo prefix = typeof(G9277).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null)
                return "G9277 Prefix 方法签名异常";
            MethodInfo postfix = typeof(G9277).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (postfix == null)
                return "G9277 Postfix 方法签名异常";
            return CheckTargetShape(tm);
        }

        // 自校准锚点：不硬编码历史行号与字节计数，而是断言方法体结构的
        // 等价关系（字段引用集合恰为指纹两字段、每个关键调用恰好一次、
        // 返回数 == 分支数 + 1、调用总数 == 已分类调用之和、无随机调用）。
        // 宿主一旦改写法（多读一个字段、多一个分支、引入随机数），这里就
        // Block 而不是静默给陈旧串。
        private static string CheckTargetShape(MethodInfo tm)
        {
            MethodBody body;
            try { body = tm.GetMethodBody(); }
            catch (Exception e) { return "G9277 读取目标方法体失败：" + e.GetType().Name; }
            if (body == null) return "G9277 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9277 目标方法 IL 为空";
            if (body.LocalVariables.Count != 1)
                return "G9277 目标方法局部变量数异常（" + body.LocalVariables.Count + "，期望 1 个插值处理器）";

            Dictionary<short, OpCode> map = OpcodeMap();
            if (map == null) return "G9277 运行时操作码表不可用";

            int pos = 0;
            int decRefs = 0, dirRefs = 0, otherFieldRefs = 0;
            int translateCalls = 0, humanCalls = 0, handlerCtor = 0;
            int appendFormatted = 0, appendLiteral = 0, toStringClear = 0;
            int totalCalls = 0, classifiedCalls = 0, randCalls = 0;
            int newobjs = 0, branches = 0, rets = 0;
            while (pos < il.Length)
            {
                int start = pos;
                OpCode op;
                if (!ReadOpcode(il, ref pos, out op, map))
                    return "G9277 目标方法 IL 操作码无法解码 @" + start;
                int operandPos = pos;
                int size = OperandSize(op, il, operandPos);
                if (size < 0 || operandPos + size > il.Length)
                    return "G9277 目标方法 IL 操作数越界 @" + start;

                if (op.OperandType == OperandType.InlineField)
                {
                    int token = BitConverter.ToInt32(il, operandPos);
                    FieldInfo field;
                    try { field = tm.Module.ResolveField(token); }
                    catch (Exception) { return "G9277 字段令牌无法解析 @" + start; }
                    if (field == null)
                        return "G9277 字段令牌解析为空 @" + start;
                    if (Same(field, decipheredField)) decRefs++;
                    else if (Same(field, directionField)) dirRefs++;
                    else otherFieldRefs++;
                }
                else if (op.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, operandPos);
                    MethodBase callee;
                    try { callee = tm.Module.ResolveMethod(token); }
                    catch (Exception) { return "G9277 调用令牌无法解析 @" + start; }
                    if (callee == null)
                        return "G9277 调用令牌解析为空 @" + start;
                    totalCalls++;
                    string decl = callee.DeclaringType == null ? "" : callee.DeclaringType.FullName;
                    if (callee.Name == "Translate" && decl == "Verse.Translator")
                    {
                        translateCalls++;
                        classifiedCalls++;
                    }
                    else if (callee.Name == "ToStringHuman" && decl == "Verse.Rot4")
                    {
                        humanCalls++;
                        classifiedCalls++;
                    }
                    else if (callee.Name == ".ctor" && callee.DeclaringType != null
                        && callee.DeclaringType.Name == "DefaultInterpolatedStringHandler")
                    {
                        handlerCtor++;
                        classifiedCalls++;
                    }
                    else if (callee.Name == "AppendFormatted")
                    {
                        appendFormatted++;
                        classifiedCalls++;
                    }
                    else if (callee.Name == "AppendLiteral")
                    {
                        appendLiteral++;
                        classifiedCalls++;
                    }
                    else if (callee.Name == "ToStringAndClear")
                    {
                        toStringClear++;
                        classifiedCalls++;
                    }
                    if (callee.Name != null && callee.Name.IndexOf("Rand", StringComparison.Ordinal) >= 0)
                        randCalls++;
                }

                if (op == OpCodes.Newobj) newobjs++;
                if (op == OpCodes.Ret) rets++;
                if (op.FlowControl == FlowControl.Branch || op.FlowControl == FlowControl.Cond_Branch) branches++;
                pos = operandPos + size;
            }
            if (pos != il.Length)
                return "G9277 目标方法 IL 未完整消费（pos=" + pos + " / len=" + il.Length + "）";

            if (decRefs != 1)
                return "G9277 deciphered 字段读取数异常（" + decRefs + "，等于指纹分量数期望 1）";
            if (dirRefs != 1)
                return "G9277 direction 字段读取数异常（" + dirRefs + "，等于指纹分量数期望 1）";
            if (otherFieldRefs != 0)
                return "G9277 目标方法读到指纹外字段（" + otherFieldRefs + "，期望 0：字段引用集合须恰为指纹两字段）";
            if (translateCalls != 1)
                return "G9277 Translator::Translate 调用数异常（" + translateCalls + "，期望 1）";
            if (humanCalls != 1)
                return "G9277 Rot4::ToStringHuman 调用数异常（" + humanCalls + "，期望 1）";
            if (handlerCtor != 1)
                return "G9277 插值处理器构造数异常（" + handlerCtor + "，期望 1）";
            if (appendFormatted != 2)
                return "G9277 AppendFormatted 调用数异常（" + appendFormatted + "，期望 2）";
            if (appendLiteral != 1)
                return "G9277 AppendLiteral 调用数异常（" + appendLiteral + "，期望 1）";
            if (toStringClear != 1)
                return "G9277 ToStringAndClear 调用数异常（" + toStringClear + "，期望 1）";
            if (totalCalls != classifiedCalls)
                return "G9277 目标方法出现未分类调用（total=" + totalCalls + " / classified=" + classifiedCalls + "，期望每个调用都归类）";
            if (randCalls != 0)
                return "G9277 目标方法出现随机调用（" + randCalls + "，期望 0：缓存须零 RNG 变化）";
            if (newobjs != 0)
                return "G9277 目标方法出现 newobj（" + newobjs + "，期望 0）";
            if (branches != 1 || rets != branches + 1)
                return "G9277 分支/返回成对关系异常（branches=" + branches + " / rets=" + rets + "，期望 1 个守卫分支与 branches+1 个返回）";
            return null;
        }

        private static bool Same(FieldInfo a, FieldInfo b)
        {
            return a != null && b != null && a.Name == b.Name && a.DeclaringType == b.DeclaringType;
        }

        private static Dictionary<short, OpCode> opcodeMap;

        private static Dictionary<short, OpCode> OpcodeMap()
        {
            if (opcodeMap != null) return opcodeMap;
            try
            {
                Dictionary<short, OpCode> map = new Dictionary<short, OpCode>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (f.FieldType != typeof(OpCode)) continue;
                    OpCode op = (OpCode)f.GetValue(null);
                    map[op.Value] = op;
                }
                opcodeMap = map;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9277", e);
                opcodeMap = null;
            }
            return opcodeMap;
        }

        private static bool ReadOpcode(byte[] il, ref int pos, out OpCode op, Dictionary<short, OpCode> map)
        {
            op = default(OpCode);
            if (pos >= il.Length) return false;
            byte b = il[pos];
            if (b == 0xFE)
            {
                if (pos + 1 >= il.Length) return false;
                if (!map.TryGetValue((short)(0xFE00 | il[pos + 1]), out op)) return false;
                pos += 2;
                return true;
            }
            if (!map.TryGetValue((short)b, out op)) return false;
            pos += 1;
            return true;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, pos);
                    if (n < 0 || n > (il.Length - pos - 4) / 4) return -1;
                    return 4 + 4 * n;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                default: return 4;
            }
        }

        private static bool ReadFingerprint(CompFloorEtching instance,
            out bool deciphered, out object direction, out object language, out bool devMode)
        {
            deciphered = false;
            direction = null;
            language = null;
            devMode = false;
            if (instance == null || decipheredField == null || directionField == null) return false;
            deciphered = (bool)decipheredField.GetValue(instance);
            direction = directionField.GetValue(instance);
            language = LanguageDatabase.activeLanguage;
            devMode = Prefs.DevMode;
            return true;
        }

        private static bool Match(CachedState cached, bool deciphered, object direction, object language, bool devMode)
        {
            return cached != null && cached.Ready
                && cached.Deciphered == deciphered
                && Object.Equals(cached.Direction, direction)
                && Object.ReferenceEquals(cached.Language, language)
                && cached.DevMode == devMode;
        }

        private static bool Match(PendingState pending, bool deciphered, object direction, object language, bool devMode)
        {
            return pending != null
                && pending.Deciphered == deciphered
                && Object.Equals(pending.Direction, direction)
                && Object.ReferenceEquals(pending.Language, language)
                && pending.DevMode == devMode;
        }

        // 实例靶：必须用 __instance。__state 只在「未命中、原体将要执行」或
        // 「影子抽查」时非空，Postfix 因此不会误记别的路径的结果。
        private static bool Prefix(CompFloorEtching __instance, ref string __result, ref PendingState __state)
        {
            __state = null;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                bool deciphered;
                object direction;
                object language;
                bool devMode;
                if (!ReadFingerprint(__instance, out deciphered, out direction, out language, out devMode))
                { if (meter) ModuleProbe.Miss(Slot); return true; }

                CachedState cached;
                bool hit = Memo.TryGetValue(__instance, out cached)
                    && Match(cached, deciphered, direction, language, devMode);
                if (hit)
                {
                    hitCounter++;
                    if (ShadowEvery > 0 && hitCounter % ShadowEvery == 0)
                    {
                        __state = new PendingState
                        {
                            Shadow = true,
                            Deciphered = deciphered,
                            Direction = direction,
                            Language = language,
                            DevMode = devMode,
                            ExpectedText = cached.Text,
                        };
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    __result = cached.Text;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                __state = new PendingState
                {
                    Shadow = false,
                    Deciphered = deciphered,
                    Direction = direction,
                    Language = language,
                    DevMode = devMode,
                    ExpectedText = null,
                };
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9277", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        private static void Postfix(CompFloorEtching __instance, string __result, PendingState __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state == null || __instance == null) return;
            if (State == null || !State.Active) return;
            try
            {
                bool deciphered;
                object direction;
                object language;
                bool devMode;
                if (!ReadFingerprint(__instance, out deciphered, out direction, out language, out devMode))
                    return;
                // 指纹在原生执行期间若有任何变化，本次结果不能挂在这个键下。
                if (!Match(__state, deciphered, direction, language, devMode)) return;

                if (__state.Shadow)
                {
                    shadowChecks++;
                    if (!String.Equals(__result, __state.ExpectedText, StringComparison.Ordinal))
                    {
                        Memo.Remove(__instance);
                        shadowMismatches++;
                    }
                    return;
                }

                if (__result == null) return;
                CachedState entry;
                if (!Memo.TryGetValue(__instance, out entry) || entry == null)
                {
                    entry = new CachedState();
                    Memo.Add(__instance, entry);
                }
                entry.Deciphered = deciphered;
                entry.Direction = direction;
                entry.Language = language;
                entry.DevMode = devMode;
                entry.Text = __result;
                entry.Ready = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9277", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9277 hits=" + hits + " misses=" + misses + " stores=" + stores
                + " fallbacks=" + guardedFallbacks
                + " shadowChecks=" + shadowChecks + " shadowMismatches=" + shadowMismatches
                + " active=" + (State != null && State.Active) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
