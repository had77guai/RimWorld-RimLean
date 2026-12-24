// ============================================================================
// G9218 · GenStep_ScattererBestFit::TryFindScatterCell(Verse.Map, ref Verse.IntVec3)

//   频率：冷启动（COLD_BOOT）

//   ExactKey: Assembly-CSharp::RimWorld.GenStep_ScattererBestFit::

//


//   形参: (1) Verse.Map map   (2) ref Verse.IntVec3 result   返回 Boolean
//   codeSize 359 · 128 条指令 · fat 方法头 12 字节 · 局部槽 10 个


















//
// ---- 成本本体 ---------------------------------------------------------------


//   故这是本方法唯一随规模增长的重复属性读取。Map.Center / Map.Size 都是只读属性：
//   前者是 Size 的纯函数，后者是本方法期间不变的布局字段。
//
// ---- 机制 -------------------------------------------------------------------

//   就地改成 call 静态缓存读取器（栈效应相同：接收者 Map 自然成为静态方法实参），
//   读取器首次使用时把 Center/Size 一起取进 [ThreadStatic] 缓存、之后直接返回，
//   Postfix 作废缓存。缓存未命中或 Map 身份不符时，读取器原样调用 m.Center / m.Size
//   ⇒ 任何异常路径都逐字回落到实体属性（等于未打补丁）。
//
// ---- 严格等价性论证 ---------------------------------------------------------
//   1 纯读：Map.Center / Map.Size 只读布局字段，不写宿主状态、不消耗 Rand、不触发事件。
//   2 不变性：本方法与被调方（CanScatterAt 虚方法）只读地形/事物并写两个私有静态字段，
//     全程不改地图尺寸 ⇒ 同一次调用内多次读取必得同一值。
//   3 作用域：缓存按调用作废（Prefix）与清空（Postfix）；嵌套重入时内层覆盖外层缓存，
//     外层后续读取因 Map 身份不符而回落实体属性 ⇒ 只损失缓存、不返回错值。
//   4 线程：缓存字段全部 [ThreadStatic]，不跨线程共享；计数器仅作诊断。

