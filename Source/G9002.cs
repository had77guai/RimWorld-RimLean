using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using UnityEngine;
using Verse;
using Waylith.Rendering;

namespace RimLean
{
    // =====================================================================
    // G9002 · ImGuiGuiBackend::TryResolveTexture 纹理解析帧内复用
    //
    // 目标签名 : RimWorld::RimWorldWaylith.Imgui.ImGuiGuiBackend::TryResolveTexture(
    //            UnityEngine.Texture image, out ImTextureRef texRef) -> bool
    // 挂载点   : 同上（实例、private；Prefix 只在完全命中时短路并返回 false，
    //            其余一律返回 true 交还原方法体一字不改地执行；Postfix 回填槽位）
    //
    //   槽位结构: 每个后端实例 64 槽（SlotMask=63），按图片哈希取槽；
    //             槽记 Image、GpuAllocation、DescriptorHandle、CachedFrame 四项。
    //   命中条件（全部满足才短路）:
    //     · 槽的 CachedFrame 等于当前 _frameNumber，且槽的 Image 与本次 image 同一引用；
    //     · 图片能取到 GpuTextureAllocation（Texture2D 先确保常驻，RenderTexture 直接取）；
    //     · 该分配未释放（IsDisposed=false）、ImageView 句柄非空；
    //     · _userTextures 中仍存在该分配的条目，且条目描述符句柄非零并与槽记录一致。
    //   命中动作: MarkUsed()、条目 LastUsedFrame=当前帧、texRef._TexID=条目句柄、
    //             __result=false（跳过原方法体）。
    //   回填（Postfix）: 原生返回 true 时按同一路径取分配与条目，把句柄与当前帧写回槽位。
    //
    //   计数（统一门后）: queries 只由 Prefix 决策面计；hits 计短路命中；
    //             fills 计回填写入；fallbacks 计任何回落；transpilerPasses 计转译放行次数。
    //
    //   偏差: Texture2D 回落原生路径时 EnsureGpuResident 可能被再调一次（见风险自报第 2 点）。
    //
    //   实现位置: 决策面 TryHitCore（Prefix）、回填面 FillCore（Postfix）、
    //             转译面 TranspilerTryResolveTexture（恒等放行）。
    //
    //   发码: 字典读写走 DynamicMethod 强类型委托（真实封闭泛型取条目 ref）；
    //         Prefix/Postfix 保留最小 AssemblyBuilder 生成带 MethodInfo 的补丁方法
    //         （Harmony 的 HarmonyMethod 以 MethodInfo 为补丁载体），签名与宿主
    //         逐字同形，方法体只调上述公开核心与写 _TexID，仅生成一次。
    //
    //
    //
    
    
    
    //   偏差-2 编译引用集：探针/集成编译的引用清单里只有 RimWorld.dll、UnityStubs.dll、
    //           Waylith.dll 三份游戏程序集，没有 Brutal.ImGui.dll / Brutal.Vulkan.dll，
    //           故 ImTextureRef、VkImageView、VkDescriptorSet 不能直引，必须反射解析；
    //           字典访问改用 DynamicMethod 强类型委托直接操作宿主真实字典类型；
    //           Prefix/Postfix 用运行时发码生成与宿主逐字同签名的带 MethodInfo
    //           补丁方法，方法体只做「调本类公开核心 + 写 _TexID 字段」两件事。
    
    //           槽位 CachedFrame 与真实条目 LastUsedFrame 均按 int 存。
    //   偏差-4 Texture2D 归属：UnityEngine.Texture2D/RenderTexture 是 UnityStubs 垫片类型，
    //           其 GpuTexture => CoreTexture.GpuResource（Waylith 的 GpuTextureAllocation），
    //           EnsureGpuResident() 是实例 bool 方法；Waylith.Rendering.Texture2D 是
    //           CoreTexture 的返回类型，两者不能混用（本文件一律全限定 UnityEngine.*）。
    //
    // 行为等价论证（命中路径与原体逐项对齐）：
    //   · 只有槽位命中（同图片、同 _frameNumber、同 GpuTextureAllocation、描述符句柄未变、
    //     _userTextures 里条目仍在）才短路；任一条件不成立一律 return true，
    //     原方法体从 texRef=default 起完整重跑，失败路径的 Unresolved 告警构造与
    //     reportedUnresolved 去重完全保留（本模块不接管失败路径）。
    //   · Texture2D 分支照样先调 EnsureGpuResident()，不常驻就回落原生
    //     （注意：回落时原生会再调一次，失败路径上该调用重复一次，属已知偏差，
    //      见文末风险自报第 2 点；成功路径只调一次，与原体一致）。
    //   · IsDisposed / ImageView.IsNull() 在 MarkUsed 之前判，与 TryGetTexRef 原序相同；
    //     全过后同样调 MarkUsed()，同样把 LastUsedFrame 续期到当前 _frameNumber，
    //     再写 texRef：_TexData 清零、_TexID=(ImTextureID)DescriptorSet.VkHandle，
    //     与原生 new ImTextureRef{ _TexID = ... } 的 16 字节逐字节一致。
    //   · 条目不存在（已被 ReleaseIdleUserTextures 回收）时不 MarkUsed、直接回落，
    //     原生的 AddTextureImpl 分配描述符集由原生路径完成，本模块不代劳。
    //   · 明确不做项：不读 SourcePath（命中时）、不调 SamplerFor/AddTextureImpl、
    //     不改任何 IL 语义（Transpiler 只做 IL.Copy 快照恒等放行）、
    //     不跨帧复用（CachedFrame 必须等于当前 _frameNumber）、不跨 GuiBackend 实例复用
    //     （槽位挂在 ConditionalWeakTable 上，随实例回收）、不记录线程 id
    //   其余宿主成员（_frameNumber、_userTextures、reportedUnresolved 等）均经 AccessTools 反射取得。
    // =====================================================================
    [LeanModule("G9002", "图像纹理解析结果帧内复用", 3, HostGen.V17)]
    public static class G9002
    {
        public static ModuleState State;
        // ★ RimLean 计数探针：Slot=模块清单行号（861）；计数点在补丁决策方法（Entered=守卫前入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 860;

