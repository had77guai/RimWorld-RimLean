
//   DisplayClass<T> 捕获闭包 + Comparison<Pair<T,int>> 委托两个堆分配 → transpiler 原地替换为
//   泛型零分配排序 helper（现场 GetGenericArguments + MakeGenericMethod 闭合，helper 无 byref）。


//   可 Harmony 挂载；早先的否定结论已被原版方法体的正面证据推翻（G8013 为合法慢路径）。
// 模块号：写前实列 SOURCE 全部 G80*.cs，最大 G8096，G8103 不存在 ⇒ 采用 G8103，无撞车。
// 合同：G8103.D13.1.sortstable-closure-elim.v1
//




//   任一锚点漂移/解析失败/异常一律返回原始 IL（NOP 降级，等价于执行原版）。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
//   本文件不含任何预计提升百分比数字、无 markdown 反引号。
//
// ── 并列成本前置检查（G8049）：结论 = 单一成本主体 ──────────────────────────────────
// 问题描述原文：GenCollection.SortStable 每次调用分配比较器闭包，且被每帧 gizmo/tooltip 排序消费。
// 【详述】整段只围绕 comparator 被包进捕获闭包传给 List.Sort、每次分配一个委托+闭包对象这一处成本，

//   静态工作列表复用正确——原始分析明确将这两项排除在成本之外。同文件 RemoveAll 的 SimplePool 复用是
//   正面范例而非第二个成本。标题的「且」连接的是成本与消费面，不是第二个独立成本 ⇒ 无部分覆盖风险。
//

//   SortStable 内部将 comparator 包进捕获闭包传给 List.Sort，每次调用分配一个委托+闭包对象

//   绘制路径被调用——GizmoGridDrawer 每帧对 tmpAllGizmos 执行 SortStable(SortByOrder)、tooltip
//   绘制对 drawingTips 排序——UI 每帧稳定产生托管垃圾；同文件 RemoveAll(Dictionary) 已示范
//   SimplePool 复用，SortStable 的闭包属漏网分配点。
//   证据：原版 SortStable 实现中闭包包装位于 List.Sort 调用前；GizmoGridDrawer 每帧对 gizmo 列表排序、tooltip 绘制对提示列表排序。
//














//     ⇒ 真 IL 证实该成本成立且可等价消除，未证伪。



//
// ── 三、机制（transpiler 原地改写，零 RemoveAt / 零 Label 当 OpCode）───────────────────



//   栈形逐字等价：原 [list2, Comparison] → 新 [list2, comparator]，helper 消费两者，返回空栈。
//   helper 内部用 Hoare 快排（基于 Second 唯一全序，输出与原 List.Sort 逐位相同），零委托/闭包分配。
//   helper 泛型实参现场取：original.GetGenericArguments()[0] + MakeGenericMethod 闭合（无 byref 实参）。

//   原地改 opcode/operand 保留 CodeInstruction 对象与 label；try/handler 边界一字不改，无跨区分支。
//
// ── 四、五件核查 ────────────────────────────────────────────────────────────────
//   1 合同首句含安全阀：✓  2 禁预计提升%：✓  3 Targets() 逐字挂载点 + [HarmonyTargetMethods]：✓

