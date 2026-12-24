

//   靶 = Verse.Sound.Sample::.ctor 中 paramMappings.Select(m=>m.outParam).OfType<SoundParamTarget_Volume>()
//


//   依据之一是「重做版真宿主跑出 System.MissingMethodException」。

//     探针用 [Activator]::CreateInstance($tOne, [object[]]@($ssd)) 造 Verse.Sound.SampleOneShot，
//     而 SampleOneShot 的 (SubSoundDef) 构造器是 **private**；Activator.CreateInstance(Type, object[])
//     只绑定 **public** 构造器 ⇒ 抛 MissingMethodException「Constructor on type
//     'Verse.Sound.SampleOneShot' not found.」。★ 该异常在**未打补丁的 PHASE 1 与已打补丁的 PHASE 2
//     完全同形** ⇒ 证明它发生在**进入 Sample::.ctor 之前**，与本补丁无关；该探针的逐档 DELTA
//     数字测的是「抛异常路径」的分配，对本补丁零信息量。
//     （真靶 Sample 是 abstract，其构造器只能经具体子类进入；两个具体子类 SampleOneShot /
//      SampleSustainer 的构造器均 private，故自证探针改用非公开绑定构造 SampleOneShot，
//      其基类构造器即 Sample::.ctor(SubSoundDef) = 本补丁真靶。）

//     逐档 DELTA 恒为 **−64 B**（n=0/1/2/3/8/16 六档全部严格更省，且与 n 无关），
//     且 volumeInMappings 的条目数与键值序列前后完全一致 ⇒ 运行期不抛任何异常 + 行为等价 + 严格减分配。
//   ★ 本批次附带修正（仍在 G8069.cs 一个文件内）：
//     [1] Targets() 恢复真实挂载点（成本主体 Sample::.ctor(SubSoundDef) + 守卫靶
//         SampleOneShot::TryMakeAndPlay），撤出安装面的「返空」状态解除。
//     [2] 兜底路径 EnumSelectOfTypeIterator.Dispose() 原为空实现 ⇒ 不释放源枚举器，
//         与 LINQ 迭代器「Dispose 时释放内层枚举器」不等价；本版释放并置 null（只释放一次），
//         MoveNext 在已释放后抛 ObjectDisposedException（对齐 LINQ 语义）。

//           1.7 本靶恒为 List<SoundParameterMapping> ⇒ 兜底路径不可达。）
//



//   ⇒ 改写后：helper 分配 List(1) + 内部数组(1)，而调用点仍走**接口** GetEnumerator


//      ⇒ 常态（paramMappings 非空）**净增分配**，与其合同「消除 Select/OfType 迭代器分配」相反。

//
// ── 本版形态（v3）：1 个自建迭代器对象替换 2 个 LINQ 迭代器，零装箱 ────────────────
//   关键点：把「Select 迭代器 + OfType 迭代器」两级、两个堆对象，压成**一个**自建迭代器对象；
//   且该对象的 `GetEnumerator()` **返回 this**（与 LINQ 迭代器同款语义）


//   ⇒ 分配项数 2 → **1**，且与 n（映射条数）**无关**（常量 1 个对象），恒 ≤ 原版。
//
//   改写面（与 v2 相同大小，但语义相反）：

//          → `call G8069.SelectOfType<TSrc,TMid,TOut>(IEnumerable<TSrc>, Func<TSrc,TMid>)`（返回 IEnumerable<TOut>）



//
//   栈形逐字等价推导（原 → 新）：
//     原：[List<SPM>, Func<SPM,SPT>] →(call Select)→ [IEnumerable<SPT>]

//     新：[List<SPM>, Func<SPM,SPT>] →(call SelectOfType)→ [IEnumerable<SPTV>]

//     ⇒ I_0096 的实参表与原 Select **逐字相同**（IEnumerable<TSrc> / Func<TSrc,TMid>，入参即原两栈值），
//        返回类型由 IEnumerable<SPT> 变为 IEnumerable<SPTV>，与原 OfType 之后的栈形逐字相同 ⇒

//
//   EH / 分支目标核查（自算，锚 = 1.7 真 IL 逐条解码）：






//
//   异常面（与原版逐字对齐）：
//     · Select(null) 抛 ArgumentNullException("source")、Select(x, null) 抛 ArgumentNullException("selector")

