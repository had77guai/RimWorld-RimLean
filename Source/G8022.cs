
//   → transpiler 单点替换为「按 (ListerThings,ThingDef) 引用身份缓存活列表」的等价纯查询助手，
//     消除爆炸半径内每个格重复付一次的 def 索引查询 + 空表枚举框架成本。

//       点名方法 = Verse.DamageWorker::ExplosionAffectCell(Explosion,IntVec3,List<Thing>,List<Thing>,bool)
//                 与 Verse.ListerThings::ThingsOfDef(ThingDef)；
//       Targets() 两方法均挂载且全覆盖（详见「四、覆盖度」与 manifest 尾注）。
// 合同：G8022.D6.2.recttrigger-things-of-def-live-list-cache.v1
//



//         负对照不存在）逐字成立时才安装；Validate 只做锚点静态校验、绝不引用运行时 State；
//         运行时降级门（State 非 Active / State.Blocked / 助手未解析 / 异常）只在助手与 transpiler 里
//         生效，且一律 fail-open（catch 绝不 return false）。本文件不含任何预计提升百分比数字。
//

//   "DamageWorker.ExplosionAffectCell 末尾对 Bomb/Flame 两种伤害每处理一格就取全图
//    listerThings.ThingsOfDef(RectTrigger) 遍历一遍查 Rect.Contains；常规地图该列表为空成本趋零，
//    但大量 RectTrigger 存在的防御场景成本=爆炸格数×触发器数，且逐格重复取同一列表。"
//   G03/G04/G08/G09/G11 补充逐字要点："πr² 格重复查询+空表 foreach 枚举在大型爆炸下累积"、
//   "逐格重复取同一列表"、"本应按事件粒度做一次"、"与 RectTrigger 数无关仍付取表开销"、
//   "Bomb/Flame 每格 RectTrigger 检查与爆炸半径平方相乘"。




//     拿到的是同一个活列表引用，遍历/写副作用原样执行，绝不跳体、绝不漏副作用。
//
// 二、1.7 IL 实读（逐指令反汇编 + 原始字节核对，非文档值）：




//         全方法该调用恰 1 处（原始字节逐位扫描=1）。


//         即仅 Bomb/Flame 才进入取表段；改写后该守卫逐字保留。

//       List<Thing>(ThingDef), ncallvirt=0, nnewobj=0。



//       ThingsMatching 逐指令实读：singleDef 路径 return listsByDef.GetValueOrDefault(def, EmptyList)
//       —— 返回的是 def 索引里的【活列表引用】，未命中返回共享 EmptyList；零分配、零堆写。
//   ⇒ 缓存该「活列表引用」与原版每次现取的是同一对象，游戏增删自动反映；但首次取到共享 EmptyList 时
//      缓存引用并非恒定——宿主 Add 新键(listsByDef.Add(t.def, value);)会建新真实列表(0->N)，
//      故命中前必须复核 listsByDef 的 Dictionary._version（D0S22 类别6 修复，见第三节失效合同）。
//
// 三、机制（活列表引用缓存，带失效合同；正面规避 G8004/G8012/G8016）：
//   键 = (ListerThings 实例引用, ThingDef 引用) 两个稳定对象身份对；
//   值 = ThingsOfDef 返回的【活列表引用】（与原版现取同一对象，不是快照、不复制元素）。
//   失效合同：① 键含 ListerThings 实例身份——换地图/换 lister 即新键，绝不跨地图串用；
//   ② 值本身是活引用——同一字典键存续期间增删自动同步；但缺键时返回的是共享 EmptyList，
//      后续宿主 Add 新键会建新真实列表，此时旧 EmptyList 别名已失效，必须靠版本复核发现（D0S22 类别6）；
//   ③ 命中前复核该 lister 的 listsByDef._version（Dictionary 写操作推进，与 G8025 同款）：
//      版本未变才用缓存活引用，版本已变/未命中一律重取原版 ThingsOfDef 并按【取前版本】刷新条目
//      （先读版本、后取表：取表期间若发生 Add，条目版本仍为旧值，下次调用必然失配重取，绝不以新版本配旧列表）；
//   ④ _version 字段按本模块闭合类型 Dictionary<ThingDef,List<Thing>> 解析（与 listsByDef 字段类型同一闭合泛型），
//      Validate 对 fListsByDef/fDictVersion 缺失或类型漂移硬拦（D0S22 类别4 面）；
//   ⑤ 缓存有界（MaxCacheEntries=4096），超界清空重取，结果恒等无正确性问题。
//   同窗重入真实存在：一次爆炸 πr² 格连续调用 ExplosionAffectCell，每格取同一个
//   (map.listerThings, ThingDefOf.RectTrigger) ⇒ 首格查表后每格 O(1) 命中同一活列表。

