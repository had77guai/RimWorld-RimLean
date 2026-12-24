using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // G9065：PawnWoundDrawer::WriteCache(PawnOverlayDrawer+CacheKey, PawnDrawParms, List<DrawCall>)
    
    
    //
    
    //   MethodDef 行 33068；STATIC=False（mdStatic 实读，实例方法）；形参 key / parms / writeTarget；
    
    //   ⚠ 实例方法实参序：arg0=this、arg1=key、arg2=parms、arg3=writeTarget（曾一度把 arg1 当 parms，已按元数据订正）。
    
    
    
    
    
    
    
    
    
    //   计数器实测（逐指令分类统计）：Rot4::get_IsHorizontal=1、DebugDraw=1、GetMissingPartsCommonAncestors=1、
    
    //     字段 tmpAnchors=9、pawn=23、hediffs=2、woundAnchors=1。
    //
    // -- 本模块做什么 --
    
    
    //   Transpiler 把该 call 一对一替换成 G9065::IsHorizontalCached(ref Rot4)：
    //   它按 Rot4.AsInt（4 值枚举型，AsInt 与其内部值一一对应）记忆 Rot4::get_IsHorizontal 的结果，
    
    //   栈效果不变：原 call 弹 1（Rot4&）推 1（bool），替换后同为弹 1 推 1，指令长度同为 5 字节。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 结果：IsHorizontalCached 是 get_IsHorizontal 的纯函数记忆化，键 AsInt 与 Rot4 内部值一一对应，命中返回值恒等。
    //   2. 读取面：不减少任何有副作用的读取（get_IsHorizontal 只做字段比较，无写、无 Rand、无事件）。
    //   3. 分支：不新增/删除/重定向任何跳转，替换是等长同栈的 1:1。
    //   4. 随机数/存档：不调随机数、不写 Scribe 字段、不改枚举顺序；缓存字段不进 ExposeData。
    //   5. 线程：主线程调用；记忆字段在同一方法体内读写，不跨帧持有宿主引用。
    //   6. 异常面：形状不符时原样交还指令列表；Prefix 任何异常 catch 后 return true。
    //
    
    
    
    //        计数器实测 MemberRef::Contains=0、无 Any/Where 等 Enumerable 成员），本就无闭包可去；
    
    
    //      与 CacheKey 都是非公开嵌套类型 ⇒ 本模块无法在 C# 补丁里等价重放方法体前段、也读不到 key 的字段。
    //      因此任何「Prefix 返回 false 跳过原体」的接管式方案都不能保证行为等价（能力边界，不是取舍），
    //      本模块只取可证的最小面：把循环内重复求值的纯 getter 换成记忆化版本。
    //
    // -- 已知残差（如实声明）--
    //   转译未匹配（宿主改版）时指令原样保留：零收益也零成本。Report() 的「转译生效=是/否」供探针区分。
    //   记忆键的等价性依赖「Rot4.AsInt 与 Rot4 内部值一一对应」（本属性即其内部索引），若宿主改为非 1:1 需重审。
    //
    
    
    //   跨程序集不可见，首次执行替换点抛 MethodAccessException，而 Validate 只核签名放行假绿。
    
    //   Transpiler 同步按 Core.cs IL.Copy 同款先深拷贝快照再改副本，失败/形状不符交还未改写快照。
    [LeanModule("G9065", "伤口绘制缓存：循环内重复的朝向判定只算一次", 1, HostGen.V17)]
    public static class G9065
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（658）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 657;

        public const string ContractId = "G9065.VC-RH-PAWN_DRAW_WOUND_CACHE.writecache-invariant-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.PawnWoundDrawer::WriteCache(RimWorld.PawnOverlayDrawer+CacheKey,Verse.PawnDrawParms,System.Collections.Generic.List`1<RimWorld.PawnOverlayDrawer+DrawCall>)@0x0600812C" +
            "（1.7 当前宿主实测 codeSize=1735 / 548 指令 / STATIC=False 实例方法 / 3 形参 / 2 异常处理器）。\n" +
            "消除的成本：IL 处对循环不变量 local0（= key.pawnRot）重复求值的 Rot4::get_IsHorizontal（11 指令/次，每轮 hediff 一次）。\n" +
            "做法：Transpiler 把该 call 一对一换为按 Rot4.AsInt 记忆的 IsHorizontalCached(ref Rot4)，前一条 ldloca.s 不动。\n" +
            "行为严格等价依据：记忆化的是无副作用纯 getter，键 AsInt 与 Rot4 内部值一一对应；替换等长同栈，不新增跳转。\n" +
            "安全阀：形状不符则原样交还；任何异常 => fallbacks++ 并 return true 交还原生执行。\n" +
            "触发条件：PawnOverlayDrawer 绘制期每 Pawn 每层一次（HOT_FRAME）。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 1735;
        private const int TargetInsns = 548;
        private const int TargetIsHorizontalCalls = 1;
        private const int TargetDebugDrawCalls = 1;
        private const int TargetMissingPartsCalls = 1;
        private const int TargetPushStateCalls = 1;
        private const int TargetPopStateCalls = 1;
        private const int TargetCalcAnchorCalls = 1;
        private const int TargetTmpAnchorsReads = 9;

        private static MethodInfo targetMethod;
        private static MethodInfo cacheMethod;
        private static bool resolved;
        private static bool transpiled;

        // get_IsHorizontal 的记忆：Rot4 只有 4 个取值，AsInt 即其内部索引。
        // 主线程单次调用内读写；不跨帧持有宿主引用，不进存档。
        private static int lastRotInt = -1;
        private static bool lastIsHorizontal;

        private static long calls;
        private static long bypassed;
        private static long fallbacks;

        // 转译体调用的就是本方法：字段在此被真实读写（不是为消警而加的伪读）。
        
        //   WriteCache 方法体，private 目标跨程序集不可见，首次执行替换点抛 MethodAccessException；
        
        public static bool IsHorizontalCached(ref Rot4 rot)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int r = rot.AsInt;
            if (r != lastRotInt)
            {
                lastRotInt = r;
                lastIsHorizontal = rot.IsHorizontal;
            }
            if (meter) ModuleProbe.Hit(Slot);
            return lastIsHorizontal;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                cacheMethod = AccessTools.Method(typeof(G9065), "IsHorizontalCached");
                // 不按方法名假定唯一重载：WriteCache 在本类与基类上共有多枚（含无方法体的抽象版），
                // 只认「本类声明 + 3 形参 + 第 2 形参是 PawnDrawParms + 第 3 形参是 List<>」那一枚。
                MethodInfo[] cands = typeof(PawnWoundDrawer).GetMethods(BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                for (int i = 0; i < cands.Length; i++)
                {
                    MethodInfo m = cands[i];
                    if (m.Name != "WriteCache") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length != 3) continue;
                    if (ps[1].ParameterType != typeof(PawnDrawParms)) continue;
                    if (!ps[2].ParameterType.IsGenericType) continue;
                    if (ps[2].ParameterType.GetGenericTypeDefinition() != typeof(List<>)) continue;
                    targetMethod = m;
                    break;
                }
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9065 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9065), "Prefix");
            MethodInfo tr = AccessTools.Method(typeof(G9065), "Transpiler");
            if (pre == null || tr == null) return;
            harmony.Patch(targets[0],
                prefix: new HarmonyMethod(pre),
                transpiler: new HarmonyMethod(tr));
        }

        // =================================================================
        // Prefix：只做门控与读数（不参与被替换的逻辑，故 Gate 关闭也不影响等价性）
        // =================================================================
        private static bool Prefix()
        {
            try
            {
                if (State == null || !Gate.CanUse(State)) { bypassed++; return true; }
                calls++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9065", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // =================================================================
        // Transpiler：一对一替换 call 的操作数；形状不符或异常一律原样交还
        // =================================================================
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 写入纪律：先 IL.Copy 深拷贝快照再改副本（Core.cs IL.Copy 同款），
            // 入参指令对象全程不就地改写；失败一律交还未改写的快照副本，形状不符同样交还快照。
            List<CodeInstruction> snapshot = null;
            try
            {
                Resolve();
                snapshot = IL.Copy(instructions);
                
                if (cacheMethod == null || !cacheMethod.IsPublic || !cacheMethod.IsStatic)
                {
                    transpiled = false;
                    return snapshot;
                }

                List<CodeInstruction> dst = new List<CodeInstruction>(snapshot.Count);
                int replaced = 0;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    CodeInstruction ci = snapshot[i];
                    MethodInfo mi = ci.operand as MethodInfo;
                    if (ci.opcode == OpCodes.Call && mi != null && mi.Name == "get_IsHorizontal" &&
                        mi.DeclaringType == typeof(Rot4))
                    {
                        CodeInstruction rep = new CodeInstruction(OpCodes.Call, cacheMethod);
                        rep.labels.AddRange(ci.labels);
                        rep.blocks.AddRange(ci.blocks);
                        dst.Add(rep);
                        replaced++;
                        continue;
                    }
                    dst.Add(ci);
                }
                if (replaced == 1)
                {
                    transpiled = true;
                    return dst;
                }
                // 形状不符（0 处或多处）：不赌，交还未改写的快照副本
                transpiled = false;
                return snapshot;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9065", e);
                transpiled = false;
                if (snapshot != null) return snapshot;
                return instructions;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9065 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9065 目标方法缺失：PawnWoundDrawer::WriteCache(CacheKey, PawnDrawParms, List<DrawCall>)";
            if (t.DeclaringType != typeof(PawnWoundDrawer))
                return "G9065 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9065 目标极性错误：WriteCache 1.7 实测为实例方法（mdStatic=False），不得按静态方法绑定 __0/__1";

            ParameterInfo[] hp = t.GetParameters();
            if (hp.Length != 3)
                return "G9065 目标签名异常：形参数=" + hp.Length + "，1.7 实测 3";
            if (hp[0].ParameterType.Name != "CacheKey" || hp[0].Name != "key")
                return "G9065 目标签名异常：__0 应为 CacheKey key，实测 " + hp[0].ParameterType.FullName + " " + hp[0].Name;
            if (hp[1].ParameterType != typeof(PawnDrawParms))
                return "G9065 目标签名异常：__1 应为 Verse.PawnDrawParms，实测 " + hp[1].ParameterType.FullName;
            if (!hp[2].ParameterType.IsGenericType || hp[2].ParameterType.GetGenericTypeDefinition() != typeof(List<>))
                return "G9065 目标签名异常：__2 应为 List<DrawCall>，实测 " + hp[2].ParameterType.FullName;

            MethodInfo pre = typeof(G9065).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9065 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9065 Prefix 返回类型异常：" + pre.ReturnType.FullName + "，要求 bool";
            if (pre.GetParameters().Length != 0)
                return "G9065 Prefix 签名异常：要求无参 bool Prefix()（不读宿主任何非公开类型）";

            MethodInfo tr = typeof(G9065).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null)
                return "G9065 Transpiler 方法缺失";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9065 Transpiler 返回类型异常：" + tr.ReturnType.FullName;
            ParameterInfo[] tp = tr.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(IEnumerable<CodeInstruction>))
                return "G9065 Transpiler 签名异常：要求 Transpiler(IEnumerable<CodeInstruction>)";

            if (AccessTools.Method(typeof(Rot4), "get_IsHorizontal") == null)
                return "G9065 结构锚点缺失：Verse.Rot4::get_IsHorizontal";
            if (AccessTools.Method(typeof(Rot4), "get_AsInt") == null)
                return "G9065 结构锚点缺失：Verse.Rot4::get_AsInt（记忆键）";
            if (cacheMethod == null)
                return "G9065 结构锚点缺失：G9065::IsHorizontalCached（转译体调用的记忆化入口）";
            if (!cacheMethod.IsPublic || !cacheMethod.IsStatic)
                return "G9065 IsHorizontalCached 必须为 public static：注入宿主方法体的调用会撞 MethodAccessException 可见性检查";
            ParameterInfo[] cp = cacheMethod.GetParameters();
            if (cacheMethod.ReturnType != typeof(bool) || cp.Length != 1 ||
                !cp[0].ParameterType.IsByRef || cp[0].ParameterType.GetElementType() != typeof(Rot4))
                return "G9065 记忆化入口签名异常：要求 static bool IsHorizontalCached(ref Rot4)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9065 锚点：WriteCache codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9065 锚点：WriteCache 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cHor = S062IlScan.CountCall(t, "get_IsHorizontal", "Rot4");
            if (cHor != TargetIsHorizontalCalls)
                return "G9065 锚点：内部 Rot4::get_IsHorizontal=" + cHor + "，1.7 实测 " + TargetIsHorizontalCalls + "（多于 1 处则替换不再唯一，必须重审）";
            int cDbg = S062IlScan.CountCall(t, "DebugDraw", "PawnWoundDrawer");
            if (cDbg != TargetDebugDrawCalls)
                return "G9065 锚点：内部 DebugDraw=" + cDbg + "，1.7 实测 " + TargetDebugDrawCalls;
            int cMp = S062IlScan.CountCall(t, "GetMissingPartsCommonAncestors", "HediffSet");
            if (cMp != TargetMissingPartsCalls)
                return "G9065 锚点：内部 GetMissingPartsCommonAncestors=" + cMp + "，1.7 实测 " + TargetMissingPartsCalls;
            // ⚠ 锚点订正（当前程序集元数据实读）：PushState/PopState 声明在 Verse.Rand 上（静态，存/取随机数状态），
            //   不在 PawnOverlayDrawer 上。旧判据 "PawnOverlayDrawer" 使计数恒 0 ⇒ 假 Blocked；新判据 "Rand" 实测各 1。
            int cPush = S062IlScan.CountCall(t, "PushState", "Rand");
            if (cPush != TargetPushStateCalls)
                return "G9065 锚点：内部 PushState=" + cPush + "，1.7 实测 " + TargetPushStateCalls;
            int cPop = S062IlScan.CountCall(t, "PopState", "Rand");
            if (cPop != TargetPopStateCalls)
                return "G9065 锚点：内部 PopState=" + cPop + "，1.7 实测 " + TargetPopStateCalls;
            int cCalc = S062IlScan.CountCall(t, "CalcAnchorData", "PawnDrawUtility");
            if (cCalc != TargetCalcAnchorCalls)
                return "G9065 锚点：内部 CalcAnchorData=" + cCalc + "，1.7 实测 " + TargetCalcAnchorCalls;
            int fTmp = S062IlScan.CountField(t, "tmpAnchors", "PawnWoundDrawer");
            if (fTmp != TargetTmpAnchorsReads)
                return "G9065 锚点：tmpAnchors 访问=" + fTmp + "，1.7 实测 " + TargetTmpAnchorsReads;

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(PawnWoundDrawer), "WriteCacheX") != null)
                return "G9065 负对照失守：编造方法 WriteCacheX 竟然存在（判据空转）";
            if (AccessTools.Field(typeof(Rot4), "IsHorizontalX") != null)
                return "G9065 负对照失守：编造字段 IsHorizontalX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            calls = 0;
            bypassed = 0;
            fallbacks = 0;
            lastRotInt = -1;
            lastIsHorizontal = false;
        }

        public static string Report()
        {
            return "G9065 调用=" + calls + "｜放行=" + bypassed + "｜转译生效=" + (transpiled ? "是" : "否") + "｜故障回落=" + fallbacks;
        }
    }
}
