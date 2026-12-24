using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // ============================================================================
    // S1_P092 · G9192 · Tier 1
    
    //   SortFiles(directoryInfo, files)（Array.Sort + CompareRelativePaths，按路径分隔段 OrdinalIgnoreCase
    //   → Ordinal 前缀、段数优先；不稳定排序）原地排序，再过滤/去重入词典，最后直接 dictionary.Values.ToList() 装载」；
    //   不再有全局 OrderBy/Select。本模块 Prefix 同步改为：调用宿主原版 SortFiles 委托（同一实现/同一不稳定
    //   排序语义）→ 同序列 TryAdd 入同型词典 → 按词典枚举序拷贝取值（= Values.ToList() 同序）→ 原并行装载结构不变。
    // 靶：Assembly-CSharp::Verse.DirectXmlLoader::XmlAssetsInModFolder(
    
    //
    
    //   自带 codeSize 自校准：consumed 637 == codeSize 637 MATCH）：
    //   · 静态方法、3 个形参（mod / folderPath / foldersToLoadDebug）、fat 方法头 12 字节、
    //     637 字节 / 241 条指令 / max_stack=7。
    
    
    
    
    //                       foreach file: 名字以 "._" 或 "." 开头则跳过
    //                                      dict.TryAdd(file.FullName.Substring(folder.Length+1), file)
    
    
    
    
    //       Thread[2]：每个线程 while (toLoad.TryTake(out kv)) assets[kv.Key] = new LoadableXmlAsset(kv.Value, mod)
    //       主线程同样 while (toLoad.TryTake(out kv)) assets[kv.Key] = new LoadableXmlAsset(kv.Value, mod)
    //       foreach thread: Join()
    
    //   锚点说明（按 1.7 宿主方法体逐指令实读）：取件点与装载构造点分两侧推导：主方法体内
    
    //     各 1 处、线程体委托内各 1 处，合计各 2。断言未放宽，从两个方法体分别推导后相加。
    //   ⇒ 可消除的只有「物化」这一层：LINQ 三段（OrderBy 缓冲 + Select 迭代器 + ToList）与
    //     ConcurrentBag（每个文件一个节点 + 取件时的原子操作）。真正的工作（递归扫盘、逐个读文件解析、
    //     并行装载）原样保留。
    // ============================================================================
    [LeanModule("G9192", "Mod XML 资源枚举去 LINQ 物化", 1, HostGen.V17)]
    public static class G9192
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(758)，四槽打点见Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 757;

        public const string ContractId = "G9192.VC-RH-XML_DESERIALIZE_ASSET_LOAD.xml-assets-materialize.v1";

        public const string ContractDescription =
            "改什么：5041 宿主 Mod XML 资源枚举为逐目录 GetFiles 后 SortFiles 原地排序、再按词典枚举序 dict.Values.ToList 装载；本模块把词典取值后的 LINQ 物化与分发装载任务用的并发包，换成等价的有序拷贝与原子序号分发。" + "\n" +
            "好处：省掉词典 Values 的 LINQ 物化缓冲分配、以及每个文件一次的并发包节点分配和取件开销；装载本身的并行度不变（仍是两个工作线程 + 主线程）。" + "\n" +
            "代价与边界：递归扫盘、逐目录排序（直接调用宿主同名 SortFiles，同一不稳定排序实现）、去重、文件名过滤、词典枚举顺序与返回数组的内容/下标全部保持原样。" + "\n" +
            "安全网：任何异常 return true 回落原生执行；锚点按 1.7 宿主方法体自校准（结构调用点计数 + 成员可见性/签名反射校验 + 形参绑定机械闸），不符则整个模块不挂载。";

        private static MethodInfo targetMethod;
        private static MethodInfo miSortFiles;
        private static Action<DirectoryInfo, FileInfo[]> sortFiles;
        private static bool resolved;
        private static string targetsFault;
        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            MethodInfo[] ms = typeof(DirectXmlLoader).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int sameName = 0;
            int exact = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "XmlAssetsInModFolder") continue;
                sameName++;
                // 不按方法名假定单一重载：逐个核形参类型。
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 3) continue;
                if (ps[0].ParameterType != typeof(ModContentPack)) continue;
                if (ps[1].ParameterType != typeof(string)) continue;
                if (ps[2].ParameterType != typeof(List<string>)) continue;
                hit = m;
                exact++;
            }
            if (exact == 1) targetMethod = hit;
            else targetsFault = "按精确形参签名匹配到 " + exact + " 个 XmlAssetsInModFolder（同名重载共 " + sameName + " 个），要求恰好 1 个";
            
            // 直接绑定同一实现，排序结果（含不稳定排序的并列次序）与原版逐位一致。
            miSortFiles = AccessTools.Method(typeof(DirectXmlLoader), "SortFiles",
                new Type[] { typeof(DirectoryInfo), typeof(FileInfo[]) });
            if (miSortFiles != null && miSortFiles.IsStatic && miSortFiles.ReturnType == typeof(void)
                && !miSortFiles.ContainsGenericParameters)
            {
                try
                {
                    sortFiles = (Action<DirectoryInfo, FileInfo[]>)Delegate.CreateDelegate(
                        typeof(Action<DirectoryInfo, FileInfo[]>), miSortFiles);
                }
                catch (Exception) { sortFiles = null; }
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9192).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9192 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9192 目标方法缺失：" + (targetsFault == null ? "Verse.DirectXmlLoader::XmlAssetsInModFolder(ModContentPack,string,List<string>) 解析失败" : targetsFault);
            if (!targetMethod.IsStatic)
                return "G9192 锚点失败：目标方法不是静态的（当前宿主实读 mdStatic=True），__0..__2 位置绑定不再成立";
            if (targetMethod.ReturnType != typeof(LoadableXmlAsset[]))
                return "G9192 锚点失败：返回类型非 Verse.LoadableXmlAsset[]，实为 " + targetMethod.ReturnType.Name;

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(ModContentPack)
                || ps[1].ParameterType != typeof(string) || ps[2].ParameterType != typeof(List<string>))
                return "G9192 锚点失败：形参签名不符（要求 ModContentPack, string, List<string>）";

            // 本模块直接使用的宿主成员：必须存在且形态正确（字段非静态、构造可见可解析）。
            FieldInfo folders = AccessTools.Field(typeof(ModContentPack), "foldersToLoadDescendingOrder");
            if (folders == null)
                return "G9192 锚点失败：Verse.ModContentPack.foldersToLoadDescendingOrder 未解析到";
            if (folders.IsStatic)
                return "G9192 锚点失败：foldersToLoadDescendingOrder 是静态字段（应为实例字段）";
            ConstructorInfo assetCtor = AccessTools.Constructor(typeof(LoadableXmlAsset), new[] { typeof(FileInfo), typeof(ModContentPack) });
            if (assetCtor == null)
                return "G9192 锚点失败：Verse.LoadableXmlAsset(FileInfo, ModContentPack) 构造未解析到（不可见或签名变化）";
            if (miSortFiles == null || !miSortFiles.IsStatic || miSortFiles.ReturnType != typeof(void)
                || miSortFiles.ContainsGenericParameters)
                return "G9192 锚点失败：Verse.DirectXmlLoader::SortFiles(DirectoryInfo, FileInfo[]) 未解析到或签名变化";
            ParameterInfo[] sps = miSortFiles.GetParameters();
            if (sps.Length != 2 || sps[0].ParameterType != typeof(DirectoryInfo) || sps[1].ParameterType != typeof(FileInfo[]))
                return "G9192 锚点失败：SortFiles 形参签名不符（要求 DirectoryInfo, FileInfo[]）";
            if (sortFiles == null)
                return "G9192 锚点失败：宿主 SortFiles 委托创建失败（无法复刻原版逐目录排序）";
            
            string baselineErr = Gate.VerifyTargetBaseline("G9192", targetMethod, 574, "da88b18a78d7f3e0");
            if (baselineErr != null) return baselineErr;

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9192 锚点失败：无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9192 锚点失败：IL 为空";

            List<MethodBase> delegateMethods = new List<MethodBase>();
            Dictionary<string, int> counts;
            string err;
            if (!TryCountCalls(il, targetMethod.Module, out counts, out err, delegateMethods))
                return "G9192 IL 解码失败：" + err;

            
            
            //   OrdinalIgnoreCase 比较下沉进 SortFiles/CompareRelativePaths（不在本方法体内）。
            string bad = Expect(counts, "DirectoryInfo::GetFiles", 1);
            if (bad == null) bad = Expect(counts, "Path::Combine", 1);
            if (bad == null) bad = Expect(counts, "DirectXmlLoader::SortFiles", 1);
            if (bad == null) bad = Expect(counts, "Enumerable::OrderBy", 0);
            if (bad == null) bad = Expect(counts, "Enumerable::Select", 0);
            if (bad == null) bad = Expect(counts, "Enumerable::ToList", 1);
            if (bad == null) bad = Expect(counts, "StringComparer::get_OrdinalIgnoreCase", 0);
            if (bad == null) bad = Expect(counts, "Thread::Start", 1);
            if (bad == null) bad = Expect(counts, "Thread::Join", 1);
            if (bad != null) return bad;

            // 自校准（期望值从方法体推导，不硬编码）：取件点与装载构造点分散在「目标方法体」与
            
            //   取件点：ConcurrentBag::TryTake 方法体内 1 处 + 委托体内 1 处 = 2（依据：1.7 宿主逐指令实读）
            //   装载构造点：LoadableXmlAsset::.ctor 方法体内 1 处 + 委托体内 1 处 = 2
            int bodyTryTake = Get(counts, "ConcurrentBag\u00601::TryTake");
            int bodyCtor = Get(counts, "LoadableXmlAsset::.ctor");
            int delegateTryTake = 0;
            int delegateCtor = 0;
            for (int i = 0; i < delegateMethods.Count; i++)
            {
                MethodBase dm = delegateMethods[i];
                MethodBody db = null;
                try { db = dm.GetMethodBody(); } catch (Exception) { db = null; }
                if (db == null) continue;
                byte[] dil = db.GetILAsByteArray();
                if (dil == null || dil.Length == 0) continue;
                Dictionary<string, int> dc;
                string derr;
                if (!TryCountCalls(dil, dm.Module, out dc, out derr))
                    return "G9192 委托体 " + dm.Name + " IL 解码失败：" + derr;
                delegateTryTake += Get(dc, "ConcurrentBag\u00601::TryTake");
                delegateCtor += Get(dc, "LoadableXmlAsset::.ctor");
            }
            if (bodyTryTake != 1)
                return "G9192 IL 锚点失败：主线程取件点=" + bodyTryTake + "，要求 1（原版主线程 while (toLoad.TryTake(...))）";
            if (delegateTryTake != 1)
                return "G9192 IL 锚点失败：委托体取件点=" + delegateTryTake + "，要求 1（两个工作线程跑同一个线程体委托）";
            if (bodyTryTake + delegateTryTake != 2)
                return "G9192 IL 锚点失败：取件点合计=" + (bodyTryTake + delegateTryTake) + "，要求 2";
            if (bodyCtor != 1 || delegateCtor != 1)
                return "G9192 IL 锚点失败：装载构造点 主体=" + bodyCtor + " 委托体=" + delegateCtor + "，要求各 1";

            int sortCalls = Get(counts, "DirectXmlLoader::SortFiles");
            int toList = Get(counts, "Enumerable::ToList");
            if (sortCalls != 1 || toList != 1)
                return "G9192 IL 锚点失败：SortFiles/ToList=" + sortCalls + "/" + toList + "，5041 原版应各 1 处";

            MethodInfo pre = typeof(G9192).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9192 Prefix 方法签名异常";
            return CheckPrefixBinding(pre);
        }

        // 形参绑定机械闸：补丁框架对普通形参只按名字绑定、没有位置回退，
        // 名字或类型任一不符都会静默不挂，而只查靶解析的 Validate 仍会 PASS。
        private static string CheckPrefixBinding(MethodInfo pre)
        {
            ParameterInfo[] host = targetMethod.GetParameters();
            ParameterInfo[] mine = pre.GetParameters();
            for (int i = 0; i < mine.Length; i++)
            {
                ParameterInfo p = mine[i];
                string n = p.Name ?? "";
                if (n == "__result")
                {
                    Type want = p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType;
                    if (want != targetMethod.ReturnType)
                        return "G9192 绑定失败：__result 类型=" + want.Name + " 与宿主返回类型=" + targetMethod.ReturnType.Name + " 不符";
                    continue;
                }
                if (!n.StartsWith("__", StringComparison.Ordinal))
                    return "G9192 绑定失败：Prefix 形参 " + n + " 不是 __N/__result 形式（普通形参按名绑定，不假定宿主形参名）";
                int idx;
                if (!int.TryParse(n.Substring(2), out idx))
                    return "G9192 绑定失败：无法解析位置绑定名 " + n;
                if (idx < 0 || idx >= host.Length)
                    return "G9192 绑定失败：位置绑定 " + n + " 越界（宿主形参 " + host.Length + " 个）";
                Type hostType = host[idx].ParameterType;
                if (p.ParameterType != hostType)
                    return "G9192 绑定失败：Prefix 形参 " + n + " 类型=" + p.ParameterType.Name
                           + " 与宿主第 " + idx + " 形参类型=" + hostType.Name + " 不符（类型不符与名字不符一样静默不挂）";
            }
            return null;
        }

        // 逐段对齐 5041 原版（1.7 宿主 IL 实读）：
        //   ① 同一 foldersToLoadDebug ?? mod.foldersToLoadDescendingOrder；
        //   ② 同一 Path.Combine + DirectoryInfo.Exists 早退 + GetFiles("*.xml", AllDirectories)；
        //   ③ 5041 新增：每目录 GetFiles 后立即调用宿主原版 SortFiles(directoryInfo, files) 原地排序（同一实现）；
        
        //   ⑤ 同一 FullName.Substring(folder.Length + 1) 作键、同键先到先得（TryAdd 语义）；
        //   ⑥ 空字典仍返回 Array.Empty（与原版 EmptyXmlAssetsArray 同一单例）；
        //   ⑦ 5041：取值按词典枚举序拷贝（= 原版 dictionary.Values.ToList() 同序；不再全局 OrderBy/Select）；
        //   ⑧ 仍是两个工作线程 + 主线程并行装载，按序号写同一数组，最后 Join。
        // 被替换的只有 ⑦ 的 LINQ 物化与任务分发用的并发包。
        private static bool Prefix(ModContentPack __0, string __1, List<string> __2, ref LoadableXmlAsset[] __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (sortFiles == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            // workers 提到 try 外：catch 回落原版前，finally 必须能 Join 到已启动的全部工作线程。
            Thread[] workers = null;
            try
            {
                IReadOnlyList<string> folders = (__2 != null) ? (IReadOnlyList<string>)__2 : __0.foldersToLoadDescendingOrder;
                if (folders == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                Dictionary<string, FileInfo> dict = new Dictionary<string, FileInfo>();
                for (int i = 0; i < folders.Count; i++)
                {
                    string root = folders[i];
                    if (root == null) continue;
                    DirectoryInfo dir = new DirectoryInfo(Path.Combine(root, __1));
                    if (!dir.Exists) continue;
                    FileInfo[] found = dir.GetFiles("*.xml", SearchOption.AllDirectories);
                    sortFiles(dir, found);   // 5041：与宿主同一 SortFiles 实现，排序语义（含并列次序）逐位一致
                    for (int j = 0; j < found.Length; j++)
                    {
                        FileInfo fi = found[j];
                        string fileName = fi.Name;
                        if (fileName.StartsWith("._") || fileName.StartsWith(".")) continue;
                        string key = fi.FullName.Substring(root.Length + 1);
                        if (!dict.ContainsKey(key)) dict.Add(key, fi);
                    }
                }

                if (dict.Count == 0)
                {
                    __result = Array.Empty<LoadableXmlAsset>();
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // 5041：原版直接以 dictionary.Values.ToList() 的词典枚举序装载（不再全局 OrderBy/Select）。
                // 词典写入序列与原版相同（同过滤、同排序后的文件数组、同 TryAdd 语义），故枚举序逐项一致；
                // 用 foreach 拷贝复现 Values.ToList() 的顺序与内容，省掉 LINQ 物化缓冲。
                List<FileInfo> files = new List<FileInfo>(dict.Count);
                foreach (KeyValuePair<string, FileInfo> kv in dict) files.Add(kv.Value);

                LoadableXmlAsset[] assets = new LoadableXmlAsset[files.Count];
                int cursor = -1;
                Exception workerError = null;
                object workerErrorGate = new object();
                workers = new Thread[2];
                for (int t = 0; t < workers.Length; t++)
                {
                    int slot = t;
                    Thread th = new Thread((ThreadStart)delegate
                    {
                        try
                        {
                            int j;
                            while ((j = Interlocked.Increment(ref cursor)) < files.Count)
                            {
                                assets[j] = new LoadableXmlAsset(files[j], __0);
                            }
                        }
                        catch (Exception ex)
                        {
                            // 工作线程异常必须有人接管：记下首个异常并退出本线程（原写法无人接管，线程内抛错直接崩进程）；
                            // 主线程 Join 全部工作线程后统一走 catch 回落原版。workerError 经 Join 建立可见性后才读，
                            // 写入侧再以 lock 收口并发写者，只留首个异常。
                            lock (workerErrorGate)
                            {
                                if (workerError == null) workerError = ex;
                            }
                        }
                    });
                    th.Name = "DirectXmlLoader Thread " + (slot + 1) + " of " + 2;
                    workers[t] = th;
                    th.Start();
                }
                int k;
                while ((k = Interlocked.Increment(ref cursor)) < files.Count)
                {
                    assets[k] = new LoadableXmlAsset(files[k], __0);
                }
                JoinWorkers(workers);
                if (workerError != null) throw workerError;

                __result = assets;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                // fail-safe：任何异常都交还原版执行（原版看到同一批实参，行为等价）。
                // finally 先 Join 全部已启动的工作线程再返回 true，杜绝工作线程仍在解析同一批文件、
                // 同时回落原版也跑同一批文件的双并发（原写法 Join 只在成功路径，异常路径裸奔）。
                fallbacks++;
                return true;
            }
            finally
            {
                JoinWorkers(workers);
            }
        }

        // Join 护栏（幂等）：未启动的线程 Join 会抛 ThreadStateException，只跳过它（Start 抛错时该线程
        // 从未跑过，无需等）；已结束的线程 IsAlive=false 直接跳过；其余一律 Join 到底，保证离开 Prefix 前
        // 不留任何活着的工作线程与回落后的原版并发装载同一批文件。
        private static void JoinWorkers(Thread[] threadList)
        {
            if (threadList == null) return;
            for (int t = 0; t < threadList.Length; t++)
            {
                Thread th = threadList[t];
                if (th == null || !th.IsAlive) continue;
                try { th.Join(); }
                catch (ThreadStateException) { }
            }
        }

        // ------------------------------------------------------------------
        // IL 结构核验：用运行时权威 OpCodes 表（反射 System.Reflection.Emit.OpCodes）定操作数宽度，
        
        
        // ------------------------------------------------------------------
        private static Dictionary<int, OpCode> opcodeTable;

        private static Dictionary<int, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<int, OpCode> t = new Dictionary<int, OpCode>(256);
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                
                t[op.Value & 0xFFFF] = op;
            }
            OpCode probe;
            if (!t.TryGetValue(0x00, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0x28, out probe) || probe.OperandType != OperandType.InlineMethod) return null;
            if (!t.TryGetValue(0x2A, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0xFE01, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            opcodeTable = t;
            return t;
        }

        private static int OperandSize(int key, OperandType ot)
        {
            // 浮点/长整型常量的操作数宽度按 CIL 约定（ECMA-335 III.4.8）定死，不依赖枚举命名。
            if (key == 0x22) return 4;
            if (key == 0x23) return 8;
            if (key == 0x45) return 8;
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return -2;
            }
        }

        private static bool TryCountCalls(byte[] il, Module module, out Dictionary<string, int> counts, out string err, List<MethodBase> ldftnTargets = null)
        {
            counts = new Dictionary<string, int>(StringComparer.Ordinal);
            err = null;
            Dictionary<int, OpCode> table = OpcodeTable();
            if (table == null) { err = "权威操作码表不可用或未通过自证"; return false; }
            int i = 0;
            while (i < il.Length)
            {
                int key;
                byte b = il[i];
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "指令流在 0xFE 前缀处截断"; return false; }
                    key = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else
                {
                    key = b;
                    i += 1;
                }
                OpCode op;
                if (!table.TryGetValue(key, out op)) { err = "未知操作码 0x" + key.ToString("X"); return false; }
                int nb = OperandSize(key, op.OperandType);
                if (nb == -2) { err = "未知操作数类型 " + op.OperandType; return false; }
                if (nb == -1)
                {
                    if (i + 4 > il.Length) { err = "switch 操作数截断"; return false; }
                    int n = BitConverter.ToInt32(il, i);
                    if (n < 0 || n > 65536) { err = "switch 分支数异常 " + n; return false; }
                    nb = 4 + 4 * n;
                }
                if (i + nb > il.Length) { err = "操作数越界（偏移 " + i + "）"; return false; }
                if (key == 0x28 || key == 0x6F || key == 0x73 || key == 0xFE06)
                {
                    int token = BitConverter.ToInt32(il, i);
                    string k;
                    MethodBase mb = null;
                    try
                    {
                        mb = module.ResolveMethod(token);
                        k = (mb == null || mb.DeclaringType == null) ? "UNRESOLVED" : mb.DeclaringType.Name + "::" + mb.Name;
                    }
                    catch (Exception e) {
                        Probe.ReportException(Slot, "G9192", e);
                        k = "UNRESOLVED";
                    }
                    
                    if (key == 0xFE06)
                    {
                        k = "ldftn::" + k;
                        if (mb != null && ldftnTargets != null)
                        {
                            bool seen = false;
                            for (int z = 0; z < ldftnTargets.Count; z++)
                            {
                                if (ldftnTargets[z].MetadataToken == mb.MetadataToken) { seen = true; break; }
                            }
                            if (!seen) ldftnTargets.Add(mb);
                        }
                    }
                    counts[k] = Get(counts, k) + 1;
                }
                i += nb;
            }
            if (i != il.Length) { err = "解码消耗 " + i + " 字节 != 方法体 " + il.Length + " 字节"; return false; }
            return true;
        }

        private static int Get(Dictionary<string, int> counts, string key)
        {
            int v;
            return counts.TryGetValue(key, out v) ? v : 0;
        }

        private static string Expect(Dictionary<string, int> counts, string key, int want)
        {
            int got = Get(counts, key);
            if (got != want) return "G9192 IL 锚点失败：" + key + " 调用数=" + got + "，要求 " + want;
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9192 hits=" + hits + " fallbacks=" + fallbacks;
        }
    }
}
