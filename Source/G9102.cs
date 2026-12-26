// ============================================================================
// G9102 · 物件在场判定合并重复地图表读取

//   簇 VC-RH-THING_GET_SPAWNED · 频率 HOT_FRAME

//




//   IL（调用点已解析）：








//        + ToStringAndClear

//



//   也就是 Current.Game != null ? Current.Game.Maps : null。

//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 里把这一次求值要用的东西各取一次：mapIndexOrState 一次（FieldRef 直读，零装箱）、
//   Find.Maps 一次、Maps.Count 一次，然后按原版同一顺序判定：

//   于是正常路径上第二次 Find::get_Maps 被消掉（连带它的 Current.get_Game 与 Game.get_Maps）。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 字段只读一次是安全的：两次读之间只隔 Find.Maps 的求值，而它拿不到 __instance，
//     不可能改这个实例字段；getter 内也没有用户代码插入。
//   · Find.Maps 两次取值必然相同（同一表达式、单线程、中间无用户代码），合并为一次不改变结果。
//   · 三个分支的返回值与原版逐条相同（false / false / true），越界分支不接管。
//   · 错误分支一字未碰：越界时交还原版执行，报文文本、ErrorOnce 的 id 与次数、返回值全由原版产生。
//   · 所有缓存都是 Prefix 内的局部变量，getter 返回即失效：不跨存档、不跨帧、不持有引用。
//   · 不写宿主字段、不碰 Verse.Rand、不加锁、不跨线程（Gate.CanUse 已含主线程判定）。
//   · Prefix 内任何异常一律 return true，交还原版执行。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且声明类型 Verse.Thing / 实例极性（实测 mdStatic=False，


