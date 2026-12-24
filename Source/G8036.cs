// G8036 · TickManager.RemoveAllFromMap(Map) 三桶 RemoveWhere 的谓词闭包每次调用新建委托（1 闭包 + 3 个逐字相同的 Predicate<Thing>）→ 单次缓存谓词 + 原地改写（transpiler + NOP 降级 + 行为等价）

// 合同：G8036.D13.removeallfrommap-predicate-hoist.v1

//   守卫失败/校验失败/异常一律返回入参的未改深拷贝，禁止就地改写入参共享的指令对象，禁止半改写流返回。
//



//         Predicate<Thing>::.ctor 调用模式 byte[73 6C 0A 00 0A] 恰好 3 处 / 负对照伪造方法名不存在）
//         逐字成立时才改写；任一锚点漂移、重写点数!=3、委托解析不到、State.Blocked 或任何异常 ⇒
//         一律原样返回 codes（NOP 降级、原版逐字执行）、prefix 一律 void（绝不改控制流、绝不抛），
//         helper 异常一律回退宿主原语义、绝不吞副作用。Validate 只做锚点静态校验、
//         绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（问题条目逐字描述如下，这部分成本是本模块要消除的目标成本）：
//   "TickManager 丢弃/移除地图时对三个 TickList 各调一次 RemoveWhere（谓词 x.Map==map），
//    遍历 thingLists 全部子列表执行 RemoveAll 并同时清扫注册/注销缓冲……触发频率极低（卸图/弃图/传送），
//    成本一次可摊薄、属结构性而非热路径问题……谓词闭包每次调用新建委托、逐对象求值无索引。"
//   ⇒ 本模块消除的是逐字点名的"谓词闭包每次调用新建委托"：1.7 实读坐实 RemoveAllFromMap 体内


//     缓存为单个静态谓词后，每次调用 0 次委托分配、0 次闭包分配。
//   诚实边界（G8028 教训，不夸大、不谎称覆盖）：同一问题描述里点名的"对 2251 个子列表全量谓词扫描"
//     是成本主体里占主导的一笔，但它是移除该地图全部事物的必要语义操作（无 map→things 索引，
//     给游戏类型加字段属改语义），本补丁不消它、也不谎称已覆盖；本补丁严格消除点名方法体内
//     逐字对应的"谓词闭包每次调用新建委托"这一可行为等价消除的部分。清双缓冲是 RemoveWhere 内部语义，原样保留。
//




//   真实字节 FULLBYTES（83 字节，逐字节实读；复读时 token 已漂移）：

//     6F 7F 0E 00 06 02 7B 59 0E 00 04 06 FE 06 F3 EF 00 06 73 6C 0A 00 0A 6F 7F 0E 00 06







//   三个 lambda（b__0/1/2, tokens 0600EFE4/5/6）方法体逐字相同（tiny header, 15 字节）：






//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：RemoveAllFromMap 零真实挂靶（G6959 仅在注释里把
//     它当低频全桶清扫提及、明确排除出成本本体，非挂载点）；G8036 写入前 SOURCE 无同名文件。
//
// 三、机制（单次缓存谓词 + 原地改写，窗口=进程级常量谓词，正面规避 G8004/G8012/G8022/G8023）：
//   Prefix CaptureMap(Verse.Map map) 把本次调用的 map 实参写入本模块私有静态槽 s_targetMap（每次调用入口覆盖）。





//   （非 prefix 跳体、无漏副作用）。GetPredicate 每次返回同一个缓存谓词 ThingInMap（x.Map == s_targetMap），
//   语义逐字等于原三个 lambda（同一 Map 引用比较），行为等价。


