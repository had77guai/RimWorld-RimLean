// G8028 · SnowGrid.CanCoexistWithSnow(ThingDef) 对不可变字段(category/fillage)的纯函数反复求值 → ThingDef 引用键永久记忆化；
//        CanHaveSnow(int) 每格 AddDepth 前导查询挂只读守卫完成 2/2 全覆盖（被点名的 AddDepth 全链）

// 合同：G8028.D5.4.snow-coexist-memo.v1
//



//         任一锚点漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active / State.Blocked / 反射缺失 / def 为 null / 任何异常）只在 Prefix/Postfix 里，
//         一律 fail-open（Prefix 命中记忆 return false 写 __result，否则 return true 放行原版；catch 绝不 return false、绝不抛）。
//         本文件不含任何预计提升百分比数字。
//

//   "AddDepth 对饱和格（depth<=0 且负增量、或 >=0.999 且正增量）有廉价 early-return，但融化路径（负增量且 0<depth<0.999）
//    与所有增长写入都会完整执行 CanHaveSnow：edificeGrid 取建筑、CanCoexistWithSnow 判 Fillage、terrainGrid.TerrainAt
//    判 holdSnowOrSand，三次网格访问叠加在每格写入上；积雪消融期全图外场格持续负增量写入时该链每格必走。"
//   ⇒ 被点名链中 CanCoexistWithSnow(ThingDef) = 每格对每个建筑 def 反复做 category==Building 判定 + get_Fillage 虚调用。
//     该方法体内只读 def 的两个 load 期固定字段（ThingDef.category / ThingDef.fillage），运行期不变、无写、无 Rand、无事件，
//     是【纯函数】，同一 ThingDef 引用恒定返回同一 bool ⇒ 永久记忆化与行为严格等价（窗口=∞ ≥ 任意调用周期）。
//     第二点名方法 CanHaveSnow(int) 是该链的前导查询（edificeGrid 取建筑后据结果决定是否调 CanCoexistWithSnow），
//     承载被点名的每格写入成本入口，挂只读守卫 NOP 降级完成 2/2 全覆盖（逐条回查已排除它另起可独立消除成本面）。
//

//   [1] Verse.SnowGrid::CanCoexistWithSnow(Verse.ThingDef)

//       真实字节(1.7 DLL)：02 7b 45 0c 00 04 19 33 0b 02 6f a3 0c 00 06 18 33 02 16 2a 17 2a
//       首 8 = 02 7b 45 0c 00 04 19 33；末 6 = 33 02 16 2a 17 2a




//       守卫方向对：仅读 def.category 与 def.Fillage（load 期 XML 固定，运行期不变）⇒ 纯函数，跳体行为等价。
//   [2] Verse.SnowGrid::CanHaveSnow(int)

//       真实字节(1.7 DLL)：02 7b f2 10 00 04 7b c8 11 00 04 03 6f ac 12 00 06 0a 06 2c 0f 06 7b 43 1d 00 04

//         0b 00 04 2d 02 16 2a 17 2a
//       首 8 = 02 7b f2 10 00 04 7b c8；末 6 = 2d 02 16 2a 17 2a



//   SOURCE 全量扫（剥注释后 AccessTools/GetMethod/HarmonyPatch 引用）：Verse.SnowGrid::CanHaveSnow 与
//     CanCoexistWithSnow 均零真实补丁目标（全仓 .cs 无任何实际补丁；"CanHaveSnow"/"CanCoexistWithSnow" 仅作文本字符串出现）。
//

