
//   重跑原版（防已遍历 cell 的 processor 副作用重复执行）；Push 改返回 bool，溢出未入栈时回原版且不弹外层。
// G8066 · Verse.FloodFiller 三个便捷 FloodFill 重载的 DisplayClass+Func 委托分配 →
//   Prefix 全替代 + Bind 期一次性缓存的静态 Func<IntVec3,int,bool> + [ThreadStatic] 栈 save/restore，
//   行为等价消除每次调用的 2 个堆分配（1 display class + 1 委托）。

//   成本主体：三便捷重载层层把 processor 包装成捕获委托，每次新增 1-2 个委托+闭包堆分配。
//   该分配发生在方法体内，属于横切热路径上的方法内分配问题。
//



//   ⇒ Prefix return true（执行原版 IL，NOP 降级）；已转调核心后异常原样上抛绝不重跑。Validate 只做锚点静态校验、绝不引用运行时 State、
//   不加 Gate 版本/代际前置。本文件不含任何预计提升百分比数字。
//

// 成本事实：三个便捷 FloodFill 重载层层把 processor 包装成捕获委托，每次新增 1-2 个委托+闭包堆分配。
//   同一包装模式在三个重载中重复出现，调用面覆盖可达性判定/房间扩散/寻物/spawn 点搜索等高频路径。
// ⇒ 单一成本主体完整落在三个便捷重载方法体内，无部分覆盖。


//   机制事实：前两个便捷重载用匿名方法捕获外层 processor 参数，第三个重载用 lambda 转发后再被前者的匿名方法二次捕获；
//   任何走便捷重载的调用每次都新增 1-2 个委托+闭包堆分配，属横切热路径分配模式问题。











//                                                     ← 成本② 包装委托堆分配



//     三重载逐指令 IL 字节（当前构建实读）：
//       14227: 73 93050106 0a 06 05 7d b4ac0004 02 03 04 06 fe06 94050106 73 061d000a 0e04 0e05 0e06 28 96370006 2a
//       14228: 73 95050106 0a 06 05 7d b5ac0004 02 03 04 06 fe06 96050106 73 061d000a 0e04 0e05 0e06 28 96370006 2a
//       14229: 73 97050106 0a 06 05 7d b6ac0004 02 03 04 06 fe06 98050106 73 061d000a 0e04 0e05 0e06 28 96370006 2a






//                                                 ⇒ (c,i)=>processor(c)  （返回 processor 结果）
//     ⇒ 三重载成本主体同构（同一 DisplayClass+Func 包装模式），全覆盖 3/3。

//       不存入任何字段、不跨调用持有 ⇒ 缓存静态 Func 无生命周期悬垂风险（只在同一 FloodFill 调用内被 Invoke）。

//       无任何 label/分支需保留；本补丁不改任何指令（Prefix 全替代），零 RemoveAt、零 opcode/operand 改写。
//   [5] byref 核查：核心转发用开放式委托 Action<FloodFiller,IntVec3,Predicate<IntVec3>,
//       Func<IntVec3,int,bool>,int,bool,IEnumerable<IntVec3>>，7 参全引用/值类型按栈序，无 out/ref/byref；
//       缓存 Func/Action 参数亦无 byref ⇒ 无 JIT InvalidProgramException 风险。

// 三、机制（Prefix 全替代，非跨调用缓存集合/非代际键；G8004/G8012/G8022/G8041/G8052 全规避）：
//   便捷重载无写副作用（仅包装 processor 后转发核心重载，核心重载自身写 working/visited 等由 Prefix 转发时照常发生），
//   故可安全用 Prefix 返回 false 跳过原体，避免「跳体漏副作用」。
//   每调用流程：Prefix 把 processor 压入 [ThreadStatic] 栈（预分配 object[64]，零堆分配）→ 调缓存开放式委托
//   sCore 转发到核心重载 → finally 弹栈（重入/异常安全）→ return false 跳原体。
//   核心重载 Invoke 的缓存 Func 从线程栈顶读当前 processor 并复述原谓词语义（Action→false / Func→结果）。
//   缓存 Func 与 sCore 在 Bind 期一次性创建，之后每调用零委托/display/闭包分配。
//   负对照/降级：Validate 形态漂移 ⇒ Gate Block 不安装；Prefix 未转调核心前失败 return true（执行原版），已转调后异常原样上抛。


//   分配发生在方法体内，是横切热路径上的分配模式问题，成本主体明确。



