using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 1.7 实读 IL：CreateModClasses 85 条指令 / 261 B。
    [LeanModule("G8921", "CreateModClasses 用 Assembly→ModContentPack 首命中索引替代三重线性扫描", 2, HostGen.V17)]
    public static class G8921
    {
        public static ModuleState State;
        public const string ContractId = "G8921.D12.1.modclass-host-index.v1";
        public const string ContractDescription =
            "改什么：启动创建各个 Mod 类时，原实现对每个类都从模组列表头到尾找哪个包加载了它的程序集。\n" +
            "本模块在进入 CreateModClasses 时按原 runningMods 顺序建一次 Assembly→ModContentPack 索引，同程序集只保留首个包；方法结束或异常时清空。\n" +
            "好处：K 个 Mod 类的宿主定位由 O(K×M×A) 降为建表 O(M×A)+K 次字典查询；Mod 构造器与反射枚举顺序不变。\n" +
            "覆盖边界：仅部分覆盖；GetMod(Type) 的线性回退、Mod 子类反射枚举和 Activator 成本均未消除。\n" +
            "安全：1.7 的 85 条/... B 与唯一 runningMods→Where→FirstOrDefault 锚点必须同时成立；索引构建失败时 helper 逐字回退原扫描，任何 IL 漂移均 NOP 放行并停用；改写为原地零删除替换，输出流分支 label 未全绑定同样停用。";

        private static MethodBase target;
        private static MethodInfo helper;
        private static FieldInfo runningModsField, assembliesField, loadedAssembliesField;
        private static Dictionary<Assembly, ModContentPack> hostMap;
        private static long builds, lookups, faults;
        // ★ 运行探针：Slot=501，在 FindHost helper 的真实分支处计数。
        private const int Slot = 501;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear() { hostMap = null; builds = lookups = faults = 0; }
        public static string Diagnostics() { return "G8921 建表=" + builds + "｜查询=" + lookups + "｜故障=" + faults; }

        public static string Report()
        {
            return "G8921 建表=" + builds + "｜查询=" + lookups + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static MethodBase[] Targets()
        {
            target = AccessTools.Method(typeof(LoadedModManager), "CreateModClasses");
            return target == null ? new MethodBase[0] : new MethodBase[] { target };
        }
        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (targets == null || targets.Length == 0) return;
            MethodBase t = targets[0];
            if (t == null) return;
            MethodInfo pre = AccessTools.Method(typeof(G8921), "BuildIndex");
            MethodInfo fin = AccessTools.Method(typeof(G8921), "ClearIndex");
            MethodInfo tr = AccessTools.Method(typeof(G8921), "Transpiler");
            if (pre != null && fin != null && tr != null)
                harmony.Patch(t, prefix: new HarmonyMethod(pre), finalizer: new HarmonyMethod(fin), transpiler: new HarmonyMethod(tr));
        }

        private static void BuildIndex()
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                Dictionary<Assembly, ModContentPack> map = new Dictionary<Assembly, ModContentPack>();
                IEnumerable<ModContentPack> mods = runningModsField.GetValue(null) as IEnumerable<ModContentPack>;
                if (mods == null) throw new ArgumentNullException("runningMods");
                foreach (ModContentPack pack in mods)
                {
                    if (pack == null) throw new NullReferenceException();
                    ModAssemblyHandler handler = assembliesField.GetValue(pack) as ModAssemblyHandler;
                    if (handler == null) throw new NullReferenceException();
                    IEnumerable<Assembly> loaded = loadedAssembliesField.GetValue(handler) as IEnumerable<Assembly>;
                    if (loaded == null) throw new NullReferenceException();
                    foreach (Assembly asm in loaded)
                        if (asm != null && !map.ContainsKey(asm)) map.Add(asm, pack); // FirstOrDefault：首个包胜出
                }
                hostMap = map; builds++;
            }
            catch (Exception e) { hostMap = null; faults++; Gate.Block(State, "G8921 建索引/" + Gate.Desc(e)); }
        }

        private static Exception ClearIndex(Exception __exception)
        {
            hostMap = null;
            return __exception;
        }

        public static ModContentPack FindHost(Type type)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            lookups++;
            Assembly asm = type.Assembly;
            Dictionary<Assembly, ModContentPack> map = hostMap;
            if (map != null)
            {
                ModContentPack pack;
                if (map.TryGetValue(asm, out pack)) { if (meter) ModuleProbe.Hit(Slot); return pack; }
                if (meter) ModuleProbe.Miss(Slot);
                return null;
            }
            // 运行时降级：保持 Where(...).FirstOrDefault() 的逐个比较与首命中语义。
            if (meter) ModuleProbe.Fallback(Slot);
            try
            {
                IEnumerable<ModContentPack> mods = runningModsField.GetValue(null) as IEnumerable<ModContentPack>;
                if (mods == null) throw new ArgumentNullException("runningMods");
                foreach (ModContentPack pack in mods)
                {
                    if (pack == null) throw new NullReferenceException();
                    ModAssemblyHandler handler = assembliesField.GetValue(pack) as ModAssemblyHandler;
                    if (handler == null) throw new NullReferenceException();
                    IEnumerable<Assembly> loaded = loadedAssembliesField.GetValue(handler) as IEnumerable<Assembly>;
                    if (loaded != null)
                        foreach (Assembly a in loaded)
                            if (a == asm) return pack;
                    else throw new NullReferenceException();
                }
            }
            catch (Exception e) { faults++; Gate.Block(State, "G8921 原扫描回退/" + Gate.Desc(e)); throw; }
            return null;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G8921要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G8921只在1.7取证";
            MethodBase[] targets = Targets();
            if (targets == null || targets.Length == 0) return "G8921 CreateModClasses 缺失";
            MethodBase t = targets[0];
            if (t == null) return "G8921 CreateModClasses 缺失";
            runningModsField = AccessTools.Field(typeof(LoadedModManager), "runningMods");
            assembliesField = AccessTools.Field(typeof(ModContentPack), "assemblies");
            loadedAssembliesField = AccessTools.Field(typeof(ModAssemblyHandler), "loadedAssemblies");
            helper = AccessTools.Method(typeof(G8921), "FindHost", new[] { typeof(Type) });
            if (runningModsField == null || assembliesField == null || loadedAssembliesField == null || helper == null)
                return "G8921 宿主列表/程序集字段或 helper 缺失";
            if (!runningModsField.IsStatic || assembliesField.IsStatic || loadedAssembliesField.IsStatic) return "G8921 字段 static 形状漂移";
            byte[] il = t.GetMethodBody().GetILAsByteArray();
            if (il == null || il.Length != 261) return "G8921 codeSize=" + (il == null ? -1 : il.Length) + "，要求261";
            int tok = runningModsField.MetadataToken;
            byte[] anchor = new byte[] { 0x7e, (byte)tok, (byte)(tok >> 8), (byte)(tok >> 16), (byte)(tok >> 24), 0x07, 0xfe, 0x06 };
            if (CountRaw(il, anchor) != 1) return "G8921 runningMods→ldloc.1→ldftn 锚点数≠1";
            return null;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            // 改写前备份流：标签校验失败与 catch 一律返回备份，禁止返回已改写 body。
            List<CodeInstruction> backup = IL.Copy(body);
            if (State != null && State.Blocked) return backup;
            try
            {
                if (helper == null) { Gate.Block(State, "G8921 helper 缺失"); return backup; }
                int hits = 0, at = -1;
                for (int i = 0; i + 6 < body.Count; i++)
                {
                    if (!IsField(body[i], "runningMods") || body[i + 1].opcode != OpCodes.Ldloc_1
                        || body[i + 2].opcode != OpCodes.Ldftn || body[i + 3].opcode != OpCodes.Newobj
                        || !IsEnumerableCall(body[i + 4], "Where", 2) || !IsEnumerableCall(body[i + 5], "FirstOrDefault", 1)) continue;
                    hits++; at = i;
                }
                if (hits != 1 || at < 0) { faults++; Gate.Block(State, "G8921 运行时宿主扫描锚点数=" + hits); return backup; }
                MethodInfo lambda = body[at + 2].operand as MethodInfo;
                FieldInfo typeField = lambda == null ? null : AccessTools.Field(lambda.DeclaringType, "type");
                if (typeField == null) { faults++; Gate.Block(State, "G8921 闭包 type 字段缺失"); return backup; }
                
                
                // 改为零删除、零新增、零 Label/异常块改动：只改 opcode/operand，
                // label 与异常块随指令对象原位保留（IL.Copy 的拷贝构造已带 labels/blocks）。
                CodeInstruction head = body[at];          
                head.opcode = OpCodes.Ldloc_1; head.operand = null;
                CodeInstruction mid = body[at + 1];       
                mid.opcode = OpCodes.Ldfld; mid.operand = typeField;
                CodeInstruction tail = body[at + 2];      
                tail.opcode = OpCodes.Call; tail.operand = helper;
                for (int k = at + 3; k <= at + 5; k++) { body[k].opcode = OpCodes.Nop; body[k].operand = null; }
                
                if (!AllBranchLabelsBound(body)) { faults++; Gate.Block(State, "G8921 输出流分支 label 未绑定"); return backup; }
                return body;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G8921 改写异常/" + Gate.Desc(e)); return backup; }
        }

        // 输出流 label 绑定校验：每条分支目标的 Label 必须出现在某条指令的 labels 集合里。
        private static bool AllBranchLabelsBound(List<CodeInstruction> body)
        {
            var bound = new HashSet<Label>();
            foreach (CodeInstruction ci in body)
                if (ci.labels != null) foreach (Label l in ci.labels) bound.Add(l);
            foreach (CodeInstruction ci in body)
            {
                if (ci.operand == null) continue;
                if (ci.opcode.OperandType == OperandType.ShortInlineBrTarget ||
                    ci.opcode.OperandType == OperandType.InlineBrTarget)
                { if (!bound.Contains((Label)ci.operand)) return false; }
                else if (ci.opcode.OperandType == OperandType.InlineSwitch)
                { foreach (Label l in (Label[])ci.operand) if (!bound.Contains(l)) return false; }
            }
            return true;
        }

        private static bool IsField(CodeInstruction c, string name)
        {
            FieldInfo f = c.operand as FieldInfo;
            return c.opcode == OpCodes.Ldsfld && f != null && f.Name == name && f.DeclaringType == typeof(LoadedModManager);
        }
        private static bool IsEnumerableCall(CodeInstruction c, string name, int argc)
        {
            if (c.opcode != OpCodes.Call) return false;
            MethodInfo m = c.operand as MethodInfo;
            return m != null && m.Name == name && m.DeclaringType != null && m.DeclaringType.FullName == "System.Linq.Enumerable"
                && m.GetParameters().Length == argc;
        }
        private static int CountRaw(byte[] data, byte[] pat)
        {
            int n = 0;
            for (int i = 0; i + pat.Length <= data.Length; i++)
            {
                int j = 0; while (j < pat.Length && data[i + j] == pat[j]) j++;
                if (j == pat.Length) n++;
            }
            return n;
        }
    }
}

