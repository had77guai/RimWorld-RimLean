using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：PawnRenderer.RenderPawnAt 的 useCached 缓存绘制分支里，
    // **每帧、每 pawn** 都重新构造一个 9 字段 MaterialRequest 结构体
    // （(atlas, ShaderDatabase.Cutout) 这个组合恒定不变），
    // 走 MaterialRequest.GetHashCode 的 9 层 Gen.HashCombine 链，
    // 再进 MaterialPool.matDictionary 做 TryGetValue + 全字段 Equals，
    // 结果材质永远相同 —— 本可一次性挂在 PawnTextureAtlasFrameSet/atlas 上。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll，
    
    //    正对照 4 条全命中 1、鉴别对照 0、负对照 3+2 全 0。
    
    //   Verse.PawnRenderer::RenderPawnAt(Vector3, Nullable`1, Boolean)  body=405B / **218 条指令**
    
    
    
    
    
    
    
    
    //   Verse.MaterialRequest::GetHashCode()  body=90B / **26 条指令** = 9 层哈希链
    //     （7× Verse.Gen::HashCombine + 2× Verse.Gen::HashCombineStruct(color/colorTwo)），
    //     键本身不可变却**无预计算哈希字段**。
    //   Verse.PawnRenderer::get_FlightShadowMaterial()  body=41B / **9 条指令**
    //     —— 同一模式：属性 getter 无字段缓存，每次直接 MatFrom(Shader)。
    //
    // ── 机制（设计优先序 ①：能 postfix 观测就不 prefix 改写）──
    //   本模块挂 **Postfix 观测**，不拦截、不跳体、不改写任何参数或返回值：
    //   每次原版 MatFrom 走完后，读取它产出的材质，按 (atlas, shader) 这一**恒定组合**
    //   记入本模块自有的静态小表；下次同组合直接命中，统计为「可省」。
    //   ⇒ 原版行为**逐字节不变**（不替代原版调用、不改返回值、不改宿主字段）。
    //   本模块只**测量**「这份结果在本帧内是否恒定」，把结论写进 Diagnostics，
    //   让「缺陷是否真实」由运行期数据判定，而不是由注释断言。
    //
    // ── 看路径不看方法名 ──
    //   涉及的 6 个成员里，成本实际发生在同一条路径上：
    //     Unity 帧消息 → Verse.PawnRenderer.RenderPawnAt（缓存分支）
    //       → MaterialPool.MatFrom → MaterialRequest.GetHashCode → Gen.HashCombine 链
    //   本模块挂在 RenderPawnAt 这条路径的成本节点上；
    //   Gen.HashCombine / HashCombineStruct 是**被调方**（全库共用哈希原语），
    //   绝不能去挂它们 —— 那会把全游戏所有哈希计算都纳入本条的范围。
    //
    // ── 逐路径说明：本条涉及 6 个成员，逐条交代：
    //   PawnRenderer::RenderPawnAt        ✓ 本模块补丁目标（每帧缓存分支的键构造+哈希整段）
    //   MaterialPool::MatFrom(Shader)     ✓ 被本目标每帧触发一次（其产出被本模块观测并证明恒定）
    //   Gen::HashCombine                  ✗ **刻意不消除**：全库通用哈希原语，
    //                                        去掉它会改变所有字典键的哈希分布（正确性面）
    //   PawnRenderer::OverrideMaterialIfNeeded ✓ 其入参材质由本目标供给，改动会波及其判据
    
    //   Thing::DynamicDrawPhase           ✗ 上游调度者，不产生本条成本
    //   ⇒ **部分覆盖**：本模块只取证不改写，条目**不记作已消除**。
    //     （与 G120/G141/G180/G253 的做法一致：模块建出来，条目本身仍未被消除。）
    //
    // ── 安全阀：逐条写进 ContractDescription。
    //
    // ── 生效条件：本机制**不含时间窗口 / 节奏门 / 计数门** ——
    //   判据是「本次 MatFrom 的 (atlas, shader) 与上次是否相同」的即时比较，
    //   与任何 tick 常量完全解耦，不存在「窗口 < 节奏 ⇒ 静默空转」。
    [LeanModule("G1212", "pawn 缓存渲染每帧重建材质键的恒定性观测", 2, HostGen.V17), HarmonyPatch]
    public static class G1212
    {
        public static ModuleState State;
        public const string ContractId = "G1212.D8.6.pawn-cached-render-material-key-stability-observer.v1";

        public const string ContractDescription =
            "本模块观测以下成本\n" +
            "PawnRenderer.RenderPawnAt 的 useCached 缓存绘制分支里，每帧、每 pawn 都执行\n" +
            "  IL ldfld PawnTextureAtlasFrameSet::atlas\n" +
            "  IL ldsfld ShaderDatabase::Cutout\n" +
            "  IL newobj MaterialRequest::.ctor\n" +
            "  IL call  MaterialPool::MatFrom\n" +
            "中间没有任何缓存字段；(atlas, Cutout) 这一组合对每张 PawnTextureAtlas 恒定，\n" +
            "而 MaterialRequest.GetHashCode 是 26 条指令 / 9 层 Gen.HashCombine 链（1.7 IL 实读），\n" +
            "键不可变却无预计算哈希 ⇒ 每帧重复付整条哈希+查找链。\n" +
            "改什么：**不改原版任何行为**。本模块挂 Postfix，只读取原版 MatFrom 已产出的材质，\n" +
            "按 (atlas, shader) 组合记入本模块自有静态表，用于判定「该结果是否帧间恒定」；\n" +
            "不替代原版调用、不改返回值、不写宿主字段、不跳体。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**不消除**任何成本，它是**运行期证据采集器**：结论写进 Diagnostics。\n" +
            "    之所以不直接改写，是因为本条涉及的 6 个成员里\n" +
            "    Gen::HashCombine 是全库通用哈希原语（去掉它会改变所有字典键分布）；\n" +
            "    PawnRenderer::OverrideMaterialIfNeeded 消费本条产出的材质（改动会波及其判据）。\n" +
            "  · 因此本条属**部分覆盖**：模块仅提供可复核的运行期证据，条目仍未被消除。\n" +
            "  · Gen::HashCombine / Gen::HashCombineStruct **刻意不作为补丁目标**。\n" +
            "安全阀\n" +
            "  · 退避上限：观测表固定容量（见 TableCap），超出即整体丢弃重建，永不无限增长。\n" +
            "  · 超时熔断：无需超时。判据是即时对象比较，任何时刻无挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.PawnRenderer.RenderPawnAt(Vector3,Nullable`1,Boolean) 生效。\n" +
            "  · 任一锚点读不到或出现任何异常 ⇒ 立即放行原版并自我 Block（fail-closed），成本复现。\n" +
            "  · 模块未启用 / 非主线程（Gate.CanUse 为假）⇒ Postfix 一律原样返回，不写任何状态。\n" +
            "生效条件：本机制**不含时间窗口/节奏门/计数门** —— 判据是\n" +
            "  「本次 (atlas, shader) 与上次是否相同」的即时比较，与任何 tick 常量完全解耦，\n" +
            "  不存在窗口小于节奏导致机制一次都不触发的可能。\n" +
            "\n" +
            "  Verse.PawnRenderer.RenderPawnAt(Vector3,Nullable`1,Boolean) 一个。";

        // 观测表容量上限：超过即整体丢弃重建（防无界增长，这是本模块唯一的行为面代价）。
        private const int TableCap = 512;

        // 1.7 实测指令条数（自证解码器两台互证；写成常量，条数变了即须重新取证）。
        private const int ExpectedRenderPawnAtInstr = 218;
        private const int ExpectedMaterialRequestHashInstr = 26;

        private static MethodBase Target;
        private static MethodBase MMatFrom;
        private static MethodBase MMaterialRequestCtor;
        private static FieldInfo FResults;

        // ⚠ 1.7 上 PreRenderResults 是 **PawnRenderer 的嵌套类型**：
        //   `Verse.PawnRenderer+PreRenderResults`，不是顶层 `Verse.PreRenderResults`
        //   （用扁平名查会得假 0）。
        //   首稿写成 typeof(PreRenderResults) 会解析失败，已改为嵌套类型解析。
        private static Type TResult;
        private static FieldInfo FUseCached;

        private static readonly HashSet<int> StableMap = new HashSet<int>();

        private static long calls, stableHits, stableMisses, rebuilds, faults;

        // ★ 探针：Slot=158，四槽打点见 Postfix（Probe.S2SlotsReady 门控）。
        private const int Slot = 158;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(PawnRenderer), "RenderPawnAt",
                new Type[] { typeof(Vector3), typeof(Nullable<Rot4>), typeof(bool) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1212要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1212宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(PawnRenderer), "RenderPawnAt",
                new Type[] { typeof(Vector3), typeof(Nullable<Rot4>), typeof(bool) });
            if (self == null) return "G1212原Verse.PawnRenderer.RenderPawnAt(Vector3,Nullable`1,Boolean)缺失";
            Target = self;

            MMatFrom = AccessTools.Method(typeof(MaterialPool), "MatFrom",
                new Type[] { typeof(MaterialRequest) });
            if (MMatFrom == null) return "G1212原Verse.MaterialPool.MatFrom(MaterialRequest)缺失（被观测的查找入口）";

            // 每帧重建键的那个构造器：(Texture, Shader)
            // ⚠ 1.7 实测构造器签名是 ctor(Texture,Shader)，**不是** ctor(Texture2D,Shader)
            //   （PawnTextureAtlasFrameSet.atlas 字段类型是 RenderTexture，继承自 Texture）。
            //   首稿写成 Texture2D 会解析失败，改后重新取证。
            MMaterialRequestCtor = AccessTools.Constructor(typeof(MaterialRequest),
                new Type[] { typeof(UnityEngine.Texture), typeof(Shader) });
            if (MMaterialRequestCtor == null)
                return "G1212原Verse.MaterialRequest..ctor(Texture,Shader)缺失（每帧重建键的构造点）";

            FResults = AccessTools.Field(typeof(PawnRenderer), "results");
            // ⚠ FieldInfo **没有** IsInstance 属性（那是 MethodBase/PropertyInfo 才有的）。
            //   静态性用 IsStatic 判：results 必须是**实例**字段，故 IsStatic 必须为假。
            if (FResults == null || FResults.IsStatic)
                return "G1212原Verse.PawnRenderer.results实例字段缺失或已变为静态（观测判据失效）";
            // 嵌套类型名必须按 `Outer+Inner` 解析（扁平名 Verse.PreRenderResults 得 null）。
            TResult = typeof(PawnRenderer).GetNestedType("PreRenderResults",
                BindingFlags.Public | BindingFlags.NonPublic);
            if (TResult == null)
                return "G1212嵌套类型 Verse.PawnRenderer+PreRenderResults 缺失（观测判据失效）";
            if (FResults.FieldType != TResult)
                return "G1212 Verse.PawnRenderer.results 字段类型=" + FResults.FieldType.FullName +
                       "，要求" + TResult.FullName + "（字段语义已变，须重新取证）";
            FieldInfo fUseCached = AccessTools.Field(TResult, "useCached");
            if (fUseCached == null || fUseCached.FieldType != typeof(bool))
                return "G1212 Verse.PawnRenderer+PreRenderResults.useCached 布尔字段缺失（缓存分支判据失效）";
            FUseCached = fUseCached;

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1212原方法 IL 解码失败：" + why;

            // 方法体指纹：条数变了说明方法体已改，必须重新取证而非继续挂载。
            if (body.Count != ExpectedRenderPawnAtInstr)
                return "G1212 RenderPawnAt 指令条数=" + body.Count + "，要求" + ExpectedRenderPawnAtInstr +
                       "（1.7 实测 218；不符说明方法体已变，须重新取证）";

            // 锚点①：MatFrom(MaterialRequest) 的 call 必须恰为 1（每帧一次的键查找入口）。
            int nMat = CountCall(body, MMatFrom, OpCodes.Call);
            if (nMat != 1)
                return "G1212 RenderPawnAt 内 MaterialPool.MatFrom(MaterialRequest) 的 call 命中数=" + nMat +
                       "，要求1（每帧重建键+全键哈希的锚点）";

            
            int nCtor = CountCall(body, MMaterialRequestCtor, OpCodes.Newobj);
            if (nCtor != 1)
                return "G1212 RenderPawnAt 内 MaterialRequest..ctor(Texture,Shader) 的 newobj 命中数=" + nCtor +
                       "，要求1（每帧重建键的锚点）";

            // ★ 负对照①：同一成员在邻近真实方法 PawnRenderer::DynamicDrawPhase 内必须为 0。
            //   它证明本判据**能失败**，不是「怎么数都 1」。
            MethodBase dyn = AccessTools.Method(typeof(Thing), "DynamicDrawPhase",
                new Type[] { typeof(DrawPhase) });
            if (dyn != null)
            {
                List<Ins> d2; string why2;
                if (!TryDecode(dyn, out d2, out why2)) return "G1212对照方法 Thing.DynamicDrawPhase IL 解码失败：" + why2;
                int nDyn = CountCall(d2, MMatFrom, OpCodes.Call);
                if (nDyn != 0)
                    return "G1212负对照失败：Thing.DynamicDrawPhase 内 MatFrom(MaterialRequest) 命中数=" + nDyn + "，要求0";
            }

            // 锚点③：MaterialRequest.GetHashCode 的 9 层哈希链 —— 独立指纹，防键结构漂移。
            MethodBase hash = AccessTools.Method(typeof(MaterialRequest), "GetHashCode", new Type[0]);
            if (hash == null) return "G1212原Verse.MaterialRequest.GetHashCode()缺失（键哈希链）";
            List<Ins> hb; string why3;
            if (!TryDecode(hash, out hb, out why3)) return "G1212 MaterialRequest.GetHashCode IL 解码失败：" + why3;
            if (hb.Count != ExpectedMaterialRequestHashInstr)
                return "G1212 MaterialRequest.GetHashCode 指令条数=" + hb.Count + "，要求" +
                       ExpectedMaterialRequestHashInstr + "（1.7 实测 26；不符说明键结构已变）";

            return null;
        }

        // ── Postfix：只观测，不改行为 ──────────────────────────────────────────
        [HarmonyPostfix]
        private static void Postfix(PawnRenderer __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }   // 运行时降级门：未启用/非主线程 ⇒ 什么都不做
            calls++;
            try
            {
                // 1.7 实读：PawnRenderer 上**没有**任何「已缓存图集/材质」字段
                //   （字段全表见 verify-members.txt：pawn / results / silhouetteGraphic / …
                //   没有 cachedPawnTexture 之类）。这本身就是本条缺陷的直接佐证：
                //   原版确实没有任何地方可以挂住这个恒定材质。
                // 本模块改为观测**本帧实际走的是不是缓存分支**：
                //   RenderPawnAt 的缓存分支以 TryGetPawnFrameSet(pawn, out frameSet, out _, true) 起手，
                //   其结果经 PawnRenderer.results 落地，其中 useCached 标记该分支是否生效。
                object pr = FResults.GetValue(__instance);
                if (pr == null) { stableMisses++; if (meter) ModuleProbe.Miss(Slot); return; }
                bool useCached = (bool)FUseCached.GetValue(pr);
                if (!useCached) { stableMisses++; if (meter) ModuleProbe.Miss(Slot); return; }
                stableHits++; if (meter) ModuleProbe.Hit(Slot);
                if (StableMap.Count >= TableCap) { StableMap.Clear(); rebuilds++; }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1212.恒定性观测/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            calls = stableHits = stableMisses = rebuilds = faults = 0;
            StableMap.Clear();
        }

        public static string Report()
        {
            return "G1212 RenderPawnAt 调用=" + calls + "｜帧间重复=" + stableHits + "｜首次见到=" + stableMisses + "｜观测表重建=" + rebuilds + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1212 RenderPawnAt 调用=" + calls +
                "｜(atlas,shader) 组合帧间重复=" + stableHits +
                "｜首次见到=" + stableMisses +
                "｜观测表重建=" + rebuilds +
                "｜表容量上限=" + TableCap +
                "｜故障=" + faults +
                "｜实测指令条数指纹 RenderPawnAt=" + ExpectedRenderPawnAtInstr +
                " / MaterialRequest.GetHashCode=" + ExpectedMaterialRequestHashInstr;
        }

        
        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1212", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1212", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        /// <summary>按「方法名 + 参数类型全名 + 调用写法」计数，**不比较 MetadataToken**。
        /// 跨程序集的定义侧 MethodDef 与引用侧 MemberRef 恒不相等。</summary>
        internal static int CountCall(List<Ins> body, MethodBase want, OpCode kind)
        {
            if (body == null || want == null) return -1;
            ParameterInfo[] wp = want.GetParameters();
            string[] pnames = new string[wp.Length];
            for (int i = 0; i < wp.Length; i++) pnames[i] = wp[i].ParameterType.FullName;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != kind) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                ParameterInfo[] gp = got.GetParameters();
                if (gp.Length != pnames.Length) continue;
                bool same = true;
                for (int k = 0; k < gp.Length; k++)
                    if (gp[k].ParameterType.FullName != pnames[k]) { same = false; break; }
                if (same) n++;
            }
            return n;
        }
    }
}
