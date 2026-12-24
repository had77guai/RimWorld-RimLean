using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // G9127 · Verse.PathFinderMapData.RegisterSource(Verse.IPathFinderDataSource)
    
    
    // 语义：已注册（List::Contains 线性扫描命中）则构造插值串并抛 InvalidOperationException；否则 List::Add 追加。
    // 本模块为该 List 实例维护一份 HashSet 侧车索引，把查重降为 O(1)；未命中时由本模块按原序完成同一 Add 并跳过原方法体。
    [LeanModule("G9127", "寻路数据源注册的重复查重由线性扫描改为哈希索引", 1, HostGen.V17)]
    public static class G9127
    {
        public static ModuleState State;
        // ★ RimLean 运行读数探针：Slot=manifest 行号（586）；打点见 Prefix（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效跳原体 / Miss=尝试未生效走原版；异常catch路径不计）。
        private const int Slot = 585;

        public const string ContractId = "G9127.PathFinder.SourceRegisterHashIndex.v1";

        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::Verse.PathFinderMapData::RegisterSource(Verse.IPathFinderDataSource)@0x06001AC4（实例方法，形参 source）。"
            + "消除成本路径：原版每次注册都用 List<IPathFinderDataSource>::Contains 做接口相等的线性扫描，注册数越多越慢；本模块为该列表实例维护 HashSet 侧车索引，把「是否已注册」判定降为 O(1)，未注册时按原序完成同一 List::Add。"
            + "行为严格等价依据：①索引是列表的精确镜像，列表的全部写入面已穷举（.ctor 构造时一次性赋值、RegisterSource 内的 Add），构造后无 Remove/Clear/Insert，索引按需首建并带 Count 失同步重建；②命中索引即交还原版，重复注册仍由原版抛出同一个 InvalidOperationException，消息与调用栈完全一致；③未命中索引则必然不在列表（索引恒为列表超集），此时原版唯一动作就是 Add，本模块以同一对象、同一顺序写入同一列表；④索引写入先于列表写入，任何异常下索引只多不少，宁可退回原版慢路也不漏判重复。"
            + "安全阀：Validate 实读当前宿主签名、sources 字段形态（实例/只读/私有/List<形参类型>）、方法体无异常处理块，并逐指令核对除查重、追加与异常消息构造外无其他调用或字段写入；任一漂移即拒绝挂载。运行时 Gate.CanUse 为假、索引失同步或补丁体异常，一律 return true 放行原版并计入 fallbacks。"
            + "覆盖边界：只覆盖 RegisterSource 的查重扫描；.ctor 的初始数据源登记、Dispose 与 GatherData 的只读枚举均不改动。索引以列表为弱键，随 Map 卸载由 GC 释放，不跨存档残留。";

        private static MethodInfo targetMethod;
        private static FieldInfo sourcesField;
        private static AccessTools.FieldRef<PathFinderMapData, List<IPathFinderDataSource>> sourcesRef;
        private static Dictionary<int, OpCode> opcodeMap;
        private static bool resolved;

        // 弱键侧车索引：键是宿主自己的 sources 列表，条目随列表（即随 Map）一起被 GC 回收，不跨存档残留。
        private static readonly ConditionalWeakTable<List<IPathFinderDataSource>, SourceIndex> Indexes =
            new ConditionalWeakTable<List<IPathFinderDataSource>, SourceIndex>();

        private static long hits;
        private static long duplicates;
        private static long bypassed;
        private static long faults;

        // 单个列表的侧车索引：Set 恒为列表的超集；SyncedCount 记录上次同步时的列表长度，长度不符即整表重建。
        private sealed class SourceIndex
        {
            public readonly HashSet<IPathFinderDataSource> Set;
            public int SyncedCount;

            public SourceIndex(List<IPathFinderDataSource> list)
            {
                Set = new HashSet<IPathFinderDataSource>(list);
                SyncedCount = list.Count;
            }

            public void Resync(List<IPathFinderDataSource> list)
            {
                Set.Clear();
                Set.UnionWith(list);
                SyncedCount = list.Count;
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(PathFinderMapData), "RegisterSource", new Type[] { typeof(IPathFinderDataSource) });
            sourcesField = AccessTools.Field(typeof(PathFinderMapData), "sources");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 挂载方式：Core 的安装序优先调用 Install(Harmony)，故 1:1 显式挂载，
        // 不依赖类处理器；本类因此不需要 [HarmonyPatch] 目标特性（缺它又走类处理器会抛 Patching exception in method null）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo prefix = typeof(G9127).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            try
            {
                if (Gate.HostGeneration != HostGen.V17) return "G9127 仅支持 RimWorld 1.7 宿主";
                Resolve();
                if (targetMethod == null) return "G9127 目标方法 RegisterSource 缺失";
                if (targetMethod.IsStatic) return "G9127 目标应为实例方法（须用 __instance，不可绑 __0/__1）";
                if (targetMethod.IsAbstract) return "G9127 目标不应是抽象方法";
                if (targetMethod.ReturnType != typeof(void)) return "G9127 目标应返回 void";
                ParameterInfo[] ps = targetMethod.GetParameters();
                if (ps.Length != 1) return "G9127 目标形参个数应为 1";
                if (ps[0].ParameterType != typeof(IPathFinderDataSource)) return "G9127 目标形参类型漂移";
                if (ps[0].Name != "source") return "G9127 目标形参名漂移（Harmony 按名绑定）";
                if (!typeof(PathFinderMapData).IsClass) return "G9127 目标类型应为引用类型";
                if (sourcesField == null) return "G9127 sources 字段缺失";
                if (sourcesField.IsStatic) return "G9127 sources 字段应为实例字段";
                if (!sourcesField.IsInitOnly) return "G9127 sources 字段应为只读字段";
                Type fieldType = sourcesField.FieldType;
                if (!fieldType.IsGenericType || fieldType.GetGenericTypeDefinition() != typeof(List<>))
                    return "G9127 sources 字段应为 List 容器";
                Type elementType = fieldType.GetGenericArguments()[0];
                if (elementType != ps[0].ParameterType) return "G9127 sources 元素类型与形参类型不一致";
                MethodInfo contains = fieldType.GetMethod("Contains", new Type[] { elementType });
                MethodInfo add = fieldType.GetMethod("Add", new Type[] { elementType });
                if (contains == null || add == null) return "G9127 List 查重/写入成员缺失";
                string ilWhy = CheckIlShape(targetMethod, sourcesField);
                if (ilWhy != null) return ilWhy;
                if (sourcesRef == null)
                {
                    try { sourcesRef = AccessTools.FieldRefAccess<PathFinderMapData, List<IPathFinderDataSource>>("sources"); }
                    catch (Exception) { sourcesRef = null; }
                }
                MethodInfo prefix = typeof(G9127).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                if (prefix == null || prefix.ReturnType != typeof(bool)) return "G9127 Prefix 方法签名异常";
                ParameterInfo[] pp = prefix.GetParameters();
                if (pp.Length != 2 || pp[0].ParameterType != typeof(PathFinderMapData) || pp[0].Name != "__instance" ||
                    pp[1].ParameterType != ps[0].ParameterType || pp[1].Name != ps[0].Name)
                    return "G9127 Prefix 形参与宿主不匹配（__instance/形参名逐字对齐）";
                return null;
            }
            catch (Exception e)
            {
                return "G9127 校验异常：" + Gate.Desc(e);
            }
        }

        private static List<IPathFinderDataSource> SourcesOf(PathFinderMapData instance)
        {
            if (sourcesRef != null) return sourcesRef(instance);
            return sourcesField != null ? sourcesField.GetValue(instance) as List<IPathFinderDataSource> : null;
        }

        private static bool Prefix(PathFinderMapData __instance, IPathFinderDataSource source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || source == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                List<IPathFinderDataSource> list = SourcesOf(__instance);
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                SourceIndex index;
                if (!Indexes.TryGetValue(list, out index))
                {
                    index = new SourceIndex(list);
                    Indexes.Add(list, index);
                }
                else if (index.SyncedCount != list.Count)
                {
                    index.Resync(list);
                }
                if (index.Set.Contains(source)) { duplicates++; if (meter) ModuleProbe.Miss(Slot); return true; }
                index.Set.Add(source);
                list.Add(source);
                index.SyncedCount = list.Count;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9127.数据源注册索引/" + Gate.Desc(e));
                return true;
            }
        }

        public static void Clear()
        {
            hits = 0;
            duplicates = 0;
            bypassed = 0;
            faults = 0;
        }

        public static string Report()
        {
            return "G9127 hits=" + hits + " duplicates=" + duplicates + " bypassed=" + bypassed + " fallbacks=" + faults;
        }

        // 自校准 IL 结构核验：不写死任何历史计数，期望值全部由方法体与元数据现场推导。
        
        //         可解析的调用只允许 列表.Contains / 列表.Add / 插值串处理器 三类。
        private static string CheckIlShape(MethodInfo method, FieldInfo field)
        {
            MethodBody body = method.GetMethodBody();
            if (body == null) return "G9127 目标方法体缺失";
            if (body.ExceptionHandlingClauses.Count != 0)
                return "G9127 目标含异常处理块，Prefix 返回 false 会跳过 finally，不安全";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9127 目标 IL 为空";
            Dictionary<int, OpCode> map = OpcodeMap();
            if (map == null) return "G9127 操作码表不可用";

            int fieldToken = field.MetadataToken;
            Type listType = field.FieldType;
            int fieldReads = 0;
            int fieldWrites = 0;
            int containsCalls = 0;
            int addCalls = 0;
            int throws = 0;
            int newObjs = 0;
            int unexpected = 0;
            int pos = 0;
            while (pos < il.Length)
            {
                int code = il[pos];
                pos++;
                if (code == 0xFE)
                {
                    if (pos >= il.Length) return "G9127 IL 截断（双字节前缀）";
                    code = 0xFE00 | il[pos];
                    pos++;
                }
                OpCode op;
                if (!map.TryGetValue(code, out op)) return "G9127 未知操作码 0x" + code.ToString("X4");
                int size = OperandSize(op, il, pos);
                if (size < 0 || pos + size > il.Length) return "G9127 IL 截断";
                int token = size == 4 ? ReadI4(il, pos) : 0;
                if (op == OpCodes.Ldfld)
                {
                    if (token == fieldToken) fieldReads++;
                }
                else if (op == OpCodes.Stfld)
                {
                    if (token == fieldToken) fieldWrites++;
                }
                else if (op == OpCodes.Throw)
                {
                    throws++;
                }
                else if (op == OpCodes.Newobj)
                {
                    newObjs++;
                    MethodBase ctor = TryResolve(method, token);
                    if (ctor == null || ctor.DeclaringType == null || ctor.DeclaringType.FullName != "System.InvalidOperationException")
                        unexpected++;
                }
                else if (op == OpCodes.Call || op == OpCodes.Callvirt)
                {
                    MethodBase callee = TryResolve(method, token);
                    if (callee == null)
                    {
                        // 泛型实例化（MethodSpec）在无类型实参上下文时可能不可解析：插值串 AppendFormatted<T> 即属此类。
                        if (((token >> 24) & 0xFF) != 0x2B) unexpected++;
                    }
                    else
                    {
                        Type owner = callee.DeclaringType;
                        bool isList = owner != null && owner.IsGenericType && owner.GetGenericTypeDefinition() == typeof(List<>);
                        if (isList && callee.Name == "Contains") containsCalls++;
                        else if (isList && callee.Name == "Add") addCalls++;
                        else if (owner != null && owner.FullName == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler")
                        {
                            // 异常消息的插值串构造：只走重复注册分支，原样保留。
                        }
                        else unexpected++;
                    }
                }
                pos += size;
            }
            if (pos != il.Length) return "G9127 IL 解码长度不符：" + pos + "/" + il.Length;
            if (fieldWrites != 0) return "G9127 目标写回 sources 字段，索引前提失效";
            if (containsCalls != 1) return "G9127 目标查重调用数漂移：" + containsCalls;
            if (addCalls != 1) return "G9127 目标追加调用数漂移：" + addCalls;
            if (fieldReads != containsCalls + addCalls) return "G9127 sources 读取点数与列表操作数不等：" + fieldReads;
            if (throws != 1) return "G9127 目标抛出点漂移：" + throws;
            if (newObjs != 1) return "G9127 目标异常构造数漂移：" + newObjs;
            if (unexpected != 0) return "G9127 目标出现未预期调用或构造：" + unexpected;
            return null;
        }

        private static int OperandSize(OpCode op, byte[] il, int pos)
        {
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                case OperandType.ShortInlineBrTarget:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineSwitch:
                    if (pos + 4 > il.Length) return -1;
                    int count = ReadI4(il, pos);
                    if (count < 0 || 4L + 4L * count > il.Length - pos) return -1;
                    return 4 + 4 * count;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                default:
                    return 4;
            }
        }

        private static int ReadI4(byte[] il, int pos)
        {
            return il[pos] | (il[pos + 1] << 8) | (il[pos + 2] << 16) | (il[pos + 3] << 24);
        }

        private static MethodBase TryResolve(MethodInfo method, int token)
        {
            int table = (token >> 24) & 0xFF;
            if (table != 0x06 && table != 0x0A && table != 0x2B) return null;
            try { return method.Module.ResolveMethod(token, null, null); }
            catch (Exception) { return null; }
        }

        
        private static Dictionary<int, OpCode> OpcodeMap()
        {
            if (opcodeMap != null) return opcodeMap;
            Dictionary<int, OpCode> map = new Dictionary<int, OpCode>(256);
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fields[i].GetValue(null);
                map[(int)(ushort)op.Value] = op;
            }
            opcodeMap = map;
            return opcodeMap;
        }
    }
}
