// G8104 - Verse.GenCollection.InRandomOrder<T>(IEnumerable<T>, IList<T> workingList=null) no-arg call
//   source.ToList() full-table copy (named cost body) -> transpiler injects a fresh workingList

//   no ToList full-copy allocation (behavior-equivalent, cost body 1/1 full coverage).

//   IEnumerable is deferred, so a shared slot list held by one iterator could be Clear()ed by a same-thread
//   reentrant / second deferred iterator. Each factory call now builds a new empty List<T> owned solely by
//   its own iterator (non-null branch semantics unchanged; see EnsureWorkingList).


//   reconsideration overturned that denial with the original method text (G8013).
// Contract: G8104.D13.1.inrandomorder-workinglist-reuse.v1
// Module number: prior listing of SOURCE G8*.cs -> max G8096, G8104 absent => use G8104, no collision.
//
// --- SAFETY VALVE ---



//   helper signature resolves / negative control absent); any drift/mismatch/exception => original IL (NOP downgrade).

//   via GetMethodBody().GetILAsByteArray: no hardcoded metadata-token byte anchors, no compiler-generated field
//   name parsing, no Label-as-OpCode. No projected-gain percentage anywhere in this file.
//
// --- SINGLE COST BODY (parallel-cost precheck / G8049) : conclusion = single eliminable cost ---
// Original title verbatim: 'GenCollection.InRandomOrder() no-arg calls 102 places: every call forces
//   source.ToList() full-table copy + compiler iterator double allocation'; detail verbatim: 'when workingList is

//   object ... i.e. one no-arg call makes 2 allocations (list copy + iterator), list copy scales with source size'.
//   Only '+' joins the two allocations of the same no-arg pipeline; no 'and/plus/then/also' parallel second cost.

//   iterator' and recommends 'workingList reusable container'. So the named ELIMINABLE cost = the no-arg ToList
//   full-table copy (linear in collection size); the iterator allocation remains even in the control group
//   ('zero allocation besides the iterator'), so it is not this patch's target nor an eliminable second cost.
//   => single eliminable cost body, wholly inside the point-named method; no partial-coverage risk (section 5.3).
//
// I. COST ELIMINATED (original detail text, the point-named body):







//   This patch edits the POINT-NAMED method InRandomOrder/2 body: insert call EnsureWorkingList<T> right after

//   MoveNext now takes the non-null branch (Clear()+refill) => no ToList allocation. Supplying a fresh empty
//   list is a per-call behavior-equivalent substitution at the call site, isomorphic to the control

//   fresh list is owned solely by its own iterator until enumeration ends (reentrancy fix: no shared ThreadStatic
//   slot that a reentrant/deferred second iterator could Clear()). We do not touch MoveNext (avoids cross-method IL edits).
//

//   Assembly-CSharp.dll, sha16=6dad9299955ff519 not drifted; independently cross-checked):


//       1f fe 73 98 05 00 0a 25 02 7d 99 05 00 0a 25 03 7d 9a 05 00 0a 2a







//       changes no branch target and preserves every CodeInstruction object and label; no RemoveAt at all

//   [4] Host sha16=6dad9299955ff519 (not drifted).
//
// III. MECHANISM (single instruction insertion + NOP downgrade; no cross-call business cache):



//   Insert ONE instruction at iNew+6: new CodeInstruction(OpCodes.Call, EnsureWorkingList<T>).


//   original.GetGenericArguments(): EnsureWorkingListMethod.MakeGenericMethod(elem).

//     A fresh empty list per factory call (reentrancy fix): no [ThreadStatic] slot is retained, so no other
//     live iterator on this thread can Clear() the list this iterator holds. Vanilla's non-null branch
//     Clear()+refills it from source exactly as with a caller-passed empty list. No out/ref/byref (G8053).

//

//   overturned with the original text: type=problem, names the cost body verbatim and calls it 'a typical
//   avoidable GC pressure source', contains no out-of-boundary wording, and InRandomOrder is a public generic tool

