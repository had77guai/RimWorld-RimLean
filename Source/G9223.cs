using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9223", "模组程序集重载：直遍历文件列表", 3, HostGen.V17)]
    public static class G9223
    {
        public static ModuleState State;
        private const int Slot = 761;
        public const string ContractId = "G9223.ModAssemblyHandler.ReloadAll.Select.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::Verse.ModAssemblyHandler::ReloadAll@0x06001946：" +
            "把方法体内 IL 的 Enumerable.Select 投影调用原地换成自有 helper 调用，" +
            "helper 内用 List 的结构体枚举器直遍历 Tuple.Item2 并按原序执行 LoadFrom、可用性判定、缓存清理与已加载列表追加；" +
            "LoadFrom 异常按原样拼接日志后终止整个重载（与原 catch 的 leave 至 ret 等价）；" +
            "安全阀：锚点不唯一或邻域不符、目标结构漂移或任何异常均回退原 IL；" +
            "冷启动与热重载触发，每调用消除 1 个 Select 迭代器对象与每元素的 1 次委托调用。";

        private const int ExpectedCodeSize = 230;

        private static MethodInfo targetMethod;
        private static MethodInfo usableMethod;
        private static FieldInfo loadedField;
        private static MethodInfo helperMethod;
        private static MethodInfo transpilerMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = typeof(ModAssemblyHandler).GetMethod("ReloadAll",
                BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            usableMethod = typeof(ModAssemblyHandler).GetMethod("AssemblyIsUsable",
                BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(Assembly) }, null);
            loadedField = typeof(ModAssemblyHandler).GetField("loadedAssemblies",
                BindingFlags.Public | BindingFlags.Instance);
            helperMethod = typeof(G9223).GetMethod("LoadAllFiles",
                BindingFlags.Public | BindingFlags.Static);
            transpilerMethod = typeof(G9223).GetMethod("Transpiler",
                BindingFlags.NonPublic | BindingFlags.Static);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        private static int CountToken(byte[] il, int token)
        {
            int n = 0;
            byte b0 = (byte)token, b1 = (byte)(token >> 8), b2 = (byte)(token >> 16), b3 = (byte)(token >> 24);
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            return n;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9223 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9223 目标方法缺失";
            if (targetMethod.IsStatic) return "G9223 目标应为实例方法（实测 mdStatic=False）";
            if (targetMethod.DeclaringType != typeof(ModAssemblyHandler)) return "G9223 目标声明类型不符";
            if (targetMethod.GetParameters().Length != 0) return "G9223 目标参数漂移";
            if (targetMethod.ReturnType != typeof(void)) return "G9223 目标返回值漂移";
            if (usableMethod == null || usableMethod.IsStatic || !usableMethod.IsPrivate
                || usableMethod.ReturnType != typeof(bool)) return "G9223 AssemblyIsUsable 解析或极性不符";
            if (loadedField == null || loadedField.IsStatic
                || loadedField.FieldType != typeof(List<Assembly>)) return "G9223 loadedAssemblies 解析或类型不符";
            if (helperMethod == null || transpilerMethod == null) return "G9223 helper 或 transpiler 缺失";
            MethodBody body = targetMethod.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null) return "G9223 无法读取宿主方法体（fail-closed）";
            if (il.Length != ExpectedCodeSize) return "G9223 宿主 IL 漂移：codeSize=" + il.Length + "，期望 230，须重新预审";
            MethodInfo getAll = typeof(ModContentPack).GetMethod("GetAllFilesForModPreserveOrder",
                BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(ModContentPack), typeof(string), typeof(Func<string, bool>), typeof(List<string>) }, null);
            MethodInfo clearCache = typeof(GenTypes).GetMethod("ClearCache",
                BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            MethodInfo logError = typeof(Log).GetMethod("Error",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (getAll == null || clearCache == null || logError == null) return "G9223 邻居成员解析失败";
            if (CountToken(il, getAll.MetadataToken) != 1) return "G9223 GetAllFiles 调用点数漂移";
            if (CountToken(il, usableMethod.MetadataToken) != 1) return "G9223 AssemblyIsUsable 调用点数漂移";
            if (CountToken(il, clearCache.MetadataToken) != 1) return "G9223 ClearCache 调用点数漂移";
            if (CountToken(il, logError.MetadataToken) != 1) return "G9223 Log.Error 调用点数漂移";
            if (CountToken(il, loadedField.MetadataToken) != 1) return "G9223 loadedAssemblies 访问点数漂移";
            return null;
        }

        public static string Report()
        {
            return "G9223 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            if (targetMethod == null || transpilerMethod == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(transpilerMethod));
        }

        private static bool IsSelectProjection(MethodInfo mi)
        {
            if (mi == null || !mi.IsGenericMethod) return false;
            if (mi.DeclaringType != typeof(System.Linq.Enumerable) || mi.Name != "Select") return false;
            Type[] ga = mi.GetGenericArguments();
            return ga.Length == 2 && ga[0] == typeof(Tuple<string, FileInfo>) && ga[1] == typeof(FileInfo);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 浅拷贝的元素即入参同一批对象，就地写入会别名污染入参。改用 IL.Copy 深拷贝并留快照。
            List<CodeInstruction> snapshot = null;
            try
            {
                snapshot = IL.Copy(instructions);
                List<CodeInstruction> codes = IL.Copy(snapshot);
                if (State == null || !State.Active) return snapshot;
                if (helperMethod == null) return snapshot;
                int anchor = -1;
                int match = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Call) continue;
                    if (!IsSelectProjection(codes[i].operand as MethodInfo)) continue;
                    match++;
                    anchor = i;
                }
                if (match != 1 || anchor < 1 || anchor + 1 >= codes.Count) return snapshot;
                FieldInfo prevField = codes[anchor - 1].operand as FieldInfo;
                if (codes[anchor - 1].opcode != OpCodes.Stsfld || prevField == null
                    || prevField.Name != "<>9__3_1") return snapshot;
                MethodInfo nextMi = codes[anchor + 1].operand as MethodInfo;
                if (codes[anchor + 1].opcode != OpCodes.Callvirt || nextMi == null
                    || nextMi.Name != "GetEnumerator" || nextMi.DeclaringType == null
                    || !nextMi.DeclaringType.IsGenericType
                    || nextMi.DeclaringType.GetGenericTypeDefinition() != typeof(IEnumerable<FileInfo>))
                    return snapshot;
                List<int> leaves = new List<int>();
                int retIdx = -1;
                for (int i = anchor + 2; i < codes.Count; i++)
                {
                    if (codes[i].opcode == OpCodes.Leave_S || codes[i].opcode == OpCodes.Leave) leaves.Add(i);
                    if (codes[i].opcode == OpCodes.Ret) retIdx = i;
                }
                if (leaves.Count != 3 || retIdx < 0) return snapshot;
                if (codes[retIdx].labels.Count == 0
                    || !object.Equals(codes[leaves[0]].operand, codes[retIdx].labels[0])
                    || !object.Equals(codes[leaves[1]].operand, codes[retIdx].labels[0])
                    || !object.Equals(codes[leaves[2]].operand, codes[retIdx].labels[0])) return snapshot;
                codes[leaves[0]].operand = codes[retIdx].labels[0];
                codes.Insert(anchor, new CodeInstruction(OpCodes.Ldarg_0));
                anchor++;
                for (int i = 0; i < leaves.Count; i++) leaves[i]++;
                codes[anchor].opcode = OpCodes.Call;
                codes[anchor].operand = helperMethod;
                for (int i = anchor + 1; i < leaves[0]; i++)
                { codes[i].opcode = OpCodes.Nop; codes[i].operand = null; }
                for (int i = leaves[1] + 1; i < leaves[2]; i++)
                { codes[i].opcode = OpCodes.Nop; codes[i].operand = null; }
                return codes;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9223", e);
                guardedFallbacks++;
                return snapshot != null ? (IEnumerable<CodeInstruction>)snapshot : instructions;
            }
        }

        private static bool IsUsable(ModAssemblyHandler self, Assembly asm)
        {
            try { return (bool)usableMethod.Invoke(self, new object[] { asm }); }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
                return false;
            }
        }

        public static void LoadAllFiles(
            List<Tuple<string, FileInfo>> source,
            Func<Tuple<string, FileInfo>, FileInfo> selector,
            ModAssemblyHandler self)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) throw new ArgumentNullException("source");
            if (selector == null) throw new ArgumentNullException("selector");
            foreach (Tuple<string, FileInfo> pair in source)
            {
                FileInfo file = pair.Item2;
                Assembly asm;
                try { asm = Assembly.LoadFrom(file.FullName); }
                catch (Exception ex)
                {
                    Log.Error("Exception loading " + file.Name + ": " + ex);
                    hits++;
                    return;
                }
                hits++;
                if (!IsUsable(self, asm)) continue;
                GenTypes.ClearCache();
                self.loadedAssemblies.Add(asm);
            }
            if (meter) ModuleProbe.Hit(Slot);
        }
    }
}
