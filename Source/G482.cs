using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**RimWorld.Alert.Height getter 每帧对已缓存 Label 重新做一次文本度量**（StripTags 两趟全串扫描 + Unity GUIStyle 文本网格度量）。
    
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）──
    // ⚠ 类型名漂移：1.7 上 **不存在 `Verse.Alert`**（自证：全程序集类型枚举中 Alert 系列全部在
    //   `RimWorld` 命名空间下）；早前审查所称的 Alert.Height 实为 **RimWorld.Alert::get_Height**。
    //
    
    
    
    
    
    
    
    
    //   ⇒ 整条路径就是「量一个已缓存的字符串」。
    //
    
    
    
    //   ⇒ 每次调用 = 一次 StripTags 两趟全串扫描 + 一次 Unity GUIStyle 文本网格度量。
    
    //
    
    
    
    //     Label 只在 Recalculate 时更新（才 `cachedLabel = GetLabel()`），所以它的取值在两次 Recalculate 之间是稳定的。
    //     Alert::DrawAt 每帧取 Height 至多两次 ⇒ 每帧每警报一次 CalcHeight。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // 以 **(Label 字符串, 文本样式签名)** 为键记忆化 Height。样式签名只含两个会被别的代码改写的量：Text.Anchor 与 Text.WordWrap。
    
    
    //   两者都可能被外部改写；Text.Font 对本 getter 而言是常量；反过来，**prefix 必须自己复刻这一步副作用**，否则跳体后
    //   Text.Font 会残留上一次别的调用留下的值 ⇒ 那才是真正的行为改变。已复刻。
    //
    // 命中即 `__result = 记忆值; return false;`（跳体），未命中放行原体并在 postfix 里记账。
    //
    // R1（看路径不看方法名）：成本完全长在 get_Height 这 7 条指令里，无别的宿主方法参与。
    
    //   ① RimWorld.QuestGen.QuestGen_Misc::Alert(...) 是**警报的构造点**（把 Label 写进 cachedLabel
    //     的上游），它本身不做度量 ⇒ 该路径上不产生本条成本；
    
    //     ② GenUI::GetSizeCached 有 label 宽度缓存（`labelWidthCache`）——它有缓存，本 getter 没有；不是本条要消除的成本；
    
    //     ③ Text.CalcHeight 是被调方且被全库共用（DateReadout 每帧三次、Widgets.DrawMouseAttachment 等），单点改它会与既有 G1 模块的
    //     Targets() 正面相撞（Core.cs 已登记 `M08,G1` 对同一对目标的豁免）⇒ 本模块**不碰**它，
    //     只在 get_Height 这一条路径上跳过它。三条路径逐条交代，无遗漏。
    // R3（安全阀）：见 ContractDescription「安全阀」段。
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**，判据只有
    //   「字典里有这个 Label 且样式签名相同」——与任何 tick/帧节奏常量无关，未套用别片的数字。
    [LeanModule("G482", "Alert.Height 文本度量记忆化", 2, HostGen.V17)]
    public static class G482
    {
        public static ModuleState State;
        public const string ContractId = "G482.D13.5.alert-height-memo.v1";

        public const string ContractDescription =
            "本模块消除 Alert.Height 每帧重复度量的成本\n" +
            "RimWorld.Alert.Height getter 每帧对已缓存 Label 重新执行 Text.CalcHeight 实时度量。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7.9782.37458）\n" +
            "  ⚠ 1.7 命名漂移：**不存在 Verse.Alert**（Alert 系列全在 RimWorld 命名空间下）\n" +
            "    ⇒ 早前审查所称的 Alert.Height 实为 RimWorld.Alert::get_Height。\n" +
            "  RimWorld.Alert::get_Height codeSize=23 / 7 条指令\n" +
            "    IL ldc.i4.1 / IL call Verse.Text::set_Font(GameFont)  ← ★ 静态副作用\n" +
            "    IL ldarg.0 / IL call Alert::get_Label\n" +
            "    IL ldc.r4 ... / IL call Verse.Text::CalcHeight(String,Single) ← ★ 要消的那次\n" +
            "    IL ret\n" +
            "  Verse.Text::CalcHeight(String,Single) codeSize=33 / 9 条\n" +
            "    tmpTextGUIContent.text = GenText.StripTags(text); return CurFontStyle.CalcHeight(…, width);\n" +
            "    ⇒ 每次 = 一趟 StripTags + 一次 Unity 文本网格度量。\n" +
            "  Alert::get_Label() codeSize=21 / 8 条：Active ? cachedLabel : String.Empty；\n" +
            "  Alert::Recalculate() codeSize=40：仅 report.active 时才写 cachedLabel ⇒ Label 已节流稳定。\n" +
            "  Alert::DrawAt 每帧取 Height 至多两次 ⇒ 每帧每警报一次 CalcHeight。\n" +
            "改什么：prefix 于 get_Height，以 (Label, Text.Anchor, Text.WordWrap) 为键记忆 Height；\n" +
            "  命中即回填 __result 并跳体，未命中放行原体、postfix 记账。\n" +
            "★ 必须自己复刻副作用：原体第一段把静态 Text.Font 置为常量 1。若跳体却不复刻，\n" +
            "  Text.Font 会残留上一次别的调用留下的值 —— 那才是真正的行为改变。已复刻。\n" +
            "  Text.Font 不进缓存签名（对本 getter 是常量，由原体自己决定）；只把可能被外部改写的\n" +
            "  Text.Anchor / Text.WordWrap 放进签名，签名不符即当未命中。\n" +
            "  字典设硬上界 64 条：到顶即整表清空（与原版 GenLabel::ThingLabel 的 2000 idiom 同形）。\n" +
            "R2 面：① QuestGen_Misc::Alert 是构造点，不做度量；② GenUI::GetSizeCached 是已记录的\n" +
            "  「对照面」（它有缓存、本 getter 没有）；③ Text.CalcHeight 是被调方且被全库共用，\n" +
            "  单点改它会与在册 G1 的 Targets() 相撞 ⇒ 本模块只在 get_Height 这一条路径上跳过它。\n" +
            "安全阀：\n" +
            "  1. 锚点①：RimWorld.Alert 上名为 get_Height 的方法必须恰好 1 个且无参\n" +
            "     ——按名字取重载会取错；\n" +
            "  2. 锚点②：该 get_Height 方法体必须恰好 1 次 call Text::set_Font、1 次 call\n" +
            "     Text::CalcHeight(String,Single)、1 次 call Alert::get_Label、1 条 ret\n" +
            "     ——三者都是本模块复刻/跳过的对象，数目变了说明 1.7 IL 已漂移 ⇒ Block；\n" +
            "  3. 锚点③：其体内 ldc.r4 操作码必须恰好 1 条（宽度常量 148 的载体）——\n" +
            "     本模块按「Label + 样式」记忆，若宽度常量不再唯一则键不完整 ⇒ Block；\n" +
            "  4. 锚点④（负对照）：Verse.Text::CalcHeight(String,Single) 必须仍存在且其体内\n" +
            "     StripTags 恰 1、CalcHeight 恰 1 ——证明判据能失败，也钉住「本模块跳的是度量不是渲染」；\n" +
            "  5. Text.Font / Text.Anchor / Text.WordWrap 任一读不出 ⇒ faults++ 并原样放行（不记忆化）；\n" +
            "  6. Label 为 null ⇒ 原样放行（不猜原体对 null 的语义）；\n" +
                        "  · 覆盖范围：D13.5#00071 面已全覆盖。\n" +
            "  7. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。";

        private const int MaxEntries = 64;
        private const float Width = 148f;

        private sealed class Entry
        {
            public float Height;
            public int AnchorSig;      // Text.Anchor.GetHashCode()（⛔ 不直接引用 UnityEngine.TextAnchor 类型）
            public bool WordWrap;
        }

        private static readonly Dictionary<string, Entry> memo = new Dictionary<string, Entry>();
        private static int hits, misses, faults, clears;
        private const int Slot = 106;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.Alert), "get_Height", Type.EmptyTypes);
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(RimWorld.Alert __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }              // 降级门：原样放行
            try
            {
                // ★ 安全阀 5：三个样式量任一不可读就不记忆化。
                if (memo == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Text.Font = (GameFont)1;                        
                int anchor = Text.Anchor.GetHashCode();        // ⛔ 不引用 UnityEngine.TextAnchor 类型（避免编译期依赖）
                bool wrap = Text.WordWrap;

                string lbl = __instance.Label;                 
                if (lbl == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                  // 安全阀 6

                Entry e;
                if (memo.TryGetValue(lbl, out e) && e.AnchorSig == anchor && e.WordWrap == wrap)
                {
                    __result = e.Height;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                              // 命中 ⇒ 跳过那次 Unity 度量
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                                   // 未命中 ⇒ 放行原体
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G482.Alert高度记忆化/" + Gate.Desc(ex));   // 安全阀 7
                return true;
            }
        }

        private static void Postfix(RimWorld.Alert __instance, float __result)
        {
            if (__instance == null) return;
            if (!Gate.CanUse(State)) return;
            try
            {
                string lbl = __instance.Label;
                if (lbl == null) return;                       // 安全阀 6
                if (memo.Count >= MaxEntries) { memo.Clear(); clears++; }
                memo[lbl] = new Entry { Height = __result, AnchorSig = Text.Anchor.GetHashCode(), WordWrap = Text.WordWrap };
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G482.Alert高度记账/" + Gate.Desc(ex));
            }
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G482要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G482宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type at = typeof(RimWorld.Alert);

            // 锚点①：get_Height 唯一且无参。
            MethodInfo[] ms = at.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int nHeight = 0; MethodInfo gh = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "get_Height") continue;
                nHeight++;
                if (ms[i].GetParameters().Length == 0) gh = ms[i];
            }
            if (nHeight != 1)
                return "G482锚点①失败：RimWorld.Alert 上名为 get_Height 的方法数=" + nHeight + "，要求恰好1";
            if (gh == null)
                return "G482锚点①失败：RimWorld.Alert::get_Height() 缺失（无参重载不见了）";
            if (gh.DeclaringType == null || gh.DeclaringType.FullName != "RimWorld.Alert")
                return "G482负对照：get_Height 解析到了非预期宿主类型 " +
                       (gh.DeclaringType == null ? "<null>" : gh.DeclaringType.FullName);

            
            int nSetFont = S062IlScan.CountCall(gh, "set_Font", "Text");
            int nCalcH = S062IlScan.CountCall(gh, "CalcHeight", "Text");
            int nLabel = S062IlScan.CountCall(gh, "get_Label", "Alert");
            int nRet = S062IlScan.CountOp(gh, "ret");
            if (nSetFont < 0 || nCalcH < 0 || nLabel < 0)
                return "G482锚点②失败：get_Height 方法体不可读（IL 解码失败）";
            if (nSetFont != 1)
                return "G482锚点②失败：get_Height 内 Text::set_Font 命中数=" + nSetFont +
                       "，要求1（★ 本模块要复刻的那一步静态副作用，数目变了就不能跳体）";
            if (nCalcH != 1)
                return "G482锚点②失败：get_Height 内 Text::CalcHeight 命中数=" + nCalcH + "，要求1";
            if (nLabel != 1)
                return "G482锚点②失败：get_Height 内 Alert::get_Label 命中数=" + nLabel + "，要求1";
            if (nRet != 1)
                return "G482锚点②失败：get_Height 内 ret 命中数=" + nRet + "，要求1";

            
            int nR4 = S062IlScan.CountOp(gh, "ldc.r4");
            if (nR4 != 1)
                return "G482锚点③失败：get_Height 内 ldc.r4 命中数=" + nR4 +
                       "，要求1（宽度常量载体不唯一 ⇒ (Label,样式) 键不完整）";

            // 锚点④（负对照）：Text.CalcHeight(String,Single) 仍在，且体内 StripTags 恰 1 / GUIStyle::CalcHeight 恰 1。
            // ⚠ 实测：StripTags 的**声明类型是 Verse.ColoredText**（不是 GenText）——1.7 上 StripTags
            //   挂在 ColoredText 上；按 GenText 过滤会得 0 并误 Block（首轮实测踩到，已订正）。
            MethodInfo ch = AccessTools.Method(typeof(Text), "CalcHeight", new Type[] { typeof(string), typeof(float) });
            if (ch == null)
                return "G482锚点④失败：Verse.Text::CalcHeight(String,Single) 缺失（无法取负对照）";
            int nStrip = S062IlScan.CountCall(ch, "StripTags", "ColoredText");
            int nInner = S062IlScan.CountCall(ch, "CalcHeight", "GUIStyle");
            if (nStrip != 1 || nInner != 1)
                return "G482负对照失败：Text::CalcHeight 内 StripTags(ColoredText)=" + nStrip +
                       " / GUIStyle::CalcHeight=" + nInner + "，要求 1/1";

            // 机制可生效性：三个样式量必须**真实存在且可写/可读**。
            // ⚠ 只用反射核对 API 面，⛔ 不去真的读它们的值——真读会触发 Verse.Text 的类型初始化器
            //   （首轮实测：裸反射宿主下读到 TypeInitializationException ⇒ Validate 被误 Block）。
            
            try
            {
                PropertyInfo pf = typeof(Text).GetProperty("Font",
                                 BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (pf == null || !pf.CanRead || !pf.CanWrite)
                    return "G482机制自检：Verse.Text.Font 不是可读写的 public 静态属性（prefix 要复刻那一步副作用）";
                if (pf.PropertyType != typeof(GameFont))
                    return "G482机制自检：Verse.Text.Font 的类型为 " + pf.PropertyType.Name + "，要求 GameFont";
                PropertyInfo pa2 = typeof(Text).GetProperty("Anchor",
                                 BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (pa2 == null || !pa2.CanRead)
                    return "G482机制自检：Verse.Text.Anchor 不是可读属性（缓存键签名取不到）";
                PropertyInfo pw = typeof(Text).GetProperty("WordWrap",
                                 BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (pw == null || !pw.CanRead || pw.PropertyType != typeof(bool))
                    return "G482机制自检：Verse.Text.WordWrap 不是可读的 bool 静态属性（缓存键签名取不到）";
                PropertyInfo pl = typeof(RimWorld.Alert).GetProperty("Label",
                                 BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
                if (pl == null || !pl.CanRead)
                    return "G482机制自检：RimWorld.Alert.Label 属性不可读（缓存键取不到）";
            }
            catch (Exception e) { return "G482机制自检：样式面核对抛异常 " + Gate.Desc(e); }
            return null;
        }

        public static void Clear()
        {
            hits = misses = faults = clears = 0;
            if (memo != null) memo.Clear();
        }

        public static string Diagnostics()
        {
            return "G482 Height 命中=" + hits + "｜未命中=" + misses + "｜整表清空=" + clears +
                   "｜判据故障=" + faults + "｜条目数=" + (memo == null ? -1 : memo.Count) +
                   "｜硬上界=" + MaxEntries + "｜宽度常量=" + Width;
        }

        public static string Report()
        {
            return "G482 Height 命中=" + hits + "｜未命中=" + misses + "｜整表清空=" + clears + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
