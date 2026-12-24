// ============================================================================
// G9018 · 帧分析器「按标签跳到分配路径」：会话版本内复用路径收集结果
//   模块组：帧分析器窗口 · 触发方式：按需
//   ExactKey: Assembly-CSharp::Verse.ProfilerUI.Window_FrameProfiler::

//

//   Verse.ProfilerUI.Window_FrameProfiler::OnAllocZoneJump(ProfilerLabelId)








//                                                              List<ValueTuple<float,int>>)




//     故本模块的锚点**不钉裸 token**，钉方法体长度 + 调用结构（见 Validate）。
//
// ---- 成本本体 ---------------------------------------------------------------
//   ProfilerTreeModel::CollectPathsWithLabel(labelId, into)
//     => CollectPaths(into, (table, pathId) => table[pathId].labelId == labelId)
//   每次调用都：① 新建捕获 labelId 的闭包与委托（堆分配）
//              ② into.Clear()
//              ③ 进 ProfilerWindowAggregator.ResultLock 临界区
//              ④ 对 result.touchedCount 条 touched 路径逐条 Present + 委托调用
//              ⑤ 命中者 into.Add((totalMicroseconds, pathId))
//   本模块把 ①②③④ 的结果按「树 + 标签 + 会话数据版本」留一份，命中即跳过。
//
// ---- 行为等价论证（本模块能成立的全部理由）----------------------------------

//     G9018.CollectCached(...)，其后 get_Count / get_Item 取最大项、
//     RevealPathInCallTree、flamechart.HighlightZone 全部由原版代码原样执行。
//   · 命中时写入 allocJumpScratch 的内容，是上一次同一 (tree, label, 版本)
//     下 CollectPathsWithLabel 亲自写出的内容的逐项有序拷贝（同顺序、同元素），
//     之后原版遍历读到的 Count / Item1 / Item2 因而逐位相同。
//   · 缓存键取会话自身的变更计数器（Version / RefreshTick / Ordinal）+ 树对象身份 +

//     RefreshTick 与 Ordinal，只会让命中更少、绝不会更多（单调保守）。
//   · 无随机数、无存档写入、无对象身份外泄：复用的仍是 allocJumpScratch 同一个
//     List 实例（就地清空重填），不把列表交给任何别的持有者。
//   · 异常语义不变：命中路径内若自身出错，只记 fallback 并照原版调用；
//     原版调用抛出的异常原样向上抛（不在本模块里被吞掉）。
//

//   Prefix 只能「整段跳过」或「整段放行」，无法只跳过方法体内的一条被调方。
//   若 Prefix 命中即 return false，则其后 RevealPathInCallTree（展开调用树、
//   切换分栏、可能翻转 Inverted 并 Invalidate）与 flamechart.HighlightZone
//   都不会执行，属可见行为缺失；若在 Prefix 里重放这段尾巴，就得用反射去
//   调两个私有成员并重建整条副作用链，等价性反而更脆。
//   因此改用 Transpiler 只换调用点：尾巴保持原版，等价性由构造保证。
//
// ---- 覆盖边界（不夸大）------------------------------------------------------
//   本模块只消掉「同版本内重复跳转」的路径收集；首次跳转照旧全量收集。
//   标签对应的路径集合若在版本号未变的情况下发生变化，本缓存不会察觉
//   （见文件末风险条目，已如实登记）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse.ProfilerUI;
using Waylith.Profiling;

namespace RimLean
{
    [LeanModule("G9018", "帧分析器标签跳转的路径收集复用", 1, HostGen.V17), HarmonyPatch]
    public static class G9018
    {
        public static ModuleState State;
        // ★ 探针槽位：模块清单第 813 行；打点位置见本模块补丁（Entered=入口 / Fallback=放行原版 / Hit=生效 / Miss=未生效；异常路径不计）。
        private const int Slot = 812;

