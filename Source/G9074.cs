// ============================================================================
// G9074 · 火焰图帧名生成：数字直接写进复用缓冲，省掉两次临时串
//   S1_P040（Tier_S1_Fast）· 原批 Batch_06 [096/174] · 频率 HOT_FRAME

//   ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::

//


//   Verse.ProfilerUI.ProfilerFlamechartWidget::FrameName(Int32)


//     frameNames 字段：实例字段，类型 System.Collections.Generic.Dictionary<Int32,String>
//     逐指令结构：




//       未命中:





//
// ---- 成本本体 -------------------------------------------------------------
//   未命中分支每次新帧号都要付两次分配：Int32::ToString() 的临时串 +
//   String::Concat 的拼接结果串。实时录制时帧号一直增加，该分支每帧都走。
//   字典命中早退、>512 清库护栏、set_Item 回填语义全部保持原样。
//
// ---- 本模块做什么 ---------------------------------------------------------
//   Prefix 完整重放该方法（28 条指令的等价体），只在「构造帧名」这一步换成
//   BuildFrameName：把 "Frame " 与前缀十进制数字直接写进 [ThreadStatic] 的

//   其余步骤与顺序逐条对应：TryGetValue 命中即返回；Count>512 才 Clear；
//   建好的串写回字典并返回。
//
// ---- 严格等价性论证 -------------------------------------------------------

