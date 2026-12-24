using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    // ============================================================================
    // S1_P090 · G9187 · Tier 1
    // 靶：Assembly-CSharp::Verse.WorldFloodFiller::FloodFill(RimWorld.Planet.PlanetTile,
    //     System.Predicate<RimWorld.Planet.PlanetTile>, Verse.WorldFloodFiller+WorldFillPredicate,
    
    //
    
    //   · 挂载形态：实例方法（mdStatic=False）、返回 void、5 个形参，形参名逐字为
    //     rootTile / passCheck / processor / maxTilesToProcess / extraRootTiles。
    
    //   · 同类共 6 个同名 FloodFill 重载；除本重载外其余 5 个各 38 字节，是「建委托 + call 本重载」的薄包装，
    //     所以按方法名取 MethodInfo 会取错重载，本模块一律按精确形参类型匹配并要求恰好命中 1 个。
    //   · 方法体用到的状态全部是实例字段（不是每次调用新建）：
    //       bool working；PlanetLayer layer；
    //       Queue<ValueTuple<PlanetTile,PlanetTile>> openSet；List<int> traversalDistance；List<PlanetTile> visited。
    
    //     （PlanetLayer.InitializeLayer，逐条反汇编核实过操作数确实是该 token）⇒ 它们是「每层一次」，
    
    
    //     把字段临时换成池对象既省不了 .ctor 里已经发生的分配，又会让调用结束后的字段内容与原版不一致
    //     （visited / traversalDistance / openSet 的状态是下一次调用 ClearVisited 的依据），属行为不等价风险，
    //     故本模块不做字段换池，只做「无根可泛洪」调用的等价早退。
    // ============================================================================
    [LeanModule("G9187", "无根泛洪调用提前返回", 1, HostGen.V17)]
    public static class G9187
    {
        public static ModuleState State;
        // ★ RimLean 性能探针：Slot=模块清单行号（852）；计数点见本模块补丁决策方法（Entered=守卫前入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 851;

        public const string ContractId = "G9187.VC-RH-WORLD_FLOOD_FILL_BFS.no-root-early-skip.v1";

        public const string ContractDescription =
            "改什么：世界生成期的广度优先泛洪入口 Verse.WorldFloodFiller::FloodFill 五参主重载，在「根地块无效、又没有额外根、且 passCheck 否决它」时，原版在复位访问表与距离表之后就什么都不做直接返回。" + "\n" +
            "好处：这段前置复位是 O(上一次泛洪访问过的地块数) 加一次 O(全图地块数) 的容量/填充，纯为一次注定什么都不做的泛洪而付；本模块在这种调用上直接早退，跳过这段固定开销与 Profiler 作用域。" + "\n" +
            "代价与边界：早退只是把这段复位推迟到下一次真实泛洪（下一次调用入口本来就会先做同一套复位），字段内容不会长期偏离；本模块不改变任何泛洪结果、回调次数与顺序。根地块有效、或带了额外根、或 passCheck 接受该地块时一律不早退，交还原版。" + "\n" +
            "安全网：模块未启用、处于重入（working=true）、passCheck 为空或抛异常时全部交还原版；任何异常 return true 回落原生执行；锚点不符则整个模块不挂载。";

        
        private const int ExpectedCodeSize = 854;
        private const int ExpectedLocalCount = 21;

        private static MethodInfo targetMethod;
        private static FieldInfo workingField;
        private static FieldInfo openSetField;
        private static FieldInfo visitedField;
        private static FieldInfo distanceField;
        private static FieldInfo layerField;
        private static bool resolved;
        private static string targetsFault;
        private static long hits;
        private static long bypass;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type t = typeof(WorldFloodFiller);
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                          | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int sameName = 0;
            int exact = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "FloodFill") continue;
                sameName++;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 5) continue;
                if (ps[0].ParameterType != typeof(PlanetTile)) continue;
                if (ps[1].ParameterType != typeof(Predicate<PlanetTile>)) continue;
                if (ps[2].ParameterType != typeof(WorldFloodFiller.WorldFillPredicate)) continue;
                if (ps[3].ParameterType != typeof(int)) continue;
                if (ps[4].ParameterType != typeof(IEnumerable<PlanetTile>)) continue;
                hit = m;
                exact++;
            }
            if (sameName < 2)
                targetsFault = "Verse.WorldFloodFiller 上名为 FloodFill 的方法数=" + sameName + "，要求至少 2（存在重载，必须精确消歧）";
            else if (exact != 1)
                targetsFault = "按精确形参签名匹配到 " + exact + " 个 FloodFill，要求恰好 1";
            else
                targetMethod = hit;

            if (targetMethod != null)
            {
                const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
                workingField = t.GetField("working", F);
                openSetField = t.GetField("openSet", F);
                visitedField = t.GetField("visited", F);
                distanceField = t.GetField("traversalDistance", F);
                layerField = t.GetField("layer", F);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：Core 优先调用本方法，手动 Patch 唯一靶；
        // 不给补丁类挂 [HarmonyPatch] 目标特性，避免「有 Prefix 无目标」的 HarmonyException。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9187).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9187 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9187 目标方法缺失：" + (targetsFault == null
                    ? "Verse.WorldFloodFiller::FloodFill 五参主重载解析失败" : targetsFault);
            if (targetMethod.IsStatic)
                return "G9187 锚点失败：目标方法是静态的（当前实读为实例方法），拒绝安装";
            if (targetMethod.ReturnType != typeof(void))
                return "G9187 锚点失败：返回类型非 void";

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 5
                || ps[0].ParameterType != typeof(PlanetTile)
                || ps[1].ParameterType != typeof(Predicate<PlanetTile>)
                || ps[2].ParameterType != typeof(WorldFloodFiller.WorldFillPredicate)
                || ps[3].ParameterType != typeof(int)
                || ps[4].ParameterType != typeof(IEnumerable<PlanetTile>))
                return "G9187 锚点失败：形参签名不符（要求 PlanetTile,Predicate<PlanetTile>,WorldFillPredicate,int,IEnumerable<PlanetTile>）";
            if (ps[0].Name != "rootTile" || ps[1].Name != "passCheck" || ps[2].Name != "processor"
                || ps[3].Name != "maxTilesToProcess" || ps[4].Name != "extraRootTiles")
                return "G9187 锚点失败：形参名漂移（" + ps[0].Name + "," + ps[1].Name + "," + ps[2].Name
                       + "," + ps[3].Name + "," + ps[4].Name + "）";

            if (workingField == null || workingField.IsStatic || workingField.FieldType != typeof(bool))
                return "G9187 锚点失败：实例字段 working(bool) 缺失或形态不符（Prefix 的 ___working 绑定依赖它）";
            if (openSetField == null || openSetField.IsStatic
                || openSetField.FieldType != typeof(Queue<ValueTuple<PlanetTile, PlanetTile>>))
                return "G9187 锚点失败：实例字段 openSet(Queue<ValueTuple<PlanetTile,PlanetTile>>) 缺失或形态不符";
            if (visitedField == null || visitedField.IsStatic || visitedField.FieldType != typeof(List<PlanetTile>))
                return "G9187 锚点失败：实例字段 visited(List<PlanetTile>) 缺失或形态不符";
            if (distanceField == null || distanceField.IsStatic || distanceField.FieldType != typeof(List<int>))
                return "G9187 锚点失败：实例字段 traversalDistance(List<int>) 缺失或形态不符";
            if (layerField == null || layerField.IsStatic || layerField.FieldType != typeof(PlanetLayer))
                return "G9187 锚点失败：实例字段 layer(PlanetLayer) 缺失或形态不符";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9187 锚点失败：无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9187 锚点失败：IL 为空";
            if (il.Length != ExpectedCodeSize)
                return "G9187 IL 锚点已漂移（codeSize=" + il.Length + "，当前实读期望 " + ExpectedCodeSize + "），已自动安全停用该模块";
            if (body.LocalVariables.Count != ExpectedLocalCount)
                return "G9187 IL 锚点已漂移（局部变量数=" + body.LocalVariables.Count + "，当前实读期望 " + ExpectedLocalCount + "）";
            if (body.ExceptionHandlingClauses.Count == 0)
                return "G9187 IL 锚点失败：方法体没有异常处理区（原版本体包在 try/finally 里）";

            Dictionary<string, int> counts;
            int insnCount;
            string err;
            if (!TryCountCalls(il, targetMethod.Module, out counts, out insnCount, out err))
                return "G9187 IL 解码失败：" + err;
            if (insnCount == 0) return "G9187 IL 解码失败：零指令";

            string bad = Expect(counts, "Queue\u00601::Dequeue", 1);
            if (bad == null) bad = Expect(counts, "Queue\u00601::Clear", 1);
            if (bad == null) bad = Expect(counts, "IEnumerable\u00601::GetEnumerator", 2);
            if (bad == null) bad = Expect(counts, "Predicate\u00601::Invoke", 2);
            if (bad == null) bad = Expect(counts, "WorldFillPredicate::Invoke", 1);
            if (bad == null) bad = Expect(counts, "PlanetTile::get_Valid", 2);
            if (bad == null) bad = Expect(counts, "NativeArray\u00601::get_IsCreated", 1);
            if (bad != null) return bad;

            // 自校准不变式：每次入队都伴随一次新建的 ValueTuple（两条计数必须相等，不是硬编码常量）。
            int enq, pair;
            counts.TryGetValue("Queue\u00601::Enqueue", out enq);
            counts.TryGetValue("ValueTuple\u00602::.ctor", out pair);
            if (enq != pair)
                return "G9187 IL 锚点失败：入队数=" + enq + " 与 ValueTuple 构造数=" + pair + " 不相等（原版每入队一次必新建一对）";

            MethodInfo pre = typeof(G9187).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9187 Prefix 方法签名异常";
            return CheckPrefixBinding(pre);
        }

        // 形参名机械校验（防「形参名对不上 ⇒ 补丁静默挂 0 个」）：
        // 补丁框架对普通形参只按名字绑定、没有位置回退，名字/类型任一不符都会静默不挂而 Validate 仍 PASS。
        private static string CheckPrefixBinding(MethodInfo pre)
        {
            ParameterInfo[] host = targetMethod.GetParameters();
            ParameterInfo[] mine = pre.GetParameters();
            for (int i = 0; i < mine.Length; i++)
            {
                ParameterInfo p = mine[i];
                string n = p.Name ?? "";
                if (n.StartsWith("___", StringComparison.Ordinal))
                {
                    string fn = n.Substring(3);
                    FieldInfo f = typeof(WorldFloodFiller).GetField(fn,
                        BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                    if (f == null) return "G9187 绑定失败：Prefix 形参 " + n + " 对应的实例字段不存在";
                    if (f.IsStatic) return "G9187 绑定失败：字段 " + fn + " 是静态的，___ 注入只绑实例字段";
                    Type want = p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType;
                    if (want != f.FieldType)
                        return "G9187 绑定失败：Prefix 形参 " + n + " 类型=" + want.Name
                               + " 与字段类型=" + f.FieldType.Name + " 不符";
                    continue;
                }
                if (n.StartsWith("__", StringComparison.Ordinal)) continue;
                bool found = false;
                for (int j = 0; j < host.Length; j++)
                {
                    if (host[j].Name != n) continue;
                    found = true;
                    if (host[j].ParameterType != p.ParameterType)
                        return "G9187 绑定失败：Prefix 形参 " + n + " 类型=" + p.ParameterType.Name
                               + " 与宿主形参类型=" + host[j].ParameterType.Name + " 不符（按名绑定不会回退到位置）";
                }
                if (!found) return "G9187 绑定失败：Prefix 形参 " + n + " 在宿主形参里没有同名项";
            }
            return null;
        }

        // 只在方法确实「什么都不做」时早退。判据逐条对齐原版方法体（当前 IL 实读）：
        //   1) working 为真时原版会先记一条错误日志再继续 ⇒ 不早退，交还原版保留该副作用；
        //   2) rootTile 有效 ⇒ 会把根入队、真的开始泛洪 ⇒ 不早退；
        //   3) extraRootTiles 非 null ⇒ 原版会去读 rootTile.Layer（无效根可能在这一步抛异常）⇒ 不早退；
        //   4) 只剩「根无效 + 无额外根」：原版必定调用一次 passCheck(rootTile)，且不论结果如何队列都为空、
        //      泛洪循环一次都不执行。本方法照原版调用它一次，并照原版在调用期间持有 working=true，
        //      以便 passCheck 内重入时的日志语义一致；passCheck 否决时早退。
        //      passCheck 接受时仍交还原版，因为原版接下来会读 rootTile.Layer，可能抛异常，不能替它吞掉。
        private static bool Prefix(
            PlanetTile rootTile,
            Predicate<PlanetTile> passCheck,
            WorldFloodFiller.WorldFillPredicate processor,
            int maxTilesToProcess,
            IEnumerable<PlanetTile> extraRootTiles,
            ref bool ___working)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (___working) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (rootTile.Valid) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (extraRootTiles != null) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9187", e);
                guardedFallbacks++;
                return true;
            }

            if (passCheck == null) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
            bool prev = ___working;
            ___working = true;
            bool accepted;
            try
            {
                accepted = passCheck(rootTile);
            }
            finally
            {
                ___working = prev;
            }
            if (accepted) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
            hits++;
            if (meter) ModuleProbe.Hit(Slot); return false;
        }

        // ------------------------------------------------------------------
        // IL 结构核验：用运行时权威 OpCodes 表（反射 System.Reflection.Emit.OpCodes）定操作数宽度，
        
        // ------------------------------------------------------------------
        private static Dictionary<short, int> opcodeSizes;

        private static Dictionary<short, int> OpcodeSizes()
        {
            if (opcodeSizes != null) return opcodeSizes;
            Dictionary<short, int> t = new Dictionary<short, int>(256);
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                int sz = SizeOf(op.OperandType);
                if (sz == -2) return null;
                t[op.Value] = sz;
            }
            
            int probe;
            if (!t.TryGetValue(0x00, out probe) || probe != 0) return null;
            if (!t.TryGetValue(0x02, out probe) || probe != 0) return null;
            if (!t.TryGetValue(0x2A, out probe) || probe != 0) return null;
            if (!t.TryGetValue(0x28, out probe) || probe != 4) return null;
            if (!t.TryGetValue(unchecked((short)0xFE01), out probe) || probe != 0) return null;
            opcodeSizes = t;
            return t;
        }

        private static int SizeOf(OperandType ot)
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

        private static bool TryCountCalls(byte[] il, Module module, out Dictionary<string, int> counts,
                                          out int insnCount, out string err)
        {
            counts = new Dictionary<string, int>(StringComparer.Ordinal);
            insnCount = 0;
            err = null;
            Dictionary<short, int> sizes = OpcodeSizes();
            if (sizes == null) { err = "权威操作码表不可用或未通过自证"; return false; }
            int i = 0;
            while (i < il.Length)
            {
                int key;
                byte b = il[i];
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "指令流在 0xFE 前缀处截断"; return false; }
                    key = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else
                {
                    key = b;
                    i += 1;
                }
                int nb;
                if (!sizes.TryGetValue((short)key, out nb)) { err = "未知操作码 0x" + key.ToString("X"); return false; }
                if (nb == -1)
                {
                    if (i + 4 > il.Length) { err = "switch 操作数截断"; return false; }
                    int n = BitConverter.ToInt32(il, i);
                    if (n < 0 || n > 65536) { err = "switch 分支数异常 " + n; return false; }
                    nb = 4 + 4 * n;
                }
                if (i + nb > il.Length) { err = "操作数越界（偏移 " + i + "）"; return false; }
                if (key == 0x28 || key == 0x6F || key == 0x73)
                {
                    int token = BitConverter.ToInt32(il, i);
                    string k;
                    try
                    {
                        MethodBase mb = module.ResolveMethod(token);
                        k = (mb == null || mb.DeclaringType == null) ? "UNRESOLVED" : mb.DeclaringType.Name + "::" + mb.Name;
                    }
                    catch (Exception e) {
                        Probe.ReportException(Slot, "G9187", e);
                        k = "UNRESOLVED";
                    }
                    int c;
                    counts.TryGetValue(k, out c);
                    counts[k] = c + 1;
                }
                i += nb;
                insnCount++;
            }
            return true;
        }

        private static string Expect(Dictionary<string, int> counts, string key, int want)
        {
            int got;
            if (!counts.TryGetValue(key, out got)) got = 0;
            if (got != want) return "G9187 IL 锚点失败：" + key + " 调用数=" + got + "，要求 " + want;
            return null;
        }

        public static void Clear() { hits = 0; bypass = 0; guardedFallbacks = 0; }

        public static string Report()
        {
            return "G9187 hits=" + hits + " bypass=" + bypass + " fallbacks=" + guardedFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
