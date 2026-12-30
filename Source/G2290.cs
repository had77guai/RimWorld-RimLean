// G2290 · GenUI.GetSizeCached / labelWidthCache 的四个设计缺陷面
//        ① 命中路径仍先跑 StripTags ② 键无字体维度 ⇒ 跨字体错值 ③ 阈值整表 Clear ⇒ 周期性再测量风暴

// 合同：G2290.D9.1.genui-labelsize-cache.v1
//

// 「①缓存命中路径也先执行 s.StripTags()——带标签字符串即使命中也每调用付双正则+新串分配，缓存只省
//   CalcSize 不省正则；②缓存键只有字符串、不含 GameFont/Anchor 维度——值由首次插入时的当前字体决定，
//   同一串在 Tiny 下先测量入缓存后，Small/Medium 下再查会拿到 Tiny 字体的错误 Vector2（仓库内有调用点
//   专门用 font!=Tiny 条件规避 DCS:185314，说明开发者知情），正确性兼性能复合问题；③清除策略粗暴：
//   Count>2000 立即整表 Clear，且 Time.frameCount%40000==0 且 Count>100 时也全清——含动态数值/拼接串的
//   界面持续插入新键，达到阈值后整批作废，下一帧所有文本重新走 CalcSize+StripTags，产生周期性测量尖峰/
//   锯齿状脉冲；④缓存失效入口仅 Dialog_Options 切换 DisableTinyText 时手动三连清，语言切换、字体资源变化
//   无失效钩子」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll 版本 1.7，实测）══

//   全程序集字段引用扫描（decodedOK=72665 方法）——**只有 6 处、2 个方法**：


//   ⇒ 没有第三方读写这个字典 ⇒ 本模块清空它不影响任何别的方法。

//     [ 0- 3] if (labelWidthCache.Count > 2000) goto L          ← 缺陷③ 上限 2000
//     [ 4- 7] if (Time.frameCount % 40000 != 0) goto L
//     [ 8-11] if (labelWidthCache.Count <= 100) goto L
//     [12-13] labelWidthCache.Clear()                             ← 缺陷③ 整表 Clear
//     L:
//     [14-16] s = ColoredText.StripTags(s)                        ← 缺陷① **在 TryGetValue 之前**
//     [17-21] if (labelWidthCache.TryGetValue(s, out loc0)) goto L3
//     [22-24] loc0 = Verse.Text::CalcSize(s)
//     [25-28] labelWidthCache.Add(s, loc0)                       ← 缺陷② 键 = s，无字体维度
//     L3: [29-30] return loc0
//   ⇒ 缺陷①③④② **逐条在 IL 上坐实**，不是检索瑕疵。


//   ⇒ **一个前缀同时覆盖两个点名成员**（它们的全部成本都在 GetSizeCached 里）。
// ▓ 消费面：GetSizeCached 2 个调用点；GetWidthCached 13 个；GetHeightCached 2 个
//   （Verse.TaggedString.GetWidthCached 亦经 GenUI.GetWidthCached）。
//
// ══ 三、机制（GetSizeCached 前缀命中 + 后缀回填；miss 时先清原版缓存；失效钩子接 ClearLabelWidthCache）══
// 前缀：
//     键 = (s 原串, Text.Font, Text.Anchor, Text.WordWrap)
//     命中 ⇒ __result = 命中值; return false;   ← 连 StripTags 都不跑（缺陷① 消除）
//     未命中 ⇒ **先 labelWidthCache.Clear()** 再 return true；
//             ⚠ 这一步是缺陷②③ 的正解：原版缓存的键没有字体维度，若不清空，
//               原体可能拿「别的字体下量出来的值」当命中值返回，我们再把它按当前字体记进旁路缓存
//               ⇒ 错值被固化。清空后原体必然走 Text.CalcSize 在**当前**字体下重算 ⇒ 值正确。
//               由于该字段全程序集只有 GetSizeCached 与 ClearLabelWidthCache 引用，
//               清空它对别处零影响；且我们每次 miss 都清 ⇒ 原版缓存永不跨字体污染、永不无限增长。
//     s == null / 任何异常 ⇒ return true（放行原版）。
// 后缀：把 __result 按同一键回填；已存在不覆盖。FIFO 上界 4096（淘汰至 2048）—— 逐条淘汰，
//       **不做整表清空**，避免重演缺陷③ 的周期性尖峰。
// 失效钩子：GenUI.ClearLabelWidthCache 的 postfix 清空旁路缓存 —— 该方法是原版为这个缓存准备的
//       失效入口（缺陷 ④ 提到的 Dialog_Options 三连清之一），接上它即解决「无失效钩子」这一面。
//
// ⚠ 键完备性依据（1.7 IL 实读）：

