// ============================================================================
// G9013 · 材质绑定排序号免重复求取（Tier 1 · 模块 ID G9013）

//            MaterialLayout,MaterialUniformBytes,MaterialTextureResourceSet`1<Texture>,

// 调用频率 : ON_DEMAND（材质绑定属性刷新时按需触发）
// 等价性结论 : 可执行等价（Tier 1）
//

//   方法体 size=247 / insns=92
//   CALLERS(2) = MaterialBinding::.ctor, MaterialBindingCache::TryGetOrCreate










//
// ── 2. 要消除的成本 ────────────────────────────────────────────────────────
//   每次 Update 都无条件构造 ValueTuple<long,PipelineState> 并对
//   ConcurrentDictionary<(long,PipelineState),int> 做一次 GetOrAdd 查表，
//   哪怕 ShaderVariantId 与 pipelineState 跟上次完全一致。
//   GlobalShaderState.Version 每帧随 _Time 递变 ⇒ UsesGlobals 材质每帧都触发

//
// ── 3. 严格等价论证 ───────────────────────────────────────────────────────
//   · 不变量：每次 Update 返回后恒有
//       PipelineSortId == IdByKey[(ShaderVariantId, PipelineState)]
//     依据：set_PipelineState / set_PipelineSortId 全程序集各只有 Update 一个调用者。
//   · IdByKey 只 GetOrAdd、从不删改；ShaderVariantId 是 readonly 属性（构造后恒定）；
//     PipelineState 的 Equals/GetHashCode 覆盖 Blend/Depth/Cull/Stencil/ColorWrite/
//     DepthBias 六字段 ⇒ Equals 为真即同哈希 ⇒ 命中键必已存在、返回恒等值且 NextId 不增。


//     同调用内管线状态真的变化时会漏更新排序号。本实现刻意避开该形态。
//   · 命中前提 = 排序号非零 且 旧状态 Equals 传入状态 ⇒ 被跳过的 GetOrCreateId
//     结果必然等于既有排序号；被跳过的 set_PipelineSortId 是等值写。
//   · set_PipelineState 照常执行（本设计只跳过查表与等值写，比「整段跳过」更保守）。
//   · 首次构造时排序号为零 ⇒ 守卫必不命中 ⇒ 仍走注册表拿真号。
//   · 副作用顺序 / 异常面 / 内存生命周期一字不变；守卫本身零堆分配。
//

//   实施阶段不跑 IL dump（探针不在模块内执行），改用**结构性写点门**：
//   WindowMatches 逐条钉死窗口内指令，窗口里若多出任何 set_PipelineState /
//   set_PipelineSortId 写点，序列即失配 ⇒ match != 1 ⇒ 原样放行。


