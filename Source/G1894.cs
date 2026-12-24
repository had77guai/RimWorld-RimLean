using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1894 — 告警悬停信息面板：非 Repaint 事件上整段跳过 DrawInfoPane
    //        模块 G1894 · 维度 D9.3 · 目标版本 1.7
    //
    
    
    //   本模块只吃掉该条所列成本中的**非 Repaint 事件面**；同名其余三项未消除，见下。
    //
    
    //   宿主 Assembly-CSharp.dll（1.7）
    //   当前代际 = Core.cs 的 GameHash17c（实测校验通过）
    
    //                正对照 Alert::GetExplanation=4 条 ✔  负对照 3 个伪造成员全 0 ✔
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // ── 本模块只消除什么（不夸大）────────────────────────────────────────
    
    
    //   ⇒ 跳过整个方法 = 原版行为逐位相同，**净省 1 次分配 + 约 5 条指令**。
    //   ⚠️ **不**声称省掉 117 条指令：非 Repaint 时原体本来就没跑后面那些。
    //
    // ── 为什么这是安全的（可在 IL 上逐条核对，不是「应该没事」）──────────────
    //   ① 编译器生成的闭包类 <>c__DisplayClass40_0 的 ctor 无任何副作用（只置 null 字段），
    //      分配它不写任何静态/实例状态，也不同步任何对象。
    
    
    //   ④ 玩家可见行为、存档字段、窗口注册顺序：非 Repaint 时原版**没有**注册任何窗口
    
    //
    // ── 为什么用 prefix（设计优先序的说明）───────────────────────
    //   优先序①：先考虑 postfix 观测 —— 但本条要消除的是**方法体内的一次分配**，
    //   postfix 跑在原体之后，够不着、也省不掉它。这里是「跳过」而非「改写结果」，
    //   故用 prefix 的 return false 极性（⛔ 不是写 __result 型；G1432 的反极性不适用）。
    //   优先序②：精确锚点：只挂 RimWorld.Alert.DrawInfoPane() 这一个方法，不碰任何别的方法。
    //   优先序③：不新增对 DeepProfiler / Text / WindowStack 的目标方法。
    //   优先序④：不需要 transpiler：被消除的动作是「整个方法的入口即返回」，
    //   用 prefix 跳过即可，不必改写方法体 ⇒ 比 transpiler 更保守、失败面更小。
    //
    // ── 明确**未**覆盖的（这正是该条只能记「尚未处理」的原因，R2 逐路径点名）────
    
    //     (1) 闭包/委托分配面 —— **仅非 Repaint 事件**已消除；
    
    //     (2) Text.CalcHeight(expString,310f) 随文本长度线性 —— 完全未触碰 ⛔。
    //         （原文已把文本测量底层判给 D9.1：「Widgets/文本测量底层归 D9.1」，
    //           且 Text.CalcHeight / WindowStack.ImmediateWindow 是全游戏通用方法，
    //           挂在上面会波及**整个 UI 面**，不是告警面局部修复 ⇒ 本模块不挂。）
    //     (3) GetExplanation() 每 Repaint 重建 ⛔ 未消除。
    
    
    
    //     本模块作为「已承载该条目的一段成本」存在（G120/G141/G180/G253 同形先例）。
    //
    // ── 为什么**不做**那个更大的杠杆（每帧记忆化）—— 阻塞点已量化 ───────────
    //   更大的收益是「悬停时按 UnityEngine.Time.frameCount 记忆化 GetReport/GetExplanation」。
    //   阻塞：必须证明 133 个 Alert 子类的这三个覆写无副作用。本模块用 IL 解码器量过：
    //     子类 133 个（不含基类）→ 粗筛 CLEAN 69 / DIRTY 53 / 无覆写 11，解码失败 0。
    //   但该粗筛**故意过宽**（它把局部 StringBuilder.Append* 和「惰性缓存委托」的
    
    //   ⇒ 纯度**未证**，不发布。宁可少修，不用未证的缓存换行为风险。
    //
    // ── R3 安全阀 + R4 生效性 ──────────────────────────────────────────
    //   R3：本模块不含时间窗/节奏门/计数门；不满足即 Gate.Block 并原样放行。
    //   R4：**不含任何时间窗/节奏门/计数门** —— 判据是「当前 IMGUI 事件类型」，
    //        每次调用都现读，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转。
    //        1.7 实测：本面每帧至少 Layout + Repaint 两次进入 OnGUI，
    //        故非 Repaint 分支**每帧至少命中一次**，机制常态生效。
    // =====================================================================
    [LeanModule("G1894", "告警悬停面板 DrawInfoPane 非 Repaint 事件整段跳过", 2, HostGen.V17)]
    public static class G1894
    {
        public static ModuleState State;
        public const string ContractId = "G1894.D9.3.drawinfopane-nonrepaint.v1";

        public const string ContractDescription =
            "⚠ \n"
            + "  校准 T4 已核对。\n"
            + "  ⛔ 本模块**不**声称覆盖其余 11 条中的任何一条。\n"
            + "\n"
            + "⚠ 同靶共用声明（开工前手工核查，自动扫描查不到，见下）\n"
            + "  告警面上唯一已被其他模块认领的目标是 G482 → RimWorld.Alert::get_Height。\n"
            + "  **get_Height 与本模块的 DrawInfoPane 是两个不同方法，不构成同一目标**，\n"
            + "  两者不共享任何状态：一个改告警行高，一个只在非 Repaint 事件跳过绘制。\n"
            + "  ⇒ 本模块**不缩功能、也不在同一目标上另建第二套机制**。\n"
            + "  ⚠ 本模块尚未登记进 manifest，自动扫描的是共享 RimLean17.dll，\n"
            + "    因此扫描结果不含本模块；上述同靶结论是**手工补查**得出的。\n"
            + "\n"
            + "改什么：玩家把鼠标悬停到一条告警上时，游戏要画那块解释面板。\n"
            + "画板函数 DrawInfoPane 一进来就先 new 了一个闭包对象，存进局部变量，\n"
            + "然后才去看「当前是不是重绘事件」——不是重绘事件就直接返回。\n"
            + "也就是说：只要不是重绘，那次分配**造完就扔、没人看**。\n"
            + "UI 每帧至少进来两次（布局 + 重绘），鼠标一动还会多进几次，\n"
            + "所以这份白扔的分配是常态发生的。本模块让非重绘事件**根本不进这个方法**。\n"
            + "\n"
            + "覆盖成本：即 点名的「闭包与委托分配」里的**非 Repaint 那一面**。\n"
            + "\n"
            + "为什么安全（三条都可在 IL 上逐条核对）\n"
            + "  ① 那个闭包类是编译器生成的，构造函数只把字段置 null，分配它不写任何\n"
            + "     静态/实例状态、不同步任何对象、不抛异常。\n"
            + "  ② 在「读事件类型」那两句之前，这个闭包对象**一次都没被读过**\n"
            + "     （首次读取在 IL），所以它造出来就是死的。\n"
            + "  ③ 非重绘事件下原版**没有注册任何窗口**——注册动作在方法末尾 IL，\n"
            + "     非重绘时根本走不到 ⇒ 跳过前后玩家看到的界面逐位相同。\n"
            + "  ④ 玩家可见行为、存档字段、mod 加载顺序零变化。\n"
            + "\n"
            + "省多少（如实说，不夸大）：非重绘事件上原体本来就在第 6 条指令返回，\n"
            + "  所以本模块**不是**省掉 117 条指令，只是省掉 1 次分配 + 约 5 条指令。\n"
            + "\n"
            + "为什么用 prefix：postfix 跑在原体之后，省不掉体内那次分配。\n"
            + "  本条是「跳过」不是「改返回值」，故用 return false 极性（⛔ 不写 __result）。\n"
            + "  只挂 DrawInfoPane 一个精确方法，不需要 transpiler 改方法体 ⇒ 更保守。\n"
            + "\n"
            + "⚠ 未覆盖（该条只能记尚未处理的原因，R2 逐路径点名）\n"
            + "  · Repaint 事件上 IL/IL 仍每次新建 Action 委托 —— 未消除。\n"
            + "  · Text.CalcHeight(expString,310f) 的线性测量 —— 完全未触碰。\n"
            + "    自己把文本测量底层判给 D9.1，且 Text.CalcHeight / ImmediateWindow\n"
            + "    是全游戏通用方法，挂在上面会波及整个 UI 面，不是告警面局部修复 ⇒ 本模块不挂。\n"
            + "  · GetExplanation 每 Repaint 重建 —— 未消除。\n"
            + "  · 每个 Repaint 内 GetReport 被跑两次 —— 未消除（纯度阻塞，见下）。\n"
            + "\n"
            + "安全网（fail-closed）：合同政策版本 / 宿主代际 / 目标方法解析 / 声明类型 /\n"
            + "  IL 解码 / 指令总数(...) / 入口 7 条形状命中数≠1 / 负对照命中数≠0 /\n"
            + "  EventType.Repaint 常量≠7 —— 任一不过即 Gate.Block 并**原样放行**。\n"
            + "\n"
            + "生效性（R4）：本机制**不含**任何时间窗/节奏门/计数门，判据是每次调用现读的\n"
            + "  IMGUI 事件类型，不存在「窗口小于节奏 ⇒ 一次都不触发」的静默空转。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）──────────────────────
        /// <summary>RimWorld.Alert::DrawInfoPane() 的 1.7 实测指令数。</summary>
        private const int DrawInfoPaneInstrs = 117;
        
        private const int PrologueShape = 7;
        
        private const int RepaintEventType = 7;
        /// <summary>负对照：同形状在 Alert::Recalculate 内必须恰好 0 次。</summary>
        private const int NegControlRecalculate = 0;

        private static long calls, skipped, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(227)，四槽真实分支见 Prefix。
        private const int Slot = 226;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets()：精确指定目标方法，任一解析失败即返回空数组 ⇒ 模块不装 ─────────
        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(Alert), "DrawInfoPane", new Type[0]);
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(AccessTools.Method(typeof(G1894), nameof(Prefix))));
        }

        public static void Clear() { calls = skipped = faults = 0; }

        public static string Diagnostics()
        {
            return "G1894 进入=" + calls + "｜非Repaint跳过=" + skipped + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1894 进入=" + calls + "｜非Repaint跳过=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 前缀：非 Repaint 直接跳过原体（return false = 跳过，不写 __result）──
        public static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                UnityEngine.Event ev = UnityEngine.Event.current;
                if (ev == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (ev.type == UnityEngine.EventType.Repaint) { if (meter) ModuleProbe.Miss(Slot); return true; }
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                   // 跳过原体
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1894.异常/" + Gate.Desc(e));
                return true;                                    // 出错一律放行，绝不拦功能
            }
        }

        // ── Validate()：锚点断言 + 自带负对照（判据必须能 fail→restore）────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1894要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1894宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            // 编译期常量来源是 UnityStubs.dll；进游戏后绑定的是真 UnityEngine.CoreModule。
            // 若两边 Repaint 的数值不一致，本前缀会静默判错。
            // ⚠ 不能写成 `if ((int)EventType.Repaint != 7)`：两边都是 const，编译期就折叠成
            //   常假，csc 报 CS0162「不可达代码」而 /warnaserror+ 会直接失败。
            //   故改为**运行期反射读真枚举**——这才是要验的东西（值随实际加载的程序集而定）。
            FieldInfo repaintField = AccessTools.Field(typeof(UnityEngine.EventType), "Repaint");
            if (repaintField == null)
                return "G1894无法解析 UnityEngine.EventType.Repaint 字段（枚举面与 1.7 不符）";
            int liveRepaint;
            try { liveRepaint = Convert.ToInt32(repaintField.GetValue(null)); }
            catch (Exception e) { return "G1894读取 EventType.Repaint 运行期值失败/" + Gate.Desc(e); }
            if (liveRepaint != RepaintEventType)
                return "G1894常量漂移：运行期 EventType.Repaint=" + liveRepaint +
                       "，要求" + RepaintEventType + "（本模块判据常量与之不符，拒绝安装）";

            MethodBase t = Target();
            if (t == null) return "G1894原RimWorld.Alert.DrawInfoPane未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.Alert")
                return "G1894锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);

            List<Ins> ins; string err;
            if (!TryDecode(t, out ins, out err))
                return "G1894原DrawInfoPane IL 解码失败：" + err;
            if (ins.Count != DrawInfoPaneInstrs)
                return "G1894原DrawInfoPane 指令数=" + ins.Count + "，要求" + DrawInfoPaneInstrs +
                       "（1.7 实测 117 条；说明本版本漂移，模块不自证）";

            // 正锚点：入口 7 条形状必须恰好命中 1 次
            if (CountPrologue(ins) != 1)
                return "G1894锚点：DrawInfoPane 入口「分配闭包→读事件类型→比 Repaint→ret」形状命中数=" +
                       CountPrologue(ins) + "，要求 1（形状漂移则本前缀的等价性前提不成立）";

            // 负对照：同形状在同类型的 Recalculate 里必须恰好 0 次
            //（证明匹配器不是「对任何方法都命中」的恒真判据）
            MethodBase rc = AccessTools.Method(typeof(Alert), "Recalculate", new Type[0]);
            if (rc == null) return "G1894无法解析 RimWorld.Alert::Recalculate 作负对照";
            List<Ins> rins; string rerr;
            if (!TryDecode(rc, out rins, out rerr))
                return "G1894负对照 Recalculate IL 解码失败：" + rerr;
            int neg = CountPrologue(rins);
            if (neg != NegControlRecalculate)
                return "G1894负对照 Recalculate 入口形状命中数=" + neg + "，要求" + NegControlRecalculate +
                       "（判据空转自检：若此处非 0，说明形状匹配器对任何方法都命中）";

            return null;
        }

        
        private static int CountPrologue(List<Ins> ins)
        {
            int n = 0;
            for (int i = 0; i + PrologueShape - 1 < ins.Count; i++)
            {
                if (!(ins[i].Op == OpCodes.Newobj)) continue;
                if (!(ins[i + 1].Op == OpCodes.Stloc_0)) continue;
                if (!(ins[i + 2].Op == OpCodes.Call) || !IsNamed(ins[i + 2], "get_current", "UnityEngine.Event")) continue;
                if (!(ins[i + 3].Op == OpCodes.Callvirt) || !IsNamed(ins[i + 3], "get_type", "UnityEngine.Event")) continue;
                if (!IsLdcI4(ins[i + 4], RepaintEventType)) continue;
                if (!(ins[i + 5].Op == OpCodes.Beq_S) && !(ins[i + 5].Op == OpCodes.Beq)) continue;
                if (!(ins[i + 6].Op == OpCodes.Ret)) continue;
                n++;
            }
            return n;
        }

        private static bool IsNamed(Ins x, string method, string typeFullName)
        {
            string s = x.Operand as string;
            if (s == null) return false;
            int p = s.IndexOf("::");
            if (p < 0) return false;
            if (s.Substring(0, p) != typeFullName) return false;
            string rest = s.Substring(p + 2);
            int q = rest.IndexOf('(');
            return (q < 0 ? rest : rest.Substring(0, q)) == method;
        }

        /// <summary>
        /// 判断一条指令是否是「把整数 v 压栈」。
        
        
        
        ///   必须由 OpCode 反推字面值。
        /// </summary>
        private static bool IsLdcI4(Ins x, int v)
        {
            OpCode oc = x.Op;
            if (oc == OpCodes.Ldc_I4_0) return v == 0;
            if (oc == OpCodes.Ldc_I4_1) return v == 1;
            if (oc == OpCodes.Ldc_I4_2) return v == 2;
            if (oc == OpCodes.Ldc_I4_3) return v == 3;
            if (oc == OpCodes.Ldc_I4_4) return v == 4;
            if (oc == OpCodes.Ldc_I4_5) return v == 5;
            if (oc == OpCodes.Ldc_I4_6) return v == 6;
            if (oc == OpCodes.Ldc_I4_7) return v == 7;
            if (oc == OpCodes.Ldc_I4_8) return v == 8;
            if (oc == OpCodes.Ldc_I4_S || oc == OpCodes.Ldc_I4)
                return x.Operand is int && (int)x.Operand == v;
            return false;
        }

        // ── 极小 IL 读取器（只为本模块的 7 条锚点，不复用其他模块的代码）──────────
        private struct Ins
        {
            public int Offset;
            public OpCode Op;
            public object Operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            
            
            if (d.Count < 200)
                throw new InvalidOperationException("G1894.OpByValue 表条目过少 n=" + d.Count);
            return d;
        }

        
        private static int OperandBytes(OpCode oc, byte[] il, int at, out object imm)
        {
            imm = null;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.ShortInlineI: imm = (int)(sbyte)il[at]; return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI: imm = BitConverter.ToInt32(il, at); return 4;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.ShortInlineR: return 4;          
                case OperandType.InlineI8: return 8;
                case OperandType.InlineR: return 8;              
                case OperandType.InlineSwitch:
                    {
                        if (at + 5 > il.Length) return -1;
                        int n = BitConverter.ToInt32(il, at);
                        if (n < 0 || n > (il.Length - at - 4) / 4) return -1;
                        return 4 + 4 * n;
                    }
                default: return -1;                             
            }
        }

        private static bool TryDecode(MethodBase m, out List<Ins> outIns, out string err)
        {
            outIns = new List<Ins>(); err = null;
            MethodBody b;
            try { b = m.GetMethodBody(); } catch (Exception e) { err = "body:" + e.GetType().Name; return false; }
            if (b == null) { err = "no-body"; return false; }
            byte[] il;
            try { il = b.GetILAsByteArray(); } catch (Exception e) { err = "il:" + e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { err = "empty-il"; return false; }
            Module mod = m.Module;
            Type[] tga = m.DeclaringType == null ? null : m.DeclaringType.GetGenericArguments();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short code = il[i];
                i++;
                if (code == 0xFE)
                {
                    if (i >= il.Length) { err = "trunc-fe"; return false; }
                    code = (short)(0xFE00 | il[i]);
                    i++;
                }
                OpCode oc;
                if (!OpByValue.TryGetValue(code, out oc)) { err = "unknown-op@0x" + start.ToString("X4"); return false; }
                object imm;
                int ow = OperandBytes(oc, il, i, out imm);
                if (ow < 0) { err = "operand-size@0x" + start.ToString("X4"); return false; }
                object operand = imm;
                if (operand == null && oc.OperandType == OperandType.InlineMethod)
                {
                    try
                    {
                        int tk = BitConverter.ToInt32(il, i);
                        MethodBase mb = mod.ResolveMethod(tk, tga, null);
                        operand = mb.DeclaringType.FullName + "::" + mb.Name + "(" +
                                  string.Join(",", Array.ConvertAll(mb.GetParameters(), p => p.ParameterType.Name)) + ")";
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1894", e); operand = null; }
                }
                outIns.Add(new Ins { Offset = start, Op = oc, Operand = operand });
                i += ow;
            }
            if (i != il.Length) { err = "boundary " + i + "!=" + il.Length; return false; }
            return true;
        }
    }
}
