using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorldWaylith.Imgui;

namespace RimLean
{
    // =====================================================================
    // G9003 · 字体字形烘焙备胎复用（Bake 完整接管 + 乒乓双缓冲）
    //
    // ExactKey : RimWorld::RimWorldWaylith.Imgui.ImGuiTextMeshProBackend::Bake(
    
    // 挂载点   : 同上（HarmonyPrefix，完整接管后返回 false；另加一条只核验锚点、
    //            原样返回 IL 副本的 Transpiler，不改写任何指令）
    // 不挂载   : TouchBakes / TryCaptureAtlas / UploadAtlas（与上游图集路径独立）
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    //   public TmpFontMetrics metrics;                       // UnityStubs.Gui
    
    
    //   public ImFontBakedPtr baked;                         // Brutal.ImGui
    
    // 未命中才查 baked.FindGlyphNoFallback 并写入字典；可见字形才写 sentinel。
    //
    
    //   偏差一：三个调用方并非都传 previous。BakeNewFonts 传 null、Rebake 传 null，
    //           只有 TryCaptureAtlas 传 fonts[j] 并随即 fonts[j]= 返回值覆写。
    //           故备胎池只在 previous != null 时生效；previous == null 直接
    //           返回 true 放行原体新建（与原体逐字一致且无反射开销）。
    
    //           按后端分键 ConditionalWeakTable 无法取键。改以 previous 本身
    //           为弱键登记乒乓关系（见下），键随返回值被调用方接管而续命。
    //   偏差三：glyphs 是 initonly，只读字段初始容量无法靠反射替换字典对象
    
    //           自然扩容，复用实例靠 Clear() 保留已涨大的 buckets/entries。
    //   偏差四：ImFontPtr/ImFontBakedPtr 在 Brutal.ImGui.dll、TmpFontMetrics 在
    //           UnityStubs.dll，均不在 RimWorld.dll/Waylith.dll 内直接定义，
    //           故全部经反射按当前程序集类型解析，不新引程序集。
    //
    // 乒乓登记（一次性消费，保证备胎绝不是活字形）：
    //   Bake(previous=P) 出新 target=T 后登记 T -> P（P 即下一轮的备胎）；
    //   下一轮 Bake(previous=T) 取出并立即 Remove 登记、把 P 复位重填为新值，
    //   再登记 新值 -> T。Remove 在复用前发生：同一 previous 被重复调用时
    //   第二次取不到备胎、只能新建，绝不会把已成为活字形的实例再次 Clear。
    //   每份活字形至多对应一个备胎，备胎数受活字形数（当前 3-4 个字体）约束。
    //
    // 行为等价论证（逐维）：
    //   · 字段：复用前四字段全复位（metrics 默认值、sentinel 清零、baked 默认值、
    //     glyphs.Clear()），随后按原体同一赋值重写 metrics/baked 并全量重填字典；
    //     任何旧值不可能残留，与新建实例逐字段相同。
    
    
    
    //     ((uint)key-32)<=94 或 ((uint)key-160)<=95 的字，字典键值集合与哨兵
    //     与原文比特级一致；127..159 与全部 CJK 字仍完整查询插入。
    //   · 键集合快照：遍历前先把 previous.glyphs.Keys 快照成 List，target 与
    //     previous 恒不同实例（ReferenceEquals 守卫 + 登记不变式），快照只读、
    //     永不写 previous，调用方返回后覆写 fonts[i] 的时序不变。
    //   · 度量来源：每字仍调宿主原 BakeGlyph（Invoke(null,...)），从当前
    //     ImFontBakedPtr 实时计算；不缓存任何跨烘焙的字形度量，字体重栅格化
    //     后下一次 Bake 全量重填。
    //   · 异常：任何一步抛异常（反射不符、原生字形查询失败）即返回 true
    //     交还原体完整执行；备胎在复位/填充中途损坏只影响该闲置备胎，previous
    //     未被写入。
    //   · 明确不做：不挂 TouchBakes/TryCaptureAtlas/UploadAtlas；不替换 initonly
    //     glyphs 字典对象；不跨线程读取 ImFontBakedPtr；不持有任何强引用键表
    //     （备胎表为 ConditionalWeakTable，随活字形被 GC 一并回收）。
    // =====================================================================
    [LeanModule("G9003", "字形烘焙备胎复用", 2, HostGen.V17)]
    public static class G9003
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=清单行号（862）；打点见本模块补丁决策方法（Entered=守卫前入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 861;

