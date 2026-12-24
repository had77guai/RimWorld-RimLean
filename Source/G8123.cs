
// 目标成本主体：Verse.PawnRenderNode::get_RecacheRequested() 无记忆化自递归（自身 requestRecache ||

//   各触发一次整树扫描；条目评级 Y3/J1/F?/T3，类型=问题，点名方法=Verse.PawnRenderTree::ParallelPreDraw(), c12=1。

// 复议：策略列否定属机制实现难度描述（非成本本质否定），若真IL确认 requestRecache 写可作失效信号即合法(G8013)。
// 模块号：写前实列 SOURCE 全部 G8*.cs，最大 G8108，G8123 不存在 ⇒ 用 G8123，无撞车。
// 合同：G8123.D8.5.recache-requested-memoize.v1
// 修复（入参只读、并发安全）：Transpiler 先 IL.Copy 快照只改副本失败返回快照；CachedRecacheRequested 的
//   TryGetValue+Add 改 lock 原子创建（新 Entry gen=-1 防误命中）、Invoke 失败不写缓存防毒化、hits/misses/bumps 改 Interlocked（见 CachedRecacheRequested）。


// （否则即使 mResetLambda 修好，Validate 走到 call 断言仍漂移并被拦截）。其余靶/机制/Validate/Two-transpiler/helper/manifest 逐字继承 G8110。
//
// ── 安全阀 ──────────────────────────────────────────────────────────────────────





// 任一锚点漂移/解析失败/original 不匹配/异常 ⇒ 返回原始 IL（NOP 降级，等价执行原版）。
// Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置、不写死 metadata token 字节锚、
// 不解析编译生成字段名。本文件不含任何预计提升百分比数字、无 markdown 反引号。
//






//








// ⇒ 策略列「1.7 只有 requestRecache 字段写」属实，且该写集合有限、可枚举、可 hook，
//   构成可证明的失效信号（非原条目担心的无信号）⇒ 复议合法。
//
// ── 三、机制（记忆化 + 全写点 generation 失效，行为等价、无陈旧）─────────────────────

//    原地改为 call CachedRecacheRequested(Verse.PawnRenderNode)。栈形逐字等价 [rootNode]→[bool]，
//    保留 CodeInstruction 对象与 label，零 RemoveAt、零 Label 当 OpCode、try/handler 边界不动。
// 2) CachedRecacheRequested 以 ConditionalWeakTable<PawnRenderNode,Entry> 按 rootNode 对象身份缓存
//    (generation,value)：命中直接返回；未命中/代龄过期才调用原 get_RecacheRequested 计算一次整树 OR，
//    写回缓存。SetDirty 会置 rootNode=null 并整树重建 ⇒ 新 rootNode 是新 key，自动 miss，不陈旧。
// 3) 失效：第二个 transpiler 挂在全部 3 个写点方法上（RightRect 的 3 处 + b__25_0 的 1 处），

//    令所有缓存条目下次重算。写点全量覆盖 ⇒ debug 窗口置脏后不会返回陈旧 false。
// 4) 助手无 out/ref/byref（G8053）；helper 字段引用≥2；异常一律返回原始指令，catch 绝不 return false。
//
// ── 四、五件核查 ──────────────────────────────────────────────────────────────────
//   1 合同首句含安全阀：✓   2 禁预计提升%：✓   3 Targets() 逐字给出补丁目标 + [HarmonyTargetMethods]：✓

