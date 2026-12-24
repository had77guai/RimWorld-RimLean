using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("R12", "原输入组件类型关系共用", 2), HarmonyPatch]
    public static class R12
    {
        public static ModuleState State;
        public const string ContractId = "R12.A0.runtime-type-pair.v1";
        public const string ContractDescription = "改什么：游戏判断「某类型是否兼容某组件」时，本模块把这一对类型的判断结果记下来（上限 8192 对，另加一个最近一次的槽），再次问到同一对就直接取结果。\n好处：同一对类型被反复问到时，省掉原版的类型关系判断。\n代价：查表本身也有开销；本机早期实测记录过开启后反而更慢的情况，所以默认关闭，开启属于实验，没效果是正常结果。\n安全：缓存里没有就当场按原版算，结果与原版一致；不是标准运行时类型的一律直接走原版；出异常自动停用。";
        public const int MaxPairs = 8192;
        private static readonly Type RuntimeTypeClass = typeof(ThingComp).GetType();
        private struct Pair : IEquatable<Pair>
        {
            public Type Target, Source;
            public bool Equals(Pair other) { return ReferenceEquals(Target, other.Target) && ReferenceEquals(Source, other.Source); }
            public override bool Equals(object other) { return other is Pair && Equals((Pair)other); }
            public override int GetHashCode()
            { return unchecked(RuntimeHelpers.GetHashCode(Target) * 397 ^ RuntimeHelpers.GetHashCode(Source)); }
        }
        private static readonly Dictionary<Pair, bool> Values = new Dictionary<Pair, bool>();
        private static Pair last;
        private static bool hasLast, lastValue;
        private static long lastHits, tableHits, originalCalls;
        public static void Bind(ModuleState state) { State = state; }
        public static MethodBase[] Targets()
        { return new MethodBase[] { AccessTools.Method(typeof(ThingDef), "HasAssignableCompFrom", new[] { typeof(Type) }) }; }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static MethodBase[] Watches()
        {
            var methods = new List<MethodBase> {
                typeof(Type).GetMethod("IsAssignableFrom", new[] { typeof(Type) }),
                RuntimeTypeClass.GetMethod("IsAssignableFrom", new[] { typeof(Type) }),
                AccessTools.PropertyGetter(typeof(Type), "UnderlyingSystemType"),
                AccessTools.PropertyGetter(RuntimeTypeClass, "UnderlyingSystemType") };
            methods.AddRange(typeof(RuntimeTypeHandle).GetMethods(AccessTools.all)
                .Where(m => m.Name == "CanCastTo" || m.Name == "type_is_assignable_from"));
            if (methods.Any(m => m == null)) throw new MissingMethodException("R12 RuntimeType读取链缺失");
            return methods.Distinct().ToArray();
        }
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R12要求G0合同政策v2";
            if (RuntimeTypeClass == null || !typeof(Thing).IsAssignableFrom(typeof(ThingWithComps)) ||
                typeof(ThingWithComps).IsAssignableFrom(typeof(Thing)))
                return "R12运行时类型继承语义验证失败";
            if (Targets()[0] == null) return "R12原HasAssignableCompFrom签名缺失";
            return null;
        }
        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // ★ S2-2·B3-A 计量轴。Slot = manifest 行号 39（R12），从 ModuleProbe.Manifest[] 顺序实数得出。
        //   执行路径 = 替换体 Assignable（Transpiler 把 IsAssignableFrom 调用点重定向到这里）。
        private const int Slot = 39;

        public static bool Assignable(Type target, Type source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (ReferenceEquals(target, null) || ReferenceEquals(source, null) || target.GetType() != RuntimeTypeClass || source.GetType() != RuntimeTypeClass ||
                !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return target.IsAssignableFrom(source); }
            int revision = Gate.ContractRevision;
            var pair = new Pair { Target = target, Source = source };
            bool value;
            if (hasLast && last.Equals(pair) && Current(revision))
            { if (meter) ModuleProbe.Hit(Slot); lastHits++; State.Hits++; return lastValue; }
            try
            {
                if (Values.TryGetValue(pair, out value) && Current(revision))
                {
                    if (meter) ModuleProbe.Hit(Slot);   // 关系表命中（与「末次命中」同一命中面）
                    last = pair; lastValue = value; hasLast = true;
                    tableHits++; State.Hits++; return value;
                }
            }
            catch (Exception e) { if (meter) ModuleProbe.Fallback(Slot); Gate.Block(State, "R12类型关系表退出/" + Gate.Desc(e)); }
            // 原虚方法执行一次，原异常不能被缓存维护catch吞掉。
            value = target.IsAssignableFrom(source); originalCalls++;
            if (Current(revision))
            {
                if (meter) ModuleProbe.Miss(Slot);      // 算了并登记 = 本模块的未命中面
                try
                {
                    if (Values.Count < MaxPairs) Values[pair] = value;
                    last = pair; lastValue = value; hasLast = true; State.Misses++;
                }
                catch (Exception e) { Gate.Block(State, "R12关系登记失败/" + Gate.Desc(e)); }
            }
            else if (meter) ModuleProbe.Fallback(Slot);  // 算出结果但合同已变 ⇒ 不得登记
            return value;
        }
        public static void Clear()
        { hasLast = false; last = default(Pair); lastValue = false; Values.Clear(); }
        public static string Diagnostics()
        { return "R12 pairs=" + Values.Count + " last-hit=" + lastHits + " table-hit=" + tableHits + " original=" + originalCalls; }
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            MethodInfo original = typeof(Type).GetMethod("IsAssignableFrom", new[] { typeof(Type) });
            var found = body.Where(c => IL.Calls(c, original)).ToArray();
            if (found.Length != 1)
            {
                // 锚点不唯一 ⇒ 整单放弃：原样放行并停用本模块，不在宿主体内留下半改写
                Gate.Block(State, "R12锚点IsAssignableFrom调用数=" + found.Length + "，要求1，原样放行");
                return IL.Copy(instructions);
            }
            IL.Redirect(found[0], AccessTools.Method(typeof(R12), nameof(Assignable)));
            return body;
        }

        public static string Report()
        {
            return "R12 pairs=" + Values.Count + " last-hit=" + lastHits + " table-hit=" + tableHits + " original=" + originalCalls + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