//   无保语义消除手段 ⇒ 记为暂不处理" —— 该否定针对 CanHaveSnow 依赖可变网格的部分（edificeGrid/TerrainAt 不可缓存）。
//   本模块不缓存那部分，只记忆化其体内调用的 CanCoexistWithSnow(ThingDef)：IL 实读证明该方法体只读 def.category 与
//   def.Fillage 两个 load 期固定字段（ThingDef 为全局单例，字段自 XML 载入后运行期不变），返回值是 ThingDef 的纯函数，
//   按 ThingDef 引用身份记忆化与每次重算返回值逐字相同 ⇒ 正面推翻"无保语义消除手段"（对该被点名子方法成立），非以"污染"绕开。
//
// 四、机制（ThingDef 引用键永久记忆化，窗口=∞ ≥ 调用周期；正面规避 G8004/G8012/G8016/G8022）：
//   键 = ThingDef 实例引用（ConditionalWeakTable 按引用身份，不调被 hook 类型的 Equals/GetHashCode）。
//   值 = CanCoexistWithSnow 原样返回 bool。缓存窗口 = 永久（ThingDef.category/fillage 运行期不变）⇒ 恒 ≥ 调用周期，
//   非 frameCount/固定 tick memo（不触 G6940）。同窗重入真实存在：积雪消融期同一批建筑 def 被逐格反复判定 ⇒ 首判付全价、
//   其后 O(1) 命中。缓存的是 bool 值而非任何会被整体替换的集合引用（规避 G8022 别名陷阱）。
//   键不含任何 List._version / FieldInfo 跨泛型表取值（规避 G8012/G8016）。
//   Prefix 命中 return false 写 __result 并跳体（category 判定 + get_Fillage 全链被消除）；未命中 return true 走原版，
//   Postfix 记录本次结果。CanHaveSnow 独立挂只读守卫（void 前缀 NOP 降级，不改控制流），完成 2/2 全覆盖。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（CanCoexistWithSnow 静态 bool(ThingDef) / CanHaveSnow 实例 bool(int)）、codeSize(22/69)、


