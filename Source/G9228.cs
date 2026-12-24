using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityStubs;
using Verse;

namespace RimLean
{
    [LeanModule("G9228", "模组文件枚举延后文件构造优化", 3, HostGen.V17)]
    public static class G9228
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(764)，打点见 Prefix；无 Miss 分支（NA miss）（Probe.S2SlotsReady 门控）。
        private const int Slot = 763;
        public const string ContractId = "G9228.ModContentPack.GetAllFilesForMod.v1";
        public const string ContractDescription =
            "Verse.ModContentPack.GetAllFilesForMod@0x06001977 静态全量等价替换：保留 Ordinal 排序、ContainsKey 去重顺序与 Substring(folder.Length+1) 键公式；谓词实参改用 Path.GetExtension，FileInfo 构造延后至通过筛选后，风险路径回退先建 FileInfo，异常 return true 回落原生。";

        private static MethodInfo targetMethod;
        private static long hits;
        private static long guardedFallbacks;
        private static long deferredRejections;
        private static readonly char[] InvalidPathChars = new char[] { '<', '>', '"', '|', '?', '*' };

        private static void Resolve()
        {
            if (targetMethod != null) return;
            targetMethod = AccessTools.Method(typeof(ModContentPack), "GetAllFilesForMod",
                new Type[] { typeof(ModContentPack), typeof(string), typeof(Func<string, bool>), typeof(List<string>) });
        }

        private static MethodInfo TargetMethod()
        {
            Resolve();
            return targetMethod;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodInfo t = TargetMethod();
            if (t == null) return;
            harmony.Patch(t,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G9228), nameof(Prefix))));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9228 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9228 目标方法缺失";
            if (!targetMethod.IsStatic)
                return "G9228 目标应为静态方法（ldarg.0 为显式 ModContentPack 形参）";
            if (targetMethod.ReturnType != typeof(Dictionary<string, FileInfo>))
                return "G9228 返回类型应为 Dictionary<string,FileInfo>";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 4
                || ps[0].ParameterType != typeof(ModContentPack)
                || ps[1].ParameterType != typeof(string)
                || ps[2].ParameterType != typeof(Func<string, bool>)
                || ps[3].ParameterType != typeof(List<string>))
                return "G9228 形参签名不符";
            FieldInfo foldersField = AccessTools.Field(typeof(ModContentPack), "foldersToLoadDescendingOrder");
            if (foldersField == null || foldersField.IsStatic || foldersField.FieldType != typeof(List<string>))
                return "G9228 foldersToLoadDescendingOrder 字段形态不符";
            MethodBody mb = targetMethod.GetMethodBody();
            bool hasFileInfoLocal = false;
            if (mb != null)
            {
                foreach (LocalVariableInfo lv in mb.LocalVariables)
                {
                    if (lv.LocalType == typeof(FileInfo)) { hasFileInfoLocal = true; break; }
                }
            }
            if (!hasFileInfoLocal)
                return "G9228 目标方法体结构漂移：局部表中无 FileInfo 槽";
            MethodInfo pre = typeof(G9228).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null || pre.GetParameters().Length != 5)
                return "G9228 Prefix 签名异常";
            return null;
        }

        // 静态靶：无 __instance，第一形参即显式 ModContentPack 本体（__0）。任何异常 return true 交还原方法。
        private static bool Prefix(ModContentPack __0, string __1, Func<string, bool> __2, List<string> __3, ref Dictionary<string, FileInfo> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Dictionary<string, FileInfo> result = new Dictionary<string, FileInfo>();
                List<string> folders = __3 ?? __0.foldersToLoadDescendingOrder;
                for (int i = 0; i < folders.Count; i++)
                {
                    string folder = folders[i];
                    string combined = Path.Combine(folder, __1);
                    if (!ContentPacks.DirectoryExists(combined)) continue;
                    List<string> files = new List<string>(ContentPacks.EnumerateFiles(combined, true));
                    files.Sort(StringComparer.Ordinal);
                    for (int j = 0; j < files.Count; j++)
                    {
                        string path = files[j];
                        FileInfo fileInfo = null;
                        if (__2 != null)
                        {
                            string extension;
                            if (IsExtensionRisky(path))
                            {
                                fileInfo = new FileInfo(path);
                                extension = fileInfo.Extension;
                            }
                            else
                            {
                                extension = Path.GetExtension(path);
                            }
                            if (!__2(extension))
                            {
                                if (fileInfo == null) deferredRejections++;
                                continue;
                            }
                        }
                        if (fileInfo == null) fileInfo = new FileInfo(path);
                        string key = fileInfo.FullName.Substring(folder.Length + 1);
                        if (!result.ContainsKey(key)) result.Add(key, fileInfo);
                    }
                }
                __result = result;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9228", e);
                guardedFallbacks++;
                return true;
            }
        }

        // FileInfo.Extension 内部经 GetFullPath 规范化；下列路径形态下规范化可能改变扩展名文本，
        // 命中即回退原版序（先建 FileInfo 的 Extension 逐字取），未通过筛选时不算延后收益、亦不谎报计数。
        private static bool IsExtensionRisky(string path)
        {
            if (path == null || path.Length == 0) return true;
            if (path.IndexOf('/') >= 0) return true;
            if (path.IndexOf("..") >= 0) return true;
            char last = path[path.Length - 1];
            if (last == '.' || last == ' ' || last == Path.DirectorySeparatorChar) return true;
            for (int i = 0; i < InvalidPathChars.Length; i++)
            {
                if (path.IndexOf(InvalidPathChars[i]) >= 0) return true;
            }
            return false;
        }

        public static string Report()
        {
            return "G9228 hits=" + hits + " fallbacks=" + guardedFallbacks + " deferred=" + deferredRejections;
        }
    }
}
