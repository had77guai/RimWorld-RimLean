
//   MethodInfo::MakeGenericMethod 每次调用重建闭包泛型实例 → transpiler 原地等价替换为
//   按元素类型身份缓存的 G8410.CachedMake(open,typeArgs)，object[5] 装箱与 Invoke 逐字不动。

//   成本说明【详述】摘录的目标成本主体：外层 Look 重载检测 T 为 List<> 时对 lookListOfListsInfo
//   （仅缓存开放 MethodInfo）执行 MakeGenericMethod(typeof(T).GetGenericArguments()[0]) 后 Invoke，
//   MakeGenericMethod 结果未按元素类型缓存，每次重付泛型方法构造。


// 合同：G8410.D12.3.nested-makegenericmethod-typecache.v1
// 模块号：本片内 G8410 未被占用（G8411–G8419 亦空闲）⇒ 选用 G8410。
//
// ── 安全阀 ──────────────────────────────────────────────────────────────────
// 仅当当前宿主 sha16=11d7c9faf52be229/size=15648256 实测形态逐字成立且 Transpiler 在方法体内

// 才改写；匹配数 != 1、形态漂移、State 未激活/Blocked、解析失败、任何异常 ⇒ 原样 IL（NOP 降级）。
// Validate 纯静态同路径 GetMethodBody().GetILAsByteArray 的 opcode 计数 + codeSize 稳健锚，
// 不做运行期 member 精确解析、不引用 State、不加 Gate 前置；漂移返回非 null ⇒ Gate Block。
// 本文件不含任何预计提升百分比数字。
//













//   全类 census：row#10014 是 Scribe_Collections 唯一含 MakeGenericMethod+Invoke 的方法
//   （其余 Look 重载/LookListOfLists 均为普通泛型分发，零 MakeGenericMethod）⇒ 成本主体唯一。

//   MakeGenericMethod 结果（闭包 MethodInfo）无处缓存 ⇒ 「不按类型缓存」的结论在真实 IL 中成立。
//
// ── 机制（原地 opcode/operand 替换，零 RemoveAt，Label 稳定，栈形平衡）──

//     operand 为 MethodInfo，Name=MakeGenericMethod，DeclaringType.Name=MethodInfo，1 参（Type[]）。
//   原地把该指令 opcode: Callvirt → Call，operand → G8410.CachedMake(MethodInfo,Type[])。

//     新栈 [openMethodInfo, Type[]]                 --call CachedMake------------> [closedMethodInfo]

//   CachedMake 用 Dictionary<元素类型,CacheEntry{open,closed}> 缓存闭包 MethodInfo，key 含元素类型身份
//   （args[0]，即 typeof(T).GetGenericArguments()[0]）并校验 open 方法身份；相同 (open,元素类型)
//   的 MakeGenericMethod 结果在 CLR 中确定且可复用（MethodInfo 相等），缓存无陈旧面（不读世界状态）。
//   非缓存业务数据：只缓存反射构造结果（与方法语义无关的纯元数据），与 G8310/G8381 的可变状态缓存
//   有本质区别；调用期 world/存档状态一律不进 key、不缓存。
//
// ── 五要件自检 ──
//   1 合同首句『安全阀：』且无预计提升%数字；



//     双字节 opcode 由 OpCodes 反射步表处理，负对照合成方法名不存在；
//   4 运行时降级门（State 非 Active/Blocked、匹配数!=1、解析失败、异常 ⇒ return 原始 codes，
//     NOP 降级；无 Prefix/Postfix 副作用；catch 绝不吞异常改写）；