        public const string ContractId = "G9003.ImGuiTextMeshProBackend.Bake.ping-pong-spare.v1";
        public const string ContractDescription =
            @"改什么：字体图集重烘焙时，宿主每次都新建一份字形字典从零容量反复扩容，并对刚烘焙完的191个常用字符在第二轮再查一遍。本模块在宿主烘焙入口完整接管：把上一轮退役的字形数据对象清空复用（字典容量保留）、四个字段全复位后按原样重填，并跳过该191字的重复查表。
            ";

        private static bool resolved;
        private static MethodInfo bakeMethod;
        private static MethodInfo bakeGlyphMethod;
        private static MethodInfo fontIsNullMethod;
        private static MethodInfo bakedIsNullMethod;
        private static MethodInfo getFontBakedMethod;
        private static MethodInfo ascentGetter;
        private static MethodInfo descentGetter;
        private static ConstructorInfo fontDataCtor;
        private static Type fontDataType;
        private static Type fontPtrType;
        private static FieldInfo metricsField;
        private static FieldInfo glyphsField;
        private static FieldInfo sentinelField;
        private static FieldInfo bakedField;
        private static FieldInfo metricsFoundField;
        private static FieldInfo metricsPixelSizeField;
        private static FieldInfo metricsAscentField;
        private static FieldInfo metricsDescentField;
        private static FieldInfo metricsLineHeightField;

        // 乒乓备胎表：键 = 当前活字形（返回值），值 = 其上一轮退役的备胎。一次性消费。
        private static ConditionalWeakTable<object, object> spareTable = new ConditionalWeakTable<object, object>();

