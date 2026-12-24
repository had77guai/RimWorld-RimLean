using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    
    [LeanModule("G8741", "GraphicRequest.renderQueue哈希消除固定int装箱", 2, HostGen.V17), HarmonyPatch]
    public static class G8741
    {
        public static ModuleState State;
        public const string ContractId = "G8741.D8.6.graphicrequest-renderqueue-no-box.v1";
        public const string ContractDescription =
            "本模块消除点名的固定int装箱：GraphicRequest.GetHashCode对renderQueue调用Gen.HashCombine<int>，该IL先box !!0再取哈希。\n" +
            "Prefix逐字复刻11层哈希链，仅把renderQueue那一层换成Gen.HashCombineStruct<int>；1.7真IL证明两者对非null int使用同一GetHashCode值与同一长整型混合公式，HashCombineStruct只多struct约束去掉装箱，因此哈希逐位等价。path==null时仍就地写BaseContent.BadTexPath，保留原副作用。\n" +
            "安全阀：Validate核对GetHashCode、HashCombine、HashCombineStruct三方法1.7真IL SHA256与签名；漂移即拒绝挂载。Gate.CanUse为假或补丁体异常一律return true跑原版并Block，不缓存、不新增集合、不改变Equals或字典键。\n" +
            "覆盖边界：完整覆盖本条固定一次int装箱；不声称消除的其它全字段重哈希成本。无时间窗、节奏门或计数门。";

        private const string ShaGetHashCode = "4cfdb4610167697e0b8d7e0d0688718ce7b1d5d4c6be54f5b52d0ab662fd41f1";
        private const string ShaHashCombine = "09e40c25a5120466cd5ed6f396da3a3c6d3fe919ec521493afe02a426f6edc90";
        private const string ShaHashCombineStruct = "43b82245d29b5fd12192a0c7314837892735ac7b470972b9c6ff4d0a81d0222a";
        private static MethodInfo target;
        private static long calls, faults, bypassed;
        // ★ RimLean 探针（Prefix 早退型）：Slot=清单行号(498)，四槽的真实分支见 Prefix。
        private const int Slot = 497;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            target = AccessTools.Method(typeof(GraphicRequest), "GetHashCode", new Type[0]);
            return target == null ? new MethodBase[0] : new MethodBase[] { target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G8741要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G8741仅在1.7宿主验证";
            MethodBase[] targets = Targets();
            if (targets.Length != 1 || target == null || target.IsStatic || target.ReturnType != typeof(int))
                return "G8741 GraphicRequest.GetHashCode签名异常";
            string why = CheckHash(target, ShaGetHashCode, "GraphicRequest.GetHashCode");
            if (why != null) return why;
            // 泛型方法不能按 object 实参解析；按名称与泛型参数数定位，再由IL哈希确认真实定义。
            MethodInfo combine = FindGenHash("HashCombine");
            MethodInfo combineStruct = FindGenHash("HashCombineStruct");
            if (combine == null || combineStruct == null) return "G8741 Gen哈希方法缺失";
            why = CheckHash(combine, ShaHashCombine, "Gen.HashCombine");
            if (why != null) return why;
            why = CheckHash(combineStruct, ShaHashCombineStruct, "Gen.HashCombineStruct");
            if (why != null) return why;
            return null;
        }

        private static MethodInfo FindGenHash(string name)
        {
            foreach (MethodInfo mi in typeof(Gen).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (mi.Name != name || !mi.IsGenericMethodDefinition || mi.GetGenericArguments().Length != 1) continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == typeof(int)) return mi;
            }
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(ref GraphicRequest __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance.path == null) __instance.path = BaseContent.BadTexPath;
                int hash = 0;
                hash = Gen.HashCombine(hash, __instance.graphicClass);
                hash = Gen.HashCombine(hash, __instance.path);
                hash = Gen.HashCombine(hash, __instance.texture);
                hash = Gen.HashCombine(hash, __instance.maskPath);
                hash = Gen.HashCombine(hash, __instance.shader);
                hash = Gen.HashCombineStruct(hash, __instance.drawSize);
                hash = Gen.HashCombineStruct(hash, __instance.color);
                hash = Gen.HashCombineStruct(hash, __instance.colorTwo);
                hash = Gen.HashCombine(hash, __instance.graphicData);
                hash = Gen.HashCombineStruct(hash, __instance.renderQueue);
                hash = Gen.HashCombine(hash, __instance.shaderParameters);
                __result = hash;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G8741.renderQueue无装箱哈希/" + Gate.Desc(e));
                return true;
            }
        }

        public static void Clear() { calls = faults = bypassed = 0; }

        public static string Diagnostics()
        {
            return "G8741 哈希调用=" + calls + "｜门放行=" + bypassed + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G8741 调用=" + calls + "｜门放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        private static string CheckHash(MethodBase method, string expected, string tag)
        {
            if (method == null) return "G8741 " + tag + "缺失";
            byte[] il;
            try { il = method.GetMethodBody().GetILAsByteArray(); }
            catch (Exception e) { return "G8741 " + tag + " IL不可读：" + Gate.Desc(e); }
            if (il == null) return "G8741 " + tag + " IL为空";
            using (SHA256 sha = SHA256.Create())
            {
                string got = ToHex(sha.ComputeHash(il));
                if (!string.Equals(got, expected, StringComparison.OrdinalIgnoreCase))
                    return "G8741 " + tag + " IL SHA256漂移：" + got + "，要求" + expected;
            }
            return null;
        }

        private static string ToHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}

// MANIFEST-TO-APPEND（统一登记，本模块不修改现有源码）：
// new ManifestRow("G8741", typeof(G8741), nameof(G8741.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8741.Bind"),
// ModuleProbe.ManifestRows: N -> N+1。

