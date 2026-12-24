using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G3588 · Verse.GenClosest.ClosestThing_Global_Reachable 内嵌的两个
    //       debug 计数器（debug_scanCount / debug_changeCount）在**每候选热循环**里
    //       无条件自增 —— 本模块把这两处**死写**删掉。
    //
    
    
    //
    // ── 1.7 实读 IL（2026-10-25 逐指令实读并解码方法体）
    //    取证方式：IL 逐指令转储 + 方法体解码。
    
    //    范围：GenClosest 与全程序集。
    
    //
    
    
    
    
    //
    //   METHOD Verse.GenClosest::<ClosestThing_Global_Reachable>g__Process|6_0(Thing, DC&)
    
    
    
    
    //     位置：在 Thing!=null && Thing.Spawned 两个早退之后、**距离剪枝之前** ⇒ 每候选必走。
    //
    //   METHOD Verse.GenClosest::<ClosestThing_Global_Reachable>g__ValidateThing|6_1(Thing,f32,DC&)
    
    
    
    
    //
    //   ★★ **穷举「无读取方」**（把 Verse.GenClosest 全部 10 个方法一次性转储后
    //      逐行检索，全文只有上面这 6 处提到 debug_scanCount/debug_changeCount）：
    
    
    
    
    
    
    
    //      ⇒ 原始报告的描述「无条件自增、无任何读取方」在 1.7 **逐字成立**。
    //
    // ── 本模块的做法（等价性论证）──
    //   这两处自增的**结果**在程序里没有任何读取方 ⇒ 删除它们**不可能改变任何可观察行为**：
    //   · 不改控制流（自增前后都没有分支依赖该值）；
    //   · 不改返回值（bestThing / bestPrio / closestDistSquared 的写回顺序完全不动）；
    //   · 不改任何字段的最终值（这两个字段的最终值本来就无人读）；
    
    //   ⇒ 行为差异面 = **零**。
    //
    // ── 为什么是 transpiler 而不是 prefix/postfix ──
    //   自增语句在**编译器生成的局部函数** g__Process|6_0 / g__ValidateThing|6_1 的方法体内，
    //   prefix/postfix 只能改变返回值、不能阻止体内这 8 条指令执行 ⇒ 只有 IL 级改写能删掉它。
    //   ⚠ 局部函数名带闭包序号（|6_0 / |6_1）：那部分**不稳定**。本模块因此**不用全名硬编**，
    //   而是按**前缀** `<ClosestThing_Global_Reachable>g__Process|` /
    //   `<ClosestThing_Global_Reachable>g__ValidateThing|` 定位（前半段来自**源码方法名**，
    //   稳定），并要求匹配数**恰为 1**；匹配不到或匹配到多个 ⇒ Validate() 报错 ⇒ **模块 Block 自己**。
    //   display class 的类型与两个计数字段**不硬编**，而是从被定位到的局部函数的
    //   **第 2 个形参类型**（`<>c__DisplayClass6_0&` 的元素类型）现场取出 ⇒ 闭包序号漂移也不受影响。
    //
    // ── 锚点判据（全部可失败）──
    //   ① 前缀匹配：GenClosest 内 `<ClosestThing_Global_Reachable>g__Process|` 命中数 = 1；
    //      `<ClosestThing_Global_Reachable>g__ValidateThing|` 命中数 = 1。≠1 ⇒ Block。
    //   ② codeSize 指纹：g__Process|6_0 = 173、g__ValidateThing|6_1 = 170、ClosestThing_Global_Reachable = 372。
    
    //   ③ 调用指纹：g__Process|6_0 内 get_Spawned=1 / get_PositionHeld=1 /
    //      g__ValidateThing|6_1=2 / get_HaulSourceEnabled=1 / GetDirectlyHeldThings=1；
    //      g__ValidateThing|6_1 内 Reachability::CanReach=1 / Predicate::Invoke=1 /
    //      Func::Invoke=1 / Mathf::Approximately=1。任一不符 ⇒ Block。
    //   ④ ★**无读取方穷举**：把 GenClosest **及其全部嵌套类型**的每个方法体解开，
    
    
    //      任何**别处**出现读取 ⇒ 「无读取方」前提失效 ⇒ **删除会改行为** ⇒ Block。
    //      （读不出方法体 ⇒ 判据不可证 ⇒ 也 Block。）
    
    
    //
    // ── 行为风险 = **零** ──
    //   无 IL 语义改写（只删无人读的死写）、无控制流改写、无字段最终值变化、
    //   无事件订阅、无静态状态、无 RNG 消耗。唯一副作用是那 8 条（+6 条）指令不再执行。
    // =====================================================================
    [LeanModule("G3588", "ClosestThing_Global_Reachable：删掉两个无人读取的 debug 计数器热循环死写", 2, HostGen.V17)]
    public static class G3588
    {
        public static ModuleState State;

        public const string ContractId = "G3588.D2.4.closest-thing-global-reachable-dead-debug-counters.v1";

        public static string ContractDescription =
            "本模块消除 Verse.GenClosest.ClosestThing_Global_Reachable 中的残留开销：\n" +
            "  「ClosestThing_Global_Reachable 内嵌 debug_scanCount/debug_changeCount 两个局部计数器在\n" +
            "   Process/ValidateThing 热循环中无条件自增（无条件编译、无读取方），属发布版残留开销。」\n" +
            "★ 消除。1.7 实读证据（2026-10-25 实测）\n" +
            "  · g__Process|6_0（codeSize=173 / insns=77）指令序列 = ldarg.1 / ldfld debug_scanCount /\n" +
            "    stloc.1 / ldarg.1 / ldloc.1 / ldc.i4.1 / add / stfld debug_scanCount —— **无分支守卫**（无条件自增）；\n" +
            "  · g__ValidateThing|6_1（codeSize=170 / insns=67）指令序列 = 同形的 debug_changeCount 自增；\n" +
            "  · **穷举 Verse.GenClosest 全部 10 个方法**：全文只有这 6 处提到这两个计数器，两个 ldfld 各自喂紧邻的\n" +
            "    stfld（load-add-store 自环）⇒ 两个字段**只写不读** ⇒ 「无任何读取方」逐字成立。\n" +
            "★ 机制：transpiler 把这两处 8 条/6 条指令的 load-add-store **死写**整段删除。\n" +
            "★ 行为差异面 = **零**：删掉的是无人读取的字段写入，不改控制流、不改返回值、不改任何字段的最终值、\n" +
            "  不改调用顺序、不动任何 call。\n" +
            "★ 安全阀：闭包序号（|6_0 / |6_1）**不硬编** —— 补丁目标按**源码方法名派生**的前缀定位并要求命中数恰为 1；\n" +
            "  display class 类型与两个计数字段从被定位到的局部函数的形参类型现场取出；\n" +
            "  Validate 另断言 codeSize 指纹（173 / 170 / 372）、调用指纹、以及**「无读取方」的穷举判据**\n" +
            "  （GenClosest 及其全部嵌套类型的每个方法体都被解开逐个查；读不出方法体 ⇒ 判据不可证 ⇒ Block）；\n" +
            "  转译器自身形态不符 ⇒ fail-closed 原样放行，不注入半成品指令流。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G3588.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针：纯 Transpiler 安装期删死写，无运行时回调（改写后宿主本体自跑） ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        private static long applied, removed, faults;
        private static string targetsFault;

        // ── 1.7 实测指纹（2026-10-25 逐指令实读并解码方法体）──
        private const int ProcessCodeSize = 173;   // g__Process|6_0
        private const int ValidateCodeSize = 170;  // g__ValidateThing|6_1
        private const int OwnerCodeSize = 372;     // ClosestThing_Global_Reachable
        private const string ProcessPrefix = "<ClosestThing_Global_Reachable>g__Process|";
        private const string ValidatePrefix = "<ClosestThing_Global_Reachable>g__ValidateThing|";

        // ── 解析出来的补丁目标与锚点 ──
        private static Type tGenClosest;
        private static MethodInfo mOwner;      // ClosestThing_Global_Reachable
        private static MethodInfo mProcess;    // g__Process|6_0
        private static MethodInfo mValidate;   // g__ValidateThing|6_1
        private static Type tDisplay;          // <>c__DisplayClass6_0
        private static FieldInfo fScan;        // debug_scanCount
        private static FieldInfo fChange;      // debug_changeCount

        public static MethodBase[] Targets()
        {
            targetsFault = null;
            try
            {
                Resolve();
                if (mProcess == null || mValidate == null) return new MethodBase[0];
                return new MethodBase[] { mProcess, mValidate };
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                return new MethodBase[0];
            }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            var src = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (mProcess == null || mValidate == null) return src;

                
                int at = -1; FieldInfo field = null;
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Ldfld) continue;
                    var fi = src[i].operand as FieldInfo;
                    if (fi == null) continue;
                    if (!ReferenceEquals(fi, fScan) && !ReferenceEquals(fi, fChange)) continue;
                    if (at >= 0) { faults++; return src; }   // 多于一处 ⇒ 形态不明 ⇒ fail-closed
                    at = i; field = fi;
                }
                if (at < 0) { faults++; return src; }

                
                if (at < 1 || at + 6 >= src.Count) { faults++; return src; }
                if (!IsLoadArg(src[at - 1]) || !IsStoreLocal(src[at + 1]) || !IsLoadArg(src[at + 2])
                    || !IsLoadLocal(src[at + 3])
                    || src[at + 4].opcode != OpCodes.Ldc_I4_1 || src[at + 5].opcode != OpCodes.Add
                    || src[at + 6].opcode != OpCodes.Stfld || !ReferenceEquals(src[at + 6].operand, field))
                { faults++; return src; }
                if (ArgIndex(src[at - 1]) != ArgIndex(src[at + 2])) { faults++; return src; }
                if (LocalIndex(src[at + 1]) != LocalIndex(src[at + 3])) { faults++; return src; }

                // ⚠ 2026-11-23 修正（Harmony 3.0 真程序集实测：挂载即抛异常）：
                //   原写法用 continue 把这一整段（8 条）**裸删**了。
                
                
                //   快路径，跳过来就得落到这段死写的第一条）。
                //   裸删 ⇒ 标签跟着指令一起消失 ⇒ Harmony 3 拒绝发射整个补丁：
                
                //   ⇒ 删之前先把这 8 条身上可能有的 label 全部收齐，挂到一条**替身 nop** 上，
                //     替身放在被删块原来的第一条位置 ⇒ 分支落点的**位置**逐字不变；
                //     而这段死写本来就无人读取（见文件头「无读取方穷举」）⇒ 跳不跳它都不改变任何可观察行为。
                List<Label> carried = new List<Label>();
                for (int k = at - 1; k <= at + 6; k++)
                {
                    if (src[k].labels == null) continue;
                    for (int m = 0; m < src[k].labels.Count; m++)
                    {
                        Label l = src[k].labels[m];
                        if (!carried.Contains(l)) carried.Add(l);
                    }
                }
                List<ExceptionBlock> carriedBlocks = new List<ExceptionBlock>();
                for (int k = at - 1; k <= at + 6; k++)
                {
                    if (src[k].blocks == null) continue;
                    for (int m = 0; m < src[k].blocks.Count; m++)
                    {
                        ExceptionBlock b = src[k].blocks[m];
                        if (!carriedBlocks.Contains(b)) carriedBlocks.Add(b);
                    }
                }
                CodeInstruction placeholder = new CodeInstruction(OpCodes.Nop);
                for (int m = 0; m < carried.Count; m++)
                    if (!placeholder.labels.Contains(carried[m])) placeholder.labels.Add(carried[m]);
                for (int m = 0; m < carriedBlocks.Count; m++)
                    if (!placeholder.blocks.Contains(carriedBlocks[m])) placeholder.blocks.Add(carriedBlocks[m]);

                var outList = new List<CodeInstruction>(src.Count - 7);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == at - 1) { outList.Add(placeholder); continue; }   // ← 替身 nop 顶在被删块原来的位置
                    if (i >= at - 1 && i <= at + 6) continue;                  // ← 删掉这一段死写
                    outList.Add(src[i]);
                }
                applied++; removed++;
                return outList;
            }
            catch (Exception)
            {
                faults++;                       // fail-closed：原样放行，不注入半成品指令流
                return src;
            }
        }

        // ── 锚点判据 ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G3588要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G3588宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Resolve();
            if (tGenClosest == null) return "G3588原 Verse.GenClosest 类型缺失";
            if (mOwner == null) return "G3588原 ClosestThing_Global_Reachable 缺失";
            if (mProcess == null) return "G3588原 " + ProcessPrefix + "* 匹配数≠1（局部函数改名/序号漂移）";
            if (mValidate == null) return "G3588原 " + ValidatePrefix + "* 匹配数≠1（局部函数改名/序号漂移）";
            if (tDisplay == null) return "G3588原 display class 类型解析失败（局部函数第 2 形参不是 byref 引用类型）";
            if (fScan == null) return "G3588原 display class 上 debug_scanCount 字段缺失";
            if (fChange == null) return "G3588原 display class 上 debug_changeCount 字段缺失";
            if (fScan.FieldType != typeof(int) || fChange.FieldType != typeof(int))
                return "G3588原 debug 计数器类型不是 int（形态已变）";
            if (!ReferenceEquals(fScan.DeclaringType, tDisplay) || !ReferenceEquals(fChange.DeclaringType, tDisplay))
                return "G3588原 debug 计数器不在 display class 上（形态已变）";

            // ① codeSize 指纹（1.7 实测；IL 字节数，与解码器无关）
            int csP = CodeSize(mProcess), csV = CodeSize(mValidate), csO = CodeSize(mOwner);
            if (csP != ProcessCodeSize)
                return "G3588锚点：g__Process|6_0 codeSize=" + csP + "，要求 " + ProcessCodeSize;
            if (csV != ValidateCodeSize)
                return "G3588锚点：g__ValidateThing|6_1 codeSize=" + csV + "，要求 " + ValidateCodeSize;
            if (csO != OwnerCodeSize)
                return "G3588锚点：ClosestThing_Global_Reachable codeSize=" + csO + "，要求 " + OwnerCodeSize;

            // ② 调用指纹（1.7 实读逐条对上）
            if (CountCall(mProcess, "get_Spawned", "Verse.Thing") != 1)
                return "G3588锚点：g__Process|6_0 的 Thing::get_Spawned 次数≠1";
            if (CountCall(mProcess, "get_PositionHeld", "Verse.Thing") != 1)
                return "G3588锚点：g__Process|6_0 的 Thing::get_PositionHeld 次数≠1";
            if (CountCallTo(mProcess, mValidate) != 2)
                return "G3588锚点：g__Process|6_0 调 g__ValidateThing|6_1 次数≠2（1.7 实测为 2）";
            if (CountCall(mProcess, "get_HaulSourceEnabled", "RimWorld.IHaulSource") != 1)
                return "G3588锚点：g__Process|6_0 的 IHaulSource::get_HaulSourceEnabled 次数≠1";
            if (CountCall(mProcess, "GetDirectlyHeldThings", "Verse.IThingHolder") != 1)
                return "G3588锚点：g__Process|6_0 的 IThingHolder::GetDirectlyHeldThings 次数≠1";
            if (CountCall(mValidate, "CanReach", "Verse.Reachability") != 1)
                return "G3588锚点：g__ValidateThing|6_1 的 Reachability::CanReach 次数≠1";
            if (CountCall(mValidate, "Invoke", "System.Predicate`1") != 1)
                return "G3588锚点：g__ValidateThing|6_1 的 Predicate::Invoke 次数≠1";
            if (CountCall(mValidate, "Invoke", "System.Func`2") != 1)
                return "G3588锚点：g__ValidateThing|6_1 的 Func::Invoke 次数≠1";
            if (CountCall(mValidate, "Approximately", "UnityEngine.Mathf") != 1)
                return "G3588锚点：g__ValidateThing|6_1 的 Mathf::Approximately 次数≠1";

            // ③ ★「无读取方」穷举：GenClosest 及其全部嵌套类型的每个方法体逐个查
            foreach (MethodBase m in AllMethods(tGenClosest))
            {
                MethodBody body = null;
                try { body = m.GetMethodBody(); } catch { }
                if (body == null) continue;                       // 无方法体（extern/abstract）⇒ 无从读起
                List<CodeInstruction> ins = Insns(m);
                if (ins == null)
                    return "G3588判据不可证：读不出方法体 " + m.Name + " ⇒ 拒绝安装";
                int rs = CountField(ins, fScan), rc = CountField(ins, fChange);
                if (rs > 0 && !ReferenceEquals(m, mProcess))
                    return "G3588前提失效：" + m.Name + " 读了 debug_scanCount ⇒ 删掉自增会改行为 ⇒ Block";
                if (rc > 0 && !ReferenceEquals(m, mValidate))
                    return "G3588前提失效：" + m.Name + " 读了 debug_changeCount ⇒ 删掉自增会改行为 ⇒ Block";
                if (ReferenceEquals(m, mProcess) && rs != 1)
                    return "G3588前提失效：g__Process|6_0 读 debug_scanCount 次数=" + rs + "，要求 1";
                if (ReferenceEquals(m, mValidate) && rc != 1)
                    return "G3588前提失效：g__ValidateThing|6_1 读 debug_changeCount 次数=" + rc + "，要求 1";
                if (ReferenceEquals(m, mOwner))
                {
                    if (rs != 0 || rc != 0)
                        return "G3588前提失效：ClosestThing_Global_Reachable 读了 debug 计数器（1.7 实测为 0）";
                    if (CountField(ins, fScan, true) != 1 || CountField(ins, fChange, true) != 1)
                        return "G3588前提失效：ClosestThing_Global_Reachable 对 debug 计数器的初始化次数≠1";
                }
            }

            return null;
        }

        // ══ 解析 ══
        private static void Resolve()
        {
            if (mProcess != null && mValidate != null && fScan != null && fChange != null && tDisplay != null) return;
            tGenClosest = null; mOwner = null; mProcess = null; mValidate = null; tDisplay = null; fScan = null; fChange = null;
            try
            {
                tGenClosest = typeof(GenClosest);
                mOwner = AccessTools.Method(tGenClosest, "ClosestThing_Global_Reachable",
                    new Type[] { typeof(IntVec3), typeof(Map), typeof(System.Collections.Generic.IEnumerable<Thing>),
                                 typeof(Verse.AI.PathEndMode), typeof(TraverseParms), typeof(float),
                                 typeof(System.Predicate<Thing>), typeof(System.Func<Thing, float>), typeof(bool) });
                MethodInfo[] all = tGenClosest.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                int np = 0, nv = 0;
                for (int i = 0; i < all.Length; i++)
                {
                    string n = all[i].Name;
                    if (n != null && n.StartsWith(ProcessPrefix, StringComparison.Ordinal)) { mProcess = all[i]; np++; }
                    else if (n != null && n.StartsWith(ValidatePrefix, StringComparison.Ordinal)) { mValidate = all[i]; nv++; }
                }
                if (np != 1) mProcess = null;
                if (nv != 1) mValidate = null;
                if (mProcess == null || mValidate == null) return;

                
                ParameterInfo[] ps = mProcess.GetParameters();
                if (ps.Length < 2) return;
                Type p2 = ps[1].ParameterType;
                if (!p2.IsByRef) return;
                tDisplay = p2.GetElementType();
                if (tDisplay == null) return;
                fScan = tDisplay.GetField("debug_scanCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                fChange = tDisplay.GetField("debug_changeCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            }
            catch (Exception) { /* fail-closed：保持 null ⇒ Validate 报错 ⇒ Block */ }
        }

        // ══ IL 工具 ══
        private static IEnumerable<MethodBase> AllMethods(Type t)
        {
            if (t == null) yield break;
            MethodBase[] ms;
            try { ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly); }
            catch { ms = new MethodBase[0]; }
            for (int i = 0; i < ms.Length; i++) yield return ms[i];
            Type[] nts;
            try { nts = t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); }
            catch { nts = new Type[0]; }
            for (int i = 0; i < nts.Length; i++)
                foreach (MethodBase m in AllMethods(nts[i])) yield return m;
        }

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
                    new System.Reflection.Emit.DynamicMethod("g3588_insns", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int CodeSize(MethodBase m)
        {
            if (m == null) return -1;
            try { MethodBody b = m.GetMethodBody(); return b == null ? -1 : b.GetILAsByteArray().Length; }
            catch (Exception) { return -1; }
        }

        private static int CountCall(MethodBase m, string name, string declaringTypeFullName)
        {
            List<CodeInstruction> l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (var ci in l)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mb = ci.operand as MethodBase;
                if (mb == null || mb.Name != name) continue;
                // ⚠ 声明类型用**全名精确相等**：StartsWith 会把 Verse.ReachabilityUtility 误判成
                //   Verse.Reachability（实测坑：两者都有 CanReach）。
                // ⚠ 泛型声明类型必须先取**泛型定义**：闭包委托的 Invoke 的 DeclaringType 是
                //   构造出来的 System.Predicate`1[[Verse.Thing, Assembly-CSharp, ...]]，
                //   其 FullName 带程序集限定参数 ⇒ 直接比 "System.Predicate`1" 必然不等。
                string full = DeclTypeFullName(mb);
                if (declaringTypeFullName != null)
                {
                    if (full == null || !string.Equals(full, declaringTypeFullName, StringComparison.Ordinal)) continue;
                }
                n++;
            }
            return n;
        }

        /// <summary>数「调用指定方法（按引用相等）」的次数。局部函数名带编译器序号 ⇒ 只能用引用认。</summary>
        private static int CountCallTo(MethodBase m, MethodBase callee)
        {
            if (m == null || callee == null) return -1;
            List<CodeInstruction> l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (var ci in l)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mb = ci.operand as MethodBase;
                if (mb == null) continue;
                if (ReferenceEquals(mb, callee)) n++;
            }
            return n;
        }

        /// <summary>方法声明类型的全名；泛型一律折回**泛型定义**（去掉构造参数与程序集限定名）。</summary>
        private static string DeclTypeFullName(MethodBase mb)
        {
            if (mb == null) return null;
            Type dt = mb.DeclaringType;
            if (dt == null) return null;
            if (dt.IsGenericType && !dt.IsGenericTypeDefinition)
            {
                try { dt = dt.GetGenericTypeDefinition(); }
                catch (Exception) { return null; }
            }
            return dt.FullName;
        }

        
        private static int CountField(List<CodeInstruction> ins, FieldInfo f, bool store = false)
        {
            if (ins == null || f == null) return -1;
            int n = 0;
            foreach (var ci in ins)
            {
                if (store) { if (ci.opcode != OpCodes.Stfld) continue; }
                else { if (ci.opcode != OpCodes.Ldfld) continue; }
                var fi = ci.operand as FieldInfo;
                if (fi == null) continue;
                if (!ReferenceEquals(fi, f)) continue;
                n++;
            }
            return n;
        }

        private static bool IsLoadArg(CodeInstruction ci) { return ci != null && ci.opcode.Name.StartsWith("ldarg", StringComparison.Ordinal); }
        private static bool IsLoadLocal(CodeInstruction ci) { return ci != null && ci.opcode.Name.StartsWith("ldloc", StringComparison.Ordinal); }
        private static bool IsStoreLocal(CodeInstruction ci) { return ci != null && ci.opcode.Name.StartsWith("stloc", StringComparison.Ordinal); }

        private static int ArgIndex(CodeInstruction ci)
        {
            if (ci == null) return -1;
            OpCode op = ci.opcode;
            if (op == OpCodes.Ldarg) return (int)ci.operand;
            if (op == OpCodes.Ldarg_S) return (byte)ci.operand;
            if (op == OpCodes.Ldarg_0) return 0;
            if (op == OpCodes.Ldarg_1) return 1;
            if (op == OpCodes.Ldarg_2) return 2;
            if (op == OpCodes.Ldarg_3) return 3;
            return -1;
        }

        private static int LocalIndex(CodeInstruction ci)
        {
            if (ci == null) return -1;
            OpCode op = ci.opcode;
            if (op == OpCodes.Ldloc || op == OpCodes.Stloc) return (int)ci.operand;
            if (op == OpCodes.Ldloc_S || op == OpCodes.Stloc_S) return (byte)ci.operand;
            if (op == OpCodes.Ldloc_0 || op == OpCodes.Stloc_0) return 0;
            if (op == OpCodes.Ldloc_1 || op == OpCodes.Stloc_1) return 1;
            if (op == OpCodes.Ldloc_2 || op == OpCodes.Stloc_2) return 2;
            if (op == OpCodes.Ldloc_3 || op == OpCodes.Stloc_3) return 3;
            return -1;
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
            return "G3588 转译成功=" + applied + "｜删段=" + removed + "｜故障=" + faults + "｜解析故障信息=" + targetsFault;
        }

        public static long Applied { get { return applied; } }
        public static long Removed { get { return removed; } }
        public static long Faults { get { return faults; } }
        public static string TargetsFault { get { return targetsFault; } }
    }
}
