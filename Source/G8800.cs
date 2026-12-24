

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Verse;
using RimWorld;
using RimWorld.BaseGen;

namespace RimLean
{
    [LeanModule("G8800", "SinglePawn 兜底 PawnKindDef 全库 Where 改为按图缓存候选表，保持原 RandomElement 随机流", 2, HostGen.V17), HarmonyPatch]
    public static class G8800
    {
        public static ModuleState State;
        public const string ContractId = "G8800.D12.2.singlepawn-pawnkind-filter-cache.v1";

        public const string ContractDescription =
            "本模块消除的成本主体\n" +
            "SymbolResolver_SinglePawn::Resolve(ResolveParams) 在 rp.singlePawnKindDef 为空时，每次都对\n" +
            "DefDatabase<PawnKindDef>.AllDefsListForReading 执行 Enumerable.Where(默认非玩家阵营过滤)，\n" +
            "再交给 GenCollection.RandomElement；1.7 真 IL 为一段 12 指令块。\n" +
            "机制：transpiler 把该12指令块替换为一次 G8800.ChoosePawnKind；候选表按 Map 与 DefDatabase\n" +
            "列表引用/Count 失效重建，编译期索引循环逐项复刻原谓词并保持原顺序。\n" +
            "正确性：原 RandomElement 对 Where 惰性序列先 ToList 再 Rand.Range；缓存表是同样的有序 List，\n" +
            "helper逐字复刻其IList快路（空表同一Log.Warning、Rand.Range(0,Count)、List索引），随机数消耗与选中元素逐位相同。\n" +
            "PawnGenerator::GeneratePawn 全管线不删、不缓存、不改语义；只消除全库重复过滤这一成本主体。\n" +
            "运行时降级：Gate.CanUse 为假、缓存构建异常或 State.Blocked 时 helper 回退原版 Where+RandomElement；\n" +
            "transpiler 锚点不唯一/标签冲突/任何异常均原样返回 body（NOP放行）。\n" +
            "1.7锚：Resolve codeSize=.../instrs=.../IL SHA256=b36abcbaeea09513ba02f64d385e85c5fd7f33e402ff922f15c0318ba2255c0f；\n" +
            "5041复核：Resolve codeSize=.../instrs=.../归一化IL指纹=124f7e5424f16c5d（纯 token 平移）；CanResolve codeSize=48/instrs=23；随机选择成员的真 IL 见配套取证记录。";

        private const int ResolveCode = 586;
        private const int ResolveInstrs = 217;
        
        
        //   判据：原始 IL SHA256 → 归一化 IL 指纹（Gate.TryComputeNormalizedIlSha16 标准）+ codeSize + instrs，fail-closed 不放松。
        private const string ResolveNormSha16 = "124f7e5424f16c5d";
        private const int CanResolveCode = 48;
        private const int CanResolveInstrs = 23;
        private const int BlockLen = 12;

        private static MethodBase target;
        private static MethodInfo helper, whereMethod, randomMethod, allDefsGetter, rangeMethod, predicateMethod;
        private static List<PawnKindDef> cache;
        private static List<PawnKindDef> cacheSource;
        private static Map cacheMap;
        private static int cacheSourceCount;
        private static long calls, rebuilt, degraded, rewrites, nops, hits;
        // ★ RimLean 探针：Slot=清单行号(500)，在 ChoosePawnKind helper 的真实分支记录。
        private const int Slot = 499;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            target = AccessTools.Method(typeof(SymbolResolver_SinglePawn), "Resolve", new Type[] { typeof(ResolveParams) });
            return target == null ? new MethodBase[0] : new MethodBase[] { target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static bool VanillaPredicate(PawnKindDef kind)
        {
            // 逐字复刻 <>c::<Resolve>b__1_0；故意不在缓存层吞异常。
            return kind.defaultFactionDef == null || !kind.defaultFactionDef.isPlayer;
        }

        private static PawnKindDef VanillaChoose()
        {
            return GenCollection.RandomElement(DefDatabase<PawnKindDef>.AllDefsListForReading.Where(VanillaPredicate));
        }

        private static void EnsureCache()
        {
            List<PawnKindDef> all = DefDatabase<PawnKindDef>.AllDefsListForReading;
            Map map = BaseGen.globalSettings == null ? null : BaseGen.globalSettings.map;
            if (!ReferenceEquals(cacheSource, all) || !ReferenceEquals(cacheMap, map) ||
                cache == null || cacheSourceCount != all.Count)
            {
                var fresh = new List<PawnKindDef>(all.Count);
                for (int i = 0; i < all.Count; i++)
                    if (VanillaPredicate(all[i])) fresh.Add(all[i]);
                cache = fresh;
                cacheSource = all;
                cacheMap = map;
                cacheSourceCount = all.Count;
                rebuilt++;
            }
        }

        internal static PawnKindDef ChoosePawnKind()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            bool allowed;
            try { allowed = Gate.CanUse(State); }
            catch (Exception e) { Probe.ReportException(Slot, "G8800", e); degraded++; return VanillaChoose(); }
            if (!allowed) { if (meter) ModuleProbe.Fallback(Slot); return VanillaChoose(); }
            try { EnsureCache(); }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G8800", e);
                degraded++;
                return VanillaChoose();
            }
            