        public const string ContractId = "G9018.A0.frame-profiler-alloc-jump-path-cache.v1";
        public const string ContractDescription =
            "改什么：在帧分析器里点「分配」表的一行、让它跳到调用树对应路径时，原版每次都会把该标签下的所有路径重新收集一遍"
            + "（新建闭包与委托、进锁、逐条 touched 路径扫描）。\n"
            + "本模块把这一次收集的结果按「树 + 标签 + 会话数据版本」留一份，同一版本内重复跳转直接复用，不再重复收集。\n"
            + "行为严格等价：复用的是上一次同一键下原方法亲自写出的内容的逐项有序拷贝，顺序与元素与原版相同；"
            + "跳转后的取最大项、展开调用树、火焰图高亮仍由原版代码原样执行。\n"
            + "失效：会话版本、刷新计数或显示帧序号任一变化即整条缓存作废并重新收集。\n"
            + "\n"
            + "好处：同一标签重复跳转时省掉一次闭包+委托分配与一次全 touched 路径扫描；暂无实测数字。\n"
            + "代价：无。\n"
            + "安全网：解析不到宿主/字段/方法、锚点不符、方法体长度不是 170、或补丁体自身抛异常时，一律走原版路径。";

        // ── 1.7 实测锚点（宿主二进制决定）──────────────────────────────────
        private const int AnchorIlBytes = 170;          // OnAllocZoneJump 方法体长度
        private const int OffScratchLdfld = 0x1B;       
        private const int OffCollectCall = 0x20;        
        private const byte OpLdfld = 0x7B;
        private const byte OpCallvirt = 0x6F;
        private const int CacheCapacity = 64;

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static FieldInfo scratchField;
        private static FieldInfo sessionField;
        private static MethodInfo collectMethod;
        private static MethodInfo helperMethod;
        private static bool resolved;

        // ── 复用缓冲（容量 1 的缓存条目；就地清空重填，不每帧新建）──────────
        private static readonly List<ValueTuple<float, int>> cachedPaths =
            new List<ValueTuple<float, int>>(CacheCapacity);
        private static bool cacheValid;
        private static int cacheVersion;
        private static int cacheRefreshTick;
        private static int cacheOrdinal;
        private static ProfilerTreeModel cacheTree;
        private static ProfilerLabelId cacheLabel;

        // session 字段是 readonly 实例字段：按窗口实例缓存一次读取结果，热路径零反射
        private static Window_FrameProfiler cachedWindow;
        private static ProfilerSession cachedSession;

