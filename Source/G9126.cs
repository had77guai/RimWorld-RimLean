// G9126 · Stage C · S3_P012_G9126 · 世界查看器 LINQ 调用零分配替换（部分覆盖）



// 本模块只替换其中可严格等价的两处为同签名手写遍历（原位改 operand，不增删指令、不动 label、不改调用序）。
// 其余 Select/MaxBy 保留原生：它们与消费者融合才可去分配，且三条 LINQ 指令本身是分支目标，删合并必须搬 label，本骨架不做。

//   指纹需先拿到对象集合（循环依赖）。故不做 Prefix 跳过、不做缓存，ContractDescription 如实写部分覆盖。
// Validate 用组合式锚：方法级身份锚（成员反射动态取被解析成员自身 MetadataToken，不写死；方法体以归一化 SHA+codeSize 锁定）+ 方法体内结构断言（指令计数一致性、
//   LINQ 调用多重集与泛型实参、入口调用序、局部变量可读、字段/调用关系式）。指令级单成分在全程序集均不唯一，
//   故禁止单成分宽锚；任一断言不符即 Validate 失败 fail-closed 不挂载。Transpiler 全或无：先扫后改，锚非各恰 1 次整表不动。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9126", "世界查看器 LINQ 调用零分配替换", 3, HostGen.V17), HarmonyPatch]
    public static class G9126
    {
        public static ModuleState State;
        private const int Slot = 584;
        // ★ RimLean 探针：Slot=清单第585行，计数约定（Entered 入口 / guard 记 Fallback / Hit 生效 / Miss 未生效，catch 不计）。
        public const string ContractId = "G9126.ExactOrder.CellInspectorDrawer.DrawWorldInspector.v1";
        public const string ContractDescription =
            "部分覆盖：ExactKey Assembly-CSharp::Verse.CellInspectorDrawer::DrawWorldInspector@0x06003021（5041 实测，原 0x0600301F 纯平移；令牌动态取被解析成员自身 MetadataToken，不写死）（private static void，0 参）。" +
            "只把方法体内 Enumerable.Count<Pawn>(IEnumerable<Pawn>,Func<Pawn,bool>) 与 Enumerable.Any<TileMutatorDef>(IEnumerable<TileMutatorDef>) " +
            "两处调用原位 1:1 替换为同签名零分配手写遍历（仅改 operand，不增删指令、不动 label、不改调用序，任一锚非恰 1 次整表交还原 IL）；" +
            "其余 3 处 LINQ（Select 两处、MaxBy 一处）保留原生迭代器。「命中期 0 B」不可达（IL 闭包每调用必分配），" +
            "「(tile,对象集合指纹) 缓存」循环依赖不采用，本模块无缓存。Validate 组合锚=归一化 SHA+codeSize（1250B/322指令，5041 实测）+ 结构断言（指令计数、" +
            "LINQ 调用多重集、泛型实参、入口序、局部数可读），任一不符或异常一律放行原生执行。";

        private static MethodInfo targetMethod;
        private static bool resolved;
        private static long rewrites, nops, faults;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try { targetMethod = AccessTools.Method(typeof(CellInspectorDrawer), "DrawWorldInspector", Type.EmptyTypes); }
            catch (Exception e) { Probe.ReportException(Slot, "G9126", e); targetMethod = null; }
        }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod == null ? new MethodBase[0] : new MethodBase[] { targetMethod };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodInfo GetReplacement(string name)
        {
            try { return typeof(G9126).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public); }
            catch (Exception e) { Probe.ReportException(Slot, "G9126", e); return null; }
        }

        // 同一成员判定：名字 + 声明类型全名 + 泛型首实参 + 形参数，缺一不认。operand 实例可能与本模块解析出的不是同一对象，
        // 不能用 ReferenceEquals（G9280 实测教训）；多加形参数维度是为了与同名谓词重载 Any(source,predicate) 分开。
        private static bool IsLinqCall(CodeInstruction c, string name, Type genericArg, int paramCount)
        {
            if (c == null || c.opcode != OpCodes.Call) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null || mi.DeclaringType == null) return false;
            if (mi.DeclaringType.FullName != "System.Linq.Enumerable") return false;
            if (mi.Name != name || !mi.IsGenericMethod) return false;
            Type[] ga = mi.GetGenericArguments();
            if (ga.Length == 0 || ga[0] != genericArg) return false;
            return mi.GetParameters().Length == paramCount;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes;
            try { codes = new List<CodeInstruction>(instructions); }
            catch (Exception e) { Probe.ReportException(Slot, "G9126", e); faults++; return instructions; }
            try
            {
                if (Blocked() || targetMethod == null) { nops++; return codes; }
                MethodInfo countReplacement = GetReplacement("CountPawn");
                MethodInfo anyReplacement = GetReplacement("AnyMutator");
                if (countReplacement == null || anyReplacement == null) { nops++; return codes; }

                // 第一遍纯扫描不改任何指令：两锚各恰好命中 1 次才进入第二遍，失败时 codes 与入表逐对象未动，天然全或无。
                int countIdx = -1, anyIdx = -1, countHits = 0, anyHits = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (IsLinqCall(codes[i], "Count", typeof(Pawn), 2)) { countIdx = i; countHits++; }
                    else if (IsLinqCall(codes[i], "Any", typeof(TileMutatorDef), 1)) { anyIdx = i; anyHits++; }
                }
                if (countHits != 1 || anyHits != 1) { nops++; return codes; }

                // 第二遍只改两处 operand；失败立刻还原原 operand 再交还整表，绝不半注入。
                object origCount = codes[countIdx].operand;
                object origAny = codes[anyIdx].operand;
                try
                {
                    codes[countIdx].operand = countReplacement;
                    codes[anyIdx].operand = anyReplacement;
                }
                catch (Exception e) {
                    Probe.ReportException(Slot, "G9126", e);
                    codes[countIdx].operand = origCount;
                    codes[anyIdx].operand = origAny;
                    faults++;
                    return codes;
                }
                rewrites += countHits + anyHits;
                return codes;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9126", e);
                faults++;
                return codes;
            }
        }

        // 与 Enumerable.Count(source,predicate) 逐语义等价：空源/空谓词回落原调用复现同一抛错，枚举序与谓词调用序不变。
        private static int CountPawn(IEnumerable<Pawn> source, Func<Pawn, bool> predicate)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null || predicate == null) { if (meter) ModuleProbe.Miss(Slot); return Enumerable.Count(source, predicate); }
            List<Pawn> list = source as List<Pawn>;
            if (list != null)
            {
                int n = 0;
                List<Pawn>.Enumerator e = list.GetEnumerator();
                while (e.MoveNext()) { if (predicate(e.Current)) n++; }
                if (meter) ModuleProbe.Hit(Slot);
                return n;
            }
            int c = 0;
            foreach (Pawn p in source) { if (predicate(p)) c++; }
            if (meter) ModuleProbe.Hit(Slot);
            return c;
        }

        // 与 Enumerable.Any(source) 逐语义等价：空源回落原调用复现 ArgumentNullException；只做一次 MoveNext，不读 Current。
        private static bool AnyMutator(IEnumerable<TileMutatorDef> source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) { if (meter) ModuleProbe.Miss(Slot); return Enumerable.Any(source); }
            List<TileMutatorDef> list = source as List<TileMutatorDef>;
            if (list != null)
            {
                List<TileMutatorDef>.Enumerator e = list.GetEnumerator();
                bool anyList = e.MoveNext();
                if (meter) ModuleProbe.Hit(Slot);
                return anyList;
            }
            using (IEnumerator<TileMutatorDef> e = source.GetEnumerator()) { bool anyGen = e.MoveNext(); if (meter) ModuleProbe.Hit(Slot); return anyGen; }
        }

        public static void Clear() { rewrites = nops = faults = 0; }

        public static string Report()
        {
            return "G9126 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " targets=" + Targets().Length;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9126 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9126 目标方法缺失";
            if (!targetMethod.IsStatic) return "G9126 目标方法极性异常（实测 mdStatic=True）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void) || mi.GetParameters().Length != 0)
                return "G9126 目标方法签名异常（期望 void 无参静态）";
            if (mi.DeclaringType == null || mi.DeclaringType.FullName != "Verse.CellInspectorDrawer")
                return "G9126 目标声明类型异常";
            // 方法级身份锚（A类动态令牌）：目标已由类型+签名经 AccessTools 解析，期望令牌取被解析成员自身
            
            // 方法体身份改由归一化 SHA + codeSize 锁定（token 平移免疫、体漂移 fail-closed），
            // 与下述结构断言合取。单成分指令在全程序集不唯一，唯一性由此合取提供。
            string baselineErr = Gate.VerifyTargetBaseline("G9126", targetMethod, 1250, "19a2d6abb8a6eaf0");
            if (baselineErr != null) return baselineErr;
            if (targetMethod.Module == null || targetMethod.Module.Name != "Assembly-CSharp.dll")
                return "G9126 目标不在 Assembly-CSharp.dll";
            if (S062IlScan.OpcodeTableEntries < 200) return "G9126 IL 解码器未就绪";
            int codeSize = S062IlScan.CodeSize(targetMethod);
            if (codeSize <= 0) return "G9126 方法体不可读";
            int insCount = S062IlScan.CountInstructions(targetMethod);
            if (insCount <= 0) return "G9126 指令数读不到";
            if (insCount != 322) return "G9126 指令数漂移 instr=" + insCount + "（5041 实测 322）";
            // 局部变量结构：只断言可读且非空（实测 13 个），不写死历史计数。
            MethodBody body;
            try { body = mi.GetMethodBody(); } catch (Exception e) { Probe.ReportException(Slot, "G9126", e); body = null; }
            if (body == null || body.LocalVariables == null || body.LocalVariables.Count <= 0)
                return "G9126 局部变量结构不可读";
            // 一次解码同时做四组结构断言：解码条数与 CountInstructions 自校准一致、LINQ 调用多重集、泛型实参身份、入口调用序。
            List<S062IlScan.Ins> ins; string err;
            if (!S062IlScan.TryDecode(targetMethod, out ins, out err)) return "G9126 IL 解码失败 " + err;
            if (ins.Count != insCount) return "G9126 指令计数自校准不一致";
            int cntCount = 0, cntCountPawn = 0, cntAny = 0, cntAnyMut = 0, cntSelect = 0, cntMaxBy = 0;
            int idxMouseUI = -1, idxUnderMouse = -1, idxMouseTile = -1;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodBase op = ins[i].Operand as MethodBase;
                if (op == null) continue;
                if (op.Name == "get_MousePositionOnUI" && idxMouseUI < 0) idxMouseUI = i;
                else if (op.Name == "WorldObjectsUnderMouse" && idxUnderMouse < 0) idxUnderMouse = i;
                else if (op.Name == "MouseTile" && idxMouseTile < 0) idxMouseTile = i;
                MethodInfo gm = op as MethodInfo;
                if (gm == null || !gm.IsGenericMethod || gm.DeclaringType == null) continue;
                if (gm.DeclaringType.FullName != "System.Linq.Enumerable") continue;
                Type[] ga = gm.GetGenericArguments();
                if (ga.Length == 0) continue;
                if (gm.Name == "Count") { cntCount++; if (ga[0] == typeof(Pawn) && gm.GetParameters().Length == 2) cntCountPawn++; }
                else if (gm.Name == "Any") { cntAny++; if (ga[0] == typeof(TileMutatorDef) && gm.GetParameters().Length == 1) cntAnyMut++; }
                else if (gm.Name == "Select") cntSelect++;
                else if (gm.Name == "MaxBy") cntMaxBy++;
            }
            if (cntCount != 1 || cntCountPawn != 1) return "G9126 锚 Count<Pawn> match=" + cntCount + " generic=" + cntCountPawn;
            if (cntAny != 1 || cntAnyMut != 1) return "G9126 锚 Any<TileMutatorDef> match=" + cntAny + " generic=" + cntAnyMut;
            // 未替换的三处 LINQ 形状必须仍在原位：多重集一旦漂移说明宿主结构已变，fail-closed 放行原生。
            if (cntSelect != 2 || cntMaxBy != 1) return "G9126 LINQ 调用多重集漂移 Select=" + cntSelect + " MaxBy=" + cntMaxBy;
            // 自校准关系式：Count 的源字段出现次数应与 Count<Pawn> 的泛型命中次数相等（由方法体双侧推出，不写死数字）。
            if (S062IlScan.CountField(targetMethod, "pawns", "Caravan") != cntCountPawn)
                return "G9126 Count 源字段与调用数不配对";
            if (S062IlScan.CountCall(targetMethod, "MoveNext", "Enumerator") != 1) return "G9126 foreach 结构漂移";
            if (S062IlScan.CountOp(targetMethod, "endfinally") != 1) return "G9126 finally 结构漂移";
            if (!(idxMouseUI >= 0 && idxUnderMouse > idxMouseUI && idxMouseTile > idxUnderMouse))
                return "G9126 入口调用序漂移";
            MethodInfo replCount = GetReplacement("CountPawn");
            MethodInfo replAny = GetReplacement("AnyMutator");
            if (replCount == null || replAny == null || !replCount.IsStatic || !replAny.IsStatic)
                return "G9126 替换体签名缺失";
            if (replCount.ReturnType != typeof(int) || replCount.GetParameters().Length != 2 ||
                replAny.ReturnType != typeof(bool) || replAny.GetParameters().Length != 1)
                return "G9126 替换体签名与原 LINQ 不一致";
            if (AccessTools.Method(typeof(CellInspectorDrawer), "DrawWorldInspector_G9126_Fabricated", Type.EmptyTypes) != null)
                return "G9126 负对照失败：伪造方法竟存在";
            return null;
        }
    }
}