//   mapIndexOrState 字段非空·实例·sbyte /
//   FieldRef 访问器已建立 / Prefix 签名 (Thing, ref bool)。任一条不成立 => 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9102", "物件在场判定合并重复地图表读取", 1, HostGen.V17)]
    public static class G9102
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=模块清单行号（733）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 732;
        public const string ContractId = "G9102.Thing.spawned-merge-maps-read.v1";
        public const string ContractDescription =
            "承载 Verse.Thing::get_Spawned@0x06002A57（实测 codeSize=117 / 39 条指令 / 实例 getter）。\n"
            + "改什么：判一个物件是否在场时，原版先看地图序号是否小于 0，再取一次地图表判空，"
            + "然后又取一次同一个地图表只为读它的元素个数——一次求值里同一张表被取了两遍，"
            + "而每次取表都要先问当前有没有游戏、再问游戏要表。\n"
            + "怎么走：前缀里把地图序号、地图表、表元素个数各取一次，再按原版同样的顺序判定；"
            + "正常路径上第二次取表与紧随其后的取个数被整体消掉。\n"
            + "严格等价：三个分支的返回值与原版逐条相同；序号越界时一律交还原版，"
            + "错误日志的文本、同一 id 的只记一次语义、返回值全部由原版产生；"
            + "缓存只活在前缀的局部变量里，随 getter 返回即失效，不跨帧不跨存档。\n"
            + "安全阀：方法体长度、局部变量类型、异常处理块数、指令字节形态、成员引用计数、"
            + "字段极性与类型任一条不符即不挂载；前缀内任何异常一律放行原版。";

        // ── 实测锚点常数（2026-12-14 对 Assembly-CSharp.dll 只读实算）──────────────
        private const int AnchorIlBytes = 117;

        
        // ⚠️订正（探针实测）：mapIndexOrState 总引用数 旧值 2 → 新值 3。
        
        
        private const int AnchorMapIndexOrStateRefs = 3;
        private const int AnchorMapIndexOrStateLdfld = 3;
        private const int AnchorMapIndexOrStateStfld = 0;
        private const int AnchorGetMapsCalls = 2;
        private const int AnchorGetCountCalls = 1;
        private const int AnchorGetThingIdCalls = 1;
        private const int AnchorHandlerCtorCalls = 1;
        private const int AnchorAppendLiteralCalls = 2;
        private const int AnchorAppendFormattedCalls = 2;
        private const int AnchorToStringAndClearCalls = 1;
        private const int AnchorLogErrorOnceCalls = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo mapIndexOrStateField;
        private static AccessTools.FieldRef<Thing, sbyte> mapIndexOrStateRef;
        private static bool resolved;

        private static long calls, hits, errorPathPasses, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Thing), "get_Spawned", Type.EmptyTypes);
                mapIndexOrStateField = AccessTools.Field(typeof(Thing), "mapIndexOrState");
                
                if (mapIndexOrStateField != null)
                    mapIndexOrStateRef = AccessTools.FieldRefAccess<Thing, sbyte>(mapIndexOrStateField);
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9102", e);
                targetMethod = null;
                mapIndexOrStateField = null;
                mapIndexOrStateRef = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 故不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9102).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9102 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9102 原 Verse.Thing::get_Spawned() 未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.Thing")
                return "G9102 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9102 锚点不是方法";
            if (mi.IsStatic)
                return "G9102 锚点应为实例方法（实测 mdStatic=False），须用 __instance 绑定，不得按静态靶绑 __0";
            if (mi.ReturnType != typeof(bool)) return "G9102 锚点返回类型异常（应为 bool）";
            if (mi.GetParameters().Length != 0) return "G9102 锚点形参形态异常（应为 0 个形参）";

            if (mapIndexOrStateField == null) return "G9102 反射成员 Verse.Thing::mapIndexOrState 缺失";
            if (mapIndexOrStateField.IsStatic) return "G9102 mapIndexOrState 极性异常（应为实例字段）";
            if (mapIndexOrStateField.FieldType != typeof(sbyte)) return "G9102 mapIndexOrState 类型异常（应为 sbyte）";
            if (mapIndexOrStateRef == null) return "G9102 mapIndexOrState 的 FieldRef 访问器未建立";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9102 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9102 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            IList<LocalVariableInfo> locals = body.LocalVariables;
            if (locals == null || locals.Count != 1)
                return "G9102 锚点局部变量数=" + (locals == null ? -1 : locals.Count) + "，要求1";
            if (locals[0].LocalType != typeof(DefaultInterpolatedStringHandler))
                return "G9102 局部变量0应为 DefaultInterpolatedStringHandler";

            IList<ExceptionHandlingClause> ehs = body.ExceptionHandlingClauses;
            if (ehs != null && ehs.Count != 0)
                return "G9102 锚点异常处理块数=" + ehs.Count + "，要求0";

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            string refErr =
                CheckRefs(t, typeof(Thing), "mapIndexOrState", AnchorMapIndexOrStateRefs, "Thing.mapIndexOrState")
                ?? CheckRefs(t, typeof(Thing), "mapIndexOrState", AnchorMapIndexOrStateLdfld, "Thing.mapIndexOrState(ldfld)", 0x7B)
                ?? CheckRefs(t, typeof(Thing), "mapIndexOrState", AnchorMapIndexOrStateStfld, "Thing.mapIndexOrState(stfld)", 0x7D)
                ?? CheckRefs(t, typeof(Verse.Find), "get_Maps", AnchorGetMapsCalls, "Find.get_Maps")
                ?? CheckRefs(t, typeof(List<Map>), "get_Count", AnchorGetCountCalls, "List<Map>.get_Count")
                ?? CheckRefs(t, typeof(Thing), "get_ThingID", AnchorGetThingIdCalls, "Thing.get_ThingID")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), ".ctor", AnchorHandlerCtorCalls, "Handler..ctor")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), "AppendLiteral", AnchorAppendLiteralCalls, "Handler.AppendLiteral")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), "AppendFormatted", AnchorAppendFormattedCalls, "Handler.AppendFormatted")
                ?? CheckRefs(t, typeof(DefaultInterpolatedStringHandler), "ToStringAndClear", AnchorToStringAndClearCalls, "Handler.ToStringAndClear")
                ?? CheckRefs(t, typeof(Log), "ErrorOnce", AnchorLogErrorOnceCalls, "Log.ErrorOnce");
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9102).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9102 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(Thing)
                || pp[1].ParameterType != typeof(bool).MakeByRefType())
                return "G9102 Prefix 形参形态异常（要求 Thing __instance, ref bool __result）";
            return null;
        }

        // 实测 mdStatic=False => 实例靶，用 __instance 绑定（绝不用 __0），__result 由本前缀在接管时写入。
        private static bool Prefix(Thing __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                AccessTools.FieldRef<Thing, sbyte> mapRef = mapIndexOrStateRef;
                if (mapRef == null || __instance == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }

                
                sbyte idx = mapRef(__instance);
                if (idx < 0) { __result = false; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }

                // 原版在这里取第一次地图表；本模块把它留作唯一一次。
                List<Map> maps = Find.Maps;
                if (maps == null) { __result = false; if (meter) ModuleProbe.Hit(Slot); hits++; return false; }

                // 越界：错误分支一字不碰，交还原版（报文、ErrorOnce id 与次数、返回值全由原版产生）。
                if (idx >= maps.Count) { if (meter) ModuleProbe.Miss(Slot); errorPathPasses++; return true; }

                __result = true;
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9102", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static void Clear() { calls = hits = errorPathPasses = fallbacks = 0; }

        public static string Report()
        {
            return "G9102 进入=" + calls + "｜接管=" + hits
                 + "｜错误支放行=" + errorPathPasses + "｜异常回落=" + fallbacks;
        }

        // 实测结构锚：把两个判定的指令字节逐位钉死（含短跳转位移量）。索引全部来自当前程序集的反汇编清单。
        private static string CheckShape(byte[] il)
        {
            if (il.Length < 89) return "G9102 形态漂移：方法体短于锚点最小长度";
            if (il[0] != 0x02 || il[1] != 0x7B) return "G9102 形态漂移：开头不是 ldarg.0+ldfld";
            if (il[6] != 0x16 || il[7] != 0x32 || il[8] != 0x07) return "G9102 形态漂移：idx<0 守卫不是 ldc.i4.0+blt.s(+7)";
            if (il[9] != 0x28 || il[14] != 0x2D || il[15] != 0x02) return "G9102 形态漂移：地图表空判不是 call+brtrue.s(+2)";
            if (il[16] != 0x16 || il[17] != 0x2A) return "G9102 形态漂移：空判失败支不是 ldc.i4.0+ret";
            if (il[18] != 0x02 || il[19] != 0x7B) return "G9102 形态漂移：第二段不是 ldarg.0+ldfld";
            if (il[24] != 0x28) return "G9102 形态漂移：第二次地图表取值不是 call";
            if (il[29] != 0x6F) return "G9102 形态漂移：元素个数不是 callvirt";
            if (il[34] != 0x2F || il[35] != 0x02) return "G9102 形态漂移：越界判定不是 bge.s(+2)";
            if (il[36] != 0x17 || il[37] != 0x2A) return "G9102 形态漂移：成功支不是 ldc.i4.1+ret";
            
            if (il[87] != 0x02 || il[88] != 0x7B) return "G9102 形态漂移：错误分支缺 ldarg.0+ldfld";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            return CheckRefs(host, owner, member, expected, tag, 0);
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag, byte onlyOpcode)
        {
            int n = CountRefs(host, owner, member, onlyOpcode);
            if (n == expected) return null;
            return "G9102 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数。
        
        private static int CountRefs(MethodBase host, Type owner, string member)
        {
            return CountRefs(host, owner, member, 0);
        }

        
        private static int CountRefs(MethodBase host, Type owner, string member, byte onlyOpcode)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        // 方法规格 token 的具体实例化已编码在签名内；宿主无泛型上下文时用占位实参满足安全解析守卫，按名/声明类型计数与旧 ResolveMember(null) 口径一致。
        if ((typeArgs == null || typeArgs.Length == 0) && (methodArgs == null || methodArgs.Length == 0))
        {
            typeArgs = new Type[] { typeof(object) };
            methodArgs = new Type[] { typeof(object) };
        }
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
            if (onlyOpcode != 0 && ins.OpCode != onlyOpcode) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
            if (m == null || m.Name != member) continue;
            Type dt = m.DeclaringType;
            if (dt == null) continue;
            if (dt == owner) { n++; continue; }
            if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
        }
        return n;
    }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9102", e); return null; }
        }
    }
}