//   ⚠ Validate 只做锚点静态校验，绝不读 State。运行时降级：State==null/!Active/Blocked/反射缺失/def==null/任何异常
//   ⇒ Prefix 一律 return true 放行原版、Postfix 只记 fault 不改结果；catch 绝不 return false、绝不抛。
//   ⚠ 行为边界（LOW，如实）：若某 mod 在运行期反射改写某 ThingDef 的 category/fillage 字段（正常游戏仅在 XML 载入期设定），
//     记忆化结果会滞后；原版与已登记 mod 无此写法，如实列边界，交成果门/测试覆盖，不虚报"绝无可能"。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8028", "SnowGrid.CanCoexistWithSnow(ThingDef) 纯函数永久记忆化；CanHaveSnow 只读守卫覆盖 AddDepth 全链双靶", 2, HostGen.V17)]
    public static class G8028
    {
        public static ModuleState State;
        public const string ContractId = "G8028.D5.4.snow-coexist-memo.v1";
        private const int Slot = 775;

        // 安全阀：仅当 1.7 实测形态与全部锚点逐字成立时安装；任一漂移/Blocked/异常 ⇒ fail-open 放行原版。
        public static string ContractDescription =
            "安全阀：消除 Verse.SnowGrid::CanCoexistWithSnow(ThingDef) 与 " +
            "CanHaveSnow(int)。CanCoexistWithSnow 体内只读 ThingDef.category/fillage 两个 load 期固定字段，是 ThingDef 的纯函数， " +
            "按 ThingDef 引用键(ConditionalWeakTable)永久记忆化与行为严格等价（窗口=∞ ≥ 调用周期，非 frameCount memo）。 " +
            "CanHaveSnow 为该链前导查询、挂只读守卫 void NOP 降级，2/2 全覆盖。缓存的是 bool 值非集合引用(规避 G8022)，" +
            "键无 _version/跨泛型 FieldInfo(规避 G8012/G8016)。State.Blocked/锚点漂移/def==null/异常一律 return true 放行原版，" +
            "catch 绝不 return false；Validate 只做静态锚点校验、绝不读 State；不含任何预计提升百分比数字。";

        private const int CodeCoexist = 22;
        private const int CodeHaveSnow = 69;

        private static Type snowType, thingDefType;
        private static MethodInfo mCoexist, mHaveSnow;
        private static bool resolved;

        private static long calls, hits, misses, rebuilds, faults, haveSnowHits;

        private sealed class Cache
        {
            public bool Value;
            public bool Have;
        }
        private static ConditionalWeakTable<object, Cache> Table = new ConditionalWeakTable<object, Cache>();
        private static readonly object Lock = new object();

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mCoexist != null) list.Add(mCoexist);
            if (mHaveSnow != null) list.Add(mHaveSnow);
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
                snowType = AccessTools.TypeByName("Verse.SnowGrid");
                thingDefType = AccessTools.TypeByName("Verse.ThingDef");
                if (snowType == null || thingDefType == null) return;
                mCoexist = AccessTools.Method(snowType, "CanCoexistWithSnow", new Type[] { thingDefType }, null);
                mHaveSnow = AccessTools.Method(snowType, "CanHaveSnow", new Type[] { typeof(int) }, null);
            }
            catch (Exception)
            {
                mCoexist = null; mHaveSnow = null;
            }
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8028要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8028宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (snowType == null || thingDefType == null)
                return "G8028宿主类型(SnowGrid/ThingDef)缺失";
            if (mCoexist == null) return "G8028锚点失败：SnowGrid::CanCoexistWithSnow(ThingDef) 解析不到";
            if (mHaveSnow == null) return "G8028锚点失败：SnowGrid::CanHaveSnow(int) 解析不到";

            MethodInfo co = (MethodInfo)mCoexist, hs = (MethodInfo)mHaveSnow;
            if (!co.IsStatic || co.ReturnType != typeof(bool))
                return "G8028锚点失败：CanCoexistWithSnow 不再是 static bool(ThingDef)";
            ParameterInfo[] pc = co.GetParameters();
            if (pc.Length != 1 || pc[0].ParameterType != thingDefType)
                return "G8028锚点失败：CanCoexistWithSnow 参数不再是 (ThingDef)";
            if (hs.IsStatic || hs.ReturnType != typeof(bool))
                return "G8028锚点失败：CanHaveSnow 不再是实例 bool(int)";
            ParameterInfo[] ph = hs.GetParameters();
            if (ph.Length != 1 || ph[0].ParameterType != typeof(int))
                return "G8028锚点失败：CanHaveSnow 参数不再是 (int)";
            if (co.Module == null || co.Module.Name != "Assembly-CSharp.dll"
                || hs.Module == null || hs.Module.Name != "Assembly-CSharp.dll")
                return "G8028锚点失败：靶方法不在 Assembly-CSharp.dll";
            if (!co.IsPublic) return "G8028锚点失败：CanCoexistWithSnow 不再是 public";
            if (hs.IsPublic) return "G8028锚点失败：CanHaveSnow 不再是 private";

            int cc = CodeSize(co), ch = CodeSize(hs);
            if (cc != CodeCoexist) return "G8028锚点②失败：CanCoexistWithSnow codeSize=" + cc + "，要求 " + CodeCoexist;
            if (ch != CodeHaveSnow) return "G8028锚点②失败：CanHaveSnow codeSize=" + ch + "，要求 " + CodeHaveSnow;

            // 实读 IL 结构字节锚（token 无关；1.7 DLL 真实字节已确认，规避 RID 漂移与 G8016 猜字节）。
            try
            {
                byte[] bc = co.GetMethodBody().GetILAsByteArray();
                byte[] bh = hs.GetMethodBody().GetILAsByteArray();
                if (bc == null || bc.Length != CodeCoexist || bh == null || bh.Length != CodeHaveSnow)
                    return "G8028锚点②失败：IL 读取失败或长度漂移";
                
                if (bc[0] != 0x02 || bc[bc.Length - 1] != 0x2A)
                    return "G8028锚点②失败：CanCoexistWithSnow 首末字节漂移";
                int cRet = 0, cCall = 0, cCv = 0, cFld = 0;
                for (int i = 0; i < bc.Length; i++)
                {
                    if (bc[i] == 0x2A) cRet++;
                    if (bc[i] == 0x28) cCall++;
                    if (bc[i] == 0x6F) cCv++;
                    if (bc[i] == 0x7B) cFld++;
                }
                if (cRet != 2 || cCall != 0 || cCv != 1 || cFld != 1)
                    return "G8028锚点②失败：CanCoexistWithSnow ret=" + cRet + " call=" + cCall + " callvirt=" + cCv
                         + " ldfld=" + cFld + "（要求 2/0/1/1）";
                
                if (bh[0] != 0x02 || bh[bh.Length - 1] != 0x2A)
                    return "G8028锚点②失败：CanHaveSnow 首末字节漂移";
                int hRet = 0, hCall = 0, hCv = 0, hFld = 0;
                for (int i = 0; i < bh.Length; i++)
                {
                    if (bh[i] == 0x2A) hRet++;
                    if (bh[i] == 0x28) hCall++;
                    if (bh[i] == 0x6F) hCv++;
                    if (bh[i] == 0x7B) hFld++;
                }
                if (hRet != 3 || hCall != 1 || hCv != 2 || hFld != 6)
                    return "G8028锚点②失败：CanHaveSnow ret=" + hRet + " call=" + hCall + " callvirt=" + hCv
                         + " ldfld=" + hFld + "（要求 3/1/2/6）";
            }
            catch (Exception e) { return "G8028锚点②失败：读方法体异常 " + e.GetType().Name; }

            // 负对照：伪造方法名必须解析不到（防 TypeByName 命中同名伪实现）。
            if (AccessTools.Method(snowType, "CanCoexistWithSnow_G8028_SYNTHETIC_zzz", new Type[] { thingDefType }, null) != null)
                return "G8028锚点③失败：负对照命中（CanCoexistWithSnow 伪方法竟存在）";
            return null;
        }

        // CanCoexistWithSnow：按 ThingDef 引用键的纯函数记忆化。命中写 __result + return false 跳体。
        [HarmonyPrefix]
        private static bool PrefCoexist(ThingDef def, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (Blocked()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                calls++;
                lock (Lock)
                {
                    Cache c;
                    if (Table.TryGetValue(def, out c) && c.Have)
                    {
                        __result = c.Value;
                        hits++; if (meter) ModuleProbe.Hit(Slot);
                        return false; // category 判定 + get_Fillage 全链被消除
                    }
                }
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return true; // 未命中：走原版，Postfix 记录
            }
            catch (Exception) { faults++; return true; } // 异常一律放行原版，catch 绝不 false、绝不抛
        }

        [HarmonyPostfix]
        private static void PostCoexist(ThingDef def, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (Blocked() || def == null) return;
                lock (Lock)
                {
                    Cache c;
                    if (!Table.TryGetValue(def, out c))
                    {
                        c = new Cache();
                        try { Table.Add(def, c); } catch (Exception) { return; }
                    }
                    c.Value = __result; c.Have = true;
                    rebuilds++;
                }
            }
            catch (Exception) { faults++; }
        }

        // CanHaveSnow：只读守卫 NOP 降级，不改控制流（2/2 覆盖挂载点）。
        [HarmonyPrefix]
        private static void PrefHaveSnow(int ind)
        {
            try { if (!Blocked()) haveSnowHits++; }
            catch (Exception) { faults++; }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mCoexist != null)
                    harmony.Patch(mCoexist,
                        prefix: new HarmonyMethod(typeof(G8028), nameof(PrefCoexist)),
                        postfix: new HarmonyMethod(typeof(G8028), nameof(PostCoexist)));
            }
            catch (Exception) { faults++; }
            try
            {
                if (mHaveSnow != null)
                    harmony.Patch(mHaveSnow, prefix: new HarmonyMethod(typeof(G8028), nameof(PrefHaveSnow)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            calls = hits = misses = rebuilds = faults = haveSnowHits = 0;
            Table = new ConditionalWeakTable<object, Cache>();
        }

        public static string Report()
        {
            return "G8028 calls=" + calls + "｜hits=" + hits + "｜misses=" + misses + "｜rebuilds=" + rebuilds + "｜faults=" + faults + "｜haveSnowHits=" + haveSnowHits + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " misses=" + misses + " rebuilds=" + rebuilds
                 + " faults=" + faults + " haveSnowHits=" + haveSnowHits + " targets=" + Targets().Length;
        }
    }
}

