// G9225 · mod内容预取的影子纹理文件集单趟构造
// 覆盖范围：仅替换 ModContentLoader<T>.PrefetchPaths 中 ddsFiles 构造段
// （Select(k=>k.ToLowerInvariant()) + Where(k=>k.EndsWith(".dds")) + ToHashSet() 三段 LINQ，
// 含两处 lambda 缓存块，共 21 条指令删为 1 条 Call 到 BuildDdsFileSet）；
// GetAllFilesForMod、IsAcceptableExtension、ShadowedByDds、prefetchScans 写入与返回 List 循环原样保留，
// 本模块不覆盖整条模组文件发现，不得据此认为已修复（未覆盖面见上）。
// 窄锚理由：Select/Where/ToHashSet 子序与 get_Keys 前置在全程序集有第二命中
// （LoadAllForMod 迭代器状态机 MoveNext，其 ToHashSet 后为 Stfld 而非 Stloc_1），
// 故链判别式必须合取「ToHashSet 后紧跟 Stloc_1（槽 1 = ddsFiles）」，删此合取项即失唯一性。

// BuildDdsFileSet 内 EndsWith 对 null 抛 NullReferenceException，与原版 Select lambda 内
// ToLowerInvariant 对 null 的异常同型（段替换形态下无法字面回落原 LINQ）。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9225", "mod内容预取的影子纹理文件集单趟构造", 2, HostGen.V17)]
    public static class G9225
    {
        public static ModuleState State;
        private const int Slot = 806;
        public const string ContractId = "G9225.ModContentLoader.PrefetchPaths.ddsFileSet.v1";
        public const string ContractDescription =
            "部分覆盖：仅承载 ModContentLoader 两个闭合实例（AudioClip 与 Texture2D）的 PrefetchPaths 方法中 ddsFiles 构造段（Select 加 Where 加 ToHashSet 三段 LINQ），其余方法体原样保留；"
            + "逐 key 单趟判定 .dds 后缀（OrdinalIgnoreCase），仅真 .dds 的 key 分配小写串并加入 Ordinal 比较的 HashSet，"
            + "集合内容与比较器、ShadowedByDds 调用、prefetchScans 写入和返回 List 语义与原版逐项等价；"
            + "Transpiler 锚点链计数不恰为 1 时原样返回原 IL，任何异常回落原指令列表。";

        private static MethodInfo targetAudioClip;
        private static MethodInfo targetTexture2D;
        private static MethodInfo transpilerMethod;
        private static MethodInfo helperMethod;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetAudioClip = AccessTools.Method(typeof(ModContentLoader<AudioClip>), "PrefetchPaths", new Type[] { typeof(ModContentPack) });
            targetTexture2D = AccessTools.Method(typeof(ModContentLoader<Texture2D>), "PrefetchPaths", new Type[] { typeof(ModContentPack) });
            transpilerMethod = AccessTools.Method(typeof(G9225), "Transpiler");
            helperMethod = AccessTools.Method(typeof(G9225), "BuildDdsFileSet");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var targets = new List<MethodBase>();
            if (targetAudioClip != null) targets.Add(targetAudioClip);
            if (targetTexture2D != null) targets.Add(targetTexture2D);
            return targets.ToArray();
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (transpilerMethod == null) return;
            var patch = new HarmonyMethod(transpilerMethod);
            if (targetAudioClip != null) harmony.Patch(targetAudioClip, transpiler: patch);
            if (targetTexture2D != null) harmony.Patch(targetTexture2D, transpiler: patch);
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9225 仅支持 RimWorld 1.7";
            if (targetAudioClip == null) return "G9225 目标（AudioClip）缺失";
            if (targetTexture2D == null) return "G9225 目标（Texture2D）缺失";
            if (transpilerMethod == null || helperMethod == null) return "G9225 补丁与辅助方法缺失";
            if (!transpilerMethod.IsStatic
                || transpilerMethod.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9225 Transpiler 签名异常";
            string err = ValidateTarget(targetAudioClip, typeof(ModContentLoader<AudioClip>));
            if (err != null) return err;
            err = ValidateTarget(targetTexture2D, typeof(ModContentLoader<Texture2D>));
            if (err != null) return err;
            if (helperMethod.ReturnType != typeof(HashSet<string>)) return "G9225 辅助方法返回类型异常";
            var hp = helperMethod.GetParameters();
            if (hp.Length != 1 || hp[0].ParameterType != typeof(IEnumerable<string>)) return "G9225 辅助方法参数异常";
            return null;
        }

        private static string ValidateTarget(MethodInfo target, Type expectedDeclaring)
        {
            if (!target.IsStatic) return "G9225 目标非静态：" + target.Name;
            if (target.DeclaringType != expectedDeclaring) return "G9225 目标声明类型异常：" + target.Name;
            if (target.ReturnType != typeof(List<string>)) return "G9225 目标返回类型异常：" + target.Name;
            var ps = target.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(ModContentPack)) return "G9225 目标参数异常：" + target.Name;
            List<CodeInstruction> live = GetLiveInstructions(target);
            if (live == null) return "G9225 取不到 Harmony 原始指令视图，锚点无法自校准：" + target.Name;
            int chains = CountAnchorChains(live);
            if (chains != 1) return "G9225 锚点链计数为 " + chains + "（期望 1）：" + target.Name;
            return null;
        }

        
        // 锚点链计数由方法体本身现场推导，不硬编码历史计数与指纹（自校准）。
        private static List<CodeInstruction> GetLiveInstructions(MethodBase target)
        {
            try
            {
                var probe = new DynamicMethod("G9225_anchor_probe", typeof(void), Type.EmptyTypes);
                return PatchProcessor.GetOriginalInstructions(target, probe.GetILGenerator());
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9225", e);
                return null;
            }
        }

        private static int CountAnchorChains(List<CodeInstruction> list)
        {
            int chains = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (!IsGetKeys(CalledMethod(list[i]))) continue;
                int j = FindCall(list, i + 1, IsSelectStringString);
                if (j < 0) continue;
                int k = FindCall(list, j + 1, IsWhereString);
                if (k < 0) continue;
                int m = FindCall(list, k + 1, IsToHashSetString);
                if (m < 0 || m + 1 >= list.Count) continue;
                if (list[m + 1].opcode != OpCodes.Stloc_1) continue;
                chains++;
            }
            return chains;
        }

        private static int FindCall(List<CodeInstruction> list, int start, Func<MethodInfo, bool> pred)
        {
            for (int i = start; i < list.Count; i++)
            {
                MethodInfo mi = CalledMethod(list[i]);
                if (mi != null && pred(mi)) return i;
            }
            return -1;
        }

        private static MethodInfo CalledMethod(CodeInstruction ci)
        {
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return null;
            return ci.operand as MethodInfo;
        }

        private static bool IsGetKeys(MethodInfo mi)
        {
            if (mi == null || mi.Name != "get_Keys") return false;
            Type dt = mi.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            if (dt.GetGenericTypeDefinition() != typeof(Dictionary<,>)) return false;
            Type[] args = dt.GetGenericArguments();
            return args.Length == 2 && args[0] == typeof(string) && args[1] == typeof(FileInfo);
        }

        private static bool IsSelectStringString(MethodInfo mi) { return IsEnumerableCall(mi, "Select", typeof(string), typeof(string)); }
        private static bool IsWhereString(MethodInfo mi) { return IsEnumerableCall(mi, "Where", typeof(string)); }
        private static bool IsToHashSetString(MethodInfo mi) { return IsEnumerableCall(mi, "ToHashSet", typeof(string)); }

        private static bool IsEnumerableCall(MethodInfo mi, string name, params Type[] expectedArgs)
        {
            if (mi == null || mi.Name != name) return false;
            if (mi.DeclaringType != typeof(Enumerable)) return false;
            if (!mi.IsGenericMethod || mi.IsGenericMethodDefinition) return false;
            Type[] args = mi.GetGenericArguments();
            if (args.Length != expectedArgs.Length) return false;
            for (int i = 0; i < args.Length; i++) if (args[i] != expectedArgs[i]) return false;
            return true;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var list = new List<CodeInstruction>(instructions);
                Resolve();
                if (helperMethod == null) { guardedFallbacks++; return IL.Copy(instructions); }
                int matches = 0;
                int atGetKeys = -1;
                int atToHashSet = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!IsGetKeys(CalledMethod(list[i]))) continue;
                    int j = FindCall(list, i + 1, IsSelectStringString);
                    if (j < 0) continue;
                    int k = FindCall(list, j + 1, IsWhereString);
                    if (k < 0) continue;
                    int m = FindCall(list, k + 1, IsToHashSetString);
                    if (m < 0 || m + 1 >= list.Count) continue;
                    if (list[m + 1].opcode != OpCodes.Stloc_1) continue;
                    matches++;
                    atGetKeys = i;
                    atToHashSet = m;
                }
                if (matches != 1) { guardedFallbacks++; return IL.Copy(instructions); }
                var removedLabels = new List<Label>();
                for (int x = atGetKeys + 1; x <= atToHashSet; x++) removedLabels.AddRange(list[x].labels);
                for (int x = 0; x < list.Count; x++)
                {
                    if (x > atGetKeys && x <= atToHashSet) continue;
                    object operand = list[x].operand;
                    if (operand is Label lab && removedLabels.Contains(lab)) { guardedFallbacks++; return IL.Copy(instructions); }
                    var many = operand as Label[];
                    if (many != null)
                    {
                        foreach (Label lab2 in many)
                        {
                            if (removedLabels.Contains(lab2)) { guardedFallbacks++; return IL.Copy(instructions); }
                        }
                    }
                }
                list.RemoveRange(atGetKeys + 1, atToHashSet - atGetKeys);
                list.Insert(atGetKeys + 1, new CodeInstruction(OpCodes.Call, helperMethod));
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9225", e);
                guardedFallbacks++;
                return IL.Copy(instructions);
            }
        }

        // 与原版等价的单趟构造：仅真 .dds 的 key 计算小写串（后缀判定大小写不敏感，
        // 与原版"先小写后判定"在 ASCII 路径上逐项一致）；比较器显式 Ordinal，
        // 与 Enumerable.ToHashSet() 的默认比较器同一语义。
        // key 为 null 时 EndsWith 抛 NullReferenceException，与原版 Select lambda 内
        // ToLowerInvariant 对 null 抛同类型异常一致；且字典键不可能为 null。
        private static HashSet<string> BuildDdsFileSet(IEnumerable<string> keys)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            hits++;
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                if (key.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                    set.Add(key.ToLowerInvariant());
            }
            if (meter) ModuleProbe.Hit(Slot);
            return set;
        }

        public static string Report()
        {
            bool active = State != null && State.Active;
            return "G9225 hits=" + hits + " fallbacks=" + guardedFallbacks + " active=" + active;
        }
    }
}
