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
    // S1_P093 · G9194 · Tier 1
    // 靶：Assembly-CSharp::RimWorld.GenStep_GeothermalVents::Generate(Verse.Map,Verse.GenStepParams)
    
    //       DoPlaceRandomFloraAt / .ctor，Generate 只有一个重载）
    //
    
    //   · 挂载形态：实例方法（mdStatic=False）、返回 void、2 个形参，形参名逐字 map / parms
    //     （签名 20 02 01 12 8a64 11 85c0：hasthis、2 参、void、Verse.Map、Verse.GenStepParams）。
    
    
    //         call   ModsConfig::get_OdysseyActive
    
    
    //     也就是说「没有奥德赛内容」时整个方法什么都不做，直接返回。
    
    
    //     → 逐喷口 RadialCellsAround 嵌套循环（每个格子 ThingAt / 距离 / SimpleCurve.Evaluate /
    //     Rand.Chance / DoPlaceRandomFloraAt）→ 末尾 geothermalVents.Clear()。
    //
    
    
    
    //      每次调用并不新建委托；MaxBy 每次调用只多一个装箱枚举器。
    //   2. 占大头的成本是喷口 × 辐射格子的嵌套循环，其中 Rand.Chance 的调用次数与顺序
    //      直接决定后续随机流，任何重排/跳过都会改变生成结果 ⇒ 属必要语义工作，不可消除。
    //   3. 方法体内 call 基类虚方法，Prefix 若要整体接管必须先非虚调用基实现；从外部类型
    
    //   ⇒ 唯一可证明、且不改变任何结果的优化是：OdysseyActive 为假时整段早退（原版本就在第一条
    
    
    //
    // 严格等价性：OdysseyActive 为真时本模块一律放行（行为与未安装完全一致）；为假时原版本就在
    
    //   不抛异常；本模块任何异常一律 return true 回落原生执行。
    // ============================================================================
    [LeanModule("G9194", "无奥德赛内容时地热喷口散布整段早退", 1, HostGen.V17)]
    public static class G9194
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(598)，四槽打点见Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 597;

        public const string ContractId = "G9194.VC-W13R-MAP_GEN_RECT_CLUSTER_LINQ.odyssey-off-early-exit.v1";

        public const string ContractDescription =
            "改什么：地图生成步骤 RimWorld.GenStep_GeothermalVents::Generate(Map, GenStepParams) 的入口。"
            + "该方法第一条指令就是读 ModsConfig.OdysseyActive，为假时原版立刻返回、什么都不做。"
            + "\n好处：省掉这一次静态 bool 读取之后注定空转的整段调用（含一次虚方法入口分派），"
            + "在不含奥德赛内容的整局游戏里，每次地图生成都命中。"
            + "\n代价与边界：OdysseyActive 为真时本模块只多一次同一静态字段的读取与一次分支，随后原封不动交给原版；"
            + "不改变任何生成结果、随机数消耗、地图状态或存档内容。"
            + "\n安全网：模块未启用 / 宿主代际不符 / 锚点不符时整模块不挂载；Prefix 内任何异常 return true 回落原生执行。";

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
            Type t = typeof(GenStep_GeothermalVents);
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
                targetsFault = "RimWorld.GenStep_GeothermalVents 上找不到名为 Generate 的方法";
            else if (exact != 1)
                targetsFault = "按精确形参签名 (Map, GenStepParams) 匹配到 " + exact + " 个 Generate，要求恰好 1";
            else
                targetMethod = hit;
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
            MethodInfo pre = typeof(G9194).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9194 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9194 目标方法缺失：" + (targetsFault == null
                    ? "RimWorld.GenStep_GeothermalVents::Generate(Map, GenStepParams) 解析失败" : targetsFault);
            if (targetMethod.IsStatic)
                return "G9194 锚点失败：目标方法是静态的（当前宿主实读为实例方法），拒绝安装";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9194 锚点失败：目标不是 MethodInfo";
            if (mi.ReturnType != typeof(void))
                return "G9194 锚点失败：返回类型非 void";

            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(Map) || ps[1].ParameterType != typeof(GenStepParams))
                return "G9194 锚点失败：形参签名不符（要求 Verse.Map,Verse.GenStepParams）";
            if (ps[0].Name != "map" || ps[1].Name != "parms")
                return "G9194 锚点失败：形参名漂移（" + ps[0].Name + "," + ps[1].Name + "）";

            MethodInfo pre = typeof(G9194).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9194 Prefix 方法签名异常";

            List<string> keys;
            string err;
            if (!TryReadInstructionKeys(mi, out keys, out err))
                return "G9194 IL 解码失败：" + err;
            if (keys.Count < 3)
                return "G9194 IL 锚点失败：指令数=" + keys.Count + "，不足 3 条";

            
            
            if (keys[0] != "call:ModsConfig::get_OdysseyActive")
                return "G9194 IL 锚点失败：入口首条指令不是 call ModsConfig::get_OdysseyActive（实为 " + keys[0] + "）";
            if (keys[1] != "brtrue.s" && keys[1] != "brtrue")
                return "G9194 IL 锚点失败：入口第二条不是 brtrue（实为 " + keys[1] + "）";
            if (keys[2] != "ret")
                return "G9194 IL 锚点失败：入口第三条不是 ret（实为 " + keys[2] + "）";
            int odyssey = 0;
            for (int i = 0; i < keys.Count; i++)
                if (keys[i] == "call:ModsConfig::get_OdysseyActive") odyssey++;
            if (odyssey != 1)
                return "G9194 IL 锚点失败：ModsConfig::get_OdysseyActive 调用数=" + odyssey + "，要求恰好 1";

            return CheckPrefixBinding(pre);
        }

        // 形参名机械闸（形参名对不上 ⇒ 补丁静默挂 0 个）：
        // 补丁框架对普通形参只按名字绑定、没有位置回退，名字/类型任一不符都会静默不挂而 Validate 仍 PASS。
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
                        return "G9194 绑定失败：Prefix 形参 " + n + " 类型=" + p.ParameterType.Name
                               + " 与宿主形参类型=" + host[j].ParameterType.Name + " 不符（按名绑定不会回退到位置）";
                }
                if (!found) return "G9194 绑定失败：Prefix 形参 " + n + " 在宿主形参里没有同名项";
            }
            return null;
        }

        // 只在原版「什么都不做」时早退。判据逐条对齐 1.7 宿主 IL：入口读 OdysseyActive，
        
        private static bool Prefix(Map map, GenStepParams parms)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (ModsConfig.OdysseyActive) { bypass++; if (meter) ModuleProbe.Miss(Slot); return true; }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9194", e);
                guardedFallbacks++;
                return true;
            }
        }

        // ------------------------------------------------------------------
        // IL 结构核验：用运行时权威 OpCodes 表（反射 System.Reflection.Emit.OpCodes）定操作数宽度，
        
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
                        Probe.ReportException(Slot, "G9194", e);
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
            return "G9194 hits=" + hits + " bypass=" + bypass + " fallbacks=" + guardedFallbacks;
        }
    }
}
