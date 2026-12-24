// G8044 · SubSoundDef.RandomizedResolvedGrain 拒绝采样循环内 LINQ Any+lambda 比对 recentlyPlayedResolvedGrains，
//   每次选样尝试都分配闭包 display class + Func 委托 + LINQ 枚举器（值类型枚举器经 IEnumerable 装箱）。


//   StartSample / RandomElement），但点名的成本主体只落在 RandomizedResolvedGrain 的拒绝循环体内，
//   TryPlay 与 StartSample 只是该方法的调用方（原文逐字："该函数被 SubSoundDef.TryPlay 与
//   SubSustainer.StartSample 共用"），RandomElement 是通用取样助手；消掉成本主体即让全部调用方受益，
//   与 G8040/G6923 的全挂载处理一致。
// 合同：G8044.D10.1.randomizedresolvedgrain-any-loop.v1
//
// 一、本模块消除的成本（点名的成本主体，非边缘路径，逐字摘录如下）：
//   "默认 repeatMode=NeverLastHalf 且 distinct grains>1 时，RandomizedResolvedGrain 的 while 循环每次尝试对
//    recentlyPlayedResolvedGrains 调 .Any(g => g.Equals(chosenGrain))：lambda 捕获 chosenGrain 每次尝试分配闭包+
//    枚举器一次，被拒后重试继续分配，并对队列元素逐一调虚 Equals。该函数被 SubSoundDef.TryPlay 与
//    SubSustainer.StartSample 共用，战斗密集时每秒数十次，高频 one-shot 场景为小额重复垃圾。"

//



//       精确指令段（逐条解码所得）：














//       ResolvedGrain (TypeDef rid=1983) 为 public 类; display class 字段 chosenGrain 类型 = ResolvedGrain。
//       三者均为可类型化访问（private 字段由 transpiler 的 CodeInstruction.operand FieldInfo 直接携带，非 C# 源访问）。
//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8023 全规避）：
//   匹配唯一序列 [Ldarg_0, Ldfld(recentlyPlayedResolvedGrains), Ldloc_0, Ldftn, Newobj, Call(Enumerable.Any), Brfalse*]。
//   改写为 [Ldarg_0, Ldfld(queue), Ldloc_0, Ldfld(chosenGrain), call G8044.AnyEquals, (删原 Call Any), Brfalse*]。
//   栈形逐字一致：原 [Queue]->[Queue,disp]->[Queue,disp,fn]->[Queue,Func]->[bool]；
//             新 [Queue]->[Queue,disp]->[Queue,grain]->[bool]。helper 消耗 2 返回 1，峰值栈不增。

//   与 b__0 谓词 g=>g.Equals(c.chosenGrain) + Enumerable.Any 的短路/顺序/Equals 虚调用/异常传播完全等价。

//   非缓存：不持有跨调用状态/代际键/集合引用；窗口陷阱不适用。改写后 TryPlay/StartSample 全部调用方受益。
//

//
// 五、覆盖度：点名的成本主体（拒绝循环 Any 闭包分配）唯一且完整落在 RandomizedResolvedGrain 方法体内，
//   Targets() 逐字返回这一个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全挂。
//   成本说明另列的 TryPlay / StartSample / RandomElement 是调用方或通用助手，非独立成本阶段，消主体即全覆盖。
//
// 六、安全阀 / 行为差异面：

//   recentlyPlayedResolvedGrains 字段存在且为泛型集合/负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/解析失败/异常）只在
//   Transpiler 里：Blocked 或匹配失败或异常一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。
//   helper 内 Equals 抛错按 vanilla 语义原样上抛（不吞、不伪造结果）。


