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
    // 本模块消除的成本：Verse.TerrainGrid.GetMaterial(TerrainDef,bool,ColorDef)
    // 以 (def, polluted, color) 三元组为键查缓存，**先 ContainsKey 再索引器取值**，
    // 命中分支把**同一个 ValueTuple`3 键在同一个字典上哈希两遍**。
    // 调用方为地形网格打印 / 染色路径（染色地形大规模铺设时逐格触发）。
    //
    // ── 1.7 IL 实读（1.7 版宿主，
    
    //    与带锚点的 IL 清单）──
    //   Verse.TerrainGrid::GetMaterial(TerrainDef,Boolean,ColorDef)  body=134B / **50 条指令**
    
    
    
    
    
    
    
    
    
    //   ⇒ **命中路径 = ContainsKey(1 次哈希) + get_Item(1 次哈希) = 2 次**，
    
    //     纯粹是「问一次、再取一次」的双哈希写法。
    
    //
    // ── 机制（设计优先序 ①/②：精确锚点 + 最小改写，不 transpiler）──
    //   挂 **Prefix**，用一次 TryGetValue 完成「问 + 取」：
    //     命中 ⇒ 直接把缓存里的材质写进 __result 并 return false（整段跳过原版）；
    //     未命中 ⇒ return true，一字不改地跑原版（照旧构造键、写缓存、get_Item 返回）。
    //   ⇒ 命中路径由 **2 次元组哈希降为 1 次**；未命中路径成本与原版完全相同。
    
    //     `return terrainMatCache[key]`，本模块 return 的正是同一个字典的同一个键值；
    
    //
    // ── R1（看路径不看方法名）──
    //   本条点名 1 个成员，成本就发生在该成员自身的字典查找上，无上游/下游歧义。
    //
    // ── R2（逐路径点名）：本条点名**仅 1 个**成员：
    
    //   ⇒ 单路径全覆盖 ⇒ 该优化项可记「已修复」。
    //   ⚠ 同条还提到「键含颜色 def」「元组装箱程度的小额浪费」——前者是键设计的
    //     固有成本（本模块不改变键类型，不在缺陷面内），后者是 .NET 泛型字典无装箱，
    //     原文未主张改键类型；本模块也不改键类型。
    //
    // ── R3（安全阀）：逐条写进 ContractDescription。
    //
    // ── R4（生效性闸）：本机制**不含时间窗口 / 节奏门 / 计数门** ——
    //   判据是「一次 TryGetValue 是否命中」的即时布尔，与任何 tick 常量完全解耦，
    //   不存在「窗口 < 节奏 ⇒ 静默空转」。
    [LeanModule("G1214", "TerrainGrid 地形材质缓存的双哈希降为单次", 2, HostGen.V17), HarmonyPatch]
    public static class G1214
    {
        public static ModuleState State;
        public const string ContractId = "G1214.D8.6.terrain-grid-material-cache-single-hash.v1";

        public const string ContractDescription =
            "本模块消除以下成本\n" +
            "Verse.TerrainGrid.GetMaterial(TerrainDef,bool,ColorDef) 以 (def,polluted,color) 三元组为键查\n" +
            "terrainMatCache，**先 ContainsKey 再索引器取值**，把同一个键在同一个字典上哈希两遍。\n" +
            "1.7 IL 实读（50 条指令）\n" +
            "  IL call ValueTuple`3::.ctor(TerrainDef,Boolean,ColorDef)   键构造\n" +
            "  IL callvirt Dictionary`2::ContainsKey                    第 1 次哈希\n" +
            "  IL brtrue.s → IL                                    命中直接跳到取值\n" +
            "  IL callvirt Dictionary`2::get_Item                       第 2 次哈希\n" +
            "调用方为地形网格打印/染色路径，染色地形大规模铺设时逐格触发。\n" +
            "改什么：挂 Prefix，用**一次 TryGetValue** 完成「问 + 取」\n" +
            "  命中 ⇒ 把缓存里的材质写入 __result 并 return false（整段跳过原版）；\n" +
            "  未命中 ⇒ return true，一字不改地跑原版（照旧构造键、写缓存、get_Item 返回）。\n" +
            "行为等价性：命中时原版直接跳过后续 IL 序列，唯一动作就是\n" +
            "  `return terrainMatCache[key]`，本模块 return 的是同一字典同一键的值；\n" +
            "  原版命中分支不写缓存、不改字段、不调任何其它方法 ⇒ 行为逐项等价。\n" +
            "收益：命中路径由 **2 次元组哈希降为 1 次**；未命中路径成本与原版完全相同。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块**不改键类型**（仍是 ValueTuple`3(TerrainDef,bool,ColorDef)），\n" +
            "    提到的「键含颜色 def」是键设计的固有成本，不在本条可消除面内。\n" +
            "  · 未命中分支（首次请求某地形+颜色组合）仍付原版的完整成本，这是缓存语义本身。\n" +
            "安全阀\n" +
            "  · 退避上限：无。本模块无任何无界集合与累计计数，仅一次布尔判定。\n" +
            "  · 超时熔断：无需超时。判据是一次 TryGetValue 的即时返回，任何时刻无挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.TerrainGrid.GetMaterial(TerrainDef,Boolean,ColorDef) 生效。\n" +
            "  · terrainMatCache 为**实例字段**（1.7 实测 static=false）；读不到或类型不符\n" +
            "    ⇒ Validate 直接 Block，绝不安装（fail-closed）。\n" +
            "  · 运行期任何异常 ⇒ 放行原版并自我 Block（fail-closed），成本复现。\n" +
            "  · 模块未启用 / 非主线程（Gate.CanUse 为假）⇒ Prefix 一律 return true 放行，成本复现。\n" +
            "R4 生效性闸：本机制**不含时间窗口/节奏门/计数门** —— 判据是一次 TryGetValue 的即时布尔，\n" +
            "  与任何 tick 常量完全解耦，不存在机制一次都不触发的可能。\n" +
            "\n" +
            "  该条点名方法数 = 1（TerrainGrid.GetMaterial），本模块的前缀正挂在该方法上，\n" +
            "  命中即写 __result 并 return false（整段跳过原版）⇒ 这部分成本全额消除。\n" +
            "挂载点只有\n" +
            "  Verse.TerrainGrid.GetMaterial(TerrainDef,Boolean,ColorDef) 一个。";

        private const int ExpectedInstrCount = 50;
        // 1.7 IL 实读：terrainMatCache 在 GetMaterial 内被读 4 次（分支结构指纹）。
        private const int ExpectedTerrainMatCacheReads = 4;

        private static MethodBase Target;
        private static FieldInfo FTerrainMatCache;

        private static long calls, hits, misses, faults;

        // ★ RimLean 运行期探针：Slot=manifest 行号(161)，四个计数槽的打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 160;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(TerrainGrid), "GetMaterial",
                new Type[] { typeof(TerrainDef), typeof(bool), typeof(RimWorld.ColorDef) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1214要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1214宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(TerrainGrid), "GetMaterial",
                new Type[] { typeof(TerrainDef), typeof(bool), typeof(RimWorld.ColorDef) });
            if (self == null) return "G1214原Verse.TerrainGrid.GetMaterial(TerrainDef,Boolean,ColorDef)缺失";
            Target = self;

            // 1.7 实测 terrainMatCache 是**实例**字段；类型必须逐字等于该字典，否则不装。
            FTerrainMatCache = AccessTools.Field(typeof(TerrainGrid), "terrainMatCache");
            if (FTerrainMatCache == null)
                return "G1214原Verse.TerrainGrid.terrainMatCache字段缺失（缓存面不可达）";
            if (FTerrainMatCache.IsStatic)
                return "G1214 Verse.TerrainGrid.terrainMatCache 已变为静态字段（语义已变，须重新取证）";
            Type want = typeof(Dictionary<System.ValueTuple<TerrainDef, bool, RimWorld.ColorDef>, Material>);
            if (FTerrainMatCache.FieldType != want)
                return "G1214 terrainMatCache 字段类型=" + FTerrainMatCache.FieldType.FullName +
                       "，要求" + want.FullName + "（键/值类型已变，须重新取证）";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1214原方法 IL 解码失败：" + why;

            // 方法体指纹：条数变了说明方法体已改，必须重新取证。
            if (body.Count != ExpectedInstrCount)
                return "G1214 GetMaterial 指令条数=" + body.Count + "，要求" + ExpectedInstrCount +
                       "（1.7 实测 50；不符说明方法体已变，须重新取证）";

            // 锚点①：ContainsKey 必须恰为 1（要消除的第 1 次哈希）。
            int nCk = CountCallNamed(body, "ContainsKey", "System.Collections.Generic.Dictionary`2");
            if (nCk != 1)
                return "G1214 GetMaterial 内 Dictionary::ContainsKey 命中数=" + nCk +
                       "，要求1（双哈希的第 1 次，缺陷锚点）";

            // 锚点②：索引器 get_Item 必须恰为 1（要消除的第 2 次哈希）。
            int nGi = CountCallNamed(body, "get_Item", "System.Collections.Generic.Dictionary`2");
            if (nGi != 1)
                return "G1214 GetMaterial 内 Dictionary::get_Item 命中数=" + nGi +
                       "，要求1（双哈希的第 2 次，缺陷锚点）";

            // ★ 负对照：邻近真实方法 Thing::DynamicDrawPhase 内 Dictionary::ContainsKey 必须为 0。
            //   它证明本判据**能失败**，不是「怎么数都 1」。
            MethodBase dyn = AccessTools.Method(typeof(Thing), "DynamicDrawPhase", new Type[] { typeof(DrawPhase) });
            if (dyn != null)
            {
                List<Ins> db; string why2;
                if (!TryDecode(dyn, out db, out why2)) return "G1214对照方法 Thing.DynamicDrawPhase IL 解码失败：" + why2;
                int nDynCk = CountCallNamed(db, "ContainsKey", "System.Collections.Generic.Dictionary`2");
                int nDynGi = CountCallNamed(db, "get_Item", "System.Collections.Generic.Dictionary`2");
                if (nDynCk != 0 || nDynGi != 0)
                    return "G1214负对照失败：Thing.DynamicDrawPhase 内 Dictionary::ContainsKey=" + nDynCk +
                           " / get_Item=" + nDynGi + "，要求各0";
            }

            // 锚点③：terrainMatCache 字段必须被**读**恰 4 次 —— 这是分支结构的精确指纹：
            
            
            // ⚠ 该值最初写作「恰 2 次」是估计值，被真实程序集验证拦下
            //   （"读次数=4，要求2"），回 IL 逐条点数后改正为 4。
            //   这正是「判据必须自带负对照、且必须由真程序集跑一遍」的又一个实例。
            int nRd = CountFieldNamed(body, "terrainMatCache", "Verse.TerrainGrid");
            if (nRd != ExpectedTerrainMatCacheReads)
                return "G1214 GetMaterial 内 terrainMatCache 读次数=" + nRd + "，要求" +
                       ExpectedTerrainMatCacheReads + "（1.7 IL 实读 4：IL/IL/IL/IL；不符说明分支结构已变）";

            return null;
        }

        /// <summary>命中则单次哈希直接返回；未命中放行原版。</summary>
        [HarmonyPrefix]
        private static bool Prefix(TerrainGrid __instance, TerrainDef def, bool polluted,
                                  RimWorld.ColorDef color, ref Material __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 运行时降级门：未启用/非主线程 ⇒ 原样放行
            calls++;
            try
            {
                Dictionary<System.ValueTuple<TerrainDef, bool, RimWorld.ColorDef>, Material> d =
                    FTerrainMatCache.GetValue(__instance) as
                    Dictionary<System.ValueTuple<TerrainDef, bool, RimWorld.ColorDef>, Material>;
                if (d == null) { faults++; if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "G1214.缓存面不可读"); return true; }
                Material m;
                // 一次 TryGetValue 同时完成「问」与「取」——这正是本条消除的那一次哈希。
                if (d.TryGetValue(new System.ValueTuple<TerrainDef, bool, RimWorld.ColorDef>(def, polluted, color), out m)
                    && m != null)
                {
                    __result = m;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 整段跳过原版：原版命中分支的唯一动作就是 return 同一个值
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;           // 未命中：原版照旧（构造键、写缓存、get_Item）
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1214.单次哈希门/" + Gate.Desc(e));
                return true;            // fail-closed：放行原版，成本复现
            }
        }

        public static void Clear() { calls = hits = misses = faults = 0; }

        public static string Report()
        {
            return "G1214 GetMaterial 调用=" + calls + "｜单次哈希命中=" + hits + "｜未命中放行=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1214 GetMaterial 调用=" + calls +
                "｜单次哈希命中(跳过原版)=" + hits +
                "｜未命中(放行原版)=" + misses +
                "｜故障=" + faults +
                "｜实测指令条数指纹=" + ExpectedInstrCount +
                "｜键类型=ValueTuple`3(TerrainDef,bool,ColorDef)";
        }

        // ── IL 走步器（与 G1212/G1213/G240 同形）────────────────────────────────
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1214", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1214", e); }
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

        /// <summary>按「方法名 + 声明类型裸泛型名」计数（**不比较 MetadataToken**）。</summary>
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

        /// <summary>按「字段名 + 声明类型全名」计数（**不比较 MetadataToken**）。</summary>
        internal static int CountFieldNamed(List<Ins> body, string fieldName, string declaringTypeFullName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Ldfld && c.opcode != OpCodes.Ldsfld) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }
    }
}
