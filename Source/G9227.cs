


// 复刻范围: 宿主两分支逐项同序(有定义版本走版本+default 循环并直接返回, 否则目录枚举+Common/根目录尾); 任一异常回落原版。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9227", "消除版本中间列表的加载目录收集", 3, HostGen.V17)]
    [HarmonyPatch(typeof(ModContentPack), "AllLoadFolders", new[] { typeof(string), typeof(ModLoadFolders) })]
    public static class G9227
    {
        public static ModuleState State;
        // ★ 探针槽号 763，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 760;
        public const string ContractId = "G9227.ModContentPack.AllLoadFolders.v1";
        public const string ContractDescription =
            "Verse.ModContentPack::AllLoadFolders(string,ModLoadFolders)@0x06001974; " +
            "直枚举 foldersForVersion.Keys 消除 DefinedVersions 的 ToList 中间表, " +
            "List<(Version,string)> 按 Keys.Count 预分配容量; " +
            "VersionsInRange/FoldersForVersion/GetDirectories/Path.Combine 与根目录两步语义逐项复刻; " +
            "任一异常回落原版执行(含同等异常透传); COLD_BOOT 低频无遥测门.";

        private static MethodBase targetMethod;
        private static FieldInfo foldersForVersionField;
        private static MethodInfo versionsInRangeString;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;
        private static Dictionary<short, OpCode> opcodeTable;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(ModContentPack), "AllLoadFolders",
                new[] { typeof(string), typeof(ModLoadFolders) });
            foldersForVersionField = AccessTools.Field(typeof(ModLoadFolders), "foldersForVersion");
            
            // 不用 AccessTools.Method(名) 以免同名重载时 AmbiguousMatch。
            MethodInfo genericDef = null;
            foreach (MethodInfo m in typeof(ModContentPack).GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name == "VersionsInRange" && m.IsGenericMethodDefinition
                    && m.GetGenericArguments().Length == 1)
                { genericDef = m; break; }
            }
            if (genericDef != null)
            {
                try { versionsInRangeString = genericDef.MakeGenericMethod(typeof(string)); }
                catch (Exception e) { Probe.ReportException(Slot, "G9227", e); versionsInRangeString = null; }
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9227 仅支持 RimWorld 1.7";
            // 身份锚: token/声明类型/静态极性/形参名与类型(按当前程序集 Param 表实读: seq1=rootDir, seq2=loadFolders)
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.MetadataToken != 0x06001974 || !mi.IsStatic
                || mi.DeclaringType != typeof(ModContentPack) || mi.Name != "AllLoadFolders")
                return "G9227 目标 token/声明/静态极性不符";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(string) || ps[0].Name != "rootDir"
                || ps[1].ParameterType != typeof(ModLoadFolders) || ps[1].Name != "loadFolders")
                return "G9227 形参签名/名不符";
            if (foldersForVersionField == null || foldersForVersionField.IsStatic)
                return "G9227 foldersForVersion 字段缺失或极性不符";
            
            if (versionsInRangeString == null
                || versionsInRangeString.ReturnType != typeof(IEnumerable<(Version, string)>))
                return "G9227 VersionsInRange<string> 签名不符";
            if (typeof(G9227).GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) == null)
                return "G9227 Prefix 方法签名异常";
            // 结构锚(指令级计数, OpCodes 反射表正规解码; 期望值由当前 Assembly-CSharp.dll 直读实算:
            
            MethodBody mb = mi.GetMethodBody();
            byte[] il = mb != null ? mb.GetILAsByteArray() : null;
            if (il == null || il.Length == 0)
                return "G9227 方法体 IL 缺失";
            if (CountCalls(il, 0x060019F0) != 1)
                return "G9227 DefinedVersions 调用点数漂移";
            if (CountCalls(il, 0x060019EF) != 2)
                return "G9227 FoldersForVersion 调用点数漂移";
            if (CountCalls(il, 0x2B000375) != 2)
                return "G9227 VersionsInRange 调用点数漂移";
            return null;
        }

        
        // 解码失败(未知 opcode/截断)返回 -1, 由 Validate 当漂移 fail-closed。
        private static int CountCalls(byte[] il, int token)
        {
            if (opcodeTable == null)
            {
                opcodeTable = new Dictionary<short, OpCode>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    OpCode op = (OpCode)f.GetValue(null);
                    opcodeTable[op.Value] = op;
                }
            }
            int n = 0;
            int i = 0;
            while (i < il.Length)
            {
                short key;
                int opLen;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return -1;
                    key = unchecked((short)(0xFE00 | il[i + 1]));
                    opLen = 2;
                }
                else { key = il[i]; opLen = 1; }
                OpCode op;
                if (!opcodeTable.TryGetValue(key, out op)) return -1;
                int size;
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.ShortInlineR: size = 4; break;
                    case OperandType.InlineI:
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.InlineString: size = 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineSwitch:
                        if (i + opLen + 4 > il.Length) return -1;
                        int cnt = BitConverter.ToInt32(il, i + opLen);
                        if (cnt < 0) return -1;
                        size = 4 + 4 * cnt; break;
                    default: return -1;
                }
                int operandAt = i + opLen;
                if (operandAt + size > il.Length) return -1;
                if ((op.Value == OpCodes.Call.Value || op.Value == OpCodes.Callvirt.Value
                    || op.Value == OpCodes.Newobj.Value) && size == 4
                    && BitConverter.ToInt32(il, operandAt) == token)
                    n++;
                i = operandAt + size;
            }
            return n;
        }

        
        // -> OrdinalIgnoreCase 未含才 Add(原版用 Enumerable.Contains+OrdinalIgnoreCase, 手工循环等价且免 LINQ 依赖)。
        
        private static void AddFolder(List<string> result, string path)
        {
            string trimmed = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            for (int k = 0; k < result.Count; k++)
                if (string.Equals(result[k], trimmed, StringComparison.OrdinalIgnoreCase)) return;
            result.Add(trimmed);
        }

        private static IEnumerable<(Version, string)> VersionsInRangeOf(List<(Version, string)> items)
        {
            
            
            return (IEnumerable<(Version, string)>)versionsInRangeString.Invoke(null, new object[] { items });
        }

        [HarmonyPrefix]
        private static bool Prefix(string rootDir, ModLoadFolders loadFolders, ref List<string> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Resolve();
                if (foldersForVersionField == null || versionsInRangeString == null)
                { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<string> result = new List<string>();
                // 宿主分支1: loadFolders != null 且 DefinedVersions 非空 -> 版本循环 + default 循环后直接返回, 绝不穿透目录枚举尾部。
                if (loadFolders != null)
                {
                    var fv = foldersForVersionField.GetValue(loadFolders)
                        as Dictionary<string, List<LoadFolder>>;
                    if (fv == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 宿主 DefinedVersions() 对 null 字典取 Keys 会 NRE, 回落原版透传同等异常
                    if (fv.Count > 0)
                    {
                        // 收益点: 直枚举 Keys(消 DefinedVersions 的 ToList 中间表; 枚举期不改字典, 与 ToList 保序等价) + 按 Count 预分配
                        List<(Version, string)> filtered = new List<(Version, string)>(fv.Count);
                        foreach (string verStr in fv.Keys)
                        {
                            Version ver;
                            if (VersionControl.TryParseVersionString(verStr, out ver))
                                filtered.Add((ver, verStr));
                        }
                        // 版本循环与宿主同形: FoldersForVersion(版本键) 无 null 护栏(键来自 fv.Keys, 缺键为 null 时异常回落同等抛出)。
                        foreach ((Version, string) item in VersionsInRangeOf(filtered))
                        {
                            List<LoadFolder> folders = loadFolders.FoldersForVersion(item.Item2);
                            foreach (LoadFolder lf in folders)
                                AddFolder(result, Path.Combine(rootDir, lf.folderName));
                        }
                        // default 循环与宿主同形: 先判 null 再枚举("default" 键可缺席, 缺席时宿主跳过而非抛)。
                        List<LoadFolder> defFolders = loadFolders.FoldersForVersion("default");
                        if (defFolders != null)
                        {
                            foreach (LoadFolder lf in defFolders)
                                AddFolder(result, Path.Combine(rootDir, lf.folderName));
                        }
                        __result = result;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                // 宿主分支2(穿透尾): loadFolders == null 或 DefinedVersions 为空 -> 目录枚举 + CommonFolder 门 + 根目录, 与宿主尾部逐项同序。
                DirectoryInfo[] dirInfos = new DirectoryInfo(rootDir).GetDirectories();
                List<(Version, string)> dirs = new List<(Version, string)>(dirInfos.Length);
                foreach (DirectoryInfo d in dirInfos)
                {
                    Version ver;
                    if (VersionControl.TryParseVersionString(d.Name, out ver))
                        dirs.Add((ver, d.FullName));
                }
                foreach ((Version, string) item in VersionsInRangeOf(dirs))
                    AddFolder(result, item.Item2);
                string common = Path.Combine(rootDir, ModContentPack.CommonFolderName);
                if (Directory.Exists(common)) AddFolder(result, common);
                AddFolder(result, rootDir);
                __result = result;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9227", e);
                guardedFallbacks++;
                return true; // Fail-safe: 异常回落原生(含同等异常透传)
            }
        }

        public static string Report()
        {
            return "G9227 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
