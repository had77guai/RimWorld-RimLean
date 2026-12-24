using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    // ── G9285 · 任务「记忆念头」信号解析外提 ────────────────────────────────────
    // 靶：RimWorld.QuestGen.QuestGen_Misc::AddMemoryThought(Quest, IEnumerable<Pawn>,
    
    //
    
    
    //   方法体逐条要点：
    
    
    
    
    
    
    
    
    
    
    //   ⇒ HardcodedSignalWithQuestID 与 Slate 取值都在循环体内，而它们的输入
    //     （inSignal 形参、QuestGen.slate、QuestGen.quest.id）在循环内不变：循环体只写
    //     新建的 QuestPart 与 quest.parts，没有任何 slate.Set / 身份变更。
    //
    // ★ 等价性：本前缀逐条复刻原方法体，只把上面两笔循环不变计算外提到第一次迭代；
    //   每个 pawn 仍然新建自己的 QuestPart_AddMemoryThought 并逐个 quest.AddPart
    //   （顺序 = pawn 枚举顺序），addToLookTargets 仍走 GetValueOrDefault(true)（null 时与原版 ?? true 一致）。
    //   空集合时一次都不算（惰性外提），与原方法一致；枚举仍只枚举一次、仍会 Dispose。
    // ★ 安全阀：任何异常都记一次 fallback；尚未写入任何 QuestPart 时 return true 交还原生。
    //   若已写入过部件则**不**回落（重跑原方法会重复添加部件），改为原样抛出。
    [LeanModule("G9285", "任务记忆念头信号外提", 1, HostGen.V17), HarmonyPatch]
    public static class G9285
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（558）；打点见 Prefix（Entered=入口 / Fallback=守卫假放行原版 / Hit=信号外提复刻完成短路；无Miss分支；异常catch：未写入放行/已写入重抛，均不计）。
        private const int Slot = 557;

        public const string ContractId = "G9285.VC-RH-QUEST_NODE_SLATE_BUILD.add-memory-thought.v1";
        public const string ContractDescription =
            "改什么：任务生成给一批 pawn 逐个挂「记忆念头」任务部件时，每个 pawn 都要重算一次信号名" +
            "（HardcodedSignalWithQuestID 查表 + 仅在为 null 时一次 Slate 取值），而这两笔在循环内不变。" +
            "本模块在循环第一次迭代时只算一次、后续 pawn 复用；每个 pawn 的 QuestPart 仍逐个新建并写入 quest。" +
            "好处：N 个 pawn 的信号解析由 N 次降为 1 次（收益很小、未实测，不承诺百分比或秒数）。" +
            "安全：任何异常一律回落原生执行；已写入部件后不回落而是原样抛出，避免重复添加。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(QuestGen_Misc), "AddMemoryThought", new[]
                {
                    typeof(Quest), typeof(IEnumerable<Pawn>), typeof(ThoughtDef),
                    typeof(string), typeof(Pawn), typeof(bool?)
                });
            }
            catch (Exception)
            {
                targetMethod = null;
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
                return "G9285 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9285 目标方法缺失：QuestGen_Misc::AddMemoryThought(Quest,IEnumerable<Pawn>,ThoughtDef,string,Pawn,Nullable<bool>)";
            if (!targetMethod.IsStatic)
                return "G9285 目标方法不再是静态方法，前缀复刻前提不成立";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void))
                return "G9285 目标方法返回类型形态不符（应为 void）";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 6
                || ps[0].ParameterType != typeof(Quest)
                || ps[1].ParameterType != typeof(IEnumerable<Pawn>)
                || ps[2].ParameterType != typeof(ThoughtDef)
                || ps[3].ParameterType != typeof(string)
                || ps[4].ParameterType != typeof(Pawn)
                || ps[5].ParameterType != typeof(bool?))
                return "G9285 目标方法形参已变（数量或类型），前缀复刻前提不成立";

            // 复刻所需的宿主成员：逐个核存在性与静态极性，不按名字假定。
            FieldInfo questField = typeof(QuestGen).GetField("quest", BindingFlags.Public | BindingFlags.Static);
            if (questField == null || !questField.IsStatic || questField.FieldType != typeof(Quest))
                return "G9285 QuestGen.quest 字段缺失或极性不符（须为 static Quest）";
            FieldInfo slateField = typeof(QuestGen).GetField("slate", BindingFlags.Public | BindingFlags.Static);
            if (slateField == null || !slateField.IsStatic || slateField.FieldType != typeof(Slate))
                return "G9285 QuestGen.slate 字段缺失或极性不符（须为 static Slate）";
            MethodInfo hardcoded = typeof(QuestGenUtility).GetMethod("HardcodedSignalWithQuestID",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (hardcoded == null || !hardcoded.IsStatic || hardcoded.ReturnType != typeof(string))
                return "G9285 QuestGenUtility.HardcodedSignalWithQuestID(string) 缺失或形态不符";
            MethodInfo slateGet = typeof(Slate).GetMethod("Get", BindingFlags.Public | BindingFlags.Instance);
            if (slateGet == null || !slateGet.IsGenericMethodDefinition)
                return "G9285 Slate::Get<T> 缺失或不再是泛型方法";
            MethodInfo slateGetString = slateGet.MakeGenericMethod(typeof(string));
            if (slateGetString.GetParameters().Length != 3 || slateGetString.ReturnType != typeof(string))
                return "G9285 Slate::Get<string> 形参或返回类型已变";
            MethodInfo addPart = typeof(Quest).GetMethod("AddPart", BindingFlags.Public | BindingFlags.Instance,
                null, new[] { typeof(QuestPart) }, null);
            if (addPart == null)
                return "G9285 Quest::AddPart(QuestPart) 缺失";
            ConstructorInfo partCtor = typeof(QuestPart_AddMemoryThought).GetConstructor(Type.EmptyTypes);
            if (partCtor == null)
                return "G9285 QuestPart_AddMemoryThought 无参构造缺失";
            string fieldErr = CheckInstanceField("inSignal", typeof(string))
                ?? CheckInstanceField("def", typeof(ThoughtDef))
                ?? CheckInstanceField("pawn", typeof(Pawn))
                ?? CheckInstanceField("otherPawn", typeof(Pawn))
                ?? CheckInstanceField("addToLookTargets", typeof(bool));
            if (fieldErr != null) return fieldErr;

            MethodInfo pre = typeof(G9285).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre == null)
                return "G9285 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool))
                return "G9285 Prefix 必须返回 bool 才能短路原方法";

            // IL 锚点自校准：期望值由当前方法体与当前成员 token 现场推导，不硬编码历史计数。
            int codeSize;
            string norm, err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
                return "G9285 目标方法 IL 读取失败：" + err;
            if (codeSize <= 0 || string.IsNullOrEmpty(norm))
                return "G9285 目标方法 IL 指纹异常（长度或归一化指纹为空）";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null)
                return "G9285 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != codeSize)
                return "G9285 IL 长度两路不一致：" + (il == null ? -1 : il.Length) + " vs " + codeSize;
            int newobj = CountCall(il, 0x73, partCtor.MetadataToken);
            int sig = CountCall(il, 0x28, hardcoded.MetadataToken);
            int add = CountCall(il, 0x6F, addPart.MetadataToken);
            if (newobj != 1 || sig != 1 || add != 1)
                return "G9285 方法体结构已变：newobj=" + newobj + " 信号解析=" + sig + " AddPart=" + add + "（各要求 1 处）";
            return null;
        }

        private static string CheckInstanceField(string name, Type expected)
        {
            FieldInfo f = typeof(QuestPart_AddMemoryThought).GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f == null) return "G9285 QuestPart_AddMemoryThought." + name + " 字段缺失";
            if (f.IsStatic) return "G9285 QuestPart_AddMemoryThought." + name + " 不再是实例字段（极性不符）";
            if (f.FieldType != expected) return "G9285 QuestPart_AddMemoryThought." + name + " 类型已变";
            return null;
        }

        // 统计 IL 字节流里「opcode + 4 字节 token」的精确出现次数。
        // token 由当前成员现场取得，因此这是自校准断言（宿主重排 token 也不会误报）。
        private static int CountCall(byte[] il, byte opcode, int token)
        {
            int count = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != opcode) continue;
                if (il[i + 1] != (byte)(token & 0xFF)) continue;
                if (il[i + 2] != (byte)((token >> 8) & 0xFF)) continue;
                if (il[i + 3] != (byte)((token >> 16) & 0xFF)) continue;
                if (il[i + 4] != (byte)((token >> 24) & 0xFF)) continue;
                count++;
            }
            return count;
        }

        [HarmonyPrefix]
        private static bool Prefix(IEnumerable<Pawn> pawns, ThoughtDef def, string inSignal, Pawn otherPawn, bool? addToLookTargets)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            int made = 0;
            try
            {
                bool haveSignal = false;
                string signal = null;
                foreach (Pawn pawn in pawns)
                {
                    if (!haveSignal)
                    {
                        string hardcoded = QuestGenUtility.HardcodedSignalWithQuestID(inSignal);
                        signal = hardcoded ?? QuestGen.slate.Get<string>("inSignal", null, false);
                        haveSignal = true;
                    }
                    QuestPart_AddMemoryThought part = new QuestPart_AddMemoryThought();
                    part.inSignal = signal;
                    part.def = def;
                    part.pawn = pawn;
                    part.otherPawn = otherPawn;
                    part.addToLookTargets = addToLookTargets.GetValueOrDefault(true);
                    QuestGen.quest.AddPart(part);
                    made++;
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                fallbacks++;
                if (made == 0) return true;
                throw;
            }
        }

        public static string Report()
        {
            return "G9285 hits=" + hits + " fallbacks=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