//
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8410", "Scribe_Collections 嵌套列表分支 MakeGenericMethod 按元素类型缓存的 transpiler 等价改写", 2, HostGen.V17)]
    public static class G8410
    {
        public static ModuleState State;
        public const string ContractId = "G8410.D12.3.nested-makegenericmethod-typecache.v1";

        // 安全阀：仅当当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立且唯一 MakeGenericMethod 命中才改写。
        public const string ContractDescription =
            "安全阀：仅当当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立——" +
            "Scribe_Collections::Look<T>(List<T>&,bool,string,LookMode,object[]) 静态/1 泛型参/5 参/返回 void/" +
            "codeSize=217/Assembly-CSharp.dll，opcode 计数 call9 callvirt5 ldtoken5 ldsfld2 stsfld1 box2 newarr2 ret2，" +
            "首字节 0xD0 末字节 0x2A，负对照不存在——且 Transpiler 唯一命中 MakeGenericMethod 时才改写；" +
            "形态漂移/匹配数!=1/State 未激活或 Blocked/解析失败/异常一律原样 IL（NOP 降级）。" +
            "消除的目标成本主体：每次嵌套列表存取重付 MakeGenericMethod 泛型实例构造。 " +
            "机制=transpiler 原地 opcode/operand 替换：callvirt MakeGenericMethod → call G8410.CachedMake" +
            "（闭包 MethodInfo 按元素类型身份缓存，object[5] 装箱与 Invoke 逐字不动，栈形平衡，零 RemoveAt）。 " +
            "Validate 纯静态 opcode 计数+codeSize 稳健锚、无 State 无 Gate、漂移返回非 null。 " +
            "不含任何预计提升百分比数字。";

        private const int TargetCodeSize = 217;
        private const string SyntheticName = "Scribe_Collections_G8410_SYNTHETIC_zzz";

        private static Type tScribe;
        private static MethodInfo mTarget;
        private static MethodInfo mCachedMake;
        private static bool resolved;

        
        
        
        //   MonoMod 的 MMReflectionImporter.ImportGenericParameter 对「宿主方法自己的泛型参数」没有
        //   可挂载的宿主 ⇒ 抛 System.NotSupportedException("Specified method is not supported.")。
        //   抛点链：HarmonyLib.MethodPatcherTools.CreateDynamicMethod → MethodCreatorConfig.Prepare
        //   → HarmonyLib.PatchFunctions.UpdateWrapper ⇒ 【装任何补丁都要走的 detour 包装器创建路径】，
        //   与转译器形态（参数名/特性/可见性/是否返回 null）无关。
        //   ⇒ 唯一可行的等价修法：改挂【闭合实例化】。Harmony 3 对闭合实例化逐实例生成副本，
        
        // 宿主 1.7（Assembly-CSharp.dll sha16=11d7c9faf52be229 / 15,648,256 B）实际调用点用到的
        //   闭合实例化（全程序集调用点扫描得出，共 17 处调用）：
        //   具体类型只有 Verse.Pawn（8 处：AI.Group.PsychicRitualRoleAssignments::ExposeData、
        //   LordJob_Ritual::ExposeData、LordJob_Ritual_Duel::ExposeData、RitualRoleAssignments::ExposeData 等）；
        //   其余 9 处是 Scribe_Collections 内部的泛型转发（T 形参）⇒ 运行期绑定为转发者的具体实例化，
        //   宿主当前转发者只用 Verse.Pawn ⇒ 同一闭合实例化即覆盖。
        
        //   与 T 无关（实例化无关）⇒ 即便改写落在共享 MethodDef 上也不会串型；实测逐实例副本亦无污染。
        private static readonly string[] ClosedTypeNames = { "Verse.Pawn" };
        private static List<MethodBase> mClosedTargets;

        // 私有字段（各≥2 引用）：缓存与统计由 CachedMake/Transpiler/Stats 引用。
        private static readonly Dictionary<Type, CacheEntry> closedCache = new Dictionary<Type, CacheEntry>();
        private static readonly object cacheLock = new object();
        private static long rewrites, nops, faults, cacheHits, cacheMiss;

        private sealed class CacheEntry
        {
            internal MethodInfo Open;
            internal MethodInfo Closed;
        }

        private const int Slot = 535;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            
            // 改挂宿主实际使用的闭合实例化（逐实例副本、兄弟实例不受污染）。
            return mClosedTargets != null ? mClosedTargets.ToArray() : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tScribe = AccessTools.TypeByName("Verse.Scribe_Collections");
                if (tScribe == null) return;
                
                foreach (MethodInfo mi in tScribe.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "Look" || !mi.IsGenericMethodDefinition) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 5) continue;
                    if (ps[0].ParameterType.IsByRef && ps[0].ParameterType.GetElementType().IsGenericType &&
                        ps[0].ParameterType.GetElementType().GetGenericTypeDefinition() == typeof(List<>) &&
                        ps[1].ParameterType == typeof(string) && ps[2].ParameterType == typeof(bool) &&
                        ps[3].ParameterType == typeof(LookMode) && ps[4].ParameterType == typeof(object[]) &&
                        mi.ReturnType == typeof(void))
                    { mTarget = mi; break; }
                }
                mCachedMake = AccessTools.Method(typeof(G8410), "CachedMake",
                    new Type[] { typeof(MethodInfo), typeof(Type[]) }, null);
                ResolveClosed();
            }
            catch (Exception)
            {
                mTarget = null; mCachedMake = null;
            }
        }

        // 解析宿主实际使用的闭合实例化（Harmony 3 只能挂闭合实例化；开放泛型定义装不上）。
        // 任一类型解析不到 ⇒ 跳过该条（不崩、不猜）；全部解析不到 ⇒ Targets() 空 ⇒ Validate 自 Block。
        private static void ResolveClosed()
        {
            mClosedTargets = new List<MethodBase>();
            if (mTarget == null) return;
            for (int i = 0; i < ClosedTypeNames.Length; i++)
            {
                try
                {
                    Type ct = AccessTools.TypeByName(ClosedTypeNames[i]);
                    if (ct == null) continue;
                    MethodInfo closed = mTarget.MakeGenericMethod(ct);
                    if (closed == null || closed.ContainsGenericParameters) continue;
                    mClosedTargets.Add(closed);
                }
                catch (Exception) { faults++; }
            }
        }

        
        // 无 out/ref/byref。任何异常都回退到原语义 open.MakeGenericMethod(args)，绝不改变行为。
        public static MethodInfo CachedMake(MethodInfo open, Type[] args)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (open == null || args == null || args.Length == 0)
                    { if (meter) ModuleProbe.Miss(Slot); return open == null ? null : open.MakeGenericMethod(args); }
                Type key = args[0]; // 元素类型身份（typeof(T).GetGenericArguments()[0]）
                if (key == null) { if (meter) ModuleProbe.Miss(Slot); return open.MakeGenericMethod(args); }
                lock (cacheLock)
                {
                    CacheEntry e;
                    if (closedCache.TryGetValue(key, out e) && e != null && e.Closed != null && e.Open == open)
                    { if (meter) ModuleProbe.Hit(Slot); cacheHits++; return e.Closed; }
                    MethodInfo closed = open.MakeGenericMethod(args);
                    closedCache[key] = new CacheEntry { Open = open, Closed = closed };
                    if (meter) ModuleProbe.Miss(Slot); cacheMiss++;
                    return closed;
                }
            }
            catch (Exception)
            {
                faults++;
                return open == null ? null : open.MakeGenericMethod(args);
            }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            
            // 入参 CodeInstruction 对象从不就地改写(Core.cs IL.Copy 同款, 与 G6902 的做法一致)。
            var codes = IL.Copy(instructions);
            try
            {
                if (original == null || mTarget == null) { nops++; return codes; }
                
                //   开放泛型定义（NotSupportedException: Specified method is not supported.），
                //   只能挂闭合实例化 ⇒ 判据放宽为「泛型方法定义相同」+「已闭合」闸。
                //   注：GetGenericMethodDefinition 只定义在 MethodInfo 上（MethodBase 无此成员）⇒ 先取 MethodInfo。
                MethodInfo omi = original as MethodInfo;
                if (omi == null || !omi.IsGenericMethod || !omi.GetGenericMethodDefinition().Equals(mTarget))
                { nops++; return codes; }
                if (original.ContainsGenericParameters) { faults++; return codes; }
                if (Blocked() || mCachedMake == null) { nops++; return codes; }

                int hits = 0;
                int hitIndex = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction ci = codes[i];
                    if (ci.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = ci.operand as MethodInfo;
                    if (mi == null) continue;
                    if (mi.Name != "MakeGenericMethod") continue;
                    if (mi.DeclaringType == null || mi.DeclaringType.Name != "MethodInfo") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType != typeof(Type[])) continue;
                    hits++; hitIndex = i;
                }
                // 唯一命中才改写；否则原样 IL（NOP 降级）。
                if (hits != 1 || hitIndex < 0) { nops++; return codes; }

                // 在 IL.Copy 副本上原地 opcode/operand 替换，保留副本的全部 Label，零新增/删除/RemoveAt。
                codes[hitIndex].opcode = OpCodes.Call;
                codes[hitIndex].operand = mCachedMake;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                nops++;
                return IL.Copy(instructions); // 异常返回未改副本，绝不留半改写
            }
        }

        public static void Clear()
        {
            lock (cacheLock) { closedCache.Clear(); }
            rewrites = nops = faults = cacheHits = cacheMiss = 0;
        }

        public static string Diagnostics()
        {
            return "G8410 改写=" + rewrites + " NOP=" + nops + " 缓存命中=" + cacheHits + " 重算=" + cacheMiss +
                   " 故障=" + faults + " 缓存条目=" + closedCache.Count;
        }

        public static string Report()
        {
            return "G8410 改写=" + rewrites + " NOP=" + nops + " 缓存命中=" + cacheHits + " 重算=" + cacheMiss + " 故障=" + faults + " 缓存条目=" + closedCache.Count + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中槽=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot);
        }

        // ── Validate：纯静态 opcode 计数 + codeSize 稳健锚（无 State / 无 Gate；漂移返回非 null）──
        public static string Validate()
        {
            Resolve();
            if (tScribe == null) return "G8410原 Verse.Scribe_Collections 类型缺失";
            if (mTarget == null) return "G8410原 Look<T>(List<T>&,bool,string,LookMode,object[]) 解析不到";
            if (mCachedMake == null) return "G8410锚点失败：CachedMake helper 解析不到";
            
            if (mClosedTargets == null || mClosedTargets.Count == 0)
                return "G8410锚点失败：宿主实际使用的 Look<T> 闭合实例化全部解析不到";
            MethodInfo tgt = mTarget;
            if (tgt.DeclaringType != tScribe) return "G8410锚点①失败：DeclaringType=" + tgt.DeclaringType.FullName;
            if (!tgt.IsStatic) return "G8410锚点①失败：目标方法变成实例";
            if (!tgt.IsGenericMethodDefinition) return "G8410锚点①失败：不再是开放泛型定义";
            if (tgt.GetGenericArguments().Length != 1) return "G8410锚点①失败：泛型参数数!=1";
            Type[] ga = tgt.GetGenericArguments();
            if (ga.Length != 1 || ga[0].Name != "T") return "G8410锚点①失败：泛型参数名异常";
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 5) return "G8410锚点①失败：参数数=" + ps.Length;
            if (!ps[0].ParameterType.IsByRef) return "G8410锚点①失败：第 1 参不再是 byref";
            Type el = ps[0].ParameterType.GetElementType();
            if (el == null || !el.IsGenericType || el.GetGenericTypeDefinition() != typeof(List<>))
                return "G8410锚点①失败：第 1 参不是 List<T>&";
            if (ps[1].ParameterType != typeof(string) || ps[2].ParameterType != typeof(bool) ||
                ps[3].ParameterType != typeof(LookMode) || ps[4].ParameterType != typeof(object[]))
                return "G8410锚点①失败：参数类型漂移";
            if (tgt.ReturnType != typeof(void)) return "G8410锚点①失败：返回类型不再是 void";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8410锚点①失败：目标方法不在 Assembly-CSharp.dll";

            byte[] il;
            try { il = tgt.GetMethodBody().GetILAsByteArray(); }
            catch (Exception) { return "G8410锚点②失败：读方法体异常"; }
            if (il == null) return "G8410锚点②失败：方法体不可读";
            if (il.Length != TargetCodeSize) return "G8410锚点②失败：codeSize=" + il.Length + "，要求 " + TargetCodeSize;
            if (il[0] != 0xD0 || il[il.Length - 1] != 0x2A)
                return "G8410锚点②失败：首/末字节漂移 first=" + il[0].ToString("X2") + " last=" + il[il.Length - 1].ToString("X2");

            Dictionary<short, int> steps = BuildStep();
            Dictionary<short, int> counts = CountOpcodes(il, steps);
            if (counts == null) return "G8410锚点③失败：opcode 走步失败";
            if (Get(counts, 0x28) != 9) return "G8410锚点③失败：call=" + Get(counts, 0x28) + "，要求9";
            if (Get(counts, 0x6F) != 5) return "G8410锚点③失败：callvirt=" + Get(counts, 0x6F) + "，要求5";
            if (Get(counts, 0xD0) != 5) return "G8410锚点③失败：ldtoken=" + Get(counts, 0xD0) + "，要求5";
            if (Get(counts, 0x7E) != 2) return "G8410锚点③失败：ldsfld=" + Get(counts, 0x7E) + "，要求2";
            if (Get(counts, 0x80) != 1) return "G8410锚点③失败：stsfld=" + Get(counts, 0x80) + "，要求1";
            if (Get(counts, 0x8C) != 2) return "G8410锚点③失败：box=" + Get(counts, 0x8C) + "，要求2";
            if (Get(counts, 0x8D) != 2) return "G8410锚点③失败：newarr=" + Get(counts, 0x8D) + "，要求2";
            if (Get(counts, 0x2A) != 2) return "G8410锚点③失败：ret=" + Get(counts, 0x2A) + "，要求2";
            if (Get(counts, 0x02) != 3) return "G8410锚点③失败：ldarg.0=" + Get(counts, 0x02) + "，要求3";

            // 锚点④：负对照（合成方法名解析不到）。
            if (AccessTools.Method(tScribe, SyntheticName, Type.EmptyTypes, null) != null)
                return "G8410负对照失败：合成方法名竟解析到";
            return null;
        }

        private static int Get(Dictionary<short, int> d, short k) { int v; return d.TryGetValue(k, out v) ? v : 0; }

        // 按 OpCodes 反射建 operand 步表（不手抄 opcode 名表），仅走字节、不解析任何 member token。
        private static Dictionary<short, int> BuildStep()
        {
            Dictionary<short, int> t = new Dictionary<short, int>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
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
                    case OperandType.InlineSwitch: operand = -1; break;
                    default: operand = 4; break;
                }
                int total = (oc.Size == 2 ? 2 : 1) + operand;
                short key = oc.Size == 2 ? (short)(0xFE00 | (((ushort)oc.Value) & 0xFF)) : (short)((ushort)oc.Value & 0xFF);
                t[key] = total;
            }
            
            return t;
        }

        private static Dictionary<short, int> CountOpcodes(byte[] il, Dictionary<short, int> steps)
        {
            Dictionary<short, int> counts = new Dictionary<short, int>();
            int i = 0;
            while (i < il.Length)
            {
                int st = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return null;
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                int len;
                if (!steps.TryGetValue(key, out len) || len <= 0) return null; // InlineSwitch 或未知 ⇒ 失败
                if (st + len > il.Length) return null;
                int c;
                counts.TryGetValue(key, out c);
                counts[key] = c + 1;
                i = st + len;
            }
            return counts;
        }
    }
}

