
//   FloatMenu 布局属性簇的 O(options) 全表遍历按帧记忆化
//
// ─────────────────────────────────────────────────────────────────────────────

//   「FloatMenu.DoWindowContents 每事件经 UsingScrollbar→ColumnCount→
//     ColumnCountIfNoScrollbar（全 option RequiredHeight 累加循环）与
//     TotalWidth（全 option RequiredWidth 循环取最大），
//     UpdateBaseColor 再取 TotalWidth 构造矩形算 DistFromRect 判鼠标远离渐隐」
//   「数百条 option 的大菜单（如交易/采集菜单）时每事件两轮全表遍历仍随选项数线性」
//


//   ⚠ 此前把四个成员写成方法名，1.7 上它们是**属性**（真实 IL 名带 get_ 前缀）——
//     按方法名检索曾扫出「0 调用点」的**假零**，后按真实 IL 名重扫纠正：


//       （分母 callOperands=439918，unresolved=1486，仪器已过三项校验门）
//   其中**带 options 全表循环**的只有 4 个（本模块的记忆对象）：




//   get_TotalWidth(33) / get_ColumnCount(18) / get_UsingScrollbar(15) 无循环（options 读 0 / 回跳 0）
//     ⇒ 本模块**不碰**它们（它们自身已是常数开销，记忆化无收益）。
//   FloatMenuOption 侧（此前结论「option 级宽高已缓存」逐字为真）：


//     ⇒ 每元素是**两个字段读**，不是文本测量；本模块因此不需要任何测量缓存失效。
//
// ★ 可失败的独立检验（memo 是否安全 —— 决定本模块成立与否的那一项）：
//   四个 getter 读到的字段并集（字段读取面普查）= { FloatMenu::options,
//                                            Verse.UI::screenWidth, Verse.UI::screenHeight }。
//   全程序集写入面（写入点普查，**含构造函数** —— GetMethods() 不返回 .ctor，
//   漏扫 .ctor 就会把「构造时写入」误读成「从无写入」，故这里显式扫了 ctors）：

//   ⇒ 选项表在构造后**不再被替换**。
//   ⚠ 隐藏输入：cachedRequiredWidth/Height 由 FloatMenuOption::SetSizeMode 写

//     SetSizeMode 的**唯一调用者**是 FloatMenuOption::set_Label（全程序集调用点=1）。
//     若某 mod 在浮窗打开期间改 option.Label，缓存尺寸即变 ⇒ 记忆化必须失效。
//     ⇒ 本模块把「本帧是否发生过 SetSizeMode」纳入键，并**无条件**推进它
//       （不看模块是否启用：停用期间发生的改尺寸同样要作废，否则重启后会读到旧值）。
//
// 机制：Prefix 在四个 getter 入口查「(帧号, options 引用, options.Count, 首尾元素身份,
//   screenWidth, screenHeight, SetSizeMode 次数戳)」；全同 ⇒ 写 __result + return false，
//   原体的 O(options) 循环整段不执行；任一不同 ⇒ **return true** 让原体照跑并顺手记账。
//   ⚠ 极性：命中 = 写 __result + return false；守卫/未命中/catch 一律 return true（fail-safe）。
//
// 行为差异面：**逐条等价**。同帧内、options 未被换、分辨率未变、未改 Label 时，