//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace RimLean
{
    [LeanModule("G8044", "RandomizedResolvedGrain 拒绝循环 LINQ Any+闭包 → transpiler 改为 struct-enumerator foreach 行为等价消除", 2, HostGen.V17)]
    public static class G8044
    {
        public static ModuleState State;
        public const string ContractId = "G8044.D10.1.randomizedresolvedgrain-any-loop.v1";

        
        // 才改写；任一锚点漂移/State.Blocked/解析失败/异常 ⇒ NOP 降级返回原始指令，绝不半改写、绝不抛。
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "改什么：SubSoundDef.RandomizedResolvedGrain 拒绝采样循环内对 recentlyPlayedResolvedGrains 的 Enumerable.Any（谓词 g.Equals(chosenGrain)），默认 repeatMode=NeverLastHalf 且 distinct grains>1 时每次尝试分配 Func 委托与被装箱的枚举器，被拒重试再分配；TryPlay 与 StartSample 为调用方、RandomElement 为通用取样助手，均非独立成本面。" +
            "本模块以 transpiler 原地改写唯一序列为 [ldarg.0/ldfld 队列/ldloc.0/ldftn/newobj/call Any/brfalse] 改为 [ldfld chosenGrain/call AnyEquals]，helper 以 Queue<ResolvedGrain> 的 struct 枚举器逐项 Equals 短路返回。" +
            "好处：每次尝试省掉 Func 委托分配、IEnumerable 枚举器装箱与委托间接调用，Equals 虚调用、顺序、短路与异常传播与原谓词加 Any 逐字等价；成本主体 1/1 全挂，全部调用方受益（帧收益量级未实测，不虚报）。" +
            "代价：每次尝试多一次 AnyEquals 直接调用与 struct 枚举器构造（无分配），display class 本体仍保留承载 chosenGrain，repeatMode==Once 分支原样不动；队列元素为 null 时的空引用异常语义与原版相同并原样上抛，不吞、不伪造。无跨调用缓存状态。" +
            "安全网：仅当 1.7 实测形态逐字成立（实例 ResolvedGrain 无参、Assembly-CSharp.dll、宿主代际 V17、合同政策 v4、codeSize=110、首 0x73 末 0x2A、newobj2/call2/callvirt1/ldfld8/ret7/brfalse.s1/ldftn1、recentlyPlayedResolvedGrains 为泛型集合字段、负对照不存在）才改写，任一漂移 Validate 返回非 null、Gate Block 永不安装；Validate 只做锚点静态校验绝不引用运行时 State；State.Blocked、解析失败、匹配失败或异常时 transpiler 一律返回未改原始指令（深拷贝副本 NOP 降级），绝不半改写、绝不抛。";

        private const int CodeSizeCheck = 110;
        private const string FieldRecent = "recentlyPlayedResolvedGrains";
        private const string FieldChosen = "chosenGrain";
        private const string SyntheticCheck = "RandomizedResolvedGrain_G8044_SYNTHETIC_zzz";

        private static Type tSub, tGrain;
        private static MethodInfo mRRG, mHelper;
        private static FieldInfo fRecent;
        private static bool resolved;

        private static long rewrites, nops, faults, checkedCalls, accepted, rejected;
        // 探针打点：Slot=454（manifest 行号），打点见助手方法 AnyEquals（Probe.S2SlotsReady 门控；恒替换 Any⇒miss/fallback 不适用）。
        private const int Slot = 454;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mRRG != null) list.Add(mRRG);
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
                tSub = AccessTools.TypeByName("Verse.Sound.SubSoundDef");
                tGrain = AccessTools.TypeByName("Verse.Sound.ResolvedGrain");
                if (tSub == null || tGrain == null) return;
                mRRG = AccessTools.Method(tSub, "RandomizedResolvedGrain", Type.EmptyTypes, null);
                fRecent = AccessTools.Field(tSub, FieldRecent);
                mHelper = AccessTools.Method(typeof(G8044), "AnyEquals",
                    new Type[] { typeof(Queue<ResolvedGrain>), typeof(ResolvedGrain) }, null);
            }
            catch (Exception)
            {
                mRRG = null; fRecent = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与 Enumerable.Any(queue, Func) 逐字一致 [queue, grain]->[bool]。
        
        // Equals 抛错按 vanilla 原样上抛（不吞、不伪造）；不持有跨调用状态。
        internal static bool AnyEquals(Queue<ResolvedGrain> queue, ResolvedGrain chosen)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            checkedCalls++;
            foreach (ResolvedGrain g in queue)
            {
                // 与原 lambda g=>g.Equals(c.chosenGrain) 逐字等价（含元素为 null 时的 NRE 语义，不吞、不伪造）。
                if (g.Equals(chosen))
                {
                    accepted++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return true;
                }
            }
            rejected++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // D0类别5修复：IL.Copy 深拷贝快照（Core.cs IL.Copy 同款），禁止浅拷贝共享入参指令对象后就地改写。
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || fRecent == null || mHelper == null) { nops++; return codes; }
                int start = -1;
                for (int i = 0; i + 6 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldarg_0) continue;
                    if (codes[i + 1].opcode != OpCodes.Ldfld) continue;
                    FieldInfo rf = codes[i + 1].operand as FieldInfo;
                    if (rf == null || rf.Name != FieldRecent) continue;
                    if (codes[i + 2].opcode != OpCodes.Ldloc_0) continue;
                    if (codes[i + 3].opcode != OpCodes.Ldftn) continue;
                    MethodInfo closure = codes[i + 3].operand as MethodInfo;
                    if (closure == null || closure.DeclaringType == null) continue;
                    if (codes[i + 4].opcode != OpCodes.Newobj) continue;
                    if (codes[i + 5].opcode != OpCodes.Call && codes[i + 5].opcode != OpCodes.Callvirt) continue;
                    MethodInfo callMi = codes[i + 5].operand as MethodInfo;
                    if (callMi == null || callMi.Name != "Any") continue;
                    if (callMi.DeclaringType == null || callMi.DeclaringType.Name != "Enumerable") continue;
                    OpCode br = codes[i + 6].opcode;
                    if (br != OpCodes.Brfalse && br != OpCodes.Brfalse_S) continue;
                    start = i;
                    break;
                }
                if (start < 0) { nops++; return codes; }
                MethodInfo closureM = codes[start + 3].operand as MethodInfo;
                FieldInfo fChosen = AccessTools.Field(closureM.DeclaringType, FieldChosen);
                if (fChosen == null || fChosen.FieldType != tGrain) { nops++; return codes; }
                
                // 用 NOP 而非 RemoveAt：保留指令索引与 Label 绑定，杜绝分支目标漂移（栈形仍逐字一致）。
                codes[start + 3].opcode = OpCodes.Ldfld;
                codes[start + 3].operand = fChosen;
                codes[start + 4].opcode = OpCodes.Call;
                codes[start + 4].operand = mHelper;
                codes[start + 5].opcode = OpCodes.Nop;
                codes[start + 5].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // NOP 降级：异常一律返回全新未改副本，绝不留半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mRRG != null)
                    harmony.Patch(mRRG, transpiler: new HarmonyMethod(typeof(G8044), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = checkedCalls = accepted = rejected = 0; }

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

        private static int CountLdftn(byte[] il)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++) if (il[i] == 0xFE && il[i + 1] == 0x06) n++;
            return n;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8044要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8044宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tSub == null || tGrain == null) return "G8044宿主类型(SubSoundDef/ResolvedGrain)缺失";
                if (mRRG == null) return "G8044锚点失败：RandomizedResolvedGrain() 解析不到";
                if (mHelper == null) return "G8044锚点失败：助手 AnyEquals 签名解析不到";
                if (fRecent == null) return "G8044锚点失败：recentlyPlayedResolvedGrains 字段解析不到";

                MethodInfo rrg = (MethodInfo)mRRG;
                if (rrg.IsStatic || rrg.ReturnType != tGrain || rrg.GetParameters().Length != 0)
                    return "G8044锚点失败：RandomizedResolvedGrain 不再是实例 ResolvedGrain()";
                if (rrg.Module == null || rrg.Module.Name != "Assembly-CSharp.dll")
                    return "G8044锚点失败：靶方法不在 Assembly-CSharp.dll";
                if (!fRecent.FieldType.IsGenericType || fRecent.DeclaringType != tSub)
                    return "G8044锚点失败：recentlyPlayedResolvedGrains 不再是 SubSoundDef 上的泛型集合字段";

                int cs = CodeSize(rrg);
                if (cs != CodeSizeCheck)
                    return "G8044锚点②失败：RandomizedResolvedGrain codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = rrg.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8044锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8044锚点②失败：首末字节漂移";
                if (CountOp(il, 0x73) != 2 || CountOp(il, 0x28) != 2 || CountOp(il, 0x6F) != 1
                    || CountOp(il, 0x7B) != 8 || CountOp(il, 0x2A) != 7 || CountOp(il, 0x2C) != 1)
                    return "G8044锚点②失败：结构计数漂移";
                if (CountLdftn(il) != 1)
                    return "G8044锚点②失败：ldftn 计数≠1（拒绝循环闭包唯一）";

                if (AccessTools.Method(tSub, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8044锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8044锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8044 改写=" + rewrites + " NOP降级=" + nops + " helper调用=" + checkedCalls
                 + " 命中=" + accepted + " 未命中=" + rejected + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults
                 + " checked=" + checkedCalls + " accepted=" + accepted + " rejected=" + rejected
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8044 改写=" + rewrites + "｜NOP降级=" + nops + "｜助手调用=" + checkedCalls + "｜接受=" + accepted + "｜拒绝=" + rejected + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=不适用]";
        }
    }
}

// Id: G8044
// ContractId: G8044.D10.1.randomizedresolvedgrain-any-loop.v1
// Bind: RimLean.G8044.Bind(ModuleState)
// Targets: RimLean.G8044.Targets() / HarmonyTargetMethods

//   （成本主体 1/1 全挂；TryPlay/StartSample 为调用方、RandomElement 为通用助手，消主体即全覆盖）
// Prefix: 无
// Transpiler: 唯一序列 [Ldarg_0, Ldfld(recentlyPlayedResolvedGrains), Ldloc_0, Ldftn, Newobj, Call(Any), Brfalse*]
//   → [Ldarg_0, Ldfld, Ldloc_0, Ldfld(chosenGrain), Call AnyEquals, (删 Call Any), Brfalse*]（栈形一致，NOP 降级）；

// Postfix: 无

//   + 字段泛型形态 + 模块/签名/负对照；不检查 State。

// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1
// Clear: 清所有计数器
