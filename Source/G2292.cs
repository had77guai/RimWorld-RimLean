using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    // ══════════════════════════════════════════════════════════════════════════════
    
    
    //
    
    //  Verse.Widgets::Label(UnityEngine.Rect, System.String)
    
    
    
    //        call     Verse.Text::get_CurFontStyle() -> GUIStyle
    
    
    //  对照同类型的姊妹重载（同一份 IL 转储）：
    //  Verse.Widgets::Label(UnityEngine.Rect, UnityEngine.GUIContent)
    
    
    //        call     Verse.Text::get_CurFontStyle() -> GUIStyle
    //        call     UnityEngine.GUI::Label(Rect, GUIContent, GUIStyle) -> Void  ★ 容器重载
    
    //  ⇒ 两个重载**只差一个重载选择**。「绘制侧未对齐已备好的复用容器」这一判断在 1.7 上成立。
    //
    //  ── 本模块做什么 ──
    //  前缀命中时把 (rect, label) 翻译成「往 Verse.Text.tmpTextGUIContent 写一次 text，
    //  再调 GUI.Label(Rect, GUIContent, GUIStyle)」，并跳体。
    //  落点就是**姊妹重载已经在用的那个重载**，不是新造路径。
    //
    //  ── ⚠ 诚实声明（括注里有一处无法离线证实的前提）──
    
    //  本机 1.7 **不随附任何 UnityEngine*.dll**（Unity 面只有重写子集 UnityStubs.dll），
    //  ⇒ UnityEngine.GUI.Label(Rect,String,GUIStyle) 的**真实方法体不可读**，
    //  「每次调用一次堆分配」这半句**未验证**，既不据此放大收益也不据此判 A。
    
    //  （GUIContent 临时容器的一次取用/回写往返）。核心判断（该走容器重载却没走）成立。
    //
    //  ── 影响面 ──
    //  Verse.Widgets::Label(Rect,String) 全程序集静态调用点 = 345，分布在 208 个类型
    //  （Widgets 自身 30、SocialCardUtility 9、TransferableOneWayWidget 9、IdeoUIUtility 9 …）。
    //  ⇒ 这是全 UI 共用件，**正确性优先于收益**：任何一个守卫不满足都原样放行原版。
    // ══════════════════════════════════════════════════════════════════════════════
    [LeanModule("G2292", "Widgets.Label(Rect,string) 复用 Text.tmpTextGUIContent 走 GUIContent 重载", 2, HostGen.V17)]
    public static class G2292
    {
        public static ModuleState State;
        public const string ContractId = "G2292.D9.1.widgets-label-string-reuse-tmp-guicontent.v1";

        public const string ContractDescription =
            "本模块消除的成本：\n" +
            "  「Verse.Widgets::Label(Rect, string) 把 string 直接交给 UnityEngine.GUI.Label 的 string 重载，\n" +
            "    而 Text 已备好的 tmpTextGUIContent 只在 CalcHeight/CalcSize 侧被复用，绘制侧未对齐」。\n" +
            "\n" +
            "【覆盖条目】**仅此一条**。\n" +
            "  ⚠ 同维度的  / #00025 / #00026 另行单独判定，**不在本模块合同内**，\n" +
            "    不得据本模块声称那三条已修复。\n" +
            "\n" +
            "【机制】前缀命中 ⇒ 把参数翻译成「写 tmpTextGUIContent.text + 调\n" +
            "  UnityEngine.GUI.Label(Rect, GUIContent, GUIStyle)」并跳体（return false）。\n" +
            "  落点重载 = 姊妹重载 Verse.Widgets::Label(Rect, GUIContent)（token=0x0600331C）\n" +
            "  在 1.7 上本来就在用的那一个，不是新造的代码路径。\n" +
            "\n" +
            "【R3 安全阀】① State 未激活 / 非主线程 ⇒ return true 原样放行；\n" +
            "  ② label 为 null ⇒ return true（原版对 null 的语义不做猜测）；\n" +
            "  ③ tmpTextGUIContent 取不到或为 null ⇒ return true；\n" +
            "  ④ **catch 一律 return true** —— 若在 catch 里 return false 而不写 __result，\n" +
            "     调用方会拿不到绘制结果（该方法是 void，原体被跳过后此处就是「什么都不画」）。\n" +
            "\n" +
            "【R4 生效性闸】本机制**不含时间窗 / 节奏门 / 计数门**：判定是逐调用一次的\n" +
            "  「label 非 null 且容器可取」，每次调用都独立成立 ⇒ 不存在「窗口 < 节奏 ⇒ 一次不触发」。\n" +
            "\n" +
            "【重入论证（本模块唯一真正的风险点）】tmpTextGUIContent 是 Verse.Text 的私有静态，\n" +
            "  本机 1.7 上它的**全部**使用者只有两类（实测 Verse.Text 静态字段表 + 全库引用扫描）\n" +
            "    · Text.CalcHeight / Text.CalcSize —— 体内「写 tmpTextGUIContent.text → 立刻读它度量」，同步完成；\n" +
            "    · 本模块 —— 写完立刻交给 GUI.Label 渲染，同步完成。\n" +
            "  两类都在同一次调用内写-读闭合，**中间没有会回调进 Verse 代码的托管边界**\n" +
            "  Text.get_CurFontStyle 的 1.7 IL 只读 fontInt/anchorInt/wordWrapInt 三个静态\n" +
            "  并写 GUIStyle 的两个属性，**不碰 tmpTextGUIContent**；GUI.Label 是原生渲染，无托管回调。\n" +
            "  ⇒ Unity 主线程单趟执行下不存在交错窗口。\n" +
            "\n" +
            "【未验证项（不得当作已验证引用）】本机不随附 UnityEngine*.dll ⇒\n" +
            "  GUI.Label(Rect,String,GUIStyle) 的真实实现不可读；「每次调用一次堆分配」\n" +
            "  这一句**未验证**（Unity 侧普遍实现为 GUIContent.Temp 池化取用，未必是堆分配）。\n" +
            "  本模块不依赖该句成立，只依赖「string 重载 ≠ 容器重载」这半句（1.7 IL 已直接证实）。\n" +
            "\n" +
            "【行为差异面】设计上为零：落点重载与姊妹重载 1.7 所用重载**逐字相同**，\n" +
            "  求值顺序也与原 IL 一致（先 get_CurFontStyle，再取容器写 text，再 Label）。\n" +
            "  唯一可观察差别是「传入 GUI.Label 的 GUIContent 实例来源」\n" +
            "  原版由 Unity 内部临时取用，本模块改用 Verse.Text 已备好的那一个 —— 两者都只是\n" +
            "  同一次同步渲染的载体，渲染完成后即无人持有。\n";

        // ── 运行期状态 ──────────────────────────────────────────────────────────
        private static FieldInfo contentField;      
        private static GUIContent shared;           // 反射取到的容器引用
        private static bool probed;
        private static long hits, misses, faults;
        // ★ RimLean 探针：Slot=272（模块清单行号），计数见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 272;

        // ── 模块接口 1：Bind ──────────────────────────────────────────────────────
        public static void Bind(ModuleState state)
        {
            State = state;
            Probe();
        }

        // ── 模块接口 2：Targets（逐字精确挂载点；解析不到 ⇒ 返回空数组 ⇒ 不装）──────
        public static MethodBase[] Targets()
        {
            MethodInfo m = AccessTools.Method(typeof(Widgets), "Label",
                new Type[] { typeof(Rect), typeof(string) });
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 取 Verse.Text 的私有静态 tmpTextGUIContent ──────────────────────────
        private static void Probe()
        {
            if (probed) return;
            probed = true;
            try
            {
                contentField = typeof(Text).GetField("tmpTextGUIContent",
                    BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (contentField == null || contentField.FieldType != typeof(GUIContent)) { contentField = null; return; }
                shared = contentField.GetValue(null) as GUIContent;
            }
            catch (Exception e) { global::RimLean.Probe.ReportException(Slot, "G2292", e); contentField = null; shared = null; }
        }

        // ── 模块接口 3：Prefix ────────────────────────────────────────────────────
        //  形参名用 1.7 实测的宿主真名（rect / label）：⛔ 不用 __original（一参 Prefix 挂载会失败）。
        [HarmonyPrefix]
        private static bool Prefix(Rect rect, string label)
        {
            bool meter = RimLean.Probe.S2SlotsReady; // 本类自有 Probe() 方法与 RimLean.Probe 类同名，须限定名
            if (meter) ModuleProbe.Entered(Slot);
            // 守卫 ①：模块未启用 / 非主线程 ⇒ 原样放行
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            // 守卫 ②：null 文本不做猜测 ⇒ 原样放行
            if (label == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                GUIContent box = shared;
                if (box == null) { Probe(); box = shared; }
                // 守卫 ③：容器取不到 ⇒ 原样放行（fail-closed）
                if (box == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 顺序与原 IL 一致：先求 CurFontStyle，再写容器，最后绘制。
                GUIStyle style = Text.CurFontStyle;
                box.text = label;
                GUI.Label(rect, box, style);
                hits++; if (meter) ModuleProbe.Hit(Slot);
                return false;          // 命中 ⇒ 已完成原体的工作 ⇒ 跳体
            }
            catch (Exception e)
            {
                // ⛔ catch 必须 return true：原体被跳过后这里若不 return true 就是「什么都不画」
                faults++;
                Gate.Block(State, "G2292.Widgets.Label(Rect,string)/" + Gate.Desc(e));
                return true;
            }
        }

        // ── 模块接口 4：Validate（锚点断言；≠1 / 形态不符 ⇒ Block 自己）────────────
        
        public static string Validate()
        {
            try
            {
                // 锚点①：Targets() 必须恰好 1 个
                MethodBase[] ts = Targets();
                if (ts.Length != 1)
                    return "G2292锚点①失败：Targets() 返回 " + ts.Length + " 个，要求恰好 1（Widgets::Label(Rect,String) 未解析）";
                MethodInfo t = ts[0] as MethodInfo;
                if (t == null) return "G2292锚点①失败：解析到的不是 MethodInfo";

                // 锚点②：签名必须逐字是 (Rect, String) -> Void
                ParameterInfo[] ps = t.GetParameters();
                if (ps.Length != 2 || ps[0].ParameterType != typeof(Rect) ||
                    ps[1].ParameterType != typeof(string) || t.ReturnType != typeof(void))
                    return "G2292锚点②失败：目标签名不是 (Rect, String) -> Void";
                if (t.DeclaringType != typeof(Widgets))
                    return "G2292锚点②失败：目标不在 Verse.Widgets 上";

                
                MethodBody body = t.GetMethodBody();
                if (body == null) return "G2292锚点③失败：目标方法体不可读";
                byte[] raw = body.GetILAsByteArray();
                if (raw == null || raw.Length != VanillaCodeSize)
                    return "G2292锚点③失败：codeSize≠" + VanillaCodeSize + "，实测 " + (raw == null ? -1 : raw.Length);
                List<CodeInstruction> body2 = Decode(t);
                if (body2.Count != VanillaInstrs)
                    return "G2292锚点③失败：指令数≠" + VanillaInstrs + "，实测 " + body2.Count;
                if (body2[0].opcode != OpCodes.Ldarg_0)
                    return "G2292锚点③失败：首条不是 ldarg.0";
                if (body2[body2.Count - 1].opcode != OpCodes.Ret)
                    return "G2292锚点③失败：末条不是 ret";

                // 锚点④：★核心判据 —— 体内必须恰好 1 次调 GUI::Label(Rect,String,GUIStyle)（本模块替换的那个），
                //          且恰好 1 次调 Text::get_CurFontStyle。
                MethodInfo guiStr = typeof(GUI).GetMethod("Label",
                    new Type[] { typeof(Rect), typeof(string), typeof(GUIStyle) });
                MethodInfo curStyle = typeof(Text).GetProperty("CurFontStyle",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)?.GetGetMethod();
                if (guiStr == null) return "G2292锚点④失败：UnityEngine.GUI.Label(Rect,String,GUIStyle) 未解析";
                if (curStyle == null) return "G2292锚点④失败：Verse.Text.CurFontStyle 的 getter 未解析";
                int nStr = CountCall(body2, guiStr);
                int nSty = CountCall(body2, curStyle);
                if (nStr != 1)
                    return "G2292锚点④失败：体内 GUI::Label(Rect,String,GUIStyle) 命中 " + nStr + "，要求 1";
                if (nSty != 1)
                    return "G2292锚点④失败：体内 Text::get_CurFontStyle 命中 " + nSty + "，要求 1";

                // 锚点⑤（负对照）：体内**必须没有**容器重载调用。
                //   若这里变成 1，说明原版已经改成走复用容器了 ⇒ 本模块的前提消失 ⇒ 必须 Block。
                MethodInfo guiContent = typeof(GUI).GetMethod("Label",
                    new Type[] { typeof(Rect), typeof(GUIContent), typeof(GUIStyle) });
                if (guiContent == null) return "G2292锚点⑤失败：UnityEngine.GUI.Label(Rect,GUIContent,GUIStyle) 未解析";
                int nBox = CountCall(body2, guiContent);
                if (nBox != 0)
                    return "G2292锚点⑤失败：体内已存在 GUI::Label(Rect,GUIContent,GUIStyle) ×" + nBox +
                           "，原版已走复用容器 ⇒ 本模块前提消失";

                // 锚点⑥：姊妹重载 Label(Rect,GUIContent) 必须仍走容器重载 —— 本模块的落点重载。
                MethodInfo sib = AccessTools.Method(typeof(Widgets), "Label",
                    new Type[] { typeof(Rect), typeof(GUIContent) });
                if (sib == null) return "G2292锚点⑥失败：姊妹重载 Label(Rect,GUIContent) 未解析";
                List<CodeInstruction> sibBody = Decode(sib);
                int nSib = CountCall(sibBody, guiContent);
                if (nSib != 1)
                    return "G2292锚点⑥失败：姊妹重载内 GUI::Label(Rect,GUIContent,GUIStyle) 命中 " + nSib + "，要求 1";

                // 锚点⑦：tmpTextGUIContent 必须存在、静态、非 readonly、类型为 GUIContent；
                //   **负对照**：一个编造的字段名必须取不到（证明取字段这件事本身能失败，不是恒真）。
                FieldInfo f = typeof(Text).GetField("tmpTextGUIContent",
                    BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (f == null) return "G2292锚点⑦失败：Verse.Text.tmpTextGUIContent 不存在";
                if (!f.IsStatic || f.IsInitOnly || f.FieldType != typeof(GUIContent))
                    return "G2292锚点⑦失败：tmpTextGUIContent 非 (static && !initOnly && GUIContent)";
                FieldInfo bogus = typeof(Text).GetField("ZZZ_G2292_NoSuchField",
                    BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (bogus != null)
                    return "G2292锚点⑦失败：负对照失效 —— 编造字段名 ZZZ_G2292_NoSuchField 竟被取到";

                return null;   // 通过
            }
            catch (Exception e)
            {
                return "G2292 Validate 自身异常/" + Gate.Desc(e);
            }
        }

        public static void Clear() { hits = misses = faults = 0; }

        public static string Diagnostics()
        {
            return "G2292 命中=" + hits + " 放行=" + misses + " 异常=" + faults +
                   "；机制=WGUIContent 容器重载（落点=姊妹重载同一重载）";
        }

        public static string Report()
        {
            return "G2292 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── IL 小工具（仅 Validate 用；形状照抄 G1698 已验证实现）───────────────
        
        private const int VanillaCodeSize = 13;
        private const int VanillaInstrs = 5;

        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                t[(int)op.Value & 0xFFFF] = op;
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    return 4 + 4 * BitConverter.ToInt32(il, at);
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodBase m)
        {
            var list = new List<CodeInstruction>();
            MethodBody body = m.GetMethodBody();
            if (body == null) return list;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return list;
            Module mod = m.Module;
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) break;
                    OpCode two;
                    if (!OpTable.TryGetValue(0xFE00 + il[i + 1], out two)) break;
                    op = two; i += 2;
                }
                else
                {
                    OpCode one;
                    if (!OpTable.TryGetValue((int)il[i], out one)) break;
                    op = one; i += 1;
                }
                int ol = OperandLen(op.OperandType, il, i);
                if (ol < 0 || i + ol > il.Length) break;
                object operand = null;
                OperandType ot = op.OperandType;
                if (ot == OperandType.InlineMethod || ot == OperandType.InlineField ||
                    ot == OperandType.InlineType || ot == OperandType.InlineTok)
                {
                    try { operand = mod.ResolveMember(BitConverter.ToInt32(il, i)); } catch (Exception e) { global::RimLean.Probe.ReportException(Slot, "G2292", e); operand = null; }
                }
                i += ol;
                list.Add(new CodeInstruction(op, operand));
            }
            return list;
        }

        /// <summary>按「解析后的声明类型 + 方法名 + 形参类型全名」比较，
        /// ⛔ 不做裸 MetadataToken 相等（跨程序集定义侧 MethodDef 与引用侧 MemberRef 恒不等）。</summary>
        private static bool SameMember(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.DeclaringType == null || b.DeclaringType == null) return false;
            if (a.DeclaringType.FullName != b.DeclaringType.FullName) return false;
            if (a.Name != b.Name) return false;
            ParameterInfo[] pa = a.GetParameters(), pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType.FullName != pb[i].ParameterType.FullName) return false;
            return true;
        }

        private static int CountCall(List<CodeInstruction> body, MethodBase callee)
        {
            if (callee == null) return -1;
            int n = 0;
            foreach (CodeInstruction c in body)
            {
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                if (SameMember(c.operand as MethodBase, callee)) n++;
            }
            return n;
        }
    }
}
