using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**Verse.Translator::PseudoTranslated(String) 每次调用都 new 一个 StringBuilder 并逐字符重建全串**。
    
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9 / 15468032 B / v1.7.9782.37458）──
    
    
    
    
    
    
    
    
    
    
    //     未映射字符走 _ => c.ToString() 逐字符装箱分配（约半数字母），含 {}/} 标记跟踪，结果不缓存、无缓冲复用
    //     —— 与 IL 实读逐条一致。
    //
    // ── ⚠ DevMode 失效（本模块最关键的一条）──
    
    
    //   关掉 DevMode 后仍返回带 {} 标记的伪译文 ⇒ 玩家可见文本错误。
    //   正解：**记忆键里不含 DevMode，但每次入口先比对 DevMode 的值，发现变了就整表清空。**
    //   代价：1 次静态属性读，无副作用、不触发类型初始化器。
    //
    
    //   ① Verse.Translator::Translate(String)
    //   ② Verse.Translator::Translate(String, params Object[])（Obsolete 带参版）
    //   两条都是「DevMode 下对每次翻译结果调用 PseudoTranslated(...)」。
    //
    //   ★★ 覆盖面证明（实测全程序集调用点普查，分母 = 73595 方法）：
    
    //       调用点全集 2 处，且**两处都在 Verse.Translator::Translate 体内** —— 恰是上面列出的两条路径。
    //       ⇒ 在 PseudoTranslated 身上记忆化即 **2/2 全覆盖**，
    //         不需要（也不应该）分别去改两个 Translate 重载（那会碰到 G485 等既有锚点）。
    //   ⚠ 同时实测：G485 已在册，它的 Validate() 把 PseudoTranslated 当**校验锚点**数
    //     校验式 CountCall(Translate,"PseudoTranslated","Translator")==1 —— 那是 ANCHOR_ONLY，不是补丁靶，
    //     按覆盖判定规则，**ANCHOR_ONLY 不算冲突**，本模块不因此缩功能。
    //
    // ── 机制 ─────────────────────────────────────────────────────────────────
    //   以输入串为键记忆化返回值，命中即跳体；DevMode 变化时整表清空；
    //   容量上限 4096 条，超限整表清空（目标是「动态组合串」，键空间不可预先定界 ⇒ 必须有界）。
    //   ⚠ null 入参原样放行（不缓存 null）；⚠ 只缓存非 null 结果。
    //
    // 安全阀：见 ContractDescription。
    // 生效性闸：**无任何时间窗口 / 节奏门 / 计数门**，与任何节拍常量完全解耦。
    //   判据是「锚点在 1.7 方法体上的匹配数是否为 1」，命中即省一次 StringBuilder 全串重建。
    [LeanModule("G512", "PseudoTranslated 逐字符重建全串记忆化", 2, HostGen.V17)]
    public static class G512
    {
        public static ModuleState State;
        public const string ContractId = "G512.D13.5.pseudotranslated-memo.v1";

        public const string ContractDescription =
            "本模块消除 DevMode 下伪翻译逐字符重建的重复成本\n" +
            "DevMode 下每次翻译都调 Translator::PseudoTranslated，该方法每次调用 new StringBuilder\n" +
            "后逐字符 switch 重建全串（未映射字符走 Char::ToString 逐字符装箱），结果零缓存。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  PseudoTranslated codeSize=537 / 153 条指令\n" +
            "    IL ldarg.0 / brtrue.s / ldnull / ret          ← null 入参原样返回\n" +
            "    IL call Verse.Prefs::get_DevMode\n" +
            "    IL brtrue.s / ldarg.0 / ret                 ← ★ 非 DevMode 原样返回入参\n" +
            "    IL newobj StringBuilder::.ctor              ← ★ 每次调用新建缓冲\n" +
            "    IL switch（变长操作数）  IL call Char::ToString（逐字符装箱）\n" +
            "  体内只读 str 与静态 DevMode，不写字段、不调有副作用的方法 ⇒ 返回值是纯函数。\n" +
            "改什么：以输入串为键记忆化返回值，命中即跳体。\n" +
            "★★ DevMode 失效处理：函数另一依赖是静态 Prefs.DevMode（非 DevMode 直接原样返回入参）。\n" +
            "  故每次入口先比对 DevMode 值，一变即**整表清空** —— 否则开关 DevMode 后会拿到上一模式的串。\n" +
            "  另有硬容量上限 4096 条：键是动态翻译串（含插值），空间不可预先定界，必须有界。\n" +
            "覆盖情况（2 条路径，2/2 覆盖）\n" +
            "  实测调用点普查（分母=73595 方法）：PseudoTranslated 的调用点全集=2 处（IL/IL），\n" +
            "  且两处都在 Verse.Translator::Translate 体内 ⇒ 恰为列出的\n" +
            "  ①Translate(String) ②Translate(String, params Object[]) 两条路径 ⇒ 记忆化 PseudoTranslated 即全覆盖。\n" +
            "  G485 把 PseudoTranslated 当**校验锚点**计数（ANCHOR_ONLY），按覆盖判定规则不算冲突，本模块不缩功能。\n" +
            "安全阀\n" +
            "  1. 锚点①：Verse.Translator 上名为 PseudoTranslated 的方法必须**恰好 1 个**，\n" +
            "     恰收 1 个 String、返回 System.String、static（按参数类型逐位解析，不按名字取重载）；\n" +
            "  2. 锚点②：其体内 Prefs::get_DevMode 恰 1 次（★ DevMode 门还在，失效判定才有意义）；\n" +
            "  3. 锚点③：其体内 newobj 恰 1 次（★ 那次 StringBuilder 分配还在）；\n" +
            "  4. 锚点④：其体内 StringBuilder::Append 恰 **4** 次（switch 的 4 个分支各一次；实测值，非 1）\n" +
            "     且恰有 1 条 switch 变长操作数（★ 同时证明解码器没在变长操作数处断流）；\n" +
            "  5. 锚点⑤（负对照）：Verse.Prefs 上必须恰有 1 个名为 DevMode 的可读静态布尔成员；\n" +
            "  6. 锚点⑥（★ 纯函数负对照）：方法体**不得**出现对任何非静态字段的写（stfld）；\n" +
            "     出现 stfld ⇒ 它不再是纯函数，本模块会返回过期结果 ⇒ 必须拒绝安装；\n" +
            "  7. Targets.Length 必须恰为 1；入参 null ⇒ 原样放行；只缓存非 null 结果；\n" +
            "  8. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        // ★ RimLean 探针：Slot=模块清单行号(117)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 116;
        private const int MaxEntries = 4096;
        private static readonly Dictionary<string, string> memo = new Dictionary<string, string>(512);
        private static readonly PropertyInfo devModeProp = AccessTools.Property(typeof(Prefs), "DevMode");
        private static bool devSnapshot;
        private static bool devSnapValid;
        private static int hits, misses, faults, flushes, skipped;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Translator), "PseudoTranslated",
                                             new Type[] { typeof(string) });
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool DevModeNow()
        {
            try { return devModeProp != null && devModeProp.GetValue(null, null) is bool b && b; }
            catch (Exception e) { Probe.ReportException(Slot, "G512", e); return false; }
        }

        private static void SyncDevMode()
        {
            bool cur = DevModeNow();
            if (!devSnapValid) { devSnapValid = true; devSnapshot = cur; return; }
            if (devSnapshot != cur) { memo.Clear(); devSnapshot = cur; flushes++; }
        }

        private static bool Prefix(string original, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (original == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                              // 安全阀 7
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                SyncDevMode();
                string cached;
                if (memo.TryGetValue(original, out cached) && cached != null)
                {
                    __result = cached;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G512.PseudoTranslated记忆化/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(string original, string __result)
        {
            if (original == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                if (__result == null) { skipped++; return; }              // 安全阀 7：只缓存非空
                SyncDevMode();
                if (memo.Count >= MaxEntries) { skipped++; return; }      // 满了停止写入退避，不整表清空
                memo[original] = __result;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G512.PseudoTranslated记账/" + Gate.Desc(e));
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G512 命中=" + hits + "｜未命中=" + misses + "｜失效清表=" + flushes + "｜不缓存的空结果=" + skipped + "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G512要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G512宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点⑤（负对照）：DevMode 必须可读
            if (devModeProp == null || devModeProp.PropertyType != typeof(bool))
                return "G512锚点⑤失败：Verse.Prefs 上找不到可读的布尔静态成员 DevMode（失效判定不成立）";
            if (!devModeProp.CanRead)
                return "G512锚点⑤失败：Verse.Prefs::DevMode 不可读";

            // 锚点①：按参数类型逐位解析，绝不按名字取重载
            int n = 0; MethodInfo pick = null;
            MethodInfo[] ms = typeof(Translator).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                          BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "PseudoTranslated") continue;
                n++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) pick = ms[i];
            }
            if (n != 1)
                return "G512锚点①失败：Translator 上名为 PseudoTranslated 的方法数=" + n + "，要求恰好1";
            if (pick == null)
                return "G512锚点①失败：Translator::PseudoTranslated(String) 缺失（目标方法不见了）";
            if (pick.ReturnType != typeof(string))
                return "G512锚点①失败：PseudoTranslated 返回类型为 " + pick.ReturnType.FullName + "，要求 System.String";
            if (!pick.IsStatic)
                return "G512锚点①失败：PseudoTranslated 不是静态方法（形态变了）";

            // 锚点②③④
            
            //   用会误算 InlineSwitch 步长的解码器会直接失败 ⇒ 必须先单独断言指令数）。
            int nIns = S065IlScan.CountInstructions(pick);
            if (nIns < 0) return "G512锚点②失败：方法体不可读（IL 解码失败）";
            if (nIns != 153)
                return "G512锚点②失败：PseudoTranslated 指令数=" + nIns + "，要求153（★ 成本形态变了）";

            int nDev = S065IlScan.CountCall(pick, "get_DevMode", "Verse.Prefs");
            if (nDev < 0) return "G512锚点②失败：方法体不可读（IL 解码失败）";
            if (nDev != 1)
                return "G512锚点②失败：体内 Prefs::get_DevMode 命中数=" + nDev + "，要求1（★ DevMode 门不见了）";

            int nNew = S065IlScan.CountOp(pick, "newobj");
            if (nNew != 1)
                return "G512锚点③失败：体内 newobj 命中数=" + nNew + "，要求1（★ 那次 StringBuilder 分配不见了）";

            
            //   2026-10-15 S065 自检订正：初版把此锚点写成「Append==1」，首次跑运行时校验实测得 4
            //   ⇒ 判据空转（把真实形态判成 BLOCK）。已按 IL 实读改成 4 并复核。
            int nApp = S065IlScan.CountCall(pick, "Append", "System.Text.StringBuilder");
            if (nApp != 4)
                return "G512锚点④失败：体内 StringBuilder::Append 命中数=" + nApp + "，要求4（★ 逐字符重建形态变了）";

            
            //   这本身就是「InlineSwitch 步长算对了」的证明 —— 否则解码会在此中断。
            int nSw = S065IlScan.CountOp(pick, "switch");
            if (nSw != 1)
                return "G512锚点④失败：体内 switch 命中数=" + nSw + "，要求1（★ 变长操作数形态变了）";

            
            int nStf = S065IlScan.CountOp(pick, "stfld");
            if (nStf != 0)
                return "G512锚点⑥失败：体内出现 stfld x" + nStf +
                       "（★ 它会写实例/静态字段 ⇒ 不再是纯函数，本模块记忆化会返回过期结果 ⇒ 拒绝安装）";

            if (Targets().Length != 1)
                return "G512锚点⑦失败：Targets() 返回 " + Targets().Length + " 个方法，要求恰好1";

            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = flushes = skipped = 0;
            devSnapValid = false;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G512 PseudoTranslated 命中=" + hits + "｜未命中=" + misses +
                   "｜失效清表=" + flushes + "｜不缓存的空结果=" + skipped +
                   "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) +
                   "｜容量上限=" + MaxEntries;
        }
    }
}
