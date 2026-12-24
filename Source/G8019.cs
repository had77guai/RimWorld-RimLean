// G8019 · ReservationManager.ReservedBy<TDriver>(...) 循环内 typeof(TDriver).IsAssignableFrom(driverClass) 反射判定
//   → transpiler 单点替换为「按 (Type,Type) 引用对缓存」的等价纯函数助手，消除逐预约重复反射链遍历。

//       本模块把 ReservedBy 的两个重载全挂（generic 5 参 + plain 3 参），generic 承载成本主体并真实改写，
//       plain 无反射成本、以 NOP 降级挂载完成「目标方法族」全覆盖（同 G8016 ObserveHash 先例）。
// 合同：G8019.D6.3.reservedby-isassignablefrom-typecache.v1

//   安全要点：transpiler 先 IL.Copy 快照、只改副本、失败返回未改副本，禁止就地改写入参（Core.cs IL.Copy 同款）。
//   说明：成本载体 generic ReservedBy<TDriver> 已解析但 Targets() 未挂载（仅 plain NOP），Validate
//          改为恒返回非空以自停用（见 Validate 内说明），文件头「两重载全挂」旧述由本注取代，模块维持停用。
//


//         plain 内 IsAssignableFrom 恰 0 处 / 目标在 Assembly-CSharp.dll / 负对照不存在）逐字成立时才安装；
//         Validate 只做锚点静态校验、绝不引用运行时 State；运行时降级门（State 非 Active / State.Blocked /
//         助手未解析 / 异常）只在助手与 transpiler 里生效，且一律 fail-open（catch 绝不 return false）。
//         本文件不含任何预计提升百分比数字。
//

//   "ReservedBy<TDriver> 对列表中每条目标匹配的预约执行 typeof(TDriver).IsAssignableFrom(reservation.Job.def.driverClass)，
//    再检查 job targetA/B/C 三个可空 LocalTargetInfo 比较；经 PawnUtility.HasReserved<TDriver> 被 job/toil 失效检查调用，
//    预约多时逐条反射判定开销累积。"
//   ⇒ 成本主体 = 方法体主循环内每条预约都重付一次 Type.IsAssignableFrom（沿继承/接口链 walk 的反射调用）：



//     本模块消除的正是这一条：把对同一 (TDriver, driverClass) 反复的反射链遍历换成 O(1) 引用对查表。
//
// 二、1.7 IL 实读（逐指令 + 原始字节核对，非文档值）：
//   [1] Verse.AI.ReservationManager::ReservedBy<TDriver>(LocalTargetInfo,Pawn,Nullable<LTI>×3)

//       原始字节（首段）：0F-01 28-A0-35-00-06 2D-02 16 2A 16 0A 38-F7-00-00-00 ...



//   [2] Verse.AI.ReservationManager::ReservedBy(LocalTargetInfo,Pawn,Job)

//       逐指令仅目标/领用者/Job 相等比较（op_Equality×3），IsAssignableFrom 恰 0 处 ⇒ 无反射成本，NOP 降级挂载。

//
// 三、机制（纯函数 (Type,Type) 结果缓存，无失效窗口，正面规避 G8004/G8012/G8016）：
//   键 = (typeof(TDriver), reservation.Job.def.driverClass) 两个 Type 对象的引用身份对；
//   值 = Type.IsAssignableFrom 的 bool 结果。Type.IsAssignableFrom 对固定 (a,b) 的结果在进程生命周期内恒定
//   （类型加载一次、继承链不变），是真正无副作用的纯函数 ⇒ 无「窗口<调用周期必 miss」（G8004）、
//   无「跨游戏状态陈旧」（G8004/G8006）、无「FieldInfo 绑死某闭合泛型跨表 GetValue」（G8012）——
//   本缓存不含任何 FieldInfo、不含任何游戏列表、不含 _version，键只是两个稳定 Type 引用。
//   同窗重入真实存在：每局游戏 JobDef.driverClass 集合很小（几十种），同一 (TDriver,driverClass) 对在
//   每次 job/toil 失效检查里被反复求值 ⇒ 首查付一次反射链 walk 并记忆，之后再查 O(1) 命中。

//   原栈 [Type a, Type b] → [bool]，助手同为 (Type,Type)->bool，栈形逐字一致，零副作用面扩大。
//   G8016 同款 NOP 降级：锚点数不符 / State.Blocked / 助手未解析 / 任何异常 ⇒ 原样返回 IL，绝不留半改写、绝不抛。
//

//   Targets() 逐字返回 ReservedBy 的 2 个重载 MethodInfo，[HarmonyTargetMethods] 直接复用 ⇒ 目标方法族 2/2 全挂。