        public const string ContractId = "G9002.ImGuiGuiBackend.TryResolveTexture.frame-cache.v1";
        public const string ContractDescription =
            @"改什么：同一帧内同一张图片被反复解析时（绘制调用每帧多次走到同一张图），把上一次
            已校验成功的解析结果（描述符句柄与帧号）记在槽位里，下次完全校验通过就直接短路
            返回成功，不再重读 SourcePath、不再重建 ImTextureRef；校验不过一律交原路径重跑，
            并由后置补丁在原生成功后回填槽位。命中时与原生一样调用 MarkUsed 并续期
            LastUsedFrame，保证 LRU 空闲回收的淘汰序不变。
            ";

        private const int SlotMask = 63;

        // 宿主真实字典 Dictionary<GpuTextureAllocation, UserTexture> 的访问一律走
        // DynamicMethod 强类型委托（见下方两个委托定义）：owner 指向
        // ImGuiVulkanRenderer 并开 restrictedSkipVisibility，委托体内以真实封闭
        // 泛型取条目 ref 后读 DescriptorSet.VkHandle / 原地写 LastUsedFrame，
        // 不做任何跨泛型类型重解释、不伪造镜像字典。字典本体只以 object 缓存
        // （按 renderer 引用绑定），其真实类型由 Validate() 对字段类型核验。
        private delegate bool ReadHandleDelegate(
            object dictObj, GpuTextureAllocation key, out IntPtr actualHandle);
        private delegate bool ReadAndRenewDelegate(
            object dictObj, GpuTextureAllocation key, IntPtr expectedHandle,
            int newFrame, out IntPtr actualHandle);

        private struct FrameTexSlot
        {
            public UnityEngine.Texture Image;
            public GpuTextureAllocation GpuAlloc;
            public IntPtr DescriptorHandle;
            public int CachedFrame;
        }

        private sealed class BackendCache
        {
            public readonly FrameTexSlot[] Slots = new FrameTexSlot[64];
            public object RendererKey;
            public object CachedUserTextures;
        }

        private static readonly ConditionalWeakTable<ImGuiGuiBackend, BackendCache> Caches =
            new ConditionalWeakTable<ImGuiGuiBackend, BackendCache>();
        private static readonly ConditionalWeakTable<ImGuiGuiBackend, BackendCache>.CreateValueCallback CreateCacheCallback =
            CreateCache;

        private static MethodInfo targetMethod;
        private static MethodInfo tryGetTexRefMethod;
        private static MethodInfo markUsedMethod;
        private static MethodInfo isDisposedGetter;
        private static MethodInfo imageViewGetter;
        private static MethodInfo rendererGetter;
        private static FieldInfo hostField;
        private static FieldInfo frameNumberField;
        private static FieldInfo userTexturesField;
        private static FieldInfo reportedUnresolvedField;
        private static FieldInfo lastUsedFrameField;
        private static FieldInfo descriptorSetField;
        private static FieldInfo texIdField;
        private static Type userTextureType;
        private static Type texRefType;
        private static Type texIdType;
        private static Type vkImageViewType;
        private static Type vkDescriptorSetType;
        private static MethodInfo texIdConvertMethod;
        private static PropertyInfo vkHandleProperty;
        private static PropertyInfo vkDescriptorSetHandleProperty;
        private static ReadHandleDelegate readHandle;
        private static ReadAndRenewDelegate readHandleAndRenew;
        private static AccessTools.FieldRef<ImGuiVulkanRenderer, int> frameNumberOf;
        private static AccessTools.FieldRef<ImGuiGuiBackend, ImGuiHost> hostOf;
        private static MethodInfo emittedPrefix;
        private static MethodInfo emittedPostfix;
        private static bool emittedGenerated;
        private static bool resolved;
        private static string resolveError;

        private static long queries, hits, fallbacks;
        private static long fills;
        private static long transpilerPasses;

        private static BackendCache CreateCache(ImGuiGuiBackend key) { return new BackendCache(); }

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear() { queries = hits = fills = fallbacks = transpilerPasses = 0; }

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

