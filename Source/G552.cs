using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace RimLean
{
    
    // 宿主 Assembly-CSharp.dll
    
    // v1.7.9782.37458。
    //
    // 【为什么只有这一条能动手】本批 12 条里，其余 11 条的成本全部落在
    // Unity.Collections 原生容器（NativeList / NativeArray / UnsafeBitArray）上：
    //   GlowPool::Take 读 pool[i].inUse（NativeList<T>）
    //   CombineColorsJob::Execute 读 lights / glowPool（NativeList<T>）
    //   ThreadResultPool::Reset 写 closestResults/closestSqrDists（NativeArray<T>）
    //   GlowGrid::DirtyCell 读 dirtyCells（UnsafeBitArray）
    // 而 RimLean 的编译面（build-17.rsp）**只有 UnityStubs.dll**，没有真正的
    // Unity.Collections 程序集 ⇒ 桩类型与运行期真身 Type 身份不同 ⇒ 任何把桩类型
    // 写进补丁签名的做法都会导致 Harmony 解析失败、模块永不安装，且静态看不出来。
    // ⇒ 本条是本批唯一成本落在**纯托管** List<嵌套结构> 上的条目。
    //
    // 【机制】PathFinder.Dispose 把「N 个在途作业」拆成 N 次独立同步点：
    //   foreach (scheduledGridJobs) handle.Complete();   ← 同步点 1..N
    //   foreach (scheduledPathJobs) handle.Complete();   ← 同步点 N+1..M
    // 原分析结论：「主线程逐个单点等待而非 CompleteAll 合并等待，每个 Complete 都是一次完整同步点」。
    // 本模块在原体运行**之前**用 CombineDependencies 把全部句柄折叠成 1 个，
    // 再用 CompleteAll(ref,ref) 发**一次**同步点；原体随后那 M 次 Complete()
    // 因为作业已完成而全部退化为 no-op —— Complete 一个已完成的 JobHandle 不改变任何状态。
    
    //
    // 【为什么不用 CompleteAll(NativeArray<JobHandle>)】UnityStubs 的 JobHandle 上
    // CompleteAll 只有两个重载：NativeArray 版与 (ref,ref) 版；NativeArray 是桩类型，
    // 走不通。CombineDependencies(JobHandle,JobHandle) 与 CompleteAll(ref,ref) 都是
    // 纯值类型参数 ⇒ 可用 object 装箱 + 反射调用，签名里不出现任何桩类型。
    //
    // 【R4 生效性闸】本机制**不含**时间窗 / 节奏门 / 计数门：
    // 它是「每次 Dispose 把 M 次同步点变 1 次」的调用次数改写，与任何节奏常量解耦，
    // 因此不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转风险。
    // 另设 in-flight 下限：句柄数 < 2 时直接放行（此时原体最多 1 次 Complete，本就无冗余）。
    [LeanModule("G552", "Dispose 串行 Complete 合并为一次同步点", 2, HostGen.V17)]
    public static class G552
    {
        public static ModuleState State;
        public const string ContractId = "G552.D13.4.dispose-completeall.v1";

        public const string ContractDescription =
            "本模块消除该条列出的成本\n" +
            "PathFinder.Dispose 对 scheduledGridJobs 与 scheduledPathJobs 各做一次\n" +
            "foreach handle.Complete，把 M 个在途作业拆成 M 次独立同步点逐个单点等待，\n" +
            "而不是一次 CompleteAll 合并等待。\n" +
            "1.7 IL 实读（codeSize 与指令数已核 / 末偏移精确落位）\n" +
            "  foreach scheduledGridJobs → get_Current → ldflda handle → JobHandle::Complete\n" +
            "  foreach scheduledPathJobs → get_Current → ldflda handle → JobHandle::Complete\n" +
            "  ⇒ 体内 Unity.Jobs.JobHandle::Complete 恰 2 处调用点，各自处在一个 List 枚举循环内；\n" +
            "     两个句柄字段分别是嵌套类型 PathFinder+ScheduledGridJob::handle 与\n" +
            "     PathFinder+ScheduledPathJob::handle（均为 Unity.Jobs.JobHandle 值类型）。\n" +
            "改什么：在原体运行前，把两个列表里的全部句柄用 JobHandle.CombineDependencies 折叠成 1 个，\n" +
            "  再用 JobHandle.CompleteAll(ref 合并句柄, ref 合并句柄) 发一次同步点；\n" +
            "  原体那 M 次 Complete 随后全部退化为 no-op（完成过的句柄再 Complete 不改变状态）。\n" +
            "  之后的 output.Dispose / mapData.Dispose / batches / 四个队列清理顺序**一字未动**。\n" +
            "为什么可达：本条的成本落在纯托管 List<嵌套结构> 上，不碰任何 Unity.Collections 桩类型；\n" +
            "  JobHandle 也只以 object 装箱参与反射调用，不进任何补丁签名。\n" +
            "R2 面（本条涉及 1 条路径）\n" +
            "  ① PathFinder.Dispose ✔ 唯一目标方法，本模块完整覆盖（两个同步点循环都在其体内）。\n" +
            "安全阀\n" +
            "  1. 锚点①：Targets 必须恰好解析出 1 个 Verse.PathFinder::Dispose（0 参、DeclaredOnly）；\n" +
            "  2. 锚点②：PathFinder 必须各恰有 1 个 List 字段 scheduledGridJobs / scheduledPathJobs，\n" +
            "     且两个嵌套类型各自恰有 1 个名为 handle、类型短名为 JobHandle 的字段；\n" +
            "  3. 锚点③（★成本本体）：Dispose 体内 JobHandle::Complete 必须**恰为 2**；\n" +
            "     上游若改成 CompleteAll 合并等待，串行同步点就没了 ⇒ 本模块前提消失 ⇒ Block 自己；\n" +
            "  4. 锚点④：Dispose 指令数必须为 171、codeSize 必须为 525（★形态变了就拒绝安装）；\n" +
            "  5. 锚点⑤：真实 JobHandle 上必须同时找得到 CombineDependencies(2 参值传) 与\n" +
            "     CompleteAll(2 参皆 ByRef) —— 找不到即机制不可用 ⇒ Block；\n" +
            "  6. 运行期：句柄数 < 2 ⇒ 零动作放行；任一解析/反射异常 ⇒ faults++ 且 Gate.Block，\n" +
            "     **原样放行原体**（原体自己仍会把每个句柄 Complete 干净，不会留下未完成的作业）。";

        // ── 目标解析：按「类型全名 + 方法名 + 零参 + DeclaredOnly」唯一定位 ──────────
        private const string PathFinderTypeName = "Verse.PathFinder";
        private const string DisposeName = "Dispose";

        public static MethodBase[] Targets()
        {
            Type pf = AccessTools.TypeByName(PathFinderTypeName);
            if (pf == null) return new MethodBase[0];
            MethodInfo found = null;
            int sameName = 0;
            MethodInfo[] ms = pf.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != DisposeName) continue;
                if (ms[i].GetParameters().Length != 0) continue;   // ⚠ 按参数个数取重载会取错
                found = ms[i];
                sameName++;
            }
            if (sameName != 1) return new MethodBase[0];          // 名字撞车 ⇒ 宁可空数组不安装
            return new MethodBase[] { found };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 反射槽缓存（全部按「短名」判定，绝不引用 UnityStubs 桩类型做判据）──────
        private const string JobHandleShortName = "JobHandle";

        private static FieldInfo fScheduledGridJobs, fScheduledPathJobs;
        private static FieldInfo fGridHandle, fPathHandle;
        private static MethodInfo mCombineDeps, mCompleteAll2;

        private static Type HandleFieldTypeOf(FieldInfo fi)
        {
            if (fi == null) return null;
            Type ft = fi.FieldType;
            // 取的是「运行期真身」类型；UnityStubs 下它也只会解析到桩 JobHandle，
            // 但我们只用它的 FullName 做短名判定，不把它写进任何补丁签名。
            return ft;
        }

        private static bool CacheSlots(Type pf, out string why)
        {
            why = null;
            if (pf == null) { why = "找不到类型 " + PathFinderTypeName; return false; }
            if (fScheduledGridJobs == null)
            {
                FieldInfo a = pf.GetField("scheduledGridJobs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (a == null) { why = "PathFinder 无字段 scheduledGridJobs"; return false; }
                fScheduledGridJobs = a;
            }
            if (fScheduledPathJobs == null)
            {
                FieldInfo b = pf.GetField("scheduledPathJobs", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (b == null) { why = "PathFinder 无字段 scheduledPathJobs"; return false; }
                fScheduledPathJobs = b;
            }
            if (fGridHandle == null)
            {
                Type st = fScheduledGridJobs.FieldType;
                if (st == null || !st.IsGenericType) { why = "scheduledGridJobs 不是 List<>"; return false; }
                Type elem = st.GetGenericArguments()[0];
                FieldInfo h = FindHandleField(elem);
                if (h == null) { why = elem.FullName + " 内没有恰一个名为 handle 的 JobHandle 字段"; return false; }
                fGridHandle = h;
            }
            if (fPathHandle == null)
            {
                Type st = fScheduledPathJobs.FieldType;
                if (st == null || !st.IsGenericType) { why = "scheduledPathJobs 不是 List<>"; return false; }
                Type elem = st.GetGenericArguments()[0];
                FieldInfo h = FindHandleField(elem);
                if (h == null) { why = elem.FullName + " 内没有恰一个名为 handle 的 JobHandle 字段"; return false; }
                fPathHandle = h;
            }
            if (mCombineDeps == null || mCompleteAll2 == null)
            {
                Type jh = HandleFieldTypeOf(fGridHandle);
                if (jh == null) { why = "handle 字段类型解析失败"; return false; }
                if (jh.FullName != "Unity.Jobs.JobHandle") { why = "handle 字段类型是 " + jh.FullName + "，要求 Unity.Jobs.JobHandle"; return false; }
                mCombineDeps = FindStatic(jh, "CombineDependencies", 2, false);
                mCompleteAll2 = FindStatic(jh, "CompleteAll", 2, true);
                if (mCombineDeps == null) { why = "JobHandle 找不到 CombineDependencies(2 参值传)"; return false; }
                if (mCompleteAll2 == null) { why = "JobHandle 找不到 CompleteAll(2 参皆 ByRef)"; return false; }
            }
            return true;
        }

        private static FieldInfo FindHandleField(Type elem)
        {
            if (elem == null) return null;
            FieldInfo[] fs = elem.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Instance | BindingFlags.DeclaredOnly);
            FieldInfo hit = null;
            int n = 0;
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].Name != "handle") continue;
                Type ft = fs[i].FieldType;
                if (ft == null || ft.FullName != "Unity.Jobs.JobHandle") continue;
                hit = fs[i]; n++;
            }
            return n == 1 ? hit : null;
        }

        private static MethodInfo FindStatic(Type t, string name, int argc, bool wantByRef)
        {
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo hit = null;
            int n = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != name) continue;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length != argc) continue;
                bool allByRef = true, noneByRef = true;
                for (int k = 0; k < ps.Length; k++)
                {
                    // ⚠ 必须是「AND 累积」：allByRef 初值 true 只在**没有任何**值传参时成立。
                    //    写成 if(IsByRef) allByRef=true 会让它恒为 true ⇒ 值传重载被误判成 ByRef 重载 ⇒ FindStatic 永远找不到。
                    if (ps[k].ParameterType.IsByRef) noneByRef = false; else allByRef = false;
                }
                if (wantByRef && !allByRef) continue;
                if (!wantByRef && !noneByRef) continue;
                hit = ms[i]; n++;
            }
            return n == 1 ? hit : null;
        }

        // ── 前缀：合并同步点 ──────────────────────────────────────────────────
        private static void Prefix(object __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); skips++; return; }
                string why;
                if (!CacheSlots(__instance.GetType(), out why)) { if (meter) ModuleProbe.Miss(Slot); skips++; return; }

                List<object> handles = new List<object>(8);
                Collect(__instance, fScheduledGridJobs, fGridHandle, handles);
                Collect(__instance, fScheduledPathJobs, fPathHandle, handles);
                if (handles.Count < 2) { if (meter) ModuleProbe.Miss(Slot); small++; return; }        // 安全阀 6：本来就没有冗余

                object merged = handles[0];
                for (int i = 1; i < handles.Count; i++)
                    merged = mCombineDeps.Invoke(null, new object[] { merged, handles[i] });

                // CompleteAll(ref JobHandle, ref JobHandle)：两个参数都传合并后的句柄
                object[] argv = new object[] { merged, merged };
                mCompleteAll2.Invoke(null, argv);
                if (meter) ModuleProbe.Hit(Slot);
                folded++;
            }
            catch (Exception e)
            {
                // 安全阀 6：异常 ⇒ 计故障并原样放行。原体自己仍会逐个 Complete，语义不丢。
                faults++;
                Gate.Block(State, "G552.合并同步点/" + Gate.Desc(e));
            }
        }

        private static void Collect(object inst, FieldInfo listField, FieldInfo handleField, List<object> into)
        {
            object listObj = listField.GetValue(inst);
            if (listObj == null) return;
            IEnumerator e = ((IEnumerable)listObj).GetEnumerator();
            while (e.MoveNext())
            {
                object item = e.Current;
                if (item == null) continue;
                into.Add(handleField.GetValue(item));
            }
        }

        private static int folded, small, skips, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(129)，打点见 Prefix（void 合并同步点）（Probe.S2SlotsReady 门控）。
        private const int Slot = 128;

        public static void Bind(ModuleState state) { State = state; }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G552要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G552宿主代际=" + Gate.HostGenerationName + "，要求 V17（本模块锚点全部实测自 1.7）";

            MethodBase[] t = Targets();
            if (t.Length != 1)
                return "G552锚点①失败：Targets() 解析出 " + t.Length + " 个方法，要求恰好 1";

            Type pf = AccessTools.TypeByName(PathFinderTypeName);
            if (pf == null) return "G552锚点②失败：找不到类型 " + PathFinderTypeName;
            string why;
            if (!CacheSlots(pf, out why))
                return "G552锚点②⑤失败：" + why;

            // 锚点③：★成本本体 —— 体内 JobHandle::Complete 必须恰为 2
            MethodBase m = t[0];
            int nComplete = S062IlScan.CountCall(m, "Complete", JobHandleShortName);
            if (nComplete < 0) return "G552锚点③④失败：Dispose 方法体不可读（IL 解码失败）";
            if (nComplete != 2)
                return "G552锚点③失败：Dispose 体内 JobHandle::Complete 命中数=" + nComplete +
                       "，要求恰 2（★ 上游若已改 CompleteAll 合并等待，本模块前提消失 ⇒ 拒绝安装）";

            // 锚点④：指令数 / codeSize
            int nIns = S062IlScan.CountInstructions(m);
            if (nIns < 0) return "G552锚点④失败：Dispose 方法体不可读";
            if (nIns != 171)
                return "G552锚点④失败：Dispose 指令数=" + nIns + "，要求 171（★ 形态变了）";
            int cs = S062IlScan.CodeSize(m);
            if (cs != 525)
                return "G552锚点④失败：Dispose codeSize=" + cs + "，要求 525";

            return null;
        }

        public static void Clear()
        {
            folded = small = skips = faults = 0;
        }

        public static string Report()
        {
            return "G552 已合并同步点=" + folded + "｜在飞句柄<2 零动作=" + small + "｜解析不到而放行=" + skips + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G552 已合并同步点=" + folded + "｜在飞句柄<2 零动作=" + small +
                   "｜解析不到而放行=" + skips + "｜判据故障=" + faults;
        }
    }
}
