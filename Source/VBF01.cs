using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // VBF01 · 可选原版缺陷修复（默认关闭）：
    //   RimWorld.CreepJoinerUtility::GetRandom<T>
    //
    // 原版缺陷：黑名单剔除循环以临时候选表 temp 的下标 num 去调用原始定义表 defs 的
    //   RemoveAt(num)。temp 是由 defs 筛出的子序列，二者下标并不对齐：
    //   · 被黑名单命中的定义仍留在 temp 中，应排除的定义仍可能被选中；
    //   · 从 defs 删除的是另一个错位元素，静态定义池被永久污染。
    //
    // 修复方式：转译层仅替换该定点删除的靶列表——前导 ldarg.0(defs) 改为 ldsfld(temp)，
    //   被调方法改写为 List<ICreepJoinerDef>.RemoveAt(int32)。候选筛选谓词、随机抽取
    //   与空表回退路径一字不动。
    //
    // 本模块默认关闭，需在设置页手动勾选；锚点不符或转译异常时原样回退原版 IL。
    // 注意：开启后行为与原版存在可见差异，这正是缺陷修复本身，不属于严格行为等价优化。
    // 挂载形态：泛型方法定义本身不能被本后端直接打补丁，本模块按四个实际派生类型
    //   （CreepJoinerAggressiveDef / CreepJoinerBenefitDef / CreepJoinerDownsideDef /
    //   CreepJoinerRejectionDef）构造闭合泛型实例逐靶挂载；锚点校验仍对照泛型定义体。
    [LeanModule("VBF01", "可选原版缺陷修复：蠕潮加入者抽取黑名单剔除错靶（默认关闭）", 0, HostGen.V17), HarmonyPatch]
    public static class VBF01
    {
        public static ModuleState State;
        private const int Slot = 901;
        public const string ContractId = "VBF01.CJ.getrandom-blacklist-removeat-target.v1";
        public const string ContractDescription =
            "改什么：蠕潮加入者抽取流程里，黑名单剔除循环以临时候选表的下标去调用原始定义表的删除，" +
            "应排除的定义仍留在候选中，同时静态定义表被错删另一个元素。\n" +
            "做法：本模块为可选修复、默认关闭，按四个实际派生类型的闭合泛型实例逐靶挂载，" +
            "在转译层仅把该定点删除的靶列表改为临时候选表，被调方法随之改写；" +
            "候选筛选、随机抽取与空表回退路径一字不动。\n" +
            "边界：开启后行为与原版存在可见差异，这正是缺陷修复本身；模块关闭时原生方法体不做任何改动。\n" +
            "安全阀：锚点（方法存在、静态、签名、方法体规模、关键调用计数）任一不符，或转译过程出现异常，" +
            "原样回退原版 IL。";

        private static MethodInfo targetMethod;
        private static FieldInfo tempField;
        private static long faults, rewrites, hits, fallbacks;
        // 故障原因拆分（与 faults 总计一一对应：每次 faults++ 必同点递增其一；
        //   其中挂载故障的原因直接复用 mountFaults 本身，不另设影子计数）：
        private static long faultCopy, faultNullInput, faultDuplicateSite, faultPredecessor,
            faultSiteNotFound, faultRemoveAtNull, faultCatch, faultUnpatch;

        private const int TargetCodeSize = 864;
        private const int TargetInsns = 274;

        // 全程序集实际调用的四个闭合实参类型（均继承 CreepJoinerBaseDef）。
        private static readonly string[] DerivedTypeNames =
        {
            "Verse.CreepJoinerAggressiveDef",
            "Verse.CreepJoinerBenefitDef",
            "Verse.CreepJoinerDownsideDef",
            "Verse.CreepJoinerRejectionDef"
        };
        private static MethodInfo[] closedTargets;
        private static long mounted, mountFaults;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
            {
                Type t = AccessTools.TypeByName("RimWorld.CreepJoinerUtility");
                if (t == null) return null;
                foreach (MethodInfo m in t.GetMethods())
                {
                    if (m.Name == "GetRandom" && m.IsGenericMethod) { targetMethod = m; break; }
                }
            }
            return targetMethod;
        }

        private static FieldInfo ResolveTemp()
        {
            if (tempField == null)
            {
                Type t = AccessTools.TypeByName("RimWorld.CreepJoinerUtility");
                if (t != null) tempField = AccessTools.Field(t, "temp");
            }
            return tempField;
        }

        // RemoveAt 站点的下标加载形态（ldloc 家族，短/长写法都接受）：
        private static bool IsLdloc(OpCode opcode)
        {
            return opcode == OpCodes.Ldloc || opcode == OpCodes.Ldloc_S
                || opcode == OpCodes.Ldloc_0 || opcode == OpCodes.Ldloc_1
                || opcode == OpCodes.Ldloc_2 || opcode == OpCodes.Ldloc_3;
        }

        private static MethodInfo[] ResolveClosedTargets()
        {
            if (closedTargets != null) return closedTargets;
            var list = new List<MethodInfo>();
            MethodInfo def = ResolveTarget();
            if (def != null)
            {
                foreach (string name in DerivedTypeNames)
                {
                    Type derived = AccessTools.TypeByName(name);
                    if (derived == null) continue;
                    MethodInfo closed;
                    try { closed = def.MakeGenericMethod(derived); }
                    catch (Exception e) { Probe.ReportException(Slot, "VBF01", e); closed = null; }
                    if (closed != null && !closed.ContainsGenericParameters) list.Add(closed);
                }
            }
            closedTargets = list.ToArray();
            return closedTargets;
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo[] closed = ResolveClosedTargets();
            return closed.Length == 0 ? new MethodBase[0] : closed;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "VBF01要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "VBF01宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "VBF01目标方法缺失：CreepJoinerUtility::GetRandom<T>";
            if (!t.IsStatic) return "VBF01锚点失败：目标变成了实例方法";
            if (!t.IsGenericMethod) return "VBF01锚点失败：目标不是泛型方法";
            if (!t.ReturnType.IsGenericParameter) return "VBF01锚点失败：返回类型漂移";

            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 4) return "VBF01锚点失败：形参个数漂移";
            if (!ps[0].ParameterType.IsGenericType || ps[0].ParameterType.GetGenericTypeDefinition() != typeof(List<>))
                return "VBF01锚点失败：defs 形参类型漂移";
            if (ps[1].ParameterType != typeof(float)) return "VBF01锚点失败：combatPoints 形参类型漂移";
            if (ps[2].ParameterType != typeof(List<CreepJoinerBaseDef>)) return "VBF01锚点失败：requires 形参类型漂移";
            if (ps[3].ParameterType != typeof(List<CreepJoinerBaseDef>)) return "VBF01锚点失败：exclude 形参类型漂移";

            FieldInfo f = ResolveTemp();
            if (f == null) return "VBF01锚点失败：静态候选表 temp 字段缺失";
            if (!f.IsStatic) return "VBF01锚点失败：temp 不应为实例字段";
            Type ft = f.FieldType;
            if (!ft.IsGenericType
                || ft.GetGenericTypeDefinition() != typeof(List<>)
                || ft.GetGenericArguments().Length != 1
                || ft.GetGenericArguments()[0] != typeof(ICreepJoinerDef))
                return "VBF01锚点失败：temp 字段类型=" + ft.FullName;

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize) return "VBF01锚点失败：codeSize=" + cs + "，要求" + TargetCodeSize;
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != TargetInsns) return "VBF01锚点失败：指令数=" + nIns + "，要求" + TargetInsns;

            int nRemove = S062IlScan.CountCall(t, "RemoveAt", null);
            // 宿主实读锚点读法（CreepJoinerUtility.GetRandom<T> 定义体，dnfile 单方法 token dump 与运行时 S062 计数双镜一致）：
            //   requires 两处 Contains 为 List<CreepJoinerBaseDef>.Contains 实例调用（callvirt）；exclude 一处为 Enumerable.Contains 扩展调用（call，MethodSpec）——因实参 temp[num] 类型为 ICreepJoinerDef，List<CreepJoinerBaseDef>.Contains 不适用。故真值 List=2、Enumerable=1（合计 Contains=3），非三处皆 List。
            int nContains = S062IlScan.CountCall(t, "Contains", "List");
            int nContainsEnum = S062IlScan.CountCall(t, "Contains", "Enumerable");
            int nRand = S062IlScan.CountCall(t, "RandomElementByWeight", "GenCollection");
            if (nRemove < 0 || nContains < 0 || nContainsEnum < 0 || nRand < 0)
                return "VBF01锚点失败：方法体不可读（IL解码失败）";
            if (nRemove != 1) return "VBF01锚点失败：RemoveAt 命中数=" + nRemove + "，要求1";
            if (nContains != 2) return "VBF01锚点失败：List.Contains 命中数=" + nContains + "，要求2";
            if (nContainsEnum != 1) return "VBF01锚点失败：Enumerable.Contains 命中数=" + nContainsEnum + "，要求1（exclude 站点）";
            if (nRand != 3) return "VBF01锚点失败：RandomElementByWeight 命中数=" + nRand + "，要求3";

            // 闭合实例靶：四个实际派生类型须可解析，且能构造不含泛型形参的方法实例。
            foreach (string name in DerivedTypeNames)
            {
                Type derived = AccessTools.TypeByName(name);
                if (derived == null) return "VBF01锚点失败：派生类型缺失：" + name;
                MethodInfo closed;
                try { closed = t.MakeGenericMethod(derived); }
                catch (Exception ex) { return "VBF01锚点失败：" + name + " 闭合实例构造失败：" + ex.GetType().Name; }
                if (closed == null || closed.ContainsGenericParameters) return "VBF01锚点失败：" + name + " 闭合实例无效";
            }
            return null;
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException("harmony");
            MethodBase[] targets = Targets();
            if (targets.Length == 0) throw new MissingMethodException("VBF01 闭合实例靶缺失");
            HarmonyMethod transpiler = new HarmonyMethod(typeof(VBF01), nameof(Transpile));
            // 全有全无（TB-572）：任一闭合靶挂载失败，先把已挂上的靶逆序 Unpatch 干净，
            //   再整体抛出交 Gate 拒收——不再带着半套补丁运行（旧逻辑单靶跳过会长期留下
            //   「部分闭合类型已改、其余仍走原版错删」的隐蔽半截状态）。
            var patched = new List<MethodBase>();
            for (int ti = 0; ti < targets.Length; ti++)
            {
                MethodBase target = targets[ti];
                try
                {
                    harmony.Patch(target, transpiler: transpiler);
                    patched.Add(target);
                    mounted++;
                }
                catch (Exception e)
                {
                    Probe.ReportException(Slot, "VBF01", e);
                    mountFaults++;
                    faults++;
                    for (int i = patched.Count - 1; i >= 0; i--)
                    {
                        try { harmony.Unpatch(patched[i], HarmonyPatchType.Transpiler, harmony.Id); mounted--; }
                        catch (Exception ue)
                        {
                            Probe.ReportException(Slot, "VBF01", ue);
                            faultUnpatch++;
                            faults++;
                        }
                    }
                    throw new InvalidOperationException(
                        "VBF01 闭合靶挂载失败（全有全无）：第 " + (ti + 1) + "/" + targets.Length +
                        " 个靶挂载异常，已逆序卸载先前 " + patched.Count + " 个靶，整体交 Gate 拒收", e);
                }
            }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; faultCopy++; fallbacks++; Probe.ReportException(Slot, "VBF01", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                MethodInfo t = ResolveTarget();
                FieldInfo f = ResolveTemp();
                if (t == null || f == null || generator == null) { faults++; faultNullInput++; fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return backup; }

                // 定位唯一 RemoveAt 站点。宿主实测栈形（1.7 定义体）：ldarg.0（defs 参数）
                //   在前两条、ldloc（下标 num）在前一条、callvirt RemoveAt 在站点本身。
                //   （旧代码误查「前一条必须是 ldarg.0」并替换前一条，宿主上恒不成立：
                //    每次转译都在此处静默回退、故障计数无声累积，模块实际从未生效。）
                int site = -1;
                for (int i = 0; i < src.Count; i++)
                {
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "RemoveAt") continue;
                    if (site >= 0) { faults++; faultDuplicateSite++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    if (i < 2 || src[i - 2].opcode != OpCodes.Ldarg_0 || !IsLdloc(src[i - 1].opcode))
                    { faults++; faultPredecessor++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                    site = i;
                }
                if (site < 0) { faults++; faultSiteNotFound++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                MethodInfo removeAt = typeof(List<ICreepJoinerDef>).GetMethod("RemoveAt", new Type[] { typeof(int) });
                if (removeAt == null) { faults++; faultRemoveAtNull++; fallbacks++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                // 站点前两条的 ldarg.0（defs）替换为 ldsfld temp，下标 ldloc 原样保留；
                //   标签与异常块随新指令迁移，被调方法改写为 List<ICreepJoinerDef>.RemoveAt(int)。
                CodeInstruction loadTemp = new CodeInstruction(OpCodes.Ldsfld, f);
                IL.MoveMeta(src[site - 2], loadTemp);
                src[site - 2] = loadTemp;
                src[site].opcode = OpCodes.Callvirt;
                src[site].operand = removeAt;

                rewrites++;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return src;
            }
            catch (Exception e)
            {
                faults++; faultCatch++; fallbacks++;
                Probe.ReportException(Slot, "VBF01", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        public static void Clear()
        {
            faults = rewrites = hits = fallbacks = 0;
            faultCopy = faultNullInput = faultDuplicateSite = faultPredecessor = 0;
            faultSiteNotFound = faultRemoveAtNull = faultCatch = faultUnpatch = 0;
            mounted = mountFaults = 0;
            targetMethod = null;
            tempField = null;
            closedTargets = null;
        }

        public static string Report()
        {
            return "VBF01 闭合靶挂载=" + mounted + " 命中=" + hits + " 回退=" + fallbacks + " 故障=" + faults + " 转译=" + rewrites;
        }

        public static string Diagnostics()
        {
            return "VBF01 黑名单剔除修复闭合靶挂载=" + mounted + "｜命中=" + hits + "｜回退原生=" + fallbacks +
                   "｜故障=" + faults + "｜转译次数=" + rewrites + "｜挂载故障=" + mountFaults +
                   "｜故障原因(拷贝失败/空输入/重复站点/前导栈形不符/站点未找到/目标方法缺失/转译异常/卸载失败)=" +
                   faultCopy + "/" + faultNullInput + "/" + faultDuplicateSite + "/" + faultPredecessor + "/" +
                   faultSiteNotFound + "/" + faultRemoveAtNull + "/" + faultCatch + "/" + faultUnpatch;
        }

        public static string Stats()
        {
            return "faults=" + faults + " rewrites=" + rewrites + " hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