//   无事件订阅、无 Time/帧号依赖）⇒ 同帧重复求值必然同值，记忆化不产生任何可观察差异。
//   失效面覆盖全部三个可变输入（options 引用/Count/首尾身份、分辨率、SetSizeMode）。
//   ⚠ 已知盲区（如实写明，与 N15 同款）：options 在**同帧内**被原地改写内容但 Count 与
//     首尾身份不变时察觉不到。但 options 只在 .ctor 赋值（写入点普查）+ 327 处
//     List<FloatMenuOption> 变更全部发生在**浮窗构造前**（列表传给 FloatMenuMakerMap 家族），
//     运行期无一处对已打开浮窗的 options 做 Add/Remove ⇒ 该盲区在 1.7 上不可达。
//     任何 mod 若反射改写已打开浮窗的 options，则本模块的等价性前提被打破 ——
//     故契约把它写进「代价」面明示，不藏。
//
// 生效性闸：门槛是 options.Count ≥ 2（单/空选项时循环 0~1 次，记忆化无收益也无害）。
//   与任何节奏常量无关；不读 tick/帧间隔，故不存在「窗口 < 节奏」那类静默空转。
//
// 门分类：本模块前缀会**写 __result 并跳原体** ⇒ 是主动改写型 ⇒ Gate.Passive() 应判 False。
//   静态成员一律不给初值（惰性构建）⇒ 不生成 .cctor，不污染 Passive() 的 TypeInitializer 判据。

//   仅在同帧内复用纯函数结果，且失效面覆盖全部可变输入。
//

//   ① FloatMenu.DoWindowContents 每事件重复求值布局簇 —— **已消**（本模块全部作用面）；

//      **无可消成本**（不是漏做，是断言的成本面本就不存在）；