            if (cache.Count == 0)
            {
                // 真宿主 GenCollection.RandomElement(IEnumerable<T>) 空表走 Log.Warning，非 Error。
                Log.Warning("Getting random element from empty collection.");
                if (meter) ModuleProbe.Miss(Slot);
                return null;
            }
            PawnKindDef chosen = cache[Rand.Range(0, cache.Count)];
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return chosen;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> source = IL.Copy(instructions);
            List<CodeInstruction> original = IL.Copy(source);
            List<CodeInstruction> body = IL.Copy(source);
            try
            {
                if (helper == null || (State != null && State.Blocked)) { nops++; return original; }
                int found = 0, at = -1;
                for (int i = 0; i < body.Count; i++)
                    if (IsCall(body[i], randomMethod)) { found++; at = i; }
                if (found != 1 || at < BlockLen - 1) { nops++; return original; }

                int start = at - BlockLen + 1;
                if (!MatchesBlock(body, start)) { nops++; return original; }
                
                
                
                // 删除，不产生悬空。只有「来自区间外分支的 label」（外部跳入）才会因区间删除而
                // 悬空，必须 fail-closed 跳过。判据：区间内指令携带的 label 必须全部由区间内分支
                
                // 接到 replacement 上。与 Validate 的同源关系：块内分支/目标形态已被全方法 IL
                // SHA256 + instrs + MatchesBlock 锁定，本判据只做运行时安全前提，形态漂移时必然
                // 走 fail-closed，不再出现 Validate 放行而 Transpiler 误跳。
                HashSet<Label> innerBranchTargets = new HashSet<Label>();
                for (int i = 0; i < BlockLen; i++)
                {
                    CodeInstruction ci = body[start + i];
                    if (ci.opcode.OperandType != OperandType.ShortInlineBrTarget &&
                        ci.opcode.OperandType != OperandType.InlineBrTarget &&
                        ci.opcode.OperandType != OperandType.InlineSwitch) continue;
                    if (ci.operand is Label) innerBranchTargets.Add((Label)ci.operand);
                    else if (ci.operand is Label[])
                        foreach (Label l in (Label[])ci.operand) innerBranchTargets.Add(l);
                }
                for (int j = 1; j < BlockLen; j++)
                {
                    if (body[start + j].labels == null) continue;
                    foreach (Label label in body[start + j].labels)
                        if (!innerBranchTargets.Contains(label))
                        { nops++; return original; }
                }

                var replacement = new CodeInstruction(OpCodes.Call, helper);
                if (body[start].labels != null)
                    foreach (Label label in body[start].labels) replacement.labels.Add(label);
                body.RemoveRange(start, BlockLen);
                body.Insert(start, replacement);
                rewrites++;
                if (State != null) State.Hits++;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G8800", e);
                nops++;
                return original;
            }
        }

        private static bool MatchesBlock(List<CodeInstruction> b, int s)
        {
            if (s < 0 || s + BlockLen > b.Count) return false;
            return b[s].opcode == OpCodes.Call && IsCall(b[s], allDefsGetter) &&
                   b[s + 1].opcode == OpCodes.Ldsfld && b[s + 2].opcode == OpCodes.Dup &&
                   b[s + 3].opcode == OpCodes.Brtrue_S && b[s + 4].opcode == OpCodes.Pop &&
                   b[s + 5].opcode == OpCodes.Ldsfld && b[s + 6].opcode == OpCodes.Ldftn &&
                   b[s + 7].opcode == OpCodes.Newobj && b[s + 8].opcode == OpCodes.Dup &&
                   b[s + 9].opcode == OpCodes.Stsfld && b[s + 10].opcode == OpCodes.Call &&
                   IsCall(b[s + 10], whereMethod) && b[s + 11].opcode == OpCodes.Call &&
                   IsCall(b[s + 11], randomMethod);
        }

