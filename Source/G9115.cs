using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorldWaylith.Rendering;

namespace RimLean
{
    // =====================================================================
    // G9115 · 地图透明深度加载屏障数组复用（Transpiler 只换分配来源）
    //
    // ExactKey : RimWorld::RimWorldWaylith.Rendering.MapRenderFeature+MapMainPass::
    //            RecordTransparentDepthLoadBarrier(Brutal.VulkanApi.CommandBuffer,int)
    
    // 补丁目标 : 同上（Harmony Transpiler，只替换方法体内唯一一处 newarr）
    // 静态性   : 当前版本实查 NONSTATIC private void RecordTransparentDepthLoadBarrier
    
    //
    
    
    
    //       new VkImageMemoryBarrier
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   Windows 宿主上本方法恒不触发，Report 计数将如实保持零——不夸大覆盖面。
    //
    
    //   一个长度 1 的数组；其余全是值类型局部与栈上构造，零堆分配。
    //
    
    
    //   每 1000 次影子比对。但本方法形参类型 Brutal.VulkanApi.CommandBuffer 定义在
    //   Brutal.Vulkan 程序集（当前版本 IL 的 [Brutal.Vulkan] 引用实读），而 build-17
    //   引用集里没有该程序集 ⇒ C# 前缀连形参类型名都写不出来（同簇已集成模块
    //   G9113 当前版本实读后已为同一理由改用 Transpiler，并已通过集成验真）。
    //   另 MapMainPass 是 private 嵌套类型，前缀也要靠反射取 sceneTargets 字段与
    //   Current(frame).Depth.Image 链，每帧反射调用的代价会超过省下的数组分配。
    //   ⇒ 本模块改为 Transpiler：只把那一处 newarr 换成线程复用槽，宿主其余指令
    //   （全部掩码/布局常量、Current/Depth/Image 取用、PipelineBarrier 调用与
    
    //   脆弱的整段改写；本目标在 RimWorld.dll，且改动仅一处分配指令、有全结构前提
    //   校验把关（见下），不属于该禁区。
    //
    // 行为严格等价论证（构造性等价，不是重放等价）：
    
    
    
    
    
    //     紧接着就是 call op_Implicit（数组转 ReadOnlySpan）并同步交给
    
    //     保存，所以复用同一底层数组在语义上不可见。
    //   · 缓冲按 [ThreadStatic] 分线程，绝不跨线程共享；槽内只保存数组容器本身，
    //     不保存 barrier 内容、不保存 Depth.Image 句柄——Image 仍由原指令每调用
    
    //   · 不改任何宿主常量、分支、调用次序与异常语义：替换只发生在 newarr 一处，
    
    
    //     故负长度/异常路径差异不可达。
    //
    // 明确不做项：
    
    //     影子比对——没有第二条路径可比，构造本身即等价。
    //   · 不缓存 Image 句柄、不按 frame 建帧槽、不碰 EnsureGpuResident/MarkUsed
    //     （本方法体内本就没有这两类调用，一次不省无从谈起，宿主调用序原样）。
    //   · 不跨 Pass 延后或重排任何记录动作。
    //
    // 安全网：
    
    
    //     任一不符 ⇒ 返回 IL.Copy 快照原件（fallbacks++），一个字节都不改。
    //   · Validate 结构自校准失败 ⇒ 返回 BLOCK 字符串拒绝安装（fail-closed）。
    //   · 缓冲按线程惰性创建，静态构造不读任何运行态，存档中途启用安全。
    // =====================================================================
    [LeanModule("G9115", "透明深度屏障数组复用", 1, HostGen.V17)]
    public static class G9115
    {
        public static ModuleState State;
        private const int Slot = 872;
        // ★ RimLean 特敏探针：Slot=manifest行号873，模板形态（Entered入口/guard假Fallback/Hit生效/Miss未生效，catch不计）。

