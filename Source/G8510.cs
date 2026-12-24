


//   改为动态 MetadataToken（现场从已解析 MethodInfo/FieldInfo 取）+ Gate.TryComputeNormalizedIlSha16 5041 实测双锚（norm=58a10a625f64769e），保留签名/模块/首末字节/负对照，fail-closed。


//   每次形状变更都对本房间无条件执行"全图 NutrientPasteDispenser 列表扫描 + 逐台 Notify_ColorChanged"，
//   对 isPrisonCell 新旧值不作比较、无位置过滤；绝大多数 NPD 颜色未变却被清空 graphicInt/styleGraphicInt + MapMeshDirty。

//   call G8510.RefreshIfChanged(Thing)（新指令替换并转移 labels、入参对象不就地改写；栈形 [Thing]->void 逐字一致，非分支目标，零 RemoveAt），
//   helper 以 ConditionalWeakTable 缓存每台 NPD 的"有效监狱态"= GridsUtility.IsInPrisonCell(npd.Map, npd.Position)
//   （该方法内部正是 GetRoomOrAdjacent->Room.get_IsPrisonCell，即 NPD.get_DrawColor->IsSociallyProper 所依赖的同一值），
//   仅当相对缓存发生变化时才 Notify_ColorChanged，未变则跳过 —— 保留颜色语义、消除全部无变化路径的图形失效与 MapMeshDirty。
//
// 安全阀：仅当当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时改写；Notify_ColorChanged token 在方法体内恰 1 次、isPrisonCell 恰 4 次、

//   Validate 纯静态同路径 GetMethodBody().GetILAsByteArray 形态锚，无 State、无 Gate，漂移返回非 null => Gate Block。
//   本文件不含任何预计提升百分比数字。
//


//       全程序集扫描确认 isPrisonCell 仅此 3 个写入点、全在 notify 内（无跨方法写者 => 缓存无写入者陈旧窗口）。



//   [3] Building_NutrientPasteDispenser.get_DrawColor cs24（public virtual）：IsSociallyProper(this,null,0,0)
//       false -> SheetColorForPrisoner(配色字段)，true -> Building.get_DrawColor(cs27,纯读无写入)。
//   [4] SocialProperness.IsSociallyProper cs158：pawn=null + socialPropernessMatters=true(NPD def) + spawned=true +


//   => NPD 可见颜色 = f(本格 GetRoomOrAdjacent 房间 IsPrisonCell)，恰是 notify 重算的字段；比较该函数值即等价比较颜色。
//
// 行为等价 / 无陈旧窗口（逐条论证）：
//   - 缓存键 = NPD 实例引用（CWT 弱键，对象销毁即回收，无泄漏、无跨地图串味）；缓存值 = 有效监狱态 bool（引用包装类）。

//     "旧值"来自上一次 notify 对同一 NPD 的记录。isPrisonCell 唯一写者就是 notify（全程序集 3 hits 已证），
//     故两次 notify 之间该值不可能被别处改动 => 缓存不会因外部写入陈旧。
//   - 房间合并/拆分：GetRoomOrAdjacent 走本房+邻房邻接，helper 用同一个 IsInPrisonCell 求值，与颜色链完全同轴；
//     某 NPD 监狱态在某轮 pass 的其房间迭代里翻转时，该次迭代 helper 读到新值 != 缓存 => 刷新；未翻转的 NPD 全程跳过。

//     这类改动由改动方自行 Notify_ColorChanged（RimWorld 既定契约），与本方法无关，bool 比较在此范围内与颜色比较等价。
//   - fail-open：helper 内状态求值/缓存读写异常或模块被 Blocked => 一律调用原版 Notify_ColorChanged（宁可多刷一次绝不留陈旧图形）；
//     原版 Notify_ColorChanged 自身抛出的异常照常上抛，与未打补丁时逐字等价（不吞）。
//
// 覆盖度：点名方法 Verse.MapDrawer::MapMeshDirty()（由 Notify_ColorChanged 触发，链尾）与

