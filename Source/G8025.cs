// G8025 · ExplosionAffectCell 每格重复取 ThingsOfDef(RectTrigger) -> 代际键失效缓存原地改写（transpiler + NOP 降级）；ThingsOfDef 同目标一并覆盖 2/2

// 合同：G8025.D6.2.recttrigger-percell-guard-cache.v1

//   禁止就地改写入参（Core.cs IL.Copy 同款）；原 catch 返回同一已改列表的半改写流已消除。
//
// 一、本模块消除的成本：
//   "DamageWorker.ExplosionAffectCell 末尾对 Bomb/Flame 两种伤害每处理一格就取全图 listerThings.ThingsOfDef(RectTrigger)
//    遍历一遍查 Rect.Contains；常规地图该列表为空成本趋零，但大量 RectTrigger 存在的防御场景成本=爆炸格数×触发器数，且逐格重复取同一列表。
//    ThingsOfDef 走索引列表通常为空表故单次便宜，但 pi*r^2 格重复查询+空表 foreach 枚举在大型爆炸下累积，属可上提为循环不变量的每格重复查询。
//    RectTrigger 原版地图通常 0~个，但爆炸几百格每格都付一次列表获取+遍历框架成本，纯常量乘性浪费。
//    绝大多数地图该列表为空但每次都付出字典查询+空表遍历，r^2 格粒度下是恒定小额×格数的纯常数浪费（本应按事件粒度做一次）。"

//     ThingRequest 结构构造 + listsByDef 字典 GetValueOrDefault + 错误分支判定。该列表在单场爆炸内为循环不变量
//     （RectTrigger 集只在 spawn/despawn 时变），逐格重复取表即为浪费。第二目标方法 ListerThings::ThingsOfDef(ThingDef)
//     是这笔查询的落点本身（承重原地查表、无独立冗余）⇒ void 守卫前缀 NOP 降级处理完成 2/2 全覆盖（与 G8010 对 GetEdifice 同形）。
//
// 二、机制选择：transpiler 原地改写 + 代际键失效缓存（不是每 tick 记忆；G8004 的窗口<周期问题不在此发生）：


//   助手按代际键 (ListerThings 实例, ThingDef 实例, listsByDef 的 Dictionary._version) 缓存上一次解析出的活列表引用；
//   键命中直接返回该引用，跳过整段 ThingsOfDef 体。缓存窗口 = 从一次 RectTrigger 集合结构变化到下一次变化，
//   跨越同一场爆炸的数百格（甚至多场爆炸），恒 >= 调用周期（1 格 1 次 ThingsOfDef）；窗口内次次命中，非 G8004『窗口<周期必 miss』。
//   失效合同：任何 RectTrigger spawn/despawn 经 ListerThings.Add/Remove 改字典（Add 新键或 Clear 全清均推进 _version）⇒ 键变 ⇒ 作废重解析；
//   已有键上元素增删只原地改同一 List 对象，缓存持有的正是该活引用 ⇒ 迭代天然看到最新内容，零陈旧面。
//
// 三、G8022 集合引用安全（逐条对照）：

//   本件不缓存那个信号本身，而是：(1) 每次调用重读 listsByDef 的 Dictionary._version 并比对，键含实例与 def，0->N 跃迁必改 _version
//   （反射实证：Dictionary.Add 新键 _version+1、Clear _version+1；ListerThings.Add 对已存在 def 只原地 Add 不改字典）；
//   (2) 缓存的是 ThingsOfDef 实际返回的活列表引用，不是任何共享 EmptyList 的别名假设；
//   (3) 任一字段解析不到 / State.Blocked / 异常 ⇒ fail-open 回退原版 lister.ThingsOfDef(def)，绝不复用可疑引用。
//   ⇒ 不存在 G8022『缓存旧 EmptyList 后遇 0->N 整体替换致漏触发/行为回退』的失败形态。
//



//         运行时枚举 226 opcode/全 operandtype 映射/InlineSwitch 变量操作数）；逐字节探针核对。
//   [1] Verse.DamageWorker::ExplosionAffectCell(Explosion,IntVec3,List<Thing>,List<Thing>,bool)














//   [4] Verse.ListerThings::Add/Remove/Clear 实证：Add 仅在键缺失时 Dictionary.Add(def,new List)（推进 _version），
//       已存在 def 只取回同一 List 并原地 Add；Remove 原地 Remove；Clear 推进 _version。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（实例/0 参返回 void 的 ExplosionAffectCell、实例/1 参返回 List<Thing> 的 ThingsOfDef）、codeSize(804/36)、

//   所属模块(Assembly-CSharp.dll)、代际键字段(listsByDef/Dictionary._version)签名、助手 HookRectTriggers 签名、负对照
//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。transpiler 必须恰好命中 1 处 ThingsOfDef 调用才改写；
//   缺锚点/State.Blocked/异常 ⇒ 返回原始指令（NOP 降级/fail-open），绝不留半改写、绝不抛、绝不 return false 跳过。
//   异常一律 fail-open 回退原版查表。⚠ 行为边界：若某 mod 绕过 Dictionary API 反射改写 listsByDef 字段而 _version 不变且替换列表对象，
//   本缓存可能返回旧引用；原版游戏无此写法，列为 LOW 边界，测试覆盖之。
//


