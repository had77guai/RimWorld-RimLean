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
    // 本模块消除的成本：Command_Toggle 的 isActive() 委托**在同一次 DrawGizmoGrid 调用内被重复求值**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll，版本 1.7；
    //    Harmony 工坊 0Harmony.dll（版本 3.0.0.0）；
    
    //   Verse.Command_Toggle::GizmoOnGUI(Vector2,Single,GizmoRenderParms)   nIns=44
    
    
    
    
    //       ⇒ 本体只有 **1 处** isActive 求值点（用来选贴图）。
    //   Verse.GizmoGridDrawer::DrawGizmoGrid(IEnumerable`1,Single,Gizmo&,Func`2,Func`2,Func`2,Boolean)   nIns=890
    
    
    
    //       ── 分支 A（!activateIfAmbiguous）
    
    //             ⇒ 代表**已激活** ⇒ 下面整个扫描循环被跳过（0 次额外求值）
    
    
    //             ⇒ **循环从 i=0 起，而 gizmoList[0] 可能就是代表本身 ⇒ 代表被求第 2 次**
    //       ── 分支 B（activateIfAmbiguous）
    
    
    //             ⇒ 同样从 i=0 起 ⇒ 代表被求第 2 次
    
    //       ⇒ ★ 「单帧同一 toggle 的判定重复执行 2~4 次」**逐字为真**：
    //           代表 = 选举 1~2 次 + GizmoOnGUI 1 次 = **3 次**；被扫到的成员 = 扫描 1 次 + GizmoOnGUI 1 次 = **2 次**。
    //
    // ── 本模块消什么 ────────────────────────────────────────────────
    //   ★ 消：**同一次 DrawGizmoGrid 调用内，同一个 Command_Toggle 实例的 isActive() 重复求值**。
    
    //     每 toggle 每帧降到 1 次（第一次求值不可约）。
    //     ⛔ 不消（且刻意不消）：每个 toggle 的**第一次**求值（它才是真成本本身）；
    
    //   ⇒ 本条涉及方法只有这 2 个（Command_Toggle::GizmoOnGUI / GizmoGridDrawer::DrawGizmoGrid），
    //     且两者都被本模块覆盖 ⇒ **全覆盖**，该重复求值成本已全部消除。
    //
    // ── 为什么作用域是「一次 DrawGizmoGrid 调用」而不是「一帧」──
    //   ⚠ 1.7 实读证明 gizmo 每帧重建：GizmoGridDrawer::DrawGizmoGridFor nIns=185，
    
    //     ⇒ 跨帧的**实例身份**不存在，跨帧记忆对「按实例键」的结构性无效。
    //   ⚠ 若改用「按帧键」，IMGUI 一帧内会投递 Layout/Repaint/MouseDown 多个事件；
    //     点击会经 ProcessInput 改变 Drafted 等状态 ⇒ 同帧后续事件读到旧值 ⇒ **开关贴图当帧不翻**。
    //   ⇒ 故记忆作用域严格限定为「进入 DrawGizmoGrid → 退出 DrawGizmoGrid」这一次同步调用。
    
    //     Mouse::IsOver / GenUI::ExpandedBy / Sound.DoRegion / GUI 绘制，**无任何游戏状态写入**
    
    //
    // ── 为什么用转译器 ──────────────────────────────────────────────
    
    //     前缀只能跳过整个 DrawGizmoGrid（那会把整个选举与绘制一起停掉），
    //     后缀只能观测。所以只能改写这两条指令本身（「能 postfix 观测就不改写」的原则在此确实做不到）。
    //   ⚠⚠ 转译器三条硬纪律：第二参必须 IEnumerable<CodeInstruction>；失败路径绝不 yield break；
    //     **锚点数 ≠ 预期即原样返回原指令流**（本模块每条路径都有该出口）。
    
    
    //       引用本身弹掉了 ⇒ 紧跟的 call MemoIsActive(Command_Toggle) 栈上已无实参 ⇒ 栈下溢
    //       ⇒ InvalidProgramException（实测见三问自检）。现改成 nop：引用原样留在栈上，正好当作 MemoIsActive 的
    
    
    //
    // R1（看路径不看方法名）：成本只发生在「组内选举 + 绘制该组 toggle」这条路径。
    // R2（逐路径核对）：本条涉及 2 个方法，见上方逐条落点（**全覆盖**）。
    // R3（安全阀）：锚点/指令数不符 ⇒ Validate 阻塞；转译器锚点数不符 ⇒ 原样放行；状态不可用 ⇒ 直调原委托。
    // R4（生效性闸）：本机制**不含**时间窗/节奏门/计数门 ⇒ 恒生效（与 1.7 节奏常量无关，无需读节奏）。
    [LeanModule("G2320", "Command_Toggle.isActive 同一次 gizmo 网格绘制内重复求值 → 调用作用域记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G2320
    {
        public static ModuleState State;
        public const string ContractId = "G2320.contract.v1";
        public static string ContractDescription =
            "本模块消除 Command_Toggle.isActive 的重复求值成本。" +
            "1.7 IL 实读：GizmoGridDrawer::DrawGizmoGrid（890 条指令）在组内代表选举里有 4 处 isActive 求值点" +
            "（4 处 IL 锚点），两个扫描循环都从 i=0 起 ⇒ 代表可能被求 2 次；" +
            "Command_Toggle::GizmoOnGUI（44 条）内再求 1 次。" +
            "⇒ 同一 toggle 同帧重复求值 2~3 次。★ 本模块把记忆作用域限定在**一次 DrawGizmoGrid 调用内**" +
            "（转译器把 ldfld isActive + callvirt Func<bool>::Invoke 换成 pop + call MemoIsActive），" +
            "使每 toggle 每次绘制降到 1 次求值。⛔ 不消：每 toggle 的第一次求值（真成本本身）；" +
            "isActive 闭包的分配（不在本模块范围）。" +
            "安全阀：记忆作用域限定在一次 DrawGizmoGrid 调用内（跨次绘制不记忆，成本复现）；" +
            "转译器锚点数不符 ⇒ 原样放行不记忆（成本复现）；" +
            "模块状态不可用或求值抛异常 ⇒ 直调原委托不吐缓存值（成本复现）。" +
            "本机制无退避/超时/计数门（恒生效）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2320.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long memoHits, memoMisses, scopeOpens, fellThrough, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（290）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 289;

        // ── 作用域记忆 ────────────────────────────────────────────────
        // ★ 复用同一个字典、按「最外层打开时 Clear」维护，**不每次 new** ——
        //   否则就把「省掉委托求值」换成了「每帧每组一次 Gen0 分配」，与本条的性能职责相反。
        // Command_Toggle 未覆写 Equals ⇒ 字典走引用相等，与「同一次调用内是同一实例」的前提一致。
        private static readonly Dictionary<Command_Toggle, bool> Memo =
            new Dictionary<Command_Toggle, bool>(128);

        [ThreadStatic] private static int depth;
        [ThreadStatic] private static Dictionary<Command_Toggle, bool> live;

        /// <summary>转译器改写后的落点。栈中性：吃掉委托压栈，把 Command_Toggle 引用传给本方法。</summary>
        public static bool MemoIsActive(Command_Toggle toggle)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (toggle == null) { if (meter) ModuleProbe.Miss(Slot); return true; }              // fail-safe：绝不用缓存值顶掉原行为
                Dictionary<Command_Toggle, bool> m = live;
                if (m == null) { if (meter) ModuleProbe.Miss(Slot); return InvokeDirect(toggle); }     // 不在作用域内（理论上不会发生）⇒ 直调
                bool v;
                if (m.TryGetValue(toggle, out v)) { if (meter) ModuleProbe.Hit(Slot); memoHits++; return v; }
                if (meter) ModuleProbe.Miss(Slot); memoMisses++;
                v = InvokeDirect(toggle);
                m[toggle] = v;
                return v;
            }
            catch (Exception)
            {
                faults++;
                return InvokeDirect(toggle);                    // ★ 出错一律回原版，绝不吐缓存值
            }
        }

        /// <summary>唯一一次真正调用原委托的地方。null 委托按原版语义当作 true（Command_Toggle 的既有约定）。</summary>
        private static bool InvokeDirect(Command_Toggle toggle)
        {
            Func<bool> f = toggle.isActive;
            return f == null ? true : f();
        }

        [HarmonyPrefix]
        private static void Prefix(out int __state)
        {
            __state = 0;
            if (State == null || !State.Active) return;
            if (depth == 0) { Memo.Clear(); live = Memo; }      // 最外层打开：清一次
            depth++;
            scopeOpens++;
            __state = 1;
        }

        // ⚠ 只在 Finalizer 里关作用域：Harmony 生成的包装是
        
        //   ⇒ Finalizer **成功与失败路径都恰好执行一次**。若 Postfix 与 Finalizer 都关，会双减。
        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            if (__state != 0)
            {
                depth--;
                if (depth <= 0) { depth = 0; live = null; }
            }
            return __exception;   // ★ 原样回传，绝不吞异常
        }

        private static MethodInfo memoIsActive;

        public static MethodBase[] Targets()
        {
            memoIsActive = typeof(G2320).GetMethod("MemoIsActive",
                BindingFlags.Public | BindingFlags.Static);
            if (memoIsActive == null) return new MethodBase[0];

            var list = new List<MethodBase>();
            try
            {
                MethodInfo grid = AccessTools.Method(typeof(GizmoGridDrawer), "DrawGizmoGrid",
                    new[]
                    {
                        typeof(IEnumerable<Gizmo>), typeof(float),
                        typeof(Gizmo).MakeByRefType(),
                        typeof(Func<Gizmo, bool>), typeof(Func<Gizmo, bool>), typeof(Func<Gizmo, bool>),
                        typeof(bool)
                    });
                if (grid != null) list.Add(grid);

                MethodInfo toggle = AccessTools.Method(typeof(Command_Toggle), "GizmoOnGUI",
                    new[] { typeof(Vector2), typeof(float), typeof(GizmoRenderParms) });
                if (toggle != null) list.Add(toggle);
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装（返回空 Targets ⇒ Gate 不装本模块）
            }
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        /// <summary>
        
        
        /// ★ 锚点数与 Validate() 里的期望值不符 ⇒ 原样返回（失败出口，绝不 yield break）。
        /// </summary>
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __inst)
        {
            var code = new List<CodeInstruction>(__inst);
            try
            {
                if (State == null || State.Blocked) return code;
                if (memoIsActive == null) { fellThrough++; return code; }
                if (__original == null) { fellThrough++; return code; }

                int expect = (__original.DeclaringType == typeof(GizmoGridDrawer)) ? 4 : 1;
                var sites = new List<int>();
                for (int i = 0; i + 1 < code.Count; i++)
                {
                    if (code[i].opcode != OpCodes.Ldfld) continue;
                    var fi = code[i].operand as FieldInfo;
                    if (fi == null || fi.Name != "isActive" || fi.DeclaringType != typeof(Command_Toggle)) continue;

                    var mi = code[i + 1].operand as MethodInfo;
                    if (mi == null || mi.Name != "Invoke") continue;
                    if (mi.DeclaringType == null || mi.DeclaringType != typeof(Func<bool>)) continue;
                    sites.Add(i);
                }
                if (sites.Count != expect) { fellThrough++; return code; }
                for (int i = 0; i < sites.Count; i++)
                {
                    int at = sites[i];
                    code[at].opcode = OpCodes.Nop;
                    code[at].operand = null;
                    code[at + 1].opcode = OpCodes.Call;
                    code[at + 1].operand = memoIsActive;
                }
                return code;
            }
            catch (Exception)
            {
                faults++;
                return code;      // ★ 原样放行，绝不 yield break
            }
        }

        public static string Validate()
        {
            if (Targets().Length == 0) return "G2320 目标解析为空：Targets() 未返回可挂载方法";
            if (Gate.ContractPolicyVersion < 4) return "G2320要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2320宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：isActive 必须是 public 的 Func<bool> 字段（转译器与直调路径都依赖它）。
            FieldInfo ia = AccessTools.Field(typeof(Command_Toggle), "isActive");
            if (ia == null) return "G2320锚点①失败：Command_Toggle.isActive 字段缺失";
            if (ia.FieldType != typeof(Func<bool>))
                return "G2320锚点①失败：isActive 类型是 " + ia.FieldType.Name + "，要求 Func`1<Boolean>";
            if (!ia.IsStatic && !ia.IsPublic && !ia.IsFamily)
                return "G2320锚点①失败：isActive 既非 public 也非 family，补丁体取不到";

            // 锚点②：DrawGizmoGrid 必须仍是 7 参静态方法，且指令数与 4 个 isActive 锚点都在。
            MethodInfo grid = AccessTools.Method(typeof(GizmoGridDrawer), "DrawGizmoGrid",
                new[]
                {
                    typeof(IEnumerable<Gizmo>), typeof(float),
                    typeof(Gizmo).MakeByRefType(),
                    typeof(Func<Gizmo, bool>), typeof(Func<Gizmo, bool>), typeof(Func<Gizmo, bool>),
                    typeof(bool)
                });
            if (grid == null) return "G2320锚点②失败：GizmoGridDrawer.DrawGizmoGrid(7参) 缺失";
            if (!grid.IsStatic) return "G2320锚点②失败：DrawGizmoGrid 不再是 static（作用域挂钩点失效）";
            int gn = CountInstructions(grid);
            if (gn != 890) return "G2320锚点②失败：DrawGizmoGrid 指令数=" + gn + "，要求 890";
            int gs = CountIsActiveSites(grid);
            if (gs != 4) return "G2320锚点②失败：DrawGizmoGrid 的 isActive 锚点数=" + gs + "，要求 4";

            // 锚点③：Command_Toggle::GizmoOnGUI 指令数与 1 个锚点。
            MethodInfo tg = AccessTools.Method(typeof(Command_Toggle), "GizmoOnGUI",
                new[] { typeof(Vector2), typeof(float), typeof(GizmoRenderParms) });
            if (tg == null) return "G2320锚点③失败：Command_Toggle.GizmoOnGUI(Vector2,Single,GizmoRenderParms) 缺失";
            if (!tg.IsVirtual) return "G2320锚点③失败：Command_Toggle.GizmoOnGUI 不再是 virtual（选举前提改变）";
            int tn2 = CountInstructions(tg);
            if (tn2 != 44) return "G2320锚点③失败：Command_Toggle.GizmoOnGUI 指令数=" + tn2 + "，要求 44";
            int ts = CountIsActiveSites(tg);
            if (ts != 1) return "G2320锚点③失败：Command_Toggle.GizmoOnGUI 的 isActive 锚点数=" + ts + "，要求 1";

            // 锚点④（负对照）：DrawGizmoGridFor 必须仍在每帧 Clear + GetGizmos 重建 —— 若哪天原版加了跨帧缓存，
            //   本模块的「调用作用域」前提依然成立（作用域更短只会更安全），但要重新评估，故显式钉住当前形态。
            MethodInfo forGrid = AccessTools.Method(typeof(GizmoGridDrawer), "DrawGizmoGridFor",
                new[] { typeof(IEnumerable<object>), typeof(Gizmo).MakeByRefType() });
            if (forGrid == null) return "G2320锚点④失败：GizmoGridDrawer.DrawGizmoGridFor(IEnumerable<Object>,Gizmo&) 缺失";
            int fn = CountInstructions(forGrid);
            if (fn != 185) return "G2320锚点④失败：DrawGizmoGridFor 指令数=" + fn + "，要求 185";

            return null;
        }

        // ── IL 读数工具（Harmony 3.0：没有 AccessTools.GetInstructions，取原始指令走 PatchProcessor）──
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
                DynamicMethod dm = new DynamicMethod("s207_3_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int CountInstructions(MethodBase m)
        {
            List<CodeInstruction> l = Insns(m);
            return l == null ? -1 : l.Count;
        }

        
        private static int CountIsActiveSites(MethodBase m)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            for (int i = 0; i + 1 < l.Count; i++)
            {
                if (l[i].opcode != OpCodes.Ldfld) continue;
                FieldInfo fi = l[i].operand as FieldInfo;
                if (fi == null || fi.Name != "isActive" || fi.DeclaringType != typeof(Command_Toggle)) continue;
                MethodInfo mi = l[i + 1].operand as MethodInfo;
                if (mi == null || mi.Name != "Invoke" || mi.DeclaringType != typeof(Func<bool>)) continue;
                n++;
            }
            return n;
        }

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

        public static string Report()
        {
            return "G2320 记忆命中=" + memoHits + "｜记忆未命中=" + memoMisses + "｜作用域打开=" + scopeOpens + "｜转译放行=" + fellThrough + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "memoHits=" + memoHits + " memoMisses=" + memoMisses +
                   " scopeOpens=" + scopeOpens + " fellThrough=" + fellThrough + " faults=" + faults;
        }
    }
}