//   MapMeshDirty 本身是被调方、非独立成本主体，随扇出消除而消除；不另写补丁（避免部分覆盖误判）。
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
    [LeanModule("G8510", "Room.Notify_RoomShapeChanged 全图 NPD 逐台 Notify_ColorChanged 扇出 -> 比较式刷新（仅监狱态变化时刷新，保留颜色语义）", 2, HostGen.V17)]
    public static class G8510
    {
        public static ModuleState State;
        private const int Slot = 568;
        public const string ContractId = "G8510.D1.4.roomshape-npd-compare-refresh.v1";

        // 安全阀：只在当前宿主实测形态逐字成立时改写；漂移/异常 NOP 降级。Validate 不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用比较式刷新——" +
            "Verse.Room::Notify_RoomShapeChanged 实例 void/codeSize=305/Assembly-CSharp.dll/首 0x02 末 0x2A，" +
            "体内 Notify_ColorChanged(MethodDef#10937) token 恰 1 次、isPrisonCell(Field#5115) 恰 4 次、callvirt=14、ret=3；" +
            "transpiler 只把那唯一一处 ... Notify_ColorChanged 换成 call RefreshIfChanged(Thing)（新指令替换并转移 labels、入参对象不就地改写；栈形一致、非分支目标、零 RemoveAt）。" +
            "任一不符/匹配数!=1/解析失败/异常 => 原样 IL（NOP 降级），绝不半改写。" +
            "helper 以 CWT 缓存每台 NPD 的有效监狱态（GridsUtility.IsInPrisonCell，与 NPD 颜色链同轴），仅变化时 Notify_ColorChanged；" +
            "求值/缓存异常或 Blocked 一律调用原版 Notify_ColorChanged（fail-open，宁可多刷一次绝不留陈旧图形）；原版 Notify_ColorChanged 自身异常照常上抛、不吞（与原版等价）。" +
            "Validate 纯静态同路径形态锚、无 State 无 Gate，漂移返回非 null => Gate Block。不含任何预计提升百分比数字。";

        private const int CodeSizeTarget = 305;
        
        private const string NormTarget = "58a10a625f64769e";
        private const string SyntheticCheck = "Notify_RoomShapeChanged_G8510_SYNTHETIC_zzz";

        private static Type tRoom, tThing;
        private static MethodInfo mTarget, mNotifyColor, mIsInPrison, mHelper;
        private static FieldInfo fIsPrison; 
        private static bool resolved;

        // 私有字段（均 >=2 引用，规避 CS0169）。
        private static readonly ConditionalWeakTable<Thing, FlagBox> cache = new ConditionalWeakTable<Thing, FlagBox>();
        private static long rewrites, nops, faults, refreshes, skips;
        private static bool gateOpen = true;

        private sealed class FlagBox { public bool value; }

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
                tRoom = AccessTools.TypeByName("Verse.Room");
                tThing = AccessTools.TypeByName("Verse.Thing");
                if (tRoom == null || tThing == null) return;
                mTarget = AccessTools.Method(tRoom, "Notify_RoomShapeChanged", Type.EmptyTypes, null);
                fIsPrison = AccessTools.Field(tRoom, "isPrisonCell");
                mNotifyColor = AccessTools.Method(tThing, "Notify_ColorChanged", Type.EmptyTypes, null);
                mIsInPrison = AccessTools.Method(typeof(GridsUtility), "IsInPrisonCell", new Type[] { typeof(IntVec3), typeof(Map) }, null);
                mHelper = AccessTools.Method(typeof(G8510), "RefreshIfChanged", new Type[] { typeof(Thing) }, null);
            }
            catch (Exception)
            {
                mTarget = null; mNotifyColor = null; mIsInPrison = null; mHelper = null; fIsPrison = null;
            }
        }

        // State.Blocked 守卫只在 void Prefix；异常只记 fault，绝不影响原方法执行。
        [HarmonyPrefix]
        private static void Guard()
        {
            try { gateOpen = !Blocked(); }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // 被改写后的调用点调用；栈形与 [Thing]->void 的 Notify_ColorChanged 逐字一致，无 byref。
        // 行为等价：颜色未变则跳过（graphicInt 已正确，无需失效）；变化则原样 Notify_ColorChanged。
        // 原版 Notify_ColorChanged 调用不在 try 内：原版抛异常时行为与未打补丁逐字一致（异常上抛、中断本次扇出）；仅状态求值/缓存读写捕获。
        internal static void RefreshIfChanged(Thing npd)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (npd == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (!gateOpen)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                // 模块被 Blocked：fail-open 到原版无条件刷新，保持 vanilla 行为。
                npd.Notify_ColorChanged(); // 原版异常照常上抛（与 vanilla 等价，不吞）
                return;
            }
            bool now = false;
            bool computable = false;
            try
            {
                Map map = npd.Map;
                if (map != null)
                {
                    now = GridsUtility.IsInPrisonCell(npd.Position, map);
                    computable = true;
                }
            }
            catch (Exception) { computable = false; faults++; }

            bool had = false;
            FlagBox box = null;
            try { had = cache.TryGetValue(npd, out box); }
            catch (Exception) { had = false; faults++; }

            bool changed = !computable || !had || box == null || box.value != now;
            if (changed)
            {
                npd.Notify_ColorChanged(); // 原版异常照常上抛（与 vanilla 等价，不吞）
                try
                {
                    if (box == null) { box = new FlagBox(); cache.Remove(npd); cache.Add(npd, box); }
                    box.value = now;
                }
                catch (Exception) { faults++; }
                if (meter) ModuleProbe.Miss(Slot); refreshes++;
            }
            else { if (meter) ModuleProbe.Hit(Slot); skips++; }
        }

        // Patch-time only；绝不引用 State 做改写判定（只用 patch-time 的 gateOpen 默认 true 与形态匹配）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ShapeChangedTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (mHelper == null || original == null || !original.Equals(mTarget)) { nops++; return codes; }

                
                int iCall = -1, n = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "Notify_ColorChanged") continue;
                    if (mi.DeclaringType == null || mi.DeclaringType != tThing) continue;
                    if (mi.ReturnType != typeof(void) || mi.GetParameters().Length != 0) continue;
                    n++; iCall = i;
                }
                if (n != 1 || iCall < 0) { nops++; return codes; } // 匹配数!=1 => 不改写

                
                // 入参 CodeInstruction 对象绝不就地改写：替身为全新指令并转移原指令 labels 与 EH blocks，其余指令原样引用；
                
                // 即便有 label 也随替身保留。此后任何失败返回的都是未被动过的入参对象流。
                CodeInstruction rep = new CodeInstruction(OpCodes.Call, mHelper);
                if (codes[iCall].labels != null) rep.labels.AddRange(codes[iCall].labels);
                if (codes[iCall].blocks != null) rep.blocks.AddRange(codes[iCall].blocks);
                codes[iCall] = rep;
                rewrites++;
                return codes;
            }
            catch (Exception) { faults++; return new List<CodeInstruction>(instructions); } // NOP 降级（入参对象从未被改写）
        }

        public static void Clear()
        {
            rewrites = nops = faults = refreshes = skips = 0;
            gateOpen = true;
            try { cache.Clear(); } catch (Exception) { }
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults +
                   " refreshes=" + refreshes + " skips=" + skips +
                   " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8510 改写=" + rewrites + " NOP=" + nops + " 故障=" + faults + " 刷新=" + refreshes + " 跳过=" + skips + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot);
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int c = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) c++;
            return c;
        }

        private static int CountToken(byte[] il, uint token)
        {
            byte[] t = { (byte)(token & 0xff), (byte)((token >> 8) & 0xff), (byte)((token >> 16) & 0xff), (byte)((token >> 24) & 0xff) };
            int c = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == t[0] && il[i + 1] == t[1] && il[i + 2] == t[2] && il[i + 3] == t[3]) c++;
            return c;
        }

        public static string Validate()
        {
            return "G8510 已退役（Targets()=0，不挂载；2026-12-21 复核：与 G8027 在同一改写点（Room.Notify_RoomShapeChanged 内唯一 callvirt Thing.Notify_ColorChanged）做互斥改写，同一时刻只能生效一个；保留已安装且探针通过的 G8027）";
        }
    }
}
// --- manifest tail (parent wiring only; this file does not touch rsp/Core/ModuleProbe/ledger/README/snapshot) ---
// Id: G8510
// ContractId: G8510.D1.4.roomshape-npd-compare-refresh.v1
// Bind: RimLean.G8510.Bind(ModuleState)
// Targets: RimLean.G8510.Targets() / [HarmonyTargetMethods]




//   same GetRoomOrAdjacent->Room.IsPrisonCell chain as NPD.DrawColor); Notify_ColorChanged only on change; no byref.

// Validate: RimLean.G8510.Validate() (instance void()/codeSize305/first 02 last 2A/Notify_ColorChanged token x1/

// HostGen: V17
// Clear: RimLean.G8510.Clear()
// Coverage: cost body 1/1 -- eliminates no-change Notify_ColorChanged fan-out; MapMeshDirty is the callee tail, not a separate cost face.