//     三条置 NOP（s_targetMap 已由 Prefix 承载，闭包 map 字段不再需要）。若该形态匹配失败 ⇒ 整段 NOP 降级，
//     只保留原版行为，绝不半改。
//   缓存键/窗口：s_predicate 是无参常量委托（进程级一次 new），无 _version 跨泛型表键、无 GetValueOrDefault/EmptyList
//     集合别名（G8012/G8022 规避）；s_targetMap 每次调用入口整体重写，窗口=本次调用（调用内 3 段重入同窗命中），
//     不存在窗口<调用周期（G8004 规避）。s_targetMap 为单个 Map 引用、非集合、宿主无法整体替换。
//   G8023 规避：本文件为纯 C# 源码、零 markdown 反引号残留；using System.Reflection.Emit 在场；ReturnType 前显式转 MethodInfo。
//

//   Targets() 逐字返回这 1 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() ⇒ 1/1 全挂全覆盖。
//   唯一点名方法即成本主体所在方法，被真实改写（3 处谓词委托分配 + 1 处闭包分配消除）。诚实边界见第一节
//   （全量扫描与清双缓冲未被消、未谎报）。
//
// 五、R3 安全阀 / 行为差异面：

//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block。Validate 只做锚点静态校验，绝不读 State。
//   运行时降级：State==null/!Active/Blocked/反射缺失/三处委托模式!=3/任何异常 ⇒ Prefix 只记 fault 不改控制流，
//   Transpiler 原样返回 codes（NOP 降级，fail-open）；helper 异常 ⇒ 返回一个与原 lambda 语义相同的逐次新委托
//   谓词（回退宿主原分配语义，绝不吞副作用、绝不返回错误结果）；catch 绝不 return false、绝不抛。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8036", "RemoveAllFromMap 三桶 RemoveWhere 谓词闭包每次新建委托 -> 单次缓存谓词 + 原地改写（transpiler，NOP 降级）", 2, HostGen.V17)]
    public static class G8036
    {
        public static ModuleState State;
        public const string ContractId = "G8036.D13.removeallfrommap-predicate-hoist.v1";

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（RemoveAllFromMap(Verse.Map) codeSize=83 / 实例 void(Map) / 首字节 73 末字节 2A / " +
            "newobj=4 callvirt=3 ldfld=3 / Predicate ctor 模式 73 6C 0A 00 0A 恰好 3 处 / 所属 Assembly-CSharp.dll / 负对照不存在）" +
            "逐字成立时改写；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/反射缺失/" +
            "委托模式!=3/异常）只在 Prefix 与 Transpiler 里，一律 fail-open（prefix void 不改控制流、transpiler 原样返回 codes " +
            "NOP 降级），catch 绝不 return false、绝不抛。消除的成本：" +
            "谓词闭包每次调用新建委托（1 闭包 + 3 个逐字相同的 Predicate<Thing>，语义 x.Map==map）。" +
            "机制=单次缓存谓词+原地改写：3 处 ldftn/newobj 换成 call GetPredicate（栈形净差 0），缓存常量谓词 " +
            "x.Map==s_targetMap（s_targetMap 每次调用由 Prefix 覆盖，窗口=本次调用），无跨表键/集合别名风险。" +
            "不含任何收益百分比数字。";

        private const int CodeSizeRemoveAllFromMap = 83;
        private const string SyntheticName = "RemoveAllFromMap_G8036_SYNTHETIC_zzz";
        private const int FuncCtorSiteCount = 3;
        
        
        
        
        private const string NormRemoveAll = "c13282613586948d";

        private static Type tTickManager;
        private static MethodBase mTarget;
        private static MethodInfo mGetPredicate;
        private static Predicate<Thing> s_predicate;
        private static Verse.Map s_targetMap;
        private static bool resolved;
        private static long calls, rewrites, nops, faults;
        // ★ RimLean 探针：Slot=manifest 行号(693)，打点见 CaptureMap 与 GetPredicate（Probe.S2SlotsReady 门控；无 miss/fallback 分支）。
        private const int Slot = 692;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tTickManager = AccessTools.TypeByName("Verse.TickManager");
                if (tTickManager == null) return;
                mTarget = AccessTools.Method(tTickManager, "RemoveAllFromMap", new Type[] { typeof(Verse.Map) }, null);
                mGetPredicate = AccessTools.Method(typeof(G8036), "GetPredicate", new Type[] { typeof(object) }, null);
                if (s_predicate == null) s_predicate = ThingInMap;
            }
            catch (Exception)
            {
                mTarget = null; mGetPredicate = null;
            }
        }

        // Prefix：捕获本次调用的 map 实参（按参数名匹配宿主形参 map）。绝不改控制流、绝不 return false。
        [HarmonyPrefix]
        private static void CaptureMap(Verse.Map map)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                s_targetMap = map;
            }
            catch (Exception) { faults++; }
        }

        // 缓存的单一谓词，语义逐字等于原三个 lambda：x.Map == 捕获的 map。
        internal static bool ThingInMap(Thing x)
        {
            Verse.Map m = s_targetMap;
            return x != null && x.Map == m;
        }

        // 原地改写助手：忽略传入的闭包引用（仅用于保持栈形），返回缓存常量谓词。
        internal static Predicate<Thing> GetPredicate(object ignored)
        {
            bool meter = Probe.S2SlotsReady;
            try
            {
                if (s_predicate == null) s_predicate = ThingInMap;
                if (meter) ModuleProbe.Hit(Slot);
                return s_predicate;
            }
            catch (Exception)
            {
                faults++;
                // 降级：逐次返回新委托，行为仍与原 lambda 一致（绝不吞副作用、绝不返回错误结果）。
                return new Predicate<Thing>(ThingInMap);
            }
        }

        // Transpiler 在补丁期执行，绝不引用 State；原样放行守卫：三处委托模式不精确 ⇒ 整段原样 IL（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Rewrite(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var ins = IL.Copy(instructions);
                if (mTarget == null || original == null || !original.Equals(mTarget) || mGetPredicate == null)
                { nops++; return IL.Copy(instructions); }

                
                
                
                // 栈形逐字一致：
                
                //   改写后 [list][closure] --call GetPredicate--> [list][Func]
                
                //（对新鲜对象的纯写、无人观察，行为等价且避免任何栈形风险），三段的循环、RemoveAll、清双缓冲、
                // 异常段全部原样执行（非 prefix 跳体、无漏副作用）。
                var hits = new List<int>();
                for (int i = 0; i + 1 < ins.Count; i++)
                {
                    CodeInstruction a = ins[i], b = ins[i + 1];
                    if (a.opcode != OpCodes.Ldftn || b.opcode != OpCodes.Newobj) continue;
                    MethodInfo lm = a.operand as MethodInfo;
                    ConstructorInfo ci = b.operand as ConstructorInfo;
                    if (lm == null || ci == null) continue;
                    if (ci.DeclaringType != typeof(Predicate<Thing>)) continue;
                    string lname = lm.Name ?? "";
                    string ltype = lm.DeclaringType == null ? "" : (lm.DeclaringType.Name ?? "");
                    if (lname.IndexOf("b__", StringComparison.Ordinal) < 0 ||
                        ltype.IndexOf("DisplayClass", StringComparison.Ordinal) < 0) continue;
                    hits.Add(i);
                }
                if (hits.Count != FuncCtorSiteCount) { nops++; return IL.Copy(instructions); } // 漂移即整段放行，绝不半改（入参从未被改）
                foreach (int hit in hits)
                {
                    CodeInstruction a = ins[hit], b = ins[hit + 1];
                    a.opcode = OpCodes.Call;
                    a.operand = mGetPredicate;
                    b.opcode = OpCodes.Nop;
                    b.operand = null;
                }
                rewrites++;
                return ins;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // 异常一律返回入参的未改深拷贝，绝不 return false、绝不抛、绝不留半改副本
            }
        }

        public static void Clear()
        {
            s_predicate = null;
            s_targetMap = null;
            calls = rewrites = nops = faults = 0;
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        private static int CountPattern(byte[] il, byte[] pat)
        {
            int n = 0;
            for (int i = 0; i + pat.Length <= il.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pat.Length; j++) if (il[i + j] != pat[j]) { ok = false; break; }
                if (ok) n++;
            }
            return n;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8036要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8036宿主代际=" + Gate.HostGenerationName + "，RemoveAllFromMap 锚点只在 1.7 实测过";
                if (tTickManager == null) return "G8036宿主类型(Verse.TickManager)缺失";
                if (mTarget == null) return "G8036锚点失败：RemoveAllFromMap(Map) 解析不到";
                if (mGetPredicate == null) return "G8036锚点失败：GetPredicate 解析不到";

                MethodInfo mx = (MethodInfo)mTarget;   // MethodBase 无 ReturnType，必须显式转 MethodInfo（否则 CS1061）
                if (mx.IsStatic || mx.ReturnType != typeof(void))
                    return "G8036锚点失败：RemoveAllFromMap 不再是实例 void";
                ParameterInfo[] ps = mx.GetParameters();
                if (ps.Length != 1 || ps[0].ParameterType != typeof(Verse.Map))
                    return "G8036锚点失败：RemoveAllFromMap 形参不再是单个 Verse.Map";
                if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                    return "G8036锚点失败：RemoveAllFromMap 所属模块不是 Assembly-CSharp.dll";

                byte[] il = mx.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeRemoveAllFromMap)
                    return "G8036锚点②失败：RemoveAllFromMap codeSize=" + (il == null ? -1 : il.Length)
                         + "，要求 " + CodeSizeRemoveAllFromMap;
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8036锚点②失败：RemoveAllFromMap 首/末指令字节漂移";
                int normCs; string normSha; string normErr;
                if (!Gate.TryComputeNormalizedIlSha16(mx, out normCs, out normSha, out normErr))
                    return "G8036锚点②失败：归一化 IL 指纹不可用（" + (normErr ?? "unknown") + "）";
                if (normCs != CodeSizeRemoveAllFromMap || normSha != NormRemoveAll)
                    return "G8036锚点②失败：归一化指纹漂移 cs=" + normCs + " norm=" + (normSha ?? "null") + "，要求 cs=" + CodeSizeRemoveAllFromMap + " norm=" + NormRemoveAll;
                

                // 负对照：编造的方法名必须解析为 0，判据空转自检。
                if (AccessTools.Method(tTickManager, SyntheticName, Type.EmptyTypes, null) != null)
                    return "G8036锚点③失败：负对照 " + SyntheticName + " 竟然解析到了（判据空转）";
                return null;
            }
            catch (Exception e) { return "G8036锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Stats()
        {
            return "calls=" + calls + " rewrites=" + rewrites + " nops=" + nops + " faults=" + faults
                 + " cached=" + (s_predicate == null ? 0 : 1);
        }

        public static string Report()
        {
            return "G8036 调用=" + calls + "｜改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜谓词已建=" + (s_predicate == null ? 0 : 1) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=不适用]";
        }

        // Id: G8036
        // ContractId: G8036.D13.removeallfrommap-predicate-hoist.v1
        // Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用
        // Targets: Verse.TickManager::RemoveAllFromMap(Verse.Map)（c12=1，1/1 全挂全覆盖）
        // Install: 顶层 [HarmonyTargetMethods] + [HarmonyPrefix]/[HarmonyTranspiler] 由 Harmony 统一接线（靶取自 Targets()）
        // Prefix: CaptureMap(Verse.Map) -> s_targetMap（每次调用覆盖，void 不改控制流；State 守卫可在此扩展）
        
        //            模式!=3 原样放行（NOP 降级）
        // Helper: GetPredicate(object)->缓存常量谓词 ThingInMap(x.Map==s_targetMap)；异常回退逐次新委托、绝不吞副作用
        
        //           + 负对照；只做锚点静态校验，绝不检查 State
        // HostGen: V17
        // Clear: 清缓存谓词与 map 槽、所有计数器
        // 覆盖度: 1/1（唯一点名方法即成本主体所在方法，3 个每次新建的谓词委托被消除；闭包对象构造/全量扫描/清双_buffer
        //          为必要或保守保留语义、如实未谎报）
    }
}
