// ============================================================================
// G9097 · 降落屋顶检测改索引遍历

//   簇 VC-RH-SKYFALLER_ROOF_LINQ_SCAN · 频率 WARM_TICK

//


















//             call SoundStarter::PlayOneShot






//             call RoofCollapserImmediate::DropRoofInCells(IEnumerable<IntVec3>,Map,List<Thing>)
//   三个闭包（均在 DisplayClass57_0 内）：




//           GetEdifice(c, map) 非空且其 def.holdsRoof => false ; 其余 => true          （Where 谓词）

//   其实读其 MoveNext 得枚举顺序：z 由 minZ..maxZ 为外层、x 由 minX..maxX 为内层、y 恒 0。

//   （第一趟 DropRoofInCellPhaseOne、第二趟 DropRoofInCellPhaseTwo），两趟之间地图状态会被改动。
//

//   一次 HitRoof（屋顶命中分支）要付：3 次 CellRect::get_Cells（每次新建一个编译器迭代器对象）、
//   3 个 Func<IntVec3,bool> 委托、1 个显示类实例；Any 与 First 还对同一个 rect 各遍历一遍，
//   同一谓词被重复求值；末尾 Where 又被 DropRoofInCells 枚举两次 = 谓词再跑两遍。

//   TargetInfo 与 SoundInfo 都是值类型（与 IntVec3/CellRect 同基 System.ValueType），不产生堆分配；
//   真正的堆分配是 4 处（显示类 1 + Func 3）。
//
// ── 本模块做什么 ─────────────────────────────────────────────────────────────
//   前缀整体接管这次调用（返回 false 跳过原方法体）：用一条索引往返扫描同时得到 Any 与 First 的结果
//   （两者谓词逐条同构，First 的首个命中必然就是扫描途中的首个命中），末尾的 Where 改成同序惰性迭代器——
//   仍然「同一个序列被枚举两次、第二趟看得到第一趟改过的地图状态」，只是不再建 LINQ 迭代器与委托。
//
// ── 严格等价性 ───────────────────────────────────────────────────────────────
//   · 调用的宿主成员与原版逐条相同、次序相同：GenGrid.InBounds / GridsUtility.Roofed / GetRoof /
//     GetFirstPawn / GetEdifice / CellRect.Contains / ExpandedBy / ClipInsideMap / DropRoofInCells；
//   · 迭代顺序与 CellRect.Cells 逐格相同（z 外层、x 内层、y=0），短路语义相同；
//   · hasHitRoof 仍按原位置写 true（该字段被 ExposeData 存档、被 Tick 读取，属存档语义，一字不动）；
//   · 不碰 Rand 的种子与调用点、不改枚举顺序、不写存档、不加锁、不跨线程；
//   · 声音与塌屋顶这两个不可逆副作用放在 try 之外：中途抛异常时交给原版，不会「先做一半再重跑一遍」。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 锚点为实例方法 / 返回 void / 0 形参 / 方法体 263 字节 /
//   hasHitRoof 是实例 bool 字段 / 7 项成员引用计数 / Prefix 形参名必须逐字为 __instance。
//   任一条不成立 => 整模块不挂载（fail-closed）。前缀计算段任何异常 => return true 交还原版。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Sound;

