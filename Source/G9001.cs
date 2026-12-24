using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // =====================================================================
    // G9001 · AssetPack::AliasDeduplicatedEntries 反查字典容量预分配（部分优化）
    //
    
    //            目标: Waylith.Assets.AssetPack::AliasDeduplicatedEntries()
    // 挂载点   : 同上（HarmonyTranspiler）
    //            （private 非静态、void、无参，实测：IsStatic=False / 216B / 83 指令 / 11 局部）
    // 改什么   : 原实现在建表处不带容量，这里换成「按 entries 与 ContentHashes 计数取较小者
    //            预分配容量」的等价构造序列，其余指令、分支目标与 finally 异常区一字不动。
    //
    //   替换后的 9 条指令（与原构造等价，仅容量来源不同）:
    //     ldarg.0 / ldfld entries / callvirt entries.Count
    //     ldarg.0 / call ContentHashes / callvirt ContentHashes.Count
    //     call Math.Min(int, int)
    //     call StringComparer.Ordinal
    //     newobj Dictionary<string,string>(int, IEqualityComparer<string>)
    //   原体的「比较器 getter + 单参构造」两条指令即被上述序列替换，插入位置不变；
    //   标签、异常处理区与其余指令全部保持原样。
    //
    //   计数 getter 均为实例方法；替换点处外层枚举已建立，两个计数必然可读，
    //   读取计数本身不改任何状态。
    //
    //   首胜语义不变：原有写入顺序、ContainsKey 判定与 TryAdd 均未触碰，
    //   本模块只改字典的初始容量。
    //
    //
    //   以下为替换点前后的等价性论证与明确不做项。
    //
    //
    //   风险自报:
    //   1) 宿主成员形态变化时，Validate 的锚点计数会拦截安装；
    //   2) 容量只是提示，取小不会造成错误，只是可能多一次扩容。
    //
    //
    //      aliases 才是索引器；把 TryAdd 改索引器会把「首胜」改成「后胜」，属行为改变，本模块不做。
    
    //
    // 行为严格等价论证：
    //   · 只替换「比较器已选定、字典待新建」窗口内的两条构造指令；比较器仍是 StringComparer.Ordinal，
    
    //   · 容量只是扩容提示：容量取 min(entries.Count, ContentHashes.Count)（均为 int 计数实测），
    //     即使小于实际插入数 Dictionary 也只会自动扩容，键集合、首胜结果与枚举行为与原体逐字相同。
    
    
    //   · entries 为 readonly 实例字段、ContentHashes 为只读自动属性（{ get; }，构造器内赋值后
    //     在调用本方法前已确定）：getter 经实测为非静态、非虚实例方法；重复读取字段与重复调用
    //     getter 只取计数，不改任何状态；且替换点位于外层枚举已建立、entries.ContainsKey 已通过之后。
    
    //     若将来任一条被挂上 label，本模块整体放弃还原快照，绝不新造 Label、绝不搬 label。
    
    //
    // 明确不做项（部分优化的诚实声明）：
    
    //     改成 Dictionary 结构体枚举器必须改局部签名 blob 并连带改 finally/Dispose 控制流，
    //     无 Label 原地替换表达不了；本模块只覆盖容量预分配这一处，不代表整包优化已完成。
    //   · 不碰 TryAdd（首胜）、不碰 aliases 索引器、不碰两处 finally、不改任何字段语义。
    // =====================================================================
    [LeanModule("G9001", "资源包哈希反查预分配", 1, HostGen.V17)]
    public static class G9001
    {
        public static ModuleState State;
        public const bool ProbeNoCallPoint = true;

        public const string ContractId = "G9001.AssetPack.AliasDeduplicatedEntries.capacity.v1";
        public const string ContractDescription =
            @"改什么：资源包载入时要建一张「哈希值 → 入口名」的反查表，原实现建表时不带容量，
            每个新键都要试探、扩容和搬迁。本模块在建表那一刻按资源包内入口数与哈希条目数
            取较小值预分配容量，建表时机、比较器（按序比较）和后续写入顺序全不变。
            ";

        private static Type assetPackType;
        private static MethodInfo aliasMethod;
        private static FieldInfo entriesField;
        private static FieldInfo aliasesField;
        private static MethodInfo hashesGetter;
        private static MethodInfo entryCountGetter;
        private static MethodInfo hashesCountGetter;
        private static MethodInfo mathMinMethod;
        private static MethodInfo ordinalGetter;
        private static ConstructorInfo dictCtorCapacity;
        private static bool resolved;

        private static long queries, hits, fallbacks;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null) return null;
            MethodInfo[] all = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || all[i].Name != name) continue;
                if (parameterCount >= 0 && all[i].GetParameters().Length != parameterCount) continue;
                if (found != null) return null; // 同名同参数量重载 ⇒ 宁可 Block 也不猜
                found = all[i];
            }
            return found;
        }

        private static Type FindAssetPackType()
        {
            try
            {
                Type t = Type.GetType("Waylith.Assets.AssetPack, Waylith", false);
                if (t != null) return t;
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < loaded.Length; i++)
                {
                    if (loaded[i] == null) continue;
                    t = loaded[i].GetType("Waylith.Assets.AssetPack", false);
                    if (t != null) return t;
                }
                Assembly asm = Assembly.Load("Waylith");
                if (asm != null) t = asm.GetType("Waylith.Assets.AssetPack", false);
                return t;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                assetPackType = FindAssetPackType();
                if (assetPackType == null) return;
                aliasMethod = FindMethod(assetPackType, "AliasDeduplicatedEntries", 0);
                entriesField = assetPackType.GetField("entries", BindingFlags.NonPublic | BindingFlags.Instance);
                aliasesField = assetPackType.GetField("aliases", BindingFlags.NonPublic | BindingFlags.Instance);
                PropertyInfo hashesProp = assetPackType.GetProperty("ContentHashes", BindingFlags.Public | BindingFlags.Instance);
                hashesGetter = hashesProp != null ? hashesProp.GetGetMethod(true) : null;
                if (entriesField != null)
                {
                    PropertyInfo ec = entriesField.FieldType.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance);
                    entryCountGetter = ec != null ? ec.GetGetMethod() : null;
                }
                PropertyInfo hc = typeof(IReadOnlyCollection<KeyValuePair<string, string>>)
                    .GetProperty("Count", BindingFlags.Public | BindingFlags.Instance);
                hashesCountGetter = hc != null ? hc.GetGetMethod() : null;
                mathMinMethod = typeof(Math).GetMethod("Min", new[] { typeof(int), typeof(int) });
                PropertyInfo ord = typeof(StringComparer).GetProperty("Ordinal", BindingFlags.Public | BindingFlags.Static);
                ordinalGetter = ord != null ? ord.GetGetMethod() : null;
                dictCtorCapacity = typeof(Dictionary<string, string>)
                    .GetConstructor(new[] { typeof(int), typeof(IEqualityComparer<string>) });
            }
            catch (Exception)
            {
                assetPackType = null;
                aliasMethod = null;
                entriesField = null;
                aliasesField = null;
                hashesGetter = null;
                entryCountGetter = null;
                hashesCountGetter = null;
                mathMinMethod = null;
                ordinalGetter = null;
                dictCtorCapacity = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return aliasMethod != null ? new MethodBase[] { aliasMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || aliasMethod == null) return;
            MethodInfo transpiler = typeof(G9001).GetMethod("TranspilerAlias", BindingFlags.Static | BindingFlags.NonPublic);
            if (transpiler != null)
                harmony.Patch(aliasMethod, transpiler: new HarmonyMethod(transpiler));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9001 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (assetPackType == null) return "G9001 宿主类型 Waylith.Assets.AssetPack 缺失（Waylith 程序集未载入）";
            if (aliasMethod == null) return "G9001 目标 AssetPack::AliasDeduplicatedEntries() 缺失";
            if (aliasMethod.IsStatic) return "G9001 AliasDeduplicatedEntries 应为实例方法，实测为静态";
            if (aliasMethod.ReturnType != typeof(void)) return "G9001 AliasDeduplicatedEntries 应返回 void，实测返回 " + aliasMethod.ReturnType.Name;
            if (aliasMethod.GetParameters().Length != 0) return "G9001 AliasDeduplicatedEntries 应为无参方法，实测参数数不为 0";
            if (entriesField == null) return "G9001 AssetPack::entries 字段缺失";
            if (entriesField.IsStatic) return "G9001 entries 应为实例字段，实测为静态";
            if (!entriesField.FieldType.IsGenericType
                || entriesField.FieldType.GetGenericTypeDefinition() != typeof(Dictionary<,>)
                || entriesField.FieldType.GetGenericArguments()[0] != typeof(string))
                return "G9001 entries 类型漂移（要求 Dictionary<string, Entry>）";
            if (aliasesField == null) return "G9001 AssetPack::aliases 字段缺失";
            if (aliasesField.IsStatic) return "G9001 aliases 应为实例字段，实测为静态";
            if (aliasesField.FieldType != typeof(Dictionary<string, string>))
                return "G9001 aliases 类型漂移（要求 Dictionary<string,string>）";
            if (hashesGetter == null) return "G9001 AssetPack::ContentHashes 属性 getter 缺失";
            if (hashesGetter.IsStatic) return "G9001 ContentHashes 应为实例属性，实测为静态";
            if (hashesGetter.ReturnType != typeof(IReadOnlyDictionary<string, string>))
                return "G9001 ContentHashes 返回类型漂移（要求 IReadOnlyDictionary<string,string>）";
            if (entryCountGetter == null || entryCountGetter.IsStatic || entryCountGetter.ReturnType != typeof(int))
                return "G9001 entries.Count getter 缺失或极性/返回类型错误";
            if (hashesCountGetter == null || hashesCountGetter.IsStatic || hashesCountGetter.ReturnType != typeof(int))
                return "G9001 ContentHashes.Count getter 缺失或极性/返回类型错误";
            if (mathMinMethod == null || !mathMinMethod.IsStatic || mathMinMethod.ReturnType != typeof(int))
                return "G9001 Math.Min(int,int) 缺失或极性错误";
            if (ordinalGetter == null || !ordinalGetter.IsStatic)
                return "G9001 StringComparer.Ordinal getter 缺失或应为静态实测非静态";
            if (dictCtorCapacity == null)
                return "G9001 Dictionary<string,string>(int, IEqualityComparer<string>) 构造缺失";
            if (typeof(G9001).GetMethod("TranspilerAlias", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9001 Transpiler 方法签名异常";
            // 锚点核验：目标与三个成员同属 Waylith.dll，MethodDef/FieldDef token 可直接比数值（实测校准值）。
            int entriesRefs = TokenCount(aliasMethod, entriesField.MetadataToken);
            if (entriesRefs != 2)
                return "G9001 AliasDeduplicatedEntries 的 entries 锚点数=" + entriesRefs + "，要求 2（宿主 IL 已漂移）";
            int hashesRefs = TokenCount(aliasMethod, hashesGetter.MetadataToken);
            if (hashesRefs != 2)
                return "G9001 AliasDeduplicatedEntries 的 ContentHashes 锚点数=" + hashesRefs + "，要求 2（宿主 IL 已漂移）";
            int aliasesRefs = TokenCount(aliasMethod, aliasesField.MetadataToken);
            if (aliasesRefs != 1)
                return "G9001 AliasDeduplicatedEntries 的 aliases 锚点数=" + aliasesRefs + "，要求 1（宿主 IL 已漂移）";
            
            
            // 宿主当前版本恰一处单参构造引用，故阈值收紧为恰等于 1；转译侧五指令精确匹配才是生效门。
            int dictCtorRefs = CountComparerDictCtorRefs(aliasMethod);
            if (dictCtorRefs != 1)
                return "G9001 AliasDeduplicatedEntries 的 Dictionary<string,string>(IEqualityComparer<string>) 单参构造锚点计数应为 1（计数=" + dictCtorRefs + "，宿主 IL 已漂移）";
            return null;
        }

        private static int TokenCount(MethodBase host, int token)
        {
            if (host == null) return -1;
            MethodBody body;
            try { body = host.GetMethodBody(); }
            catch (Exception) { return -1; }
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            byte b0 = (byte)token, b1 = (byte)(token >> 8), b2 = (byte)(token >> 16), b3 = (byte)(token >> 24);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            return n;
        }

        // 跨程序集构造禁用裸 MetadataToken 计数（定义侧 MethodDef 与引用侧 MemberRef 恒不等）：
        
        private static int CountComparerDictCtorRefs(MethodBase host)
        {
            if (host == null) return -1;
            MethodBody body;
            try { body = host.GetMethodBody(); }
            catch (Exception) { return -1; }
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            Module mod = host.Module;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; }
            catch (Exception) { ta = null; }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; }
            catch (Exception) { ma = null; }
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x73) continue; 
                MemberInfo mi = null;
                try { mi = mod.ResolveMember(BitConverter.ToInt32(il, i + 1), ta, ma); }
                catch (Exception) { mi = null; }
                ConstructorInfo ci = mi as ConstructorInfo;
                if (ci == null) continue;
                ParameterInfo[] ps = ci.GetParameters();
                if (ci.DeclaringType == typeof(Dictionary<string, string>)
                    && ps.Length == 1
                    && ps[0].ParameterType == typeof(IEqualityComparer<string>)) n++;
            }
            return n;
        }

        private static bool IsOrdinalCall(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null) return false;
            return mi.Name == "get_Ordinal" && mi.DeclaringType == typeof(StringComparer)
                && mi.IsStatic && mi.GetParameters().Length == 0;
        }

        private static bool IsDictCtor(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Newobj) return false;
            ConstructorInfo ci = c.operand as ConstructorInfo;
            if (ci == null) return false;
            ParameterInfo[] ps = ci.GetParameters();
            return ci.DeclaringType == typeof(Dictionary<string, string>)
                && ps.Length == 1
                && ps[0].ParameterType == typeof(IEqualityComparer<string>);
        }

        // 先 IL.Copy 快照再改副本；锚点不唯一/被替换指令带 label 一律交还未改快照；
        // 改写中途异常已动副本时改交 IL.Copy(instructions) 的未改副本，绝不交回半改写流。
        private static IEnumerable<CodeInstruction> TranspilerAlias(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> snapshot = null;
            bool mutated = false;
            try
            {
                Resolve();
                queries++;
                snapshot = IL.Copy(instructions);
                if (snapshot == null) { fallbacks++; return instructions; }
                if (aliasMethod == null || entriesField == null || hashesGetter == null
                    || entryCountGetter == null || hashesCountGetter == null
                    || mathMinMethod == null || ordinalGetter == null || dictCtorCapacity == null)
                { fallbacks++; return snapshot; }
                int matches = 0, at = -1;
                for (int i = 0; i + 4 < snapshot.Count; i++)
                {
                    if (snapshot[i].opcode != OpCodes.Ldloc_0) continue;
                    if (snapshot[i + 1].opcode != OpCodes.Brtrue_S) continue;
                    if (!IsOrdinalCall(snapshot[i + 2])) continue;
                    if (!IsDictCtor(snapshot[i + 3])) continue;
                    if (snapshot[i + 4].opcode != OpCodes.Stloc_0) continue;
                    matches++;
                    at = i;
                }
                if (matches != 1 || at < 0) { fallbacks++; return snapshot; }
                if (snapshot[at + 2].labels.Count != 0 || snapshot[at + 3].labels.Count != 0 ||
                    (snapshot[at + 2].blocks != null && snapshot[at + 2].blocks.Count > 0) ||
                    (snapshot[at + 3].blocks != null && snapshot[at + 3].blocks.Count > 0))
                { fallbacks++; return snapshot; }
                List<CodeInstruction> repl = new List<CodeInstruction>(9);
                repl.Add(new CodeInstruction(OpCodes.Ldarg_0));
                repl.Add(new CodeInstruction(OpCodes.Ldfld, entriesField));
                repl.Add(new CodeInstruction(OpCodes.Callvirt, entryCountGetter));
                repl.Add(new CodeInstruction(OpCodes.Ldarg_0));
                repl.Add(new CodeInstruction(OpCodes.Call, hashesGetter));
                repl.Add(new CodeInstruction(OpCodes.Callvirt, hashesCountGetter));
                repl.Add(new CodeInstruction(OpCodes.Call, mathMinMethod));
                repl.Add(new CodeInstruction(OpCodes.Call, ordinalGetter));
                repl.Add(new CodeInstruction(OpCodes.Newobj, dictCtorCapacity));
                mutated = true;
                snapshot.RemoveRange(at + 2, 2);
                snapshot.InsertRange(at + 2, repl);
                hits++;
                return snapshot;
            }
            catch (Exception)
            {
                fallbacks++;
                if (!mutated && snapshot != null) return snapshot;
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions; }
            }
        }

        public static string Report()
        {
            return "G9001 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries;
        }
    }
}
