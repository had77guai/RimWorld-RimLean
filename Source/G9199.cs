using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    
    
    
    //   合法性校验：Size 必须为 124，不合法走同形错误分支
    //   PixelFormat.Size 必须为 32，不合法走同形错误分支
    //   format = header.PixelFormat.ToTextureFormat()   ← 纯函数，但每条 DDS 都整链重算
    //   dataStartPos = (format == 25) ? 128 : 148
    
    // 消除面：ToTextureFormat 的内部判定链（IsCompressed 在 Dxt1/Dxt5/Bc7 各判一次，加自身一次）
    //   对同一像素格式反复重算；本模块按像素格式全部字段做直接映射记忆，命中即复用同一结果。
    
    [LeanModule("G9199", "DDS 头部解析复用像素格式映射结果", 1, HostGen.V17)]
    public static class G9199
    {
        public static ModuleState State;
        // 性能探针：Slot=708（对应模块清单行号），打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 708;
        public const string ContractId = "G9199.W13R.dds-format-lookup-memo.v1";
        public const string ContractDescription =
            "改什么：ModDdsLoader 解析 DDS 头时，像素格式到 Unity TextureFormat 的映射是纯函数（只看像素格式字段），" +
            "原实现每条 DDS 都整链重算；本模块加一层按像素格式全部字段逐项校验的直接映射记忆，命中即复用同一结果。\n" +
            "好处：同一格式的大量 DDS 纹理省掉整条判定链（含内部重复的 IsCompressed/DXT1/DXT5/BC7 判定）。\n" +
            "覆盖：只覆盖格式映射这一段；头部读取、三处合法性校验、数据起始偏移与 mip 数仍按原公式。\n" +
            "安全：命中前逐项比对像素格式全部字段，任一不同即回原函数重算；非法头一律交还原体抛出原异常；任何异常都放行原方法。";

        // 目标方法 ReadHeader 的形参名（运行时反射实读）：mmf, header, format, dataStartPos, mipCount。
        private const int SlotCount = 16;

        private static MethodBase targetMethod;
        private static MethodInfo toTextureFormatMethod;
        private static MethodInfo readGenericMethod;
        private static bool resolved;
        private static string installFault;
        private static long hits;
        private static long misses;
        private static long fallbacks;
        private static readonly FormatEntry[] Slots = new FormatEntry[SlotCount];

        // 不可变条目：构造完成后经 Volatile 发布，读侧只会看到完整对象。
        private sealed class FormatEntry
        {
            internal uint Flags;
            internal uint FourCC;
            internal uint BitCount;
            internal uint RMask;
            internal uint GMask;
            internal uint BMask;
            internal uint AMask;
            internal TextureFormat Result;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(ModDdsLoader), "ReadHeader", new[]
            {
                typeof(MemoryMappedFileSpanWrapper), typeof(DdsHeader).MakeByRefType(),
                typeof(TextureFormat).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType()
            });
            toTextureFormatMethod = AccessTools.Method(typeof(DdsPixelFormat), "ToTextureFormat");
            readGenericMethod = AccessTools.Method(typeof(MemoryMappedFileSpanWrapper), "Read", new[] { typeof(long) });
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
                return "G9199 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9199 目标方法 ReadHeader 缺失";
            if (!targetMethod.IsStatic)
                return "G9199 目标方法非静态";
            
            // 入口缺失或签名漂移时 Validate 必须 Block，不得 PASS 后静默永不挂载。
            MethodInfo installMethod = typeof(G9199).GetMethod("Install", BindingFlags.Static | BindingFlags.Public);
            ParameterInfo[] installPs = installMethod == null ? null : installMethod.GetParameters();
            if (installMethod == null || installPs.Length != 1 || installPs[0].ParameterType != typeof(Harmony))
                return "G9199 Install(Harmony) 安装入口签名异常";
            if (toTextureFormatMethod == null || toTextureFormatMethod.IsStatic)
                return "G9199 ToTextureFormat 解析失败或极性异常";
            if (readGenericMethod == null)
                return "G9199 MemoryMappedFileSpanWrapper::Read 解析失败";
            // 自校准：缓存键必须覆盖 DdsPixelFormat 的全部实例字段（Size 另由原体校验 == 32）。
            // 当前 8 个实例字段 = Size + 本模块逐项比对的 7 个；宿主新增字段即 Block，防错命中。
            int pfFields = typeof(DdsPixelFormat).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Length;
            if (pfFields != 8)
                return "G9199 DdsPixelFormat 实例字段数=" + pfFields + "，缓存键需重新核对";

            MethodInfo pre = typeof(G9199).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9199 Prefix 方法缺失";
            ParameterInfo[] ps = pre.GetParameters();
            if (ps.Length != 5)
                return "G9199 Prefix 形参数=" + ps.Length + "，要求 5";
            if (ps[0].ParameterType != typeof(MemoryMappedFileSpanWrapper) || ps[0].Name != "mmf")
                return "G9199 Prefix 第1形参须为 MemoryMappedFileSpanWrapper mmf";
            if (!IsByRefOf(ps[1], typeof(DdsHeader)) || ps[1].Name != "header")
                return "G9199 Prefix 第2形参须为 ref DdsHeader header";
            if (!IsByRefOf(ps[2], typeof(TextureFormat)) || ps[2].Name != "format")
                return "G9199 Prefix 第3形参须为 ref TextureFormat format";
            if (!IsByRefOf(ps[3], typeof(int)) || ps[3].Name != "dataStartPos")
                return "G9199 Prefix 第4形参须为 ref int dataStartPos";
            if (!IsByRefOf(ps[4], typeof(int)) || ps[4].Name != "mipCount")
                return "G9199 Prefix 第5形参须为 ref int mipCount";

            byte[] il = Raw(targetMethod);
            if (il == null || il.Length == 0)
                return "G9199 目标方法无 IL 体";
            // 结构指纹：不写死 codeSize，按被调者解析后计数。
            int nFormat = CountCalls(il, toTextureFormatMethod);
            int nRead = CountCalls(il, readGenericMethod);
            if (nFormat != 1 || nRead != 1)
                return "G9199 靶体结构漂移：ToTextureFormat=" + nFormat + " Read<DdsHeader>=" + nRead;
            
            int nThrow = CountCalls(il, AccessTools.Constructor(typeof(InvalidDataException), new[] { typeof(string) }));
            int nClear = CountCalls(il, AccessTools.Method(typeof(DefaultInterpolatedStringHandler), "ToStringAndClear"));
            if (nThrow < 1 || nThrow != nClear)
                return "G9199 错误分支结构漂移：InvalidDataException=" + nThrow + " ToStringAndClear=" + nClear;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            // 自解析：Core 可能优先直调 Install 而未经 Targets()/Validate()，先 Resolve() 再读 targetMethod；
            // 解析仍失败时留可观测记号（installFault，进 Report）并停，不静默 return。
            Resolve();
            if (harmony == null)
            {
                installFault = "G9199 Install 失败：harmony 为 null，未挂载";
                return;
            }
            if (targetMethod == null)
            {
                installFault = "G9199 Install 失败：Verse.ModDdsLoader::ReadHeader 解析失败，未挂载";
                return;
            }
            installFault = null;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(typeof(G9199), nameof(Prefix)));
        }

        public static string Report()
        {
            return "G9199 hits=" + Interlocked.Read(ref hits) + " misses=" + Interlocked.Read(ref misses)
                + " fallbacks=" + Interlocked.Read(ref fallbacks) + " installFault=" + (installFault ?? "-");
        }

        // 合法头：本前缀给出与原体逐值一致的结果并跳过原体；非法头：一律交还原体（原异常原样抛出）。
        private static bool Prefix(MemoryMappedFileSpanWrapper mmf, ref DdsHeader header,
            ref TextureFormat format, ref int dataStartPos, ref int mipCount)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                DdsHeader parsed = mmf.Read<DdsHeader>(0L);
                if (parsed.Magic != 0x20534444u || parsed.Size != 124u || parsed.PixelFormat.Size != 32u)
                { if (meter) ModuleProbe.Miss(Slot); return true; }
                header = parsed;
                format = CachedToTextureFormat(parsed.PixelFormat);
                dataStartPos = (int)format == 25 ? 128 : 148;
                mipCount = ((uint)parsed.Flags & 0x20000u) != 0u && parsed.MipMapCount > 1u
                    ? (int)parsed.MipMapCount : 1;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                Interlocked.Increment(ref fallbacks);
                return true;
            }
        }

        // 纯函数记忆：键为像素格式全部字段（逐项比对），值与原函数返回值恒等。
        private static TextureFormat CachedToTextureFormat(DdsPixelFormat pixelFormat)
        {
            int slot = SlotOf(pixelFormat);
            FormatEntry entry = Volatile.Read(ref Slots[slot]);
            if (entry != null
                && entry.Flags == (uint)pixelFormat.Flags
                && entry.FourCC == pixelFormat.FourCC
                && entry.BitCount == pixelFormat.RGBBitCount
                && entry.RMask == pixelFormat.RBitMask
                && entry.GMask == pixelFormat.GBitMask
                && entry.BMask == pixelFormat.BBitMask
                && entry.AMask == pixelFormat.ABitMask)
            {
                Interlocked.Increment(ref hits);
                return entry.Result;
            }
            TextureFormat result = pixelFormat.ToTextureFormat();
            FormatEntry fresh = new FormatEntry();
            fresh.Flags = (uint)pixelFormat.Flags;
            fresh.FourCC = pixelFormat.FourCC;
            fresh.BitCount = pixelFormat.RGBBitCount;
            fresh.RMask = pixelFormat.RBitMask;
            fresh.GMask = pixelFormat.GBitMask;
            fresh.BMask = pixelFormat.BBitMask;
            fresh.AMask = pixelFormat.ABitMask;
            fresh.Result = result;
            Volatile.Write(ref Slots[slot], fresh);
            Interlocked.Increment(ref misses);
            return result;
        }

        private static int SlotOf(DdsPixelFormat pixelFormat)
        {
            uint mixed = (uint)pixelFormat.Flags ^ pixelFormat.FourCC ^ pixelFormat.RGBBitCount
                ^ pixelFormat.RBitMask ^ pixelFormat.GBitMask ^ pixelFormat.BBitMask ^ pixelFormat.ABitMask;
            return (int)(mixed & (SlotCount - 1));
        }

        private static bool IsByRefOf(ParameterInfo p, Type element)
        {
            return p.ParameterType.IsByRef && p.ParameterType.GetElementType() == element;
        }

        private static byte[] Raw(MethodBase method)
        {
            MethodBody body = method.GetMethodBody();
            return body == null ? null : body.GetILAsByteArray();
        }

        private static int CountCalls(byte[] il, MethodBase wanted)
        {
            if (wanted == null) return -1;
            if (il == null || targetMethod == null) return -1;
            IlBody decoded;
            if (!SafeIlReader.TryDecode(targetMethod, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (targetMethod.DeclaringType != null && targetMethod.DeclaringType.IsGenericType) typeArgs = targetMethod.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = targetMethod as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
            // 方法规格 token 的具体实例化已编码在签名内；宿主无泛型上下文时用占位实参满足安全解析守卫，解析结果与旧 ResolveMethod(null,null) 一致。
            if ((typeArgs == null || typeArgs.Length == 0) && (methodArgs == null || methodArgs.Length == 0))
            {
                typeArgs = new Type[] { typeof(object) };
                methodArgs = new Type[] { typeof(object) };
            }
            int count = 0;
            for (int k = 0; k < decoded.Instructions.Length; k++)
            {
                IlInstruction ins = decoded.Instructions[k];
                if (ins.Class != IlOperandClass.Token) continue;
                if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73) continue;
                MemberInfo member; string resolveError;
                if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out member, out resolveError)) continue;
                MethodBase called = member as MethodBase;
                if (called == null || called.Name != wanted.Name) continue;
                ParameterInfo[] a = called.GetParameters();
                ParameterInfo[] b = wanted.GetParameters();
                if (a.Length != b.Length) continue;
                int j = 0;
                while (j < a.Length && a[j].ParameterType == b[j].ParameterType) j++;
                if (j == a.Length) count++;
            }
            return count;
        }
    }
}
