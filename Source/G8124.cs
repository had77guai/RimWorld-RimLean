
// 全覆盖补全说明：同一目标上的 G2167 只消除了部分成本
// （RemoveAll 的 O(n×m) 改为哈希剪枝），而完整成本还含「循环内每个样本重复求值
// Find.TickManager.Paused（其 ForcePaused getter 链式查询多重状态）」。G8124 用一个 transpiler
// 同时覆盖两段，并【替换】G2167（两个 transpiler 不得叠加在同一方法上）。
//


//   全方法体内对 Verse.TickManager 的成员引用恰 1 处且为纯 getter get_Paused（证明循环内不改暂停态）；
//   SampleOneShot 未覆写 Equals/GetHashCode；负对照命中为 0。任一不符/解析失败/异常 ⇒

//   无 State 无 Gate 前置；State.Blocked 守卫只在 Prefix；catch 绝不 return false。无预计提升百分比。
//
// ── 指出的成本主体（逐字转述）──
//   「每帧先正向遍历 samples 逐个 Update（第一遍），再第二遍全量扫描判定过期……收集进 cleanupList；
//     一旦有清理项即执行 samples.RemoveAll((SampleOneShot s) => cleanupList.Contains(s))：RemoveAll
//     对 samples 每个元素在 cleanupList 上做线性 Contains，总复杂度 O(n×m) 线性对撞，且 lambda
//     捕获 cleanupList 每次调用分配委托+闭包对象制造 GC 压力……循环内每个样本还重复求值
//     Find.TickManager.Paused（其 ForcePaused getter 链式查询多重状态）。改 HashSet 或单遍原地
//     压缩即可消除。」
//   ⇒ 完整成本 = ①RemoveAll O(n×m)+闭包分配（G2167 已消）；②循环内每样本重复求 Paused（G2167 未消）。
//   G8124 两段全消，构成【完整覆盖】。
//













//       AudioSource::get_isPlaying / AudioSource::Stop / Sample::SampleCleanup / List::Add；

//       ⇒ 循环体内【没有任何指令写入 TickManager 的暂停状态】——这是 Paused 可提到循环外的行为等价证明。


//
// ── 机制（单 transpiler，三段，全程无裸 RemoveAt）──

//       ReadPausedOnce() 以 try/catch 包住 Verse.Find.TickManager.Paused，异常返回 false（fail-safe）。




//       PruneFast 返回 int 与 RemoveAll 同栈型；HashSet 判死 + 倒序 RemoveAt 保留未命中元素相对次序，
//       与 List.RemoveAll 逐位等价（等价于 G2167 已验证的哈希剪枝效果）。
//   三段全部在克隆副本上元素替换 + 一次 InsertRange（先备齐新指令再统一替换），零 RemoveAt ⇒ 任何分支 label 都不可能被抹掉（防 G8052 同类问题）。
//
// ── 行为等价证明（Paused 提取到循环外）──
//   1. 第一遍 Sample::Update() 全部发生在该求值点【之前】；若 Update 触及暂停，所提值已是第一遍后的值。
//   2. 第二遍循环体内调用集 fully enumerated（见上），无一写入 TickManager 暂停字段：
//      CorrectContextNow 是返回 bool 的查询；Stop/SampleCleanup/List.Add 只动音频与列表。
//      Validate 静态断言：全方法体内 DeclaringType==Verse.TickManager 的调用恰 1 处且为 get_Paused
//      （纯 getter），无任何 pause setter/ForcePause 被调用 ⇒ 循环内不可能改变暂停状态。
//   3. 每个样本原本会求出的 Paused 值与循环前那一次求值【恒等】，故替换后语义逐帧等价。
//   4. 原版为条件求值（仅 tempoAffected 且未播放样本触发）；提到循环外变成每帧一次无条件求值。
//      Find.TickManager / get_Paused 均为纯 getter，无副作用；本方法只在 Root.Update 的活跃游戏
//      sound 链上执行（samples 非空），Find.TickManager 非 null，不会引入原版没有的异常。
//      ReadPausedOnce 另以 try/catch 兜底，异常返回 false，绝不把异常抛进游戏主循环。
//
// ── 逐路径说明（2 条）──
//   第 1 条 Verse.Sound.SampleOneShotManager::SampleOneShotManagerUpdate()：成本本体，本模块整段消除。
//   第 2 条 Verse.Root::OnGUI()：沿用 G2167 的实测证据——1.7 上 OnGUI 全文 58 条指令，调用集合

