using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // ============================================================================
    // S1_P093 · G9195 · Tier 1
    // 目标方法：Assembly-CSharp::RimWorld.GenStep_MechCluster::Generate(Verse.Map,Verse.GenStepParams)
    
    //
    
    //   · 挂载形态：实例方法（mdStatic=False）、返回 void、2 个形参，形参名逐字 map / parms。
    
    //   · 结构（逐指令核对）：
    
    
    
    
    
    
    //       foreach (thing in MechClusterUtility.SpawnCluster(cell, map, sketch, false, false, null))
    
    
    //     （lsfld IntVec3::Invalid 与 IntVec3::IsValid 已实读确认，不是 CellRect。）
    //
    // 本模块做什么：整体接管该方法体，只把上面那条 MaxBy 融成单遍循环。
    //   · 原版每次调用要付：把 ExpandedBy 的结果装箱（1 次 box）、经 IEnumerable 取枚举器
    
    //   · 本模块付：同一个 CellRect 的直接 foreach（不装箱）、零委托、逐格同样调评分函数。
    //   · 评分函数的调用次数、顺序、实参与原版逐格一致（MaxBy 也是从头到尾每个元素调一次 keySelector），
    //     所以随机流与最终选中的格子不变。
    //   · MaxBy 的取值语义逐条照抄：首个元素直接取为当前最优；之后仅当
    //     Comparer<float>.Default.Compare(next, cur) > 0 才替换（并列取最早者，与 MaxBy 相同）。
    //     MaxBy 里那个 default(TKey) is null 分支对 float 恒为假（JIT 消除），故不写。
    //
    // 严格等价性（6 维）：
    //   1. 结果：cell 的取值与原版 MaxBy 完全一致（同一比较器、同一顺序、并列取最早）。
    //   2. 读取面：parms 字段、__instance 两个字段、map/sketch 均只读一次，次数不变。
    //   3. 随机序：GenerateClusterSketch 仍在原位置调用一次；评分函数逐格同序同数；SpawnCluster 一次。
    //   4. 存档：不写 Scribe 字段、不建 Def、不碰全局状态。
    //   5. 线程：只在宿主调用线程执行，无任何缓存字段，无跨调用持有。
    //   6. 异常面：守卫期异常回落原生执行；提交点（GenerateClusterSketch）之后不再回落
    //      ——回落会让同一次生成重跑并二次消耗随机流，故与原版一样让异常原样冒泡。
    //      空矩形分支在提交点之前就交还原版（原版会在 MaxBy 上抛，交还后抛出完全相同的异常）。
    //
    // 与原始顺序的唯一偏差：TryGetVar 被提前到 GenerateClusterSketch 之前。理由：它是纯查表读取
    // （读地图生成变量栈、无写副作用、不消耗随机数），提前只是读得更早，两个分支的最终行为逐条相同。
    // ============================================================================
    [LeanModule("G9195", "机械集群选点单遍物化", 1, HostGen.V17)]
    public static class G9195
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(599)，四槽打点见Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 598;

        public const string ContractId = "G9195.VC-W13R-MAP_GEN_RECT_CLUSTER_LINQ.maxby-single-pass.v1";

        public const string ContractDescription =
            "改什么：地图生成步骤 RimWorld.GenStep_MechCluster::Generate(Map, GenStepParams) 整体接管，"
            + "把「矩形逐格展开 + MaxBy(评分)」融合成单遍循环。"
            + "\n好处：每次调用省掉 CellRect 装箱、结构枚举器装箱、闭包委托三笔堆分配，并少一层惰性管道。"
            + "\n代价与边界：评分函数仍是每格调用一次，必要工作一格不少；同样的随机数消耗与同样的选点结果。"
            + "\n安全网：模块未启用 / 宿主代际不符 / 锚点不符时整模块不挂载；守卫期任何异常 return true 回落原生执行。";

        // 实读宿主：这两个字段是 Prefix 直接读的宿主字段（均为 public 实例字段）。
        private static FieldInfo forceNoConditionCauserField;
        private static FieldInfo extraRangeField;
        private static MethodInfo targetMethod;
        private static bool resolved;
        private static string targetsFault;

        private static long hits;
        private static long bypass;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type t = typeof(GenStep_MechCluster);
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                          | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int sameName = 0;
            int exact = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "Generate") continue;
                sameName++;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 2) continue;
                if (ps[0].ParameterType != typeof(Map)) continue;
                if (ps[1].ParameterType != typeof(GenStepParams)) continue;
                hit = m;
                exact++;
            }
            if (sameName == 0)
                targetsFault = "RimWorld.GenStep_MechCluster 上找不到名为 Generate 的方法";
            else if (exact != 1)
                targetsFault = "按精确形参签名 (Map, GenStepParams) 匹配到 " + exact + " 个 Generate，要求恰好 1";
            else
                targetMethod = hit;

            if (targetMethod != null)
            {
                const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                forceNoConditionCauserField = t.GetField("forceNoConditionCauser", F);
                extraRangeField = t.GetField("extraRangeToRectOfInterest", F);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，此处手动 Patch 唯一目标方法。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9195).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9195 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9195 目标方法缺失：" + (targetsFault == null
                    ? "RimWorld.GenStep_MechCluster::Generate(Map, GenStepParams) 解析失败" : targetsFault);
            if (targetMethod.IsStatic)
                return "G9195 锚点失败：目标方法是静态的（实读为实例方法），拒绝安装";
            if (targetMethod.ReturnType != typeof(void))
                return "G9195 锚点失败：返回类型非 void";

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Map) || ps[1].ParameterType != typeof(GenStepParams))
                return "G9195 锚点失败：形参签名不符（要求 Verse.Map,Verse.GenStepParams）";
            if (ps[0].Name != "map" || ps[1].Name != "parms")
                return "G9195 锚点失败：形参名漂移（" + ps[0].Name + "," + ps[1].Name + "）";

            if (forceNoConditionCauserField == null || forceNoConditionCauserField.IsStatic
                || forceNoConditionCauserField.FieldType != typeof(bool))
                return "G9195 锚点失败：实例字段 forceNoConditionCauser(bool) 缺失或形态不符";
            if (extraRangeField == null || extraRangeField.IsStatic
                || extraRangeField.FieldType != typeof(int))
                return "G9195 锚点失败：实例字段 extraRangeToRectOfInterest(int) 缺失或形态不符";

            MethodInfo pre = typeof(G9195).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9195 Prefix 方法签名异常";

            List<string> keys;
            string err;
            if (!TryReadInstructionKeys(targetMethod, out keys, out err))
                return "G9195 IL 解码失败：" + err;
            if (keys.Count == 0) return "G9195 IL 解码失败：零指令";

            // 锚点：本模块接管所依赖的每个被调者都必须恰好出现一次（结构等价才允许接管）。
            string bad = ExpectCall(keys, "MechClusterGenerator::GenerateClusterSketch", 1);
            if (bad == null) bad = ExpectCall(keys, "MechClusterUtility::FindClusterPosition", 1);
            if (bad == null) bad = ExpectCall(keys, "MechClusterUtility::SpawnCluster", 1);
            if (bad == null) bad = ExpectCall(keys, "GenStep_SleepingMechanoids::SendMechanoidsToSleepImmediately", 1);
            if (bad == null) bad = ExpectCall(keys, "MapGenerator::TryGetVar", 1);
            if (bad != null) return bad;
            int maxBy = 0;
            int boxed = 0;
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].IndexOf("MaxBy", StringComparison.Ordinal) >= 0) maxBy++;
                if (keys[i] == "box") boxed++;
            }
            if (maxBy != 1)
                return "G9195 IL 锚点失败：MaxBy 调用数=" + maxBy + "，要求恰好 1（本模块融合的就是它）";
            if (boxed != 1)
                return "G9195 IL 锚点失败：box 指令数=" + boxed + "，要求恰好 1（MaxBy 的源是装箱的 CellRect）";

            return CheckPrefixBinding(pre);
        }

        private static string ExpectCall(List<string> keys, string name, int want)
        {
            int got = 0;
            string key = "call:" + name;
            for (int i = 0; i < keys.Count; i++) if (keys[i] == key) got++;
            if (got != want) return "G9195 IL 锚点失败：" + name + " 调用数=" + got + "，要求 " + want;
            return null;
        }

        // 形参名机械闸：补丁框架对普通形参只按名字绑定、没有位置回退。
        private static string CheckPrefixBinding(MethodInfo pre)
        {
            ParameterInfo[] host = targetMethod.GetParameters();
            ParameterInfo[] mine = pre.GetParameters();
            for (int i = 0; i < mine.Length; i++)
            {
                ParameterInfo p = mine[i];
                string n = p.Name ?? "";
                if (n.StartsWith("__", StringComparison.Ordinal)) continue;
                bool found = false;
                for (int j = 0; j < host.Length; j++)
                {
                    if (host[j].Name != n) continue;
                    found = true;
                    if (host[j].ParameterType != p.ParameterType)
                        return "G9195 绑定失败：Prefix 形参 " + n + " 类型=" + p.ParameterType.Name
                               + " 与宿主形参类型=" + host[j].ParameterType.Name + " 不符（按名绑定不会回退到位置）";
                }
                if (!found) return "G9195 绑定失败：Prefix 形参 " + n + " 在宿主形参里没有同名项";
            }
            return null;
        }

        private static bool Prefix(GenStep_MechCluster __instance, Map map, GenStepParams parms)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }

            // ---- 守卫期（无副作用，异常可安全回落原生执行）----
            CellRect rectOfInterest;
            bool hasRect;
            try
            {
                // GenStepParams 实读是值类型（形参签名 11 85c0 = ELEMENT_TYPE_VALUETYPE），不能与 null 比较；
                
                if (__instance == null || map == null || parms.sitePart == null)
                {
                    bypass++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                hasRect = MapGenerator.TryGetVar("RectOfInterest", out rectOfInterest);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9195", e);
                guardedFallbacks++;
                return true;
            }

            CellRect expanded = default(CellRect);
            if (hasRect)
            {
                expanded = rectOfInterest.ExpandedBy(__instance.extraRangeToRectOfInterest);
                // 空矩形时原版会在 MaxBy 上抛「无元素」，交还原版让它抛出完全相同的异常。
                if (expanded.Width <= 0 || expanded.Height <= 0)
                {
                    bypass++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
            }

            // ---- 提交点之后：与原版同序，不再回落（回落会重跑并二次消耗随机流）----
            var sketch = MechClusterGenerator.GenerateClusterSketch(
                parms.sitePart.parms.threatPoints, map, true, __instance.forceNoConditionCauser);

            IntVec3 cell = IntVec3.Invalid;
            if (hasRect)
            {
                IntVec3 best = IntVec3.Invalid;
                float bestKey = 0f;
                bool first = true;
                foreach (IntVec3 c in expanded)
                {
                    float key = MechClusterUtility.GetClusterPositionScore(c, map, sketch);
                    if (first)
                    {
                        best = c;
                        bestKey = key;
                        first = false;
                    }
                    else if (Comparer<float>.Default.Compare(key, bestKey) > 0)
                    {
                        best = c;
                        bestKey = key;
                    }
                }
                cell = best;
            }

            if (!cell.IsValid)
                cell = MechClusterUtility.FindClusterPosition(map, sketch, 100, 0f);

            List<Pawn> pawns = new List<Pawn>();
            foreach (var thing in MechClusterUtility.SpawnCluster(cell, map, sketch, false, false, null))
            {
                Pawn p = thing as Pawn;
                if (p != null) pawns.Add(p);
            }
            if (pawns.Count > 0)
                GenStep_SleepingMechanoids.SendMechanoidsToSleepImmediately(pawns);

            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        // ------------------------------------------------------------------
        // IL 结构核验：用运行时权威 OpCodes 表定操作数宽度，建表后先自证再用于真实宿主方法。
        // ------------------------------------------------------------------
        private static Dictionary<short, OpCode> opcodeTable;

        private static Dictionary<short, OpCode> Opcodes()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<short, OpCode> t = new Dictionary<short, OpCode>(256);
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                if (OperandSize(op.OperandType) == -2) return null;
                t[op.Value] = op;
            }
            OpCode probe;
            if (!t.TryGetValue(0x00, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0x02, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0x2A, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0x28, out probe) || probe.OperandType != OperandType.InlineMethod) return null;
            if (!t.TryGetValue(unchecked((short)0xFE01), out probe) || probe.OperandType != OperandType.InlineNone) return null;
            opcodeTable = t;
            return t;
        }

        private static int OperandSize(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return -2;
            }
        }

        private static bool TryReadInstructionKeys(MethodBase m, out List<string> keys, out string err)
        {
            keys = null;
            err = null;
            MethodBody body = m.GetMethodBody();
            if (body == null) { err = "无方法体"; return false; }
            byte[] il = body.GetILAsByteArray();
            if (il == null) { err = "IL 为空"; return false; }
            Dictionary<short, OpCode> ops = Opcodes();
            if (ops == null) { err = "权威操作码表不可用或未通过自证"; return false; }
            List<string> list = new List<string>(il.Length / 2 + 4);
            int i = 0;
            while (i < il.Length)
            {
                short key;
                byte b = il[i];
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "指令流在 0xFE 前缀处截断"; return false; }
                    key = unchecked((short)(0xFE00 | il[i + 1]));
                    i += 2;
                }
                else
                {
                    key = b;
                    i += 1;
                }
                OpCode op;
                if (!ops.TryGetValue(key, out op)) { err = "未知操作码 0x" + key.ToString("X"); return false; }
                int nb = OperandSize(op.OperandType);
                if (nb == -1)
                {
                    if (i + 4 > il.Length) { err = "switch 操作数截断"; return false; }
                    int n = BitConverter.ToInt32(il, i);
                    if (n < 0 || n > 65536) { err = "switch 分支数异常 " + n; return false; }
                    nb = 4 + 4 * n;
                }
                if (i + nb > il.Length) { err = "操作数越界（IL 偏移 " + i + "）"; return false; }
                if (key == 0x28 || key == 0x6F || key == 0x73)
                {
                    int token = BitConverter.ToInt32(il, i);
                    string name;
                    try
                    {
                        MethodBase mb = m.Module.ResolveMethod(token);
                        name = (mb == null || mb.DeclaringType == null) ? "UNRESOLVED" : mb.DeclaringType.Name + "::" + mb.Name;
                    }
                    catch (Exception e) {
                        Probe.ReportException(Slot, "G9195", e);
                        name = "UNRESOLVED";
                    }
                    list.Add("call:" + name);
                }
                else
                {
                    list.Add(op.Name);
                }
                i += nb;
            }
            keys = list;
            return true;
        }

        public static void Clear() { hits = 0; bypass = 0; guardedFallbacks = 0; }

        public static string Report()
        {
            return "G9195 hits=" + hits + " bypass=" + bypass + " fallbacks=" + guardedFallbacks;
        }
    }
}