namespace RimLean
{
    [LeanModule("G9097", "降落屋顶检测改索引遍历", 1, HostGen.V17)]
    public static class G9097
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(732)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 731;
        public const string ContractId = "G9097.Skyfaller.hitroof-indexed-scan.v1";
        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.Skyfaller::HitRoof 的当前版本实读锚点 0x0600B3C1（codeSize=263 / 82 条指令）。"
            + "改什么：降落物落地时对自身占用矩形做屋顶检测，原版用三段 LINQ（Any / First / Where）配三个捕获 this 的委托，"
            + "每次调用都新建显示类与委托对象，且同一谓词被重复求值、末尾序列还被下游枚举两次。"
            + "怎么走：一条索引往返扫描（顺序与原迭代器逐格相同）同时得出是否命中与首个命中格，"
            + "末尾改成同序惰性迭代器，保留两次枚举与两趟之间的地图状态可见性。"
            + "严格等价：调用的宿主成员与次序逐条相同，短路语义相同，hasHitRoof 仍按原位写入（存档字段不动），"
            + "不碰随机种子与枚举顺序；不可逆副作用置于计算段之外，异常时交还原版且不会重复执行。"
            + "安全阀：锚点方法体长度、实例靶极性、hasHitRoof 字段形态、七项成员引用计数、Prefix 绑定名任一条不符即不挂载；"
            + "计算段任何异常一律放行原版。";

        
        private const int AnchorIlBytes = 263;
        private const int AnchorCellsCalls = 3;
        private const int AnchorFuncCtorCalls = 3;
        private const int AnchorOccupiedRectCalls = 1;
        private const int AnchorGetRoofCalls = 1;
        private const int AnchorNullOrUndefinedCalls = 1;
        private const int AnchorPlayOneShotCalls = 1;
        private const int AnchorDropRoofCalls = 1;

        private static MethodInfo targetMethod;
        private static FieldInfo hasHitRoofField;
        // 快速写 hasHitRoof（私有实例字段）的 ref 访问器；拿不到时退回 FieldInfo.SetValue。
        private static AccessTools.FieldRef<Skyfaller, bool> hasHitRoofSetter;
        private static bool resolved;