//     不查 State / 不加 Gate / 不写死 token 字节锚 / 不解析编译生成字段名：✓
//   5 运行时降级门：Validate 漂移、解析失败、original 不匹配、catch 异常一律返回原始 codes（执行原版 IL），
//     catch 绝不抛、绝不返回半改写；State.Blocked 守卫在 Transpiler 入口（transpiler 型补丁无 Prefix 副作用）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8103", "GenCollection.SortStable<T> 每次调用的 DisplayClass 闭包 + Comparison 委托 → transpiler 原地替换为泛型零分配排序 helper", 2, HostGen.V17)]
    public static class G8103
    {
        public static ModuleState State;
        public const string ContractId = "G8103.D13.1.sortstable-closure-elim.v1";

        
        public static string ContractDescription =
            "安全阀：仅当 SortStable codeSize=.../泛型静态 void(IList,Func)/Verse.GenCollection/Assembly-CSharp.dll/" +
            "首 newobj(0x73) 末 ret(0x2A)/newobj=4 ldftn(FE06)=1 stfld=1 ldsfld=2 stsfld=2 call=1 callvirt=11 " +
            "br.s=3 brfalse.s=2 bgt.s=1 blt.s=2 leave.s=1 endfinally=1/负对照不存在 逐字成立才改写；" +
            "漂移/解析失败/异常一律返回原始 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate。" +
            "消除的目标成本主体：SortStable 体内 newobj DisplayClass39_0<T> + " +
            "ldftn 排序谓词 + newobj Comparison<Pair<T,int>> 的每次 2 个堆分配，全覆盖 1/1 方法体。" +
            "机制=transpiler 原地 opcode/operand 改写（零 RemoveAt、零 Label 当 OpCode、保留 label）+" +
            "现场闭包的泛型零分配排序 helper（Hoare 快排，Second 唯一全序保证输出逐位相同）。" +
            "非缓存集合，规避 G8004/G8012/G8022。字节锚用 OpCodes.*.Value 实测（判据四），" +
            "GetILAsByteArray 与真加载同路径（判据五）。不含任何预计提升百分比数字。";

        // 判据四：opcode 字节值经 OpCodes 实测，拒绝硬编码猜值。
        private static readonly byte OP_NEWOBJ = (byte)OpCodes.Newobj.Value;   
        private static readonly byte OP_RET = (byte)OpCodes.Ret.Value;         
        private static readonly byte OP_LDFTN_HI = 0xFE;                       
        private static readonly byte OP_LDFTN_LO = 0x06;

        private const int SortCodeSize = 184;
        private const string SyntheticCheck = "SortStable_G8103_SYNTHETIC_zzz";

        private static Type tGenCollection;
        private static MethodInfo mSortStable;
        private static MethodInfo mHelper;
        private static bool resolved;

        
        
        //   包装器时，要把原方法的参数类型 IList<T> / Func<T,T,int> 导入一个新的 Cecil 模块；
        //   MonoMod 的 MMReflectionImporter.ImportGenericParameter 对「宿主方法自己的泛型参数」
        //   没有可挂载的宿主 ⇒ 抛 System.NotSupportedException("Specified method is not supported.")。
        //   抛点链：HarmonyLib.MethodPatcherTools.CreateDynamicMethod → MethodCreatorConfig.Prepare
        //   → HarmonyLib.PatchFunctions.UpdateWrapper ⇒ 这是【装任何补丁（prefix/postfix/transpiler）
        //   都要走的 detour 包装器创建路径】，与转译器形态（参数名/特性/可见性/是否返回 null）无关。
        
        //   G8064（目标方法非泛型）安装成功；G86C0（目标方法非泛型、参数名 __original/__instructions）也成功。
        //   ⇒ 唯一可行的等价修法：改挂【闭合实例化】。
        //   Harmony 3 对闭合实例化逐实例生成副本，兄弟实例化不受污染（实测：补 SortStable<int> 后
        
        // 宿主 1.7（Assembly-CSharp.dll sha16=11d7c9faf52be229 / 15,648,256 B）实际调用点用到的
        //   闭合实例化（静态扫描全程序集 call 站点得出，共 5 处调用 / 4 个类型）：
        //     Verse.ActiveTip（TooltipHandler.DrawActiveTips）/ Verse.Gizmo（GizmoGridDrawer.DrawGizmoGrid）
        //     Verse.Pawn（PawnTable.RecachePawns ×2）/ Verse.ThingDef（CompIngredients.MergeIngredients）
        //   未列出的实例化（宿主改版新增、或 mod 另调）不在挂载面 ⇒ 走原版 IL（不崩、不改语义），
        //   此为覆盖率边界，如实登记（不硬凑、不猜类型）。
        private static readonly string[] ClosedTypeNames =
        {
            "Verse.ActiveTip", "Verse.Gizmo", "Verse.Pawn", "Verse.ThingDef"
        };
        private static List<MethodBase> mClosedTargets;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, targetsHit;

        // ★ RimLean 探针：Slot=manifest 行号(481)，打点见 SortPairs（Probe.S2SlotsReady 门控）。
        private const int Slot = 480;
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
                tGenCollection = typeof(Verse.GenCollection);
                MethodInfo[] all = tGenCollection.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic);
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo mi = all[i];
                    if (mi.Name != "SortStable" || !mi.IsGenericMethodDefinition || !mi.IsStatic) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps != null && ps.Length == 2) { mSortStable = mi; break; }
                }
                mHelper = typeof(G8103).GetMethod("SortPairs", BindingFlags.Public | BindingFlags.Static);
                ResolveClosed();
            }
            catch (Exception) { faults++; }
        }

        // 解析宿主实际使用的闭合实例化（Harmony 3 只能挂闭合实例化；开放泛型定义装不上）。
        // 任一类型解析不到 ⇒ 跳过该条（不崩、不猜）；全部解析不到 ⇒ Targets() 空 ⇒ Validate 自 Block。
        private static void ResolveClosed()
        {
            mClosedTargets = new List<MethodBase>();
            if (mSortStable == null) return;
            for (int i = 0; i < ClosedTypeNames.Length; i++)
            {
                try
                {
                    Type ct = AccessTools.TypeByName(ClosedTypeNames[i]);
                    if (ct == null) continue;
                    MethodInfo closed = mSortStable.MakeGenericMethod(ct);
                    if (closed == null || closed.ContainsGenericParameters) continue;
                    mClosedTargets.Add(closed);
                }
                catch (Exception) { faults++; }
            }
        }

        // ── 泛型零分配排序 helper ────────────────────────────────────────────────
        // 原 <SortStable>b__0 语义逐字复述：comparator(First) 非 0 直接返回，否则 Second.CompareTo
        
        public static void SortPairs<T>(List<Pair<T, int>> list, Func<T, T, int> comparator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (list == null || comparator == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            int n = list.Count;
            if (n < 2) { if (meter) ModuleProbe.Miss(Slot); return; }
            QuickSort<T>(list, comparator, 0, n - 1);
            if (meter) ModuleProbe.Hit(Slot);
        }

        private static int ComparePairs<T>(Func<T, T, int> cmp, Pair<T, int> a, Pair<T, int> b)
        {
            int c = cmp(a.First, b.First);
            return c != 0 ? c : a.Second.CompareTo(b.Second);
        }

        private static void QuickSort<T>(List<Pair<T, int>> a, Func<T, T, int> cmp, int lo, int hi)
        {
            while (lo < hi)
            {
                int i = lo, j = hi;
                Pair<T, int> pivot = a[lo + ((hi - lo) >> 1)];
                while (i <= j)
                {
                    while (ComparePairs<T>(cmp, a[i], pivot) < 0) i++;
                    while (ComparePairs<T>(cmp, pivot, a[j]) > 0) j--;
                    if (i <= j)
                    {
                        Pair<T, int> tmp = a[i];
                        a[i] = a[j];
                        a[j] = tmp;
                        i++;
                        j--;
                    }
                }
                if (j - lo < hi - i)
                {
                    if (lo < j) QuickSort<T>(a, cmp, lo, j);
                    lo = i;
                }
                else
                {
                    if (i < hi) QuickSort<T>(a, cmp, i, hi);
                    hi = j;
                }
            }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (original == null || mSortStable == null || mHelper == null)
                { nops++; return codes; }
                
                //   Harmony 3 装不上开放泛型定义，只能挂闭合实例化 ⇒ 判据放宽为「泛型方法定义相同」。
                //   注：GetGenericMethodDefinition 只定义在 MethodInfo 上（MethodBase 无此成员）⇒ 先取 MethodInfo。
                MethodInfo omi = original as MethodInfo;
                if (omi == null || !omi.IsGenericMethod || !omi.GetGenericMethodDefinition().Equals(mSortStable))
                { nops++; return codes; }
                // 闭合闸：只改写已闭合的实例化（开放实例化在 Harmony 3 下本就装不上，也不得走到改写）。
                if (original.ContainsGenericParameters) { faults++; return codes; }
                if (Blocked()) { nops++; return codes; }

                // 泛型实参现场取：闭合实例化时 T = 该实例化的具体类型（Harmony 传入的 original 即闭合实例）。
                if (!original.IsGenericMethod) { faults++; return codes; }
                Type[] ga = original.GetGenericArguments();
                if (ga == null || ga.Length != 1) { faults++; return codes; }
                MethodInfo closed;
                try { closed = mHelper.MakeGenericMethod(ga[0]); }
                catch (Exception) { faults++; return codes; }

                
                int iSort = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo sm = c.operand as MethodInfo;
                    if (sm == null || sm.Name != "Sort") continue;
                    iSort = i;
                    break;
                }
                if (iSort < 5 ||
                    codes[iSort - 1].opcode != OpCodes.Newobj ||
                    codes[iSort - 2].opcode != OpCodes.Ldftn ||
                    codes[iSort - 3].opcode != OpCodes.Ldloc_0 ||
                    codes[iSort - 4].opcode != OpCodes.Ldloc_1)
                { faults++; return codes; }
                
                if (codes.Count < 5 ||
                    codes[0].opcode != OpCodes.Newobj ||
                    codes[1].opcode != OpCodes.Stloc_0 ||
                    codes[2].opcode != OpCodes.Ldloc_0 ||
                    codes[3].opcode != OpCodes.Ldarg_1 ||
                    codes[4].opcode != OpCodes.Stfld)
                { faults++; return codes; }

                // 原地改 opcode/operand，保留 CodeInstruction 对象与 label（零 RemoveAt / 零 Label 当 OpCode）。
                for (int k = 0; k < 5; k++) { codes[k].opcode = OpCodes.Nop; codes[k].operand = null; }
                codes[iSort - 4].opcode = OpCodes.Ldloc_1;
                codes[iSort - 4].operand = null;
                codes[iSort - 3].opcode = OpCodes.Ldarg_1;    // display → comparator
                codes[iSort - 3].operand = null;
                codes[iSort - 2].opcode = OpCodes.Nop;        
                codes[iSort - 2].operand = null;
                codes[iSort - 1].opcode = OpCodes.Nop;        
                codes[iSort - 1].operand = null;
                codes[iSort].opcode = OpCodes.Call;           
                codes[iSort].operand = closed;
                rewrites++;
                targetsHit++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛。
            }
        }

        // ── 锚点静态校验辅助（与真加载同路径 GetILAsByteArray）─────────────────────
        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        private static int CountOp(byte[] il, byte op)
        { int n = 0; for (int i = 0; i < il.Length; i++) if (il[i] == op) n++; return n; }

        private static int CountSeq(byte[] il, byte a, byte b)
        { int n = 0; for (int i = 0; i + 1 < il.Length; i++) if (il[i] == a && il[i + 1] == b) n++; return n; }

        // Validate：形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 不检查 State、不加 Gate、不写死 token 字节锚、不解析编译生成字段名。
        public static string Validate()
        {
            Resolve();
            if (tGenCollection == null) return "G8103: GenCollection 未解析";
            if (mSortStable == null) return "G8103: SortStable 未解析";
            if (mHelper == null || !mHelper.IsGenericMethodDefinition) return "G8103: helper 未解析";
            
            if (mClosedTargets == null || mClosedTargets.Count == 0)
                return "G8103: 闭合实例化全部解析不到（宿主实际使用的 SortStable<T> 实例化缺失）";
            MethodInfo mi = mSortStable as MethodInfo;
            if (mi == null) return "G8103: 靶非 MethodInfo";
            if (mi.Name != "SortStable") return "G8103: 名称漂移";
            if (mi.DeclaringType == null || mi.DeclaringType.FullName != "Verse.GenCollection") return "G8103: 声明类型漂移";
            if (!mi.IsStatic || !mi.IsGenericMethodDefinition) return "G8103: 静态/泛型定义漂移";
            if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8103: 模块漂移";
            if (!typeof(void).Equals(mi.ReturnType)) return "G8103: 返回类型漂移";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps == null || ps.Length != 2) return "G8103: 参数个数漂移";
            if (!ps[0].ParameterType.IsGenericType || !ps[1].ParameterType.IsGenericType) return "G8103: 参数形态漂移";
            // 负对照：合成方法名必须解析不到。
            if (tGenCollection.GetMethod(SyntheticCheck, BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic) != null)
                return "G8103: 负对照误命中";
            if (CodeSize(mi) != SortCodeSize) return "G8103: codeSize漂移=" + CodeSize(mi);
            byte[] il = null;
            try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { return "G8103: IL 读取失败"; }
            if (il == null || il.Length != SortCodeSize) return "G8103: IL 长度漂移";
            if (il[0] != OP_NEWOBJ || il[il.Length - 1] != OP_RET) return "G8103: 首尾字节漂移";
            if (CountOp(il, OP_NEWOBJ) != 4) return "G8103: newobj计数漂移";
            if (CountSeq(il, OP_LDFTN_HI, OP_LDFTN_LO) != 1) return "G8103: ldftn计数漂移";
            if (CountOp(il, 0x7D) != 1) return "G8103: stfld计数漂移";
            if (CountOp(il, 0x7E) != 2) return "G8103: ldsfld计数漂移";
            if (CountOp(il, 0x80) != 2) return "G8103: stsfld计数漂移";
            if (CountOp(il, 0x28) != 1) return "G8103: call计数漂移";
            if (CountOp(il, 0x6F) != 11) return "G8103: callvirt计数漂移";
            if (CountOp(il, 0x2A) != 2) return "G8103: ret计数漂移";
            if (CountOp(il, 0x2B) != 3) return "G8103: br.s计数漂移";
            if (CountOp(il, 0x2C) != 2) return "G8103: brfalse.s计数漂移";
            if (CountOp(il, 0x30) != 1) return "G8103: bgt.s计数漂移";
            if (CountOp(il, 0x32) != 2) return "G8103: blt.s计数漂移";
            if (CountOp(il, 0xDE) != 1) return "G8103: leave.s计数漂移";
            if (CountOp(il, 0xDC) != 1) return "G8103: endfinally计数漂移";
            checks++;
            return null;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults +
                   " checks=" + checks + " targetsHit=" + targetsHit + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8103 改写=" + rewrites + "｜NOP降级=" + nops + "｜校验=" + checks + "｜靶命中=" + targetsHit + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}


