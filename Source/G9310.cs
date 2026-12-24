// ============================================================================
// G9310 · 预编译着色器阶段记录哈希：按原算法直接展开，免 EqualityComparer 虚派发
//   目标：Waylith.Rendering.PrecompiledShaderStages::GetHashCode()



//   成本：编译器合成的 record GetHashCode 每次调用都要
//         EqualityComparer<Type>.Default → get_EqualityContract → GetHashCode，
//         EqualityComparer<byte[]>.Default → GetHashCode ×2，
//         EqualityComparer<bool>.Default → GetHashCode，
//         再三次乘以与原版逐位一致的乘法常数、三次加。
//   本模块：Prefix 按逐位相同的算法直接算




//   等价性：合同哈希 = typeof(本类型).GetHashCode()（sealed ⇒ EqualityContract 恒为该类型对象，
//         而 EqualityComparer<Type>.Default.GetHashCode 就是 obj.GetHashCode()）；
//         数组哈希 = null ? 0 : value.GetHashCode()（EqualityComparer<byte[]>.Default 是
//         ObjectEqualityComparer：空值给 0、非空取对象哈希，即引用哈希、非内容哈希）。
//         数值逐位相同 ⇒ 桶分布不变。
//   安全阀：未就绪 / 非 sealed / 目标签名漂移 / IL 锚点不符 ⇒ 不装或交还原版；
//         补丁体任何异常 ⇒ return true。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9310", "预编译着色器阶段记录哈希直接展开计算", 1, HostGen.V17)]
    public static class G9310
    {
        public static ModuleState State;
        private const int Slot = 627;
        public const string ContractId = "G9310.VC-W4-RECORD_SYNTHESIZED_EQUALITY_HASH.precompiled-shader-stages-hash.v1";
        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.PrecompiledShaderStages::GetHashCode@0x06000DCE。\n" +
            "消除的成本路径：record 合成 GetHashCode 里的 EqualityComparer<Type>/<byte[]>/<bool> 单例取值与虚派发，改为直接取对象哈希。\n" +
            "做法：Harmony Prefix 按原算法逐位复刻，以与原版逐位一致的乘法常数对合同哈希、顶点哈希、片元哈希与布尔哈希逐项累积，命中即短路原方法。\n" +
            "行为严格等价依据：sealed ⇒ EqualityContract 恒为本类型对象，其哈希即 typeof(本类型).GetHashCode；byte[] 的默认比较器按引用哈希（null 为 0），与 value.GetHashCode 等价；bool 用自身 GetHashCode。数值逐位相同 ⇒ 字典桶分布不变。\n" +
            "安全阀：未就绪、非 sealed、目标签名漂移、IL 锚点不符 ⇒ Validate 报原因、模块不装；补丁体异常 ⇒ 交还原版。\n" +
            "触发生效条件：该记录被用作字典键或参与哈希集合时（静态 xref 为盲区，入口是虚分派）。";

        // 当前构建实读记录值：只进 Report，不作硬放行判据（Validate 只断言结构关系）。
        private const int EvidenceCodeSize = 86;
        private const int EvidenceInsns = 26;

        
        private const int HashMul = -1521134295;

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static bool contractHashReady;
        private static int contractHash;

        private static int anchorCodeSize = -1;
        private static int anchorInsns = -1;

        private static long hits, skipped, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(PrecompiledShaderStages), "GetHashCode", Type.EmptyTypes);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9310 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9310 目标方法缺失：Waylith.Rendering.PrecompiledShaderStages::GetHashCode()";
            if (t.IsStatic)
                return "G9310 目标不再是实例方法（绑定形态变了，须改用 __0）";
            if (t.GetParameters().Length != 0)
                return "G9310 目标带形参=" + t.GetParameters().Length + "，要求 0";
            if (!typeof(PrecompiledShaderStages).IsSealed)
                return "G9310 类型不再是 sealed：EqualityContract 不再恒等，合同哈希不可折叠";

            MethodInfo pre = typeof(G9310).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9310 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2
                || pp[0].Name != "__instance" || pp[0].ParameterType != typeof(PrecompiledShaderStages)
                || pp[1].Name != "__result" || pp[1].ParameterType != typeof(int).MakeByRefType())
                return "G9310 Prefix 签名必须逐字为 (PrecompiledShaderStages __instance, ref int __result)";

            
            int cs = S062IlScan.CodeSize(t);
            int ins = S062IlScan.CountInstructions(t);
            if (cs < 0 || ins < 0) return "G9310 方法体不可读（IL 解码失败）";
            int equ = S062IlScan.CountCall(t, "get_EqualityContract", "PrecompiledShaderStages");
            int defCmp = S062IlScan.CountCall(t, "get_Default", "EqualityComparer`1");
            int hashCmp = S062IlScan.CountCall(t, "GetHashCode", "EqualityComparer`1");
            int fldV = S062IlScan.CountField(t, "<Vertex>k__BackingField", "PrecompiledShaderStages");
            int fldF = S062IlScan.CountField(t, "<Fragment>k__BackingField", "PrecompiledShaderStages");
            int fldS = S062IlScan.CountField(t, "<ScaleOffsetTextureST>k__BackingField", "PrecompiledShaderStages");
            int mul = S062IlScan.CountOp(t, "mul");
            int add = S062IlScan.CountOp(t, "add");
            int rets = S062IlScan.CountOp(t, "ret");
            int brF = S062IlScan.CountOp(t, "brfalse.s");
            int brT = S062IlScan.CountOp(t, "brtrue.s");
            int beq = S062IlScan.CountOp(t, "beq.s");
            if (equ < 0 || defCmp < 0 || hashCmp < 0 || fldV < 0 || fldF < 0 || fldS < 0
                || mul < 0 || add < 0 || rets < 0 || brF < 0 || brT < 0 || beq < 0)
                return "G9310 锚点计数不可读（IL 解码失败）";
            if (equ != 1) return "G9310 锚点失败：get_EqualityContract=" + equ + "，要求 1";
            // 自校准（按当前宿主实读：EqualityComparer 单例取值/GetHashCode 各 4 次，非早期记录的 3 次）：
            // 期望值由本方法体实算的字段哈希点推导——三字段各一次 + EqualityContract 一次，不写死常量。
            int comparerSites = fldV + fldF + fldS + 1;
            if (defCmp != comparerSites)
                return "G9310 锚点失败：EqualityComparer 单例取值=" + defCmp + "，要求 " + comparerSites + "（字段哈希点+EqualityContract·自校准）";
            if (hashCmp != defCmp)
                return "G9310 锚点失败：EqualityComparer::GetHashCode=" + hashCmp + "，要求与单例取值数相等 " + defCmp;
            if (fldV != 1 || fldF != 1 || fldS != 1)
                return "G9310 锚点失败：三字段读取=(" + fldV + "," + fldF + "," + fldS + ")，要求各 1";
            if (mul != 3) return "G9310 锚点失败：mul=" + mul + "，要求 3";
            if (add != 3) return "G9310 锚点失败：add=" + add + "，要求 3";
            if (rets != 1) return "G9310 锚点失败：ret=" + rets + "，要求 1";
            if (brF != 0 || brT != 0 || beq != 0)
                return "G9310 锚点失败：分支数=" + (brF + brT + beq) + "，要求 0（哈希无早退）";

            
            List<S062IlScan.Ins> list;
            string err;
            if (!S062IlScan.TryDecode(t, out list, out err)) return "G9310 目标 IL 解码失败：" + err;
            MethodBody body = t.GetMethodBody();
            if (body == null) return "G9310 方法体不可读（MethodBody 为空）";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9310 IL 字节为空";
            int k = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Op != OpCodes.Ldc_I4) continue;
                if (BitConverter.ToInt32(il, list[i].Offset + 1) == HashMul) k++;
            }
            if (k != 3) return "G9310 锚点失败：乘数常量出现 " + k + " 次，要求 3";

            contractHash = typeof(PrecompiledShaderStages).GetHashCode();
            contractHashReady = true;
            anchorCodeSize = cs;
            anchorInsns = ins;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            // 顺序无关：Core 装载序之外先行调用时先解析，再走 Validate
            // 置合同哈希；未就绪绝不挂补丁（Prefix 未就绪只会放行，挂上即零收益空补丁）。
            Resolve();
            if (harmony == null) return;
            if (!contractHashReady && Validate() != null) return;
            MethodInfo t = targetMethod;
            MethodInfo pre = typeof(G9310).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || harmony == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre));
        }

        // 宿主无普通形参；__instance 为本记录实例（实例方法 this 不占 __0，必须用 __instance）。
        // is null 而非 == null：该记录自带 op_Equality，用 == 会绕回被补丁的方法。
        private static bool Prefix(PrecompiledShaderStages __instance, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { skipped++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance is null || !contractHashReady) { skipped++; if (meter) ModuleProbe.Miss(Slot); return true; }
                unchecked
                {
                    int h = contractHash;
                    h = h * HashMul + HashOf(__instance.Vertex);
                    h = h * HashMul + HashOf(__instance.Fragment);
                    h = h * HashMul + __instance.ScaleOffsetTextureST.GetHashCode();
                    __result = h;
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9310", e);
                fallbacks++;
                return true;
            }
        }

        // 与 ObjectEqualityComparer 等价：空值 0，非空取对象哈希（数组为引用哈希，非内容哈希）。
        private static int HashOf(byte[] value)
        {
            return value is null ? 0 : value.GetHashCode();
        }

        public static string Report()
        {
            return "G9310 命中=" + hits + "｜未启用放行=" + skipped + "｜故障回落=" + fallbacks
                + "｜合同哈希=0x" + contractHash.ToString("X8") + (contractHashReady ? "" : "（未就绪）")
                + "｜锚点 codeSize=" + anchorCodeSize + " ins=" + anchorInsns
                + "（历史读数 " + EvidenceCodeSize + "B/" + EvidenceInsns + "）";
        }

        public static string Diagnostics() { return Report(); }

        public static void Clear()
        {
            hits = skipped = fallbacks = 0;
            anchorCodeSize = -1;
            anchorInsns = -1;
        }
    }
}
