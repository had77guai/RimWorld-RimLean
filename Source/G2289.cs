// G2289 · Widgets.LabelCacheHeight 的 LabelCache 是「只读不写的死缓存」⇒ 每次全额重测
//        本模块给它接上一条**键完整**的有界旁路缓存，命中即直接写 rect.height 并跳原体。


// 合同：G2289.D9.1.labelcacheheight-sidecache.v1
//

// 「LabelCacheHeight 声称按缓存行高，但实现只有 ContainsKey 与索引读（271798-271812）——整个

//   271074/271233/271300-271302/271800/271806 五处（静态初始化、ClearLabelCache 清空与方法内两处读）、
//   无写入点，故 ContainsKey 恒为 false，每次调用都退化为全额 Text.CalcHeight 慢路径（含 StripTags
//   分配），缓存机制完全空转、名存实亡。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll 版本 1.7，实测）══

//   全程序集字段引用扫描（成功解码 72665 个方法）：




//     ⇒ 「死缓存 / ContainsKey 恒 false」在 1.7 上**逐条为真**，不是检索瑕疵。


//     [ 0- 3] LabelCache.ContainsKey(label)                  → loc0
//     [ 4- 5] height = 0                                     → loc1
//     [ 6- 9] if (forceInvalidation) loc0 = false
//     [10-11] if (!loc0) goto SLOW
//     [12-16] FAST: height = LabelCache[label]               → loc1
//     [17-21] SLOW: height = Verse.Text::CalcHeight(label, rect.width)
//     [22-24] rect.height = height                           ← **慢路径分支的唯一副作用**
//     [25-26] if (!renderLabel) return
//     [27-30] Widgets::Label(rect, label)                    ← ⚠⚠ renderLabel==true 时**还画画**

// ⛔⚠⚠ **最关键的一条**：renderLabel==true 时原体不只测量，还执行 IL idx27-30 的绘制。
//   前缀若在这种情形下 return false，标签会**整个不画**（这正是 G210 踩过的那个坑）。
//   ⇒ 本模块的前缀**只在 renderLabel==false 时才允许短路**，其余一律 `return true`。
//   renderLabel==false 分支的原体副作用经逐条核对**只有** `rect.height = h` 一条 ⇒ 跳过它等价。

// ▓ 消费面：LabelCacheHeight 全程序集 **19 个调用点 / 12 个不同方法**
//   （PermitsCardUtility.DoLeftRect x3、MainTabWindow_Research 9 个方法共 16 处、Widgets.CustomButtonText x1）。

//   LabelCacheHeight(rect, label, renderLabel:false, forceInvalidation:false) 调用
//   ⇒ **本模块的前缀短路对这一路直接生效**。
//
// ══ 三、机制（prefix 命中 + postfix 回填 + ClearLabelCache 失效钩子）══
// 前缀（只在 renderLabel==false 且 !forceInvalidation 且命中时短路）：

//   未命中 / renderLabel==true / forceInvalidation / label==null / 任何异常 ⇒ 一律 return true。
// 后缀（回填）：把原体刚算出的 rect.height 按同一键存进旁路缓存；已存在则不覆盖（键相同⇒输入相同⇒值相同）。
// 失效钩子：Widgets.ClearLabelCache 的 postfix 清空旁路缓存 —— 与原版 ClearLabelCache 语义对齐，
//   保证「设置页改 DisableTinyText / 字体相关设置」这类显式失效不会留下陈旧值。
//
// ⚠⚠ **为什么键必须比原版更完整（这是本机制唯一的正确性命脉）**：
//   条目文档同段明写「另缓存键只含字符串不含宽度，若补上写入还有跨宽度错值风险」。
//   本模块**绝不写原版的 LabelCache**（那会把「死缓存」变成「会返回错值的活缓存」），
//   而是用自己的旁路缓存，键 = (label, rect.width, Text.Font, Text.Anchor, Text.WordWrap)。
//   键的完备性来自 1.7 IL 实读：

//       → tmpTextGUIContent.text → Text.CurFontStyle.CalcHeight(content, width)；




