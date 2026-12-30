// ============================================================================
// G9112 · 场景抓取目标字典命中的帧内直映射槽

//   簇 VC-W4-SCENE_GRAB_TARGET_GPU_BARRIERS · 频率 HOT_FRAME

//


//   1 形参（SceneGrabPoint）· 返回 RenderTexture · mdPrivate









//

//   · 命中路径每次都做一遍 Dictionary<SceneGrabPoint,RenderTexture>::TryGetValue：
//     RuntimeHelpers.GetHashCode 取哈希 + 桶探测 + 键相等判定，只为拿回一个早已存在的对象。
//   · 字符串拼装（"SceneGrab_" + point.Name）与 new RenderTexture 只在未命中分支，属冷路径，
//     本模块一字不动、不延后、不重排。
//   · 全类型调用者普查：GetOrCreateTarget 只被 RecordGrab 调用（每帧每个抓取点一次）。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix + Postfix 组合（不改原体任何一条指令）：
//     · Prefix：以 (帧号, 宿主实例, point 引用, targets 字典实例, 条目数) 作守卫，全部命中就
//       直接把上一帧槽里记下的 RenderTexture 交回（return false 跳过原体）。
//     · Postfix：原体正常跑完后，把 (帧号, 宿主, point, 字典, 条目数, 结果) 记进单槽。
//   守卫里有任一不符即不接管、原体照常执行（最多退化成不命中，绝不会给出错值）。
//   状态只写在 [ThreadStatic] 字段里：不写宿主、不碰 Rand、不加锁。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 命中时交回的正是上一次原体亲自从 targets 里取出的同一个引用；守卫保证这期间
//     targets 实例未变、条目数未变、帧未变、point 未变。
//   · targets 的唯一写入面（当前程序集全方法扫描）：GetOrCreateTarget 自己的 set_Item（只对新键，
//     条目数必增）与 Dispose 里的 Clear（条目数归零并逐个 Dispose 纹理）。两者都会改变条目数
//     ⇒ 条目数守卫必然失效重算，不会交回已移除或已释放的对象。
//   · 未命中路径完全不动：TryGetValue、String::Concat、new RenderTexture、set_Item、
//     AttachToPoint 与返回值逐位等价；真实 GPU 纹理分配一次不省。
//   · Postfix 只读 __result 写自己的槽，不碰宿主状态；其中任何异常都被吞掉并记数。
//   · 前缀内任何异常一律 return true，交还原版执行。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且声明类型 SceneGrabTargets / 实例极性 / 返回 RenderTexture /
//   1 形参精确类型 / targets 字段非空且非静态且类型为 Dictionary<SceneGrabPoint,RenderTexture> /
//   方法体长度 84 / 局部变量 2 / 异常块 0 / 指令字节形态锚 / 成员引用计数 / Prefix 与 Postfix 签名。
//   任一条不成立 => 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9112", "场景抓取目标字典命中的帧内直映射槽", 1, HostGen.V17)]
    public static class G9112
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（582）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 579;
        public const string ContractId = "G9112.SceneGrabTargets.get-or-create-target-slot.v1";
        public const string ContractDescription =
            "承载 SceneGrabTargets::GetOrCreateTarget(SceneGrabPoint)@0x06000EB3（当前版本为实例方法 / codeSize=84 / 34 条指令）。\n"
            + "改什么：命中路径每次都重做一遍 Dictionary::TryGetValue（取哈希+桶探测+键相等），只为拿回一个早就存在的纹理对象。\n"
            + "怎么走：Prefix 用 (帧号, 宿主, point, 字典实例, 条目数) 作守卫直接交回槽里的结果；Postfix 在原体跑完后记槽。\n"
            + "严格等价：命中交回的就是原体亲自取出的同一引用；字典唯一的写入面（新建条目、整体清空）都会改变条目数，\n"
            + "守卫必然失效重算，不会交回已移除或已释放的对象；未命中路径的字符串拼装、纹理分配、写入与 AttachToPoint 一字不动。\n"
            + "安全阀：实例极性、形参类型、targets 字段极性、方法体长度、局部变量数、异常块数、指令字节形态、成员引用计数任一条不符即不挂载。";

        
        private const int AnchorIlBytes = 84;
        private const int AnchorLocals = 2;
        private const int AnchorTargetsLoads = 2;
        private const int AnchorWidthLoads = 1;
        private const int AnchorHeightLoads = 1;
        private const int AnchorColorFormatLoads = 1;
        private const int AnchorTryGetValueCalls = 1;
        private const int AnchorSetItemCalls = 1;
        private const int AnchorGetNameCalls = 1;
        private const int AnchorConcatCalls = 1;
        private const int AnchorRenderTextureCtors = 1;
        private const int AnchorAttachToPointCalls = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo targetsField;
        private static bool resolved;

        private static long calls;
        private static long hits;
        private static long fills;
        private static long fallbacks;

        // 单槽帧内直映射：键 = (帧号, 宿主实例, point 引用, targets 实例, 条目数)。
        // 只存引用与整数，不跨帧持有可释放池对象的所有权（不 Dispose、不重建）。
        [ThreadStatic] private static int slotFrame;
        [ThreadStatic] private static SceneGrabTargets slotOwner;
        [ThreadStatic] private static SceneGrabPoint slotPoint;
        [ThreadStatic] private static Dictionary<SceneGrabPoint, RenderTexture> slotTargets;
        [ThreadStatic] private static int slotCount;
        [ThreadStatic] private static RenderTexture slotValue;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(SceneGrabTargets), "GetOrCreateTarget",
                    new[] { typeof(SceneGrabPoint) });
                targetsField = AccessTools.Field(typeof(SceneGrabTargets), "targets");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9112", e);
                targetMethod = null;
                targetsField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 因此不需要也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9112).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9112).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9112 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9112 原 SceneGrabTargets::GetOrCreateTarget 未解析到（靶数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Waylith.Rendering.SceneGrabTargets")
                return "G9112 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9112 锚点不是方法";
            if (mi.IsStatic)
                return "G9112 锚点应为实例方法（当前程序集 mdStatic=False），须用 __instance 绑定，不得按静态靶绑 __0/__1";
            if (mi.ReturnType != typeof(RenderTexture)) return "G9112 锚点返回类型异常（应为 RenderTexture）";
            ParameterInfo[] tp = mi.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != typeof(SceneGrabPoint))
                return "G9112 锚点形参形态异常（要求 1 个 SceneGrabPoint）";

            if (targetsField == null) return "G9112 反射成员 SceneGrabTargets::targets 缺失";
            if (targetsField.IsStatic) return "G9112 targets 极性异常（应为实例字段）";
            if (targetsField.FieldType != typeof(Dictionary<SceneGrabPoint, RenderTexture>))
                return "G9112 targets 字段类型异常：" + targetsField.FieldType.FullName;

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9112 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9112 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;
            if (body.LocalVariables == null || body.LocalVariables.Count != AnchorLocals)
                return "G9112 锚点局部变量数=" + (body.LocalVariables == null ? -1 : body.LocalVariables.Count) + "，要求" + AnchorLocals;
            if (body.ExceptionHandlingClauses != null && body.ExceptionHandlingClauses.Count != 0)
                return "G9112 锚点异常处理块数=" + body.ExceptionHandlingClauses.Count + "，要求0";

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            Type dictType = typeof(Dictionary<SceneGrabPoint, RenderTexture>);
            string refErr =
                CheckRefs(t, typeof(SceneGrabTargets), "targets", AnchorTargetsLoads, "targets")
                ?? CheckRefs(t, typeof(SceneGrabTargets), "width", AnchorWidthLoads, "width")
                ?? CheckRefs(t, typeof(SceneGrabTargets), "height", AnchorHeightLoads, "height")
                ?? CheckRefs(t, typeof(SceneGrabTargets), "<colorFormat>P", AnchorColorFormatLoads, "colorFormat")
                ?? CheckRefs(t, dictType, "TryGetValue", AnchorTryGetValueCalls, "TryGetValue")
                ?? CheckRefs(t, dictType, "set_Item", AnchorSetItemCalls, "set_Item")
                ?? CheckRefs(t, typeof(SceneGrabPoint), "get_Name", AnchorGetNameCalls, "get_Name")
                ?? CheckRefs(t, typeof(string), "Concat", AnchorConcatCalls, "Concat")
                ?? CheckRefs(t, typeof(RenderTexture), ".ctor", AnchorRenderTextureCtors, "RenderTexture..ctor")
                ?? CheckRefs(t, typeof(SceneGrabTargets), "AttachToPoint", AnchorAttachToPointCalls, "AttachToPoint");
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9112).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9112 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 4
                || pp[0].ParameterType != typeof(SceneGrabTargets)
                || pp[1].ParameterType != typeof(SceneGrabPoint)
                || pp[2].ParameterType != typeof(RenderTexture).MakeByRefType()
                || pp[3].ParameterType != typeof(bool).MakeByRefType())
                return "G9112 Prefix 形参形态异常（要求 __instance, __0, ref __result, out __state）";

            MethodInfo post = typeof(G9112).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void)) return "G9112 Postfix 方法签名异常";
            ParameterInfo[] qq = post.GetParameters();
            if (qq.Length != 5
                || qq[0].ParameterType != typeof(SceneGrabTargets)
                || qq[1].ParameterType != typeof(SceneGrabPoint)
                || qq[2].ParameterType != typeof(RenderTexture)
                || qq[3].ParameterType != typeof(bool)
                || qq[4].ParameterType != typeof(bool) || qq[4].Name != "__runOriginal")
                return "G9112 Postfix 形参形态异常（要求 __instance, __0, __result, __state, __runOriginal）";
            return null;
        }

        // 当前程序集 mdStatic=False => 实例靶，用 __instance 绑定；__0 是唯一形参 SceneGrabPoint。
        private static bool Prefix(SceneGrabTargets __instance, SceneGrabPoint __0,
                                   ref RenderTexture __result, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = false;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            if (__instance == null || __0 == null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                fallbacks++;
                return true;
            }

            try
            {
                int frame = UnityEngine.Time.frameCount;
                if (!ReferenceEquals(slotOwner, __instance))
                {
                    // 宿主换了：旧槽整体作废，并重新取一次字典实例（每实例只取一次）。
                    slotOwner = __instance;
                    slotTargets = ReadTargets(__instance);
                    slotCount = -1;
                    slotValue = null;
                }

                Dictionary<SceneGrabPoint, RenderTexture> d = slotTargets;
                if (d != null && slotValue != null && slotFrame == frame
                    && ReferenceEquals(slotPoint, __0) && d.Count == slotCount)
                {
                    __result = slotValue;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                __state = true;   // 只有放原体跑的那次，Postfix 才有权记槽
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9112", e);
                fallbacks++;
                return true;
            }
        }

        // 只读 __result 写自己的槽，不碰宿主状态；异常一律吞掉并记数。
        private static void Postfix(SceneGrabTargets __instance, SceneGrabPoint __0,
                                    RenderTexture __result, bool __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!__state || __result == null) return;
            try
            {
                slotFrame = UnityEngine.Time.frameCount;
                slotOwner = __instance;
                slotPoint = __0;
                slotValue = __result;
                slotCount = slotTargets != null ? slotTargets.Count : -1;
                fills++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9112", e);
                fallbacks++;
            }
        }

        private static Dictionary<SceneGrabPoint, RenderTexture> ReadTargets(SceneGrabTargets inst)
        {
            if (targetsField == null || inst == null) return null;
            try { return targetsField.GetValue(inst) as Dictionary<SceneGrabPoint, RenderTexture>; }
            catch (Exception e) { Probe.ReportException(Slot, "G9112", e); return null; }
        }

        public static void Clear()
        {
            calls = hits = fills = fallbacks = 0;
            slotFrame = 0;
            slotOwner = null;
            slotPoint = null;
            slotTargets = null;
            slotCount = -1;
            slotValue = null;
        }

        public static string Report()
        {
            return "G9112 进入=" + calls + "｜槽命中=" + hits + "｜记槽=" + fills
                 + "｜异常回落=" + fallbacks;
        }

        // 当前程序集结构锚：把 34 条指令的关键字节逐位钉死（索引全部来自当前程序集 hex dump）。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9112 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x02 || il[1] != 0x7B) return "G9112 形态漂移：开头不是 ldarg.0 + ldfld";
            if (il[6] != 0x03 || il[7] != 0x12 || il[8] != 0x00) return "G9112 形态漂移：不是 ldarg.1 + ldloca.s 0";
            if (il[9] != 0x6F) return "G9112 形态漂移：TryGetValue 不是 callvirt";
            if (il[14] != 0x2C) return "G9112 形态漂移：命中分支不是 brfalse.s";
            if (il[16] != 0x06 || il[17] != 0x2A) return "G9112 形态漂移：命中路径不是 ldloc.0 + ret";
            if (il[18] != 0x02 || il[19] != 0x7B) return "G9112 形态漂移：未命中起点不是 ldarg.0 + ldfld";
            if (il[24] != 0x02 || il[25] != 0x7B) return "G9112 形态漂移：height 不是 ldarg.0 + ldfld";
            if (il[30] != 0x02 || il[31] != 0x7B) return "G9112 形态漂移：colorFormat 不是 ldarg.0 + ldfld";
            if (il[36] != 0x16 || il[37] != 0x17 || il[38] != 0x16 || il[39] != 0x16)
                return "G9112 形态漂移：RenderTexture 构造实参不是 0,1,0,0";
            if (il[40] != 0x72) return "G9112 形态漂移：名字前缀不是 ldstr";
            if (il[45] != 0x03 || il[46] != 0x6F) return "G9112 形态漂移：get_Name 不是 ldarg.1 + callvirt";
            if (il[51] != 0x28) return "G9112 形态漂移：字符串拼接不是 call";
            if (il[56] != 0x73) return "G9112 形态漂移：纹理创建不是 newobj";
            if (il[61] != 0x0B) return "G9112 形态漂移：新纹理不是 stloc.1";
            if (il[62] != 0x02 || il[63] != 0x7B) return "G9112 形态漂移：写回前不是 ldarg.0 + ldfld";
            if (il[68] != 0x03 || il[69] != 0x07) return "G9112 形态漂移：写回键值不是 ldarg.1 + ldloc.1";
            if (il[70] != 0x6F) return "G9112 形态漂移：写回不是 set_Item";
            if (il[75] != 0x03 || il[76] != 0x07) return "G9112 形态漂移：AttachToPoint 实参不是 ldarg.1 + ldloc.1";
            if (il[77] != 0x28) return "G9112 形态漂移：AttachToPoint 不是 call";
            if (il[82] != 0x07 || il[83] != 0x2A) return "G9112 形态漂移：结尾不是 ldloc.1 + ret";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9112 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数。
        
        private static int CountRefs(MethodBase host, Type owner, string member)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9112", e); return null; }
        }
    }
}
