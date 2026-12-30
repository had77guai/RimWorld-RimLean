using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 本模块消除 GlowPool.Take 的 O(pool.Length) 空槽扫描，以及
    // GlowGrid.GetGlowerIndex 的 O(lights.Length) thingIDNumber 线性查找。
    // 1.7 实读 IL（宿主程序集）：
    
    //   GlowPool.ReturnSet: 13 条 / 34 B，Return 后写回 pool[index]。
    //   GlowGrid.GetGlowerIndex: 33 条 / 74 B，逐项读 light.id 并与 parent.thingIDNumber 比较。
    //   RegisterGlower: 54 条 / 146 B，成功路径 NativeList<GlowLight>.Add。
    //   DeRegisterGlower: 56 条 / 154 B，RemoveAt(local0)。
    //   DeregisterTerrain: 73 条 / 197 B，RemoveAt(local0)。
    //   DeregisterCustomGlower: 72 条 / 192 B，RemoveAt(local0)。
    // 机制：Take 起始索引改为侧表弹出的已知空闲槽；侧表空时返回 pool.Length 走原版追加路径。
    // ReturnSet 成功后把槽位推回侧表。GetGlowerIndex 用按 GlowGrid 弱键控的 id->index 表；
    // 注册/注销/地形灯/自定义灯移除时同步增删与索引前移。所有缓存命中都再读真实 light 校验，
    // 任何形态漂移或异常均放行原体并自我 Block。
    [LeanModule("G9040", "GlowPool 空槽与 GlowerIndex 线性查找改侧表 O(1)", 3, HostGen.V17), HarmonyPatch]
    public static class G9040
    {
        public static ModuleState State;
        private const int Slot = 501;
        public const string ContractId = "G9040.D13.4.glowpool-glowerindex-sidecar.v1";
        public const string BehaviorRisk = "MEDIUM";

        public const string CoexistenceNote =
            "本模块与 G7006 共用 GlowGrid.RegisterGlower/DeRegisterGlower/DeregisterTerrain/DeregisterCustomGlower。\n" +
            "G9040 只在成功 Add/RemoveAt 后维护 id->index 侧表；G7006 只在生产者 Postfix 冲刷 MapMeshDirty，\n" +
            "且其 Transpiler 只改 DirtyCell。双方写集不相交；GetGlowerIndex/GlowPool.Take/ReturnSet 无既有补丁目标。";

        public const string ContractDescription =
            "本模块消除两段点名的线性成本\n" +
            "① GlowPool.Take 每次从 pool[0] 扫到第一个 !inUse，找不到才 AllocateNew+Add；\n" +
            "② GlowGrid.GetGlowerIndex 每次从 lights[0] 扫到 id==parent.thingIDNumber。\n" +
            "1.7 真 IL：Take=43条/105B，首两条 ldc.i4.0;stloc.1；ReturnSet=13条/34B；\n" +
            "GetGlowerIndex=33条/74B；RegisterGlower=54条/146B；DeRegisterGlower=56条/154B；\n" +
            "DeregisterTerrain=73条/197B；DeregisterCustomGlower=72条/192B。\n" +
            "改什么：Take 的首索引改为 NextHint(owner)：已知空闲槽直接弹出；侧表空则返回 pool.Length，\n" +
            "让原体走 AllocateNew+Add，避免继续线性扫描。ReturnSet 原体成功后 OnReturn 推回空闲槽。\n" +
            "GetGlowerIndex 前缀查弱键侧表，命中前再读真实 light 的 isTerrain/isCustom/id 三重校验；\n" +
            "未命中让原体扫描并由 Postfix 回填。Add 后 OnRegister 登记新索引；四类 RemoveAt 后\n" +
            "OnRemove 删除旧 id 并把所有大于删除位的索引前移一位。\n" +
            "安全阀：Gate.CanUse 为假时 NextHint 返回 0、所有维护钩子直接返回、前缀放行原体；\n" +
            "任一反射/IL/类型异常 => faults++、Gate.Block，但当前调用仍按原版路径放行。\n" +
            "Transpiler 锚点必须恰好命中；缺失时该目标原样返回未改指令体。\n" +
            "行为差异：仅第三方向 mod 反射直写 private pool/lights 且绕过上述登记方法时，侧表可能需重建；\n" +
            " rebuild 会全量重扫，结果仍取真实字段，不返回猜测索引。正常原版路径结果逐项相同。\n" +
            "覆盖：两段点名线性扫描均由本模块消除；候选实现，待编译与独立复核。";

        private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly object Sync = new object();

        private static Type PoolType;
        private static FieldInfo PoolField, LightsField, InUseField, IsTerrainField, IsCustomField, IdField;
        private static PropertyInfo PoolLengthProp, LightsLengthProp;
        private static MethodInfo PoolGetItem, LightsGetItem, ListAdd, ListRemoveAt;
        private static MethodInfo MNextHint, MOnReturn, MOnRegister, MOnRemove;

        private static MethodBase MTake, MReturnSet, MGetIndex, MRegister, MDeRegister, MDeregTerrain, MDeregCustom;

        private sealed class PoolTracker
        {
            public readonly Stack<int> Free = new Stack<int>();
            public readonly HashSet<int> Seen = new HashSet<int>();
            public int Length = -1;
            public bool AppendArmed;
        }

        private sealed class IndexTracker
        {
            public readonly Dictionary<int, int> Ids = new Dictionary<int, int>();
            public int Length = -1;
        }

        private static readonly ConditionalWeakTable<object, PoolTracker> PoolTrackers =
            new ConditionalWeakTable<object, PoolTracker>();
        private static readonly ConditionalWeakTable<GlowGrid, IndexTracker> IndexTrackers =
            new ConditionalWeakTable<GlowGrid, IndexTracker>();

        private static long takeHits, takeAppends, returnTracked, indexHits, indexStores, rebuilds, bypassed, faults, noops;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            ResolveMethods();
            List<MethodBase> all = new List<MethodBase>();
            if (MTake != null) all.Add(MTake);
            if (MReturnSet != null) all.Add(MReturnSet);
            if (MGetIndex != null) all.Add(MGetIndex);
            if (MRegister != null) all.Add(MRegister);
            if (MDeRegister != null) all.Add(MDeRegister);
            if (MDeregTerrain != null) all.Add(MDeregTerrain);
            if (MDeregCustom != null) all.Add(MDeregCustom);
            return all.ToArray();
        }

        private static void ResolveMethods()
        {
            if (PoolType == null) PoolType = typeof(GlowGrid).GetNestedType("GlowPool", BindingFlags.Public | BindingFlags.NonPublic);
            if (PoolType == null) PoolType = AccessTools.TypeByName("GlowPool");
            if (PoolType != null)
            {
                if (MTake == null) MTake = AccessTools.Method(PoolType, "Take", new Type[0]);
                if (MReturnSet == null) MReturnSet = AccessTools.Method(PoolType, "ReturnSet", new Type[] { typeof(int) });
            }
            if (MGetIndex == null) MGetIndex = AccessTools.Method(typeof(GlowGrid), "GetGlowerIndex", new Type[] { typeof(CompGlower) });
            if (MRegister == null) MRegister = AccessTools.Method(typeof(GlowGrid), "RegisterGlower", new Type[] { typeof(CompGlower) });
            if (MDeRegister == null) MDeRegister = AccessTools.Method(typeof(GlowGrid), "DeRegisterGlower", new Type[] { typeof(CompGlower) });
            if (MDeregTerrain == null) MDeregTerrain = AccessTools.Method(typeof(GlowGrid), "DeregisterTerrain", new Type[] { typeof(IntVec3) });
            if (MDeregCustom == null) MDeregCustom = AccessTools.Method(typeof(GlowGrid), "DeregisterCustomGlower", new Type[] { typeof(int) });
        }

        private static bool CacheMetadata(out string why)
        {
            why = null;
            try
            {
                ResolveMethods();
                if (PoolType == null) { why = "GlowPool 类型缺失"; return false; }
                if (!PoolType.IsClass) { why = "GlowPool 不是引用类型，弱键侧表前提失效"; return false; }
                PoolField = PoolType.GetField("pool", InstanceFlags);
                LightsField = typeof(GlowGrid).GetField("lights", InstanceFlags);
                if (PoolField == null || LightsField == null) { why = "pool/lights 字段缺失"; return false; }
                if (!PoolField.FieldType.IsGenericType || !LightsField.FieldType.IsGenericType)
                { why = "pool/lights 不是闭合 NativeList<>"; return false; }

                Type poolElem = PoolField.FieldType.GetGenericArguments()[0];
                Type lightElem = LightsField.FieldType.GetGenericArguments()[0];
                InUseField = poolElem.GetField("inUse", InstanceFlags);
                IsTerrainField = lightElem.GetField("isTerrain", InstanceFlags);
                IsCustomField = lightElem.GetField("isCustom", InstanceFlags);
                IdField = lightElem.GetField("id", InstanceFlags);
                if (InUseField == null || InUseField.FieldType != typeof(bool) ||
                    IsTerrainField == null || IsTerrainField.FieldType != typeof(bool) ||
                    IsCustomField == null || IsCustomField.FieldType != typeof(bool) ||
                    IdField == null || IdField.FieldType != typeof(int))
                { why = "LocalGlowArea.inUse / GlowLight.isTerrain,isCustom,id 形态不符"; return false; }

                PoolLengthProp = PoolField.FieldType.GetProperty("Length", InstanceFlags);
                LightsLengthProp = LightsField.FieldType.GetProperty("Length", InstanceFlags);
                PoolGetItem = PoolField.FieldType.GetMethod("get_Item", new Type[] { typeof(int) });
                LightsGetItem = LightsField.FieldType.GetMethod("get_Item", new Type[] { typeof(int) });
                
                // 先按 ref 形态解析，值形态 Add(T) 仅作兜底，两者都缺失仍 fail-closed。
                ListAdd = LightsField.FieldType.GetMethod("Add", new Type[] { lightElem.MakeByRefType() });
                if (ListAdd == null) ListAdd = LightsField.FieldType.GetMethod("Add", new Type[] { lightElem });
                ListRemoveAt = LightsField.FieldType.GetMethod("RemoveAt", new Type[] { typeof(int) });
                if (PoolLengthProp == null || LightsLengthProp == null || PoolGetItem == null ||
                    LightsGetItem == null || ListAdd == null || ListRemoveAt == null)
                { why = "NativeList Length/get_Item/Add/RemoveAt 缺失"; return false; }

                MNextHint = typeof(G9040).GetMethod("NextHint", BindingFlags.Public | BindingFlags.Static);
                MOnReturn = typeof(G9040).GetMethod("OnReturn", BindingFlags.Public | BindingFlags.Static);
                MOnRegister = typeof(G9040).GetMethod("OnRegister", BindingFlags.Public | BindingFlags.Static);
                MOnRemove = typeof(G9040).GetMethod("OnRemove", BindingFlags.Public | BindingFlags.Static);
                if (MNextHint == null || MOnReturn == null || MOnRegister == null || MOnRemove == null)
                { why = "G9040 运行期 helper 缺失"; return false; }
                return true;
            }
            catch (Exception e) { why = e.GetType().Name + ":" + e.Message; return false; }
        }

        private static int ReadLength(object list, PropertyInfo prop)
        {
            if (list == null || prop == null) throw new InvalidOperationException("list/Length 缺失");
            object v = prop.GetValue(list, null);
            if (!(v is int)) throw new InvalidOperationException("Length 非 int");
            return (int)v;
        }

        private static object ReadItem(object list, MethodInfo getter, int index)
        {
            if (list == null || getter == null) throw new InvalidOperationException("list/get_Item 缺失");
            return getter.Invoke(list, new object[] { index });
        }

        private static PoolTracker PoolTrackerOf(object owner)
        {
            return PoolTrackers.GetValue(owner, k => new PoolTracker());
        }

        private static IndexTracker IndexTrackerOf(GlowGrid grid)
        {
            return IndexTrackers.GetValue(grid, k => new IndexTracker());
        }

        private static void RebuildPool(PoolTracker t, object list)
        {
            t.Free.Clear();
            t.Seen.Clear();
            int n = ReadLength(list, PoolLengthProp);
            for (int i = 0; i < n; i++)
            {
                object area = ReadItem(list, PoolGetItem, i);
                bool inUse = (bool)InUseField.GetValue(area);
                if (!inUse)
                {
                    t.Free.Push(i);
                    t.Seen.Add(i);
                }
            }
            t.Length = n;
            t.AppendArmed = false;
            rebuilds++;
        }

        private static void RefreshPool(PoolTracker t, object list)
        {
            int n = ReadLength(list, PoolLengthProp);
            if (t.Length < 0 || n < t.Length)
            {
                RebuildPool(t, list);
                return;
            }
            if (n > t.Length)
            {
                if (t.AppendArmed && n == t.Length + 1)
                {
                    t.Length = n;
                    t.AppendArmed = false;
                    return;
                }
                RebuildPool(t, list);
            }
        }

        public static int NextHint(object owner)
        {
            if (!Gate.CanUse(State)) { bypassed++; return 0; }
            try
            {
                if (owner == null || PoolField == null) { bypassed++; return 0; }
                lock (Sync)
                {
                    object list = PoolField.GetValue(owner);
                    PoolTracker t = PoolTrackerOf(owner);
                    RefreshPool(t, list);
                    if (t.Free.Count > 0)
                    {
                        int idx = t.Free.Pop();
                        t.Seen.Remove(idx);
                        takeHits++;
                        return idx;
                    }
                    t.AppendArmed = true;
                    takeAppends++;
                    return t.Length;
                }
            }
            catch (Exception e) { Fail("NextHint", e); return 0; }
        }

        public static void OnReturn(object owner, int index)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (owner == null || PoolField == null) return;
                lock (Sync)
                {
                    object list = PoolField.GetValue(owner);
                    PoolTracker t = PoolTrackerOf(owner);
                    RefreshPool(t, list);
                    int n = ReadLength(list, PoolLengthProp);
                    if (index >= 0 && index < n && t.Seen.Add(index))
                    {
                        t.Free.Push(index);
                        t.AppendArmed = false;
                        returnTracked++;
                    }
                }
            }
            catch (Exception e) { Fail("OnReturn", e); }
        }

        private static void RebuildIndex(IndexTracker t, object list)
        {
            t.Ids.Clear();
            int n = ReadLength(list, LightsLengthProp);
            for (int i = 0; i < n; i++)
            {
                object light = ReadItem(list, LightsGetItem, i);
                if ((bool)IsTerrainField.GetValue(light) || (bool)IsCustomField.GetValue(light)) continue;
                int id = (int)IdField.GetValue(light);
                t.Ids[id] = i;
            }
            t.Length = n;
            rebuilds++;
        }

        private static void RefreshIndex(IndexTracker t, object list)
        {
            int n = ReadLength(list, LightsLengthProp);
            if (t.Length != n) RebuildIndex(t, list);
        }

        private static bool VerifyLight(object list, int index, int id)
        {
            if (index < 0) return false;
            object light = ReadItem(list, LightsGetItem, index);
            if ((bool)IsTerrainField.GetValue(light) || (bool)IsCustomField.GetValue(light)) return false;
            return (int)IdField.GetValue(light) == id;
        }

        private static bool Prefix_GetGlowerIndex(GlowGrid __instance, CompGlower __0, ref int __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
            try
            {
                if (__instance == null || __0 == null || __0.parent == null || LightsField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int id = __0.parent.thingIDNumber;
                lock (Sync)
                {
                    object list = LightsField.GetValue(__instance);
                    IndexTracker t = IndexTrackerOf(__instance);
                    RefreshIndex(t, list);
                    int idx;
                    if (t.Ids.TryGetValue(id, out idx) && VerifyLight(list, idx, id))
                    {
                        __result = idx;
                        if (meter) ModuleProbe.Hit(Slot);
                        indexHits++;
                        return false;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot); return true;
            }
            catch (Exception e) { Fail("GetGlowerIndex.Prefix", e); return true; }
        }

        private static void Postfix_GetGlowerIndex(GlowGrid __instance, CompGlower __0, int __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__instance == null || __0 == null || __0.parent == null || LightsField == null) return;
                int id = __0.parent.thingIDNumber;
                lock (Sync)
                {
                    object list = LightsField.GetValue(__instance);
                    IndexTracker t = IndexTrackerOf(__instance);
                    RefreshIndex(t, list);
                    if (__result >= 0 && VerifyLight(list, __result, id)) t.Ids[id] = __result;
                    else t.Ids.Remove(id);
                    indexStores++;
                }
            }
            catch (Exception e) { Fail("GetGlowerIndex.Postfix", e); }
        }

        public static void OnRegister(GlowGrid grid, CompGlower glower)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (grid == null || glower == null || glower.parent == null || LightsField == null) return;
                int id = glower.parent.thingIDNumber;
                lock (Sync)
                {
                    object list = LightsField.GetValue(grid);
                    IndexTracker t = IndexTrackerOf(grid);
                    if (t.Length < 0) return;
                    int n = ReadLength(list, LightsLengthProp);
                    if (t.Length == n - 1)
                    {
                        t.Ids[id] = n - 1;
                        t.Length = n;
                    }
                    else RebuildIndex(t, list);
                }
            }
            catch (Exception e) { Fail("OnRegister", e); }
        }

        public static void OnRemove(GlowGrid grid, CompGlower glower, int removedIndex)
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                if (grid == null || LightsField == null) return;
                lock (Sync)
                {
                    object list = LightsField.GetValue(grid);
                    IndexTracker t = IndexTrackerOf(grid);
                    if (t.Length < 0) return;
                    int n = ReadLength(list, LightsLengthProp);
                    if (t.Length != n + 1 || removedIndex < 0 || removedIndex >= n + 1)
                    {
                        RebuildIndex(t, list);
                        return;
                    }
                    if (glower != null && glower.parent != null) t.Ids.Remove(glower.parent.thingIDNumber);
                    List<int> keys = new List<int>();
                    foreach (KeyValuePair<int, int> kv in t.Ids)
                        if (kv.Value > removedIndex) keys.Add(kv.Key);
                    for (int i = 0; i < keys.Count; i++) t.Ids[keys[i]]--;
                    t.Length = n;
                }
            }
            catch (Exception e) { Fail("OnRemove", e); }
        }

        private static void Fail(string where, Exception e)
        {
            faults++;
            Gate.Block(State, "G9040." + where + "/" + Gate.Desc(e));
        }

        private static void Nop(string where)
        {
            noops++;
            Gate.Block(State, "G9040.Transpiler锚点缺失/" + where + "；该目标原样放行");
        }

        private static bool SameMethod(object operand, MethodBase want)
        {
            MethodBase got = operand as MethodBase;
            if (got == null || want == null || got.Name != want.Name) return false;
            string a = got.DeclaringType == null ? null : got.DeclaringType.FullName;
            string b = want.DeclaringType == null ? null : want.DeclaringType.FullName;
            return a == b && got.GetParameters().Length == want.GetParameters().Length;
        }

        private static int FindCall(List<CodeInstruction> code, MethodBase want)
        {
            for (int i = 0; i < code.Count; i++)
                if (SameMethod(code[i].operand, want)) return i;
            return -1;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            // 先 IL.Copy 留未改快照，只在副本上改写；枚举/插入期异常时返回
            // 未改快照原样放行，不再让异常直穿补丁安装期。入参列表与指令对象全程不就地改写。
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); }
            catch (Exception e) { Probe.ReportException(Slot, "G9040", e); return new List<CodeInstruction>(instructions); }
            try
            {
            List<CodeInstruction> code = IL.Copy(snapshot);
            if (__originalMethod == MTake)
            {
                if (code.Count >= 2 && code[0].opcode == OpCodes.Ldarg_0 && code[1].opcode == OpCodes.Stloc_1)
                {
                    // 被丢弃首指令的 labels 显式转移到替代首指令，禁止随 RemoveAt(0) 丢失。
                    List<Label> headLabels = code[0].labels;
                    code.RemoveAt(0);
                    CodeInstruction head = new CodeInstruction(OpCodes.Ldarg_0);
                    if (headLabels != null) head.labels.AddRange(headLabels);
                    code.Insert(0, head);
                    code.Insert(1, new CodeInstruction(OpCodes.Call, MNextHint));
                    return code;
                }
                
                if (code.Count >= 2 && code[0].opcode == OpCodes.Ldc_I4_0 && code[1].opcode == OpCodes.Stloc_1)
                {
                    // 被丢弃首指令的 labels 显式转移到替代首指令，禁止随 RemoveAt(0) 丢失。
                    List<Label> headLabels = code[0].labels;
                    code.RemoveAt(0);
                    CodeInstruction head = new CodeInstruction(OpCodes.Ldarg_0);
                    if (headLabels != null) head.labels.AddRange(headLabels);
                    code.Insert(0, head);
                    code.Insert(1, new CodeInstruction(OpCodes.Call, MNextHint));
                    return code;
                }
                Nop("GlowPool.Take 首索引"); return snapshot;
            }

            if (__originalMethod == MReturnSet)
            {
                int ret = code.Count - 1;
                if (ret >= 0 && code[ret].opcode == OpCodes.Ret)
                {
                    code.Insert(ret, new CodeInstruction(OpCodes.Ldarg_0));
                    code.Insert(ret + 1, new CodeInstruction(OpCodes.Ldarg_1));
                    code.Insert(ret + 2, new CodeInstruction(OpCodes.Call, MOnReturn));
                    return code;
                }
                Nop("GlowPool.ReturnSet 尾注"); return snapshot;
            }

            if (__originalMethod == MRegister)
            {
                int at = FindCall(code, ListAdd);
                if (at >= 0)
                {
                    code.Insert(at + 1, new CodeInstruction(OpCodes.Ldarg_0));
                    code.Insert(at + 2, new CodeInstruction(OpCodes.Ldarg_1));
                    code.Insert(at + 3, new CodeInstruction(OpCodes.Call, MOnRegister));
                    return code;
                }
                Nop("RegisterGlower.Add"); return snapshot;
            }

            if (__originalMethod == MDeRegister || __originalMethod == MDeregTerrain || __originalMethod == MDeregCustom)
            {
                int at = FindCall(code, ListRemoveAt);
                if (at >= 0)
                {
                    code.Insert(at + 1, new CodeInstruction(OpCodes.Ldarg_0));
                    if (__originalMethod == MDeRegister) code.Insert(at + 2, new CodeInstruction(OpCodes.Ldarg_1));
                    else code.Insert(at + 2, new CodeInstruction(OpCodes.Ldnull));
                    code.Insert(at + 3, new CodeInstruction(OpCodes.Ldloc_0));
                    code.Insert(at + 4, new CodeInstruction(OpCodes.Call, MOnRemove));
                    return code;
                }
                Nop("灯光注销.RemoveAt"); return snapshot;
            }

            return snapshot;
            }
            catch (Exception e)
            {
                Fail("Transpiler", e);
                return snapshot;
            }
        }

        // Harmony 3.0：类级 TargetMethods 与方法级 [HarmonyPatch] 不可放在同一容器。
        // 因而转译器与前缀/后缀分装，避免整模块装载期 ArgumentException。
        [HarmonyPatch]
        private static class TranspilerPatch
        {
            [HarmonyTargetMethods]
            private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

            [HarmonyTranspiler]
            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
            {
                return G9040.Transpiler(instructions, __originalMethod);
            }
        }

        [HarmonyPatch(typeof(GlowGrid), "GetGlowerIndex", new Type[] { typeof(CompGlower) })]
        private static class GetIndexPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(GlowGrid __instance, CompGlower __0, ref int __result)
            {
                return Prefix_GetGlowerIndex(__instance, __0, ref __result);
            }

            [HarmonyPostfix]
            private static void Postfix(GlowGrid __instance, CompGlower __0, int __result, bool __runOriginal)
            {
                if (!__runOriginal || !Gate.CanUse(State)) return;
                Postfix_GetGlowerIndex(__instance, __0, __result, __runOriginal);
            }
        }

        private static int CountNamed(List<S062IlScan.Ins> body, string name, string declaringType)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].Operand as MethodBase;
                if (m == null || m.Name != name) continue;
                if (declaringType != null && (m.DeclaringType == null || m.DeclaringType.FullName != declaringType)) continue;
                n++;
            }
            return n;
        }

        private static string CheckShape(MethodBase method, int nops, int codeSize, string requiredCall, string callType)
        {
            if (method == null) return "方法缺失";
            int gotNops = S062IlScan.CountInstructions(method);
            int gotSize = S062IlScan.CodeSize(method);
            if (gotNops != nops || gotSize != codeSize)
                return method.DeclaringType.FullName + "." + method.Name + " 形态(指令数/字节数)=" + gotNops + "/" + gotSize +
                       "，要求(指令数/字节数)" + nops + "/" + codeSize;
            if (requiredCall != null)
            {
                int n = S062IlScan.CountCall(method, requiredCall, callType);
                if (n != 1) return method.DeclaringType.FullName + "." + method.Name + " 调用 " + requiredCall +
                                "=" + n + "，要求1";
            }
            return null;
        }

        public static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(TranspilerPatch)).Patch();
            harmony.CreateClassProcessor(typeof(GetIndexPatch)).Patch();
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9040要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9040宿主代际=" + Gate.HostGenerationName + "，要求V17";
            string why;
            if (!CacheMetadata(out why)) return "G9040元数据锚点失败：" + why;

            MethodBase[] targets = Targets();
            if (targets.Length != 7) return "G9040 Targets=" + targets.Length + "，要求7";
            if (AccessTools.Method(PoolType, "TakeFabricatedG9040", new Type[0]) != null ||
                AccessTools.Method(typeof(GlowGrid), "GetGlowerIndexFabricatedG9040", new Type[] { typeof(CompGlower) }) != null)
                return "G9040负对照失败：编造成员竟然存在";

            string e = CheckShape(MTake, 43, 105, null, null);
            if (e != null) return "G9040 Take锚点：" + e;
            int takeCalls = S062IlScan.CountCall(MTake, "Take", "LocalGlowArea");
            if (takeCalls != 2) return "G9040 Take 的 LocalGlowArea.Take=" + takeCalls + "，要求2（循环与追加各1）";
            e = CheckShape(MReturnSet, 13, 34, "Return", "LocalGlowArea");
            if (e != null) return "G9040 ReturnSet锚点：" + e;
            e = CheckShape(MGetIndex, 33, 74, "get_Item", "NativeList`1");
            if (e != null) return "G9040 GetGlowerIndex锚点：" + e;
            e = CheckShape(MRegister, 54, 146, "Add", "NativeList`1");
            if (e != null) return "G9040 RegisterGlower锚点：" + e;
            e = CheckShape(MDeRegister, 56, 154, "RemoveAt", "NativeList`1");
            if (e != null) return "G9040 DeRegisterGlower锚点：" + e;
            e = CheckShape(MDeregTerrain, 73, 197, "RemoveAt", "NativeList`1");
            if (e != null) return "G9040 DeregisterTerrain锚点：" + e;
            e = CheckShape(MDeregCustom, 72, 192, "RemoveAt", "NativeList`1");
            if (e != null) return "G9040 DeregisterCustomGlower锚点：" + e;

            List<S062IlScan.Ins> body;
            if (!S062IlScan.TryDecode(MTake, out body, out why)) return "G9040 Take IL解码失败：" + why;
            if (body.Count < 2 || body[0].Op != OpCodes.Ldc_I4_0 || body[1].Op != OpCodes.Stloc_1)
                return "G9040 Take 首索引锚点缺失：要求 ldc.i4.0;stloc.1";
            if (!S062IlScan.TryDecode(MReturnSet, out body, out why)) return "G9040 ReturnSet IL解码失败：" + why;
            int rets = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].Op == OpCodes.Ret) rets++;
            if (rets != 1) return "G9040 ReturnSet ret=" + rets + "，要求1";
            if (!S062IlScan.TryDecode(MGetIndex, out body, out why)) return "G9040 GetGlowerIndex IL解码失败：" + why;
            if (S062IlScan.CountCall(MGetIndex, "get_Length", "NativeList`1") != 1)
                return "G9040 GetGlowerIndex 缺少唯一 get_Length 循环上界";

            return null;
        }

        public static void Clear()
        {
            takeHits = takeAppends = returnTracked = indexHits = indexStores = rebuilds = bypassed = faults = noops = 0;
        }

        public static string Diagnostics()
        {
            return "G9040 空槽命中=" + takeHits + "｜追加=" + takeAppends + "｜归还登记=" + returnTracked +
                   "｜索引命中=" + indexHits + "｜索引回填=" + indexStores + "｜重建=" + rebuilds +
                   "｜门放行=" + bypassed + "｜故障=" + faults + "｜NOP=" + noops;
        }

        public static string Report()
        {
            return "G9040 空槽命中=" + takeHits + "｜追加=" + takeAppends + "｜归还登记=" + returnTracked
                   + "｜索引命中=" + indexHits + "｜索引回填=" + indexStores + "｜重建=" + rebuilds
                   + "｜门放行=" + bypassed + "｜故障=" + faults + "｜NOP=" + noops
                   + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// MANIFEST-TO-APPEND（ModuleProbe.Manifest[] 由主流程串行补；本文件按边界不改现有源码）：
// new ManifestRow("G9040", typeof(G9040), nameof(G9040.Bind), ProbeSideFx.UNKNOWN, "RimLean.G9040.Bind"),
// ModuleProbe.ManifestRows: 502 -> 503。本文件不声明 private const int Slot，避免未登记 Slot 自检失败。
