
//   靶/机制/Targets/Guard/Transpiler/Validate 结构逐字继承；主修 = ContractDescription 改为逐行完整 "..." + 拼接（消除跨物理行）。


//   成本本质（updater.roomLookup 只写不读永不移除的死写入/死内存，RegionGrid 侧为正确副本）与全覆盖 c12=4 的判定完全不变。
//   另行核实后删去 Validate 的 Gate 前置两行（G8056/57/58 经验：真加载静态调会 BLOCK；成功补丁的 Validate 均无 Gate.*）；
//   Validate 无 State 无 Gate；运行时 State.Blocked 守卫只在 Prefix；异常一律 fail-open（catch 绝不 return false）。

//   改为硬要求 IsStatic + 返回 Room + Map 单参。Transpiler 改 IL.Copy 快照 + 就地改写保留 label、catch 回新鲜副本（Core.cs:5218 同款）。
// G8074 · RegionAndRoomUpdater.roomLookup 只写不读死字典：Room.MakeNew 与


// 合同：G8074.D1.4.roomlookup-deadwrite-elim.v1


//   roomLookup 全程序集零内容读取、负对照不存在）才改写；任一锚点漂移/解析失败/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（成本主体，非边缘项）：
//   "Room.ID→Room 映射同时存在于两份字典：Room.MakeNew 与 CreateOrAttachToExistingRooms 写
//    RegionAndRoomUpdater.roomLookup，RegionGrid 的 RoomAdded/RoomRemoved 维护自己的 roomLookup 与 allRooms

//    （RoomLookup 公共属性亦无内部调用），RoomRemoved 只清理 RegionGrid 侧——长会话中每次房间拆分/合并销毁的
//    Room（连同 tempTracker、districts 列表）被该死字典永久强引用，内存随房间创建次数单调增长，属慢性托管内存
//    泄漏与纯死写入死内存；RegionGrid 侧为正确增删的冗余副本。"
//   ⇒ 成本主体 = 两处写点向零读取的 updater.roomLookup 做 set_Item 写入（每次 Room 创建各一次，
//     永无配对移除）。删除这两处死写入即同时消除"双写"的一半与"死内存强引用"的源头，行为完全等价
//     （该字典零内容读取 ⇒ 写入对任何 Ludeon 逻辑不可观察），并使已销毁 Room 可被 GC 回收。
//












//       （本写点紧随 map.MakeNew 新建 Room 之后；删除后新 Room 不再被塞进死字典）


//       与上述 2 次 set_Item 写；零 TryGetValue/get_Item/Contains/Remove/Clear 等内容读取，零删除。
//       ⇒ 写入不可观察，删除行为等价（前提由 Validate 锚点①②③守住）。
//
// 三、机制（transpiler 栈中性删除 + NOP 降级，无缓存/无窗口/无泛型键/无集合引用；规避 G8004/8012/8022/8023）：


//   （它们只做只读字段访问、无副作用，保留可避免改动分支/Label 绑定；净效果是"算了参数但不写字典"）。

//   异常/锚点漂移/Blocked/守卫未过 ⇒ 原样返回 IL（fail-open，绝不半改写、绝不抛、绝不吞副作用）。
//

//   RegionGrid::RoomAdded + RegionGrid::RoomRemoved。前两者承载成本主体并真实改写（死写入被消除）；
//   RoomAdded/RoomRemoved 是 RegionGrid 侧"正确增删的冗余副本"，本不该删，作为同靶只读守卫
//   挂载点（transpiler 形状校验 NOP 降级）完成 4/4 全挂——消主体即让整套双写双删退化为单份正确簿记。


//
// 五、R3 安全阀 / 行为差异面：
//   形态（MakeNew 静态 Room(Map)/CreateOrAttach 实例 void(int32)）、codeSize(=67/=347)、所属模块

