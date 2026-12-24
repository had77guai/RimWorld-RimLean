using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    // ── G9286 · 任务奖励生成里的 Slate 同键重复取值去重 ──────────────────────────
    // 靶：RimWorld.QuestGen.QuestGen_Rewards::GiveRewards(...)（静态、返回 QuestPart_Choice）。
    //
    
    
    
    
    
    
    
    
    
    
    
    //     中间没有任何 slate.Set（Set 在另一分支）。
    //
    // ★ 为什么不是 Prefix：两处 Get 都在方法体内部，Prefix 无法改动直线代码；
    //   本方法 483 条指令也不可能整体复刻。故改用指令序列改写（无分支、无新 Label、无新局部变量）。
    // ★ 改写内容（严格逐路径等价）：
    
    
    
    
    //   指令数不变（5 换 5），每命中一次省一次 Slate 字典查找与类型判定。
    // ★ 安全阀：锚点必须各自恰好成立，否则原样放回指令、一行不改；任何异常同样原样放回。
    [LeanModule("G9286", "任务奖励 Slate 重复取值去重", 1, HostGen.V17), HarmonyPatch]
    public static class G9286
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(617)；打点见NoteHit（Transpiler 注入的运行时回调）（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 616;

        public const string ContractId = "G9286.VC-RH-QUEST_NODE_SLATE_BUILD.giverewards-slate-dedup.v1";
        public const string ContractDescription =
            "改什么：任务奖励生成时对 inSignal 这个 Slate 键的重复取值去重。" +
            "当前方法体里该键被读两次（形参为空分支读完写回形参后，无条件分支再读同一键，中间无写），" +
            "本模块在唯一一次 Set 之后补一次真实读取并写回形参，再把第二次读键改为读形参并记一次命中。" +
            "好处：每次调用少一次 Slate 字典查找与类型判定（收益很小、未实测，不承诺百分比或秒数）。" +
            "代价：Set 分支多一次等价读取、命中路径多四个静态字段操作。指令数不变。" +
            "安全：锚点不唯一或任何异常时原样放回指令，不打补丁。";

        private const string InSignalKey = "inSignal";

        private static MethodInfo targetMethod;
        private static MethodInfo slateGetString;
        private static MethodInfo slateSetString;
        private static FieldInfo inSignalChoiceUsed;
        private static MethodInfo noteHitMethod;
        private static bool resolved;

        private static int hits;
        private static int rewrites;
        private static int fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(QuestGen_Rewards), "GiveRewards", new[]
                {
                    typeof(Quest), typeof(RewardsGeneratorParams), typeof(string), typeof(string), typeof(string),
                    typeof(Verse.Grammar.RulePack), typeof(Verse.Grammar.RulePack), typeof(bool?), typeof(Action),
                    typeof(int?), typeof(bool), typeof(Pawn), typeof(bool), typeof(bool), typeof(float?)
                });
                MethodInfo get = typeof(Slate).GetMethod("Get", BindingFlags.Public | BindingFlags.Instance);
                if (get != null && get.IsGenericMethodDefinition) slateGetString = get.MakeGenericMethod(typeof(string));
                MethodInfo set = typeof(Slate).GetMethod("Set", BindingFlags.Public | BindingFlags.Instance);
                if (set != null && set.IsGenericMethodDefinition) slateSetString = set.MakeGenericMethod(typeof(string));
                inSignalChoiceUsed = AccessTools.Field(typeof(QuestPart_Choice), "inSignalChoiceUsed");
                noteHitMethod = AccessTools.Method(typeof(G9286), "NoteHit", new[] { typeof(string) });
            }
            catch (Exception)
            {
                targetMethod = null;
                slateGetString = null;
                slateSetString = null;
                inSignalChoiceUsed = null;
                noteHitMethod = null;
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

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9286 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9286 目标方法缺失：QuestGen_Rewards::GiveRewards(...)";
            if (!targetMethod.IsStatic)
                return "G9286 目标方法不再是静态方法，锚点形态已变";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(QuestPart_Choice))
                return "G9286 目标方法返回类型形态不符（应为 QuestPart_Choice）";
            if (targetMethod.GetParameters().Length != 15)
                return "G9286 目标方法形参数量已变：" + targetMethod.GetParameters().Length;
            if (slateGetString == null || slateSetString == null)
                return "G9286 Slate::Get<T>/Set<T> 缺失或不再是泛型方法";
            if (inSignalChoiceUsed == null)
                return "G9286 QuestPart_Choice.inSignalChoiceUsed 字段缺失";
            if (inSignalChoiceUsed.IsStatic || inSignalChoiceUsed.FieldType != typeof(string))
                return "G9286 inSignalChoiceUsed 极性或类型不符（须为 string 实例字段）";
            if (noteHitMethod == null || !noteHitMethod.IsStatic)
                return "G9286 命中计数方法 NoteHit(string) 缺失或非静态";
            if (noteHitMethod.ReturnType != typeof(string))
                return "G9286 NoteHit 返回类型形态不符（须为 string）";

            MethodInfo tr = typeof(G9286).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (tr == null)
                return "G9286 Transpiler 方法签名异常";
            if (!typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9286 Transpiler 返回类型形态不符";

            // IL 锚点自校准：从当前方法体现场推导，不硬编码历史计数。
            int codeSize;
            string norm, err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
                return "G9286 目标方法 IL 读取失败：" + err;
            if (codeSize <= 0 || string.IsNullOrEmpty(norm))
                return "G9286 目标方法 IL 指纹异常（长度或归一化指纹为空）";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null)
                return "G9286 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != codeSize)
                return "G9286 IL 长度两路不一致：" + (il == null ? -1 : il.Length) + " vs " + codeSize;

            List<CodeInstruction> list = OriginalInstructions();
            if (list == null)
                return "G9286 取不到宿主原始指令视图";
            int firstGet, secondGet, setIdx;
            if (!Scan(list, out firstGet, out secondGet, out setIdx))
                return "G9286 锚点不成立：首个取值=" + firstGet + " 第二个取值=" + secondGet + " 写入=" + setIdx
                     + "（要求各恰 1 处、第二个取值在写入之后、且前后指令形态逐字吻合）";
            return null;
        }

        private static List<CodeInstruction> OriginalInstructions()
        {
            try
            {
                DynamicMethod dm = new DynamicMethod("G9286_IL", typeof(void), Type.EmptyTypes);
                return PatchProcessor.GetOriginalInstructions(targetMethod, dm.GetILGenerator());
            }
            catch (Exception) { return null; }
        }

        private static bool IsSlateGetString(CodeInstruction c)
        {
            if (c.opcode != OpCodes.Callvirt) return false;
            MethodInfo m = c.operand as MethodInfo;
            if (m == null || m.Name != "Get" || m.DeclaringType != typeof(Slate)) return false;
            if (!m.IsGenericMethod || m.GetGenericArguments().Length != 1) return false;
            return m.GetGenericArguments()[0] == typeof(string);
        }

        private static bool IsSlateSetString(CodeInstruction c)
        {
            if (c.opcode != OpCodes.Callvirt) return false;
            MethodInfo m = c.operand as MethodInfo;
            if (m == null || m.Name != "Set" || m.DeclaringType != typeof(Slate)) return false;
            if (!m.IsGenericMethod || m.GetGenericArguments().Length != 1) return false;
            return m.GetGenericArguments()[0] == typeof(string);
        }

        private static bool IsStarg(CodeInstruction c, int index)
        {
            if (c.opcode != OpCodes.Starg_S) return false;
            if (c.operand == null) return false;
            try { return Convert.ToInt32(c.operand) == index; } catch (Exception) { return false; }
        }

        // 取值点的压栈四连必须是 slate 本地槽 + "inSignal" 字面量 + 默认值 null + 非绝对名 false。
        private static bool IsKeyPrologue(List<CodeInstruction> list, int getIdx)
        {
            if (getIdx < 4) return false;
            return list[getIdx - 4].opcode == OpCodes.Ldloc_0
                && list[getIdx - 3].opcode == OpCodes.Ldstr
                && Equals(list[getIdx - 3].operand, InSignalKey)
                && list[getIdx - 2].opcode == OpCodes.Ldnull
                && list[getIdx - 1].opcode == OpCodes.Ldc_I4_0;
        }

        private static bool Scan(List<CodeInstruction> list, out int firstGet, out int secondGet, out int setIdx)
        {
            firstGet = -1;
            secondGet = -1;
            setIdx = -1;
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                CodeInstruction c = list[i];
                if (IsSlateGetString(c))
                {
                    if (firstGet < 0) firstGet = i;
                    else if (secondGet < 0) secondGet = i;
                    else return false;
                }
                else if (IsSlateSetString(c))
                {
                    if (setIdx >= 0) return false;
                    setIdx = i;
                }
            }
            if (firstGet < 0 || secondGet < 0 || setIdx < 0) return false;
            if (secondGet <= setIdx || firstGet >= setIdx) return false;
            if (secondGet + 1 >= list.Count) return false;
            if (!IsKeyPrologue(list, firstGet) || !IsKeyPrologue(list, secondGet)) return false;
            if (!IsStarg(list[firstGet + 1], 2)) return false;
            CodeInstruction after = list[secondGet + 1];
            if (after.opcode != OpCodes.Stfld) return false;
            FieldInfo f = after.operand as FieldInfo;
            if (f == null || f.DeclaringType != typeof(QuestPart_Choice) || f.Name != "inSignalChoiceUsed") return false;
            // 本模块会把 inSignal（形参索引 2）改写成 Slate 当前值：它在此之后必须不再被读取，
            // 否则改写会改变后续行为。逐条扫全方法，不假定。
            for (int i = secondGet + 2; i < list.Count; i++)
            {
                CodeInstruction c = list[i];
                if (c.opcode == OpCodes.Ldarg_2) return false;
                if (c.opcode == OpCodes.Ldarg_S || c.opcode == OpCodes.Ldarga_S)
                {
                    if (c.operand == null) return false;
                    try { if (Convert.ToInt32(c.operand) == 2) return false; } catch (Exception) { return false; }
                }
            }
            return true;
        }

        private static bool Apply(List<CodeInstruction> list, int secondGet, int setIdx)
        {
            if (noteHitMethod == null || slateGetString == null) return false;
            // ① Set 之后补一次真实读取并写回 inSignal 形参（Set 分支之后该键的值就是它）。
            List<CodeInstruction> block = new List<CodeInstruction>
            {
                new CodeInstruction(OpCodes.Ldloc_0),
                new CodeInstruction(OpCodes.Ldstr, InSignalKey),
                new CodeInstruction(OpCodes.Ldnull),
                new CodeInstruction(OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Callvirt, slateGetString),
                new CodeInstruction(OpCodes.Starg_S, (byte)2),
            };
            // 先在未改动的工作列表上判界，通过后再插入：判界不过直接返回、不动列表（半改写不出门）。
            if (list == null || setIdx < 0 || secondGet < 0) return false;
            if (secondGet + 1 >= list.Count) return false;
            int idx = secondGet + block.Count;
            if (idx + 1 >= list.Count) return false;
            list.InsertRange(setIdx + 1, block);
            // ② 「压栈四连 + Get」→「读形参 + 命中计数」，5 换 5，栈高度不变。
            list[idx - 4].opcode = OpCodes.Ldarg_2;
            list[idx - 4].operand = null;
            list[idx - 3].opcode = OpCodes.Call;
            list[idx - 3].operand = noteHitMethod;
            list[idx - 2].opcode = OpCodes.Nop;
            list[idx - 2].operand = null;
            list[idx - 1].opcode = OpCodes.Nop;
            list[idx - 1].operand = null;
            list[idx].opcode = OpCodes.Nop;
            list[idx].operand = null;
            return true;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = null;
            List<CodeInstruction> pristine = null;
            try
            {
                list = IL.Copy(instructions);
                // pristine 为改动前的未改副本（IL.Copy 逐条新建指令对象，与入参不别名）：
                // Apply 失败与 catch 一律返回它，半改写工作列表绝不出门（半改写隔离的修复）。
                pristine = IL.Copy(list);
                Resolve();
                int firstGet, secondGet, setIdx;
                if (!Scan(list, out firstGet, out secondGet, out setIdx))
                {
                    fallbacks++;
                    return pristine;
                }
                if (!Apply(list, secondGet, setIdx))
                {
                    fallbacks++;
                    return pristine;
                }
                rewrites++;
                return list;
            }
            catch (Exception e)
            {
                fallbacks++;
                try { Gate.Block(State, "G9286.Transpiler/" + Gate.Desc(e)); } catch (Exception) { }
                if (pristine != null) return pristine;
                try { return IL.Copy(instructions); } catch (Exception) { return instructions; }
            }
        }

        // 命中路径的计数点：第二个取值点被改写成「读形参 + 调用本方法」，
        // 因此 hits 有真实的自增点（运行时由注入的 IL 调用），不是为消警告补的假赋值。
        private static string NoteHit(string signal)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Interlocked.Increment(ref hits);
            if (meter) ModuleProbe.Hit(Slot);
            return signal;
        }

        public static string Report()
        {
            return "G9286 hits=" + hits + " rewrites=" + rewrites + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=不适用]";
        }
    }
}
