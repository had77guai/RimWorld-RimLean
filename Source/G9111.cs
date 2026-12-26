// ============================================================================
// G9111 · 场景抓取点纹理回写的帧内取值缓存

//   簇 VC-W4-SCENE_GRAB_TARGET_GPU_BARRIERS · 频率 HOT_FRAME

//


//   2 形参（SceneGrabPoint, RenderTexture）· 返回 void · mdPrivate






//

//   · 方法体对同一个 point 连做三次 get_Texture()；该方法仅 7 字节

//   · 三次读取之间只夹 RenderTexture 的 Width/Height/Color 读取与 Texture 的三个 setter。
//   · 三个 setter 各自带真实副作用（尤其 set_GpuResource 会递增 ResidencyGeneration），
//     调用次数、实参、顺序一律不省。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   Prefix 接管方法体（void 方法，返回 false 即跳过原体）：
//     以单槽（帧号, point 引用）缓存 get_Texture 的结果；同一次调用内第一次读之后，
//     后两次直接取缓存，随后按原序原实参调用 set_width / set_height / set_GpuResource。
//   状态只写在 [ThreadStatic] 字段里：不写宿主、不碰 Rand、不加锁、不跨线程。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · get_Texture 是纯后备字段读，且 <Texture>k__BackingField 在本程序集只有

