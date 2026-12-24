using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // Defect, located by IL dump of the live game assembly (not guessed):
    
    
    
    
    //   slot (values[len-1] == 0), not by how many samples were written.
    //   Effective meaning of the original method:
    
    
    //   Two failure modes follow directly from that shape:
    //     (a) zero samples -> 0/0 = NaN (fresh instance, and again right after
    
    //     (b) whenever the value sitting in the last slot happens to be 0 the
    //         method takes the warm-up branch and divides by lastValueIndex,
    //         which after the ring wraps is NOT the number of valid samples.
    //
    
    // The count lives in a ConditionalWeakTable keyed by the instance (a
    // runtime type cannot gain a new instance field). `lastValueIndex` alone
    // cannot serve here: AddValue sets it to (lastValueIndex + 1) % Length, so
    // after the ring wraps it cannot tell "nothing written yet" from "wrapped
    // once and cycling again" - both are 0.
    // Only the warm-up decision is replaced. The accumulation loop, the 720-slot
    // buffer and the AddValue write pattern are untouched.
    //
    // Behaviour, original -> transpiled:
    //   before warm-up completed : original returns NaN at loc1 == 0 and a
    //     partial mean divided by lastValueIndex afterwards; transpiled returns
    //     the partial mean of the samples actually written, and 0 when no
    //     sample has been written (never NaN).
    //   after warm-up completed  : identical by construction - loc1 is the
    //     buffer length in both, so divisor and summed range match.
    //
    // Rollback: Targets() lists all three methods we touch, so Gate.Release
    // (Core.cs:3710-3711) unpatches every one of them and the original IL comes
    // back. Turning the module off is a full rollback.
    [LeanModule("R35", "TPS moving-average warmup predicate", 2)]
    public static class R35
    {
        public static ModuleState State;
        public const string ContractId = "R35.contract.v1";
        public const string ContractDescription = "TPS 平滑均值的预热判定修正：让移动平均在样本未满窗时给出正确读数（行为改变，默认关闭，需明示同意）。";
        public static void Bind(ModuleState s) { State = s; }
        // ★ 特敏探针计量轴：Slot = manifest 行号 56（编译期常量，不触达 ModuleProbe 静态构造）。
        //   既有私有助手方法原名 Slot 与常量同名冲突，改名 CounterFor（定义+2 调用点，行为不变）。
        private const int Slot = 55;

        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        // Saturation cap: at ~60 AddValue calls per second this is centuries.
        // The clamp exists so the counter can never overflow.
        private const int TotalCap = 1000000000;

        private static FieldInfo valuesField, indexField;
        private static MethodInfo sampleCountMethod;
        private static bool fieldsReady;
        private static string fieldsError = "";

        
        
        // does no reflection at all.
        private sealed class Counter
        {
            public int Total;
            public float[] Values;
        }

        private static readonly ConditionalWeakTable<SimpleMovingAverage, Counter> Counters =
            new ConditionalWeakTable<SimpleMovingAverage, Counter>();

        public static long Patched, Transpiled, Rejected;

        public static MethodBase[] Targets()
        {
            // Every method we patch must appear here: Gate.Release unpatches
            // exactly this set, and that is what makes "module off == rollback"
            // true rather than partial.
            return new MethodBase[]
            {
                AccessTools.Method(typeof(SimpleMovingAverage), "GetAverage", Type.EmptyTypes),
                AccessTools.Method(typeof(SimpleMovingAverage), "AddValue", new[] { typeof(float) }),
                AccessTools.Method(typeof(SimpleMovingAverage), "Reset", Type.EmptyTypes)
            };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "R35 requires G0 contract policy v2";
            if (Gate.HostGeneration != HostGen.V17) return "R35 host binary not verified";
            return Prepare();
        }

        private static string Prepare()
        {
            if (fieldsReady) return null;
            if (fieldsError.Length != 0) return fieldsError;
            Type t = typeof(SimpleMovingAverage);
            valuesField = AccessTools.Field(t, "values");
            indexField = AccessTools.Field(t, "lastValueIndex");
            if (valuesField == null) { fieldsError = "R35 SimpleMovingAverage.values field not found"; return fieldsError; }
            if (indexField == null) { fieldsError = "R35 SimpleMovingAverage.lastValueIndex field not found"; return fieldsError; }
            if (!valuesField.IsInitOnly) { fieldsError = "R35 values field is not readonly; shape changed"; return fieldsError; }
            if (valuesField.FieldType != typeof(float[])) { fieldsError = "R35 values field is not float[]"; return fieldsError; }
            if (indexField.FieldType != typeof(int)) { fieldsError = "R35 lastValueIndex field is not int"; return fieldsError; }

            // ---- 唯一性断言（2026-10-11 加固：⛔ 防御性加固，非缺陷修复）----
            // R35 本来就「按名取、取不到即 fail-closed」，写法正确、没有按类型兜底 ⇒ 本模块无现存缺陷。
            // 实测事实（ReflectionOnlyLoadFrom 读 Assembly-CSharp.dll）：Verse.SimpleMovingAverage
            
            
            // 加断言的作用：一旦该类型将来长出第二个 float[] 或第二个 int 字段，
            //   按名取到的那个虽然名字仍对，但 Transpiler 用 `indexField`/`valuesField` 做的
            
            // ⚠ 比较一律用 .Equals（成员相等）；⛔ 不用 ReferenceEquals —— 后者是运行时缓存细节、
            //   后者在 netfx 4.x 上实测恰为 true，但那不是契约；.Equals 才是契约正确且可移植的比较。
            string ambig = UniqueByType(t, valuesField, typeof(float[]));
            if (ambig != null) { fieldsError = "R35 values field: " + ambig; return fieldsError; }
            ambig = UniqueByType(t, indexField, typeof(int));
            if (ambig != null) { fieldsError = "R35 lastValueIndex field: " + ambig; return fieldsError; }

            sampleCountMethod = AccessTools.Method(typeof(R35), "SampleCount", new[] { typeof(SimpleMovingAverage) });
            if (sampleCountMethod == null) { fieldsError = "R35 SampleCount helper not found"; return fieldsError; }
            fieldsReady = true;
            return null;
        }

        // 返回 null = 通过；非 null = fail-closed 原因。断言体与 M09.cs 同形。
        private static string UniqueByType(Type t, FieldInfo resolved, Type wanted)
        {
            int shapeCount = 0;
            bool resolvedInShape = false;
            FieldInfo[] all = t.GetFields(AnyInstance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].FieldType != wanted) continue;
                shapeCount++;
                if (all[i].Equals(resolved)) resolvedInShape = true;
            }
            if (resolved == null) return "field not found";
            if (shapeCount > 1) return "ambiguous: " + shapeCount + " members of type " + wanted.Name + " on " + t.FullName;
            if (shapeCount < 1) return "shape empty: no member of type " + wanted.Name + " on " + t.FullName;
            if (!resolvedInShape) return "resolved field is not the unique member of type " + wanted.Name;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            string error = Prepare();
            if (error != null) throw new MissingMemberException(error);
            MethodBase[] targets = Targets();
            for (int i = 0; i < targets.Length; i++)
                if (targets[i] == null) throw new MissingMethodException("R35 target " + i + " missing");
            harmony.Patch(targets[0], transpiler: new HarmonyMethod(typeof(R35), nameof(Transpiler)));
            harmony.Patch(targets[1], prefix: new HarmonyMethod(typeof(R35), nameof(PrefixAddValue)));
            harmony.Patch(targets[2], postfix: new HarmonyMethod(typeof(R35), nameof(PostfixReset)));
            Patched++;
        }

        // ---- transpiler ---------------------------------------------------
        
        
        
        
        
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            if (instructions == null) throw new ArgumentNullException("instructions");
            
            //   本模块的 Targets() 还含 AddValue / Reset（生产安装时它们只挂 Prefix/Postfix，不挂转译器），
            //   但通用探针会把同一份转译器套到全部靶上 ⇒ 转译器必须**认靶**：
            //   不是 GetAverage ⇒ 原样放行（不改写、不抛），绝不误改 AddValue/Reset 的 IL。
            if (original == null) return instructions;
            MethodInfo targetGetAverage = AccessTools.Method(typeof(SimpleMovingAverage), "GetAverage", Type.EmptyTypes);
            if (targetGetAverage == null || !original.Equals(targetGetAverage)) return instructions;
            
            //   本模块的 sampleCountMethod 只在 Prepare() 里赋值，而 Prepare() 只由 Validate()/Install() 调用；
            //   Validate() 在「宿主哈希闸」不通过时**提前 return**（本机实测逐字："R35 host binary not verified"）
            //   ⇒ Prepare() 从未执行 ⇒ sampleCountMethod 恒为 null；
            //   而转译器照样把 null 塞进 `new CodeInstruction(OpCodes.Call, sampleCountMethod)`
            
            //   修法：转译器**自己**解析 helper（Prepare() 只做反射解析、不含宿主哈希闸），
            //     解析不到 ⇒ fail-closed 抛异常（绝不发那条 call），**绝不发射 null operand 的 call**。
            string prepError = Prepare();
            if (prepError != null)
            {
                Rejected++;
                throw new InvalidOperationException("R35: " + prepError);
            }
            if (sampleCountMethod == null)
            {
                Rejected++;
                throw new InvalidOperationException("R35: SampleCount helper 解析不到，拒绝发射 null operand 的 call");
            }
            List<CodeInstruction> list = new List<CodeInstruction>(instructions);
            int store = -1;
            for (int i = 0; i < list.Count; i++)
                if (list[i].opcode == OpCodes.Stloc_1) { store = i; break; }
            if (store < 0) { Rejected++; throw new InvalidOperationException("R35: no stloc.1 found in GetAverage"); }

            int start = -1;
            for (int i = 0; i < store; i++)
                if (IsLoadValues(list[i])) { start = i - 1; break; }
            if (start < 0) { Rejected++; throw new InvalidOperationException("R35: no ldfld values found before stloc.1"); }
            if (list[start].opcode != OpCodes.Ldarg_0)
            { Rejected++; throw new InvalidOperationException("R35: expected ldarg.0 before ldfld values"); }

            // Fail closed: only proceed when the range really is the window we
            // measured. A shape drift must Block the module, not patch blind.
            bool sawElement = false, sawCompare = false;
            for (int i = start; i <= store; i++)
            {
                if (list[i].opcode == OpCodes.Ldelem_R4) sawElement = true;
                if (list[i].opcode == OpCodes.Beq || list[i].opcode == OpCodes.Beq_S) sawCompare = true;
            }
            if (!sawElement || !sawCompare)
            { Rejected++; throw new InvalidOperationException("R35: window shape drifted (ldelem.r4/beq missing)"); }

            // 收集被移除区间上的分支标签并随替换序列迁移到首条指令；区间若携带异常处理块
            // 边界，则锚点形状已被第三方改写 ⇒ fail-closed 抛错不放行。
            List<Label> movedLabels = null;
            for (int i = start; i <= store; i++)
            {
                if (list[i].blocks != null && list[i].blocks.Count > 0)
                { Rejected++; throw new InvalidOperationException("R35: removed range carries exception blocks"); }
                if (list[i].labels != null && list[i].labels.Count > 0)
                {
                    if (movedLabels == null) movedLabels = new List<Label>();
                    movedLabels.AddRange(list[i].labels);
                }
            }

            list.RemoveRange(start, store - start + 1);
            var replacement = new List<CodeInstruction>
            {
                
                // 症状（本机挂载探针 step4 实测）：挂载本身抛
                //   InvalidProgramException: Common Language Runtime detected an invalid program.
                //   TOP: RuntimeHelpers.CompileMethod(...)  —— 即 IL 被 JIT 拒绝，不是 Harmony 拒绝。
                
                
                //   而 `SampleCount(SimpleMovingAverage)` 要的是 SimpleMovingAverage
                //   ⇒ **栈上类型不匹配** ⇒ CLR 验签失败（栈深本身是对的，所以只看深度看不出来）。
                
                
                
                
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, sampleCountMethod),
                new CodeInstruction(OpCodes.Stloc_1)
            };
            if (movedLabels != null && movedLabels.Count > 0)
            {
                if (replacement[0].labels == null) replacement[0].labels = new List<Label>();
                replacement[0].labels.AddRange(movedLabels);
            }
            list.InsertRange(start, replacement);
            Transpiled++;
            return list;
        }

        private static bool IsLoadValues(CodeInstruction ci)
        {
            if (ci.opcode != OpCodes.Ldfld) return false;
            FieldInfo f = ci.operand as FieldInfo;
            return f != null && f.Name == "values";
        }

        // ---- replacement helper, called from the transpiled body ----------
        private static int SampleCount(SimpleMovingAverage instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (instance == null) { if (meter) ModuleProbe.Fallback(Slot); return 0; }
            Counter c = CounterFor(instance);
            if (c == null) { if (meter) ModuleProbe.Miss(Slot); return 0; }
            float[] values = c.Values;
            if (values == null) { if (meter) ModuleProbe.Miss(Slot); return 0; }
            int length = values.Length;
            int total = c.Total;
            if (total < 0) total = 0;
            int n = total < length ? total : length;
            // The divisor must never be 0: the original returns 0/0 = NaN when
            // no sample has been written (fresh instance, and again right after
            // Reset), and that NaN then persists through the caller's EMA.
            // With a cleared buffer, summing one slot and dividing by one is
            // exactly 0, which is the honest "no samples yet" reading.
            
            if (n < 1) n = 1;
            if (meter) ModuleProbe.Hit(Slot);
            return n;
        }

        private static Counter CounterFor(SimpleMovingAverage instance)
        {
            Counter c;
            if (Counters.TryGetValue(instance, out c)) return c;
            c = Counters.GetOrCreateValue(instance);
            c.Values = valuesField.GetValue(instance) as float[];
            return c;
        }

        private static void PrefixAddValue(SimpleMovingAverage __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null || !fieldsReady) { if (meter) ModuleProbe.Fallback(Slot); return; }
            Counter c = CounterFor(__instance);
            if (c.Values == null) c.Values = valuesField.GetValue(__instance) as float[];
            if (c.Total < TotalCap) c.Total++;
            if (meter) ModuleProbe.Hit(Slot);
        }

        private static void PostfixReset(SimpleMovingAverage __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            Counter c;
            if (Counters.TryGetValue(__instance, out c)) { c.Total = 0; if (meter) ModuleProbe.Hit(Slot); }
            else if (meter) ModuleProbe.Miss(Slot);
        }

        public static string Report()
        {
            return "R35 已挂=" + Patched + "｜已转译=" + Transpiled + "｜已拒绝=" + Rejected + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "R35 patched=" + Patched + " transpiled=" + Transpiled + " rejected=" + Rejected
                + (fieldsReady ? "" : " prepare=" + fieldsError);
        }
    }
}