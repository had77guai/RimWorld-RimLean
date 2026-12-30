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
    // 本模块消除的成本：Verse.TooltipHandler.TipRegion(Rect, TipSignal) 每 Repaint 帧、
    // 对每个活跃 tip 调用点重复做「ContainsKey → 取索引器取值 → 再取索引器取值…」的字典操作，
    // 而 activeTips 是 Dictionary<int, ActiveTip>。条目点名 320~410 处 TipRegion 调用点。
    //
    // ── 1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a3673168a761c9f23
    
    //    （★分支落点已解析版；正对照 types=16221、负对照 count=0）──
    
    
    
    //         真实每帧成本全在它转发的那个重载里。
    //   Verse.TooltipHandler.TipRegion(Rect, TipSignal)   nIns=71   ← ★ 本模块咽喉点
    
    
    
    
    //       11..18 textGetter 非空 / text 非空 / get_KeyboardShowing 三条守卫
    //       22..27 drawTooltipEdges ⇒ DrawBox(Rect, 1, null)
    
    
    
    
    
    
    
    
    
    
    
    
    //       ⇒ ★★ 控制流已解析（不是猜的）：**命中分支（tip 已存在）走 ①~④ 中的 ②③④ 三次索引器**
    
    //         条目所称「三次索引器访问」与**命中分支**（即每帧反复执行的那条）**逐条对上**。
    //
    // ── 本模块做什么（只动字典操作次数，一个字段值都不改）────────────────────
    //   前缀把「ContainsKey + 3 次 get_Item」换成「1 次 TryGetValue」，命中后自己写
    //   lastTriggerFrame / signal.text / signal.textGetter 三项，再 return false 跳体。
    //   ⇒ 每帧每调用点：4 次哈希探测（ContainsKey + 3×get_Item）降到 **1 次**。
    
    //     只跑一次、且要走 Add 的异常语义，我们不碰它。**这是 fail-safe 的边界。**
    //
    // ── 行为等价性（逐条可核）───────────────────────────────────────────
    //   ① Event 类型守卫：前缀**只在自己重算完四条守卫之后**才可能跳体；任一守卫没过就
    
    //   ② IsOver：前缀调用**同一个** Verse.TooltipHandler.IsOver(Rect)（它就是 Mouse::IsOver 的宿主实现）
    //     —— ⚠ 见下方「IsOver 的宿主归属」实测结论。
    //   ③ drawTooltipEdges ⇒ DrawBox(Rect,1,null)：前缀**原样调用** TooltipHandler.DrawBox，
    
    //   ④ 三项写入：写入目标对象就是 TryGetValue 拿到的**同一个 ActiveTip 引用**，
    //     写入字段（lastTriggerFrame=int frame / signal.text=text / signal.textGetter=textGetter）
    
    //   ⑤ 字典内容：命中分支**不增不删**任何键值（我们没碰 Add）⇒ CleanActiveTooltips/DrawActiveTips
    //     观察到的字典状态与原版一致。
    //   ⛔ 我们**没有**消除的东西（条目还点了名的）：TipSignal 构造器里的全文 GetHashCode
    
    //
    // R1（看路径不看方法名）：成本只发生在「四条守卫全过 + 该 tip 已注册」这条路径；
    //     其余路径前缀一律 return true 放行。
    // R2（逐路径点名）：见下方「点名 3 条的逐条落点」。
    // R3（安全阀）：Targets() 解析不到 ⇒ 返回空数组 ⇒ 不装；Validate 任一锚点不符 ⇒ Block。
    // R4（生效性核对）：本机制**不含**时间窗 / 节奏门 / 计数门 ⇒ 恒生效（每帧每调用点都消）。
    // ⚠ 前缀极性：命中 = 自己做完全部工作 + **return false**（跳体）；
    //   守卫未过 / 未命中 / 任何异常 ⇒ **return true**（fail-safe 回原版，绝不吐 default）。
    [LeanModule("G2308", "TooltipHandler.TipRegion 每帧字典操作合并（ContainsKey+3×get_Item → 1×TryGetValue）", 2, HostGen.V17), HarmonyPatch]
    public static class G2308
    {
        public static ModuleState State;
        public const string ContractId = "G2308.contract.v1";
        public static string ContractDescription =
            "⚠ 部分承载，条目记尚未完全覆盖。 " +
            "本模块消除每帧 TipRegion 重复字典操作成本的一部分：" +
            "命中分支（tip 已存在，即每帧反复执行的那条）的 ContainsKey + 三次 Dictionary 索引器访问" +
            "（4 次哈希探测）压成 1 次 TryGetValue，三项覆写（lastTriggerFrame/signal.text/signal.textGetter）逐位等价。★本模块已消除这一部分。 " +
            "⚠ **缺以下点名路径 ⇒ 不是全覆盖**： " +
            "① TipRegion 每次调用处构造 TipSignal 对**全文取 GetHashCode** 作 uniqueId（点名，属另一面，由 G2309 承载）；" +
            "② TipRegionByKey 路径的 TaggedString::Translate 与隐式转换；" +
            "③ 首次出现（字典无此键）路径的 newobj TipSignal + Dictionary::Add（本模块一律放行，保留 Add 的异常语义）；" +
            "④ Mouse::IsOver 判定本体（每调用点仍要判悬停，那是判定本体，省掉则 tooltip 永不触发）。 ";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2308.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long served, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(286)，打点见 Prefix（Probe.S2SlotsReady 门控；守卫分流照原 IL 极性：Gate/refs 未就绪=Fallback，其余守卫不满足与首次出现=Miss，跳体=Hit）。
        private const int Slot = 283;
        private static string targetsFault;
        public static MethodBase Target;

        
        // Dictionary`2 activeTips）。⇒ 必须走 AccessTools.Field 拿，不许硬编 public API。
        private static FieldInfo activeTipsField;
        private static MethodInfo isOverMethod;
        private static MethodInfo drawBoxMethod;
        private static FieldInfo frameField;
        private static FieldInfo uniqueIdField, textField, textGetterField;
        private static FieldInfo lastTriggerFrameField, signalField;

        private static bool refsReady;
        private static string refsFault;

        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                MethodInfo hit = AccessTools.Method(typeof(TooltipHandler), "TipRegion",
                    new[] { typeof(Rect), typeof(TipSignal) });
                if (hit == null)
                { targetsFault = "Verse.TooltipHandler 上没有 TipRegion(Rect,TipSignal)"; return new MethodBase[0]; }
                Target = hit;
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 前缀 ────────────────────────────────────────────────────────
        //   ⚠ 极性：只有「自己把原体该做的事全做完了」才 return false。
        [HarmonyPrefix]
        // ⚠ 2026-10-20 修（真程序集挂载失败实测）：Harmony 的补丁形参按**名字**绑宿主形参。
        //   宿主 Verse.TooltipHandler.TipRegion(Rect rect, TipSignal tip) 第二个形参名是 `tip`，
        //   本前缀原写作 `signal` ⇒ Harmony 抛「Parameter "signal" not found」⇒ 整模块挂不上。
        //   ⇒ 形参改名按宿主（`tip`）；同名的局部变量 ActiveTip tip 改为 activeTip 以免遮蔽。
        private static bool Prefix(Rect rect, TipSignal tip)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active || !Gate.MainThread) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (!refsReady && !ResolveRefs()) { if (meter) ModuleProbe.Fallback(Slot); return true; }

                
                if (UnityEngine.Event.current.type != UnityEngine.EventType.Repaint) { if (meter) ModuleProbe.Miss(Slot); return true; }

                
                bool over = (bool)isOverMethod.Invoke(null, new object[] { rect });
                bool edges = (bool)drawTooltipEdgesField.GetValue(null);
                if (!over && !edges) { if (meter) ModuleProbe.Miss(Slot); return true; }

                
                string text = tip.text;
                Func<string> getter = tip.textGetter;
                if (getter == null && string.IsNullOrEmpty(text)) { if (meter) ModuleProbe.Miss(Slot); return true; }

                
                
                
                bool? kb = SteamDeckKeyboardShowing();
                if (kb == null) { if (meter) ModuleProbe.Miss(Slot); return true; }      // 读不到 ⇒ 放行（绝不猜）
                if (kb.Value) { if (meter) ModuleProbe.Miss(Slot); return true; }

                
                if (edges) drawBoxMethod.Invoke(null, new object[] { rect, 1, null });

                
                int id = (int)uniqueIdField.GetValue(tip);
                var dict = (Dictionary<int, ActiveTip>)activeTipsField.GetValue(null);
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                ActiveTip activeTip;
                if (!dict.TryGetValue(id, out activeTip) || activeTip == null) { if (meter) ModuleProbe.Miss(Slot); return true; }   

                
                
                lastTriggerFrameField.SetValue(activeTip, (int)frameField.GetValue(null));
                object boxedSignal = signalField.GetValue(activeTip);
                textField.SetValue(boxedSignal, text);
                textGetterField.SetValue(boxedSignal, getter);
                signalField.SetValue(activeTip, boxedSignal);

                served++; if (meter) ModuleProbe.Hit(Slot);
                return false;   // ★ 自己做完了 ⇒ 跳体
            }
            catch (Exception)
            {
                // ⛔ 任何异常都回原版：绝不让「读不到私有字段」变成一个不注册 tooltip 的游戏。
                faults++;
                return true;
            }
        }

        private static FieldInfo drawTooltipEdgesField;
        private static FieldInfo steamKeyboardShowingField;

        /// <summary>
        
        /// ⚠ 返回 null = **读不到**（成员缺失/抛异常）⇒ 调用方必须放行原版，绝不猜。
        /// </summary>
        private static bool? SteamDeckKeyboardShowing()
        {
            try
            {
                if (steamKeyboardShowingField == null) return null;
                object v = steamKeyboardShowingField.GetValue(null);
                if (!(v is bool)) return null;
                return (bool)v;
            }
            catch (Exception) { return null; }
        }

        private static bool ResolveRefs()
        {
            refsReady = false; refsFault = null;
            try
            {
                Type th = typeof(TooltipHandler);
                activeTipsField = AccessTools.Field(th, "activeTips");
                frameField = AccessTools.Field(th, "frame");
                
                //     不是 TooltipHandler（IL 实测 DeclaringType 确认）。
                //     第一版误写 typeof(TooltipHandler) ⇒ Validate 锚点② FAIL、模块不会被安装，
                //     是第⑤道验证真抓出来的（不是猜的）。
                FieldInfo dvs = AccessTools.Field(typeof(DebugViewSettings), "drawTooltipEdges");
                drawTooltipEdgesField = dvs;
                
                isOverMethod = AccessTools.Method(typeof(Mouse), "IsOver", new[] { typeof(Rect) });
                
                drawBoxMethod = AccessTools.Method(typeof(Widgets), "DrawBox",
                    new[] { typeof(Rect), typeof(int), typeof(UnityEngine.Texture2D) });

                Type ts = typeof(TipSignal);
                uniqueIdField = AccessTools.Field(ts, "uniqueId");
                textField = AccessTools.Field(ts, "text");
                textGetterField = AccessTools.Field(ts, "textGetter");

                Type at = typeof(ActiveTip);
                lastTriggerFrameField = AccessTools.Field(at, "lastTriggerFrame");
                signalField = AccessTools.Field(at, "signal");

                
                Type deck = Type.GetType("Verse.Steam.SteamDeck, Assembly-CSharp")
                            ?? FindType("Verse.Steam.SteamDeck");
                if (deck != null) steamKeyboardShowingField = AccessTools.Field(deck, "keyboardShowing");

                if (activeTipsField == null || frameField == null || drawTooltipEdgesField == null
                    || isOverMethod == null || drawBoxMethod == null
                    || uniqueIdField == null || textField == null || textGetterField == null
                    || lastTriggerFrameField == null || signalField == null
                    || steamKeyboardShowingField == null)
                {
                    refsFault = "G2308 私有成员解析不全（activeTips/frame/drawTooltipEdges/IsOver/DrawBox / "
                              + "TipSignal/ActiveTip 字段 / SteamDeck.keyboardShowing 有缺失）";
                    return false;
                }
                refsReady = true;
                return true;
            }
            catch (Exception ex)
            {
                refsFault = "G2308 私有成员解析异常: " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>按全名在已加载程序集里找类型；找不到返回 null（不抛）。</summary>
        private static Type FindType(string fullName)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
            }
            catch (Exception) { }
            return null;
        }

        public static string Validate()
        {
            return "G2308安全停用：实机9.8万次进TipRegion仅6次命中约0.006%且反射热路径净负，停用不挂载";
#pragma warning disable CS0162
            if (Gate.ContractPolicyVersion < 4) return "G2308要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2308宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tTip = typeof(TooltipHandler);
            if (tTip == null) return "G2308 Verse.TooltipHandler 类型解析不到";

            MethodInfo tip = AccessTools.Method(tTip, "TipRegion", new[] { typeof(Rect), typeof(TipSignal) });
            if (tip == null) return "G2308锚点①失败：TipRegion(Rect,TipSignal) 缺失";
            if (!tip.IsStatic)
                return "G2308锚点①失败：TipRegion 不再是 static（可能存在派生遮蔽），拒绝安装";
            if (tip.ReturnType != typeof(void))
                return "G2308锚点①失败：返回值是 " + tip.ReturnType.Name + "，要求 Void";

            // 锚点②：★ 私有成员必须全部解析得到（缺一个 ⇒ 前缀会一律 return true 空转）。
            if (!ResolveRefs())
                return "G2308锚点②失败：" + refsFault;
            if (typeof(ActiveTip).IsValueType)
                return "G2308锚点②失败：Verse.ActiveTip 不再是引用类型";
            if (!typeof(TipSignal).IsValueType)
                return "G2308锚点②失败：Verse.TipSignal 不再是值类型";

            // 锚点③：★★ 指令数与调用次数必须与 1.7 实测基线逐字对上。
            
            //   ⚠ 这条判据自带**负对照语义**：故意改错任一常数 ⇒ 必 FAIL。
            int n = CountInstructions(tip);
            if (n != 71)
                return "G2308锚点③失败：TipRegion(Rect,TipSignal) 指令数=" + n + "，要求 71（1.7 实测基线）";
            int nContains = CountCall(tip, "ContainsKey");
            if (nContains != 1)
                return "G2308锚点③失败：ContainsKey 次数=" + nContains + "，要求 1";
            int nAdd = CountCall(tip, "Add");
            if (nAdd != 1)
                return "G2308锚点③失败：Add 次数=" + nAdd + "，要求 1";
            int nGetItem = CountCall(tip, "get_Item");
            if (nGetItem != 4)
                return "G2308锚点③失败：get_Item 次数=" + nGetItem + "，要求 4（1.7 实测）";

            // 锚点④：★ 薄包装重载必须仍是 6 条（它把调用转进本模块的咽喉点）。
            MethodInfo wrap = AccessTools.Method(tTip, "TipRegion",
                new[] { typeof(Rect), typeof(Func<string>), typeof(int) });
            if (wrap == null) return "G2308锚点④失败：TipRegion(Rect,Func<string>,int32) 缺失";
            int nw = CountInstructions(wrap);
            if (nw != 6)
                return "G2308锚点④失败：薄包装重载指令数=" + nw + "，要求 6";

            
            //   这是本模块「命中分支只有 3 次索引器」推导的**唯一依据**，不能只是文字断言。
            List<int> jump = AnalyzeFirstBranchAfterCall(tip, "ContainsKey");
            if (jump == null)
                return "G2308锚点⑤失败：ContainsKey 之后的分支解析不出来（结构漂移）";
            if (jump[0] != 48 || jump[1] != 33)
                return "G2308锚点⑤失败：ContainsKey 分支落点=" + jump[0] + "/" + jump[1]
                     + "，要求 48/33（1.7 实测：真分支跳 48 跳过 newobj+Add）";

            return null;
#pragma warning restore CS0162
        }

        // ── IL 工具 ──────────────────────────────────────────────────────
        //   ⚠ Harmony 3.0 的 AccessTools **没有** GetInstructions（编译实测 CS0117）。
        //   ⇒ 走 Harmony 内部 PatchProcessor.GetOriginalInstructions（既有做法已验证可跑通）。
        //   ⚠ 转译器第二参必须是 IEnumerable<CodeInstruction>；此处是 Validate 侧只读，不参与改写。
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = FindType("HarmonyLib.PatchProcessor");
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
                System.Reflection.Emit.DynamicMethod dm =
                    new System.Reflection.Emit.DynamicMethod("s216_3_il", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                object r = ov.Invoke(null, a);
                var lst = r as List<CodeInstruction>;
                return lst;
            }
            catch (Exception) { return null; }
        }

        private static int CountInstructions(MethodBase m)
        {
            var l = Insns(m);
            return l == null ? -1 : l.Count;
        }

        private static int CountCall(MethodBase m, string name)
        {
            var l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (var ci in l)
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    && ci.operand is MethodBase mb && mb.Name == name) n++;
            return n;
        }

        public static string Report()
        {
            return "G2308 命中跳体=" + served + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        private static List<int> AnalyzeFirstBranchAfterCall(MethodBase m, string callName)
        {
            var l = Insns(m);
            if (l == null) return null;
            var map = new Dictionary<Label, int>();
            for (int i = 0; i < l.Count; i++)
                foreach (var lb in l[i].labels)
                    if (!map.ContainsKey(lb)) map[lb] = i;
            for (int i = 0; i < l.Count - 1; i++)
            {
                bool isCall = (l[i].opcode == OpCodes.Call || l[i].opcode == OpCodes.Callvirt)
                    && l[i].operand is MethodBase mb && mb.Name == callName;
                if (!isCall) continue;
                for (int j = i + 1; j < l.Count && j <= i + 2; j++)
                {
                    if (l[j].operand is Label lb && map.ContainsKey(lb))
                        return new List<int> { map[lb], j + 1 };
                }
            }
            return null;
        }
    }
}
