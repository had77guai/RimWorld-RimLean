using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorldWaylith.Rendering;
using UnityEngine;
using Waylith.Rendering;

namespace RimLean
{
    // =====================================================================
    // G9114 · 屏幕截图录制帧内 FrameContext 取值的帧槽直读
    
    //   簇 VC-W4-SCREEN_CAPTURE_BLIT_AND_READBACK · 频率 HOT_FRAME
    
    //
    
    //   目标在 RimWorld.dll：ScreenCaptureFeature（sealed 类，实现 IRenderPass 等接口）
    //   Record 为实例方法：public void Record(in FrameContext ctx, object featurePayload)
    
    //   方法体内强转接口的显式实现 IRenderPass.Record 只是转发到本方法，不另挂。
    
    
    
    
    
    
    
    
    
    //             Barrier×2 填 InlineArray2 → PipelineBarrier → FullBlit → BlitImage(Nearest)
    
    
    
    
    
    //   （Target 为 public readonly RenderTexture，Gpu 为 GpuTextureAllocation）。
    
    //   RenderContext 是自动属性（后备字段读）；Extent 不是自动属性——无覆盖时走
    //   RenderContext.GetExtent() 的接口分派，带覆盖时返回 overrideExtent 字段。
    
    //   改经 getter 返回类型在运行时解析（Resolve 内 Assembly.Load 兜底 + ReturnType 定型），
    //   Width/Height 经字段反射读取；两个 Fast 取值改泛型定义 FastExtent<T>/FastCommandBuffer<T>
    //   （G9113 同簇泛型闭合形态），Transpiler 期以 getter 返回类型 MakeGenericMethod 闭合后改线，
    //   栈形态与原 getter 逐字同形；槽内以 object 装箱保存（两型均为值结构体，装箱/拆箱逐位复制）；
    //   槽无效回落时经 getter 反射 Invoke 直读（仅非截图/尺寸不符帧走该路，命中路不走反射）。
    //   等价论证不变：四值仍全部来自同一次调用 Prefix 内对同一个 ctx 的同源实读。另订正一处影子比对：
    //   commandBuffer 是值结构体，原 ReferenceEquals 对两次装箱恒假（仅伤每千次影子门），改 object.Equals 值比。
    //
    
    
    //   get_RenderContext」：当前版本的 Record 方法体内这四个 FrameContext getter 各出现 1 次、
    //   RenderTexture.width/height 各 1 次（Extent 编译后存局部变量复用，无体内重复读）。
    
    //   Prefix 内一次性实读入 [ThreadStatic] 帧槽，方法体内的四处取用经转译改走槽位直读——
    //   Extent 在方法体内不再走接口 GetExtent 分派；getter 的实际执行次数不变（值在 Prefix
    //   内同源实读），收益在于方法体内取用点收敛为槽位字段读，并由每千次影子双读比对守恒。
    //   明确不做项：不接管方法体（Prefix 恒放行原体）；不改 Barrier / PipelineBarrier /
    //   FullBlit / BlitImage 的实参、过滤与先后序；不写 Gpu.CurrentLayout 与 Capture.Recorded
    //   （两处写回仍由原体执行）；不跨调用持有 Capture / GpuTextureAllocation 引用（Postfix
    //   清槽）；不读写 FrameContext 本身；不碰 Rand、不加锁。
    //
    // ── 严格等价论证 ────────────────────────────────────────────────────
    //   · 槽内四值全部来自同一次 Record 调用的 Prefix 内对同一个 ctx 的实读；ctx 是
    
    //     槽值与方法体内逐次 getter 实读逐位相同。
    