// 五、覆盖度：唯一成本主体（三便捷重载内 DisplayClass+Func
//   包装分配）唯一且完整落在三个便捷重载体内并被 3/3 Prefix 全替代消除，1/1 成本主体、3/3 重载全覆盖，
//   无部分覆盖（G8039/G8049 已规避）。

// 六、安全阀 / 行为差异面：


//   Gate Block，永不安装。Prefix 的 State.Blocked/非 Active/解析失败/未转调前溢出 return true（执行原版）；
//   已转调核心后异常原样上抛绝不重跑，catch 绝不 return false。缓存 Func 的 Invoke 抛错按原谓词原样上抛（不吞、不伪造），finally 保证弹栈。
//   ⚠ 行为边界：原版每次新建 display+Func 捕获当次 processor；新版用线程静态栈传递 processor（save/restore
//   重入安全），单线程 Unity 主线程语义等价。核心重载只在该调用内同步 Invoke 委托，无跨调用持有，
//   故共享缓存 Func 不产生可见差异。极端边界：若 processor 的 Invoke 回调中再次调用便捷重载（不同实例），
//   栈式 save/restore 正确嵌套，优于原版捕获式（无串位）。不改变核心 BFS 任何逻辑。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8066", "FloodFiller 三便捷 FloodFill 重载的 DisplayClass+Func 委托分配 → Prefix 全替代缓存静态 Func+线程栈 save/restore 行为等价消除", 2, HostGen.V17)]
    public static class G8066
    {
        public static ModuleState State;
        public const string ContractId = "G8066.D13.1.floodfill-convenience-cached-delegate.v1";

        // 安全阀：仅当 1.7 实测形态逐字成立才安装；漂移/未转调前失败 ⇒ Prefix return true，已转调核心后异常原样上抛。
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
        public const string ContractDescription =
            "安全阀：仅当三便捷重载 codeSize=40/实例 void(6参)/Assembly-CSharp.dll/首 newobj(0x73) 末 ret(0x2A)/" +
            "结构计数 newobj2 call1 stfld1 ldftn(FE06)1 分支字节0 + 核心重载 codeSize815 + 负对照不存在 逐字成立才安装；" +
            "漂移/匹配不齐/解析失败一律 Prefix return true（执行原版 IL）；已转调核心 FloodFill 后异常原样上抛绝不重跑。Validate 只做锚点静态校验、绝不检查 State、不加 Gate。" +
            "消除成本主体：三便捷 FloodFill 重载体内 newobj DisplayClass + " +
            "ldftn <FloodFill>b__0 + newobj Func<IntVec3,int,bool> 的每次 2 个堆分配。" +
            "机制=Prefix 全替代（便捷重载无写副作用）+ Bind 期一次性缓存静态 Func + [ThreadStatic] 栈 save/restore 转发核心重载，" +
            "谓词语义 Action→false / Func→结果 逐字复述，零逐调用委托/display/闭包。非缓存集合，规避 G8004/G8012/G8022。" +
            "按成本本体 1/1 成本主体、3/3 重载全覆盖。" +
            "字节锚用 OpCodes.*.Value 实测字节值，GetILAsByteArray 与真加载同路径。" +
            "不含任何预计提升百分比数字。";

        // opcode 字节名经 OpCodes 实测（不硬编码猜值）。
        private static readonly byte OP_NEWOBJ = (byte)OpCodes.Newobj.Value;   
        private static readonly byte OP_RET = (byte)OpCodes.Ret.Value;         
        private static readonly byte OP_CALL = (byte)OpCodes.Call.Value;       
        private static readonly byte OP_STFLD = (byte)OpCodes.Stfld.Value;     

        private const int ConvCodeSize = 40;
        private const int CoreCodeSize = 815;
        private const string SyntheticCheck = "FloodFill_G8066_SYNTHETIC_zzz";

        private static Type tFlood;
        private static Type tIntVec3;
        private static Type tPredicate;      // Predicate<IntVec3>
        private static Type tAction1;        // Action<IntVec3>
        private static Type tAction2;        // Action<IntVec3,int>
        private static Type tFuncBool;       // Func<IntVec3,bool>
        private static Type tFuncWrap;       // Func<IntVec3,int,bool>
        private static MethodInfo mConv1, mConv2, mConv3, mCore;
        private static Delegate sCore;       // Action<FloodFiller,IntVec3,Predicate<IntVec3>,Func<IntVec3,int,bool>,int,bool,IEnumerable<IntVec3>>
        private static Func<IntVec3, int, bool> sWrap1, sWrap2, sWrap3;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Prefix/wrap 引用）。
        private static long rewrites, nops, faults, checks;
        // ★ RimLean 特敏探针：Slot=manifest行号(465)，四槽真实分支见 Prefix1/Prefix2/Prefix3。
        private const int Slot = 464;

        // [ThreadStatic] 栈：每线程独立，零堆分配，承载当次 processor（save/restore 重入安全）。
        [ThreadStatic] private static object[] s_stack;
        [ThreadStatic] private static int s_sp;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mConv1 != null) list.Add(mConv1);
            if (mConv2 != null) list.Add(mConv2);
            if (mConv3 != null) list.Add(mConv3);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tFlood = typeof(FloodFiller);
                if (tFlood == null) return;
                tIntVec3 = typeof(IntVec3);
                if (tIntVec3 == null) return;
                tPredicate = typeof(Predicate<>).MakeGenericType(tIntVec3);
                tAction1 = typeof(Action<>).MakeGenericType(tIntVec3);
                tAction2 = typeof(Action<,>).MakeGenericType(tIntVec3, typeof(int));
                tFuncBool = typeof(Func<,>).MakeGenericType(tIntVec3, typeof(bool));
                tFuncWrap = typeof(Func<,,>).MakeGenericType(tIntVec3, typeof(int), typeof(bool));

                // 核心重载：(IntVec3, Predicate<IntVec3>, Func<IntVec3,int,bool>, int, bool, IEnumerable<IntVec3>)
                mCore = AccessTools.Method(tFlood, "FloodFill",
                    new Type[] { tIntVec3, tPredicate, tFuncWrap, typeof(int), typeof(bool), typeof(IEnumerable<IntVec3>) }, null);
                // 三个便捷重载仅第 3 参 processor 类型不同。
                mConv1 = AccessTools.Method(tFlood, "FloodFill",
                    new Type[] { tIntVec3, tPredicate, tAction1, typeof(int), typeof(bool), typeof(IEnumerable<IntVec3>) }, null);
                mConv2 = AccessTools.Method(tFlood, "FloodFill",
                    new Type[] { tIntVec3, tPredicate, tAction2, typeof(int), typeof(bool), typeof(IEnumerable<IntVec3>) }, null);
                mConv3 = AccessTools.Method(tFlood, "FloodFill",
                    new Type[] { tIntVec3, tPredicate, tFuncBool, typeof(int), typeof(bool), typeof(IEnumerable<IntVec3>) }, null);
                if (mCore == null || mConv1 == null || mConv2 == null || mConv3 == null) return;

                // Bind 期一次性创建开放式核心委托（首参=实例，7 参 Action，无 byref/out/ref）。
                sCore = mCore.CreateDelegate(typeof(Action<,,,,,,>).MakeGenericType(
                    tFlood, tIntVec3, tPredicate, tFuncWrap, typeof(int), typeof(bool), typeof(IEnumerable<IntVec3>)), null);

                // Bind 期一次性创建三个包装 Func，谓词语义逐字复述 b__0：
                sWrap1 = delegate (IntVec3 c, int i)
                {
                    object p = Current();
                    if (p is Action<IntVec3> a) { a(c); return false; }
                    return false;
                };
                sWrap2 = delegate (IntVec3 c, int i)
                {
                    object p = Current();
                    if (p is Action<IntVec3, int> a) { a(c, i); return false; }
                    return false;
                };
                sWrap3 = delegate (IntVec3 c, int i)
                {
                    object p = Current();
                    return p is Func<IntVec3, bool> f && f(c);
                };
            }
            catch (Exception)
            {
                mCore = mConv1 = mConv2 = mConv3 = null;
                sCore = null; sWrap1 = sWrap2 = sWrap3 = null;
            }
        }

        private static object Current()
        {
            object[] st = s_stack;
            int sp = s_sp;
            return (st != null && sp > 0 && sp <= st.Length) ? st[sp - 1] : null;
        }

        private static bool Push(object p)
        {
            if (s_stack == null) s_stack = new object[64];       // 一次性分配（首调用），非每调用
            if (s_sp >= s_stack.Length) { faults++; return false; } // 溢出：不入栈，调用方回原版且对应 Pop 跳过
            s_stack[s_sp++] = p;
            return true;
        }

        private static void Pop()
        {
            if (s_sp > 0) s_stack[--s_sp] = null;               // 清引用，避免滞留强引用
        }

        private static void Forward(FloodFiller ff, IntVec3 root, Predicate<IntVec3> predicate,
            Func<IntVec3, int, bool> wrap, int traverseDistance, bool requireReachable, IEnumerable<IntVec3> extraRoots)
        {
            checks++;
            if (sCore == null) return;
            ((Action<FloodFiller, IntVec3, Predicate<IntVec3>, Func<IntVec3, int, bool>, int, bool, IEnumerable<IntVec3>>)sCore)(
                ff, root, predicate, wrap, traverseDistance, requireReachable, extraRoots);
        }

        [HarmonyPrefix]
        private static bool Prefix1(FloodFiller __instance, IntVec3 __0, Predicate<IntVec3> __1, Action<IntVec3> __2,
            int __3, bool __4, IEnumerable<IntVec3> __5)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (Blocked() || sCore == null || sWrap1 == null) { nops++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool pushed = false;
            try
            {
                pushed = Push(__2);
                if (!pushed) { nops++; if (meter) ModuleProbe.Miss(Slot); return true; } // 未转调核心前溢出：回原版安全，不弹外层栈
                Forward(__instance, __0, __1, sWrap1, __3, __4, __5);
            }
            catch (Exception)
            {
                faults++;
                throw; // 已产生部分遍历副作用：原样上抛，绝不 return true 重跑原版（防 processor 重复执行）
            }
            finally { if (pushed) Pop(); }
            rewrites++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        [HarmonyPrefix]
        private static bool Prefix2(FloodFiller __instance, IntVec3 __0, Predicate<IntVec3> __1, Action<IntVec3, int> __2,
            int __3, bool __4, IEnumerable<IntVec3> __5)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (Blocked() || sCore == null || sWrap2 == null) { nops++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool pushed = false;
            try
            {
                pushed = Push(__2);
                if (!pushed) { nops++; if (meter) ModuleProbe.Miss(Slot); return true; } // 未转调核心前溢出：回原版安全，不弹外层栈
                Forward(__instance, __0, __1, sWrap2, __3, __4, __5);
            }
            catch (Exception)
            {
                faults++;
                throw; // 已产生部分遍历副作用：原样上抛，绝不 return true 重跑原版（防 processor 重复执行）
            }
            finally { if (pushed) Pop(); }
            rewrites++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        [HarmonyPrefix]
        private static bool Prefix3(FloodFiller __instance, IntVec3 __0, Predicate<IntVec3> __1, Func<IntVec3, bool> __2,
            int __3, bool __4, IEnumerable<IntVec3> __5)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (Blocked() || sCore == null || sWrap3 == null) { nops++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            bool pushed = false;
            try
            {
                pushed = Push(__2);
                if (!pushed) { nops++; if (meter) ModuleProbe.Miss(Slot); return true; } // 未转调核心前溢出：回原版安全，不弹外层栈
                Forward(__instance, __0, __1, sWrap3, __3, __4, __5);
            }
            catch (Exception)
            {
                faults++;
                throw; // 已产生部分遍历副作用：原样上抛，绝不 return true 重跑原版（防 processor 重复执行）
            }
            finally { if (pushed) Pop(); }
            rewrites++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mConv1 != null) harmony.Patch(mConv1, prefix: new HarmonyMethod(typeof(G8066), nameof(Prefix1)));
                if (mConv2 != null) harmony.Patch(mConv2, prefix: new HarmonyMethod(typeof(G8066), nameof(Prefix2)));
                if (mConv3 != null) harmony.Patch(mConv3, prefix: new HarmonyMethod(typeof(G8066), nameof(Prefix3)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = checks = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        private static int CountSeq(byte[] il, byte a, byte b)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++) if (il[i] == a && il[i + 1] == b) n++;
            return n;
        }

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用，静态调时 State 必为 null）。
                // 与真加载同一路径：AccessTools 解析类型/方法 + GetMethodBody().GetILAsByteArray() 读 IL。
                // 不写死 token 字节锚、不解析编译生成字段名、不加 Gate 版本/代际前置（G8056/57/58 教训）。
                Resolve();
                if (tFlood == null || tIntVec3 == null) return "G8066锚点失败：宿主类型(FloodFiller/IntVec3)缺失";
                if (mCore == null) return "G8066锚点失败：核心重载 FloodFill(Func<IntVec3,int,bool>) 解析不到";
                if (mConv1 == null || mConv2 == null || mConv3 == null) return "G8066锚点失败：便捷重载解析不到";
                if (sCore == null || sWrap1 == null || sWrap2 == null || sWrap3 == null)
                    return "G8066锚点失败：缓存委托/包装 Func 创建失败";

                MethodInfo[] conv = { mConv1, mConv2, mConv3 };
                Type[] procs = { tAction1, tAction2, tFuncBool };
                for (int k = 0; k < 3; k++)
                {
                    MethodInfo mi = conv[k];
                    if (mi.IsStatic || mi.ReturnType != typeof(void))
                        return "G8066锚点失败：便捷重载#" + k + " 不再是实例 void";
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps == null || ps.Length != 6)
                        return "G8066锚点失败：便捷重载#" + k + " 参数数漂移";
                    if (ps[0].ParameterType != tIntVec3 || ps[1].ParameterType != tPredicate
                        || ps[2].ParameterType != procs[k] || ps[3].ParameterType != typeof(int)
                        || ps[4].ParameterType != typeof(bool) || ps[5].ParameterType != typeof(IEnumerable<IntVec3>))
                        return "G8066锚点失败：便捷重载#" + k + " 签名漂移";
                    if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                        return "G8066锚点失败：便捷重载#" + k + " 不在 Assembly-CSharp.dll";

                    int cs = CodeSize(mi);
                    if (cs != ConvCodeSize)
                        return "G8066锚点失败：便捷重载#" + k + " codeSize=" + cs + "，要求 " + ConvCodeSize;
                    byte[] il = mi.GetMethodBody().GetILAsByteArray();
                    if (il == null || il.Length != ConvCodeSize)
                        return "G8066锚点失败：便捷重载#" + k + " IL 长度漂移";
                    if (il[0] != OP_NEWOBJ || il[il.Length - 1] != OP_RET)
                        return "G8066锚点失败：便捷重载#" + k + " 首末字节漂移（要求首 newobj 0x73 末 ret 0x2A）";
                    // 结构计数（与当前构建实读同法做字节扫描，任一漂移 ⇒ Block）。
                    if (CountOp(il, OP_NEWOBJ) != 2 || CountOp(il, OP_CALL) != 1
                        || CountOp(il, OP_STFLD) != 1
                        || CountSeq(il, 0xFE, 0x06) != 1)
                        return "G8066锚点失败：便捷重载#" + k + " 结构计数漂移（newobj2/call1/stfld1/ldftn1）";
                    
                    int branches = CountOp(il, 0x2B) + CountOp(il, 0x2C) + CountOp(il, 0x2D)
                                 + CountOp(il, 0x2E) + CountOp(il, 0x38) + CountOp(il, 0x39);
                    if (branches != 0)
                        return "G8066锚点失败：便捷重载#" + k + " 出现分支字节（结构漂移）";
                }

                MethodInfo core = mCore;
                if (core.IsStatic || core.ReturnType != typeof(void)) return "G8066锚点失败：核心重载不再是实例 void";
                if (core.Module == null || core.Module.Name != "Assembly-CSharp.dll")
                    return "G8066锚点失败：核心重载不在 Assembly-CSharp.dll";
                if (CodeSize(core) != CoreCodeSize)
                    return "G8066锚点失败：核心重载 codeSize=" + CodeSize(core) + "，要求 " + CoreCodeSize;

                if (AccessTools.Method(tFlood, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8066锚点失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8066锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name); }
        }

        public static string Report()
        {
            return "G8066 改写=" + rewrites + "｜未改=" + nops + "｜转调检查=" + checks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "G8066 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }
    }
}

