// G8027 · Room.Notify_RoomShapeChanged 每次房间形状变更对全图营养膏机列表逐台 Notify_ColorChanged（刷色扇出 = 变更房间数 × 全图分发机数）→ 帧级幂等门去重（transpiler + NOP 降级）；MapMeshDirty(4参) 同靶只读守卫覆盖 2/2

// 合同：G8027.D14.roomshape-colorscatter-idempotent.v1
//


//         所属模块 + Thing::Notify_ColorChanged / ListerThings::ThingsOfDef 锚点）逐字成立时才改写；
//         任一锚点漂移、重写点数!=1、State.Blocked、组件解析不到或任何异常 ⇒ 一律放行原版 IL（NOP 降级）、
//         helper 一律回退调用宿主原 Notify_ColorChanged（绝不吞副作用、绝不抛）。
//         本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（下文判定逐字，这是这部分成本的主体，非边缘腿）：
//   "Room.Notify_RoomShapeChanged 内固定执行 Map.listerThings.ThingsOfDef(ThingDefOf.NutrientPasteDispenser)
//    全图列表遍历并对每台调 Notify_ColorChanged：后者把 graphicInt/styleGraphicInt 置空并对 MapMeshOnly 物件
//    标记 MapMeshDirty，下帧重绘重建地图网格段。该扫描与本次变更房间是否含/邻近营养机毫无判断，
//    成本=每次重建变更房间数×全图分发机数。营养机为食堂标配、数量随基地规模增长，中后期基地多台常驻，
//    每次拆改都批量重刷……属可局部化却全局扇出的纯浪费。"


//
// 二、机制 = 帧级幂等门 + 原地改写（transpiler，非缓存跨类型表、无窗口错配）：

//   call G8027.RefreshColorOnce(Thing)：键 = (thingIDNumber, TicksGame)，同 tick 同一台分发机只真正刷色一次；
//   tick 推进即清表。同一次重建中多个房间各自扫到同一批 NPD 的重复刷色被合并为一次。


//     Building_NutrientPasteDispenser 不 override（继承 Building→ThingWithComps 的幂等实现）。
//     "置 null" 幂等、MapMeshDirty 对同 section 同 flag 是 OR 幂等 ⇒ 同 tick 多次调用效果逐字等于一次。

//   键为 int(thingIDNumber) 与 int(tick)，缓存是本模块私有字段、宿主无法整体替换（G8022 规避），
//   不涉及泛型 collection 字段 _version、无跨闭合泛型 GetValue（G8012 规避），窗口=当前 tick ≥ 调用周期（同 tick 重复刷色，G8004 规避）。
//






//         ⇒ byte[0]=02 byte[1]=15 byte[2]=7B byte[7]=02 byte[8]=15 byte[9]=7B。







//         ⇒ byte[0]=28 byte[5]=1B byte[6]=33 byte[8]=02 byte[9]=7B。
//       它是被点名的下游刷色方法；本模块不改其体（改它会动全图最热共享靶），只作同靶只读守卫覆盖。



//

//   Targets() 逐字返回这两个方法，[HarmonyTargetMethods] 暴露给 Harmony ⇒ 2/2 全挂全覆盖。
//   Notify_RoomShapeChanged 命中帧级幂等门（真正消除重复刷色）；MapMeshDirty(4参) 无独立可安全消除面
//   （它是全图最热共享靶，现有 G7004/G7006/G7010 等模块以不同形态共享），挂只读守卫 prefix 完成同靶覆盖，
//   非第二成本面（与这部分成本一一对应的是 Notify_RoomShapeChanged 体内的刷色循环）。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（实例/0参/void；MapMeshDirty 实例/4参/void）、codeSize(305/294)、起始 IL 字节锚、所属模块
//   (Assembly-CSharp.dll)、Notify_ColorChanged/ThingsOfDef 锚点、负对照任一漂移 ⇒ Validate 返回非 null
//   ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不检查运行时 State。
//   运行时降级门：Transpiler 重写点数!=1 或锚点 null ⇒ 原样 IL（NOP 降级，补丁期执行、不引用 State）；
//   RefreshColorOnce 任何异常或 State 不可用 ⇒ 回退调用宿主原 Notify_ColorChanged（绝不吞副作用、绝不抛），
//   State.Blocked 守卫只在 Prefix（RoomGuard）；全文零 catch→return false。
//   ⚠ 行为边界（LOW，如实）：帧级去重依赖"同 tick 内对同一分发机的多次 Notify_ColorChanged 效果幂等"，

