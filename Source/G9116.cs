// =====================================================================
// G9116 · WorldMainPass::RecordDepthLoadBarrier 深度屏障数组复用
//
// ExactKey : RimWorld::RimWorldWaylith.Rendering.WorldRenderFeature+WorldMainPass::

// 场景     : Vulkan 管线屏障分配 · 热帧路径
// 改写形态 : Harmony Transpiler —— 只把原体里那一处 newarr VkImageMemoryBarrier[1]
//            换成对 BarrierBuffer<T>(int,int) 的调用，其余 63 条指令一字不动。
//


// 该形态需要对 Waylith.dll 做脆弱的 IL Transpiler。当前实测三点使该形态不可行或不必要：
//   1. 形参/屏障类型（CommandBuffer、VkImage、VkImageMemoryBarrier）全部定义在
//      [Brutal.Vulkan] 程序集（当前 IL 的 AssemblyRef 实读：valuetype
//      [Brutal.Vulkan]Brutal.VulkanApi.*），而本工程 build-17 引用集里没有它
//      （已集成 G9113 的判据②：C# 里写不出这些类型名，Prefix 连形参
//      都声明不出来；Source 目录内零 using Brutal 先例可佐证）。以 object 形参
//      加每帧反射调用 PipelineBarrier 代偿，成本远高于要省的一次小数组分配。
//   2. 本方法当前位于 RimWorld.dll（308KB 托管层，类型 RimWorldWaylith.Rendering.
//      WorldRenderFeature 的 private 嵌套类 WorldMainPass），不在 Waylith.dll；
//      且本转译不是逐指令改逻辑，而是全有或全无地只换分配来源（同 G9113 先例）。

//      形参只有 cmd 与 depthImage，无帧序号入参，屏障内容是 depthImage 的纯函数，

//      影子比对无的放矢，故不做。InlineArray1 值槽亦不采用：复用数组与值槽
//      在「同步消费」前提下等价（见等价论证），且与已验真的 G9113 槽位形态一致。


// 与本模块同为不触发、行为不变；收益只落在 macOS 渲染路径。本模块不扩大该守卫。
//
// ---- 宿主原体（当前 IL 逐指令实读，Code size 184 / 64 条 / maxstack 7）------





//     DepthStencilAttachmentOptimal）、SrcQueueFamilyIndex=-1、DstQueueFamilyIndex=-1、








//   统计：newarr=1、分支=0、call=4（两个值类型 .ctor + op_Implicit + PipelineBarrier，
//   全是值类型构造、零堆分配）、box/lock/linq=0。唯一的真实堆分配就是这处 newarr[1]。

//   (ctx.CommandBuffer, targets.Current(submissionFrameIndex).Depth.Image)。
//
// ---- 严格等价论证 -------------------------------------------------------


//     复用数组里的旧内容不可能泄漏到屏障里（构造器先行清零亦封死未赋字段）。

//     op_Implicit 转 ReadOnlySpan 并同步交给 PipelineBarrier；该形参在当前
//     Brutal.Vulkan 里是 scoped ReadOnlySpan（本次成员查询实读签名），
//     且 span 无法逃出单个调用、更无法被保存引用；其内部紧接着以 span 指针
//     同步调用 vkCmdPipelineBarrier.Invoke 完成录制，值在录制时即被驱动拷贝。
//     跨调用复用只发生在本线程上一次调用返回之后，绝无别名在途。

//     的主线亲和性由此满足）；队列族 -1、掩码、布局、阶段、依赖标志的常量
//     全部仍由原版指令逐字写入，未被本模块触碰。
//   · 不改任何宿主调用、常量、分支、异常语义与先后次序：转译只把 newarr 换成

//     （原栈为 [len]，替换后 [len, slot] 经调用得到同一型数组）。
//   · 方法纯函数：只读形参 cmd/depthImage，不读字段、不读全局、无 Rand、无状态，
//     故无失效源、无存档语义影响，存档中途启用安全。
//
// ---- 安全网 --------------------------------------------------------------