        public static void Clear()
        {
            cache = null; cacheSource = null; cacheMap = null; cacheSourceCount = -1;
            calls = rebuilt = degraded = rewrites = nops = hits = 0;
        }

        public static string Diagnostics()
        {
            return "G8800 calls=" + calls + " rebuilt=" + rebuilt + " hits=" + hits +
                   " rewrites=" + rewrites + " nops=" + nops + " degraded=" + degraded;
        }

        public static string Report()
        {
            return "G8800 调用=" + calls + "｜重建=" + rebuilt + "｜命中=" + hits + "｜降级=" + degraded + "｜改写=" + rewrites + "｜NOP=" + nops + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        private static bool SameMethod(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null || a.Name != b.Name || a.DeclaringType != b.DeclaringType) return false;
            Type[] ag = a.IsGenericMethod ? a.GetGenericArguments() : Type.EmptyTypes;
            Type[] bg = b.IsGenericMethod ? b.GetGenericArguments() : Type.EmptyTypes;
            if (ag.Length != bg.Length) return false;
            for (int i = 0; i < ag.Length; i++) if (ag[i] != bg[i]) return false;
            ParameterInfo[] ap = a.GetParameters(), bp = b.GetParameters();
            if (ap.Length != bp.Length) return false;
            for (int i = 0; i < ap.Length; i++) if (ap[i].ParameterType != bp[i].ParameterType) return false;
            return true;
        }

        private static bool IsCall(CodeInstruction ci, MethodInfo want)
        {
            return ci.operand is MethodInfo && SameMethod((MethodInfo)ci.operand, want);
        }

        private static int CountCalls(List<CodeInstruction> body, MethodInfo want)
        {
            int n = 0;
            foreach (CodeInstruction ci in body)
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    if (IsCall(ci, want)) n++;
            return n;
        }