        public const string ContractId = "G9115.MapMainPass.RecordTransparentDepthLoadBarrier.v1";
        public const string ContractDescription =
            @"改什么：地图画面在透明物件渲染前要插入一道深度加载屏障，宿主每次调用都新建一个只有
            1 个元素的屏障数组再填好交出去。本模块把那次新建换成当前线程上复用的同一个数组，
            数组里的每个字段仍由宿主原指令逐个写好，Depth 图像也仍由宿主原指令每调用现取，
            本模块只换数组的来路，不换任何内容。
            ";

        private static Type mapMainPassType;
        private static MethodInfo targetMethod;
        private static FieldInfo sceneTargetsField;
        private static MethodInfo currentMethod;
        private static PropertyInfo depthProperty;
        private static PropertyInfo imageProperty;
        private static MethodInfo slotOpenMethod;
        private static bool resolved;

        // 每线程的复用槽：[ThreadStatic] 分线程 ⇒ 绝不跨线程共享；惰性创建 ⇒ 静态构造零运行态读取。
        // 只有一个站点，槽号恒为 0；用 object[] 是为了让元素类型在打补丁期才闭合，
        // 本模块源码里不需要写出任何 Brutal.Vulkan 类型名。
        [ThreadStatic] private static object[] barrierSlots;