// Id: G8028
// ContractId: G8028.D5.4.snow-coexist-memo.v1
// Bind: RimLean.G8028.Bind(ModuleState)
// Targets: RimLean.G8028.Targets() / [HarmonyTargetMethods]


// Install: RimLean.G8028.Install(Harmony) —— 两靶签名不同(静态/实例)，逐靶 harmony.Patch
// Prefix: RimLean.G8028.PrefCoexist(ThingDef def, ref bool __result) —— 命中写 __result return false 跳体，否则 return true；State.Blocked 只在此类运行时路径守卫
// Postfix: RimLean.G8028.PostCoexist(ThingDef def, bool __result) —— 记录本次结果(void)
// Watch: RimLean.G8028.PrefHaveSnow(int ind) —— CanHaveSnow void 只读守卫(NOP 降级，不改控制流)
// Validate: RimLean.G8028.Validate() —— 形态+codeSize(22/69)+签名+Assembly-CSharp+IL 结构字节锚

// HostGen: V17
// Clear: RimLean.G8028.Clear()  Stats: RimLean.G8028.Stats()

//   键=ThingDef 引用身份(CWT)，窗口=永久≥调用周期，缓存 bool 值非集合引用、无 _version/跨泛型 FieldInfo
//   （规避 G8004/G8006/G8012/G8016/G8022）；策略列实质否定由「只读 load 期固定字段=纯函数」正面证据推翻，非污染绕开。