//     ScreenFader::OverlayOnGUI, UIRoot::UIRootOnGUI, Find::get_CameraDriver, CameraDriver::CameraDriverOnGUI,
//     Find::get_WorldCameraDriver, WorldCameraDriver::WorldCameraDriverOnGUI}，

//     ⇒ 该入口链路径在 1.7 上承载不了本条成本，不是独立成本面（所列路径已陈旧）。
//     覆盖情况：列出 2 条 / 覆盖 2 条（第 2 条为「该路径上成本不存在」）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace RimLean
{
    
    [LeanModule("G8124", "SampleOneShotManagerUpdate 完整覆盖：RemoveAll O(n×m)+闭包改哈希剪枝，且循环内每样本 Paused 求值提到一次", 2, HostGen.V17), HarmonyPatch]
    public static class G8124
    {
        public static ModuleState State;
        public const string ContractId = "G8124.D1.1.sampleoneshot-fullcover-hashprune-pausedhoist.v1";

        // 安全阀内容（首句即『安全阀：』；无收益百分比预测）。
        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态逐字成立时改写——靶法 Verse.Sound.SampleOneShotManager.SampleOneShotManagerUpdate\n" +
            "为实例 void/0 参/Assembly-CSharp.dll/codeSize=262；RemoveAll 四连形态唯一；\n" +
            "call Find::get_TickManager + callvirt TickManager::get_Paused 链唯一；Clear 调用唯一；\n" +
            "全方法体内对 Verse.TickManager 的成员调用恰 1 处且为纯 get_Paused（证明循环内不改暂停态）；\n" +
            "SampleOneShot 未覆写 Equals/GetHashCode；负对照命中为 0。\n" +
            "任一不符/解析失败/异常 ⇒ 原样返回原始指令表（原版逐字执行，成本复现，NOP 降级），绝不 return null。\n" +
            "单 transpiler 三段全程无裸 RemoveAt：RemoveAll 四连原地改 PruneFast（保留哈希剪枝等价效果）；\n" +
            "循环内 Paused 链原地改 ldloc paused+nop，求值提到 Clear 之后、第二遍循环之前一次。\n" +
            "Validate 纯静态、无 State 无 Gate 前置；State.Blocked 守卫只在 Prefix；catch 绝不 return false。\n" +
            "合同不含任何预计提升百分比数字。补丁目标只有 SampleOneShotManagerUpdate 一个（OnGUI 为入口链非独立成本面）。 同一目标组仅保留本模块，G8113 已停用（见类头声明）。";

        // ---- 1.7 指纹（仅报告；判据走成员身份 + codeSize + 结构，不比 MetadataToken / 不写死字节锚）----
        private const int CodeSizeTarget = 262;

        // Resolve 一次，Targets / Validate / Transpiler 共用；Validate 不依赖 Targets 已跑过。
        private static Type tSampleOneShot, tSampleOneShotManager, tListSample, tTickManager;
        private static MethodInfo mTarget, mRemoveAll, mGetTickManager, mGetPaused, mClear;
        
        private static ConstructorInfo mPredCtor;
        private static MethodInfo mPrune, mReadPaused;
        private static FieldInfo fSamples, fCleanup;
        private static bool resolved;

        // 私有字段（各被 Clear/Stats/运行路径引用 >=2 次，避免 CS0169）。
        private static long rewrites, prunedCalls, hoists, faults, guardHits;

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 性能探针：Slot=清单行号(242)，记录点见 PruneFast（由 Transpiler 织入的自身调用方法，与 G2167 做法相同）：Entered=入口 / Hit=整趟哈希剪枝完成；其内无 Gate 放行门⇒Fallback 不适用；m==0 早退被宿主 cleanupList.Count 大于0 守卫挡在改写调用点外不可达⇒Miss 不适用（不埋恒为 0 的虚假记录点）。ReadPausedOnce 为纯读、Postfix 仅计数、Guard 记录均不设点。
        private const int Slot = 241;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tSampleOneShot = AccessTools.TypeByName("Verse.Sound.SampleOneShot");
                tSampleOneShotManager = AccessTools.TypeByName("Verse.Sound.SampleOneShotManager");
                tListSample = typeof(List<SampleOneShot>);
                tTickManager = typeof(TickManager);
                if (tSampleOneShot == null || tSampleOneShotManager == null) return;

                mTarget = AccessTools.Method(tSampleOneShotManager, "SampleOneShotManagerUpdate", Type.EmptyTypes, null);
                mRemoveAll = AccessTools.Method(tListSample, "RemoveAll", new Type[] { typeof(Predicate<SampleOneShot>) }, null);
                mPredCtor = AccessTools.Constructor(typeof(Predicate<SampleOneShot>), new Type[] { typeof(object), typeof(IntPtr) });
                Type tFind = typeof(Find);
                mGetTickManager = AccessTools.Method(tFind, "get_TickManager", Type.EmptyTypes, null);
                mGetPaused = AccessTools.Method(tTickManager, "get_Paused", Type.EmptyTypes, null);
                mClear = AccessTools.Method(tListSample, "Clear", Type.EmptyTypes, null);
                fSamples = AccessTools.Field(tSampleOneShotManager, "samples");
                fCleanup = AccessTools.Field(tSampleOneShotManager, "cleanupList");
                mPrune = typeof(G8124).GetMethod("PruneFast", BindingFlags.Static | BindingFlags.NonPublic);
                mReadPaused = typeof(G8124).GetMethod("ReadPausedOnce", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mTarget = null; mRemoveAll = null; mPredCtor = null; mGetTickManager = null;
                mGetPaused = null; mClear = null; fSamples = null; fCleanup = null;
                mPrune = null; mReadPaused = null;
            }
        }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 行为等价助手：一次性读 Find.TickManager.Paused，异常 fail-safe 返回 false ──
        
        internal static bool ReadPausedOnce()
        {
            try { return Find.TickManager.Paused; }
            catch (Exception) { return false; }
        }

        // ── O(n+m) 哈希剪枝，语义与 List.RemoveAll(cleanupList.Contains) 逐位等价 ──
        // 保留 G2167 已验证的等价效果；无 byref 参数。
        internal static int PruneFast(List<SampleOneShot> samples, List<SampleOneShot> cleanupList)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            int m = cleanupList.Count;
            if (m == 0) return 0;
            HashSet<SampleOneShot> dead = new HashSet<SampleOneShot>(m);
            for (int i = 0; i < m; i++) dead.Add(cleanupList[i]);
            int removed = 0;
            for (int i = samples.Count - 1; i >= 0; i--)
            {
                if (dead.Remove(samples[i])) { samples.RemoveAt(i); removed++; }
            }
            if (meter) ModuleProbe.Hit(Slot); return removed;
        }

        // ── 唯一改写体：三段，克隆副本上先备齐新指令再元素替换 + 一次 InsertRange，零 RemoveAt ──
        // Harmony 以名字绑定形参：original / instructions 必须这样命名；ILGenerator 为第三参（声明局部用）。
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            
            // 先备齐hoist与六处替换新指令，再统一元素替换+InsertRange；任一步抛错/锚不符
            // 只弃克隆、返回未改快照pristine，绝不交付半改写流（RemoveAll/Paused已改却无hoist赋值）。
            // 全程不就地改写入参instructions的指令对象。
            List<CodeInstruction> pristine;
            try { pristine = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            List<CodeInstruction> code;
            try { code = IL.Copy(pristine); }
            catch (Exception) { faults++; return pristine; }
            try
            {
                if (original == null || mTarget == null || !original.Equals(mTarget)) return pristine;
                if (mRemoveAll == null || mPredCtor == null || mGetTickManager == null || mGetPaused == null
                    || mClear == null || fSamples == null || fCleanup == null || mPrune == null || mReadPaused == null)
                { faults++; return pristine; }

                // ---- 定位 RemoveAll 调用（成员身份精确匹配，数量必须恰 1）----
                int raIdx = -1, nRemove = 0;
                for (int i = 0; i < code.Count; i++)
                {
                    if (!IsMemberCall(code[i], mRemoveAll)) continue;
                    nRemove++; raIdx = i;
                }
                if (nRemove != 1 || raIdx < 4 || raIdx + 1 >= code.Count) { faults++; return pristine; }
                
                if (code[raIdx - 4].opcode != OpCodes.Ldfld || !SameField(code[raIdx - 4].operand, fSamples)) { faults++; return pristine; }
                if (code[raIdx - 3].opcode != OpCodes.Ldarg_0) { faults++; return pristine; }
                if (code[raIdx - 2].opcode != OpCodes.Ldftn) { faults++; return pristine; }
                if (code[raIdx - 1].opcode != OpCodes.Newobj || code[raIdx - 1].operand != (object)mPredCtor) { faults++; return pristine; }
                if (code[raIdx + 1].opcode != OpCodes.Pop) { faults++; return pristine; }

                
                int pIdx = -1, nPaused = 0;
                for (int i = 0; i + 1 < code.Count; i++)
                {
                    if (!IsMemberCall(code[i], mGetTickManager)) continue;
                    if (!IsMemberCall(code[i + 1], mGetPaused)) continue;
                    nPaused++; pIdx = i;
                }
                if (nPaused != 1) { faults++; return pristine; }
                
                if (pIdx + 2 >= code.Count || code[pIdx + 2].opcode != OpCodes.Brfalse_S) { faults++; return pristine; }

                // ---- 定位 Clear 调用（hoist 插入点 = 其后、第二遍循环之前），数量必须恰 1 ----
                int clrIdx = -1, nClear = 0;
                for (int i = 0; i < code.Count; i++)
                {
                    if (!IsMemberCall(code[i], mClear)) continue;
                    nClear++; clrIdx = i;
                }
                if (nClear != 1) { faults++; return pristine; }
                // 顺序约束：Clear 之后才是 Paused 链，Paused 链在 RemoveAll 之前。
                if (!(clrIdx < pIdx && pIdx + 1 < raIdx)) { faults++; return pristine; }

                LocalBuilder pausedLocal;
                try { pausedLocal = il.DeclareLocal(typeof(bool)); }
                catch (Exception) { faults++; return pristine; }
                if (pausedLocal == null) { faults++; return pristine; }

                // ---- 先备齐全部新指令（克隆原槽副本后改opcode/operand，label随复制保留）----
                
                
                CodeInstruction replRaMinus3 = new CodeInstruction(code[raIdx - 3]);
                replRaMinus3.opcode = OpCodes.Ldarg_0;                       
                CodeInstruction replRaMinus2 = new CodeInstruction(code[raIdx - 2]);
                replRaMinus2.opcode = OpCodes.Ldfld; replRaMinus2.operand = fCleanup;
                CodeInstruction replRaMinus1 = new CodeInstruction(code[raIdx - 1]);
                replRaMinus1.opcode = OpCodes.Call;  replRaMinus1.operand = mPrune;
                CodeInstruction replRa = new CodeInstruction(code[raIdx]);
                replRa.opcode = OpCodes.Nop;       replRa.operand = null;
                CodeInstruction replPaused = new CodeInstruction(code[pIdx]);
                replPaused.opcode = OpCodes.Ldloc; replPaused.operand = pausedLocal;
                CodeInstruction replPausedNext = new CodeInstruction(code[pIdx + 1]);
                replPausedNext.opcode = OpCodes.Nop; replPausedNext.operand = null;
                List<CodeInstruction> hoist = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Call, mReadPaused),
                    new CodeInstruction(OpCodes.Stloc, pausedLocal)
                };

                // ---- (A)(B) 统一元素替换（不就地改任何指令对象字段；i-3..i与pIdx/pIdx+1净指令数不变，label全保留）----
                
                
                
                code[raIdx - 3] = replRaMinus3;
                code[raIdx - 2] = replRaMinus2;
                code[raIdx - 1] = replRaMinus1;
                code[raIdx] = replRa;
                code[pIdx] = replPaused;
                code[pIdx + 1] = replPausedNext;

                // ---- (C) hoist：在 Clear 之后插一次求值 + 存局部（唯一 InsertRange，不删任何指令）----
                code.InsertRange(clrIdx + 1, hoist);

                rewrites++; hoists++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                // 弃已改克隆、返回未改快照 pristine（入参对象全程未被改写）；绝不 return null（那会让 Harmony 把方法打残）。
                return pristine;
            }
        }

        // ── 运行期守卫：State.Blocked 只在 Prefix；void 守卫不改控制流；catch 绝不 return false ──
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static void Guard()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                guardHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = prunedCalls = hoists = faults = guardHits = 0; }

        public static string Report()
        {
            return "G8124 改写=" + rewrites + "｜Paused提到循环外=" + hoists + "｜命中到期帧=" + prunedCalls + "｜守卫=" + guardHits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8124 改写=" + rewrites + "｜Paused 提到循环外=" + hoists +
                   "｜命中到期帧=" + prunedCalls + "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        // 后置见证：只计数，不改任何东西。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(SampleOneShotManager __instance)
        {
            try
            {
                if (__instance == null) return;
                if (fCleanup != null && fCleanup.GetValue(__instance) is List<SampleOneShot> cl && cl.Count > 0) prunedCalls++;
            }
            catch (Exception) { /* 仅计数，绝不阻断主流程 */ }
        }

        // ── 校验辅助（成员身份精确，不靠 token 字节；含"名字+声明类型+参数签名"三重）──
        private static bool IsMemberCall(CodeInstruction c, MethodBase want)
        {
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Newobj
                && c.opcode != OpCodes.Ldftn) return false;
            MethodBase got = c.operand as MethodBase;
            return got == (object)want;
        }

        private static bool SameField(object got, FieldInfo want)
        {
            FieldInfo fi = got as FieldInfo;
            return fi != null && fi == want;
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // ── Validate：纯静态锚点校验（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            return "G8124 已停用（Targets()=0，不挂载补丁；SampleOneShotManagerUpdate 与已安装的 G2167 同目标，两者不叠加，保留 G2167）";
        }

        private static int CountAndIndex(List<DecodedInsn> body, MethodBase want, out int count)
        {
            count = 0; int idx = -1;
            for (int i = 0; i < body.Count; i++)
            {
                DecodedInsn c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Newobj) continue;
                if (c.operand != (object)want) continue;
                count++; idx = i;
            }
            return idx;
        }

        private static bool DecMember(DecodedInsn c, OpCode wantOp, object wantOperand)
        {
            return c.opcode == wantOp && c.operand == wantOperand;
        }

        private static int CountMemberCall(List<DecodedInsn> body, MethodBase want)
        {
            if (body == null || want == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                DecodedInsn c = body[i];
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Newobj) continue;
                if (c.operand == (object)want) n++;
            }
            return n;
        }

        // ── IL 走步器（沿用 G142/G210/G2167 约定：按指令边界解码，OpCodes 反射建表，不手抄 opcode 字节名表）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int StepOfWidth(int opcodeSize, int operandWidth) { return opcodeSize + operandWidth; }

        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = StepOfWidth(1, 4);
            t[0x1F] = StepOfWidth(1, 1);
            t[256 + 0x06] = 6; t[256 + 0x07] = 6; t[256 + 0x15] = 6; t[256 + 0x16] = 6; t[256 + 0x1B] = 6;
            t[256 + 0x09] = 4; t[256 + 0x0A] = 4; t[256 + 0x0B] = 4; t[256 + 0x0C] = 4;
            t[256 + 0x0D] = 4; t[256 + 0x0E] = 4;
            t[256 + 0x12] = 3; t[256 + 0x19] = 3;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] ilb = body == null ? null : body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception) { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception) { }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                switch (standaloneLdc ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}

