using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace RimLean
{
    // R13：相邻不透明绘制批量提交（A2，Tier=2 默认关）。
    //
    // 原版 DrawBatch.Flush 对同一 BatchKey 的每一个实例做一次
    // Graphics.DrawMesh；同一循环里 key.renderInstanced 为真时则改为一次
    // Graphics.DrawMeshInstanced。两条路在 submesh、MPB、ShadowCastingMode、
    // receiveShadows、layer、camera、LightProbeUsage 上逐个一致 —— 这是原版自己对两条路
    // 的等价声明，本模块只借用这条已存在的等价关系。
    //
    // 本模块拦截 Flush 内那一次 Graphics.DrawMesh 调用，改指向 R13.Emit：
    //   · 合格（相邻同态 + 已开实例化 + 不透明档 + 单 submesh + 空 MPB + 数量达标）→ 收集
    //   · 任一条件不成立 → 先冲刷已收集的一批，再按原路逐次提交
    // Flush 用 prefix 开作用域、finalizer 关作用域并冲刷，保证批不跨帧、不跨作用域。
    // 终结器为 Exception FlushFinalizer(Exception __exception) 并回传该异常——
    // 原 void 终结器会吞掉原版 Flush 抛出的异常且无任何留痕出口。
    //
    
    // 原版 Flush 的逐实例提交绑定的是 **七参** DrawMesh 重载（
    // DrawMesh(Mesh, Matrix4x4, Material, int, Camera, int, MaterialPropertyBlock)），
    // 不是十参重载。旧版 Emit 按十参写 → 逐参守卫（参数数 7≠10）挂载期抛异常 → 启用即
    // Block「挂载失败」。本版 Emit 改为七参签名（与被调重载逐参一致）；阴影/探针取该
    // 七参重载的真实转发常量（ShadowCastingMode.On、receiveShadows:
    // true、probeAnchor null、LightProbeUsage.BlendProbes）——所有被合批的调用共享同一组
    // 转发常量，合批语义不因省略三参而失真；不合格与单发回退路调用同一个七参重载，
    // 与原版逐次提交路径完全相同。
    //
    // 补丁登记（宿主 Assembly-CSharp.dll SHA256 = 5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a）：
    // Verse.DrawBatch｜Flush｜R13.Transpiler / R13.FlushPrefix / R13.FlushFinalizer
    [LeanModule("R13", "相邻不透明绘制批量提交", 2, HostGen.V17), HarmonyPatch]
    public static class R13
    {
        public static ModuleState State;
        public const string ContractId = "R13.A2.adjacent-opaque-batch.v1";
        public const string ContractDescription = "改什么：地图上同类小图形（特效、覆盖图标）原本逐个向显卡提交一次；本模块把紧挨在一起、网格与材质与图层与材质参数完全一致、材质自身已开启实例化、着色器队列号低于 2500 的不透明档、且该网格只有一个子网格、没有设置任何材质参数的提交，合成一次批量提交。\n好处：理论上减少这一段的提交次数；收益在本机尚未实测。\n代价：不合格的提交全部走原路，一次都不合批也不影响画面；批量提交之后，显卡侧逐实例光照采样与阴影批次是否与原路逐次提交完全等价，无法从游戏托管源码证明；第三方着色器的实例化分支与逐次提交分支的差异同样无法从托管侧排除，因此存在画面差异风险；本模块默认关闭。\n安全网：每次提交前逐条核对合格条件，任一不满足就立刻冲刷已收集的一批并按原路提交；模块关闭、发生异常、游戏二进制或依赖变化时全部恢复原提交路径，不改动任何材质的实例化开关。";

        // 不透明档上界：着色器 renderQueue 小于此值才进入合格域。
        public const int OpaqueRenderQueueLimit = 2500;
        // 单批实例上限（与原版 BatchData 容量对齐，并被 Unity 自身的上限再夹一次）。
        public const int MaxInstances = 1023;

        private static MethodInfo flush, emit;
        private static bool resolved;
        private static int instanceLimit = MaxInstances;
        private static Matrix4x4[] matrices;

        [ThreadStatic] private static int depth;
        [ThreadStatic] private static bool instancingSupported;

        private static Mesh pendingMesh;
        private static Material pendingMaterial;
        private static MaterialPropertyBlock pendingProperties;
        private static Camera pendingCamera;
        private static int pendingLayer, pendingSubmesh, pendingCount;

        private static long calls, merged, batches, singles, passthrough;
        private static long rejectUnsupported, rejectMaterial, rejectTransparent, rejectSubmesh, rejectColored;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            flush = AccessTools.Method(typeof(DrawBatch), "Flush");
            emit = AccessTools.Method(typeof(R13), nameof(Emit));
            if (flush == null) throw new MissingMethodException("R13 DrawBatch.Flush 缺失");
            ParameterInfo[] ps = flush.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(bool)) throw new MissingMethodException("R13 DrawBatch.Flush 签名不符");
            if (emit == null) throw new MissingMethodException("R13 自有提交入口缺失");
            int limit = MaxInstances;
            try
            {
                FieldInfo field = typeof(Graphics).GetField("kMaxDrawMeshInstanceCount",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null && field.FieldType == typeof(int))
                {
                    object value = field.GetValue(null);
                    if (value is int)
                    {
                        int max = (int)value;
                        if (max > 0) limit = Math.Min(MaxInstances, max);
                    }
                }
            }
            catch (Exception e) { Gate.Block(State, "R13实例上限读取/" + Gate.Desc(e)); }
            instanceLimit = limit;
            matrices = new Matrix4x4[limit];
            resolved = true;
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { flush };
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Watches()
        {
            Resolve();
            return Gate.Methods(typeof(DrawBatch));
        }

        public static string Validate()
        {
            return "R13安全停用：宿主Flush恒传非空材质参数块，实机8.9万次调用0合并100%拒绝空转，停用不挂载";
#pragma warning disable CS0162
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "R13要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R13宿主二进制版本未认证";
            if (typeof(Graphics).GetMethod("DrawMesh", new[] { typeof(Mesh), typeof(Matrix4x4), typeof(Material), typeof(int), typeof(Camera), typeof(int), typeof(MaterialPropertyBlock) }) == null ||
                !Array.Exists(typeof(Graphics).GetMethods(BindingFlags.Public | BindingFlags.Static), m => m.Name == "DrawMeshInstanced"))
                return "R13渲染实例化API签名缺失";
            if (flush == null || flush.DeclaringType != typeof(DrawBatch)) return "R13原冲刷入口缺失";
            if (emit == null || emit.ReturnType != typeof(void)) return "R13自有提交入口缺失";
            // 硬断言：终结器必须以 __exception 形参承接并以 Exception 返回，void 即吞异常假绿
            MethodInfo fin = typeof(R13).GetMethod("FlushFinalizer", BindingFlags.Static | BindingFlags.NonPublic);
            if (fin == null || fin.ReturnType != typeof(Exception) || fin.GetParameters().Length != 1 ||
                fin.GetParameters()[0].ParameterType != typeof(Exception) || fin.GetParameters()[0].Name != "__exception")
                return "R13冲刷终结器签名缺失（原异常回传断言）";
            if (matrices == null || matrices.Length < 2) return "R13批缓冲未建立";
            return null;
#pragma warning restore CS0162
        }

        // 计量槽位：Slot = Manifest 行号 40（R13），由 ModuleProbe.Manifest[] 的顺序实数得出。
        private const int Slot = 39;

        // 合格判定：相邻同态 + 已开实例化 + 不透明档 + 单 submesh + 空 MPB。
        // 阴影/探针不再作为参数——被拦截的七参调用在原版语义下恒等于
        // 「On / receiveShadows=true / BlendProbes / probeAnchor=null」（七参重载的转发常量）。
        // 返回真表示本次提交可以加入（或开启）当前批；返回假必须走原路。
        private static bool TryQualify(Mesh mesh, Material material, int layer, MaterialPropertyBlock properties,
            int submeshIndex, Camera camera)
        {
            if (!instancingSupported) { rejectUnsupported++; return false; }
            if (mesh == null || material == null) { rejectMaterial++; return false; }
            if (!material.enableInstancing) { rejectMaterial++; return false; }
            Shader shader = material.shader;
            if (shader == null || shader.renderQueue >= OpaqueRenderQueueLimit) { rejectTransparent++; return false; }
            bool same = pendingCount > 0 && ReferenceEquals(pendingMesh, mesh) &&
                ReferenceEquals(pendingMaterial, material) && pendingLayer == layer &&
                ReferenceEquals(pendingProperties, properties);
            if (!same) FlushPending(true);
            if (pendingCount == 0)
            {
                if (mesh.subMeshCount != 1) { rejectSubmesh++; return false; }
                // ★ 1.7 适配：Unity 的 MaterialPropertyBlock.isEmpty 在 1.7 已移除
                //   （实测：UnityEngine.MaterialPropertyBlock 只剩
                //   SetFloat/SetInt/GetFloat/GetInt/Clear，无 isEmpty）。
                //   判据改为「只要带了 MPB 就不进批」——严格更保守：
                //   只可能在「本来能批」时选择不批，绝不会把带属性的批次错误合并。
                if (properties != null) { rejectColored++; return false; }
                pendingMesh = mesh; pendingMaterial = material; pendingLayer = layer;
                pendingProperties = properties; pendingCamera = camera; pendingSubmesh = submeshIndex;
            }
            return true;
        }

        // 原七参 Graphics.DrawMesh 重载的等价替换点。签名与被调重载逐参数一致；
        // 未命中合格域时按同样的七个实参调用同一个原重载（与原版路径完全相同）。
        public static void Emit(Mesh mesh, Matrix4x4 matrix, Material material, int layer, Camera camera,
            int submeshIndex, MaterialPropertyBlock properties)
        {
            calls++;
            bool qualified = false;
            if (depth > 0 && Gate.CanUse(State))
            {
                try
                {
                    qualified = TryQualify(mesh, material, layer, properties, submeshIndex, camera);
                }
                catch (Exception e)
                {
                    Gate.Block(State, "R13合格判定/" + Gate.Desc(e));
                    FlushPending(false);
                }
            }
            if (!qualified)
            {
                passthrough++;
                Graphics.DrawMesh(mesh, matrix, material, layer, camera, submeshIndex, properties);
                return;
            }
            matrices[pendingCount] = matrix;
            pendingCount++;
            if (pendingCount >= instanceLimit) FlushPending(true);
        }

        private static void FlushPending(bool allowInstanced)
        {
            int n = pendingCount;
            if (n <= 0) { Reset(); return; }
            Mesh mesh = pendingMesh;
            Material material = pendingMaterial;
            MaterialPropertyBlock properties = pendingProperties;
            Camera camera = pendingCamera;
            int layer = pendingLayer, submesh = pendingSubmesh;
            pendingCount = 0;
            try
            {
                if (!allowInstanced || n < 2)
                {
                    // 单发回退路：与原版逐实例提交调用同一个七参重载。
                    for (int i = 0; i < n; i++)
                        Graphics.DrawMesh(mesh, matrices[i], material, layer, camera, submesh, properties);
                    singles += n;
                }
                else
                {
                    // 批量路：阴影/探参用七参重载的转发常量（On / true / BlendProbes / null）。
                    Graphics.DrawMeshInstanced(mesh, submesh, material, matrices, n, properties,
                        ShadowCastingMode.On, true, layer, camera,
                        LightProbeUsage.BlendProbes, null);
                    merged += n;
                    batches++;
                }
            }
            catch (Exception e) { Gate.Block(State, "R13批提交/" + Gate.Desc(e)); }
            Reset();
        }

        private static void Reset()
        {
            pendingCount = 0;
            pendingMesh = null; pendingMaterial = null; pendingProperties = null; pendingCamera = null;
        }

        [HarmonyPrefix]
        private static void FlushPrefix()
        {
            // 计量槽位：Slot = Manifest 行号 40（R13），由 ModuleProbe.Manifest[] 的顺序实数得出。
            //   执行路径 = FlushPrefix / FlushFinalizer 这一对（批提交作用域的进与出）。
            //   ⚠ Transpiler 只做挂载期的 IL 改写，运行期不执行 ⇒ **不单独计量**。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            depth++;
            if (depth != 1) { if (meter) ModuleProbe.Fallback(Slot); return; }   // 嵌套进入 ⇒ 本层不重开作用域
            if (meter) ModuleProbe.Hit(Slot);
            Reset();
            try { instancingSupported = SystemInfo.supportsInstancing; }
            catch (Exception e)
            {
                instancingSupported = false;
                Gate.Block(State, "R13实例化能力查询/" + Gate.Desc(e));
            }
        }

        [HarmonyFinalizer]
        // 回传 __exception：void 终结器无返回即吞原异常、原版 Flush 抛错无留痕。
        private static Exception FlushFinalizer(Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (depth > 0) depth--;
            if (depth != 0) { if (meter) ModuleProbe.Fallback(Slot); return __exception; }   // 还有外层未退 ⇒ 本层不收尾
            if (meter) ModuleProbe.Hit(Slot);
            try { FlushPending(true); }
            catch (Exception e) { if (meter) ModuleProbe.Fallback(Slot); Gate.Block(State, "R13作用域收尾/" + Gate.Desc(e)); }
            return __exception;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照 pristine（逐指令拷贝，未改副本），只在 body 副本上改写；
            // 任何异常都返回 pristine 并 Block 留痕，绝不就地改写入参、绝不返回半改写流或 null。
            List<CodeInstruction> body = IL.Copy(instructions);
            List<CodeInstruction> pristine = IL.Copy(body);
            try
            {
                Resolve();
                List<CodeInstruction> found = new List<CodeInstruction>();
                foreach (CodeInstruction c in body)
                {
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo m = c.operand as MethodInfo;
                    if (m != null && m.Name == "DrawMesh" && m.DeclaringType == typeof(Graphics)) found.Add(c);
                }
                if (!IL.One(State, found.Count)) return body;
                MethodInfo target = (MethodInfo)found[0].operand;
                ParameterInfo[] theirs = target.GetParameters();
                ParameterInfo[] mine = emit.GetParameters();
                if (target.ReturnType != typeof(void)) throw new InvalidOperationException("R13原逐实例提交返回类型不符");
                if (theirs.Length != mine.Length) throw new InvalidOperationException("R13原逐实例提交参数数=" + theirs.Length + "，要求" + mine.Length);
                for (int i = 0; i < mine.Length; i++)
                    if (theirs[i].ParameterType != mine[i].ParameterType)
                        throw new InvalidOperationException("R13原逐实例提交第" + i + "参数类型不符");
                IL.Redirect(found[0], emit);
                return body;
            }
            catch (Exception e)
            {
                try { Gate.Block(State, "R13.Transpiler/" + Gate.Desc(e)); } catch { }
                return pristine;
            }
        }

        public static void Clear()
        {
            try { FlushPending(false); }
            catch (Exception e) { Gate.Block(State, "R13清理/" + Gate.Desc(e)); }
            depth = 0;
            Reset();
        }

        public static string Diagnostics()
        {
            return "R13 calls=" + calls + "｜merged=" + merged + "｜batches=" + batches + "｜singles=" + singles +
                "｜passthrough=" + passthrough + "｜rej-unsupported=" + rejectUnsupported +
                "｜rej-material=" + rejectMaterial + "｜rej-transparent=" + rejectTransparent +
                "｜rej-submesh=" + rejectSubmesh + "｜rej-colored=" + rejectColored + "｜limit=" + instanceLimit;
        }

        public static string Report()
        {
            return "R13 calls=" + calls + "｜merged=" + merged + "｜batches=" + batches + "｜singles=" + singles + "｜passthrough=" + passthrough + "｜rej-unsupported=" + rejectUnsupported + "｜rej-material=" + rejectMaterial + "｜rej-transparent=" + rejectTransparent + "｜rej-submesh=" + rejectSubmesh + "｜rej-colored=" + rejectColored + "｜limit=" + instanceLimit + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