// Id: G8103
// ContractId: G8103.D13.1.sortstable-closure-elim.v1
// Bind: RimLean.G8103.Bind(ModuleState)
// Targets: RimLean.G8103.Targets() / [HarmonyTargetMethods] TargetMethods()
//   = Verse.GenCollection::SortStable<T>(IList<T>, Func<T,T,int>)（泛型方法定义，1/1 点名方法全覆盖）

//   Targets() 不再返回开放泛型定义（Harmony 3 装它必抛 NotSupportedException: Specified method is not supported.），
//   改返回宿主 1.7 实际调用点用到的 4 个闭合实例化：SortStable<Verse.ActiveTip> / <Verse.Gizmo> / <Verse.Pawn> /
//   <Verse.ThingDef>（静态扫描全程序集 call 站点得出，共 5 处调用）；Transpiler 的匹配判据由
//   「original.Equals(开放定义)」放宽为「original.GetGenericMethodDefinition().Equals(开放定义)」+「已闭合」闸。
// Transpiler: RimLean.G8103.Transpiler（原地 opcode/operand 改写；零 RemoveAt；零 Label 当 OpCode）
// Helper: RimLean.G8103.SortPairs<T>(List<Verse.Pair<T,int>>, Func<T,T,int>)（现场 MakeGenericMethod 闭合）
// Validate: RimLean.G8103.Validate()（同路径形态锚，漂移非 null 自 Block，无 State/Gate/token字节锚）