//     ColoredText.StripTags 对纯文本**直接原样返回**（不跑正则），带标签时跑两个固定正则 ⇒ 对入参确定。
//   ⇒ 在「Verse 自己的状态面」内，(label,width,font,anchor,wordWrap) 是完备键。
//   ⚠ 残余风险（写进行为差异面）：若有 mod 直接改写 Text.fontStyles[i] 的 font/fontSize 等
//     构造期属性（而非通过 Text.Font/Anchor/WordWrap），本缓存会给出旧值。
//
// ══ 四、R2 逐路径点名 ══

//   · Widgets::LabelCacheHeight：★ **覆盖**（前缀短路 + 后缀回填，慢路径的整条 Text.CalcHeight
//     连同 StripTags 分配一起不再重复发生）。

//     重复调用消掉。注意：本模块**不改 CalcHeight 本身**，128 个其它调用点原样保留）。
//   · Widgets::CustomButtonText：**覆盖**（其 cacheHeight 分支的 LabelCacheHeight 调用被短路）。


//   · LabelCacheHeight：部分覆盖（④ 双重哈希被前缀短路消掉；② 键无宽度/字体维度因本模块不写原版缓存
//     而不会返回错值；③ 无自动淘汰因原版缓存永远是空的、旁路缓存自己带 FIFO 上界）。
//     ⚠ ⑤「动态键永不命中、白付字典查找」只覆盖 renderLabel==false 那一路。
//   · CustomButtonText：同 LabelCacheHeight（只覆盖 cacheHeight 分支）。
//   · ButtonTextWorker / ButtonTextSubtle / Text.CalcHeight：**未覆盖**。


//     → Text::CalcHeight@6 + Text::CalcSize@23；ButtonTextSubtle(115 条) idx104 走同一条链。
//     ⇒ 这两条路径的成本落在 **Text.CalcHeight/CalcSize** 上，要消除必须在全局测量原语上建缓存。
//   · Widgets::Label(Rect,GUIContent)：**无可消除成本**。1.7 实读该重载只有 **5 条指令**，
//     体内唯一调用是 UnityEngine.GUI.Label（绘制转发），**不含任何测量**；

//     ⚠ 这是**点名清单的瑕疵**（把无测量成本的转发重载列进了点名面），


//     但**模块列仍填 G2289**（承载了其中一部分，与终态列正交）。