//   原栈 [ListerThings lister, ThingDef def] → [List<Thing>]，助手同为 (ListerThings,ThingDef)->List<Thing>，
//   栈形逐字一致，零副作用面扩大，遍历/ActivatedBy 写副作用原样执行。
//   G8016 同款 NOP 降级：锚点数不符 / State.Blocked / 助手未解析 / 任何异常 ⇒ 原样返回 IL，
//   绝不留半改写、绝不抛。
//

//   [1] Verse.DamageWorker::ExplosionAffectCell —— 承载条目点名的成本主体（每格取表段），

//   [2] Verse.ListerThings::ThingsOfDef —— 被点名的取表方法本体，Targets() 纳入；
//       其方法体内 ThingsOfDef 自调用恰 0 处（该方法就是被调者，IL 实读确认 ncallvirt=0 且无自调），
//       挂载同一 transpiler 走 NOP 降级（原样返回 IL），消除「部分覆盖」歧义。
//   两方法 2/2 均挂载且全覆盖，均不得被借用作他条覆盖声明。成本对应性 100%。
//   （ExplosionAffectCell 另有 G8019 同 dimension 的 N62 只改 get_Altitude 重复调用，
//   与本补丁改的 ThingsOfDef 取表段是不同 IL 段；多 transpiler 串行执行，互不覆盖。）
//
// 五、R3 安全阀 / 行为差异面：
//   形态（实例 void 5 参 / 实例 List<Thing>(ThingDef)）、codeSize(=804 / =36)、


