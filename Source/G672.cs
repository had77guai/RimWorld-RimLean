using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.AI;
using RimWorld;

namespace RimLean
{
    // =====================================================================
    // G672 · VerbProperties 反射型类型测试结果缓存（R1 批 B15 · 子维度 D13.6 · 切片 S081）
    //
    
    
    //
    // ── 1.7 IL 实读（现读现证，IL 解码器已过三门）──────────
    // 成本本体**全部集中在 Verse.VerbProperties 的三个 getter**，逐字如下：
    
    
    
    
    
    
    
    
    
    //                          ← 再串 3 次，测 Verb_ShootBeam / Verb_SpewFire / Verb_Spray
    //     ⇒ 单次 Ranged 访问最坏 4 次层级走查（与「最多串 4 次」逐字相符）
    // ⇒ 三个 getter 的入参**都只有 verbClass 一个 Type**，返回值是
    //   Type.IsAssignableFrom 的纯函数。判定结果**只由 verbClass 决定，永不随时间变化**。
    //
    // ── R1 路径判定（看路径不看方法名）：点名四条路径全部落在同一成本点上 ────
    // ① Verse.VerbProperties::AdjustedMeleeSelectionWeight（64/65 条指令）
    
    // ② RimWorld.Pawn_MeleeVerbs::TryGetMeleeVerb（31 条）→ 快路径直接返回缓存的
    //    curMeleeVerb；慢路径 → ChooseMeleeVerb(137 条) → GetUpdatedAvailableVerbsList
    //    （306 条）→ 其本地函数 <GetUpdatedAvailableVerbsList>g__IsUsableMeleeVerb|18_0
    
    
    // ③ Verse.GenCollection::TryRandomElementByWeight(209 条)——通用取权随机选择器，
    //    实读 IsAssignableFrom=0、VerbProperties=0，**结构上不可能**含本条成本；
    //    它自身被点名的成本是 Func 闭包分配，与本模块目标不是同一笔。
    // ④ Verse.AI.AttackTargetFinder::HasRangedAttack（13 条）
    
    // ⇒ 四条点名路径中**凡携带本条反射成本的都汇聚到上面三个 getter**，故缓存该三点即全覆盖。
    // ⚠ get_CausesExplosion（27 条，2 次 IsAssignableFrom + GetCompProperties）**刻意不纳入**：
    //   它的入参是 defaultProjectile(ThingDef) 而非 verbClass，键不同、且额外含 GetCompProperties；
    //   且**四条点名路径没有任何一条调用它**（已转储整个 Verse.AI.AttackTargetFinder
    //   共 22 个成员，get_CausesExplosion 的调用点数=0）⇒ 不构成 R2 缺口，仅作范围边界记录。
    //
    // ── 机制与等价性论证（可被上面任一前提推翻）──────────────────────────
    // 缓存键 = verbClass 这个 **Type 引用本身**，值 = 原版当时的返回值。
    //   ① Type.IsAssignableFrom 是 (被测类型, verbClass) 的**纯函数**，不读全局时间、
    //     不读随机数、不触发通知、不访问 def 数据 ⇒ 同键必同值。
    //   ② 缓存以 **引用相等** 作键，verbClass 一旦被换掉（换 def / mod 改写），
    //      新引用必然 miss 并重算 ⇒ 不存在「拿旧答案糊弄新类型」的可能。
    //   ③ 命中时本模块**完整复刻原版表达式**并跳过原体（见各处 Prefix），
    //      返回值与原版逐位相同；原体在这三个 getter 里**不写任何字段**
    