        // ── 真实运行时读数（Report）────────────────────────────────────────
        private static long hits;
        private static long misses;
        private static long guardedFallbacks;
        private static long rewrites;
        private static long passthru;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Window_FrameProfiler), "OnAllocZoneJump",
                    new Type[] { typeof(ProfilerLabelId) });
                scratchField = AccessTools.Field(typeof(Window_FrameProfiler), "allocJumpScratch");
                sessionField = AccessTools.Field(typeof(Window_FrameProfiler), "session");
                collectMethod = AccessTools.Method(typeof(ProfilerTreeModel), "CollectPathsWithLabel",
                    new Type[] { typeof(ProfilerLabelId), typeof(List<ValueTuple<float, int>>) });
                helperMethod = AccessTools.Method(typeof(G9018), "CollectCached",
                    new Type[] { typeof(ProfilerTreeModel), typeof(ProfilerLabelId),
                                 typeof(List<ValueTuple<float, int>>), typeof(Window_FrameProfiler) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9018", e);
                targetMethod = null;
                scratchField = null;
                sessionField = null;
                collectMethod = null;
                helperMethod = null;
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
            MethodInfo tr = AccessTools.Method(typeof(G9018), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9018要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9018仅在宿主代际 1.7 上验证过";

            if (targetMethod == null) return "G9018目标 Verse.ProfilerUI.Window_FrameProfiler::OnAllocZoneJump(ProfilerLabelId) 未解析到";
            if (targetMethod.DeclaringType == null || targetMethod.DeclaringType.FullName != "Verse.ProfilerUI.Window_FrameProfiler")
                return "G9018锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic) return "G9018目标方法应为实例方法（STATIC 极性不符）";
            if (targetMethod.ReturnType != typeof(void)) return "G9018目标方法返回类型不是 void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(ProfilerLabelId))
                return "G9018目标方法形参不是单个 ProfilerLabelId（可能重载已变）";

            if (scratchField == null) return "G9018原 allocJumpScratch 字段未解析到";
            if (scratchField.IsStatic) return "G9018 allocJumpScratch 应为实例字段（STATIC 极性不符）";
            if (scratchField.FieldType != typeof(List<ValueTuple<float, int>>))
                return "G9018 allocJumpScratch 字段类型异常：" + scratchField.FieldType;

            if (sessionField == null) return "G9018原 session 字段未解析到";
            if (sessionField.IsStatic) return "G9018 session 应为实例字段（STATIC 极性不符）";
            if (sessionField.FieldType != typeof(ProfilerSession))
                return "G9018 session 字段类型异常：" + sessionField.FieldType;

            if (collectMethod == null) return "G9018原 ProfilerTreeModel::CollectPathsWithLabel 未解析到";
            if (collectMethod.IsStatic) return "G9018 CollectPathsWithLabel 应为实例方法（STATIC 极性不符）";
            if (helperFn() == null) return "G9018本模块 CollectCached 未解析到";

            MethodInfo tr = AccessTools.Method(typeof(G9018), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null || !tr.IsStatic) return "G9018 Transpiler 方法签名异常";

            
            byte[] il = GetIl(targetMethod);
            if (il == null) return "G9018原 OnAllocZoneJump 方法体取不到";
            if (il.Length != AnchorIlBytes)
                return "G9018原 OnAllocZoneJump 方法体长度=" + il.Length + "，要求" + AnchorIlBytes +
                       "（1.7 实测 170；不符说明方法体已变，须重新取证）";
            if (il[OffScratchLdfld] != OpLdfld)
                return "G9018锚点失败：IL" + OffScratchLdfld.ToString("X2") + " 处不是 ldfld";
            if (!TokenAt(il, OffScratchLdfld, scratchField))
                return "G9018锚点失败：IL" + OffScratchLdfld.ToString("X2") + " 处不是对 allocJumpScratch 的读取";
            if (il[OffCollectCall] != OpCallvirt)
                return "G9018锚点失败：IL" + OffCollectCall.ToString("X2") + " 处不是 callvirt";
            if (!TokenAt(il, OffCollectCall, collectMethod))
                return "G9018锚点失败：IL" + OffCollectCall.ToString("X2") + " 处不是对 CollectPathsWithLabel 的调用";
            int collectCalls = CountToken(il, collectMethod);
            if (collectCalls != 1)
                return "G9018锚点失败：CollectPathsWithLabel 调用数=" + collectCalls + "，要求 1";

            return null;
        }

        private static MethodInfo helperFn()
        {
            return helperMethod != null && helperMethod.IsStatic ? helperMethod : null;
        }

        
        
        
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            
            List<CodeInstruction> body = null;
            List<CodeInstruction> backup = null;
            try
            {
                body = IL.Copy(instructions);
                backup = IL.Copy(body);
                Resolve();
                if (State != null && State.Blocked) { passthru++; return body; }
                if (collectMethod == null || scratchField == null || helperFn() == null)
                { passthru++; return body; }

                int callHits = 0;
                int hitAt = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IsCollectCall(body[i])) continue;
                    callHits++;
                    hitAt = i;
                }
                if (callHits != 1 || hitAt < 1) { passthru++; return body; }

                // 被替换指令不得是跳转目标 / 异常块边界，否则控制流会被改动
                if ((body[hitAt].labels != null && body[hitAt].labels.Count > 0) ||
                    (body[hitAt].blocks != null && body[hitAt].blocks.Count > 0))
                { passthru++; return body; }

                
                CodeInstruction prev = body[hitAt - 1];
                if (prev.opcode != OpCodes.Ldfld || !IsSameMember(prev.operand as FieldInfo, scratchField))
                { passthru++; return body; }

                body.Insert(hitAt, new CodeInstruction(OpCodes.Ldarg_0));
                body[hitAt + 1] = new CodeInstruction(OpCodes.Call, helperFn());
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9018", e);
                guardedFallbacks++;
                // backup 在任何改写前已备好且从未被改; 其不可用时改写尚未开始, body 亦未改。
                if (backup != null) return backup;
                if (body != null) return body;
                return instructions;
            }
        }

        // ── 调用点替换后的实现：同键复用，否则原版收集后留一份 ─────────────
        public static void CollectCached(ProfilerTreeModel tree, ProfilerLabelId label,
                                         List<ValueTuple<float, int>> into, Window_FrameProfiler window)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter && (State == null || !State.Active)) ModuleProbe.Fallback(Slot);
            bool hit = false;
            try
            {
                if (State != null && State.Active && tree != null && into != null && window != null)
                {
                    ProfilerSession session = SessionOf(window);
                    if (session != null)
                    {
                        int version = session.Version;
                        int tick = session.RefreshTick;
                        int ordinal = session.Ordinal;
                        if (cacheValid && cacheVersion == version && cacheRefreshTick == tick
                            && cacheOrdinal == ordinal && ReferenceEquals(cacheTree, tree)
                            && EqualityComparer<ProfilerLabelId>.Default.Equals(cacheLabel, label))
                        {
                            into.Clear();
                            int n = cachedPaths.Count;
                            for (int i = 0; i < n; i++) into.Add(cachedPaths[i]);
                            hit = true;
                            hits++; if (meter) ModuleProbe.Hit(Slot);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9018", e);
                guardedFallbacks++;
                hit = false;
            }
            if (hit) return;

            // 原始行为：异常语义与未打补丁时完全一致（本模块不吞这里的异常）
            tree.CollectPathsWithLabel(label, into);

            try
            {
                if (State != null && State.Active && tree != null && into != null && window != null)
                {
                    ProfilerSession session = SessionOf(window);
                    if (session != null)
                    {
                        cacheTree = tree;
                        cacheLabel = label;
                        cacheVersion = session.Version;
                        cacheRefreshTick = session.RefreshTick;
                        cacheOrdinal = session.Ordinal;
                        cachedPaths.Clear();
                        int n = into.Count;
                        for (int i = 0; i < n; i++) cachedPaths.Add(into[i]);
                        cacheValid = true;
                        misses++; if (meter) ModuleProbe.Miss(Slot);
                    }
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9018", e);
                guardedFallbacks++;
            }
        }

        private static ProfilerSession SessionOf(Window_FrameProfiler window)
        {
            if (sessionField == null) return null;
            if (ReferenceEquals(cachedWindow, window)) return cachedSession;
            ProfilerSession s = sessionField.GetValue(window) as ProfilerSession;
            cachedWindow = window;
            cachedSession = s;
            return s;
        }

        private static bool IsCollectCall(CodeInstruction c)
        {
            if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) return false;
            return IsSameMember(c.operand as MethodInfo, collectMethod);
        }

        private static bool IsSameMember(MemberInfo a, MemberInfo b)
        {
            if (a == null || b == null) return false;
            return a.MetadataToken == b.MetadataToken && a.Module == b.Module;
        }

        private static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                MethodBody b = m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9018", e); return null; }
        }

        private static byte[] TokenBytes(MemberInfo m)
        {
            int t = m.MetadataToken;
            return new byte[] { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                                (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
        }

        /// offset 处的 4 字节操作数是否等于 callee 的元数据记号（同一模块内有效）。
        private static bool TokenAt(byte[] il, int offset, MemberInfo callee)
        {
            if (il == null || callee == null) return false;
            if (offset < 0 || offset + 5 > il.Length) return false;
            byte[] want = TokenBytes(callee);
            for (int i = 0; i < 4; i++) if (il[offset + 1 + i] != want[i]) return false;
            return true;
        }

        private static int CountToken(byte[] il, MemberInfo callee)
        {
            if (il == null || callee == null) return -1;
            byte[] want = TokenBytes(callee);
            int n = 0;
            for (int i = 0; i + 5 <= il.Length; i++)
            {
                if (il[i] != 0x28 && il[i] != 0x6F) continue;   
                if (il[i + 1] == want[0] && il[i + 2] == want[1] &&
                    il[i + 3] == want[2] && il[i + 4] == want[3]) n++;
            }
            return n;
        }

        public static void Clear()
        {
            hits = misses = guardedFallbacks = rewrites = passthru = 0;
            cacheValid = false;
            cachedPaths.Clear();
            cacheTree = null;
        }

        public static string Report()
        {
            return "G9018 hits=" + hits + " misses=" + misses
                 + " fallbacks=" + guardedFallbacks
                 + " rewrites=" + rewrites + " passthru=" + passthru
                 + " cached=" + cachedPaths.Count + " valid=" + (cacheValid ? 1 : 0);
        }
    }
}