        private static long queries, hits, fallbacks;
        private static long allocations, patchedSites;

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

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                // MapMainPass 是 MapRenderFeature 的 private 嵌套类型，只能反射取型。
                mapMainPassType = typeof(MapRenderFeature).GetNestedType("MapMainPass",
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (mapMainPassType != null)
                {
                    targetMethod = FindMethod(mapMainPassType, "RecordTransparentDepthLoadBarrier", 2);
                    sceneTargetsField = mapMainPassType.GetField("sceneTargets",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (sceneTargetsField != null)
                    {
                        currentMethod = FindMethod(sceneTargetsField.FieldType, "Current", 1);
                        if (currentMethod != null)
                        {
                            depthProperty = currentMethod.ReturnType.GetProperty("Depth",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            if (depthProperty != null)
                            {
                                imageProperty = depthProperty.PropertyType.GetProperty("Image",
                                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            }
                        }
                    }
                }
                slotOpenMethod = typeof(G9115).GetMethod("BarrierBuffer",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mapMainPassType = null;
                targetMethod = null;
                sceneTargetsField = null;
                currentMethod = null;
                depthProperty = null;
                imageProperty = null;
                slotOpenMethod = null;
            }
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
            MethodInfo transpiler = typeof(G9115).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (transpiler != null)
                harmony.Patch(targetMethod, transpiler: new HarmonyMethod(transpiler));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9115 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (mapMainPassType == null)
                return "G9115 嵌套类型 MapRenderFeature/MapMainPass 缺失";
            if (targetMethod == null)
                return "G9115 目标 MapMainPass::RecordTransparentDepthLoadBarrier(CommandBuffer,int) 缺失";
            if (targetMethod.IsStatic)
                return "G9115 目标方法应为实例方法（静态性极性不符）";
            if (targetMethod.DeclaringType != mapMainPassType)
                return "G9115 目标方法声明类型不是 MapMainPass（只认声明处）";
            if (targetMethod.ReturnType != typeof(void))
                return "G9115 目标方法应返回 void";
            
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out int normCs, out string normSha, out string normErr))
                return "G9115 目标方法归一化指纹计算失败：" + normErr;
            if (normSha != "0142abaf32ba5e86")
                return "G9115 目标方法归一化指纹=" + normSha
                    + "，要求 0142abaf32ba5e86（宿主 IL 已漂移）";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2)
                return "G9115 目标方法形参数=" + ps.Length + "，要求 2（重载或签名已变）";
            if (ps[0].Name != "cmd" || ps[1].Name != "frame")
                return "G9115 目标方法形参名=" + ps[0].Name + "," + ps[1].Name + "，要求 cmd,frame";
            string p0Type = ps[0].ParameterType == null ? "(null)" : ps[0].ParameterType.FullName;
            if (p0Type != "Brutal.VulkanApi.CommandBuffer")
                return "G9115 目标方法形参 0 类型=" + p0Type + "，要求 Brutal.VulkanApi.CommandBuffer";
            if (ps[1].ParameterType != typeof(int))
                return "G9115 目标方法形参 1 类型=" + ps[1].ParameterType + "，要求 System.Int32";
            if (sceneTargetsField == null)
                return "G9115 MapMainPass::sceneTargets 字段缺失（等价性链起点）";
            if (sceneTargetsField.IsStatic)
                return "G9115 MapMainPass::sceneTargets 应为实例字段，实测为静态";
            if (currentMethod == null)
                return "G9115 SceneColorTargets::Current(int) 缺失（等价性链）";
            if (currentMethod.IsStatic)
                return "G9115 SceneColorTargets::Current 应为实例方法，实测为静态";
            if (depthProperty == null || depthProperty.GetGetMethod(true) == null)
                return "G9115 RenderTexture::Depth 属性缺失（等价性链）";
            if (depthProperty.GetGetMethod(true).IsStatic)
                return "G9115 RenderTexture::Depth 应为实例属性，实测为静态";
            if (imageProperty == null || imageProperty.GetGetMethod(true) == null)
                return "G9115 GpuTextureAllocation::Image 属性缺失（等价性链）";
            if (imageProperty.GetGetMethod(true).IsStatic)
                return "G9115 GpuTextureAllocation::Image 应为实例属性，实测为静态";
            if (slotOpenMethod == null || !slotOpenMethod.IsStatic || !slotOpenMethod.IsGenericMethodDefinition)
                return "G9115 复用槽入口 BarrierBuffer<T> 未解析到或不是静态泛型定义";
            if (typeof(G9115).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9115 Transpiler 方法签名异常";
            
            byte[] ilBytes = null;
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                ilBytes = body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception) { ilBytes = null; }
            if (ilBytes == null)
                return "G9115 目标方法体不可读";
            if (ilBytes.Length != 205)
                return "G9115 目标方法体长度=" + ilBytes.Length + "，要求 ...（宿主 IL 已漂移）";
            // 锚点核验：sceneTargets 是 MapMainPass 自有字段（FieldDef token 与
            
            int anchorRefs = TokenCount(targetMethod, sceneTargetsField.MetadataToken);
            if (anchorRefs != 1)
                return "G9115 目标方法内 sceneTargets 字段锚点数=" + anchorRefs + "，要求 1（宿主 IL 已漂移）";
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

        // 只替换唯一一处 newarr；站点在任何一条前提上不符都返回 IL.Copy 得到的快照原件。
        // 注意：全部前提校验都在改写副本之前完成，改写只动副本、绝不就地改写入参列表。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = null;
            bool mutated = false;
            try
            {
                original = IL.Copy(instructions);
                if (State != null && State.Blocked) { fallbacks++; return original; }
                Resolve();
                if (slotOpenMethod == null) { fallbacks++; return original; }

                int matches = 0, at = -1;
                Type elem = null;
                for (int i = 0; i < original.Count; i++)
                {
                    if (original[i].opcode != OpCodes.Newarr) continue;
                    Type t = original[i].operand as Type;
                    if (t == null || !t.IsValueType) continue; // 只认值类型数组（堆分配本体）
                    matches++;
                    at = i;
                    elem = t;
                }
                if (matches != 1 || at < 0 || elem == null) { fallbacks++; return original; }
                if (!SiteIsReusable(original, at)) { fallbacks++; return original; }

                MethodInfo closed;
                try { closed = slotOpenMethod.MakeGenericMethod(elem); }
                catch (Exception) { fallbacks++; return original; }
                if (closed == null) { fallbacks++; return original; }

                
                
                CodeInstruction oldNewarr = original[at];
                CodeInstruction slotIndex = new CodeInstruction(OpCodes.Ldc_I4, 0);
                slotIndex.labels = oldNewarr.labels;
                slotIndex.blocks = oldNewarr.blocks;
                original[at] = slotIndex;
                mutated = true;
                original.Insert(at + 1, new CodeInstruction(OpCodes.Call, closed));
                patchedSites++;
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

        // 站点可复用的结构前提（与当前版本 IL 逐条对齐）：
        
        // 数组存入局部后全文只被读取 1 次，且消费点紧跟 op_Implicit（数组→Span）。
        private static bool SiteIsReusable(List<CodeInstruction> body, int at)
        {
            CodeInstruction c = body[at];
            if (c.labels != null && c.labels.Count > 0) return false;
            if (c.blocks != null && c.blocks.Count > 0) return false;
            if (at == 0 || at + 1 >= body.Count) return false;
            if (body[at - 1].opcode != OpCodes.Ldc_I4_1) return false;
            if (body[at + 1].opcode != OpCodes.Dup) return false;

            int local = -1;
            for (int i = at + 1; i < body.Count && local < 0; i++)
            {
                int idx;
                if (TryLocalIndex(body[i], true, out idx)) local = idx;
            }
            if (local < 0) return false;

            int loads = 0, loadAt = -1;
            for (int i = at + 1; i < body.Count; i++)
            {
                int idx;
                if (!TryLocalIndex(body[i], false, out idx)) continue;
                if (idx != local) continue;
                loads++;
                loadAt = i;
            }
            if (loads != 1) return false;

            for (int i = loadAt + 1; i < body.Count && i <= loadAt + 2; i++)
            {
                MethodBase consumer = body[i].operand as MethodBase;
                if (consumer != null && consumer.Name == "op_Implicit") return true;
            }
            return false;
        }

        private static bool TryLocalIndex(CodeInstruction c, bool store, out int index)
        {
            index = -1;
            if (c == null) return false;
            string n = c.opcode.Name;
            string prefix = store ? "stloc" : "ldloc";
            if (!n.StartsWith(prefix, StringComparison.Ordinal)) return false;
            string tail = n.Substring(prefix.Length);
            if (tail.Length == 2 && tail[0] == '.' && tail[1] >= '0' && tail[1] <= '3')
            {
                index = tail[1] - '0';
                return true;
            }
            if (tail.Length != 0 && tail != ".s") return false;
            object o = c.operand;
            if (o is int) { index = (int)o; return true; }
            if (o is byte) { index = (byte)o; return true; }
            if (o is short) { index = (short)o; return true; }
            LocalVariableInfo lv = o as LocalVariableInfo;
            if (lv != null) { index = lv.LocalIndex; return true; }
            return false;
        }

        // 复用槽落点（必须 public：它会被目标方法体直接 call）。
        // T 由原 newarr 的元素类型在打补丁期闭合，所以本模块不需要写出任何
        // Brutal.Vulkan 类型名。每次进入计一次 query 与 hit，计数即活性证据。
        public static T[] BarrierBuffer<T>(int length, int slot)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            queries++;
            hits++;
            int cap = length < 0 ? 0 : length;
            object[] slots = barrierSlots;
            if (slots == null)
            {
                slots = new object[slot + 1];
                barrierSlots = slots;
            }
            else if (slot >= slots.Length)
            {
                object[] grown = new object[slot + 1];
                Array.Copy(slots, grown, slots.Length);
                barrierSlots = slots = grown;
            }
            T[] buf = slots[slot] as T[];
            if (buf == null || buf.Length != cap)
            {
                buf = new T[cap];
                slots[slot] = buf;
                allocations++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            else if (meter) ModuleProbe.Hit(Slot);
            return buf;
        }

        public static string Report()
        {
            return "G9115 queries=" + queries + " hits=" + hits + " fallbacks=" + fallbacks
                + " buffers=" + allocations + " transpiler-rewrites=" + patchedSites;
        }
    }
}
