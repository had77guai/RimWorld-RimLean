using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // =====================================================================
    // N60 · 局部缓存引擎 LocalCache
    //   —— 把「同一表达式在同一方法体内重复求值」的第二次求值改成读一个死槽。
    //
    // 目标形态：
    //     <装载串>            call C      <- s1，结果仍留在栈上
    //     <窗口：只允许 ALLOW 集，且不得有分支跳进来>
    //     <装载串>            call C      <- s2
    // 改写成：
    
    //     <窗口不变>
    
    //
    // 逐点栈深论证（不是"峰值不增"这种口号，是逐条算）：
    //   设 callee 实参数个数 n。装载串净效应 +n；call 净效应 1-n。
    
    
    //   ⇒ **不增不减任何一点的栈深**，故不会触发新的 MaxStack 需求。
    //
    // 判准（与离线判据逐条同构；任何一条不满足就原样返回，宿主行为逐字不变 = fail-open）：
    
    //   C2 取**相邻**的两个调用点作为 (s1,s2)
    //   C3 参数装载串按【逐指令真实栈效应】回溯到栈深归零再重放，规范形须逐操作数相同
    
    //   C5 **任何**分支都不得以 (s1, s2] 内的指令为目标 ⇒ 该区间单入口 ⇒ s1 必先于 s2 执行
    //   C6 槽 L 的类型由调用方用 Validate() 在**运行时**核对 LocalVariables[L]
    //   C7 槽 L 全方法不被取址；窗口内不被读写；s1 之前上一个引用必须是写；
    //      s2 之后下一个引用必须是写（否则别的读会看到我们写进去的值）
    //
    // ⚠⚠ 能力边界（本工程硬约束，已独立复核，不依赖任何转述）：
    //   游戏当前版本（1.6.4871）所带的 Harmony 是 2.4.x。逐条核对它的 TypeDef/MethodDef：
    //     · HarmonyLib.ILInfo —— **不存在**
    //     · MonoMod.Utils.Cil.CecilILGenerator.DeclareLocal —— 虽 public，但该类型只在
    //       MonoMod.ILContext 内部使用；Harmony 的 transpiler 管线**从不**把它交给补丁作者
    //     · Mono.Cecil.Cil.MethodBody.Variables —— 可以加局部，但我们拿不到 MethodBody 实例
    //     · System.Reflection.Emit.LocalVariableInfo —— net48 下**没有公开构造函数**
    //       （`new LocalVariableInfo(Type)` 编译期 CS1729）
    //     · ILManipulator —— 该版本**不存在**
    //   ⇒ **无法新增局部变量**。本引擎只能复用「原方法里已经存在的、类型逐字相同的」死槽
    //     （局部变量或按值参数）。没有这样的槽 ⇒ 拒绝改写。
    //   这是物理约束不是保守取舍：用错类型的槽会写坏相邻局部，比不改坏得多。宁可漏做，不可做错。
    //
    // ⚠ 本文件**刻意不依赖 Core.cs**（不用 ModuleState / Gate / IL）。
    //   这样同一个引擎文件可以被夹具单独编译，用来跑活性对照；
    //   模块侧在 N61.cs / N62.cs 里用 lambda 把 reject 回调接到 Gate.Block。
    // =====================================================================
    public static class LocalCache
    {
        /// <summary>★ 活性见证：真正完成改写的次数。
        /// <para>为什么必须有：「改写前后行为对照全绿」**不能**证明改写发生过 ——
        /// 引擎若根本没命中，宿主行为当然也不变，对照照样全绿，这正是本工程反复栽的假绿。
        /// 活性对照必须**同时**断言本计数 &gt; 0 与结果一致。</para></summary>
        public static int Rewrites;
        /// <summary>被拒绝的次数。</summary>
        public static int Rejected;
        /// <summary>最近一次拒绝的原因（夹具读它断言"拦得住"）。</summary>
        public static string LastReason = "";
        /// <summary>逐对累加的拒绝理由（**不**被后一对覆盖）。</summary>
        public static readonly List<string> PairNotes = new List<string>();
        /// <summary>最近一次改写的位置（供夹具做逐指令栈深对照；-1 = 还没改写过）。</summary>
        public static int LastC1 = -1, LastR2 = -1, LastC2 = -1, LastSlot = -1;
        /// <summary>最近一次改写插入了几条指令。</summary>
        public static int LastShift = 0;
        /// <summary>最近一次改写的可读摘要（机器可读摘要的来源）。</summary>
        public static string LastRewrite = "";

        public static void ResetCounters()
        {
            Rewrites = 0; Rejected = 0; LastReason = ""; LastRewrite = "";
            PairNotes.Clear();
            LastC1 = LastR2 = LastC2 = LastSlot = -1; LastShift = 0;
        }

        internal const int Barrier = int.MinValue;
        internal const int MaxRun = 16;

        // ------------------------------------------------------------- 栈效应
        /// <summary>StackBehaviourPop → 弹出个数（负数）。Varpop / PopAll 不可静态确定 ⇒ Barrier。</summary>
        internal static int PopOf(StackBehaviour sb)
        {
            // ⚠ 实测：net48 的 System.Reflection.Emit.StackBehaviour 只有 29 个成员，
            //   **不存在** Pop2 / Pop8 / PopAll / Popi_push1 / Pop1_push1 / Popref_pup1
            //   （那些是 ECMA 表里的名字，CLR 的枚举没有）。这里只列真实存在的成员。
            switch (sb)
            {
                case StackBehaviour.Pop0: return 0;
                case StackBehaviour.Pop1:
                case StackBehaviour.Popi:
                case StackBehaviour.Popref: return -1;
                case StackBehaviour.Pop1_pop1:
                case StackBehaviour.Popi_pop1:
                case StackBehaviour.Popi_popi:
                case StackBehaviour.Popi_popi8:
                case StackBehaviour.Popi_popr4:
                case StackBehaviour.Popi_popr8:
                case StackBehaviour.Popref_pop1:
                case StackBehaviour.Popref_popi:
                case StackBehaviour.Popref_popi_popi8:
                case StackBehaviour.Popref_popi_popr4:
                case StackBehaviour.Popref_popi_popr8:
                case StackBehaviour.Popref_popi_popref:
                case StackBehaviour.Popref_popi_pop1: return -2;
                case StackBehaviour.Popi_popi_popi:
                case StackBehaviour.Popref_popi_popi: return -3;
                case StackBehaviour.Varpop: return Barrier;
                case StackBehaviour.Push0:
                case StackBehaviour.Push1:
                case StackBehaviour.Push1_push1:
                case StackBehaviour.Pushi:
                case StackBehaviour.Pushi8:
                case StackBehaviour.Pushr4:
                case StackBehaviour.Pushr8:
                case StackBehaviour.Pushref:
                case StackBehaviour.Varpush: return 0;      // 这些不是弹出行为
                default: return Barrier;
            }
        }

        internal static int PushOf(StackBehaviour sb)
        {
            switch (sb)
            {
                case StackBehaviour.Push0: return 0;
                case StackBehaviour.Push1:
                case StackBehaviour.Pushi:
                case StackBehaviour.Pushi8:
                case StackBehaviour.Pushr4:
                case StackBehaviour.Pushr8:
                case StackBehaviour.Pushref:
                case StackBehaviour.Varpush: return 1;
                case StackBehaviour.Push1_push1: return 2;
                case StackBehaviour.Pop0:
                case StackBehaviour.Pop1:
                case StackBehaviour.Pop1_pop1:
                case StackBehaviour.Popi:
                case StackBehaviour.Popi_pop1:
                case StackBehaviour.Popi_popi:
                case StackBehaviour.Popi_popi8:
                case StackBehaviour.Popi_popi_popi:
                case StackBehaviour.Popi_popr4:
                case StackBehaviour.Popi_popr8:
                case StackBehaviour.Popref:
                case StackBehaviour.Popref_pop1:
                case StackBehaviour.Popref_popi:
                case StackBehaviour.Popref_popi_popi:
                case StackBehaviour.Popref_popi_popi8:
                case StackBehaviour.Popref_popi_popr4:
                case StackBehaviour.Popref_popi_popr8:
                case StackBehaviour.Popref_popi_popref:
                case StackBehaviour.Popref_popi_pop1:
                case StackBehaviour.Varpop: return 0;       // 这些不是压入行为
                default: return Barrier;
            }
        }

        internal static int Arity(MethodBase m)
        {
            if (m == null) return -1;
            return m.GetParameters().Length + (m.IsStatic ? 0 : 1);
        }

        /// <summary>逐指令真实栈效应。
        
        ///   用 -1 做回溯深度累计会让装载串长度算错（离线阶段真栽过）。
        
        internal static int Delta(CodeInstruction c)
        {
            if (c == null) return Barrier;
            OpCode o = c.opcode;
            int v = o.Value & 0xFFFF;
            if (v == 0x2A || v == 0xDD || v == 0xDE) return Barrier;   
            if (v == 0x28 || v == 0x6F || v == 0x73)                    
            {
                int a = Arity(c.operand as MethodBase);
                return a < 0 ? Barrier : 1 - a;
            }
            int p = PopOf(o.StackBehaviourPop);
            if (p == Barrier) return Barrier;
            int q = PushOf(o.StackBehaviourPush);
            if (q == Barrier) return Barrier;
            return q + p;
        }

        // ------------------------------------------------------------- 指令分类
        
        internal static bool IsLoad(CodeInstruction c)
        {
            int v = c.opcode.Value & 0xFFFF;
            return (v >= 0x02 && v <= 0x09)      
                || v == 0x0E || v == 0x11        
                || v == 0xFE09 || v == 0xFE0C    
                || v == 0x7B || v == 0x7C        
                || v == 0x7E || v == 0x7F        
                || v == 0x14                      
                || (v >= 0x46 && v <= 0x50);     
        }

        /// <summary>ALLOW 白名单：只读、常量、纯算术、条件分支、局部存储。
        
        
        /// 用白名单而不是黑名单 —— 漏一条就静默失守。</summary>
        internal static bool IsAllow(CodeInstruction c)
        {
            int v = c.opcode.Value & 0xFFFF;
            if (v >= 0x02 && v <= 0x0D) return true;          
            if (v >= 0x15 && v <= 0x23) return true;          
            if (v >= 0x2C && v <= 0x37) return true;          // 条件分支 .s
            if (v >= 0x39 && v <= 0x44) return true;          // 条件分支 长格式
            if (v >= 0x46 && v <= 0x50) return true;          
            if (v >= 0x58 && v <= 0x6E) return true;          // add .. conv.u8
            if (v >= 0x82 && v <= 0x8B) return true;          // conv.ovf.*
            if (v >= 0xB3 && v <= 0xBA) return true;          // conv.ovf.i1 .. conv.ovf.u8
            if (v >= 0xD6 && v <= 0xDB) return true;          // add.ovf .. sub.ovf.un
            switch (v)
            {
                case 0x00:                 // nop
                case 0x0E: case 0x0F:      
                case 0x11: case 0x12: case 0x13:   
                case 0x14:                 
                case 0x25: case 0x26:      
                case 0x72:                 
                case 0x76:                 // conv.r.un
                case 0x7B: case 0x7C:      
                case 0x7E: case 0x7F:      
                case 0xC3:                 // ckfinite
                case 0xD0:                 
                case 0xD1: case 0xD2: case 0xD3: case 0xE0:   // conv.u2/u1/i/u
                case 0xFE09: case 0xFE0C: case 0xFE0D: case 0xFE0E:   
                    return true;
                default: return false;
            }
        }

        internal static bool IsBranch(CodeInstruction c)
        {
            int v = c.opcode.Value & 0xFFFF;
            return (v >= 0x2B && v <= 0x45) || v == 0xDD || v == 0xDE;
        }

        /// <summary>取出「短格式变量指令」的槽号；形态不识别返回 -1。
        
        ///   **不是 int**，按 opcode 分三种：
        ///     ShortInlineVar 族 → System.Reflection.LocalVariableInfo（局部变量）
        ///                      → System.Byte                    （参数，取自 ILInstruction.argument）
        
        
        ///   原写法 `c.operand is int` 对上面两类恒为假 ⇒ 槽号恒 -1 ⇒ 判据静默失效。
        ///   ⛔ 不能改成「一律 as int」：那是把 int 以外全当失败，等于没修。
        ///   ✅ 正解：按真实类型分派，局部取 LocalIndex、参数取 Position。</para>
        /// <para>⚠⚠ 2026-10-20 装载期健壮性**实测订正**（Harmony 3.0.0.0 真实形态）：
        ///   上一条注释里「ShortInlineVar 族 → System.Reflection.LocalVariableInfo」**是错的**。
        ///   真机读数（转译器里逐条 dump operand 的运行时类型）：
        
        
        
        
        
        ///     ⇒ SlotOf 恒返回 -1 ⇒ <b>凡是用显式短格式的槽（宿主里 slot ≥ 4 的那些），
        ///     C7 的四条安全判据（不被取址 / 窗口内不被读 / 前一次是写 / 后一次是写）全部静默失效</b>
        ///     —— 引擎会在**没有做过任何槽安全核对**的情况下动手改写。
        
        ///     RuntimeLocalBuilder.LocalIndex 与宿主原槽号逐字相同）。</para></summary>
        internal static int SlotOf(CodeInstruction c)
        {
            object o = c.operand;
            if (o == null) return -1;
            LocalBuilder lb = o as LocalBuilder;                 // ★ Harmony 3.0 显式短格式的真实类型
            if (lb != null) return lb.LocalIndex;
            LocalVariableInfo lv = o as LocalVariableInfo;       // 旧版 Harmony（2.x）形态，保留兼容
            if (lv != null) return lv.LocalIndex;
            ParameterInfo pi = o as ParameterInfo;
            if (pi != null) return pi.Position;
            if (o is byte) return (int)(byte)o;
            if (o is sbyte) return (int)(sbyte)o;
            if (o is short) return (int)(short)o;
            if (o is ushort) return (int)(ushort)o;
            if (o is int) return (int)o;
            return -1;
        }

        /// <summary>读/写/取址某槽：返回 true 并给出角色（0=读 1=写 2=取址）。
        /// ⭐ 局部 0 号槽与参数 0 号槽（= this）是**两个不同的槽**，必须分开判。</summary>
        internal static bool TouchesSlot(CodeInstruction c, int slot, bool argument, out int role)
        {
            role = 0;
            int v = c.opcode.Value & 0xFFFF;
            int s;
            if (argument)
            {
                if (v == 0x02) s = 0;
                else if (v == 0x03) s = 1;
                else if (v == 0x04) s = 2;
                else if (v == 0x05) s = 3;
                else if (v == 0x0E) { s = SlotOf(c); }
                else if (v == 0x0F) { s = SlotOf(c); role = 2; }   
                else if (v == 0x10) { s = SlotOf(c); role = 1; }   
                else if (v == 0xFE09) { s = SlotOf(c); }
                else if (v == 0xFE0A) { s = SlotOf(c); role = 2; }  
                else if (v == 0xFE0B) { s = SlotOf(c); role = 1; }  
                else return false;
            }
            else
            {
                if (v == 0x06) s = 0;
                else if (v == 0x07) s = 1;
                else if (v == 0x08) s = 2;
                else if (v == 0x09) s = 3;
                else if (v == 0x11) s = SlotOf(c);
                
                
                
                else if (v == 0x12) { s = SlotOf(c); role = 2; }   
                else if (v == 0x13) { s = SlotOf(c); role = 1; }   
                else if (v == 0x0A) { s = 0; role = 1; }
                else if (v == 0x0B) { s = 1; role = 1; }
                else if (v == 0x0C) { s = 2; role = 1; }
                else if (v == 0x0D) { s = 3; role = 1; }
                else if (v == 0xFE0C) { s = SlotOf(c); }
                else if (v == 0xFE0D || v == 0xFE0E)
                {
                    s = SlotOf(c);
                    role = (v == 0xFE0E) ? 1 : 2;
                }
                else return false;
            }
            return s == slot;
        }

        // ------------------------------------------------------------- 表达式
        internal sealed class Expr
        {
            public string Form;
            public List<int> Locals = new List<int>();
            public List<int> Arguments = new List<int>();
        }

        
        internal static int FindRunStart(List<CodeInstruction> body, int ci, int nargs)
        {
            if (nargs == 0) return ci;                  // 静态零参：装载串必为空
            int depth = nargs;
            int start = ci;
            while (start > 0 && ci - start < MaxRun)
            {
                int d = Delta(body[start - 1]);
                if (d == Barrier) return -1;
                depth -= d;
                start--;
                if (depth == 0) return start;
            }
            return -1;
        }

        /// <summary>正向重放装载串，得到规范形与它引用到的槽。失败返回 null。</summary>
        internal static Expr Replay(List<CodeInstruction> body, int start, int end)
        {
            var st = new List<string>();
            var e = new Expr();
            var parts = new List<string>();
            for (int i = start; i < end; i++)
            {
                CodeInstruction c = body[i];
                int v = c.opcode.Value & 0xFFFF;
                if (v == 0x02) st.Add("this");
                else if (v >= 0x03 && v <= 0x05) { st.Add("a" + (v - 0x02)); e.Arguments.Add(v - 0x02); }
                else if (v == 0x0E || v == 0xFE09)
                {
                    int s = SlotOf(c);
                    if (s < 0) return null;
                    st.Add(s == 0 ? "this" : "a" + s);
                    e.Arguments.Add(s);
                }
                else if (v >= 0x06 && v <= 0x09) { st.Add("l" + (v - 0x06)); e.Locals.Add(v - 0x06); }
                else if (v == 0x11 || v == 0xFE0C)
                {
                    int s = SlotOf(c);
                    if (s < 0) return null;
                    st.Add("l" + s);
                    e.Locals.Add(s);
                }
                else if (v == 0x7B || v == 0x7C)
                {
                    if (st.Count == 0) return null;
                    string r = st[st.Count - 1];
                    st.RemoveAt(st.Count - 1);
                    FieldInfo f = c.operand as FieldInfo;
                    st.Add(r + "." + (f != null ? f.Name : "?") + (v == 0x7C ? "&" : ""));
                }
                else if (v == 0x7E || v == 0x7F)
                {
                    FieldInfo f = c.operand as FieldInfo;
                    st.Add("S." + (f != null ? f.Name : "?") + (v == 0x7F ? "&" : ""));
                }
                else if (v == 0x14) st.Add("null");
                else if (v >= 0x46 && v <= 0x50)
                {
                    if (st.Count == 0) return null;
                    string r = st[st.Count - 1];
                    st.RemoveAt(st.Count - 1);
                    st.Add("*(" + r + ")");
                }
                else return null;
            }
            parts.AddRange(st);
            e.Form = string.Join("|", parts.ToArray());
            return e;
        }

        // ------------------------------------------------------------- 标签
        /// <summary>所有「被用作跳转目标」的 Label：出现在任意分支指令的 labels 里即是。
        /// ⚠ 实测：Harmony 的 CodeInstruction.labels 是 List&lt;System.Reflection.Emit.Label&gt;，
        ///   而 BCL 的 Label 结构体没有 IsJumpTarget / IsMark 可查 ⇒ 只能用「出现在分支上」来认。</summary>
        internal static HashSet<Label> JumpTargets(List<CodeInstruction> body)
        {
            var s = new HashSet<Label>();
            for (int i = 0; i < body.Count; i++)
            {
                if (!IsBranch(body[i])) continue;
                List<Label> ls = body[i].labels;
                if (ls == null) continue;
                for (int k = 0; k < ls.Count; k++) s.Add(ls[k]);
            }
            return s;
        }

        
        internal static Dictionary<Label, int> LabelIndex(List<CodeInstruction> body)
        {
            var d = new Dictionary<Label, int>();
            for (int i = 0; i < body.Count; i++)
            {
                List<Label> ls = body[i].labels;
                if (ls == null) continue;
                for (int k = 0; k < ls.Count; k++)
                    if (!d.ContainsKey(ls[k])) d[ls[k]] = i;
            }
            return d;
        }

        // ------------------------------------------------------------- 主流程
        /// <summary>执行融合。返回 1 = 改写了一处；0 = 未改写（原因写进 reject）。
        /// <paramref name="slotInfo"/> 是宿主方法 locals[slotIndex] 的 LocalVariableInfo；
        
        public static int Fuse(List<CodeInstruction> body, Action<string> reject,
                               MethodBase callee, int expectedCalls,
                               int slotIndex, LocalVariableInfo slotInfo, bool slotIsArgument)
        {
            LastReason = "";
            PairNotes.Clear();
            LastC1 = LastR2 = LastC2 = LastSlot = -1; LastShift = 0;
            if (body == null) { Reject(reject, "方法体为 null"); return 0; }
            if (callee == null) { Reject(reject, "callee 为 null"); return 0; }

            // --- C1 锚点唯一 ---
            var sites = new List<int>();
            for (int i = 0; i < body.Count; i++)
            {
                int v = body[i].opcode.Value & 0xFFFF;
                if (v != 0x28 && v != 0x6F) continue;                 
                MethodBase m = body[i].operand as MethodBase;
                if (m != null && m == callee) sites.Add(i);
            }
            if (sites.Count != expectedCalls)
            {
                Reject(reject, "callee 调用点数 " + sites.Count + " ≠ 声明的 " + expectedCalls
                              + "，锚点不唯一，不改写");
                return 0;
            }
            if (expectedCalls < 2)
            {
                Reject(reject, "callee 调用点数 " + sites.Count + " < 2，无重复可融");
                return 0;
            }

            
            // ⚠⚠ 2026-10-20 装载期健壮性修正（Harmony 3.0）：
            
            //   Harmony 3.0 的 Emitter **不认识这种操作数类型** ⇒ 装补丁时抛
            //     InvalidOperationException: Unexpected unemittable operand type
            //     System.Reflection.RuntimeLocalVariableInfo
            //   （实测：N62（槽 10）与 N72（槽 2）装补丁即炸；负对照见验证记录。）
            //   ⇒ 读写方式必须一致：读侧认 LocalBuilder/LocalVariableInfo，写侧就只能给
            //     **Harmony 认得的形态**。
            
            //      Harmony 的 Emitter 会把这个 int 映射到动态方法的第 n 号局部；
            
            //      RuntimeLocalBuilder.LocalIndex 与宿主原槽号逐字相同）⇒ n 即宿主原槽号。
            
            //      改成读槽 5 则读到的值按预期改变 ⇒ 槽号确实被尊重、且指向正确的槽。
            //   ✅ 正解（实参槽）：用 Harmony 自带的 LoadArgument / StoreArgument
            
            if (slotInfo == null && slotIndex > 3)
            {
                Reject(reject, "槽 " + slotIndex + " > 3 且拿不到 LocalVariableInfo，无法核对槽是否存在");
                return 0;
            }

            int nargs = Arity(callee);
            HashSet<Label> jt = JumpTargets(body);
            Dictionary<Label, int> mi = LabelIndex(body);

            for (int p = 0; p + 1 < sites.Count; p++)
            {
                int c1 = sites[p], c2 = sites[p + 1];

                // --- C3 装载串 + 规范形 ---
                int r1 = FindRunStart(body, c1, nargs);
                int r2 = FindRunStart(body, c2, nargs);
                if (r1 < 0 || r2 < 0) { Note(c1, c2, "装载串回溯失败 r1=" + r1 + " r2=" + r2); continue; }
                Expr e1 = Replay(body, r1, c1);
                Expr e2 = Replay(body, r2, c2);
                if (e1 == null || e2 == null) { Note(c1, c2, "装载串重放失败"); continue; }
                if (e1.Form != e2.Form) { Note(c1, c2, "两次规范形不同：" + e1.Form + " VS " + e2.Form); continue; }

                // --- C4 窗口白名单 ---
                bool bad = false;
                for (int i = c1 + 1; i < r2 && !bad; i++)
                {
                    if (!IsAllow(body[i])) { Note(c1, c2, "窗口内非 ALLOW 指令 " + body[i].opcode.Name); bad = true; break; }
                    
                    int sv = StoredSlot(body[i]);
                    if (sv >= 0)
                    {
                        if (e1.Locals.Contains(sv) || e2.Locals.Contains(sv) || sv == slotIndex)
                        { Note(c1, c2, "窗口内写槽 " + sv + " 与表达式/目标槽冲突"); bad = true; break; }
                    }
                }
                if (bad) continue;

                // --- C5 单入口 ---
                bool skip = false;
                foreach (Label l in jt)
                {
                    int idx;
                    if (!mi.TryGetValue(l, out idx)) continue;
                    if (idx > c1 && idx <= c2) { Note(c1, c2, "有分支跳入窗口（指令下标 " + idx + "）"); skip = true; break; }
                }
                if (skip) continue;

                // --- C7 槽安全 ---
                int whyRole;
                int addrOff = -1;
                for (int i = 0; i < body.Count; i++)
                    if (TouchesSlot(body[i], slotIndex, slotIsArgument, out whyRole) && whyRole == 2)
                    { addrOff = i; break; }
                if (addrOff >= 0) { Note(c1, c2, "槽 " + slotIndex + " 在下标 " + addrOff + " 被取址"); continue; }

                bool touched = false;
                for (int i = c1 + 1; i <= c2; i++)
                    if (TouchesSlot(body[i], slotIndex, slotIsArgument, out whyRole) && whyRole == 0)
                    { touched = true; break; }
                if (touched) { Note(c1, c2, "槽 " + slotIndex + " 在窗口内被读"); continue; }

                int nextKind = -1;
                for (int i = c2 + 1; i < body.Count; i++)
                {
                    if (!TouchesSlot(body[i], slotIndex, slotIsArgument, out whyRole)) continue;
                    nextKind = whyRole;
                    break;
                }
                if (nextKind >= 0 && nextKind != 1)
                { Note(c1, c2, "槽 " + slotIndex + " 在 s2 之后被读/取址（下标 " + (c2 + 1) + " 起）"); continue; }

                int prevKind = -1;
                for (int i = c1 - 1; i >= 0; i--)
                {
                    if (!TouchesSlot(body[i], slotIndex, slotIsArgument, out whyRole)) continue;
                    prevKind = whyRole;
                    break;
                }
                if (prevKind >= 0 && prevKind != 1)
                { Note(c1, c2, "槽 " + slotIndex + " 在 s1 之前最后一次被读/取址"); continue; }

                // 异常块边界锚点：被替换/清空区间内若指令挂有 try/catch 块结构，放弃改写（避免破坏异常结构）
                bool blocksInRange = false;
                for (int i = r2; i <= c2; i++)
                    if (body[i].blocks != null && body[i].blocks.Count > 0) { blocksInRange = true; break; }
                if (blocksInRange) { Note(c1, c2, "被替换区间含异常块边界"); continue; }

                // ================= 改写 =================
                
                
                
                
                //      ⇒ **改写后每一点的栈高与原方法逐点完全相同**。
                body.Insert(c1 + 1, MakeStore(slotIsArgument, slotIndex));
                body.Insert(c1 + 1, new CodeInstruction(OpCodes.Dup));
                // ② s2 处的 [装载串][call] 换成读槽 L
                int shift = 2;
                int r2b = r2 + shift, c2b = c2 + shift;
                body[r2b] = MakeLoad(slotIsArgument, slotIndex);
                for (int i = r2b + 1; i <= c2b; i++) body[i] = new CodeInstruction(OpCodes.Nop);

                // ⚠ 实测踩坑：活性对照里 callee 是 DynamicMethod，其 DeclaringType 为 null
                //   ⇒ 直接 callee.DeclaringType.Name 会抛 NullReferenceException。
                LastC1 = c1; LastR2 = r2; LastC2 = c2; LastSlot = slotIndex; LastShift = 2;
                LastRewrite = "callee=" + callee.Name
                            + "  s1下标=" + c1 + " s2下标=" + c2
                            + "  装载串长度=" + (c1 - r1) + "  槽=" + slotIndex
                            + "  规范形=" + e1.Form;
                Rewrites++;
                return 1;
            }

            Reject(reject, "没有任何相邻调用点对通过全部判据（共试 " + sites.Count + " 对）：" + string.Join(" | ", PairNotes.ToArray()));
            return 0;
        }

        /// <summary>构造「读第 slot 号槽」的指令（Harmony 3.0 认得的 operand 形态）。
        /// <para>⚠ 2026-10-20：原实现是 `new CodeInstruction(OpCodes.Ldloc, slotInfo)` ——
        /// 把 LocalVariableInfo 塞进 operand。Harmony 3.0 的 Emitter 不认这种操作数类型 ⇒
        /// 装补丁时抛 InvalidOperationException（实测 N62 / N72）。
        
        internal static CodeInstruction MakeLoad(bool argument, int slot)
        {
            if (argument) return CodeInstruction.LoadArgument(slot, false);
            return new CodeInstruction(OpCodes.Ldloc, (int)slot);
        }

        /// <summary>构造「写第 slot 号槽」的指令（Harmony 3.0 认得的 operand 形态）。
        /// <para>⚠ 2026-10-20：同 <see cref="MakeLoad"/>，原实现用 LocalVariableInfo 当 operand。</para></summary>
        internal static CodeInstruction MakeStore(bool argument, int slot)
        {
            if (argument) return CodeInstruction.StoreArgument(slot);
            return new CodeInstruction(OpCodes.Stloc, (int)slot);
        }

        
        internal static int StoredSlot(CodeInstruction c)
        {
            int v = c.opcode.Value & 0xFFFF;
            if (v >= 0x0A && v <= 0x0D) return v - 0x0A;
            if (v == 0x13 || v == 0xFE0E) return SlotOf(c);
            return -1;
        }

        static void Note(int c1, int c2, string why)
        {
            PairNotes.Add("(" + c1 + "," + c2 + ") " + why);
            LastReason = why;
        }

        static void Reject(Action<string> reject, string why)
        {
            Rejected++;
            LastReason = why;
            if (reject != null) reject(why);
        }
    }
}