using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G6901 · Verse.Projectile::get_ExtraDamages() —— 惰性 LINQ 迭代器消除
    
    //
    // ── 宿主方法体结构 ──
    
    //   ⇒ 语义 = Concat( instance.extraDamages , def.projectile.extraDamages ?? Empty<ExtraDamage> )
    //     ⇒ 返回【惰性 Concat 迭代器】，每次 get 都新建状态机对象 + Empty 兜底枚举器；
    //       返回值恒非 null（对象），故消费方的 if (x != null) 恒真。
    //
    //   元数据签名实读（签名探针，ECMA-335 元数据直读）：
    //     Verse.Projectile::extraDamages              = List<ExtraDamage>
    //     Verse.ProjectileProperties::extraDamages    = List<ExtraDamage>
    //     Verse.Projectile::get_ExtraDamages()  RET    = IEnumerable<ExtraDamage>
    //
    
    //     get_ExtraDamages 的消费点包括 Bullet::Impact 与 CompProjectileInterceptor::CheckIntercept，
    //     两处都经由同一个 getter ⇒ 在 getter 本体做物化缓存，两处一并生效，
    //       不在 Bullet::Impact 单点固化（只在单点固化会漏掉 CheckIntercept）。
    //
    //   字段写入点全量扫描（方法体 90642 个、写入 7 处）：
    //     Verse.Projectile::extraDamages 写入点恰 2 个：
    //       Verse.Projectile::.ctor、Verse.Verb_LaunchProjectile::TryCastShot
    //       两处均在 Bullet::Impact / CheckIntercept 命中读【之前】完成；Launch→Impact 零写。
    //     ⇒ 首次 get（命中时）物化读到的就是该发子弹的最终值。
    //
    // ── 做法（prefix 改 getter 本体）──
    //   [HarmonyPrefix] 挂 Verse.Projectile::get_ExtraDamages，写 __result：
    //     ① 以 Projectile 实例为键，在 ConditionalWeakTable 里保存「物化后的 List<ExtraDamage>」
    //        + 两个源 List 的引用快照 + 各自 Count；
    //     ② 每次 get 先做廉价校验（源引用相等 ∧ Count 相等）：
    //          命中 ⇒ 直接返回同一份缓存（不再新建 Concat 迭代器 / Empty 枚举器）；
    //          未命中（源 List 被换 / 增删）⇒ 按 Concat 的相同顺序重建快照再返回；
    //     ③ return false 跳原 getter（原体的惰性迭代器不再产生）；
    //     ④ 安全阀：Gate 未开 / __instance 为空 / 任一异常 ⇒ return true 放行原体，
    //        且不写 __result（NOP 放行，绝不产出坏返回值）。
    //   ⇒ Bullet::Impact 的两次 get 与 CheckIntercept 的一次 get 全部读同一份按实例缓存，
    //     两处消费点一并消除「每次 get 新建 Concat 迭代器」的分配。
    //
    // ── 行为等价（逐条，不掩饰）──
    //   · 枚举顺序：缓存按 instance.extraDamages 先、def.projectile.extraDamages 后物化，
    //     与 Enumerable.Concat(first, second) 的枚举顺序逐字一致；
    //   · 元素内容：快照只复制【元素对象引用】，不复制/改写 ExtraDamage 对象的字段；
    //     消费方 foreach 读 chance/def/amount 及 AdjustedArmorPenetration 全部得到同一对象；
    
    //   · RNG 纯度：foreach 内 Rand::Chance 按条目逐个掷点，缓存不改条目数量/顺序/内容
    //     ⇒ Rand 调用次数与次序逐字不变（已逐条核对）；
    //   · 生命周期：缓存以每发子弹实例为键（弱键表，子弹被 GC 后缓存自动回收），
    //     ⛔ 不跨实例共享；命中前两个字段写入已完成，Launch→Impact 零写；
    //   · 失效：源 List 换引用 / Count 变化即重建，覆盖「增删元素 / 换字段」两类写入；
    //     源对象内部元素字段被改写时，因快照持有同一对象引用，读到的也是新值（与原版同）。
    //   · 差异面（均只在非正常输入下出现，正常游戏路径逐字等价）：
    //       (a) 原 getter 对 instance.extraDamages == null 会在【枚举时】抛 NRE
    //           （Concat 的 first 为 null）；本模块把 null 视为空串、不抛 —— 更宽容；
    //       (c) 若运行期有 mod 热改 def.projectile.extraDamages 的 List 内容而不换引用、
    //           不改 Count（原地替换元素对象字段），原版每次 get 重新枚举会读到新内容，
    //           本模块的引用+Count 校验不触发重建 —— 但该字段是 ThingDef 静态定义数据，
    //           正常路径不变；且要触发须「原地逐字段改写元素」这一非常规操作。
    //     ⇒ 行为风险等级为 LOW（见 BehaviorRisk 声明）。
    //
    // ── 安全阀 ──
    //   · Validate() 任一锚点 ≠1 / 异常 / 签名不符 ⇒ 返回非 null ⇒ Gate Block，模块永不安装；
    //   · Prefix 运行时任何异常 ⇒ Gate.Block + return true 放行原体（不写 __result）；
    //   · 宿主字段/方法取不到 ⇒ Targets() 返回空数组 ⇒ 不安装任何补丁；
    //   · 缓存表按键弱引用，无强引用泄漏；锁内只做引用/Count 比较，不在锁内枚举宿主集合。
    //
    // ── 补丁形态 ──
    //   本模块只有 [HarmonyPrefix]，无 postfix / 无 transpiler。
    //   Prefix 写 __result 且有 try/catch；安装由 Validate() 的锚点断言决定，
    //   运行期由 Gate.CanUse(State) 控制是否生效。
    //
    // ── manifest 登记 ──
    //   本模块登记在 ModuleProbe 的 Manifest 与 Slot 表中（Slot=374）；
    //   Prefix 内以 Probe.S2SlotsReady 门控打点，置于 guard 判断之前。
    // =====================================================================
    [LeanModule("G6901", "Projectile.ExtraDamages 惰性 LINQ 迭代器物化缓存", 2, HostGen.V17), HarmonyPatch]
    public static class G6901
    {
        public static ModuleState State;

        
        // 合同标识
        public const string ContractId = "G6901.D6.2.projectile-extradamages-materialize.v1";

        public const string ContractDescription =
            "改什么：每发子弹命中时，游戏用 Verse.Projectile::get_ExtraDamages 取「附加伤害」清单。\n" +
            "  getter 把实例字段 extraDamages 与 def.projectile.extraDamages 用\n" +
            "  System.Linq.Enumerable::Concat 串成一个【惰性迭代器】，第二串为空时再补一个\n" +
            "  Enumerable::Empty 兜底；每次取用都新建一个 Concat 状态机对象（并可能新建 Empty 枚举器）。\n" +
            "  命中一次，Bullet::Impact 会把这个 getter 调两次（一次恒真判空、一次 foreach 枚举），\n" +
            "  CompProjectileInterceptor::CheckIntercept 再调一次，于是每发子弹固定产生多个短命迭代器分配。\n" +
            "怎么：给这个 getter 装一个前缀，把两串按原顺序一次性物化成\n" +
            "  List<ExtraDamage> 并按【子弹实例】缓存（弱键表，一发一份、不跨实例共享）；\n" +
            "  后续每次取用复用同一份物化结果，不再新建 Concat 迭代器。两个消费点都经由这个\n" +
            "  getter，因此一处改动即可让两处同时取到缓存结果（不在 Bullet::Impact 单点固化）。\n" +
            "  缓存带失效校验：源 List 换引用或元素数变化即重建；子弹被回收后弱键自动释放。\n" +
            "等价性：枚举顺序（实例串先、def 串后）、元素对象引用、返回值恒非 null 均与原版逐字一致；\n" +
            "  foreach 内逐条目的 Rand::Chance 次数与次序不变 ⇒ 全局随机流不动。\n" +
            "  首次取用发生在命中时，而 extraDamages 字段的两处写入（.ctor / TryCastShot）均已在命中前完成、\n" +
            "  Launch→Impact 之间零写 ⇒ 物化读到的是该发子弹的最终值。\n" +
            "安全阀：Validate 锚点（Concat=1 / Empty=1 / 两个源字段各 1 次 ldfld / 前缀签名 /\n" +
            "  返回类型 IEnumerable<ExtraDamage>）任一不符或异常即返回非 null，模块不安装；\n" +
            "  前缀运行时任何异常即放行原 getter 且不写 __result（NOP 放行）。\n" +
            "生效边界：本模块只改 get_ExtraDamages 的取用路径，不改变其他游戏状态。\n";

        public const string CoveredEntries =
            "本模块处理 Projectile.ExtraDamages 的重复分配成本：getter 返回的 Concat 惰性迭代器\n" +
            "使 Bullet::Impact 与 CompProjectileInterceptor::CheckIntercept 每次取用都新建迭代器；\n" +
            "本模块在 getter 本体做物化缓存，两处消费点一并取到同一份缓存结果，\n" +
            "不再逐次新建 Concat 迭代器。\n";

        
        // 行为风险等级 LOW：靠宿主字段零写入、按实例隔离、引用/Count 失效校验，
        //   且 Rand 调用次数与次序不变；唯一差异面在非正常输入下出现，见文件头差异面说明。
        public const string BehaviorRisk = "LOW";

        // getter 形状指纹（Validate 用 S062IlScan 在宿主程序集上复算）
        private const int TargetCodeSize = 39;
        private const int TargetInsns = 14;
        private const string SyntheticMember = "get_ExtraDamages_G6901_SYNTHETIC_zzz";

        // 按 Projectile 实例的物化缓存（弱键：子弹被 GC 后缓存自动回收，无强引用泄漏）
        private sealed class Cache
        {
            public List<ExtraDamage> Snapshot;
            public List<ExtraDamage> SrcInstance;   // 引用快照
            public List<ExtraDamage> SrcDef;        // 引用快照（可为 null）
            public int CntInstance;
            public int CntDef;
        }
        private static readonly ConditionalWeakTable<Projectile, Cache> Table =
            new ConditionalWeakTable<Projectile, Cache>();
        private static readonly object CacheLock = new object();

        private static long builds, hits, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(374)，打点见 Prefix + GetOrBuild（物化缓存命中/构建）（Probe.S2SlotsReady 门控）。
        private const int Slot = 374;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(Projectile), "get_ExtraDamages", new Type[0]);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(Projectile)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(IEnumerable<ExtraDamage>)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：安装前锚点断言（返回 null = 通过，非 null = Gate Block）──
        //   「锚点≠1 或异常 ⇒ 返回非 null ⇒ 永不安装」，并能被下列负对照证伪。
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6901要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6901仅在宿主代际 1.7 上验证过";

            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G6901锚点失败：自身 Targets() 返回 " + tg.Length + " 个，要求恰好 1。";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6901锚点失败：目标不是 MethodInfo。";

            // ① 方法体形状指纹（宿主若漂移 ⇒ 数字变 ⇒ Block）
            int cs = S062IlScan.CodeSize(t);
            int ni = S062IlScan.CountInstructions(t);
            if (cs != TargetCodeSize || ni != TargetInsns)
                return "G6901锚点失败：getter 形状已变（codeSize=" + cs + " insns=" + ni +
                       "），要求 " + TargetCodeSize + "/" + TargetInsns + "，必须 Block。";

            // ② 惰性 Concat 迭代器锚点：Concat / Empty 各恰 1 处（≠1 ⇒ 宿主已不是该形态）
            int nConcat = S062IlScan.CountCall(t, "Concat", "Enumerable");
            if (nConcat != 1)
                return "G6901锚点失败：getter 内 Enumerable::Concat 命中=" + nConcat + "，要求 1，必须 Block。";
            int nEmpty = S062IlScan.CountCall(t, "Empty", "Enumerable");
            if (nEmpty != 1)
                return "G6901锚点失败：getter 内 Enumerable::Empty 命中=" + nEmpty + "，要求 1，必须 Block。";

            
            int nFI = S062IlScan.CountField(t, "extraDamages", "Projectile");
            if (nFI != 1)
                return "G6901锚点失败：getter 内 Projectile::extraDamages 命中=" + nFI + "，要求 1，必须 Block。";
            int nFD = S062IlScan.CountField(t, "extraDamages", "ProjectileProperties");
            if (nFD != 1)
                return "G6901锚点失败：getter 内 ProjectileProperties::extraDamages 命中=" + nFD + "，要求 1，必须 Block。";

            // ④ 两个源字段类型须为 List<ExtraDamage>（物化缓存的类型前提）
            FieldInfo fI = typeof(Projectile).GetField("extraDamages",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo fD = typeof(ProjectileProperties).GetField("extraDamages",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (fI == null || fI.FieldType != typeof(List<ExtraDamage>))
                return "G6901锚点失败：Projectile.extraDamages 不是 List<ExtraDamage>。";
            if (fD == null || fD.FieldType != typeof(List<ExtraDamage>))
                return "G6901锚点失败：ProjectileProperties.extraDamages 不是 List<ExtraDamage>。";

            // ⑤ Prefix 签名自证（写 __result 的 prefix，形状须精确）
            MethodInfo pre = typeof(G6901).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G6901锚点失败：Prefix 缺失或返回类型不是 bool。";
            ParameterInfo[] ps = pre.GetParameters();
            if (ps.Length != 2 ||
                ps[0].ParameterType != typeof(Projectile) ||
                ps[1].ParameterType != typeof(IEnumerable<ExtraDamage>).MakeByRefType())
                return "G6901锚点失败：Prefix 签名不是 (Projectile, ref IEnumerable<ExtraDamage>)。";

            // ⑥ 负对照：合成成员名必须查不到（能失败的检验）
            if (AccessTools.Method(typeof(Projectile), SyntheticMember, new Type[0]) != null)
                return "G6901锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        // ── 物化缓存：按实例，带引用/Count 失效校验 ──────────────────────────
        private static List<ExtraDamage> GetOrBuild(Projectile p)
        {
            bool meter = Probe.S2SlotsReady;
            List<ExtraDamage> inst = p.extraDamages;             // 第一串
            ThingDef def = p.def;
            List<ExtraDamage> defList =
                (def != null && def.projectile != null) ? def.projectile.extraDamages : null;  // 第二串
            int ci = inst == null ? 0 : inst.Count;
            int cd = defList == null ? 0 : defList.Count;

            Cache c;
            lock (CacheLock)
            {
                if (Table.TryGetValue(p, out c) &&
                    c.Snapshot != null &&
                    c.SrcInstance == inst && c.SrcDef == defList &&
                    c.CntInstance == ci && c.CntDef == cd)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return c.Snapshot;
                }
            }

            // 物化顺序 = Concat(first=instance, second=def??Empty)：实例串先、def 串后；
            // 只复制元素对象引用，不复制/改写 ExtraDamage 对象本身。
            List<ExtraDamage> snap = new List<ExtraDamage>(ci + cd);
            if (inst != null) snap.AddRange(inst);
            if (defList != null) snap.AddRange(defList);

            lock (CacheLock)
            {
                if (!Table.TryGetValue(p, out c))
                {
                    c = new Cache();
                    Table.Add(p, c);
                }
                c.SrcInstance = inst;
                c.SrcDef = defList;
                c.CntInstance = ci;
                c.CntDef = cd;
                c.Snapshot = snap;
                if (meter) ModuleProbe.Miss(Slot);
                builds++;
            }
            return snap;
        }

        // ── Prefix：写 __result 并跳原 getter（返回 false）──
        //   ⛔ 安全阀：Gate 未开 / 实例为空 / 任一异常 ⇒ return true 放行，且不写 __result。
        [HarmonyPrefix]
        private static bool Prefix(Projectile __instance, ref IEnumerable<ExtraDamage> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Projectile p = __instance;
                if (p == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }          // 拿不到 this ⇒ fail-open
                __result = GetOrBuild(p);
                return false;                        // 跳原 getter（惰性 Concat 不再产生）
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6901.ExtraDamages缓存/" + Gate.Desc(e));
                return true;                          // 异常 ⇒ NOP 放行原版（不写 __result）
            }
        }

        public static void Clear()
        {
            lock (CacheLock)
            {
                // ConditionalWeakTable 无 Clear()；逐个移除已知键不可枚举，
                // 故此处只复位计数器，弱键会在子弹被 GC 时自动回收。
                builds = hits = faults = 0;
            }
        }

        public static string Report()
        {
            return "G6901 ExtraDamages 物化缓存：构建=" + builds + "，命中复用=" + hits + "，异常=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G6901 ExtraDamages 物化缓存：构建=" + builds + "，命中复用=" + hits +
                   "，异常=" + faults;
        }
    }
}
