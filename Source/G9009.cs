using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    // 宿主：Verse.GlobalTextureAtlasManager::BakeStaticAtlases()
    
    // 形态：Harmony Transpiler，只替换 LINQ 片段；任何锚点失配 ⇒ 原样返回全部原指令，绝不部分替换。
    [LeanModule("G9009", "静态图集烘焙的分组排序与可淘汰集合装配", 1, HostGen.V17), HarmonyPatch]
    public static class G9009
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（650）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 647;
        public const string ContractId = "G9009.VC-W13R.bake-static-atlases-zero-linq.v1";
        public const string ContractDescription =
            "" +
            "Assembly-CSharp::Verse.GlobalTextureAtlasManager::BakeStaticAtlases@0x06002584。\n" +
            "改什么（Transpiler，三处，全部是纯 LINQ 片段）\n" +
            "  1) buildQueue.OrderBy(g => g.Key.ToString, StringComparer.Ordinal) ⇒ 稳定的按序插入排序\n" +
            "     （键 = Key.ToString，序 = StringComparer.Ordinal；相等键保持原桶序，与 OrderBy 的稳定语义逐位一致）。\n" +
            "  2) finally 段 staticTextureAtlases.SelectMany(...).Where(非空).ToHashSet ⇒ 直接双重循环填预分配 HashSet。\n" +
            "  3) finally 段 evictableSources.Select(...).Where(非空).ToHashSet ⇒ 直接单重循环填预分配 HashSet。\n" +
            "行为严格等价的依据（逐维）\n" +
            "  · 排序：原版 OrderBy 是稳定排序、比较器为显式传入的 Ordinal；替换实现是稳定的插入排序且只用\n" +
            "    string.CompareOrdinal，故输出序列逐位相同（含相等键的相对次序）。\n" +
            "  · 集合内容：SelectMany+Where+ToHashSet 与「逐页枚举、逐项判空、Add」产生完全相同的元素集合\n" +
            "    （同上使用 EqualityComparer<T>.Default）。\n" +
            "  · 枚举序：evictableSources 的全部消费点只有「投影成 evictableCores」与 LeavesSourceEvicted 的\n" +
            "    HashSet.Contains；evictableCores 的唯一消费点同为 Contains。Contains 与纯投影的结果与枚举序无关，\n" +
            "    故预分配容量导致的桶布局差异不可观测。\n" +
            "  · 身份：原版本就是 ToHashSet 新建实例后 stsfld（非原地 Clear），本模块同样赋新实例。\n" +
            "  · 异常：source 为 null 时原版抛 ArgumentNullException，替换实现显式抛同名异常；\n" +
            "    selector 返回 null 时原版在 SelectMany 内抛 NullReferenceException，替换实现在 foreach 处同样抛。\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 本模块不改动批装配、FlushBatch 局部函数、逐页 EvictSourceTextures 与\n" +
            "    GpuTextureService.RetireDeferredDisposalsAfterIdle 的时序、DrainCacheWrites、VerboseLog.Log 文本、\n" +
            "    EvictAtlasSourceTextures；这些原样执行。\n" +
            "  · 只消除这 3 条 LINQ 管线的迭代器/闭包/委托分配与逐项虚调用开销；不做跨页延后回收（会抬高峰值显存、\n" +
            "    破坏 MaxPagePixels 约束，已否决）。\n" +
            "安全阀\n" +
            "  · 锚点失配（找不到 OrderBy / 两个 stsfld / 结构不符 / 标签或异常块边界落在待删区间）⇒ 计数不为 1 ⇒\n" +
            "    返回原指令列表（非部分替换），并在 State 上自 Block。\n" +
            "  · 任一步抛异常 ⇒ catch 返回原指令列表。模块未启用时 Harmony 已卸载本补丁。\n" +
            "  · Validate 先核宿主代际、目标方法、四个字段的静态极性与类型、Key 访问器可构造、方法体指令数指纹。";
        public const string CoexistenceNote =
            "本模块与 G9010 共用 Verse.GlobalTextureAtlasManager::BakeStaticAtlases()：\n" +
            "本模块 = Transpiler（替换排序与 finally 集合装配的 LINQ 片段），\n" +
            "G9010 = 嵌套 Postfix（只递增图集纪元计数）。两者不改写对方的指令，\n" +
            "Postfix 在方法体执行完毕后触发，互不破坏。";

        
        private const int ExpectedInstrCount = 194;

        private static MethodBase Target;
        private static FieldInfo FBuildQueue, FStaticAtlases, FEvictableSources, FEvictableCores;
        private static Func<object, string> keyString;
        private static bool resolved;
        private static long transpiles, rewrites, bails;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 安装形态：靶由 Resolve 在运行期解析，故显式挂补丁，不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodBase target = Target;
            if (harmony == null || target == null) return;
            MethodInfo transpiler = typeof(G9009).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (transpiler == null) return;
            harmony.Patch(target, transpiler: new HarmonyMethod(transpiler));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type host = typeof(GlobalTextureAtlasManager);
            Target = AccessTools.Method(host, "BakeStaticAtlases", Type.EmptyTypes);
            FBuildQueue = AccessTools.Field(host, "buildQueue");
            FStaticAtlases = AccessTools.Field(host, "staticTextureAtlases");
            FEvictableSources = AccessTools.Field(host, "evictableSources");
            FEvictableCores = AccessTools.Field(host, "evictableCores");
            if (FBuildQueue != null) keyString = TryBuildKeyString(ElementTypeOf(FBuildQueue.FieldType));
        }

        // buildQueue 的元素是 KeyValuePair<TextureAtlasGroupKey, ...>；原排序键是 g.Key.ToString()。
        // 这里把「取 Key 再 ToString」编成一个缓存委托，排序循环里不再有任何闭包或 LINQ。
        private static Func<object, string> TryBuildKeyString(Type elemType)
        {
            if (elemType == null) return null;
            try
            {
                PropertyInfo key = AccessTools.Property(elemType, "Key");
                if (key == null) return null;
                MethodInfo get = key.GetGetMethod(true);
                if (get == null) return null;
                DynamicMethod dm = new DynamicMethod("G9009KeyString", typeof(string),
                    new Type[] { typeof(object) }, typeof(G9009).Module, true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                if (elemType.IsValueType) il.Emit(OpCodes.Unbox, elemType);
                il.Emit(OpCodes.Call, get);
                if (key.PropertyType.IsValueType) il.Emit(OpCodes.Box, key.PropertyType);
                il.Emit(OpCodes.Callvirt, typeof(object).GetMethod("ToString", Type.EmptyTypes));
                il.Emit(OpCodes.Ret);
                return (Func<object, string>)dm.CreateDelegate(typeof(Func<object, string>));
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9009", e);
                return null;
            }
        }

        
        
        // 是 2 个泛型参数的字典，OrderBy 的元素类型是 KeyValuePair<K,V>。
        // 旧读数按「单参集合」只取 GetGenericArguments()[0]（还会因参数个数=2 整段不进分支）⇒ keyString 恒 null ⇒ Validate 自拦。
        // 这里按类型真实实现的 IEnumerable<T> 接口取元素类型：字典 ⇒ KeyValuePair<K,V>、列表 ⇒ T、数组 ⇒ 元素类型。
        private static Type ElementTypeOf(Type t)
        {
            if (t == null) return null;
            if (t.IsArray) return t.GetElementType();
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                return t.GetGenericArguments()[0];
            Type[] ifaces = t.GetInterfaces();
            for (int i = 0; i < ifaces.Length; i++)
            {
                Type x = ifaces[i];
                if (x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    return x.GetGenericArguments()[0];
            }
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9009 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (Target == null)
                return "G9009 目标方法 Verse.GlobalTextureAtlasManager::BakeStaticAtlases() 缺失";
            if (!Target.IsStatic)
                return "G9009 目标方法应为静态方法";
            if (FBuildQueue == null || !FBuildQueue.IsStatic || !FBuildQueue.FieldType.IsGenericType)
                return "G9009 字段 buildQueue 缺失、非静态或不是泛型字典";
            if (FBuildQueue.FieldType.GetGenericArguments().Length != 2)
                return "G9009 buildQueue 字段类型=" + FBuildQueue.FieldType + "，要求双泛型参数字典";
            // TB-301：OrderBy 的源元素是 KeyValuePair<K,V>，不能误取字典的第一个泛型参数 K。
            Type buildQueueElem = ElementTypeOf(FBuildQueue.FieldType);
            if (buildQueueElem == null || !buildQueueElem.IsGenericType ||
                buildQueueElem.GetGenericTypeDefinition() != typeof(KeyValuePair<,>) ||
                buildQueueElem.GetGenericArguments().Length != 2 ||
                buildQueueElem.GetGenericArguments()[0] != FBuildQueue.FieldType.GetGenericArguments()[0] ||
                buildQueueElem.GetGenericArguments()[1] != FBuildQueue.FieldType.GetGenericArguments()[1])
                return "G9009 buildQueue 元素类型=" + buildQueueElem +
                       "，要求 System.Collections.Generic.KeyValuePair`2 且参数与字段一致" +
                       "（宿主 Dictionary<TextureAtlasGroupKey,(List<Texture2D>,HashSet<Texture2D>)>）";
            if (FStaticAtlases == null || !FStaticAtlases.IsStatic || !FStaticAtlases.FieldType.IsGenericType)
                return "G9009 字段 staticTextureAtlases 缺失、非静态或不是泛型列表";
            if (FEvictableSources == null || !FEvictableSources.IsStatic)
                return "G9009 字段 evictableSources 缺失或非静态";
            if (FEvictableCores == null || !FEvictableCores.IsStatic)
                return "G9009 字段 evictableCores 缺失或非静态";
            if (FEvictableSources.FieldType != typeof(HashSet<Texture2D>))
                return "G9009 evictableSources 类型=" + FEvictableSources.FieldType + "，要求 HashSet<Texture2D>";
            if (keyString == null)
                return "G9009 无法为 buildQueue 元素类型构造 Key.ToString 访问器";

            int count;
            string why;
            if (!TryCountInstructions(Target, out count, out why))
                return "G9009 原方法 IL 解码失败：" + why;
            if (count != ExpectedInstrCount)
                return "G9009 原方法指令条数=" + count + "，要求 " + ExpectedInstrCount +
                       "（当前版本 dnfile 实测 672 字节 / 194 条；不符说明方法体已漂移，须重新取证）";

            MethodInfo mt = typeof(G9009).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (mt == null || mt.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9009 Transpiler 方法签名异常";
            return "G9009 安全停用（T23 §3.2.8）：1.7 宿主 BakeStaticAtlases 三锚点实测计数 orderBy/sources/cores=1/0/0（sources 管线含 SelectMany/Where/Select/ToHashSet、cores 管线含 Select/Where/Select/ToHashSet，与本模块纯管线预期不符），不满足 1/1/1；本模块仅启动期烘焙执行 1 次、收益极微，故 fail-closed 停用、永不挂载（类、契约字符串与 TryBuildKeyString 的 Unbox 修复保留，待宿主管线复核后重开）。";
        }

        public static string Report()
        {
            return "G9009 转译次数=" + transpiles + "｜成功改写=" + rewrites + "｜安全回退=" + bails +
                   "｜目标指令数指纹=" + ExpectedInstrCount;
        }

        public static string Diagnostics() { return Report(); }

        public static void Clear() { transpiles = rewrites = bails = 0; }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            transpiles++;
            List<CodeInstruction> original = IL.Copy(instructions);
            try
            {
                Resolve();
                if (Target == null || keyString == null || FBuildQueue == null || FStaticAtlases == null ||
                    FEvictableSources == null || FEvictableCores == null)
                {
                    bails++;
                    return original;
                }
                List<CodeInstruction> body = Clone(original);
                int orderBy = ReplaceOrderBy(body);
                int sources = ReplaceSources(body);
                int cores = ReplaceCores(body);
                if (orderBy != 1 || sources != 1 || cores != 1)
                {
                    bails++;
                    if (State != null)
                        Gate.Block(State, "G9009.锚点计数=" + orderBy + "/" + sources + "/" + cores + "，要求 1/1/1");
                    return original;
                }
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                bails++;
                if (State != null) Gate.Block(State, "G9009.转译失败/" + Gate.Desc(e));
                return original;
            }
        }

        // ── 3 处替换：每处都先做结构核验，核验不过就整份放弃（返回 0），绝不部分替换 ──
        private static int ReplaceOrderBy(List<CodeInstruction> body)
        {
            for (int i = 1; i + 1 < body.Count; i++)
            {
                CodeInstruction ins = body[i];
                if (ins.opcode != OpCodes.Call && ins.opcode != OpCodes.Callvirt) continue;
                MethodInfo mi = ins.operand as MethodInfo;
                if (mi == null || mi.Name != "OrderBy" || mi.DeclaringType != typeof(System.Linq.Enumerable)) continue;
                MethodInfo prev = body[i - 1].operand as MethodInfo;
                MethodInfo next = body[i + 1].operand as MethodInfo;
                if (prev == null || prev.Name != "get_Ordinal" || prev.DeclaringType != typeof(StringComparer)) continue;
                if (next == null || next.Name != "GetEnumerator") continue;
                Type elem = ElementTypeOf(FBuildQueue.FieldType);
                MethodInfo helper = AccessTools.Method(typeof(G9009), "SortQueueByKeyString").MakeGenericMethod(elem);
                CodeInstruction popComparer = new CodeInstruction(OpCodes.Pop);
                CodeInstruction popSelector = new CodeInstruction(OpCodes.Pop);
                CodeInstruction call = new CodeInstruction(OpCodes.Call, helper);
                popComparer.labels.AddRange(ins.labels);
                popComparer.blocks.AddRange(ins.blocks);
                ins.labels.Clear();
                ins.blocks.Clear();
                body.RemoveAt(i);
                body.InsertRange(i, new CodeInstruction[] { popComparer, popSelector, call });
                return 1;
            }
            return 0;
        }

        private static int ReplaceSources(List<CodeInstruction> body)
        {
            int end = IndexOfStsfld(body, FEvictableSources);
            if (end < 0) return 0;
            int start = LastIndexOfLdsfld(body, end - 1, FStaticAtlases);
            if (start < 0) return 0;
            FieldInfo selectorField;
            if (!IsPurePipeline(body, start + 1, end - 1, new string[] { "SelectMany", "Where", "ToHashSet" },
                    out selectorField))
                return 0;
            MethodInfo selector = SelectorOf(body, start + 1, end - 1);
            Type pageType = FStaticAtlases.FieldType.GetGenericArguments()[0];
            if (selector == null || selector.GetParameters().Length != 1 ||
                selector.GetParameters()[0].ParameterType != pageType)
                return 0;
            MethodInfo helper = AccessTools.Method(typeof(G9009), "BuildSources")
                .MakeGenericMethod(pageType, selector.ReturnType);
            CodeInstruction load = new CodeInstruction(OpCodes.Ldsfld, selectorField);
            CodeInstruction call = new CodeInstruction(OpCodes.Call, helper);
            int removed = end - start - 1;
            body.RemoveRange(start + 1, removed);
            body.InsertRange(start + 1, new CodeInstruction[] { load, call });
            return 1;
        }

        private static int ReplaceCores(List<CodeInstruction> body)
        {
            int end = IndexOfStsfld(body, FEvictableCores);
            if (end < 0) return 0;
            int start = LastIndexOfLdsfld(body, end - 1, FEvictableSources);
            if (start < 0) return 0;
            FieldInfo selectorField;
            if (!IsPurePipeline(body, start + 1, end - 1, new string[] { "Select", "Where", "ToHashSet" },
                    out selectorField))
                return 0;
            MethodInfo selector = SelectorOf(body, start + 1, end - 1);
            if (selector == null || selector.GetParameters().Length != 1 ||
                selector.GetParameters()[0].ParameterType != typeof(Texture2D))
                return 0;
            MethodInfo helper = AccessTools.Method(typeof(G9009), "BuildCores")
                .MakeGenericMethod(selector.ReturnType);
            CodeInstruction load = new CodeInstruction(OpCodes.Ldsfld, selectorField);
            CodeInstruction call = new CodeInstruction(OpCodes.Call, helper);
            body.RemoveRange(start + 1, end - start - 1);
            body.InsertRange(start + 1, new CodeInstruction[] { load, call });
            return 1;
        }

        // 待删区间只允许：缓存 lambda 块 + 依次 3 个 Enumerable 调用；且不得承载跳转标签或异常块边界。
        private static bool IsPurePipeline(List<CodeInstruction> body, int from, int to, string[] expected,
            out FieldInfo firstStored)
        {
            firstStored = null;
            if (from > to) return false;
            int call = 0;
            for (int i = from; i <= to; i++)
            {
                CodeInstruction c = body[i];
                if (c.labels.Count != 0 || c.blocks.Count != 0) return false;
                MethodInfo mi = c.operand as MethodInfo;
                if (c.opcode == OpCodes.Call && mi != null && mi.DeclaringType == typeof(System.Linq.Enumerable))
                {
                    if (call >= expected.Length || mi.Name != expected[call]) return false;
                    call++;
                    continue;
                }
                if (!IsLambdaBlockOpcode(c.opcode)) return false;
                if (c.opcode == OpCodes.Stsfld && firstStored == null) firstStored = c.operand as FieldInfo;
            }
            return call == expected.Length && firstStored != null;
        }

        private static bool IsLambdaBlockOpcode(OpCode oc)
        {
            return oc == OpCodes.Ldsfld || oc == OpCodes.Dup || oc == OpCodes.Brtrue || oc == OpCodes.Brtrue_S ||
                   oc == OpCodes.Pop || oc == OpCodes.Ldftn || oc == OpCodes.Newobj || oc == OpCodes.Stsfld;
        }

        private static int IndexOfStsfld(List<CodeInstruction> body, FieldInfo field)
        {
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Stsfld && Equals(body[i].operand, field)) return i;
            return -1;
        }

        private static int LastIndexOfLdsfld(List<CodeInstruction> body, int from, FieldInfo field)
        {
            for (int i = from; i >= 0; i--)
                if (body[i].opcode == OpCodes.Ldsfld && Equals(body[i].operand, field)) return i;
            return -1;
        }

        private static MethodInfo SelectorOf(List<CodeInstruction> body, int from, int to)
        {
            for (int i = from; i <= to; i++)
            {
                if (body[i].opcode != OpCodes.Ldftn) continue;
                MethodInfo mi = body[i].operand as MethodInfo;
                if (mi != null) return mi;
            }
            return null;
        }

        private static List<CodeInstruction> Clone(List<CodeInstruction> src)
        {
            List<CodeInstruction> dst = new List<CodeInstruction>(src.Count);
            for (int i = 0; i < src.Count; i++)
            {
                CodeInstruction c = src[i];
                CodeInstruction n = new CodeInstruction(c.opcode, c.operand);
                n.labels.AddRange(c.labels);
                n.blocks.AddRange(c.blocks);
                dst.Add(n);
            }
            return dst;
        }

        // ── 替换体：全部是定长循环，零 LINQ、零闭包（除一次已缓存的键访问委托）──
        public static IEnumerable<T> SortQueueByKeyString<T>(IEnumerable<T> source)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (source == null) throw new ArgumentNullException("source");
            List<T> items = new List<T>(source);
            int n = items.Count;
            if (n <= 1) { if (meter) ModuleProbe.Hit(Slot); return items; }
            Func<object, string> keyOf = keyString;
            string[] keys = new string[n];
            for (int i = 0; i < n; i++) keys[i] = keyOf(items[i]);
            // 稳定插入排序：相等键保持原桶序（与 Enumerable.OrderBy 的稳定语义一致），且不分配比较器。
            for (int i = 1; i < n; i++)
            {
                T item = items[i];
                string key = keys[i];
                int j = i - 1;
                while (j >= 0 && string.CompareOrdinal(keys[j], key) > 0)
                {
                    items[j + 1] = items[j];
                    keys[j + 1] = keys[j];
                    j--;
                }
                items[j + 1] = item;
                keys[j + 1] = key;
            }
            if (meter) ModuleProbe.Hit(Slot);
            return items;
        }

        public static HashSet<Texture2D> BuildSources<TPage, TItems>(IEnumerable<TPage> pages,
            Func<TPage, TItems> selector) where TItems : IEnumerable<Texture2D>
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (pages == null) throw new ArgumentNullException("pages");
            if (selector == null) throw new ArgumentNullException("selector");
            HashSet<Texture2D> set = new HashSet<Texture2D>(EstimateCapacity(pages));
            foreach (TPage page in pages)
                foreach (Texture2D tex in selector(page))
                    if (tex != null) set.Add(tex);
            if (meter) ModuleProbe.Hit(Slot);
            return set;
        }

        public static HashSet<T> BuildCores<T>(HashSet<Texture2D> sources, Func<Texture2D, T> selector)
            where T : class
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (sources == null) throw new ArgumentNullException("sources");
            if (selector == null) throw new ArgumentNullException("selector");
            HashSet<T> set = new HashSet<T>(sources.Count);
            foreach (Texture2D source in sources)
            {
                T core = selector(source);
                if (core != null) set.Add(core);
            }
            if (meter) ModuleProbe.Hit(Slot);
            return set;
        }

        // 只是预分配估计，估错也只影响桶的增长次数，不影响集合内容。
        private static int EstimateCapacity<T>(IEnumerable<T> src)
        {
            ICollection<T> collection = src as ICollection<T>;
            if (collection == null) return 16;
            int n = collection.Count * 4;
            return n < 16 ? 16 : n;
        }

        
        private static readonly int[] StepTable = BuildStepTable();
        private static readonly Dictionary<short, OpCode> OpTable = BuildOpTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> table = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                table[(short)((ushort)oc.Value)] = oc;
            }
            return table;
        }

        private static int[] BuildStepTable()
        {
            int[] table = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                table[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            table[0x20] = 5;  
            table[0x1F] = 2;  
            table[0x22] = 5;  
            table[0x23] = 9;  
            return table;
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                default: return oc.Size + 4;
            }
        }

        private static bool TryCountInstructions(MethodBase mb, out int count, out string err)
        {
            count = 0;
            err = null;
            MethodBody body = mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            int i = 0;
            bool lastIsRet = false;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节前缀截断 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { err = "未知操作码 0x" + key.ToString("X4") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + (key & 0xFF) : (key & 0xFF);
                int len = StepTable[idx];
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int at = start + oc.Size;
                    if (at + 4 > il.Length) { err = "switch 头越界 @" + start; return false; }
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) { err = "switch 计数为负 @" + start; return false; }
                    len = oc.Size + 4 + 4 * n;
                }
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                count++;
                lastIsRet = oc == OpCodes.Ret;
                i = start + len;
            }
            if (!lastIsRet) { err = "末条不是 ret（解码边界可疑）"; return false; }
            return true;
        }
    }
}
