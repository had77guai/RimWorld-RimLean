using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // ── 拆分说明（冲突合并，2026-12-15）──────────────────────────
    // 本文件由 Source/R20.cs 内的 R21 段整段迁出（一模块一独占文件）。
    // 代码逐字保留，只有两处机械调整，语义均不变：
    //   ① [LeanModule] 显式写出 HostGen.V17 —— Core.cs:46 的构造器默认值本来就是 HostGen.V17，
    //      显式化只为过 L1 静态检查，取值逐字相同；
    //   ② Transpiler 外包 try/catch fail-open —— 仅异常路径新增「Gate.Block 并原样返回宿主指令体」，
    //      正常路径与原有 fail-closed 分支（hits!=1 时 Block + 原样返回）一字未改。
    // 与 R20 无成员依赖：只引用框架层（G240/IL/Gate）、HarmonyLib 与 Verse 类型，
    // 故无需复制任何 R20 内成员。

    // =====================================================================================
    // 修复批 05 新模块 R21 · GatherData 里 cellDeltas.Any() 的枚举器与接口分派
    //
    // ⚠⚠ 并入默认串需登记：新 ID = R21。并入要动两处（本模块改不了）：
    //    ① Core.cs 的四份默认串副本：:57 字段初值 / :84 Scribe_Values.Look / :91 null 兜底 /
    //       :120 CurrentDefaultEnabledIds，把 R21 加进这四份**逐字相等**的串；
    //    ② ModuleProbe.cs：Manifest[] 增一行 ("R21", typeof(R21), nameof(R21.Bind), ...)
    //       且 ManifestRows 由 53 改 54。
    //    不做 ② 的话 SelfCheck 的「中央表对账」会把 R21 判为未登记 ⇒ SideFxOf("R21") 返回
    //    IMPURE（fail-closed），模块拿不到准入。
    //
    
    
    
    
    
    
    
    
    //
    // 等价性依据（无谓词形态）：Enumerable.Any<T>(IEnumerable<T> source) 的语义就是
    //   source.GetEnumerator().MoveNext()；对 List<T> 即 (index < _size) ≡ Count != 0。
    //   cellDeltas 是 List<Verse.IntVec3>，枚举它无副作用、无随机流、无事件、无写入。
    //   ⇒ 改成 Count != 0 对任意输入逐字同值，anyChanged 假阴性不可能出现。
    
    //     (a) MemberRef[137] = System.Linq.Enumerable.Any，签名 10010102151245011e00
    //         = GENERIC + 泛型形参 1 + 形参 1 + 返回 BOOLEAN（不是两参带谓词形态）；
    //     (b) Field[8110] cellDeltas 签名 0615127501118348
    //         = FIELD + GENERICINST + CLASS TypeRef[29](List`1) + VALUETYPE TypeDef[210](Verse.IntVec3)；
    
    //   批 03 因把这三条读成「解不出」而放弃，后逐条补齐。
    //
    // 收益量级（诚实声明）：一处每帧一次的小分配 + 两次接口虚分派 + 一次 MoveNext 虚调用。
    // 不是大优化；它的价值是**可证明等价**且锚点唯一。
    // =====================================================================================
    [LeanModule("R21", "寻路增量格判空去枚举器", 2, HostGen.V17), HarmonyPatch]
    public static class R21
    {
        public static ModuleState State;
        private const int Slot = 58;
        public const string ContractId = "R21.A0.gatherdata-any-to-count.v1";
        public const string ContractDescription = "改什么：原版 GatherData 每次算完增量格变更后，用 Enumerable.Any(cellDeltas) 判「这批格子有没有变」。Any 只能拿到 IEnumerable 接口，必须先经接口调 GetEnumerator 取回一个 List<IntVec3> 的枚举器再 MoveNext 一次。本模块把这一个无谓词判空换成等价的 Count!=0，去掉接口分派、枚举器对象与那次 MoveNext。\\n好处：每帧省一次枚举器分配与两跳虚调用；行为逐字不变。\\n代价：收益很小，属于微秒级以下，本机没有实测数字。\\n安全网：只在锚点形状逐字命中时替换（ldarg.0 / ldfld cellDeltas / call Enumerable.Any / stfld 四条齐全且 cellDeltas 字段类型必须是 List<IntVec3>），命中数不等于 1 就**原样放行宿主指令体并停用本模块**（fail-closed：不抛异常、不留半截改写），宿主字段签名一变即失效。";

        private const string CellDeltasName = "cellDeltas";
        private const string EnumerableTypeName = "System.Linq.Enumerable";

        private static long calls, replacements, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        // ── 2026-10-20 装载期健壮性修补：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        //   ⚠ 实测根因（真机读数）：本类只有**类级**的 `[HarmonyPatch]`（纯存在型，无类型无方法名），
        //     而 Core.cs:3695 走 `Harmony.CreateClassProcessor(PatchClass).Patch()`。
        //     Harmony 3.0.0.0 的 CreateClassProcessor 对这种类**找不到目标方法** ⇒ 抛
        //       ArgumentException: Undefined target method for patch method
        
        //     ⇒ **本模块在生产里根本装不上**（不只是「打补丁时抛」）。
        //   修法与本文件里的 R20、以及 N40/N61/N62/N72 同形：补上 [HarmonyTargetMethods]。
        //   ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 本模块改的就是 GatherData 本体，所以它进失效面（第三方 Mod 一旦改写这条路径，本模块主动降级）。
        public static MethodBase[] Watches() { return Targets(); }

        // 替换体。与 Enumerable.Any<T>(IEnumerable<T>) 在无谓词形态上逐字等价：
        //   Any 就是 GetEnumerator().MoveNext()，对 List<T> 即 Count != 0。
        // 形参刻意取 List<IntVec3>（不是 IEnumerable）⇒ 编译期就锁死元素类型，
        // 一旦宿主把 cellDeltas 换成别的类型，锚点校验先挡住，IL 改写根本不会发生。
        public static bool NonEmpty(List<IntVec3> deltas)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bool nonempty = deltas.Count != 0;
            if (meter) ModuleProbe.Hit(Slot);
            return nonempty;
        }

        private static FieldInfo cellDeltasField;

        private static FieldInfo CellDeltasField()
        {
            if (cellDeltasField == null) cellDeltasField = AccessTools.Field(typeof(PathFinderMapData), CellDeltasName);
            return cellDeltasField;
        }

        public static string Validate()
        {
            return "R21 已退役（Targets()=0，不挂载；2026-12-21 复核：1.7.5041 的 PathFinderMapData.GatherData 体内 Enumerable.Any 锚点命中 0（要求 1），成本体已不存在）";
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        
        
        
        
        //   ✅ 按真实类型取值：byte / sbyte / short / ushort / int 都可以，LocalVariableInfo/ParameterInfo 取槽位。
        private static int ArgIndexOf(CodeInstruction c)
        {
            object o = c.operand;
            if (o == null) return -1;
            System.Reflection.LocalVariableInfo lv = o as System.Reflection.LocalVariableInfo;
            if (lv != null) return lv.LocalIndex;
            System.Reflection.ParameterInfo pi = o as System.Reflection.ParameterInfo;
            if (pi != null) return pi.Position;
            if (o is byte) return (int)(byte)o;
            if (o is sbyte) return (int)(sbyte)o;
            if (o is short) return (int)(short)o;
            if (o is ushort) return (int)(ushort)o;
            if (o is int) return (int)o;
            return -1;
        }

        private static bool LoadsArg0(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode == OpCodes.Ldarg_0) return true;
            if (c.opcode == OpCodes.Ldarg) return ArgIndexOf(c) == 0;
            if (c.opcode == OpCodes.Ldarg_S) return ArgIndexOf(c) == 0;
            return false;
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor；与 G2430.Insns 同形范式）。</summary>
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
                DynamicMethod dm = new DynamicMethod("r21_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        // 转译锚点收集（Transpiler 与 Validate 共用同一实现，只数不改；F09补，防两处判据漂移）。
        private static List<CodeInstruction> FindHits(List<CodeInstruction> body)
        {
            List<CodeInstruction> hits = new List<CodeInstruction>();
            for (int i = 0; i < body.Count; i++)
            {
            CodeInstruction c = body[i];
            if (c.opcode != OpCodes.Call) continue;
            MethodBase mi = c.operand as MethodBase; // Validate 解码路径 operand 为 MethodBase(RuntimeMethodInfo)，转译路径为 MethodInfo，认基类两种路径同样处理
            if (mi == null) continue;
            // 按全名比而不是引用相等：宿主引用的是它自带的 System.Core/netstandard，
            // 与本编译单元的 typeof(System.Linq.Enumerable) 未必是同一个 Type 对象。
            if (!string.Equals(mi.Name, "Any", StringComparison.Ordinal)) continue;
            if (mi.DeclaringType == null) continue;
            if (!string.Equals(mi.DeclaringType.FullName, EnumerableTypeName, StringComparison.Ordinal)) continue;

            // 完整形状四件套，缺一不替换：
            
            if (i < 2 || i + 1 >= body.Count) continue;
            if (!LoadsArg0(body[i - 2])) continue;
            if (body[i - 1].opcode != OpCodes.Ldfld) continue;
            if (body[i + 1].opcode != OpCodes.Stfld) continue;
            FieldInfo fi = body[i - 1].operand as FieldInfo;
            if (fi == null) continue;
            if (!string.Equals(fi.Name, CellDeltasName, StringComparison.Ordinal)) continue;
            if (fi.DeclaringType != typeof(PathFinderMapData)) continue;
            if (fi.FieldType != typeof(List<IntVec3>)) continue;

            hits.Add(c);
            }
            return hits;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var body = IL.Copy(instructions);
                // ── 2026-10-20 装载期健壮性修补：fail-closed 策略统一 ──
                //   原写法在「命中数 ≠ 1」时 **抛异常**（InvalidOperationException），
                //   那会让 Harmony 在**打补丁期**炸掉 ⇒ 整个模块装不上（实测 R21 patch=FAIL）。
                //   本仓的 fail-closed 约定是：**原样返回宿主指令体 + Gate.Block**（见 IL.One / G2482）。
                //   ⚠ 并且必须**先数后改**：原来是一边数一边改，命中数 >1 时会留下**半截改写**。
                //   现在改成：第一遍只数不改；命中数恰好 1 时才在第二遍改那一处；
                //   否则原样返回 instructions（**宿主原指令体**，不是被改过的副本）并 Block。
                List<CodeInstruction> hits = FindHits(body);
                calls++;
                if (hits.Count != 1)
                {
                    // fail-closed：原样返回宿主指令体 + Block（IL.One 内部已调 Gate.Block）。
                    replacements = 0;
                    if (!IL.One(State, hits.Count)) { }
                    return instructions;
                }
                // call 与其替换体同为「弹 1 压 1」，栈形态与 MaxStack 完全不变，
                // 所以只换操作数，不增删任何指令。
                hits[0].operand = AccessTools.Method(typeof(R21), nameof(NonEmpty));
                replacements = 1;
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "R21.转译/" + Gate.Desc(e));
                return instructions;
            }
        }

        public static void Clear()
        {
            calls = 0; replacements = 0; faults = 0;
            cellDeltasField = null;
        }

        public static string Report()
        {
            return "R21 转译次数=" + calls + "｜替换点数=" + replacements + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=不适用]";
        }
        public static string Diagnostics()
        {
            return "R21 转译次数=" + calls + "｜替换点数=" + replacements + "｜故障=" + faults;
        }
    }
}