//     labels 与 blocks 原样拷到新指令上；不新增局部变量、不重排指令。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   只消除重复属性读取。CanScatterAt 的虚派发、Rand 消耗次数与顺序、best-fit 的
//   私有静态字段读写、日志分支一律原样不动。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9218", "散布器最佳拟合：地图中心与尺寸一次缓存，双层候选循环不再重复取属性", 1, HostGen.V17)]
    public static class G9218
    {
        public static ModuleState State;
        private const int Slot = 602;

        public const string ContractId = "G9218.VC-RH-MAPGEN_STEP_CELL_SCAN.scattererbestfit-center-cache.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.GenStep_ScattererBestFit::TryFindScatterCell(Verse.Map,ref Verse.IntVec3)@0x0600D0B8"
            + "（1.7 实测：实例方法 mdStatic=False / 形参 map、ref result / 返回 Boolean / codeSize 359 / 128 条指令）。"
            + "消除的成本：最内层候选循环每轮都 callvirt Map::get_Center（getter 内再读 Size 两次做除法），入口另各有 2 次 get_Center / get_Size。"
            + "做法：Transpiler 把这些调用点就地换成静态读取器，读取器首次使用时把 map.Center / map.Size 取进线程静态缓存，Prefix/Postfix 按调用作废。"
            + "行为严格等价依据：两个属性都是只读布局字段的纯函数，本方法及其被调方全程不改地图尺寸 ⇒ 同一次调用内恒定；缓存按调用作用域，Map 身份不符即回落实体属性，嵌套重入只损失缓存不返回错值。"
            + "安全阀：宿主形态漂移、锚点自校准失败、缓存未命中或 Map 为空时一律回落实体属性（逐字等于未打补丁）。"
            + "触发条件：地图生成期散布器逐候选格搜寻落点。";

        private static MethodInfo targetMethod;
        private static MethodInfo mapCenterGetter;
        private static MethodInfo mapSizeGetter;
        private static MethodInfo cachedCenterMethod;
        private static MethodInfo cachedSizeMethod;
        private static bool resolved;

        // 单次调用内的缓存（按线程隔离，避免跨线程串味）。全部无初始化器：不触碰运行态。
        [ThreadStatic] private static Map cacheMap;
        [ThreadStatic] private static IntVec3 cacheCenter;
        [ThreadStatic] private static IntVec3 cacheSize;
        [ThreadStatic] private static bool cacheReady;

        // 诊断读数（不参与行为）
        private static long hits;
        private static long misses;
        private static long guardedFallbacks;
        private static int rewrittenCenterSites;
        private static int rewrittenSizeSites;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径重试反射
            try
            {
                targetMethod = AccessTools.Method(typeof(GenStep_ScattererBestFit), "TryFindScatterCell",
                    new Type[] { typeof(Map), typeof(IntVec3).MakeByRefType() }, null);
                mapCenterGetter = AccessTools.PropertyGetter(typeof(Map), "Center");
                mapSizeGetter = AccessTools.PropertyGetter(typeof(Map), "Size");
                cachedCenterMethod = AccessTools.Method(typeof(G9218), "CachedCenter", new Type[] { typeof(Map) }, null);
                cachedSizeMethod = AccessTools.Method(typeof(G9218), "CachedSize", new Type[] { typeof(Map) }, null);
            }
            catch (Exception)
            {
                targetMethod = null;
                mapCenterGetter = null;
                mapSizeGetter = null;
                cachedCenterMethod = null;
                cachedSizeMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：显式 Install(Harmony) 手动逐靶挂载（Core 分派优先走它），
        // 故本类不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G9218), "Prefix", null, null);
            MethodInfo post = AccessTools.Method(typeof(G9218), "Postfix", null, null);
            MethodInfo trans = AccessTools.Method(typeof(G9218), "Transpiler", null, null);
            if (pre == null || trans == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post),
                transpiler: new HarmonyMethod(trans));
        }

        // 缓存键＝(Map 身份, 调用作用域)。命中即返回入口读到的值；未命中一律回落实体属性。
        private static IntVec3 CachedCenter(Map m)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return m.Center; } // 禁用态：直取，不缓存
            if (cacheReady && ReferenceEquals(m, cacheMap))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cacheCenter;
            }
            if (m == null) return m.Center; // 与原调用点同型：空引用即抛 NullReferenceException
            cacheMap = m;
            cacheCenter = m.Center;
            cacheSize = m.Size;
            cacheReady = true;
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            return cacheCenter;
        }

        private static IntVec3 CachedSize(Map m)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return m.Size; } // 禁用态：直取，不缓存
            if (cacheReady && ReferenceEquals(m, cacheMap))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cacheSize;
            }
            if (m == null) return m.Size;
            cacheMap = m;
            cacheCenter = m.Center;
            cacheSize = m.Size;
            cacheReady = true;
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            return cacheSize;
        }

        [HarmonyPrefix]
        private static void Prefix(Map map)
        {
            cacheReady = false;
            cacheMap = null;
        }

        [HarmonyPostfix]
        private static void Postfix()
        {
            cacheReady = false;
            cacheMap = null;
        }

        
        // 同一位置的栈效应完全相同（接收者 Map 变成唯一实参），分支与异常块原样跟随。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (cachedCenterMethod == null || cachedSizeMethod == null) return original;
                List<CodeInstruction> work = new List<CodeInstruction>(original.Count);
                int nCenter = 0;
                int nSize = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction ci = original[i];
                    MethodInfo callee = ci.operand as MethodInfo;
                    if (callee != null && ci.opcode == OpCodes.Callvirt && callee.DeclaringType == typeof(Map))
                    {
                        bool isCenter = callee.Name == "get_Center";
                        bool isSize = callee.Name == "get_Size";
                        if (isCenter || isSize)
                        {
                            CodeInstruction ni = new CodeInstruction(OpCodes.Call, isCenter ? cachedCenterMethod : cachedSizeMethod);
                            ni.labels.AddRange(ci.labels);
                            ni.blocks.AddRange(ci.blocks);
                            work.Add(ni);
                            if (isCenter) nCenter++; else nSize++;
                            continue;
                        }
                    }
                    work.Add(ci);
                }
                rewrittenCenterSites = nCenter;
                rewrittenSizeSites = nSize;
                return work;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                return original;
            }
        }

        private static Type ParamType(MethodInfo m, string name)
        {
            if (m == null) return null;
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++) if (ps[i].Name == name) return ps[i].ParameterType;
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9218 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9218 目标方法缺失：GenStep_ScattererBestFit::TryFindScatterCell(Map, ref IntVec3)";
            if (t.DeclaringType != typeof(GenStep_ScattererBestFit))
                return "G9218 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9218 目标极性错误：实测 TryFindScatterCell 为实例方法（mdStatic=False）";
            if (t.ReturnType != typeof(bool))
                return "G9218 目标返回类型异常：" + t.ReturnType.FullName + "，实测 Boolean";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Map) || ps[1].ParameterType != typeof(IntVec3).MakeByRefType())
                return "G9218 目标形参异常：要求 (Verse.Map, ref Verse.IntVec3)";
            if (ps[0].Name != "map" || ps[1].Name != "result")
                return "G9218 形参名异常：" + ps[0].Name + "," + ps[1].Name + "，实测 map,result（Prefix 形参必须逐字一致）";
            if (t.Module == null || t.Module.Name != "Assembly-CSharp.dll")
                return "G9218 目标不在 Assembly-CSharp.dll";
            if (mapCenterGetter == null || mapSizeGetter == null)
                return "G9218 反射成员缺失：Map::get_Center / Map::get_Size 未解析";
            if (cachedCenterMethod == null || cachedSizeMethod == null)
                return "G9218 缓存读取器缺失：CachedCenter / CachedSize 未解析";

            
            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(t, out ins, out err))
                return "G9218 锚点失败：TryFindScatterCell 方法体不可解码 " + err;
            int centerAll = 0, centerCallvirt = 0, sizeAll = 0, sizeCallvirt = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodInfo callee = ins[i].Operand as MethodInfo;
                if (callee == null || callee.DeclaringType != typeof(Map)) continue;
                if (callee.Name == "get_Center") { centerAll++; if (ins[i].Op == OpCodes.Callvirt) centerCallvirt++; }
                else if (callee.Name == "get_Size") { sizeAll++; if (ins[i].Op == OpCodes.Callvirt) sizeCallvirt++; }
            }
            if (centerAll == 0)
                return "G9218 锚点失败：方法体内已无 Map::get_Center 调用点（缓存对象消失，模块等于空转）";
            if (centerCallvirt != centerAll)
                return "G9218 锚点失败：Map::get_Center 共 " + centerAll + " 处，其中 callvirt 仅 " + centerCallvirt + " 处；转译器只改写 callvirt，其余形态会漏改";
            if (sizeCallvirt != sizeAll)
                return "G9218 锚点失败：Map::get_Size 共 " + sizeAll + " 处，其中 callvirt 仅 " + sizeCallvirt + " 处；转译器只改写 callvirt，其余形态会漏改";
            if (S062IlScan.CountCall(t, "get_Center", "Map") != centerAll)
                return "G9218 锚点失败：get_Center 两种计数方式不一致（逐指令 " + centerAll + " vs 计数接口 " + S062IlScan.CountCall(t, "get_Center", "Map") + "）";
            // 把真转译器在真 IL 上跑一遍（纯函数、不改宿主），要求每个调用点都被改写
            int addressableCenter, addressableSize;
            if (!DryRunRewrite(ins, out addressableCenter, out addressableSize))
                return "G9218 锚点失败：转译器在实际 IL 上抛异常";
            if (addressableCenter != centerAll)
                return "G9218 锚点失败：转译器只改写 " + addressableCenter + " / " + centerAll + " 处 Map::get_Center";
            if (addressableSize != sizeAll)
                return "G9218 锚点失败：转译器只改写 " + addressableSize + " / " + sizeAll + " 处 Map::get_Size";

            // ── Prefix / Postfix / Transpiler 签名 ──
            MethodInfo pre = AccessTools.Method(typeof(G9218), "Prefix", null, null);
            if (pre == null || !pre.IsStatic || pre.ReturnType != typeof(void))
                return "G9218 Prefix 方法签名异常";
            if (ParamType(pre, "map") != typeof(Map))
                return "G9218 Prefix 形参名机械闸：未按宿主形参名注入 Verse.Map map";
            MethodInfo post = AccessTools.Method(typeof(G9218), "Postfix", null, null);
            if (post == null || !post.IsStatic || post.ReturnType != typeof(void) || post.GetParameters().Length != 0)
                return "G9218 Postfix 方法签名异常";
            MethodInfo tr = AccessTools.Method(typeof(G9218), "Transpiler", null, null);
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9218 Transpiler 方法签名异常";

            // ── 负对照：伪造方法名必须解析不到 ──
            if (AccessTools.Method(typeof(GenStep_ScattererBestFit), "TryFindScatterCell_G9218_FABRICATED",
                    new Type[] { typeof(Map), typeof(IntVec3).MakeByRefType() }, null) != null)
                return "G9218 负对照失败：伪造方法名被解析到";

            return null;
        }

        // 把真转译器跑在已解码的宿主指令上，回读它改写了几处（不改宿主、不挂补丁）。
        private static bool DryRunRewrite(List<S062IlScan.Ins> ins, out int nCenter, out int nSize)
        {
            nCenter = 0;
            nSize = 0;
            try
            {
                List<CodeInstruction> list = new List<CodeInstruction>(ins.Count);
                for (int i = 0; i < ins.Count; i++) list.Add(new CodeInstruction(ins[i].Op, ins[i].Operand));
                List<CodeInstruction> after = new List<CodeInstruction>(Transpiler(list));
                nCenter = rewrittenCenterSites;
                nSize = rewrittenSizeSites;
                if (after.Count != ins.Count) { nCenter = -1; nSize = -1; return false; }
                return true;
            }
            catch (Exception)
            {
                guardedFallbacks++;
                nCenter = -1;
                nSize = -1;
                return false;
            }
        }

        public static string Report()
        {
            return "G9218 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks
                + " rewrittenCenter=" + rewrittenCenterSites + " rewrittenSize=" + rewrittenSizeSites
                + " targets=" + Targets().Length;
        }
    }
}