// Id: G8066
// ContractId: G8066.D13.1.floodfill-convenience-cached-delegate.v1
// Bind: RimLean.G8066.Bind(ModuleState)
// Targets: RimLean.G8066.Targets() / [HarmonyTargetMethods]




// Prefix: Prefix1/Prefix2/Prefix3 —— 便捷重载无写副作用，Prefix 全替代：processor 压 [ThreadStatic] 栈 →
//   缓存开放式委托 sCore 转发核心重载 → finally 弹栈 → return false 跳原体；漂移/异常 return true 执行原版。
// Cache: sCore=Bind 期开放式委托 Action<FloodFiller,IntVec3,Predicate,Func,int,bool,IEnumerable>；
//   sWrap1/2/3=Bind 期缓存 Func<IntVec3,int,bool>，逐字复述 b__0（Action→false / Func→结果）；
//   [ThreadStatic] object[64] 栈 save/restore 重入安全，零逐调用委托/display/闭包分配，无 byref/out/ref。
// Validate: 形态锚(GetILAsByteArray 同路径) —— 三便捷重载 codeSize40/实例 void(6参)/Assembly-CSharp.dll/

//   负对照；opcode 字节用 OpCodes.*.Value 实测；漂移返回非 null 自 Block；不写死 token/不解析编译字段名/
//   不加 Gate 前置/绝不查 State（G8056-58/G8016 规避）。
// 成本主体单一且分配发生在方法体内，三个便捷重载均被 Prefix 全替代覆盖。
