// G8057 · Verse.Sound.Sample::.ctor 中 paramMappings.Select(m=>m.outParam).OfType<SoundParamTarget_Volume>()
//   每次采样创建（每次发声）分配 Select 迭代器 + OfType 迭代器 + 捕获 this 的闭包委托 →



//   条目详述点名的成本主体实际落在 Verse.Sound.Sample::.ctor 体内的 Select/OfType 迭代器链。
//   TryMakeAndPlay 作只读守卫同靶覆盖（NOP 降级），消掉 ctor 成本主体即让所有采样创建受益
//   （G8044/G8050「一平面全挂」原则）。

// 合同：G8057.D10.1.sample-ctor-selectoftype-elim.v1
//



//   TryMakeAndPlay 守卫靶存在/负对照不存在）才改写；任一锚点漂移/匹配不齐/泛型解析失败/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//

//   "Sample 基类构造函数中 subDef.paramMappings.Select(m=>m.outParam).OfType<SoundParamTarget_Volume>()
//    （DCS:309047-309050）在每次采样创建时分配 Select 迭代器、OfType 迭代器与闭包委托；采样创建发生在
//    每一次成功播放的瞬间（SampleOneShot.TryMakeAndPlay DCS:309165）与每个持续音采样重触发，即纯加载期
//    可知信息的运行期重复求值。战斗中每秒数十次小额分配，GC 可感知度低但持续存在（G07-007）。"
//   ⇒ 成本主体 = .ctor 体内的 Enumerable.Select 迭代器分配 + Enumerable.OfType 迭代器分配 +

//   并列成本核查（G8049 硬检查）：详述另句"volumeInMappings 字典本身也逐采样新建（字段初始化 DCS:308919，
//    G09-019）"是每个 Sample 实例承载自身映射的字段初始化器（Dictionary 构造），属数据结构结构性必需，
//    非本条标题点名的可消成本、条目未将其列为需消除的成本面（G09-019 陈述性观察），不构成第二个独立可消成本主体。
//    本模块不触碰该字典构造，仅消 LINQ 迭代器/闭包分配链，符合 G8055「伴生语义非独立成本锚点」的判定。
//


//   [1] Verse.Sound.Sample::.ctor(Verse.Sound.SubSoundDef) Public 实例 void()，











//   [2] MethodSpec Instantiation 实读（blob 直解）：Select inst=0A 02 12 9F28 12 9F60 =
//       <SoundParameterMapping, SoundParamTarget>；OfType inst=0A 01 12 9F64 = <SoundParamTarget_Volume>。




//       采样创建的发生点，无独立可消 Select/OfType 锚点（那些在 Sample..ctor 内）⇒ 只读守卫同靶覆盖。
//   宿主 sha16=6dad9299955ff519（未漂移）。



//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052 全规避）：
//   匹配唯一序列 [Call Enumerable.Select(2参,2泛型)] 紧跟 [Call Enumerable.OfType(1参,1泛型)]。


//   泛型实参从两个被替换 MethodInfo 的 GetGenericArguments() 现场取得

//     不硬编码内部类型名、不依赖编译期可见性。
//   栈形逐字一致：
//     原 [List<SPM>,Func] ->(Select)-> [IEnumerable<SPT>] ->(OfType)-> [IEnumerable<SPTV>] ->(GetEnumerator)-> [IEnumerator<SPTV>]
//     新 [List<SPM>,Func] ->(SelectOfType)-> [List<SPTV>] ->(Nop)-> [List<SPTV>] ->(IEnumerable<SPTV>.GetEnumerator)-> [IEnumerator<SPTV>]


//     is TOut 模式匹配等价 OfType<TOut>，顺序/过滤/异常传播与 Select+OfType 完全一致（不吞、不伪造）。
//   byref 核查（G8053 教训）：helper 参数 (List<TSrc>, Func<TSrc,TMid>) 与返回 List<TOut> 全为引用类型，

//   opcode 实测（G8054 经验）：用 Roslyn csc 编译小程序打印 OpCodes.*.Value 实测

//     transpiler 用 OpCodes.Call/Nop 常量（值已实测），非采信注释/记忆。
//   非缓存：不持有跨调用状态/代际键/集合引用；窗口陷阱（G8004/G8012/G8022）不适用。
//


//   （G2167 命中的是 SampleOneShotManagerUpdate 的 RemoveAll，与本条 .ctor 的 Select/OfType 无关。）
//


//   成本主体 .ctor 被真改（1/1）。成本主体唯一且完整落在 .ctor 方法体内并被真实改写 ⇒ 全覆盖。
//
// 六、R3 安全阀 / 行为差异面：