    //     (frameNumber, capture.gpu 引用) 帧内键且无需为键再读 FrameIndex。
    //   · 尺寸不符时 Prefix 不置槽：方法体照常执行，FastExtent 直读原 getter 后原比较
    //     给出同样早退结果；载荷不是 Capture 时同样不置槽、原体首行判空即退。
    //   · 槽无效时四个 Fast 取值逐字回落为 ctx 的原属性读取；转译仅替换四条 call 的
    //     操作数（同栈形态：in FrameContext 入参对 in FrameContext 形参），其余指令不动。
    //   · Barrier×2 掩码/布局、PipelineBarrier×2 阶段序、FullBlit 参数、BlitImage 过滤、
    //     CurrentLayout 写回与 Recorded 置位全部留在原体内一次不省；GPU 读回同步不省。
    //   · 状态只写 [ThreadStatic] 字段（渲染线程亲和，不跨线程搬运 CommandBuffer）；
    //     Postfix 清除引用后槽不持有任何池对象所有权；任一异常一律回落原路径。
    //
    // ── 安全阀 ──────────────────────────────────────────────────────────
    //   Validate 硬校验：宿主代际 V17 / 目标唯一且声明类型 ScreenCaptureFeature / 实例极性 /
    //   返回 void / 2 形参（in FrameContext、object）/ 四个 FrameContext getter 的实例极性与
    //   返回类型 / Capture 类型与 Target、Gpu 字段极性 / 方法体 476B / 四个 getter 在 Record
    //   体内的锚点计数各为 1 / Prefix、Postfix、Transpiler 与四个 Fast 取值签名。
    //   任一条不成立 => 整模块不挂载（fail-closed）。
    // =====================================================================
    [LeanModule("G9114", "屏幕截图帧取值直读槽", 1, HostGen.V17)]
    public static class G9114
    {
        public static ModuleState State;
        private const int Slot = 871;
        // ★ RimLean 特敏探针：Slot=manifest行号872，模板形态（Entered入口/guard假Fallback/Hit生效/Miss未生效，catch不计）。

        public const string ContractId = "G9114.ScreenCaptureFeature.Record.frame-slot.v1";
        public const string ContractDescription =
            "承载 ScreenCaptureFeature::Record(in FrameContext, object)@0x060000EA（实例方法 / 476B；截图录制的双屏障加拷贝主线）。\n"
            + "改什么：截图帧内四处 FrameContext 取值（Extent、CommandBuffer、Resources、RenderContext）收敛到一个帧槽。\n"
            + "怎么走：Prefix 在同一次调用里把四个值实读进只读帧槽（仅当载荷是截图目标且尺寸与当前画布相等时），\n"
            + "方法体内的四处取用经转译改走槽位直读，Extent 不再在方法体内走接口取尺寸的分派；Postfix 清槽。\n"
            + "\n"
            + "严格等价：槽值与原 getter 同源同次实读；两道屏障、两次管线屏障、全幅拷贝、布局写回与已录制标记\n"
            + "全留在原体里按原序执行，一次不省；不是截图帧、或尺寸对不上、或槽未置位时一律直读原值。\n"
            + "好处：截图帧内四处属性取用改读已备好的槽位字段，方法体内不再走 Extent 的接口分派。\n"
            + "代价：截图帧在前缀多一次同源实读入槽，每一千次多一次双读复核；非截图帧仅判一次空载荷。\n"
            + "安全网：每千次复核发现槽值与直读不一致即整帧放弃槽位直读并清槽；任何异常都回落原生执行；\n"
            + "不跨帧保留截图目标引用，模块中途开启不接管、不残留。";

        
        private const int AnchorIlBytes = 476;
        private const int AnchorGetterCalls = 1;
        private const int ShadowEvery = 1000;

        private static MethodInfo recordMethod;
        private static MethodInfo extentGetter, commandBufferGetter, resourcesGetter, renderContextGetter;
        private static Type captureType;
        private static Type extentType, commandBufferType, resourcesType, renderContextType;
        private static FieldInfo extentWidthField, extentHeightField;
        private static FieldInfo targetField, gpuField;
        private static bool resolved;

        private static long queries, hits, fallbacks, shadowChecks, shadowMismatches, transpilerRewrites, faults;

