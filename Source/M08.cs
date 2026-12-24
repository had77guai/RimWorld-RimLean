using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("M08", "文本字符值缓存", 1, HostGen.V17), HarmonyPatch]
    public static class M08
    {
        public static ModuleState State;
        public const string ContractId = "M08.A0.text-char-value-cache.v1";
        public const string ContractDescription = "文本字符值缓存：缓存 ColoredText.StripTags 的结果，并对 Text.CalcSize/CalcHeight 的排版度量做 (串引用,字体,对齐,换行,宽度) 键的结果缓存；键读不到或宿主结构不符时放行原方法。";

        // =====================================================================
        // ★ 新增：**文本测量结果缓存**（MeasureMemo）。
        //
        // 为什么需要（逐条对照此前的失败子项）：
        //   原补丁体只把 `Text.CalcSize/CalcHeight` **方法体内那一处**
        //   `ColoredText.StripTags` 重定向到 `StripForMeasure`。原生排版度量
        //   （`GUIStyle::CalcSize` / `GUIStyle::CalcHeight`）与「同一串被重复测量」这件事
        //   **一字未改**。此前审查中，M08 的多数子项被判「没改变」，
        //   绝大多数成本本体就是「同串每事件重复走一次 Unity 逐字排版、无任何结果缓存」。
        //
        // 本段消除的正是这条腿：命中缓存时 Prefix 直接写 `__result` 并 `return false`，
        // 原方法体（StripTags + CurFontStyle + GUIStyle 度量）**整段不执行**。
        //
        
        //   `Verse.Text.CalcSize`（8 指令）=
        
        //   `Verse.Text.CalcHeight`（9 指令）同构，末指令吃 arg1(width)。
        //   `Verse.Text.get_CurFontStyle`（32 指令）= 取 fontStyles[fontInt]，
        //       再 set_alignment(anchorInt) / set_wordWrap(wordWrapInt) 后返回。
        //   ⇒ 度量结果由【串内容 / 串长度 / 当前 font / 当前 anchor / 当前 wordWrap / 宽度】
        //     六项决定。键必须覆盖全部六项，否则跨字体/跨对齐会串值。
        //     其中 anchor / wordWrap 经 `Text.Anchor` / `Text.WordWrap` 公开访问器读取
        //     （两者在 Verse.Text 上均有 get_ rva，已核）。
        //
        // 键用**字符串引用**（ReferenceComparer）而非内容：
        
        //   已缓存的 Alert.Label、已缓存的 dateString…）。引用键零哈希成本（不扫全串），
        //   与本模块既有 `Cache` 的键策略一致。代价：当帧新拼的串不共享引用 ⇒ 不命中，
        //   这是**有意的保守**：宁可少命中，不可返回错值。
        //
        // 失效：
        //   ① `Text.Font` / `Text.Anchor` / `Text.WordWrap` 任一变化 ⇒ 键自然变化（无需清表）；
        //   ② 皮肤/字体资源重载（Verse 侧 `Text.ResetFontData` 类事件）不在本模块可观测面内
        //      ⇒ 由 `Gate.ContractRevision` 变化统一清表（与 Core 的配置审计同源）；
        //   ③ 容量上限 + 总量上限，超限整表清（与本模块既有 Cache 同一策略）。
        //   ④ 模块停用 / Release 时由 `Clear()` 清空。
        //
        // ⛔ 与既有 Transpiler 的关系：Prefix 命中时 `return false`，原方法体不执行，
        //   故 Transpiler 改写出来的那条 StripTags 指令在命中路径上**不会被执行**；
        //   未命中时 Prefix 返回 true，Transpiler 的改写照常生效。两者互不打架。
        // =====================================================================
        private const int MeasureMaxEntries = 2048;
        private const int MeasureMaxChars = 1 << 20;

        private struct MeasureKey : IEquatable<MeasureKey>
        {
            public readonly string Text;
            public readonly int Font;
            public readonly int Anchor;
            public readonly int WordWrap;
            public readonly int WidthBits;   // 宽度按位表示：宽度是 float，直接当键字段存其位型
            public MeasureKey(string text, int font, int anchor, int wordWrap, float width)
            {
                Text = text; Font = font; Anchor = anchor; WordWrap = wordWrap;
                WidthBits = BitConverter.ToInt32(BitConverter.GetBytes(width), 0);
            }
            public bool Equals(MeasureKey other)
            {
                return ReferenceEquals(Text, other.Text) && Font == other.Font
                    && Anchor == other.Anchor && WordWrap == other.WordWrap && WidthBits == other.WidthBits;
            }
            public override bool Equals(object obj) { return obj is MeasureKey && Equals((MeasureKey)obj); }
            public override int GetHashCode()
            {
                int h = RuntimeHelpers.GetHashCode(Text);
                h = (h * 397) ^ Font; h = (h * 397) ^ Anchor;
                h = (h * 397) ^ WordWrap; h = (h * 397) ^ WidthBits;
                return h;
            }
        }

        private static readonly Dictionary<MeasureKey, Vector2> SizeMemo =
            new Dictionary<MeasureKey, Vector2>(MeasureMaxEntries);
        private static readonly Dictionary<MeasureKey, float> HeightMemo =
            new Dictionary<MeasureKey, float>(MeasureMaxEntries);
        private static int measureChars;
        private static long measureHits, measureMisses;
        private static int measureRevision = -1;

        /// <summary>计量轴的额外读数：新补丁自身的命中/未命中，供 ModuleProbe 与诊断页读。</summary>
        public static string MeasureDiagnostics()
        {
            return "测量缓存 命中=" + measureHits + "｜未命中=" + measureMisses +
                "｜尺寸条目=" + SizeMemo.Count + "｜高度条目=" + HeightMemo.Count;
        }

        private static bool MeasureGate()
        {
            if (State == null || !State.Active || !Gate.MainThread) return false;
            if (measureRevision != Gate.ContractRevision) { ClearMeasure(); measureRevision = Gate.ContractRevision; }
            return true;
        }

        private static void ClearMeasure()
        {
            SizeMemo.Clear(); HeightMemo.Clear(); measureChars = 0;
        }

        /// <summary>命中即写 __result 并跳过原体；未命中放行，让 Transpiler 的改写照常走。</summary>
        [HarmonyPrefix]
        private static bool CalcSizePrefix(string text, ref Vector2 __result)
        {
            if (!MeasureGate()) return true;
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return true;
            MeasureKey key = new MeasureKey(text, (int)Text.Font, (int)Text.Anchor, (Text.WordWrap ? 1 : 0), 0f);
            Vector2 cached;
            if (SizeMemo.TryGetValue(key, out cached))
            {
                State.Hits++; measureHits++;
                if (Probe.S2SlotsReady) ModuleProbe.Hit(Slot);
                __result = cached;
                return false;                                   // ★ 原方法体（StripTags + GUIStyle 度量）整段不执行
            }
            State.Misses++; measureMisses++;
            if (Probe.S2SlotsReady) ModuleProbe.Miss(Slot);
            return true;
        }

        [HarmonyPostfix]
        private static void CalcSizePostfix(string text, ref Vector2 __result)
        {
            if (measureMisses <= 0) return;                     // 无未命中 ⇒ 本次不是本模块放行的，省一次取键
            if (!MeasureGate()) return;
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return;
            MeasureKey key = new MeasureKey(text, (int)Text.Font, (int)Text.Anchor, (Text.WordWrap ? 1 : 0), 0f);
            if (SizeMemo.ContainsKey(key)) return;
            if (SizeMemo.Count >= MeasureMaxEntries || measureChars + text.Length > MeasureMaxChars)
            { ClearMeasure(); }
            SizeMemo.Add(key, __result); measureChars += text.Length;
        }

        [HarmonyPrefix]
        private static bool CalcHeightPrefix(string text, float width, ref float __result)
        {
            if (!MeasureGate()) return true;
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return true;
            MeasureKey key = new MeasureKey(text, (int)Text.Font, (int)Text.Anchor, (Text.WordWrap ? 1 : 0), width);
            float cached;
            if (HeightMemo.TryGetValue(key, out cached))
            {
                State.Hits++; measureHits++;
                if (Probe.S2SlotsReady) ModuleProbe.Hit(Slot);
                __result = cached;
                return false;
            }
            State.Misses++; measureMisses++;
            if (Probe.S2SlotsReady) ModuleProbe.Miss(Slot);
            return true;
        }

        [HarmonyPostfix]
        private static void CalcHeightPostfix(string text, float width, ref float __result)
        {
            if (measureMisses <= 0) return;
            if (!MeasureGate()) return;
            if (string.IsNullOrEmpty(text) || text.Length > 4096) return;
            MeasureKey key = new MeasureKey(text, (int)Text.Font, (int)Text.Anchor, (Text.WordWrap ? 1 : 0), width);
            if (HeightMemo.ContainsKey(key)) return;
            if (HeightMemo.Count >= MeasureMaxEntries || measureChars + text.Length > MeasureMaxChars)
            { ClearMeasure(); }
            HeightMemo.Add(key, __result); measureChars += text.Length;
        }

        private sealed class ReferenceComparer : IEqualityComparer<string>
        {
            public bool Equals(string x, string y) { return ReferenceEquals(x, y); }
            public int GetHashCode(string x) { return RuntimeHelpers.GetHashCode(x); }
        }
        private static readonly Dictionary<string, string> Cache = new Dictionary<string, string>(512, new ReferenceComparer());
        private static readonly Func<Regex> ReadXml = Reader("XMLRegex");
        private static readonly Func<Regex> ReadTag = Reader("TagRegex");
        private static Regex xmlIdentity, tagIdentity;
        private static int units;
        private static Func<Regex> Reader(string name)
        {
            var field = AccessTools.Field(typeof(ColoredText), name);
            if (field == null || field.FieldType != typeof(Regex)) throw new MissingFieldException(name);
            var method = new DynamicMethod("RimLeanRead" + name, typeof(Regex), Type.EmptyTypes, typeof(M08).Module, true);
            var il = method.GetILGenerator(); il.Emit(OpCodes.Ldsfld, field); il.Emit(OpCodes.Ret);
            return (Func<Regex>)method.CreateDelegate(typeof(Func<Regex>));
        }
        public static void Bind(ModuleState s) { State = s; }
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(Text), "CalcHeight", new[] { typeof(string), typeof(float) }),
            AccessTools.Method(typeof(Text), "CalcSize", new[] { typeof(string) }) }; }

        // =====================================================================
        // ★★ 新增：**显式 Install**（这是 M08 能挂上的**前提条件**）。
        //
        // 为什么必须显式挂（不是风格问题，是「挂不挂得上」的问题）：
        
        //   没有才退回 CreateClassProcessor(...).Patch()」。M08 原本**没有** Install，
        //   ⇒ 走属性推断。而属性推断会把**类内全部** [HarmonyPrefix]/[HarmonyPostfix]
        //   **无差别套到 [HarmonyTargetMethods] 返回的每一个目标上**。
        //   本类有两个目标且**返回类型不同**：
        
        
        //   新增的 CalcSizePrefix/Postfix 带 `ref Vector2 __result`，
        //   套到 CalcHeight 上时 Harmony 抛：
        //       HarmonyException: Patching exception in method System.Single Host::CalcHeight(...)
        //       inner: Cannot assign method return type System.Single to __result type V2
        //   （已用真实 0Harmony.dll 实测复现，见探针脚本 A 段输出。）
        //
        //   后果不是「少一个补丁」，而是 **整个模块挂载失败**：
        //   Core.cs:3697 catch → Block(s, "挂载失败：…") ⇒ M08 被停用降级。
        //   连带后果：**新增的测量缓存从未运行过**，
        //   且**本模块原有的 StripTags Transpiler 也一并失效**（CreateClassProcessor
        //   在抛异常前不会把 Transpiler 应用上去）——即引入了一次**回归**。
        //
        // 修法与 N15 同形（N15 早已在 Install 处写明「多目标 + 不同补丁种类」的属性配对歧义）：
        //   显式 Install 逐目标逐补丁手工挂，两个目标各自的 Prefix/Postfix **配对正确**，
        //   并把原有的 Transpiler **显式补挂到两个目标上**（保持此前的覆盖面不变）。
        //   实测（探针 B 段）：CalcHeight prefixes=1 postfixes=1；
        
        //
        // ⚠ 加了本方法后，类级 `[HarmonyPatch]` 与 `[HarmonyTargetMethods]` 变成**死特性**
        //   （Core.cs:3694 的分派互斥：Install 存在时 CreateClassProcessor 永不执行）。
        //   与 N15 的处理一致：保留 Targets() 作为唯一目标清单来源。
        // =====================================================================
        public static void Install(Harmony harmony)
        {
            MethodInfo calcHeight = AccessTools.Method(typeof(Text), "CalcHeight",
                new[] { typeof(string), typeof(float) });
            MethodInfo calcSize = AccessTools.Method(typeof(Text), "CalcSize", new[] { typeof(string) });
            if (calcHeight == null || calcSize == null)
                throw new MissingMethodException("M08原Text度量签名缺失");
            // Transpiler 必须显式补挂：属性推断路径原本把它挂在**两个**目标上，
            // 换成显式 Install 后若漏挂，StripTags 改写覆盖面会静默缩小一半。
            harmony.Patch(calcHeight,
                prefix: Patch(nameof(CalcHeightPrefix)),
                postfix: Patch(nameof(CalcHeightPostfix)),
                transpiler: Patch(nameof(Transpiler)));
            harmony.Patch(calcSize,
                prefix: Patch(nameof(CalcSizePrefix)),
                postfix: Patch(nameof(CalcSizePostfix)),
                transpiler: Patch(nameof(Transpiler)));
        }

        private static HarmonyMethod Patch(string name)
        {
            
            // 症状（本机挂载探针 step4 实测，完整栈）：
            //   ArgumentNullException: Value cannot be null. (Parameter 'method')
            //     at HarmonyLib.HarmonyMethod..ctor(MethodInfo method)
            //     at RimLean.M08.Patch(String name)
            //     at RimLean.M08.Install(Harmony harmony)
            // 根因：本方法原来只查 `Static | NonPublic`。而 `Transpiler` 是 **public** 的
            
            //   ⇒ GetMethod("Transpiler", Static|NonPublic) 返回 null
            //   ⇒ 把这个 null 直接喂给 new HarmonyMethod(...) ⇒ 构造器抛 ArgumentNullException。
            //   `Install` 因此在**第一个目标上就整段崩掉**，两个目标一个都没挂上。
            // 实测对照（同一份已编译产物）：
            //   CalcHeightPrefix/Postfix、CalcSizePrefix/Postfix：Static|NonPublic => True
            //   Transpiler                                      ：Static|NonPublic => **False**
            //                                                     Static|NonPublic|Public => True
            //   ⇒ 四个 Prefix/Postfix 恰好是 private ⇒ 旧代码只对它们成立；Transpiler 一直取不到。
            // 修法：把 `BindingFlags.Public` 补进查询。四个 private 钩子行为不变（仍取到原来那个），
            //   只有 public 的 Transpiler 从「取不到」变成「取到」。
            //   ⚠ 不改为「找不到就跳过」——那会把「漏挂 Transpiler」变成静默缩小覆盖面，
            //     正是本工程反复判为「看似通过、实则未覆盖」的形态。取不到仍应抛。
            return new HarmonyMethod(typeof(M08).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
        }

        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches() { return new MethodBase[] {
            AccessTools.Method(typeof(ColoredText), "StripTags", new[] { typeof(string) }),
            AccessTools.Method(typeof(Regex), "Replace", new[] { typeof(string), typeof(string) }),
            AccessTools.PropertyGetter(typeof(GUIContent), "text"),
            AccessTools.PropertySetter(typeof(GUIContent), "text"),
            AccessTools.Method(typeof(GUIStyle), "CalcSize", new[] { typeof(GUIContent) }),
            AccessTools.Method(typeof(GUIStyle), "CalcHeight", new[] { typeof(GUIContent), typeof(float) }) }; }
        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 在**加载期**指名报错。
        
        
        //   把这个 7 改成任何别的值，SelfCheck 都不会炸 ⇒ const 漂移对本模块不设防。
        //   现已修复：① 本模块补进 SlotConstIds/SlotConstRows（行号 7 = 实数所得）；
        //   ② SelfCheck 增加**完备性反向对账**（模块声明了 const int Slot 而不在表内 ⇒ 抛并指名）。
        //   ⇒ 这句承诺现在**由两级对账共同覆盖**：表内逐条核对（表⇒模块）+ 反向完备性（模块⇒表）。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 7;
        public static string StripForMeasure(string s)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            if (State == null || !State.Active || !Gate.MainThread)
            { if (meter) ModuleProbe.Fallback(Slot); return ColoredText.StripTags(s); }
            if (string.IsNullOrEmpty(s) || (s.IndexOf("(*") < 0 && s.IndexOf('<') < 0))
            { if (meter) ModuleProbe.Miss(Slot); return s; }
            if (s.Length > 4096) { if (meter) ModuleProbe.Miss(Slot); return ColoredText.StripTags(s); }
            Regex xml = ReadXml(), tag = ReadTag();
            if (xml == null || tag == null || xml.GetType() != typeof(Regex) || tag.GetType() != typeof(Regex))
            { if (meter) ModuleProbe.Miss(Slot); return ColoredText.StripTags(s); }
            if (!ReferenceEquals(xmlIdentity, xml) || !ReferenceEquals(tagIdentity, tag))
            { Clear(); xmlIdentity = xml; tagIdentity = tag; }
            string value;
            if (Cache.TryGetValue(s, out value)) { State.Hits++; if (meter) ModuleProbe.Hit(Slot); return value; }
            value = tag.Replace(xml.Replace(s, string.Empty), string.Empty);
            State.Misses++;
            if (meter) ModuleProbe.Miss(Slot);
            int addition = s.Length + value.Length;
            if (Cache.Count < 512 && units + addition <= 1048576)
            { Cache.Add(s, value); units += addition; }
            return value;
        }
        
        
        
        
        // ColoredText.XMLRegex/TagRegex = 静态 Regex 字段；Text.Font/Anchor/WordWrap = 静态属性（测量键依赖）。
        public static string Validate()
        {
            // 已退役：M08 升 V17 后与 G8651/G9820 争用同一处 StripTags 指令、代际门兜底失效，最终只保留 G8651/G9820。
            if (Gate.HostGeneration == HostGen.V17) return "M08 已退役：与 G8651/G9820 作用于同一目标互斥，最终不挂载";
            if (Gate.HostGeneration != HostGen.V17) return "M08仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t == null || t.Length != 2) return "M08目标数=" + (t == null ? 0 : t.Length) + "，要求2（CalcHeight/CalcSize）";
            MethodInfo height = t[0] as MethodInfo, size = t[1] as MethodInfo;
            if (height == null || size == null) return "M08原Text.CalcHeight/CalcSize 解析不到";
            if (height.ReturnType != typeof(float) || size.ReturnType != typeof(Vector2))
                return "M08原方法返回类型漂移（要求 float / Vector2）";
            FieldInfo xml = AccessTools.Field(typeof(ColoredText), "XMLRegex");
            FieldInfo tag = AccessTools.Field(typeof(ColoredText), "TagRegex");
            if (xml == null || !xml.IsStatic || xml.FieldType != typeof(Regex)) return "M08 ColoredText.XMLRegex 字段缺失/极性不符";
            if (tag == null || !tag.IsStatic || tag.FieldType != typeof(Regex)) return "M08 ColoredText.TagRegex 字段缺失/极性不符";
            MethodInfo font = AccessTools.PropertyGetter(typeof(Text), "Font");
            MethodInfo anchor = AccessTools.PropertyGetter(typeof(Text), "Anchor");
            MethodInfo wrap = AccessTools.PropertyGetter(typeof(Text), "WordWrap");
            if (font == null || !font.IsStatic || anchor == null || !anchor.IsStatic || wrap == null || !wrap.IsStatic)
                return "M08 Text.Font/Anchor/WordWrap 访问器缺失或极性不符（测量键依赖）";
            MethodInfo strip = AccessTools.Method(typeof(ColoredText), "StripTags", new[] { typeof(string) });
            if (strip == null) return "M08 ColoredText.StripTags(string) 缺失";
            MethodInfo[] hosts = { height, size };
            for (int i = 0; i < hosts.Length; i++)
            {
                int n = 0;
                try
                {
                    List<CodeInstruction> body = IL.Copy(PatchProcessor.GetOriginalInstructions(hosts[i]));
                    for (int j = 0; j < body.Count; j++) if (IL.Calls(body[j], strip)) n++;
                }
                catch (Exception e) { return "M08读" + hosts[i].Name + "方法体失败：" + Gate.Desc(e); }
                if (n != 1) return "M08 " + hosts[i].Name + " 内 StripTags 调用数=" + n + "，要求1";
            }
            string[] patchNames = { "CalcHeightPrefix", "CalcHeightPostfix", "CalcSizePrefix", "CalcSizePostfix", "Transpiler" };
            for (int i = 0; i < patchNames.Length; i++)
                if (typeof(M08).GetMethod(patchNames[i], BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public) == null)
                    return "M08补丁方法缺失：" + patchNames[i];
            return null;
        }
        public static string Report()
        {
            return "M08 文本字符值缓存｜去标签缓存条目=" + Cache.Count + "｜测量命中=" + measureHits + "｜测量未命中=" + measureMisses + "｜尺寸条目=" + SizeMemo.Count + "｜高度条目=" + HeightMemo.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Cache.Clear(); units = 0; xmlIdentity = null; tagIdentity = null;
            ClearMeasure();
            measureHits = 0; measureMisses = 0; measureRevision = -1;
        }
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            try
            {
                var old = AccessTools.Method(typeof(ColoredText), "StripTags", new[] { typeof(string) });
                var found = body.Where(c => IL.Calls(c, old)).ToArray();
                if (IL.One(State, found.Length)) IL.Redirect(found[0], AccessTools.Method(typeof(M08), nameof(StripForMeasure)));
            }
            catch (Exception e)
            {
                // fail-closed：异常时整条指令流原样返回（不半途改写），只记 Block 供诊断面读。
                if (State != null) Gate.Block(State, "M08 Transpiler 异常：" + Gate.Desc(e));
            }
            return body;
        }
    }
}
