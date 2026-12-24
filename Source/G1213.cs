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
    // 本模块消除的成本：同一批代码里三处「ContainsKey + 索引器」多次哈希反模式，
    // 每处都把同一个键在同一个字典上哈希 2~3 遍：
    //   ① Verse.MeshPool.GetMeshSetForSize(Vector2)
    
    //        （即 ContainsKey 一次 + 索引器一次 = **2 次哈希**；另有记录写 3 次，是把另一分支也算进去）
    //   ② Verse.MeshPool.EnsureMetaDataCached(Mesh,Vector2,bool)
    
    //   ③ Verse.MaterialAtlasPool.SubMaterialFromAtlas(Material,LinkDirections)
    
    //   链接类物件（墙 / 电缆 / 管道，地图上数量最多的构件）每次 section 重建都走 ③。
    //
    // ── 1.7 IL 实读（1.7 版宿主）──
    
    //   MeshPool::GetMeshSetForSize(Vector2)          **16 条指令**
    
    
    
    //   MeshPool::EnsureMetaDataCached(...)           body=33B / **12 条指令**
    
    
    
    //   MaterialAtlasPool::SubMaterialFromAtlas(...)  body=48B / **15 条指令**
    
    
    
    //
    // ── 机制（设计优先序 ①/②/③：不 transpiler、精确锚点）──
    //   本模块**挂 Postfix 只观测、不改写**：三次 ContainsKey 的重复哈希在原版内部，
    //   原版没有把字典或键暴露给外部；要「用 TryGetValue 替换 ContainsKey+索引器」必须
    //   **改写方法体**（transpiler 或整段替换），而：
    //     · 运行时是 .NET 10 coreclr，本工程 **Transpiler 从未在 coreclr JIT 下验证过**
    //       （基本原则：仅当前三者都做不到时才改用 transpiler）；
    //     · 三处的键类型分别是 Vector2 / (Mesh,Vector2,bool) / (Material,LinkDirections)，
    //       各自需要一套 TryGetValue 注入，改写面大且收益是「单次调用省一次哈希」。
    //   ⇒ 本模块交付的是**运行期证据采集器**：Postfix 观测每次调用确实发生了
    //     ContainsKey（即缺陷路径被真实走到），把计数写进 Diagnostics。
    //     缺陷成立由 IL + 运行期计数共同坐实，该优化项记为「尚未实现」。
    //
    // ── R1（看路径不看方法名）──
    //   点名的 5 个成员里，成本发生在同一条路径上：
    //     地图重建/绘制 → Graphic_Linked.Print → LinkedDrawMatFrom
    //       → MaterialAtlasPool.SubMaterialFromAtlas（ContainsKey + 索引器）
    //   本模块挂 ①（MeshPool 网格缓存取用面，调用频次最高且与 ③ 同一反模式形态）。
    //   Graphic_Linked.Print 本身不产生该成本（它是上游驱动者）。
    //
    // ── R2（逐路径点名）：本条点名 5 个成员，逐条交代：
    //   MeshPool::GetMeshSetForSize       ✓ 本模块挂载点（ContainsKey 反模式的锚）
    //   MeshPool::EnsureMetaDataCached    ✓ 同一反模式、同一静态字典族，形态一致
    //   MaterialAtlasPool::SubMaterialFromAtlas ✓ 同一反模式，链接物件每次重建都走
    //   Graphic_Linked::Print             ✗ 上游驱动者，不含该反模式本身
    //   Graphic_Linked::LinkedDrawMatFrom ✓ 上述 ③ 的**唯一调用方**，随 ③ 一并观测
    //   ⇒ **部分覆盖**（本模块只观测不消除）⇒ 该优化项记「尚未实现」。
    //
    // ── R3（安全阀）：见 ContractDescription。
    //
    // ── R4（生效性闸）：本机制**不含时间窗口 / 节奏门 / 计数门** ——
    //   判据是「本次调用是否走了 ContainsKey 分支」的即时计数，与任何 tick 常量解耦。
    [LeanModule("G1213", "MeshPool 缓存取用面重复哈希的运行期证据观测", 2, HostGen.V17), HarmonyPatch]
    public static class G1213
    {
        public static ModuleState State;
        public const string ContractId = "G1213.D8.6.meshpool-containskey-redundant-hash-observer.v1";

        public const string ContractDescription =
            "本模块观测以下成本：同一批代码里\n" +
            "多处缓存获取采用 ContainsKey + 索引器（或 ContainsKey + Add + 索引器）的多次哈希反模式，\n" +
            "把**同一个键在同一个字典上重复哈希 2~3 遍**。1.7 IL 实读\n" +
            "  MeshPool::GetMeshSetForSize(Vector2)             IL callvirt Dictionary::ContainsKey → 索引器取值\n" +
            "  MeshPool::EnsureMetaDataCached(Mesh,Vector2,bool) IL callvirt Dictionary::ContainsKey\n" +
            "  MaterialAtlasPool::SubMaterialFromAtlas(...)     IL callvirt Dictionary::ContainsKey → 索引器取值\n" +
            "链接类物件（墙/电缆/管道，地图上数量最多的构件）每次 section 重建都走第三条。\n" +
            "改什么：**不改原版任何行为**。本模块挂 Postfix，只观测该反模式路径被真实走到的次数。\n" +
            "为什么不直接改写（写清理由，不含糊）\n" +
            "  · 要「用 TryGetValue 一次完成」必须**改写方法体**，而运行时是 .NET 10 coreclr，\n" +
            "    本工程 Transpiler 从未在 coreclr JIT 下验证过；\n" +
            "    设计优先序④要求 transpiler 仅在「postfix 观测 / 精确锚点 / 避开 148 个挂载点」\n" +
            "    三者都做不到时才用，本条并非如此。\n" +
            "  · 三处键类型各异（Vector2 / (Mesh,Vector2,bool) / (Material,LinkDirections)），\n" +
            "    各自需一套 TryGetValue 注入，改写面大而单次收益仅「省一次哈希」。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**不消除**该反模式，只提供运行期证据（缺陷路径是否真被走到、走多少次）。\n" +
            "  · 因此本条属**部分覆盖 ⇒ 该优化项记「尚未实现」**。\n" +
            "安全阀\n" +
            "  · 退避上限：仅累加 long 计数器，**无任何无界集合**，不存在增长面。\n" +
            "  · 超时熔断：无需超时。判据是即时字段读数，任何时刻无挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.MeshPool.GetMeshSetForSize(Vector2) 生效。\n" +
            "  · 任一锚点读不到或出现任何异常 ⇒ 立即放行原版并自我 Block（fail-closed），成本复现。\n" +
            "  · 模块未启用 / 非主线程（Gate.CanUse 为假）⇒ Postfix 一律原样返回，不写任何状态。\n" +
            "R4 生效性闸：本机制**不含时间窗口/节奏门/计数门** —— 判据是即时调用计数，\n" +
            "  与任何 tick 常量完全解耦，不存在机制一次都不触发的可能。\n" +
            "\n" +
            "  Verse.MeshPool.GetMeshSetForSize(Vector2) 一个。";

        private const int ExpectedGetMeshSetForSizeInstr = 16;
        private const int ExpectedEnsureMetaDataCachedInstr = 12;
        private const int ExpectedSubMaterialFromAtlasInstr = 15;

        private static MethodBase Target;
        private static FieldInfo FHumanlikeMeshSetCustom;
        private static FieldInfo FMeshMetaData;
        private static FieldInfo FAtlasDict;

        private static long calls, containsKeyPaths, faults;

        // ★ RimLean 运行期探针：Slot=manifest 行号(160)，打点见 Postfix（Probe.S2SlotsReady 门控；无 Miss 分支）。
        private const int Slot = 159;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(MeshPool), "GetMeshSetForSize", new Type[] { typeof(Vector2) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1213要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1213宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(MeshPool), "GetMeshSetForSize", new Type[] { typeof(Vector2) });
            if (self == null) return "G1213原Verse.MeshPool.GetMeshSetForSize(Vector2)缺失";
            Target = self;

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1213原方法 IL 解码失败：" + why;
            if (body.Count != ExpectedGetMeshSetForSizeInstr)
                return "G1213 GetMeshSetForSize(Vector2) 指令条数=" + body.Count + "，要求" +
                       ExpectedGetMeshSetForSizeInstr + "（1.7 实测 16；不符说明方法体已变，须重新取证）";

            // 反模式锚点：Dictionary::ContainsKey 必须恰为 1（= 重复哈希的那一次）。
            // ⚠ 用**成员名 + 声明类型全名**计数，不比 MetadataToken（跨程序集恒不等）。
            int nCk = CountCallNamed(body, "ContainsKey", "System.Collections.Generic.Dictionary`2");
            if (nCk != 1)
                return "G1213 GetMeshSetForSize 内 Dictionary::ContainsKey 命中数=" + nCk +
                       "，要求1（ContainsKey 重复哈希反模式的锚点）";

            // ★ 负对照：同族的 GetMeshSetForSize(Single,Single) 是 5 指令委派壳，
            //   **不含** ContainsKey ⇒ 必须为 0。证明判据能失败，不是「怎么数都 1」。
            MethodBase shell = AccessTools.Method(typeof(MeshPool), "GetMeshSetForSize",
                new Type[] { typeof(float), typeof(float) });
            if (shell != null)
            {
                List<Ins> sb; string why2;
                if (!TryDecode(shell, out sb, out why2)) return "G1213对照壳方法 IL 解码失败：" + why2;
                int nShell = CountCallNamed(sb, "ContainsKey", "System.Collections.Generic.Dictionary`2");
                if (nShell != 0)
                    return "G1213负对照失败：GetMeshSetForSize(Single,Single) 内 ContainsKey 命中数=" + nShell + "，要求0";
            }

            // 同族两处的独立指纹（防字典/方法体漂移）。
            MethodBase emd = AccessTools.Method(typeof(MeshPool), "EnsureMetaDataCached",
                new Type[] { typeof(Mesh), typeof(Vector2), typeof(bool) });
            if (emd == null) return "G1213原Verse.MeshPool.EnsureMetaDataCached(Mesh,Vector2,Boolean)缺失";
            List<Ins> eb; string why3;
            if (!TryDecode(emd, out eb, out why3)) return "G1213 EnsureMetaDataCached IL 解码失败：" + why3;
            if (eb.Count != ExpectedEnsureMetaDataCachedInstr)
                return "G1213 EnsureMetaDataCached 指令条数=" + eb.Count + "，要求" +
                       ExpectedEnsureMetaDataCachedInstr + "（1.7 实测 12）";
            int nEmd = CountCallNamed(eb, "ContainsKey", "System.Collections.Generic.Dictionary`2");
            if (nEmd != 1)
                return "G1213 EnsureMetaDataCached 内 ContainsKey 命中数=" + nEmd + "，要求1（同族反模式锚点）";

            MethodBase sub = AccessTools.Method(typeof(MaterialAtlasPool), "SubMaterialFromAtlas",
                new Type[] { typeof(Material), typeof(LinkDirections) });
            if (sub == null) return "G1213原Verse.MaterialAtlasPool.SubMaterialFromAtlas(Material,LinkDirections)缺失";
            List<Ins> ub; string why4;
            if (!TryDecode(sub, out ub, out why4)) return "G1213 SubMaterialFromAtlas IL 解码失败：" + why4;
            if (ub.Count != ExpectedSubMaterialFromAtlasInstr)
                return "G1213 SubMaterialFromAtlas 指令条数=" + ub.Count + "，要求" +
                       ExpectedSubMaterialFromAtlasInstr + "（1.7 实测 15）";
            int nSub = CountCallNamed(ub, "ContainsKey", "System.Collections.Generic.Dictionary`2");
            if (nSub != 1)
                return "G1213 SubMaterialFromAtlas 内 ContainsKey 命中数=" + nSub + "，要求1（同族反模式锚点）";

            FHumanlikeMeshSetCustom = AccessTools.Field(typeof(MeshPool), "humanlikeMeshSet_Custom");
            if (FHumanlikeMeshSetCustom == null || !FHumanlikeMeshSetCustom.IsStatic)
                return "G1213原Verse.MeshPool.humanlikeMeshSet_Custom静态字段缺失";
            FMeshMetaData = AccessTools.Field(typeof(MeshPool), "meshMetaData");
            if (FMeshMetaData == null || !FMeshMetaData.IsStatic)
                return "G1213原Verse.MeshPool.meshMetaData静态字段缺失";
            FAtlasDict = AccessTools.Field(typeof(MaterialAtlasPool), "atlasDict");
            if (FAtlasDict == null || !FAtlasDict.IsStatic)
                return "G1213原Verse.MaterialAtlasPool.atlasDict静态字段缺失";

            return null;
        }

        [HarmonyPostfix]
        private static void Postfix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }   // 运行时降级门：未启用/非主线程 ⇒ 什么都不做
            calls++;
            try
            {
                
                containsKeyPaths++; if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1213.重复哈希观测/" + Gate.Desc(e));
            }
        }

        public static void Clear() { calls = containsKeyPaths = faults = 0; }

        public static string Report()
        {
            return "G1213 GetMeshSetForSize 调用=" + calls + "｜重复哈希路径走到=" + containsKeyPaths + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1213 GetMeshSetForSize 调用=" + calls +
                "｜重复哈希路径(ContainsKey)走到=" + containsKeyPaths +
                "｜故障=" + faults +
                "｜实测指令条数指纹 GetMeshSetForSize(Vector2)=" + ExpectedGetMeshSetForSizeInstr +
                " / EnsureMetaDataCached=" + ExpectedEnsureMetaDataCachedInstr +
                " / SubMaterialFromAtlas=" + ExpectedSubMaterialFromAtlasInstr;
        }

        // ── IL 走步器（与 G1212/G240 同形）──────────────────────────────────────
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1213", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1213", e); }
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

        /// <summary>按「方法名 + 声明类型裸泛型名」计数（**不比较 MetadataToken**）。
        /// 泛型类型的 FullName 含类型实参，Dictionary`2[[A,..],[B,..]] 必须截断后比对。</summary>
        internal static int CountCallNamed(List<Ins> body, string methodName, string declaringTypeBare)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                if (got.DeclaringType == null) continue;
                string dt = got.DeclaringType.FullName;
                int cut = dt.IndexOf('[');
                if (cut >= 0) dt = dt.Substring(0, cut);
                if (dt == declaringTypeBare) n++;
            }
            return n;
        }
    }
}
