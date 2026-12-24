using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    // 该类型全方法只把 texture 作为颜色 RT/帧集 atlas 使用，不读取 depthBuffer；构造参数 24 改为 0。
    [LeanModule("G8742", "PawnTextureAtlas颜色RT移除未使用的24位深度缓冲", 2, HostGen.V17), HarmonyPatch]
    public static class G8742
    {
        public static ModuleState State;
        public const string ContractId = "G8742.D8.6.pawn-atlas-zero-depth.v1";
        public const string ContractDescription =
            "本模块消除点名的每张PawnTextureAtlas约8MB冗余深度缓冲：1.7构造真IL在IL/IL连续压入2048、...，IL压入24，随后new RenderTexture(width,height,depth,format)。\n" +
            "Transpiler只把这一处ldc.i4.s 24替换为无参int helper调用；helper在Gate.CanUse为真时返回0，否则返回24，因此模块停用/Blocked时自动恢复原版深度。其余尺寸、format、256帧组与网格构造一字不动。\n" +
            "安全阀：Validate核对构造器393字节归一化IL指纹（Gate.TryComputeNormalizedIlSha16）及 IL 中 2048/24/0/0/newobj 的精确字节锚；RenderTexture构造签名或PawnTextureAtlas.texture字段类型漂移即拒绝挂载。Transpiler唯一匹配失败/异常即原样指令流NOP放行，绝不半改写。\n" +
            "覆盖边界：完整覆盖本条24位深度缓冲；不改变的图集数量/回收策略。无新增缓存、集合或时间窗。";

        // 1.7.5041 实测归一化指纹（Gate.TryComputeNormalizedIlSha16）。
        
        private const string NormCtor = "de30f503c4b01fda";
        private const int OriginalDepth = 24;
        private static ConstructorInfo target;
        private static ConstructorInfo renderTextureCtor;
        private static MethodInfo depthHelper;
        private static long rewrites, noops, faults;
        // ★ RimLean 探针：Slot=清单行号(499)，在 AtlasDepth helper 的真实分支记录。
        private const int Slot = 498;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            target = AccessTools.Constructor(typeof(PawnTextureAtlas), new Type[0]);
            return target == null ? new MethodBase[0] : new MethodBase[] { target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G8742要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G8742仅在1.7宿主验证";
            MethodBase[] targets = Targets();
            if (targets.Length != 1 || target == null) return "G8742 PawnTextureAtlas无参构造器缺失";
            Type rt = AccessTools.TypeByName("UnityEngine.RenderTexture");
            Type format = AccessTools.TypeByName("UnityEngine.RenderTextureFormat");
            if (rt == null || format == null) return "G8742 Unity RenderTexture类型面缺失";
            
            //   RenderTexture(int,int,int,RenderTextureFormat,int)（方法体实读 135 条
            
            //   此前按 4 参解析 ⇒ 与宿主调用永不相等 ⇒ transpiler 恒 NOP（rewrites=0/noops=1，
            
            renderTextureCtor = AccessTools.Constructor(rt, new Type[] { typeof(int), typeof(int), typeof(int), format, typeof(int) });
            if (renderTextureCtor == null) return "G8742 RenderTexture(int,int,int,format,int)构造器缺失";
            FieldInfo texture = AccessTools.Field(typeof(PawnTextureAtlas), "texture");
            if (texture == null || texture.FieldType != rt) return "G8742 PawnTextureAtlas.texture字段类型异常";
            depthHelper = AccessTools.Method(typeof(G8742), "AtlasDepth", new Type[0]);
            if (depthHelper == null || depthHelper.ReturnType != typeof(int) || !depthHelper.IsStatic)
                return "G8742 AtlasDepth helper缺失";

            byte[] il;
            try { il = target.GetMethodBody().GetILAsByteArray(); }
            catch (Exception e) { return "G8742构造器IL不可读：" + Gate.Desc(e); }
            if (il == null || il.Length != 393) return "G8742构造器IL长度=" + (il == null ? -1 : il.Length) + "，要求393";
            int normCodeSize;
            string normSha16;
            string normErr;
            if (!Gate.TryComputeNormalizedIlSha16(target, out normCodeSize, out normSha16, out normErr))
                return "G8742构造器归一化IL指纹不可用：" + (normErr ?? "unknown");
            if (normCodeSize != 393)
                return "G8742构造器codeSize=" + normCodeSize + "，要求393";
            if (!string.Equals(normSha16, NormCtor, StringComparison.OrdinalIgnoreCase))
                return "G8742构造器归一化IL指纹漂移：" + normSha16 + "，要求" + NormCtor;
            // 真实字节：02 20 00 08 00 00 20 00 08 00 00 1F 18 16 16 73 <RenderTexture..ctor>
            if (il[28] != 0x02 || il[29] != 0x20 || BitConverter.ToInt32(il, 30) != 2048 ||
                il[34] != 0x20 || BitConverter.ToInt32(il, 35) != 2048 ||
                il[39] != 0x1F || il[40] != OriginalDepth || il[41] != 0x16 || il[42] != 0x16 || il[43] != 0x73)
                return "G8742构造器2048/2048/24深度参数字节锚漂移";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes;
            List<CodeInstruction> backup;
            try
            {
                
                // backup 是改写前未改副本，catch 一律返回它，绝不回流已就地改写的共享对象。
                codes = IL.Copy(instructions);
                backup = IL.Copy(codes);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G8742", e); noops++; return instructions; }
            try
            {
                int match = -1;
                for (int i = 0; i + 6 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldarg_0 || codes[i + 1].opcode != OpCodes.Ldc_I4 ||
                        Convert.ToInt32(codes[i + 1].operand) != 2048 ||
                        codes[i + 2].opcode != OpCodes.Ldc_I4 || Convert.ToInt32(codes[i + 2].operand) != 2048 ||
                        codes[i + 3].opcode != OpCodes.Ldc_I4_S || Convert.ToInt32(codes[i + 3].operand) != OriginalDepth ||
                        codes[i + 4].opcode != OpCodes.Ldc_I4_0 || codes[i + 5].opcode != OpCodes.Ldc_I4_0 ||
                        codes[i + 6].opcode != OpCodes.Newobj || !CtorIs(codes[i + 6], renderTextureCtor))
                        continue;
                    if (match >= 0) { noops++; return codes; }
                    match = i + 3;
                }
                if (match < 0 || depthHelper == null) { noops++; return codes; }
                CodeInstruction depth = codes[match];
                depth.opcode = OpCodes.Call;
                depth.operand = depthHelper;
                rewrites++;
                return codes;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G8742", e);
                faults++;
                noops++;
                return backup;   // D0修：返回改写前未改副本（codes 若已写入一笔不得回流）
            }
        }

        // Harmony 的 CodeInstruction.operand 与本模块解析出的 ConstructorInfo 可能不是同一实例
        // （跨程序集副本/符号重解析），引用相等判据恒假（表现为零改写 NOP）；改按
        // 「声明类型全名+逐参类型全名」判定同一构造器，与 G9580 的 CalleeIs 同一判定标准。
        private static bool CtorIs(CodeInstruction c, ConstructorInfo want)
        {
            if (c == null || want == null) return false;
            if (!(c.operand is ConstructorInfo got)) return false;
            Type d1 = got.DeclaringType, d2 = want.DeclaringType;
            if (d1 == null || d2 == null || d1.FullName != d2.FullName) return false;
            ParameterInfo[] p1 = got.GetParameters(), p2 = want.GetParameters();
            if (p1.Length != p2.Length) return false;
            for (int i = 0; i < p1.Length; i++)
            {
                string f1 = p1[i].ParameterType.FullName, f2 = p2[i].ParameterType.FullName;
                if (!string.Equals(f1 ?? p1[i].ParameterType.Name, f2 ?? p2[i].ParameterType.Name, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        // 运行时降级门：停用/Blocked/State未绑定均恢复原版24位深度。
        private static int AtlasDepth()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                bool use = Gate.CanUse(State);
                if (meter) { if (use) ModuleProbe.Hit(Slot); else ModuleProbe.Fallback(Slot); }
                return use ? 0 : OriginalDepth;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G8742", e); return OriginalDepth; }
        }

        public static void Clear() { rewrites = noops = faults = 0; }

        public static string Diagnostics()
        {
            return "G8742 深度参数改写=" + rewrites + "｜NOP放行=" + noops + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G8742 深度参数改写=" + rewrites + "｜NOP放行=" + noops + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

    }
}

// MANIFEST-TO-APPEND（统一登记，本模块不修改现有源码）：
// new ManifestRow("G8742", typeof(G8742), nameof(G8742.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8742.Bind"),
// ModuleProbe.ManifestRows: N -> N+1。