//     ⇒ 同一 point 在生命周期内 Text​ure 引用恒定，缓存值与逐次实读逐位相同。
//   · 三个 setter 的接收者是 Texture 实例本身，拿不到 point，无法反向改写 point.Texture。
//   · 三个 setter 的调用次数、实参、顺序与原体逐位一致 ⇒ GpuResource 写入触发的
//     ResidencyGeneration 递增、residency 登记等副作用一次不省。
//   · 读操作全部在 try 内先做完，写操作在 try 外按原序执行：任何异常都不会造成
//     「已半写入、又回落原体重跑一遍」的双重副作用；setter 段若抛出，记录后原样抛出，
//     与原体在同一 setter 上抛出的语义一致。
//   · 前缀内任何异常一律 return true，交还原版执行。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 目标唯一且声明类型 SceneGrabTargets / 静态极性 / 返回 void /
//   2 形参精确类型 / get_Texture 实例极性 / 方法体长度 52 / 局部变量 0 / 异常块 0 /
//   指令字节形态锚 / 7 项成员引用计数 / Prefix 签名 (SceneGrabPoint, RenderTexture)。
//   任一条不成立 => 整模块不挂载（fail-closed）。
// ============================================================================
using System;
using System.Reflection;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9111", "场景抓取点纹理回写的帧内取值缓存", 1, HostGen.V17)]
    public static class G9111
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（704）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 703;
        public const string ContractId = "G9111.SceneGrabTargets.attach-to-point-texture-cache.v1";
        public const string ContractDescription =
            "承载 SceneGrabTargets::AttachToPoint(SceneGrabPoint,RenderTexture)@0x06000EB4（静态方法 / codeSize=52 / 16 条指令）。\n"
            + "改什么：每次回写都先把同一个 point 的 Texture 取三遍（纯后备字段读），再分别喂给 width/height/GpuResource 三个 setter。\n"
            + "怎么走：前缀接管方法体，用单槽（帧号, point 引用）缓存这次取值，三处读取只做一次，三个 setter 按原序原实参照常调用。\n"
            + "严格等价：Texture 后备字段全程序集只在构造函数写过一次，引用恒定；setter 接收者是 Texture 本身、改不到 point；\n"
            + "副作用（含 GpuResource 写入的 ResidencyGeneration 递增）一次不省；读操作先做完再写，异常不会双重副作用。\n"
            + "安全阀：静态极性、形参类型、方法体长度、局部变量数、异常块数、指令字节形态、成员引用计数任一条不符即不挂载。";

        
        private const int AnchorIlBytes = 52;
        private const int AnchorGetTextureCalls = 3;
        private const int AnchorGetWidthCalls = 1;
        private const int AnchorSetWidthCalls = 1;
        private const int AnchorGetHeightCalls = 1;
        private const int AnchorSetHeightCalls = 1;
        private const int AnchorGetColorCalls = 1;
        private const int AnchorSetGpuResourceCalls = 1;

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long calls;
        private static long slotHits;
        private static long slotMisses;
        private static long fallbacks;

        // 单槽帧内缓存：键 = (帧号, point 引用)；只存只读句柄，不存可释放池对象。
        [ThreadStatic] private static int slotFrame;
        [ThreadStatic] private static SceneGrabPoint slotPoint;
        [ThreadStatic] private static Texture slotTexture;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(SceneGrabTargets), "AttachToPoint",
                    new[] { typeof(SceneGrabPoint), typeof(RenderTexture) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9111", e);
                targetMethod = null;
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
            MethodInfo pre = typeof(G9111).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9111 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9111 原 SceneGrabTargets::AttachToPoint 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Waylith.Rendering.SceneGrabTargets")
                return "G9111 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9111 锚点不是方法";
            if (!mi.IsStatic)
                return "G9111 锚点应为静态方法（mdStatic=True），须按 __0/__1 位置绑定，不得套用 __instance";
            if (mi.ReturnType != typeof(void)) return "G9111 锚点返回类型异常（应为 void）";
            ParameterInfo[] tp = mi.GetParameters();
            if (tp.Length != 2 || tp[0].ParameterType != typeof(SceneGrabPoint) || tp[1].ParameterType != typeof(RenderTexture))
                return "G9111 锚点形参形态异常（要求 SceneGrabPoint, RenderTexture）";

            MethodInfo getTex = AccessTools.Method(typeof(SceneGrabPoint), "get_Texture", Type.EmptyTypes);
            if (getTex == null) return "G9111 SceneGrabPoint::get_Texture 缺失";
            if (getTex.IsStatic) return "G9111 get_Texture 极性异常（应为实例方法）";

            MethodBody body = mi.GetMethodBody();
            if (body == null) return "G9111 锚点无 IL 方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != AnchorIlBytes)
                return "G9111 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;
            if (body.LocalVariables != null && body.LocalVariables.Count != 0)
                return "G9111 锚点局部变量数=" + body.LocalVariables.Count + "，要求0";
            if (body.ExceptionHandlingClauses != null && body.ExceptionHandlingClauses.Count != 0)
                return "G9111 锚点异常处理块数=" + body.ExceptionHandlingClauses.Count + "，要求0";

            string shapeErr = CheckShape(il);
            if (shapeErr != null) return shapeErr;

            string refErr =
                CheckRefs(t, typeof(SceneGrabPoint), "get_Texture", AnchorGetTextureCalls, "get_Texture")
                ?? CheckRefs(t, typeof(RenderTexture), "get_Width", AnchorGetWidthCalls, "get_Width")
                ?? CheckRefs(t, typeof(Texture), "set_width", AnchorSetWidthCalls, "set_width")
                ?? CheckRefs(t, typeof(RenderTexture), "get_Height", AnchorGetHeightCalls, "get_Height")
                ?? CheckRefs(t, typeof(Texture), "set_height", AnchorSetHeightCalls, "set_height")
                ?? CheckRefs(t, typeof(RenderTexture), "get_Color", AnchorGetColorCalls, "get_Color")
                ?? CheckRefs(t, typeof(Texture), "set_GpuResource", AnchorSetGpuResourceCalls, "set_GpuResource");
            if (refErr != null) return refErr;

            MethodInfo pre = typeof(G9111).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9111 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].ParameterType != typeof(SceneGrabPoint) || pp[1].ParameterType != typeof(RenderTexture))
                return "G9111 Prefix 形参形态异常（要求 SceneGrabPoint __0, RenderTexture __1）";
            return null;
        }

        // 当前版本 mdStatic=True => 静态目标方法，按位置绑定 __0/__1（绝不用 __instance）。
        // 注意：本方法无返回值，Prefix 返回 false 即跳过原体。
        private static bool Prefix(SceneGrabPoint __0, RenderTexture __1)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            if (__0 == null || __1 == null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                fallbacks++;
                return true;
            }

            Texture tex;
            try
            {
                int frame = UnityEngine.Time.frameCount;
                if (slotTexture != null && slotFrame == frame && ReferenceEquals(slotPoint, __0))
                {
                    tex = slotTexture;
                    slotHits++;
                }
                else
                {
                    tex = __0.Texture;
                    slotFrame = frame;
                    slotPoint = __0;
                    slotTexture = tex;
                    slotMisses++;
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9111", e);
                fallbacks++;
                return true;
            }

            if (tex == null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                fallbacks++;
                return true;
            }

            try
            {
                Apply(tex, __1);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9111", e);
                // 已可能写入一部分，回落原体会二次写入（ResidencyGeneration 会多增一次），
                // 故只记数并原样抛出：与原体在同一 setter 上抛出的语义一致。
                fallbacks++;
                throw;
            }
        }

        // 逐位复刻原方法体：同一接收者、同一实参、同一顺序。
        private static void Apply(Texture tex, RenderTexture rt)
        {
            tex.width = rt.Width;
            tex.height = rt.Height;
            tex.GpuResource = rt.Color;
        }

        public static void Clear()
        {
            calls = slotHits = slotMisses = fallbacks = 0;
            slotFrame = 0;
            slotPoint = null;
            slotTexture = null;
        }

        public static string Report()
        {
            return "G9111 进入=" + calls + "｜槽命中=" + slotHits + "｜重取=" + slotMisses
                 + "｜异常回落=" + fallbacks;
        }

        // 结构锚：把 16 条指令的关键字节逐位钉死（索引全部来自 IL 实读）。
        private static string CheckShape(byte[] il)
        {
            if (il.Length != AnchorIlBytes) return "G9111 形态漂移：方法体长度不是" + AnchorIlBytes;
            if (il[0] != 0x02 || il[1] != 0x6F) return "G9111 形态漂移：开头不是 ldarg.0 + callvirt";
            if (il[6] != 0x03 || il[7] != 0x6F) return "G9111 形态漂移：第二次读取不是 ldarg.1 + callvirt";
            if (il[12] != 0x6F) return "G9111 形态漂移：width 不是 setter";
            if (il[17] != 0x02 || il[18] != 0x6F) return "G9111 形态漂移：第二次 get_Texture 不是 ldarg.0 + callvirt";
            if (il[23] != 0x03 || il[24] != 0x6F) return "G9111 形态漂移：height 取值不是 ldarg.1 + callvirt";
            if (il[29] != 0x6F) return "G9111 形态漂移：height 不是 setter";
            if (il[34] != 0x02 || il[35] != 0x6F) return "G9111 形态漂移：第三次 get_Texture 不是 ldarg.0 + callvirt";
            if (il[40] != 0x03 || il[41] != 0x6F) return "G9111 形态漂移：GpuResource 取值不是 ldarg.1 + callvirt";
            if (il[46] != 0x6F) return "G9111 形态漂移：GpuResource 不是 setter";
            if (il[51] != 0x2A) return "G9111 形态漂移：结尾不是 ret";
            return null;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9111 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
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
            catch (Exception e) { Probe.ReportException(Slot, "G9111", e); return null; }
        }
    }
}
