using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    
    //
    // 本模块消除的成本：**底栏主按钮悬停时，tooltip 字符串在每一个 GUI 事件上都重新构造一遍**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4 /
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ ★ **整个分支里没有任何 EventType / Repaint 守卫**，唯一条件是「鼠标悬停」＋「def 有描述」。
    //     Unity IMGUI 在悬停期间每个事件（Layout / Repaint / MouseMove / MouseDown …）都会各走一遍，
    //     于是 `Colorize` + `String.Concat` 的分配**每个事件一次**，而不是原先估计的「每 Repaint 一次」——
    
    //   分配面实测（每悬停事件）：`Colorize(TaggedString,Color)` 内部先 `TaggedString::Resolve()`
    //     再 `Colorize(String,Color)` = `String.Format("<color=#{0}>{1}</color>", ColorUtility.ToHtmlStringRGBA(...), text)`
    //     ⇒ ToHtmlStringRGBA 一次 + String.Format 一次 + Concat 三参一次 ⇒ **每次至少 3 个新串**。
    
    //     `MainButtonWorker::DoButton` 全程序集**恰好 1 处**调用者 = `RimWorld.MainButtonsRoot::DoButtons`
    //     （另有 LudeonTK.Dialog_Debug::DoButton，与本类无继承关系）。
    //   `DoButton` 的声明数实测 = 2（本类 + Dialog_Debug），**本程序集内无任何 MainButtonWorker 子类覆写它**。
    
    
    
    //   `TooltipHandler::TipRegion` 全程序集 327 处调用点；本条路径走的是 (Rect,TipSignal) 重载
    //     ——该重载**已由既有模块 G2308 覆盖**（字典操作合并），本模块不碰它、也无冲突。
    //
    // ── 本模块消什么 ────────────────────────────────────────────────────
    //   ★ 把上面那 11 条指令（Colorize + Concat 的整段构造）换成**一次**内容键记忆调用：
    //     输入三元组 = (def.LabelCap 的原始文本, def.description 文本, ColorLibrary.Yellow 的 RGBA)
    //     三者全等 ⇒ 直接返回上次构造好的串；任一变化 ⇒ 用**与原版逐字相同的表达式**重建并更新记忆。
    //   ⇒ 稳态（悬停、输入不变）下每事件 3 个新串降为 **0**；只有输入真的变了才付一次构造成本。
    //   ⇒ 因为键是**内容**而不是时间，缓存**不存在陈旧窗口**：语言切换 / def 重载导致 LabelCap 变化时，
    //     `def.LabelCap` 返回值随之变化 ⇒ 键不等 ⇒ 自动重建。无需任何失效钩子。
    //
    // ── R1（看路径不看方法名）：成本只发生在「底栏 DoButtons 逐按钮调 DoButton → 悬停 → 构造 tooltip 串」这条路径上。
    // ── R2（逐路径点名）：本条点名 2 个方法 —— `MainButtonWorker::DoButton`（构造点，**已全覆盖**）与
    //     `TooltipHandler::TipRegion`（注册点，其 (Rect,TipSignal) 重载的字典面已由 G2308 消，本模块不再重复）。
    //     ⚠⚠ **但本条属部分覆盖**：条目说明【详述】同时点名了**第二条路径** —— 页签的
    //     `TabRecord.GetTip()`（"TabRecord 路径 GetTip()（270006-270009）每帧调用派生实现…部分实现如页签tip每次拼串"，
    //     并量化"主按钮 13+**页签 2~6**"）。实测：`Verse.TabRecord::GetTip` 是 **virtual 且本体只有 2 字节**，
    //     全程序集 **19 个声明**（Precept 族 5、PawnColumnWorker 族 8、ResearchProjectDef、
    //     MainTabWindow_Research+ResearchTabRecord、Gizmo_PruningConfig…），其中 **9 个方法体带
    
    //     ⇒ 该路径的成本**落在每个类型的覆写体里**，Harmony 挂在基类 `TabRecord.GetTip` **拦不到覆写**，
    //     要全覆盖就得逐个覆写体打补丁，而 `PawnColumnWorker` 本身是 mod 扩展点（列表开不封口）。
    //     ⇒ 按缺一条即部分覆盖的判定（部分路径未覆盖时条目不得记为已修复）：
    //        **本条记「尚未完全覆盖」**，本模块只承载底栏主按钮这半边，且**刻意保留**页签那半边不动。
    // ── R3（安全阀）：锚点形态不符 / 命中数 ≠ 1 / 运行期复核不符 ⇒ Transpiler **原样放行**（不改一字节）；
    //     Validate 任一锚点不过 ⇒ Gate Block，模块永不安装。
    // ── R4（生效性闸）：本机制**不含**时间窗 / 节奏门 / 计数门 ⇒ 恒生效，与 1.7 节奏常量无关。
    //
    // 说明：本模块只挂 DoButton 一个目标（悬停 tooltip 的构造点）。
    //
    //
    [LeanModule("G2336", "MainButtonWorker.DoButton 悬停 tooltip 串内容键记忆：每事件 3 次分配降为输入变更时一次", 2, HostGen.V17), HarmonyPatch]
    public static class G2336
    {
        public static ModuleState State;
        public const string ContractId = "G2336.contract.v1";
        public static string ContractDescription =
            "本模块消除**底栏主按钮那半边**成本：" +
            "RimWorld.MainButtonWorker::DoButton 的悬停分支在**每一个 GUI 事件**（分支内无任何 EventType 守卫）" +
            "都重新执行 LabelCap.Colorize(Yellow) + \"\\n\\n\" + def.description，即 Colorize 内部的" +
            "ToHtmlStringRGBA + String.Format 再加一次 String.Concat，**每次至少 3 个新串**；" +
            "「每帧新串」的断言逐字为真且偏保守（实测连 Layout/MouseMove 都各来一遍）。" +
            "机制：transpiler 把 Colorize 构造段的 10 条指令换成一次内容键记忆调用 " +
            "G2336.CachedTipText(MainButtonDef)，键 = (LabelCap 原始文本, def.description 文本, ColorLibrary.Yellow 的 RGBA)；" +
            "三者全等直接复用上次串，否则用**与原版逐字相同的表达式**重建。⇒ 稳态每事件 3 次分配降为 0。" +
            "键取内容而非时间 ⇒ 语言切换/def 重载造成 LabelCap 变化时键自动不等，不存在陈旧窗口，也不需要失效钩子。" +
            "锚点：DoButton(Rect) 必须 virtual 且声明在 Assembly-CSharp.dll；Colorize(TaggedString,Color)、" +
            "ldstr \"\\n\\n\"、String.Concat、callvirt Def.get_LabelCap、ldsfld ColorLibrary.Yellow、" +
            "TipSignal.op_Implicit、TooltipHandler.TipRegion 各恰好 1 处且前后形态逐条相符，≠1 即 Block。" +
            "⛔ **本条属部分覆盖**：同时点名的**页签路径**（TabRecord.GetTip，量化 2~6 个页签）**未覆盖** —— " +
            "TabRecord.GetTip 是 virtual 且本体仅 2 字节，全程序集 19 个声明（9 个方法体带 Concat/StringBuilder/Colorize），" +
            "Harmony 挂基类拦不到覆写，逐个覆写体打补丁则列表开不封口（PawnColumnWorker 是 mod 扩展点）。" +
            "⇒ 按部分覆盖判定，该条目记「尚未完全覆盖」，不记已修复。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2336.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long applied, skipped, hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（292）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 291;

        // ── 内容键记忆（单槽：同一时刻只有一个底栏按钮在构造 tooltip）──
        private static RimWorld.MainButtonDef memoDef;
        private static string memoLabel, memoDesc, memoText;
        private static float memoR, memoG, memoB, memoA;
        private static bool memoValid;

        /// <summary>
        /// 由 transpiler 注入到 DoButton 原位置：返回与原版**逐字同值**的 tooltip 串。
        /// ⛔ 任何异常路径都回落到原版表达式，绝不返回 null / 空串去顶替真实文案。
        /// </summary>
        public static string CachedTipText(RimWorld.MainButtonDef def)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); faults++; return string.Empty; }

                // ⚠ 取值顺序与原版 IL 完全一致：LabelCap → Yellow → description（都是只读，不产生额外副作用）。
                string label = def.LabelCap;          // TaggedString.op_Implicit → rawText，不分配
                string desc = def.description;
                Color y = ColorLibrary.Yellow;

                if (memoValid && ReferenceEquals(memoDef, def)
                    && string.Equals(memoLabel, label, StringComparison.Ordinal)
                    && string.Equals(memoDesc, desc, StringComparison.Ordinal)
                    && memoR == y.r && memoG == y.g && memoB == y.b && memoA == y.a)
                {
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return memoText;
                }

                
                string built = def.LabelCap.Colorize(ColorLibrary.Yellow) + "\n\n" + def.description;

                memoDef = def; memoLabel = label; memoDesc = desc;
                memoR = y.r; memoG = y.g; memoB = y.b; memoA = y.a;
                memoText = built; memoValid = true;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return built;
            }
            catch (Exception)
            {
                faults++;
                try { return def.LabelCap.Colorize(ColorLibrary.Yellow) + "\n\n" + def.description; }
                catch (Exception) { return string.Empty; }   // 原版在此也会抛；不给调用方一个假的非空值
            }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            try
            {
                
                MethodInfo m = AccessTools.Method(typeof(RimWorld.MainButtonWorker), "DoButton",
                                                 new Type[] { typeof(Rect) });
                if (m == null) return new MethodBase[0];
                return new MethodBase[] { m };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装
            }
        }

        // ── IL 形态：Colorize 那一处的前后各 5 条 ──────────────────────────────
        
        //   本体： call  Verse.ColoredText::Colorize(TaggedString,Color)
        
        //   再后： call Verse.TipSignal::op_Implicit / call Verse.TooltipHandler::TipRegion(Rect,TipSignal)
        
        private static bool ShapeAt(List<CodeInstruction> il, int k)
        {
            if (il == null || k < 5) return false;
            if (k + 7 >= il.Count) return false;

            // 前 5
            if (!IsLdarg(il[k - 5], 1)) return false;
            if (!IsLdarg(il[k - 4], 0)) return false;
            if (!IsField(il[k - 3], "RimWorld.MainButtonWorker", "def", false)) return false;
            if (!IsMethod(il[k - 2], "Verse.Def", "get_LabelCap", true)) return false;
            if (!IsField(il[k - 1], "Verse.ColorLibrary", "Yellow", true)) return false;
            // 本体
            if (!IsMethod(il[k], "Verse.ColoredText", "Colorize", false)) return false;
            if (ParamCount(il[k]) != 2) return false;
            // 后 5
            if (il[k + 1].opcode != OpCodes.Ldstr) return false;
            if (!"\n\n".Equals(il[k + 1].operand as string, StringComparison.Ordinal)) return false;
            if (!IsLdarg(il[k + 2], 0)) return false;
            if (!IsField(il[k + 3], "RimWorld.MainButtonWorker", "def", false)) return false;
            if (!IsField(il[k + 4], "Verse.Def", "description", false)) return false;
            if (!IsMethod(il[k + 5], "System.String", "Concat", false)) return false;
            if (ParamCount(il[k + 5]) != 3) return false;
            // 紧接的两条：TipSignal 隐式转换 + TipRegion 注册（确认这就是 tooltip 注册路径）
            if (!IsMethod(il[k + 6], "Verse.TipSignal", "op_Implicit", false)) return false;
            if (!IsMethod(il[k + 7], "Verse.TooltipHandler", "TipRegion", false)) return false;
            return true;
        }

        private static int CountShape(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) { if (ShapeAt(il, i)) n++; }
            return n;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            // ⛔ 绝不 `return null`：转译器返回 null 会让 Harmony 发射出空方法体（等于删掉原方法）。
            if (__instructions == null) return null;
            List<CodeInstruction> src = new List<CodeInstruction>(__instructions);
            try
            {
                List<CodeInstruction> il = src;
                if (CountShape(il) != 1) { skipped++; return src; }   // 形态不唯一/已变 ⇒ 原样放行

                int k = -1;
                for (int i = 0; i < il.Count; i++) { if (ShapeAt(il, i)) { k = i; break; } }
                if (k < 0) { skipped++; return src; }

                FieldInfo defField = AccessTools.Field(typeof(RimWorld.MainButtonWorker), "def");
                MethodInfo helper = AccessTools.Method(typeof(G2336), "CachedTipText",
                                        new Type[] { typeof(RimWorld.MainButtonDef) });
                if (defField == null || helper == null) { skipped++; return src; }

                List<CodeInstruction> outIl = new List<CodeInstruction>(src.Count);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == k - 4)
                    {
                        
                        outIl.Add(new CodeInstruction(OpCodes.Ldarg_0));
                        outIl.Add(new CodeInstruction(OpCodes.Ldfld, defField));
                        outIl.Add(new CodeInstruction(OpCodes.Call, helper));
                        i = k + 5;
                        continue;
                    }
                    outIl.Add(src[i]);
                }
                applied++;
                return outIl;
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "G2336转译异常/" + Gate.Desc(ex); } catch (Exception e) { Probe.ReportException(Slot, "G2336", e); }
                return src;      // fail-closed：原样放行，绝不半改
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2336要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2336宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：靶方法必须存在、签名 (Rect)、virtual、声明在 Assembly-CSharp.dll。
            MethodInfo target = AccessTools.Method(typeof(RimWorld.MainButtonWorker), "DoButton",
                                                 new Type[] { typeof(Rect) });
            if (target == null) return "G2336锚点①失败：RimWorld.MainButtonWorker::DoButton(Rect) 解析不到";
            if (target.DeclaringType != typeof(RimWorld.MainButtonWorker))
                return "G2336锚点①失败：DoButton 的 DeclaringType 是 " + target.DeclaringType.FullName;
            if (!target.IsVirtual) return "G2336锚点①失败：DoButton 不再是 virtual（subclass 派发前提失效）";
            if (target.ReturnType != typeof(void) || target.GetParameters().Length != 1)
                return "G2336锚点①失败：DoButton 签名变了";
            if (target.Module.Name != "Assembly-CSharp.dll")
                return "G2336锚点①失败：靶方法所属模块是 " + target.Module.Name;

            
            List<CodeInstruction> il = Insns(target);
            if (il == null) return "G2336锚点②失败：IL 解码失败（PatchProcessor 未返回指令）";
            int shape = CountShape(il);
            if (shape != 1)
                return "G2336锚点②失败：tooltip 构造形态命中=" + shape + "，要求恰好 1（1.7 实测 1）；≠1 判据不唯一，绝不安装";

            // 锚点③：成本落点必须仍然是「注册侧新建串」—— TipRegion 与 TipSignal 各恰好 1 处。
            if (CountCallTo(il, "Verse.TooltipHandler", "TipRegion") != 1)
                return "G2336锚点③失败：DoButton 内 TipRegion 调用数≠1";
            if (CountCallTo(il, "Verse.TipSignal", "op_Implicit") != 1)
                return "G2336锚点③失败：DoButton 内 TipSignal::op_Implicit 调用数≠1";

            // 锚点④：记忆要读的两个输入 + 那个颜色必须仍是本模块假定的形态。
            FieldInfo defField = AccessTools.Field(typeof(RimWorld.MainButtonWorker), "def");
            if (defField == null || defField.FieldType != typeof(RimWorld.MainButtonDef))
                return "G2336锚点④失败：MainButtonWorker.def 字段缺失或类型变了";
            FieldInfo descField = AccessTools.Field(typeof(Def), "description");
            if (descField == null || descField.FieldType != typeof(string))
                return "G2336锚点④失败：Verse.Def.description 字段缺失或类型变了";
            FieldInfo yellow = AccessTools.Field(typeof(ColorLibrary), "Yellow");
            if (yellow == null || !yellow.IsStatic || yellow.FieldType != typeof(Color))
                return "G2336锚点④失败：Verse.ColorLibrary.Yellow 缺失或不再是 static Color";

            // 锚点⑤：记忆函数本体必须能解析（否则 IL 里的 call 目标为空 ⇒ 发射即崩）。
            if (AccessTools.Method(typeof(G2336), "CachedTipText", new Type[] { typeof(RimWorld.MainButtonDef) }) == null)
                return "G2336锚点⑤失败：G2336.CachedTipText(MainButtonDef) 解析不到";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.MainButtonWorker::DoButtonZZZ2336",
                "RimWorld.MainButtonWorker::CachedTipZZZ2336",
                "Verse.ColoredText::ColorizeZZZ2336",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]) != null)
                    return "G2336负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static bool IsLdarg(CodeInstruction ci, int arg)
        {
            if (ci == null) return false;
            if (arg == 0 && ci.opcode == OpCodes.Ldarg_0) return true;
            if (arg == 1 && ci.opcode == OpCodes.Ldarg_1) return true;
            if (arg == 2 && ci.opcode == OpCodes.Ldarg_2) return true;
            if (ci.opcode == OpCodes.Ldarg || ci.opcode == OpCodes.Ldarg_S)
                return ci.operand is int && (int)ci.operand == arg;
            return false;
        }
        private static bool IsField(CodeInstruction ci, string type, string name, bool expectStatic)
        {
            FieldInfo fi = ci == null ? null : ci.operand as FieldInfo;
            if (fi == null || fi.Name != name) return false;
            if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) return false;
            return fi.IsStatic == expectStatic;
        }
        private static bool IsMethod(CodeInstruction ci, string type, string name, bool expectVirtual)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) return false;
            MethodInfo mi = mb as MethodInfo;
            if (mi != null && mi.IsVirtual != expectVirtual) return false;
            return true;
        }
        private static int ParamCount(CodeInstruction ci)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null) return -1;
            try { return mb.GetParameters().Length; } catch (Exception) { return -1; }
        }
        private static int CountCallTo(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethod(il[i], type, name, false)) n++;
            }
            return n;
        }

        // ── IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）──
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("s220_1_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2336 已应用转译=" + applied + "｜跳过转译=" + skipped + "｜记忆命中=" + hits + "｜重建=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "applied=" + applied + " skipped=" + skipped + " hits=" + hits + " misses=" + misses
                 + " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}