//     标签/异常块、数组局部不是单次读取、消费点不是 op_Implicit）⇒ 返回
//     IL.Copy 的快照原件，一个字节都不改入参列表。
//   · Validate 硬拦截：嵌套类型/目标方法/调用方缺失、静态性或返回类型极性错误、
//     形参名与类型串不符、调用方内调用锚点计数不等于 1、方法体字节数不等于
//     当前 184、消费点类型 PipelineBarrier<T> 不存在 ⇒ 返回 BLOCK 不安装。
//   · BarrierBuffer 分配失败（OOM）时异常照原样冒泡，与原 newarr 语义一致，
//     本模块不吞异常路径（计数器自增在分配之前属近似读数，不参与判定）。
//
// ---- 明确不做 ------------------------------------------------------------
//   · 不改屏障掩码/布局/队列族/子资源范围/管线阶段/依赖标志，不增删任何宿主调用。
//   · 不以 Prefix 重放方法体、不在 C# 里点名任何 Brutal.Vulkan 类型（源代码只
//     以字符串 + 反射核验）；不引入 Brutal.Vulkan 程序集引用。
//   · 不建 (frameNumber, depthImage) 映射缓存、不做影子比对（理由见第 3 点）。
//   · 不动 Platform.IsMacOS 调用守卫，不主动在任何平台额外触发原体。
//   · 不碰 G9115 的 MapMainPass::RecordTransparentDepthLoadBarrier（另一模块）。
// =====================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorldWaylith.Rendering;

namespace RimLean
{
    [LeanModule("G9116", "世界深度屏障数组复用", 1, HostGen.V17)]
    public static class G9116
    {
        public static ModuleState State;
        private const int Slot = 873;
        // ★ RimLean 探针：Slot=manifest 行号 874（Entered 入口 / guard 不成立记 Fallback / Hit 生效 / Miss 未生效，catch 不计）。

        public const string ContractId = "G9116.WorldMainPass.RecordDepthLoadBarrier.array-reuse.v1";
        public const string ContractDescription =
            @"改什么：世界主通道记录深度加载屏障时，原体每次都新建一个单元素屏障数组再立刻交给管线屏障命令；数组元素内容完全由固定的访问掩码、布局常量与本次深度图像决定。本模块只把这一处新建数组换成每线程复用的一份同型缓冲，元素仍由原版指令逐字段整体覆写，屏障参数与调用次序一字不动（仅 macOS 渲染路径的原调用守卫内生效，其他平台原体本就不被调用）。
            ";

        private static Type mainPassType;
        private static MethodInfo targetMethod;
        private static MethodInfo callerMethod;
        private static MethodInfo slotOpenMethod;
        private static bool resolved;

        // 每线程复用槽：[ThreadStatic] 分线程、绝不跨线程共享；惰性创建，静态构造不读运行态。
        [ThreadStatic] private static object[] barrierSlots;

