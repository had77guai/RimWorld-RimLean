using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace RimLean
{
    // =====================================================================
    // G1203 · 星球图层线的材质按「这个 def + 这个线色」记一次
    
    //
    // 1.7 宿主实读核对（属性 getter 的材质取值路径）。
    //
    // ⚠ 本条针对的是「WorldObjectDef.WorldLineMaterial 属性 getter」，
    
    //   1.7 实读结论（**不是**拿点名对象的瑕疵抹掉成本）：
    //     · `Verse.WorldObjectDef` 在 1.7 里**根本不存在**；
    //       全程序集 16,214 个类型里只有 `RimWorld.WorldObjectDef`（命名空间是 RimWorld）。
    //     · `WorldLineMaterial` / `WorldLineMaterialHighVis` 这两个属性
    //       **不在** WorldObjectDef 上，而在 `RimWorld.PlanetLayerDef` 上
    //       （全程序集按名扫描，只命中这两个）。
    
    
    //       不是成本现场 —— 成本确实落在 PlanetLayerDef 的那两个 getter 上。
    //   ⇒ 点名清单有笔误，但**成本断言是真的**，因此不判为不成立，按成本现场施工。
    //
    // 本条涉及 1 条路径，本模块消除的正是它（星球视图画线路径）：
    
    
    //
    // 1.7 IL 实读证据（自写指令解码器，正/负对照自证：
    
    //   正对照 100 / 182 条；负对照 6 条编造成员全 0）：
    //
    //   get_WorldLineMaterial()
    
    
    
    
    
    
    //   get_WorldLineMaterialHighVis() 形状逐字相同，只是换成
    //     GenDraw::OneSidedLineOpaqueTexPath + ShaderDatabase::WorldOverlayAdditiveTwoSided
    //
    //   ⇒ 两次调用之间唯一会变的输入**只有 lineColor**：路径与 shader 都是静态常量。
    
    //     同一请求命中时返回的就是**同一个** Material 实例
    
    //   ⇒ 「记住 (def, lineColor) → Material」与每次重算 MatFrom **返回值逐字相同**。
    //   ⇒ 真正被省掉的是 MatFrom 开头那次 ContentFinder<Texture2D>.Get(path)
    //     —— 全 mod 倒序遍历 + Resources.Load + 逐 bundle 盲试
    
    //       仪器自带正对照 627>0 / 负对照 0 / 解码故障 0/0/0）。
    //
    // 本模块做什么：
    //   给「这个 PlanetLayerDef 用这个线色，上次算出来的材质是什么」记一笔。
    //   下次访问时先读出当前 lineColor 的四个分量逐个比：
    //     四个分量全同且记过 ⇒ 直接回上次那个材质，原版那次 MatFrom 整趟不做；
    //     线色变了 / 没记过 ⇒ 放行原版重算。
    //
    // 为什么这不是「缩小功能」：
    //   返回值是同一个 Material 对象（MatFrom 本来就缓存同请求）。
    //   别的代码若就地改了这个共享材质的颜色，原版下一次调用拿到的
    //   **也是同一个已被改过的实例** ⇒ 行为一致，不存在「省掉成本导致颜色回退」。
    //
    // ⚠ 三条安全阀（写进 ContractDescription 末句）：
    //   ① **空结果一律不记**：拿不到材质时原版每次重算，本模块不缓存失败。
    //   ② 表有上限（256）：触顶即整表作废重算。
    //   ③ 线色逐分量比对：颜色被改动即自动失效重算，不存在「改色后仍沿用旧材质」。
    //
    // 逐项排除：
    
    //   · 不是「对象不存在」：成本确实存在，世界视图画线逐段取材质。
    //   · 不是「机制性不可行」：托管属性 getter 本身即入口点。
    //   · 不是「行为风险不可接受」：命中时回的是同一个 Material 实例；未命中时与原版逐字相同。
    //
    // 生效条件：本机制**不含**任何时间窗口 / 节奏门 / 计数门。
    //   触发条件只有「这个 def 实例的这个线色已经算过一次」，
    //   与 tick 节奏、GenTicks、帧率全部解耦 ⇒ 不存在静默空转。
    // =====================================================================
    [LeanModule("G1203", "星球图层线的材质按 def 与线色记一次", 2, HostGen.V17)]
    public static class G1203
    {
        public static ModuleState State;
        public const string ContractId = "G1203.A0.planet-layer-line-mat-memo.v1";
        public const string ContractDescription =
            "改什么：星球视图上画路线/高亮线时，每取一段线的材质，游戏都会\n"
            + "现算一次「按这条线色去拿材质」——而这个拿法开头就要到全部 mod 里\n"
            + "把那张线纹理找一遍（倒序翻 mod 清单、全没找到再让 Unity 原生找、\n"
            + "再不行逐个资源包逐种扩展名盲试）。线色每个图层定义是固定的，\n"
            + "纹理和着色器更是全局常量，于是同一段线每帧重复付这一整趟。\n"
            + "怎么走：1.7 的指令层面逐条读过，那两个属性各 7 条指令，\n"
            + "唯一会变的输入只有「这个图层定义的线色」，路径与着色器都是静态常量；\n"
            + "而取材质那个函数本来自己就按请求缓存、命中时回的是同一个材质对象。\n"
            + "\n"
            + "覆盖条目（合并并入）：\n"
            + "  该条目原由 G1396 承载。因两者在 PlanetLayerDef::get_WorldLineMaterial 与\n"
            + "  ::get_WorldLineMaterialHighVis 上**机制实质重复**（都是给这两个只读 getter 加\n"
            + "  前缀记忆化「(def 实例 → Material)」，同一成本、同一目标、同一形态），经\n"
            + "  合并裁定为保留本模块。\n"
            + "  该条目连同覆盖范围并入本模块；G1396 已按 `Targets` 返回空数组停用运行期挂载，\n"
            + "  未删未改名，源码与历史可审计。\n"
            + "  ⚠ 合并后本模块缓存键**补上 slot 维度**（0=普通线 / 1=HighVis）\n"
            + "    合并前键只有 def 实例一维，而两个 getter 共用同一个 lineColor 字段 ⇒ 先跑哪条\n"
            + "    另一条就会命中同一条 Entry，HighVis 会拿到普通/透明材质。现按分槽键各自命中。\n"
            + "本模块没有实测帧时间数字。\n"
            + "好处：同一个图层、同一个线色，算过一次就直接回上次那个材质，\n"
            + "那次全 mod 找纹理不再重复付。\n"
            + "线色按四个分量逐个比：颜色一改就自动变成不命中、重新去算，\n"
            + "不会拿着旧材质画新颜色。别的代码就地改了共享材质颜色也一样——\n"
            + "原版下一次拿到的本来就是同一个已被改过的实例。\n"
            + "不改变什么：拿不到材质时照原版每次重算，不缓存失败。\n"
            + "安全网：锚点在真程序集上按「方法体长度 27 + 声明类型全名 + 零参数 +\n"
            + "返回 Material + 体内 MaterialPool::MatFrom 恰好 1 次 +\n"
            + "PlanetLayerDef::lineColor 恰好 1 次」逐项核对，\n"
            + "并自带负对照（同样零参数、同样返回 UnityEngine.Object 的\n"
            + "StyleItemDef::get_Icon 体内这两个记号必须**恰好 0 次**，其方法体长度必须是 47），\n"
            + "否则计数判据无法区分同类属性 getter；任一条不成立 ⇒ 整模块不挂载。\n"
            + "读不到线色字段、或补丁体抛异常，一律放行原版。\n"
            + "安全阀：缓存条目上限 256 条，触顶即**整表作废**；此后每一次取材质都要重付一次全 mod 找纹理链，该成本复现。";

        // ── 1.7 实测常量（取自 1.7 IL 实读，见文件头）────────────────────────
        private const int AnchorIlBytes       = 27;
        private const int AnchorMatFromCalls  = 1;   // 体内 MaterialPool::MatFrom 次数
        private const int AnchorLineColorRefs = 1;   // 体内 PlanetLayerDef::lineColor 字段引用次数
        private const int NegIconIlBytes      = 47;  // 负对照 StyleItemDef::get_Icon
        private const int NegMarkerCalls      = 0;   // 负对照体内两个记号必须 0 次

        private const int CacheCap = 256;

        private sealed class Entry
        {
            public float R, G, B, A;
            public Material Mat;
        }

        
        //   问题：Cache 的键**只有 def 实例一维**，而 lineColor 对 get_WorldLineMaterial 与
        //   get_WorldLineMaterialHighVis 是**同一个字段**，两个 getter 的其它输入（贴图路径 / shader）
        //   是静态常量且**不同** ⇒ 先跑的 getter 把条目写进缓存，另一个 getter 命中同一条 Entry，
        //   **HighVis 会拿到普通/透明材质**（该用加色双面材质的地方画成透明线）。
        //   修法＝按 G1396 已验证的 (def, slot) 分槽设计补上 slot 维度：每个 def 实例挂一条
        //   长度 SlotCount 的 Entry 数组，slot 0 = 普通线、slot 1 = HighVis，两个 getter 各自命中自己那条。
        
        private const int SlotCount = 2;
        private const int SlotPlain = 0;   // RimWorld.PlanetLayerDef::get_WorldLineMaterial
        private const int SlotHighVis = 1; // RimWorld.PlanetLayerDef::get_WorldLineMaterialHighVis

        private sealed class RefComparer : IEqualityComparer<object>
        {
            public static readonly RefComparer Inst = new RefComparer();
            public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
            public int GetHashCode(object obj) { return RuntimeHelpers.GetHashCode(obj); }
        }

        
        private static readonly Dictionary<object, Entry[]> Cache =
            new Dictionary<object, Entry[]>(16, RefComparer.Inst);

        // 并发安全：Cache 的所有读写（PrefixCore / PostfixCore 回填 / Clear / Diagnostics）共用同一把锁。
        private static readonly object CacheGate = new object();

        private static FieldInfo fLineColor;
        private static Func<object, Color> lineColorGetter;
        private static bool validated;

        private static long calls, hits, misses, faults;

        // ★ 探针：Slot=157，四槽打点见 PrefixCore（与缓存分槽 SlotPlain/SlotHighVis 无关；Probe.S2SlotsReady 门控）。
        private const int Slot = 155;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodBase T(string method)
        {
            Type t = AccessTools.TypeByName("RimWorld.PlanetLayerDef");
            if (t == null) return null;
            return AccessTools.Method(t, method, new Type[0]);
        }

        public static MethodBase Target() { return T("get_WorldLineMaterial"); }

        public static MethodBase[] Targets()
        {
            MethodBase a = T("get_WorldLineMaterial");
            MethodBase b = T("get_WorldLineMaterialHighVis");
            System.Collections.Generic.List<MethodBase> keep =
                new System.Collections.Generic.List<MethodBase>();
            if (a != null) keep.Add(a);
            if (b != null) keep.Add(b);
            return keep.ToArray();
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            // ⚠ 两个 getter 必须走**各自的 slot 入口**：补 slot 维度后，若两者共用同一个
            //   Prefix/Postfix，就无法在运行时知道当前调的是哪条 getter，分槽键也就白补了。
            //   （slot 由本模块的两个薄封装以常量传入 —— Harmony 无法注入自定义 int 参数，
            //   它只注入 __instance / __result 等保留名；此约定与 G1396 的 PrefixCore 相同。）
            MethodBase a = T("get_WorldLineMaterial");
            MethodBase b = T("get_WorldLineMaterialHighVis");
            if (a != null)
                harmony.Patch(a,
                    prefix:  new HarmonyMethod(AccessTools.Method(typeof(G1203), nameof(Prefix))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(G1203), nameof(Postfix))));
            if (b != null)
                harmony.Patch(b,
                    prefix:  new HarmonyMethod(AccessTools.Method(typeof(G1203), nameof(PrefixHighVis))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(G1203), nameof(PostfixHighVis))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1203要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1203仅在宿主代际 1.7 上验证过";

            MethodBase a = T("get_WorldLineMaterial");
            MethodBase b = T("get_WorldLineMaterialHighVis");
            if (a == null || b == null)
                return "G1203两个线材质属性有解析不到（RimWorld.PlanetLayerDef::get_WorldLineMaterial / …HighVis）";

            Type pld = AccessTools.TypeByName("RimWorld.PlanetLayerDef");
            if (pld == null) return "G1203读不到 RimWorld.PlanetLayerDef（类型名解析失败）";
            fLineColor = pld.GetField("lineColor",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (fLineColor == null || fLineColor.FieldType != typeof(Color))
                return "G1203读不到 RimWorld.PlanetLayerDef.lineColor（Color 字段，判据无法进行）";
            try
            {
                var dm = new DynamicMethod("RimLeanLineColorGetter", typeof(Color),
                    new Type[] { typeof(object) }, typeof(G1203).Module, true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fLineColor);
                il.Emit(OpCodes.Ret);
                lineColorGetter = (Func<object, Color>)dm.CreateDelegate(typeof(Func<object, Color>));
            }
            catch (Exception) { lineColorGetter = null; }

            string r1 = Anchor(a, "get_WorldLineMaterial");
            if (r1 != null) return r1;
            string r2 = Anchor(b, "get_WorldLineMaterialHighVis");
            if (r2 != null) return r2;

            // ── 负对照：同样零参数、同样返回 UnityEngine.Object 的属性 getter ──
            Type sid = AccessTools.TypeByName("RimWorld.StyleItemDef");
            MethodBase neg = sid == null ? null : AccessTools.Method(sid, "get_Icon", new Type[0]);
            if (neg == null) return "G1203负对照目标解析不到（计数判据不足以区分同类属性 getter）";
            int negLen = IlLength(neg);
            if (negLen != NegIconIlBytes)
                return "G1203负对照 StyleItemDef::get_Icon 方法体长度=" + negLen + "，要求" + NegIconIlBytes;
            int negMat = CountRefs(neg, "Verse.MaterialPool", "MatFrom");
            int negColor = CountRefs(neg, "RimWorld.PlanetLayerDef", "lineColor");
            if (negMat != NegMarkerCalls || negColor != NegMarkerCalls)
                return "G1203负对照体内记号次数=" + negMat + "/" + negColor + "，要求 " +
                       NegMarkerCalls + "/" + NegMarkerCalls + "（负对照不成立：计数判据无法区分同类属性 getter）";

            validated = true;
            return null;
        }

        private static string Anchor(MethodBase m, string name)
        {
            string tag = "G1203原RimWorld.PlanetLayerDef::" + name;
            if (m.DeclaringType == null || m.DeclaringType.FullName != "RimWorld.PlanetLayerDef")
                return tag + "声明类型异常：" + (m.DeclaringType == null ? "(null)" : m.DeclaringType.FullName);
            MethodInfo mi = m as MethodInfo;
            if (mi == null) return tag + "不是方法";
            if (mi.ReturnType != typeof(Material)) return tag + "返回类型异常（应为 Material）";
            if (mi.IsStatic) return tag + "不应是静态方法";
            if (mi.GetParameters().Length != 0) return tag + "参数个数=" + mi.GetParameters().Length + "，要求0";
            int len = IlLength(m);
            if (len != AnchorIlBytes) return tag + "方法体长度=" + len + "，要求" + AnchorIlBytes;
            int nMat = CountRefs(m, "Verse.MaterialPool", "MatFrom");
            if (nMat != AnchorMatFromCalls)
                return tag + "体内 MaterialPool::MatFrom 次数=" + nMat + "，要求" + AnchorMatFromCalls + "（方法体形状已变）";
            int nColor = CountRefs(m, "RimWorld.PlanetLayerDef", "lineColor");
            if (nColor != AnchorLineColorRefs)
                return tag + "体内 lineColor 字段引用次数=" + nColor + "，要求" + AnchorLineColorRefs + "（方法体形状已变）";
            return null;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1203", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        
        /// ⚠ 泛型构造实例的 DeclaringType.FullName 含类型实参 ⇒ 先剥掉 "[[ … ]]" 再比。</summary>
        private static int CountRefs(MethodBase host, string typeName, string memberName)
        {
            if (host == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1203", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1203", e); }
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                bool isCall = (ins.OpCode == 0x28 || ins.OpCode == 0x6F || ins.OpCode == 0x73);
                bool isFld  = (ins.OpCode == 0x7B || ins.OpCode == 0x7C || ins.OpCode == 0x7D || ins.OpCode == 0x7E || ins.OpCode == 0x80);
                if (!isCall && !isFld) continue;
                MemberInfo mi;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, ta, ma, out mi, out error)) continue;
                if (mi == null || mi.Name != memberName) continue;
                Type dt = mi.DeclaringType;
                if (dt == null) continue;
                if (StripTypeArgs(dt.FullName) != typeName) continue;
                n++;
            }
            return n;
        }

        private static string StripTypeArgs(string full)
        {
            if (string.IsNullOrEmpty(full)) return full;
            int i = full.IndexOf("[[", StringComparison.Ordinal);
            if (i < 0) return full;
            int j = full.IndexOf("]]", i, StringComparison.Ordinal);
            if (j < 0) return full.Substring(0, i);
            return full.Substring(0, i) + full.Substring(j + 2);
        }

        // 槽 0 入口：get_WorldLineMaterial（普通线 / 透明材质）
        private static bool Prefix(object __instance, ref Material __result)
        {
            return PrefixCore(__instance, ref __result, SlotPlain);
        }

        // 槽 1 入口：get_WorldLineMaterialHighVis（高亮线 / 加色双面材质）
        private static bool PrefixHighVis(object __instance, ref Material __result)
        {
            return PrefixCore(__instance, ref __result, SlotHighVis);
        }

        private static bool PrefixCore(object __instance, ref Material __result, int slot)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (!validated || __instance == null || fLineColor == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                Color c = lineColorGetter != null
                    ? lineColorGetter(__instance)
                    : (Color)fLineColor.GetValue(__instance);
                // ★ 按 (def 实例, slot) 二维键取条目：两个 getter 各命中自己那条，互不干扰。
                // 并发安全：本段 Cache 读改与 PostfixCore 回填共用同一把 CacheGate 锁
                //（SlotOf 要求调用方已持锁；Monitor 可重入，这里不再对 SlotOf 内部单独加锁）。
                lock (CacheGate)
                {
                    Entry e = SlotOf(__instance, slot);
                    if (e != null && e.Mat != null &&
                        e.R == c.r && e.G == c.g && e.B == c.b && e.A == c.a)
                    {
                        hits++; if (meter) ModuleProbe.Hit(Slot);
                        __result = e.Mat;
                        return false;
                    }
                    misses++; if (meter) ModuleProbe.Miss(Slot);
                    if (Cache.Count >= CacheCap) { Cache.Clear(); }
                    Entry[] slots;
                    if (!Cache.TryGetValue(__instance, out slots) || slots == null)
                    {
                        slots = new Entry[SlotCount];
                        Cache[__instance] = slots;
                    }
                    slots[slot] = new Entry { R = c.r, G = c.g, B = c.b, A = c.a, Mat = null };
                    return true;
                }
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1203.星球线材质/" + Gate.Desc(e));
                return true;
            }
        }

        private static void Postfix(object __instance, ref Material __result, bool __runOriginal)
        {
            PostfixCore(__instance, __result, SlotPlain, __runOriginal);
        }

        private static void PostfixHighVis(object __instance, ref Material __result, bool __runOriginal)
        {
            PostfixCore(__instance, __result, SlotHighVis, __runOriginal);
        }

        private static void PostfixCore(object __instance, Material __result, int slot, bool __runOriginal)
        {
            try
            {
                // 并发安全：与 PrefixCore 一致先过 Gate 门（非主线程/已停用时不触共享表），
                // 回填读写与 PrefixCore 共用同一把 CacheGate 锁。门外返回仅少回填一次，下次未命中照常放行原版。
                if (!__runOriginal || !Gate.CanUse(State)) return;
                if (__instance == null || __result == null) return;
                lock (CacheGate)
                {
                    Entry e = SlotOf(__instance, slot);
                    if (e != null && e.Mat == null) { e.Mat = __result; }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1203", e); /* 纯观测，异常一律吞掉 */ }
        }

        /// <summary>取 (def 实例, slot) 这一格的条目；不存在返回 null。调用方须已持 CacheGate。
        /// ⚠ 槽位越界按「无条目」处理（fail-safe：退化成未命中 ⇒ 放行原版重算）。</summary>
        private static Entry SlotOf(object def, int slot)
        {
            Entry[] slots;
            if (def == null || slot < 0 || slot >= SlotCount) return null;
            if (!Cache.TryGetValue(def, out slots) || slots == null) return null;
            if (slot >= slots.Length) return null;
            return slots[slot];
        }

        public static void Clear()
        {
            calls = hits = misses = faults = 0;
            lock (CacheGate) { Cache.Clear(); }
        }

        public static string Report()
        {
            return "G1203 进入=" + calls + "｜命中缓存=" + hits + "｜未命中放行=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            int inTable;
            lock (CacheGate) { inTable = Cache.Count; }
            return "G1203 进入=" + calls + "｜命中缓存=" + hits + "｜未命中放行=" + misses +
                   "｜在表内=" + inTable + "｜故障=" + faults;
        }
    }
}
