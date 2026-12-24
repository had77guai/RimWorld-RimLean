

//
// 1.7 真 IL（由宿主程序集 Assembly-CSharp.dll 实读核对）：



// 因此把 DirtyCache 的首条 call 原地换成 InvalidateMissingParts：只把私有 cached 字段置 null，
// 保留已有 getter 的惰性重建路径；不删除指令、不改分支、不改其它失效链。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9281", "DirtyCache 缺件公共祖先 BFS 改为已有 getter 惰性重建", 2, HostGen.V17), HarmonyPatch]
    public static class G9281
    {
        public static ModuleState State;
        
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G9281.D7.3.missing-parts-cache-lazy.v1";

        
        public const string ContractDescription =
            "安全阀：本模块消除 DirtyCache 急切缺件公共祖先 BFS；" +
            "Transpiler 只把 DirtyCache 内唯一 CacheMissingPartsCommonAncestors call 原地替换为 InvalidateMissingParts，" +
            "后者把 cachedMissingPartsCommonAncestors 置 null，后续读取仍由原版 GetMissingPartsCommonAncestors 惰性重建。" +
            "1.7 真 IL 锚：DirtyCache codeSize=214/57 指令/Cache 调用×1；Getter codeSize=21/8 指令/Cache 调用×1；" +
            "Cache codeSize=187/66 指令。任一漂移、State.Blocked、匹配数!=1 或异常一律返回原始 IL（NOP 放行）。" +
            "helper 反射失效时回退原 Cache 调用；行为风险 MEDIUM（延迟私有可变 List 的重建时点），不改 RNG/存档/通知链。";

        private static Type tSet;
        private static MethodInfo mDirty, mCache, mGetter, mHelper;
        private static FieldInfo fCached;
        private static bool resolved;
        private static long rewrites, nops, calls, fallbacks, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mDirty == null ? new MethodBase[0] : new MethodBase[] { mDirty };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tSet = AccessTools.TypeByName("Verse.HediffSet");
                if (tSet == null) return;
                mDirty = AccessTools.Method(tSet, "DirtyCache", Type.EmptyTypes, null);
                mCache = AccessTools.Method(tSet, "CacheMissingPartsCommonAncestors", Type.EmptyTypes, null);
                mGetter = AccessTools.Method(tSet, "GetMissingPartsCommonAncestors", Type.EmptyTypes, null);
                fCached = AccessTools.Field(tSet, "cachedMissingPartsCommonAncestors");
                mHelper = AccessTools.Method(typeof(G9281), "InvalidateMissingParts", new Type[] { tSet }, null);
            }
            catch (Exception)
            {
                mDirty = null; mCache = null; mGetter = null; fCached = null; mHelper = null;
            }
        }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        
        //   （Harmony 规范化后可能为 Ldarg_S/Ldarg 加操作数 0），仅认 Ldarg_0 会静默 NOP。
        private static bool IsLdarg0(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode == OpCodes.Ldarg_0) return true;
            if (c.opcode == OpCodes.Ldarg_S || c.opcode == OpCodes.Ldarg)
            {
                object o = c.operand;
                if (o is int ix) return ix == 0;
                if (o is short sh) return sh == 0;
                if (o is byte by) return by == 0;
                if (o is ushort us) return us == 0;
            }
            return false;
        }

        // 栈效果与原 instance void Cache() 完全一致：[HediffSet] -> []。
        internal static void InvalidateMissingParts(HediffSet set)
        {
            calls++;
            if (set == null)
            {
                // 保留原版 null 行为；正常 IL 路径不会到这里。
                try { mCache.Invoke(set, null); }
                catch (TargetInvocationException e) { if (e.InnerException != null) throw e.InnerException; throw; }
                return;
            }
            if (fCached != null)
            {
                try
                {
                    fCached.SetValue(set, null);
                    return;
                }
                catch (Exception) { faults++; }
            }
            // 任何反射/形态异常都回退原版急切重建，绝不留下陈旧缓存。
            fallbacks++;
            try { mCache.Invoke(set, null); }
            catch (TargetInvocationException e) { if (e.InnerException != null) throw e.InnerException; throw; }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            //   new CodeInstruction(x) 拷贝 labels/blocks），只改工作副本 codes（IL.Copy(pristine)）；任一守卫/失败
            //   路径一律交回未改快照 pristine，禁止就地改写入参、禁止 catch 交回半改写流。
            List<CodeInstruction> pristine;
            try { pristine = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                var codes = IL.Copy(pristine);
                Resolve();
                if (Blocked() || mDirty == null || mCache == null || mHelper == null) { nops++; return pristine; }
                int hit = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Call) continue;
                    MethodBase mb = codes[i].operand as MethodBase;
                    if (mb == null || mb.Name != "CacheMissingPartsCommonAncestors") continue;
                    if (mb.DeclaringType == null || mb.DeclaringType.FullName != tSet.FullName) continue;
                    if (hit >= 0) { nops++; return pristine; }
                    hit = i;
                }
                if (hit < 0 || hit == 0 || !IsLdarg0(codes[hit - 1]))
                {
                    nops++;
                    return pristine;
                }
                // 修复要点：替换指令改为新建 CodeInstruction（拷贝构造复制 labels/blocks），只替换工作副本条目，
                //   指令数、label、分支目标、EH 全不变；入参指令对象从未被写。
                var replacement = new CodeInstruction(codes[hit]);
                replacement.opcode = OpCodes.Call;
                replacement.operand = mHelper;
                codes[hit] = replacement;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return pristine;
            }
        }

        public static void Clear() { rewrites = nops = calls = fallbacks = faults = 0; }

        public static string Diagnostics()
        {
            return "G9281 rewrites=" + rewrites + " nops=" + nops + " calls=" + calls +
                   " fallbacks=" + fallbacks + " faults=" + faults + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G9281 rewrites=" + rewrites + " nops=" + nops + " calls=" + calls +
                   " fallbacks=" + fallbacks + " faults=" + faults + " targets=" + Targets().Length;
        }

        // Validate 纯静态；复用工程既有 S062IlScan 的同路径 GetILAsByteArray 解码器。
        public static string Validate()
        {
            Resolve();
            if (tSet == null) return "G9281锚点失败：Verse.HediffSet 缺失";
            if (mDirty == null || mCache == null || mGetter == null || fCached == null || mHelper == null)
                return "G9281锚点失败：DirtyCache/Cache/Getter/cached 字段/helper 不全";
            if (mDirty.IsStatic || mDirty.ReturnType != typeof(void) || mDirty.GetParameters().Length != 0)
                return "G9281锚点失败：DirtyCache 不再是实例 void()";
            if (mCache.IsStatic || mCache.ReturnType != typeof(void) || mCache.GetParameters().Length != 0)
                return "G9281锚点失败：CacheMissingPartsCommonAncestors 不再是实例 void()";
            if (mGetter.IsStatic || mGetter.ReturnType != typeof(List<Hediff_MissingPart>) || mGetter.GetParameters().Length != 0)
                return "G9281锚点失败：Getter 签名漂移";
            if (fCached.FieldType != typeof(List<Hediff_MissingPart>))
                return "G9281锚点失败：cached 字段类型漂移";
            
            
            if (!mHelper.IsStatic || mHelper.ReturnType != typeof(void) || mHelper.GetParameters().Length != 1 ||
                mHelper.GetParameters()[0].ParameterType != tSet)
                return "G9281锚点失败：helper 签名漂移";
            // 硬断言：Ldarg_S+0 / Ldarg+0 规范化形态必须被 IsLdarg0 认出且 Ldarg_1 不得误认，
            //   回归到仅认 Ldarg_0 时在此 BLOCK，避免静默 NOP 假绿。
            if (!IsLdarg0(new CodeInstruction(OpCodes.Ldarg_S, (byte)0)) ||
                !IsLdarg0(new CodeInstruction(OpCodes.Ldarg, (ushort)0)) ||
                IsLdarg0(new CodeInstruction(OpCodes.Ldarg_1)))
                return "G9281锚点失败：ldarg.0 规范化形态判定回归";
            if (mDirty.Module == null || mDirty.Module.Name != "Assembly-CSharp.dll")
                return "G9281锚点失败：目标不在 Assembly-CSharp.dll";
            if (S062IlScan.OpcodeTableEntries < 200) return "G9281锚点失败：IL 解码器未就绪";
            if (S062IlScan.CodeSize(mDirty) != 214 || S062IlScan.CountInstructions(mDirty) != 57)
                return "G9281锚点失败：DirtyCache codeSize/指令数漂移";
            if (S062IlScan.CodeSize(mCache) != 187 || S062IlScan.CountInstructions(mCache) != 66)
                return "G9281锚点失败：Cache codeSize/指令数漂移";
            if (S062IlScan.CodeSize(mGetter) != 21 || S062IlScan.CountInstructions(mGetter) != 8)
                return "G9281锚点失败：Getter codeSize/指令数漂移";
            if (S062IlScan.CountCall(mDirty, "CacheMissingPartsCommonAncestors", "HediffSet") != 1)
                return "G9281锚点失败：DirtyCache 内 Cache 调用数不是1";
            if (S062IlScan.CountCall(mGetter, "CacheMissingPartsCommonAncestors", "HediffSet") != 1)
                return "G9281锚点失败：Getter 内 Cache 调用数不是1";
            if (AccessTools.Method(tSet, "DirtyCache_G9281_Fabricated", Type.EmptyTypes, null) != null ||
                AccessTools.Method(tSet, "CacheMissingPartsCommonAncestors_G9281_Fabricated", Type.EmptyTypes, null) != null)
                return "G9281负对照失败：伪造方法竟存在";
            return null;
        }
    }
}
// ── manifest 尾注（统一接线；本文件不改正式清单）────────────────────────
// Id: G9281
// ContractId: G9281.D7.3.missing-parts-cache-lazy.v1
// Bind: RimLean.G9281.Bind(ModuleState)
// Targets: RimLean.G9281.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G9281.Transpiler
//   -> 唯一 call CacheMissingPartsCommonAncestors 原地改为 call InvalidateMissingParts(HediffSet)
//   -> 零 RemoveAt、零新增/删除指令、label/分支/EH 不变；锚点!=1/异常 => 原始 IL
// Helper: void InvalidateMissingParts(HediffSet)
//   -> cachedMissingPartsCommonAncestors=null；反射失败 => 回退原 Cache 调用
// Validate: DirtyCache/Cache/Getter 签名+codeSize+指令数+调用数+cached 类型+负对照；纯静态
// RuntimeGate: State 非 Active/Blocked/匹配失败/异常 => NOP 放行
// BehaviorRisk: MEDIUM（私有可变 List 的重建时点延迟；正常 getter 消费顺序不变）


// Evidence: 宿主程序集 1.7 实读（HediffSet 相关方法 IL 结构）
// Clear: RimLean.G9281.Clear()