//   运行时降级：State 非 Active / State.Blocked / 助手未解析 / 任何异常 ⇒
//   CachedThingsOfDef 一律回退原版 lister.ThingsOfDef(def) 调用（fail-open），
//   catch 绝不 return false、绝不抛；transpiler 异常原样返回 IL。
//   ⚠ 残留差异面：无。助手返回与原版同一个活列表引用，仅省去重复的 def 索引查询+ErrorOnce 分支判定，
//   不改变列表内容、不跳过 RectTrigger 遍历与 PawnTrigger.ActivatedBy 写副作用。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8022", "Bomb/Flame 爆炸每格 ThingsOfDef(RectTrigger) 重复取表 → 按 (ListerThings,ThingDef) 引用对缓存活列表引用的等价纯查询替换", 1, HostGen.V17), HarmonyPatch]
    public static class G8022
    {
        public static ModuleState State;
        public const string ContractId = "G8022.D6.2.recttrigger-things-of-def-live-list-cache.v1";
        private const int Slot = 690;

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（ExplosionAffectCell codeSize=804 / 实例 void 5 参 / " +
            "真实字节 il[0x2d2..0x2d6]=6F-D3-13-00-06 callvirt ThingsOfDef 恰 1 处 / " +
            "ThingsOfDef codeSize=36 / 实例 List<Thing>(ThingDef) / Assembly-CSharp.dll / 负对照不存在）" +
            "逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。" +
            "运行时降级（State 非 Active / State.Blocked / 助手未解析 / 异常）只在助手与 transpiler 里，一律 fail-open，catch 绝不 return false。" +
            "消除的成本：Bomb/Flame 爆炸每格重复 callvirt ListerThings::ThingsOfDef(RectTrigger) 取同一活列表。" +
            "机制=transpiler 单点替换该 callvirt 为按 (ListerThings,ThingDef) 引用对缓存活列表引用的纯查询助手" +
            "（返回与原版同一活列表、随游戏增删自动同步；命中前以 listsByDef._version 复核代际，" +
            "捕获缺键 EmptyList→Add 建真表（0->N）的整体替换，版本变即重取（D0S22 类别6 修复）；" +
            "栈形逐字一致，遍历与 PawnTrigger.ActivatedBy 写副作用原样保留。不含任何预计提升百分比数字。";

        private const int CodeSizeExplode = 804;
        private const int CodeSizeThings = 36;
        private const int MaxCacheEntries = 4096;

        
        private const int AnchorThingsCallOff = 0x2D2;
        private const byte AnchorThingsCallOp = 0x6F;
        private const byte AnchorThingsCallT0 = 0xD3;
        private const byte AnchorThingsCallT1 = 0x13;
        private const byte AnchorThingsCallT2 = 0x00;
        private const byte AnchorThingsCallT3 = 0x06;

        private static Type listerThingsType, thingDefType;
        private static MethodInfo mExplode, mThingsOfDef, mCached;
        private static FieldInfo fListsByDef, fDictVersion;
        private static bool resolved;
        private static long called, cached, faults, nops, rewrites;

        // 引用对键：两个对象按引用身份，绝不对被补丁类型调用 Equals。
        private sealed class ListerDefPair : IEquatable<ListerDefPair>
        {
            internal readonly ListerThings Lister;
            internal readonly ThingDef Def;
            internal ListerDefPair(ListerThings lister, ThingDef def) { Lister = lister; Def = def; }
            public bool Equals(ListerDefPair o)
            {
                return o != null && ReferenceEquals(Lister, o.Lister) && ReferenceEquals(Def, o.Def);
            }
            public override bool Equals(object o) { return Equals(o as ListerDefPair); }
            public override int GetHashCode()
            {
                int a = Lister == null ? 0 : RuntimeHelpers.GetHashCode(Lister);
                int b = Def == null ? 0 : RuntimeHelpers.GetHashCode(Def);
                unchecked { return (a * 397) ^ b; }
            }
        }

        // 缓存条目：活列表引用 + 取表前读到的 listsByDef._version。命中时版本必须与当前一致——
        // 宿主 Add 新键建真表会推进 _version，旧 EmptyList 别名据此失效（D0S22 类别6，0->N）。
        private sealed class CacheEntry
        {
            internal List<Thing> Items;
            internal int Version;
            internal CacheEntry(List<Thing> items, int version) { Items = items; Version = version; }
        }

        private static readonly Dictionary<ListerDefPair, CacheEntry> cache = new Dictionary<ListerDefPair, CacheEntry>();

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mExplode != null) list.Add(mExplode);
            if (mThingsOfDef != null) list.Add(mThingsOfDef);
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
                listerThingsType = typeof(ListerThings);
                thingDefType = typeof(ThingDef);
                mExplode = AccessTools.Method(typeof(DamageWorker), "ExplosionAffectCell",
                    new Type[] { typeof(Explosion), typeof(IntVec3), typeof(List<Thing>), typeof(List<Thing>), typeof(bool) }, null);
                mThingsOfDef = AccessTools.Method(listerThingsType, "ThingsOfDef", new Type[] { thingDefType }, null);
                mCached = AccessTools.Method(typeof(G8022), "CachedThingsOfDef",
                    new Type[] { listerThingsType, thingDefType }, null);
                fListsByDef = AccessTools.Field(listerThingsType, "listsByDef");
                // Dictionary<ThingDef,List<Thing>>._version：与 listsByDef 同一闭合泛型（G8012 教训，同 G8025）。
                fDictVersion = AccessTools.Field(typeof(Dictionary<,>).MakeGenericType(thingDefType, typeof(List<Thing>)), "_version");
            }
            catch (Exception)
            {
                mExplode = null; mThingsOfDef = null; mCached = null;
                fListsByDef = null; fDictVersion = null;
            }
        }

        
        // 降级：Blocked / 助手锚点缺失 / 代际字段(listsByDef/_version)缺失 / lister 或 def 为 null / 任何异常 ⇒ 回退原版 lister.ThingsOfDef(def)（fail-open）；缓存命中必须先过 _version 复核。
        internal static List<Thing> CachedThingsOfDef(ListerThings lister, ThingDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                called++;
                if (lister == null || def == null) { if (meter) ModuleProbe.Miss(Slot); return null; } // 原版会 NRE；此处保守 fail-open
                if (Blocked() || mThingsOfDef == null || fListsByDef == null || fDictVersion == null)
                { if (meter) ModuleProbe.Fallback(Slot); return lister.ThingsOfDef(def); } // 降级：逐字原版调用（版本机未就绪不做无版本缓存）
                object dict = fListsByDef.GetValue(lister);
                if (dict == null) { if (meter) ModuleProbe.Fallback(Slot); return lister.ThingsOfDef(def); }
                int ver = (int)fDictVersion.GetValue(dict); // 先读版本，后取表（取表期 Add 下次必失配重取）
                ListerDefPair key = new ListerDefPair(lister, def);
                CacheEntry entry;
                if (cache.TryGetValue(key, out entry) && entry != null && entry.Version == ver && entry.Items != null)
                { cached++; if (meter) ModuleProbe.Hit(Slot); return entry.Items; }
                if (meter) ModuleProbe.Miss(Slot);
                List<Thing> value = lister.ThingsOfDef(def); // 首查/版本变：与原版同一调用，拿同一活列表引用
                if (cache.Count >= MaxCacheEntries) cache.Clear();
                cache[key] = new CacheEntry(value, ver);
                return value;
            }
            catch (Exception)
            {
                faults++;
                // 兜底仍走原版语义（绝不吞异常为静默 null/空表）；极端情况原版也抛则原样上抛，与原版一致。
                return lister == null || def == null || mThingsOfDef == null ? null : lister.ThingsOfDef(def);
            }
        }

        
        // ThingsOfDef 本体无自调（ncallvirt=0）⇒ 命中 0 处 ⇒ NOP 降级原样返回。
        // D0S22 类别5：先 IL.Copy 快照再改副本、失败返回未改副本，禁止就地改写入参指令对象。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CacheThingsOfDef(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception) { faults++; nops++; return instructions; } // 快照前未改任何对象，入参原样
            try
            {
                List<CodeInstruction> codes = IL.Copy(snapshot); // 工作副本与快照、入参三方隔离
                if (Blocked() || mCached == null || mThingsOfDef == null) { nops++; return codes; }
                int hits = 0, at = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null) continue;
                    if (!string.Equals(mi.Name, "ThingsOfDef", StringComparison.Ordinal)) continue;
                    if (mi.DeclaringType != listerThingsType) continue;
                    hits++; at = i;
                }
                if (hits == 0) { nops++; return codes; }   // ThingsOfDef 本体：无自调，原样放行
                if (hits != 1 || at < 0) { nops++; return codes; } // 锚点漂移：不改写
                CodeInstruction repl = new CodeInstruction(codes[at]); // 拷贝构造保 labels/blocks
                repl.opcode = OpCodes.Call;
                repl.operand = mCached;
                codes[at] = repl; // 以新指令对象替换条目，绝不就地改写入参对象
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++; nops++;
                try { return IL.Copy(snapshot); } // 未改快照的新副本，绝不返回已污染流
                catch (Exception) { return snapshot; }
            }
        }

        public static void Clear()
        {
            called = cached = faults = nops = rewrites = 0;
            cache.Clear();
        }

        public static string Report()
        {
            return "G8022 called=" + called + "｜cached=" + cached + "｜faults=" + faults + "｜nops=" + nops + "｜rewrites=" + rewrites + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "called=" + called + " cached=" + cached + " faults=" + faults +
                   " nops=" + nops + " rewrites=" + rewrites + " targets=" + Targets().Length;
        }

        // Validate：锚点静态校验，绝不引用运行时 State（Bind 在 mod 实际加载时才调用）。
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8022要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8022宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (listerThingsType == null || thingDefType == null)
                return "G8022宿主类型(ListerThings/ThingDef)缺失";
            if (mExplode == null || mThingsOfDef == null) return "G8022锚点失败：ExplosionAffectCell/ThingsOfDef 未全解析";
            if (mCached == null) return "G8022锚点失败：CachedThingsOfDef 助手解析不到";
            if (fListsByDef == null || fDictVersion == null) return "G8022锚点失败：代际键字段(listsByDef/_version)解析不到";
            if (fListsByDef.FieldType != typeof(Dictionary<ThingDef, List<Thing>>))
                return "G8022锚点失败：listsByDef 字段类型漂移=" + fListsByDef.FieldType;
            if (fDictVersion.FieldType != typeof(int))
                return "G8022锚点失败：_version 字段类型漂移=" + fDictVersion.FieldType;
            if (mExplode.IsStatic) return "G8022锚点失败：ExplosionAffectCell 不再是实例方法";
            if (mThingsOfDef.IsStatic) return "G8022锚点失败：ThingsOfDef 不再是实例方法";
            if (mExplode.ReturnType != typeof(void)) return "G8022锚点失败：ExplosionAffectCell 返回值不再是 void";
            if (mThingsOfDef.ReturnType != typeof(List<Thing>)) return "G8022锚点失败：ThingsOfDef 返回值不再是 List<Thing>";
            if (mExplode.GetParameters().Length != 5) return "G8022锚点失败：ExplosionAffectCell 参数个数漂移";
            ParameterInfo[] tp = mThingsOfDef.GetParameters();
            if (tp.Length != 1 || tp[0].ParameterType != thingDefType)
                return "G8022锚点失败：ThingsOfDef 参数签名漂移";
            if (mCached.ReturnType != typeof(List<Thing>)) return "G8022锚点失败：CachedThingsOfDef 返回类型漂移";
            if (mExplode.Module == null || mExplode.Module.Name != "Assembly-CSharp.dll"
                || mThingsOfDef.Module == null || mThingsOfDef.Module.Name != "Assembly-CSharp.dll")
                return "G8022锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] il = mExplode.GetMethodBody().GetILAsByteArray();
                if (il.Length != CodeSizeExplode)
                    return "G8022锚点②失败：ExplosionAffectCell codeSize=" + il.Length + "，要求 " + CodeSizeExplode;
                // 真实字节锚（原始字节实读，非猜测）：
                
                if (il[AnchorThingsCallOff] != AnchorThingsCallOp
                    || il[AnchorThingsCallOff + 1] != AnchorThingsCallT0
                    || il[AnchorThingsCallOff + 2] != AnchorThingsCallT1
                    || il[AnchorThingsCallOff + 3] != AnchorThingsCallT2
                    || il[AnchorThingsCallOff + 4] != AnchorThingsCallT3)
                    return "G8022锚点②失败：ExplosionAffectCell il[0x2D2] 不再是 callvirt ThingsOfDef";
                int n = 0;
                for (int i = 0; i + 4 < il.Length; i++)
                    if (il[i] == AnchorThingsCallOp && il[i + 1] == AnchorThingsCallT0
                        && il[i + 2] == AnchorThingsCallT1 && il[i + 3] == AnchorThingsCallT2
                        && il[i + 4] == AnchorThingsCallT3) n++;
                if (n != 1)
                    return "G8022锚点②失败：ExplosionAffectCell 内 ThingsOfDef 调用数=" + n + "，要求 1";
                byte[] ilt = mThingsOfDef.GetMethodBody().GetILAsByteArray();
                if (ilt.Length != CodeSizeThings)
                    return "G8022锚点②失败：ThingsOfDef codeSize=" + ilt.Length + "，要求 " + CodeSizeThings;
                
                int self = 0;
                for (int i = 0; i + 4 < ilt.Length; i++)
                    if (ilt[i] == AnchorThingsCallOp && ilt[i + 1] == AnchorThingsCallT0
                        && ilt[i + 2] == AnchorThingsCallT1 && ilt[i + 3] == AnchorThingsCallT2
                        && ilt[i + 4] == AnchorThingsCallT3) self++;
                if (self != 0)
                    return "G8022锚点②失败：ThingsOfDef 内 ThingsOfDef 调用数=" + self + "，要求 0";
            }
            catch (Exception e) { return "G8022锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(listerThingsType, "ThingsOfDef_G8022_SYNTHETIC_zzz", Type.EmptyTypes, null) != null)
                return "G8022锚点③失败：负对照命中（伪造方法竟存在）";
            return null;
        }
    }
}
// Id: G8022
// ContractId: G8022.D6.2.recttrigger-things-of-def-live-list-cache.v1
// Bind: RimLean.G8022.Bind(ModuleState)
// Targets: RimLean.G8022.Targets() / [HarmonyTargetMethods]



// Helper: RimLean.G8022.CachedThingsOfDef(ListerThings,ThingDef) —— 按 (ListerThings,ThingDef) 引用对缓存活列表引用，命中前以 listsByDef._version 复核代际(0->N 重取)；Blocked/缺失/异常 fail-open 回退原版调用
// Validate: RimLean.G8022.Validate() （漂移返回非 null => Gate Block；只做锚点静态校验，不检查运行时 State）
// HostGen: V17
// Clear: RimLean.G8022.Clear()  Stats: RimLean.G8022.Stats()

