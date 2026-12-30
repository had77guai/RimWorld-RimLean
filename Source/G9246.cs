using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // ── G9246 · 书架检视串记忆化 ────────────────────────────────────────────────
    
    
    
    //   选中或悬停书架时，检视面板每帧重算一遍这 62 次调用与十余处插值串拼接。
    //
    // 方法体逐条读出的**全部输入面**（指纹必须覆盖它们，否则会读到过期串）：
    
    
    
    
    
    
    
    //   加上各处 Translator::Translate 的翻译器状态与开发者模式。
    // ⇒ 本模块指纹 = base 文本 + Spawned + storageGroup 引用 + 其 RenamableLabel/MemberCount
    //   + 藏书数 + 书上限 + 阅读加成 + 是否露天 + 语言探针 + DevMode，是上述输入面的**超集**。
    //
    // ★ base 文本为什么必须走**非虚调用**：当前元数据实读 ThingWithComps::GetInspectString
    //   为 mdVirtual=True（mdReuseSlot=True 的 override）。MethodInfo.Invoke 与委托都会虚分派，
    //   而 Building_Bookcase 自己的 override 正是本补丁的目标 ⇒ 会递归回本前缀、无限递归。
    //   原版在该方法体内发的是非虚 `call`，所以这里用 DynamicMethod 发同形的调用。
    
    //
    // ★ 等价性：目标方法体是纯函数（IL 里没有任何对宿主状态的写入、无随机数、无时间读取），
    //   命中期返回的串就是上一次在**同一输入面**下原版方法返回的串；任一维指纹不符即放行原版。
    // ★ 安全阀：指纹或缓存读取异常 ⇒ 记一次 fallback 并 return true 交还原生执行；
    //   调用期间状态变化（前缀指纹 != 后缀指纹）⇒ 丢弃不缓存，绝不写入可能过期的串。
    [LeanModule("G9246", "书架检视串记忆化", 1, HostGen.V17), HarmonyPatch]
    public static class G9246
    {
        public static ModuleState State;
        private const int Slot = 672;
        public const string ContractId = "G9246.VC-RH-BUILDING_ZONE_INSPECT_STRING.bookcase-memo.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.Building_Bookcase::GetInspectString@0x0600AAAE。" +
            "改什么：对该检视串做逐实例记忆化（ConditionalWeakTable 实例绑定、随对象 GC 回收），指纹覆盖方法体" +
            "实读的全部输入面（base 文本 / Spawned / storageGroup 及其两个读数 / 藏书数 / 书上限 / 阅读加成 /" +
            "是否露天 / 语言 / DevMode）；指纹全等即返回上次原版算出的串并跳过原方法体，否则放行原版并在后缀" +
            "按同一指纹回写。" +
            "安全：任何异常一律回落原生执行；调用期间状态变化即丢弃不缓存。";

        private sealed class Cached
        {
            public Key K;
            public string Result;
            public bool Valid;
        }

        // 前缀 → 后缀的交接：Armed=false 表示本次命中并由前缀短路，后缀必须立刻返回，
        // 不再重算一遍指纹（Harmony 在前缀短路时仍会调用后缀，不设这道标志会把收益抵消掉）。
        private struct Pending
        {
            public Key K;
            public bool Armed;
        }

        // 指纹的每个字段都对应上面列出的某一维输入面；比较全部用 ordinal / 引用相等，不用哈希，
        // 避免「哈希碰撞 ⇒ 返回过期串」这种不可见错误。
        private struct Key
        {
            public string BaseText;
            public string GroupLabel;
            public string Lang;
            public object Group;
            public int GroupMembers;
            public int Books;
            public int MaxBooks;
            public float ReadingBonus;
            public bool Spawned;
            public bool Outside;
            public bool Dev;

            public bool SameAs(ref Key o)
            {
                return Spawned == o.Spawned
                    && ReferenceEquals(Group, o.Group)
                    && GroupMembers == o.GroupMembers
                    && Books == o.Books
                    && MaxBooks == o.MaxBooks
                    && ReadingBonus == o.ReadingBonus
                    && Outside == o.Outside
                    && Dev == o.Dev
                    && string.Equals(GroupLabel, o.GroupLabel, StringComparison.Ordinal)
                    && string.Equals(Lang, o.Lang, StringComparison.Ordinal)
                    && string.Equals(BaseText, o.BaseText, StringComparison.Ordinal);
            }
        }

        // 弱键表：键是书架实例本身，书架被销毁后条目可回收，不延长宿主对象寿命。
        private static readonly ConditionalWeakTable<Building_Bookcase, Cached> Cache =
            new ConditionalWeakTable<Building_Bookcase, Cached>();

        private static MethodBase targetMethod;
        private static MethodInfo baseInspect;
        private static Func<ThingWithComps, string> baseInspectCall;
        private static FieldInfo fStorageGroup;
        private static bool resolved;

        private static long hits, misses, stores, discards, fallbacks;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type t = typeof(Building_Bookcase);
                MethodInfo hit = null;
                int sameName = 0;
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                     | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (m.Name != "GetInspectString") continue;
                    sameName++;
                    if (m.GetParameters().Length == 0 && m.ReturnType == typeof(string)) hit = m;
                }
                // 只认「恰好一个同名重载」，不按方法名假定单一形态（同名静态+实例并存是已知坑）。
                if (sameName == 1) targetMethod = hit;
                fStorageGroup = AccessTools.Field(t, "storageGroup");
                baseInspect = AccessTools.Method(typeof(ThingWithComps), "GetInspectString", Type.EmptyTypes);
                if (baseInspect != null && baseInspect.IsVirtual)
                {
                    DynamicMethod dm = new DynamicMethod("G9246_BaseInspect", typeof(string),
                        new Type[] { typeof(ThingWithComps) }, typeof(G9246).Module, true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Ldarg_0);
                    il.Emit(OpCodes.Call, baseInspect);
                    il.Emit(OpCodes.Ret);
                    baseInspectCall = (Func<ThingWithComps, string>)dm.CreateDelegate(typeof(Func<ThingWithComps, string>));
                }
            }
            catch (Exception)
            {
                targetMethod = null;
                baseInspect = null;
                baseInspectCall = null;
                fStorageGroup = null;
            }
        }

        // 指纹读取：顺序按「先廉价、后昂贵」排，失败路径越省越好。
        private static Key Read(Building_Bookcase inst)
        {
            Key k = new Key();
            k.Spawned = inst.Spawned;
            object sg = fStorageGroup.GetValue(inst);
            k.Group = sg;
            if (sg != null)
            {
                StorageGroup g = sg as StorageGroup;
                if (g == null) throw new InvalidOperationException("storageGroup 运行时类型不符");
                k.GroupLabel = g.RenamableLabel;
                k.GroupMembers = g.MemberCount;
            }
            IReadOnlyCollection<Book> held = inst.HeldBooks;
            k.Books = held != null ? held.Count : 0;
            k.MaxBooks = inst.MaximumBooks;
            k.ReadingBonus = inst.ReadingBonus;
            k.Outside = RegionAndRoomQuery.IsOutside(inst);
            // 语言探针：翻译器随语言/热加载词典变化，直接取一条本方法真会用的翻译作指纹，
            // 不依赖 LanguageDatabase 的内部类型形态（避免把易变字段名写进契约）。
            k.Lang = Translator.Translate("StorageGroupLabel");
            k.Dev = Prefs.DevMode;
            k.BaseText = baseInspectCall(inst);
            return k;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9246 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9246 目标方法缺失：Building_Bookcase::GetInspectString()";
            if (targetMethod.IsStatic)
                return "G9246 目标方法不再是实例方法，拒绝安装";
            if (fStorageGroup == null)
                return "G9246 反射成员缺失：Building_Bookcase.storageGroup";
            if (fStorageGroup.IsStatic)
                return "G9246 storageGroup 不再是实例字段（极性不符），拒绝安装";
            if (baseInspect == null)
                return "G9246 基类方法缺失：ThingWithComps::GetInspectString()";
            if (!baseInspect.IsVirtual)
                return "G9246 ThingWithComps::GetInspectString 不再是虚方法，非虚复刻的前提已变";
            if (baseInspectCall == null)
                return "G9246 非虚基类调用委托创建失败";
            MethodInfo pre = typeof(G9246).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9246 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool))
                return "G9246 Prefix 必须返回 bool 才能短路原方法";
            // 自校准锚点：codeSize 由两条独立路径给出并互相校验（框架的归一化 IL 读取 vs 方法体字节数）。
            
            int codeSize;
            string norm;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
                return "G9246 目标方法 IL 读取失败：" + err;
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null)
                return "G9246 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != codeSize)
                return "G9246 IL 长度两路不一致：" + (il == null ? -1 : il.Length) + " vs " + codeSize;
            if (body.LocalVariables.Count < 1)
                return "G9246 目标方法局部变量表为空，方法体形态已变";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Building_Bookcase __instance, ref string __result, out Pending __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = default(Pending);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                Key now = Read(__instance);
                Cached c;
                if (Cache.TryGetValue(__instance, out c) && c.Valid && now.SameAs(ref c.K))
                {
                    __result = c.Result;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                __state.K = now;
                __state.Armed = true;
                return true;
            }
            catch (Exception)
            {
                fallbacks++;
                return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Building_Bookcase __instance, string __result, Pending __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__instance == null) return;
            try
            {
                // 命中短路时 Harmony 仍会调本后缀 ⇒ 先看交接标志，命中路径绝不重算指纹。
                if (!__state.Armed) return;
                Key now = Read(__instance);
                // 调用期间输入面变了 ⇒ 这份结果对应的是中间态，丢弃，绝不写进缓存。
                if (!now.SameAs(ref __state.K)) { discards++; return; }
                Cached c = Cache.GetOrCreateValue(__instance);
                c.K = now;
                c.Result = __result;
                c.Valid = true;
                stores++;
            }
            catch (Exception)
            {
                fallbacks++;
            }
        }

        public static string Report()
        {
            return "G9246 hits=" + hits + " misses=" + misses + " stores=" + stores
                 + " discards=" + discards + " fallbacks=" + fallbacks;
        }
    }
}