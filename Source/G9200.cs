// ============================================================================
// G9200 · DDS 纹理像素通道交换的分块批量改写（免逐字节越界检查）


//   成本：原版每个像素做 4 次 Span 取值（每次带一次越界检查）+ 2 次读 + 2 次写，
//         且每轮循环都重算一次 data.Length；冷启动期 DDS 纹理是 MB 级，逐像素累积很贵。
//   本模块：4 字节像素（RGBA32 / X8R8G8B8，即 RGBBitCount=32 的 BGR888）时
//         把 Span<byte> 重解释成 Span<uint>，一个 32 位整字就是一个像素，
//         通道交换退化成字内位运算，每 4 字节只剩 1 次越界检查、1 次读、1 次写。
//   等价性：逐位推导见 Prefix 内注释，交换结果与字节序逐字节一致；
//         非 4 字节像素或长度非 4 对齐时一律 return true 交还原版
//         （原版在不对齐时可能对 i+2 越界抛 IndexOutOfRangeException，本模块不吞不改）。
// ============================================================================
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9200", "DDS 纹理像素通道交换改按整字分块批量处理（免逐字节越界检查）", 2, HostGen.V17)]
    public static class G9200
    {
        public static ModuleState State;
        // 性能探针：Slot=599（对应模块清单行号），打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 599;
        public const string ContractId = "G9200.VC-W13R.mod-dds-swap-bgr-to-rgb-wordwise.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::Verse.ModDdsLoader::SwapBgrToRgb(System.Span`1<byte>,int)@0x06001943。\n" +
            "消除的成本路径：原版逐像素循环里 4 次 Span<byte>::get_Item（每次一次越界检查）+ 2 次 ldind + 2 次 stind，\n" +
            "  且每轮重算 Span<byte>::get_Length；本模块在 4 字节像素时按 32 位整字批量交换，\n" +
            "  迭代次数降为 1/4、越界检查降为每字 1 次、读写各 1 次，交换语义逐字节不变。\n" +
            "行为严格等价依据：字内位交换 (v & 0xFF00FF00) | ((v & 0x00FF00FF) << 16) | ((v >> 16) & 0x00FF00FF)\n" +
            "  对 little-endian 字节序恰是把第 0 与第 2 字节互换、第 1 与第 3 字节原地保持，\n" +
            "  与原版 data[i] <-> data[i+2] 的逐像素语义一致；无返回值、无 Rand、无状态写入。\n" +
            "安全阀：① 只在 pixelSizeBytes == 4 且 data.Length % 4 == 0 时接管，其余一律交还原版；\n" +
            "  ② 量到异常即计数并交还原生执行；③ 模块未启用时一行不写。\n" +
            "触发生效条件：冷启动期每张 BGR888 未压缩 DDS 纹理加载时由 TryLoadDds 调用，无需前置遥测门。";

        private static MethodInfo target;
        private static long hits;
        private static long passthrough;
        private static long guardedFallbacks;

        private static MethodInfo Target()
        {
            if (target != null) return target;
            target = AccessTools.Method(typeof(ModDdsLoader), "SwapBgrToRgb",
                                        new Type[] { typeof(Span<byte>), typeof(int) });
            return target;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = Target();
            return t != null ? new MethodBase[] { t } : new MethodBase[0];
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9200 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            MethodInfo t = Target();
            if (t == null)
                return "G9200 目标方法缺失：Verse.ModDdsLoader::SwapBgrToRgb(Span<byte>, int)";
            if (!t.IsStatic)
                return "G9200 目标不再是静态方法（绑定形态变了）";
            if (t.ReturnType != typeof(void))
                return "G9200 目标返回类型=" + t.ReturnType.Name + "，要求 void";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2)
                return "G9200 目标形参数=" + ps.Length + "，要求 2";
            if (ps[0].Name != "data" || ps[1].Name != "pixelSizeBytes")
                return "G9200 目标形参名=(" + ps[0].Name + "," + ps[1].Name + ")，要求 (data,pixelSizeBytes)：补丁按名绑定，改了名即静默挂 0 个";
            if (ps[0].ParameterType != typeof(Span<byte>) || ps[1].ParameterType != typeof(int))
                return "G9200 目标形参类型漂移：要求 (Span<byte>, int)";

            MethodInfo pre = typeof(G9200).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9200 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].Name != "data" || pp[0].ParameterType != typeof(Span<byte>)
                || pp[1].Name != "pixelSizeBytes" || pp[1].ParameterType != typeof(int))
                return "G9200 Prefix 签名必须逐字为 (Span<byte> data, int pixelSizeBytes)";

            
            int getItem = S062IlScan.CountCall(t, "get_Item", "Span");
            int getLength = S062IlScan.CountCall(t, "get_Length", "Span");
            int loadByte = S062IlScan.CountOp(t, "ldind.u1");
            int storeByte = S062IlScan.CountOp(t, "stind.i1");
            int plusTwo = S062IlScan.CountOp(t, "ldc.i4.2");
            if (getItem < 0 || getLength < 0 || loadByte < 0 || storeByte < 0 || plusTwo < 0)
                return "G9200 方法体不可读（IL 解码失败）";
            if (getItem != 4)
                return "G9200 锚点失败：Span<byte>::get_Item=" + getItem + "，要求 4（两次取引用 + 两次取值）";
            if (getLength != 1)
                return "G9200 锚点失败：Span<byte>::get_Length=" + getLength + "，要求 1（循环条件）";
            if (loadByte != 2 || storeByte != 2)
                return "G9200 锚点失败：ldind.u1=" + loadByte + " / stind.i1=" + storeByte + "，要求各 2（每像素一读一写两次）";
            if (plusTwo != 2)
                return "G9200 锚点失败：ldc.i4.2=" + plusTwo + "，要求 2（i 与 i+2 两处偏移）：交换的不是 i 与 i+2 了";

            MethodBase[] tg = Targets();
            if (tg.Length != 1 || tg[0].DeclaringType != typeof(ModDdsLoader))
                return "G9200 锚点失败：Targets() 必须恰为 1 个且声明类型为 Verse.ModDdsLoader";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            MethodInfo t = Target();
            MethodInfo pre = typeof(G9200).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || harmony == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre));
        }

        // 宿主形参名逐字一致（data / pixelSizeBytes）：补丁框架按名绑定。
        private static bool Prefix(Span<byte> data, int pixelSizeBytes)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            Span<uint> words;
            try
            {
                // 只接管 4 字节像素：此时一个像素恰好一个 32 位整字。
                if (pixelSizeBytes != 4) { passthrough++; if (meter) ModuleProbe.Miss(Slot); return true; }
                // 长度非 4 对齐时原版最后一轮会越界；不接管，交还原版保持其异常行为。
                if ((data.Length & 3) != 0) { passthrough++; if (meter) ModuleProbe.Miss(Slot); return true; }
                words = MemoryMarshal.Cast<byte, uint>(data);   // 长度已 4 对齐，不会抛
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9200", e);
                guardedFallbacks++;
                return true;
            }
            // 逐位推导（little-endian，v = b0 | b1<<8 | b2<<16 | b3<<24）：
            //   v' = (v & 0xFF00FF00) | ((v & 0x00FF00FF) << 16) | ((v >> 16) & 0x00FF00FF)
            //     其中 v & 0xFF00FF00 = b1<<8 | b3<<24；(v & 0x00FF00FF) << 16 = b0<<16；(v >> 16) & 0x00FF00FF = b2
            //     左移溢出的高位被 32 位整字自然截断
            //   ⇒ 结果 = b2 | b1<<8 | b0<<16 | b3<<24 = 第 0 与第 2 字节互换，第 1/3 字节不动。
            // 以下循环索引全程有界（i < words.Length），没有可抛点；
            // 故刻意不把循环放进 try：一旦中途异常，回落原生会二次交换、把数据改坏。
            for (int i = 0; i < words.Length; i++)
            {
                uint v = words[i];
                words[i] = (v & 0xFF00FF00u) | ((v & 0x00FF00FFu) << 16) | ((v >> 16) & 0x00FF00FFu);
            }
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        public static string Report()
        {
            return "G9200 hits=" + hits + " passthrough=" + passthrough + " fallbacks=" + guardedFallbacks;
        }

        public static void Clear()
        {
            hits = 0; passthrough = 0; guardedFallbacks = 0;
        }
    }
}