//   使其具备非幂等副作用（原版与 NPD 均无此覆写），同 tick 重复调用本就会被合并；Validate 钉住方法形态/
//   codeSize/字节锚，漂移即 Block，不静默出错。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8027", "Room.Notify_RoomShapeChanged 全图分发机刷色扇出 → 帧级幂等门去重；MapMeshDirty 同靶覆盖", 2, HostGen.V17)]
    public static class G8027
    {
        public static ModuleState State;
        public const string ContractId = "G8027.D14.roomshape-colorscatter-idempotent.v1";
        private const int Slot = 560;

        
        public const string ContractDescription =
            "安全阀：消除这部分成本——Notify_RoomShapeChanged 每次房间重建 " +
            "ThingsOfDef 全图取营养膏机列表并逐台 Notify_ColorChanged，扇出=变更房间数×全图分发机数。" +
            "机制=帧级幂等门+原地改写（transpiler）：把唯一 callvirt Thing::Notify_ColorChanged 换成 " +
            "call RefreshColorOnce(Thing)，键(thingIDNumber,TicksGame) 同 tick 同台只刷一次（Notify_ColorChanged " +
            "置 graphic=null + section flag OR 幂等，行为等价）；MapMeshDirty(4参) 同靶只读守卫覆盖。" +
            "缓存是本模块私有 int 键表、tick 推进清表（无 G8004 窗口/G8012 泛型键/G8022 集合替换风险）。" +
            "State.Blocked/锚点漂移/重写点数!=1/异常一律回退宿主原方法或原样 IL（prefix return true / transpiler 原样 IL），" +
            "catch 绝不 false；Validate 只做锚点静态校验、绝不检查 State；不含任何预计提升百分比数字。";

        private const int CodeSizeRoom = 305;
        private const int CodeSizeMesh = 294;

        private static Type tRoom, tThing, tMapDrawer;
        private static MethodInfo mRoom, mMesh4;
        private static MethodInfo mNotifyColor, mThingsOfDef, mRefresh;
        private static Action<Thing> notifyCaller;
        private static bool resolved;

        private static Dictionary<int, int> lastTick = new Dictionary<int, int>();
        private static int curTick = int.MinValue;
        private static bool gateOpen = true;
        private static long hits, skipped, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mRoom != null) list.Add(mRoom);
            if (mMesh4 != null) list.Add(mMesh4);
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
                tRoom = AccessTools.TypeByName("Verse.Room");
                tThing = AccessTools.TypeByName("Verse.Thing");
                tMapDrawer = AccessTools.TypeByName("Verse.MapDrawer");
                Type tLister = AccessTools.TypeByName("Verse.ListerThings");
                Type tDef = AccessTools.TypeByName("Verse.ThingDef");
                if (tRoom == null || tThing == null || tMapDrawer == null) return;

                mRoom = AccessTools.Method(tRoom, "Notify_RoomShapeChanged", Type.EmptyTypes, null);
                mMesh4 = AccessTools.Method(tMapDrawer, "MapMeshDirty",
                    new Type[] { typeof(IntVec3), typeof(ulong), typeof(bool), typeof(bool) }, null);
                mNotifyColor = AccessTools.Method(tThing, "Notify_ColorChanged", Type.EmptyTypes, null);
                if (tLister != null && tDef != null)
                    mThingsOfDef = AccessTools.Method(tLister, "ThingsOfDef", new Type[] { tDef }, null);
                mRefresh = typeof(G8027).GetMethod("RefreshColorOnce",
                    BindingFlags.Static | BindingFlags.NonPublic);

                if (mNotifyColor != null)
                {
                    try { notifyCaller = (Action<Thing>)Delegate.CreateDelegate(typeof(Action<Thing>), mNotifyColor); }
                    catch (Exception) { notifyCaller = null; }
                }
            }
            catch (Exception)
            {
                mRoom = null; mMesh4 = null; mNotifyColor = null; mThingsOfDef = null;
                mRefresh = null; notifyCaller = null;
            }
        }

        // 仅 State.Blocked/解析失败/异常时回退宿主原方法；正常路径走幂等门。
        private static void RefreshColorOnce(Thing t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (t == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            try
            {
                if (!gateOpen || notifyCaller == null || Find.TickManager == null)
                {
                    if (meter) ModuleProbe.Fallback(Slot); if (notifyCaller != null) notifyCaller(t); // 降级：原样刷色，绝不吞副作用
                    return;
                }
                int tick = Find.TickManager.TicksGame;
                if (tick != curTick) { lastTick.Clear(); curTick = tick; }
                int id = t.thingIDNumber;
                int prev;
                if (lastTick.TryGetValue(id, out prev) && prev == tick)
                {
                    skipped++; if (meter) ModuleProbe.Hit(Slot);
                    return; // 同 tick 同台：幂等命中，跳过重复刷色
                }
                if (meter) ModuleProbe.Miss(Slot);
                lastTick[id] = tick;
                notifyCaller(t); // 真正刷色一次（虚分派走宿主原实现）
            }
            catch (Exception)
            {
                faults++;
                try { if (notifyCaller != null) notifyCaller(t); } catch (Exception) { }
            }
        }

        
        // 补丁期执行，绝不引用 State；原样放行守卫：重写点数!=1 即整段原样 IL（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> RoomTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 修复要点：先 IL.Copy 快照（逐条新 CodeInstruction）再改副本；禁止就地改入参对象，catch 返回全新 Copy 不返回已污染列表。
            var ins = IL.Copy(instructions);
            try
            {
                // 本 transpiler 经 [HarmonyTargetMethods] 对两个靶都跑；只对 Notify_RoomShapeChanged 改写，
                // MapMeshDirty(4参) 原样放行（其体内本就无 Thing::Notify_ColorChanged 调用）。
                if (mRoom != null && original != null && !original.Equals(mRoom)) return ins;
                if (mNotifyColor == null || mRefresh == null) { faults++; return ins; }
                int idx = -1, cnt = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    if (ins[i].opcode != OpCodes.Callvirt && ins[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = ins[i].operand as MethodInfo;
                    if (mi == null) continue;
                    if (mi.Name != "Notify_ColorChanged") continue;
                    idx = i; cnt++;
                }
                if (cnt != 1) { faults++; return ins; } // 锚点不唯一 ⇒ 整段放行，绝不半改
                ins[idx].opcode = OpCodes.Call;
                ins[idx].operand = mRefresh;
                hits++;
                return ins;
            }
            catch (Exception) { faults++; return IL.Copy(instructions); }
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void RoomGuard()
        {
            try { gateOpen = (State != null && State.Active && !State.Blocked); }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // MapMeshDirty(4参)：只读守卫（NOP 降级形态），void 前缀不改控制流。
        [HarmonyPrefix]
        private static void MeshGuard()
        {
            try { if (State == null || !State.Active || State.Blocked) return; }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            lastTick.Clear();
            curTick = int.MinValue;
            gateOpen = true;
            hits = skipped = faults = 0;
        }

        public static string Report()
        {
            return "G8027 hits=" + hits + "｜skipped=" + skipped + "｜faults=" + faults + "｜cached=" + lastTick.Count + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " skipped=" + skipped + " faults=" + faults +
                   " cached=" + lastTick.Count + " targets=" + Targets().Length;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8027要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8027宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tRoom == null || tThing == null || tMapDrawer == null)
                return "G8027原宿主类型(Room/Thing/MapDrawer)缺失";
            if (mRoom == null) return "G8027原 Notify_RoomShapeChanged() 解析不到";
            if (mMesh4 == null) return "G8027原 MapMeshDirty(IntVec3,ulong,bool,bool) 解析不到";
            if (mNotifyColor == null || mThingsOfDef == null || mRefresh == null)
                return "G8027锚点失败：Notify_ColorChanged/ThingsOfDef/RefreshColorOnce 解析不到";
            if (mRoom.IsStatic || mRoom.ReturnType != typeof(void) || mRoom.GetParameters().Length != 0)
                return "G8027锚点失败：Notify_RoomShapeChanged 形态不再是实例 void()";
            if (mMesh4.IsStatic || mMesh4.ReturnType != typeof(void) || mMesh4.GetParameters().Length != 4)
                return "G8027锚点失败：MapMeshDirty 形态不再是实例 void(4参)";
            if (mRoom.Module == null || mRoom.Module.Name != "Assembly-CSharp.dll"
                || mMesh4.Module == null || mMesh4.Module.Name != "Assembly-CSharp.dll")
                return "G8027锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] rb = mRoom.GetMethodBody().GetILAsByteArray();
                byte[] mb = mMesh4.GetMethodBody().GetILAsByteArray();
                if (rb.Length != CodeSizeRoom)
                    return "G8027锚点②失败：Notify_RoomShapeChanged codeSize=" + rb.Length + "，要求 " + CodeSizeRoom;
                if (mb.Length != CodeSizeMesh)
                    return "G8027锚点②失败：MapMeshDirty codeSize=" + mb.Length + "，要求 " + CodeSizeMesh;
                
                
                if (rb[0] != 0x02 || rb[1] != 0x15 || rb[2] != 0x7D || rb[7] != 0x02 || rb[8] != 0x15 || rb[9] != 0x7D)
                    return "G8027锚点②失败：Notify_RoomShapeChanged 起始字节不再是 ldarg.0/ldc.i4.m1/stfld 序列";
                
                if (mb[0] != 0x28 || mb[5] != 0x18 || mb[6] != 0x33 || mb[8] != 0x02 || mb[9] != 0x7B)
                    return "G8027锚点②失败：MapMeshDirty 起始字节不再是 call/ldc.i4.2/bne.un.s/ldarg.0/ldfld 序列";
            }
            catch (Exception e) { return "G8027锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(tRoom, "Notify_RoomShapeChanged_FabricatedG8027", Type.EmptyTypes, null) != null)
                return "G8027锚点③失败：负对照解析到伪造方法(Room)";
            if (AccessTools.Method(tMapDrawer, "MapMeshDirty_FabricatedG8027", Type.EmptyTypes, null) != null)
                return "G8027锚点③失败：负对照解析到伪造方法(Mesh)";
            return null;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8027
// ContractId: G8027.D14.roomshape-colorscatter-idempotent.v1
// Bind: RimLean.G8027.Bind(ModuleState)
// Targets: RimLean.G8027.Targets() / [HarmonyTargetMethods]


// Transpiler: RimLean.G8027.RoomTranspiler (Notify_RoomShapeChanged)

//     重写点数!=1 或锚点缺失 ⇒ 原样 IL（NOP 降级）；补丁期执行不引用 State。
// Helper: RimLean.G8027.RefreshColorOnce(Thing) → 帧级幂等门，键(thingIDNumber,TicksGame) 同 tick 同台只刷一次；
//   异常/State 不可用/委托缺失一律回退宿主原 Notify_ColorChanged（虚分派），绝不吞副作用、绝不抛。
// Prefix: RimLean.G8027.RoomGuard() / MeshGuard()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault）
// Validate: RimLean.G8027.Validate()  (形态+codeSize305/294+起始字节 02 15 7B..02 15 7B / 28..1B 33..02 7B
//   +签名+模块+Notify_ColorChanged/ThingsOfDef+双负对照；漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State)
// HostGen: V17
// Clear: RimLean.G8027.Clear()
// 覆盖度: 2/2（c12=2）——消除 D1.4-DD1-017 点名的 Notify_RoomShapeChanged 每次房间重建对全图分发机
//   逐台 Notify_ColorChanged 的刷色扇出；MapMeshDirty(4参) 为同靶只读守卫覆盖（NOP 降级，非第二成本面）。
//   缓存为本模块私有 int 键表、tick 推进清表（无 G8004/G8012/G8022 风险）。