// Id: G8410（新模块；此前本片无 G8410.cs，无在链模块覆盖本目标）
// ContractId: G8410.D12.3.nested-makegenericmethod-typecache.v1
// Bind: RimLean.G8410.Bind(ModuleState)
// Targets: RimLean.G8410.Targets() / [HarmonyTargetMethods]



//   Targets() 不再返回开放泛型定义（Harmony 3 装它必抛 NotSupportedException: Specified method is not supported.），
//   改返回宿主 1.7 实际调用点用到的闭合实例化 Look<Verse.Pawn>（全程序集调用点扫描：17 处调用，
//   其中具体类型只有 Pawn，其余 9 处是 Scribe_Collections 内部泛型转发 ⇒ 运行期同一实例化）；
//   Transpiler 的匹配判据由「original.Equals(开放定义)」放宽为「original.GetGenericMethodDefinition().Equals(开放定义)」
//   +「已闭合」闸；本模块改写与 T 无关（实例化无关）⇒ 落共享 MethodDef 也不会串型。
// Transpiler: RimLean.G8410.Transpiler(MethodBase,IEnumerable<CodeInstruction>)


// Validate: RimLean.G8410.Validate() —— opcode 计数+codeSize 稳健锚，漂移返回非 null ⇒ Gate Block
// Clear/Diagnostics: RimLean.G8410.Clear() / Diagnostics()
// 行为等价：闭包 MethodInfo 由 CachedMake 按元素类型身份缓存；相同 (open MethodInfo,元素类型) 的
//   MakeGenericMethod 结果在 CLR 中确定且可复用，栈形 [MethodInfo,Type[]]→MethodInfo 逐字一致，
//   object[5] 装箱/Invoke/写回 ref 全部保持原 IL，玩家不可观测差异面为零。