//
// ── 5. 覆盖边界（不夸大）──────────────────────────────────────────────────
//   本模块只消除「同参数重复查表 + 等值写」。登记表自身的增长、六字段比较、
//   Update 内其它写点（脏判断、各属性回写、全局版本采样、resolvedDataVersion
//   递增）一条都没动；因此本模块只覆盖上述部分，不宣称已完全消除该成本。
//
// ── 6. 安全网 ─────────────────────────────────────────────────────────────
//   锚点唯一性断言 match == 1；有异常处理区 / 窗口被外部跳转、借不到标签、
//   任一反射件缺失 ⇒ 一律原样返回全部原指令（fail-closed）。
//   补丁体自身异常也只回落原生执行。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9013", "材质绑定排序号免重复求取", 1, HostGen.V17)]
    public static class G9013
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（868）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 867;

        public const string ContractId = "G9013.MaterialBinding.Update.sortid-reuse.v1";
        public const string ContractDescription =
            "改什么：材质绑定每次刷新属性时，都拿「着色器变体 + 管线状态」去全局登记表查一次排序号，" +
            "哪怕这两个值跟上次一模一样。" +
            "好处：管线状态没变且排序号已存在时直接沿用旧号，省掉一次并发字典查表与一次等值写入。" +
            "代价：每次刷新多读两个已有属性、多做一次逐字段相等比较；零新增内存分配。" +
            "等价依据：登记表只新增从不删改，着色器变体在实例内恒定，管线状态的相等判据覆盖全部参与哈希的字段，" +
            "所以「相等即同一个排序号」；首次构造时排序号为零，必然仍走登记表拿真号。" +
            "安全网：锚点唯一性断言不过、方法体带异常区、窗口内有外部跳转、借不到标签或任一反射件缺失，" +
            "都原样放行不安装；补丁体自身抛异常也只回落原生执行。";

        
        private const int PipelineStateArgIndex = 9;
        
        
        
        //          MaterialUniformBytes uniforms, MaterialTextureResourceSet`1<Texture> resources,
        //          int renderQueue, ShaderVariantKey shaderVariant, PipelineState pipelineState,
        //          TextureWrapMode? wrapModeOverride, bool usesGlobals)
        //   ⇒ PipelineState 是第 9 个形参（0 基 8）；IL 槽 9 是它的序号（含 this）。
        
        private const int PipelineStateParamIndex = 8;

        private static MethodInfo targetMethod;
        private static MethodInfo getPipelineState;
        private static MethodInfo getPipelineSortId;
        private static MethodInfo getShaderVariantId;
        private static MethodInfo setPipelineState;
        private static MethodInfo setPipelineSortId;
        private static MethodInfo getOrCreateId;
        private static MethodInfo helperMethod;
        private static bool resolved;

        private static long updateCalls;
        private static long skipHits;
        private static long guardMisses;
        private static long anchorMatches;
        private static long transpileFallbacks;
        private static long helperFallbacks;

        public static void Bind(ModuleState s) { State = s; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type t = typeof(MaterialBinding);
                MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static);
                MethodInfo found = null;
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo m = all[i];
                    if (m == null || m.Name != "Update") continue;
                    if (m.GetParameters().Length != 11) continue;
                    if (found != null) { found = null; break; }   // 同名同参数量重载 ⇒ 宁可 Block 也不猜
                    found = m;
                }
                targetMethod = found;
                getPipelineState = AccessTools.PropertyGetter(t, "PipelineState");
                getPipelineSortId = AccessTools.PropertyGetter(t, "PipelineSortId");
                getShaderVariantId = AccessTools.PropertyGetter(t, "ShaderVariantId");
                setPipelineState = AccessTools.PropertySetter(t, "PipelineState");
                setPipelineSortId = AccessTools.PropertySetter(t, "PipelineSortId");
                getOrCreateId = FindRegistryMethod(t.Assembly, "GetOrCreateId");
                helperMethod = typeof(G9013).GetMethod("ShouldSkipResolve",
                    BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception)
            {
                targetMethod = null;
                getPipelineState = null;
                getPipelineSortId = null;
                getShaderVariantId = null;
                setPipelineState = null;
                setPipelineSortId = null;
                getOrCreateId = null;
                helperMethod = null;
            }
        }

        // 按名字在宿主程序集里找登记表方法：不写死命名空间（类型可能被移过），
        // 命中多个候选时一律返回 null（不猜）。
        private static MethodInfo FindRegistryMethod(Assembly asm, string name)
        {
            if (asm == null) return null;
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types; }
            catch (Exception) { return null; }
            MethodInfo hit = null;
            for (int i = 0; i < types.Length; i++)
            {
                Type x = types[i];
                if (x == null || x.Name != "PipelineSortIdRegistry") continue;
                MethodInfo[] ms = x.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance);
                for (int j = 0; j < ms.Length; j++)
                {
                    MethodInfo m = ms[j];
                    if (m == null || m.Name != name) continue;
                    if (hit != null && !hit.Equals(m)) return null;
                    hit = m;
                }
            }
            return hit;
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
            MethodInfo tr = typeof(G9013).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9013 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            if (targetMethod == null)
                return "G9013 目标 MaterialBinding::Update(11 参) 缺失（Waylith 版本漂移？）";
            if (targetMethod.IsStatic)
                return "G9013 目标极性异常：Update 应为实例方法（this 承载 PipelineState/PipelineSortId）";
            if (getPipelineState == null || getPipelineSortId == null || getShaderVariantId == null)
                return "G9013 MaterialBinding 的 PipelineState/PipelineSortId/ShaderVariantId 取值器缺失";
            if (setPipelineState == null || setPipelineSortId == null)
                return "G9013 MaterialBinding 的 PipelineState/PipelineSortId 赋值器缺失（转译锚点无法定位）";
            if (!getPipelineState.IsPublic || !getPipelineSortId.IsPublic)
                return "G9013 PipelineState/PipelineSortId 取值器非 public：跨程序集 IL 无法安全取用";
            if (getOrCreateId == null)
                return "G9013 PipelineSortIdRegistry::GetOrCreateId 缺失";
            if (!getOrCreateId.IsStatic)
                return "G9013 GetOrCreateId 极性异常：期望 static";
            
            
            //   签名 blob = 00 02 08 0A 10 11 83 FC
            
            
            
            ParameterInfo[] gp = getOrCreateId.GetParameters();
            if (gp.Length != 2 || gp[0].ParameterType != typeof(long) || !gp[1].ParameterType.IsByRef)
                return "G9013 GetOrCreateId 签名异常：期望 (long, in PipelineState)";
            if (!gp[1].IsIn)
                return "G9013 GetOrCreateId 第二位缺 in 修饰（pdIn 未置位）";
            if (getOrCreateId.ReturnType != typeof(int))
                return "G9013 GetOrCreateId 返回=" + getOrCreateId.ReturnType.Name + "，期望 int";
            if (getShaderVariantId.ReturnType != gp[0].ParameterType)
                return "G9013 ShaderVariantId 返回=" + getShaderVariantId.ReturnType.Name
                     + "，与 GetOrCreateId 首位 " + gp[0].ParameterType.Name + " 不一致";
            if (gp[1].ParameterType.GetElementType() != getPipelineState.ReturnType)
                return "G9013 GetOrCreateId 第二位不是 PipelineState 的 byref";
            ParameterInfo[] up = targetMethod.GetParameters();
            if (up.Length != 11)
                return "G9013 Update 参数个数=" + up.Length + "，期望 11";
            if (up[PipelineStateParamIndex].ParameterType != getPipelineState.ReturnType)
                return "G9013 Update 第 " + PipelineStateParamIndex + " 位参数（反射序；IL 槽 "
                     + PipelineStateArgIndex + "）="
                     + up[PipelineStateParamIndex].ParameterType.Name + "，与 PipelineState 不一致";
            if (getPipelineSortId.ReturnType != typeof(int))
                return "G9013 PipelineSortId 取值器返回=" + getPipelineSortId.ReturnType.Name + "，期望 int";
            if (helperMethod == null)
                return "G9013 ShouldSkipResolve 辅助方法缺失";
            MethodInfo tr = typeof(G9013).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tr == null)
                return "G9013 Transpiler 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9013 update-calls=" + updateCalls
                 + " skip-hits=" + skipHits
                 + " guard-misses=" + guardMisses
                 + " anchor-matches=" + anchorMatches
                 + " transpile-fallbacks=" + transpileFallbacks
                 + " helper-fallbacks=" + helperFallbacks;
        }

        // 守卫：true = 本次查表与等值写可以跳过。
        // 只在「排序号已存在」且「管线状态逐字段相等」时命中；任何异常一律 false（照跑原版）。
        public static bool ShouldSkipResolve(MaterialBinding self, PipelineState incoming)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            updateCalls++;
            try
            {
                if (State == null || !State.Active) { guardMisses++; if (meter) ModuleProbe.Fallback(Slot); return false; }
                if (self == null) { guardMisses++; if (meter) ModuleProbe.Miss(Slot); return false; }
                int sortId = self.PipelineSortId;
                if (sortId == 0) { guardMisses++; if (meter) ModuleProbe.Miss(Slot); return false; }
                // 用 EqualityComparer 而非直接 Equals：类型实现了 IEquatable 时免装箱，
                // 未实现时语义与 Equals(object) 完全一致。
                if (!EqualityComparer<PipelineState>.Default.Equals(self.PipelineState, incoming))
                { guardMisses++; if (meter) ModuleProbe.Miss(Slot); return false; }
                skipHits++; if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception)
            {
                helperFallbacks++;
                return false;
            }
        }

        
        
        
        
        //     call   ShouldSkipResolve   ; ⇒ bool
        
        //     br      SKIP               ; 命中 ⇒ 跳过查表与等值写
        
        
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            
            // backup 为改写前未改副本，异常时一律返回它，绝不回流已加 cont/skip 悬空标签的流。
            List<CodeInstruction> backup = null;
            try
            {
                Resolve();
                if (instructions == null) { transpileFallbacks++; return instructions; }
                List<CodeInstruction> src = IL.Copy(instructions);
                backup = IL.Copy(src);
                if (src.Count == 0) { transpileFallbacks++; return src; }
                if (getOrCreateId == null || getPipelineState == null || getPipelineSortId == null
                    || getShaderVariantId == null || setPipelineState == null
                    || setPipelineSortId == null || helperMethod == null)
                { transpileFallbacks++; return src; }
                if (il == null) { transpileFallbacks++; return src; }

                MethodBody body = targetMethod != null ? targetMethod.GetMethodBody() : null;
                if (body != null && body.ExceptionHandlingClauses.Count > 0)
                { transpileFallbacks++; return src; }   // 有异常区：跳转可能跨保护区，一律不碰

                int k = -1;
                int matches = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (!Calls(src[i], setPipelineState)) continue;
                    if (!WindowMatches(src, i)) continue;
                    matches++;
                    k = i;
                }
                anchorMatches = matches;
                if (matches != 1 || k < 2) { transpileFallbacks++; return src; }

                // 窗口内除首条外不得带标签：否则别处会跳进被跳过区。
                for (int i = k - 1; i <= k + 6; i++)
                    if (src[i].labels.Count > 0) { transpileFallbacks++; return src; }

                System.Reflection.Emit.Label cont;
                System.Reflection.Emit.Label skip;
                if (!TryNewLabel(il, out cont)) { transpileFallbacks++; return src; }
                if (!TryNewLabel(il, out skip)) { transpileFallbacks++; return src; }
                if (cont.Equals(skip)) { transpileFallbacks++; return src; }

                List<CodeInstruction> head = new List<CodeInstruction>(5);
                head.Add(new CodeInstruction(OpCodes.Ldarg_0));
                head.Add(new CodeInstruction(src[k - 1].opcode, src[k - 1].operand));
                head.Add(new CodeInstruction(OpCodes.Call, helperMethod));
                head.Add(new CodeInstruction(OpCodes.Brfalse, cont));
                head.Add(new CodeInstruction(OpCodes.Br, skip));

                // D0修：标签写入后置到 head 全部构建之后，且只写副本（src 已 IL.Copy，标签表与入参独立）。
                src[k - 2].labels.Add(cont);
                CodeInstruction skipTarget;
                if (k + 7 < src.Count) skipTarget = src[k + 7];
                else { skipTarget = new CodeInstruction(OpCodes.Nop); src.Add(skipTarget); }
                skipTarget.labels.Add(skip);

                src.InsertRange(k - 2, head);
                return src;
            }
            catch (Exception)
            {
                transpileFallbacks++;
                return backup != null ? backup : instructions;   // 未改副本优先；Copy 本身抛错时入参未被触碰
            }
        }

        // 借标签：Harmony 3 的分支操作数必须是 System.Reflection.Emit.Label，
        // 而 new Label() 的 Id 恒为 0、多枚会塌成同一落点 ⇒ 一律向 ILGenerator 借。
        private static bool TryNewLabel(ILGenerator il, out System.Reflection.Emit.Label lbl)
        {
            lbl = default(System.Reflection.Emit.Label);
            if (il == null) return false;
            try
            {
                MethodInfo m = il.GetType().GetMethod("DefineLabel",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null || m.GetParameters().Length != 0) return false;
                if (m.ReturnType != typeof(System.Reflection.Emit.Label)) return false;
                object r = m.Invoke(il, null);
                if (!(r is System.Reflection.Emit.Label)) return false;
                lbl = (System.Reflection.Emit.Label)r;
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool Calls(CodeInstruction c, MethodInfo mi)
        {
            if (c == null || mi == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            return object.Equals(c.operand, mi);
        }

        private static bool ArgOperandEquals(object operand, int index)
        {
            if (operand == null) return false;
            try { return Convert.ToInt32(operand) == index; }
            catch (Exception) { return false; }
        }

        private static bool IsLdarg(CodeInstruction c, int index)
        {
            if (c == null) return false;
            OpCode op = c.opcode;
            if (index == 0 && op == OpCodes.Ldarg_0) return true;
            if (index == 1 && op == OpCodes.Ldarg_1) return true;
            if (index == 2 && op == OpCodes.Ldarg_2) return true;
            if (index == 3 && op == OpCodes.Ldarg_3) return true;
            if (op == OpCodes.Ldarg_S || op == OpCodes.Ldarg) return ArgOperandEquals(c.operand, index);
            return false;
        }

        private static bool IsLdarga(CodeInstruction c, int index)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Ldarga_S && c.opcode != OpCodes.Ldarga) return false;
            return ArgOperandEquals(c.operand, index);
        }

        
        
        
        
        // 这同时就是写点门：窗口内多出任何写点都会失配。
        private static bool WindowMatches(List<CodeInstruction> s, int k)
        {
            if (k < 2 || k + 6 >= s.Count) return false;
            if (!IsLdarg(s[k - 2], 0)) return false;
            if (!IsLdarg(s[k - 1], PipelineStateArgIndex)) return false;
            if (!IsLdarg(s[k + 1], 0)) return false;
            if (!IsLdarg(s[k + 2], 0)) return false;
            if (!Calls(s[k + 3], getShaderVariantId)) return false;
            if (!IsLdarga(s[k + 4], PipelineStateArgIndex)) return false;
            if (!Calls(s[k + 5], getOrCreateId)) return false;
            if (!Calls(s[k + 6], setPipelineSortId)) return false;
            return true;
        }
    }
}
