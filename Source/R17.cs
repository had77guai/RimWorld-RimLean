using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HarmonyLib;
using RimWorld;
using RimWorld.IO;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    // 优化对象：原版纹理加载路径中解码与压缩两段 CPU 开销，并核读 GPU 快速压缩分支的语义。
    
    
    
    
    
    
    //   原版先解码图片字节（CPU 大头），再判断尺寸是否为 2 的幂、是否需要重建 mip：
    //   这两步对每张非 DDS 图片都会发生。
    
    //   压缩开关打开时，先看计算着色器是否可用，以决定走 GPU 快压还是 CPU 压缩；
    //   两条分支收尾不同，但都会把纹理标记为不可读。
    
    //   CPU 压缩分支与 GPU 分支（压缩前）都调用 Apply，并把纹理标记为「用后不可读」；
    //   不压缩分支同样如此。
    
    //   三个分支全部以 makeNoLongerReadable:true 收尾：早期版本在 Postfix 里调 GetRawTextureData
    //   恒抛 UnityException（纹理不可读）→ 缓存永远写不进去（结构上 writes 恒 0，无缓存文件产出）。
    //     UnityException（纹理不可读）→ 缓存永远写不进去（结构上 writes==0，v1 盘上无产物）。
    
    //   短边 ≤ 16 时 GPU 快压原样返回输入纹理（该纹理被本模块推迟为不可读，仍需还原）；
    //   其余情况新建纹理时不初始化像素、也不上传，数据只走 GPU 侧拷贝；
    //   数据到达后该纹理同样恒不可读。
    //   因此该分支在 CPU 侧读不到像素，只能计数。
    //   结论：GPU 快压分支输出无 CPU 副本，任何 Get/Load 系 API 均无法捕获；该分支不缓存只计数。
    //
    // v2 手法：transpile LoadTextureViaImageConversion 三处 Apply(true,true) 的 makeNoLongerReadable
    // 翻为 false（推迟"用后不可读"），Postfix 先补 Apply(false,true) 还原终态（mips 已由原调用更新，
    // 不重算），再尝试导出像素写缓存。翻转数≠3 即抛异常 → Gate 挂载失败 → 模块整体禁用（fail-closed，
    // 原方法保持原样）。缓存读路径逐字段校验 + 文件内 SHA256 摘要，创建 Unity 对象后任何失败立即
    // DestroyImmediate 半成品再回退原流程，不双发布。
    [LeanModule("R17", "纹理派生缓存", 2, HostGen.V17)]
    public static class R17
    {
        public static ModuleState State;
        public const string ContractId = "R17.A0.texture-derived-cache.v2";
        public const string ContractDescription = "改什么：首次加载非 DDS 图片时，把原方法『用后不可读』的收尾设置推迟到像素导出完成之后立即补上（最终状态与原版一致），导出的像素结果另存一份到配置目录，下次启动命中则直接重建纹理，跳过解码与压缩。\n好处：第二次起跳过解码与压缩两段 CPU 大头，缩短 mod 图片加载耗时。\n代价：占用磁盘空间（上限512MB，超限自动停止写入，目录可随时手删重建）；首次加载多一次像素导出与磁盘写入；GPU 快压分支（支持 ComputeShader 且纹理宽高均为4的倍数且短边大于16）输出无 CPU 副本，无法导出，该分支只计数不缓存。\n安全：缓存为可丢弃派生物；读取前做逐字段合法性检查与内容 SHA256 校验，缺失、截断、校验失败、原图内容变化、压缩开关变化、ComputeShader 支持变化、引擎版本变化任一情况都退回原版加载流程；原版三处收尾调用的指令形状与备案对不上时补丁挂载失败、整模块停用，加载流程原样保留；读取中途已创建的半成品纹理对象会被立即销毁，不重复发布；任何异常自动停用本模块并弹信。";

        private const int FormatVersion = 2;
        private const uint Magic = 0x52505443; // "RPTC"
        private const long MaxCacheBytes = 512L * 1024L * 1024L;
        private const string CacheDirName = "RimLeanTexCache";

        private static string cacheDir;
        private static long cacheBytes;
        private static bool cacheBytesKnown;
        // P2-2：引擎程序集哈希静态缓存，键=(规范路径, 文件长度, LastWriteTimeUtc.Ticks)，
        // 与 Core.IsCertifiedHarmonyHash 同范式；Gate.Hash 本身无状态不缓存，
        // 本模块只缓存这一个恒定文件，单层缓存不与 Gate.Hash 叠加。
        private static string engineHashCacheKey;
        private static string engineHashCacheValue;
        private static bool engineHashCached;
        private static long hits, misses, skipped, writes, readFails, hashFails, gpuSkips, restores;
        private static readonly object Sync = new object();
        [ThreadStatic] private static bool servedFromCache; // Prefix→Postfix：本次是否由缓存服务
        [ThreadStatic] private static bool originalRan;     // Prefix→Postfix：本次原方法是否放行执行

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[] { LoadTextureMethod(), LoadTextureViaImageConversionMethod() };
        }

        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(ModDdsLoader), "TryLoadDds"),
                AccessTools.PropertyGetter(typeof(Prefs), "TextureCompression"),
                AccessTools.PropertyGetter(typeof(UnityData), "ComputeShadersSupported")
            };
        }

        private static MethodInfo LoadTextureMethod()
        {
            return AccessTools.Method(typeof(ModContentLoader<Texture2D>), "LoadTexture");
        }

        private static MethodInfo LoadTextureViaImageConversionMethod()
        {
            return AccessTools.Method(typeof(ModContentLoader<Texture2D>), "LoadTextureViaImageConversion");
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "R17要求G0合同政策v4";
            MethodInfo load = LoadTextureMethod();
            if (load == null) return "R17原LoadTexture签名缺失";
            if (load.IsStatic == false) return "R17原LoadTexture非静态方法";
            MethodInfo conv = LoadTextureViaImageConversionMethod();
            if (conv == null) return "R17原解码入口缺失";
            if (conv.IsStatic == false) return "R17原解码入口非静态方法";
            if (AccessTools.Method(typeof(ModDdsLoader), "TryLoadDds") == null) return "R17原DDS入口缺失";
            if (AccessTools.PropertyGetter(typeof(Prefs), "TextureCompression") == null) return "R17压缩开关读取缺失";
            if (AccessTools.PropertyGetter(typeof(UnityData), "ComputeShadersSupported") == null) return "R17计算着色器探测缺失";
            return null;
        }

        public static void Clear()
        {
            lock (Sync) { cacheBytesKnown = false; cacheBytes = 0; cacheDir = null; }
        }

        public static string Report()
        {
            return "R17 hit=" + hits + " miss=" + misses + " skip=" + skipped + " write=" + writes + " readFail=" + readFails + " hashFail=" + hashFails + " gpuSkip=" + gpuSkips + " restore=" + restores + " bytes=" + Volatile.Read(ref cacheBytes) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R17 hit=" + hits + " miss=" + misses + " skip=" + skipped +
                " write=" + writes + " readFail=" + readFails + " hashFail=" + hashFails +
                " gpuSkip=" + gpuSkips + " restore=" + restores + " bytes=" + Volatile.Read(ref cacheBytes);
        }

        // ---------------- 挂载（Core 支持 Install(Harmony) 自定义安装器） ----------------

        // 补丁目标与回退路径（目标类型｜方法｜补丁方法｜游戏程序集指纹）：
        //   Verse.ModContentLoader<Texture2D>｜LoadTexture｜R17.Prefix｜Assembly-CSharp.dll(5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a)
        //   Verse.ModContentLoader<Texture2D>｜LoadTexture｜R17.Postfix｜Assembly-CSharp.dll(5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a)
        //   Verse.ModContentLoader<Texture2D>｜LoadTextureViaImageConversion｜R17.DeferNoLongerReadable｜Assembly-CSharp.dll(5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a)
        // 逐步回退：设置页取消勾选 R17（立即生效）→ 用备份覆盖回旧版 DLL → 删除 ConfigFolderPath\RimLeanTexCache
        // 计量插槽。Slot = 模块清单第 43 行（编译期常量，不触达 ModuleProbe 静态构造）；
        //   清单行号漂移由 ModuleProbe.SelfCheck 在加载期指名报错；自检未过时 Probe.S2SlotsReady 为假，不计量。
        
        private const int Slot = 42;
        public static void Install(Harmony harmony)
        {
            harmony.Patch(LoadTextureMethod(),
                prefix: new HarmonyMethod(typeof(R17), nameof(Prefix)),
                postfix: new HarmonyMethod(typeof(R17), nameof(Postfix)));
            harmony.Patch(LoadTextureViaImageConversionMethod(),
                transpiler: new HarmonyMethod(typeof(R17), nameof(DeferNoLongerReadable)));
        }

        // ---------------- transpiler：推迟 makeNoLongerReadable ----------------

        
        
        
        // 翻转数必须恰为 3；任何形状偏差（含非立即数实参）抛异常 → 外层 catch 交回未改快照，原方法不动。
        public static IEnumerable<CodeInstruction> DeferNoLongerReadable(IEnumerable<CodeInstruction> instructions)
        {
            // 先复制一份未改快照，只改副本；失败或锚点不符时交回未改快照，绝不就地改写入参、绝不返回 null。
            
            List<CodeInstruction> snapshot;
            List<CodeInstruction> code;
            try { snapshot = IL.Copy(instructions); code = IL.Copy(snapshot); }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return instructions ?? new List<CodeInstruction>(); }
            try
            {
                int sites = 0, flipped = 0;
                for (int i = 0; i < code.Count; i++)
                {
                    MethodInfo called;
                    if (code[i].opcode == OpCodes.Callvirt &&
                        (called = code[i].operand as MethodInfo) != null &&
                        called.Name == "Apply" && called.DeclaringType == typeof(Texture2D))
                    {
                        ParameterInfo[] ps = called.GetParameters();
                        if (ps.Length == 2 && ps[0].ParameterType == typeof(bool) && ps[1].ParameterType == typeof(bool))
                        {
                            sites++;
                            if (i >= 1 && code[i - 1].opcode == OpCodes.Ldc_I4_1)
                            {
                                code[i - 1].opcode = OpCodes.Ldc_I4_0; 
                                flipped++;
                            }
                            else if (!(i >= 1 && code[i - 1].opcode == OpCodes.Ldc_I4_0))
                            {
                                throw new InvalidOperationException("R17原Apply实参非立即数，拒绝改写");
                            }
                        }
                    }
                }
                if (sites != 3 || flipped != 3)
                    throw new InvalidOperationException("R17原Apply翻转数=" + flipped + "/站点数=" + sites + "，与钉定二进制不符");
                return code;
            }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return snapshot; }
        }

        // ---------------- 缓存目录 ----------------

        private static string CacheDir()
        {
            lock (Sync)
            {
                if (cacheDir != null) return cacheDir;
                try { cacheDir = Path.Combine(GenFilePaths.ConfigFolderPath, CacheDirName); }
                catch (Exception e) { Probe.ReportException(Slot, "R17", e); cacheDir = null; }
                return cacheDir;
            }
        }

        private static long CurrentCacheBytes(string dir)
        {
            lock (Sync)
            {
                if (cacheBytesKnown) return cacheBytes;
                long total = 0;
                try
                {
                    DirectoryInfo info = new DirectoryInfo(dir);
                    if (info.Exists)
                        foreach (FileInfo f in info.GetFiles("*.rptc")) total += f.Length;
                }
                catch (Exception e) { Probe.ReportException(Slot, "R17", e); total = long.MaxValue; }
                cacheBytes = total; cacheBytesKnown = true;
                return total;
            }
        }

        // ---------------- 缓存签名 ----------------

        // 签名依据：实际获胜资源的内容与来源、尺寸/格式/mips、色彩空间、压缩配置、引擎/平台版本。
        // v2 覆盖：原图内容哈希 + 原图字节长度 + 压缩开关 + ComputeShader 支持 + 引擎程序集哈希 + 格式版本。
        // （热重载：mod 更新后内容哈希变化 → 签名变化 → 旧缓存自然失配回原流程。）
        private static string Sign(string fullPath, long length)
        {
            string content;
            try { content = Gate.Hash(fullPath); }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return null; }
            if (content == null) return null;
            string engine = EngineHash();
            bool compress;
            bool compute;
            try { compress = Prefs.TextureCompression; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); return null; }
            try { compute = UnityData.ComputeShadersSupported; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); compute = false; }
            string seed = content + "|" + length.ToString(CultureInfo.InvariantCulture) +
                "|" + (compress ? "c1" : "c0") + "|" + (compute ? "g1" : "g0") +
                "|" + engine + "|v" + FormatVersion.ToString(CultureInfo.InvariantCulture);
            byte[] hash = Sha256(Encoding.UTF8.GetBytes(seed));
            StringBuilder sb = new StringBuilder(64);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // 引擎程序集哈希只算一次（同三元组键内）：Sign 每次加载纹理都会走到这里，
        // 若直调 Gate.Hash 会反复对整份 Assembly-CSharp.dll 做 SHA256。
        // 失败不写缓存（下次重试）；文件长度或修改时间变化即键变重算；
        // 无位置或失败时沿用旧口径回 "unknown"，不中断签名。
        private static string EngineHash()
        {
            string loc;
            try { loc = typeof(Thing).Assembly.Location; }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return "unknown"; }
            if (string.IsNullOrEmpty(loc)) return "unknown";
            try { loc = Path.GetFullPath(loc); }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return "unknown"; }
            string key;
            try
            {
                FileInfo fi = new FileInfo(loc);
                key = loc + "|" + fi.Length.ToString(CultureInfo.InvariantCulture) + "|" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return "unknown"; }
            lock (Sync)
            {
                if (engineHashCached && string.Equals(engineHashCacheKey, key, StringComparison.Ordinal))
                    return engineHashCacheValue;
            }
            string hash;
            try { hash = Gate.Hash(loc); }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return "unknown"; }
            lock (Sync)
            {
                engineHashCacheKey = key;
                engineHashCacheValue = hash;
                engineHashCached = true;
            }
            return hash;
        }
        private static string FilePath(string dir, string sign)
        { return Path.Combine(dir, sign + ".rptc"); }

        private static byte[] Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
                return sha.ComputeHash(data);
        }

        private static void SafeDestroy(UnityEngine.Object o)
        {
            if (o == null) return;
            try { UnityEngine.Object.DestroyImmediate(o); }
            catch (Exception ex) { Probe.ReportException(Slot, "R17", ex); try { UnityEngine.Object.Destroy(o); } catch (Exception e) { Probe.ReportException(Slot, "R17", e); } }
        }

        // ---------------- 读缓存 ----------------

        // 返回 null = 未命中或失败（失败文件由调用方删除）。任何一步失败都不抛出、不残留半成品对象。
        // 文件布局 v2：magic u32 | version i32 | w,h,format,mips,filter,aniso,wrap i32×7 | nameLen i32 |
        //             name bytes | dataLen i32 | dataSha256 raw 32B | data bytes（总长精确相等，尾部多余即截断损坏）
        private static Texture2D TryRead(string path)
        {
            byte[] raw;
            try { raw = File.ReadAllBytes(path); }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return null; }
            if (raw == null || raw.Length < 76) return null;
            try
            {
                using (MemoryStream ms = new MemoryStream(raw, false))
                using (BinaryReader br = new BinaryReader(ms, Encoding.UTF8))
                {
                    if (br.ReadUInt32() != Magic) return null;
                    if (br.ReadInt32() != FormatVersion) return null;
                    int width = br.ReadInt32();
                    int height = br.ReadInt32();
                    int format = br.ReadInt32();
                    int mipCount = br.ReadInt32();
                    int filterMode = br.ReadInt32();
                    int aniso = br.ReadInt32();
                    int wrapMode = br.ReadInt32();
                    int nameLen = br.ReadInt32();
                    if (nameLen < 0 || nameLen > 1024) return null;
                    if (width <= 0 || height <= 0 || width > 16384 || height > 16384) return null;
                    if (mipCount <= 0 || mipCount > 15) return null;
                    if (aniso < 0 || aniso > 16) return null;
                    if (!Enum.IsDefined(typeof(TextureFormat), format)) return null;
                    if (!Enum.IsDefined(typeof(FilterMode), filterMode)) return null;
                    if (!Enum.IsDefined(typeof(TextureWrapMode), wrapMode)) return null;
                    byte[] nameBytes = br.ReadBytes(nameLen);
                    if (nameBytes.Length != nameLen) return null;
                    string name = Encoding.UTF8.GetString(nameBytes);
                    int dataLen = br.ReadInt32();
                    if (dataLen <= 0 || dataLen > 268435456) return null;
                    byte[] storedHash = br.ReadBytes(32);
                    if (storedHash.Length != 32) return null;
                    byte[] data = br.ReadBytes(dataLen);
                    if (data.Length != dataLen) return null;
                    if (ms.Position != ms.Length) return null; // 尾部多余字节 = 截断/拼接损坏
                    // 校验失败情形：摘要不符 → 计数并回退（此刻尚未创建任何 Unity 对象）
                    byte[] actualHash = Sha256(data);
                    for (int i = 0; i < 32; i++)
                        if (actualHash[i] != storedHash[i]) { Interlocked.Increment(ref hashFails); return null; }

                    // ---- 自此创建 Unity 对象；任何失败必须销毁半成品，不得双发布 ----
                    Texture2D tex = null;
                    bool done = false;
                    try
                    {
                        tex = new Texture2D(width, height, (TextureFormat)format, mipCount, false);
                        tex.LoadRawTextureData(data);
                        tex.name = name;
                        tex.filterMode = (FilterMode)filterMode;
                        tex.anisoLevel = aniso;
                        tex.wrapMode = (TextureWrapMode)wrapMode;
                        tex.Apply(false, true);
                        done = true;
                        return tex;
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "R17", e); return null; }
                    finally { if (!done) SafeDestroy(tex); }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return null; }
        }

        // ---------------- 写缓存（先写临时文件再原子替换） ----------------

        private static void TryWrite(string dir, string sign, Texture2D tex)
        {
            
            // transpiler 推迟不可读后的可读窗口内发生，CPU/无压缩分支可读，GPU 分支不进入本方法）
            byte[] data;
            try { data = tex.GetRawTextureData(); }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); Interlocked.Increment(ref skipped); return; }
            if (data == null || data.Length == 0 || data.Length > 268435456) { Interlocked.Increment(ref skipped); return; }

            string name;
            try { name = tex.name ?? ""; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); name = ""; }
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);

            int width, height, format, mipCount, filterMode, aniso, wrapMode;
            try
            {
                width = tex.width; height = tex.height;
                format = (int)tex.format; mipCount = tex.mipmapCount;
                filterMode = (int)tex.filterMode; aniso = tex.anisoLevel; wrapMode = (int)tex.wrapMode;
            }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); Interlocked.Increment(ref skipped); return; }
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384 ||
                mipCount <= 0 || mipCount > 15 || aniso < 0 || aniso > 16) { Interlocked.Increment(ref skipped); return; }

            byte[] digest = Sha256(data);
            byte[] payload;
            try
            {
                using (MemoryStream ms = new MemoryStream())
                using (BinaryWriter bw = new BinaryWriter(ms, Encoding.UTF8))
                {
                    bw.Write(Magic);
                    bw.Write(FormatVersion);
                    bw.Write(width); bw.Write(height);
                    bw.Write(format); bw.Write(mipCount);
                    bw.Write(filterMode); bw.Write(aniso); bw.Write(wrapMode);
                    bw.Write(nameBytes.Length);
                    bw.Write(nameBytes);
                    bw.Write(data.Length);
                    bw.Write(digest);
                    bw.Write(data);
                    bw.Flush();
                    payload = ms.ToArray();
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "R17", e); return; }

            string final = FilePath(dir, sign);
            string tmp = final + ".tmp";
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(tmp, payload);
                if (File.Exists(final)) File.Delete(final);
                File.Move(tmp, final);
                Interlocked.Increment(ref writes);
                lock (Sync) { cacheBytes += payload.Length; }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "R17", e);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception ex) { Probe.ReportException(Slot, "R17", ex); }
            }
        }

        // ---------------- Harmony 补丁方法 ----------------

        public static bool Prefix(VirtualFile file, ref Texture2D __result)
        {
            // 计量插槽：每调用点有两个补丁方法（Prefix 与 Postfix，同一个 LoadTexture 目标各挂一个）。
            //   DeferNoLongerReadable 是 transpiler：只在挂载那一刻对 IL 跑一次，不是每调用点，
            //   故不插桩（插了会得到恒 1 的假计数）。
            //   四个计数槽（Prefix）：条件不成立（!CanUse 或 file==null）⇒ Fallback；
            //     缓存服务到纹理 ⇒ Hit（短路原方法，本次调用被替换）；未服务到 ⇒ Miss。
            //   两条早退与原先的单条合并判断逐字等价：两种情况下 cached 都停在 null、
            //     都落到 originalRan = true; return true;，且 servedFromCache 的赋值顺序不变。
            //   （以上是行为约定说明。）
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            servedFromCache = false;
            Texture2D cached = null;
            if (!Gate.CanUse(State) || file == null) { originalRan = true; if (meter) ModuleProbe.Fallback(Slot); return true; }
            cached = TryServe(file);
            if (cached != null)
            {
                __result = cached;
                servedFromCache = true;
                originalRan = false;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            originalRan = true;
            if (meter) ModuleProbe.Miss(Slot);
            return true;
        }

        // 缓存服务（内部消化一切异常；返回 null = 未命中/失败，失败缓存文件随即删除）
        private static Texture2D TryServe(VirtualFile file)
        {
            int revision = Gate.ContractRevision;
            try
            {
                string name = file.Name ?? "";
                if (name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) return null; // DDS 已是快路径
                if (!file.Exists) return null;

                string full;
                try { full = file.FullPath; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); return null; }
                if (string.IsNullOrEmpty(full) || !File.Exists(full)) return null;

                long length;
                try { length = file.Length; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); return null; }

                string sign = Sign(full, length);
                if (sign == null) return null;

                string dir = CacheDir();
                if (dir == null) return null;

                string path = FilePath(dir, sign);
                if (!File.Exists(path)) { Interlocked.Increment(ref misses); return null; }

                Texture2D tex = TryRead(path);
                if (tex == null)
                {
                    Interlocked.Increment(ref readFails);
                    try { File.Delete(path); } catch (Exception e) { Probe.ReportException(Slot, "R17", e); }
                    return null;
                }
                if (Gate.ContractRevision != revision) { SafeDestroy(tex); return null; } // 合同版本变化，销毁重走原路
                Interlocked.Increment(ref hits);
                State.Hits++;
                return tex;
            }
            catch (Exception e)
            {
                Gate.Block(State, "R17.Serve/" + Gate.Desc(e));
                return null;
            }
        }

        public static void Postfix(VirtualFile file, ref Texture2D __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            // 计量插槽。四条出路（每条恰好一个槽）：
            //   served  ⇒ Hit     前缀已短路，本次由缓存服务，本后缀无事可做
            //   !ran    ⇒ Fallback 前缀放行了原方法且模块未接管 ⇒ 模块整体让路
            //   其余分支见各 return 处的标注
            //   把 if (served || !ran) return; 拆成两条早退不改变控制流（中间无任何副作用），
            //   在 tex.width/height 读失败那处也补一个槽。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            bool served = servedFromCache;
            bool ran = originalRan;
            servedFromCache = false;
            originalRan = false;
            if (served) { if (meter) ModuleProbe.Hit(Slot); return; }      // 缓存命中：已终态，不再触碰
            if (!ran) { if (meter) ModuleProbe.Fallback(Slot); return; }
            Texture2D tex = __result;
            if (tex == null) { if (meter) ModuleProbe.Miss(Slot); return; } // 原方法自身失败（如 BadTex 占位在外层处理）
            try
            {
                // DDS 路径不经过被 transpile 的 LoadTextureViaImageConversion，
                // 无需还原也不捕获；对它补 Apply 会提前释放原版保留的 CPU 副本。
                string fname;
                try { fname = file != null ? (file.Name ?? "") : ""; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); fname = ""; }
                if (fname.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) { if (meter) ModuleProbe.Fallback(Slot); return; }

                // 分支判定：GPU 快压分支输出（不初始化像素 + GPU 侧拷贝）没有 CPU 副本，
                // Apply 语义未定义 → 不还原、不捕获，只计数。
                // 短边 ≤ 16 时该分支原样返回输入纹理，而该输入已被本模块
                // 推迟为不可读，仍需还原。
                bool compress, compute;
                int w = 0, h = 0;
                try { compress = Prefs.TextureCompression; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); compress = false; }
                try { compute = UnityData.ComputeShadersSupported; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); compute = false; }
                try { w = tex.width; h = tex.height; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); if (meter) ModuleProbe.Miss(Slot); return; }
                if (compute && compress && w > 0 && h > 0 && w % 4 == 0 && h % 4 == 0 && Mathf.Min(w, h) > 16)
                { Interlocked.Increment(ref gpuSkips); if (meter) ModuleProbe.Fallback(Slot); return; }

                // P114-R17-F1 顺序修复：先在可读状态完成捕获与落盘，最后无条件收回 CPU 副本。
                // 还原语义：mips 已由原调用 Apply(true,…) 更新，这里 false 不重算，仅收回 CPU 副本。
                // 无条件执行（不以 CanUse 为前提）：transpiler 生效过的每一次调用都必须还原；
                // 无论 CanUse 或捕获成败，宿主纹理终态与原版一致。TryCapture 内部消化一切
                // 异常，不会绕过收尾的 Apply。
                bool restored = false;
                try
                {
                    if (Gate.CanUse(State) && file != null) TryCapture(file, tex);
                }
                finally
                {
                    try { tex.Apply(false, true); Interlocked.Increment(ref restores); restored = true; }
                    catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R17.Postfix.restore/" + Gate.Desc(e)); }
                }
                if (!restored) return;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R17.Postfix/" + Gate.Desc(e)); }
        }

        // 捕获写缓存（内部消化一切异常，失败只影响缓存不影响行为）
        private static void TryCapture(VirtualFile file, Texture2D tex)
        {
            try
            {
                string name = file.Name ?? "";
                if (name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) return;

                string full;
                try { full = file.FullPath; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); return; }
                if (string.IsNullOrEmpty(full) || !File.Exists(full)) return;

                long length;
                try { length = file.Length; } catch (Exception e) { Probe.ReportException(Slot, "R17", e); return; }

                string sign = Sign(full, length);
                if (sign == null) return;

                string dir = CacheDir();
                if (dir == null) return;

                if (CurrentCacheBytes(dir) >= MaxCacheBytes) return;

                string path = FilePath(dir, sign);
                if (File.Exists(path)) return;

                TryWrite(dir, sign, tex);
            }
            catch (Exception e) { Gate.Block(State, "R17.Capture/" + Gate.Desc(e)); }
        }
    }
}