        private static int CountFieldLoads(List<CodeInstruction> body, Type owner, string field)
        {
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                FieldInfo f = ci.operand as FieldInfo;
                if (f != null && f.DeclaringType == owner && f.Name == field &&
                    (ci.opcode == OpCodes.Ldfld || ci.opcode == OpCodes.Ldsfld)) n++;
            }
            return n;
        }

        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();
        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.FieldType == typeof(OpCode))
                { OpCode op = (OpCode)f.GetValue(null); t[(int)op.Value & 0xFFFF] = op; }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    return n < 0 ? -1 : 4 + 4 * n;
                default: return -1;
            }
        }

        private static bool Decode(MethodBase m, out List<CodeInstruction> body)
        {
            body = new List<CodeInstruction>();
            MethodInfo mi = m as MethodInfo;
            if (mi == null || mi.GetMethodBody() == null) return false;
            byte[] il = mi.GetMethodBody().GetILAsByteArray();
            if (il == null) return false;
            Type[] ta = mi.DeclaringType != null && mi.DeclaringType.IsGenericType ? mi.DeclaringType.GetGenericArguments() : null;
            Type[] ma = mi.IsGenericMethod ? mi.GetGenericArguments() : null;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i]; int code;
                if (b == 0xFE)
                { if (i + 1 >= il.Length) return false; code = 0xFE00 | il[i + 1]; i += 2; }
                else { code = b; i++; }
                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) return false;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) return false;
                object operand = null;
                try
                {
                    if (op.OperandType == OperandType.InlineString) operand = mi.Module.ResolveString(BitConverter.ToInt32(il, i));
                    else if (op.OperandType == OperandType.InlineMethod) operand = mi.Module.ResolveMethod(BitConverter.ToInt32(il, i), ta, ma);
                    else if (op.OperandType == OperandType.InlineField) operand = mi.Module.ResolveField(BitConverter.ToInt32(il, i), ta, ma);
                    else if (op.OperandType == OperandType.InlineType) operand = mi.Module.ResolveType(BitConverter.ToInt32(il, i), ta, ma);
                    else if (len == 1) operand = (int)(sbyte)il[i];
                    else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                    else if (len == 4) operand = BitConverter.ToInt32(il, i);
                    else if (len == 8) operand = BitConverter.ToInt64(il, i);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G8800", e); return false; }
                body.Add(new CodeInstruction(op, operand));
                i += len;
            }
            return i == il.Length;
        }

        private static MethodInfo ClosedRandomElement()
        {
            MethodInfo def = AccessTools.Method(typeof(GenCollection), "RandomElement", new Type[] { typeof(IEnumerable<PawnKindDef>) });
            if (def != null) return def;
            foreach (MethodInfo m in typeof(GenCollection).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                if (m.Name == "RandomElement" && m.IsGenericMethodDefinition)
                {
                    ParameterInfo[] p = m.GetParameters();
                    
                    // 不相等；必须按 GetGenericTypeDefinition 比较，并确认实参就是本方法的泛形参。
                    if (p.Length == 1 && p[0].ParameterType.IsGenericType &&
                        p[0].ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>) &&
                        p[0].ParameterType.GetGenericArguments()[0] == m.GetGenericArguments()[0])
                        return m.MakeGenericMethod(typeof(PawnKindDef));
                }
            return null;
        }

        private static MethodInfo ClosedWhere()
        {
            MethodInfo def = AccessTools.Method(typeof(Enumerable), "Where", new Type[] { typeof(IEnumerable<PawnKindDef>), typeof(Func<PawnKindDef, bool>) });
            if (def != null) return def;
            foreach (MethodInfo m in typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (m.Name == "Where" && m.IsGenericMethodDefinition)
                {
                    ParameterInfo[] p = m.GetParameters();
                    
                    // 借此排除 Where<TSource>(IEnumerable<TSource>, Func<TSource,int,bool>) 带索引重载。
                    if (p.Length == 2 && p[0].ParameterType.IsGenericType &&
                        p[0].ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>) &&
                        p[0].ParameterType.GetGenericArguments()[0] == m.GetGenericArguments()[0] &&
                        p[1].ParameterType.IsGenericType &&
                        p[1].ParameterType.GetGenericTypeDefinition() == typeof(Func<,>) &&
                        p[1].ParameterType.GetGenericArguments()[0] == m.GetGenericArguments()[0] &&
                        p[1].ParameterType.GetGenericArguments()[1] == typeof(bool))
                        return m.MakeGenericMethod(typeof(PawnKindDef));
                }
            return null;
        }

        private static MethodInfo FindPredicate()
        {
            MethodInfo found = null;
            foreach (Type nested in typeof(SymbolResolver_SinglePawn).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                foreach (MethodInfo m in nested.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    if (m.Name == "<Resolve>b__1_0")
                    {
                        ParameterInfo[] p = m.GetParameters();
                        if (p.Length != 1 || p[0].ParameterType != typeof(PawnKindDef)) continue;
                        if (found != null) return null;
                        found = m;
                    }
            return found;
        }

        public static string Validate()
        {
            try
            {
                if (Gate.ContractPolicyVersion < 4) return "G8800要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17) return "G8800仅在1.7宿主代际验证";
                target = AccessTools.Method(typeof(SymbolResolver_SinglePawn), "Resolve", new Type[] { typeof(ResolveParams) });
                if (target == null || target.DeclaringType != typeof(SymbolResolver_SinglePawn) || target.IsStatic)
                    return "G8800 Resolve靶身份/实例性不符";
                if (target.GetParameters().Length != 1 || target.GetParameters()[0].ParameterType != typeof(ResolveParams))
                    return "G8800 Resolve签名不符";
                if (((MethodInfo)target).ReturnType != typeof(void)) return "G8800 Resolve返回类型≠void";
                MethodInfo canResolve = AccessTools.Method(typeof(SymbolResolver_SinglePawn), "CanResolve", new Type[] { typeof(ResolveParams) });
                List<CodeInstruction> canBody;
                if (canResolve == null || !Decode(canResolve, out canBody) || canBody.Count != CanResolveInstrs ||
                    canResolve.GetMethodBody().GetILAsByteArray().Length != CanResolveCode)
                    return "G8800 CanResolve codeSize/instrs锚漂移";
                string baselineErr = Gate.VerifyTargetBaseline("G8800", target, ResolveCode, ResolveNormSha16);
                if (baselineErr != null) return baselineErr;
                List<CodeInstruction> body;
                if (!Decode(target, out body)) return "G8800 Resolve IL解码未干净落尾";
                if (body.Count != ResolveInstrs || target.GetMethodBody().GetILAsByteArray().Length != ResolveCode)
                    return "G8800 Resolve codeSize/instrs漂移";

                helper = AccessTools.Method(typeof(G8800), "ChoosePawnKind", Type.EmptyTypes);
                allDefsGetter = AccessTools.PropertyGetter(typeof(DefDatabase<PawnKindDef>), "AllDefsListForReading");
                whereMethod = ClosedWhere();
                randomMethod = ClosedRandomElement();
                predicateMethod = FindPredicate();
                rangeMethod = AccessTools.Method(typeof(Rand), "Range", new Type[] { typeof(int), typeof(int) });
                if (helper == null || helper.ReturnType != typeof(PawnKindDef)) return "G8800 helper解析失败";
                if (allDefsGetter == null || allDefsGetter.ReturnType != typeof(List<PawnKindDef>)) return "G8800 AllDefsListForReading锚非List<PawnKindDef>";
                if (whereMethod == null || randomMethod == null || rangeMethod == null) return "G8800 Where/RandomElement/Rand.Range锚缺失";
                if (!randomMethod.IsGenericMethod || randomMethod.GetGenericArguments().Length != 1 ||
                    randomMethod.GetGenericArguments()[0] != typeof(PawnKindDef) ||
                    randomMethod.GetParameters().Length != 1 ||
                    randomMethod.GetParameters()[0].ParameterType != typeof(IEnumerable<PawnKindDef>))
                    return "G8800 RandomElement封闭泛型签名不符";
                if (!whereMethod.IsGenericMethod || whereMethod.GetGenericArguments().Length != 1 ||
                    whereMethod.GetGenericArguments()[0] != typeof(PawnKindDef) ||
                    !allDefsGetter.IsStatic || !rangeMethod.IsStatic || !helper.IsStatic)
                    return "G8800 Where/getter/Range/helper静态性或泛型锚不符";
                if (predicateMethod == null || predicateMethod.GetMethodBody().GetILAsByteArray().Length != 25)
                    return "G8800 原谓词<Resolve>b__1_0缺失或codeSize≠25";
                if (CountCalls(body, allDefsGetter) != 1 || CountCalls(body, whereMethod) != 1 || CountCalls(body, randomMethod) != 1)
                    return "G8800 全库过滤链锚计数必须各为1";
                int at = -1;
                for (int i = 0; i < body.Count; i++) if (IsCall(body[i], randomMethod)) at = i;
                if (at < BlockLen - 1 || !MatchesBlock(body, at - BlockLen + 1)) return "G8800 12指令过滤块形态不符";

                List<CodeInstruction> pred;
                if (!Decode(predicateMethod, out pred) || pred.Count != 11) return "G8800 原谓词IL解码/指令数不符";
                if (CountFieldLoads(pred, typeof(PawnKindDef), "defaultFactionDef") != 2 ||
                    CountFieldLoads(pred, typeof(FactionDef), "isPlayer") != 1)
                    return "G8800 原谓词字段锚不符";
                foreach (CodeInstruction ci in pred)
                    if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Newobj)
                        return "G8800 原谓词含调用，不再是纯字段过滤";

                List<CodeInstruction> randBody;
                if (!Decode(randomMethod, out randBody)) return "G8800 RandomElement IL解码失败";
                if (CountCalls(randBody, rangeMethod) != 2) return "G8800 RandomElement 两条选择路径的Rand.Range锚≠2";
                FieldInfo globalField = AccessTools.Field(typeof(BaseGen), "globalSettings");
                FieldInfo mapField = AccessTools.Field(typeof(GlobalSettings), "map");
                if (globalField == null || !globalField.IsStatic || globalField.FieldType != typeof(GlobalSettings) ||
                    mapField == null || mapField.FieldType != typeof(Map))
                    return "G8800 BaseGen.globalSettings.map缓存键锚缺失或签名不符";
                if (AccessTools.Method(typeof(SymbolResolver_SinglePawn), "ResolveZZZ_G8800", new Type[] { typeof(ResolveParams) }) != null)
                    return "G8800 负对照泄漏";

                cache = null; cacheSource = null; cacheMap = null; cacheSourceCount = -1;
                return null;
            }
            catch (Exception e) { return "G8800 Validate异常/" + Gate.Desc(e); }
        }
    }
}