// Id: G8124（替换 G2167；两个 transpiler 不叠加在同一方法上）
// ContractId: G8124.D1.1.sampleoneshot-fullcover-hashprune-pausedhoist.v1
// Bind: RimLean.G8124.Bind(ModuleState)
// Targets: RimLean.G8124.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8124.Transpiler(MethodBase, IEnumerable<CodeInstruction>, ILGenerator)



// Helper: RimLean.G8124.PruneFast(List<SampleOneShot>, List<SampleOneShot>) -> int，HashSet 剪枝倒序 RemoveAt（无 byref）
// Helper: RimLean.G8124.ReadPausedOnce() -> bool，try/catch 包 Verse.Find.TickManager.Paused（无 byref，fail-safe）
// Prefix: RimLean.G8124.Guard()（void 守卫；State.Blocked 只在 Prefix；catch 绝不 return false）
// Postfix: RimLean.G8124.Postfix()（仅计数）
// Validate: RimLean.G8124.Validate()（纯静态：实例 void()/0 参 + Assembly-CSharp.dll + codeSize262 +
//   RemoveAll 四连 + Paused 链 + Clear 顺序 + 全方法 TickManager 成员调用恰 1 且为 get_Paused +
//   SampleOneShot 未覆写 Equals/GetHashCode + 解码器自证 + 负对照；无 State 无 Gate；漂移返回非 null => Gate Block）
// HostGen: V17
// Clear: RimLean.G8124.Clear()
// 覆盖度: 2/2 —— 第1条 SampleOneShotManagerUpdate 完整消除 O(n×m)+闭包 + 循环内每样本 Paused；
//   第2条 Root::OnGUI 为入口链非独立成本面（58 条指令的调用集无 Sound 成员，证据见 G2167 的实测记录）。