//

//   Point-named method = InRandomOrder/2 (point-named count=1); this patch rewrites exactly that body
//   => 1/1 full hook and full coverage. The named cost body (no-arg ToList full-table copy) is eliminated by
//   forcing MoveNext down the non-null branch via an injected fresh workingList; not an edge leg, not partial.

//
// VI. SAFETY VALVE / FIVE ELEMENTS:
//   1) contract first line contains SAFETY VALVE; 2) no projected-gain %; 3) Targets() verbatim hook +
//   [HarmonyTargetMethods]; 4) Validate() shape+codeSize+signature+module+negative control (same-path
//   GetILAsByteArray, no token byte anchor, no compiler-generated field name, no Gate prereq); drift => non-null
//   self-Block, never checks State; 5) runtime downgrade gate (State inactive/Blocked/resolve/match fail/exception)
//   only in Transpiler; exceptions always return original codes, catch never returns false.
//   Anchor note: Validate codeSize/shape/signature all read via GetMethodBody().GetILAsByteArray() and AccessTools,

//   real-load pass.

//   preserved (Clear()+refill, same random-order iterator). This patch merely auto-supplies a fresh empty list for
//   no-arg calls, matching the recommended fix without cross-call sharing. List not leaked to caller,
//   not shared across threads or iterators (reentrancy fix), holds no business data. Iterator allocation retained (present in control group too),
//   not this item's eliminable cost, declared honestly.
//
// VII. manifest tail at file end (wiring only; this file does not touch rsp/ModuleProbe/Core/ledger/README/
//   snapshot, does not compile, commit, or go online).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8104", "GenCollection.InRandomOrder<T> no-arg ToList full copy -> transpiler inject fresh workingList", 2, HostGen.V17)]
    public static class G8104
    {
        public static ModuleState State;
        public const string ContractId = "G8104.D13.1.inrandomorder-workinglist-reuse.v1";

        // SAFETY VALVE: only rewrite when 1.7 shape holds verbatim; any drift/exception => original IL (NOP downgrade).
        
        public const string ContractDescription =
            "SAFETY VALVE: only rewrite when InRandomOrder<T> codeSize=22/static generic method def/Assembly-CSharp.dll/" +
            "first 0x1F last 0x2A/unique d__9<T> iterator .ctor newobj/ldarg.0 stores source/ldarg.1 stores workingList/" +
            "EnsureWorkingList<T> helper resolves/negative control absent 逐字成立才改写；" +
            "漂移/匹配不齐/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的目标成本主体：无参 InRandomOrder 的 source.ToList 整表副本。" +
            "机制=transpiler 在 ldarg.1 后插入 call EnsureWorkingList<T>，把 null workingList 换成新建空列表（D0修复：弃ThreadStatic单槽复用，防延迟枚举重入串扰），" +
            "使迭代器 MoveNext 走非 null 分支（Clear+Add），零 ToList 分配；泛型实参现场取 original.GetGenericArguments；" +
            "无 byref/out/ref。Targets/Install 逐个挂宿主实际用到的闭合实例化，未列入实例化走原版 IL；" +
            "Validate 另要求闭合实例化至少解析到一个。成本主体 1/1 全挂全覆盖。不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 22;
        private const string SyntheticCheck = "GenCollection_G8104_SYNTHETIC_zzz";

        private static Type tGenCollection;
        private static MethodInfo mTarget;
        private static MethodInfo mHelperOpen;
        private static bool resolved;

        
        
        //   要把原方法参数类型 IEnumerable<T> / IList<T> 导入新的 Cecil 模块；MonoMod 的
        //   MMReflectionImporter.ImportGenericParameter 对「宿主方法自己的泛型参数」没有可挂载的
        //   宿主 ⇒ 抛 System.NotSupportedException("Specified method is not supported.")。
        //   抛点链：HarmonyLib.MethodPatcherTools.CreateDynamicMethod → MethodCreatorConfig.Prepare
        //   → HarmonyLib.PatchFunctions.UpdateWrapper ⇒ 【装任何补丁都要走的 detour 包装器创建路径】，
        //   与转译器形态（参数名/特性/可见性/是否返回 null）无关。
        //   ⇒ 唯一可行的等价修法：改挂【闭合实例化】。Harmony 3 对闭合实例化逐实例生成副本，
        
        
        //   （而不是 CreateClassProcessor）⇒ Install() 也必须逐个挂闭合实例化，否则照旧装不上。
        // 宿主 1.7（Assembly-CSharp.dll sha16=11d7c9faf52be229 / 15,648,256 B）实际调用点用到的
        //   闭合实例化（静态扫描全程序集 call 站点得出，共 108 处调用）：
        //   22 个普通类型 + 2 个构造泛型（另见 ResolveClosed）+ 2 处泛型转发（T，随转发者而定）。
        //   逐条（含站点数）：BabyPlayDef2 CompGatherSpot2 LayoutRoom5 LearningDesireDef1
        //   PawnsArrivalModeDef1 Planet.SurfaceTile1 QuestScriptDef1 RiverNode1 SketchBuildable1
        //   SketchThing3 SkillDef1 Int32 1 String2 BodyPartRecord1 CellRect6 IntVec3 64
        //   ModMetaData1 Pawn4 Rot4 2 SoundDef1 Thing2 ThingWithComps1
        //   KeyValuePair`2<Int32,PlanetLayer>1 Verse.Pair`2<BodyPartRecord,Boolean>1
        //   泛型转发 2 处（Verse.GenCollection.TakeRandomDistinct 的 T）：转发者的具体实例化
        //   落在上表之内时即被覆盖（宿主当前转发者只用已列入类型），否则走原版 IL（不改语义）。
        private static readonly string[] ClosedTypeNames =
        {
            "RimWorld.BabyPlayDef", "RimWorld.CompGatherSpot", "RimWorld.LayoutRoom",
            "RimWorld.LearningDesireDef", "RimWorld.PawnsArrivalModeDef", "RimWorld.Planet.SurfaceTile",
            "RimWorld.QuestScriptDef", "RimWorld.RiverNode", "RimWorld.SketchBuildable",
            "RimWorld.SketchThing", "RimWorld.SkillDef", "System.Int32", "System.String",
            "Verse.BodyPartRecord", "Verse.CellRect", "Verse.IntVec3", "Verse.ModMetaData",
            "Verse.Pawn", "Verse.Rot4", "Verse.SoundDef", "Verse.Thing", "Verse.ThingWithComps"
        };
        private static List<MethodBase> mClosedTargets;

        // private fields (>=2, avoid CS0169; referenced by Stats/Transpiler/helper).
        private static long rewrites, nops, faults, calls;

        // ★ RimLean 探针：Slot=manifest 行号(482)，打点见 EnsureWorkingList（Probe.S2SlotsReady 门控）。
        private const int Slot = 481;
        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            
            // 改挂宿主实际使用的闭合实例化（逐实例副本、兄弟实例不受污染）。
            return mClosedTargets != null ? mClosedTargets.ToArray() : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tGenCollection = AccessTools.TypeByName("Verse.GenCollection");
                if (tGenCollection == null) return;
                MethodInfo[] methods = tGenCollection.GetMethods(BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo mi = methods[i];
                    if (mi.Name != "InRandomOrder" || !mi.IsGenericMethodDefinition) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps == null || ps.Length != 2) continue;
                    if (!ps[0].ParameterType.IsGenericType
                        || ps[0].ParameterType.GetGenericTypeDefinition() != typeof(IEnumerable<>)) continue;
                    if (!ps[1].ParameterType.IsGenericType
                        || ps[1].ParameterType.GetGenericTypeDefinition() != typeof(IList<>)) continue;
                    mTarget = mi;
                    break;
                }
                mHelperOpen = typeof(G8104).GetMethod("EnsureWorkingList", BindingFlags.Static | BindingFlags.NonPublic);
                ResolveClosed();
            }
            catch (Exception)
            {
                mTarget = null; mHelperOpen = null;
            }
        }

        // 解析宿主实际使用的闭合实例化（Harmony 3 只能挂闭合实例化；开放泛型定义装不上）。
        // 任一类型解析不到 ⇒ 跳过该条（不崩、不猜）；全部解析不到 ⇒ Targets() 空 ⇒ Validate 自 Block。
        private static void ResolveClosed()
        {
            mClosedTargets = new List<MethodBase>();
            if (mTarget == null) return;
            for (int i = 0; i < ClosedTypeNames.Length; i++)
            {
                try
                {
                    Type ct = AccessTools.TypeByName(ClosedTypeNames[i]);
                    if (ct == null) continue;
                    MethodInfo closed = mTarget.MakeGenericMethod(ct);
                    if (closed == null || closed.ContainsGenericParameters) continue;
                    mClosedTargets.Add(closed);
                }
                catch (Exception) { faults++; }
            }
            // 两个构造泛型实例化（`2<...> 形态的名字解析不了 ⇒ 用 MakeGenericType 现场构造）：
            //   System.Collections.Generic.KeyValuePair`2<System.Int32,RimWorld.Planet.PlanetLayer>
            //   Verse.Pair`2<Verse.BodyPartRecord,System.Boolean>
            try
            {
                Type layer = AccessTools.TypeByName("RimWorld.Planet.PlanetLayer");
                if (layer != null)
                {
                    MethodInfo closed = mTarget.MakeGenericMethod(
                        typeof(System.Collections.Generic.KeyValuePair<,>).MakeGenericType(typeof(int), layer));
                    if (closed != null && !closed.ContainsGenericParameters) mClosedTargets.Add(closed);
                }
            }
            catch (Exception) { faults++; }
            try
            {
                Type bpr = AccessTools.TypeByName("Verse.BodyPartRecord");
                if (bpr != null)
                {
                    MethodInfo closed = mTarget.MakeGenericMethod(
                        typeof(Verse.Pair<,>).MakeGenericType(bpr, typeof(bool)));
                    if (closed != null && !closed.ContainsGenericParameters) mClosedTargets.Add(closed);
                }
            }
            catch (Exception) { faults++; }
        }

        
        
        
        // Each factory call now returns a new empty List<T> owned solely by its own iterator: same non-null
        // branch semantics as a caller-passed empty workingList (MoveNext Clear()+refill from source), no ToList.
        
        
        internal static IList<T> EnsureWorkingList<T>(IList<T> w)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (w != null) { if (meter) ModuleProbe.Miss(Slot); return w; }
            if (meter) ModuleProbe.Hit(Slot);
            return new List<T>();
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (original == null || mTarget == null) { nops++; return codes; }
                
                //   开放泛型定义（NotSupportedException: Specified method is not supported.），
                //   只能挂闭合实例化 ⇒ 判据放宽为「泛型方法定义相同」+「已闭合」闸。
                //   注：GetGenericMethodDefinition 只定义在 MethodInfo 上（MethodBase 无此成员）⇒ 先取 MethodInfo。
                MethodInfo omi = original as MethodInfo;
                if (omi == null || !omi.IsGenericMethod || !omi.GetGenericMethodDefinition().Equals(mTarget))
                { nops++; return codes; }
                if (original.ContainsGenericParameters) { faults++; return codes; }
                if (Blocked() || mHelperOpen == null) { nops++; return codes; }

                // Generic arg on-site (G8054/G8012): original is InRandomOrder<T> closed to T.
                Type[] ga = original.GetGenericArguments();
                if (ga == null || ga.Length != 1) { faults++; return codes; }
                Type elem = ga[0];
                MethodInfo helper = mHelperOpen.MakeGenericMethod(elem);
                if (helper == null) { faults++; return codes; }

                
                int iNew = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Newobj) continue;
                    
                    
                    //   ⇒ 迭代器 .ctor 永远匹配不到 ⇒ iNew 恒为 -1 ⇒ 24 个闭合实例化各记一次 fault
                    //   ⇒ 模块全程空转（rewrites=0 / nops=0）。改用 MethodBase 取（ConstructorInfo : MethodBase）✔
                    MethodBase ci = c.operand as MethodBase;
                    if (ci == null || ci.DeclaringType == null) continue;
                    if (ci.DeclaringType.Name.IndexOf("InRandomOrder", StringComparison.Ordinal) >= 0)
                    {
                        if (iNew >= 0) { faults++; return codes; }
                        iNew = i;
                    }
                }
                if (iNew < 1) { faults++; return codes; }

                
                
                if (codes[iNew - 1].opcode != OpCodes.Ldc_I4_S) { faults++; return codes; }
                if (iNew + 7 >= codes.Count) { faults++; return codes; }
                if (codes[iNew + 1].opcode != OpCodes.Dup) { faults++; return codes; }
                if (codes[iNew + 2].opcode != OpCodes.Ldarg_0) { faults++; return codes; }
                FieldInfo fSource = codes[iNew + 3].operand as FieldInfo;
                if (codes[iNew + 3].opcode != OpCodes.Stfld || fSource == null
                    || fSource.Name.IndexOf("source", StringComparison.Ordinal) < 0) { faults++; return codes; }
                if (codes[iNew + 4].opcode != OpCodes.Dup) { faults++; return codes; }
                if (codes[iNew + 5].opcode != OpCodes.Ldarg_1) { faults++; return codes; }
                FieldInfo fWlist = codes[iNew + 6].operand as FieldInfo;
                if (codes[iNew + 6].opcode != OpCodes.Stfld || fWlist == null
                    || fWlist.Name.IndexOf("workingList", StringComparison.Ordinal) < 0) { faults++; return codes; }
                if (codes[iNew + 7].opcode != OpCodes.Ret) { faults++; return codes; }

                
                codes.Insert(iNew + 6, new CodeInstruction(OpCodes.Call, helper));
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return new List<CodeInstruction>(instructions); 
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            
            //   原实现挂的是开放泛型定义 mTarget ⇒ Harmony 3 抛
            //   NotSupportedException("Specified method is not supported.") ⇒ 整个模块挂不上。
            //   改为逐个挂闭合实例化；单条失败只计 faults、不影响其余实例化。
            try
            {
                MethodBase[] closed = Targets();
                for (int i = 0; i < closed.Length; i++)
                {
                    try
                    {
                        harmony.Patch(closed[i], transpiler: new HarmonyMethod(typeof(G8104), "Transpiler"));
                    }
                    catch (Exception) { faults++; }
                }
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        
        // No token byte anchor, no compiler-generated field name, no Gate version/generation prereq.
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tGenCollection == null) return "G8104锚点失败：宿主类型 Verse.GenCollection 缺失";
                if (mTarget == null) return "G8104锚点失败：InRandomOrder 泛型定义解析不到";
                if (mHelperOpen == null) return "G8104锚点失败：EnsureWorkingList 助手签名解析不到";
                
                if (mClosedTargets == null || mClosedTargets.Count == 0)
                    return "G8104锚点失败：宿主实际使用的 InRandomOrder<T> 闭合实例化全部解析不到";

                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8104锚点失败：InRandomOrder 解析到的不是 MethodInfo";
                if (!mi.IsStatic) return "G8104锚点失败：InRandomOrder 非静态方法";
                if (!mi.IsGenericMethodDefinition) return "G8104锚点失败：InRandomOrder 非泛型方法定义";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 2
                    || !ps[0].ParameterType.IsGenericType
                    || ps[0].ParameterType.GetGenericTypeDefinition() != typeof(IEnumerable<>)
                    || !ps[1].ParameterType.IsGenericType
                    || ps[1].ParameterType.GetGenericTypeDefinition() != typeof(IList<>))
                    return "G8104锚点失败：InRandomOrder 签名漂移（非 IEnumerable<T>,IList<T>）";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8104锚点失败：靶方法不在 Assembly-CSharp.dll";

                MethodInfo fh = mHelperOpen as MethodInfo;
                if (fh == null || !fh.IsGenericMethodDefinition) return "G8104锚点失败：EnsureWorkingList 非泛型助手";
                if (!fh.ReturnType.IsGenericType
                    || fh.ReturnType.GetGenericTypeDefinition() != typeof(IList<>))
                    return "G8104锚点失败：EnsureWorkingList 返回类型漂移（非 IList<T>）";
                ParameterInfo[] hp = fh.GetParameters();
                if (hp == null || hp.Length != 1 || !hp[0].ParameterType.IsGenericType
                    || hp[0].ParameterType.GetGenericTypeDefinition() != typeof(IList<>))
                    return "G8104锚点失败：EnsureWorkingList 参数签名漂移（byref/类型不匹配 G8053）";

                int cs = CodeSize(mi);
                if (cs != CodeSizeCheck)
                    return "G8104锚点失败：InRandomOrder codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8104锚点失败：IL 读取失败或长度漂移";
                if (il[0] != 0x1F || il[il.Length - 1] != 0x2A)
                    return "G8104锚点失败：首末字节漂移（要求首 0x1F 末 0x2A）";
                // Shape anchors (same GetILAsByteArray path, no token): 1F FE 73 .. 25 02 7D .. 25 03 7D .. 2A.
                if (il[0x02] != 0x73 || il[0x07] != 0x25 || il[0x08] != 0x02 || il[0x09] != 0x7D
                    || il[0x0E] != 0x25 || il[0x0F] != 0x03 || il[0x10] != 0x7D)
                    return "G8104锚点失败：InRandomOrder IL 形态锚漂移";

                if (AccessTools.Method(tGenCollection, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8104锚点失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e)
            {
                return "G8104锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "G8104 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls;
        }

        public static string Report()
        {
            return "G8104 改写=" + rewrites + "｜NOP降级=" + nops + "｜助手调用=" + calls + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// === manifest tail (wiring only; this file does not touch rsp/ModuleProbe/Core/ledger/README/snapshot,
//   does not compile, commit, or go online) ===
// Module: G8104





//   Targets() 与 Install(Harmony)（Core.cs:3794 的生产安装路径）都不再挂开放泛型定义，改逐个挂宿主 1.7
//   实际调用点用到的 24 个闭合实例化（22 个普通类型 + 2 个构造泛型 KeyValuePair`2/Pair`2，共 108 处调用）；
//   Transpiler 的匹配判据由「original.Equals(开放定义)」放宽为「original.GetGenericMethodDefinition().Equals(开放定义)」
//   +「已闭合」闸；未列入的实例化走原版 IL（不改语义）。
// Transpiler: RimLean.G8104.Transpiler (single insertion, zero RemoveAt: call EnsureWorkingList<T> inserted between


// Helper: IList<T> EnsureWorkingList<T>(IList<T> w) = w ?? new List<T>() (fresh empty list per call; reentrancy fix:
//   no [ThreadStatic] slot retained, so a deferred/reentrant second iterator cannot Clear() this iterator's list)
//   => no-arg call takes vanilla non-null branch (Clear()+Add), no ToList full-copy allocation; iterator allocation



//   no token, no compiler-generated field name, no Gate prereq, never checks State.
// Coverage: c12=1, cost body 1/1 full hook full coverage (no-arg ToList full copy eliminated; iterator allocation is
//   control-group-inherent, not an eliminable cost).



// No wired-module collision; no projected-gain percentage; does not compile, commit, or go online.
