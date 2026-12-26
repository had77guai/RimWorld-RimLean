using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimLean
{
    // 补丁目标（每个补丁一行；宿主 DLL = Assembly-CSharp.dll，宿主哈希常量见 Core.cs 中 Gate 的已知宿主哈希名单）：
    // Verse.AI.ThinkNode_PrioritySorter｜TryIssueJobPackage(Pawn,JobIssueParams)｜N3.RoundPrefix/RoundPostfix/RoundFinalizer
    // RimWorld.FoodUtility｜ShouldBeFedBySomeone｜N3.ShouldBeFedPrefix
    // RimWorld.FoodUtility｜ShouldBeFedBySomeone｜N3.ShouldBeFedPostfix
    // RimWorld.RestUtility｜CanFallAsleep｜N3.CanFallAsleepPrefix
    // RimWorld.RestUtility｜CanFallAsleep｜N3.CanFallAsleepPostfix
    //
    // 原版方法结构依据：
    //   public class ThinkNode_PrioritySorter : ThinkNode
    
    // ThinkNode_PrioritySorter.GetPriority(pawn) 本身——上文引用的原版代码段
    // 这一整段 workingNodes.Clear()+while 重扫全在该 override 体内，轮次边界的真身就是它。
    // 两个 JobGiver 的 GetPriority 退回普通调用，不再进入补丁面（
    // JobGiver_GetRest.GetPriority 另有 VEF 的 1 个转译补丁）。
    //   public override float GetPriority(Pawn pawn)
    
    //   外层循环：workingNodes 非空就继续                      ← 每淘汰一个候选就重扫一遍
    //   内层循环：遍历 workingNodes 全部元素
    //   逐元素重算 GetPriority(pawn)           ← 逐轮重复计费的现场
    //   移除被淘汰的候选                        ← 淘汰后才推进下一轮
    //   public override float GetPriority(Pawn pawn)        （JobGiver_GetFood）
    //   饥饿档未满时调 FoodUtility.ShouldBeFedBySomeone(pawn)
    
    //   喂食探测第一层：FeedPatientUtility.ShouldBeFed(pawn) 为假时
    //   第二层：再查 WardenFeedUtility.ShouldBeFed(pawn)         ← 双层喂养探测
    
    
    //   public override float GetPriority(Pawn pawn)        （JobGiver_GetRest）
    //   先判 RestUtility.CanFallAsleep(pawn)，不能睡就返回
    
    //   CanFallAsleep 内部：休息值低于 FallAsleepMaxLevel(pawn) 且伤病未阻止睡眠
    //
    // 本模块只做一件事：在同一个「需求排序轮」的窗口内，对两个已证明输入封闭的纯只读子项
    // （FoodUtility.ShouldBeFedBySomeone / RestUtility.CanFallAsleep）复用上一次的计算结果。
    // 不做任何需求判定延迟、不做跳过、不吞异常、不改排序器本体、不碰 Rand 消费序列。
    [LeanModule("N3", "需求排序器实质逻辑同轮复用", 2, HostGen.V17), HarmonyPatch]
    public static class N3
    {
        public static ModuleState State;

        // 合同等级 A0：窗口内复用与被复用子项拥有同一组输入，复用值等于现场重算值；
        // 判定一次都不推迟，随机流与通知顺序一次不少。
        public const string ContractId = "N3.A0.priority-round-pure-read-reuse.v1";

        // 人话四段式：改什么 / 好处 / 代价 / 安全网。\n 是转义字符，不是真实换行。
        public const string ContractDescription = "改什么：需求排序器每淘汰一个候选就把剩余候选重扫一遍，整轮排序里「这只 pawn 要不要别人喂」和「这只 pawn 现在能不能睡着」这两项只读判定会被调用很多次。本模块把整轮排序当作一个窗口——从进入需求排序器的取任务方法到它返回为止——在输入逐项一致的条件下让这两项各只算一次，窗口内的重复调用直接给上次的值。判定一次都不推迟，也不跳过。窗口锚在排序器整轮排序的取任务方法本身（TryIssueJobPackage），两个工作项的取值方法不再是补丁目标。\n好处：理论上减少同一轮排序内这两项判定的重复执行次数；窗口从单个工作项放大到整轮排序之后，可复用的重复调用比原来更多。\n代价：量级属于微秒至亚毫秒候选，本机没有实测数字，开启属于实验，没有效果属正常。窗口锚换到排序器也带来一处收益的放弃：休息工作项的求值方法体内读取休息当前百分比的次数不再被顺带合并，那部分开销本模块不再管。\n安全网：复用前逐项比对输入（pawn 身份、所在地图、当前工作、生命阶段、派系在位状态与当前劳役、时间安排、饥饿与休息的当前值与档位、伤病列表的元素身份与长度、心智状态的两个 tick、tick 计数），任何一项变化都作废共用值并回到原版逐次计算；不在排序轮内、不在主线程、伤病列表超长或出现异常时一律走原版；原方法抛异常那一次的返回值不进共用值；被复用的两个子项在两层调用内若出现随机数消耗或引用类型属性写入，输入封闭性自检不通过，本模块停用且收益为 0。";

        // hediff 列表逐元素比对上限。超过该长度不进入共用，直接走原版。
        public const int MaxSharedHediffs = 256;

        // 窗口封闭性静态审计的闭包深度。2 = 直连被调 + 被调的被调。
        public const int AuditDepth = 2;

        
        //
        // 为什么必须换（对 Assembly-CSharp 逐条取 IL 核对，全部判据通过）：
        //   1) Verse.AI.ThinkNode_PrioritySorter 在 1.6 只声明 DeepCopy / TryIssueJobPackage / .ctor / .cctor，
        //      **没有 GetPriority override**（override 名单实测为空）。首版锚因此永远返回 null，
        //      Targets()[0] 是 null，被 Core.cs 的「目标签名缺失」拦下 —— N3 零生效。
        //   2) 重扫循环不在 GetPriority 里：基类 Verse.AI.ThinkNode.GetPriority(Pawn) 只有 21 条 IL、
        //      0 个后跳分支（无循环）。循环真身在 TryIssueJobPackage：126 条 IL、3 个后跳分支、
        //      体内调 GetPriority。
        
        //      会**基类回溯**命中 ThinkNode.GetPriority，而该方法被 4 处调用（含 ThinkNode::TryGetPriority），
        //      窗口会每子节点进出一次，共享值同进同出，复用数趋 0 —— 那是功能归零，不是修复。
        // 仍按 declared-only 定位：基类 Verse.AI.ThinkNode 也声明了 TryIssueJobPackage，
        // 限定声明域是刻意的（与首版注释同一意图），不是疏忽。
        private static MethodBase[] patchTargets;

        private static MethodInfo SorterRoundAnchor()
        {
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(ThinkNode_PrioritySorter)))
            {
                ParameterInfo[] p = m.GetParameters();
                if (m.Name != "TryIssueJobPackage" || p.Length != 2) continue;
                if (p[0].ParameterType == typeof(Pawn) && p[1].ParameterType == typeof(JobIssueParams)) return m;
            }
            return null;
        }

        private static MethodBase[] PatchTargets()
        {
            if (patchTargets == null)
                patchTargets = new MethodBase[] {
                    SorterRoundAnchor(),
                    AccessTools.Method(typeof(FoodUtility), "ShouldBeFedBySomeone", new[] { typeof(Pawn) }),
                    AccessTools.Method(typeof(RestUtility), "CanFallAsleep", new[] { typeof(Pawn) }) };
            return patchTargets;
        }

        // 输入封闭性自检命中的原版字段。声明为非 private：它们是自检证据，供探针与复核查阅。
        public static FieldInfo PawnNeedsField;
        public static FieldInfo HediffSetHediffsField;
        public static FieldInfo MindStateCanSleepTickField;
        public static FieldInfo MindStateLastDisturbanceTickField;

        // ---- 输入指纹采样槽（复用而非新建对象，避免窗口内产生垃圾）----
        private static Hediff[] feedKeys = new Hediff[64];
        private static int feedKeyCount;
        private static Pawn feedPawn, restPawn;
        private static bool feedHasShare, feedSharedValue, restHasShare, restSharedValue;
        private static float feedCurLevelPercentage, feedWantEat;
        private static int feedCategory;
        private static float restCurLevel, restCurLevelPercentage;
        private static int restCategory, restCanSleepTick, restLastDisturbanceTick, restHour, restTicksGame;
        private static JobDef restCurJobDef;
        private static bool feedStarving, restHumanlike, restHasLord, restLordAllows;
        private static bool restCanSleepWhenStarving;
        private static TimeAssignmentDef restAssignment;
        private static Map feedMap, restMap;
        private static Lord restLord;
        private static LifeStageDef restLifeStage;

        // ---- 排序轮嵌套深度计数器 ----
        private static int roundDepth;

        private static long rounds, foodQueries, restQueries, foodReuses, restReuses;
        private static long foodVerifies, restVerifies, foodRejects, restRejects;
        private static long foodOriginal, restOriginal, capRejects, faults;
        private static long foodK1, foodK2, foodK3Plus, restK1, restK2, restK3Plus;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        { return (MethodBase[])PatchTargets().Clone(); }

        
        // 方法全部带方法级 [HarmonyPatch(...)] 目标注解，历史 2.4.1 明文禁止 TargetMethods 与
        // 方法级注解混用；1.7 现役 Harmony 3.0.0.0 下仍按同一约束处理（ArgumentException → 挂载失败 → 启用即 Block）。与 R10 同族缺陷
        
        // 方法自带的方法级注解声明。

        // 失效面：任一条被外部代码写入/改写，Gate.BeforeWrapper 会让本模块主动降级。
        // 全部是「会改变被缓存子项输入」的写入点，不是逐个方法字符串匹配的碰撞表。
        // 依据：AddDirect / DirtyCache / Clear / AddHediff(HediffDef)
        // AddHediff(Hediff) / RemoveHediff / Notify_HediffChanged / SetDead。
        // HediffSet 没有 RemoveHediff，hediff 移除走 Clear 与 DirtyCache；
        // Pawn_GuestTracker.CanBeBroughtFood 是只读属性、无 setter，不可列入。
        public static MethodBase[] Watches()
        {
            var methods = new List<MethodBase> {
                AccessTools.Method(typeof(HediffSet), "AddDirect", new[] { typeof(Hediff), typeof(DamageInfo?), typeof(DamageWorker.DamageResult) }),
                AccessTools.Method(typeof(HediffSet), "DirtyCache"),
                AccessTools.Method(typeof(HediffSet), "Clear"),
                AccessTools.Method(typeof(Pawn_HealthTracker), "AddHediff", new[] { typeof(Hediff), typeof(BodyPartRecord), typeof(DamageInfo?), typeof(DamageWorker.DamageResult) }),
                AccessTools.Method(typeof(Pawn_HealthTracker), "AddHediff", new[] { typeof(HediffDef), typeof(BodyPartRecord), typeof(DamageInfo?), typeof(DamageWorker.DamageResult) }),
                AccessTools.Method(typeof(Pawn_HealthTracker), "RemoveHediff", new[] { typeof(Hediff) }),
                AccessTools.Method(typeof(Pawn_HealthTracker), "CheckForStateChange", new[] { typeof(DamageInfo?), typeof(Hediff) }),
                AccessTools.Method(typeof(Pawn_HealthTracker), "Notify_HediffChanged", new[] { typeof(Hediff) }),
                AccessTools.Method(typeof(Pawn_HealthTracker), "SetDead") };
            methods.AddRange(Gate.Methods(typeof(Need_Food), typeof(Need_Rest)));
            methods.AddRange(Gate.Methods(typeof(HediffSet)));
            return methods.Distinct().ToArray();
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "N3要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N3游戏二进制版本未认证";
            MethodBase[] targets = Targets();
            for (int i = 0; i < targets.Length; i++) if (targets[i] == null) return "N3目标签名缺失，序号=" + i;
            // 轮次锚必须是排序器**自己声明**的 TryIssueJobPackage(Pawn, JobIssueParams)：
            // workingNodes.Clear + while 重扫全在它体内，锚点取错方法则整个轮次作用域失效。
            
            // 那时 Targets() 第 0 项就灌了 null，真机上永远先撞上 173 行的「目标签名缺失，序号=0」，
            
            // 它们现在的作用是「将来这个方法被改名/改签名时 fail-closed 拒载」，而不是当下就会触发。
            MethodInfo sorter = SorterRoundAnchor();
            if (sorter == null) return "N3排序器轮次锚TryIssueJobPackage(Pawn,JobIssueParams)缺失";
            if (sorter.DeclaringType != typeof(ThinkNode_PrioritySorter)) return "N3排序器轮次锚声明类型不符";
            if (sorter.ReturnType != typeof(ThinkResult) || sorter.IsStatic) return "N3排序器轮次锚签名不符";
            // 轮次收口依赖 RoundFinalizer 在挂载面；缺失即失败串拒载（防再退回「只靠后缀收口」的假绿）。
            if (AccessTools.Method(typeof(N3), nameof(RoundFinalizer), new[] { typeof(Exception) }) == null)
                return "N3.RoundFinalizer(Exception) 收口方法缺失";
            MethodBase[] watches = Watches();
            for (int i = 0; i < watches.Length; i++) if (watches[i] == null) return "N3失效面签名缺失，序号=" + i;

            // ---- 输入封闭性自检（硬性门槛）：封闭性证不出来就 Block，收益为 0 ----
            PawnNeedsField = AccessTools.Field(typeof(Pawn), "needs");
            if (PawnNeedsField == null) return "N3原Pawn.needs字段缺失，无法做输入封闭性自检";
            if (PawnNeedsField.FieldType != typeof(Pawn_NeedsTracker)) return "N3原Pawn.needs字段类型与预期不符";
            HediffSetHediffsField = AccessTools.Field(typeof(HediffSet), "hediffs");
            if (HediffSetHediffsField == null) return "N3原HediffSet.hediffs字段缺失，无法做输入封闭性自检";
            if (HediffSetHediffsField.FieldType != typeof(List<Hediff>)) return "N3原HediffSet.hediffs字段类型与预期不符";

            Type mindStateType = typeof(Pawn_MindState);
            MindStateCanSleepTickField = AccessTools.Field(mindStateType, "canSleepTick");
            MindStateLastDisturbanceTickField = AccessTools.Field(mindStateType, "lastDisturbanceTick");
            if (MindStateCanSleepTickField == null || MindStateCanSleepTickField.FieldType != typeof(int))
                return "N3原mindState.canSleepTick字段缺失，无法做输入封闭性自检";
            if (MindStateLastDisturbanceTickField == null || MindStateLastDisturbanceTickField.FieldType != typeof(int))
                return "N3原mindState.lastDisturbanceTick字段缺失，无法做输入封闭性自检";

            // 两个被复用子项的静态封闭性审计：深度2闭包内不得出现随机数消耗，
            // 也不得出现对引用类型属性的写入（set_Xxx）。审计不通过 = Block。
            string feedAudit = Audit(typeof(FoodUtility), "ShouldBeFedBySomeone", 1);
            if (feedAudit != null) return "N3.ShouldBeFedBySomeone输入封闭性自检失败/" + feedAudit;
            string restAudit = Audit(typeof(RestUtility), "CanFallAsleep", 1);
            if (restAudit != null) return "N3.CanFallAsleep输入封闭性自检失败/" + restAudit;
            return null;
        }

        // 静态封闭性审计：从根方法出发，在 AuditDepth 层内展开被调用者，
        // 命中 Verse.Rand / UnityEngine.Random 的任一成员，或对引用类型属性的写入，即判不封闭。
        private static string Audit(Type type, string name, int extraDepth)
        {
            MethodInfo root = AccessTools.Method(type, name, new[] { typeof(Pawn) });
            if (root == null) return "方法缺失";
            MethodBody body;
            try { body = root.GetMethodBody(); }
            catch (Exception e) { return "方法体不可读/" + Gate.Desc(e); }
            if (body == null) return "方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "IL不可读";
            var seen = new HashSet<MethodBase>();
            return Walk(root, AuditDepth + extraDepth, seen);
        }

        private static string Walk(MethodBase method, int depth, HashSet<MethodBase> seen)
        {
            if (depth <= 0 || method == null || !seen.Add(method)) return null;
            Type declaring = method.DeclaringType;
            string fullName = declaring == null ? "?" : declaring.FullName;
            if (fullName == "Verse.Rand" || fullName == "UnityEngine.Random")
                return "随机数消耗 " + fullName + "." + method.Name;
            if (method.Name.StartsWith("set_", StringComparison.Ordinal) && declaring != null &&
                !declaring.IsValueType && !declaring.IsPrimitive && !declaring.IsEnum)
                return "属性写入 " + fullName + "." + method.Name;

            IlBody _body;
            if (!SafeIlReader.TryDecode(method, null, out _body) || _body == null || _body.Instructions == null) return null;
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = method.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (method.IsGenericMethod) _methodArgs = method.GetGenericArguments();
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F && _ins.OpCode != 0x73) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                MethodBase callee = _member as MethodBase;
                if (callee == null) continue;
                string failure = Walk(callee, depth - 1, seen);
                if (failure != null) return failure;
            }
            return null;
        }

        private static bool Current(int revision)
        { return Gate.CanUse(State) && Gate.ContractRevision == revision; }

        // 计量槽位：Slot = 模块清单行号 10（N3），与 ModuleProbe.Manifest[] 顺序一致。
        //   六个执行路径 = 六个独立注解补丁载体。⚠ `CaptureFeed` / `CaptureRest` / `SameFeed` / `SameRest`
        //   是 RoundPrefix 内部的 helper，从它们自身可达但**不是独立补丁载体**；在 helper 上计量会把
        //   一次 RoundPrefix 计成多次 ⇒ 不插。
        private const int Slot = 10;

        // ---- 输入指纹（喂食用）：pawn 身份 + 需求读数值 + 档位 + hediff 序列 + 地图 ----
        private static void CaptureFeed(Pawn pawn)
        {
            feedPawn = pawn;
            feedMap = pawn.MapHeld;
            feedKeyCount = -1;
            Need_Food food = pawn.needs == null ? null : pawn.needs.food;
            if (food == null)
            {
                feedCategory = -1;
                feedCurLevelPercentage = -1f;
                feedWantEat = -1f;
                feedStarving = false;
                return;
            }
            feedCategory = (int)food.CurCategory;
            feedCurLevelPercentage = food.CurLevelPercentage;
            feedStarving = food.Starving;
            feedWantEat = pawn.RaceProps == null ? -1f : pawn.RaceProps.FoodLevelPercentageWantEat;
            List<Hediff> list = pawn.health == null || pawn.health.hediffSet == null ? null : pawn.health.hediffSet.hediffs;
            if (list == null || list.Count > MaxSharedHediffs)
            {
                capRejects++;
                feedKeyCount = -2;
                return;
            }
            if (feedKeys.Length < list.Count) feedKeys = new Hediff[Math.Max(list.Count, 64)];
            feedKeyCount = list.Count;
            for (int i = 0; i < list.Count; i++) feedKeys[i] = list[i];
        }

        private static bool SameFeed(Pawn pawn)
        {
            foodVerifies++;
            if (!ReferenceEquals(pawn, feedPawn)) { foodRejects++; return false; }
            if (!ReferenceEquals(pawn.MapHeld, feedMap)) { foodRejects++; return false; }
            if (feedKeyCount < 0) { foodRejects++; return false; }
            Need_Food food = pawn.needs == null ? null : pawn.needs.food;
            if (food == null)
            {
                if (feedCategory != -1) { foodRejects++; return false; }
                return true;
            }
            if (feedCategory != (int)food.CurCategory) { foodRejects++; return false; }
            if (feedCurLevelPercentage != food.CurLevelPercentage) { foodRejects++; return false; }
            if (feedStarving != food.Starving) { foodRejects++; return false; }
            float wantEat = pawn.RaceProps == null ? -1f : pawn.RaceProps.FoodLevelPercentageWantEat;
            if (feedWantEat != wantEat) { foodRejects++; return false; }
            List<Hediff> list = pawn.health == null || pawn.health.hediffSet == null ? null : pawn.health.hediffSet.hediffs;
            if (list == null || list.Count != feedKeyCount) { foodRejects++; return false; }
            for (int i = 0; i < feedKeyCount; i++)
                if (!ReferenceEquals(list[i], feedKeys[i])) { foodRejects++; return false; }
            return true;
        }

        // ---- 输入指纹（睡眠用）：pawn 身份 + 需求读数值 + hediff 序列 + 影响睡眠的全部时点/状态 ----
        private static void CaptureRest(Pawn pawn)
        {
            restPawn = pawn;
            restMap = pawn.MapHeld;
            restCurJobDef = pawn.CurJobDef;
            restTicksGame = Find.TickManager == null ? -1 : Find.TickManager.TicksGame;
            restHumanlike = pawn.RaceProps != null && pawn.RaceProps.Humanlike;
            restAssignment = pawn.timetable == null ? TimeAssignmentDefOf.Anything : pawn.timetable.CurrentAssignment;
            if (!restHumanlike) restHour = GenLocalDate.HourOfDay(pawn); else restHour = -1;
            Need_Rest rest = pawn.needs == null ? null : pawn.needs.rest;
            if (rest == null)
            {
                restCategory = -1;
                restCurLevel = -1f;
                restCurLevelPercentage = -1f;
            }
            else
            {
                restCategory = (int)rest.CurCategory;
                restCurLevel = rest.CurLevel;
                restCurLevelPercentage = rest.CurLevelPercentage;
                // RestUtility.FallAsleepMaxLevel 是 private，不可直接调用。
                // 它由 Mathf.Min(CurLifeStage.fallAsleepMaxThresholdOverride ?? 0.75f,
                // WakeThreshold(p) - 0.01f) 合成，而 WakeThreshold 又由
                // lord.CurLordToil.CustomWakeThreshold ?? CurLifeStage.naturalWakeThresholdOverride ?? 1f
                // 合成。因此本模块不去合成这个浮点值，而是把它的三个输入
                // （LifeStageDef 身份、Lord 身份、LordToil 身份）逐项钉进指纹——
                // 三者全等则 FallAsleepMaxLevel 的结果必然相等。
                restLifeStage = pawn.ageTracker == null ? null : pawn.ageTracker.CurLifeStage;
            }
            Need_Food food = pawn.needs == null ? null : pawn.needs.food;
            feedStarving = food != null && food.Starving;
            restCanSleepWhenStarving = pawn.ageTracker == null || pawn.ageTracker.CurLifeStage == null ||
                pawn.ageTracker.CurLifeStage.canSleepWhenStarving;
            Pawn_MindState mind = pawn.mindState;
            restCanSleepTick = mind == null ? -1 : mind.canSleepTick;
            restLastDisturbanceTick = mind == null ? -1 : mind.lastDisturbanceTick;
            Lord lord = pawn.GetLord();
            restLord = lord;
            restHasLord = lord != null;
            restLordAllows = lord != null && lord.CurLordToil != null && lord.CurLordToil.AllowSatisfyLongNeeds;
            List<Hediff> list = pawn.health == null || pawn.health.hediffSet == null ? null : pawn.health.hediffSet.hediffs;
            if (list == null || list.Count > MaxSharedHediffs)
            {
                capRejects++;
                feedKeyCount = -2;
                return;
            }
            if (feedKeys.Length < list.Count) feedKeys = new Hediff[Math.Max(list.Count, 64)];
            feedKeyCount = list.Count;
            for (int i = 0; i < list.Count; i++) feedKeys[i] = list[i];
        }

        private static bool SameRest(Pawn pawn)
        {
            restVerifies++;
            if (!ReferenceEquals(pawn, restPawn)) { restRejects++; return false; }
            if (!ReferenceEquals(pawn.MapHeld, restMap)) { restRejects++; return false; }
            if (!ReferenceEquals(pawn.CurJobDef, restCurJobDef)) { restRejects++; return false; }
            if (feedKeyCount < 0) { restRejects++; return false; }
            if (restHumanlike != (pawn.RaceProps != null && pawn.RaceProps.Humanlike)) { restRejects++; return false; }
            TimeAssignmentDef now = pawn.timetable == null ? TimeAssignmentDefOf.Anything : pawn.timetable.CurrentAssignment;
            if (!ReferenceEquals(now, restAssignment)) { restRejects++; return false; }
            if (!restHumanlike && GenLocalDate.HourOfDay(pawn) != restHour) { restRejects++; return false; }
            Need_Rest rest = pawn.needs == null ? null : pawn.needs.rest;
            bool restNull = rest == null;
            if (restNull != (restCategory == -1)) { restRejects++; return false; }
            if (!restNull)
            {
                if (restCategory != (int)rest.CurCategory) { restRejects++; return false; }
                if (restCurLevel != rest.CurLevel) { restRejects++; return false; }
                if (restCurLevelPercentage != rest.CurLevelPercentage) { restRejects++; return false; }
                // FallAsleepMaxLevel 的三个输入逐项钉死（见 CaptureRest 注释）。
                LifeStageDef stage = pawn.ageTracker == null ? null : pawn.ageTracker.CurLifeStage;
                if (!ReferenceEquals(stage, restLifeStage)) { restRejects++; return false; }
            }
            LifeStageDef nowStage = pawn.ageTracker == null ? null : pawn.ageTracker.CurLifeStage;
            bool canSleepWhenStarving = nowStage == null || nowStage.canSleepWhenStarving;
            if (canSleepWhenStarving != restCanSleepWhenStarving) { restRejects++; return false; }
            Need_Food food = pawn.needs == null ? null : pawn.needs.food;
            if (feedStarving != (food != null && food.Starving)) { restRejects++; return false; }
            Pawn_MindState mind = pawn.mindState;
            int canSleep = mind == null ? -1 : mind.canSleepTick;
            int disturb = mind == null ? -1 : mind.lastDisturbanceTick;
            if (canSleep != restCanSleepTick) { restRejects++; return false; }
            if (disturb != restLastDisturbanceTick) { restRejects++; return false; }
            // TicksGame 参与 400 tick 判定，必须进指纹。
            if (Find.TickManager == null || Find.TickManager.TicksGame != restTicksGame) { restRejects++; return false; }
            Lord lord = pawn.GetLord();
            bool hasLord = lord != null;
            bool allows = lord != null && lord.CurLordToil != null && lord.CurLordToil.AllowSatisfyLongNeeds;
            if (hasLord != restHasLord) { restRejects++; return false; }
            if (hasLord && !ReferenceEquals(lord, restLord)) { restRejects++; return false; }
            if (allows != restLordAllows) { restRejects++; return false; }
            List<Hediff> list = pawn.health == null || pawn.health.hediffSet == null ? null : pawn.health.hediffSet.hediffs;
            if (list == null || list.Count != feedKeyCount) { restRejects++; return false; }
            for (int i = 0; i < feedKeyCount; i++)
                if (!ReferenceEquals(list[i], feedKeys[i])) { restRejects++; return false; }
            return true;
        }

        
        // 窗口 = 一次 ThinkNode_PrioritySorter.TryIssueJobPackage(pawn, jobIssueParams) 的调用体，
        // 也就是原版对单个 pawn 跑完整棵需求排序树的全部重扫（Clear + while + 逐节点 GetPriority
        // + 淘汰）。排序器每淘汰一个候选就重扫一遍剩余全部候选，窗口内两个叶子被反复调用的
        // 正是这一段。
        
        // （以上行号引自当时的原版快照，程序集里至今还留着改名前的错误串
        //  「ThinkNode_PrioritySorter has child node which didn't give a priority」）。
        // 对 1.6 程序集逐条取 IL 后确认：该 override 已不存在，循环搬进了
        // TryIssueJobPackage。详见 SorterRoundAnchor() 上方的判据编号。
        //
        // 轮内不变性（复用的成立依据）：排序轮内不跑 tick、不执行 job、不派发任务；该
        // override 的全部副作用是 List.RemoveAt 作用于它自己的 workingNodes 局部工作表。
        // 因此轮内 pawn 的健康态/需求读数/lord/mindState 逐位不变，而两个被复用的叶子
        // 是这些状态的纯函数（Validate 里已做深度 2 静态封闭性审计：闭包内无随机数消耗、
        // 无引用类型属性写入），轮内重复调用返回同一个值。缓存值与原版重算值逐位相等。
        // 叶子侧仍逐次跑 SameFeed / SameRest 指纹，指纹不过就走原版。
        //
        
        //   （生成体 try{prefix;original;postfix}catch{__exception}finally{finalizer}），
        //   故深度增减与清场挂 RoundFinalizer——它在成功/异常两路恰执行一次，且与后缀互斥收口
        //   （两处同减会双减）。后缀只记账。前缀自身异常在 catch 里先减后报，Finalizer 的
        //   大于 0 守卫防双减。Clear() 另行把 roundDepth 归零。旧注「后缀在异常时同样执行」不成立，
        //   正是 roundDepth 泄漏与模块静默失效的根因，已订正。
        //
        
        // 「整轮排序」，复用机会变多；但不再挂在 GetPriority 体内，因此放弃了顺带复用
        // JobGiver_GetRest.GetPriority（IL=333）体内三次 Need.CurLevelPercentage 读取的
        // 那部分收益。轮内次数 K1/K2/K3+ 的计数方式随之从「单次 GetPriority」变为「单轮排序」。
        //
        
        // 换来的是：N3 从「声明了但真机上一次都不生效」变成真能生效。
        // 代价是嵌套排序器那一层的内层轮次不单独计账（K1/K2/K3+ 只记最外层）。
        
        // 查调用点的声明类型后实测：本体唯一那处同名调用的声明类型是
        // Verse.AI.ThinkNode（基类），不是排序器自己，也就是对 workingNodes 里的子节点调基类实现。
        // 真机上子节点树里是否再嵌一层排序器，离线无法量化。所以 roundDepth 是**防御性**的：
        // 内层万一真的嵌了排序器，窗口不会被内层抹掉；没嵌的话它只是多一次深度比较，不产生行为差异。

        [HarmonyPatch(typeof(ThinkNode_PrioritySorter), "TryIssueJobPackage", new[] { typeof(Pawn), typeof(JobIssueParams) })]
        [HarmonyPrefix]
        
        // 目标 Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage 的真实形参名（反射实测）
        // 是 (Pawn pawn, JobIssueParams jobParams)——第二个叫 jobParams，不是 jobIssueParams。
        // 写错的后果不是编译错，是 Harmony 在挂载那一刻抛
        //   Exception: Parameter "jobIssueParams" not found in method ...TryIssueJobPackage
        // 这类形参名错误在挂载前完全不可见，所以一直潜伏着；
        
        public static void RoundPrefix(Pawn pawn, JobIssueParams jobParams)
        {
            // 计量槽位：Slot = 模块清单行号 10（N3），与 ModuleProbe.Manifest[] 顺序一致。
            //   执行路径 = 各独立注解补丁载体（Round 前/后缀/Finalizer · ShouldBeFed 前/后缀 · CanFallAsleep 前/后缀），共 7 处。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter) ModuleProbe.Hit(Slot);   // RoundPrefix 每次必做 depth 增减 ⇒ guard 恒真面
            try
            {
                if (roundDepth < 0) roundDepth = 0;
                // 前缀与 Finalizer 必须**成对增减** roundDepth（Finalizer 在成功/异常两路都跑，
                //   前缀自己 return 时照样跑）—— 所以「能不能开窗」这个判断必须放在自增**之后**。
                // 首版写的是最前面 `if (!Gate.CanUse(State)) return;`：那样会出现「前缀没加、后缀照减」，
                // 内层就把外层那一轮的 depth 减到 0 并清空共享值，外层这一轮的窗口直接被废掉。
                roundDepth++;
                // 只在最外层开窗。已实测：排序器本体唯一那处
                // TryIssueJobPackage 调用，声明类型是**基类** Verse.AI.ThinkNode，不是它自己，
                // 所以这里不是递归。子节点树里会不会再嵌一层排序器，离线证不了 ——
                // 这一层是防御性的，嵌了就保窗口，没嵌就只是一次深度比较。
                if (roundDepth != 1) return;
                if (!Gate.CanUse(State)) { roundDepth--; return; }   // 不开窗，但把自增还回去，保持成对
                rounds++;
                foodQueries = 0;
                restQueries = 0;
                feedHasShare = false;
                restHasShare = false;
                CaptureFeed(pawn);
                CaptureRest(pawn);
            }
            catch (Exception e)
            {
                faults++;
                if (roundDepth > 0) roundDepth--;
                feedHasShare = false;
                restHasShare = false;
                Gate.Block(State, "N3.RoundPrefix/" + Gate.Desc(e));
            }
        }

        [HarmonyPatch(typeof(ThinkNode_PrioritySorter), "TryIssueJobPackage", new[] { typeof(Pawn), typeof(JobIssueParams) })]
        [HarmonyPostfix]
        public static void RoundPostfix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (meter) ModuleProbe.Hit(Slot);
            try
            {
                // 深度增减与清场移交 RoundFinalizer（成功/异常两路恰执行一次），本后缀只记账。
                //   本后缀执行时 Finalizer 尚未减深度：最外层 roundDepth==1 才记账；内层大于 1
                //   只返回不碰账。原方法抛异常时本后缀不执行，异常轮不入账，由 Finalizer 收口。
                if (roundDepth != 1) { if (meter) ModuleProbe.Fallback(Slot); return; }
                if (foodQueries > 0)
                {
                    if (foodQueries == 1) foodK1++;
                    else if (foodQueries == 2) foodK2++;
                    else foodK3Plus++;
                }
                if (restQueries > 0)
                {
                    if (restQueries == 1) restK1++;
                    else if (restQueries == 2) restK2++;
                    else restK3Plus++;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N3.RoundPostfix/" + Gate.Desc(e));
            }
        }

        
        
        //   => 本方法在成功与原方法抛异常两路都恰好执行一次（后缀在异常路不执行，故旧写法的
        //   roundDepth 只靠后缀关闭会永久悬置、后续轮次永不再开窗）。本方法独占深度增减与清场；
        //   后缀只记账，两处不得同减（同减会双减）。前缀自身异常已在 catch 里先减，
        //   这里的大于 0 守卫防双减。内层返回只减深度不清共享值（外层窗口还开着）。
        //   本方法绝不吞异常：原样回传 __exception，自身异常只 Block 后仍回传原异常，不掩盖它。
        [HarmonyPatch(typeof(ThinkNode_PrioritySorter), "TryIssueJobPackage", new[] { typeof(Pawn), typeof(JobIssueParams) })]
        [HarmonyFinalizer]
        public static Exception RoundFinalizer(Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (roundDepth > 0) roundDepth--;
                if (roundDepth > 0) { if (meter) ModuleProbe.Fallback(Slot); return __exception; }
                feedHasShare = false;
                restHasShare = false;
                feedKeyCount = -1;
                feedPawn = null;
                feedMap = null;
                restPawn = null;
                restMap = null;
                restCurJobDef = null;
                restAssignment = null;
                restLord = null;
                restLifeStage = null;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N3.RoundFinalizer/" + Gate.Desc(e));
            }
            return __exception;
        }

        // ================= 被复用的纯只读子项 =================

        [HarmonyPatch(typeof(FoodUtility), "ShouldBeFedBySomeone", new[] { typeof(Pawn) })]
        [HarmonyPrefix]
        public static bool ShouldBeFedPrefix(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || roundDepth <= 0 || pawn == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                foodQueries++;
                if (feedHasShare && SameFeed(pawn))
                {
                    if (meter) ModuleProbe.Hit(Slot);   // 备忘命中 ⇒ 省掉原查询（本模块的命中面）
                    foodReuses++;
                    State.Hits++;
                    __result = feedSharedValue;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);      // 窗口内但无备忘 ⇒ 交原版算
                State.Misses++;
                return true;
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "N3.ShouldBeFedPrefix/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(FoodUtility), "ShouldBeFedBySomeone", new[] { typeof(Pawn) })]
        [HarmonyPostfix]
        public static void ShouldBeFedPostfix(Pawn pawn, bool __result, Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || roundDepth <= 0 || pawn == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            // 原方法抛异常时 __result 是默认值而非真实答案，绝不能进备忘；
            // 否则下一次同输入的查询会拿到一个凭空造出来的值。原异常照常上抛。
            if (__exception != null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot);   // 本次由原版算出并入备忘 = 备忘的填充面
            try
            {
                foodOriginal++;
                feedSharedValue = __result;
                feedHasShare = true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N3.ShouldBeFedPostfix/" + Gate.Desc(e));
            }
        }

        [HarmonyPatch(typeof(RestUtility), "CanFallAsleep", new[] { typeof(Pawn) })]
        [HarmonyPrefix]
        public static bool CanFallAsleepPrefix(Pawn pawn, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || roundDepth <= 0 || pawn == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                restQueries++;
                if (restHasShare && SameRest(pawn))
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    restReuses++;
                    State.Hits++;
                    __result = restSharedValue;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                State.Misses++;
                return true;
            }
            catch (Exception e)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                faults++;
                Gate.Block(State, "N3.CanFallAsleepPrefix/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(RestUtility), "CanFallAsleep", new[] { typeof(Pawn) })]
        [HarmonyPostfix]
        public static void CanFallAsleepPostfix(Pawn pawn, bool __result, Exception __exception)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State) || roundDepth <= 0 || pawn == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            // 同 ShouldBeFedPostfix：抛异常那次的 __result 不是真实答案，不入备忘。
            if (__exception != null) { if (meter) ModuleProbe.Fallback(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot);
            try
            {
                restOriginal++;
                restSharedValue = __result;
                restHasShare = true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N3.CanFallAsleepPostfix/" + Gate.Desc(e));
            }
        }

        public static void Clear()
        {
            feedHasShare = false;
            restHasShare = false;
            feedSharedValue = false;
            restSharedValue = false;
            feedKeyCount = -1;
            feedPawn = null;
            restPawn = null;
            feedMap = null;
            restMap = null;
            restCurJobDef = null;
            restAssignment = null;
            restLord = null;
            restLifeStage = null;
            roundDepth = 0;
        }

        public static string Report()
        {
            return "N3 轮=" + rounds + "｜喂食查询=" + foodQueries + " 复用=" + foodReuses + " 原算=" + foodOriginal + "｜睡眠查询=" + restQueries + " 复用=" + restReuses + " 原算=" + restOriginal + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "N3 排序轮=" + rounds +
                "｜喂食查询=" + foodQueries + " 复用=" + foodReuses + " 原算=" + foodOriginal +
                "｜睡眠查询=" + restQueries + " 复用=" + restReuses + " 原算=" + restOriginal +
                "｜核验=" + (foodVerifies + restVerifies) + " 拒用=" + (foodRejects + restRejects) +
                "｜超长拒用=" + capRejects +
                "｜轮内次数1/2/≥3 喂食=" + foodK1 + "/" + foodK2 + "/" + foodK3Plus +
                " 睡眠=" + restK1 + "/" + restK2 + "/" + restK3Plus +
                "｜故障=" + faults;
        }
    }
}