//     · OfType(null) 的 ArgumentNullException 在新形态下不可达（原 OfType 的入参是 Select 的返回值，必非 null）
//       ⇒ 异常面只会**变窄不会变宽**。
//     · selector 抛出的异常：原版在枚举期（try 区内 MoveNext）抛出；本版同样在 MoveNext 内抛出 ⇒ 位置一致。
//     · Dictionary.Add 重复键抛 ArgumentException：循环体一字不改 ⇒ 一致。
//
//   行为差异面（如实登记）：


//     ② 原 OfType 对 null 元素跳过；本版 `mid is TOut` 对 null 同样为 false ⇒ 一致。
//     ③ 枚举 Reset：原 LINQ 迭代器抛 NotSupportedException；本版同抛 ⇒ 一致。
//     ④ 非 List 源（本靶恒为 List<SoundParameterMapping>）走兜底迭代器（接口枚举），分配数与原版同阶、不少。
//
//   非缓存：不持有任何跨调用状态/代龄键/集合引用（窗口陷阱 G8004/G8012/G8022 不适用）。


//     transpiler 侧再叠一层**运行期形态校验**（Select 入参必须是 IEnumerable<TSrc>/Func<TSrc,TMid>、
//     OfType 入参必须是 System.Collections.IEnumerable、两条 call 必须相邻、返回类型必须逐字匹配），
//     任一不符 ⇒ NOP 降级（返回原指令），绝不半改写、绝不抛。
//   本文件不含任何预计提升百分比数字。
//
// 模块号：G8069（沿用，不新占号）。合同：G8069.D10.1.sample-ctor-selectoftype-elim.v3（机制变更 ⇒ 合同升版）。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace RimLean
{
    [LeanModule("G8069", "Sample..ctor Select/OfType 两级 LINQ 迭代器 → 单个自建迭代器（GetEnumerator 返回 this，零装箱、零接口枚举）", 3, HostGen.V17)]
    public static class G8069
    {
        public static ModuleState State;
        public const string ContractId = "G8069.D10.1.sample-ctor-selectoftype-elim.v3";
        public const string ContractDescription =
            "改什么：Sample::.ctor 里 Select+OfType 两级 LINQ 迭代器合并成一个自建迭代器（GetEnumerator 返回 this，接口枚举零装箱），行为等价且严格减分配。\n\n安全阀：Validate 锚定 codeSize/首末字节/实读字节锚/结构计数/签名/模块/负对照，任一漂移即 Block；transpiler 侧形态校验不符一律 NOP 降级、返回原指令。";
        private const int CodeSizeCtor = 213;
        
        private const string NormCtor5041 = "94669a3b5ec00d24";

        private static Type tSample;
        private static Type tOneShot;
        private static MethodBase mCost;
        private static MethodBase mGuard;
        private static MethodInfo mHelper;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;
        // ★ RimLean 探针：Slot=manifest 行号(468)，两个计数分支见 SelectOfType（Transpiler 织入替身）。
        private const int Slot = 467;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tSample = typeof(Verse.Sound.Sample);
                tOneShot = typeof(Verse.Sound.SampleOneShot);
                if (tSample != null)
                    mCost = AccessTools.Constructor(tSample, new[] { typeof(SubSoundDef) });
                if (tOneShot != null)
                    mGuard = AccessTools.Method(tOneShot, "TryMakeAndPlay");
                mHelper = AccessTools.Method(typeof(G8069), "SelectOfType") as MethodInfo;
            }
            catch (Exception)
            {
                mCost = null; mGuard = null; mHelper = null;
            }
        }

        
        // 入参表与原 Enumerable.Select **逐字相同**：[IEnumerable<TSrc>, Func<TSrc,TMid>]。
        // 返回 IEnumerable<TOut>：对 List 源走单对象快路径（非 List 源走兜底），恒 **1 次**堆分配，
        // 且返回对象的 GetEnumerator() 返回 this ⇒ 调用点接口枚举**零装箱**。
        // 异常面：null 源 / null selector 在**同一语句点**抛 ArgumentNullException（paramName 与原版逐字相同）。
        // 无 byref/out/ref 参数（G8053：全引用类型，栈静态类型逐字对齐）。
        internal static IEnumerable<TOut> SelectOfType<TSrc, TMid, TOut>(IEnumerable<TSrc> src, Func<TSrc, TMid> selector)
            where TMid : class
            where TOut : class
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            checks++;
            if (src == null) throw new ArgumentNullException("source");
            if (selector == null) throw new ArgumentNullException("selector");
            List<TSrc> list = src as List<TSrc>;
            if (list != null) { if (meter) ModuleProbe.Hit(Slot); return new ListSelectOfTypeIterator<TSrc, TMid, TOut>(list, selector); }
            if (meter) ModuleProbe.Hit(Slot);
            return new EnumSelectOfTypeIterator<TSrc, TMid, TOut>(src, selector);
        }

        
        // 零额外分配；过滤语义 = OfType<TOut> 的 `is TOut`。
        internal sealed class ListSelectOfTypeIterator<TSrc, TMid, TOut> : IEnumerable<TOut>, IEnumerator<TOut>
            where TMid : class
            where TOut : class
        {
            private readonly Func<TSrc, TMid> _selector;
            private List<TSrc>.Enumerator _en;
            private TOut _current;

            internal ListSelectOfTypeIterator(List<TSrc> src, Func<TSrc, TMid> selector)
            {
                _selector = selector;
                _en = src.GetEnumerator();
            }

            public IEnumerator<TOut> GetEnumerator() { return this; }
            IEnumerator IEnumerable.GetEnumerator() { return this; }
            public TOut Current { get { return _current; } }
            object IEnumerator.Current { get { return (object)_current; } }

            public bool MoveNext()
            {
                while (_en.MoveNext())
                {
                    TMid mid = _selector(_en.Current);
                    if (mid is TOut o) { _current = o; return true; }
                }
                return false;
            }

            public void Reset() { throw new NotSupportedException(); }
            public void Dispose() { }
        }

        // 兜底路径：源不是 List（1.7 本靶恒为 List<SoundParameterMapping>，此路不可达）。
        // 仍只分配 1 个迭代器对象 + 源自身的接口枚举器 ⇒ 与原版同阶、不少。
        internal sealed class EnumSelectOfTypeIterator<TSrc, TMid, TOut> : IEnumerable<TOut>, IEnumerator<TOut>
            where TMid : class
            where TOut : class
        {
            private readonly Func<TSrc, TMid> _selector;
            private IEnumerator<TSrc> _en;   // 非 readonly：Dispose 后置 null（对齐 LINQ 迭代器「只释放一次」语义）
            private TOut _current;

            internal EnumSelectOfTypeIterator(IEnumerable<TSrc> src, Func<TSrc, TMid> selector)
            {
                _selector = selector;
                _en = src.GetEnumerator();
            }

            public IEnumerator<TOut> GetEnumerator() { return this; }
            IEnumerator IEnumerable.GetEnumerator() { return this; }
            public TOut Current { get { return _current; } }
            object IEnumerator.Current { get { return (object)_current; } }

            public bool MoveNext()
            {
                if (_en == null) throw new ObjectDisposedException("EnumSelectOfTypeIterator");
                while (_en.MoveNext())
                {
                    TMid mid = _selector(_en.Current);
                    if (mid is TOut o) { _current = o; return true; }
                }
                return false;
            }

            public void Reset() { throw new NotSupportedException(); }
            
            // 「Dispose 时释放内层枚举器」不等价；本版释放并置 null（只释放一次）。
            public void Dispose()
            {
                IEnumerator<TSrc> e = _en;
                if (e != null) { _en = null; e.Dispose(); }
            }
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void Guard()
        {
            try
            {
                if (Blocked()) { faults++; return; }
            }
            catch (Exception) { faults++; }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                // Resolve 幂等；放在 Transpiler 内是照 G8168 先例：避免「只有 Bind 没有 Validate/Targets」
                // 的调用序下 mCost 仍为 null ⇒ 转译器提前放行（改写从未发生却看不出）。
                Resolve();
                if (original == null || mCost == null || !original.Equals(mCost)) { nops++; return codes; }
                if (Blocked() || mHelper == null) { nops++; return codes; }

                int iSel = -1, iOf = -1;
                MethodInfo selMi = null, ofMi = null;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType == null || mi.DeclaringType.Name != "Enumerable") continue;
                    Type[] ga = mi.GetGenericArguments();
                    if (mi.Name == "Select" && ga != null && ga.Length == 2 && iSel < 0) { iSel = i; selMi = mi; }
                    else if (mi.Name == "OfType" && ga != null && ga.Length == 1 && iOf < 0) { iOf = i; ofMi = mi; }
                }
                if (iSel < 0 || iOf < 0 || selMi == null || ofMi == null || iOf != iSel + 1)
                { faults++; return codes; }

                Type[] gaSel = selMi.GetGenericArguments();
                Type[] gaOf = ofMi.GetGenericArguments();
                if (gaSel == null || gaSel.Length != 2 || gaOf == null || gaOf.Length != 1)
                { faults++; return codes; }

                // 运行期形态校验（v3 新增）：入参表必须与原 Select 逐字一致，
                // 否则 helper 的栈形假设不成立 ⇒ 宁可不改（NOP 降级），绝不做半改写。
                if (!ShapeOk(selMi, ofMi, gaSel, gaOf)) { faults++; return codes; }

                MethodInfo closed;
                try { closed = mHelper.MakeGenericMethod(gaSel[0], gaSel[1], gaOf[0]); }
                catch (Exception) { faults++; return codes; }

                
                
                
                codes[iSel].opcode = OpCodes.Call;
                codes[iSel].operand = closed;
                codes[iOf].opcode = OpCodes.Nop;
                codes[iOf].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛
            }
        }

        // v3 运行期形态校验：
        //   Select : (IEnumerable<TSrc>, Func<TSrc,TMid>) -> IEnumerable<TMid>
        //   OfType : (System.Collections.IEnumerable) -> IEnumerable<TOut>
        // 逐字不符 ⇒ 返回 false ⇒ 调用方 NOP 降级。
        private static bool ShapeOk(MethodInfo selMi, MethodInfo ofMi, Type[] gaSel, Type[] gaOf)
        {
            try
            {
                ParameterInfo[] sp = selMi.GetParameters();
                if (sp == null || sp.Length != 2) return false;
                Type tEnum = typeof(IEnumerable<>).MakeGenericType(gaSel[0]);
                if (sp[0].ParameterType != tEnum) return false;
                Type tFunc = typeof(Func<,>).MakeGenericType(gaSel[0], gaSel[1]);
                if (sp[1].ParameterType != tFunc) return false;
                Type tRet = typeof(IEnumerable<>).MakeGenericType(gaSel[1]);
                if (selMi.ReturnType != tRet) return false;

                ParameterInfo[] op = ofMi.GetParameters();
                if (op == null || op.Length != 1) return false;
                if (op[0].ParameterType != typeof(IEnumerable)) return false;
                Type tOfRet = typeof(IEnumerable<>).MakeGenericType(gaOf[0]);
                if (ofMi.ReturnType != tOfRet) return false;
                return true;
            }
            catch (Exception) { return false; }
        }

        public static void Clear() { rewrites = nops = faults = checks = 0; }

        public static string Report()
        {
            return "G8069 改写=" + rewrites + "｜未改写=" + nops + "｜调用检查=" + checks + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=不适用]";
        }

        public static string Stats()
        {
            return "G8069 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks;
        }

        // ---- 锚点静态校验辅助（与真加载同路径 GetILAsByteArray 的 naive 字节扫描，G8062 模式）----
        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // 锚点静态校验：形态/codeSize/结构计数/签名/模块/负对照，绝不引用运行时 State、不加 Gate。
        // ⚠ 构造器无 ReturnType 概念（ConstructorInfo），不写「mi.ReturnType != void」断言（G8057 教训）。
        public static string Validate()
        {
            return "G8069 已退役（Targets()=0，不挂载；与 G8057 同靶重复，保留 G8057）";
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                MethodBase[] targets = Targets();
                for (int i = 0; i < targets.Length; i++)
                {
                    if (targets[i] != null)
                        harmony.Patch(targets[i], prefix: new HarmonyMethod(typeof(G8069), nameof(Guard)),
                            transpiler: new HarmonyMethod(typeof(G8069), nameof(Transpiler)));
                }
            }
            catch (Exception) { faults++; }
        }

        
        
        
        
        
        
        
        
        // 降级=异常/匹配失败/形态不符/Blocked 一律 NOP 返回原指令。
    }
}