        private static long queries, hits, fallbacks, allocations, transpilerRewrites;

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
                // WorldMainPass 是 WorldRenderFeature 的 private 嵌套类型：只经外层公开类型反射取得，
                // 源码不点名任何 Brutal.Vulkan 类型（形参/元素类型只以字符串与反射核验，见文件头第 1 点）。
                mainPassType = typeof(WorldRenderFeature).GetNestedType("WorldMainPass",
                    BindingFlags.NonPublic | BindingFlags.Public);
                if (mainPassType != null)
                {
                    targetMethod = FindMethod(mainPassType, "RecordDepthLoadBarrier", 2);
                    callerMethod = FindMethod(mainPassType, "RecordCameras", 4);
                }
                slotOpenMethod = typeof(G9116).GetMethod("BarrierBuffer",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mainPassType = null;
                targetMethod = null;
                callerMethod = null;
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
            MethodInfo transpiler = typeof(G9116).GetMethod("TranspilerRecordDepthLoadBarrier",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (transpiler != null)
                harmony.Patch(targetMethod, transpiler: new HarmonyMethod(transpiler));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4)
                return "G9116要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9116仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (mainPassType == null)
                return "G9116嵌套类型 WorldRenderFeature+WorldMainPass 缺失";
            if (targetMethod == null)
                return "G9116目标 WorldMainPass::RecordDepthLoadBarrier(CommandBuffer,VkImage) 缺失";
            if (!targetMethod.IsStatic)
                return "G9116目标方法应为静态方法（静态性极性不符，实测为实例）";
            if (targetMethod.ReturnType != typeof(void))
                return "G9116目标方法应返回 void，实测为 " + targetMethod.ReturnType;

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2)
                return "G9116目标方法形参数=" + ps.Length + "，要求2（重载或签名已变）";
            string[] wantNames = new string[] { "cmd", "depthImage" };
            string[] wantTypes = new string[]
            {
                "Brutal.VulkanApi.CommandBuffer",
                "Brutal.VulkanApi.VkImage"
            };
            for (int i = 0; i < 2; i++)
            {
                if (ps[i].Name != wantNames[i])
                    return "G9116目标形参" + i + "名=" + ps[i].Name + "，期望 " + wantNames[i];
                Type pt = ps[i].ParameterType;
                string fn = pt == null ? "(null)" : pt.FullName;
                if (fn != wantTypes[i])
                    return "G9116目标形参" + i + "类型=" + fn + "，期望 " + wantTypes[i];
            }

            if (callerMethod == null)
                return "G9116调用方 WorldMainPass::RecordCameras 缺失（锚点宿主）";
            if (callerMethod.IsStatic)
                return "G9116调用方 RecordCameras 应为实例方法（静态性极性不符）";
            // 锚点核验（G9005 同款 TokenCount）：目标方法与调用方同属 RimWorld.dll，
            // MethodDef token 可直接比数值；跨程序集成员（Brutal）的 token 不在此法适用范围内。
            int anchorRefs = TokenCount(callerMethod, targetMethod.MetadataToken);
            if (anchorRefs != 1)
                return "G9116 RecordCameras 内 call RecordDepthLoadBarrier 锚点数=" + anchorRefs + "，要求 1（宿主 IL 已漂移）";

            int ilBytes = IlLength(targetMethod);
            if (ilBytes != 184)
                return "G9116目标方法体字节数=" + ilBytes + "，要求 ...（当前实测值，宿主 IL 已漂移）";

            // 消费点存在性：数组最终只被 VkDeviceExtensions::PipelineBarrier<T> 的 scoped span 同步消费
            // （成员查询实读签名含 scoped ReadOnlySpan<VkImageMemoryBarrier>）。类型经形参程序集反射取得，
            // 源码不点名 Brutal 类型；只查「泛型 PipelineBarrier 存在」，不钉历史重载计数。
            try
            {
                Type cmdType = ps[0].ParameterType;
                Type extType = cmdType == null ? null : cmdType.Assembly.GetType("Brutal.VulkanApi.VkDeviceExtensions");
                if (extType == null)
                    return "G9116消费点类型 Brutal.VulkanApi.VkDeviceExtensions 缺失";
                bool hasBarrier = false;
                MethodInfo[] extMethods = extType.GetMethods(BindingFlags.Public | BindingFlags.Static);
                for (int i = 0; i < extMethods.Length; i++)
                {
                    if (extMethods[i].Name == "PipelineBarrier" && extMethods[i].IsGenericMethodDefinition)
                    { hasBarrier = true; break; }
                }
                if (!hasBarrier)
                    return "G9116消费点 VkDeviceExtensions::PipelineBarrier<T> 缺失";
            }
            catch (Exception ex)
            {
                return "G9116消费点核验异常：" + ex.GetType().Name;
            }