//     不查 State / 不加 Gate / 不写死 token 字节锚 / 不解析编译生成字段名：✓
//   5 运行时降级门：Validate 漂移、解析失败、original 不匹配、形态不齐、异常一律返回原始 codes（执行原版）；
//     State.Blocked 守卫在各 Transpiler 入口；catch 绝不抛、绝不半改写。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    [LeanModule("G8123", "RecacheRequested 每帧整树递归 → 记忆化缓存 + requestRecache 全写点 generation 失效", 2, HostGen.V17)]
    public static class G8123
    {
        public static ModuleState State;
        public const string ContractId = "G8123.D8.5.recache-requested-memoize.v1";

        
        public const string ContractDescription =
            "安全阀：仅当 ParallelPreDraw codeSize=346/实例 void(PawnDrawParms)/Verse.PawnRenderTree/" +
            "Assembly-CSharp.dll/首 0x02 末 0x2A/callvirt=10/ldfld=14/call=15/ret=3/唯一 callvirt get_RecacheRequested 在 IL/" +
            "b__25_0 codeSize=8/首 0x03 末 0x2A/stfld=1/ldc.i4.0=1/RightRect codeSize=1979 且 3 处 stfld requestRecache/" +
            "助手签名解析成功无 byref/负对照不存在 逐字成立才改写；" +
            "漂移/解析失败/异常一律返回原始 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate。" +
            "消除的目标成本主体：ParallelPreDraw 内 rootNode.RecacheRequested 触发的整树递归。" +
            "机制=CachedRecacheRequested 按 rootNode 对象身份记忆化 + 全 4 处 requestRecache 写点 BumpGeneration 失效，" +
            "缓存代龄过期或新 rootNode 才重算，无陈旧；helper 无 byref。不含任何预计提升百分比数字。 框架单选：同靶组保留版为本件，已退役件=G8110（见类头单选声明）。";

        // 判据四：opcode 字节值经 OpCodes.*.Value 实测，拒绝硬编码猜值。
        private static readonly byte OP_LDARG0 = (byte)OpCodes.Ldarg_0.Value;       
        private static readonly byte OP_LDARG1 = (byte)OpCodes.Ldarg_1.Value;       
        private static readonly byte OP_CALL = (byte)OpCodes.Call.Value;            
        private static readonly byte OP_RET = (byte)OpCodes.Ret.Value;              
        private static readonly byte OP_CALLVIRT = (byte)OpCodes.Callvirt.Value;    
        private static readonly byte OP_LDFLD = (byte)OpCodes.Ldfld.Value;          
        private static readonly byte OP_STFLD = (byte)OpCodes.Stfld.Value;          
        private static readonly byte OP_LDC_I4_0 = (byte)OpCodes.Ldc_I4_0.Value;    

        private const int ParallelCodeSize = 346;
        private const int ResetCodeSize = 8;
        private const int DebugCodeSize = 1979;
        private const string SyntheticCheck = "RecacheRequested_G8123_SYNTHETIC_zzz";

        private static Type tTree, tNode;
        private static MethodInfo mParallel, mGetRecache, mResetLambda, mDebugRightRect;
        private static MethodInfo mCached, mBump;
        private static FieldInfo fRootNode, fRequestRecache;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, hits, misses, bumps;

        // 全局失效代龄：任何 requestRecache 写入都会递增，令所有缓存条目下次重算。
        private static int generation;

        // 缓存条目：按 rootNode 对象身份记忆 (generation, value)。
        private sealed class Entry
        {
            internal int gen;
            internal bool value;
        }

        // ConditionalWeakTable：key 为弱引用，rootNode 被 SetDirty 重建/回收后条目自动消失，不泄漏、不陈旧。
        private static readonly ConditionalWeakTable<PawnRenderNode, Entry> cache =
            new ConditionalWeakTable<PawnRenderNode, Entry>();

        // 并发安全：cache 的 TryGetValue+Add 必须在同一把锁内原子完成（见 CachedRecacheRequested）。
        private static readonly object cacheLock = new object();

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 特敏探针：Slot=manifest行号(485)，打点见 CachedRecacheRequested（Transpiler 织入的自身每调用方法）：Entered=入口 / Hit=同代龄缓存命中 / Miss=node 空与未命中或代龄过期重算；其内无 Gate 守卫⇒Fallback 不适用；Invoke 异常 catch 不计。BumpGeneration 仅失效簿记不打点。锁结构与缓存逻辑一字未动。
        private const int Slot = 484;

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mParallel != null) list.Add(mParallel);
            if (mResetLambda != null) list.Add(mResetLambda);
            if (mDebugRightRect != null) list.Add(mDebugRightRect);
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
                tTree = typeof(Verse.PawnRenderTree);
                tNode = typeof(Verse.PawnRenderNode);
                if (tTree == null || tNode == null) return;
                fRootNode = AccessTools.Field(tTree, "rootNode");
                fRequestRecache = AccessTools.Field(tNode, "requestRecache");
                mGetRecache = AccessTools.Method(tNode, "get_RecacheRequested", Type.EmptyTypes, null);
                MethodInfo[] all = tTree.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].Name == "ParallelPreDraw") { mParallel = all[i]; break; }
                }
                
                
                // tTree.GetMethods() 只返回宿主自身方法、取不到嵌套类方法（实测 OLD=0 命中）⇒
                // mResetLambda 恒 null ⇒ G8110 运行时加载被拦截。改遍历宿主程序集所有类型（策略a），
                // 按形态锚「名含 ParallelPreDraw 且含 b__25_0」定位；实测 NEW=1 命中，宿主为该闭包类。
                Type[] allTypes = tTree.Assembly.GetTypes();
                for (int i = 0; i < allTypes.Length && mResetLambda == null; i++)
                {
                    if (allTypes[i] == null) continue;
                    MethodInfo[] mm = allTypes[i].GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                        | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    for (int j = 0; j < mm.Length; j++)
                    {
                        if (mm[j].Name != null && mm[j].Name.IndexOf("ParallelPreDraw", StringComparison.Ordinal) >= 0
                            && mm[j].Name.IndexOf("b__25_0", StringComparison.Ordinal) >= 0)
                        { mResetLambda = mm[j]; break; }
                    }
                }
                // 写点：debug 渲染树查看器 RightRect（LudeonTK），按方法名 + codeSize 定位。
                Assembly asm = tTree.Assembly;
                Type[] types = asm.GetTypes();
                for (int i = 0; i < types.Length; i++)
                {
                    if (types[i] == null) continue;
                    if (types[i].FullName == null || types[i].FullName.IndexOf("DebugRenderTree", StringComparison.Ordinal) < 0) continue;
                    MethodInfo[] mm = types[i].GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                        | BindingFlags.Instance | BindingFlags.Static);
                    for (int j = 0; j < mm.Length; j++)
                    {
                        if (mm[j].Name == "RightRect")
                        { mDebugRightRect = mm[j]; break; }
                    }
                    if (mDebugRightRect != null) break;
                }
                mCached = AccessTools.Method(typeof(G8123), "CachedRecacheRequested", new Type[] { typeof(PawnRenderNode) }, null);
                mBump = AccessTools.Method(typeof(G8123), "BumpGeneration", Type.EmptyTypes, null);
            }
            catch (Exception) { faults++; mParallel = null; mResetLambda = null; mDebugRightRect = null; }
        }

        // 缓存读：命中直接返回；未命中/代龄过期调用原 get_RecacheRequested 计算整树 OR 并写入。
        // 参数 PawnRenderNode 为值引用，无 out/ref/byref（G8053）。
        public static bool CachedRecacheRequested(PawnRenderNode node)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (node == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
            int gen = Volatile.Read(ref generation);
            Entry e;
            // 并发安全修复：TryGetValue+Add 必须同锁原子完成——ParallelPreDraw 为并行绘制路径，两线程
            // 同节点并发未命中时旧实现双双 Add 必抛 ArgumentException 且未捕获穿出被替换调用点（崩溃宿主）；
            // 且新 Entry 的 gen 必须置 -1（generation 自 0 起，默认 0 会被误判命中、直接返回默认 false）。
            lock (cacheLock)
            {
                if (!cache.TryGetValue(node, out e))
                {
                    e = new Entry();
                    e.gen = -1;
                    cache.Add(node, e);
                }
            }
            if (Volatile.Read(ref e.gen) == gen) { Interlocked.Increment(ref hits); if (meter) ModuleProbe.Hit(Slot); return e.value; }
            if (meter) ModuleProbe.Miss(Slot);
            Interlocked.Increment(ref misses);
            bool v = false;
            bool ok = false;
            try
            {
                if (mGetRecache != null)
                {
                    object r = mGetRecache.Invoke(node, null);
                    v = r is bool && (bool)r;
                    ok = true;
                }
            }
            catch (Exception) { v = false; ok = false; }
            // 修复（防缓存毒化）：Invoke 失败（或助手未解析）绝不写缓存——旧实现把失败值 false 以当前 generation
            // 毒化缓存，至下次 generation 递增前每帧误报无需重缓存；不写则下次调用重试自愈。且只在 generation
            // 未在计算后间被递增时才写（按先 value 后 Volatile.Write(gen) 顺序），读者 Volatile 读 gen 命中
            // 即保证 value 已可见，过期代龄条目永不命中。
            if (ok && Volatile.Read(ref generation) == gen)
            {
                e.value = v;
                Volatile.Write(ref e.gen, gen);
            }
            return v;
        }

        // 失效：任何 requestRecache 写入后递增全局代龄，令全部缓存条目下次重算。无参无返回、不改 IL 栈。
        public static void BumpGeneration()
        {
            Interlocked.Increment(ref bumps);
            Interlocked.Increment(ref generation);
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 修复（入参只读）：先 IL.Copy 快照（Core.cs IL.Copy 同款，new CodeInstruction(x) 逐条拷贝），
            // 只改副本 codes；任一守卫失败/异常返回未改动的 snapshot，绝不就地改写入参对象、绝不返回半改写流。
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            List<CodeInstruction> codes = IL.Copy(snapshot);
            try
            {
                Resolve();
                if (original == null || Blocked()) { nops++; return snapshot; }
                if (mGetRecache == null || mCached == null || mBump == null || fRequestRecache == null)
                { nops++; return snapshot; }

                if (original.Equals(mParallel)) return RewriteParallel(codes, snapshot);
                if (original.Equals(mResetLambda)) return RewriteWriter(codes, snapshot, 1);
                if (original.Equals(mDebugRightRect)) return RewriteWriter(codes, snapshot, 3);
                nops++;
                return snapshot;
            }
            catch (Exception)
            {
                faults++;
                return snapshot; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛。
            }
        }

        
        // 入参只读：codes=工作副本（只改它）、snapshot=未改快照；本 helper 任一故障交回 snapshot，
        // 插入途中的异常由外层 Transpiler 的 catch 交回 snapshot，绝不交回半改写的工作副本。
        private static List<CodeInstruction> RewriteParallel(List<CodeInstruction> codes, List<CodeInstruction> snapshot)
        {
            int iCall = -1;
            for (int i = 0; i < codes.Count; i++)
            {
                CodeInstruction c = codes[i];
                if (c.opcode != OpCodes.Callvirt) continue;
                if ((c.operand as MethodInfo) == mGetRecache)
                {
                    if (iCall >= 0) { faults++; return snapshot; }
                    iCall = i;
                }
            }
            if (iCall < 1 || iCall >= codes.Count) { faults++; return snapshot; }
            
            if (codes[iCall - 1].opcode != OpCodes.Ldfld || (codes[iCall - 1].operand as FieldInfo) != fRootNode)
            { faults++; return snapshot; }
            if (codes[iCall - 2].opcode != OpCodes.Ldarg_0) { faults++; return snapshot; }
            // 原地改 opcode/operand，保留 CodeInstruction 对象与 label（零 RemoveAt / 零 Label 当 OpCode）。
            codes[iCall].opcode = OpCodes.Call;
            codes[iCall].operand = mCached;
            rewrites++;
            return codes;
        }

        
        private static List<CodeInstruction> RewriteWriter(List<CodeInstruction> codes, List<CodeInstruction> snapshot, int expected)
        {
            var idx = new List<int>();
            for (int i = 0; i < codes.Count; i++)
            {
                CodeInstruction c = codes[i];
                if (c.opcode != OpCodes.Stfld) continue;
                if ((c.operand as FieldInfo) == fRequestRecache) idx.Add(i);
            }
            if (idx.Count != expected) { faults++; return snapshot; }
            for (int k = idx.Count - 1; k >= 0; k--)
            {
                // 失效递增放在字段写入之后：读线程不可能在 Bump 之后、stfld 之前读到新代龄并用旧值入账
                codes.Insert(idx[k] + 1, new CodeInstruction(OpCodes.Call, mBump));
                rewrites++;
            }
            return codes;
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                HarmonyMethod tr = new HarmonyMethod(typeof(G8123), "Transpiler");
                if (mParallel != null) harmony.Patch(mParallel, transpiler: tr);
                if (mResetLambda != null) harmony.Patch(mResetLambda, transpiler: tr);
                if (mDebugRightRect != null) harmony.Patch(mDebugRightRect, transpiler: tr);
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = checks = hits = misses = bumps = 0; }

        public static string Report()
        {
            return "G8123 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + " hits=" + hits + " misses=" + misses + " bumps=" + bumps + " gen=" + Volatile.Read(ref generation) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 锚点静态校验辅助（与运行时加载同路径 GetILAsByteArray）────────────────────────
        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        private static int CountOp(byte[] il, byte op)
        { int n = 0; for (int i = 0; i < il.Length; i++) if (il[i] == op) n++; return n; }

        // Validate：形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 不检查 State、不加 Gate、不写死 token 字节锚、不解析编译生成字段名。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tTree == null) return "G8123: PawnRenderTree 未解析";
                if (tNode == null) return "G8123: PawnRenderNode 未解析";
                if (mParallel == null) return "G8123: ParallelPreDraw 未解析";
                if (mGetRecache == null) return "G8123: get_RecacheRequested 未解析";
                if (mResetLambda == null) return "G8123: b__25_0 写点未解析";
                if (mDebugRightRect == null) return "G8123: RightRect 写点未解析";
                if (mCached == null || mBump == null) return "G8123: 助手签名未解析";
                if (fRootNode == null || fRequestRecache == null) return "G8123: 字段锚点未解析";

                // 负对照：合成方法名必须解析不到。
                if (AccessTools.Method(tTree, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8123: 负对照误命中";

                
                MethodInfo mi = mParallel as MethodInfo;
                if (mi == null) return "G8123: ParallelPreDraw 非 MethodInfo";
                if (mi.IsStatic) return "G8123: ParallelPreDraw 非实例方法";
                if (!typeof(void).Equals(mi.ReturnType)) return "G8123: ParallelPreDraw 返回类型漂移";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 1 || ps[0].ParameterType != typeof(Verse.PawnDrawParms))
                    return "G8123: ParallelPreDraw 签名漂移";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8123: 模块漂移";
                if (CodeSize(mi) != ParallelCodeSize) return "G8123: ParallelPreDraw codeSize漂移=" + CodeSize(mi);
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != ParallelCodeSize) return "G8123: ParallelPreDraw IL 长度漂移";
                if (il[0] != OP_LDARG0 || il[il.Length - 1] != OP_RET) return "G8123: ParallelPreDraw 首尾字节漂移";
                if (CountOp(il, OP_CALLVIRT) != 10) return "G8123: ParallelPreDraw callvirt计数漂移";
                if (CountOp(il, OP_LDFLD) != 14) return "G8123: ParallelPreDraw ldfld计数漂移";
                if (CountOp(il, OP_CALL) != 15) return "G8123: ParallelPreDraw call计数漂移";
                if (CountOp(il, OP_RET) != 3) return "G8123: ParallelPreDraw ret计数漂移";

                
                if (CodeSize(mResetLambda) != ResetCodeSize) return "G8123: b__25_0 codeSize漂移";
                byte[] rl = mResetLambda.GetMethodBody().GetILAsByteArray();
                if (rl == null || rl.Length != ResetCodeSize) return "G8123: b__25_0 IL 长度漂移";
                if (rl[0] != OP_LDARG1 || rl[rl.Length - 1] != OP_RET) return "G8123: b__25_0 首尾字节漂移";
                if (CountOp(rl, OP_STFLD) != 1) return "G8123: b__25_0 stfld计数漂移";
                if (CountOp(rl, OP_LDC_I4_0) != 1) return "G8123: b__25_0 ldc.i4.0计数漂移";

                
                if (CodeSize(mDebugRightRect) != DebugCodeSize) return "G8123: RightRect codeSize漂移=" + CodeSize(mDebugRightRect);

                // 助手无 byref。
                MethodInfo ch = mCached as MethodInfo;
                if (ch == null || ch.ReturnType != typeof(bool)) return "G8123: CachedRecacheRequested 返回类型漂移";
                ParameterInfo[] hp = ch.GetParameters();
                if (hp == null || hp.Length != 1 || hp[0].ParameterType != typeof(Verse.PawnRenderNode) || hp[0].ParameterType.IsByRef)
                    return "G8123: CachedRecacheRequested 参数形态漂移（byref G8053）";
                // BumpGeneration 助手硬断言（与 Cached 同级，漂移非 null 自 Block，不留误判通过）。
                MethodInfo bh = mBump as MethodInfo;
                if (bh == null || !bh.IsStatic || !typeof(void).Equals(bh.ReturnType) || bh.GetParameters().Length != 0)
                    return "G8123: BumpGeneration 助手形态漂移";

                checks++;
                return null;
            }
            catch (Exception e)
            {
                return "G8123锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "G8123 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults +
                   " checks=" + checks + " hits=" + hits + " misses=" + misses + " bumps=" + bumps +
                   " gen=" + Volatile.Read(ref generation) + " contract=" + ContractId;
        }
    }
}


// Id: G8123
// ContractId: G8123.D8.5.recache-requested-memoize.v1
// Bind: RimLean.G8123.Bind(ModuleState)
// Targets: RimLean.G8123.Targets() / [HarmonyTargetMethods] TargetMethods()
//   = Verse.PawnRenderTree::ParallelPreDraw(PawnDrawParms)（点名方法 c12=1）+
//     Verse.PawnRenderTree+<>c::<ParallelPreDraw>b__25_0（写点）+ debug RightRect（写点）

// Helper: RimLean.G8123.CachedRecacheRequested(PawnRenderNode) / BumpGeneration()（无 byref）
// Validate: RimLean.G8123.Validate()（同路径形态锚，漂移非 null 自 Block，无 State/Gate/token字节锚）
// 复议: 策略列旧值 不建模块·记忆化需可证明失效信号 被真IL正面证据（requestRecache 全 4 处写点可枚举可 hook）推翻（G8013 合法慢路）
