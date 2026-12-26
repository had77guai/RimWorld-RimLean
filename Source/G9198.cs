using System;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    
    
    
    
    
    
    
    
    
    
    
    // 消除面（严格等价）：
    //   ① ToArray 的零初始化那一趟——数组每个字节随后都被写入，改用 GC.AllocateUninitializedArray；
    //   ② BGR 路径上「先整份拷贝、再整份换序」两趟合并为一趟（逐像素块读源、直接写到目标）。
    //   返回数组仍是每次新分配（红线：不返回池化引用），不跨调用保留任何引用。
    [LeanModule("G9198", "DDS 读取一次遍历完成拷贝与字节序转换", 1, HostGen.V17)]
    public static class G9198
    {
        public static ModuleState State;
        // 性能探针：Slot=759（对应模块清单行号），打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 759;
        public const string ContractId = "G9198.W13R.dds-fused-copy-swap.v1";
        public const string ContractDescription =
            "改什么：ModDdsLoader 读取 DDS 纹理字节时，原实现先把内存映射视图整份拷贝成托管数组（新数组含零初始化），" +
            "BGR 路径再对同一份数组整份换序；本模块在返回值逐字节一致的前提下把这两趟合并成一趟，并跳过零初始化。\n" +
            "好处：每张 DDS 纹理少一趟全量内存遍历（BGR 路径少两趟），mod 冷启动纹理加载更快。\n" +
            "覆盖：只覆盖 ReadDds 自身的拷贝/换序；头部解析、内存映射创建与释放仍由原实现完成（前缀内直接调用原 ReadHeader）。\n" +
            "安全：锚点漂移、宿主代际不符或任何异常都不接管，原方法原样执行；返回数组每次新分配、不跨调用保留引用，行为严格等价。";

        // 目标方法 ReadDds 的形参名（运行时反射实读）：fullPath, width, height, format, mipCount。
        private static MethodBase targetMethod;
        private static MethodInfo readHeaderMethod;
        private static MethodInfo spanToArrayMethod;
        private static MethodInfo swapBgrMethod;
        private static MethodInfo getSpanMethod;
        private static MethodInfo isBgr888Method;
        private static MethodInfo isCompressedMethod;
        private static bool resolved;
        private static string installFault;
        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(ModDdsLoader), "ReadDds", new[]
            {
                typeof(string), typeof(int).MakeByRefType(), typeof(int).MakeByRefType(),
                typeof(TextureFormat).MakeByRefType(), typeof(int).MakeByRefType()
            });
            readHeaderMethod = AccessTools.Method(typeof(ModDdsLoader), "ReadHeader", new[]
            {
                typeof(MemoryMappedFileSpanWrapper), typeof(DdsHeader).MakeByRefType(),
                typeof(TextureFormat).MakeByRefType(), typeof(int).MakeByRefType(), typeof(int).MakeByRefType()
            });
            spanToArrayMethod = AccessTools.Method(typeof(Span<byte>), "ToArray");
            swapBgrMethod = AccessTools.Method(typeof(ModDdsLoader), "SwapBgrToRgb",
                new[] { typeof(Span<byte>), typeof(int) });
            getSpanMethod = AccessTools.Method(typeof(MemoryMappedFileSpanWrapper), "GetSpan", new[] { typeof(long) });
            isBgr888Method = AccessTools.PropertyGetter(typeof(DdsPixelFormat), "IsBgr888");
            isCompressedMethod = AccessTools.PropertyGetter(typeof(DdsPixelFormat), "IsCompressed");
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
                return "G9198 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9198 目标方法 ReadDds 缺失";
            if (!targetMethod.IsStatic)
                return "G9198 目标方法非静态";
            
            // 入口缺失或签名漂移时 Validate 必须 Block，不得 PASS 后静默永不挂载。
            MethodInfo installMethod = typeof(G9198).GetMethod("Install", BindingFlags.Static | BindingFlags.Public);
            ParameterInfo[] installPs = installMethod == null ? null : installMethod.GetParameters();
            if (installMethod == null || installPs.Length != 1 || installPs[0].ParameterType != typeof(Harmony))
                return "G9198 Install(Harmony) 安装入口签名异常";
            if (readHeaderMethod == null || !readHeaderMethod.IsStatic)
                return "G9198 ReadHeader 解析失败或非静态";
            if (spanToArrayMethod == null || swapBgrMethod == null || getSpanMethod == null
                || isBgr888Method == null || isCompressedMethod == null)
                return "G9198 被调者锚点解析失败";

            MethodInfo pre = typeof(G9198).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9198 Prefix 方法缺失";
            ParameterInfo[] ps = pre.GetParameters();
            if (ps.Length != 6)
                return "G9198 Prefix 形参数=" + ps.Length + "，要求 6";
            if (ps[0].ParameterType != typeof(string) || ps[0].Name != "fullPath")
                return "G9198 Prefix 第1形参须为 string fullPath";
            if (!IsByRefOf(ps[1], typeof(int)) || ps[1].Name != "width")
                return "G9198 Prefix 第2形参须为 ref int width";
            if (!IsByRefOf(ps[2], typeof(int)) || ps[2].Name != "height")
                return "G9198 Prefix 第3形参须为 ref int height";
            if (!IsByRefOf(ps[3], typeof(TextureFormat)) || ps[3].Name != "format")
                return "G9198 Prefix 第4形参须为 ref TextureFormat format";
            if (!IsByRefOf(ps[4], typeof(int)) || ps[4].Name != "mipCount")
                return "G9198 Prefix 第5形参须为 ref int mipCount";
            if (!IsByRefOf(ps[5], typeof(byte[])) || ps[5].Name != "__result")
                return "G9198 Prefix 第6形参须为 ref byte[] __result";

            byte[] il = Raw(targetMethod);
            if (il == null || il.Length == 0)
                return "G9198 目标方法无 IL 体";
            // 结构指纹：按被调者解析后计数（不写死 codeSize，宿主小改不致恒 Block）。
            int nHeader = CountCalls(il, readHeaderMethod);
            int nToArray = CountCalls(il, spanToArrayMethod);
            int nSwap = CountCalls(il, swapBgrMethod);
            int nSpan = CountCalls(il, getSpanMethod);
            int nBgr = CountCalls(il, isBgr888Method);
            int nCmp = CountCalls(il, isCompressedMethod);
            if (nHeader != 1 || nToArray != 1 || nSwap != 1 || nSpan != 1 || nBgr != 1 || nCmp != 1)
                return "G9198 靶体结构漂移：ReadHeader=" + nHeader + " ToArray=" + nToArray + " Swap=" + nSwap
                    + " GetSpan=" + nSpan + " IsBgr888=" + nBgr + " IsCompressed=" + nCmp;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            // 自解析：Core 可能优先直调 Install 而未经 Targets()/Validate()，先 Resolve() 再读 targetMethod；
            // 解析仍失败时留可观测记号（installFault，进 Report）并停，不静默 return。
            Resolve();
            if (harmony == null)
            {
                installFault = "G9198 Install 失败：harmony 为 null，未挂载";
                return;
            }
            if (targetMethod == null)
            {
                installFault = "G9198 Install 失败：Verse.ModDdsLoader::ReadDds 解析失败，未挂载";
                return;
            }
            installFault = null;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(typeof(G9198), nameof(Prefix)));
        }

        public static string Report()
        {
            return "G9198 hits=" + Interlocked.Read(ref hits) + " fallbacks=" + Interlocked.Read(ref fallbacks)
                + " installFault=" + (installFault ?? "-");
        }

        // 只接管「读头 + 取视图 + 拷贝（含换序）」这一段：头部解析直接调原 ReadHeader，语义零复制。
        private static bool Prefix(string fullPath, ref int width, ref int height,
            ref TextureFormat format, ref int mipCount, ref byte[] __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (readHeaderMethod == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                using (MemoryMappedFileSpanWrapper mmf = new MemoryMappedFileSpanWrapper(new FileInfo(fullPath), true))
                {
                    object[] args = new object[] { mmf, default(DdsHeader), format, 0, mipCount };
                    readHeaderMethod.Invoke(null, args);
                    DdsHeader header = (DdsHeader)args[1];
                    format = (TextureFormat)args[2];
                    int dataStartPos = (int)args[3];
                    mipCount = (int)args[4];
                    // 实测（DdsHeader 字段签名 06 09 = ELEMENT_TYPE_U4）：Width / Height 的真实类型是 uint；
                    
                    // 先按真实类型接；超出 int 正区间的取值在真实 DDS 里不可能出现（宽高受映射文件长度约束），
                    // 万一出现则交还原体，由它原样落那 4 字节，语义与本模块无关。此后 checked 转换恒安全。
                    uint rawWidth = header.Width;
                    uint rawHeight = header.Height;
                    if (rawWidth > int.MaxValue || rawHeight > int.MaxValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    width = checked((int)rawWidth);
                    height = checked((int)rawHeight);
                    Span<byte> view = mmf.GetSpan((long)dataStartPos);
                    __result = CopyWithSwap(view, header.PixelFormat);
                }
                Interlocked.Increment(ref hits);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                // 不 Block：宿主自身的坏 DDS 异常也会走到这里，模块不得因此被永久停用。
                Interlocked.Increment(ref fallbacks);
                return true;
            }
        }

        // 与原实现逐字节等价：
        //   非 BGR / 已压缩：ToArray 等价于「新数组 + 整份拷贝」；
        //   BGR 未压缩：原实现「先拷贝、后换序」，此处按同样的步进逐像素块一次写完。
        // 原版换序循环条件为 i < len 且每次读 i 与 i+2，故 len 不是步进整数倍时原版会在 i+2 越界抛异常；
        // 本实现读源 span[i+2] 同样越界抛出（异常路径上数组不会被返回）。
        private static byte[] CopyWithSwap(Span<byte> source, DdsPixelFormat pixelFormat)
        {
            int length = source.Length;
            if (length == 0) return Array.Empty<byte>();
            byte[] destination = GC.AllocateUninitializedArray<byte>(length);
            if (pixelFormat.IsBgr888 && !pixelFormat.IsCompressed)
            {
                int pixelSizeBytes = (int)(pixelFormat.RGBBitCount / 8);
                if (pixelSizeBytes >= 3)
                {
                    FusedCopySwap(source, destination, pixelSizeBytes);
                    return destination;
                }
                source.CopyTo(destination);
                SwapLikeOriginal(destination, pixelSizeBytes);
                return destination;
            }
            source.CopyTo(destination);
            return destination;
        }

        private static void FusedCopySwap(Span<byte> source, byte[] destination, int pixelSizeBytes)
        {
            int length = source.Length;
            for (int i = 0; i < length; i += pixelSizeBytes)
            {
                // 先读后写，与原版 SwapBgrToRgb 的越界点一致（i+2 越界即抛）。
                destination[i] = source[i + 2];
                destination[i + 2] = source[i];
                for (int k = 1; k < pixelSizeBytes; k++)
                {
                    if (k == 2) continue;
                    if (i + k >= length) break;
                    destination[i + k] = source[i + k];
                }
            }
        }

        // 仅用于 pixelSizeBytes < 3 的畸形头兜底：与当前 SwapBgrToRgb 循环逐指令同构。
        private static void SwapLikeOriginal(byte[] data, int pixelSizeBytes)
        {
            for (int i = 0; i < data.Length; i += pixelSizeBytes)
            {
                byte atTwo = data[i + 2];
                byte atZero = data[i];
                data[i] = atTwo;
                data[i + 2] = atZero;
            }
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
            int count = 0;
            if (il == null || targetMethod == null) return -1;
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = targetMethod.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (targetMethod.IsGenericMethod) _methodArgs = targetMethod.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(targetMethod, null, out _body) || _body == null || _body.Instructions == null) return -1;
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F && _ins.OpCode != 0x73) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MethodBase called = _member as MethodBase;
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
