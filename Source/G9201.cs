// ============================================================================
// G9201 · DDS 加载入口：规范化全路径结果复用 + 纹理已缓存时直接交回


//   成本：每次调用都 new FileInfo(file.FullPath) 再取 .FullName 当纹理缓存键；
//         而 VirtualFile 是长生命周期对象、同一对象的全路径恒定 ⇒ 同一份规范化结果
//         被反复重算（每条路径都是一次 FileInfo 分配 + 一次全路径规范化）。
//   本模块：按文件对象身份（RuntimeHelpers.GetHashCode，不读文件内容、不分配字符串）
//         记忆 new FileInfo(p).FullName 的结果；命中纹理缓存时按原版逐字相同的三条
//         属性赋值后直接交回同一个 Texture2D 包装对象，未命中则一行不干预。
//   等价性：查表用的键与原版逐字相同（同一个 FileInfo.FullName 值），命中分支逐条镜像原版；

//   如实登记：未命中时本模块多付一次纹理缓存查表（字典未命中，无分配）；
//         未命中分支的真正大头（MMF 打开、整块字节复制、GPU 上传）本模块一条都不消除。
// ============================================================================
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using RimWorld.IO;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9201", "DDS 纹理加载入口复用规范化全路径（已缓存纹理直接交回）", 2, HostGen.V17)]
    public static class G9201
    {
        public static ModuleState State;
        // 性能探针：Slot=760（对应模块清单行号），打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 760;
        public const string ContractId = "G9201.VC-W13R.mod-dds-tryload-normalized-name.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::Verse.ModDdsLoader::TryLoadDds(RimWorld.IO.VirtualFile)@0x06001940。\n" +
            "消除的成本路径：原版每次调用都 new FileInfo(file.FullPath) 并取 .FullName 作为纹理缓存键；\n" +
            "  本模块按文件对象身份记忆该规范化结果，命中时省掉这次分配与规范化。\n" +
            "行为严格等价依据：键与原版逐字相同；命中分支逐条镜像原版（set_name / set_filterMode(Trilinear) /\n" +
            "  set_anisoLevel(0) / 返回同一次查表得到的对象）；未命中即 return true 交还原版。\n" +
            "安全阀：① 文件不是 FilesystemFile（原版会抛 NotSupportedException）、路径为空或非绝对路径时一律交还原版；\n" +
            "  ② 量到任何异常即计数并交还原生执行；③ 模块未启用时一行不写。\n" +
            "如实登记：未命中时多付一次纹理缓存查表；未命中分支的 MMF 打开 / 整块字节复制 / GPU 上传本模块不消除。\n" +
            "触发生效条件：冷启动期每次 DDS 加载入口调用；同一文件第二次及以后请求即命中本模块快路。";

        private static MethodInfo target;
        private static Type filesystemFileType;
        private static bool filesystemFileTypeResolved;

        // 身份键记忆槽：直接映射、固定容量、有界；碰撞即覆盖，不会无界增长。
        private sealed class Memo
        {
            internal VirtualFile File;
            internal string FullName;
        }
        private const int SlotBits = 9;
        private const int SlotCount = 1 << SlotBits;
        private const int SlotMask = SlotCount - 1;
        private static readonly Memo[] slots = new Memo[SlotCount];

        private static long hits;
        private static long misses;
        private static long memoHits;
        private static long memoFills;
        private static long faults;

        private static MethodInfo Target()
        {
            if (target != null) return target;
            target = AccessTools.Method(typeof(ModDdsLoader), "TryLoadDds", new Type[] { typeof(VirtualFile) });
            return target;
        }

        // 宿主内部的 FilesystemFile 是 internal（跨程序集不可直写 typeof），只能运行期按名取。
        private static Type FilesystemFileType()
        {
            if (filesystemFileTypeResolved) return filesystemFileType;
            filesystemFileTypeResolved = true;
            try { filesystemFileType = typeof(VirtualFile).Assembly.GetType("RimWorld.IO.FilesystemFile", false); }
            catch (Exception e) { Probe.ReportException(Slot, "G9201", e); filesystemFileType = null; }
            return filesystemFileType;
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
                return "G9201 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            MethodInfo t = Target();
            if (t == null)
                return "G9201 目标方法缺失：Verse.ModDdsLoader::TryLoadDds(RimWorld.IO.VirtualFile)";
            if (!t.IsStatic)
                return "G9201 目标不再是静态方法（绑定形态变了）";
            if (t.ReturnType != typeof(Texture2D))
                return "G9201 目标返回类型=" + t.ReturnType.Name + "，要求 Texture2D";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].Name != "file" || ps[0].ParameterType != typeof(VirtualFile))
                return "G9201 目标形参不是单个 (RimWorld.IO.VirtualFile file)：补丁按名绑定，改了名即静默挂 0 个";

            Type fsf = FilesystemFileType();
            if (fsf == null || !typeof(VirtualFile).IsAssignableFrom(fsf))
                return "G9201 解析不到宿主的 FilesystemFile（内部类型改名/消失）⇒ 原版的类型前置判定无法复刻";

            MethodInfo pre = typeof(G9201).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9201 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].Name != "file" || pp[0].ParameterType != typeof(VirtualFile)
                || pp[1].Name != "__result" || pp[1].ParameterType != typeof(Texture2D).MakeByRefType())
                return "G9201 Prefix 签名必须逐字为 (VirtualFile file, ref Texture2D __result)";

            
            int nLoad = S062IlScan.CountCall(t, "LoadFromTextureCache", "Texture2D");
            int nName = S062IlScan.CountCall(t, "GetFileNameWithoutExtension", "Path");
            int nFilter = S062IlScan.CountCall(t, "set_filterMode", "Texture");
            int nAniso = S062IlScan.CountCall(t, "set_anisoLevel", "Texture");
            int nCopy = S062IlScan.CountCall(t, "CopyTo", "Span");
            int nSwap = S062IlScan.CountCall(t, "SwapBgrToRgb", "ModDdsLoader");
            int nCreate = S062IlScan.CountCall(t, "CreateTexture", "ModDdsLoader");
            if (nLoad < 0 || nName < 0 || nFilter < 0 || nAniso < 0 || nCopy < 0 || nSwap < 0 || nCreate < 0)
                return "G9201 方法体不可读（IL 解码失败）";
            if (nLoad != 1)
                return "G9201 锚点失败：Texture2D::LoadFromTextureCache=" + nLoad + "，要求 1（本模块复刻的正是这一次查表）";
            if (nName != 1 || nFilter != 1 || nAniso != 1)
                return "G9201 锚点失败：命中分支 Path::GetFileNameWithoutExtension=" + nName + " / set_filterMode=" + nFilter +
                       " / set_anisoLevel=" + nAniso + "，要求各 1（本模块逐字镜像该分支）";
            if (nCopy != 1 || nSwap != 1 || nCreate != 2)
                return "G9201 锚点失败：Span::CopyTo=" + nCopy + " / SwapBgrToRgb=" + nSwap + " / CreateTexture=" + nCreate +
                       "，要求 1/1/2（未命中分支的成本结构仍在）";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            MethodInfo t = Target();
            MethodInfo pre = typeof(G9201).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || harmony == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre));
        }

        // 宿主形参名逐字一致（file）：补丁框架按名绑定。
        private static bool Prefix(VirtualFile file, ref Texture2D __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (file == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                 
                Type fsf = FilesystemFileType();
                if (fsf == null || !fsf.IsInstanceOfType(file)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 同上：交还原版抛
                string fullPath = file.FullPath;
                if (fullPath == null) { if (meter) ModuleProbe.Miss(Slot); return true; }             // FileInfo 会抛 ArgumentNullException，交还原生
                if (!Path.IsPathRooted(fullPath)) { if (meter) ModuleProbe.Miss(Slot); return true; } // 相对路径随工作目录变化 ⇒ 不做记忆化
                string fullName = MemoOf(file, fullPath);
                if (fullName == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Texture2D cached = Texture2D.LoadFromTextureCache(fullName);   // 与原版同键、同一次查表
                if (cached == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }                 // 未命中 ⇒ 不干预
                
                cached.name = Path.GetFileNameWithoutExtension(file.Name);
                cached.filterMode = FilterMode.Trilinear;
                cached.anisoLevel = 0;
                __result = cached;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9201", e);
                faults++;
                return true;
            }
        }

        // 键 = 文件对象身份（引用哈希，不读文件内容、不分配）；值 = new FileInfo(p).FullName 的规范化结果。
        private static string MemoOf(VirtualFile file, string fullPath)
        {
            int slot = RuntimeHelpers.GetHashCode(file) & SlotMask;
            Memo m = Volatile.Read(ref slots[slot]);
            if (m != null && ReferenceEquals(m.File, file) && m.FullName != null)
            {
                memoHits++;
                return m.FullName;
            }
            string normalized = new FileInfo(fullPath).FullName;   // 与原版同一表达式，异常交给调用方 try/catch
            if (normalized == null) return null;
            Memo made = new Memo();
            made.File = file;
            made.FullName = normalized;
            Volatile.Write(ref slots[slot], made);
            memoFills++;
            return normalized;
        }

        public static string Report()
        {
            return "G9201 hits=" + hits + " misses=" + misses + " memoHits=" + memoHits +
                   " memoFills=" + memoFills + " faults=" + faults;
        }

        public static void Clear()
        {
            hits = 0; misses = 0; memoHits = 0; memoFills = 0; faults = 0;
            Array.Clear(slots, 0, slots.Length);
        }
    }
}
