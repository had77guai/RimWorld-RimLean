using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    
    
    
    //   每次取用时先 Clear()，ToString() 仍返回新字符串对象；深度不等于 1（重入）时一律退回 new StringBuilder()，
    //   与原生每次新建完全一致。
    [LeanModule("G9066", "选中单位检视字符串构建器复用", 1, HostGen.V17), HarmonyPatch]
    public static class G9066
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（702）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 701;
        public const string ContractId = "G9066.PawnInspectString.BuilderReuse.v1";
        public const string ContractDescription =
            "改什么：选中单位时，检视面板每帧都要把单位的整段说明文字从头拼一遍，每次都新建一个字符串缓冲、从空开始反复扩容。\n" +
            "好处：同一个线程上最外层的那一次调用改为复用一个已扩容好的缓冲（取用前清空），省掉每次调用的缓冲对象与多轮扩容拷贝；重入的内层调用仍各自新建，与原生一致。\n" +
            "代价：最外层调用结束后缓冲留在线程上备用（超过 4096 容量即丢弃重建），不保留任何游戏状态、不跨帧保留文字内容；本模块不改变任何输出文字。\n" +
            "安全网：只替换构造缓冲这一条指令，方法体其余指令与顺序完全不变；重入、异常、模块未启用时全部回落到原生 new StringBuilder；找不到唯一锚点则整段原样返回、模块零效果。";

        
        private const int ExpectedCodeSize = 2341;
        // 缓冲容量上限：超过即丢弃重建，避免异常巨大的检视串长期占住内存。
        private const int CapacityCap = 4096;
        private const int InitialCapacity = 256;

        [ThreadStatic] private static StringBuilder pooled;
        [ThreadStatic] private static int depth;

        private static long hits;
        private static long nested;
        private static long fallbacks;
        private static MethodInfo targetMethod;
        private static MethodInfo rentMethod;
        private static bool resolved;
        private static string targetsFault;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            rentMethod = typeof(G9066).GetMethod("RentBuilder", BindingFlags.Public | BindingFlags.Static);
            Type t = typeof(Pawn);
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                          | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            int sameName = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "GetInspectString") continue;
                sameName++;
                if (ms[i].GetParameters().Length != 0) continue;
                if (ms[i].ReturnType != typeof(string)) continue;
                hit = ms[i];
            }
            if (sameName != 1) targetsFault = "Verse.Pawn 上名为 GetInspectString 的方法数=" + sameName + "，要求恰好 1";
            else if (hit == null) targetsFault = "Verse.Pawn 上没有无参且返回 string 的 GetInspectString";
            else targetMethod = hit;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 记录进入深度：最外层调用 = 1。异常路径由 Finalizer 按 __state 原值还原，不会泄漏深度。
        [HarmonyPrefix]
        private static void Prefix(ref int __state)
        {
            __state = depth;
            depth = __state + 1;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, int __state)
        {
            depth = __state;
            return __exception;
        }

        
        public static StringBuilder RentBuilder()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (depth != 1) { nested++; if (meter) ModuleProbe.Fallback(Slot); return new StringBuilder(); }
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return new StringBuilder(); }
            if (pooled == null) { pooled = new StringBuilder(InitialCapacity); hits++; if (meter) ModuleProbe.Hit(Slot); return pooled; }
            if (pooled.Capacity > CapacityCap) pooled = new StringBuilder(InitialCapacity);
            else pooled.Clear();
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return pooled;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> source = IL.Copy(instructions);
            try
            {
                Resolve();
                if (rentMethod == null) return source;
                ConstructorInfo sbCtor = typeof(StringBuilder).GetConstructor(Type.EmptyTypes);
                if (sbCtor == null) return source;
                List<CodeInstruction> result = new List<CodeInstruction>(source.Count);
                int replaced = 0;
                for (int i = 0; i < source.Count; i++)
                {
                    CodeInstruction c = source[i];
                    if (c.opcode == OpCodes.Newobj && Equals(c.operand, sbCtor))
                    {
                        CodeInstruction n = new CodeInstruction(OpCodes.Call, rentMethod);
                        n.labels.AddRange(c.labels);
                        n.blocks.AddRange(c.blocks);
                        result.Add(n);
                        replaced++;
                        continue;
                    }
                    result.Add(c);
                }
                if (replaced != 1)
                {
                    fallbacks++;
                    return source;
                }
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9066", e);
                fallbacks++;
                return source;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9066 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9066 目标方法缺失：" + (targetsFault == null ? "Verse.Pawn::GetInspectString 解析失败" : targetsFault);
            if (targetMethod.IsStatic)
                return "G9066 锚点失败：Verse.Pawn::GetInspectString 不再是实例方法（当前宿主实测 IsStatic=false），拒绝安装";
            if (targetMethod.ReturnType != typeof(string) || targetMethod.GetParameters().Length != 0)
                return "G9066 锚点失败：GetInspectString 签名已变（要求无参、返回 string）";
            int codeSize;
            string normSha16, err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out normSha16, out err))
                return "G9066 IL 锚点检测异常：" + err;
            if (codeSize != ExpectedCodeSize)
                return "G9066 IL 锚点已漂移（codeSize=" + codeSize + "，预期 " + ExpectedCodeSize + "），已自动安全停用该模块";
            MethodBody body = targetMethod.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length != ExpectedCodeSize)
                return "G9066 IL 锚点失败：方法体字节长度与 codeSize 不一致";
            if (il[0] != 0x73)
                return "G9066 IL 锚点失败：首条指令不是 newobj（0x73），转译锚点无处安放";
            MethodBase first;
            try { first = targetMethod.Module.ResolveMethod(BitConverter.ToInt32(il, 1)); }
            catch (Exception ex) { return "G9066 IL 锚点失败：首条指令 token 解析异常 " + ex.GetType().Name; }
            ConstructorInfo sbCtor = typeof(StringBuilder).GetConstructor(Type.EmptyTypes);
            if (sbCtor == null || !Equals(first, sbCtor))
                return "G9066 IL 锚点失败：首条 newobj 不是 System.Text.StringBuilder::.ctor";
            if (rentMethod == null)
                return "G9066 取用方法缺失：RentBuilder";
            if (typeof(G9066).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9066 Prefix 方法签名异常";
            if (typeof(G9066).GetMethod("Finalizer", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9066 Finalizer 方法签名异常";
            if (typeof(G9066).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9066 Transpiler 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9066 hits=" + hits + " nested=" + nested + " fallbacks=" + fallbacks
                   + " depth=" + depth + " pooledCapacity=" + (pooled == null ? 0 : pooled.Capacity);
        }
    }
}
