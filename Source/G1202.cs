using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace RimLean
{
    // =====================================================================
    // G1202 · def 图标的查找结果按「这个 def 实例 + 这条路径」记一次
    
    //
    // 优化动机：这三个 getter 被逐帧 UI 反复访问，而结果只取决于 def 实例与路径。
    //
    // 本模块处理 3 个图标属性 getter，逐条消除，不留部分覆盖：
    
    
    
    //
    // 1.7 IL 实读证据（自写解码器，三重自校准全部通过）：
    
    //   全程序集 16,214 类型 / 91,557 方法 / 90,578 有方法体 / 2,336,255 指令 /
    
    //   正对照 MapUpdate=100 条、MatFrom 最大 182 条；负对照 6 条编造成员全 0）：
    //
    //   StyleItemDef::get_Icon
    
    
    
    
    //   HeadTypeDef::get_Icon
    
    
    //   BodyTypeDef::get_Icon
    
    
    //
    //   ⇒ 三个 getter 里**没有任何字段缓存**：每次访问都现拼一次字符串，
    //     然后把路径交给 ContentFinder<Texture2D>.Get —— 后者在 1.7 上是
    //     「从后往前逐 mod 翻字典 → 全 miss 再 Resources.Load → 再逐 bundle 试错」这一整串。
    
    //   ⇒ 全程序集实测 ContentFinder`1::Get 调用点 **627** 处
    //     （正对照 627>0 / 负对照 0 / 解码故障 0/0/0，计数可信）。
    //
    // 本模块做什么：
    //   给「这个 def 的这个图标路径，上次查出来的是什么」记一笔。
    //   下次访问时**照原版一模一样地把路径再拼一次**，然后比字符串：
    //     路径相同且上次查到过 ⇒ 直接回上次那个纹理，原版那次全 mod 扫描整趟不做；
    //     路径不同 / 没记过 / 上次查的是空 ⇒ 放行原版。
    //
    // 为什么这不是「缩小功能」：
    //   路径完全由 def 实例自己的字段决定（iconPath / texPath / graphicPath /
    //   bodyNakedGraphicPath），而这些字段在一次载入周期内不变；
    //   ContentFinder 查到的也是同一个资源。
    //   ⇒ 同一个实例 + 同一条路径，回的必然是同一个纹理对象。
    //   ⚠ 本模块**每次仍然重算路径**，就是为了让「mod 事后改了路径字段」这件事
    //     自动变成一次不命中（重查），而不是永远沿用旧答案。
    //     这一次字符串拼接很便宜（1 个小分配），换来的是表**自失效**。
    //
    // ⚠ 三条安全阀（写进 ContractDescription 末句）：
    //   ① **空结果一律不记**：查不到时原版每次都重查并按 reportFailure=真 打一条
    //      Log.Error；本模块保持逐次重查与逐次报错，不吞日志、不缓存失败。
    //   ② **noGraphic 提前放行**：StyleItemDef.noGraphic 为真时原版直接回
    //      BaseContent.ClearTex，根本不走查找链，本模块不插手。
    //   ③ 表有上限（512）：触顶即整表作废重查，比无限增长安全。
    //
    // 为什么这不是「缺陷不成立 / 非性能 / 机制不可行 / 行为风险」四种排除情形：
    //   A 不成立 —— 三个方法体在 1.7 活体上逐条读过，没有任何缓存字段。
    //   B 不成立 —— 该成本被列为「问题」，且逐帧 UI 菜单确实消费这些 Icon。
    //   C 不成立 —— 托管属性 getter 本身即入口点，无需引擎原生层改动。
    //   D 不成立 —— 命中时回的是同一个纹理对象；不命中与查不到时行为与原版逐字相同。
    //
    // 生效性核对：本机制**不含**任何时间窗口 / 节奏门 / 计数门。
    //   触发条件只有「这个 def 实例的这条路径已经查过一次」，与 tick 节奏、
    //   GenTicks、帧率全部解耦 ⇒ 不存在「窗口小于实际节奏导致静默空转」。
    // =====================================================================
    [LeanModule("G1202", "def 图标按实例与路径记一次查找结果", 2, HostGen.V17)]
    public static class G1202
    {
        public static ModuleState State;
        public const string ContractId = "G1202.A0.def-icon-memo.v1";
        public const string ContractDescription =
            "改什么：角色外观/发型/身体这类界面每次重绘图标时，游戏都会\n"
            + "现拼一条路径，然后把这条路径交给「到全部 mod 里去找这张图」的查找器；\n"
            + "查找器一次要倒着翻一遍所有 mod 的清单，全都没找到还要再让 Unity 原生去找一遍，\n"
            + "再不行就逐个资源包、逐种扩展名盲试。同一张图标、每帧、重复地付这一整趟。\n"
            + "怎么走：1.7 的指令层面逐条读过，StyleItemDef/HeadTypeDef/BodyTypeDef\n"
            + "这三个图标属性里**没有任何缓存字段**，每次访问都重新拼路径再走那条全 mod 查找链。\n"
            + "\n"
            + "本模块没有实测帧时间数字。\n"
            + "好处：同一个 def 的同一条路径，查过一次就直接回上次那个纹理，\n"
            + "整趟全 mod 扫描不再重复付。\n"
            + "每次仍然照原版重算一次路径再比字符串，所以 mod 事后改了路径字段\n"
            + "会自动变成不命中、重新去查，不会永远沿用旧答案。\n"
            + "不改变什么：命中时回的是同一个纹理对象；没记过或路径变了就照原版走。\n"
            + "查不到（空）一律不记表，于是原版每次重查、每次照旧打那条错误日志的行为原样保留，\n"
            + "既不吞日志也不缓存失败，资源后来补上了也能立刻查到。\n"
            + "外观 def 标了「无图形」时原版直接回空白图、根本不走查找链，本模块不插手。\n"
            + "安全网：锚点在真程序集上按「方法体长度 + 声明类型全名 + 零参数 + 返回类型 +\n"
            + "体内 String::Concat 恰好 1 次 + ContentFinder`1::Get 恰好 1 次」逐项核对，\n"
            + "并自带负对照（同样零参数、同样返回纹理对象的 PlanetLayerDef::get_WorldLineMaterial\n"
            + "体内这两个记号必须**恰好 0 次**，且其方法体长度必须是 27），\n"
            + "否则计数判据无法区分同类属性 getter；任一条不成立 ⇒ 整模块不挂载。\n"
            + "读不到 def 字段、或补丁体抛异常，一律放行原版。\n"
            + "安全阀：缓存条目上限 512 条，触顶即**整表作废**；此后每一次图标查找都要重付一次全 mod 查找链，成本复现。";

        // ── 1.7 实测常量（全部取自 IL 实读，见文件头）──────────────────────
        private const int StyleItemIlBytes   = 47;
        private const int HeadTypeIlBytes    = 23;
        private const int BodyTypeIlBytes    = 23;
        private const int AnchorConcatCalls  = 1;   // 体内 String::Concat 次数
        private const int AnchorFinderCalls  = 1;   // 体内 ContentFinder`1::Get 次数
        private const int NegWorldLineIlBytes = 27;  // 负对照 PlanetLayerDef::get_WorldLineMaterial
        private const int NegMarkerCalls     = 0;   // 负对照体内两个记号必须 0 次

        // ── 表 ──────────────────────────────────────────────────────────────
        private const int CacheCap = 512;

        private sealed class Entry
        {
            public string Path;
            public Texture2D Tex;
        }

        private sealed class RefComparer : IEqualityComparer<object>
        {
            public static readonly RefComparer Inst = new RefComparer();
            public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
            public int GetHashCode(object obj) { return RuntimeHelpers.GetHashCode(obj); }
        }

        private static readonly Dictionary<object, Entry> Cache =
            new Dictionary<object, Entry>(64, RefComparer.Inst);

        // 并发安全：Cache 的所有读写（Hit / PostfixIcon 回填 / Clear / Diagnostics）共用同一把锁。
        private static readonly object CacheGate = new object();

        private static FieldInfo fStyleNoGraphic, fStyleIconPath, fStyleTexPath;
        private static FieldInfo fHeadGraphicPath, fBodyNakedGraphicPath;
        private static bool validated;

        private static long calls, hits, misses, ran, noGraphic, filled, dropped, faults;

        // 探针槽位：Slot=manifest 行号(157)，四槽打点见三个 Prefix 与 Hit()（Probe.S2SlotsReady 门控）。
        private const int Slot = 154;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodBase T(string typeName, string method)
        {
            Type t = AccessTools.TypeByName(typeName);
            if (t == null) return null;
            return AccessTools.Method(t, method, new Type[0]);
        }

        public static MethodBase Target() { return T("RimWorld.StyleItemDef", "get_Icon"); }

        public static MethodBase[] Targets()
        {
            MethodBase[] all = new MethodBase[]
            {
                T("RimWorld.StyleItemDef", "get_Icon"),
                T("Verse.HeadTypeDef", "get_Icon"),
                T("RimWorld.BodyTypeDef", "get_Icon")
            };
            System.Collections.Generic.List<MethodBase> keep =
                new System.Collections.Generic.List<MethodBase>();
            foreach (MethodBase m in all) { if (m != null) keep.Add(m); }
            return keep.ToArray();
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase a = T("RimWorld.StyleItemDef", "get_Icon");
            MethodBase b = T("Verse.HeadTypeDef", "get_Icon");
            MethodBase c = T("RimWorld.BodyTypeDef", "get_Icon");
            if (a != null)
            {
                harmony.Patch(a,
                    prefix:  new HarmonyMethod(AccessTools.Method(typeof(G1202), nameof(PrefixStyleItem))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(G1202), nameof(PostfixIcon))));
            }
            if (b != null)
            {
                harmony.Patch(b,
                    prefix:  new HarmonyMethod(AccessTools.Method(typeof(G1202), nameof(PrefixHeadType))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(G1202), nameof(PostfixIcon))));
            }
            if (c != null)
            {
                harmony.Patch(c,
                    prefix:  new HarmonyMethod(AccessTools.Method(typeof(G1202), nameof(PrefixBodyType))),
                    postfix: new HarmonyMethod(AccessTools.Method(typeof(G1202), nameof(PostfixIcon))));
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1202要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1202仅在宿主代际 1.7 上验证过";

            MethodBase style = T("RimWorld.StyleItemDef", "get_Icon");
            MethodBase head  = T("Verse.HeadTypeDef", "get_Icon");
            MethodBase body  = T("RimWorld.BodyTypeDef", "get_Icon");
            if (style == null || head == null || body == null)
                return "G1202三个图标属性有解析不到（StyleItemDef/HeadTypeDef/BodyTypeDef::get_Icon）";

            // ── 前置字段（读不到就不可能复算路径 ⇒ 整模块不挂）────────────────
            fStyleNoGraphic  = Fld("RimWorld.StyleItemDef", "noGraphic", typeof(bool));
            fStyleIconPath   = Fld("RimWorld.StyleItemDef", "iconPath", typeof(string));
            fStyleTexPath    = Fld("RimWorld.StyleItemDef", "texPath", typeof(string));
            fHeadGraphicPath = Fld("Verse.HeadTypeDef", "graphicPath", typeof(string));
            fBodyNakedGraphicPath = Fld("RimWorld.BodyTypeDef", "bodyNakedGraphicPath", typeof(string));
            if (fStyleNoGraphic == null || fStyleIconPath == null || fStyleTexPath == null ||
                fHeadGraphicPath == null || fBodyNakedGraphicPath == null)
                return "G1202读不到复算路径所需的 def 字段（判据无法进行）";

            // ── 三个锚点逐项核对 ─────────────────────────────────────────────
            string r1 = Anchor(style, "RimWorld.StyleItemDef", "get_Icon", StyleItemIlBytes);
            if (r1 != null) return r1;
            string r2 = Anchor(head, "Verse.HeadTypeDef", "get_Icon", HeadTypeIlBytes);
            if (r2 != null) return r2;
            string r3 = Anchor(body, "RimWorld.BodyTypeDef", "get_Icon", BodyTypeIlBytes);
            if (r3 != null) return r3;

            // ── 负对照：同样零参数、同样返回 UnityEngine.Object 的属性 getter ──
            MethodBase neg = T("RimWorld.PlanetLayerDef", "get_WorldLineMaterial");
            if (neg == null) return "G1202负对照目标解析不到（计数判据不足以区分同类属性 getter）";
            int negLen = IlLength(neg);
            if (negLen != NegWorldLineIlBytes)
                return "G1202负对照 get_WorldLineMaterial 方法体长度=" + negLen + "，要求" + NegWorldLineIlBytes;
            int negConcat = CountRefs(neg, "System.String", "Concat");
            int negFinder = CountRefs(neg, "Verse.ContentFinder`1", "Get");
            if (negConcat != NegMarkerCalls || negFinder != NegMarkerCalls)
                return "G1202负对照体内记号次数=" + negConcat + "/" + negFinder + "，要求 " +
                       NegMarkerCalls + "/" + NegMarkerCalls + "（负对照不成立：计数判据无法区分同类属性 getter）";

            validated = true;
            return null;
        }

        private static FieldInfo Fld(string typeName, string field, Type want)
        {
            Type t = AccessTools.TypeByName(typeName);
            if (t == null) return null;
            FieldInfo f = t.GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f == null || f.FieldType != want) return null;
            return f;
        }

        /// <summary>单个锚点的形状核对：声明类型全名 + 零参 + 返回纹理 + 长度 + 两个记号次数。</summary>
        private static string Anchor(MethodBase m, string typeName, string name, int ilBytes)
        {
            string tag = "G1202原" + typeName + "::" + name;
            if (m.DeclaringType == null || m.DeclaringType.FullName != typeName)
                return tag + "声明类型异常：" + (m.DeclaringType == null ? "(null)" : m.DeclaringType.FullName);
            MethodInfo mi = m as MethodInfo;
            if (mi == null) return tag + "不是方法";
            if (mi.ReturnType != typeof(Texture2D)) return tag + "返回类型异常（应为 Texture2D）";
            if (mi.IsStatic) return tag + "不应是静态方法";
            if (mi.GetParameters().Length != 0) return tag + "参数个数=" + mi.GetParameters().Length + "，要求0";
            int len = IlLength(m);
            if (len != ilBytes) return tag + "方法体长度=" + len + "，要求" + ilBytes;
            int nConcat = CountRefs(m, "System.String", "Concat");
            if (nConcat != AnchorConcatCalls)
                return tag + "体内 String::Concat 次数=" + nConcat + "，要求" + AnchorConcatCalls + "（方法体形状已变）";
            int nFinder = CountRefs(m, "Verse.ContentFinder`1", "Get");
            if (nFinder != AnchorFinderCalls)
                return tag + "体内 ContentFinder`1::Get 次数=" + nFinder + "，要求" + AnchorFinderCalls + "（方法体形状已变）";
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
            catch (Exception e) { Probe.ReportException(Slot, "G1202", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>按名字扫一遍方法体的记号，不做裸 MetadataToken 比较。
        /// ⚠ 泛型构造实例的 DeclaringType.FullName 含类型实参（"…`1[[T, Asm, …]]"），
        ///   按全名比永不相等 ⇒ 这里先剥掉 "[[ … ]]" 再比。</summary>
        private static int CountRefs(MethodBase host, string typeName, string memberName)
        {
            if (host == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1202", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1202", e); }
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (!(ins.OpCode == 0x28 || ins.OpCode == 0x6F || ins.OpCode == 0x73)) continue;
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

        // ── 三个前缀：各自照原版把路径拼出来（这一段就是原版 IL 的直译）──────
        private static bool PrefixStyleItem(object __instance, ref Texture2D __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (!validated || __instance == null) { ran++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if ((bool)fStyleNoGraphic.GetValue(__instance)) { noGraphic++; if (meter) ModuleProbe.Miss(Slot); return true; }
                string iconPath = fStyleIconPath.GetValue(__instance) as string;
                string texPath  = fStyleTexPath.GetValue(__instance) as string;
                return Hit(__instance, iconPath ?? (texPath + "_south"), ref __result);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1202.StyleItemDef.Icon/" + Gate.Desc(e));
                return true;
            }
        }

        private static bool PrefixHeadType(object __instance, ref Texture2D __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (!validated || __instance == null) { ran++; if (meter) ModuleProbe.Miss(Slot); return true; }
                string graphicPath = fHeadGraphicPath.GetValue(__instance) as string;
                return Hit(__instance, graphicPath + "_south", ref __result);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1202.HeadTypeDef.Icon/" + Gate.Desc(e));
                return true;
            }
        }

        private static bool PrefixBodyType(object __instance, ref Texture2D __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (!validated || __instance == null) { ran++; if (meter) ModuleProbe.Miss(Slot); return true; }
                string naked = fBodyNakedGraphicPath.GetValue(__instance) as string;
                return Hit(__instance, naked + "_south", ref __result);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1202.BodyTypeDef.Icon/" + Gate.Desc(e));
                return true;
            }
        }

        /// <summary>命中 ⇒ 回表里的纹理并跳过原版；未命中 ⇒ 先占位再放行原版，由后置回填。</summary>
        private static bool Hit(object inst, string path, ref Texture2D __result)
        {
            bool meter = Probe.S2SlotsReady;
            lock (CacheGate)
            {
                Entry e;
                if (Cache.TryGetValue(inst, out e) && e.Tex != null &&
                    string.Equals(e.Path, path, StringComparison.Ordinal))
                {
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    __result = e.Tex;
                    return false;
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                if (Cache.Count >= CacheCap) { Cache.Clear(); dropped++; }
                Cache[inst] = new Entry { Path = path, Tex = null };
                return true;
            }
        }

        /// <summary>只观测、不改结果：把原版这次查到的纹理回填（空结果一律不回填）。</summary>
        private static void PostfixIcon(object __instance, ref Texture2D __result, bool __runOriginal)
        {
            try
            {
                // 并发安全：与三个 Prefix 一样先过 Gate 门（非主线程/已停用时不触共享表），
                // 回填读写与 Hit 共用同一把 CacheGate 锁。门外返回仅少回填一次，下帧未命中照常放行原版。
                if (!__runOriginal || !Gate.CanUse(State)) return;
                if (__instance == null || __result == null) return;
                lock (CacheGate)
                {
                    Entry e;
                    if (Cache.TryGetValue(__instance, out e) && e.Tex == null) { e.Tex = __result; filled++; }
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1202", e); /* 纯观测，异常一律吞掉 */ }
        }

        public static void Clear()
        {
            calls = hits = misses = ran = noGraphic = filled = dropped = faults = 0;
            lock (CacheGate) { Cache.Clear(); }
        }

        public static string Report()
        {
            return "G1202 进入=" + calls + "｜命中缓存=" + hits + "｜未命中放行=" + misses + "｜原版直回=" + ran + "｜无图形放行=" + noGraphic + "｜回填=" + filled + "｜表被重建=" + dropped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            int inTable;
            lock (CacheGate) { inTable = Cache.Count; }
            return "G1202 进入=" + calls + "｜命中缓存=" + hits + "｜未命中放行=" + misses +
                   "｜原版直回=" + ran + "｜无图形放行=" + noGraphic + "｜回填=" + filled +
                   "｜表被重建=" + dropped + "｜在表内=" + inTable + "｜故障=" + faults;
        }
    }
}
