// ============================================================================
// G9060 · 输入帧起始 BeginFrame(bool)：把循环条件里每轮重读的
//          eventsThisFrame.Count 提到循环外，只读一次
//   S1_P032（Tier_S1_Fast）· 高频路径 HOT_FRAME


//

//   Waylith.Input.InputState::BeginFrame(System.Boolean retainEvents)















































//
// ---- 成本本体 -------------------------------------------------------------



//   Insert 等任何写点，也没有别的线程或回调能在本循环内改这个列表。
//   因此 Count 在整个循环期间是不变量，把条件处的读取提到循环入口前一次，
//   是严格等价的消除（不是猜测）。
//

//   Prefix 只能整段放行或整段跳过，无法只替换方法体内某一条被调方。
//   两条 Prefix 路线都被否掉：
//     a) 命中即 return false、在 Prefix 里用反射重放整个方法：每帧要付
//        10 次左右 FieldInfo.GetValue 反射，比原方法本身还贵，等于负优化。
//     b) Prefix 只把 Count 写进缓存、由转译器读：一旦 Prefix 抛异常被
//        catch 住返回 true，循环就会读到陈旧计数 -> 行为不等价。
//   改用转译器后缓存初始化也被注入到目标方法体内，与原逻辑同生共死，
//   不存在「前缀失败、循环照跑」的窗口（同族先例 G9018）。
//
// ---- 覆盖边界（不夸大）----------------------------------------------------
//   本模块只消掉循环条件里每轮一次的 get_Count 调用；搬运、Push、Clear、
//   四次 Array.Clear 与两处 Vector2 复位全部保留原样。

// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9060", "输入帧起始：事件搬运循环的次数读取提到循环外", 1, HostGen.V17)]
    public static class G9060
    {
        public static ModuleState State;

        
        public const bool ProbeNoCallPoint = true;

        public const string ContractId =
            "G9060.VC-RH-INPUT_STATE_AND_FRAME_SCAN.beginframe-count-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Waylith::Waylith.Input.InputState::BeginFrame(bool)@0x06000771"
            + "（1.7 实测：纯代码 117 字节 / 34 条指令 / 静态方法 / 形参 retainEvents / maxstack 3）。"
            + "消除的成本：事件搬运循环的条件里每轮重算一次 eventsThisFrame.Count（ldsfld + callvirt get_Count）。"
            + "做法：转译器在循环入口前把 Count 读一次存进本模块的静态缓存，条件处改为直接读缓存；"
            + "缓存初始化被注入到目标方法体内，与原循环同生共死。"
            + "行为严格等价依据：循环体内对 eventsThisFrame 只有读取（get_Item）与把元素 Push 进 eventPool，"
            + "无任何写点，Count 在循环期间恒定；循环之后的 Clear 与四次 Array.Clear 一字未动。"
            + "安全阀：锚点不唯一、前后指令不是预期的 ldsfld eventsThisFrame / 分支、被改指令带标签或异常块边界、"
            + "或补丁体自身抛异常时，一律原样放行指令流。"
            + "触发条件：每帧输入处理调用 BeginFrame 时。";

        // ── 1.7 实测锚点（宿主换代或改版即失配，Validate 转 BLOCKED）──
        private const int TargetCodeSize = 117;
        private const int TargetInsns = 34;
        private const int TargetCountCalls = 1;
        private const int TargetItemCalls = 1;
        private const int TargetPushCalls = 1;
        private const int TargetListClearCalls = 1;
        private const int TargetArrayClearCalls = 4;
        private const int TargetEventsReads = 3;
        private const int TargetZeroCalls = 2;

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static Type inputStateType;
        private static MethodInfo targetMethod;
        private static FieldInfo eventsThisFrameField;
        private static MethodInfo countGetter;
        private static FieldInfo countCacheField;
        private static bool resolved;

        // 循环内缓存的 Count：在一次 BeginFrame 调用内写一次、读 N 次。
        
        
        public static int CachedCount;

        // ── 真实运行时读数（Report）─────────────────────────────────────────
        private static long rewrites;
        private static long passthru;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只解析一次：失败即永久 fail-open，不在热路径上重试反射
            try
            {
                inputStateType = AccessTools.TypeByName("Waylith.Input.InputState");
                if (inputStateType == null) return;
                targetMethod = AccessTools.Method(inputStateType, "BeginFrame", new Type[] { typeof(bool) });
                eventsThisFrameField = AccessTools.Field(inputStateType, "eventsThisFrame");
                countCacheField = typeof(G9060).GetField("CachedCount", BindingFlags.Static | BindingFlags.Public);
                if (eventsThisFrameField != null)
                {
                    Type listType = eventsThisFrameField.FieldType;
                    if (listType != null)
                        countGetter = AccessTools.Method(listType, "get_Count", Type.EmptyTypes);
                }
            }
            catch (Exception ex)
            {
                targetMethod = null;
                eventsThisFrameField = null;
                countGetter = null;
                countCacheField = null;
                if (State != null) State.Reason = "G9060 解析失败/" + Gate.Desc(ex);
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
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = AccessTools.Method(typeof(G9060), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        // =================================================================
        // Transpiler：只改循环条件
        
        
        
        // 锚点必须恰好命中 1 次，否则原样放行。
        // =================================================================
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> orig = null; // 未改写快照（Core.cs IL.Copy 同款）：失败一律交还此份
            List<CodeInstruction> body = null;
            try
            {
                orig = IL.Copy(instructions);
                body = IL.Copy(orig);
                Resolve();
                if (State != null && State.Blocked) { passthru++; return orig; }
                if (eventsThisFrameField == null || countGetter == null || countCacheField == null)
                { passthru++; return orig; }

                // ① 定位唯一的 get_Count 调用
                int countCallAt = -1;
                int countCalls = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IsCallTo(body[i], countGetter)) continue;
                    countCalls++;
                    countCallAt = i;
                }
                if (countCalls != 1 || countCallAt < 1) { passthru++; return orig; }

                
                CodeInstruction loadEvents = body[countCallAt - 1];
                if (loadEvents.opcode != OpCodes.Ldsfld) { passthru++; return orig; }
                if (!IsSameField(loadEvents.operand as FieldInfo, eventsThisFrameField))
                { passthru++; return orig; }

                // ③ 被替换的两条指令不得是跳转目标或异常块边界
                if (HasLabelsOrBlocks(loadEvents) || HasLabelsOrBlocks(body[countCallAt]))
                { passthru++; return orig; }

                // ④ 其后第一条分支必须是回边（目标在 Count 之前），证明这是循环条件
                int branchAt = -1;
                for (int i = countCallAt + 1; i < body.Count; i++)
                {
                    if (IsBranch(body[i].opcode)) { branchAt = i; break; }
                }
                if (branchAt < 0) { passthru++; return orig; }
                if (!(body[branchAt].operand is Label)) { passthru++; return orig; }
                Label back = (Label)body[branchAt].operand;
                int backTargetAt = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].labels == null) continue;
                    for (int j = 0; j < body[i].labels.Count; j++)
                    {
                        if (body[i].labels[j].Equals(back)) { backTargetAt = i; break; }
                    }
                    if (backTargetAt >= 0) break;
                }
                if (backTargetAt < 0 || backTargetAt >= countCallAt) { passthru++; return orig; }

                
                int initAt = -1;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode == OpCodes.Stloc_0) { initAt = i; break; }
                }
                if (initAt < 1 || initAt > countCallAt) { passthru++; return orig; }
                if (body[initAt - 1].opcode != OpCodes.Ldc_I4_0) { passthru++; return orig; }
                if (HasLabelsOrBlocks(body[initAt - 1])) { passthru++; return orig; }

                
                body[countCallAt - 1] = new CodeInstruction(OpCodes.Ldsfld, countCacheField);
                body.RemoveAt(countCallAt);

                
                List<CodeInstruction> init = new List<CodeInstruction>(3);
                init.Add(new CodeInstruction(OpCodes.Ldsfld, eventsThisFrameField));
                init.Add(new CodeInstruction(OpCodes.Callvirt, countGetter));
                init.Add(new CodeInstruction(OpCodes.Stsfld, countCacheField));
                body.InsertRange(initAt - 1, init);

                rewrites++;
                return body;
            }
            catch
            {
                guardedFallbacks++;
                return orig != null ? (IEnumerable<CodeInstruction>)orig : instructions; // 半改写流绝不交还：只回未改写快照
            }
        }

        private static bool IsCallTo(CodeInstruction c, MethodInfo m)
        {
            if (c == null || m == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            return SameMethod(c.operand as MethodBase, m);
        }

        // 按名字 + 声明类型名 + 形参数比对：IL 里的被调者可能是 MemberRef，
        // 其 MetadataToken 与 MethodInfo 的 MethodDef token 不在同一编号空间，绝不比裸数值。
        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            Type da = a.DeclaringType;
            Type db = b.DeclaringType;
            if (da == null || db == null) return false;
            if (da.Name != db.Name) return false;
            return a.GetParameters().Length == b.GetParameters().Length;
        }

        private static bool IsSameField(FieldInfo a, FieldInfo b)
        {
            if (a == null || b == null) return false;
            if (a.Module == b.Module && a.MetadataToken == b.MetadataToken) return true;
            return a.Name == b.Name && a.DeclaringType == b.DeclaringType;
        }

        private static bool HasLabelsOrBlocks(CodeInstruction c)
        {
            if (c == null) return true;
            if (c.labels != null && c.labels.Count > 0) return true;
            if (c.blocks != null && c.blocks.Count > 0) return true;
            return false;
        }

        private static bool IsBranch(OpCode op)
        {
            return op.OperandType == OperandType.ShortInlineBrTarget
                || op.OperandType == OperandType.InlineBrTarget;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9060 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (inputStateType == null)
                return "G9060 目标类型缺失：Waylith.Input.InputState";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9060 目标方法缺失：InputState::BeginFrame(bool)";
            if (t.DeclaringType != inputStateType)
                return "G9060 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9060 目标极性错误：1.7 实测 BeginFrame 为静态方法（mdStatic=True），不得按实例方法绑定 __instance";
            if (t.ReturnType != typeof(void))
                return "G9060 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(bool) || ps[0].Name != "retainEvents")
                return "G9060 目标签名异常：要求 (System.Boolean retainEvents)，1.7 实测形参名 retainEvents";

            FieldInfo ef = eventsThisFrameField;
            if (ef == null) return "G9060 反射成员缺失：eventsThisFrame";
            if (!ef.IsStatic) return "G9060 eventsThisFrame 极性错误：1.7 实测为静态字段";
            Type ft = ef.FieldType;
            if (ft == null || !ft.IsGenericType || ft.GetGenericTypeDefinition() != typeof(List<>))
                return "G9060 eventsThisFrame 类型异常：" + (ft == null ? "(null)" : ft.FullName) + "，1.7 实测为泛型 List";

            MethodInfo cg = countGetter;
            if (cg == null) return "G9060 反射成员缺失：List<T>::get_Count";
            if (cg.IsStatic) return "G9060 get_Count 极性错误：1.7 实测为实例方法";

            FieldInfo cf = countCacheField;
            if (cf == null) return "G9060 内部缓存字段缺失：CachedCount";
            if (!cf.IsStatic) return "G9060 CachedCount 必须为静态字段";
            if (cf.FieldType != typeof(int)) return "G9060 CachedCount 类型异常：" + cf.FieldType.FullName;
            if (!cf.IsPublic) return "G9060 CachedCount 必须为 public：注入进宿主方法体的 ldsfld/stsfld 会撞可见性检查";

            MethodInfo tr = AccessTools.Method(typeof(G9060), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null || !tr.IsStatic || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9060 Transpiler 方法签名异常";

            
            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9060 锚点：BeginFrame codeSize=" + cs + "，1.7 实测 " + TargetCodeSize
                     + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9060 锚点：BeginFrame 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cCount = S062IlScan.CountCall(t, "get_Count", "List");
            if (cCount != TargetCountCalls)
                return "G9060 锚点：List::get_Count=" + cCount + "，1.7 实测 " + TargetCountCalls;
            int cItem = S062IlScan.CountCall(t, "get_Item", "List");
            if (cItem != TargetItemCalls)
                return "G9060 锚点：List::get_Item=" + cItem + "，1.7 实测 " + TargetItemCalls;
            int cPush = S062IlScan.CountCall(t, "Push", "Stack");
            if (cPush != TargetPushCalls)
                return "G9060 锚点：Stack::Push=" + cPush + "，1.7 实测 " + TargetPushCalls;
            int cClear = S062IlScan.CountCall(t, "Clear", "List");
            if (cClear != TargetListClearCalls)
                return "G9060 锚点：List::Clear=" + cClear + "，1.7 实测 " + TargetListClearCalls;
            int cArr = S062IlScan.CountCall(t, "Clear", "Array");
            if (cArr != TargetArrayClearCalls)
                return "G9060 锚点：Array::Clear=" + cArr + "，1.7 实测 " + TargetArrayClearCalls;
            int cEvents = S062IlScan.CountField(t, "eventsThisFrame", "InputState");
            if (cEvents != TargetEventsReads)
                return "G9060 锚点：eventsThisFrame 访问=" + cEvents + "，1.7 实测 " + TargetEventsReads;
            int cZero = S062IlScan.CountCall(t, "get_Zero", "Vector2");
            if (cZero != TargetZeroCalls)
                return "G9060 锚点：Vector2::get_Zero=" + cZero + "，1.7 实测 " + TargetZeroCalls;

            
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9060 锚点：BeginFrame IL 解码失败（" + derr + "）";
            int hitAt = -1;
            int hits = 0;
            for (int i = 0; i < decoded.Count; i++)
            {
                MethodBase g = decoded[i].Operand as MethodBase;
                if (g != null && g.Name == "get_Count") { hits++; hitAt = i; }
            }
            if (hits != 1)
                return "G9060 锚点：解码后 get_Count 命中=" + hits + "，要求 1";
            if (hitAt < 1 || hitAt + 1 >= decoded.Count)
                return "G9060 锚点：get_Count 位置异常（下标 " + hitAt + "）";
            FieldInfo before = decoded[hitAt - 1].Operand as FieldInfo;
            if (before == null || before.Name != "eventsThisFrame")
                return "G9060 锚点：get_Count 前一条不是 ldsfld eventsThisFrame";
            string afterOp = decoded[hitAt + 1].Op.Name;
            if (afterOp == null || !afterOp.StartsWith("blt", StringComparison.Ordinal))
                return "G9060 锚点：get_Count 后一条不是 blt 分支（实为 " + afterOp + "），循环结构已变";

            // ── 负对照：判据必须能 fail，否则是恒真闸 ──────────────────────
            if (AccessTools.Method(inputStateType, "BeginFrameX", new Type[] { typeof(bool) }) != null)
                return "G9060 负对照失守：编造方法 BeginFrameX 竟然存在（判据空转）";
            if (AccessTools.Field(inputStateType, "eventsThisFrameX") != null)
                return "G9060 负对照失守：编造字段 eventsThisFrameX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            rewrites = 0;
            passthru = 0;
            guardedFallbacks = 0;
            CachedCount = 0;
        }

        public static string Report()
        {
            return "G9060 重写=" + rewrites + "｜放行=" + passthru + "｜故障回落=" + guardedFallbacks;
        }
    }
}