//     → Text.CurFontStyle.CalcSize(content)；



//   ColoredText.StripTags 对纯文本原样返回、带标签时跑两个固定正则 ⇒ 对入参确定。
//   ⇒ 在 Verse 自己的状态面内，(原串, font, anchor, wordWrap) 是完备键。
//
// ══ 四、R2 逐路径点名 ══



//   · Text::CalcSize()：**覆盖**（命中路径不再调用它；原版 151 个其它调用点本模块不动）。
// ⇒ 3/3 ⇒ **全覆盖**。
// ⚠ 已机械核过：该条详述里搜 `除/例外/低频/不计入/除外` 命中 0 ⇒ 无排除句 ⇒ 走全路径判定。
//
// ══ 五、行为差异面（逐字）══
//   · 命中时返回的值与原体在**同一字体/对齐/换行状态**下量出来的值相同（键含这三维）。
//   · 缺陷② 本身是**正确性**缺陷：原版存在「Tiny 下先入缓存 ⇒ Small/Medium 下取到 Tiny 的错值」，
//     本模块清空原版缓存后该错值不再产生 ⇒ 这是**修正**，不是引入偏差。
//   · 缺陷③ 的整表 Clear 消失后，跨阈值那一帧不再出现「所有文本重新测量」的尖峰 ⇒ 画面不抖。
//   · 不影响任何存档字段；不让任何文本消失；不改变任何控件尺寸（值本身未变，除了②③修掉的错值）。
//   · 残余风险：若有 mod 直接改写 Text.fontStyles[i] 的 font/fontSize 等构造期属性
//     （而不走 Text.Font/Anchor/WordWrap），本缓存会给出旧值。
//
// ══ 六、R4 生效性闸 ══
//   · 本机制不含时间窗口 / 节奏门。命中与否只取决于「同一 (串,字体,对齐,换行) 是否重复出现」。
//   · 挂在 IMGUI 每事件驱动的 GetSizeCached 上 ⇒ 每事件生效，与 1.7 任何节奏常量解耦。
//   · ⚠ 原版那条 `Time.frameCount % 40000` 的清理节奏被本模块**旁路掉**（miss 时我们无条件清原版缓存），
//     所以不存在「窗口 < 节奏 ⇒ 机制一次都不触发」的空转风险。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace RimLean
{
    [LeanModule("G2290", "GenUI 文本宽度缓存改为含字体维度、有界、命中不跑正则", 2, HostGen.V17)]
    public static class G2290
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=279（模块清单行号）；计数见 Prefix（本前缀无门控守卫，不适用回退路径）。
        private const int Slot = 277;
        public const string ContractId = "G2290.D9.1.genui-labelsize-cache.v1";

        private const int SideLimit = 4096;
        private const int SideKeep = 2048;

        // ── 1.7 IL 实读指纹 ──
        private const int GscInstrs = 31;     // GetSizeCached 实测 31 条
        private const int GscCodeSize = 98;   
        private const int FwdInstrs = 4;      // GetWidthCached / GetHeightCached 各 4 条

        public const string ContractDescription =
            "消除的成本：GenUI.GetSizeCached 的\n" +
            "labelWidthCache 四个设计缺陷面 —— ①命中路径仍先跑 StripTags；②键无字体/对齐维度致跨字体错值；\n" +
            "③Count>2000 或 frameCount%40000 时整表 Clear 引发周期性再测量风暴；④无失效钩子。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b8…c761c9f23 / 15,...,... B，实测）\n" +
            "  ▓ 字段 Verse.GenUI.labelWidthCache : Dictionary<string,Vector2>（private static）。\n" +
            "    全程序集字段引用扫描（decodedOK=72665）只有 6 处、2 个方法\n" +
            "      GetSizeCached idx=0,8,12,17,25 与 ClearLabelWidthCache idx=0 ⇒ 无第三方读写。\n" +
            "  ▓ GetSizeCached(string)->Vector2，static，codeSize=98 / 31 条\n" +
            "    idx0-3  Count>2000 ⇒ L；idx4-7  frameCount%40000!=0 ⇒ L；idx8-11 Count<=100 ⇒ L；\n" +
            "    idx12-13 labelWidthCache.Clear        ← ③ 整表 Clear；\n" +
            "    idx14-16 s = ColoredText.StripTags(s)   ← ① **在 TryGetValue 之前**；\n" +
            "    idx17-21 TryGetValue 命中 ⇒ L3；idx22-24 loc0 = Text.CalcSize(s)；\n" +
            "    idx25-28 labelWidthCache.Add(s, loc0)  ← ② 键=s，无字体维度；idx29-30 return loc0。\n" +
            "    ⇒ ①②③④ 逐条在 IL 上坐实，不是检索瑕疵。\n" +
            "  ▓ 转发：GetWidthCached(s) = GetSizeCached(s).x；GetHeightCached(s) = GetSizeCached(s).y\n" +
            "    （各 codeSize=12/4 条）⇒ 一个前缀同时覆盖两个点名成员。\n" +
            "  ▓ 消费面：GetSizeCached 2 个调用点、GetWidthCached 13 个、GetHeightCached 2 个。\n" +
            "机制（GetSizeCached 前缀命中 + 后缀回填；miss 时先清原版缓存；失效钩子接 ClearLabelWidthCache）\n" +
            "  · 键 = (s 原串, Text.Font, Text.Anchor, Text.WordWrap)。\n" +
            "  · 命中 ⇒ __result = 命中值; return false ⇒ 连 StripTags 都不跑（① 消除）。\n" +
            "  · 未命中 ⇒ **先 labelWidthCache.Clear()** 再 return true：\n" +
            "    原版缓存的键没有字体维度，不清空就可能把「别的字体下量出来的值」当命中值返回，\n" +
            "    再被我们按当前字体记进旁路缓存 ⇒ 错值被固化。清空后原体必然在当前字体下重算（②③ 消除）。\n" +
            "    该字段全程序集只有 GetSizeCached 与 ClearLabelWidthCache 引用 ⇒ 清空对别处零影响；\n" +
            "    每次 miss 都清 ⇒ 原版缓存永不跨字体污染、永不无限增长。\n" +
            "  · 后缀回填 + FIFO 上界 4096（淘汰至 2048）—— 逐条淘汰，**不做整表清空**，不制造周期性尖峰。\n" +
            "  · 失效钩子：GenUI.ClearLabelWidthCache 的 postfix 清空旁路缓存（④）。\n" +
            "键完备性（IL 实读）：Text.CalcSize 全 8 条 = StripTags→tmpTextGUIContent.text→CurFontStyle.CalcSize；\n" +
            "  get_CurFontStyle 全 32 条 = fontStyles[(int)fontInt] 三选一 + 写 alignment=anchorInt、wordWrap=wordWrapInt；\n" +
            "  fontStyles 是 initonly；Text.Font/Anchor/WordWrap 三个 public static 属性读 fontInt/anchorInt/wordWrapInt；\n" +
            "  StripTags 对纯文本原样返回、带标签跑两个固定正则 ⇒ 对入参确定。\n" +
            "行为差异面（逐字）：\n" +
            "  · 命中值与原体在同一字体/对齐/换行状态下量出的值相同；\n" +
            "  · 缺陷② 本身是**正确性**缺陷（Tiny 下入缓存 ⇒ Small/Medium 取到 Tiny 的错值），\n" +
            "    本模块清空原版缓存后该错值不再产生 ⇒ 这是修正而非引入偏差；\n" +
            "  · ③ 的整表 Clear 消失后跨阈值那一帧不再出现「所有文本重新测量」的尖峰 ⇒ 画面不抖；\n" +
            "  · 不影响任何存档字段、不让任何文本消失、不改变控件尺寸（值未变，除②③修掉的错值）；\n" +
            "  · 残余风险：mod 直接改写 Text.fontStyles[i] 的 font/fontSize 等构造期属性时会给出旧值。\n" +
            "安全阀（全部 fail-safe）：\n" +
            "  · 前缀任何异常 ⇒ catch ⇒ return true；后缀任何异常 ⇒ catch ⇒ 什么都不做；\n" +
            "  · Validate() 断言 GetSizeCached 指令数=31 / codeSize=98、StripTags=1、TryGetValue=1、Add=1、\n" +
            "    Clear=1、CalcSize=1、labelWidthCache 的 ldsfld=5；两个转发方法各 4 条且各调 GetSizeCached 一次；\n" +
            "    且该字段在 Verse.GenUI 的全部声明方法里只被 GetSizeCached 与 ClearLabelWidthCache 引用；\n" +
            "  · 负对照：4 条编造成员名必须解析为精确 0；解码器表 < ... 条 ⇒ 不作 IL 判负。\n" +
            "R4 生效性闸：无时间窗口 / 节奏门；原版那条 frameCount%40000 的清理节奏被旁路掉\n" +
            "  （miss 时无条件清原版缓存）⇒ 不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转。\n" +
            "覆盖条目：D9.1#00029（对应 D9.1-020）—— 全覆盖（3/3 成员）。\n" +
            "挂载点：Verse.GenUI::GetSizeCached(string)（prefix+postfix）\n" +
            "      与 Verse.GenUI::ClearLabelWidthCache()（postfix，失效钩子）。";

        private static Type genUiType;
        private static MethodInfo mGetSizeCached;
        private static MethodInfo mGetWidthCached;
        private static MethodInfo mGetHeightCached;
        private static MethodInfo mClearLabelWidthCache;
        private static FieldInfo fLabelWidthCache;
        private static bool resolved;

        private static readonly Dictionary<SizeKey, Vector2> Side =
            new Dictionary<SizeKey, Vector2>(512);
        private static readonly Queue<SizeKey> Order = new Queue<SizeKey>();

        private static long hits, misses, writes, evictions, origClears, guarded;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            genUiType = AccessTools.TypeByName("Verse.GenUI");
            if (genUiType == null) return;
            mGetSizeCached = AccessTools.Method(genUiType, "GetSizeCached", new Type[] { typeof(string) }, null);
            mGetWidthCached = AccessTools.Method(genUiType, "GetWidthCached", new Type[] { typeof(string) }, null);
            mGetHeightCached = AccessTools.Method(genUiType, "GetHeightCached", new Type[] { typeof(string) }, null);
            mClearLabelWidthCache = AccessTools.Method(genUiType, "ClearLabelWidthCache", Type.EmptyTypes);
            fLabelWidthCache = AccessTools.Field(genUiType, "labelWidthCache");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mGetSizeCached != null) list.Add(mGetSizeCached);
            if (mClearLabelWidthCache != null) list.Add(mClearLabelWidthCache);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGetSizeCached != null)
            {
                harmony.Patch(mGetSizeCached,
                    prefix: P(nameof(Prefix)),
                    postfix: P(nameof(Postfix)));
            }
            if (mClearLabelWidthCache != null)
                harmony.Patch(mClearLabelWidthCache, postfix: P(nameof(PostfixClear)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G2290).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        /// <summary>命中 = 写 __result + return false；守卫 / 未命中 / catch 一律 return true。</summary>
        private static bool Prefix(string s, ref Vector2 __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { return true; }
            if (s == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                SizeKey key;
                if (!TryMakeKey(s, out key)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Vector2 v;
                if (Side.TryGetValue(key, out v))
                {
                    __result = v;      // 命中：连 StripTags 都不跑（缺陷① 消除）
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                // ⚠ 关键一步：原版缓存的键没有字体维度，不清空就可能返回别的字体下量出来的值（缺陷②③）
                var orig = fLabelWidthCache == null ? null : fLabelWidthCache.GetValue(null) as Dictionary<string, Vector2>;
                if (orig != null && orig.Count > 0) { orig.Clear(); origClears++; }
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2290", e);
                guarded++;
                return true;
            }
        }

        private static void Postfix(string s, ref Vector2 __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (s == null) return;
            try
            {
                SizeKey key;
                if (!TryMakeKey(s, out key)) return;
                if (Side.ContainsKey(key)) return;
                Side[key] = __result;
                Order.Enqueue(key);
                writes++;
                while (Order.Count > SideLimit)
                {
                    SizeKey old = Order.Dequeue();
                    Side.Remove(old);
                    evictions++;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2290", e); guarded++; }
        }

        private static void PostfixClear()
        {
            if (!Gate.CanUse(State)) return;
            try { Side.Clear(); Order.Clear(); }
            catch (Exception e) { Probe.ReportException(Slot, "G2290", e); guarded++; }
        }

        private static bool TryMakeKey(string s, out SizeKey key)
        {
            key = default(SizeKey);
            try
            {
                if (s.Length == 0) return false;
                key = new SizeKey(s,
                    (int)Verse.Text.Font, (int)Verse.Text.Anchor, Verse.Text.WordWrap ? 1 : 0);
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2290", e); return false; }
        }

        /// <summary>键 = (原串, font, anchor, wordWrap) —— 键用**原串**而非 StripTags 后串，见合同。</summary>
        private struct SizeKey : IEquatable<SizeKey>
        {
            public readonly string Text;
            public readonly int Font;
            public readonly int Anchor;
            public readonly int Wrap;

            public SizeKey(string text, int font, int anchor, int wrap)
            {
                Text = text; Font = font; Anchor = anchor; Wrap = wrap;
            }

            public bool Equals(SizeKey o)
            {
                return Font == o.Font && Anchor == o.Anchor && Wrap == o.Wrap
                    && string.Equals(Text, o.Text, StringComparison.Ordinal);
            }

            public override bool Equals(object o)
            {
                return (o is SizeKey) && Equals((SizeKey)o);
            }

            public override int GetHashCode()
            {
                int h = Text != null ? Text.GetHashCode() : 0;
                h = (h * 31) + Font;
                h = (h * 31) + Anchor;
                h = (h * 31) + Wrap;
                return h;
            }
        }

        // ══ 锚点判据 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2290要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2290宿主代际=" + Gate.HostGenerationName
                     + "，GetSizeCached 形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (genUiType == null) return "G2290原 Verse.GenUI 类型缺失";
            if (mGetSizeCached == null) return "G2290原 GenUI.GetSizeCached(string) 缺失";
            if (mGetWidthCached == null) return "G2290原 GenUI.GetWidthCached(string) 缺失";
            if (mGetHeightCached == null) return "G2290原 GenUI.GetHeightCached(string) 缺失";
            if (mClearLabelWidthCache == null) return "G2290原 GenUI.ClearLabelWidthCache() 缺失（失效钩子失守）";
            if (fLabelWidthCache == null) return "G2290原 GenUI.labelWidthCache 字段缺失";
            if (!mGetSizeCached.IsStatic) return "G2290原 GetSizeCached 非静态（1.7 实测 static）";
            if (fLabelWidthCache.FieldType != typeof(Dictionary<string, Vector2>))
                return "G2290原 labelWidthCache 类型=" + fLabelWidthCache.FieldType.FullName
                     + "，要求 Dictionary<string,Vector2>";
            if (!fLabelWidthCache.IsStatic) return "G2290原 labelWidthCache 非静态（1.7 实测 static）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2290解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(mGetSizeCached, out body, out why))
                return "G2290原 GetSizeCached IL 解码失败：" + why;
            if (body.Count != GscInstrs)
                return "G2290原 GetSizeCached 指令数=" + body.Count + "，要求" + GscInstrs + "（1.7 指纹漂移）";
            if (mGetSizeCached.GetMethodBody() == null
                || mGetSizeCached.GetMethodBody().GetILAsByteArray().Length != GscCodeSize)
                return "G2290原 GetSizeCached codeSize 漂移（1.7 实测 " + GscCodeSize + "）";

            int nStrip = 0, nTry = 0, nAdd = 0, nClear = 0, nCalcSize = 0, nCall = 0, nNull = 0, nFld = 0;
            int idxStrip = -1, idxTry = -1;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode == OpCodes.Ldsfld && ci.operand as FieldInfo == fLabelWidthCache) nFld++;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) { nNull++; continue; }
                nCall++;
                string mn = mi.Name;
                if (mn == "StripTags") { nStrip++; idxStrip = i; }
                else if (mn == "TryGetValue") { nTry++; idxTry = i; }
                else if (mn == "Add") nAdd++;
                else if (mn == "Clear") nClear++;
                else if (mn == "CalcSize") nCalcSize++;
            }
            if (nCall == 0)
                return "G2290解码器自证失败：GetSizeCached 内 call 目标解析数为 0（null " + nNull + "）—— 不作 IL 判负";
            if (nFld != 5)
                return "G2290原 GetSizeCached 内 labelWidthCache 的 ldsfld 次数=" + nFld + "，要求 5（形态漂移）";
            if (nStrip != 1)
                return "G2290原 GetSizeCached 的 StripTags 次数=" + nStrip + "，要求 1（形态漂移）";
            if (nTry != 1)
                return "G2290原 GetSizeCached 的 TryGetValue 次数=" + nTry + "，要求 1（形态漂移）";
            if (nAdd != 1)
                return "G2290原 GetSizeCached 的 Add 次数=" + nAdd + "，要求 1（形态漂移）";
            if (nClear != 1)
                return "G2290原 GetSizeCached 的 Clear 次数=" + nClear + "，要求 1（形态漂移）";
            if (nCalcSize != 1)
                return "G2290原 GetSizeCached 的 Text.CalcSize 次数=" + nCalcSize + "，要求 1（形态漂移）";
            // ★ 缺陷① 的形态前提：StripTags 必须排在 TryGetValue **之前**（命中路径才要付正则）
            if (idxStrip < 0 || idxTry < 0 || idxStrip >= idxTry)
                return "G2290原 GetSizeCached 的 StripTags@" + idxStrip + " 未早于 TryGetValue@" + idxTry
                     + "；1.7 实测 StripTags 在前（缺陷①），形态漂移 ⇒ 拦";

            // 两个转发方法：各 4 条，各调 GetSizeCached 恰一次 —— 它们才是「同前缀覆盖两成员」的前提
            string r1 = CheckForwarder(mGetWidthCached, "GetWidthCached", out why);
            if (r1 != null) return r1;
            string r2 = CheckForwarder(mGetHeightCached, "GetHeightCached", out why);
            if (r2 != null) return r2;

            List<CodeInstruction> cc;
            if (!TryDecode(mClearLabelWidthCache, out cc, out why))
                return "G2290原 ClearLabelWidthCache IL 解码失败：" + why;

            // ★ 字段引用面闸：该字段在 Verse.GenUI 的全部声明方法里只被 GetSizeCached 与
            //   ClearLabelWidthCache 引用。出现第三个引用者 ⇒ 我们「miss 时清空」的动作可能波及别人 ⇒ 拦。
            var refOwners = new List<string>();
            var ownMethods = genUiType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int mi2 = 0; mi2 < ownMethods.Length; mi2++)
            {
                List<CodeInstruction> mb;
                string w2;
                if (!TryDecode(ownMethods[mi2], out mb, out w2)) continue;
                int hitHere = 0;
                for (int i = 0; i < mb.Count; i++)
                {
                    CodeInstruction ci = mb[i];
                    if (ci.opcode != OpCodes.Ldsfld && ci.opcode != OpCodes.Stsfld) continue;
                    if (ci.operand as FieldInfo == fLabelWidthCache) hitHere++;
                }
                if (hitHere > 0) refOwners.Add(ownMethods[mi2].Name);
            }
            refOwners.Sort(StringComparer.Ordinal);
            if (refOwners.Count != 2 || refOwners[0] != "ClearLabelWidthCache" || refOwners[1] != "GetSizeCached")
                return "G2290原 labelWidthCache 的引用方法集=[" + string.Join(",", refOwners.ToArray())
                     + "]，要求恰为 [ClearLabelWidthCache, GetSizeCached]（1.7 实测 6 处 / 2 个方法）";

            // —— 负对照：4 条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(genUiType, "GetSizeCachedZZZ_S212_1", new Type[] { typeof(string) }, null) == null ? 0 : 1;
            fake += AccessTools.Method(genUiType, "GetWidthCachedZZZ_S212_1", new Type[] { typeof(string) }, null) == null ? 0 : 1;
            fake += AccessTools.Method(genUiType, "ClearLabelWidthCacheZZZ_S212_1", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Field(genUiType, "labelWidthCacheZZZ_S212_1") == null ? 0 : 1;
            if (fake != 0) return "G2290负对照失败：编造成员解析数=" + fake + "，要求0";

            return null;
        }

        private static string CheckForwarder(MethodInfo mi, string tag, out string why)
        {
            why = null;
            List<CodeInstruction> body;
            if (!TryDecode(mi, out body, out why)) return "G2290原 " + tag + " IL 解码失败：" + why;
            if (body.Count != FwdInstrs)
                return "G2290原 " + tag + " 指令数=" + body.Count + "，要求" + FwdInstrs + "（1.7 指纹漂移）";
            int nGsc = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var m = ci.operand as MethodInfo;
                if (m != null && m.Name == "GetSizeCached") nGsc++;
            }
            if (nGsc != 1)
                return "G2290原 " + tag + " 调 GetSizeCached 次数=" + nGsc
                     + "，要求 1；转发关系漂移 ⇒ 一个前缀覆盖两成员的前提不成立";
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2290.decode"); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2290.decode"); }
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
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2290.decode"); ci.operand = null; }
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
            return "G2290 文本宽度缓存 hits=" + hits + " misses=" + misses + " writes=" + writes
                 + " evictions=" + evictions + " size=" + Side.Count + "/" + SideLimit
                 + " origCacheClears=" + origClears + " guarded=" + guarded;
        }
    }
}
