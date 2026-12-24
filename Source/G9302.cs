// G9302：Dialog_NamePawn 构造器固定译文缓存（转译器形态）。




// Cancel / Accept / Mother / Father / RenamePerson / RenameAnimal / RenameMech / Randomize / Suggested / Gender。

// 只把该 call 的操作数原地换为助手并删后三指令，汇合标签留在替换点，两路按栈顶 key 分流。


//   2. 本文件按已确认的结构方案实现，语言指纹沿用 G532 的判据（双语言引用 + 双 dataIsLoaded + DevMode），
//      语言字段一律走反射读取并在 Validate 中校验静态极性（参照 G505/G532 的做法）；
//   3. 复核 Translator 全链：Translate（20 指令）= TryTranslate 命中直返，未命中先探
//      activeLanguage、再以 defaultLanguage.TryGetTextFromKey 回落（结果布尔被丢弃）、
//      DevMode 时再走 PseudoTranslated；TryTranslate（35 指令）在 activeLanguage 为空时
//      Log.Error 后以 key 原文直返，故助手在无活动语言时逐次回落原版以保日志次数等价；
//   4. PseudoTranslated（153 指令）被调方仅 Prefs.get_DevMode / String.Chars / StringBuilder.Append /
//      Char.ToString / String.Length / Object.ToString，无随机、无时钟，DevMode 分支可随终串一并缓存；
//      TryGetTextFromKey（35 指令）为纯字典查表（字典为空时先 LoadData 一次），CapitalizeFirst（77 指令）
//      被调方仅纯字符串运算。故终串只由（key，双语言内容，DevMode）决定，指纹五元组足以守卫缓存；
//   5. 残留：语言表在同引用实例上原地改写且 dataIsLoaded 不变时指纹查不出，陈旧终串可能被复用
//      （与 G532 同一判据；宿主正常切换或重载语言走新实例引用，不受此残留影响）；
//   6. 与全局 Translate 记忆化模块（如 G532）同装时命中收益重叠，但助手未命中仍逐字走原链计算，语义独立。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9302", "命名对话框固定文案译文与首字大写缓存", 3, HostGen.V17)]
    public static class G9302
    {
        public static ModuleState State;
        // ★ 探针：Slot=727（manifest 行号）；打点见 CachedTranslateCapitalize（Transpiler 注入的运行时替换体）（Entered=入口 / Fallback=guard 假放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 727;
        public const string ContractId = "G9302.DialogNamePawn.TranslateCapitalize.v1";
        public const string ContractDescription =
            "承载 ExactKey Assembly-CSharp::Verse.Dialog_NamePawn::.ctor(Pawn,NameFilter,NameFilter,Dictionary<NameFilter,List<string>>,string,string,string,string)@0x06003417 的构造期固定译文面（按当前程序集 IL 实读）：构造体内 9 个 Translator.Translate(string) 调用点后均跟 stloc.0、ldloc.s 0、TaggedString.CapitalizeFirst 三指令，涉及 10 个固定 key（Cancel、Accept、Mother、Father、RenamePerson、RenameAnimal、RenameMech、Randomize、Suggested、Gender）。转译器只把每处 Translate 的 call 操作数原地换成本模块助手 CachedTranslateCapitalize 并删后三指令，栈效果（进 string、出 TaggedString）与消费点一致；RenameAnimal 与 RenameMech 两路汇合于同一调用点，汇合标签留在替换点、助手按栈顶 key 分流。本模块完整覆盖上述 9 点：助手以五元指纹（activeLanguage 引用、defaultLanguage 引用、双语言 dataIsLoaded、Prefs.DevMode）守卫有界字典缓存终串（TaggedString），任一变整表重建；无活动语言时逐次回落原版（含原版日志面），模块未激活或入参空时同样回落原版。范围外不覆盖：体内另 2 处 GenText.CapitalizeFirst(string) 不在本目标面，pawn 动态描述（Formatted、父母关系、KindLabelIndefinite）不入缓存、原样构造。若与全局 Translate 记忆化模块同装，命中收益重叠但本助手未命中仍逐字走原链计算，语义独立。安全阀：Validate 自校准（五指令模式数须等于 Translate 调用总数且局部槽 0 类型为 TaggedString）不合即不挂载、零改动；转译器锚点或标签结构不合时整方法回原指令；助手任何异常回落 Translator.Translate(key).CapitalizeFirst 原链。残留风险：语言表在同引用实例上原地改写且 dataIsLoaded 不变时指纹查不出，与 G532 同一判据；宿主正常切换或重载语言走新实例引用，不受影响。";

        private static MethodBase targetMethod;
        private static MethodInfo translateMethod;
        private static MethodInfo capFirstMethod;
        private static MethodInfo transpilerMethod;
        private static MethodInfo helperMethod;
        private static FieldInfo activeLanguageField;
        private static FieldInfo defaultLanguageField;
        private static FieldInfo dataIsLoadedField;
        private static PropertyInfo devModeProp;
        private static bool resolved;

        private static readonly Dictionary<string, TaggedString> cache = new Dictionary<string, TaggedString>();
        private static readonly object cacheLock = new object();
        private static object cachedActive;
        private static object cachedDefault;
        private static bool cachedActiveLoaded;
        private static bool cachedDefaultLoaded;
        private static bool cachedDevMode;
        private static bool fingerprintBuilt;

        private static long hits;
        private static long guardedFallbacks;
        private static long invalidations;
        private static int transpiledSites;

        private static Type[] TargetParamTypes()
        {
            return new Type[]
            {
                typeof(Pawn), typeof(NameFilter), typeof(NameFilter),
                typeof(Dictionary<NameFilter, List<string>>),
                typeof(string), typeof(string), typeof(string), typeof(string)
            };
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = typeof(Dialog_NamePawn).GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, TargetParamTypes(), null);
            translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
            capFirstMethod = typeof(TaggedString).GetMethod("CapitalizeFirst", Type.EmptyTypes);
            transpilerMethod = typeof(G9302).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            helperMethod = typeof(G9302).GetMethod("CachedTranslateCapitalize",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            activeLanguageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            defaultLanguageField = AccessTools.Field(typeof(LanguageDatabase), "defaultLanguage");
            dataIsLoadedField = AccessTools.Field(typeof(LoadedLanguage), "dataIsLoaded");
            devModeProp = AccessTools.Property(typeof(Prefs), "DevMode");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9302 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9302 目标构造器缺失";
            if (!targetMethod.IsConstructor) return "G9302 目标应为构造器";
            if (targetMethod.DeclaringType != typeof(Dialog_NamePawn)) return "G9302 宿主类型不符";
            ParameterInfo[] ps = targetMethod.GetParameters();
            Type[] want = TargetParamTypes();
            if (ps.Length != want.Length) return "G9302 目标签名漂移（参数个数）";
            for (int i = 0; i < want.Length; i++)
                if (ps[i].ParameterType != want[i]) return "G9302 目标签名漂移（第" + i + "参）";
            if (translateMethod == null || translateMethod.ReturnType != typeof(TaggedString))
                return "G9302 Translator.Translate(string) 解析异常";
            if (capFirstMethod == null || capFirstMethod.IsStatic)
                return "G9302 TaggedString.CapitalizeFirst 解析异常（应为实例方法）";
            if (transpilerMethod == null || helperMethod == null) return "G9302 转译器或助手缺失";
            if (!helperMethod.IsStatic || helperMethod.ReturnType != typeof(TaggedString))
                return "G9302 助手签名异常（须 public static 返回 TaggedString）";
            ParameterInfo[] hp = helperMethod.GetParameters();
            if (hp.Length != 1 || hp[0].ParameterType != typeof(string))
                return "G9302 助手签名异常（须单 string 入参）";
            if (activeLanguageField == null || !activeLanguageField.IsStatic)
                return "G9302 锚点失败：LanguageDatabase.activeLanguage 不是静态字段";
            if (defaultLanguageField == null || !defaultLanguageField.IsStatic)
                return "G9302 锚点失败：LanguageDatabase.defaultLanguage 不是静态字段";
            if (dataIsLoadedField == null || dataIsLoadedField.IsStatic)
                return "G9302 锚点失败：LoadedLanguage.dataIsLoaded 不是实例字段";
            if (devModeProp == null || devModeProp.PropertyType != typeof(bool))
                return "G9302 锚点失败：Prefs.DevMode 不是 bool 属性";
            MethodBody body = targetMethod.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9302 无法读宿主方法体（fail-closed）";
            if (body.LocalVariables == null || body.LocalVariables.Count < 1 ||
                body.LocalVariables[0].LocalType != typeof(TaggedString))
                return "G9302 局部槽 0 类型漂移（锚点前提失效）";
            
            // 必须与方法体内 Translate 调用总数逐一相等，不硬编码点数；任一调用点模式漂移即整模块不挂载。
            // 字节扫描为 Validate 侧保守计数：误计只会令等式不成立而拒绝挂载（fail-closed），不会误改。
            int transCalls = CountCallToken(il, translateMethod.MetadataToken);
            int pattern = CountPattern(il, translateMethod.MetadataToken, capFirstMethod.MetadataToken);
            if (pattern < 1 || pattern != transCalls)
                return "G9302 锚点自校准失败 pattern=" + pattern + " transCalls=" + transCalls;
            return null;
        }

        public static string Report()
        {
            int size;
            lock (cacheLock) { size = cache.Count; }
            return "G9302 hits=" + hits + " fallbacks=" + guardedFallbacks +
                   " invalidations=" + invalidations +
                   " transpiledSites=" + transpiledSites + " cacheSize=" + size + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            if (targetMethod == null || transpilerMethod == null || helperMethod == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(transpilerMethod));
        }

        private static bool IsCallTo(CodeInstruction ins, MethodInfo m)
        {
            if (ins == null || ins.opcode != OpCodes.Call || m == null) return false;
            MethodInfo mi = ins.operand as MethodInfo;
            return mi != null && mi.MetadataToken == m.MetadataToken &&
                   mi.DeclaringType == m.DeclaringType && mi.Name == m.Name;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                if (helperMethod == null || translateMethod == null || capFirstMethod == null)
                    return instructions;
                List<CodeInstruction> codes = instructions as List<CodeInstruction>
                    ?? new List<CodeInstruction>(instructions);
                List<CodeInstruction> result = new List<CodeInstruction>(codes.Count);
                int sites = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction ins = codes[i];
                    bool anchorHere = IsCallTo(ins, translateMethod)
                        && i + 3 < codes.Count
                        && codes[i + 1].opcode == OpCodes.Stloc_0
                        && codes[i + 2].opcode == OpCodes.Ldloc_S
                        && LocalIndexIsZero(codes[i + 2])
                        && IsCallTo(codes[i + 3], capFirstMethod);
                    if (!anchorHere)
                    {
                        result.Add(ins);
                        continue;
                    }
                    // 窄判别式补强：被删三指令若带标签或异常块，证明失效，整方法回原指令而非部分转译；
                    // 汇合点标签只落在被替换的 call 本身，由替换指令承接（labels/blocks 拷贝）。
                    if (HasMarks(codes[i + 1]) || HasMarks(codes[i + 2]) || HasMarks(codes[i + 3]))
                        return instructions;
                    CodeInstruction repl = new CodeInstruction(OpCodes.Call, helperMethod);
                    if (ins.labels != null) repl.labels.AddRange(ins.labels);
                    if (ins.blocks != null) repl.blocks.AddRange(ins.blocks);
                    result.Add(repl);
                    sites++;
                    i += 3; 
                }
                if (sites < 1) return instructions; // fail-open：锚点不合保原版
                transpiledSites = sites;
                return result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9302", e);
                guardedFallbacks++;
                return instructions;
            }
        }

        private static bool HasMarks(CodeInstruction ins)
        {
            return (ins.labels != null && ins.labels.Count > 0) ||
                   (ins.blocks != null && ins.blocks.Count > 0);
        }

        private static bool LocalIndexIsZero(CodeInstruction ins)
        {
            try { return ins.operand != null && Convert.ToInt32(ins.operand) == 0; }
            catch (Exception e) { Probe.ReportException(Slot, "G9302", e); return false; }
        }

        private static int CountCallToken(byte[] il, int token)
        {
            byte[] tb = BitConverter.GetBytes(token);
            int n = 0;
            for (int i = 0; i + 5 <= il.Length; i++)
            {
                if (il[i] != 0x28) continue; // call
                if (il[i + 1] == tb[0] && il[i + 2] == tb[1] && il[i + 3] == tb[2] && il[i + 4] == tb[3]) n++;
            }
            return n;
        }

        private static int CountPattern(byte[] il, int transToken, int capToken)
        {
            
            byte[] tb = BitConverter.GetBytes(transToken);
            byte[] cb = BitConverter.GetBytes(capToken);
            int n = 0;
            for (int i = 0; i + 13 <= il.Length; i++)
            {
                if (il[i] != 0x28) continue;
                if (!(il[i + 1] == tb[0] && il[i + 2] == tb[1] && il[i + 3] == tb[2] && il[i + 4] == tb[3])) continue;
                if (il[i + 5] != 0x0A) continue;
                if (il[i + 6] != 0x12 || il[i + 7] != 0x00) continue;
                if (il[i + 8] != 0x28) continue;
                if (il[i + 9] == cb[0] && il[i + 10] == cb[1] && il[i + 11] == cb[2] && il[i + 12] == cb[3]) n++;
            }
            return n;
        }

        private static object ActiveLang()
        {
            try { return activeLanguageField == null ? null : activeLanguageField.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9302", e); return null; }
        }

        private static object DefaultLang()
        {
            try { return defaultLanguageField == null ? null : defaultLanguageField.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9302", e); return null; }
        }

        private static bool LoadedOf(object lang)
        {
            if (lang == null) return false;
            try { return dataIsLoadedField != null && dataIsLoadedField.GetValue(lang) is bool b && b; }
            catch (Exception e) { Probe.ReportException(Slot, "G9302", e); return false; }
        }

        private static bool DevModeNow()
        {
            try { return devModeProp != null && devModeProp.GetValue(null, null) is bool b && b; }
            catch (Exception e) { Probe.ReportException(Slot, "G9302", e); return false; }
        }

        // 五元指纹相等判定（调用方须持有 cacheLock）：双语言引用 + 双 loaded 标志 + DevMode。
        private static bool FingerprintEquals(object active, object def, bool activeLoaded, bool defaultLoaded, bool dev)
        {
            return fingerprintBuilt
                && ReferenceEquals(active, cachedActive)
                && ReferenceEquals(def, cachedDefault)
                && activeLoaded == cachedActiveLoaded
                && defaultLoaded == cachedDefaultLoaded
                && dev == cachedDevMode;
        }

        public static TaggedString CachedTranslateCapitalize(string key)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (string.IsNullOrEmpty(key) || State == null || !State.Active)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                return Translator.Translate(key).CapitalizeFirst();
            }
            try
            {
                object active;
                object def;
                bool dev;
                bool activeLoaded;
                bool defaultLoaded;
                lock (cacheLock)
                {
                    active = ActiveLang();
                    def = DefaultLang();
                    dev = DevModeNow();
                    activeLoaded = LoadedOf(active);
                    defaultLoaded = LoadedOf(def);
                    if (!FingerprintEquals(active, def, activeLoaded, defaultLoaded, dev))
                    {
                        cache.Clear();
                        cachedActive = active;
                        cachedDefault = def;
                        cachedActiveLoaded = activeLoaded;
                        cachedDefaultLoaded = defaultLoaded;
                        cachedDevMode = dev;
                        fingerprintBuilt = true;
                        invalidations++;
                    }
                    if (active != null)
                    {
                        TaggedString hit;
                        if (cache.TryGetValue(key, out hit))
                        {
                            hits++;
                            if (meter) ModuleProbe.Hit(Slot);
                            return hit;
                        }
                    }
                }
                // 未命中或无活动语言：逐字走原链计算（无活动语言时含原版 Log.Error 面，不入缓存）。
                if (meter) ModuleProbe.Miss(Slot);
                TaggedString computed = Translator.Translate(key).CapitalizeFirst();
                if (active != null)
                {
                    lock (cacheLock)
                    {
                        // 计算期间指纹若已变则不存，防陈旧终串在新指纹下被复用。
                        object a2 = ActiveLang();
                        object d2 = DefaultLang();
                        bool dev2 = DevModeNow();
                        bool al2 = LoadedOf(a2);
                        bool dl2 = LoadedOf(d2);
                        if (FingerprintEquals(a2, d2, al2, dl2, dev2))
                        {
                            if (cache.Count >= 64) cache.Clear(); // 有界：本目标固定 key 仅 10 个
                            cache[key] = computed;
                        }
                    }
                }
                return computed;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9302", e);
                guardedFallbacks++;
                return Translator.Translate(key).CapitalizeFirst();
            }
        }
    }
}