        private static Type TypeByName(string fullName)
        {
            try { return AccessTools.TypeByName(fullName); }
            catch (Exception) { return null; }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // Brutal 程序集不在编译引用集内，只在运行时按名加载（加载失败则下面判空 Block）。
                try { Assembly.Load("Brutal.ImGui"); } catch (Exception) { }
                try { Assembly.Load("Brutal.Vulkan"); } catch (Exception) { }

                Type backendType = typeof(ImGuiGuiBackend);
                Type rendererType = typeof(ImGuiVulkanRenderer);
                Type hostType = typeof(ImGuiHost);
                Type allocType = typeof(GpuTextureAllocation);

                texRefType = TypeByName("Brutal.ImGuiApi.ImTextureRef");
                texIdType = TypeByName("Brutal.ImGuiApi.ImTextureID");
                vkImageViewType = TypeByName("Brutal.VulkanApi.VkImageView");
                vkDescriptorSetType = TypeByName("Brutal.VulkanApi.VkDescriptorSet");
                if (texRefType == null || texIdType == null || vkImageViewType == null || vkDescriptorSetType == null)
                {
                    resolveError = "Brutal 反射类型缺失（ImTextureRef/ImTextureID/VkImageView/VkDescriptorSet）";
                    return;
                }

                targetMethod = FindMethod(backendType, "TryResolveTexture", 2);
                tryGetTexRefMethod = FindMethod(rendererType, "TryGetTexRef", 3);
                markUsedMethod = FindMethod(allocType, "MarkUsed", 0);
                isDisposedGetter = FindMethod(allocType, "get_IsDisposed", 0);
                imageViewGetter = FindMethod(allocType, "get_ImageView", 0);
                rendererGetter = FindMethod(hostType, "get_Renderer", 0);

                userTextureType = rendererType.GetNestedType("UserTexture",
                    BindingFlags.Public | BindingFlags.NonPublic);
                hostField = AccessTools.Field(backendType, "host");
                frameNumberField = AccessTools.Field(rendererType, "_frameNumber");
                userTexturesField = AccessTools.Field(rendererType, "_userTextures");
                reportedUnresolvedField = AccessTools.Field(backendType, "reportedUnresolved");
                if (userTextureType != null)
                {
                    lastUsedFrameField = userTextureType.GetField("LastUsedFrame",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    descriptorSetField = userTextureType.GetField("DescriptorSet",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                }

                texIdField = texRefType.GetField("_TexID", BindingFlags.Public | BindingFlags.Instance);
                vkHandleProperty = vkImageViewType.GetProperty("VkHandle",
                    BindingFlags.Public | BindingFlags.Instance);
                vkDescriptorSetHandleProperty = vkDescriptorSetType.GetProperty("VkHandle",
                    BindingFlags.Public | BindingFlags.Instance);
                MethodInfo[] texIdOps = texIdType.GetMethods(BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < texIdOps.Length; i++)
                {
                    MethodInfo op = texIdOps[i];
                    if (op.Name != "op_Explicit" && op.Name != "op_Implicit") continue;
                    ParameterInfo[] ops = op.GetParameters();
                    if (ops.Length == 1 && ops[0].ParameterType == typeof(IntPtr) && op.ReturnType == texIdType)
                    {
                        if (texIdConvertMethod != null) { texIdConvertMethod = null; break; } // 双候选 ⇒ 不猜，Block
                        texIdConvertMethod = op;
                    }
                }

                if (targetMethod == null || tryGetTexRefMethod == null || markUsedMethod == null ||
                    isDisposedGetter == null || imageViewGetter == null || rendererGetter == null ||
                    userTextureType == null || hostField == null || frameNumberField == null ||
                    userTexturesField == null || reportedUnresolvedField == null ||
                    lastUsedFrameField == null || descriptorSetField == null ||
                    texIdField == null || vkHandleProperty == null ||
                    vkDescriptorSetHandleProperty == null || texIdConvertMethod == null)
                {
                    resolveError = "宿主成员缺失";
                    return;
                }

                frameNumberOf = AccessTools.FieldRefAccess<ImGuiVulkanRenderer, int>(frameNumberField);
                hostOf = AccessTools.FieldRefAccess<ImGuiGuiBackend, ImGuiHost>(hostField);

                BuildDictDelegates();
                if (readHandle == null || readHandleAndRenew == null)
                {
                    resolveError = "宿主字典强类型委托编译失败";
                    return;
                }
                // 发码补丁不在此处生成：Targets() 只取目标，Validate()/Install()
                // 经 EnsureEmittedPatches() 幂等生成一次（见该方法注释）。
            }
            catch (Exception e)
            {
                resolveError = "解析异常: " + e.GetType().Name;
            }
        }

        // 发码补丁的生成被收敛到这里：仅在 Validate()/Install() 需要时触发，
        // 且整个进程只尝试生成一次；Targets() 不再提前建动态程序集。
        private static void EnsureEmittedPatches()
        {
            if (emittedPrefix != null && emittedPostfix != null) return;
            if (emittedGenerated) return;
            emittedGenerated = true;
            try
            {
                GenerateEmittedPatches(typeof(ImGuiGuiBackend));
            }
            catch (Exception e)
            {
                resolveError = "发码补丁生成异常: " + e.GetType().Name;
            }
        }

        // 以宿主真实封闭泛型取字典条目 ref：GetValueRefOrNullRef<真实键, 真实值>
        // 返回真实字典内条目的引用（不存在时为 null ref）。委托体内先判 null ref
        // 再读 DescriptorSet.VkHandle；续期版在句柄非零且等于 expected 后对同一
        // ref 原地写 LastUsedFrame，不增删字典条目、不动字典版本计数，LRU 淘汰序
        // 与原实现一致，零堆分配。GC 安全论证：条目 ref 只在委托单次调用期间的
        // 本地变量中存活，期间只执行取 ref、读字段/属性与写 int 三个不分配、不
        // 回调用户代码的动作，ref 不会在存活期内被移动或失效，返回前即消亡。
        private static void BuildDictDelegates()
        {
            MethodInfo closedGetValueRef = null;
            MethodInfo[] candidates = typeof(CollectionsMarshal).GetMethods(
                BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < candidates.Length; i++)
            {
                MethodInfo cand = candidates[i];
                if (cand.Name != "GetValueRefOrNullRef" || !cand.IsGenericMethodDefinition) continue;
                if (cand.GetGenericArguments().Length != 2) continue;
                ParameterInfo[] cps = cand.GetParameters();
                if (cps.Length != 2) continue;
                Type first = cps[0].ParameterType;
                if (!first.IsGenericType || first.GetGenericTypeDefinition() != typeof(Dictionary<,>)) continue;
                try { closedGetValueRef = cand.MakeGenericMethod(typeof(GpuTextureAllocation), userTextureType); }
                catch (Exception) { closedGetValueRef = null; }
                break;
            }
            if (closedGetValueRef == null) return;
            readHandle = BuildDictDelegate(closedGetValueRef, false) as ReadHandleDelegate;
            readHandleAndRenew = BuildDictDelegate(closedGetValueRef, true) as ReadAndRenewDelegate;
        }

        private static Delegate BuildDictDelegate(MethodInfo closedGetValueRef, bool renew)
        {
            Type owner = typeof(ImGuiVulkanRenderer);
            Type dictType = userTexturesField.FieldType;
            Type[] paramTypes = renew
                ? new Type[] { typeof(object), typeof(GpuTextureAllocation), typeof(IntPtr), typeof(int), typeof(IntPtr).MakeByRefType() }
                : new Type[] { typeof(object), typeof(GpuTextureAllocation), typeof(IntPtr).MakeByRefType() };
            DynamicMethod dm = new DynamicMethod(
                renew ? "G9002TryReadHandleAndRenew" : "G9002TryReadHandle",
                typeof(bool), paramTypes, owner, true);
            ILGenerator il = dm.GetILGenerator();
            LocalBuilder entryRef = il.DeclareLocal(userTextureType.MakeByRefType());
            LocalBuilder handleLocal = il.DeclareLocal(typeof(IntPtr));
            Label failLabel = il.DefineLabel();
            int outIndex = renew ? 4 : 2;

            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, dictType);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, closedGetValueRef);
            il.Emit(OpCodes.Stloc, entryRef);
            il.Emit(OpCodes.Ldloc, entryRef);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ceq);
            il.Emit(OpCodes.Brtrue_S, failLabel);
            il.Emit(OpCodes.Ldloc, entryRef);
            il.Emit(OpCodes.Ldflda, descriptorSetField);
            il.Emit(OpCodes.Call, vkDescriptorSetHandleProperty.GetGetMethod(true));
            il.Emit(OpCodes.Stloc, handleLocal);
            if (renew)
            {
                il.Emit(OpCodes.Ldloc, handleLocal);
                il.Emit(OpCodes.Brfalse_S, failLabel);
                il.Emit(OpCodes.Ldloc, handleLocal);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Bne_Un_S, failLabel);
                il.Emit(OpCodes.Ldloc, entryRef);
                il.Emit(OpCodes.Ldarg_3);
                il.Emit(OpCodes.Stfld, lastUsedFrameField);
            }
            il.Emit(OpCodes.Ldarg, (short)outIndex);
            il.Emit(OpCodes.Ldloc, handleLocal);
            il.Emit(OpCodes.Stind_I);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(failLabel);
            il.Emit(OpCodes.Ldarg, (short)outIndex);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Conv_I);
            il.Emit(OpCodes.Stind_I);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
            return dm.CreateDelegate(renew ? typeof(ReadAndRenewDelegate) : typeof(ReadHandleDelegate));
        }

        // 补丁方法签名必须与宿主 TryResolveTexture 逐字同形：(ImGuiGuiBackend, UnityEngine.Texture,
        // out ImTextureRef, ref bool) -> bool。ImTextureRef 不在编译引用集内，故用
        // MethodBuilder 以反射拿到的 Type 现场发码；此处保留最小 AssemblyBuilder
        // 而非 DynamicMethod 委托，是因为 Harmony 的 HarmonyMethod 以 MethodInfo
        // 为补丁载体，动态程序集中的真实类型方法对 Harmony 可见且可被其解析；
        // 方法体只调公开核心并往 texRef 写 _TexID。
        private static void GenerateEmittedPatches(Type backendType)
        {
            if (emittedPrefix != null && emittedPostfix != null) return;
            MethodInfo coreHit = typeof(G9002).GetMethod("TryHitCore", BindingFlags.Public | BindingFlags.Static);
            MethodInfo coreFill = typeof(G9002).GetMethod("FillCore", BindingFlags.Public | BindingFlags.Static);
            if (coreHit == null || coreFill == null) return;

            AssemblyBuilder asm = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName("RimLean.G9002.Generated"), AssemblyBuilderAccess.Run);
            ModuleBuilder mod = asm.DefineDynamicModule("Generated");
            TypeBuilder tb = mod.DefineType("RimLean.G9002.GeneratedPatches",
                TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);

            Type texRefByRef = texRefType.MakeByRefType();
            Type boolByRef = typeof(bool).MakeByRefType();

            MethodBuilder prefixBuilder = tb.DefineMethod("Prefix",
                MethodAttributes.Public | MethodAttributes.Static, typeof(bool),
                new Type[] { backendType, typeof(UnityEngine.Texture), texRefByRef, boolByRef });
            prefixBuilder.DefineParameter(1, ParameterAttributes.None, "__instance");
            prefixBuilder.DefineParameter(2, ParameterAttributes.None, "image");
            prefixBuilder.DefineParameter(3, ParameterAttributes.Out, "texRef");
            prefixBuilder.DefineParameter(4, ParameterAttributes.None, "__result");
            ILGenerator il = prefixBuilder.GetILGenerator();
            LocalBuilder handleLocal = il.DeclareLocal(typeof(IntPtr));
            LocalBuilder hitLocal = il.DeclareLocal(typeof(bool));
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldloca_S, handleLocal);
            il.Emit(OpCodes.Call, coreHit);
            il.Emit(OpCodes.Stloc_S, hitLocal);
            Label nativeLabel = il.DefineLabel();
            il.Emit(OpCodes.Ldloc_S, hitLocal);
            il.Emit(OpCodes.Brfalse_S, nativeLabel);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Initobj, texRefType);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldloc_S, handleLocal);
            il.Emit(OpCodes.Call, texIdConvertMethod);
            il.Emit(OpCodes.Stfld, texIdField);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stind_I1);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(nativeLabel);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Ret);

            MethodBuilder postfixBuilder = tb.DefineMethod("Postfix",
                MethodAttributes.Public | MethodAttributes.Static, typeof(void),
                new Type[] { backendType, typeof(UnityEngine.Texture), texRefByRef, typeof(bool) });
            postfixBuilder.DefineParameter(1, ParameterAttributes.None, "__instance");
            postfixBuilder.DefineParameter(2, ParameterAttributes.None, "image");
            postfixBuilder.DefineParameter(3, ParameterAttributes.Out, "texRef");
            postfixBuilder.DefineParameter(4, ParameterAttributes.None, "__result");
            ILGenerator il2 = postfixBuilder.GetILGenerator();
            Label doneLabel = il2.DefineLabel();
            il2.Emit(OpCodes.Ldarg_3);
            il2.Emit(OpCodes.Brfalse_S, doneLabel);
            // FillCore 只需 (backend, image, result)：不再装箱 texRef 传入。
            il2.Emit(OpCodes.Ldarg_0);
            il2.Emit(OpCodes.Ldarg_1);
            il2.Emit(OpCodes.Ldarg_3);
            il2.Emit(OpCodes.Call, coreFill);
            il2.MarkLabel(doneLabel);
            il2.Emit(OpCodes.Ret);

            Type generated = tb.CreateType();
            if (generated == null) return;
            emittedPrefix = generated.GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static);
            emittedPostfix = generated.GetMethod("Postfix", BindingFlags.Public | BindingFlags.Static);
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            EnsureEmittedPatches();
            if (emittedPrefix == null || emittedPostfix == null) return;
            MethodInfo transpiler = typeof(G9002).GetMethod("TranspilerTryResolveTexture",
                BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(emittedPrefix),
                postfix: new HarmonyMethod(emittedPostfix),
                transpiler: transpiler != null ? new HarmonyMethod(transpiler) : null);
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9002 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (resolveError != null) return "G9002 " + resolveError;
            if (targetMethod == null) return "G9002 目标 TryResolveTexture 缺失";
            if (targetMethod.IsStatic) return "G9002 TryResolveTexture 应为实例方法，实测为静态";

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2 || ps[0].Name != "image" || ps[1].Name != "texRef" ||
                ps[0].ParameterType != typeof(UnityEngine.Texture) ||
                !ps[1].ParameterType.IsByRef || !ps[1].IsOut ||
                ps[1].ParameterType.GetElementType() != texRefType)
                return "G9002 宿主形参名/形态漂移（要求 image: Texture、texRef: out ImTextureRef）";

            // 成员极性：实例成员必须是实例，静态成员必须是静态，类型漂移一律 Block。
            if (hostField.IsStatic || hostField.FieldType != typeof(ImGuiHost))
                return "G9002 ImGuiGuiBackend.host 应为实例字段（ImGuiHost）";
            if (frameNumberField.IsStatic || frameNumberField.FieldType != typeof(int))
                return "G9002 ImGuiVulkanRenderer._frameNumber 应为实例 int 字段";
            if (userTexturesField.IsStatic ||
                !userTexturesField.FieldType.IsGenericType ||
                userTexturesField.FieldType.GetGenericTypeDefinition() != typeof(Dictionary<,>) ||
                userTexturesField.FieldType.GetGenericArguments()[0] != typeof(GpuTextureAllocation) ||
                userTexturesField.FieldType.GetGenericArguments()[1] != userTextureType)
                return "G9002 ImGuiVulkanRenderer._userTextures 形态漂移";
            if (!reportedUnresolvedField.IsStatic ||
                !reportedUnresolvedField.FieldType.IsGenericType ||
                reportedUnresolvedField.FieldType.GetGenericTypeDefinition() != typeof(ConditionalWeakTable<,>))
                return "G9002 ImGuiGuiBackend.reportedUnresolved 应为静态 ConditionalWeakTable 字段";
            if (lastUsedFrameField.IsStatic || lastUsedFrameField.FieldType != typeof(int))
                return "G9002 UserTexture.LastUsedFrame 应为实例 int 字段";
            if (descriptorSetField.IsStatic || descriptorSetField.FieldType != vkDescriptorSetType)
                return "G9002 UserTexture.DescriptorSet 应为实例 VkDescriptorSet 字段";
            if (rendererGetter.IsStatic || rendererGetter.ReturnType != typeof(ImGuiVulkanRenderer) ||
                rendererGetter.GetParameters().Length != 0)
                return "G9002 ImGuiHost.get_Renderer 应为无参实例方法且返回 ImGuiVulkanRenderer";
            if (tryGetTexRefMethod.IsStatic)
                return "G9002 ImGuiVulkanRenderer.TryGetTexRef 应为实例方法";
            if (markUsedMethod.IsStatic || markUsedMethod.ReturnType != typeof(void) ||
                markUsedMethod.GetParameters().Length != 0)
                return "G9002 GpuTextureAllocation.MarkUsed 应为无参实例 void 方法";
            if (isDisposedGetter.IsStatic || isDisposedGetter.ReturnType != typeof(bool) ||
                isDisposedGetter.GetParameters().Length != 0)
                return "G9002 GpuTextureAllocation.get_IsDisposed 应为无参实例 bool 方法";
            if (imageViewGetter.IsStatic || imageViewGetter.ReturnType != vkImageViewType ||
                imageViewGetter.GetParameters().Length != 0)
                return "G9002 GpuTextureAllocation.get_ImageView 应为无参实例方法且返回 VkImageView";
            if (vkHandleProperty.GetGetMethod(true) == null ||
                vkHandleProperty.GetGetMethod(true).IsStatic)
                return "G9002 VkImageView.VkHandle 应为实例只读属性";
            if (texIdField.IsStatic || texIdField.FieldType != texIdType)
                return "G9002 ImTextureRef._TexID 应为实例 ImTextureID 字段";
            EnsureEmittedPatches();
            // 真实纹理载体形态：值类型、非 ref-like、显式布局 Size=16、_TexID 偏移 8。
            if (!texRefType.IsValueType)
                return "G9002 ImTextureRef 应为值类型";
            bool texRefByRefLike = false;
            foreach (CustomAttributeData cad in texRefType.GetCustomAttributesData())
                if (cad.AttributeType.FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute") texRefByRefLike = true;
            if (texRefByRefLike)
                return "G9002 ImTextureRef 不应为 IsByRefLike 类型";
            if (texRefType.StructLayoutAttribute == null || texRefType.StructLayoutAttribute.Size != 16)
                return "G9002 ImTextureRef 显式布局 Size 应为 16";
            object[] texIdOffsetAttrs = texIdField.GetCustomAttributes(typeof(FieldOffsetAttribute), false);
            if (texIdOffsetAttrs.Length != 1 || ((FieldOffsetAttribute)texIdOffsetAttrs[0]).Value != 8)
                return "G9002 ImTextureRef._TexID FieldOffset 应为 8";
            if (texIdConvertMethod.ReturnType != texIdType || texIdConvertMethod.GetParameters().Length != 1 ||
                texIdConvertMethod.GetParameters()[0].ParameterType != typeof(IntPtr) || !texIdConvertMethod.IsStatic)
                return "G9002 ImTextureID 转换算子应为 static (IntPtr)->ImTextureID";
            if (vkDescriptorSetHandleProperty.PropertyType != typeof(IntPtr) ||
                vkDescriptorSetHandleProperty.GetGetMethod(true) == null ||
                vkDescriptorSetHandleProperty.GetGetMethod(true).IsStatic ||
                vkDescriptorSetHandleProperty.GetGetMethod(true).GetParameters().Length != 0 ||
                vkDescriptorSetHandleProperty.GetGetMethod(true).ReturnType != typeof(IntPtr))
                return "G9002 VkDescriptorSet.VkHandle 应为实例只读 IntPtr 属性";
            if (readHandle == null || readHandleAndRenew == null)
                return "G9002 宿主字典强类型委托未生成";
            if (emittedPrefix == null || emittedPostfix == null)
                return "G9002 发码补丁方法未生成（签名无法与宿主对齐）";
            // 发码补丁签名逐字同形：Prefix(backend, Texture, out texRef, ref bool)->bool，
            // Postfix(backend, Texture, out texRef, bool)->void。
            ParameterInfo[] prePs = emittedPrefix.GetParameters();
            ParameterInfo[] postPs = emittedPostfix.GetParameters();
            if (emittedPrefix.ReturnType != typeof(bool) || emittedPostfix.ReturnType != typeof(void) ||
                prePs.Length != 4 || postPs.Length != 4 ||
                prePs[0].ParameterType != typeof(ImGuiGuiBackend) || postPs[0].ParameterType != typeof(ImGuiGuiBackend) ||
                prePs[1].ParameterType != typeof(UnityEngine.Texture) || postPs[1].ParameterType != typeof(UnityEngine.Texture) ||
                !prePs[2].ParameterType.IsByRef || !prePs[2].IsOut || prePs[2].ParameterType.GetElementType() != texRefType ||
                !postPs[2].ParameterType.IsByRef || !postPs[2].IsOut || postPs[2].ParameterType.GetElementType() != texRefType ||
                !prePs[3].ParameterType.IsByRef || prePs[3].ParameterType.GetElementType() != typeof(bool) ||
                postPs[3].ParameterType != typeof(bool))
                return "G9002 发码补丁签名与宿主 TryResolveTexture 不逐字同形";
            EnsureEmittedPatches();
            if (emittedPrefix == null || emittedPostfix == null)
                return "G9002 发码补丁方法未生成（签名无法与宿主对齐）";
            if (typeof(G9002).GetMethod("TranspilerTryResolveTexture",
                    BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9002 Transpiler 方法签名异常";
            if (typeof(G9002).GetMethod("TryHitCore", BindingFlags.Public | BindingFlags.Static) == null ||
                typeof(G9002).GetMethod("FillCore", BindingFlags.Public | BindingFlags.Static) == null)
                return "G9002 发码调用面（TryHitCore/FillCore）缺失";

            // 锚点核验：以下成员与目标同属 RimWorld.dll，MethodDef/FieldDef token 可直接比数值。
            MethodBody body = targetMethod.GetMethodBody();
            byte[] ilBytes = body != null ? body.GetILAsByteArray() : null;
            if (ilBytes == null || ilBytes.Length != 198)
                return "G9002 TryResolveTexture codeSize 漂移（实测 " +
                    (ilBytes != null ? ilBytes.Length.ToString() : "null") + "，要求 198）";
            int tryGetRefs = TokenCount(targetMethod, tryGetTexRefMethod.MetadataToken);
            if (tryGetRefs != 1)
                return "G9002 TryResolveTexture 内 call TryGetTexRef 锚点数=" + tryGetRefs + "，要求 1（宿主 IL 已漂移）";
            int hostRefs = TokenCount(targetMethod, hostField.MetadataToken);
            if (hostRefs != 1)
                return "G9002 TryResolveTexture 内 ldfld host 锚点数=" + hostRefs + "，要求 1（宿主 IL 已漂移）";
            int rendererRefs = TokenCount(targetMethod, rendererGetter.MetadataToken);
            if (rendererRefs != 1)
                return "G9002 TryResolveTexture 内 get_Renderer 锚点数=" + rendererRefs + "，要求 1（宿主 IL 已漂移）";
            int frameRefs = TokenCount(tryGetTexRefMethod, frameNumberField.MetadataToken);
            if (frameRefs != 1)
                return "G9002 TryGetTexRef 内 ldfld _frameNumber 锚点数=" + frameRefs + "，要求 1（宿主 IL 已漂移）";
            int lastUsedRefs = TokenCount(tryGetTexRefMethod, lastUsedFrameField.MetadataToken);
            if (lastUsedRefs != 1)
                return "G9002 TryGetTexRef 内 stfld LastUsedFrame 锚点数=" + lastUsedRefs + "，要求 1（宿主 IL 已漂移）";

            // 布局硬门已在上方以真实类型的显式布局属性核验（Size=16、_TexID 偏移 8）；
            // 此处不再与任何本地镜像结构体做尺寸比对。
            return null;
        }

        private static int TokenCount(MethodBase host, int token)
        {
            if (host == null) return -1;
            MethodBody body;
            try { body = host.GetMethodBody(); }
            catch (Exception) { return -1; }
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            byte b0 = (byte)token, b1 = (byte)(token >> 8), b2 = (byte)(token >> 16), b3 = (byte)(token >> 24);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            return n;
        }

        // 字典本体以 object 缓存（真实类型由 Validate() 核验字段类型）；一切读写经
        // readHandle / readHandleAndRenew 强类型委托在本字典上原地完成。
        private static object UserTexturesOf(ImGuiVulkanRenderer renderer)
        {
            return userTexturesField.GetValue(renderer);
        }

        private static BackendCache CacheFor(ImGuiGuiBackend backend, ImGuiVulkanRenderer renderer)
        {
            BackendCache cache = Caches.GetValue(backend, CreateCacheCallback);
            if (!ReferenceEquals(cache.RendererKey, renderer))
            {
                cache.RendererKey = renderer;
                cache.CachedUserTextures = UserTexturesOf(renderer);
            }
            return cache;
        }

        private static bool LenientImageViewIsNull(GpuTextureAllocation alloc)
        {
            // get_ImageView 是实例方法，Invoke 必须传 alloc 本人（静态性已在 Validate 硬门核实）。
            object imageView = imageViewGetter.Invoke(alloc, null);
            if (imageView == null) return true;
            object handle = vkHandleProperty.GetValue(imageView, null);
            return handle == null || (IntPtr)handle == IntPtr.Zero;
        }

        // 发码 Prefix 的调用面：全部命中条件满足时续期并回出描述符句柄，否则返回 false
        // 交原方法体执行。不在此计命中以外的 texRef 写回（由发码层统一写）。
        // 计数规则（统一门后）：query 只由本方法计，State 门通过后计 query 一次；
        // 未激活直接返回不计数；FillCore 不计 query，只计 fills/fallback 闭合。
        // hits 只计本方法（Prefix 快路径）命中；Postfix 回填成功另计 fills，不混入 hits。
        public static bool TryHitCore(object backendObj, object imageObj, out IntPtr descriptorHandle)
        {
            descriptorHandle = IntPtr.Zero;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return false; }
            queries++;
            try
            {
                ImGuiGuiBackend backend = backendObj as ImGuiGuiBackend;
                UnityEngine.Texture image = imageObj as UnityEngine.Texture;
                if (backend == null || image == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }

                ImGuiHost host = hostOf(backend);
                if (host == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }
                ImGuiVulkanRenderer renderer = host.Renderer;
                if (renderer == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }

                BackendCache cache = CacheFor(backend, renderer);
                if (cache.CachedUserTextures == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }

                int frame = frameNumberOf(renderer);
                FrameTexSlot slot = cache.Slots[RuntimeHelpers.GetHashCode(image) & SlotMask];
                if (slot.CachedFrame != frame || !ReferenceEquals(slot.Image, image))
                {
                    fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return false;
                }

                GpuTextureAllocation gpu;
                if (image is UnityEngine.Texture2D tex2d)
                {
                    if (!tex2d.EnsureGpuResident()) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }
                    gpu = tex2d.GpuTexture;
                }
                else if (image is UnityEngine.RenderTexture renderTexture)
                {
                    gpu = renderTexture.GpuTexture;
                }
                else
                {
                    fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return false;
                }

                if (gpu == null || gpu.IsDisposed) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }
                if (LenientImageViewIsNull(gpu)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return false; }

                IntPtr actualHandle;
                if (!readHandle(cache.CachedUserTextures, gpu, out actualHandle) ||
                    actualHandle == IntPtr.Zero ||
                    actualHandle != slot.DescriptorHandle)
                {
                    fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return false;
                }

                gpu.MarkUsed();
                IntPtr renewedHandle;
                if (!readHandleAndRenew(cache.CachedUserTextures, gpu, slot.DescriptorHandle, frame, out renewedHandle) ||
                    renewedHandle != slot.DescriptorHandle)
                {
                    fallbacks++; if (meter) ModuleProbe.Miss(Slot);
                    return false;
                }
                descriptorHandle = renewedHandle;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception)
            {
                fallbacks++;
                return false;
            }
        }

        // 发码 Postfix 的调用面：只在原生返回 true 时把本帧成功结果记进槽位。
        // 槽位不存 texRef（下次命中直接用条目里的句柄重建），故签名只有三参。
        // 计数规则（统一门后）：本方法不计 query（query 只由 TryHitCore 计）；State/result
        // 门通过后的每次调用恰计 fills 或 fallbacks 之一，门前早退不计数。
        // fills 只计本方法回填成功；hits 只计 TryHitCore 的 Prefix 短路命中，两者不混计。
        public static void FillCore(object backendObj, object imageObj, bool result)
        {
            try
            {
                if (State == null || !State.Active || !result) return;
                ImGuiGuiBackend backend = backendObj as ImGuiGuiBackend;
                UnityEngine.Texture image = imageObj as UnityEngine.Texture;
                if (backend == null || image == null) { fallbacks++; return; }

                BackendCache cache;
                if (!Caches.TryGetValue(backend, out cache)) { fallbacks++; return; }
                ImGuiHost host = hostOf(backend);
                if (host == null) { fallbacks++; return; }
                ImGuiVulkanRenderer renderer = host.Renderer;
                if (renderer == null || !ReferenceEquals(cache.RendererKey, renderer)) { fallbacks++; return; }
                if (cache.CachedUserTextures == null) { fallbacks++; return; }

                GpuTextureAllocation gpu;
                if (image is UnityEngine.Texture2D tex2d) gpu = tex2d.GpuTexture;
                else if (image is UnityEngine.RenderTexture renderTexture) gpu = renderTexture.GpuTexture;
                else { fallbacks++; return; }
                if (gpu == null) { fallbacks++; return; }

                IntPtr entryHandle;
                if (!readHandle(cache.CachedUserTextures, gpu, out entryHandle)) { fallbacks++; return; }

                ref FrameTexSlot slot = ref cache.Slots[RuntimeHelpers.GetHashCode(image) & SlotMask];
                slot.Image = image;
                slot.GpuAlloc = gpu;
                slot.DescriptorHandle = entryHandle;
                slot.CachedFrame = frameNumberOf(renderer);
                fills++;
            }
            catch (Exception)
            {
                fallbacks++;
            }
        }

        // 恒等转译：先 IL.Copy 快照再放行副本，不改写任何一条指令。
        // 短路语义全在发码 Prefix/Postfix；本方法的存在是保留该挂载点的转译形态位，
        // 使将来宿主 IL 漂移时能在此处加锚点校验而不必改安装形态。
        private static IEnumerable<CodeInstruction> TranspilerTryResolveTexture(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = null;
            try
            {
                original = IL.Copy(instructions);
                transpilerPasses++;
                return original;
            }
            catch (Exception)
            {
                fallbacks++;
                return original ?? instructions;
            }
        }

        public static string Report()
        {
            return "G9002 queries=" + queries + " hits=" + hits + " fills=" + fills + " fallbacks=" + fallbacks
                + " transpiler-passes=" + transpilerPasses;
        }
    }
}