            if (slotOpenMethod == null || !slotOpenMethod.IsStatic || !slotOpenMethod.IsGenericMethodDefinition)
                return "G9116 BarrierBuffer<T>(int,int) 未解析到或不是静态泛型定义（转译落点）";
            if (typeof(G9116).GetMethod("TranspilerRecordDepthLoadBarrier", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9116 Transpiler 方法签名异常";
            return null;
        }

        private static int IlLength(MethodBase host)
        {
            if (host == null) return -1;
            try
            {
                MethodBody body = host.GetMethodBody();
                if (body == null) return -1;
                byte[] il = body.GetILAsByteArray();
                return il == null ? -1 : il.Length;
            }
            catch (Exception) { return -1; }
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

        // 只把原体里那一处 newarr 换成复用槽调用；任一站点形态不符即整体放行（全有或全无）。
        // 先 IL.Copy 快照再改副本，未改写时失败返回快照原件、已改写时改交 IL.Copy(instructions) 未改副本，禁止就地改写入参列表（G9005 同款）。
        private static IEnumerable<CodeInstruction> TranspilerRecordDepthLoadBarrier(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = null;
            bool mutated = false;
            try
            {
                body = IL.Copy(instructions);
                if (State != null && State.Blocked) { fallbacks++; return body; }
                Resolve();
                if (slotOpenMethod == null) { fallbacks++; return body; }

                int sites = 0;
                int at = -1;
                Type elem = null;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Newarr) continue;
                    Type t = body[i].operand as Type;
                    if (t == null || !t.IsValueType) continue;   // 只认值类型数组（堆分配本体）
                    sites++;
                    at = i;
                    if (elem == null) elem = t;
                    else if (elem != t) { fallbacks++; return body; }
                }
                if (sites != 1 || elem == null || at < 0) { fallbacks++; return body; }
                if (!SiteIsReusable(body, at)) { fallbacks++; return body; }

                MethodInfo closed;
                try { closed = slotOpenMethod.MakeGenericMethod(elem); }
                catch (Exception) { fallbacks++; return body; }
                if (closed == null) { fallbacks++; return body; }

                CodeInstruction old = body[at];
                CodeInstruction idx = new CodeInstruction(OpCodes.Ldc_I4, 0);
                idx.labels = old.labels;
                idx.blocks = old.blocks;
                mutated = true;
                body[at] = idx;
                body.Insert(at + 1, new CodeInstruction(OpCodes.Call, closed));
                transpilerRewrites++;
                return body;
            }
            catch (Exception)
            {
                fallbacks++;
                if (!mutated && body != null) return body;
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions; }
            }
        }

        
        
        // 且消费点在两个指令内为 op_Implicit（数组转 ReadOnlySpan 后同步交给 PipelineBarrier）。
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

            int loads = 0;
            int loadAt = -1;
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
                MethodBase mb = body[i].operand as MethodBase;
                if (mb != null && mb.Name == "op_Implicit") return true;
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

        // 每线程复用缓冲：T 由原 newarr 的元素类型在打补丁期闭合，因而本模块不需要在源码里
        // 写出任何 Brutal.Vulkan 类型名。必须 public：改写后的 IL 会直接 call 本方法
        // （形态同 G9005 的 FastLineAt），private 会被其他类型的方法体直接调用时不可达。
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
                slots = new object[4];
                barrierSlots = slots;
            }
            else if (slot >= slots.Length)
            {
                object[] grown = new object[slot + 4];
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

        public static void Clear()
        {
            queries = hits = fallbacks = allocations = transpilerRewrites = 0;
            barrierSlots = null; // [ThreadStatic] 仅清当前线程槽位，其余线程惰性重建
        }

        public static string Report()
        {
            return "G9116 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " allocations=" + allocations + " transpiler-rewrites=" + transpilerRewrites;
        }
    }
}
