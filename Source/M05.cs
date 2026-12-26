using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse.Sound;

namespace RimLean
{
    [LeanModule("M05", "音频单次查表", 2, HostGen.V17), HarmonyPatch]
    public static class M05
    {
        public static ModuleState State;
        public static void Bind(ModuleState s) { State = s; }
        public const string ContractId = "M05.can-play-now.v1";
        public const string ContractDescription = "改什么：音频目标 SoundSlotManager::CanPlayNow(string) 的方法体在调用点之前已把同一声音的既有值放进一个 float 局部变量，随后又用 Dictionary<string,float> 的 Item 索引器对同一个 key 做第二次完整查找；本模块把这唯一一处 Item 调用改指到替换体 Value，字典比较器为默认比较器时直接返回已取到的局部值、跳过第二次查找。\n好处：每次 CanPlayNow 调用省掉一次字典哈希查找（含字符串哈希与槽位比较）。无实测收益数字。\n代价：每次调用多一次比较器引用比较与方法跳转；跳过第二次查找成立的前提是两次读取之间字典内容不变，若两次读取之间有代码改了这张字典，替换体会返回第一次读到的旧值而原版会返回新值；非默认比较器的字典不参与本优化。\n安全网：Validate 硬核靶存在、参数 (string) 与返回 bool 不变、Item 锚点恰好 1 处、方法体局部变量恰为单个 float，任一不符返回 BLOCK 字符串停用本模块；模块未绑定、未激活或非主线程时替换体重新执行 dict[key] 走原版查找，字典比较器不是 EqualityComparer<string>.Default 时同样重新执行 dict[key]；Transpiler 锚点匹配数不为 1、Validate 不通过或替换体不可解析时 Block 本模块并返回未改动的原指令副本，异常不穿透宿主调用栈。";
        public static MethodBase[] Targets() { return new MethodBase[] {
            AccessTools.Method(typeof(SoundSlotManager), "CanPlayNow", new[] { typeof(string) }) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches() { return new MethodBase[] {
            AccessTools.Method(typeof(Dictionary<string, float>), "TryGetValue", new[] { typeof(string), typeof(float).MakeByRefType() }),
            AccessTools.PropertyGetter(typeof(Dictionary<string, float>), "Item"),
            AccessTools.PropertyGetter(typeof(Dictionary<string, float>), "Comparer"),
            AccessTools.PropertyGetter(typeof(Time), "realtimeSinceStartup") }; }
        public static string Validate()
        {
            
            MethodInfo target = AccessTools.Method(typeof(SoundSlotManager), "CanPlayNow", new[] { typeof(string) });
            if (target == null) return "BLOCK: SoundSlotManager::CanPlayNow(string) 未解析";
            ParameterInfo[] targetParams = target.GetParameters();
            if (targetParams.Length != 1 || targetParams[0].ParameterType != typeof(string) || target.ReturnType != typeof(bool))
                return "BLOCK: SoundSlotManager::CanPlayNow 签名漂移";
            MethodInfo itemGetter = AccessTools.PropertyGetter(typeof(Dictionary<string, float>), "Item");
            if (itemGetter == null) return "BLOCK: Dictionary<string,float>::Item 未解析";
            List<CodeInstruction> original;
            try { original = new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(target)); }
            catch (Exception ex) { return "BLOCK: CanPlayNow IL 读取失败: " + ex.GetType().Name; }
            int anchors = original.Count(c => IL.Calls(c, itemGetter));
            if (anchors != 1) return "BLOCK: CanPlayNow Item 锚点数=" + anchors + "，要求1";
            MethodBody methodBody = target.GetMethodBody();
            if (methodBody == null) return "BLOCK: CanPlayNow 方法体缺失";
            var locals = methodBody.LocalVariables;
            // 局部布局硬核约束（T11-A §5-C）：恰有 1 个局部变量、非 pinned、类型为 float。
            // 不满足时 BLOCK 串带 locals_count / locals_types / patch_owners 三字段供归因（正常路径零改变）。
            if (locals.Count == 1 && !locals[0].IsPinned && locals[0].LocalType == typeof(float)) return null;
            string localTypes = string.Join(";", locals.Select(l => l.LocalType == null ? "<null>" : l.LocalType.FullName));
            HarmonyLib.Patches patchInfo = Harmony.GetPatchInfo(target);
            string patchOwners = patchInfo == null || patchInfo.Owners == null
                ? "<null-patchinfo>"
                : string.Join(";", patchInfo.Owners);
            return "BLOCK: 音频局部float布局不符 locals_count=" + locals.Count + " locals_types=" + localTypes + " patch_owners=" + patchOwners;
        }
        public static string Report()
        {
            return "M05 音频单次查表" + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        //   Slot 是 **manifest 行号** 的编译期常量：没有静态初始化顺序问题，也不会
        //   在本类静态构造里触达 ModuleProbe（后者失败时会抛，自检未过就本不该计量）。
        //   行号会随 manifest 增删/重排漂移 —— 由 ModuleProbe.SelfCheck 的 SlotConsts
        //   逐条核对 Manifest[slot].Id，在**加载期**指名报错，不留静默错位。
        //   S2SlotsReady 门：ModuleProbe 静态构造失败时它恒 false ⇒ 计量轴整体静默停摆，
        
        private const int Slot = 4;
        public static float Value(Dictionary<string, float> dict, string key, float found)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);          // 活性见证：置于 guard 判断**之前**
            if (State == null || !State.Active || !Gate.MainThread)
            { if (meter) ModuleProbe.Fallback(Slot); return dict[key]; }
            if (!ReferenceEquals(dict.Comparer, EqualityComparer<string>.Default))
            { if (meter) ModuleProbe.Miss(Slot); return dict[key]; }
            if (meter) ModuleProbe.Hit(Slot);
            return found;
        }
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            // Validate 已改为返回 BLOCK 字符串不再抛异常，此处仍兜底防穿透。
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception ex)
            {
                Gate.Block(State, "M05 transpiler snapshot failed: " + ex.GetType().Name);
                return instructions;
            }
            try
            {
                var old = AccessTools.PropertyGetter(typeof(Dictionary<string, float>), "Item");
                if (old == null) { Gate.Block(State, "M05: Dictionary<string,float>::Item 未解析"); return IL.Copy(instructions); }
                var indices = Enumerable.Range(0, snapshot.Count).Where(i => IL.Calls(snapshot[i], old)).ToArray();
                if (!IL.One(State, indices.Length)) return snapshot;
                string validation = Validate();
                if (validation != null) { Gate.Block(State, validation); return IL.Copy(instructions); }
                var replacement = AccessTools.Method(typeof(M05), nameof(Value));
                if (replacement == null) { Gate.Block(State, "M05.Value 未解析"); return IL.Copy(instructions); }
                int index = indices[0];
                // Validate 已硬核约束：唯一非 pinned 局部变量就是索引 0，故这里沿用 Ldloc_0（不依赖其它硬编码局部索引）。
                var load = new CodeInstruction(OpCodes.Ldloc_0);
                load.labels.AddRange(snapshot[index].labels); snapshot[index].labels.Clear();
                load.blocks.AddRange(snapshot[index].blocks); snapshot[index].blocks.Clear();
                IL.Redirect(snapshot[index], replacement);
                snapshot.Insert(index, load);
                return snapshot;
            }
            catch (Exception ex)
            {
                Gate.Block(State, "M05 transpiler failed: " + ex.GetType().Name);
                return IL.Copy(instructions);
            }
        }
    }
}