    //   ④ 任一环节异常 ⇒ 立即 return true 放行原版，不做半截替换（fail-open）。
    //
    // ── R4 生效性闸：本模块不含任何时间窗口 / 节奏门 / 计数门 ─────────────
    // 生效判据是「verbClass 是否已在缓存中」，与游戏 tick、帧、节奏常量**完全无关**。
    // ⇒ 不存在「窗口 ≤ 节奏 ⇒ 一次都不触发」的静默空转可能。
    //
    // ── 锚点判据：不靠猜 IL，靠**差分实测** ─────────────────────────────
    // Validate() 枚举 RimWorld 中**全部** Verse.Verb 的子类，对每一个逐个调用
    // **未打补丁的原版 getter**，与本模块复刻的计算结果比对；任一不等即整体 Block。
    // 这比「数 token」更强：它直接证明「我算的 == 原版算的」，且天然覆盖
    // 类型层级变动的全部情形，不必把层级表写死在代码里。
    // 不做的事：不改 verbClass、不加字段到宿主类型、不用转译器、不加锁、
    //   不碰 get_CausesExplosion、不改任何 Verb/Pawn 行为。
    // =====================================================================
    [LeanModule("G672", "VerbProperties 反射型类型测试结果缓存", 2, HostGen.V17), HarmonyPatch]
    public static class G672
    {
        public static ModuleState State;
        public const string ContractId = "G672.B15.verbprops-assignablefrom-cache.v1";
        public const string ContractDescription =
            "本模块消除点名的成本：战斗热路径每次问「这个动词是不是远程的 /\n"
            + "是不是近战攻击 / 会不会发射投射物」时，Verse.VerbProperties 的这三个 getter 都会\n"
            + "现做一次运行时类型层级判定（Type.IsAssignableFrom），而且**一次也不缓存**。\n"
            + "1.7 实读：get_IsMeleeAttack 与 get_LaunchesProjectile 各 6 条指令、各 1 次层级判定；\n"
            + "get_Ranged 23 条指令，先调 get_LaunchesProjectile 再串 3 次层级判定，单次访问最坏 4 次。\n"
            + "而这个答案只由 def 里的 verbClass（动词类）一个字段决定，是永远不会变的常量判定。\n\n"
            + "改什么：以 verbClass 这个类型引用为键，把判过一次的答案记下来；下次问到同一个\n"
            + "verbClass 直接取已记住的答案，不重走层级。命中与否与游戏帧/tick 无关。\n\n"
            + "为什么等价：这三次层级判定都是 Type.IsAssignableFrom 这个纯函数，\n"
            + "不读时间、不读随机数、不发通知、不查 def 数据 ⇒ 同一个 verbClass 必得同一个答案。\n"
            + "键用**引用相等**判定，verbClass 一旦被换掉（换装、mod 改写 def）就必然重新算，\n"
            + "不存在用旧答案糊弄新类型的可能。且这三个 getter 在 1.7 里**不写任何字段**，\n"
            + "跳过原体不丢任何副作用。任一环节出错立即放行原版。\n\n"
            + "覆盖范围：点名的四条路径里，凡带这笔反射成本的都汇聚到这三个 getter——\n"
            + "AdjustedMeleeSelectionWeight 与 AttackTargetFinder.HasRangedAttack 直接调用；\n"
            + "Pawn_MeleeVerbs.TryGetMeleeVerb 经 ChooseMeleeVerb→GetUpdatedAvailableVerbsList→\n"
            + "本地函数 g__IsUsableMeleeVerb→Verb.get_IsMeleeAttack 逐跳抵达（逐跳实读打通）。\n"
            + "第四条 GenCollection.TryRandomElementByWeight 是通用取权随机选择器，\n"
            + "实读层级判定数=0、结构上不含本条成本。\n\n"
            + "刻意不做：get_CausesExplosion（入参是 defaultProjectile 而非 verbClass，键不同）不纳入；\n"
            + "点名的四条路径没有任何一条调用它，故不构成覆盖缺口。\n\n"
            + "安全阀：锚点为**差分实测**——Validate 枚举全部 Verb 子类，逐一比对\n"
            + "本模块复刻的计算与未打补丁的原版 getter 的返回值，任一不等即本模块整体停用。\n"
            + "生效判据是缓存命中与否，与帧率、tick 数、任何节奏常量都无关。";

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ 不污染 Core.Passive() 的 TypeInitializer 判据。
        private static long entries, hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(133)，打点见 三 Prefix（VerbProperties getter 缓存）（Probe.S2SlotsReady 门控）。
        private const int Slot = 132;

        private const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static AccessTools.FieldRef<VerbProperties, Type> verbClassRef;

        // ── 缓存：三张 **Type→bool 快照表**，写时复制、读时无锁 ──────────────
        // 为什么不用 ConcurrentDictionary：本工程的 build-17.rsp 引用集里**没有**
        // System.Collections.Concurrent.dll（实测只有 System.Collections / CoreLib / …），
        //   用了直接 CS0246 编不过。
        // 为什么不用 Dictionary+lock：热路径上每问一次就抢一次锁，锁本身的开销
        //   与一次 Type.IsAssignableFrom 同量级 ⇒ 收益被抵消。
        // 选型理由：键是**引用相等**的 Type，且不同 verbClass 的个数 = def 数（加载后就不再变），
        //   快照通常只有个位数到几十项 ⇒ 线性扫 + 引用比较只要几纳秒且**零分配**；
        //   写入（补一个新 verbClass）才加锁并整表复制，全程用 volatile 发布，读侧永不加锁。
        // ⚠ 三张表各存各的值，**不用位标志打包**：位标志表达不了「判过且结果是 false」，
        //   那正是本模块最容易写错的一处。key 存在 = 已判过，值即原版当时的返回值。
        private static volatile KeyValuePair<Type, bool>[] snapMelee;
        private static volatile KeyValuePair<Type, bool>[] snapLaunch;
        private static volatile KeyValuePair<Type, bool>[] snapRanged;

