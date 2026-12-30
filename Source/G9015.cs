// ============================================================================
// G9015 - Verse.ProfilerUI.Window_FrameProfiler::AppendAllocTail(StringBuilder,long,int,int,int,int,long)




// ============================================================================
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9015", "帧分析器分配尾串：同输入复用已格式化文本", 3, HostGen.V17)]
    public static class G9015
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（810）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 807;
        public const string ContractId = "G9015.VC-RH-FRAME_PROFILER_WINDOW.alloc-tail-memo.v1";
        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.Window_FrameProfiler::AppendAllocTail(StringBuilder,long,int,int,int,int,long)@0x06003F30。\n" +
            "消除的成本：该方法每次调用要做 17 处调用（14 次 StringBuilder 追加、2 次 AppendAllocBytes 插值格式化、1 次 Int32.ToString(\"n0\")），其中 ToString 与插值每帧都产生新字符串。\n" +
            "行为严格等价依据：方法体零字段访问，输出只由 6 个数值入参与当前 culture 决定；键用精确相等（不用哈希），命中时把上次原方法真实产出的尾段原样追加，从不自行推算文本。\n" +
            "安全阀：Gate 关闭、未解析、键不符、culture 变换、任何异常 => return true 交还原生执行。\n" +
            "触发条件：同一 (6 入参, culture) 组合被第二次及以后调用。";

        // ---- 实测锚点（数字来自 2026-12-16 对 Assembly-CSharp.dll 的只读实读；Validate 内以自校准结构断言复核，不硬编码 norm 指纹）----
        private const int TargetCodeSize = 190;
        private const int ExpectedCall = 3;       // 2xAppendAllocBytes + 1xInt32::ToString
        private const int ExpectedCallvirt = 14;  
        private const int ExpectedLdstr = 11;
        private const int ExpectedArgCount = 7;

        private static Type windowType;
        private static MethodInfo targetMethod;
        private static bool resolved;

        // ---- 单键记忆（容量 1）：键 = 6 个数值入参 + culture 对象 ----
        // [ThreadStatic]：即便被非主线程调用也各用一份，杜绝键与文本撕裂的跨线程错配
        [ThreadStatic] private static long kAllocBytes, kPromoted;
        [ThreadStatic] private static int kAllocCount, kGen0, kGen1, kGen2;
        [ThreadStatic] private static CultureInfo kCulture;
        [ThreadStatic] private static bool cacheValid;
        [ThreadStatic] private static char[] cachedChars;
        [ThreadStatic] private static int cachedLen;
        // 异常安全：只有原方法正常跑完的那一次才允许记账（原方法抛异常时 Postfix 不执行）
        [ThreadStatic] private static bool capturePending;

        private static long hits, misses, recorded, fallbacks;
        private static long negCtlExceptions; // Validate 负对照专用计数：与 Probe 运行期异常槽彻底隔离（见 ReportResolveFailure）

        // 诊断去重：同一 (token, site, 异常类型) 只记首条（T11-A §5-B），防 Validate 循环里异常刷爆日志。
        private static readonly HashSet<string> resolveDiagSeen = new HashSet<string>(StringComparer.Ordinal);
        private static readonly object resolveDiagLock = new object();

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                Type t = AccessTools.TypeByName("Verse.ProfilerUI.Window_FrameProfiler");
                if (t == null) return;
                MethodInfo m = AccessTools.Method(t, "AppendAllocTail", new Type[]
                {
                    typeof(StringBuilder), typeof(long), typeof(int), typeof(int), typeof(int), typeof(int), typeof(long)
                });
                if (m == null) return;
                windowType = t;
                targetMethod = m;
                resolved = true;
            }
            catch (Exception ex)
            {
                if (State != null) State.Reason = "G9015 解析失败/" + Gate.Desc(ex);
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
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9015), "Prefix");
            MethodInfo post = AccessTools.Method(typeof(G9015), "Postfix");
            if (pre == null || post == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        // =====================================================================
        // Validate：代际 + 靶形态 + 自校准结构断言 + 负对照（不硬编码 norm 指纹）
        // =====================================================================
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9015要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9015宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            Resolve();
            Type wt = windowType;
            MethodInfo t = targetMethod;
            if (wt == null) return "G9015锚点：Verse.ProfilerUI.Window_FrameProfiler 未解析到";
            if (t == null) return "G9015锚点：AppendAllocTail(StringBuilder,Int64,Int32,Int32,Int32,Int32,Int64) 未解析到";
            if (t.DeclaringType != wt)
                return "G9015锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic) return "G9015锚点：目标变成实例方法，1.7 实测为静态方法（首参就是 builder）";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != ExpectedArgCount) return "G9015锚点：形参数=" + ps.Length + "，1.7 实测 7";
            if (ps[0].ParameterType != typeof(StringBuilder) || ps[1].ParameterType != typeof(long)
                || ps[2].ParameterType != typeof(int) || ps[3].ParameterType != typeof(int)
                || ps[4].ParameterType != typeof(int) || ps[5].ParameterType != typeof(int)
                || ps[6].ParameterType != typeof(long))
                return "G9015锚点：形参类型漂移，1.7 实测 (StringBuilder, Int64, Int32, Int32, Int32, Int32, Int64)";
            if (t.ReturnType != typeof(void))
                return "G9015锚点：返回类型=" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            byte[] il = IlOf(t);
            if (il == null) return "G9015锚点：取不到 IL 字节数组";
            if (il.Length != TargetCodeSize)
                return "G9015锚点：方法体长度=" + il.Length + "，1.7 实测 " + TargetCodeSize + " 字节（宿主换代或改版则本模块不自证）";

            
            
            
            // 为什么这样加窄：零字段访问是键完备性（输出=f(6入参,culture)）的直接证明，必须逐字节复核而非抄历史计数。
            IlBody body;
            if (!SafeIlReader.TryDecode(t, null, out body) || body == null || body.Instructions == null)
                return "G9015锚点：IL 解码失败";
            if (CountOpcode(body, 0x7B) + CountOpcode(body, 0x7E) + CountOpcode(body, 0x7D) + CountOpcode(body, 0x7C) != 0)
                return "G9015锚点：方法体出现字段访问指令，本模块键完备性（零字段访问）的证明不再成立";
            if (CountOpcode(body, 0x73) != 0)
                return "G9015锚点：方法体出现 newobj，1.7 实测 0";
            int nCall = CountOpcode(body, 0x28), nCallvirt = CountOpcode(body, 0x6F), nLdstr = CountOpcode(body, 0x72);
            if (nCall != ExpectedCall)
                return "G9015锚点：call 数=" + nCall + "，1.7 实测 " + ExpectedCall + "（2xAppendAllocBytes + 1xInt32::ToString）";
            if (nCallvirt != ExpectedCallvirt)
                return "G9015锚点：callvirt 数=" + nCallvirt + "，1.7 实测 " + ExpectedCallvirt;
            if (nLdstr != ExpectedLdstr)
                return "G9015锚点：ldstr 数=" + nLdstr + "，1.7 实测 " + ExpectedLdstr;

            Module mod = t.Module;
            int nAllocBytes = 0, nToString = 0, nAppStr = 0, nAppInt = 0, nAppChar = 0, nUnknown = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x28 && ins.OpCode != 0x6F) continue;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, null, null, out member, out error)) { nUnknown++; continue; }
                MethodBase callee = member as MethodBase;
                if (callee == null) { nUnknown++; continue; }
                string dt = callee.DeclaringType == null ? "" : callee.DeclaringType.FullName;
                ParameterInfo[] cp = callee.GetParameters();
                if (dt == "Verse.ProfilerUI.ProfilerTreeModel" && callee.Name == "AppendAllocBytes") nAllocBytes++;
                else if (dt == "System.Int32" && callee.Name == "ToString") nToString++;
                else if (dt == "System.Text.StringBuilder" && callee.Name == "Append")
                {
                    if (cp.Length == 1 && cp[0].ParameterType == typeof(string)) nAppStr++;
                    else if (cp.Length == 1 && cp[0].ParameterType == typeof(int)) nAppInt++;
                    else if (cp.Length == 1 && cp[0].ParameterType == typeof(char)) nAppChar++;
                    else nUnknown++;
                }
                else nUnknown++;
            }

            if (nUnknown != 0) return "G9015锚点：出现未知被调者 " + nUnknown + " 处（被调集合漂移）";
            if (nAllocBytes != 2) return "G9015锚点：AppendAllocBytes 调用=" + nAllocBytes + "，1.7 实测应为 2";
            if (nToString != 1) return "G9015锚点：Int32::ToString 调用=" + nToString + "，1.7 实测应为 1";
            if (nAppStr != 9 || nAppInt != 3 || nAppChar != 2)
                return "G9015锚点：Append 重载分布=" + nAppStr + "/" + nAppInt + "/" + nAppChar + "，1.7 实测应为 9/3/2";

            MethodInfo pre = typeof(G9015).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9015 Prefix 方法签名异常";
            MethodInfo post = typeof(G9015).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9015 Postfix 方法签名异常";

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(wt, "AppendAllocTailX", new Type[] { typeof(StringBuilder) }) != null)
                return "G9015负对照失守：编造方法竟然存在（判据空转）";
            if (AccessTools.Field(wt, "summaryTailX") != null)
                return "G9015负对照失守：编造字段竟然存在（判据空转）";
            if (ResolveMethodSafe(mod, body.Instructions.Length > 0 ? body.Instructions[0].Token : 0, "negctl182") != null)
                return "G9015负对照失守：IL 竟然解析出方法（判据空转）";
            return null;
        }

        private static byte[] IlOf(MethodBase owner)
        {
            try
            {
                MethodBody body = owner.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9015", e); return null; }
        }

        private static int CountOpcode(IlBody body, int opcode)
        {
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
                if (body.Instructions[i].OpCode == opcode) n++;
            return n;
        }

        // site: 调用点溯源标签 —— "negctl182"=负对照解析（保留解析失败探针）；Validate 内被调者扫描已切换为 SafeIlReader 边界解码 + TryResolveToken。
        private static MethodBase ResolveMethodSafe(Module module, int token, string site)
        {
            try { return module == null ? null : module.ResolveMethod(token); }
            // 资源型/线程中止异常不吞（DESIGN §2.4 / T11-C R2-#10）：交由 SafeCatch 判据，致命异常原样上抛。
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                ReportResolveFailure(token, site, e);
                return null;
            }
        }

        private static void ReportResolveFailure(int token, string site, Exception e)
        {
            string exType = e.GetType().FullName ?? "未知类型";
            string key = token.ToString("X8", CultureInfo.InvariantCulture) + "|" + site + "|" + exType;
            bool first;
            lock (resolveDiagLock)
            {
                first = resolveDiagSeen.Add(key);
            }
            // 首条才写一行去重诊断日志（含 token/site/ex 三要素）；结构化异常记录仍走 Probe。
            if (first)
            {
                string msg = "[RimLean] G9015 resolve-fail token=0x" + token.ToString("X8", CultureInfo.InvariantCulture) + " site=" + site + " ex=" + exType;
                try { Log.Message(msg); } catch (Exception) { }
            }
            if (site == "negctl182")
            {
                // ★ 预期负对照（无效 token 必然解析失败）：只记本模块负对照计数，绝不写 Probe 运行期异常槽；
                //   否则 Validate 跑一次即把主行异常计数污染为 1（Prefix 未被调、calls=0 时尤为误导）。真实运行期异常（Prefix/Postfix catch）仍如实走 Probe。
                negCtlExceptions++;
                return;
            }
            Probe.ReportException(Slot, "G9015", e);
        }

        // =====================================================================
        // Prefix：键命中就直接复用上次的尾段文本并短路原体
        // 静态靶：__0 就是 builder 本身，不存在 __instance。
        // =====================================================================
        private static bool Prefix(StringBuilder __0, long __1, int __2, int __3, int __4, int __5, long __6, out int __state)
        {
            __state = -1;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                CultureInfo cul = CultureInfo.CurrentCulture;
                if (cacheValid && ReferenceEquals(cul, kCulture)
                    && kAllocBytes == __1 && kAllocCount == __2 && kGen0 == __3
                    && kGen1 == __4 && kGen2 == __5 && kPromoted == __6)
                {
                    if (cachedLen > 0) __0.Append(cachedChars, 0, cachedLen);
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false; // 短路：跳过原 17 处调用链
                }
                if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 保全原体的空引用行为（原体在此处必 NRE）
                __state = __0.Length;
                capturePending = true;
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9015", e);
                capturePending = false;
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // =====================================================================
        // Postfix：原方法跑完后把它的真实尾段文本记进缓存（不自行推算）
        // =====================================================================
        private static void Postfix(StringBuilder __0, long __1, int __2, int __3, int __4, int __5, long __6, int __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__state < 0 || !capturePending) return;
            capturePending = false;
            try
            {
                int len = __0.Length - __state;
                if (len < 0) return;
                if (cachedChars == null || cachedChars.Length < len) cachedChars = new char[Math.Max(32, len)];
                if (len > 0) __0.CopyTo(__state, cachedChars, 0, len);
                cachedLen = len;
                kAllocBytes = __1; kAllocCount = __2; kGen0 = __3; kGen1 = __4; kGen2 = __5; kPromoted = __6;
                kCulture = CultureInfo.CurrentCulture;
                cacheValid = true;
                recorded++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9015", e);
                cacheValid = false;
                fallbacks++;
            }
        }

        public static void Clear()
        {
            windowType = null;
            targetMethod = null;
            resolved = false;
            cacheValid = false;
            cachedChars = null;
            cachedLen = 0;
            kCulture = null;
            capturePending = false;
            hits = misses = recorded = fallbacks = 0;
            negCtlExceptions = 0;
        }

        public static string Report()
        {
            return "G9015 命中=" + hits + "｜未命中=" + misses + "｜已登记=" + recorded +
                   "｜故障回落=" + fallbacks + "｜缓存=" + (cacheValid ? cachedLen + "字符" : "空") + "｜负对照异常=" + negCtlExceptions;
        }
    }
}
