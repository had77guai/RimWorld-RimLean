using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // G9064：PawnDrawUtility::CalcAnchorData(Pawn, BodyTypeDef+WoundAnchor, Rot4, ref Vector3, ref float)
    
    
    //
    
    //   MethodDef 行 33078；STATIC=True（mdStatic 实读）；形参 pawn / anchor / pawnRot / anchorOffset / range；
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   输入面穷举（本方法读到的全部外部状态）：anchor.offset / anchor.rotation / anchor.tag / anchor.range、
    
    //     ⇒ 结果 = f(anchor 实例, pawnRot, headType, 发育阶段, biotech)，无 Rand、无 Scribe、无集合写。
    //
    // -- 本模块做什么 --
    //   对上述纯函数结果做有界记忆化：Prefix 查表命中即写回两个 ref 出参并跳过原体；Postfix 在未命中时用原体自身结果回填。
    //   键覆盖全部输入面（anchor 引用身份 = 其全部字段的身份，Def 数据加载后不再变），值是 (Vector3, float) 纯值拷贝，
    //   不持有 Pawn、不跨存档保留、不写任何宿主字段。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 结果：命中时写回的就是同键下原体算出的同一对出参值（缓存由原体自身的结果回填，不重算、不改写）。
    //   2. 读取面：未命中路径不减少原体任何读取；命中路径跳过的全部读取都是纯读（无写、无 Rand、无事件）。
    //   3. 分支：不重写任何分支，原体一字未改（非接管式）。
    //   4. 随机数/存档：不调随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：只在宿主原调用线程（Unity 主线程）执行；Gate.CanUse 已含主线程判定。
    //   6. 异常面：任何异常 catch 后 return true，交还原生执行。
    //
    
    
    //      只写 Prefix 只剩两条路：永远未命中（空转），或整块重写宿主逻辑（行为等价无证据可保）。
    //      本模块取前者 + Postfix 回填：风险只落在「键是否覆盖全部输入面」，不落在「有没有抄对宿主分支」。
    
    
    //
    // -- 已知残差（如实声明）--
    //   宿主改版、目标缺失、任何异常 => fallbacks++ 并 return true，交还原生执行。
    //   若某 mod 在运行期原地改写 WoundAnchor/HeadTypeDef 的字段值（Def 数据本应不可变），本缓存看不到该变化；
    //   本条按「Def 数据加载后不可变」的宿主约定成立，未做逐字段校验以省成本。
    [LeanModule("G9064", "伤口锚点数据计算：命中缓存即免去重复求值", 1, HostGen.V17)]
    public static class G9064
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（552）；打点=本类型自身方法内 Entered/Fallback/Hit/Miss（带 S2SlotsReady 门；catch 异常路不计）。
        private const int Slot = 549;

        public const string ContractId = "G9064.VC-RH-PAWN_DRAW_WOUND_CACHE.calc-anchor-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.PawnDrawUtility::CalcAnchorData(Verse.Pawn,RimWorld.BodyTypeDef+WoundAnchor,Verse.Rot4,ref UnityEngine.Vector3,ref float)@0x06008136" +
            "（1.7 当前宿主实测 codeSize=236 / 77 指令 / STATIC=True / 5 形参 / maxstack=5 / 无异常处理器）。\n" +
            "消除的成本：同一 (anchor, pawnRot, headType, 发育阶段, biotech) 组合下对 Rot4::get_Opposite、Rot4::get_IsHorizontal、" +
            "两次 String::op_Equality、Nullable<Rot4> 与 Nullable<Vector2> 判定、ModsConfig::get_BiotechActive、Pawn::get_DevelopmentalStage、Juvenile 与向量运算的重复求值。\n" +
            "做法：Prefix 以覆盖全部输入面的键查有界直接映射表，命中即写回两个 ref 出参并 return false；未命中放行原体，由 Postfix 用原体自身结果回填。\n" +
            "行为严格等价依据：缓存值来自原体自身、原体一字未改（非接管式）；键含 anchor 引用身份、pawnRot、headType、发育阶段、biotech，" +
            "输入面由当前宿主 IL 逐指令穷举得出；出参是纯值类型，无跨帧持有。\n" +
            "安全阀：Gate 关闭、目标缺失、任何异常 => fallbacks++ 并 return true 交还原生执行。\n" +
            "触发条件：Pawn 渲染期每伤口锚点求值一次（PawnOverlayDrawer 绘制链）。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 236;
        private const int TargetInsns = 77;
        private const int TargetOppositeCalls = 1;
        private const int TargetIsHorizontalCalls = 1;
        private const int TargetRotEqualityCalls = 2;
        private const int TargetBiotechCalls = 1;
        private const int TargetDevStageCalls = 1;
        private const int TargetAnchorOffsetReads = 1;
        private const int TargetAnchorRotationReads = 1;
        private const int TargetAnchorTagReads = 2;
        private const int TargetAnchorRangeReads = 1;

        // 有界直接映射表：必须是 2 的幂（取模用位与）。条目数有上界、不随游戏时长增长，无需淘汰策略。
        // ⚠ 该不变量是编译期常量：`Slots & (Slots - 1) == 0` 会被编译器当场折叠，写成 Validate 里的 if 即不可达代码（CS0162），
        //   故不写运行期判断；改 Slots 时必须自己确认仍是 2 的幂（256 满足）。
        private const int Slots = 256;

        private struct Entry
        {
            public BodyTypeDef.WoundAnchor Anchor;
            public HeadTypeDef Head;
            public Vector3 Offset;
            public float Range;
            public int Rot;
            public int Stage;
            public bool Biotech;
            public bool Valid;
        }

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static Entry[] slots;

        private static long hits;
        private static long misses;
        private static long bypassed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                Type[] sig = new Type[]
                {
                    typeof(Pawn), typeof(BodyTypeDef.WoundAnchor), typeof(Rot4),
                    typeof(Vector3).MakeByRefType(), typeof(float).MakeByRefType()
                };
                targetMethod = AccessTools.Method(typeof(PawnDrawUtility), "CalcAnchorData", sig);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                if (State != null) State.Reason = "G9064 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9064), "Prefix");
            MethodInfo post = AccessTools.Method(typeof(G9064), "Postfix");
            if (pre == null) return;
            harmony.Patch(targets[0],
                prefix: new HarmonyMethod(pre),
                postfix: post != null ? new HarmonyMethod(post) : null);
        }

        
        private static bool TryContext(Pawn pawn, out HeadTypeDef head, out int stage, out bool biotech)
        {
            head = null;
            stage = 0;
            biotech = false;
            if (pawn == null || pawn.story == null) return false;
            head = pawn.story.headType;
            stage = (int)pawn.DevelopmentalStage;
            biotech = ModsConfig.BiotechActive;
            return true;
        }

        private static int SlotOf(BodyTypeDef.WoundAnchor anchor, HeadTypeDef head, int rot, int stage, bool biotech)
        {
            unchecked
            {
                int h = RuntimeHelpers.GetHashCode(anchor);
                h = (h * 397) ^ rot;
                h = (h * 397) ^ RuntimeHelpers.GetHashCode(head);
                h = (h * 397) ^ stage;
                h = (h * 397) ^ (biotech ? 1 : 0);
                return h & (Slots - 1);
            }
        }

        private static bool Matches(Entry e, BodyTypeDef.WoundAnchor anchor, HeadTypeDef head, int rot, int stage, bool biotech)
        {
            return e.Valid
                && ReferenceEquals(e.Anchor, anchor)
                && ReferenceEquals(e.Head, head)
                && e.Rot == rot
                && e.Stage == stage
                && e.Biotech == biotech;
        }

        // =================================================================
        // Prefix：查表；命中则写回两个 ref 出参并跳过原体
        // =================================================================
        private static bool Prefix(Pawn __0, BodyTypeDef.WoundAnchor __1, Rot4 __2, ref Vector3 __3, ref float __4)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                HeadTypeDef head;
                int stage;
                bool biotech;
                if (__1 == null || !TryContext(__0, out head, out stage, out biotech)) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Entry[] table = slots;
                if (table == null) { table = new Entry[Slots]; slots = table; }

                int rot = __2.AsInt;
                Entry e = table[SlotOf(__1, head, rot, stage, biotech)];
                if (Matches(e, __1, head, rot, stage, biotech))
                {
                    __3 = e.Offset;
                    __4 = e.Range;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9064", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        // =================================================================
        // Postfix：未命中时用原体自身算出的结果回填（命中路径不会走到这里，走到也不覆盖）
        // =================================================================
        private static void Postfix(Pawn __0, BodyTypeDef.WoundAnchor __1, Rot4 __2, ref Vector3 __3, ref float __4, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !Gate.CanUse(State)) return;
            try
            {
                HeadTypeDef head;
                int stage;
                bool biotech;
                if (__1 == null || !TryContext(__0, out head, out stage, out biotech)) return;

                Entry[] table = slots;
                if (table == null) { table = new Entry[Slots]; slots = table; }

                int rot = __2.AsInt;
                int idx = SlotOf(__1, head, rot, stage, biotech);
                Entry e = table[idx];
                if (Matches(e, __1, head, rot, stage, biotech)) return;

                e.Anchor = __1;
                e.Head = head;
                e.Rot = rot;
                e.Stage = stage;
                e.Biotech = biotech;
                e.Offset = __3;
                e.Range = __4;
                e.Valid = true;
                table[idx] = e;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9064", e);
                fallbacks++;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9064 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9064 目标方法缺失：PawnDrawUtility::CalcAnchorData(Pawn, WoundAnchor, Rot4, ref Vector3, ref float)";
            if (t.DeclaringType != typeof(PawnDrawUtility))
                return "G9064 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9064 目标极性错误：CalcAnchorData 1.7 实测为静态方法（mdStatic=True），不得按实例方法绑定 __instance";
            if (t.ReturnType != typeof(void))
                return "G9064 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            ParameterInfo[] hp = t.GetParameters();
            if (hp.Length != 5)
                return "G9064 目标签名异常：形参数=" + hp.Length + "，1.7 实测 5";
            if (hp[0].ParameterType != typeof(Pawn))
                return "G9064 目标签名异常：__0 应为 Verse.Pawn，实测 " + hp[0].ParameterType.FullName;
            if (hp[1].ParameterType != typeof(BodyTypeDef.WoundAnchor))
                return "G9064 目标签名异常：__1 应为 BodyTypeDef+WoundAnchor，实测 " + hp[1].ParameterType.FullName;
            if (hp[2].ParameterType != typeof(Rot4))
                return "G9064 目标签名异常：__2 应为 Verse.Rot4，实测 " + hp[2].ParameterType.FullName;
            if (!hp[3].ParameterType.IsByRef || hp[3].ParameterType.GetElementType() != typeof(Vector3))
                return "G9064 目标签名异常：__3 应为 ref UnityEngine.Vector3，实测 " + hp[3].ParameterType.FullName;
            if (!hp[4].ParameterType.IsByRef || hp[4].ParameterType.GetElementType() != typeof(float))
                return "G9064 目标签名异常：__4 应为 ref float，实测 " + hp[4].ParameterType.FullName;

            MethodInfo pre = typeof(G9064).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9064 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9064 Prefix 返回类型异常：" + pre.ReturnType.FullName + "，要求 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 5)
                return "G9064 Prefix 签名异常：形参数=" + pp.Length + "，要求 5（__0..__4）";
            for (int i = 0; i < 5; i++)
            {
                if (pp[i].ParameterType != hp[i].ParameterType)
                    return "G9064 Prefix 第 " + i + " 形参类型与宿主不符：补丁 " + pp[i].ParameterType.FullName + "，宿主 " + hp[i].ParameterType.FullName;
            }

            MethodInfo post = typeof(G9064).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null)
                return "G9064 Postfix 方法缺失（缓存只能由原体结果回填）";
            if (post.ReturnType != typeof(void))
                return "G9064 Postfix 返回类型异常：" + post.ReturnType.FullName + "，要求 void";
            ParameterInfo[] qp = post.GetParameters();
            if (qp.Length != 6)
                return "G9064 Postfix 签名异常：形参数=" + qp.Length + "，要求 6（宿主 5 + __runOriginal）";
            for (int i = 0; i < 5; i++)
            {
                if (qp[i].ParameterType != hp[i].ParameterType)
                    return "G9064 Postfix 第 " + i + " 形参类型与宿主不符：补丁 " + qp[i].ParameterType.FullName + "，宿主 " + hp[i].ParameterType.FullName;
            }
            if (qp[5].ParameterType != typeof(bool) || qp[5].Name != "__runOriginal")
                return "G9064 Postfix 末参异常：要求 bool __runOriginal";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9064 锚点：CalcAnchorData codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9064 锚点：CalcAnchorData 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cOpp = S062IlScan.CountCall(t, "get_Opposite", "Rot4");
            if (cOpp != TargetOppositeCalls)
                return "G9064 锚点：内部 Rot4::get_Opposite=" + cOpp + "，1.7 实测 " + TargetOppositeCalls;
            int cHor = S062IlScan.CountCall(t, "get_IsHorizontal", "Rot4");
            if (cHor != TargetIsHorizontalCalls)
                return "G9064 锚点：内部 Rot4::get_IsHorizontal=" + cHor + "，1.7 实测 " + TargetIsHorizontalCalls;
            int cEq = S062IlScan.CountCall(t, "op_Equality", "Rot4");
            if (cEq != TargetRotEqualityCalls)
                return "G9064 锚点：内部 Rot4::op_Equality=" + cEq + "，1.7 实测 " + TargetRotEqualityCalls;
            int cBio = S062IlScan.CountCall(t, "get_BiotechActive", "ModsConfig");
            if (cBio != TargetBiotechCalls)
                return "G9064 锚点：内部 ModsConfig::get_BiotechActive=" + cBio + "，1.7 实测 " + TargetBiotechCalls;
            int cDev = S062IlScan.CountCall(t, "get_DevelopmentalStage", "Pawn");
            if (cDev != TargetDevStageCalls)
                return "G9064 锚点：内部 Pawn::get_DevelopmentalStage=" + cDev + "，1.7 实测 " + TargetDevStageCalls;
            int fOff = S062IlScan.CountField(t, "offset", "WoundAnchor");
            if (fOff != TargetAnchorOffsetReads)
                return "G9064 锚点：WoundAnchor::offset 读取=" + fOff + "，1.7 实测 " + TargetAnchorOffsetReads;
            int fRot = S062IlScan.CountField(t, "rotation", "WoundAnchor");
            if (fRot != TargetAnchorRotationReads)
                return "G9064 锚点：WoundAnchor::rotation 读取=" + fRot + "，1.7 实测 " + TargetAnchorRotationReads;
            int fTag = S062IlScan.CountField(t, "tag", "WoundAnchor");
            if (fTag != TargetAnchorTagReads)
                return "G9064 锚点：WoundAnchor::tag 读取=" + fTag + "，1.7 实测 " + TargetAnchorTagReads;
            int fRng = S062IlScan.CountField(t, "range", "WoundAnchor");
            if (fRng != TargetAnchorRangeReads)
                return "G9064 锚点：WoundAnchor::range 读取=" + fRng + "，1.7 实测 " + TargetAnchorRangeReads;

            // 结构锚点：键的合法性依赖「anchor 引用身份即其全部数据的身份」，字段名变了必须重审
            if (AccessTools.Field(typeof(BodyTypeDef.WoundAnchor), "offset") == null)
                return "G9064 结构锚点缺失：BodyTypeDef+WoundAnchor::offset";
            if (AccessTools.Field(typeof(BodyTypeDef.WoundAnchor), "rotation") == null)
                return "G9064 结构锚点缺失：BodyTypeDef+WoundAnchor::rotation";
            if (AccessTools.Field(typeof(BodyTypeDef.WoundAnchor), "tag") == null)
                return "G9064 结构锚点缺失：BodyTypeDef+WoundAnchor::tag";
            if (AccessTools.Field(typeof(BodyTypeDef.WoundAnchor), "range") == null)
                return "G9064 结构锚点缺失：BodyTypeDef+WoundAnchor::range";
            if (AccessTools.Field(typeof(Pawn_StoryTracker), "headType") == null)
                return "G9064 结构锚点缺失：Pawn_StoryTracker::headType";
            if (AccessTools.Field(typeof(HeadTypeDef), "eyeOffsetEastWest") == null)
                return "G9064 结构锚点缺失：HeadTypeDef::eyeOffsetEastWest";

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(PawnDrawUtility), "CalcAnchorDataX") != null)
                return "G9064 负对照失守：编造方法 CalcAnchorDataX 竟然存在（判据空转）";
            if (AccessTools.Field(typeof(BodyTypeDef.WoundAnchor), "offsetX") != null)
                return "G9064 负对照失守：编造字段 offsetX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            misses = 0;
            bypassed = 0;
            fallbacks = 0;
            Entry[] table = slots;
            if (table != null) Array.Clear(table, 0, table.Length);
        }

        public static string Report()
        {
            return "G9064 命中=" + hits + "｜未命中=" + misses + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