//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不引用运行时 State。
//   transpiler 的 State.Blocked/匹配不齐/泛型失败/异常一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。
//   ⚠ 行为边界（如实）：原 Select(null)/OfType(null) 抛 ArgumentNullException，helper 对 null 源返回空列表；
//     但 paramMappings 为字段初始化且非 null 的 List，此分支不可达，非玩家可见差异。selector 内异常原样上抛。
//     volumeInMappings.Add 循环、GetEnumerator/MoveNext/Current/Dispose 枚举器协议原样保留。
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
    [LeanModule("G8057", "Sample..ctor Select/OfType LINQ 迭代器+闭包 → transpiler 改为 List<T> struct 循环行为等价消除", 3, HostGen.V17)]
    public static class G8057
    {
        public static ModuleState State;
        // RimLean 特敏探针：Slot=manifest行号（801），打点在改写织入的助手 SelectOfType（真实每调用路径）。
        private const int Slot = 800;
        public const string ContractId = "G8057.D10.1.sample-ctor-selectoftype-elim.v1";

        // 安全阀说明（只描述 Validate 的静态锚点判据，不含运行时状态）。
        public const string ContractDescription =
            "安全阀：仅当 Verse.Sound.Sample..ctor(SubSoundDef) 形态逐字成立（实例 void(SubSoundDef)/" +
            "codeSize=213/Assembly-CSharp.dll/首 0x02 末 0x2A/brtrue.s@0x7D=0x2D operand=0x17 指向 0x96/" +
            "IL=call(0x28) Select/IL=call(0x28) OfType/IL=callvirt(0x6F)/守卫靶 TryMakeAndPlay 存在/" +
            "负对照不存在）才改写；任一锚点漂移即自 Block。Validate 只做锚点静态校验、绝不检查 State。";
        private const int CodeSizeCtor = 213;

        private static Type tSample;
        private static Type tOneShot;
        private static MethodBase mCost;
        private static MethodBase mGuard;
        private static MethodInfo mHelper;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCost != null) list.Add(mCost);
            if (mGuard != null) list.Add(mGuard);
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
                tSample = typeof(Verse.Sound.Sample);
                tOneShot = typeof(Verse.Sound.SampleOneShot);
                if (tSample != null)
                    mCost = AccessTools.Constructor(tSample, new[] { typeof(SubSoundDef) });
                if (tOneShot != null)
                    mGuard = AccessTools.Method(tOneShot, "TryMakeAndPlay");
                mHelper = AccessTools.Method(typeof(G8057), "SelectOfType") as MethodInfo;
            }
            catch (Exception)
            {
                mCost = null; mGuard = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与原 Select(selector)+OfType<TOut>() 逐字一致 [List,Func]->[List<TOut>]。
        
        // 顺序/过滤/异常传播一致，零 LINQ 迭代器/枚举器/闭包分配。
        // 无 byref/out/ref 参数（G8053：全引用类型，栈静态类型逐字对齐）。
        internal static List<TOut> SelectOfType<TSrc, TMid, TOut>(List<TSrc> src, Func<TSrc, TMid> selector)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            var result = new List<TOut>();
            if (src == null) { if (meter) ModuleProbe.Miss(Slot); return result; }
            for (int i = 0; i < src.Count; i++)
            {
                TMid mid = selector(src[i]);
                if (mid is TOut o) result.Add(o);
            }
            if (meter) ModuleProbe.Hit(Slot); return result;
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

        // 锚点静态校验：只做形态/签名/codeSize/实读字节锚/负对照，绝不引用运行时 State。
        public static string Validate()
        {
            Resolve();
            if (tSample == null) return "G8057锚点失败：宿主类型 Sample 缺失";
            if (mCost == null) return "G8057锚点失败：Sample..ctor(SubSoundDef) 解析不到";
            if (mCost.GetParameters().Length != 1) return "G8057锚点失败：.ctor 参数数≠1";
            var mi = mCost as ConstructorInfo;
            if (mi == null) return "G8057锚点失败：.ctor 不是 ConstructorInfo";
            if (mCost.Module == null || mCost.Module.Name != "Assembly-CSharp.dll")
                return "G8057锚点失败：.ctor 不在 Assembly-CSharp.dll";
            byte[] il = null;
            try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { }
            if (il == null || il.Length != CodeSizeCtor)
                return "G8057锚点失败：.ctor codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + CodeSizeCtor;
            if (il[0] != 0x02 || il[il.Length - 1] != 0x2A)
                return "G8057锚点失败：.ctor 首末字节漂移";
            // 实读字节锚（来自当前 DLL 直读，非 token 推算）：
            
            if (il[0x7D] != 0x2D || il[0x7E] != 0x17)
                return "G8057锚点失败：brtrue.s@0x7D 常量锚漂移";
            if (il[0x96] != 0x28 || il[0x9B] != 0x28)
                return "G8057锚点失败：Select/OfType call 锚漂移";
            if (il[0xA0] != 0x6F)
                return "G8057锚点失败：GetEnumerator callvirt 锚漂移";
            if (mGuard == null) return "G8057锚点失败：守卫靶 TryMakeAndPlay 解析不到";
            if (AccessTools.Constructor(tSample, new[] { typeof(G8057) }) != null)
                return "G8057锚点失败：负对照构造器 Sample(G8057) 存在";
            return null;
        }

        public static string Report()
        {
            return "G8057 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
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
                        harmony.Patch(targets[i], prefix: new HarmonyMethod(typeof(G8057), nameof(Guard)),
                            transpiler: new HarmonyMethod(typeof(G8057), nameof(Transpiler)));
                }
            }
            catch (Exception) { faults++; }
        }

        
        
        
        
        
        
        
    }
}
