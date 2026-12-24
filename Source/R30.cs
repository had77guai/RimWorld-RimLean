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
    // R30 · 通用工作候选类型门（R22「种植原序候选类型索引」的推广 · 实验性新模块）
    // ─────────────────────────────────────────────────────────────────────────────
    // 背景：搬运/觅食/DoBill/存储搜索簇的同类优化。
    // 推广普查结论（对全部 55 个 PotentialWorkThingsGlobal/CellsGlobal 生产者逐一扫描）：
    
    // 可推广的公共形态在消费侧——扫描链把候选全集交给 GenClosest 后，逐候选先付距离/可达性/禁用检查，
    
    // 必败候选的逐候选消费（距离计算+CanReach+IsForbidden+HasJobOnThing 派发）整体消去，幸存者原序原样。
    //
    // 已证纯生产者（逐个类型证书，Validate 活体复核 + 宿主 SHA256 钉定）：
    //   WorkGiver_HaulCorpses.JobOnThing  首行 if (!(t is Corpse)) return null;  
    //   WorkGiver_HaulGeneral.JobOnThing  首行 if (t is Corpse) return null;    
    //   两者均不覆写 HasJobOnThing/PotentialWorkThingsGlobal（走基类默认链
    //   WorkGiver_Scanner.HasJobOnThing→JobOnThing/
    //   WorkGiver_Haul.PotentialWorkThingsGlobal→listerHaulables 全集）。
    //
    // 等价性（A0，0 工作选择差，与 R22 行为代价合同「合格目标为0工作选择差」一致）：
    //   被消去的每候选消费链 = 距离平方计算（纯读）+ CanReach（纯查询，仅内部 district 缓存回填）
    
    //   ——必败候选在原链中永不胜出，删除其消费不改变幸存者集合、枚举次序、tie-break、
    //   胜者的完整 JobOnThing 求值与 Rand 消费。源枚举按原样全量拉取（懒锁步），源异常原样传播。
    //   无任何持久状态：Clear() 无物可清（对照 R22 的位置索引表/R12 的 8192 对表）。
    //
    // 与既有模块的静态域划分（域不相交声明）：
    //   R22：转写 WorkGiver_Grower 迭代器 MoveNext（本模块不触及；种植两扫描器亦不进本模块门表）。
    //   R12：转写 ThingDef.HasAssignableCompFrom（本模块不触及、不调用）。
    //   R07/R27/N16：挂 JobGiver_Work.TryIssueJobPackage 的 prefix/postfix/finalizer 管失败重试时序
    //   （可数 tick 等待）——本模块挂在 WorkGiver_Haul.PotentialWorkThingsGlobal，与它们不再同方法，
    //   无需异主共存；语义仍独立：本模块管实际扫描内的候选过滤，它们管等待。
    //   N4：挂 GenClosest 三方法+Reachability.CanReach（全局回退窗口内可达性去重计量）——本模块在
    //   GenClosest 之前的候选交接处消去必败候选，减少进入 N4 计量窗的 CanReach 调用数，不改 N4 语义。
    //   R05：可达性缓存失效普查（Reachability 内部），与本模块无共享目标。
    //
    // 挂载形态：显式 Install(Harmony)（无注解混用）。
    // 回退登记：
    //   RimWorld.WorkGiver_Haul｜PotentialWorkThingsGlobal(Pawn)｜R30.FilterAfter｜
    //   5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //   （与 Core.cs 的宿主指纹常量一致；探针独立实测一致）
    //   回退：Gate.Release 对 Targets() 逐方法 Unpatch(All, owner)，候选出口恢复原全集，零残留。
    //
    
    // WorkGiver_Haul.PotentialWorkThingsGlobal 的出口 Postfix（无其它注册方、离线扫描 0 引用，
    // 无占用冲突；基类扫描器 WorkGiver_Scanner.PotentialWorkThingsGlobal 已被 MiliraExpandedXY 占，
    
    
    // 异常原样传播；在出口过滤与在消费侧入口过滤，删掉的是同一批必败候选。
    // 净简化：去掉「IL 形状匹配 + 计数守卫」这一失败模式，不再有形态失配导致的自停。
    [LeanModule("R30", "通用工作候选类型门", 2)]
    public static class R30
    {
        public static ModuleState State;
        public const string ContractId = "R30.A0.work-candidate-type-gate.v1";
        public const string ContractDescription = "注意：本模块是纯过滤优化，承诺结果与原版完全一致。\n改什么：殖民者找搬运活时，游戏把全部待搬运物交给距离/可达性逐个检查，而「搬尸体」「搬普通货」两个工作项的第一步都是尸体类型判断——给对方工作的物品必遭淘汰，却仍先付一遍检查。本模块在把候选清单交给检查之前，先按这两个工作项各自的类型要求预筛：搬尸体的只留尸体，搬普通货的只留非尸体，其余照旧。种植类工作的加速由既有 R22 负责，两模块作用面不重叠。\n好处：待搬运物多时（后期常见数百件），每轮找工作少做一批注定失败的逐件检查（含逐件「走得到吗」查询）。收益待实测，不做任何数字承诺。\n代价：默认关闭，开启属于实验。预筛本身每件多一次类型判断；无尸体或全是尸体的清单上没有收益。\n安全：只有这两个原版工作项且游戏文件与备案完全一致时才生效，其余工作项（含其他模组添加的搬运工作）一律原样放行；被筛掉的检查全部是纯查询，不改变选中结果、工作顺序与随机数；模块出错立即自动停用并弹信指名；关闭即恢复原版，无任何残留。";
        private static MethodBase target;

        // 计量列（全为累计值；由 Diagnostics 输出）
        private static long keeperCalls, dropperCalls, doomedSkipped, corpseSkipped, survivors, passthroughs, declines;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodInfo Declared(Type type, string name)
        {
            return type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                BindingFlags.DeclaredOnly).FirstOrDefault(m => m.Name == name);
        }

        public static MethodBase[] Targets()
        {
            if (target == null)
            {
                
                // 派生扫描器 WorkGiver_Haul.PotentialWorkThingsGlobal（后者无占用）。
                var overloads = typeof(WorkGiver_Haul).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(m => m.Name == "PotentialWorkThingsGlobal").ToArray();
                if (overloads.Length != 1) throw new MissingMethodException("R30原搬运候选来源重载数=" + overloads.Length);
                target = overloads[0];
            }
            return new MethodBase[] { target };
        }
        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(JobGiver_Work), typeof(WorkGiver), typeof(WorkGiver_Scanner),
                typeof(WorkGiver_Haul), typeof(WorkGiver_HaulGeneral), typeof(WorkGiver_HaulCorpses),
                typeof(ListerHaulables), typeof(GenClosest), typeof(Reachability), typeof(ForbidUtility),
                typeof(List<Thing>));
        }
        public static string Validate()
        {
            if (Targets()[0] == null) return "R30原扫描链签名缺失";
            if (Gate.ContractPolicyVersion < 2) return "R30要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "R30宿主二进制未认证";
            // 生产者证书①：两搬运扫描器的 JobOnThing 均为本类型声明（首行类型门存在性由宿主哈希钉定背书，
            
            if (Declared(typeof(WorkGiver_HaulCorpses), "JobOnThing") == null) return "R30尸体搬运JobOnThing缺失";
            if (Declared(typeof(WorkGiver_HaulGeneral), "JobOnThing") == null) return "R30普通搬运JobOnThing缺失";
            // 生产者证书②：两者未覆写 HasJobOnThing / PotentialWorkThingsGlobal（走基类默认链，
            
            // 本条由「等价性说明」升为承重证书：一旦两者覆写该方法，基类补丁不再被调到，模块静默放行。
            foreach (Type producer in new[] { typeof(WorkGiver_HaulCorpses), typeof(WorkGiver_HaulGeneral) })
            {
                if (Declared(producer, "HasJobOnThing") != null) return "R30生产者覆写HasJobOnThing";
                if (Declared(producer, "PotentialWorkThingsGlobal") != null) return "R30生产者覆写候选来源";
            }
            // 生产者证书③：候选全集来自 WorkGiver_Haul 基类原产（listerHaulables 全集）——本挂载点本体。
            if (Declared(typeof(WorkGiver_Haul), "PotentialWorkThingsGlobal") == null) return "R30搬运候选来源非基类原产";
            // 生产者证书④：宿主程序集内 WorkGiver_Haul 子类恰两个（防止 DLC/本体演化悄悄加入第三搬运
            // 扫描器而其首测未经证书）。普查用 ReflectionTypeLoadException 容错集（部分类型装载失败的
            // 宿主按可装载类型集计；游戏内全装载）。
            Type[] allTypes;
            try { allTypes = typeof(WorkGiver_Haul).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException loadFailure) { allTypes = loadFailure.Types; }
            Type[] children = allTypes
                .Where(t => t != null && t != typeof(WorkGiver_Haul) && typeof(WorkGiver_Haul).IsAssignableFrom(t)).ToArray();
            if (children.Length != 2 || children.Any(t => t != typeof(WorkGiver_HaulGeneral) && t != typeof(WorkGiver_HaulCorpses)))
                return "R30搬运生产者族变化（子类=" + children.Length + "）";
            return null;
        }

        // ── 拦截点：搬运扫描器的候选来源出口 WorkGiver_Haul.PotentialWorkThingsGlobal(Pawn) ──
        
        // 纯读三指令，无副作用；本 Postfix 只在出口把 __result 换成同源的懒过滤包装。
        // ★ 计量。Slot = manifest 行号 51（编译期常量，不触达 ModuleProbe 静态构造）；
        //   行号漂移由 ModuleProbe.SelfCheck 在加载期指名报错。S2SlotsReady 门：自检未过 ⇒
        
        private const int Slot = 50;
        public static void Install(Harmony harmony)
        {
            harmony.Patch(Targets()[0],
                postfix: new HarmonyMethod(AccessTools.Method(typeof(R30), nameof(FilterAfter))));
        }

        // 出口过滤：先原样取得原版返回（null 原样保留），再按扫描器精确类型决定门。
        // 非认证扫描器（含一切 mod 子类）与未启用态：原引用原样返回。
        public static void FilterAfter(WorkGiver_Haul __instance, ref IEnumerable<Thing> __result)
        {
            // ★ 计量。**本模块的「每调用点」是 FilterAfter 一个方法**：Install 里
            //   `harmony.Patch(Targets()[0], postfix: new HarmonyMethod(..., nameof(FilterAfter)))`，
            //   单目标单挂载点，无注解发现、无多补丁体。
            //   四槽：对象缺失 ⇒ Fallback（模块整体让路，原引用原样返回）；
            //     !Gate.CanUse ⇒ Fallback；门执行完 ⇒ Hit；门抛错 ⇒ Miss（并由咽喉记 block）。
            //   ⚠ 说明：GateSource 的三种出口（保序过滤 / 丢弃过滤 / 原样透传）都记 Hit ——
            //     本槽的语义是「门接管了本次 __result 的决定权」，**不区分过滤掉多少**；
            //     「过滤掉多少」由 keeperCalls / dropperCalls / passthroughs / survivors 分别计量。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (__instance == null || __result == null) { if (meter) ModuleProbe.Fallback(Slot); declines++; return; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); declines++; return; }
            try { __result = GateSource(__instance, __result); if (meter) ModuleProbe.Hit(Slot); }
            catch (Exception e) { if (meter) ModuleProbe.Miss(Slot); Gate.Block(State, "R30候选门退出/" + Gate.Desc(e)); }
        }
        internal static IEnumerable<Thing> GateSource(WorkGiver_Scanner scanner, IEnumerable<Thing> source)
        {
            if (source == null || !Gate.CanUse(State)) { declines++; return source; }
            Type type = scanner.GetType();
            if (type == typeof(WorkGiver_HaulCorpses)) { keeperCalls++; return KeepCorpses(source); }
            if (type == typeof(WorkGiver_HaulGeneral)) { dropperCalls++; return DropCorpses(source); }
            passthroughs++;
            return source;
        }
        // 幸存者保序懒过滤：源枚举全量锁步拉取（源的枚举副作用与异常传播点不变）；必败项仅做
        
        // t!=null 检查前即不触及（域假设），DropCorpses 原样放行（与原链一致）。
        private static IEnumerable<Thing> KeepCorpses(IEnumerable<Thing> source)
        {
            foreach (Thing t in source)
                if (t is Corpse) { survivors++; State.Hits++; yield return t; }
                else doomedSkipped++;
        }
        private static IEnumerable<Thing> DropCorpses(IEnumerable<Thing> source)
        {
            foreach (Thing t in source)
                if (t is Corpse) corpseSkipped++;
                else { survivors++; State.Hits++; yield return t; }
        }

        public static void Clear()
        {
            // 无持久状态：门为纯函数式懒过滤，关闭/换图/回退后无任何残留需要清理。
        }
        public static string Report()
        {
            return "R30 keeper-call=" + keeperCalls + " dropper-call=" + dropperCalls + " survivor=" + survivors + " doomed-skip=" + doomedSkipped + " corpse-skip=" + corpseSkipped + " passthrough=" + passthroughs + " decline=" + declines + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
        public static string Diagnostics()
        {
            return "R30 keeper-call=" + keeperCalls + " dropper-call=" + dropperCalls +
                " survivor=" + survivors + " doomed-skip=" + doomedSkipped + " corpse-skip=" + corpseSkipped +
                " passthrough=" + passthroughs + " decline=" + declines;
        }
    }
}