        private static long calls, hits, earlyNoRoof, guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(Skyfaller), "HitRoof", Type.EmptyTypes);
                hasHitRoofField = AccessTools.Field(typeof(Skyfaller), "hasHitRoof");
                if (hasHitRoofField != null)
                {
                    try { hasHitRoofSetter = AccessTools.FieldRefAccess<Skyfaller, bool>(hasHitRoofField); }
                    catch (Exception e) { Probe.ReportException(Slot, "G9097", e); hasHitRoofSetter = null; }
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9097", e);
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 因此不需要、也不写 [HarmonyPatch] 目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9097).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9097 仅在宿主代际 1.7（HostGen.V17）上验证过";

            MethodBase[] targets = Targets();
            if (targets.Length != 1)
                return "G9097 原 RimWorld.Skyfaller::HitRoof() 未解析到（目标数=" + targets.Length + "）";
            MethodBase t = targets[0];
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.Skyfaller")
                return "G9097 锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null) return "G9097 锚点不是方法";
            if (mi.IsStatic)
                return "G9097 锚点应为实例方法（当前版本 mdFamily+mdVirtual），不得按静态靶绑定 __0";
            if (mi.ReturnType != typeof(void)) return "G9097 锚点返回类型异常（应为 void）";
            if (mi.GetParameters().Length != 0) return "G9097 锚点形参个数异常（应为 0）";

            byte[] il;
            try
            {
                MethodBody body = mi.GetMethodBody();
                il = body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9097", e); return "G9097 无法读取锚点 IL 方法体"; }
            if (il == null || il.Length != AnchorIlBytes)
                return "G9097 锚点方法体长度=" + (il == null ? -1 : il.Length) + "，要求" + AnchorIlBytes;

            if (hasHitRoofField == null) return "G9097 私有字段 Skyfaller.hasHitRoof 未解析到";
            if (hasHitRoofField.IsStatic) return "G9097 hasHitRoof 应为实例字段（它是存档字段，只能按实例写）";
            if (hasHitRoofField.FieldType != typeof(bool)) return "G9097 hasHitRoof 字段类型异常（应为 bool）";

            string refErr =
                CheckRefs(t, typeof(CellRect), "get_Cells", AnchorCellsCalls, "CellRect.get_Cells")
                ?? CheckRefs(t, typeof(Func<,>), ".ctor", AnchorFuncCtorCalls, "Func2..ctor")
                ?? CheckRefs(t, typeof(GenAdj), "OccupiedRect", AnchorOccupiedRectCalls, "GenAdj.OccupiedRect")
                ?? CheckRefs(t, typeof(GridsUtility), "GetRoof", AnchorGetRoofCalls, "GridsUtility.GetRoof")
                ?? CheckRefs(t, typeof(SoundDefHelper), "NullOrUndefined", AnchorNullOrUndefinedCalls, "SoundDefHelper.NullOrUndefined")
                ?? CheckRefs(t, typeof(SoundStarter), "PlayOneShot", AnchorPlayOneShotCalls, "SoundStarter.PlayOneShot")
                ?? CheckRefs(t, typeof(RoofCollapserImmediate), "DropRoofInCells", AnchorDropRoofCalls, "RoofCollapserImmediate.DropRoofInCells");
            if (refErr != null) return refErr;

            string lamErr = CheckPredicatesIdentical();
            if (lamErr != null) return lamErr;

            MethodInfo pre = typeof(G9097).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G9097 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 1 || pp[0].ParameterType != typeof(Skyfaller) || pp[0].Name != "__instance")
                return "G9097 Prefix 形参形态异常（实例靶必须用 __instance，且形参名须与绑定名逐字一致）";
            return null;
        }

        // 实例靶：必须用 __instance。返回 false 表示本前缀已完整接管原方法体。
        private static bool Prefix(Skyfaller __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            calls++;
            Map map = null;
            CellRect occupied = default(CellRect);
            CellRect clipped = default(CellRect);
            IntVec3 first = default(IntVec3);
            RoofDef roof = null;
            bool any = false;
            try
            {
                ThingDef def = __instance.def;
                if (def == null || def.skyfaller == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 原版在写 hasHitRoof 之前就返回，本处也必须什么都不做。
                if (!def.skyfaller.hitRoof) { hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

                map = __instance.Map;
                occupied = GenAdj.OccupiedRect(__instance);
                SetHasHitRoof(__instance); // 与原版同位：占用矩形之后、判定之前

                // 原版 Any 与 First 用逐条同构的谓词；一趟扫描即同时得到两者结果（短路语义相同）。
                for (int z = occupied.minZ; z <= occupied.maxZ && !any; z++)
                {
                    for (int x = occupied.minX; x <= occupied.maxX; x++)
                    {
                        IntVec3 c = new IntVec3(x, 0, z);
                        if (GenGrid.InBounds(c, map) && GridsUtility.Roofed(c, map))
                        {
                            any = true;
                            first = c;
                            break;
                        }
                    }
                }
                if (any)
                {
                    roof = GridsUtility.GetRoof(first, map);
                    // 原版：ExpandedBy(minimalRoofDestruction == 0 ? 1 : 0)，再 ClipInsideMap
                    clipped = occupied.ExpandedBy(def.skyfaller.minimalRoofDestruction ? 0 : 1).ClipInsideMap(map);
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9097", e);
                guardedFallbacks++;
                return true; // 计算段异常：交还原版（原版会做同样的事，含同样的异常）
            }

            if (!any) { earlyNoRoof++; hits++; if (meter) ModuleProbe.Hit(Slot); return false; }

            // 以下为不可逆副作用段，刻意不包 try：若在此抛异常，必须与原版一致地向外抛，
            // 而不是吞掉后返回 true 让原版把声音/塌屋顶再做一遍。
            if (!SoundDefHelper.NullOrUndefined(roof.soundPunchThrough))
                SoundStarter.PlayOneShot(roof.soundPunchThrough, new TargetInfo(__instance.Position, map, false));
            RoofCollapserImmediate.DropRoofInCells(FilterCells(clipped, occupied, map), map, null);
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        // Where 谓词的等价惰性实现：逐格顺序与 CellRect.Cells 相同（z 外层、x 内层、y=0），
        // 且每次取枚举器都从头再走一遍 —— 下游 DropRoofInCells 会枚举两次，第二趟必须看到
        // 第一趟改过的地图状态，所以这里只能保持惰性，绝不预先物化成列表。
        private static IEnumerable<IntVec3> FilterCells(CellRect rect, CellRect occupied, Map map)
        {
            for (int z = rect.minZ; z <= rect.maxZ; z++)
            {
                for (int x = rect.minX; x <= rect.maxX; x++)
                {
                    IntVec3 c = new IntVec3(x, 0, z);
                    if (!GenGrid.InBounds(c, map)) continue;
                    if (!occupied.Contains(c))
                    {
                        if (GridsUtility.GetFirstPawn(c, map) != null) continue;
                        Building edifice = GridsUtility.GetEdifice(c, map);
                        if (edifice != null && edifice.def.holdsRoof) continue;
                    }
                    yield return c;
                }
            }
        }

        // Any 与 First 用的是逐条同构的谓词（本模块把两者合并成一趟扫描的唯一前提）。
        // 这里逐字节比对两个闭包方法体：不相等即前提失效，整模块不挂载。
        private static string CheckPredicatesIdentical()
        {
            MethodInfo anyPred = null;
            MethodInfo firstPred = null;
            try
            {
                Type[] nested = typeof(Skyfaller).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < nested.Length; i++)
                {
                    MethodInfo[] ms = nested[i].GetMethods(BindingFlags.Instance | BindingFlags.Static
                        | BindingFlags.Public | BindingFlags.NonPublic);
                    for (int j = 0; j < ms.Length; j++)
                    {
                        if (ms[j].Name == "<HitRoof>b__0") anyPred = ms[j];
                        else if (ms[j].Name == "<HitRoof>b__1") firstPred = ms[j];
                    }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9097", e); return "G9097 闭包方法定位异常"; }
            if (anyPred == null || firstPred == null)
                return "G9097 未定位到 HitRoof 的两个闭包谓词（<HitRoof>b__0 / <HitRoof>b__1）";
            byte[] a = IlBytes(anyPred);
            byte[] b = IlBytes(firstPred);
            if (a == null || b == null || a.Length != b.Length)
                return "G9097 两个闭包谓词方法体长度不一致（合并扫描前提失效）";
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return "G9097 两个闭包谓词方法体第 " + i + " 字节不一致（合并扫描前提失效）";
            return null;
        }

        private static void SetHasHitRoof(Skyfaller sf)
        {
            if (hasHitRoofSetter != null) { hasHitRoofSetter(sf) = true; return; }
            if (hasHitRoofField != null) hasHitRoofField.SetValue(sf, true);
        }

        public static void Clear() { calls = hits = earlyNoRoof = guardedFallbacks = 0; }

        public static string Report()
        {
            return "G9097 进入=" + calls + "｜接管=" + hits + "｜无屋顶早退=" + earlyNoRoof + "｜异常回落=" + guardedFallbacks;
        }

        private static string CheckRefs(MethodBase host, Type owner, string member, int expected, string tag)
        {
            int n = CountRefs(host, owner, member);
            if (n == expected) return null;
            return "G9097 锚点成员引用数漂移：" + tag + "=" + n + "，要求" + expected;
        }

        /// <summary>统计方法体内解析到 (owner, member) 的 token 数。
        
        private static int CountRefs(MethodBase host, Type owner, string member)
    {
        if (host == null || owner == null) return -1;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(host, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return -1;
            Type[] typeArgs = null;
            if (host.DeclaringType != null && host.DeclaringType.IsGenericType) typeArgs = host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = host as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        int n = 0;
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73 && ins.OpCode != 0x7B && ins.OpCode != 0x7C && ins.OpCode != 0x7D && ins.OpCode != 0x7E && ins.OpCode != 0x7F && ins.OpCode != 0x80) continue;
            MemberInfo m; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out m, out resolveError)) continue;
if (m == null || m.Name != member) continue;
                Type dt = m.DeclaringType;
                if (dt == null) continue;
                if (dt == owner) { n++; continue; }
                if (dt.IsGenericType && dt.GetGenericTypeDefinition() == owner) n++;
        }
        return n;
    }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9097", e); return null; }
        }
    }
}