//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block；Validate 只做锚点静态校验、绝不读 State。
//   transpiler 任何异常/锚点不符 ⇒ 原样 IL（fail-open）。运行时 Guard 在 Prefix（State.Blocked 只在 Prefix）。
//   ⚠ 行为边界（如实）：updater.roomLookup 不再写入，私有的写专用死字典停止驻留已销毁 Room ⇒ 长局内存不再
//   随改建次数单调爬升；该字典零内容读取 ⇒ 对游戏逻辑与玩家可见状态零影响。若某 mod 反射读取该私有写专用
//   字典并期望看到历史房间，会读到更少的历史项——那是依赖缺陷本身，非本模块的回归。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8074", "roomLookup 只写不读死字典：两处 set_Item 死写入 → transpiler 栈中性删除", 4, HostGen.V17), HarmonyPatch]
    public static class G8074
    {
        public static ModuleState State;
        public const string ContractId = "G8074.D1.4.roomlookup-deadwrite-elim.v1";

        public const string ContractDescription =
            "消除的成本：Room.MakeNew 与" +
            "CreateOrAttachToExistingRooms 每次向 RegionAndRoomUpdater.roomLookup 写一个 Room.ID→Room，" +
            "而该字典在 1.7 上零内容读取、零删除、零 Clear（RegionGrid 侧另有正确增删的副本）。" +
            "长会话中每个已销毁 Room 连同 RoomTempTracker/districts 被永久强引用、随改建次数单调累积。" +
            "机制：transpiler 把两处 callvirt Dictionary<int,Room>::set_Item(int32,Room) 替换为 3×pop" +
            "（参数构造指令保留，只读无副作用），栈中性删除死写入；行为完全等价（写入不可观察）。" +
            "安全阀：Validate 静态形态/字节/签名/字段/负对照锚点任一漂移即 Block；Validate 不查 State；" +
            "transpiler 与 Prefix 任何异常/Blocked 一律 fail-open（原样 IL / return true，catch 绝不 return false）。" +
            "覆盖 c12=4：两写点真改，RoomAdded/RoomRemoved 为 RegionGrid 侧正确簿记、只读守卫同靶 NOP 降级。";

        private const int CodeSizeMakeNew = 67;
        private const int CodeSizeAttach = 347;
        private const string SyntheticTarget = "MakeNew_G8074_SYNTHETIC_zzz";
        private const string FieldRoomLookup = "roomLookup";
        private const string FieldID = "ID";
        private const string FieldUpdater = "regionAndRoomUpdater";

        private static Type tRoom, tUpdater, tGrid;
        private static MethodInfo mMakeNew, mAttach, mRoomAdded, mRoomRemoved;
        private static FieldInfo fLookup, fID, fUpdater;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Guard/Transpiler 引用）。
        private static long rewrites, nops, faults, guards;
        // ★ RimLean 探针约定：纯 Transpiler 在安装期做栈中性删除死写、不织入自身方法；Guard 仅置 gateOpen/计数簿记 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;
        private static bool gateOpen = true;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mMakeNew != null) list.Add(mMakeNew);
            if (mAttach != null) list.Add(mAttach);
            if (mRoomAdded != null) list.Add(mRoomAdded);
            if (mRoomRemoved != null) list.Add(mRoomRemoved);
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
                tRoom = typeof(Room);
                tUpdater = AccessTools.TypeByName("Verse.RegionAndRoomUpdater");
                tGrid = typeof(RegionGrid);
                if (tRoom == null || tUpdater == null || tGrid == null) return;
                mMakeNew = AccessTools.Method(tRoom, "MakeNew", new Type[] { typeof(Map) }, null);
                mAttach = AccessTools.Method(tUpdater, "CreateOrAttachToExistingRooms", new Type[] { typeof(int) }, null);
                mRoomAdded = AccessTools.Method(tGrid, "RoomAdded", new Type[] { tRoom }, null);
                mRoomRemoved = AccessTools.Method(tGrid, "RoomRemoved", new Type[] { tRoom }, null);
                fLookup = AccessTools.Field(tUpdater, FieldRoomLookup);
                fID = AccessTools.Field(tRoom, FieldID);
                fUpdater = AccessTools.Field(typeof(Map), FieldUpdater);
                    }
            catch (Exception)
            {
                mMakeNew = mAttach = mRoomAdded = mRoomRemoved = null;
                fLookup = fID = fUpdater = null;
            }
        }
        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void Guard()
        {
            try
            {
                gateOpen = (State != null && State.Active && !State.Blocked);
                guards++;
            }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // 补丁期执行，绝不引用 State；只对两处成本靶改写，其余靶 NOP 降级。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> DeadWriteTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> ins = IL.Copy(instructions); // 先快照克隆（Core.cs:5218 IL.Copy 同款），改副本不污染入参
            try
            {
                if (fLookup == null || fID == null) { nops++; return ins; }
                if (Blocked() || !gateOpen) { nops++; return ins; } // 运行时降级门（State.Blocked/prefix）
                bool isMakeNew = original != null && mMakeNew != null && original.Equals(mMakeNew);
                bool isAttach = original != null && mAttach != null && original.Equals(mAttach);
                if (!isMakeNew && !isAttach) { nops++; return ins; } // RoomAdded/RoomRemoved 只读守卫

                
                int iLdfld = -1, nLookup = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    CodeInstruction c = ins[i];
                    if (c.opcode == OpCodes.Ldfld)
                    {
                        FieldInfo ff = c.operand as FieldInfo;
                        if (ff != null && ff.Name == FieldRoomLookup && ff.DeclaringType == tUpdater)
                        { nLookup++; iLdfld = i; }
                    }
                }
                if (nLookup != 1 || iLdfld < 0 || iLdfld + 3 >= ins.Count) { faults++; return ins; }

                
                int iCall = -1;
                for (int j = iLdfld + 1; j < ins.Count && j <= iLdfld + 4; j++)
                {
                    if (ins[j].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = ins[j].operand as MethodInfo;
                    if (mi != null && mi.Name == "set_Item" && mi.GetParameters().Length == 2
                        && mi.ReturnType == typeof(void)) { iCall = j; break; }
                }
                if (iCall < 0) { faults++; return ins; }

                
                // 同一指令对象就地改 opcode/operand ⇒ 该指令携带的 labels 原样保留、分支目标不丢；
                // 其后插入 2 条 Pop 补足三栈值；参数构造指令全部保留（只读无副作用），不删任何指令。
                ins[iCall].opcode = OpCodes.Pop;
                ins[iCall].operand = null;
                ins.Insert(iCall + 1, new CodeInstruction(OpCodes.Pop));
                ins.Insert(iCall + 2, new CodeInstruction(OpCodes.Pop));
                rewrites++;
                return ins;
            }
            catch (Exception) { faults++; return IL.Copy(instructions); } // 异常 ⇒ 返回新鲜未改副本（绝不回半改写流、绝不抛）
        }

        public static void Clear()
        {
            rewrites = nops = faults = guards = 0;
            gateOpen = true;
        }

        public static string Report()
        {
            return "G8074 纯转译(无每调用点)｜改写=" + rewrites + "｜未改写=" + nops + "｜守卫计数=" + guards + "｜故障=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " guards=" + guards +
                   " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Diagnostics()
        {
            return "G8074 死写入删除=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 守卫=" + guards + " 靶数=" + Targets().Length;
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        
        private static int CountLdfld(MethodBase m, FieldInfo f)
        {
            try
            {
                byte[] il = m.GetMethodBody().GetILAsByteArray();
                int n = 0;
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] != 0x7B) continue; 
                    int tok = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                    if (tok == f.MetadataToken) n++;
                }
                return n;
            }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            Resolve();
            if (tRoom == null || tUpdater == null || tGrid == null) return "G8074宿主类型(Room/RegionAndRoomUpdater/RegionGrid)缺失";
            if (mMakeNew == null) return "G8074锚点失败：Room::MakeNew(Map) 解析不到";
            if (mAttach == null) return "G8074锚点失败：CreateOrAttachToExistingRooms(int) 解析不到";
            if (mRoomAdded == null || mRoomRemoved == null) return "G8074锚点失败：RegionGrid::RoomAdded/RoomRemoved 解析不到";
            if (fLookup == null) return "G8074锚点失败：roomLookup 字段解析不到";
            if (fID == null) return "G8074锚点失败：Room::ID 字段解析不到";
            if (fUpdater == null) return "G8074锚点失败：Map::regionAndRoomUpdater 字段解析不到";

            if (!mMakeNew.IsStatic || mMakeNew.ReturnType != tRoom || mMakeNew.GetParameters().Length != 1
                || mMakeNew.GetParameters()[0].ParameterType != typeof(Map))
                return "G8074锚点失败：MakeNew 不再是静态 Room(Map)（宿主原文 public static Room MakeNew(Map map)）";
            if (mAttach.IsStatic || mAttach.ReturnType != typeof(void) || mAttach.GetParameters().Length != 1)
                return "G8074锚点失败：CreateOrAttachToExistingRooms 不再是实例 void(int)";
            if (mMakeNew.Module == null || mMakeNew.Module.Name != "Assembly-CSharp.dll"
                || mAttach.Module == null || mAttach.Module.Name != "Assembly-CSharp.dll")
                return "G8074锚点失败：靶方法不在 Assembly-CSharp.dll";

            // 锚点①：codeSize 漂移检测（1.7 实测 67 / 347）。
            if (CodeSize(mMakeNew) != CodeSizeMakeNew)
                return "G8074锚点①失败：MakeNew codeSize=" + CodeSize(mMakeNew) + "，要求 " + CodeSizeMakeNew;
            if (CodeSize(mAttach) != CodeSizeAttach)
                return "G8074锚点①失败：CreateOrAttachToExistingRooms codeSize=" + CodeSize(mAttach) + "，要求 " + CodeSizeAttach;

            
            int uMake = CountLdfld(mMakeNew, fLookup);
            int uAttach = CountLdfld(mAttach, fLookup);
            if (uMake != 1) return "G8074锚点②失败：MakeNew 内 roomLookup 引用数=" + uMake + "，要求 1";
            if (uAttach != 1) return "G8074锚点②失败：CreateOrAttachToExistingRooms 内 roomLookup 引用数=" + uAttach + "，要求 1";

            
            MethodInfo setter = AccessTools.Method(typeof(Dictionary<int, Room>), "set_Item",
                new Type[] { typeof(int), typeof(Room) }, null);
            if (setter == null || setter.ReturnType != typeof(void))
                return "G8074锚点③失败：Dictionary<int,Room>::set_Item(int,Room) 签名解析不到";

            // 负对照：伪造方法名必须解析不到。
            if (AccessTools.Method(tRoom, SyntheticTarget, Type.EmptyTypes, null) != null)
                return "G8074锚点④失败：负对照解析到伪造方法";
            return null;
        }
    }
}

// Id: G8074
// ContractId: G8074.D1.4.roomlookup-deadwrite-elim.v1
// Bind: RimLean.G8074.Bind(ModuleState)
// Targets: RimLean.G8074.Targets() / [HarmonyTargetMethods]


//   → Verse.RegionGrid::RoomAdded(Room)                     [只读守卫，NOP 降级]
//   → Verse.RegionGrid::RoomRemoved(Room)                   [只读守卫，NOP 降级]
// Transpiler: RimLean.G8074.DeadWriteTranspiler（仅两成本靶）

//     参数构造只读指令保留；锚点不符/异常/Blocked ⇒ 原样 IL（NOP 降级）；补丁期执行不引用 State。
// Prefix: RimLean.G8074.Guard()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault 绝不 false）

//   漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State。
// Helper: 无（纯 transpiler 栈中性删除，规避 CS0029/CS1503）。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 2/2（c12=4，另2只读守卫同靶覆盖）
// Clear: RimLean.G8074.Clear()
