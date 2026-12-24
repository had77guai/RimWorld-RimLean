using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================================
    
    
    // 频率/簇：WARM_TICK / VC-RH-AI_JOB_PATH_DEBUG_STRING
    // =====================================================================================
    //
    
    
    
    //   IL 形状：
    
    
    
    //       AppendFormatted(pawn) / AppendLiteral(" at ") / AppendFormatted(pawn.Position)
    //       AppendLiteral(" ran out of path nodes while pathing to ") / AppendFormatted(destination)
    
    
    
    //       Clamp01 回填、GetDoor(...)?.Notify_PawnApproaching(...)。
    //
    
    
    
    //     本模块按实读行事：只消除耗尽分支内**重复**构造，不宣称消除正常路径的构造。
    //
    // -- 二、本模块消除的成本 ------------------------------------------------------------
    //   耗尽分支每次执行都重建 "{pawn} at {pawn.Position} ran out of path nodes while pathing to {destination}."
    //   其中 Pawn::ToString()（LabelShortCap 链路）本身就要建串，再加 handler 的 ToStringAndClear()，
    //   一次分支 = 多次字符串分配。同一 pather 上该分支常连续重复（路径已耗尽、pawn 仍在原地重试），
    //   此时 (pawn, Position, destination) 三元组逐字不变、串也逐字不变。
    //   本模块在耗尽分支内记住上一条串：三元组不变 ⇒ 直接复用、不再构造；三元组变了 ⇒ 照原样重造。
    //   ⚠ 日志调用本身一次不少：每次分支仍执行 Log::Error(同一串) 与 PatherFailed()。
    //
    // -- 三、为什么复用是等价的 ----------------------------------------------------------
    //   · 该串是 (pawn, pawn.Position, destination) 的纯函数：IL 上 handler 只 Append 这三者与四个
    //     字面量，不读 tick、不读 Rand、不读其它状态。
    //   · 复用前提是三元组逐项相等（IntVec3==、LocalTargetInfo 的 Thing 引用与 Cell 逐项相等）。
    //   · Log.Error 与 PatherFailed 的调用次数、参数（同一串）、顺序逐字不变 ⇒ 决策面零差异。
    //   · 唯一边界：若两条错误之间 pawn 显示名被改名，复用的串可能滞后一条。这属日志面，
    
    //
    // -- 四、安全阀 ----------------------------------------------------------------------
    //   · Prefix try/catch fail-open：任何异常都 return true（原方法原样执行）。
    //   · 若已写过日志再出异常，绝不 return true（会重复写日志），而是原样抛出。
    //   · 缓存用 ConditionalWeakTable 弱键，键死即消散；值里不存 Pawn 引用，不跨存档、不跨 pather。
    //   · Validate 断言：HostGen.V17、目标非空且为实例方法、pawn/destination 字段非空且非静态、
    
    //     Log::Error 与 PatherFailed 各恰 1 次调用、虚构成员名必须解析不到（负对照）。
    //     任一不符 ⇒ Validate 返回理由、模块不装。
    //   · 无时间窗口、无节奏门、无计数门（R4：判据是三元组是否重复，不依赖任何 tick 常量）。
    [LeanModule("G9032", "寻路下一格耗尽分支的日志串复用", 1, HostGen.V17), HarmonyPatch]
    public static class G9032
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（574）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 573;

        public const string ContractId = "G9032.VC-RH-AI.path-exhausted-log-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::Verse.AI.Pawn_PathFollower::SetupMoveIntoNextCell@0x060044C1（393B / 130 INSNS / EH=0）。"
            + "消除的成本：耗尽分支（curPath.NodesLeftCount <= 1）每次都重建 {pawn} at {pawn.Position} ran out of path nodes while pathing to {destination}. 这条 DefaultInterpolatedStringHandler 插值串；"
            + "同一 pather 连续报错时三元组 (pawn, Position, destination) 不变，本模块复用上一条串，不再构造。"
            + "行为严格等价依据：该串是上述三元组的纯函数，复用前提是三元组逐项相等；Log::Error 与 PatherFailed 的调用次数、参数与顺序逐字不变。"
            + "安全阀：Prefix try/catch fail-open（已写日志后异常则原样抛出，绝不重复执行原方法）；缓存为 ConditionalWeakTable 弱键、值不存 Pawn 引用；"
            + "Validate 断言宿主代际、目标实例方法、字段极性与 Prefix 签名、目标 IL 指纹（393B / ... 指令 / Log::Error 与 PatherFailed 各 1 次）及负对照。"
            + "生效条件：仅当耗尽分支在同一 pather 上重复且三元组不变；正常路径只多一次 curPath 字段读与 NodesLeftCount 属性读。";

        // -- 1.7 宿主指纹（Validate 逐条断言；不符即 Block，补丁不装）--
        private const int ExpectedCodeSize = 393;
        private const int ExpectedInstr = 130;

        private static MethodBase targetMethod;
        private static FieldInfo pawnField;
        private static FieldInfo destinationField;
        private static Action<Pawn_PathFollower> patherFailed;
        private static bool resolved;

        // 计数（Report 的真实运行时读数）：taken=接管耗尽分支次数，hits=复用串次数，
        
        private static long taken, hits, misses, fallbacks;

        private sealed class MsgBox
        {
            public IntVec3 Pos;
            public LocalTargetInfo Dest;
            public string Text;
            public bool Valid;
        }

        // 弱键表：键是 pather，值是上一条日志串；键死后条目自动消散。
        // 值里不存 Pawn 引用（pather 本身已蕴含其 pawn），故不构成跨帧 Pawn 持有。
        private static readonly ConditionalWeakTable<Pawn_PathFollower, MsgBox> Cache =
            new ConditionalWeakTable<Pawn_PathFollower, MsgBox>();

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Pawn_PathFollower), "SetupMoveIntoNextCell", Type.EmptyTypes, null);
            pawnField = AccessTools.Field(typeof(Pawn_PathFollower), "pawn");
            destinationField = AccessTools.Field(typeof(Pawn_PathFollower), "destination");
            MethodInfo failed = AccessTools.Method(typeof(Pawn_PathFollower), "PatherFailed", Type.EmptyTypes, null);
            if (failed != null && !failed.IsStatic)
            {
                try { patherFailed = (Action<Pawn_PathFollower>)Delegate.CreateDelegate(typeof(Action<Pawn_PathFollower>), failed); }
                catch (Exception) { patherFailed = null; }
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 安装形态：靶由 Resolve 在运行期解析，故显式挂补丁，不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodBase target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9032).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9032 要求合同政策 v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9032 仅支持 RimWorld 1.7，当前宿主=" + Gate.HostGenerationName;
            if (targetMethod == null) return "G9032 目标方法 Pawn_PathFollower.SetupMoveIntoNextCell() 缺失";
            if (targetMethod.IsStatic) return "G9032 目标方法应为实例方法，实测为静态";
            if (targetMethod.DeclaringType != typeof(Pawn_PathFollower)) return "G9032 目标方法声明类型异常：" + targetMethod.DeclaringType;
            if (targetMethod.GetParameters().Length != 0) return "G9032 目标方法应无参数";

            if (pawnField == null || pawnField.IsStatic) return "G9032 字段 pawn 缺失或极性错误";
            if (destinationField == null || destinationField.IsStatic) return "G9032 字段 destination 缺失或极性错误";
            if (patherFailed == null) return "G9032 私有方法 PatherFailed 强类型委托创建失败";

            MethodInfo mPre = typeof(G9032).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null) return "G9032 Prefix 方法缺失";
            if (mPre.ReturnType != typeof(bool)) return "G9032 Prefix 返回类型必须为 bool";
            ParameterInfo[] ps = mPre.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Pawn_PathFollower))
                return "G9032 Prefix 签名应为 (Pawn_PathFollower __instance)";

            // IL 指纹：393 字节 / 130 条指令 / Log::Error 恰 1 次 / PatherFailed 恰 1 次
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                byte[] il = body == null ? null : body.GetILAsByteArray();
                if (il == null || il.Length == 0) return "G9032 目标方法体不可读";
                if (il.Length != ExpectedCodeSize)
                    return "G9032 目标方法 codeSize=" + il.Length + "，要求 " + ExpectedCodeSize;
                int count, logErrors, failedCalls;
                string why;
                if (!TryWalk(targetMethod, out count, out logErrors, out failedCalls, out why))
                    return "G9032 目标方法 IL 解码失败：" + why;
                if (count != ExpectedInstr)
                    return "G9032 目标方法指令数=" + count + "，要求 " + ExpectedInstr;
                if (logErrors != 1)
                    return "G9032 目标方法 Log::Error 调用数=" + logErrors + "，要求 1";
                if (failedCalls != 1)
                    return "G9032 目标方法 PatherFailed 调用数=" + failedCalls + "，要求 1";
            }
            catch (Exception e) { return "G9032 锚点核验异常：" + Gate.Desc(e); }

            // 负对照：虚构成员名必须解析不到（否则上面的判据恒真、抓不到任何东西）
            if (AccessTools.Method(typeof(Pawn_PathFollower), "SetupMoveIntoNextCellZZZ", Type.EmptyTypes, null) != null)
                return "G9032 负对照失败：虚构方法名解析到了方法";
            if (AccessTools.Field(typeof(Pawn_PathFollower), "destinationZZZ") != null)
                return "G9032 负对照失败：虚构字段名解析到了字段";

            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Pawn_PathFollower __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
            bool logged = false;
            try
            {
                // 正常路径：只多一次字段读 + 一次属性读，随即交还原版。
                PawnPath path = __instance.curPath;
                if (path == null || path.NodesLeftCount > 1) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 解析不全（Validate 会 Block）时绝不接管：交还原版，行为不变。
                if (patherFailed == null || pawnField == null || destinationField == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Pawn pawn = pawnField.GetValue(__instance) as Pawn;
                if (pawn == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                object rawDest = destinationField.GetValue(__instance);
                if (!(rawDest is LocalTargetInfo)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                LocalTargetInfo dest = (LocalTargetInfo)rawDest;
                IntVec3 pos = pawn.Position;

                taken++;
                MsgBox box = Cache.GetOrCreateValue(__instance);
                string text;
                if (box.Valid && box.Pos == pos
                    && ReferenceEquals(box.Dest.Thing, dest.Thing) && box.Dest.Cell == dest.Cell)
                {
                    text = box.Text;
                    hits++;
                }
                else
                {
                    // 与宿主同一套插值写法 ⇒ 文本逐字相同（不是手拼）。
                    text = $"{pawn} at {pos} ran out of path nodes while pathing to {dest}.";
                    box.Pos = pos; box.Dest = dest; box.Text = text; box.Valid = true;
                    misses++;
                }
                Log.Error(text);
                logged = true;
                patherFailed(__instance);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9032.耗尽分支/" + Gate.Desc(e));
                // 已经写过日志时绝不能再跑原版：那会重复写日志、重复 PatherFailed。
                if (logged) throw;
                return true;
            }
        }

        public static void Clear()
        {
            taken = hits = misses = fallbacks = 0;
            Cache.Clear();
        }

        public static string Report()
        {
            return "G9032 taken=" + taken + " hits=" + hits + " misses=" + misses + " fallbacks=" + fallbacks
                + " codeSize=" + ExpectedCodeSize + " instr=" + ExpectedInstr;
        }

        // -- IL 走步器（Validate 用；与仓内 G372/G262 同一判定方式）-------------------------------
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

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

        private static int StepOf(OpCode oc)
        {
            int operand;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: operand = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: operand = 1; break;
                case OperandType.InlineVar: operand = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: operand = 8; break;
                case OperandType.InlineSwitch: operand = 4; break;
                default: operand = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + operand;
        }

        private static bool TryWalk(MethodBase mb, out int count, out int logErrors, out int failedCalls, out string err)
        {
            count = 0; logErrors = 0; failedCalls = 0; err = null;
            MethodBody body = mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                OpCode oc;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码越界@" + start; return false; }
                    if (!OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out oc)) { err = "未知双字节操作码@" + start; return false; }
                }
                else if (!OpByValue.TryGetValue((short)il[i], out oc)) { err = "未知操作码@" + start; return false; }
                int len = StepOf(oc);
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, i + (oc.Size == 2 ? 2 : 1));
                    if (n < 0) { err = "switch 表越界@" + start; return false; }
                    len = (oc.Size == 2 ? 2 : 1) + 4 + 4 * n;
                }
                if (len <= 0 || start + len > il.Length) { err = "指令越界@" + start; return false; }
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    int tok = BitConverter.ToInt32(il, i + (oc.Size == 2 ? 2 : 1));
                    try
                    {
                        MethodBase callee = mod.ResolveMethod(tok);
                        if (callee != null)
                        {
                            if (callee.Name == "Error" && callee.DeclaringType == typeof(Log)) logErrors++;
                            if (callee.Name == "PatherFailed" && callee.DeclaringType == typeof(Pawn_PathFollower)) failedCalls++;
                        }
                    }
                    catch (Exception) { }
                }
                count++;
                i = start + len;
            }
            if (i != il.Length) { err = "未精确落在方法体末尾@" + i; return false; }
            return true;
        }
    }
}
