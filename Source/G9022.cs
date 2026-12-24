// ============================================================================
// G9022 · Waylith.Profiling.ProfilerWindowAggregator::AccumulateClippedSection(
//           ProfilerWindowResult, FrameProfiler+FrameSnapshot, int, int,
//           ProfilerPathTable+Entry[], int)
//   ExactKey : Waylith::Waylith.Profiling.ProfilerWindowAggregator::AccumulateClippedSection(
//              Waylith.Profiling.ProfilerWindowResult,Waylith.Profiling.FrameProfiler+FrameSnapshot,

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : WARM_TICK / VC-RH-PROFILER_WINDOW_AGGREGATION

// ============================================================================



//   结构：取 request.foldRecursion 与 ThreadSection → SectionZoneRange → TargetPathOf →
//         逐 ZoneChunk（ChunkScratch）逐 ZoneNode：区间判定 → 走查栈 Push/Pop → TargetPathOf
//         → ClipFactor → Touch 累加（entries / selfMicroseconds / selfAllocBytes）。
//



//   内联后每调用点 IL 层省 1 次方法调用 + 3 次 Math 调用（Min/Max/Min）；
//   Math 是否被 JIT 内联属运行期未知，故本模块只声明 IL 层事实，不声明实测加速比。
//
// 【不可消除面 · 方法体整体重写（Prefix 返回 false）为何不可行 · 当前程序集元数据实读】

//   · ProfilerWindowAggregator+WalkEntry：tdNestedPrivate=True（模块内无法声明该类型）；


//   ⇒ 从程序集外无法等价重放正文写入面（走查栈、Touch 的 listed/touchedPathIds 记账）；
//     改用逐次反射或 MethodDelegate 只会把每次节点调用变成间接调用（Pessimization），
//     故不做 Prefix 全量替换，只内联可证等价的纯函数。
//

















//
// 【严格等价性（6 维）】
//   取值：同式同序（Min-Max 相减、float 除法后再 Min），逐位相等。
//   Rand：无随机数。线程：不引入线程切换、无锁。
//   写入面：只写出参 beginsInside，与原版同一处、同一值。
//   异常：全部形参为值类型，无空引用路径；Math.Min/Max(long) 不抛异常。

//
// 【安装形态】Transpiler（模板 B）：try/catch 包裹、失败返回原指令流、零替换亦返回原流；
//   本类自带 Install(Harmony) 手工挂载，避免属性驱动路径在无 [HarmonyPatch] 目标时抛
//   HarmonyException「Patching exception in method null」。
// ============================================================================

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Profiling;

namespace RimLean
{
    [LeanModule("G9022", "分析器窗口裁剪段聚合内联裁剪系数计算", 2, HostGen.V17)]
    public static class G9022
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（816）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 815;

        public const string ContractId = "G9022.Profiling.AccumulateClippedSectionInlineClipFactor.v1";

        public const string ContractDescription =
            "承载  ExactKey Waylith::Waylith.Profiling.ProfilerWindowAggregator::AccumulateClippedSection(...)@0x06000388；" +
            "以 Transpiler 把每节点调用的私有纯函数 ClipFactor 逐位等价内联（IL 层每调用点省 1 次方法调用 + 3 次 Math 调用），" +
            "不改变控制流、不新增局部变量、不触碰写入面；方法体整体重写因 walkStack/walkDepth/ChunkScratch 为 private、" +
            "WalkEntry 为 private 嵌套类型、Touch 与 listed 为 internal 而不可行（取证见文件头）；" +
            "仅当宿主 IL 长度 ...、目标为静态方法、代际 V17 时安装，失败一律交还原指令流。";

        private static MethodInfo targetMethod;
        private static MethodInfo clipFactorMethod;
        private static MethodInfo transpilerMethod;
        private static MethodInfo inlineClipFactorMethod;
        private static string resolveError;
        private static bool resolved;