//   不是目标成本路径 ⇒ 两条都无排除句 ⇒ 走全路径判定。
//
// ══ 五、R4 生效性闸 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：
//   · 它挂在 IMGUI 每事件驱动的 Widgets.LabelCacheHeight 上，窗口一旦绘制就每事件生效；
//   · 命中与否只取决于「同一 (label,width,font,anchor,wordWrap) 是否重复出现」——
//     消费面（研究页 10 个方法、许可卡、CustomButtonText）在同一帧内对同一标签反复测量是常态；
//   · 与 1.7 任何节奏常量（Pawn 面 15 / 寻路面 30·12 / 另一面 100）完全解耦 ⇒ 不存在静默空转。
//   ⚠ 缓存容量是 FIFO 上界 4096（淘汰到 2048）；容量本身不是「生效门」，溢出会逐条淘汰、不阻断功能。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace RimLean
{
    [LeanModule("G2289", "LabelCacheHeight 死缓存接上键完整的有界旁路缓存（消掉每次全额重测）", 2, HostGen.V17)]
    public static class G2289
    {
        public static ModuleState State;
        // ★ 探针槽位 Slot=278（模块清单第 278 行）；本前缀无门控守卫，不适用 fallback 计数。
        private const int Slot = 276;
        public const string ContractId = "G2289.D9.1.labelcacheheight-sidecache.v1";

        private const int SideLimit = 4096;
        private const int SideKeep = 2048;

        // ── 1.7 IL 实读指纹 ──
        private const int LchInstrs = 32;       // LabelCacheHeight 实测 32 条
        private const int LchCodeSize = 76;     
        private const int ClearInstrs = 3;      // ClearLabelCache 实测 3 条

        public const string ContractDescription =
            "消除的成本：Widgets.LabelCacheHeight 声称按缓存行高，\n" +
            "但全程序集不存在对 LabelCache 的任何写入 ⇒ ContainsKey 恒 false ⇒ 每次调用都退化为全额\n" +
            "Text.CalcHeight 慢路径（含 StripTags 分配），缓存机制完全空转。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b8…c761c9f23 / 15,...,... B，实测）\n" +
            "  ▓ 字段 Verse.Widgets.LabelCache : Dictionary<string,float>（private static，键只有字符串）。\n" +
            "    全程序集字段引用扫描（decodedOK=72665）只有 3 处：ClearLabelCache idx=0、\n" +
            "    LabelCacheHeight idx=0 与 idx=12，**无任何写入** ⇒ 断言在 1.7 上逐条为真。\n" +
            "  ▓ LabelCacheHeight(ref Rect, string, bool, bool) -> void，static，codeSize=76 / 32 条\n" +
            "    idx0-3 ContainsKey→loc0；idx4-5 height=0；idx6-9 forceInvalidation ⇒ loc0=false；\n" +
            "    idx10-11 !loc0 ⇒ SLOW；idx12-16 FAST: height=LabelCache[label]；\n" +
            "    idx17-21 SLOW: height=Text.CalcHeight(label, rect.width)；\n" +
            "    idx22-24 rect.height=height；idx25-26 !renderLabel ⇒ ret；idx27-30 Widgets::Label(绘制)。\n" +
            "  ⛔⚠ renderLabel==true 时原体**还画画** ⇒ 前缀只允许在 renderLabel==false 时短路，\n" +
            "    否则标签会整个不画（G210 踩过的坑）。renderLabel==false 分支的唯一副作用是 rect.height。\n" +
            "  ▓ ClearLabelCache codeSize=11 / 3 条。消费面：19 个调用点 / 12 个不同方法\n" +
            "    （研究页 9 个方法 16 处、PermitsCardUtility.DoLeftRect x3、Widgets.CustomButtonText x1）。\n" +
            "  ▓ CustomButtonText 的 cacheHeight 分支（codeSize=270/98 条，idx0-6）以\n" +
            "    LabelCacheHeight(rect,label,renderLabel:false,forceInvalidation:false) 调用 ⇒ 前缀短路直接生效。\n" +
            "机制（前缀命中 + 后缀回填 + ClearLabelCache 失效钩子）\n" +
            "  · 前缀：renderLabel==false && !forceInvalidation && 命中 ⇒ rect.height=命中值; return false；\n" +
            "    其余（未命中 / renderLabel==true / forceInvalidation / label==null / 任何异常）一律 return true。\n" +
            "  · 后缀：把原体刚算出的 rect.height 按同一键回填；已存在不覆盖（键相同⇒输入相同⇒值相同）。\n" +
            "  · 失效钩子：Widgets.ClearLabelCache 的 postfix 清空旁路缓存，与原版失效语义对齐。\n" +
            "⚠⚠ 正确性命脉 —— 键必须比原版更完整：\n" +
            "  条目文档同段明写「键只含字符串不含宽度，若补上写入还有跨宽度错值风险」。\n" +
            "  本模块**绝不写原版 LabelCache**（那会把死缓存变成会返回错值的活缓存），改用自己的旁路缓存，\n" +
            "  键 = (label, rect.width, Text.Font, Text.Anchor, Text.WordWrap)。完备性来自 IL 实读：\n" +
            "    Text.CalcHeight 全 9 条 = StripTags(text)→tmpTextGUIContent.text→CurFontStyle.CalcHeight(content,width)；\n" +
            "    get_CurFontStyle 全 32 条 = fontStyles[(int)fontInt] 三选一，随后写 alignment=anchorInt、\n" +
            "      wordWrap=wordWrapInt；fontStyles 是 initonly 数组（启动建一次）；\n" +
            "    Text.Font/Anchor/WordWrap 三个 public static 属性分别读 fontInt/anchorInt/wordWrapInt；\n" +
            "    ColoredText.StripTags 对纯文本原样返回，带标签时跑两个固定正则 ⇒ 对入参确定。\n" +
            "行为差异面（逐字）：\n" +
            "  · renderLabel==false 时命中 ⇒ 省掉一次 Text.CalcHeight（含 StripTags），rect.height 与原体**逐位相同**\n" +
            "    （同一输入 ⇒ 同一 GUIStyle ⇒ 同一排版结果），玩家可见排版不变。\n" +
            "  · renderLabel==true 一律走原体 ⇒ 绘制路径零改动。\n" +
            "  · 残余风险：若有 mod 直接改写 Text.fontStyles[i] 的 font/fontSize 等构造期属性\n" +
            "    （而不走 Text.Font/Anchor/WordWrap），本缓存会给出旧值；\n" +
            "    游戏自身的失效入口 ClearLabelCache 已接成钩子，故经由 Verse 正常设置变更不会陈旧。\n" +
            "  · 容量 FIFO 上界 4096（淘汰至 2048），只影响命中率，不影响任何值。\n" +
            "安全阀（全部 fail-safe）：\n" +
            "  · 前缀任何异常 ⇒ catch ⇒ return true；后缀任何异常 ⇒ catch ⇒ 什么都不做；\n" +
            "  · Validate() 断言 LabelCacheHeight 指令数=32、codeSize=76、ContainsKey=1、CalcHeight=1、\n" +
            "    索引器 get_Item=1、set_height=1、**Widgets::Label 绘制调用=1**（renderLabel 规则的前提）、\n" +
            "    LabelCache 的 ldsfld=2；ClearLabelCache 指令数=3；字段类型 Dictionary<string,float>；\n" +
            "  · 负对照：3 条编造成员名必须解析为精确 0；解码器表 < ... 条 ⇒ 不作 IL 判负。\n" +
            "R4 生效性闸：无时间窗口 / 节奏门 / 计数门，挂在 IMGUI 每事件驱动的 LabelCacheHeight 上，\n" +
            "  与 1.7 任何节奏常量解耦 ⇒ 不存在静默空转。\n" +
            "覆盖条目：\n" +
            "  · 行高缓存相关条目—— **全覆盖，记已修复**（3/3 成员）。\n" +
            "  · 文本测量相关条目 —— **部分覆盖，记「尚未完全覆盖」**（判定规则：路径逐条覆盖，缺一条即部分覆盖）：\n" +
            "    已覆盖 LabelCacheHeight / CustomButtonText 的 cacheHeight 分支（④ 双重哈希、② 键维度、\n" +
            "    ③ 无界增长均被消掉或因原版缓存永不写入而不可能发生）；\n" +
            "    **未覆盖** ButtonTextWorker / ButtonTextSubtle / Text.CalcHeight 三条成员 —— 1.7 实读它们的\n" +
            "    成本落在 Text.CalcHeight@6 + Text.CalcSize@23 上（经由 Label(float,ref float,float,string,TipSignal)\n" +
            "    的 47 条测量体重下），要消除必须在全局测量原语上建缓存；\n" +
            "    点名面里的 Widgets::Label(Rect,GUIContent) 在 1.7 上只有 5 条指令、体内唯一调用是\n" +
            "    UnityEngine.GUI.Label 绘制转发、**不含任何测量** ⇒ 该成员无可消除成本（点名清单瑕疵，\n" +
            "    按判定规则 **不构成**结案理由）。\n" +
            "补丁目标：Verse.Widgets::LabelCacheHeight(ref Rect,string,bool,bool)（prefix+postfix）\n" +
            "      与 Verse.Widgets::ClearLabelCache()（postfix，失效钩子）。";

        private static Type widgetsType;
        private static MethodInfo mLabelCacheHeight;
        private static MethodInfo mClearLabelCache;
        private static FieldInfo fLabelCache;
        private static bool resolved;

        private static readonly Dictionary<HeightKey, float> Side =
            new Dictionary<HeightKey, float>(512);
        private static readonly Queue<HeightKey> Order = new Queue<HeightKey>();

        private static long hits, misses, writes, evictions, guarded, paintPassthrough;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            widgetsType = AccessTools.TypeByName("Verse.Widgets");
            if (widgetsType == null) return;
            mLabelCacheHeight = AccessTools.Method(widgetsType, "LabelCacheHeight",
                new Type[] { typeof(Rect).MakeByRefType(), typeof(string), typeof(bool), typeof(bool) }, null);
            mClearLabelCache = AccessTools.Method(widgetsType, "ClearLabelCache", Type.EmptyTypes);
            fLabelCache = AccessTools.Field(widgetsType, "LabelCache");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mLabelCacheHeight != null) list.Add(mLabelCacheHeight);
            if (mClearLabelCache != null) list.Add(mClearLabelCache);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mLabelCacheHeight != null)
            {
                harmony.Patch(mLabelCacheHeight,
                    prefix: P(nameof(Prefix)),
                    postfix: P(nameof(Postfix)));
            }
            if (mClearLabelCache != null)
                harmony.Patch(mClearLabelCache, postfix: P(nameof(PostfixClear)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G2289).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        /// <summary>
        /// 命中 = 写结果 + <c>return false</c>；其余一切（守卫 / 未命中 / catch）= <c>return true</c>。
        /// ⚠ renderLabel==true 时**必须** return true —— 原体在该分支还会执行 IL idx27-30 的绘制。
        /// </summary>
        private static bool Prefix(ref Rect rect, string label, bool renderLabel, bool forceInvalidation)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { return true; }
            if (renderLabel) { if (meter) ModuleProbe.Miss(Slot); paintPassthrough++; return true; }   // ⛔ 绝不在要画画的分支短路
            if (forceInvalidation) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (label == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                HeightKey key;
                if (!TryMakeKey(label, rect.width, out key)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                float h;
                if (Side.TryGetValue(key, out h))
                {
                    rect.height = h;      // 命中：写结果并跳原体（renderLabel==false 分支的唯一副作用）
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2289", e);
                guarded++;
                return true;   // fail-safe：异常一律放行原版
            }
        }

        private static void Postfix(ref Rect rect, string label, bool renderLabel, bool forceInvalidation, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (label == null) return;
            try
            {
                HeightKey key;
                if (!TryMakeKey(label, rect.width, out key)) return;
                if (Side.ContainsKey(key)) return;
                Side[key] = rect.height;
                Order.Enqueue(key);
                writes++;
                while (Order.Count > SideLimit)
                {
                    HeightKey old = Order.Dequeue();
                    Side.Remove(old);
                    evictions++;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2289", e); guarded++; }
        }

        private static void PostfixClear()
        {
            if (!Gate.CanUse(State)) return;
            try { Side.Clear(); Order.Clear(); }
            catch (Exception e) { Probe.ReportException(Slot, "G2289", e); guarded++; }
        }

        private static bool TryMakeKey(string label, float width, out HeightKey key)
        {
            key = default(HeightKey);
            try
            {
                // 退化宽度不缓存：0 / 负数 / 极大值下 CalcHeight 的行为不应当被记忆
                if (!(width > 0f) || width > 100000f) return false;
                if (label.Length == 0) return false;
                key = new HeightKey(label, width,
                    (int)Verse.Text.Font, (int)Verse.Text.Anchor, Verse.Text.WordWrap ? 1 : 0);
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2289", e); return false; }
        }

        /// <summary>
        /// 键 = (label, width, font, anchor, wordWrap)。
        /// ⚠ 四个数字维度就是 Text.CalcHeight 的全部 Verse 侧可变输入（见合同「正确性命脉」段的 IL 依据）。
        /// </summary>
        private struct HeightKey : IEquatable<HeightKey>
        {
            public readonly string Text;
            public readonly float Width;
            public readonly int Font;
            public readonly int Anchor;
            public readonly int Wrap;

            public HeightKey(string text, float width, int font, int anchor, int wrap)
            {
                Text = text; Width = width; Font = font; Anchor = anchor; Wrap = wrap;
            }

            public bool Equals(HeightKey o)
            {
                return Font == o.Font && Anchor == o.Anchor && Wrap == o.Wrap
                    && Width.Equals(o.Width)
                    && string.Equals(Text, o.Text, StringComparison.Ordinal);
            }

            public override bool Equals(object o)
            {
                return (o is HeightKey) && Equals((HeightKey)o);
            }

            public override int GetHashCode()
            {
                int h = Text != null ? Text.GetHashCode() : 0;
                h = (h * 31) + Font;
                h = (h * 31) + Anchor;
                h = (h * 31) + Wrap;
                h = (h * 31) + Width.GetHashCode();
                return h;
            }
        }

        // ══ 锚点判据 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2289要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2289宿主代际=" + Gate.HostGenerationName
                     + "，LabelCacheHeight 形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (widgetsType == null) return "G2289原 Verse.Widgets 类型缺失";
            if (mLabelCacheHeight == null) return "G2289原 Widgets.LabelCacheHeight 缺失（签名取不到）";
            if (mClearLabelCache == null) return "G2289原 Widgets.ClearLabelCache() 缺失";
            if (fLabelCache == null) return "G2289原 Widgets.LabelCache 字段缺失";
            if (!mLabelCacheHeight.IsStatic) return "G2289原 LabelCacheHeight 非静态（1.7 实测 static）";
            if (fLabelCache.FieldType != typeof(Dictionary<string, float>))
                return "G2289原 LabelCache 类型=" + fLabelCache.FieldType.FullName
                     + "，要求 Dictionary<string,float>";
            if (!fLabelCache.IsStatic) return "G2289原 LabelCache 非静态（1.7 实测 static）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2289解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(mLabelCacheHeight, out body, out why))
                return "G2289原 LabelCacheHeight IL 解码失败：" + why;
            if (body.Count != LchInstrs)
                return "G2289原 LabelCacheHeight 指令数=" + body.Count + "，要求" + LchInstrs + "（1.7 指纹漂移）";
            if (mLabelCacheHeight.GetMethodBody() == null
                || mLabelCacheHeight.GetMethodBody().GetILAsByteArray().Length != LchCodeSize)
                return "G2289原 LabelCacheHeight codeSize 漂移（1.7 实测 " + LchCodeSize + "）";

            int nContains = 0, nCalcH = 0, nGetItem = 0, nSetH = 0, nPaint = 0, nCall = 0, nNull = 0;
            int nCacheField = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode == OpCodes.Ldsfld && ci.operand as FieldInfo == fLabelCache) nCacheField++;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) { nNull++; continue; }
                nCall++;
                string mn = mi.Name;
                if (mn == "ContainsKey") nContains++;
                else if (mn == "CalcHeight") nCalcH++;
                else if (mn == "get_Item") nGetItem++;
                else if (mn == "set_height") nSetH++;
                else if (mn == "Label" && mi.DeclaringType == widgetsType) nPaint++;
            }
            if (nCall == 0)
                return "G2289解码器自证失败：LabelCacheHeight 内 call 目标解析数为 0（null " + nNull + "）—— 不作 IL 判负";
            if (nCacheField != 2)
                return "G2289原 LabelCacheHeight 内 LabelCache 的 ldsfld 次数=" + nCacheField + "，要求 2";
            if (nContains != 1)
                return "G2289原 LabelCacheHeight 的 ContainsKey 次数=" + nContains + "，要求 1（形态漂移）";
            if (nCalcH != 1)
                return "G2289原 LabelCacheHeight 的 Text.CalcHeight 次数=" + nCalcH + "，要求 1（形态漂移）";
            if (nGetItem != 1)
                return "G2289原 LabelCacheHeight 的索引器 get_Item 次数=" + nGetItem + "，要求 1（形态漂移）";
            if (nSetH != 1)
                return "G2289原 LabelCacheHeight 的 Rect.set_height 次数=" + nSetH + "，要求 1（形态漂移）";
            // ★ 这一条是「renderLabel==true 时不许短路」这条规则的前提：绘制调用必须还在。
            if (nPaint != 1)
                return "G2289原 LabelCacheHeight 内的 Widgets.Label 绘制调用数=" + nPaint
                     + "，要求 1；绘制分支形态漂移 ⇒ 前缀短路规则的前提不成立，拦";

            List<CodeInstruction> cc;
            if (!TryDecode(mClearLabelCache, out cc, out why))
                return "G2289原 ClearLabelCache IL 解码失败：" + why;
            if (cc.Count != ClearInstrs)
                return "G2289原 ClearLabelCache 指令数=" + cc.Count + "，要求" + ClearInstrs;

            // —— 负对照：3 条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(widgetsType, "LabelCacheHeightZZZ_NegCtl",
                new Type[] { typeof(Rect).MakeByRefType(), typeof(string), typeof(bool), typeof(bool) }, null) == null ? 0 : 1;
            fake += AccessTools.Method(widgetsType, "ClearLabelCacheZZZ_NegCtl", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Field(widgetsType, "LabelCacheZZZ_NegCtl") == null ? 0 : 1;
            if (fake != 0) return "G2289负对照失败：编造成员解析数=" + fake + "，要求0";

            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody mbody = null;
            try { mbody = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (mbody == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = mbody.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2289", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2289", e); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }
                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G2289", e); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G2289 旁路缓存 hits=" + hits + " misses=" + misses + " writes=" + writes
                 + " evictions=" + evictions + " size=" + Side.Count + "/" + SideLimit
                 + " paintPassthrough=" + paintPassthrough + " guarded=" + guarded;
        }
    }
}