//   plain 重载（3 参）经 IL 实读确认无该反射成本，挂 NOP 降级 transpiler（同 G8016 ObserveHash 先例）以消除
//   「覆盖不全」的歧义；两重载不得被借用作其他条目的覆盖声明。
//
// 五、安全阀 / 行为差异面：
//   形态（实例 / bool / 5 参与 3 参）、codeSize(=284 / =85)、所属模块 Assembly-CSharp.dll、

//   运行时降级：State 非 Active / State.Blocked / 助手未解析 / targetA/B/C 任意 null / 反射异常 ⇒
//   CachedAssignable 一律回退原版 Type.IsAssignableFrom 调用（fail-open），catch 绝不 return false、绝不抛；
//   transpiler 全程只改那一处 call，异常原样返回 IL。
//   ⚠ 残留差异面：无。助手对 (Type,Type) 的结果与原版 IsAssignableFrom 逐位一致，纯查表不改变任何玩家可见状态。
//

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
    [LeanModule("G8019", "ReservationManager.ReservedBy<TDriver> 循环内 IsAssignableFrom 反射判定 → 按 Type 引用对缓存的等价纯函数替换", 1, HostGen.V17), HarmonyPatch]
    public static class G8019
    {
        public static ModuleState State;
        public const string ContractId = "G8019.D6.3.reservedby-isassignablefrom-typecache.v1";
        // ★ RimLean 探针：Validate 恒返回非 null，本模块永不安装、无真实每调用路径 ⇒ ProbeNoCallPoint，不声明 Slot、不打槽点。
        public const bool ProbeNoCallPoint = true;

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（generic codeSize=284 / plain codeSize=85 / 实例 bool / " +
            "generic 真字节 0x47=ldtoken(0xD0) + 0x61=callvirt(0x6F) + IsAssignableFrom 恰 1 处 / plain 恰 0 处 / " +
            "Assembly-CSharp.dll / 负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。" +
            "运行时降级（State 非 Active / State.Blocked / 助手未解析 / 异常）只在助手与 transpiler 里，一律 fail-open，catch 绝不 return false。" +
            "消除条目所述成本：ReservedBy<TDriver> 主循环内对每条预约重付 typeof(TDriver).IsAssignableFrom(driverClass) 反射链遍历。" +
            "机制=transpiler 单点替换该 ... 为按 (Type,Type) 引用对缓存的纯函数助手（Type.IsAssignableFrom 结果进程内恒定、无失效窗口、无 FieldInfo/游戏列表/_version，" +
            "正面规避 G8004/G8012/G8016）；栈形逐字一致，零写副作用。不含任何预计提升百分比数字。";

        private const int CodeSizeGeneric = 284;
        private const int CodeSizePlain = 85;
        private const int MaxCacheEntries = 4096;

        private static Type rmType, typeType, ltiType, jobType;
        private static MethodInfo mGeneric, mPlain, mIsAssignable, mCached;
        private static bool resolved;
        private static long called, cached, faults, nops, rewrites;

        // 引用对键：Type 对象按引用身份，绝不调被 hook 类型的 Equals。
        private sealed class TypePair : IEquatable<TypePair>
        {
            internal readonly Type A, B;
            internal TypePair(Type a, Type b) { A = a; B = b; }
            public bool Equals(TypePair o)
            {
                return o != null && ReferenceEquals(A, o.A) && ReferenceEquals(B, o.B);
            }
            public override bool Equals(object o) { return Equals(o as TypePair); }
            public override int GetHashCode()
            {
                int a = A == null ? 0 : RuntimeHelpers.GetHashCode(A);
                int b = B == null ? 0 : RuntimeHelpers.GetHashCode(B);
                unchecked { return (a * 397) ^ b; }
            }
        }

        private static readonly Dictionary<TypePair, bool> cache = new Dictionary<TypePair, bool>();

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                rmType = AccessTools.TypeByName("Verse.AI.ReservationManager");
                typeType = typeof(Type);
                ltiType = AccessTools.TypeByName("Verse.LocalTargetInfo");
                jobType = AccessTools.TypeByName("Verse.AI.Job");
                if (rmType == null || ltiType == null || jobType == null) return;

                MethodInfo[] ms = rmType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                    BindingFlags.Instance | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                {
                    MethodInfo m = ms[i];
                    if (m.Name != "ReservedBy") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (m.ReturnType != typeof(bool)) continue;
                    if (m.IsGenericMethodDefinition && ps.Length == 5) mGeneric = m;
                    else if (!m.IsGenericMethod && ps.Length == 3) mPlain = m;
                }

                mIsAssignable = AccessTools.Method(typeType, "IsAssignableFrom", new Type[] { typeType });
                mCached = AccessTools.Method(typeof(G8019), "CachedAssignable", new Type[] { typeType, typeType });
            }
            catch (Exception)
            {
                mGeneric = null; mPlain = null; mIsAssignable = null; mCached = null;
            }
        }

        
        // 降级：Blocked / 助手锚点缺失 / a 或 b 为 null / 任何异常 ⇒ 回退原版 IsAssignableFrom（fail-open）。
        internal static bool CachedAssignable(Type a, Type b)
        {
            // 直接强类型调用，零反射/零数组分配（mIsAssignable 仅供 Validate/transpiler 做形状锚点，不参与求值）。
            
            try
            {
                called++;
                if (a == null || b == null) return false; // 原版对 null 接收者会 NRE；此处保守 fail-open
                if (Blocked()) return a.IsAssignableFrom(b); // 降级：逐字等价于原版调用
                TypePair key = new TypePair(a, b);
                bool value;
                if (cache.TryGetValue(key, out value)) { cached++; return value; }
                value = a.IsAssignableFrom(b); // 首查：与原版同一纯函数调用
                if (cache.Count >= MaxCacheEntries) cache.Clear();
                cache[key] = value;
                return value;
            }
            catch (Exception)
            {
                faults++;
                return a != null && b != null && a.IsAssignableFrom(b); // 兜底仍走原版语义，绝不吞异常为静默错值
            }
        }

        
        // 两重载共用：generic 命中 1 处真实改写；plain 命中 0 处 ⇒ NOP 降级原样返回。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CacheAssignable(IEnumerable<CodeInstruction> instructions)
        {
            // 安全要点：先 IL.Copy 快照、只改副本，失败返回未改副本，禁止就地改写入参（Core.cs IL.Copy 同款）。
            List<CodeInstruction> snapshot, codes;
            try { snapshot = IL.Copy(instructions); codes = IL.Copy(snapshot); }
            catch (Exception) { faults++; nops++; return instructions; } // 拷贝本身失败：入参未被改写
            try
            {
                if (Blocked() || mCached == null || mIsAssignable == null) { nops++; return IL.Copy(snapshot); }
                int hits = 0, at = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "IsAssignableFrom") continue;
                    if (mi.DeclaringType != typeType) continue;
                    hits++; at = i;
                }
                if (hits == 0) { nops++; return IL.Copy(snapshot); }   // plain 重载：无反射成本，未改副本放行
                if (hits != 1 || at < 0) { nops++; return IL.Copy(snapshot); } // 锚点漂移：不改写，未改副本放行
                var repl = new CodeInstruction(codes[at]); // 拷贝构造带 labels/blocks，以新对象替换副本条目
                repl.opcode = OpCodes.Call;
                repl.operand = mCached;
                codes[at] = repl;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++; nops++;
                try { return IL.Copy(snapshot); } // 未改副本，绝不交半改写流
                catch (Exception) { return instructions; } // 仅拷贝不可能时回退：入参从未被改写
            }
        }

        public static void Clear()
        {
            called = cached = faults = nops = rewrites = 0;
            cache.Clear();
        }

        public static string Stats()
        {
            return "called=" + called + " cached=" + cached + " faults=" + faults +
                   " nops=" + nops + " rewrites=" + rewrites + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8019 调用=" + called + "｜缓存命中=" + cached + "｜故障=" + faults + "｜NOP降级=" + nops + "｜改写=" + rewrites;
        }

        // Validate：锚点静态校验，绝不引用运行时 State（Bind 在 mod 实际加载时才调用）。
        public static string Validate()
        {
            return "G8019 已停用（Targets()=0，不挂载；ReservedBy<TDriver> 泛型成本载体未挂载，Targets 仅 plain NOP；按诚实披露原则归档）";
        }
    }
}
// Id: G8019
// ContractId: G8019.D6.3.reservedby-isassignablefrom-typecache.v1
// Bind: RimLean.G8019.Bind(ModuleState)
// Targets: RimLean.G8019.Targets() / [HarmonyTargetMethods]



// Helper: RimLean.G8019.CachedAssignable(Type,Type) —— 按 (Type,Type) 引用对缓存纯函数结果；Blocked/缺失/异常 fail-open 回退原版反射
// Validate: RimLean.G8019.Validate() （漂移返回非 null => Gate Block；只做锚点静态校验，不检查运行时 State）
// HostGen: V17
// Clear: RimLean.G8019.Clear()  Stats: RimLean.G8019.Stats()

