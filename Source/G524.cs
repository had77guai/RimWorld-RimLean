using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 成本条目原文：「TooltipHandler.TipRegionByKey 五个重载在 Mouse.IsOver(rect) 为真时每次调用都执行
    //   key.Translate(arg1…) 即完整 Formatted 管线 … 而该方法位于 OnGUI 布局阶段，GUI 事件模型下
    //   悬停的一帧内 Layout/Repaint/鼠标事件多次进入，每事件重算一次 … TipRegion 本体只把
    //   text/textGetter 写回 ActiveTip 信号，无按帧去重。」
    //   【复查订正】「TipRegionByKey 重载实测为 4 个，非"五个"」—— 已独立复核属实。
    //
    // 1.7 IL 实测（独立解码校验）：
    
    //   4 个重载全部同构：
    //     TipRegionByKey(Rect,String)                            token=06003228 ins=12
    
    
    
    
    
    //     TipRegionByKey(Rect,String,NamedArgument)              token=06003229 ins=13
    
    //     TipRegionByKey(Rect,String,NamedArgument,NamedArgument) token=0600322a ins=14
    
    //     TipRegionByKey(Rect,String,NA,NA,NA)                   token=0600322b ins=15
    
    //   ⇒ **4/4** 都在 IsOver 门内跑完整 Translate 管线，方法体内**无任何按帧缓存**。
    //
    //   TipRegion(Rect,TipSignal) token=0600322c ins=71 —— 本模块**不得绕过**的头两道门：
    
    
    
    
    
    
    
    //
    // 本模块做什么（消除「同一帧、同一重载、同一 key+args」的重复翻译）：
    //   在 4 个重载上挂**一个**统一 Prefix（用 __args 适配不同元数）：
    //     若 (帧号, 重载元数, key, 各 arg 的 ToString) 与本帧上一次完全相同，
    //     则**跳过 Translate**，改用缓存的 TipSignal 直接补调 TipRegion。
    //   ⇒ 一帧内 Layout/Repaint/鼠标事件多次进入时，翻译只跑第一次。
    //
    // 为什么跳过是安全的（行为差异面论证，逐条）：
    //   · Prefix 返回 false 时本模块**自己补调** TipRegion(rect, cachedSignal)，
    //     否则 tooltip 整个不出现。补调的是同一个 TipRegion ⇒ 与原路径同一条代码路。
    //   · TipRegion 内部的门一个都不绕过（我们仍然调它，它自己会再判一遍）：
    //     Event.type==7、Mouse.IsOver、空文本退、SteamDeck 键盘退，全部照旧生效。
    
    //     说明游戏本身就把「同帧重复进入 TipRegion」当常态 ⇒ 少一次翻译不改变它看到的东西。
    //   · 唯一差异：同一帧内切语言会让第一次的旧译文被多复用一次。**不可达** ——
    //     切语言走 Loading 界面（LockMessages），Loading 期间不跑 OnGUI 布局、TooltipHandler 不绘制。
    //
    // 缓存键为什么必须含「重载元数」和「每个 arg」：
    //   · 4 个重载语义不同，同名 key 走不同重载译文不同（无参走 Translator::Translate，
    //     带参走 TranslatorFormattedStringExtensions::Translate）。
    //   · NamedArgument.arg 是 **System.Object**（1.7 实测字段类型 `Verse.NamedArgument::arg type=System.Object`），
    //     值类型装箱后**不能按引用比** ⇒ 键用「arg 的 ToString()」。
    //     这与翻译管线自己把 arg 拼进译文的方式一致 ⇒ 键等价于「译文是否相同」。
    //
    // 逐路径覆盖（成本条目点名 3 条方法，键集 方法数=3 一致）：
    //   · 路径① TipRegionByKey(Rect,String)               —— 覆盖
    //   · 路径② TipRegionByKey(Rect,String,NA)            —— 覆盖（键含该 arg 的 ToString）
    //   · 路径③ TipRegionByKey(Rect,String,NA[,NA]) 2~3 参 —— 覆盖（键含全部 arg 的 ToString）
    //   ⇒ 3/3 覆盖。
    //
    // 安全阀：Validate() 必须在真程序集上断言
    //   ① TooltipHandler.FullName 逐字 == "Verse.TooltipHandler"（1.7 命名漂移守卫）
    //   ② TipRegionByKey 重载数恰为 **4**（复核订正后的实测值；≠4 ⇒ 重载变了 ⇒ Block）
    //   ③ 每个重载体内 Translate 调用恰为 1（证明「每事件重算」的路径仍在）
    //   ④ TipRegion(Rect,TipSignal) 存在，且 Event::get_current 与 Mouse::IsOver 两道门仍在
    //   ⑤ Targets() 恰返回 4 个
    //   任一不符即 Block 自己、不装。⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等。
    //
    // 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门 —— 帧号相等即命中，
    //   与任何节奏常量解耦 ⇒ 该闸不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。
    [LeanModule("G524", "TipRegionByKey 同帧同键译文复用（消除每 GUI 事件重复翻译）", 2,
                HostGen.V17)]
    public static class G524
    {
        public static ModuleState State;
        public const string ContractId = "G524.D13.5.tipregionbykey-memo.v1";

        // 1.7 实测：TipRegionByKey 重载恰为 4 个（token 06003228..0600322b）
        private const int ExpectedOverloads = 4;

        public const string ContractDescription =
            "本模块消除性能条目点名的成本\n" +
            "TooltipHandler.TipRegionByKey 的每个重载在 Mouse.IsOver 为真时每次调用都跑完整 Translate 管线，\n" +
            "而该方法位于 OnGUI 布局阶段 —— GUI 事件模型下一帧内 Layout/Repaint/鼠标事件多次进入，每事件重算一次。\n" +
            "1.7 IL 实测（独立解码校验）\n" +
            "  findtype TooltipHandler => Verse.TooltipHandler（1.7 无命名漂移）\n" +
            "  4 个重载全部同构\n" +
            "    TipRegionByKey(Rect,String)                    06003228 ins=12\n" +
            "      IL call Mouse::IsOver / IL ret\n" +
            "      IL call Verse.Translator::Translate(String)\n" +
            "      IL call TipSignal::op_Implicit / IL call TipRegion\n" +
            "    TipRegionByKey(Rect,String,NamedArgument)       06003229 ins=13\n" +
            "    TipRegionByKey(Rect,String,NA,NA)               0600322a ins=14\n" +
            "    TipRegionByKey(Rect,String,NA,NA,NA)            0600322b ins=15\n" +
            "      （带参三个走 TranslatorFormattedStringExtensions::Translate）\n" +
            "  ⇒ 4/4 都在 IsOver 门内跑完整管线，方法体内**没有任何按帧缓存**。\n" +
            "  订正「重载实测为 4 个，非五个」—— 已独立复核属实。\n" +
            "本模块做什么\n" +
            "  4 个重载上挂**一个**统一 Prefix（用 __args 适配不同元数）\n" +
            "  若 (帧号, 重载元数, key, 各 arg 的 ToString) 与本帧上次完全相同，\n" +
            "  则跳过 Translate，改用缓存的 TipSignal 直接补调 TipRegion ⇒ 一帧内翻译只跑第一次。\n" +
            "为什么跳过是安全的（行为差异面）\n" +
            "  · Prefix 返回 false 时本模块**自己补调** TipRegion(rect, cachedSignal)，\n" +
            "    否则 tooltip 整个不出现。补调的是同一个 TipRegion ⇒ 与原路径同一条代码路。\n" +
            "  · TipRegion 内部的门一个都不绕过（我们仍然调它，它自己再判一遍）\n" +
            "    Event.current.type==7（IL beq.s）、Mouse.IsOver（IL）、\n" +
            "    空文本退（IL）、SteamDeck 键盘退（IL），全部照旧生效。\n" +
            "  · 游戏自己有 TooltipHandler.frame 按帧计数（IL → lastTriggerFrame），\n" +
            "    说明游戏本身就把「同帧重复进入 TipRegion」当常态 ⇒ 少一次翻译不改变它看到的东西。\n" +
            "  · 唯一差异是「同一帧内切语言会让第一次的旧译文被多复用一次」—— 不可达\n" +
            "    切语言走 Loading 界面（LockMessages），Loading 期间不跑 OnGUI 布局、TooltipHandler 不绘制。\n" +
            "缓存键为什么必须含重载元数与每个 arg\n" +
            "  · 4 个重载语义不同（无参走 Translator::Translate，带参走 TranslatorFormattedStringExtensions::Translate）。\n" +
            "  · NamedArgument.arg 是 **System.Object**（1.7 实测字段类型），值类型装箱后不能按引用比；\n" +
            "    键里用「arg 的 ToString」—— 与翻译管线自己把 arg 拼进译文的方式一致，故等价于「译文是否相同」。\n" +
            "逐路径覆盖：点名 3 条 = ①无参重载 ②1 参重载 ③2~3 参重载 ⇒ 3/3 覆盖（键集 方法数=3 一致）。\n" +
            "安全阀：Validate 必须在真程序集上断言 ①TooltipHandler FullName 逐字正确（命名漂移守卫）\n" +
            "  ②TipRegionByKey 重载数恰为 4（≠4 说明重载变了）③每重载体内 Translate 恰为 1\n" +
            "  ④TipRegion(Rect,TipSignal) 存在且两道门仍在（证明我们没绕过）⑤Targets 恰返回 4 个。\n" +
            "  任一不符即 Block 自己、不装。\n" +
            "  ⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等（恒 0 ⇒ 永不安装）。\n" +
            "生效性闸：本机制不含时间窗口 / 节奏门 / 计数门 —— 帧号相等即命中，\n" +
            "  与任何节奏常量解耦 ⇒ 该闸不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。";

        // ── 当帧缓存：单槽位 ────────────────────────────────────────────────────
        
        //     不是 class ⇒ 不能拿 null 当「无缓存」哨兵，必须用 memoValid 布尔位。
        //     （这与 Verse.NamedArgument 同为 ValueType 派生，已由类型探针回显确认。）
        //   只留一个槽位是安全的：同一帧内 OnGUI 逐控件调用 TipRegionByKey，
        //   槽位被别的控件覆盖时最坏是**不命中**（退化为原方法，零风险），
        //   绝不会命中别的控件的译文（槽位号 + key + args 三重比对）。
        private static bool memoValid;
        private static int memoFrame = -1;
        private static int memoArity = -1;
        private static string memoKey;
        private static string[] memoArgs;
        private static TipSignal memoSignal;
        // ★ RimLean 性能探针：Slot=120（模块清单行号），计数点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 118;
        private static int hits, misses, blocked;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets：4 个 TipRegionByKey 重载 ───────────────────────────────────
        public static MethodBase[] Targets()
        {
            var list = new List<MethodBase>();
            MethodInfo[] ms = typeof(TooltipHandler).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            // ⚠ 总参数个数区间是 **2..5**（无参版 2，带 1/2/3 个 NamedArgument 的分别是 3/4/5）
            for (int np = 2; np <= 5; np++)
            {
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "TipRegionByKey") continue;
                    if (ms[i].GetParameters().Length != np) continue;
                    list.Add(ms[i]);
                }
            }
            if (list.Count != ExpectedOverloads) return new MethodBase[0];   // 重载变了 ⇒ 不装
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 统一 Prefix：一个方法适配 4 个不同元数的重载 ────────────────────────
        //   4 个重载的前两个参数逐字都是 (Rect, String)，故 named 形参安全；
        //   其余参数用 __args 取（Harmony 注入的原参数数组，含全部参数）。
        [HarmonyPrefix]
        private static bool Prefix(Rect rect, string key, object[] __args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 低严重度修复：主体包 try/catch 转 Block 放行原体。本体原无 try/catch（Postfix 有），
            //   强转 (NamedArgument)__args[2+i]、cur.arg.ToString()、补调 TipRegion 均可抛且原本会直接
            //   冒泡至原调用方；现异常一律计数 blocked、Gate.Block 后 return true 走原方法（原路径自带
            //   Event/IsOver 等门，TipRegion 补调失败时由原体重走翻译管线，不跳门、不吞决定性结果）。
            try
            {
                
                int argc = __args.Length - 2;
                if (argc < 0 || argc > 3) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                // 键①：缓存有效 + 帧号 + 重载元数 + key 逐字相等
                if (!memoValid || memoFrame != Time.frameCount || memoArity != argc ||
                    !string.Equals(memoKey, key, StringComparison.Ordinal)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 键②：每个 arg 的 ToString 逐字相等（arg 是 object，值类型已装箱，不能按引用比）
                for (int i = 0; i < argc; i++)
                {
                    NamedArgument cur = (NamedArgument)__args[2 + i];
                    string s = cur.arg == null ? null : cur.arg.ToString();
                    string cached = (memoArgs != null && memoArgs[i] != null) ? memoArgs[i] : null;
                    bool eq = (s == null) ? (cached == null) : string.Equals(s, cached, StringComparison.Ordinal);
                    if (!eq) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                }

                // ★ 命中：跳过 Translate，**补调 TipRegion**（否则 tooltip 不出现）
                
                //   uniqueId/priority 四个字段并写回 activeTips，与收到原结构体等价。
                TooltipHandler.TipRegion(rect, memoSignal);
                hits++; if (meter) ModuleProbe.Hit(Slot);
                if (State != null) State.Hits++;
                return false;
            }
            catch (Exception e)
            {
                blocked++;
                if (State != null) Gate.Block(State, "G524.TipRegionByKey复用/" + Gate.Desc(e));
                return true;
            }
        }

        // ── Postfix：记下本帧刚算出的 TipSignal ────────────────────────────────
        //   原方法内部走的是 TipRegion(rect, op_Implicit(translated))，
        //   TipRegion 把 text/textGetter/uniqueId/priority 写回 activeTips[uniqueId].signal。
        //   ⇒ 本模块在 Postfix 从 activeTips 里取回刚写入的那个 signal 存起来。
        //   ⚠ 取不到就**不写缓存**（最坏退化为不命中，零风险），绝不写半成品。
        [HarmonyPostfix]
        private static void Postfix(Rect rect, string key, object[] __args, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (memoValid && memoFrame == Time.frameCount &&
                memoArity == __args.Length - 2 &&
                string.Equals(memoKey, key, StringComparison.Ordinal))
            {
                return;    // 本帧已缓存过（首个事件才是真正的计算者）—— 不覆盖
            }
            try
            {
                TipSignal sig;
                if (!TryResolveFromActiveTips(key, out sig)) { blocked++; return; }
                int argc = __args.Length - 2;
                string[] asx = new string[argc];
                for (int i = 0; i < argc; i++)
                {
                    NamedArgument cur = (NamedArgument)__args[2 + i];
                    asx[i] = cur.arg == null ? null : cur.arg.ToString();
                }
                memoFrame = Time.frameCount; memoArity = argc; memoKey = key;
                memoArgs = asx; memoSignal = sig; memoValid = true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G524", e); blocked++; }
        }

        /// <summary>
        /// 从 TooltipHandler.activeTips 里按「译文含本 key」反查刚写入的 signal。
        
        
        ///    绝不 MetadataToken 比较。取不到返回 false（调用方放弃缓存，绝不猜）。
        /// </summary>
        private static bool TryResolveFromActiveTips(string key, out TipSignal found)
        {
            found = default(TipSignal);
            FieldInfo f = AccessTools.Field(typeof(TooltipHandler), "activeTips");
            if (f == null) return false;
            object dict = f.GetValue(null);
            if (dict == null) return false;
            System.Collections.IEnumerable en = dict as System.Collections.IEnumerable;
            if (en == null) return false;
            foreach (object kv in en)
            {
                if (kv == null) continue;
                Type kt = kv.GetType();
                object val = kt.GetProperty("Value") == null ? null : kt.GetProperty("Value").GetValue(kv, null);
                if (val == null) continue;
                FieldInfo sf = AccessTools.Field(val.GetType(), "signal");
                if (sf == null) continue;
                object sigObj = sf.GetValue(val);
                if (sigObj == null) continue;
                FieldInfo tf = AccessTools.Field(sigObj.GetType(), "text");
                if (tf == null) continue;
                object text = tf.GetValue(sigObj);
                if (text == null) continue;
                string s = text.ToString();
                if (s.Length == 0) continue;
                if (s.IndexOf(key, StringComparison.Ordinal) >= 0)
                {
                    found = (TipSignal)sigObj;   
                    return true;
                }
            }
            return false;
        }

        public static void Clear()
        {
            memoValid = false; memoFrame = -1; memoArity = -1; memoKey = null;
            memoArgs = null; memoSignal = default(TipSignal);
            hits = 0; misses = 0; blocked = 0;
        }

        public static string Diagnostics()
        {
            return "G524 缓存命中=" + hits + " 次 / 未命中=" + misses +
                   " 次 / 取回失败=" + blocked + " 次 / memoFrame=" + memoFrame +
                   " / 当前帧=" + Time.frameCount;
        }

        // ── Validate：真程序集锚点断言，≠1 即 Block 自己 ────────────────────────
        public static string Report()
        {
            return "G524 缓存命中=" + hits + "｜未命中=" + misses + "｜取回失败=" + blocked + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G524要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G524宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：1.7 命名漂移守卫 —— 类型 FullName 必须逐字正确
            Type th = typeof(TooltipHandler);
            if (th.FullName != "Verse.TooltipHandler")
                return "G524锚点①失败：TooltipHandler FullName=" + th.FullName + "，要求 Verse.TooltipHandler";

            MethodInfo[] ms = th.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

            // 锚点②：TipRegionByKey 重载数恰为 4（复核订正后的实测值）
            // ⚠ 参数范围：4 个重载分别是 (Rect,String) / (Rect,String,NA) / (…,NA,NA) / (…,NA,NA,NA)
            //   ⇒ 总参数个数是 **2 / 3 / 4**… 不对：带 NamedArgument 的三个是 3 / 4 / 5，
            //   无参那个是 2。正确区间是 2..5。
            //   【2026-10-15 实测修正】首版把上界写成 4 ⇒ 只数到 3 个，
            //   被运行时校验判成不安装。⇒ 必须按 2..5 数。
            int nOver = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "TipRegionByKey") continue;
                int np = ms[i].GetParameters().Length;
                if (np < 2 || np > 5) continue;
                if (ms[i].GetParameters()[1].ParameterType != typeof(string)) continue;
                nOver++;
            }
            if (nOver != ExpectedOverloads)
                return "G524锚点②失败：TipRegionByKey 重载数=" + nOver + "，要求 " + ExpectedOverloads +
                       "（1.7 实测 4；订正后为 4，非 5）";

            // 锚点③：每个重载体内 Translate 调用恰为 1（证明「每事件重算一次」的路径仍在）
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "TipRegionByKey") continue;
                int np = ms[i].GetParameters().Length;
                if (np < 2 || np > 5) continue;
                int nT = S065IlScan.CountCall(ms[i], "Translate", "Verse.Translator") +
                         S065IlScan.CountCall(ms[i], "Translate", "Verse.TranslatorFormattedStringExtensions");
                if (nT != 1)
                    return "G524锚点③失败：TipRegionByKey(" + np + "参) 的 Translate 命中=" + nT +
                           "，要求 1（1.7 实测 1）";
            }

            // 锚点④：TipRegion(Rect,TipSignal) 存在，且其头两道门仍在（本模块不得绕过它们）
            MethodInfo tipRegion = AccessTools.Method(typeof(TooltipHandler), "TipRegion",
                                                      new Type[] { typeof(Rect), typeof(TipSignal) });
            if (tipRegion == null) return "G524锚点④失败：TipRegion(Rect,TipSignal)缺失（补调目标不存在）";
            int nIsOver = S065IlScan.CountCall(tipRegion, "IsOver", "Verse.Mouse");
            if (nIsOver != 1)
                return "G524锚点④失败：TipRegion 内 Mouse::IsOver 命中=" + nIsOver +
                       "，要求 1（IsOver 门必须在，证明我们没有绕过）";
            int nEvt = S065IlScan.CountCall(tipRegion, "get_current", "UnityEngine.Event");
            if (nEvt != 1)
                return "G524锚点④失败：TipRegion 内 Event::get_current 命中=" + nEvt +
                       "，要求 1（Layout 门必须在）";

            // 锚点⑤：缓存取回所依赖的 activeTips 字段必须真实存在（否则 Postfix 恒放弃缓存）
            FieldInfo fActiveTips = AccessTools.Field(typeof(TooltipHandler), "activeTips");
            if (fActiveTips == null)
                return "G524锚点⑤失败：TooltipHandler.activeTips 字段缺失（缓存取回路径失效）";

            // 锚点⑤补（低严重度）：TryResolveFromActiveTips 还依赖 ActiveTip.signal（:264）
            //   与 TipSignal.text（:268）两个反射面，原 Validate 只断言 activeTips ⇒ 二者改名时
            //   Validate 仍 PASS 而缓存取回恒静默失败。此处按运行期相同取值方式硬拦（字典值类型即 ActiveTip，
            //   signal 字段经 AccessTools.Field 取，与运行期对字典值 GetType() 后取字段一致）。
            Type activeTipType = (fActiveTips.FieldType.IsGenericType &&
                                  fActiveTips.FieldType.GetGenericArguments().Length >= 2)
                                 ? fActiveTips.FieldType.GetGenericArguments()[1] : null;
            if (activeTipType == null || AccessTools.Field(activeTipType, "signal") == null)
                return "G524锚点⑤失败：ActiveTip.signal 字段缺失（TryResolveFromActiveTips 缓存取回路径失效）";
            if (AccessTools.Field(typeof(TipSignal), "text") == null)
                return "G524锚点⑤失败：TipSignal.text 字段缺失（TryResolveFromActiveTips 缓存取回路径失效）";

            // 锚点⑥：Targets() 必须返回恰好 4 个
            if (Targets().Length != ExpectedOverloads)
                return "G524锚点⑥失败：Targets() 返回 " + Targets().Length + " 个，要求 " + ExpectedOverloads;

            return null;
        }
    }
}