//   （默认 G 格式不含分组符，数字字形不随文化变化）=> 缓冲内容与
//   "Frame " + frameIndex.ToString() 逐字相同。
//   frameIndex < 0 时直接回落原表达式（负号可能随文化变化，不自行拼）。
//   缓存命中 / 未命中 / 超容量清库三条路径的字典读写序与原体一致；
//   不调用随机数、不写存档、不改 frameIndex 与阈值、无跨帧持有。
//
// ---- 安全阀 ---------------------------------------------------------------
//   State 不可用、frameNames 注入为空、任何异常 => return true 交还原生执行。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9074", "火焰图帧名生成：数字直写复用缓冲省两次临时串", 1, HostGen.V17)]
    public static class G9074
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（832）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 831;

        public const string ContractId =
            "G9074.VC-RH-PROFILER_FLAMECHART_TEXT_FORMAT.frame-name-buffer.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerFlamechartWidget::FrameName(int)@0x06003D49"
            + "（1.7 实读：实例方法 / 80 字节 / 28 条指令 / 返回 String）。"
            + "消除的成本：未命中分支的 Int32::ToString 临时串 + String::Concat 拼接串（每帧每新帧号两次分配）。"
            + "做法：Prefix 等价重放该方法，帧名改由 BuildFrameName 把固定前缀与十进制数字直接写进 [ThreadStatic] 复用缓冲，"
            + "一次 new string(buf,0,len) 出结果；命中早退、Count>512 清库、写回字典三步保持原序。"
            + "行为严格等价依据：非负帧号的 Int32.ToString 即无分组无前导零的 ASCII 十进制，缓冲内容与"
            + "\"Frame \"+frameIndex.ToString 逐字相同；负帧号回落原表达式；不调随机数、不写存档、不改阈值。"
            + "安全阀：State 不可用、frameNames 注入为空、任何异常 => return true 交还原生执行。"
            + "触发条件：RebuildZones 每帧为未登记的帧号取帧名时。";

        // ── 1.7 实测锚点（只从这里改；改坏任一 => Validate 由 PASS 转阻断）──
        private const int TargetCodeSize = 80;
        private const int TargetInsns = 28;
        private const int TargetTryGetValue = 1;
        private const int TargetGetCount = 1;
        private const int TargetClear = 1;
        private const int TargetSetItem = 1;
        private const int TargetIntToString = 1;
        private const int TargetConcat = 1;
        private const int TargetFrameNamesAccess = 4;
        private const int TargetPrefixLdstr = 1;
        private const string NamePrefix = "Frame ";
        private const int CapacityGuard = 512;

        private static Type widgetType;
        private static MethodInfo targetMethod;
        private static FieldInfo frameNamesField;
        private static MethodInfo prefixMethod;
        private static bool resolved;

        // 每线程一份的构造缓冲：容量有界（32 字符 >= 6 前缀 + 11 位数字），
        // 只在本线程内复用，不跨帧持有任何宿主对象。
        [ThreadStatic] private static char[] nameBuffer;

        private static long hits;
        private static long built;
        private static long bypassed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径上重试反射
            try
            {
                widgetType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerFlamechartWidget");
                if (widgetType == null) return;
                targetMethod = FindTarget();
                frameNamesField = AccessTools.Field(widgetType, "frameNames");
                prefixMethod = AccessTools.Method(typeof(G9074), "Prefix",
                    new Type[] { typeof(int), typeof(Dictionary<int, string>), typeof(string).MakeByRefType() });
            }
            catch (Exception ex)
            {
                targetMethod = null;
                frameNamesField = null;
                prefixMethod = null;
                if (State != null) State.Reason = "G9074 解析失败/" + Gate.Desc(ex);
            }
        }

        // 方法名相同不等于唯一：逐个核形参签名与 STATIC 极性，重载歧义一律不认。
        private static MethodInfo FindTarget()
        {
            if (widgetType == null) return null;
            MethodInfo[] all = widgetType.GetMethods(BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m.Name != "FrameName") continue;
                ParameterInfo[] p = m.GetParameters();
                if (p.Length != 1 || p[0].ParameterType != typeof(int)) continue;
                if (m.ReturnType != typeof(string)) continue;
                if (found != null) return null; // 重载歧义：不猜
                found = m;
            }
            return found;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 本模块不带 [HarmonyPatch] 类级目标，必须自己给出安装入口（Core 的安装序第一条）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        // =================================================================
        // Prefix：等价重放 FrameName 的 28 条指令，只把帧名构造换成缓冲写法。
        //   ___frameNames 按字段名注入（形参名必须逐字为 ___frameNames）。
        //   任何一步不成立就 return true，交还原生执行。
        // =================================================================
        private static bool Prefix(int frameIndex, Dictionary<int, string> ___frameNames, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (___frameNames == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                string cached;
                if (___frameNames.TryGetValue(frameIndex, out cached))
                {
                    __result = cached;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false; 
                }
                if (___frameNames.Count > CapacityGuard) ___frameNames.Clear();
                string text = BuildFrameName(frameIndex);
                ___frameNames[frameIndex] = text;
                __result = text;
                built++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9074", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // 非负帧号：前缀 + ASCII 十进制数字，写入复用缓冲后一次成串。
        // 负帧号：负号可能随文化变化，直接回落原表达式求值。
        public static string BuildFrameName(int frameIndex)
        {
            if (frameIndex < 0) return NamePrefix + frameIndex.ToString();

            char[] buf = nameBuffer;
            if (buf == null) { buf = new char[32]; nameBuffer = buf; }

            int pos = 0;
            for (int i = 0; i < NamePrefix.Length; i++) buf[pos++] = NamePrefix[i];

            int digits = 1;
            for (int v = frameIndex; v >= 10; v /= 10) digits++;
            int end = pos + digits;
            int rest = frameIndex;
            for (int i = end - 1; i >= pos; i--)
            {
                buf[i] = (char)('0' + (rest % 10));
                rest /= 10;
            }
            return new string(buf, 0, end);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9074 要求 G0 合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9074 仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (widgetType == null)
                return "G9074 目标类型缺失：Verse.ProfilerUI.ProfilerFlamechartWidget";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9074 目标方法缺失或重载歧义：FrameName(int)";
            if (t.DeclaringType != widgetType)
                return "G9074 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9074 目标极性错误：1.7 实测为实例方法（mdStatic=False）";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(int) || ps[0].Name != "frameIndex")
                return "G9074 目标形参异常：要求 int frameIndex（形参名不符会让补丁静默挂 0 个）";
            if (t.ReturnType != typeof(string))
                return "G9074 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.String";

            FieldInfo f = frameNamesField;
            if (f == null) return "G9074 锚点：frameNames 字段缺失";
            if (f.IsStatic) return "G9074 锚点：frameNames 为静态字段，1.7 实测为实例字段";
            if (f.FieldType != typeof(Dictionary<int, string>))
                return "G9074 锚点：frameNames 类型=" + f.FieldType.FullName + "，1.7 实测 Dictionary<Int32,String>";

            MethodInfo pre = prefixMethod;
            if (pre == null) return "G9074 Prefix 方法签名异常";
            if (!pre.IsStatic) return "G9074 Prefix 必须为静态方法";
            if (pre.ReturnType != typeof(bool)) return "G9074 Prefix 返回类型=" + pre.ReturnType + "，Harmony 要求 Boolean";
            ParameterInfo[] pp = pre.GetParameters();
            bool argBound = false;
            bool fieldBound = false;
            bool resultBound = false;
            for (int i = 0; i < pp.Length; i++)
            {
                if (pp[i].Name == "frameIndex" && pp[i].ParameterType == typeof(int)) argBound = true;
                if (pp[i].Name == "___frameNames" && pp[i].ParameterType == typeof(Dictionary<int, string>)) fieldBound = true;
                if (pp[i].Name == "__result" && pp[i].ParameterType == typeof(string).MakeByRefType()) resultBound = true;
            }
            if (!argBound) return "G9074 Prefix 形参绑定不符：缺少与宿主逐字同名同型的 frameIndex(Int32)";
            if (!fieldBound) return "G9074 Prefix 缺 ___frameNames(Dictionary<Int32,String>) 字段注入形参";
            if (!resultBound) return "G9074 Prefix 缺 ref __result 返回值注入形参";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9074 锚点：FrameName codeSize=" + cs + "，1.7 实测 " + TargetCodeSize
                     + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9074 锚点：FrameName 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int tgv = S062IlScan.CountCall(t, "TryGetValue", "Dictionary");
            if (tgv != TargetTryGetValue)
                return "G9074 锚点：Dictionary::TryGetValue=" + tgv + "，1.7 实测 " + TargetTryGetValue;
            int cnt = S062IlScan.CountCall(t, "get_Count", "Dictionary");
            if (cnt != TargetGetCount)
                return "G9074 锚点：Dictionary::get_Count=" + cnt + "，1.7 实测 " + TargetGetCount;
            int clr = S062IlScan.CountCall(t, "Clear", "Dictionary");
            if (clr != TargetClear)
                return "G9074 锚点：Dictionary::Clear=" + clr + "，1.7 实测 " + TargetClear;
            int si = S062IlScan.CountCall(t, "set_Item", "Dictionary");
            if (si != TargetSetItem)
                return "G9074 锚点：Dictionary::set_Item=" + si + "，1.7 实测 " + TargetSetItem;
            int its = S062IlScan.CountCall(t, "ToString", "Int32");
            if (its != TargetIntToString)
                return "G9074 锚点：Int32::ToString=" + its + "，1.7 实测 " + TargetIntToString;
            int cc = S062IlScan.CountCall(t, "Concat", "String");
            if (cc != TargetConcat)
                return "G9074 锚点：String::Concat=" + cc + "，1.7 实测 " + TargetConcat;
            int fna = S062IlScan.CountField(t, "frameNames", "ProfilerFlamechartWidget");
            if (fna != TargetFrameNamesAccess)
                return "G9074 锚点：frameNames 访问=" + fna + "，1.7 实测 " + TargetFrameNamesAccess;
            int pfx = S062IlScan.CountLdstr(t, NamePrefix);
            if (pfx != TargetPrefixLdstr)
                return "G9074 锚点：ldstr \"" + NamePrefix + "\" 命中=" + pfx + "，1.7 实测 " + TargetPrefixLdstr;

            // ── 负对照：判据必须能 fail，否则是恒真闸 ──────────────────────
            if (AccessTools.Method(widgetType, "FrameNameX", new Type[] { typeof(int) }) != null)
                return "G9074 负对照失守：编造方法 FrameNameX 竟然存在（判据空转）";
            if (AccessTools.Field(widgetType, "frameNamesX") != null)
                return "G9074 负对照失守：编造字段 frameNamesX 竟然存在（判据空转）";
            if (S062IlScan.CountLdstr(t, "Frame") != 0)
                return "G9074 负对照失守：前缀无空格的字面量也被算作命中（判据过宽）";

            // ── 帧名构造自校准：非负全等、负号回落两向都核 ────────────────
            for (int i = 0; i <= 4096; i++)
            {
                string want = NamePrefix + i.ToString();
                string got = BuildFrameName(i);
                if (got != want)
                    return "G9074 自校准失败：帧号 " + i + " 期望 \"" + want + "\"，实测 \"" + got + "\"";
            }
            int[] edge = new int[] { int.MaxValue, 9, 10, 99, 100, 999, 1000, 99999, -1, -10, -123456789, int.MinValue };
            for (int i = 0; i < edge.Length; i++)
            {
                string want = NamePrefix + edge[i].ToString();
                string got = BuildFrameName(edge[i]);
                if (got != want)
                    return "G9074 自校准失败：边界帧号 " + edge[i] + " 期望 \"" + want + "\"，实测 \"" + got + "\"";
            }
            return null;
        }

        public static void Clear()
        {
            widgetType = null;
            targetMethod = null;
            frameNamesField = null;
            prefixMethod = null;
            resolved = false;
            nameBuffer = null;
            hits = 0;
            built = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9074 命中=" + hits + "｜新建=" + built + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
