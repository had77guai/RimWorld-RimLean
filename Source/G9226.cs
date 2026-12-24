// G9226 纹理文件影子判定零分配加速

// 原版语义: T 非 Texture2D 或 filename.Length<=4 或后缀 .dds(OrdinalIgnoreCase) -> false; 否则 Contains(ToLowerInvariant 去末4字符 + ".dds")
// 本补丁只挂闭合 <Texture2D> 实例化; ASCII 输入用栈缓冲 + HashSet AlternateLookup 复刻, 非 ASCII / 自定义比较器 / 空入参一律回落原版执行。
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9226", "纹理文件影子判定零分配加速", 3, HostGen.V17)]
    public static class G9226
    {
        public static ModuleState State;
        private const int Slot = 880;
        public const string ContractId = "G9226.ModContentLoader.ShadowedByDds.v1";
        public const string ContractDescription =
            "承载 Verse.ModContentLoader<UnityEngine.Texture2D>.ShadowedByDds(string, HashSet<string>)@0x06001958；ASCII 输入下以栈缓冲+AlternateLookup 复刻原版 ToLowerInvariant 后缀替换查找，非 ASCII、自定义比较器或空入参一律回落原版执行，严格等价。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type closed = typeof(ModContentLoader<Texture2D>);
            targetMethod = AccessTools.Method(closed, "ShadowedByDds", new[] { typeof(string), typeof(HashSet<string>) });
            if (targetMethod == null)
            {
                foreach (MethodInfo m in closed.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (m.Name != "ShadowedByDds") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(HashSet<string>))
                    { targetMethod = m; break; }
                }
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态选项1: 自带 Install(Harmony) 手动 Patch (目标为运行期解析的闭合泛型私有静态方法)
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            // 取舍: Prefix 取法用 GetMethod 显式 BindingFlags (与 Validate 一致), 不用 AccessTools 无参查找
            MethodInfo pre = typeof(G9226).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9226 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9226 目标方法缺失";
            if (!targetMethod.IsStatic) return "G9226 目标方法静态性漂移";
            if (targetMethod.ReturnType != typeof(bool)) return "G9226 目标方法返回类型漂移";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(string) || ps[1].ParameterType != typeof(HashSet<string>))
                return "G9226 目标方法签名漂移";
            
            
            Type dt = targetMethod.DeclaringType;
            if (dt == null || !dt.IsGenericType || dt.GetGenericArguments().Length != 1 || dt.GetGenericArguments()[0] != typeof(Texture2D))
                return "G9226 目标方法闭合泛型漂移";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null || body.LocalVariables.Count != 1 || body.LocalVariables[0].LocalType != typeof(string))
                return "G9226 目标方法局部签名漂移";
            int codeSize; string normSha16, err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out err))
                return "G9226 IL指纹检测异常: " + err;
            
            if (codeSize != 104) return "G9226 IL锚点已漂移(size=" + codeSize + " 预期104)，已自动安全停用该模块";
            if (normSha16 == null || normSha16.Length != 16) return "G9226 IL指纹为空";
            MethodInfo mPre = typeof(G9226).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null) return "G9226 Prefix 方法签名异常";
            return null;
        }

        private static bool Prefix(string filename, HashSet<string> ddsFiles, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // 空入参回落原版而非吞成结果值: filename=null 原版抛 NullReferenceException, 交原版保留异常语义
                if (filename == null || ddsFiles == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int len = filename.Length;
                if (len <= 4) { __result = false; if (meter) ModuleProbe.Hit(Slot); return false; }
                // 任一非 ASCII 即回落: char.ToLowerInvariant 复刻不了长度变化映射 (如 U+0130), 逐字符比会假阴性
                for (int i = 0; i < len; i++) if (filename[i] > 0x7F) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (filename[len - 4] == '.' && (filename[len - 3] == 'd' || filename[len - 3] == 'D') && (filename[len - 2] == 'd' || filename[len - 2] == 'D') && (filename[len - 1] == 's' || filename[len - 1] == 'S'))
                { __result = false; if (meter) ModuleProbe.Hit(Slot); return false; }
                char[] rented = null;
                
                Span<char> span = stackalloc char[512];
                
                if (len <= 512) { span = span.Slice(0, len); }
                else { rented = ArrayPool<char>.Shared.Rent(len); span = new Span<char>(rented, 0, len); }
                try
                {
                    for (int i = 0; i < len; i++) span[i] = char.ToLowerInvariant(filename[i]);
                    span[len - 4] = '.'; span[len - 3] = 'd'; span[len - 2] = 'd'; span[len - 1] = 's';
                    HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup;
                    // 自定义比较器时 TryGet 失败 -> 回落原版 (按 Prefix 返回 true 解释, 不写 __result=true 以免误报阴影)
                    if (!ddsFiles.TryGetAlternateLookup<ReadOnlySpan<char>>(out lookup)) { guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                    __result = lookup.Contains(span);
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                finally { if (rented != null) ArrayPool<char>.Shared.Return(rented, clearArray: false); }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9226", e); guardedFallbacks++; return true; }
        }

        public static string Report() { return "G9226 hits=" + hits + " fallbacks=" + guardedFallbacks; }
    }
}
