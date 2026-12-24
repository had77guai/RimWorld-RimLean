
// Anchor is method-scoped: this transpiler only runs on the ctor from Targets(); same-key triples in ProcessInput are out of scope.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9301", "缓存床位归属命令固定译文", 3, HostGen.V17)]
    public static class G9301
    {
        public static ModuleState State;
        // ★ RimLean 运行探针：Slot=manifest 行号(626)；打点见四访问器 GetColonistsLabel/GetSlavesLabel/GetPrisonersLabel/GetDescText（Transpiler 注入的运行时回调）（Entered=入口 / Fallback=guard 判否放行原版 / Hit=命中 / Miss=未命中；异常 catch 路径不计）。
        private const int Slot = 625;
        public const string ContractId = "G9301.Verse.CommandSetBedOwnerType.TranslateCache.v1";
        public const string ContractDescription =
            "承载 Verse.Command_SetBedOwnerType..ctor(RimWorld.Building_Bed)@0x06003065：ctor 内四处固定 key 的 Translator.Translate 加 TaggedString.op_Implicit 三联组原位换为本类访问器，译文按 activeLanguage、defaultLanguage、DevMode 三元戳缓存；锚点或成员解析不符即回原指令 fail-open；严格等价依据为四键常量且仅依赖上述三元状态，图标与字段赋值路径不动；范围限于构造器内四处，ProcessInput 内同名三联组属本模块主张范围外的残留。";

        private const string KeyColonists = "CommandBedSetForColonistsLabel";
        private const string KeySlaves = "CommandBedSetForSlavesLabel";
        private const string KeyPrisoners = "CommandBedSetForPrisonersLabel";
        private const string KeyDesc = "CommandBedSetForOwnerTypeDesc";
        
        private const int ExpectedCodeSize = 211;
        private static readonly string[] Keys = new string[] { KeyColonists, KeySlaves, KeyPrisoners, KeyDesc };

        private static ConstructorInfo targetCtor;
        private static MethodInfo translateMethod;
        private static MethodInfo opImplicitMethod;
        private static FieldInfo activeLanguageField;
        private static FieldInfo defaultLanguageField;
        private static MethodInfo devModeGetter;
        private static MethodInfo getColonistsMethod;
        private static MethodInfo getSlavesMethod;
        private static MethodInfo getPrisonersMethod;
        private static MethodInfo getDescMethod;
        private static bool resolved;

        private static string cacheColonists;
        private static string cacheSlaves;
        private static string cachePrisoners;
        private static string cacheDesc;
        private static object stampActive;
        private static object stampDefault;
        private static bool stampDevMode;
        private static bool stampValid;

        private static long hits;
        private static long rebuilds;
        private static long fallbacks;
        private static long transpiledSites;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetCtor = typeof(Command_SetBedOwnerType).GetConstructor(new[] { typeof(Building_Bed) });
            translateMethod = typeof(Translator).GetMethod("Translate",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            opImplicitMethod = typeof(TaggedString).GetMethod("op_Implicit",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(TaggedString) }, null);
            activeLanguageField = typeof(LanguageDatabase).GetField("activeLanguage",
                BindingFlags.Public | BindingFlags.Static);
            defaultLanguageField = typeof(LanguageDatabase).GetField("defaultLanguage",
                BindingFlags.Public | BindingFlags.Static);
            devModeGetter = typeof(Prefs).GetMethod("get_DevMode",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
            BindingFlags accFlags = BindingFlags.Static | BindingFlags.NonPublic;
            getColonistsMethod = typeof(G9301).GetMethod(nameof(GetColonistsLabel), accFlags);
            getSlavesMethod = typeof(G9301).GetMethod(nameof(GetSlavesLabel), accFlags);
            getPrisonersMethod = typeof(G9301).GetMethod(nameof(GetPrisonersLabel), accFlags);
            getDescMethod = typeof(G9301).GetMethod(nameof(GetDescText), accFlags);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetCtor != null ? new MethodBase[] { targetCtor } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9301 仅支持 RimWorld 1.7";
            if (targetCtor == null)
                return "G9301 目标构造器缺失";
            if (targetCtor.DeclaringType != typeof(Command_SetBedOwnerType))
                return "G9301 构造器声明类型不符";
            ParameterInfo[] ps = targetCtor.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(Building_Bed))
                return "G9301 构造器形参不符";
            if (translateMethod == null || opImplicitMethod == null)
                return "G9301 Translate 或 op_Implicit 解析失败";
            if (activeLanguageField == null || !activeLanguageField.IsStatic)
                return "G9301 activeLanguage 解析失败";
            if (defaultLanguageField == null || !defaultLanguageField.IsStatic)
                return "G9301 defaultLanguage 解析失败";
            if (devModeGetter == null || !devModeGetter.IsStatic)
                return "G9301 get_DevMode 解析失败";
            
            MethodInfo[] accessors = new MethodInfo[] { getColonistsMethod, getSlavesMethod, getPrisonersMethod, getDescMethod };
            for (int i = 0; i < accessors.Length; i++)
            {
                MethodInfo acc = accessors[i];
                if (acc == null || !acc.IsStatic || acc.ReturnType != typeof(string) || acc.GetParameters().Length != 0)
                    return "G9301 本类访问器签名异常(要求 private static string 无参,下标=" + i + ")";
            }
            MethodInfo tr = typeof(G9301).GetMethod(nameof(Transpiler),
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tr == null || !typeof(IEnumerable<CodeInstruction>).IsAssignableFrom(tr.ReturnType))
                return "G9301 Transpiler 签名异常";
            MethodBody body = targetCtor.GetMethodBody();
            byte[] il = body != null ? body.GetILAsByteArray() : null;
            if (il == null || il.Length != ExpectedCodeSize)
                return "G9301 目标 IL 长度漂移（codeSize 与基线不符）";
            return null;
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetCtor == null || translateMethod == null || opImplicitMethod == null
                || getColonistsMethod == null || getSlavesMethod == null || getPrisonersMethod == null || getDescMethod == null)
                return;
            harmony.Patch(targetCtor, transpiler: new HarmonyMethod(typeof(G9301), nameof(Transpiler)));
        }

        private static bool ReadStamp(out object active, out object def, out bool devMode)
        {
            active = null; def = null; devMode = false;
            if (activeLanguageField == null || defaultLanguageField == null || devModeGetter == null)
                return false;
            active = activeLanguageField.GetValue(null);
            def = defaultLanguageField.GetValue(null);
            object dm = devModeGetter.Invoke(null, null);
            devMode = dm is bool b && b;
            return active != null;
        }

        private static void EnsureCache(object active, object def, bool devMode)
        {
            if (stampValid && devMode == stampDevMode
                && ReferenceEquals(active, stampActive) && ReferenceEquals(def, stampDefault))
                return;
            cacheColonists = Translator.Translate(KeyColonists);
            cacheSlaves = Translator.Translate(KeySlaves);
            cachePrisoners = Translator.Translate(KeyPrisoners);
            cacheDesc = Translator.Translate(KeyDesc);
            stampActive = active; stampDefault = def; stampDevMode = devMode; stampValid = true;
            rebuilds++;
        }

        private static string GetColonistsLabel()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return Translator.Translate(KeyColonists); }
                object a, d; bool dm;
                if (!ReadStamp(out a, out d, out dm)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(KeyColonists); }
                EnsureCache(a, d, dm); hits++; if (meter) ModuleProbe.Hit(Slot); return cacheColonists;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9301", e); fallbacks++; return Translator.Translate(KeyColonists); }
        }

        private static string GetSlavesLabel()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return Translator.Translate(KeySlaves); }
                object a, d; bool dm;
                if (!ReadStamp(out a, out d, out dm)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(KeySlaves); }
                EnsureCache(a, d, dm); hits++; if (meter) ModuleProbe.Hit(Slot); return cacheSlaves;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9301", e); fallbacks++; return Translator.Translate(KeySlaves); }
        }

        private static string GetPrisonersLabel()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return Translator.Translate(KeyPrisoners); }
                object a, d; bool dm;
                if (!ReadStamp(out a, out d, out dm)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(KeyPrisoners); }
                EnsureCache(a, d, dm); hits++; if (meter) ModuleProbe.Hit(Slot); return cachePrisoners;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9301", e); fallbacks++; return Translator.Translate(KeyPrisoners); }
        }

        private static string GetDescText()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return Translator.Translate(KeyDesc); }
                object a, d; bool dm;
                if (!ReadStamp(out a, out d, out dm)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return Translator.Translate(KeyDesc); }
                EnsureCache(a, d, dm); hits++; if (meter) ModuleProbe.Hit(Slot); return cacheDesc;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9301", e); fallbacks++; return Translator.Translate(KeyDesc); }
        }

        private static bool IsCallTo(CodeInstruction ins, MethodInfo expected)
        {
            if (expected == null || ins == null) return false;
            if (ins.opcode != OpCodes.Call) return false;
            MethodBase mb = ins.operand as MethodBase;
            return mb != null && mb.MetadataToken == expected.MetadataToken
                && mb.DeclaringType == expected.DeclaringType;
        }

        // 方法限定锚：仅对 Targets() 的构造器运行；期望替换数由键表长度导出并要求逐键恰一次（自校准），重复或缺键即整体回原指令。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 安全性：先 IL.Copy 快照 pristine（Core.cs:5218 同款，每指令新对象），只改副本，禁止就地改写入参；
            //   任一失败一律返回未改快照 pristine，不返回入参、不返回可能半改写的副本。
            List<CodeInstruction> pristine;
            try { pristine = IL.Copy(instructions); }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9301快照/" + Gate.Desc(e));
                return instructions;
            }
            var body = IL.Copy(pristine);
            try
            {
                List<CodeInstruction> list = body;
                List<CodeInstruction> result = new List<CodeInstruction>(list.Count);
                bool[] seen = new bool[Keys.Length];
                bool duplicate = false;
                int replaced = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction cur = list[i];
                    MethodInfo accessor = null;
                    int keyIndex = -1;
                    if (cur.opcode == OpCodes.Ldstr && cur.operand is string key)
                    {
                        if (key == KeyColonists) { accessor = getColonistsMethod; keyIndex = 0; }
                        else if (key == KeySlaves) { accessor = getSlavesMethod; keyIndex = 1; }
                        else if (key == KeyPrisoners) { accessor = getPrisonersMethod; keyIndex = 2; }
                        else if (key == KeyDesc) { accessor = getDescMethod; keyIndex = 3; }
                    }
                    if (accessor != null && keyIndex >= 0 && i + 2 < list.Count
                        && IsCallTo(list[i + 1], translateMethod)
                        && IsCallTo(list[i + 2], opImplicitMethod))
                    {
                        // 安全性：被删两条（Translate/op_Implicit 调用）带 labels/blocks 即整流回快照，
                        
                        if (accessor == null || HasMarks(list[i + 1]) || HasMarks(list[i + 2]))
                        {
                            fallbacks++;
                            return pristine;
                        }
                        if (seen[keyIndex])
                        {
                            duplicate = true;
                            result.Add(cur);
                            continue;
                        }
                        seen[keyIndex] = true;
                        CodeInstruction call = new CodeInstruction(OpCodes.Call, accessor);
                        if (cur.labels != null) call.labels.AddRange(cur.labels);
                        if (cur.blocks != null) call.blocks.AddRange(cur.blocks);
                        result.Add(call);
                        replaced++;
                        i += 2;
                        continue;
                    }
                    result.Add(cur);
                }
                if (duplicate || replaced != Keys.Length) { fallbacks++; return pristine; }
                for (int k = 0; k < seen.Length; k++)
                {
                    if (!seen[k]) { fallbacks++; return pristine; }
                }
                transpiledSites = replaced;
                return result;
            }
            catch (Exception e)
            {
                fallbacks++;
                Gate.Block(State, "G9301改写/" + Gate.Desc(e));
                return pristine;
            }
        }

        // 安全性：与相邻模块 G9302 同款守卫——指令带标签或异常块即视为禁止删除/替换的标记。
        private static bool HasMarks(CodeInstruction ins)
        {
            return (ins.labels != null && ins.labels.Count > 0) ||
                   (ins.blocks != null && ins.blocks.Count > 0);
        }

        public static string Report()
        {
            return "G9301 hits=" + hits + " rebuilds=" + rebuilds
                + " fallbacks=" + fallbacks + " sites=" + transpiledSites + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