        // 单槽帧内直映射：作用域为单次 Record 调用（Prefix 置位、Postfix 与各早退路径清槽）。
        // capture/gpu/target 仅记录置槽时的引用备查（当前代码不以之作命中判定）；命中判定只看 slotValid 与槽非空，值只存只读句柄与值结构体。
        [ThreadStatic] private static bool slotValid;
        [ThreadStatic] private static object slotCapture;
        [ThreadStatic] private static object slotGpu;
        [ThreadStatic] private static global::UnityEngine.RenderTexture slotTarget; 
        [ThreadStatic] private static object slotExtent; // L6 反射化：值结构体装箱保存，拆箱还原逐位一致
        [ThreadStatic] private static object slotCommandBuffer; // L6 反射化：同上，装箱保存句柄结构体
        [ThreadStatic] private static object slotResources; // L6 反射化：装箱保存，拆箱还原逐位一致
        [ThreadStatic] private static object slotRenderContext; // L6 反射化：接口引用装箱保存

        public static void Bind(ModuleState state) { State = state; }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null) return null;
            MethodInfo[] all = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || all[i].Name != name) continue;
                if (parameterCount >= 0 && all[i].GetParameters().Length != parameterCount) continue;
                if (found != null) return null; // 同名同参数量重载 ⇒ 宁可 Block 也不猜
                found = all[i];
            }
            return found;
        }

        private static MethodInfo FindGetter(string propertyName)
        {
            PropertyInfo prop = typeof(FrameContext).GetProperty(propertyName,
                BindingFlags.Public | BindingFlags.Instance);
            if (prop == null) return null;
            try { return prop.GetGetMethod(true); }
            catch (Exception) { return null; }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                try { Assembly.Load("Brutal.Vulkan"); } catch (Exception) { }
                recordMethod = FindMethod(typeof(ScreenCaptureFeature), "Record", 2);
                extentGetter = FindGetter("Extent");
                commandBufferGetter = FindGetter("CommandBuffer");
                resourcesGetter = FindGetter("Resources");
                renderContextGetter = FindGetter("RenderContext");
                extentType = extentGetter != null ? extentGetter.ReturnType : null;
                commandBufferType = commandBufferGetter != null ? commandBufferGetter.ReturnType : null;
                resourcesType = resourcesGetter != null ? resourcesGetter.ReturnType : null;
                renderContextType = renderContextGetter != null ? renderContextGetter.ReturnType : null;
                if (extentType != null)
                {
                    extentWidthField = extentType.GetField("Width", BindingFlags.Public | BindingFlags.Instance);
                    extentHeightField = extentType.GetField("Height", BindingFlags.Public | BindingFlags.Instance);
                }
                captureType = typeof(ScreenCaptureFeature).GetNestedType("Capture", BindingFlags.NonPublic);
                if (captureType != null)
                {
                    targetField = captureType.GetField("Target", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    gpuField = captureType.GetField("Gpu", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                }
            }
            catch (Exception)
            {
                recordMethod = null;
                extentGetter = null;
                commandBufferGetter = null;
                resourcesGetter = null;
                renderContextGetter = null;
                captureType = null;
                targetField = null;
                gpuField = null;
                extentType = null;
                commandBufferType = null;
                resourcesType = null;
                renderContextType = null;
                extentWidthField = null;
                extentHeightField = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return recordMethod != null ? new MethodBase[] { recordMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || recordMethod == null) return;
            MethodInfo prefix = typeof(G9114).GetMethod("PrefixRecord", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo postfix = typeof(G9114).GetMethod("PostfixRecord", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo transpiler = typeof(G9114).GetMethod("TranspilerRecord", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix != null && transpiler != null)
                harmony.Patch(recordMethod, prefix: new HarmonyMethod(prefix),
                    postfix: postfix != null ? new HarmonyMethod(postfix) : null,
                    transpiler: new HarmonyMethod(transpiler));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9114 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (recordMethod == null) return "G9114 目标 ScreenCaptureFeature::Record 缺失（2 参形态未找到）";
            if (recordMethod.DeclaringType != typeof(ScreenCaptureFeature))
                return "G9114 Record 声明类型异常（非 ScreenCaptureFeature）";
            if (recordMethod.IsStatic) return "G9114 Record 应为实例方法，实测为静态";
            if (recordMethod.ReturnType != typeof(void)) return "G9114 Record 返回值应为 void";
            ParameterInfo[] ps = recordMethod.GetParameters();
            if (ps.Length != 2) return "G9114 Record 形参个数应为 2，实测 " + ps.Length;
            if (!ps[0].ParameterType.IsByRef || ps[0].ParameterType.GetElementType() != typeof(FrameContext))
                return "G9114 Record 第 1 参应为 in/ref FrameContext";
            if (ps[1].ParameterType != typeof(object)) return "G9114 Record 第 2 参应为 object";
            if (extentGetter == null || extentGetter.IsStatic || extentGetter.GetParameters().Length != 0
                || extentType == null || extentType.FullName != "Brutal.VulkanApi.VkExtent2D" || !extentType.IsValueType
                || extentWidthField == null || extentWidthField.IsStatic || extentWidthField.FieldType != typeof(int)
                || extentHeightField == null || extentHeightField.IsStatic || extentHeightField.FieldType != typeof(int))
                return "G9114 FrameContext::Extent getter 缺失或形态异常";
            if (commandBufferGetter == null || commandBufferGetter.IsStatic || commandBufferGetter.GetParameters().Length != 0
                || commandBufferType == null || commandBufferType.FullName != "Brutal.VulkanApi.CommandBuffer" || !commandBufferType.IsValueType)
                return "G9114 FrameContext::CommandBuffer getter 缺失或形态异常";
            if (resourcesGetter == null || resourcesGetter.IsStatic || resourcesGetter.GetParameters().Length != 0
                || resourcesType == null || resourcesGetter.ReturnType != resourcesType)
                return "G9114 FrameContext::Resources getter 缺失或形态异常";
            if (renderContextGetter == null || renderContextGetter.IsStatic || renderContextGetter.GetParameters().Length != 0
                || renderContextType == null || renderContextGetter.ReturnType != renderContextType)
                return "G9114 FrameContext::RenderContext getter 缺失或形态异常";
            if (captureType == null) return "G9114 ScreenCaptureFeature 的私有嵌套类型 Capture 缺失";
            if (targetField == null || targetField.IsStatic || targetField.FieldType != typeof(global::UnityEngine.RenderTexture))
                return "G9114 Capture::Target 字段缺失或形态异常";
            if (gpuField == null || gpuField.IsStatic || gpuField.FieldType.Name != "GpuTextureAllocation")
                return "G9114 Capture::Gpu 字段缺失或形态异常";
            if (typeof(G9114).GetMethod("PrefixRecord", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9114 Prefix 方法签名异常";
            if (typeof(G9114).GetMethod("PostfixRecord", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9114 Postfix 方法签名异常";
            if (typeof(G9114).GetMethod("TranspilerRecord", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9114 Transpiler 方法签名异常";
            if (!FastGenericShape("FastExtent", extentType) || !FastGenericShape("FastCommandBuffer", commandBufferType)
                || !FastGenericShape("FastResources", resourcesType) || !FastGenericShape("FastRenderContext", renderContextType))
                return "G9114 Fast 取值方法签名异常（须 public static 与宿主 getter 同返回形态）";
            // 锚点核验：Record 在 RimWorld.dll、四个 getter 在 Waylith.dll，跨程序集 token 数值不可直接比。
            // 改为在 Record 的 IL 字节流上窗口扫描候选 token 并经宿主模块 ResolveMember 解析后按声明类型计数。
            byte[] il = IlBytes(recordMethod);
            if (il == null || il.Length != AnchorIlBytes)
                return "G9114 Record 方法体长度=" + (il == null ? -1 : il.Length) + "，要求 " + AnchorIlBytes + "（宿主 IL 已漂移）";
            if (AnchorCount("get_Extent") != AnchorGetterCalls)
                return "G9114 Record 内 get_Extent 锚点数不为 1（转译锚点已漂移）";
            if (AnchorCount("get_CommandBuffer") != AnchorGetterCalls)
                return "G9114 Record 内 get_CommandBuffer 锚点数不为 1（转译锚点已漂移）";
            if (AnchorCount("get_Resources") != AnchorGetterCalls)
                return "G9114 Record 内 get_Resources 锚点数不为 1（转译锚点已漂移）";
            if (AnchorCount("get_RenderContext") != AnchorGetterCalls)
                return "G9114 Record 内 get_RenderContext 锚点数不为 1（转译锚点已漂移）";
            return null;
        }

        // 泛型 Fast 定义的形态门：须为单参 in FrameContext 的泛型定义，闭合后返回值须与宿主 getter 返回类型逐字同型。
        private static bool FastGenericShape(string name, Type returnType)
        {
            if (returnType == null) return false;
            MethodInfo def = typeof(G9114).GetMethod(name, BindingFlags.Static | BindingFlags.Public);
            if (def == null || !def.IsGenericMethodDefinition) return false;
            if (def.GetGenericArguments().Length != 1) return false;
            ParameterInfo[] fp = def.GetParameters();
            if (fp.Length != 1 || !fp[0].ParameterType.IsByRef
                || fp[0].ParameterType.GetElementType() != typeof(FrameContext)) return false;
            MethodInfo closed;
            try { closed = def.MakeGenericMethod(returnType); }
            catch (Exception) { return false; }
            return closed != null && closed.ReturnType == returnType;
        }

        private static byte[] IlBytes(MethodBase host)
        {
            if (host == null) return null;
            try
            {
                MethodBody body = host.GetMethodBody();
                return body != null ? body.GetILAsByteArray() : null;
            }
            catch (Exception) { return null; }
        }

        // 跨程序集锚点计数：在宿主 IL 上滑窗取候选 token（MemberRef/MethodDef/MethodSpec 高位字节），
        // 经宿主模块解析为成员后，只数声明类型为 FrameContext 的目标 getter。解析失败即跳过（宁少计不误计）。
        private static int AnchorCount(string memberName)
    {
        if (recordMethod == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(recordMethod, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (recordMethod.DeclaringType != null && recordMethod.DeclaringType.IsGenericType) typeArgs = recordMethod.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = recordMethod as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            int top = (ins.Token >> 24) & 0xFF;
            if (top != 0x0A && top != 0x06 && top != 0x1B) continue;
            MemberInfo mem; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out mem, out resolveError)) continue;
            MethodBase mb = mem as MethodBase;
            if (mb == null) continue;
            if (mb.Name == memberName && mb.DeclaringType == typeof(FrameContext)) n++;
        }
        return n;
    }

        private static void ClearSlot()
        {
            slotValid = false;
            slotCapture = null;
            slotGpu = null;
            slotTarget = null;
            slotExtent = null;
            slotCommandBuffer = null;
            slotResources = null;
            slotRenderContext = null;
        }

        // 前缀只备槽、恒放行原体：槽无效时方法体内 Fast 取值逐字直读原 getter。
        // 形参极性：宿主第 1 参为 in 只读引用，本前缀只读，故按值接收 FrameContext 副本（值逐位同源）。
        private static void PrefixRecord(ScreenCaptureFeature __instance, FrameContext ctx, object featurePayload)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active)
            {
                // 槽只在当前帧 Prefix 成功置槽后有效：门卫早退同样先 ClearSlot() 作废残留槽，
                // 不进入 try 也不漏清，前帧原体抛错冻结的槽不会被本帧 Fast 误命中。
                if (meter) ModuleProbe.Fallback(Slot);
                ClearSlot();
                return;
            }
            queries++;
            try
            {
                // 槽只在当前帧 Prefix 成功置槽后有效：以下各早退 return 前统一 ClearSlot() 作废残留槽，
                // 使 Fast 回落对当前 FrameContext 现读，不会误命中前帧冻结的陈旧槽值（前帧原体抛错时 Postfix 不执行）。
                if (featurePayload == null || captureType == null || targetField == null || gpuField == null)
                {
                    if (featurePayload != null) fallbacks++;
                    if (meter) ModuleProbe.Miss(Slot);
                    ClearSlot();
                    return;
                }
                if (featurePayload.GetType() != captureType) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); ClearSlot(); return; }
                global::UnityEngine.RenderTexture target = targetField.GetValue(featurePayload) as global::UnityEngine.RenderTexture;
                if (target == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); ClearSlot(); return; }
                object gpu = gpuField.GetValue(featurePayload);
                object extent = extentGetter.Invoke(ctx, null);
                int ew = (int)extentWidthField.GetValue(extent);
                int eh = (int)extentHeightField.GetValue(extent);
                int w = target.width;
                int h = target.height;
                bool sizeMatches = w >= 0 && h >= 0 && w == ew && h == eh;
                if (!sizeMatches) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); ClearSlot(); return; } // 与原体同样的尺寸早退，本帧不置槽
                object commandBuffer = commandBufferGetter.Invoke(ctx, null);
                object resources = resourcesGetter.Invoke(ctx, null);
                object renderContext = renderContextGetter.Invoke(ctx, null);
                // 每千次影子双读：把刚实读的值与再直读一遍的原查表结果逐项比对，不一致整帧放弃槽位。
                if ((queries % ShadowEvery) == 0)
                {
                    shadowChecks++;
                    object extent2 = extentGetter.Invoke(ctx, null);
                    int ew2 = (int)extentWidthField.GetValue(extent2);
                    int eh2 = (int)extentHeightField.GetValue(extent2);
                    int w2 = target.width;
                    int h2 = target.height;
                    bool same = ew2 == ew && eh2 == eh
                        && w2 == w && h2 == h
                        && object.Equals(commandBuffer, commandBufferGetter.Invoke(ctx, null))
                        && object.Equals(resources, resourcesGetter.Invoke(ctx, null))
                        && object.ReferenceEquals(renderContext, renderContextGetter.Invoke(ctx, null));
                    if (!same)
                    {
                        shadowMismatches++;
                        fallbacks++;
                        if (meter) ModuleProbe.Miss(Slot);
                        ClearSlot();
                        return;
                    }
                }
                slotCapture = featurePayload;
                slotGpu = gpu;
                slotTarget = target;
                slotExtent = extent;
                slotCommandBuffer = commandBuffer;
                slotResources = resources;
                slotRenderContext = renderContext;
                slotValid = true;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception)
            {
                fallbacks++;
                ClearSlot();
            }
        }

        // 只清本线程帧槽，不碰宿主状态：上一帧的 Capture/Gpu 引用绝不跨帧滞留。
        private static void PostfixRecord()
        {
            try { ClearSlot(); }
            catch (Exception) { fallbacks++; }
        }

        // 以下四个 Fast 取值经转译入方法体直接调用（必须 public）：槽有效时返回同源实读值，
        // 槽无效时逐字直读宿主原属性——与未打补丁时的方法体取用逐位等价。
        // L6 反射化：四值改泛型 T，编译期不直引；转译期以 getter 返回类型闭合（MakeGenericMethod），
        // 闭合后与宿主 getter 同返回形态、同 in 形参栈形态。槽存装箱值，拆箱 (T) 还原逐位一致；
        // 槽无效回落经对应 getter 反射 Invoke 直读，与方法体原取用同源同次值。
        // getter 解析后仍为 null 记 faults++：属宿主漂移信号，留痕后才返回 default(T)。
        public static T FastExtent<T>(in FrameContext ctx)
        {
            if (slotValid && slotExtent != null) { hits++; return (T)slotExtent; }
            fallbacks++;
            if (extentGetter == null) Resolve();
            if (extentGetter == null) { faults++; return default(T); }
            return (T)extentGetter.Invoke(ctx, null);
        }

        public static T FastCommandBuffer<T>(in FrameContext ctx)
        {
            if (slotValid && slotCommandBuffer != null) { hits++; return (T)slotCommandBuffer; }
            fallbacks++;
            if (commandBufferGetter == null) Resolve();
            if (commandBufferGetter == null) { faults++; return default(T); }
            return (T)commandBufferGetter.Invoke(ctx, null);
        }

        public static T FastResources<T>(in FrameContext ctx)
        {
            if (slotValid && slotResources != null) { hits++; return (T)slotResources; }
            fallbacks++;
            if (resourcesGetter == null) Resolve();
            if (resourcesGetter == null) { faults++; return default(T); }
            return (T)resourcesGetter.Invoke(ctx, null);
        }

        public static T FastRenderContext<T>(in FrameContext ctx)
        {
            if (slotValid && slotRenderContext != null) { hits++; return (T)slotRenderContext; }
            fallbacks++;
            if (renderContextGetter == null) Resolve();
            if (renderContextGetter == null) { faults++; return default(T); }
            return (T)renderContextGetter.Invoke(ctx, null);
        }

        // 只把 Record 里那四条 FrameContext getter 调用换成对应的 Fast 取值，栈形态不变；
        // 任一锚点计数不为 1 时整表原样返回，绝不返回半改写流。先 IL.Copy 快照再改副本。
        private static IEnumerable<CodeInstruction> TranspilerRecord(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = null;
            bool mutated = false;
            try
            {
                original = IL.Copy(instructions);
                Resolve();
                MethodInfo fastExtentDef = typeof(G9114).GetMethod("FastExtent", BindingFlags.Static | BindingFlags.Public);
                MethodInfo fastCommandBufferDef = typeof(G9114).GetMethod("FastCommandBuffer", BindingFlags.Static | BindingFlags.Public);
                MethodInfo fastResourcesDef = typeof(G9114).GetMethod("FastResources", BindingFlags.Static | BindingFlags.Public);
                MethodInfo fastRenderContextDef = typeof(G9114).GetMethod("FastRenderContext", BindingFlags.Static | BindingFlags.Public);
                if (fastExtentDef == null || fastCommandBufferDef == null || fastResourcesDef == null || fastRenderContextDef == null
                    || extentType == null || commandBufferType == null || resourcesType == null || renderContextType == null)
                    { fallbacks++; return original; }
                MethodInfo fastExtent;
                MethodInfo fastCommandBuffer;
                MethodInfo fastResources;
                MethodInfo fastRenderContext;
                try
                {
                    fastExtent = fastExtentDef.MakeGenericMethod(extentType);
                    fastCommandBuffer = fastCommandBufferDef.MakeGenericMethod(commandBufferType);
                    fastResources = fastResourcesDef.MakeGenericMethod(resourcesType);
                    fastRenderContext = fastRenderContextDef.MakeGenericMethod(renderContextType);
                }
                catch (Exception) { fallbacks++; return original; }
                if (fastExtent == null || fastCommandBuffer == null || fastResources == null || fastRenderContext == null
                    || fastExtent.ReturnType != extentType || fastCommandBuffer.ReturnType != commandBufferType
                    || fastResources.ReturnType != resourcesType || fastRenderContext.ReturnType != renderContextType)
                    { fallbacks++; return original; }
                int atExtent = -1, atCommandBuffer = -1, atResources = -1, atRenderContext = -1;
                int nExtent = 0, nCommandBuffer = 0, nResources = 0, nRenderContext = 0;
                for (int i = 0; i < original.Count; i++)
                {
                    CodeInstruction c = original[i];
                    if (IsFrameGetter(c, "get_Extent")) { nExtent++; atExtent = i; }
                    else if (IsFrameGetter(c, "get_CommandBuffer")) { nCommandBuffer++; atCommandBuffer = i; }
                    else if (IsFrameGetter(c, "get_Resources")) { nResources++; atResources = i; }
                    else if (IsFrameGetter(c, "get_RenderContext")) { nRenderContext++; atRenderContext = i; }
                }
                if (nExtent != 1 || nCommandBuffer != 1 || nResources != 1 || nRenderContext != 1)
                    { fallbacks++; return original; }
                mutated = true;
                Redirect(original[atExtent], fastExtent);
                Redirect(original[atCommandBuffer], fastCommandBuffer);
                Redirect(original[atResources], fastResources);
                Redirect(original[atRenderContext], fastRenderContext);
                transpilerRewrites++;
                return original;
            }
            catch (Exception)
            {
                fallbacks++;
                if (!mutated && original != null) return original;
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions; }
            }
        }

        private static bool IsFrameGetter(CodeInstruction c, string name)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null) return false;
            return mi.Name == name && mi.DeclaringType == typeof(FrameContext) && mi.GetParameters().Length == 0;
        }

        private static void Redirect(CodeInstruction c, MethodInfo target)
        {
            c.opcode = OpCodes.Call;
            c.operand = target;
        }

        public static void Clear() { faults = 0; ClearSlot(); }

        public static string Report()
        {
            return "G9114 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " shadow-checks=" + shadowChecks + " shadow-mismatches=" + shadowMismatches
                + " transpiler-rewrites=" + transpilerRewrites + " faults=" + faults;
        }
    }
}
