using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // ==========================================================================
    
    //   Text 测量链（Text.CalcHeight / Text.CalcSize）中 StripTags 字符串分配的消除。
    
    
    
    
    //   RimWorld.QuestGen.QuestGen_Misc::Alert()
    //
    // ---- 点名的成本主体（逐字） -----------------------------------------------
    
    //     Unity 对字符串重载内部每次调用构造 GUIContent，71 处 GUI.Label/Button 调用点在窗口每帧
    //     OnGUI 反复触发（D9.x 交叉，此处只计内存）；Text.CalcHeight/CalcSize 虽复用静态
    //     tmpTextGUIContent（266978、267031-267041，正面），但每次调用先 StripTags——无标签字符串
    //     快速路径零分配、含富文本标签时两次 Regex.Replace 字符串分配，即每个带色标签每帧测量一次
    //     就分配一次。」（G09 场景：飘字每帧重复测量；G10 场景：Alert.Height 每帧重复测量）
    //
    // ---- 1.7 真 IL 实读（宿主 Assembly-CSharp.dll sha256 前16=11d7c9faf52be229 / 15,648,256 B；
    //     另：1.7 的 Unity 实现 = 游戏根 UnityStubs.dll sha256 前16=118c6fbe3a2d2ccd / 1,039,360 B；
    //     opcode 名与操作数宽度一律由 CLR 的 System.Reflection.Emit.OpCodes 现场生成） -------------
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //     ⇒ **含标签字符串每次调用产生 2 个新字符串实例**（Regex.Replace 的结果），
    
    //   Verse.ColoredText::StripTags 的可访问性与唯一性（反射实测）：
    
    
    
    //     反射实测 IsInitOnly=True ⇒ 语言级保证只在 .cctor 赋值一次 ⇒ StripTags 是**纯函数**。
    //
    // ---- 前半句「Widgets.Label 走 GUI.Label 字符串重载 ⇒ Unity 每次构造 GUIContent」在 1.7 上不成立
    //   （按 A 类判定的真 IL 证据，本模块因此**不动** Verse.Widgets）：
    
    
    
    
    
    
    
    
    
    //     结论：该子句是 1.6 时代 Unity 行为，在 1.7 上**缺陷不实（A）**；本模块不修、不假装修。
    //
    // ---- 机制：把「每次调用执行 StripTags」换成「有界记忆化的纯函数结果复用」 ---------------
    //   改写点：Verse.Text::CalcHeight 与 Verse.Text::CalcSize 体内**各唯一一条**
    
    
    
    
    
    //   StripCached 内部：
    //     · 探针①：引用级单槽（ReferenceEquals 命中即返回）——命中「同一字符串实例被反复测量」
    //       （G09 飘字每帧同一个 text 实例、G10 Alert.Label 已缓存 ⇒ 每帧同一个实例）；
    //     · 探针②：内容级有界字典（≤512 条；命中零分配；键按内容 ⇒ 同内容不同实例也命中）；
    //     · 未命中：**原样调用** Verse.ColoredText.StripTags(s)（语义逐字等价，含第三方
    //       Harmony 前置的等价语义），并且**只有当原版确实产生了新字符串实例**（=发生了剥离）
    //       才入缓存 ⇒ 无标签字符串永不占缓存槽。
    //     · 缓存只被首次使用它的线程写入（运行期判据），别的线程原样走 StripTags。
    //
    // ---- 覆盖判定 -----------------------------------------------------
    //   全覆盖：Text.CalcHeight / Text.CalcSize 每次调用执行 StripTags 造成的**字符串分配**。
    //     全程序集调用点实测（CLR 权威 opcode 表 + token 解析）：CalcHeight 调用点 130 个、
    //     CalcSize 调用点 149 个 ⇒ 两个点名方法被消 ⇒ 点名的 G09 场景
    //     （MoteText::DrawGUIOverlay → GenMapUI::DrawText → Text::CalcSize）与 G10 场景
    //     （RimWorld.Alert::get_Height → Text::CalcHeight）**每帧测量的分配段**同样消失。
    //   缺口（如实写明）：G09/G10 场景的**每帧重复测量 CPU 段**（UnityEngine.GUIStyle::CalcSize/
    //     CalcHeight → GUIStyle::MeasureText → IGuiBackend::MeasureText 的逐字测量）**未被本模块消除**。
    //     本模块只消分配，不消测量次数 ⇒ 本条属**部分覆盖**，条目不记已修复。
    //   另：标题前半句（Widgets.Label/GUI.Label 字符串重载）= 1.7 上缺陷不实（A），非本模块缺口。
    //
    // ---- 兼容面 ------------------------------------------------------------------
    //   对 Verse.Text / Verse.ColoredText / Verse.Widgets / Verse.GenMapUI / Verse.MoteText /
    //   RimWorld.AlertsReadout 的 Harmony 挂载点排查：**零命中** ⇒ 这些方法上没有
    //   Harmony 前/后置/转译器 ⇒ 无形态冲突。
    //   （Verse.ColoredText / Verse.Widgets / Verse.GenMapUI / RimWorld.MoteMaker /
    //     RimWorld.AlertsReadout 属**类型级调用依赖**，不是挂载点 ⇒ 本模块只改内部实现不改 API 面。）
    // ==========================================================================
    [LeanModule("G8651", "Text 测量链 StripTags 分配消除（CalcHeight/CalcSize 两点名方法）", 2, HostGen.V17)]
    public static class G8651
    {
        public static ModuleState State;
        private const int Slot = 491;
        public const string ContractId = "G8651.D13.1-013.text-measure-striptags-alloc.v1";

        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立时安装 —— Verse.Text::CalcHeight(string,float32) " +
            "rid=12804 / rva=0x0013F209 / codeSize=33 / 指令条数=9 / 零异常处理子句 / " +
            "首字节 0x7E(ldsfld) 末字节 0x2A(ret) / 指令级 token 解析计数（ColoredText::StripTags 调用点=1、" +
            "tmpTextGUIContent 读取=2、GUIContent::set_text=1、Text::get_CurFontStyle=1、" +
            "GUIStyle::CalcHeight=1、GUIStyle::CalcSize=0、newobj=0、分支指令=0）/ " +
            "opcode 计数（ldsfld=2 ldarg.0=1 ldarg.1=1 call=2 callvirt=2 ret=1）；" +
            "Verse.Text::CalcSize(string) rid=12805 / rva=0x0013F22B / codeSize=32 / 指令条数=8 / " +
            "同形态（GUIStyle::CalcHeight=0、GUIStyle::CalcSize=1、ldarg.1=0）；" +
            "并带三条负对照（两方法的 GUIStyle 测量调用互斥、明确不存在的目标 ColoredText::Resolve 命中数必须=0、" +
            "CalcHeight 内 Text::CalcSize 命中数必须=0）；任一项不等实测值即 Block，永不安装。\n" +
            "本模块消除的成本中" +
            "【Text.CalcHeight / Text.CalcSize 每次调用执行 StripTags ⇒ 含富文本标签时两次 Regex.Replace 的" +
            "字符串分配】这一段：机制是纯转译器 —— 把两个点名方法体内那**唯一一条** " +
            "call Verse.ColoredText::StripTags(string) 原地换成同栈形的 call G8651.StripCached(string)；" +
            "StripCached 对【纯函数】StripTags(text) 做有界记忆化（引用级单槽 + 内容级有界字典 ≤512 条），" +
            "命中即复用已算出的结果字符串 ⇒ **每次调用的分配由 2 个新字符串降为 0**；未命中仍原样调用 " +
            "Verse.ColoredText.StripTags（语义逐字等价）。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**只**消 StripTags 的正则分配这一段。\n" +
            "  · 标题前半句【Widgets.Label 走 GUI.Label 字符串重载 ⇒ Unity 每次调用构造 GUIContent】在 1.7 上" +
            "**不成立**：1.7 的 Unity 实现是游戏根 UnityStubs.dll，其中 UnityEngine.GUI::Label(Rect,string,GUIStyle) " +
            "rid=... / rva=0x0002A0D0 / codeSize=44 的实测 IL 直接调 GUIStyle::DrawText(…,string,…)，" +
            "**全程不构造 GUIContent**；且改走 GUIContent 重载会多一次 GUI::PublishTooltip ⇒ 本模块不动 " +
            "Verse.Widgets::Label（该子句在 1.7 上属缺陷不实 A，不是本模块的缺口）。\n" +
            "  · G09/G10 场景的【每帧重复测量同一字符串】的 **MeasureText CPU 段**" +
            "（MoteText::DrawGUIOverlay → GenMapUI::DrawText → Text::CalcSize；RimWorld.Alert::get_Height → " +
            "Text::CalcHeight）**未被本模块消除**：分配段已消，测量次数原样 ⇒ 本条属部分覆盖，条目不记已修复。\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写** —— 它不是节流/采样机制；缓存只复用**已经算过**的纯函数结果，" +
            "调用频次与原版逐字相同（每次测量仍走一遍 Text.CalcSize/CalcHeight）。\n" +
            "  · 超时熔断：无需超时。判据是「同一输入串的 StripTags 结果」，无挂起状态、无异步、无外部调用。\n" +
            "  · 生效形态限制：仅对 Verse.Text::CalcHeight(string,float32) 与 Verse.Text::CalcSize(string) " +
            "两方法体内那唯一一条 call ColoredText::StripTags 生效；ColoredText::StripTags 本身的其余调用点" +
            "（全程序集 26 处）一律不动。\n" +
            "  · 锚点命中数不等于 1（形状变了 / 多出第二处 StripTags 调用）⇒ 转译器原样返回并自我 Block，" +
            "成本复现（fail-closed）。\n" +
            "  · 缓存是**有界**的（内容级字典 ≤512 条 + 1 引用槽），不随帧数或文本种类无界增长；只有「原版确实产生了新字符串" +
            "实例」（=发生了剥离）才入缓存 ⇒ 无标签字符串永不占槽。\n" +
            "  · 缓存只被首次使用它的线程写入（运行期判据），其他线程原样走 ColoredText.StripTags ⇒ " +
            "不存在跨线程读到错配键值对的可能。\n" +
            "  · 模块未启用 / 被 Block ⇒ 替身方法体直接原样调用 ColoredText.StripTags，成本复现。\n" +
            "另：Widgets.Label/GUI.Label 字符串重载子句在 1.7 上属缺陷不实（A）。";

        // ── 形态锚常量（1.7 实测值） ────────────────────────────────────────────────
        private const int ExpectedCalcHeightCodeSize = 33;
        private const int ExpectedCalcSizeCodeSize = 32;
        private const int ExpectedCalcHeightInstr = 9;      // 1.7 实测指令条数
        private const int ExpectedCalcSizeInstr = 8;
        private const int CacheCap = 512;      // 内容级缓存条目上限（超限后不再新增 ⇒ 内存有界）

        private static MethodInfo mStripCached;    // 本模块替身（供发射端 call）
        private static MethodInfo mOrigStripTags;   // Verse.ColoredText.StripTags（锚点判定用）
        private static MethodInfo mTargetCalcHeight;
        private static MethodInfo mTargetCalcSize;
        private static bool resolved;

        // 缓存（运行期数据；只有「发生了剥离」的字符串才入槽）
        //   ⚠ 键必须按**内容**索引：早期版本用 O(1) 弱哈希（长度+首尾字符）做直接映射，
        //     实测同长度同首尾的字符串（UI 标签极常见）会**同槽互撞** ⇒ 命中率 0、
        //     分配与原版持平（逐档对拍 n=2/3/8 全部 48 B = 48 B）。故改为内容级字典：
        //     命中零分配、分布均匀、条目数有上限。
        private static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        private static string lastIn, lastOut;
        private static int cacheThreadId = -1;

        private static long applied, hits, misses, stores, faults;

        /// <summary>manifest 锚：ModuleProbe 用 nameof(G8651.Bind) 定位本方法。</summary>
        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            try
            {
                mTargetCalcHeight = AccessTools.Method(typeof(Text), "CalcHeight", new Type[] { typeof(string), typeof(float) }, null);
                mTargetCalcSize = AccessTools.Method(typeof(Text), "CalcSize", new Type[] { typeof(string) }, null);
                if (mTargetCalcHeight == null || mTargetCalcSize == null) return new MethodBase[0];
                return new MethodBase[] { mTargetCalcHeight, mTargetCalcSize };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装
            }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：纯静态形态锚（同路径 GetILAsByteArray + token 解析 + 负对照） ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G8651要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8651宿主代际=" + Gate.HostGenerationName + "，本模块仅在 1.7 代际验证过";

            MethodInfo calcHeight = AccessTools.Method(typeof(Text), "CalcHeight", new Type[] { typeof(string), typeof(float) }, null);
            if (calcHeight == null) return "G8651原Verse.Text.CalcHeight(string,float32)缺失";
            MethodInfo calcSize = AccessTools.Method(typeof(Text), "CalcSize", new Type[] { typeof(string) }, null);
            if (calcSize == null) return "G8651原Verse.Text.CalcSize(string)缺失";

            Shape sh;
            if (!Analyze(calcHeight, out sh)) return "G8651原Verse.Text.CalcHeight IL 解码失败";
            if (sh.EhCount != 0) return "G8651原CalcHeight 异常处理子句数=" + sh.EhCount + "，要求0";
            if (sh.CodeSize != ExpectedCalcHeightCodeSize)
                return "G8651原CalcHeight codeSize=" + sh.CodeSize + "，要求" + ExpectedCalcHeightCodeSize + "（1.7 实测 33）";
            if (sh.FirstByte != 0x7E || sh.LastByte != 0x2A)
                return "G8651原CalcHeight 首末字节=" + sh.FirstByte.ToString("x2") + "/" + sh.LastByte.ToString("x2") + "，要求 7e/2a（ldsfld/ret）";
            if (sh.InstrCount != ExpectedCalcHeightInstr)
                return "G8651原CalcHeight 指令条数=" + sh.InstrCount + "，要求" + ExpectedCalcHeightInstr + "（1.7 实测 9）";
            if (sh.StripTagsCalls != 1)
                return "G8651原CalcHeight 内 StripTags 命中数=" + sh.StripTagsCalls + "，要求1（改写锚点）";
            if (sh.TmpContentLoads != 2 || sh.SetTextCalls != 1 || sh.CurFontStyleCalls != 1)
                return "G8651原CalcHeight 形态不符：tmpTextGUIContent=" + sh.TmpContentLoads +
                       " set_text=" + sh.SetTextCalls + " CurFontStyle=" + sh.CurFontStyleCalls + "，要求 2/1/1";
            if (sh.GuisCalcHeightCalls != 1 || sh.GuisCalcSizeCalls != 0)
                return "G8651原CalcHeight 形态不符：GUIStyle::CalcHeight=" + sh.GuisCalcHeightCalls +
                       " GUIStyle::CalcSize=" + sh.GuisCalcSizeCalls + "，要求 1/0";
            if (sh.NewObjCount != 0 || sh.BranchCount != 0)
                return "G8651原CalcHeight 形态不符：newobj=" + sh.NewObjCount + " 分支=" + sh.BranchCount + "，要求 0/0";
            
            if (sh.Ldsfld != 2 || sh.Ldarg0 != 1 || sh.Ldarg1 != 1 || sh.Call != 2 || sh.Callvirt != 2 || sh.Ret != 1)
                return "G8651原CalcHeight opcode 计数不符：ldsfld=" + sh.Ldsfld + " ldarg.0=" + sh.Ldarg0 +
                       " ldarg.1=" + sh.Ldarg1 + " call=" + sh.Call + " callvirt=" + sh.Callvirt +
                       " ret=" + sh.Ret + "，要求 2/1/1/2/2/1";

            Shape ss;
            if (!Analyze(calcSize, out ss)) return "G8651原Verse.Text.CalcSize IL 解码失败";
            if (ss.EhCount != 0) return "G8651原CalcSize 异常处理子句数=" + ss.EhCount + "，要求0";
            if (ss.CodeSize != ExpectedCalcSizeCodeSize)
                return "G8651原CalcSize codeSize=" + ss.CodeSize + "，要求" + ExpectedCalcSizeCodeSize + "（1.7 实测 32）";
            if (ss.FirstByte != 0x7E || ss.LastByte != 0x2A)
                return "G8651原CalcSize 首末字节=" + ss.FirstByte.ToString("x2") + "/" + ss.LastByte.ToString("x2") + "，要求 7e/2a（ldsfld/ret）";
            if (ss.InstrCount != ExpectedCalcSizeInstr)
                return "G8651原CalcSize 指令条数=" + ss.InstrCount + "，要求" + ExpectedCalcSizeInstr + "（1.7 实测 8）";
            if (ss.StripTagsCalls != 1)
                return "G8651原CalcSize 内 StripTags 命中数=" + ss.StripTagsCalls + "，要求1（改写锚点）";
            if (ss.TmpContentLoads != 2 || ss.SetTextCalls != 1 || ss.CurFontStyleCalls != 1)
                return "G8651原CalcSize 形态不符：tmpTextGUIContent=" + ss.TmpContentLoads +
                       " set_text=" + ss.SetTextCalls + " CurFontStyle=" + ss.CurFontStyleCalls + "，要求 2/1/1";
            if (ss.GuisCalcHeightCalls != 0 || ss.GuisCalcSizeCalls != 1)
                return "G8651原CalcSize 形态不符：GUIStyle::CalcHeight=" + ss.GuisCalcHeightCalls +
                       " GUIStyle::CalcSize=" + ss.GuisCalcSizeCalls + "，要求 0/1";
            if (ss.NewObjCount != 0 || ss.BranchCount != 0)
                return "G8651原CalcSize 形态不符：newobj=" + ss.NewObjCount + " 分支=" + ss.BranchCount + "，要求 0/0";
            
            if (ss.Ldsfld != 2 || ss.Ldarg0 != 1 || ss.Ldarg1 != 0 || ss.Call != 2 || ss.Callvirt != 2 || ss.Ret != 1)
                return "G8651原CalcSize opcode 计数不符：ldsfld=" + ss.Ldsfld + " ldarg.0=" + ss.Ldarg0 +
                       " ldarg.1=" + ss.Ldarg1 + " call=" + ss.Call + " callvirt=" + ss.Callvirt +
                       " ret=" + ss.Ret + "，要求 2/1/0/2/2/1";

            // ★ 负对照①：两方法的 GUIStyle 测量调用**互斥**（CalcHeight 里 CalcSize 必须 0，
            //   CalcSize 里 CalcHeight 必须 0）⇒ 证明该计数器能失败，且两方法没被互相认错。
            if (sh.GuisCalcSizeCalls != 0 || ss.GuisCalcHeightCalls != 0)
                return "G8651负对照失败：两方法的 GUIStyle 测量调用未互斥";

            // ★ 负对照②：一个**明确存在但不在本方法内**的目标必须命中 0
            //   （Verse.ColoredText::Resolve 是 StripTags 的同族兄弟方法，若计数器写错会误命中）。
            if (CountCalls(calcHeight, typeof(ColoredText), "Resolve") != 0 ||
                CountCalls(calcSize, typeof(ColoredText), "Resolve") != 0)
                return "G8651负对照失败：ColoredText::Resolve 命中数不为0";

            // ★ 负对照③：CalcHeight 里不得出现 CalcSize 的调用（防止方法配对错乱）。
            if (CountCalls(calcHeight, typeof(Text), "CalcSize") != 0)
                return "G8651负对照失败：CalcHeight 内 Text::CalcSize 命中数不为0";

            return null;
        }

        // ── 转译器：原地替换那唯一一条 StripTags 调用 ──────────────────────────────
        //   ⚠ 打补丁期守卫只能是 State == null || State.Blocked：
        //     Harmony 在 Patch() 期调用转译器，那时 ModuleState.Active 默认 false
        
        
        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            List<CodeInstruction> src = null;
            try
            {
                if (__instructions == null)
                    throw new InvalidOperationException("G8651转译器收到 null 指令表（Harmony 违约）");
                src = new List<CodeInstruction>(__instructions);

                Resolve();
                if (Blocked()) { faults++; return src; }          // 降级门：原样放行
                if (mStripCached == null || mOrigStripTags == null) { faults++; return src; }

                // ★ 与 Validate **同源**的形态判定（同一 Analyze 计数器、同一条路径
                //   GetMethodBody().GetILAsByteArray）：字节侧算出的 StripTags 调用数必须与
                //   指令侧算出的完全一致，否则视为形态不可信 ⇒ 原样放行（fail-closed）。
                Shape sh;
                if (!Analyze(__original, out sh)) { faults++; return src; }
                int byteSide = sh.StripTagsCalls;
                if (byteSide != 1) { faults++; return src; }

                int hit = -1, count = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (!IsStripTagsCall(src[i])) continue;
                    count++;
                    if (hit < 0) hit = i;
                }
                if (count != 1 || hit < 0) { faults++; return src; }   // 指令侧必须恰为 1
                if (byteSide != count) { faults++; return src; }       // ★ 两侧同源交叉校验

                CodeInstruction orig = src[hit];
                CodeInstruction rep = new CodeInstruction(OpCodes.Call, mStripCached);
                // ★ 替身必须继承原指令的 labels（Harmony 3 发射前校验「每条分支的目标标签必须
                //   挂在某条指令的 labels 上」⇒ 不搬 label 会让 Harmony 3 拒发整个补丁）。
                if (rep.labels == null) rep.labels = new List<Label>();
                if (orig.labels != null)
                    for (int i = 0; i < orig.labels.Count; i++)
                    {
                        Label l = orig.labels[i];   
                        if (!rep.labels.Contains(l)) rep.labels.Add(l);
                    }
                // ★ 异常处理子句：本模块只在 eh=0 的方法上动手（Validate 已断言）⇒ blocks 必为空，
                //   非空即形态不符 ⇒ 原样放行，绝不复制/猜测 EH 归属。
                if (orig.blocks != null && orig.blocks.Count != 0) { faults++; return src; }

                src[hit] = rep;
                applied++;
                return src;
            }
            catch (Exception)
            {
                faults++;
                if (src != null) return src;      // ★ 原样放行（绝不 return null）
                throw;                              
                                                    //   此时抛出让 Harmony 拒绝整个补丁（原方法原样保留），
                                                    //   绝不返回 null / 空表（那等于删掉原方法体）。
            }
        }

        // ── 替身方法体：运行期门 + 有界记忆化 ─────────────────────────────────────
        //   ⚠ 必须 public：被改写的 IL 在 Assembly-CSharp 里执行，对本程序集的非 public
        //     静态方法做 call 会触发 CLR 可访问性校验失败（MethodAccessException）。
        public static string StripCached(string s)
        {
            bool meter = global::RimLean.Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ModuleState st = State;
            if (st == null || st.Blocked || !st.Active)
            { if (meter) ModuleProbe.Fallback(Slot); return ColoredText.StripTags(s); }      // 未启用 / 被禁 ⇒ 原样（成本复现）
            if (s == null) { if (meter) ModuleProbe.Miss(Slot); return null; }                // StripTags(null) ⇒ NullOrEmpty ⇒ 原样返回 null
            // 无标签快路径（T24）：空串/无标签串宿主原样返回，零哈希探针、零入表。
            if (string.IsNullOrEmpty(s) || (s.IndexOf('<') < 0 && s.IndexOf("(*", StringComparison.Ordinal) < 0))
            { if (meter) ModuleProbe.Hit(Slot); hits++; return s; }

            // 缓存只被首次使用它的线程写入 ⇒ 别的线程原样走 StripTags（杜绝错配键值对）。
            int tid = Thread.CurrentThread.ManagedThreadId;
            if (cacheThreadId < 0) cacheThreadId = tid;
            if (tid != cacheThreadId) { if (meter) ModuleProbe.Miss(Slot); return ColoredText.StripTags(s); }

            string cached = null;
            try { cached = Probe(s); } catch (Exception) { cached = null; faults++; }
            if (cached != null) { if (meter) ModuleProbe.Hit(Slot); hits++; return cached; }

            if (meter) ModuleProbe.Miss(Slot); misses++;
            // ★ 原版调用**不在 try 内**：原版若抛异常，行为与未打补丁时逐字一致（异常照常上抛）。
            string r = ColoredText.StripTags(s);
            try { Store(s, r); } catch (Exception) { faults++; }
            return r;
        }

        // L0：引用级单槽 —— 命中「同一字符串实例被反复测量」（G09 飘字每帧同一个 text 实例、
        //   G10 Alert.Label 已缓存 ⇒ 每帧同一个实例），零哈希、零分配。
        // L1：内容级字典 —— 命中「内容相同但实例不同」的重复测量；命中零分配。
        private static string Probe(string s)
        {
            if (ReferenceEquals(s, lastIn)) return lastOut;
            string hit;
            if (cache.TryGetValue(s, out hit)) return hit;
            return null;
        }

        private static void Store(string s, string r)
        {
            if (ReferenceEquals(r, s)) return;      // 原版没产生新实例（无标签快路径）⇒ 不入缓存
            if (string.IsNullOrEmpty(s) || (s.IndexOf('<') < 0 && s.IndexOf("(*", StringComparison.Ordinal) < 0)) return; // 无标签串永不入表（T24 双保险）
            if (cache.Count >= CacheCap) return;   // 容量上限 ⇒ 内存有界（不再新增，不清空：保住热条目）
            cache[s] = r;
            lastIn = s; lastOut = r;
            stores++;
        }

        private static bool Blocked() { return State == null || State.Blocked; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mStripCached = typeof(G8651).GetMethod("StripCached",
                    BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(string) }, null);
                mOrigStripTags = AccessTools.Method(typeof(ColoredText), "StripTags", new Type[] { typeof(string) }, null);
            }
            catch (Exception)
            {
                mStripCached = null; mOrigStripTags = null;
            }
        }

        private static bool IsStripTagsCall(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Call) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != "StripTags") return false;
            if (mb.DeclaringType == null) return false;
            if (mb.DeclaringType.FullName != "Verse.ColoredText") return false;
            try
            {
                ParameterInfo[] ps = mb.GetParameters();
                return ps.Length == 1 && ps[0].ParameterType == typeof(string);
            }
            catch (Exception) { return false; }
        }

        // ── 形态锚分析器（与 Validate 共用；Transpiler 也走它 ⇒ 同源） ───────────────
        private sealed class Shape
        {
            public int CodeSize, FirstByte, LastByte, EhCount, InstrCount;
            public int StripTagsCalls, TmpContentLoads, SetTextCalls, CurFontStyleCalls;
            public int GuisCalcHeightCalls, GuisCalcSizeCalls, NewObjCount, BranchCount;
            // 指令级 opcode 计数（1.7 实测值；由 CLR 的 OpCodes 表解码得出，不写死 token）
            public int Ldsfld, Ldarg0, Ldarg1, Call, Callvirt, Ret;
        }

        // ⚠ opcode 名与操作数宽度一律由 CLR 的 System.Reflection.Emit.OpCodes 现场生成（权威表 226 条），
        //   不写死字节宽度、不写死 metadata token。
        private static readonly Dictionary<int, int> OpWidths = BuildOpWidths();

        private static Dictionary<int, int> BuildOpWidths()
        {
            Dictionary<int, int> d = new Dictionary<int, int>();
            try
            {
                foreach (FieldInfo fi in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    object v = fi.GetValue(null);
                    if (!(v is OpCode)) continue;
                    OpCode op = (OpCode)v;
                    int size;
                    switch (op.OperandType)
                    {
                        case OperandType.InlineNone: size = 0; break;
                        case OperandType.ShortInlineBrTarget:
                        case OperandType.ShortInlineI:
                        case OperandType.ShortInlineVar: size = 1; break;
                        case OperandType.ShortInlineR: size = 4; break;
                        case OperandType.InlineVar:
                        case OperandType.InlineBrTarget:
                        case OperandType.InlineField:
                        case OperandType.InlineI:
                        case OperandType.InlineMethod:
                        case OperandType.InlineSig:
                        case OperandType.InlineString:
                        case OperandType.InlineTok:
                        case OperandType.InlineType: size = 4; break;
                        case OperandType.InlineI8: size = 8; break;
                        case OperandType.InlineR: size = 8; break;
                        case OperandType.InlineSwitch: size = -1; break;
                        default: size = 0; break;
                    }
                    d[unchecked((ushort)op.Value)] = size;   // 两字节 opcode 的 Value 是负数(short)，取低 16 位
                }
            }
            catch (Exception) { d.Clear(); }
            return d;
        }

        private static MethodInfo SafeResolveMethod(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveMethod(token) as MethodInfo; }
            catch (Exception) { return null; }
        }

        private static FieldInfo SafeResolveField(Module mod, int token)
        {
            if (mod == null) return null;
            try { return mod.ResolveField(token); }
            catch (Exception) { return null; }
        }

        private static bool Analyze(MethodBase m, out Shape s)
        {
            s = new Shape();
            if (m == null) return false;
            MethodBody body = null;
            try { body = m.GetMethodBody(); } catch (Exception) { }
            if (body == null) return false;
            try { s.EhCount = body.ExceptionHandlingClauses.Count; } catch (Exception) { s.EhCount = -1; }
            byte[] il = null;
            try { il = body.GetILAsByteArray(); } catch (Exception) { }
            if (il == null || il.Length == 0) return false;
            s.CodeSize = il.Length;
            s.FirstByte = il[0];
            s.LastByte = il[il.Length - 1];
            Module mod = m.Module;
            int i = 0;
            while (i < il.Length)
            {
                int code = il[i]; i++;
                int width;
                if (code == 0xFE)
                {
                    if (i >= il.Length) return false;
                    int b2 = il[i]; i++;
                    code = 0xFE00 | b2;
                    int w2;
                    if (!OpWidths.TryGetValue(code, out w2)) return false;
                    if (w2 < 0)
                    {
                        if (i + 4 > il.Length) return false;
                        int sw = BitConverter.ToInt32(il, i);
                        if (sw < 0 || i + 4 + 4 * sw > il.Length) return false;
                        i += 4 + 4 * sw;
                        continue;
                    }
                    width = w2;
                }
                else
                {
                    int w1;
                    if (!OpWidths.TryGetValue(code, out w1)) return false;
                    if (w1 < 0)
                    {
                        
                        if (i + 4 > il.Length) return false;
                        int sw = BitConverter.ToInt32(il, i);
                        if (sw < 0 || i + 4 + 4 * sw > il.Length) return false;
                        i += 4 + 4 * sw;
                        continue;
                    }
                    width = w1;
                }
                if (i + width > il.Length) return false;
                int token = (width == 4) ? BitConverter.ToInt32(il, i) : 0;
                s.InstrCount++;
                
                
                
                
                if (code == 0x7E)   
                {
                    FieldInfo fi = SafeResolveField(mod, token);
                    if (fi != null && fi.DeclaringType != null && fi.DeclaringType.FullName == "Verse.Text"
                        && fi.Name == "tmpTextGUIContent") s.TmpContentLoads++;
                    s.Ldsfld++;
                }
                else if (code == 0x28 || code == 0x6F || code == 0x73)   
                {
                    MethodInfo mi = SafeResolveMethod(mod, token);
                    if (mi != null && mi.DeclaringType != null)
                    {
                        string dt = mi.DeclaringType.FullName;
                        if (dt == "Verse.ColoredText" && mi.Name == "StripTags") s.StripTagsCalls++;
                        else if (dt == "Verse.Text" && mi.Name == "get_CurFontStyle") s.CurFontStyleCalls++;
                        else if (dt == "UnityEngine.GUIStyle" && mi.Name == "CalcHeight") s.GuisCalcHeightCalls++;
                        else if (dt == "UnityEngine.GUIStyle" && mi.Name == "CalcSize") s.GuisCalcSizeCalls++;
                        else if (dt == "UnityEngine.GUIContent" && mi.Name == "set_text") s.SetTextCalls++;
                    }
                    if (code == 0x73) s.NewObjCount++;
                    if (code == 0x28) s.Call++; else s.Callvirt++;
                }
                else if (code == 0x02) s.Ldarg0++;
                else if (code == 0x03) s.Ldarg1++;
                else if (code == 0x2A) s.Ret++;
                if (IsBranch(code)) s.BranchCount++;
                i += width;
            }
            return i == il.Length;
        }

        private static bool IsBranch(int code)
        {
            
            switch (code)
            {
                case 0x2B: case 0x2C: case 0x2D: case 0x2E: case 0x2F: case 0x30:
                case 0x31: case 0x32: case 0x33: case 0x34: case 0x35: case 0x36:
                case 0x37: case 0x38: case 0x39: case 0x3A: case 0x3B: case 0x3C:
                case 0x3D: case 0x3E: case 0x3F: case 0x40: case 0x41: case 0x42:
                case 0x43: case 0x44: case 0x45: case 0xDD: case 0xDE:
                    return true;
                default:
                    return false;
            }
        }

        private static int CountCalls(MethodBase m, Type owner, string methodName)
        {
            Shape sh;
            if (!Analyze(m, out sh)) return -1;
            // Analyze 只统计了本模块关心的目标；这里用同一解码器再走一遍通用计数。
            MethodBody body = null;
            try { body = m.GetMethodBody(); } catch (Exception) { }
            if (body == null) return -1;
            byte[] il = null;
            try { il = body.GetILAsByteArray(); } catch (Exception) { }
            if (il == null) return -1;
            Module mod = m.Module;
            int n = 0, i = 0;
            while (i < il.Length)
            {
                int code = il[i]; i++;
                int width;
                if (code == 0xFE)
                {
                    if (i >= il.Length) return -1;
                    int b2 = il[i]; i++;
                    code = 0xFE00 | b2;
                    int w2;
                    if (!OpWidths.TryGetValue(code, out w2)) return -1;
                    if (w2 < 0)
                    {
                        if (i + 4 > il.Length) return -1;
                        int sw = BitConverter.ToInt32(il, i);
                        if (sw < 0 || i + 4 + 4 * sw > il.Length) return -1;
                        i += 4 + 4 * sw;
                        continue;
                    }
                    width = w2;
                }
                else
                {
                    int w1;
                    if (!OpWidths.TryGetValue(code, out w1)) return -1;
                    if (w1 < 0)
                    {
                        if (i + 4 > il.Length) return -1;
                        int sw = BitConverter.ToInt32(il, i);
                        if (sw < 0 || i + 4 + 4 * sw > il.Length) return -1;
                        i += 4 + 4 * sw;
                        continue;
                    }
                    width = w1;
                }
                if (i + width > il.Length) return -1;
                if (code == 0x28 || code == 0x6F || code == 0x73)
                {
                    int token = BitConverter.ToInt32(il, i);
                    MethodInfo mi = SafeResolveMethod(mod, token);
                    if (mi != null && mi.DeclaringType == owner && mi.Name == methodName) n++;
                }
                i += width;
            }
            return n;
        }

        public static string Stats()
        {
            return "applied=" + applied + " hits=" + hits + " misses=" + misses + " stores=" + stores +
                   " faults=" + faults + " cacheThread=" + cacheThreadId;
        }

        public static string Report()
        {
            return "G8651 应用=" + applied + " 命中=" + hits + " 未命中=" + misses + " 入缓存=" + stores + " 故障=" + faults + " 缓存线程=" + cacheThreadId + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中槽=" + ModuleProbe.HitCount(Slot) + " 未命中槽=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot);
        }
    }

    // ===== manifest 尾注（统一登记；本模块写盘边界不含 ModuleProbe.cs） ================
    
    //     new ManifestRow("G8651", typeof(G8651), nameof(G8651.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8651.Bind"),
    // 并同步 ModuleProbe.ManifestRows 常量（+1）。
    // =================================================================================
}