        private static long queries, hits, fallbacks;
        private static long reusedSpares, freshTargets, skippedKeys, transpilerSnapshots, transpilerVerified;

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
                if (found != null) return null; // 同名同参数量重载，宁可 Block 也不猜
                found = all[i];
            }
            return found;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type backend = typeof(ImGuiTextMeshProBackend);
                bakeMethod = FindMethod(backend, "Bake", 2);
                bakeGlyphMethod = FindMethod(backend, "BakeGlyph", 2);
                if (bakeMethod != null)
                {
                    fontPtrType = bakeMethod.GetParameters()[0].ParameterType;
                    fontDataType = bakeMethod.ReturnType;
                }
                if (fontDataType != null)
                {
                    const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                    metricsField = fontDataType.GetField("metrics", flags);
                    glyphsField = fontDataType.GetField("glyphs", flags);
                    sentinelField = fontDataType.GetField("sentinel", flags);
                    bakedField = fontDataType.GetField("baked", flags);
                    fontDataCtor = fontDataType.GetConstructor(
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                        null, Type.EmptyTypes, null);
                }
                if (metricsField != null)
                {
                    Type metricsType = metricsField.FieldType;
                    const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                    metricsFoundField = metricsType.GetField("found", flags);
                    metricsPixelSizeField = metricsType.GetField("bakedPixelSize", flags);
                    metricsAscentField = metricsType.GetField("ascent", flags);
                    metricsDescentField = metricsType.GetField("descent", flags);
                    metricsLineHeightField = metricsType.GetField("lineHeight", flags);
                }
                if (fontPtrType != null)
                {
                    fontIsNullMethod = FindMethod(fontPtrType, "IsNull", 0);
                    Type extensions = fontPtrType.Assembly.GetType("Brutal.ImGuiApi.ImFontExtensions");
                    if (extensions != null) getFontBakedMethod = FindMethod(extensions, "GetFontBaked", 3);
                }
                if (bakedField != null)
                {
                    Type bakedType = bakedField.FieldType;
                    bakedIsNullMethod = FindMethod(bakedType, "IsNull", 0);
                    ascentGetter = bakedType.GetMethod("get_Ascent",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    descentGetter = bakedType.GetMethod("get_Descent",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                }
            }
            catch (Exception)
            {
                bakeMethod = null; bakeGlyphMethod = null; fontIsNullMethod = null;
                bakedIsNullMethod = null; getFontBakedMethod = null;
                ascentGetter = null; descentGetter = null; fontDataCtor = null;
                fontDataType = null; fontPtrType = null;
                metricsField = null; glyphsField = null; sentinelField = null; bakedField = null;
                metricsFoundField = null; metricsPixelSizeField = null;
                metricsAscentField = null; metricsDescentField = null; metricsLineHeightField = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return bakeMethod != null ? new MethodBase[] { bakeMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || bakeMethod == null) return;
            MethodInfo prefix = typeof(G9003).GetMethod("PrefixBake", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo transpiler = typeof(G9003).GetMethod("TranspilerBake", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix != null)
                harmony.Patch(bakeMethod, prefix: new HarmonyMethod(prefix),
                    transpiler: transpiler != null ? new HarmonyMethod(transpiler) : null);
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9003 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (bakeMethod == null) return "G9003 目标 Bake(ImFontPtr,FontData) 缺失";
            if (!bakeMethod.IsStatic) return "G9003 Bake 应为静态方法，实测为实例方法";
            if (bakeGlyphMethod == null) return "G9003 BakeGlyph(FontData,char) 缺失（等价性依据）";
            if (!bakeGlyphMethod.IsStatic) return "G9003 BakeGlyph 应为静态方法，实测为实例方法";
            if (fontDataType == null) return "G9003 Bake 返回类型 FontData 缺失";
            if (bakeMethod.ReturnType != fontDataType) return "G9003 Bake 返回类型与 FontData 不符";
            if (bakeMethod.GetParameters().Length != 2 || bakeMethod.GetParameters()[1].ParameterType != fontDataType)
                return "G9003 Bake 第2参应为 FontData，当前签名漂移";
            if (fontPtrType == null || !fontPtrType.IsValueType)
                return "G9003 Bake 第1参 ImFontPtr 应为值类型，当前签名漂移";
            if (metricsField == null || metricsField.IsStatic) return "G9003 FontData::metrics 缺失或为静态（应为实例字段）";
            if (glyphsField == null || glyphsField.IsStatic) return "G9003 FontData::glyphs 缺失或为静态（应为实例字段）";
            if (!typeof(IDictionary).IsAssignableFrom(glyphsField.FieldType))
                return "G9003 FontData::glyphs 类型不实现 IDictionary（当前应为 Dictionary<char,TmpGlyphMetrics>）";
            if (sentinelField == null || sentinelField.IsStatic) return "G9003 FontData::sentinel 缺失或为静态（应为实例字段）";
            if (bakedField == null || bakedField.IsStatic) return "G9003 FontData::baked 缺失或为静态（应为实例字段）";
            if (metricsFoundField == null || metricsFoundField.IsStatic) return "G9003 TmpFontMetrics::found 缺失或为静态";
            if (metricsPixelSizeField == null || metricsPixelSizeField.IsStatic) return "G9003 TmpFontMetrics::bakedPixelSize 缺失或为静态";
            if (metricsAscentField == null || metricsAscentField.IsStatic) return "G9003 TmpFontMetrics::ascent 缺失或为静态";
            if (metricsDescentField == null || metricsDescentField.IsStatic) return "G9003 TmpFontMetrics::descent 缺失或为静态";
            if (metricsLineHeightField == null || metricsLineHeightField.IsStatic) return "G9003 TmpFontMetrics::lineHeight 缺失或为静态";
            if (fontDataCtor == null) return "G9003 FontData 无参构造函数缺失";
            if (fontIsNullMethod == null || fontIsNullMethod.IsStatic) return "G9003 ImFontPtr::IsNull 应为实例方法，实测缺失或静态";
            if (fontIsNullMethod.ReturnType != typeof(bool)) return "G9003 ImFontPtr::IsNull 返回类型应为 bool";
            if (bakedIsNullMethod == null || bakedIsNullMethod.IsStatic) return "G9003 ImFontBakedPtr::IsNull 应为实例方法，实测缺失或静态";
            if (bakedIsNullMethod.ReturnType != typeof(bool)) return "G9003 ImFontBakedPtr::IsNull 返回类型应为 bool";
            if (getFontBakedMethod == null || !getFontBakedMethod.IsStatic) return "G9003 ImFontExtensions::GetFontBaked 应为静态方法，实测缺失或实例";
            ParameterInfo[] bakedParams = getFontBakedMethod.GetParameters();
            if (bakedParams.Length != 3 || bakedParams[0].ParameterType != fontPtrType
                || bakedParams[1].ParameterType != typeof(float) || bakedParams[2].ParameterType != typeof(float))
                return "G9003 GetFontBaked 签名应为 (ImFontPtr,float,float)，当前漂移";
            if (getFontBakedMethod.ReturnType != bakedField.FieldType)
                return "G9003 GetFontBaked 返回类型应与 FontData::baked 字段类型一致";
            if (ascentGetter == null || ascentGetter.IsStatic) return "G9003 ImFontBakedPtr::get_Ascent 缺失或为静态";
            if (descentGetter == null || descentGetter.IsStatic) return "G9003 ImFontBakedPtr::get_Descent 缺失或为静态";
            if (typeof(G9003).GetMethod("PrefixBake", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9003 Prefix 方法签名异常";
            if (typeof(G9003).GetMethod("TranspilerBake", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9003 Transpiler 方法签名异常";
            // 锚点核验：以下成员均在 RimWorld.dll 内定义，token 可直接比数值。
            int glyphRefs = TokenCount(bakeMethod, bakeGlyphMethod.MetadataToken);
            if (glyphRefs != 3)
                return "G9003 Bake 内 call BakeGlyph 锚点数=" + glyphRefs + "，要求 3（宿主 IL 已漂移）";
            int ctorRefs = TokenCount(bakeMethod, fontDataCtor.MetadataToken);
            if (ctorRefs != 1)
                return "G9003 Bake 内 new FontData 锚点数=" + ctorRefs + "，要求 1（宿主 IL 已漂移）";
            int bakedRefs = TokenCount(bakeMethod, bakedField.MetadataToken);
            if (bakedRefs != 1)
                return "G9003 Bake 内 stfld baked 锚点数=" + bakedRefs + "，要求 1（宿主 IL 已漂移）";
            int metricsRefs = TokenCount(bakeMethod, metricsField.MetadataToken);
            if (metricsRefs != 1)
                return "G9003 Bake 内 stfld metrics 锚点数=" + metricsRefs + "，要求 1（宿主 IL 已漂移）";
            int glyphsRefs = TokenCount(bakeMethod, glyphsField.MetadataToken);
            if (glyphsRefs != 1)
                return "G9003 Bake 内 ldfld glyphs 锚点数=" + glyphsRefs + "，要求 1（宿主 IL 已漂移）";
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

        private static object NewFontData()
        {
            freshTargets++;
            return Activator.CreateInstance(fontDataType, true);
        }

        // 四字段全复位：与新建实例的初始状态逐字段相同（字典 Clear 保留容量）。
        private static void ResetTarget(object target)
        {
            metricsField.SetValue(target, Activator.CreateInstance(metricsField.FieldType, true));
            bakedField.SetValue(target, Activator.CreateInstance(bakedField.FieldType, true));
            sentinelField.SetValue(target, '\0');
            IDictionary dict = glyphsField.GetValue(target) as IDictionary;
            if (dict != null) dict.Clear();
        }

        private static bool PrefixBake(object[] __args, ref object __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            queries++;
            try
            {
                if (__args == null || __args.Length != 2 || __args[0] == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (bakeGlyphMethod == null || fontDataCtor == null || fontDataType == null
                    || metricsField == null || glyphsField == null || sentinelField == null || bakedField == null
                    || metricsFoundField == null || metricsPixelSizeField == null
                    || metricsAscentField == null || metricsDescentField == null || metricsLineHeightField == null
                    || fontIsNullMethod == null || bakedIsNullMethod == null || getFontBakedMethod == null
                    || ascentGetter == null || descentGetter == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                object previous = __args[1];
                // 当前 BakeNewFonts/Rebake 传 null：无备胎可复用，直接放行原体新建。
                if (previous == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                object fontBoxed = __args[0];
                if ((bool)fontIsNullMethod.Invoke(fontBoxed, null))
                {
                    __result = NewFontData(); // 原体空字体分支：返回全新空 FontData
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                object bakedBoxed = getFontBakedMethod.Invoke(null, new object[] { fontBoxed, 48f, -1f });
                if (bakedBoxed == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if ((bool)bakedIsNullMethod.Invoke(bakedBoxed, null))
                {
                    __result = NewFontData(); // 原体烘焙为空分支：返回全新空 FontData
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                // 先快照旧字形键集合（只读 previous，此后永不写它）。
                IDictionary previousDict = glyphsField.GetValue(previous) as IDictionary;
                if (previousDict == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                List<char> keys = new List<char>(previousDict.Count);
                foreach (DictionaryEntry entry in previousDict) keys.Add((char)entry.Key);

                // 一次性消费备胎：取到即 Remove，重复调用同一 previous 时必走新建。
                object target = null;
                object spare;
                if (spareTable.TryGetValue(previous, out spare))
                {
                    spareTable.Remove(previous);
                    if (spare != null && !ReferenceEquals(spare, previous) && spare.GetType() == fontDataType)
                        target = spare;
                }
                if (target == null) target = NewFontData(); else reusedSpares++;
                if (ReferenceEquals(target, previous)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                ResetTarget(target);
                bakedField.SetValue(target, bakedBoxed);
                float ascent = (float)ascentGetter.Invoke(bakedBoxed, null);
                float descent = (float)descentGetter.Invoke(bakedBoxed, null);
                object metricsBoxed = Activator.CreateInstance(metricsField.FieldType, true);
                metricsFoundField.SetValue(metricsBoxed, true);
                metricsPixelSizeField.SetValue(metricsBoxed, 48f);
                metricsAscentField.SetValue(metricsBoxed, ascent);
                metricsDescentField.SetValue(metricsBoxed, descent);
                metricsLineHeightField.SetValue(metricsBoxed, ascent - descent);
                metricsField.SetValue(target, metricsBoxed);

                object[] glyphArgs = new object[] { target, (char)0 };
                for (int i = 32; i <= 126; i++) { glyphArgs[1] = (char)i; bakeGlyphMethod.Invoke(null, glyphArgs); }
                for (int j = 160; j <= 255; j++) { glyphArgs[1] = (char)j; bakeGlyphMethod.Invoke(null, glyphArgs); }
                for (int k = 0; k < keys.Count; k++)
                {
                    char key = keys[k];
                    uint ukey = (uint)key;
                    if (ukey - 32u <= 94u || ukey - 160u <= 95u) { skippedKeys++; continue; }
                    glyphArgs[1] = key;
                    bakeGlyphMethod.Invoke(null, glyphArgs);
                }

                IDictionary targetDict = glyphsField.GetValue(target) as IDictionary;
                if (targetDict == null || targetDict.Count < 191) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }

                // 登记乒乓：返回值成为下一轮 previous 时，本轮 previous 即其备胎。
                try { spareTable.Remove(target); spareTable.Add(target, previous); }
                catch (Exception) { }
                __result = target;
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                fallbacks++;
                return true;
            }
        }

        // 只核验 patch 期指令锚点并原样返回快照，不改写任何指令（保留原方法结构）。
        private static IEnumerable<CodeInstruction> TranspilerBake(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> snapshot = null;
            try
            {
                snapshot = IL.Copy(instructions);
                transpilerSnapshots++;
                if (bakeGlyphMethod == null)
                {
                    // bakeGlyphMethod 为 null：锚点不可核验属漂移信号，记 fallbacks 后照常返回快照。
                    fallbacks++;
                    return snapshot;
                }
                int glyphCalls = 0, bakedCalls = 0;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    CodeInstruction c = snapshot[i];
                    if (c == null || (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt)) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null) continue;
                    if (mi.Name == "BakeGlyph" && mi.DeclaringType == typeof(ImGuiTextMeshProBackend)
                        && mi.GetParameters().Length == 2) glyphCalls++;
                    else if (mi.Name == "GetFontBaked" && mi.GetParameters().Length == 3 && getFontBakedMethod != null && mi.DeclaringType == getFontBakedMethod.DeclaringType) bakedCalls++;
                }
                if (glyphCalls == 3 && bakedCalls == 1) transpilerVerified++;
                else fallbacks++;
                return snapshot;
            }
            catch (Exception)
            {
                fallbacks++;
                return snapshot ?? instructions;
            }
        }

        public static void Clear()
        {
            spareTable = new ConditionalWeakTable<object, object>();
        }

        public static string Report()
        {
            return "G9003 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " reused-spares=" + reusedSpares + " fresh-targets=" + freshTargets
                + " skipped-keys=" + skippedKeys
                + " transpiler-snapshots=" + transpilerSnapshots + " transpiler-verified=" + transpilerVerified;
        }
    }
}