        private static bool TryGet(KeyValuePair<Type, bool>[] s, Type k, out bool v)
        {
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++)
                    if (ReferenceEquals(s[i].Key, k)) { v = s[i].Value; return true; }
            }
            v = false;
            return false;
        }

        // lock(typeof(G672)) 而不是 lock(某个字段)：前者不需要任何字段 ⇒ 不生成 .cctor。
        private static KeyValuePair<Type, bool>[] Put(KeyValuePair<Type, bool>[] cur, Type k, bool v)
        {
            lock (typeof(G672))
            {
                int n = (cur == null) ? 0 : cur.Length;
                KeyValuePair<Type, bool>[] next = new KeyValuePair<Type, bool>[n + 1];
                if (n > 0) Array.Copy(cur, next, n);
                next[n] = new KeyValuePair<Type, bool>(k, v);
                return next;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── 补丁目标：成本实际发生处 ────────────────────────────────────────────
        private static MethodInfo Getter(string name)
        {
            return AccessTools.PropertyGetter(typeof(VerbProperties), name);
        }

        public static MethodBase[] Targets()
        {
            MethodInfo a = Getter("IsMeleeAttack");
            MethodInfo b = Getter("LaunchesProjectile");
            MethodInfo c = Getter("Ranged");
            if (a == null || b == null || c == null) return new MethodBase[0];   // 任一缺失即整体不装
            return new MethodBase[] { a, b, c };
        }
        // ⚠ 2026-10-20：类级 [HarmonyTargetMethods] 已移除（改由各补丁方法用方法级
        //   [HarmonyPatch] 声明自己的目标）—— 实测二者不能并存。
        // ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。

        // ── 被观测依赖（⛔ 不是补丁目标）───────────────────────────────────────
        public static MethodBase[] Watches()
        {
            List<MethodBase> w = new List<MethodBase>();
            MethodInfo m1 = AccessTools.Method(typeof(VerbProperties), "AdjustedMeleeSelectionWeight",
                new[] { typeof(Verb), typeof(Pawn) });
            MethodInfo m2 = AccessTools.Method(typeof(AttackTargetFinder), "HasRangedAttack",
                new[] { typeof(IAttackTargetSearcher) });
            MethodInfo m3 = AccessTools.Method(typeof(Pawn_MeleeVerbs), "TryGetMeleeVerb",
                new[] { typeof(Thing) });
            if (m1 != null) w.Add(m1);
            if (m2 != null) w.Add(m2);
            if (m3 != null) w.Add(m3);
            return w.ToArray();
        }

        // ── 锚点判据：差分实测（不靠数 token、不靠猜层级表）────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G672要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G672仅在宿主代际 1.7 上验证过";

            MethodBase[] t = Targets();
            if (t.Length != 3) return "G672原VerbProperties三个目标getter缺失，命中" + t.Length + "个，要求3";

            if (AccessTools.Field(typeof(VerbProperties), "verbClass") == null)
                return "G672原Verse.VerbProperties.verbClass字段缺失";

            // 复刻原版表达式（与 1.7 IL 逐条对应）
            //   get_IsMeleeAttack      : typeof(RimWorld.Verb_MeleeAttack).IsAssignableFrom(vc)
            //   get_LaunchesProjectile : typeof(Verse.Verb_LaunchProjectile).IsAssignableFrom(vc)
            //   get_Ranged             : get_LaunchesProjectile()
            //                            || Verb_ShootBeam || Verb_SpewFire || Verb_Spray 依次 IsAssignableFrom
            Type tMelee = Type.GetType("RimWorld.Verb_MeleeAttack, Assembly-CSharp", false);
            Type tLaunch = typeof(VerbProperties).Assembly.GetType("Verse.Verb_LaunchProjectile", false);
            Type tBeam = typeof(VerbProperties).Assembly.GetType("Verse.Verb_ShootBeam", false);
            Type tSpew = typeof(VerbProperties).Assembly.GetType("Verse.Verb_SpewFire", false);
            Type tSpray = typeof(VerbProperties).Assembly.GetType("Verse.Verb_Spray", false);
            if (tMelee == null || tLaunch == null || tBeam == null || tSpew == null || tSpray == null)
                return "G672无法解析被测的五个Verb类型（1.7 命名漂移？）";

            // 差分：枚举全部 Verse.Verb 子类，逐个与**未打补丁的原版 getter**比返回值。
            // ⚠ Validate() 由 validate-runtime.ps1 在**补丁尚未应用**时调用 ⇒ 反射调用走的是原版。
            List<Type> probes = new List<Type>();
            probes.Add(null);
            probes.Add(typeof(Thing));
            probes.Add(typeof(Verb));
            probes.Add(tMelee); probes.Add(tLaunch); probes.Add(tBeam); probes.Add(tSpew); probes.Add(tSpray);
            try
            {
                foreach (Type sub in typeof(VerbProperties).Assembly.GetTypes())
                {
                    if (sub == null || sub.IsAbstract) continue;
                    if (typeof(Verb).IsAssignableFrom(sub)) probes.Add(sub);
                }
            }
            catch (Exception e)
            {
                return "G672枚举Verb子类失败：" + Gate.Desc(e);
            }

            try
            {
                for (int i = 0; i < probes.Count; i++)
                {
                    Type vc = probes[i];
                    VerbProperties vp = (VerbProperties)Activator.CreateInstance(typeof(VerbProperties), true);
                    if (vp == null) return "G672无法构造VerbProperties探针实例";
                    SetVC(vp, vc);

                    bool oMelee = (bool)t[0].Invoke(vp, null);
                    if (oMelee != MeleeOf(vc, tMelee))
                        return "G672差分不符：IsMeleeAttack @ " + N(vc) + " 原版=" + oMelee;
                    bool oLaunch = (bool)t[1].Invoke(vp, null);
                    if (oLaunch != (tLaunch.IsAssignableFrom(vc)))
                        return "G672差分不符：LaunchesProjectile @ " + N(vc) + " 原版=" + oLaunch;
                    bool oRanged = (bool)t[2].Invoke(vp, null);
                    if (oRanged != RangedOf(vc, tLaunch, tBeam, tSpew, tSpray))
                        return "G672差分不符：Ranged @ " + N(vc) + " 原版=" + oRanged;
                }
            }
            catch (Exception e)
            {
                return "G672差分实测抛异常：" + Gate.Desc(e);
            }

            return null;
        }

        private static string N(Type t) { return t == null ? "<null>" : t.FullName; }
        private static bool MeleeOf(Type vc, Type tMelee) { return vc != null && tMelee.IsAssignableFrom(vc); }

        private static bool RangedOf(Type vc, Type tLaunch, Type tBeam, Type tSpew, Type tSpray)
        {
            if (vc == null) return false;
            if (tLaunch.IsAssignableFrom(vc)) return true;    // get_LaunchesProjectile() 短路
            if (tBeam.IsAssignableFrom(vc)) return true;
            if (tSpew.IsAssignableFrom(vc)) return true;
            if (tSpray.IsAssignableFrom(vc)) return true;
            return false;
        }

        private static void SetVC(VerbProperties vp, Type vc)
        {
            AccessTools.FieldRef<VerbProperties, Type> f = Ref();
            f(vp) = vc;
        }
        private static Type VC(VerbProperties vp) { return Ref()(vp); }
        private static AccessTools.FieldRef<VerbProperties, Type> Ref()
        {
            if (verbClassRef == null)
                verbClassRef = AccessTools.FieldRefAccess<VerbProperties, Type>("verbClass");
            return verbClassRef;
        }

        // ── 缓存访问：**三张独立的 Type→bool 表**，key 命中即「已判过」。
        // ⚠ 不用「位标志」打包三份答案：位标志只能表达「判过/没判过」，表达不了
        //   「判过且结果是 false」——那是本模块最容易写错的一处（会把 false 当成 miss
        //   而永不命中，或反过来把 false 当成命中而恒返 false）。三张表各存各的值，零歧义。
        // 全部惰性建表 ⇒ 静态字段无初值 ⇒ 不生成 .cctor。

        // ── 运行期降级门：任何读不到/异常一律放行原版（fail-open）────────────
        //
        // ⚠ 2026-10-20 修（真程序集挂载实测：patched=0 静默零挂载）—— 本模块有**两处**独立缺陷：
        //   ① **补丁体在嵌套类里**：Core.cs:3695 的
        //      `s.Harmony.CreateClassProcessor(s.PatchClass).Patch()` **只处理外层类型、
        //      不递归扫描嵌套类型** ⇒ 三个嵌套类里的补丁体一次都没被看见 ⇒ 零挂载且不报错。
        //      ⇒ 把三个补丁体**提到顶层类 G672**（宿主类型名一个都没改）。
        //   ② **目标名写错**：原嵌套类上写的是 `[HarmonyPatch(typeof(VerbProperties), "IsMeleeAttack")]`
        //      等**属性名**，而 Harmony 要的是**方法名** —— 三个 getter 的真名是
        //      `get_IsMeleeAttack` / `get_LaunchesProjectile` / `get_Ranged`（宿主形状实读：
        //      Verse.VerbProperties 上名为 "IsMeleeAttack" 的**方法**不存在，只有属性）。
        //      实测：写裸属性名 ⇒
        //      `ArgumentException: Undefined target method for patch method` ⇒ 整模块挂不上。
        //      这一条此前被 ① 掩盖（嵌套类根本没被处理，属性名对不对都看不出来）。
        //   ⚠ 另：顶层类 G672 的类级特性是**裸** [HarmonyPatch] ⇒ Harmony 会**按名字**捞
        //     名为 "Prefix"/"Postfix" 的方法（实测）。故三个补丁方法
        //     **刻意不叫** Prefix/Postfix（改成 Xxx_Prefix），避免被名字约定重复捞一次。
        //   ⚠ 三个 getter 的字节形状已由独立 IL 实读核对，与本模块注释逐条吻合：
        //     get_IsMeleeAttack 22 字节/6 条、get_LaunchesProjectile 22 字节/6 条、
        
        
        //   ⚠ Targets() 本身保留 —— Core.cs:788 用它填 s.Targets，Validate() 用它自检。
        [HarmonyPatch(typeof(VerbProperties), "get_IsMeleeAttack")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool IsMeleeAttack_Prefix(VerbProperties __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                entries++;
                if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Type vc = VC(__instance);
                if (vc == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }                 // 原版自己算，零风险
                bool v;
                if (TryGet(snapMelee, vc, out v)) { __result = v; if (meter) ModuleProbe.Hit(Slot); hits++; State.Hits++; return false; }
                v = MeleeOf(vc, MeleeType());
                snapMelee = Put(snapMelee, vc, v);
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __result = v;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G672.IsMeleeAttack缓存门/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(VerbProperties), "get_LaunchesProjectile")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool LaunchesProjectile_Prefix(VerbProperties __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                entries++;
                if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Type vc = VC(__instance);
                if (vc == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                bool v;
                if (TryGet(snapLaunch, vc, out v)) { __result = v; if (meter) ModuleProbe.Hit(Slot); hits++; State.Hits++; return false; }
                v = tLaunch().IsAssignableFrom(vc);
                snapLaunch = Put(snapLaunch, vc, v);
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __result = v;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G672.LaunchesProjectile缓存门/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPatch(typeof(VerbProperties), "get_Ranged")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Ranged_Prefix(VerbProperties __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                entries++;
                if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Type vc = VC(__instance);
                if (vc == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                bool v;
                if (TryGet(snapRanged, vc, out v)) { __result = v; if (meter) ModuleProbe.Hit(Slot); hits++; State.Hits++; return false; }
                v = RangedOf(vc, tLaunch(), tBeam(), tSpew(), tSpray());
                snapRanged = Put(snapRanged, vc, v);
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __result = v;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G672.Ranged缓存门/" + Gate.Desc(e));
                return true;
            }
        }

        // 类型句柄惰性取（无 .cctor）
        private static Type MeleeType() { return typeof(VerbProperties).Assembly.GetType("RimWorld.Verb_MeleeAttack", false); }
        private static Type tLaunch() { return typeof(VerbProperties).Assembly.GetType("Verse.Verb_LaunchProjectile", false); }
        private static Type tBeam() { return typeof(VerbProperties).Assembly.GetType("Verse.Verb_ShootBeam", false); }
        private static Type tSpew() { return typeof(VerbProperties).Assembly.GetType("Verse.Verb_SpewFire", false); }
        private static Type tSpray() { return typeof(VerbProperties).Assembly.GetType("Verse.Verb_Spray", false); }

        public static void Clear() { entries = 0; hits = 0; misses = 0; faults = 0; }

        public static string Report()
        {
            return "G672 进入=" + entries + "｜命中缓存=" + hits + "｜首次计算=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G672 进入=" + entries + "｜命中缓存=" + hits + "｜首次计算=" + misses + "｜故障=" + faults;
        }
    }
}