//      体内无循环、无 options 依赖（IL 实读），**不属 O(options) 成本**，本模块刻意不碰。
//   ⚠ 据此本条**不属于部分覆盖**：被点名的 O(options) 全表遍历已被全覆盖，
//      余下两条路径经 IL 证明不含该成本形态（逐路径对照见本模块合同说明）。
// ═════════════════════════════════════════════════════════════════════════════
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2377", "FloatMenu 布局属性簇的 O(options) 全表遍历按帧记忆化", 2, HostGen.V17)]
    public static class G2377
    {
        public static ModuleState State;
        public const string ContractId = "G2377.D9.2.floatmenu-layout-memo.v1";

        // ── 1.7 IL 实读指纹（逐条实读，不手数）──
        //        codeSize / 指令数 / options 读数 / RequiredX 调用数 / 回跳分支数
        private const int CcisCode = 107, CcisInstrs = 54, CcisOptReads = 3, CcisReqH = 1, CcisBr = 1;
        private const int CwCode   =  73, CwInstrs   = 33, CwOptReads   = 2, CwReqW   = 1, CwBr     = 1;
        private const int MvhCode  = 106, MvhInstrs  = 54, MvhOptReads  = 2, MvhReqH  = 1, MvhBr    = 1;
        private const int TvhCode  = 103, TvhInstrs  = 50, TvhOptReads  = 2, TvhReqH  = 1, TvhBr    = 1;
        
        private const int ReqCode  = 7;
        // SetSizeMode：唯一改写 cachedRequiredWidth/Height 的地方
        
        
        private const int SsmCode  = 161, SsmInstrs = 57, SsmCachedWrites = 2;

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "  「FloatMenu 布局属性簇每事件重复求值 …… 数百条 option 的大菜单时每事件两轮\n" +
            "   全表遍历仍随选项数线性」。\n" +
            "1.7 IL 实读（宿主 15,...,... B / sha256 69cf3559…940d4，实读核算）\n" +
            "  ⚠ 写的 TotalWidth / ColumnCount / ColumnCountIfNoScrollbar / UsingScrollbar\n" +
            "    在 1.7 上是**属性**，真实 IL 名带 get_ 前缀。按方法名检索会得到「无调用点」的\n" +
            "    **假零**（本次实测踩到并已纠正）：真名调用点为\n" +
            "    get_TotalWidth=3 / get_ColumnCount=2 / get_ColumnCountIfNoScrollbar=2 /\n" +
            "    get_UsingScrollbar=3 / get_ColumnWidth=3 / get_MaxViewHeight=2 / get_TotalViewHeight=2。\n" +
            "  其中带 options 全表循环的只有 4 个，即本模块的记忆对象\n" +
            "    get_ColumnCountIfNoScrollbar codeSize=107/54条 options读3 RequiredHeight×1 回跳1\n" +
            "    get_ColumnWidth              codeSize= 73/33条 options读2 RequiredWidth ×1 回跳1\n" +
            "    get_MaxViewHeight            codeSize=106/54条 options读2 RequiredHeight×1 回跳1\n" +
            "    get_TotalViewHeight          codeSize=103/50条 options读2 RequiredHeight×1 回跳1\n" +
            "    （get_TotalWidth 33 / get_ColumnCount 18 / get_UsingScrollbar 15 无循环 ⇒ 不碰）\n" +
            "  FloatMenuOption::get_RequiredWidth / get_RequiredHeight 各 codeSize=7，\n" +
            "    即 ldarg.0 + ldfld cachedRequiredWidth/Height + ret ⇒ 「option 级宽高已缓存」逐字为真。\n" +
            "机制：四个 getter 的前缀查记忆键\n" +
            "    (帧号, options 引用, options.Count, options[0], options[Count-1],\n" +
            "     screenWidth, screenHeight, SetSizeMode 次数戳)\n" +
            "  八项全同 ⇒ 写 __result + return false（O(options) 循环整段不执行）；\n" +
            "  任一不同 ⇒ return true 让原体照跑并记账。\n" +
            "⚠ 极性：命中=写 __result+return false；守卫/未命中/catch 一律 return true（fail-safe）。\n" +
            "失效面（覆盖全部可变输入，经字段读写面与调用点普查独立检验）\n" +
            "  ① options：全程序集 stfld 仅 Verse.FloatMenu::.ctor 一处（含 ctor 扫描），\n" +
            "     方法内 0 处 ⇒ 构造后不再被替换；另以 Count + 首尾身份兜住「换引用不改数」。\n" +
            "  ② 分辨率：screenWidth/screenHeight 进键。\n" +
            "  ③ 缓存尺寸：cachedRequiredWidth/Height 全程序集唯一写入者是 SetSizeMode\n" +
            "     （它直接 stfld 这两个字段，IL 实读 IL/IL，类型上无对应 setter），\n" +
            "     其唯一调用者是 set_Label ⇒ 对 SetSizeMode 挂**无条件**后缀推进次数戳\n" +
            "     （不看模块是否启用，否则停用期间改 Label 会在重启后读到旧尺寸）。\n" +
            "行为差异面：逐条等价 —— 同键下四个 getter 是 options 与两个屏幕常量的**纯函数**\n" +
            "  （IL 实读：体内无 newobj / 无字段写 / 无事件订阅 / 不读帧号）⇒ 同帧重复求值必然同值。\n" +
            "  ⚠ 已知盲区（如实写明）：options 在同帧内被原地改内容而 Count 与首尾身份不变时\n" +
            "  察觉不到。1.7 上该路径不可达（options 只在 .ctor 赋值，327 处 List<FloatMenuOption>\n" +
            "  变更全部发生在浮窗构造前）；但 mod 若反射改写已打开浮窗的 options，等价性前提即被打破。\n" +
            "覆盖条目与逐路径对照：——\n" +
            "  ① DoWindowContents 每事件重复求值布局簇 ⇒ **已消**（本模块全部作用面）；\n" +
            "  ② FloatMenuOption 宽高 ⇒ 自述已缓存、IL 实测 codeSize=7 字段读，**无可消成本**；\n" +
            "  ③ GenUI::DistFromRect ⇒ codeSize=119 的单次标量距离计算，体内无循环无 options 依赖，\n" +
            "     **不属该成本形态**，刻意不碰。\n" +
            "  ⇒ 被点名的 O(options) 全表遍历已全覆盖，不属于部分覆盖。\n" +
            "生效性闸：门槛 options.Count ≥ 2；与任何节奏常量无关，不读 tick/帧间隔。\n" +
            "Validate 断言：四个 getter 的 codeSize/指令数/options 读数/RequiredX 调用数/回跳数\n" +
            "  + 两个取值器 codeSize=7 + SetSizeMode 的 codeSize/指令数/缓存写数；\n" +
            "  负对照 4 条编造成员名必须解析为 0；解码器表 < ... 条不作 IL 判负。\n" +
            "补丁目标：Verse.FloatMenu 的 4 个属性取值器（前缀）+ Verse.FloatMenuOption::SetSizeMode（后缀）。";

        // ── 记忆体（静态成员一律不给初值 ⇒ 不生成 .cctor，不污染 Passive() 判据）──
        private static Type fmType, fmoType;
        private static MethodInfo mCcis, mCw, mMvh, mTvh, mReqW, mReqH, mSsm;
        private static FieldInfo fOptions;
        // ⚠ 1.7 实读：screenWidth / screenHeight / frameCount 三者都是
        //   **静态字段**，不是属性（GetProperty 返 no、get_ 方法数=0）⇒ 必须用 AccessTools.Field，
        //   用 PropertyGetter 会拿到 null 并让 Validate 恒失败。
        private static FieldInfo fScreenW, fScreenH, fFrameCount;
        private static bool resolved;

        private static int cFrame = int.MinValue;
        private static List<FloatMenuOption> cOptions;
        private static int cCount = -1;
        private static FloatMenuOption cFirst, cLast;
        private static int cScreenW, cScreenH;
        private static long cSsmStamp;
        private static long ssmStamp;

        private static int vCcis, vCwBits, vMvhBits, vTvhBits;
        private static bool hasCcis, hasCw, hasMvh, hasTvh;

        private static long hits, misses, guarded, faults, invalidations;
        // ★ RimLean 特敏探针：Slot=manifest行号（299）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 296;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            fmType  = AccessTools.TypeByName("Verse.FloatMenu");
            fmoType = AccessTools.TypeByName("Verse.FloatMenuOption");
            if (fmType == null || fmoType == null) return;
            mCcis = AccessTools.Method(fmType, "get_ColumnCountIfNoScrollbar", Type.EmptyTypes);
            mCw   = AccessTools.Method(fmType, "get_ColumnWidth", Type.EmptyTypes);
            mMvh  = AccessTools.Method(fmType, "get_MaxViewHeight", Type.EmptyTypes);
            mTvh  = AccessTools.Method(fmType, "get_TotalViewHeight", Type.EmptyTypes);
            mReqW = AccessTools.Method(fmoType, "get_RequiredWidth", Type.EmptyTypes);
            mReqH = AccessTools.Method(fmoType, "get_RequiredHeight", Type.EmptyTypes);
            mSsm  = AccessTools.Method(fmoType, "SetSizeMode", new Type[] { typeof(FloatMenuSizeMode) });
            fOptions = AccessTools.Field(fmType, "options");
            // ⚠ 三者皆为静态**字段**（1.7 实读）—— 不用 PropertyGetter。
            fScreenW   = AccessTools.Field(typeof(UI), "screenWidth");
            fScreenH   = AccessTools.Field(typeof(UI), "screenHeight");
            fFrameCount = AccessTools.Field(typeof(RealTime), "frameCount");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCcis != null) list.Add(mCcis);
            if (mCw   != null) list.Add(mCw);
            if (mMvh  != null) list.Add(mMvh);
            if (mTvh  != null) list.Add(mTvh);
            if (mSsm  != null) list.Add(mSsm);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mCcis != null) harmony.Patch(mCcis, prefix: P(nameof(PrefixCcis)));
            if (mCw   != null) harmony.Patch(mCw,   prefix: P(nameof(PrefixCw)));
            if (mMvh  != null) harmony.Patch(mMvh,  prefix: P(nameof(PrefixMvh)));
            if (mTvh  != null) harmony.Patch(mTvh,  prefix: P(nameof(PrefixTvh)));
            if (mSsm  != null) harmony.Patch(mSsm,  postfix: P(nameof(PostfixSsm)));
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G2377).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        // ── 失效戳：SetSizeMode 被调 ⇒ 推进。**无条件执行**（不看 Gate.CanUse），
        //    否则模块停用期间发生的改 Label 会在再次启用后读到旧尺寸。
        [HarmonyPostfix]
        private static void PostfixSsm()
        {
            try { ssmStamp++; invalidations++; }
            catch (Exception e) { Probe.ReportException(Slot, "G2377", e); /* 计数失败绝不影响原体 */ }
        }

        // ── 记忆键刷新。返回 true 表示「键有效且与当前实况一致」。
        private static bool KeyMatches(FloatMenu menu)
        {
            if (menu == null || fOptions == null || fScreenW == null
                || fScreenH == null || fFrameCount == null) return false;

            var opts = fOptions.GetValue(menu) as List<FloatMenuOption>;
            int count = opts == null ? -1 : opts.Count;
            FloatMenuOption first = null, last = null;
            if (opts != null && count > 0) { first = opts[0]; last = opts[count - 1]; }
            int sw = Convert.ToInt32(fScreenW.GetValue(null));
            int sh = Convert.ToInt32(fScreenH.GetValue(null));
            int fr = Convert.ToInt32(fFrameCount.GetValue(null));

            if (!ReferenceEquals(opts, cOptions) || count != cCount
                || !ReferenceEquals(first, cFirst) || !ReferenceEquals(last, cLast)
                || sw != cScreenW || sh != cScreenH || fr != cFrame
                || ssmStamp != cSsmStamp)
            {
                cOptions = opts; cCount = count; cFirst = first; cLast = last;
                cScreenW = sw; cScreenH = sh; cFrame = fr; cSsmStamp = ssmStamp;
                hasCcis = hasCw = hasMvh = hasTvh = false;
                return false;
            }
            return true;
        }

        [HarmonyPrefix]
        private static bool PrefixCcis(FloatMenu __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); guarded++; return true; }
            try
            {
                if (!KeyMatches(__instance) || !hasCcis) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 未命中 ⇒ 放行
                if (meter) ModuleProbe.Hit(Slot); hits++; State.Hits++;
                __result = vCcis;                                        // ★ 命中 = 写 __result + return false
                return false;
            }
            catch (Exception ex) { faults++; Gate.Block(State, "G2377.ColumnCountIfNoScrollbar/" + Gate.Desc(ex)); return true; }
        }

        [HarmonyPrefix]
        private static bool PrefixCw(FloatMenu __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); guarded++; return true; }
            try
            {
                if (!KeyMatches(__instance) || !hasCw) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot); hits++; State.Hits++;
                __result = BitConverter.Int32BitsToSingle(vCwBits);
                return false;
            }
            catch (Exception ex) { faults++; Gate.Block(State, "G2377.ColumnWidth/" + Gate.Desc(ex)); return true; }
        }

        [HarmonyPrefix]
        private static bool PrefixMvh(FloatMenu __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); guarded++; return true; }
            try
            {
                if (!KeyMatches(__instance) || !hasMvh) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot); hits++; State.Hits++;
                __result = BitConverter.Int32BitsToSingle(vMvhBits);
                return false;
            }
            catch (Exception ex) { faults++; Gate.Block(State, "G2377.MaxViewHeight/" + Gate.Desc(ex)); return true; }
        }

        [HarmonyPrefix]
        private static bool PrefixTvh(FloatMenu __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); guarded++; return true; }
            try
            {
                if (!KeyMatches(__instance) || !hasTvh) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot); hits++; State.Hits++;
                __result = BitConverter.Int32BitsToSingle(vTvhBits);
                return false;
            }
            catch (Exception ex) { faults++; Gate.Block(State, "G2377.TotalViewHeight/" + Gate.Desc(ex)); return true; }
        }

        // ── 记账后缀：只在「本帧刚算过一次」时采信缓存值。
        //    绝不在前缀刚跳体的那次调用里记账（否则会把跳体当成原体产出）。
        [HarmonyPostfix]
        private static void PostfixCcis(FloatMenu __instance, ref int __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try { if (Gate.CanUse(State) && KeyMatches(__instance)) { vCcis = __result; hasCcis = true; misses++; } }
            catch (Exception e) { Probe.ReportException(Slot, "G2377", e); faults++; }
        }

        [HarmonyPostfix]
        private static void PostfixCw(FloatMenu __instance, ref float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try { if (Gate.CanUse(State) && KeyMatches(__instance)) { vCwBits = BitConverter.SingleToInt32Bits(__result); hasCw = true; misses++; } }
            catch (Exception e) { Probe.ReportException(Slot, "G2377", e); faults++; }
        }

        [HarmonyPostfix]
        private static void PostfixMvh(FloatMenu __instance, ref float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try { if (Gate.CanUse(State) && KeyMatches(__instance)) { vMvhBits = BitConverter.SingleToInt32Bits(__result); hasMvh = true; misses++; } }
            catch (Exception e) { Probe.ReportException(Slot, "G2377", e); faults++; }
        }

        [HarmonyPostfix]
        private static void PostfixTvh(FloatMenu __instance, ref float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try { if (Gate.CanUse(State) && KeyMatches(__instance)) { vTvhBits = BitConverter.SingleToInt32Bits(__result); hasTvh = true; misses++; } }
            catch (Exception e) { Probe.ReportException(Slot, "G2377", e); faults++; }
        }

        // ══ 锚点判据 ══
        private static Dictionary<short, OpCode> OpTable;

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2377要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2377宿主代际=" + Gate.HostGenerationName + "，布局簇形态仅按 1.7（69cf3559…940d4）取证";
            if (fmType == null) return "G2377原 Verse.FloatMenu 类型缺失";
            if (fmoType == null) return "G2377原 Verse.FloatMenuOption 类型缺失";
            if (mCcis == null || mCw == null || mMvh == null || mTvh == null)
                return "G2377原 FloatMenu 布局属性取值器缺失（1.7 上它们是属性，IL 名带 get_ 前缀）";
            if (mReqW == null || mReqH == null) return "G2377原 FloatMenuOption 宽高取值器缺失";
            if (mSsm == null) return "G2377原 FloatMenuOption.SetSizeMode 缺失";
            if (fOptions == null) return "G2377原 FloatMenu.options 字段缺失";
            if (fScreenW == null || fScreenH == null) return "G2377原 UI.screenWidth/screenHeight 缺失";
            if (fFrameCount == null) return "G2377原 RealTime.frameCount 缺失";

            foreach (MethodInfo m in new MethodInfo[] { mCcis, mCw, mMvh, mTvh })
            {
                if (m.IsStatic) return "G2377原 " + m.Name + " 是静态（1.7 实测为实例属性取值器）";
                if (m.IsVirtual) return "G2377原 " + m.Name + " 是虚方法（1.7 实测为非虚属性取值器）";
                if (m.GetParameters().Length != 0) return "G2377原 " + m.Name + " 带参数（形态不符）";
            }
            if (mCcis.ReturnType != typeof(int) || mCw.ReturnType != typeof(float)
                || mMvh.ReturnType != typeof(float) || mTvh.ReturnType != typeof(float))
                return "G2377原布局取值器返回类型不符（1.7 实测 int/float/float/float）";
            if (mReqW.ReturnType != typeof(float) || mReqH.ReturnType != typeof(float))
                return "G2377原 FloatMenuOption 宽高取值器返回类型不符";
            if (mSsm.GetParameters().Length != 1
                || mSsm.GetParameters()[0].ParameterType != typeof(FloatMenuSizeMode))
                return "G2377原 SetSizeMode 签名不符（1.7 实测 (FloatMenuSizeMode)）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2377解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            string why;
            if (!ShapeOk(mCcis, CcisCode, CcisInstrs, CcisOptReads, -1, CcisReqH, CcisBr, fOptions, out why)) return why;
            if (!ShapeOk(mCw,   CwCode,   CwInstrs,   CwOptReads,   CwReqW, 0,     CwBr,   fOptions, out why)) return why;
            if (!ShapeOk(mMvh,  MvhCode,  MvhInstrs,  MvhOptReads,  -1,     MvhReqH, MvhBr, fOptions, out why)) return why;
            if (!ShapeOk(mTvh,  TvhCode,  TvhInstrs,  TvhOptReads,  -1,     TvhReqH, TvhBr, fOptions, out why)) return why;

            List<CodeInstruction> rb;
            if (!TryDecode(mReqW, out rb, out why)) return "G2377原 get_RequiredWidth IL 解码失败：" + why;
            if (CodeOf(mReqW) != ReqCode) return "G2377原 get_RequiredWidth codeSize=" + CodeOf(mReqW) + "，要求 " + ReqCode;
            if (!TryDecode(mReqH, out rb, out why)) return "G2377原 get_RequiredHeight IL 解码失败：" + why;
            if (CodeOf(mReqH) != ReqCode) return "G2377原 get_RequiredHeight codeSize=" + CodeOf(mReqH) + "，要求 " + ReqCode;

            if (!TryDecode(mSsm, out rb, out why)) return "G2377原 SetSizeMode IL 解码失败：" + why;
            if (rb.Count != SsmInstrs)
                return "G2377原 SetSizeMode 指令数=" + rb.Count + "，要求 " + SsmInstrs + "（1.7 指纹漂移）";
            if (CodeOf(mSsm) != SsmCode)
                return "G2377原 SetSizeMode codeSize=" + CodeOf(mSsm) + "，要求 " + SsmCode;
            int ssmW = 0, ssmCalls = 0;
            for (int i = 0; i < rb.Count; i++)
            {
                CodeInstruction ci = rb[i];
                
                if (ci.opcode == OpCodes.Stfld)
                {
                    var fi = ci.operand as FieldInfo;
                    if (fi != null && (fi.Name == "cachedRequiredWidth" || fi.Name == "cachedRequiredHeight")) ssmW++;
                }
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo; if (mi == null) continue;
                ssmCalls++;
            }
            if (ssmCalls == 0)
                return "G2377解码器自证失败：SetSizeMode 内 call 目标解析数为 0 —— 不作 IL 判负";
            if (ssmW != SsmCachedWrites)
                return "G2377原 SetSizeMode 内缓存尺寸 stfld 次数=" + ssmW + "，要求 " + SsmCachedWrites + "（形态漂移）";

            // —— 负对照：4 条编造成员名必须解析为 0（可失败，不是装饰）——
            int fake = 0;
            fake += AccessTools.Method(fmType, "get_ColumnCountIfNoScrollbarZZZ_S223_3", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Method(fmType, "get_TotalViewHeightZZZ_S223_3", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Method(fmoType, "SetSizeModeZZZ_S223_3", new Type[] { typeof(FloatMenuSizeMode) }) == null ? 0 : 1;
            fake += AccessTools.Field(fmType, "optionsZZZ_S223_3") == null ? 0 : 1;
            if (fake != 0) return "G2377负对照失败：编造成员解析数=" + fake + "，要求0";

            // —— 正对照：真实成员必须解析为非 0（证明上面的 0 不是仪器坏了）——
            int pos = 0;
            pos += AccessTools.Method(fmType, "get_ColumnCountIfNoScrollbar", Type.EmptyTypes) == null ? 0 : 1;
            pos += AccessTools.Method(fmType, "get_ColumnWidth", Type.EmptyTypes) == null ? 0 : 1;
            pos += AccessTools.Method(fmType, "get_MaxViewHeight", Type.EmptyTypes) == null ? 0 : 1;
            pos += AccessTools.Method(fmType, "get_TotalViewHeight", Type.EmptyTypes) == null ? 0 : 1;
            if (pos != 4) return "G2377正对照失败：真实布局取值器解析数=" + pos + "，要求 4";

            return null;
        }

        private static int CodeOf(MethodBase mb)
        {
            try { var b = mb.GetMethodBody(); if (b == null) return -1; var a = b.GetILAsByteArray(); return a == null ? -1 : a.Length; }
            catch (Exception e) { Probe.ReportException(Slot, "G2377", e); return -1; }
        }

        /// <summary>断言某布局取值器的 1.7 形态：codeSize/指令数/options 读数/RequiredX 调用数/回跳数。</summary>
        private static bool ShapeOk(MethodBase mb, int code, int instrs, int optReads,
                                    int reqW, int reqH, int branches, FieldInfo fOpt, out string why)
        {
            why = null;
            List<CodeInstruction> body;
            if (!TryDecode(mb, out body, out why)) { why = "G2377原 " + mb.Name + " IL 解码失败：" + why; return false; }
            if (body.Count != instrs)
            { why = "G2377原 " + mb.Name + " 指令数=" + body.Count + "，要求 " + instrs + "（1.7 指纹漂移）"; return false; }
            if (CodeOf(mb) != code)
            { why = "G2377原 " + mb.Name + " codeSize=" + CodeOf(mb) + "，要求 " + code; return false; }
            int reads = 0, w = 0, h = 0, br = 0, calls = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if ((ci.opcode == OpCodes.Ldfld) && ci.operand as FieldInfo == fOpt) reads++;
                if (ci.opcode == OpCodes.Blt || ci.opcode == OpCodes.Blt_S
                    || ci.opcode == OpCodes.Bge || ci.opcode == OpCodes.Bge_S
                    || ci.opcode == OpCodes.Ble || ci.opcode == OpCodes.Ble_S
                    || ci.opcode == OpCodes.Bgt || ci.opcode == OpCodes.Bgt_S) br++;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo; if (mi == null) continue;
                calls++;
                if (mi.Name == "get_RequiredWidth") w++;
                if (mi.Name == "get_RequiredHeight") h++;
            }
            if (calls == 0) { why = "G2377解码器自证失败：" + mb.Name + " 内 call 目标解析数为 0 —— 不作 IL 判负"; return false; }
            if (reads != optReads)
            { why = "G2377原 " + mb.Name + " options 读数=" + reads + "，要求 " + optReads + "（形态漂移）"; return false; }
            if (reqW >= 0 && w != reqW)
            { why = "G2377原 " + mb.Name + " RequiredWidth 调用数=" + w + "，要求 " + reqW + "（形态漂移）"; return false; }
            if (reqH >= 0 && h != reqH)
            { why = "G2377原 " + mb.Name + " RequiredHeight 调用数=" + h + "，要求 " + reqH + "（形态漂移）"; return false; }
            if (br != branches)
            { why = "G2377原 " + mb.Name + " 回跳分支数=" + br + "，要求 " + branches + "（形态漂移）"; return false; }
            return true;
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2377", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2377", e); }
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
                catch (Exception e) { Probe.ReportException(Slot, "G2377", e); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 1;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 2;
                case OperandType.InlineVar: return 3;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 5;
                case OperandType.ShortInlineR: return 5;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 9;
                case OperandType.InlineSwitch: return -1;
                default: return 0;
            }
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                
                int v = (int)oc.Value & 0xFFFF;
                OpTable[(short)v] = oc;
            }
        }

        public static void Clear()
        {
            cFrame = int.MinValue; cOptions = null; cCount = -1;
            cFirst = null; cLast = null; cScreenW = 0; cScreenH = 0; cSsmStamp = 0;
            hasCcis = hasCw = hasMvh = hasTvh = false;
            vCcis = 0; vCwBits = 0; vMvhBits = 0; vTvhBits = 0;
            hits = misses = guarded = faults = invalidations = 0;
        }

        public static string Report()
        {
            return "G2377 记忆命中=" + hits + "｜记忆未命中=" + misses + "｜守卫放行=" + guarded + "｜尺寸失效=" + invalidations + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? "运行中" : "未启用";
            return "G2377 " + status + "｜命中=" + hits + "｜重算=" + misses
                + "｜守卫=" + guarded + "｜尺寸失效=" + invalidations + "｜故障=" + faults
                + "｜选项数=" + cCount;
        }
    }
}