        // 运行时读数：全部由真实执行路径累加，不做自报。
        private static long installs;          // 成功替换过调用点的安装次数（每次打补丁计 1）
        private static long replacedSites;     // 累计被替换的 IL 调用点数
        private static long calls;             // 内联实现的真实调用次数
        private static long zeroSpanCalls;     // 其中裁剪区间为空（返回 0f）的次数
        private static long guardedFallbacks;  // 解析失败 / 零替换 / 异常 的守门回落次数

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // 不按方法名假定单一重载：逐个核 STATIC 属性与精确形参类型后再绑定。
                MethodInfo[] all = typeof(ProfilerWindowAggregator).GetMethods(
                    BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo m = all[i];
                    ParameterInfo[] ps = m.GetParameters();
                    if (targetMethod == null && m.Name == "AccumulateClippedSection" && m.IsStatic
                        && ps.Length == 6 && ps[0].ParameterType == typeof(ProfilerWindowResult))
                    {
                        targetMethod = m;
                        continue;
                    }
                    if (clipFactorMethod == null && m.Name == "ClipFactor" && m.IsStatic
                        && m.ReturnType == typeof(float) && ps.Length == 4
                        && ps[0].ParameterType == typeof(ProfilerWindowRequest)
                        && ps[1].ParameterType == typeof(long)
                        && ps[2].ParameterType == typeof(long)
                        && ps[3].ParameterType == typeof(bool).MakeByRefType())
                    {
                        clipFactorMethod = m;
                    }
                }
                transpilerMethod = typeof(G9022).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
                inlineClipFactorMethod = typeof(G9022).GetMethod("InlineClipFactor", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 运行时安装入口（必需）：本类不带 [HarmonyPatch] 目标特性，属性驱动路径会抛
        //   HarmonyException「Patching exception in method null」⇒ 必须显式手工挂载。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || transpilerMethod == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(transpilerMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9022 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9022 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9022 目标方法缺失 AccumulateClippedSection(...,ProfilerWindowResult 首参)";
            if (!targetMethod.IsStatic) return "G9022 目标方法必须是静态方法（当前 STATIC=True，实例绑定形态会整体错位）";
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 6) return "G9022 目标形参个数异常：" + hp.Length;
            string[] expect = { "result", "snapshot", "sectionIndex", "sign", "table", "tableCount" };
            for (int i = 0; i < expect.Length; i++)
            {
                if (hp[i].Name != expect[i]) return "G9022 目标形参名漂移：第 " + i + " 位期望 " + expect[i] + "，实际 " + hp[i].Name;
            }
            if (clipFactorMethod == null) return "G9022 被内联方法缺失 ClipFactor(ProfilerWindowRequest,long,long,ref bool)";
            if (!clipFactorMethod.IsStatic) return "G9022 ClipFactor 必须为静态方法";
            if (transpilerMethod == null) return "G9022 Transpiler 方法签名异常";
            if (transpilerMethod.ReturnType != typeof(IEnumerable<CodeInstruction>)) return "G9022 Transpiler 必须返回 IEnumerable<CodeInstruction>";
            ParameterInfo[] tp = transpilerMethod.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>)) return "G9022 Transpiler 必须接收单一 IEnumerable<CodeInstruction> 指令流";
            if (inlineClipFactorMethod == null) return "G9022 内联实现 InlineClipFactor 缺失";
            if (inlineClipFactorMethod.ReturnType != typeof(float)) return "G9022 InlineClipFactor 必须返回 float";
            ParameterInfo[] ip = inlineClipFactorMethod.GetParameters();
            if (ip.Length != 4) return "G9022 InlineClipFactor 形参个数异常：" + ip.Length;
            for (int i = 0; i < 4; i++)
            {
                if (ip[i].ParameterType != clipFactorMethod.GetParameters()[i].ParameterType)
                    return "G9022 InlineClipFactor 第 " + i + " 位形参类型与被替换方法不一致";
            }
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9022 目标 IL 读取失败：" + err;
            if (codeSize != 878) return "G9022 目标 IL 长度漂移：期望 ...，实际 " + codeSize + "（宿主版本不符，不得安装）";
            return null;
        }

        // 指令流改写：只把 call ClipFactor 的调用点换成同栈效应的 call InlineClipFactor。
        //   修复要点：先 IL.Copy 快照原流（逐条 new CodeInstruction 克隆，与 Core.cs IL.Copy 同款），
        //   改写只发生在独立工作副本上；失败/零替换一律返回未触碰的 orig 快照。
        //   旧实现只浅拷贝列表后就地改写入参指令对象，catch 返回半改写流（别名污染）。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> orig = null;
            try
            {
                orig = IL.Copy(instructions);
                if (clipFactorMethod == null || inlineClipFactorMethod == null)
                {
                    guardedFallbacks++;
                    return orig;
                }
                List<CodeInstruction> list = IL.Copy(orig);
                int replaced = 0;
                int clipToken = clipFactorMethod.MetadataToken;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    if (ci.opcode.Value != OpCodes.Call.Value) continue;
                    MethodInfo mi = ci.operand as MethodInfo;
                    if (mi == null || mi.MetadataToken != clipToken || mi.Module != clipFactorMethod.Module) continue;
                    // 只在工作副本上改写，保留该指令携带的 labels / blocks；入参指令对象永不触碰。
                    ci.opcode = OpCodes.Call;
                    ci.operand = inlineClipFactorMethod;
                    replaced++;
                }
                if (replaced == 0)
                {
                    guardedFallbacks++;
                    return orig;
                }
                installs++;
                replacedSites += replaced;
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9022", e);
                guardedFallbacks++;
                // orig 尚未建成时入参对象也从未被触碰（IL.Copy 只读源），直接交还原流。
                return orig != null ? (IEnumerable<CodeInstruction>)orig : instructions;
            }
        }

        // 逐位等价内联 ClipFactor：表达式顺序与当前 IL 完全一致，不做任何代数化简。
        private static float InlineClipFactor(ProfilerWindowRequest request, long startNs, long endNs, ref bool beginsInside)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            long span = Math.Min(endNs, request.clipEndNs) - Math.Max(startNs, request.clipStartNs);
            if (span <= 0)
            {
                zeroSpanCalls++;
                beginsInside = false;
                if (meter) ModuleProbe.Hit(Slot);
                return 0f;
            }
            beginsInside = startNs >= request.clipStartNs && startNs < request.clipEndNs;
            long duration = endNs - startNs;
            if (meter) ModuleProbe.Hit(Slot);
            if (duration <= 0) return 1f;
            if (meter) ModuleProbe.Hit(Slot);
            return Math.Min(1f, (float)span / (float)duration);
        }

        public static string Report()
        {
            return "G9022 installs=" + installs + " sites=" + replacedSites
                 + " calls=" + calls + " zeroSpan=" + zeroSpanCalls
                 + " fallbacks=" + guardedFallbacks
                 + " active=" + (State != null && State.Active);
        }
    }
}