// ============================================================================
// G9038 · 动画关键帧取键帧：线性扫描 → 缓存快照 + lower_bound
//


// 宿主规模 : CODE_SIZE=198B | INSNS=75 | back_branches=1 | branches=5 | calls=15


// 契约族   : VC-RH-ANIMATION_KEYFRAME_LINEAR_SCAN（与 G9037 同一规则族、目标方法不同、互不重叠）

//













//   ⇒ 全部 6 次 get_Item / 2 次 get_Count 都作用在**同一个** part.keyframes 引用上

//     方法体内**没有别的数据来源**，返回值恒为表里某个元素本身（引用）或 null。
//
// ── 为什么可以改（严格等价性论证）────────────────────────────────────────
//   记号：L = part.keyframes（同一引用），T[i] = L[i].tick，n = L.Count。
//   本模块只在「快照与当前 L 一致（同一引用 + _version + Count）」且「T 非降序」时接管。
//   (0) 空表：原版在 L[0] 上抛越界异常 ⇒ 本模块**放行原版**，异常照抛。
//   (1) T 非降序不成立（含元素为 null）：一律放行原版。
//   (2) tick <= T[0]：原版返 L[0]；本模块同判同返 items[0]。
//   (3) tick >= T[n-1]：原版**先判后返**最后一个元素（末值有重复时也返最后一个）。
//       本模块把这条判在二分之前、同样返 items[n-1] ⇒ 重复末值下元素身份一致。
//   (4) 其余 T[0] < tick < T[n-1]：原版循环从 i=0 起找首个 T[i] >= tick；因 T[0] < tick，


