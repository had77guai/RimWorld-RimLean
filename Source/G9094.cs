using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace RimLean
{
    // S1_P051 · G9094 · Tier 1
    
    
    //   private 实例 void WriteFooter()，0 形参，171 字节 / 49 条指令 / maxStack=2 / 0 个异常处理区。
    
    
    
    
    
    
    
    
    
    
    // 成本：页脚每帧重建，单次 3~4 次 Waylith.Profiling.VramProfiler::FormatBytes(long)；该函数当前版本 IL 实读
    //   为纯函数（只读入参、无任何静态读取、只做阈值比较与插值格式化），故按字节数缓存其结果无损等价。
    [LeanModule("G9094", "剖析内存表页脚格式化缓存", 1, HostGen.V17)]
    public static class G9094
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(849)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 848;
        public const string ContractId = "G9094.VC-RH-RAM_TABLE_SYNC_FORMAT.footer-format-cache.v1";
        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::Verse.ProfilerUI.ProfilerRamTable::WriteFooter。" +
            "消除成本路径：内存页脚每次重建都要对 resident/anonymous/file backed/private 各调一次 " +
            "Waylith.Profiling.VramProfiler::FormatBytes(long)，每次都在栈上建 DefaultInterpolatedStringHandler 并产出一个新串；" +
            "本模块以 Harmony Prefix 接管该页脚，按字节数缓存已格式化结果，命中即复用同一个串。" +
            "行为严格等价依据：1.7 当前版本 IL 实读（171B / 49 条 / 0 异常区 / maxStack=2）显示本体只有对静态 Scratch 的 Clear+Append 序列与 footer 字段赋值，" +
            "分支判据 HasMappingDetail、写入顺序、四个字面量（\"resident \" / \" / anonymous \" / \" / file backed \" / \" / private \"）全部照原版复刻；" +
            "FormatBytes 当前版本 IL 实读为纯函数（只读入参、无静态读取），按入参缓存无损等价。" +
            "安全阀：模块未启用、字段解析失败、快照或缓冲为空、任何异常一律 return true 交还原生；" +
            "缓存条目首次被复用时用原版 FormatBytes 重算做影子校验，不一致即永久回退原逻辑；缓存容量上限 256 项，超限整表清空（条目值可由键无损重算，无需保序淘汰）。" +
            "触发生效条件：State 启用且运行在主线程——与宿主共用静态 Scratch 的既有单线程前提一致。";

        
        private const int MaxCacheEntries = 256;

        
        
        //   锚点：归一化 IL 指纹（Gate.TryComputeNormalizedIlSha16）+ codeSize，fail-closed 不放松。
        private const int ExpectedCodeSize = 171;
        private const string ExpectedNormIlSha16 = "a8516c8a371c5937";

        private static MethodInfo targetMethod;
        private static FieldInfo snapshotField;
        private static FieldInfo footerField;
        private static FieldInfo scratchField;
        private static bool resolved;

        // 静态初始化器只建空容器，不读任何运行态世界对象（存档中途启用安全）。
        private static readonly Dictionary<long, string> cache = new Dictionary<long, string>(64);
        private static readonly HashSet<long> verified = new HashSet<long>();

        private static bool cacheDisabled;
        private static bool shadowFailed;
        private static long hits;
        private static long cacheHits;
        private static long cacheMisses;
        private static long evictions;
        private static long shadowMismatches;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Verse.ProfilerUI.ProfilerRamTable), "WriteFooter", Type.EmptyTypes);
            if (targetMethod == null) return;
            Type declaring = targetMethod.DeclaringType;
            snapshotField = AccessTools.Field(declaring, "snapshot");
            footerField = AccessTools.Field(declaring, "footer");
            scratchField = AccessTools.Field(typeof(Verse.ProfilerUI.ProfilerGui), "Scratch");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一目标，不依赖 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9094).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9094要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9094宿主代际=" + Gate.HostGenerationName + "不在登记内";
            if (targetMethod == null)
                return "G9094锚点失败:ProfilerRamTable.WriteFooter()缺失";
            if (targetMethod.IsStatic)
                return "G9094锚点失败:目标方法是静态方法(与__instance绑定不符)";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9094锚点失败:目标不是MethodInfo";
            if (mi.ReturnType != typeof(void)) return "G9094锚点失败:返回类型非void";
            if (mi.GetParameters().Length != 0)
                return "G9094锚点失败:形参数=" + mi.GetParameters().Length + "要求0";
            // 不得按方法名假定单一重载：DeclaredOnly 枚举同名重载，必须恰好 1 个。
            MethodInfo[] overloads = mi.DeclaringType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int sameName = 0;
            for (int i = 0; i < overloads.Length; i++)
                if (string.Equals(overloads[i].Name, "WriteFooter", StringComparison.Ordinal)) sameName++;
            if (sameName != 1) return "G9094锚点失败:WriteFooter重载数=" + sameName + "要求1";
            if (snapshotField == null) return "G9094锚点失败:snapshot字段缺失";
            if (snapshotField.IsStatic) return "G9094锚点失败:snapshot字段为静态(应为实例字段)";
            if (snapshotField.FieldType != typeof(Waylith.Diagnostics.ProcessMemorySnapshot))
                return "G9094锚点失败:snapshot字段类型=" + snapshotField.FieldType;
            if (footerField == null) return "G9094锚点失败:footer字段缺失";
            if (footerField.IsStatic) return "G9094锚点失败:footer字段为静态(应为实例字段)";
            if (footerField.FieldType != typeof(string))
                return "G9094锚点失败:footer字段类型=" + footerField.FieldType;
            if (scratchField == null) return "G9094锚点失败:ProfilerGui.Scratch字段缺失";
            if (!scratchField.IsStatic) return "G9094锚点失败:Scratch字段非静态";
            if (scratchField.FieldType != typeof(StringBuilder))
                return "G9094锚点失败:Scratch字段类型=" + scratchField.FieldType;
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9094锚点失败:无方法体";
            if (body.ExceptionHandlingClauses != null && body.ExceptionHandlingClauses.Count != 0)
                return "G9094锚点失败:异常处理区数=" + body.ExceptionHandlingClauses.Count + "要求0";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9094锚点失败:IL为空";
            if (il.Length != ExpectedCodeSize)
                return "G9094锚点失败:codeSize=" + il.Length + "要求" + ExpectedCodeSize;
            string baselineErr = Gate.VerifyTargetBaseline("G9094", targetMethod, ExpectedCodeSize, ExpectedNormIlSha16);
            if (baselineErr != null) return baselineErr;
            MethodInfo mPre = typeof(G9094).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9094 Prefix 方法签名异常";
            return null;
        }

        // 等价改写：分支、写入顺序、字面量全部照原版；返回 false 跳过本体。
        // 线程前提：与宿主共用静态 Scratch，本方法本就只允许主线程调用，故缓存不加锁。
        private static bool Prefix(Verse.ProfilerUI.ProfilerRamTable __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                if (snapshotField == null || footerField == null || scratchField == null)
                {
                    guardedFallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                Waylith.Diagnostics.ProcessMemorySnapshot snap =
                    (Waylith.Diagnostics.ProcessMemorySnapshot)snapshotField.GetValue(__instance);
                if (snap == null) { guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                StringBuilder sb = (StringBuilder)scratchField.GetValue(null);
                if (sb == null) { guardedFallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                sb.Clear();
                sb.Append("resident ");
                sb.Append(Format(snap.ResidentBytes));
                if (snap.HasMappingDetail)
                {
                    sb.Append(" / anonymous ");
                    sb.Append(Format(snap.AnonymousBytes));
                    sb.Append(" / file backed ");
                    sb.Append(Format(snap.FileBackedBytes));
                }
                else
                {
                    sb.Append(" / private ");
                    sb.Append(Format(snap.PrivateBytes));
                }
                if (shadowFailed)
                {
                    // 影子校验发现缓存不可信：本轮交还原逻辑，且此后永久停用缓存。
                    shadowFailed = false;
                    guardedFallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                footerField.SetValue(__instance, sb.ToString());
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9094", e);
                guardedFallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 按字节数缓存 VramProfiler.FormatBytes 的结果；纯函数 ⇒ 键完全决定值。
        private static string Format(long bytes)
        {
            if (cacheDisabled) return Waylith.Profiling.VramProfiler.FormatBytes(bytes);
            string cached;
            if (cache.TryGetValue(bytes, out cached))
            {
                if (!verified.Contains(bytes))
                {
                    // 影子校验点：每个条目在「第一次被复用」时用原版重算一次并逐字比对，之后不再付这笔钱。
                    string fresh = Waylith.Profiling.VramProfiler.FormatBytes(bytes);
                    verified.Add(bytes);
                    if (!string.Equals(fresh, cached, StringComparison.Ordinal))
                    {
                        cache.Remove(bytes);
                        verified.Remove(bytes);
                        shadowMismatches++;
                        shadowFailed = true;
                        cacheDisabled = true;
                        return fresh; // 本条仍返回原版真值，输出逐字不变
                    }
                }
                cacheHits++;
                return cached;
            }
            string value = Waylith.Profiling.VramProfiler.FormatBytes(bytes);
            if (cache.Count >= MaxCacheEntries)
            {
                cache.Clear();
                verified.Clear();
                evictions++;
            }
            cache[bytes] = value;
            cacheMisses++;
            return value;
        }

        public static void Clear()
        {
            hits = 0; cacheHits = 0; cacheMisses = 0; evictions = 0; shadowMismatches = 0; guardedFallbacks = 0;
            cacheDisabled = false; shadowFailed = false;
            cache.Clear(); verified.Clear();
        }

        public static string Report()
        {
            return "G9094 hits=" + hits + " cacheHits=" + cacheHits + " cacheMisses=" + cacheMisses
                + " entries=" + cache.Count + " evictions=" + evictions
                + " shadowMismatch=" + shadowMismatches + " fallbacks=" + guardedFallbacks;
        }
    }
}