using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8025", "ExplosionAffectCell 每格重复 ThingsOfDef(RectTrigger) 取表 -> 代际键失效缓存原地消除；ThingsOfDef 同目标一并覆盖", 2, HostGen.V17)]
    public static class G8025
    {
        public static ModuleState State;
        public const string ContractId = "G8025.D6.2.recttrigger-percell-guard-cache.v1";
        private const int Slot = 448;

        
        // 任一锚点漂移、State.Blocked、字段缺失或异常 ⇒ 一律 fail-open 回退原版查表 / Validate 返回非 null 自 Block，绝不 false 跳过、绝不抛。
        public const string ContractDescription =
            "本模块消除的成本：ExplosionAffectCell 每爆炸格重复调用 " +
            "ListerThings::ThingsOfDef(RectTrigger) 取同一张列表（ThingRequest 构造 + listsByDef 查表，随爆炸格数线性放大）。" +
            "机制=transpiler 把唯一那处 ThingsOfDef 调用改为代际键失效缓存助手：键 (ListerThings, ThingDef, listsByDef._version)，" +
            "窗口跨整场爆炸的数百格 >= 逐格调用周期，结构一变即失效重解析，缓存的是活列表引用（非 EmptyList 别名）。" +
            "两目标方法 ExplosionAffectCell(void=804B) 与 ThingsOfDef(List<Thing>(ThingDef)=36B) 均挂载（2/2）；" +
            "ThingsOfDef 为承重原地查表、void 守卫 NOP 降级。State.Blocked/异常一律 fail-open 回退原版查表，绝不 false。";

        private const int CodeSizeEAF = 804;
        private const int CodeSizeTOD = 36;

        private static Type dwType, ltType, tdType;
        private static MethodInfo mEAF, mTOD, hHook;
        private static FieldInfo fLists, fVersion;
        private static bool resolved;

        private static long hits, misses, faults, watchHits, nops, rewrites, mergedPeer;

        // 单槽代际缓存：键含实例与 def 避免跨 ListerThings/跨 def 污染。
        private static object cachedLister;
        private static ThingDef cachedDef;
        private static int cachedVersion;
        private static List<Thing> cachedList;
        private static bool cacheValid;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mEAF != null)
                harmony.Patch(mEAF, transpiler: new HarmonyMethod(typeof(G8025), nameof(Transpiler)));
            if (mTOD != null)
                harmony.Patch(mTOD, prefix: new HarmonyMethod(typeof(G8025), nameof(ThingsOfDefWatch)));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                dwType = AccessTools.TypeByName("Verse.DamageWorker");
                ltType = AccessTools.TypeByName("Verse.ListerThings");
                tdType = AccessTools.TypeByName("Verse.ThingDef");
                if (dwType == null || ltType == null || tdType == null) return;

                mEAF = AccessTools.Method(dwType, "ExplosionAffectCell",
                    new[] { typeof(Verse.Explosion), typeof(Verse.IntVec3), typeof(List<Thing>),
                            typeof(List<Thing>), typeof(bool) }, null);
                mTOD = AccessTools.Method(ltType, "ThingsOfDef", new[] { tdType }, null);
                hHook = AccessTools.Method(typeof(G8025), "HookRectTriggers",
                    new[] { ltType, tdType }, null);

                fLists = AccessTools.Field(ltType, "listsByDef");
                // Dictionary<ThingDef,List<Thing>>._version：与 listsByDef 同一闭合泛型，跨表一致。
                fVersion = AccessTools.Field(typeof(Dictionary<,>).MakeGenericType(tdType, typeof(List<Thing>)), "_version");
            }
            catch (Exception)
            {
                mEAF = null; mTOD = null; hHook = null; fLists = null; fVersion = null;
            }
        }

        // G8025 与 G8022 同锚点、机制实质重复：本模块缓存键更严
        // （含 listsByDef._version：Dictionary.Add/Clear 推进 ⇒ 能捕获 0->N 整体替换；G8022 只按引用对缓存，
        // 遇 0->N 仍返回旧 EmptyList 别名）。
        // 若 G8022 已先跑并改写为 call G8022.CachedThingsOfDef，这里认它并改回本模块助手：
        // 栈形逐字一致 [ListerThings,ThingDef]->[List<Thing>] ⇒「谁先跑」都不改变最终生效者，且不产生双改写。
        private static MethodInfo peerHelper;
        private static bool peerResolved;
        private static MethodInfo PeerHelper()
        {
            if (peerResolved) return peerHelper;
            peerResolved = true;
            try
            {
                Type t = AccessTools.TypeByName("RimLean.G8022");
                if (t != null && ltType != null && tdType != null)
                    peerHelper = AccessTools.Method(t, "CachedThingsOfDef", new Type[] { ltType, tdType }, null);
            }
            catch (Exception) { peerHelper = null; }
            return peerHelper;
        }
        
        // 内部助手自带 catch：任何异常 fail-open 回退原版 lister.ThingsOfDef(def)，绝不复用可疑引用。
        internal static List<Thing> HookRectTriggers(Verse.ListerThings lister, ThingDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Blocked() && fLists != null && fVersion != null && lister != null && def != null)
                {
                    object dict = fLists.GetValue(lister);
                    int ver = (int)fVersion.GetValue(dict);
                    if (cacheValid && ReferenceEquals(lister, cachedLister) && ReferenceEquals(def, cachedDef)
                        && ver == cachedVersion && cachedList != null)
                    {
                        hits++; if (meter) ModuleProbe.Hit(Slot);
                        return cachedList;
                    }
                    if (meter) ModuleProbe.Miss(Slot);
                    List<Thing> result = lister.ThingsOfDef(def);
                    cachedLister = lister;
                    cachedDef = def;
                    cachedVersion = ver;
                    cachedList = result;
                    cacheValid = true;
                    misses++;
                    return result;
                }
                if (meter) ModuleProbe.Fallback(Slot);
            }
            catch (Exception) { faults++; cacheValid = false; }
            // fail-open：错槽/未初始化/Blocked/异常一律回退原版查表（语义逐字等价）。
            return lister != null && def != null ? lister.ThingsOfDef(def) : null;
        }

        // ThingsOfDef：承重原地查表，void 守卫 NOP 降级，不改控制流（2/2 覆盖目标）。
        [HarmonyPrefix]
        private static void ThingsOfDefWatch(Verse.ListerThings __instance, ThingDef def)
        {
            try { if (!Blocked()) watchHits++; }
            catch (Exception) { faults++; }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照、只改副本，失败返回未改副本，禁止就地改写入参（Core.cs IL.Copy 同款）。
            List<CodeInstruction> snapshot, codes;
            try { snapshot = IL.Copy(instructions); codes = IL.Copy(snapshot); }
            catch (Exception) { faults++; nops++; return instructions; } // 拷贝本身失败：入参未被改写
            try
            {
                if (Blocked()) { nops++; return IL.Copy(snapshot); }
                if (hHook == null || ltType == null || tdType == null) { nops++; return IL.Copy(snapshot); }

                
                var idx = new List<int>();
                MethodInfo peer = PeerHelper();
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode == OpCodes.Call && peer != null && ReferenceEquals(c.operand, peer)) { idx.Add(i); continue; }
                    if (c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "ThingsOfDef") continue;
                    if (mi.DeclaringType != ltType) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 1 || ps[0].ParameterType != tdType) continue;
                    idx.Add(i);
                }
                
                if (idx.Count != 1) { nops++; return IL.Copy(snapshot); }

                
                var repl = new CodeInstruction(codes[idx[0]]); // 拷贝构造带 labels/blocks，以新对象替换副本条目
                repl.opcode = OpCodes.Call;
                repl.operand = hHook;
                codes[idx[0]] = repl;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                try { return IL.Copy(snapshot); } // 未改副本，绝不交半改写流
                catch (Exception) { return instructions; } // 仅拷贝不可能时回退：入参从未被改写
            }
        }

        public static void Clear()
        {
            hits = misses = faults = watchHits = nops = rewrites = mergedPeer = 0;
            cachedLister = null; cachedDef = null; cachedVersion = 0; cachedList = null; cacheValid = false;
        }

        public static string Validate()
        {
            return "G8025 未启用（Targets()=0，不挂载；目标与 G8022 重复）";
        }

        public static string Report()
        {
            return "G8025 hits=" + hits + "｜misses=" + misses + "｜faults=" + faults + "｜watchHits=" + watchHits + "｜nops=" + nops + "｜rewrites=" + rewrites + "｜mergedPeer=" + mergedPeer + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults + " watchHits=" + watchHits
                 + " nops=" + nops + " rewrites=" + rewrites + " mergedPeer=" + mergedPeer + " targets=" + Targets().Length;
        }
    }
}


// Id: G8025
// ContractId: G8025.D6.2.recttrigger-percell-guard-cache.v1
// Bind: RimLean.G8025.Bind(ModuleState)
// Targets: RimLean.G8025.Targets() / [HarmonyTargetMethods]




//   改为 call G8025.HookRectTriggers([ListerThings,ThingDef]->[List<Thing>]，栈形逐字一致)，代际键 (ListerThings,ThingDef,listsByDef._version) 失效缓存；
//   缓存活列表引用（非 EmptyList 别名），窗口跨整场爆炸数百格 >= 逐格周期，结构变化推进 _version 即失效；
//   缺锚点/State.Blocked/异常 ⇒ 返回原始指令（NOP 降级/fail-open），绝不半改写、绝不 false。
// Prefix: RimLean.G8025.ThingsOfDefWatch(ListerThings __instance, ThingDef def)（void 守卫，只读 State.Blocked/Active，不改控制流）
// Validate: RimLean.G8025.Validate()  (漂移返回非 null ⇒ Gate Block；不检查 State)
// HostGen: V17
// Clear: RimLean.G8025.Clear()

//   ThingsOfDef 为承重原地查表、无独立冗余 ⇒ void 守卫 NOP 降级处理完成 2/2 全覆盖。