//         故首个 T[i] >= tick 必在 [1, n-1] 内、二分与该首次命中同下标；该结论不靠推理交差，由运行时影子比对逐次验证（见下）。
//   (5) 原版 Log.Error 分支在 (2)(3)(4) 覆盖下**不可达**（有序时 lower_bound 必有解）；
//       若理论上越界，本模块放行原版，绝不自己造返回值。
//   ⇒ 返回值集合与元素身份逐位一致；不重排、不改任何被遍历对象。
//
// ── 缓存与失效（生命周期）────────────────────────────────────────────────
//   · 快照按**表引用**存放（ConditionalWeakTable，弱键）：表被 GC 时快照同亡，
//     不跨存档、不拦 GC，随 AnimationDef 生命周期走。
//   · 失效判据 = 同一引用 + List<T>._version（Add/Remove/Insert/Clear/索引器赋值都自增）
//     + Count。三者任一变化即重建。
//   · ⚠ 未封闭面：若有人**原地改** L[i].tick 而**不动表**，_version 不变 ⇒ 快照会陈旧。
//     对策：前 2048 次调用逐次影子比对，之后每 8192 次再抽一次；一旦不一致立即停用。
//   · 无逐帧分配：快照数组只在重建时分配，热路径只读。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────
//   · 锚点不合格（类型/签名/字段/tick 成员/_version/IL 取值次数）⇒ Validate 非 null ⇒ 整模块不挂载。
//   · 表乱序 / 空表 / 元素 null / 部件类型不符 / 字段取不到 ⇒ 放行原版。
//   · 影子比对不一致 ⇒ 立刻停用（fastDisabled + Gate.Block）。
//   · 补丁体抛异常 ⇒ 放行原版（return true）。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G9038", "动画关键帧取键帧：线性扫描改缓存二分定位", 1, HostGen.V17)]
    public static class G9038
    {
        public static ModuleState State;
        private const int Slot = 699;
        public const string ContractId = "G9038.VC-RH-ANIMATION-KEYFRAME-LINEAR-SCAN.keyframes-lower-bound.v1";
        public const string ContractDescription =
            "改什么：动画播放时，每个渲染帧、每个身体部件都要在关键帧表里按当前 tick 找一个关键帧。\n"
            + "怎么走：原版每次都从表头一个个比到第一个不早于当前 tick 的元素，期间反复取表的长度、反复按下标取元素。\n"
            + "为什么白跑：表在一次动画载入后就不再变，答案只取决于（这张表、这个 tick）。\n"
            + "好处：本模块把「每帧线性扫」改成「表变了才重建一次快照，之后二分定位」。\n"
            + "不改变什么：返回的仍是同一个关键帧对象（引用相等）；「早于首帧返首帧、晚于末帧返末帧」\n"
            + "的钳制逐字保留；表乱序、空表、元素为空、部件类型不符，一律交还原版（原版该抛的异常照抛）。\n"
            + "安全网：挂载前核对锚点（静态、返回类型、参数、keyframes 字段、_version 字段、tick 成员、\n"
            + "IL 里对 List 的取值次数）；前 ... 次调用与之后每 ... 次调用做影子比对\n"
            + "（原版结果与二分结果必须引用相等），不一致立即停用；补丁体抛异常一律放行原版。";

        // ── 权威 IL 读数里的锚点数字（硬值见 Report，校验取下界以免宿主小漂移即全盘否决）──
        private const int EvidenceCodeSize = 198;      // 记录用：198 B / 75 条指令
        private const int EvidenceGetItemCalls = 6;    // 记录用
        private const int EvidenceGetCountCalls = 2;   // 记录用
        private const int MinHookableCodeSize = 64;    // 实测：可挂载(>64B)
        private const int ShadowCalls = 2048;          // 挂载后前 N 次调用逐次影子比对
        private const int VerifyEvery = 8192;          // 之后每 N 次调用再抽一次影子比对

        // ── 解析结果（全部惰性：禁止在静态构造里读 DefDatabase/Find.*）──────────
        private static Type workerType;
        private static Type partType;
        private static MethodInfo targetMethod;
        private static FieldInfo keyframesField;
        private static MemberInfo tickMember;
        private static FieldInfo versionField;
        private static Func<List<Keyframe>, int> versionGetter;
        private static bool resolved;

        // 锚点实测读数（只读展示，不参与放行判定）
        private static int anchorCodeSize = -1;
        private static string anchorNormSha = "";
        private static int anchorItemCalls = -1;
        private static int anchorCountCalls = -1;

        private static long calls, fastHits, fallbacks, faults, shadowChecks, shadowMismatches, snapshotBuilds;

        private sealed class Snap
        {
            public Keyframe[] Items;
            public int[] Ticks;
            public int Version;
            public int Count;
            public bool Sorted;
        }

        private static ConditionalWeakTable<List<Keyframe>, Snap> snaps =
            new ConditionalWeakTable<List<Keyframe>, Snap>();
        private static List<Keyframe> lastList;
        private static Snap lastSnap;

        // 影子通道：Prefix 算出候选、Postfix 与原版结果比对
        private static Keyframe pending;
        private static bool pendingValid;
        private static int shadowRemaining = ShadowCalls;
        private static int callsUntilVerify = VerifyEvery;
        private static bool fastDisabled;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            workerType = AccessTools.TypeByName("Verse.AnimationWorker_Keyframes");
            if (workerType != null)
                targetMethod = AccessTools.Method(workerType, "GetKeyframeForTick",
                    new Type[] { typeof(int), typeof(AnimationPart) });
            partType = AccessTools.TypeByName("Verse.KeyframeAnimationPart");
            if (partType != null) keyframesField = AccessTools.Field(partType, "keyframes");
            tickMember = FindTickMember(typeof(Keyframe));
            versionField = typeof(List<Keyframe>).GetField("_version", BindingFlags.Instance | BindingFlags.NonPublic);
            versionGetter = BuildVersionGetter(versionField);
        }

        private static MemberInfo FindTickMember(Type t)
        {
            if (t == null) return null;
            FieldInfo f = AccessTools.Field(t, "tick");
            if (f != null) return f;
            return AccessTools.Property(t, "tick");
        }

        /// <summary>把 List&lt;T&gt;._version 读成无装箱的委托；失败返回 null（Validate 会拒绝挂载）。</summary>
        private static Func<List<Keyframe>, int> BuildVersionGetter(FieldInfo f)
        {
            if (f == null || f.IsStatic || f.FieldType != typeof(int)) return null;
            try
            {
                DynamicMethod dm = new DynamicMethod("G9038_ListVersion", typeof(int),
                    new Type[] { typeof(List<Keyframe>) }, typeof(G9038).Module, true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, f);
                il.Emit(OpCodes.Ret);
                return (Func<List<Keyframe>, int>)dm.CreateDelegate(typeof(Func<List<Keyframe>, int>));
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9038", e); return null; }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase t = targetMethod;
            if (t == null || harmony == null) return;
            MethodInfo pre = typeof(G9038).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9038).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(t,
                prefix: pre == null ? null : new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9038 仅支持 RimWorld 1.7";
            if (workerType == null) return "G9038 找不到 Verse.AnimationWorker_Keyframes";
            if (targetMethod == null) return "G9038 目标方法 AnimationWorker_Keyframes.GetKeyframeForTick(int,AnimationPart) 缺失";
            if (!targetMethod.IsStatic) return "G9038 目标方法应为静态（IL 实测：protected static）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null) return "G9038 目标不是 MethodInfo";
            if (mi.ReturnType != typeof(Keyframe))
                return "G9038 目标返回类型=" + mi.ReturnType.FullName + "，要求 Verse.Keyframe";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(int) || ps[1].ParameterType != typeof(AnimationPart))
                return "G9038 目标参数签名异常（要求 (int, Verse.AnimationPart)）";
            if (!typeof(Keyframe).IsClass) return "G9038 Verse.Keyframe 不是引用类型（影子比对按引用相等，前提不成立）";

            if (partType == null) return "G9038 找不到 Verse.KeyframeAnimationPart";
            if (keyframesField == null) return "G9038 读不到 KeyframeAnimationPart.keyframes";
            if (keyframesField.IsStatic) return "G9038 keyframes 字段不应是静态";
            if (keyframesField.FieldType != typeof(List<Keyframe>))
                return "G9038 keyframes 字段类型=" + keyframesField.FieldType + "，要求 List<Keyframe>";
            if (tickMember == null) return "G9038 读不到 Keyframe.tick";
            FieldInfo tf = tickMember as FieldInfo;
            PropertyInfo tp = tickMember as PropertyInfo;
            if (tf != null && tf.IsStatic) return "G9038 Keyframe.tick 不应是静态字段";
            if (tp != null)
            {
                MethodInfo getter = tp.GetGetMethod(true);
                if (getter == null || getter.IsStatic) return "G9038 Keyframe.tick 属性异常（无实例 getter）";
            }
            if (versionField == null) return "G9038 读不到 List<Keyframe>._version";
            if (versionField.IsStatic || versionField.FieldType != typeof(int))
                return "G9038 List<Keyframe>._version 形状异常";
            if (versionGetter == null) return "G9038 无法为 List<Keyframe>._version 建立取值委托";

            // ── IL 指纹：宿主方法未漂移 ──────────────────────────────────────
            int codeSize; string norm; string err;
            if (Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
            {
                anchorCodeSize = codeSize;
                anchorNormSha = norm;
                if (codeSize < MinHookableCodeSize)
                    return "G9038 目标方法体仅 " + codeSize + " 字节，实测为 " + EvidenceCodeSize + " B（要求 >" + MinHookableCodeSize + " B）";
            }
            else anchorNormSha = "IL不可读:" + (err == null ? "?" : err);

            MethodInfo mItem = AccessTools.Method(typeof(List<Keyframe>), "get_Item", new Type[] { typeof(int) });
            MethodInfo mCount = AccessTools.PropertyGetter(typeof(List<Keyframe>), "Count");
            anchorItemCalls = CountCallsTo(targetMethod, mItem);
            anchorCountCalls = CountCallsTo(targetMethod, mCount);
            if (anchorItemCalls < 2)
                return "G9038 目标体内 List<Keyframe>::get_Item 调用=" + anchorItemCalls + "，要求>=2（线性扫描前提不成立）";
            if (anchorCountCalls < 1)
                return "G9038 目标体内 List<Keyframe>::get_Count 调用=" + anchorCountCalls + "，要求>=1";

            MethodInfo mPre = typeof(G9038).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPre == null) return "G9038 Prefix 方法缺失";
            MethodInfo mPost = typeof(G9038).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (mPost == null) return "G9038 Postfix 方法缺失";
            return null;
        }

        // ── 快照缓存 ─────────────────────────────────────────────────────────
        private static Snap GetSnap(List<Keyframe> list)
        {
            int version = versionGetter(list);
            Snap s = lastSnap;
            if (s != null && ReferenceEquals(lastList, list) && s.Version == version && s.Count == list.Count)
                return s;
            if (snaps.TryGetValue(list, out s) && s != null && s.Version == version && s.Count == list.Count)
            {
                lastList = list;
                lastSnap = s;
                return s;
            }
            s = Build(list, version);
            if (s == null) return null;
            snaps.Remove(list);
            snaps.Add(list, s);
            snapshotBuilds++;
            lastList = list;
            lastSnap = s;
            return s;
        }

        private static Snap Build(List<Keyframe> list, int version)
        {
            int n = list.Count;
            Snap s = new Snap();
            s.Version = version;
            s.Count = n;
            s.Items = new Keyframe[n];
            s.Ticks = new int[n];
            s.Sorted = n > 0;
            for (int i = 0; i < n; i++)
            {
                Keyframe k = list[i];
                if (k == null) { s.Sorted = false; return s; }   // 原版会在 k.tick 上抛 NRE ⇒ 交还原版
                s.Items[i] = k;
                int tv = TickOf(k);
                s.Ticks[i] = tv;
                if (i > 0 && tv < s.Ticks[i - 1]) s.Sorted = false;
            }
            // 重建期间若表被改（tick 是属性时其 getter 可能动表）⇒ 作废快照，宁可不用
            if (versionGetter(list) != version) s.Sorted = false;
            return s;
        }

        private static int TickOf(Keyframe k)
        {
            FieldInfo f = tickMember as FieldInfo;
            if (f != null) return (int)f.GetValue(k);
            PropertyInfo p = tickMember as PropertyInfo;
            if (p != null) return (int)p.GetValue(k, null);
            throw new MissingMemberException("Keyframe.tick");
        }

        
        private static int LowerBound(int[] ticks, int n, int t)
        {
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (ticks[mid] < t) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        // ── 补丁体 ───────────────────────────────────────────────────────────
        // 静态目标按位置绑定：__0=tick、__1=part（不依赖宿主参数名，参数名一改也不会失配）
        private static bool Prefix(int __0, AnimationPart __1, ref Keyframe __result)
        {
            int tick = __0;
            AnimationPart p = __1;
            pendingValid = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (fastDisabled) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }
                if (p == null || keyframesField == null || versionGetter == null || tickMember == null)
                { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }
                object part = p;
                if (!keyframesField.DeclaringType.IsInstanceOfType(part)) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }
                List<Keyframe> list = keyframesField.GetValue(part) as List<Keyframe>;
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }

                Snap s = GetSnap(list);
                if (s == null || !s.Sorted || s.Count == 0) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }

                int n = s.Count;
                int t = tick;
                Keyframe candidate;
                if (t <= s.Ticks[0]) candidate = s.Items[0];
                else if (t >= s.Ticks[n - 1]) candidate = s.Items[n - 1];
                else
                {
                    int idx = LowerBound(s.Ticks, n, t);
                    if (idx < 0 || idx >= n) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }
                    candidate = s.Items[idx];
                }

                if (callsUntilVerify > 0) callsUntilVerify--;
                if (shadowRemaining > 0 || callsUntilVerify <= 0)
                {
                    if (shadowRemaining > 0) shadowRemaining--; else callsUntilVerify = VerifyEvery;
                    shadowChecks++;
                    pending = candidate;
                    pendingValid = true;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;                       // 影子模式：让原版照跑，Postfix 比对
                }
                __result = candidate;
                if (meter) ModuleProbe.Hit(Slot);
                fastHits++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9038.取键帧二分/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(ref Keyframe __result)
        {
            if (!pendingValid) return;
            pendingValid = false;
            if (fastDisabled) return;
            if (ReferenceEquals(pending, __result)) return;
            shadowMismatches++;
            fastDisabled = true;
            try
            {
                Gate.Block(State, "G9038.影子校验不一致：二分=" + Describe(pending) + " 原版=" + Describe(__result));
            }
            catch { }
        }

        private static string Describe(Keyframe k)
        {
            if (k == null) return "null";
            try { return "tick=" + TickOf(k); }
            catch (Exception e) { Probe.ReportException(Slot, "G9038", e); return k.GetType().Name; }
        }

        // ── 诊断 ─────────────────────────────────────────────────────────────
        public static string Report()
        {
            return "G9038 调用=" + calls + "｜二分命中=" + fastHits + "｜放行原版=" + fallbacks
                + "｜影子比对=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                + "｜故障=" + faults + "｜快照重建=" + snapshotBuilds + "｜影子余额=" + shadowRemaining
                + "｜锚点 codeSize=" + anchorCodeSize + " norm=" + anchorNormSha
                + " get_Item=" + anchorItemCalls + " get_Count=" + anchorCountCalls
                + "（实测 " + EvidenceCodeSize + "B/" + EvidenceGetItemCalls + "/" + EvidenceGetCountCalls + "）";
        }

        public static string Diagnostics() { return Report(); }

        public static void Clear()
        {
            calls = fastHits = fallbacks = faults = shadowChecks = shadowMismatches = snapshotBuilds = 0;
            shadowRemaining = ShadowCalls;
            callsUntilVerify = VerifyEvery;
            fastDisabled = false;
            pendingValid = false;
            pending = null;
            lastList = null;
            lastSnap = null;
            snaps = new ConditionalWeakTable<List<Keyframe>, Snap>();
        }

        // ── 辅助：数「host 方法体里调用 callee 几次」（不裸比 MetadataToken）──────
        private static int CountCallsTo(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            byte[] il;
            try
            {
                MethodBody b = host.GetMethodBody();
                if (b == null) return -1;
                il = b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9038", e); return -1; }
            if (il == null) return -1;
            Module m = host.Module;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G9038", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G9038", e); }
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                byte op = il[i];
                if (op != 0x28 && op != 0x6F && op != 0x73) continue;
                int tok = BitConverter.ToInt32(il, i + 1);
                MethodBase res = null;
                try { res = m.ResolveMethod(tok, ta, ma); } catch (Exception e) { Probe.ReportException(Slot, "G9038", e); res = null; }
                if (res == null || res.Name != callee.Name) continue;
                if (SameDeclaringType(res.DeclaringType, callee.DeclaringType)) n++;
            }
            return n;
        }

        private static bool SameDeclaringType(Type a, Type b)
        {
            if (a == null || b == null) return false;
            if (a == b) return true;
            if (a.IsGenericType && b.IsGenericType) return a.GetGenericTypeDefinition() == b.GetGenericTypeDefinition();
            return a.FullName == b.FullName;
        }
    }
}
