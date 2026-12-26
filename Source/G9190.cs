// ============================================================================




//   两处标签构造喂探针开始调用; 另有一处喂错误日志的插值串不在门控面, 本模块不动.

//   helper 先按当前程序集 DeepProfiler.Start 的门读 enabled 与 LogVerbose, 门假直接返回 null
//   (门假时被调方立即返回、从不读标签), 门真用同一处理器参数与同一追加序列重建逐字相同的串.
//   被调方调用点、随机种子调用、生成步遍历与派发序一字不动.
// 安全阀: 任一站位命中数不为 1 / 成员解析失败 / 任何异常 => 交回 pristine 快照 (IL.Copy, 从未改写).
// D0 cat5: Move 只改工作副本 src, 失败路径绝不交回已迁移 labels/blocks 的别名流.
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G9190", "星球层探针标签的开关前求值消除", 3, HostGen.V17)]
    public static class G9190
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(853)，四槽打点见BuildLayerLabel/BuildStepLabel（Transpiler 注入的运行时被调体，无 Fallback 分支）（Probe.S2SlotsReady 门控）。
        private const int Slot = 852;
        public const string ContractId = "G9190.WorldGenerator.GeneratePlanetLayer.deepprofiler-label-gate.v1";
        public const string ContractDescription =
            "覆盖 Assembly-CSharp::RimWorld.Planet.WorldGenerator::GeneratePlanetLayer(PlanetLayer,string,int)@0x0600DFB4 的两处 DeepProfiler.Start 标签构造：" +
            "把 DefaultInterpolatedStringHandler 的构造 + AppendLiteral + AppendFormatted + ToStringAndClear 重定向到托管 helper；" +
            "helper 先读 DeepProfiler.enabled && Prefs.LogVerbose，为假直接返回 null（Start 在门为假时首件事就是 return、从不读 label，故 null 与真串在 Start 内不可区分），" +
            "为真则用同一 handler、同一 literalLength、同一 Append 序列重建逐字相同的标签串。" +
            "不改 DeepProfiler.Start 调用点、不改 Rand.set_Seed、不改 GenStepsInOrder 遍历与 GenStep 派发序；" +
            "Error 标签喂 Log.Error，不门控（门控会改变日志内容、不等价）。" +
            "锚点不唯一 / 成员解析失败 / 任何异常一律原样放行（安全 NOP）。";

        private static MethodInfo targetMethod;
        private static ConstructorInfo handlerCtor;
        private static MethodInfo appendLiteral;
        private static MethodInfo toStringAndClear;
        private static MethodInfo appendFormattedLayer;
        private static MethodInfo appendFormattedStep;
        private static MethodInfo listGetItem;
        private static MethodInfo startMethod;
        private static MethodInfo logErrorMethod;
        private static FieldInfo enabledField;
        private static MethodInfo logVerboseGetter;
        private static MethodInfo buildLayerLabel;
        private static MethodInfo buildStepLabel;
        private static bool resolved;

        private static long anchored;
        private static long passthroughs;
        private static long gatedSkips;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(WorldGenerator), "GeneratePlanetLayer",
                new Type[] { typeof(PlanetLayer), typeof(string), typeof(int) });
            handlerCtor = AccessTools.Constructor(typeof(DefaultInterpolatedStringHandler), new Type[] { typeof(int), typeof(int) });
            appendLiteral = AccessTools.Method(typeof(DefaultInterpolatedStringHandler), "AppendLiteral", new Type[] { typeof(string) });
            toStringAndClear = AccessTools.Method(typeof(DefaultInterpolatedStringHandler), "ToStringAndClear", Type.EmptyTypes);
            appendFormattedLayer = AppendFormattedOf(typeof(PlanetLayer));
            appendFormattedStep = AppendFormattedOf(typeof(WorldGenStepDef));
            listGetItem = AccessTools.Method(typeof(List<WorldGenStepDef>), "get_Item", new Type[] { typeof(int) });
            startMethod = AccessTools.Method(typeof(DeepProfiler), "Start", new Type[] { typeof(string) });
            logErrorMethod = AccessTools.Method(typeof(Log), "Error", new Type[] { typeof(string) });
            enabledField = AccessTools.Field(typeof(DeepProfiler), "enabled");
            logVerboseGetter = AccessTools.PropertyGetter(typeof(Prefs), "LogVerbose");
            buildLayerLabel = typeof(G9190).GetMethod("BuildLayerLabel",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null,
                new Type[] { typeof(PlanetLayer) }, null);
            buildStepLabel = typeof(G9190).GetMethod("BuildStepLabel",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null,
                new Type[] { typeof(WorldGenStepDef) }, null);
        }

        // 按签名（单泛型参数且形参就是该泛型参数）解析 AppendFormatted<T>，不按重载顺序猜。
        private static MethodInfo AppendFormattedOf(Type arg)
        {
            foreach (MethodInfo mi in typeof(DefaultInterpolatedStringHandler).GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (mi.Name != "AppendFormatted" || !mi.IsGenericMethodDefinition) continue;
                Type[] ga = mi.GetGenericArguments();
                ParameterInfo[] ps = mi.GetParameters();
                if (ga.Length == 1 && ps.Length == 1 && ps[0].ParameterType == ga[0])
                    return mi.MakeGenericMethod(arg);
            }
            return null;
        }

        private static MethodInfo TranspilerMethod()
        {
            return typeof(G9190).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = TranspilerMethod();
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9190 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9190 目标方法缺失";
            if (!targetMethod.IsStatic) return "G9190 目标应为静态方法（当前程序集实读 mdStatic=True）";
            if (targetMethod.ReturnType != typeof(void)) return "G9190 目标返回类型应为 void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 3
                || ps[0].ParameterType != typeof(PlanetLayer)
                || ps[1].ParameterType != typeof(string)
                || ps[2].ParameterType != typeof(int))
                return "G9190 形参签名不符";
            if (enabledField == null || !enabledField.IsStatic || enabledField.FieldType != typeof(bool))
                return "G9190 DeepProfiler.enabled 字段形态不符（须 static bool）";
            if (logVerboseGetter == null || !logVerboseGetter.IsStatic)
                return "G9190 Prefs.LogVerbose 取值器形态不符（须 static）";
            if (handlerCtor == null || appendLiteral == null || toStringAndClear == null
                || appendFormattedLayer == null || appendFormattedStep == null
                || listGetItem == null || startMethod == null || logErrorMethod == null)
                return "G9190 被调成员解析失败";
            if (buildLayerLabel == null || buildStepLabel == null)
                return "G9190 托管 helper 解析失败";
            MethodInfo tr = TranspilerMethod();
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9190 Transpiler 方法缺失或签名异常";

            MethodBody mb = targetMethod.GetMethodBody();
            byte[] il = mb == null ? null : mb.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9190 目标方法体不可读";

            // 自校准机体不变式：不写死历史计数，只断言方法体自身的守恒关系。
            
            //   ToStringAndClear 数 == Start 数 + Log.Error 数（清除后的串只喂这两者）
            
            List<int> starts = FindTokenOffsets(il, startMethod);
            List<int> clears = FindTokenOffsets(il, toStringAndClear);
            List<int> errors = FindTokenOffsets(il, logErrorMethod);
            List<int> ctorCalls = FindTokenOffsets(il, handlerCtor, 0x28);
            List<int> ctorNews = FindTokenOffsets(il, handlerCtor, 0x73);
            if (starts.Count < 1) return "G9190 目标体内未找到 DeepProfiler.Start 调用";
            if (clears.Count != starts.Count + errors.Count)
                return "G9190 结构漂移：ToStringAndClear=" + clears.Count + "，Start+Log.Error=" + (starts.Count + errors.Count);
            if (ctorCalls.Count != starts.Count || ctorNews.Count != errors.Count)
                return "G9190 结构漂移：call ctor=" + ctorCalls.Count + "（应=Start 数 " + starts.Count +
                       "），newobj ctor=" + ctorNews.Count + "（应=Error 数 " + errors.Count + "）";
            for (int k = 0; k < starts.Count; k++)
            {
                int s = starts[k];
                if (s < 6 || il[s - 1] != 0x28 || !clears.Contains(s - 5))
                    return "G9190 结构漂移：存在非标签喂入的 Start 调用";
            }
            for (int k = 0; k < clears.Count; k++)
            {
                int c = clears[k];
                
                if (c < 3 || il[c - 1] != 0x28 || il[c - 3] != 0x12)
                    return "G9190 结构漂移：ToStringAndClear 前不是 ldloca.s + call";
            }
            if (FindTokenOffsets(il, appendFormattedLayer).Count < 1
                || FindTokenOffsets(il, appendFormattedStep).Count < 1)
                return "G9190 结构漂移：缺 AppendFormatted<PlanetLayer> 或 AppendFormatted<WorldGenStepDef>";
            return null;
        }

        
        // 跨程序集成员（如 CoreLib 的 ToStringAndClear）在目标模块里是 MemberRef/MethodSpec，
        // 不能用 MethodInfo.MetadataToken 直接比对（不同模块不同编号空间）⇒ 一律经 SafeIlReader.TryResolveToken 解析后按名字+签名比。
        private static List<int> FindTokenOffsets(byte[] il, MethodBase want, int opcode = -1)
        {
            List<int> hits = new List<int>();
            if (il == null || want == null || targetMethod == null || targetMethod.Module == null) return hits;
            IlBody decoded;
            if (!SafeIlReader.TryDecode(targetMethod, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return hits;
            Type[] typeArgs = null;
            Type[] methodArgs = null;
            Type dt = targetMethod.DeclaringType;
            if (dt != null && dt.IsGenericType) typeArgs = dt.GetGenericArguments();
            if (targetMethod.IsGenericMethod) methodArgs = targetMethod.GetGenericArguments();
            // 方法规格 token 的具体实例化已编码在签名内；宿主无泛型上下文时用占位实参满足安全解析守卫，解析结果与旧 ResolveMethod(null,null) 一致。
            if ((typeArgs == null || typeArgs.Length == 0) && (methodArgs == null || methodArgs.Length == 0))
            {
                typeArgs = new Type[] { typeof(object) };
                methodArgs = new Type[] { typeof(object) };
            }
            for (int k = 0; k < decoded.Instructions.Length; k++)
            {
                IlInstruction ins = decoded.Instructions[k];
                if (ins.Class != IlOperandClass.Token) continue;
                if (opcode >= 0 && ins.OpCode != opcode) continue;
                int table = (ins.Token >> 24) & 0xFF;
                if (table != 0x06 && table != 0x0A && table != 0x2B) continue;
                MemberInfo member; string resolveError;
                if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out member, out resolveError)) continue;
                if (SameMethodBase(member as MethodBase, want)) hits.Add(ins.OperandOffset);
            }
            return hits;
        }

        private static bool SameMethodBase(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType != b.DeclaringType) return false;
            MethodInfo ma = a as MethodInfo, mb = b as MethodInfo;
            if (ma != null && mb != null)
            {
                if (ma.IsGenericMethod != mb.IsGenericMethod) return false;
                if (ma.IsGenericMethod)
                {
                    Type[] x = ma.GetGenericArguments(), y = mb.GetGenericArguments();
                    if (x.Length != y.Length) return false;
                    for (int k = 0; k < x.Length; k++) if (x[k] != y[k]) return false;
                }
            }
            ParameterInfo[] pa = a.GetParameters(), pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int k = 0; k < pa.Length; k++) if (pa[k].ParameterType != pb[k].ParameterType) return false;
            return true;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> pristine = null;
            try
            {
                Resolve();
                pristine = IL.Copy(instructions);
                List<CodeInstruction> src = IL.Copy(instructions);
                if (State == null || !State.Active) { passthroughs++; return pristine; }
                if (targetMethod == null || buildLayerLabel == null || buildStepLabel == null) { passthroughs++; return pristine; }

                List<CodeInstruction> outp = new List<CodeInstruction>(src.Count);
                int siteLayer = 0, siteStep = 0;
                int i = 0;
                while (i < src.Count)
                {
                    if (MatchSiteLayer(src, i) && BlockClean(src, i, 12))
                    {
                        CodeInstruction keep = src[i + 8];          
                        Move(src[i], keep);
                        outp.Add(keep);
                        outp.Add(new CodeInstruction(OpCodes.Call, buildLayerLabel));
                        i += 12;
                        siteLayer++;
                        continue;
                    }
                    if (MatchSiteStep(src, i) && BlockClean(src, i, 14))
                    {
                        CodeInstruction k0 = src[i + 8];            
                        CodeInstruction k1 = src[i + 9];            
                        CodeInstruction k2 = src[i + 10];           
                        Move(src[i], k0);
                        outp.Add(k0); outp.Add(k1); outp.Add(k2);
                        outp.Add(new CodeInstruction(OpCodes.Call, buildStepLabel));
                        i += 14;
                        siteStep++;
                        continue;
                    }
                    outp.Add(src[i]);
                    i++;
                }
                // 安全阀：两处站位必须各恰好命中 1 次，否则原样放行（不产出半改写 IL）
                if (siteLayer != 1 || siteStep != 1) { passthroughs++; return pristine; }
                anchored++;
                return outp;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9190", e);
                guardedFallbacks++;
                if (pristine != null) return pristine;
                if (instructions == null) return null;
                return IL.Copy(instructions);
            }
        }

        
        private static int MatchPrefix(List<CodeInstruction> b, int i, string literal)
        {
            if (i + 7 >= b.Count) return -1;
            if (b[i].opcode != OpCodes.Ldloca_S) return -1;
            int slot = SlotOf(b[i].operand);
            if (slot < 0) return -1;
            if (b[i + 1].opcode != OpCodes.Ldc_I4_S) return -1;
            if (Convert.ToInt32(b[i + 1].operand) != literal.Length) return -1;
            if (b[i + 2].opcode != OpCodes.Ldc_I4_1) return -1;
            if (!IsCall(b[i + 3], handlerCtor)) return -1;
            if (b[i + 4].opcode != OpCodes.Ldloca_S || SlotOf(b[i + 4].operand) != slot) return -1;
            if (b[i + 5].opcode != OpCodes.Ldstr || !Equals(b[i + 5].operand, literal)) return -1;
            if (!IsCall(b[i + 6], appendLiteral)) return -1;
            if (b[i + 7].opcode != OpCodes.Ldloca_S || SlotOf(b[i + 7].operand) != slot) return -1;
            return i + 8;
        }

        private static bool MatchSiteLayer(List<CodeInstruction> b, int i)
        {
            int p = MatchPrefix(b, i, "WorldGen - ");
            if (p < 0 || p + 3 >= b.Count) return false;
            if (b[p].opcode != OpCodes.Ldarg_0) return false;
            if (!IsCall(b[p + 1], appendFormattedLayer)) return false;
            if (b[p + 2].opcode != OpCodes.Ldloca_S) return false;
            if (!IsCall(b[p + 3], toStringAndClear)) return false;
            return true;
        }

        private static bool MatchSiteStep(List<CodeInstruction> b, int i)
        {
            int p = MatchPrefix(b, i, "WorldGenStep - ");
            if (p < 0 || p + 5 >= b.Count) return false;
            if (b[p].opcode != OpCodes.Ldloc_0) return false;
            if (b[p + 1].opcode != OpCodes.Ldloc_2) return false;
            if (!IsCall(b[p + 2], listGetItem)) return false;
            if (!IsCall(b[p + 3], appendFormattedStep)) return false;
            if (b[p + 4].opcode != OpCodes.Ldloca_S) return false;
            if (!IsCall(b[p + 5], toStringAndClear)) return false;
            return true;
        }

        private static bool IsCall(CodeInstruction ci, MethodBase expected)
        {
            if (ci == null || expected == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            return SameMethodBase(ci.operand as MethodBase, expected);
        }

        private static int SlotOf(object op)
        {
            if (op is int) return (int)op;
            LocalVariableInfo lv = op as LocalVariableInfo;
            return lv == null ? -1 : lv.LocalIndex;
        }

        // 块内除首条外不得带 Label/Block：带则放弃改写（安全放行），绝不让分支目标悬空。
        private static bool BlockClean(List<CodeInstruction> b, int i, int len)
        {
            for (int k = 1; k < len; k++)
            {
                if (b[i + k].labels != null && b[i + k].labels.Count > 0) return false;
                if (b[i + k].blocks != null && b[i + k].blocks.Count > 0) return false;
            }
            return true;
        }

        private static void Move(CodeInstruction from, CodeInstruction to)
        {
            if (from.labels != null && from.labels.Count > 0) { to.labels.AddRange(from.labels); from.labels.Clear(); }
            if (from.blocks != null && from.blocks.Count > 0) { to.blocks.AddRange(from.blocks); from.blocks.Clear(); }
        }

        // ── 门控与标签重建（托管侧，IL 流里不造分支）──
        private static bool ShouldBuildLabel()
        {
            
            
            return DeepProfiler.enabled && Prefs.LogVerbose;
        }

        private static string BuildLayerLabel(PlanetLayer layer)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!ShouldBuildLabel()) { gatedSkips++; if (meter) ModuleProbe.Hit(Slot); return null; }
                DefaultInterpolatedStringHandler h = new DefaultInterpolatedStringHandler("WorldGen - ".Length, 1);
                h.AppendLiteral("WorldGen - ");
                h.AppendFormatted(layer);
                if (meter) ModuleProbe.Miss(Slot);
                return h.ToStringAndClear();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9190", e);
                guardedFallbacks++;
                return null;
            }
        }

        private static string BuildStepLabel(WorldGenStepDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!ShouldBuildLabel()) { gatedSkips++; if (meter) ModuleProbe.Hit(Slot); return null; }
                DefaultInterpolatedStringHandler h = new DefaultInterpolatedStringHandler("WorldGenStep - ".Length, 1);
                h.AppendLiteral("WorldGenStep - ");
                h.AppendFormatted(def);
                if (meter) ModuleProbe.Miss(Slot);
                return h.ToStringAndClear();
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9190", e);
                guardedFallbacks++;
                return null;
            }
        }

        public static string Report()
        {
            return "G9190 anchored=" + anchored + " passthrough=" + passthroughs +
                   " gatedSkips=" + gatedSkips + " fallbacks=" + guardedFallbacks;
        }
    }
}
