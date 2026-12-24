using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9229", "初始化版本数据手写遍历替代LINQ", 2, HostGen.V17)]
    public static class G9229
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=manifest行号(882)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 881;
        public const string ContractId = "G9229.ModMetaDataInternal.InitVersionedData.v1";
        public const string ContractDescription =
            "承载 Verse.ModMetaData+ModMetaDataInternal::InitVersionedData@0x0600F3D9 (300B/123指令/9局部/无EH): " +
            "消除 GenCollection.Any 的 Predicate 分配与 Enumerable.Where+Max 的迭代器链 (COLD_BOOT 每Mod一次); " +
            "两遍手写循环逐项复刻 IsCompatible 与 (v < CurrentVersion) 两谓词及 Max 种子语义, " +
            "5 处 GetItemForVersion 仅在对应 ByVersion 字段非空时调用、结果非空才赋值, 与原版字段逐项相等; " +
            "fallback 串逐字保留 Concat(Major.ToString(), \".\", Minor.ToString()) 以保文化敏感等价; " +
            "任何异常 return true 回落原生 (含原版 null 列表 NRE 语义不改).";

        private static MethodInfo targetMethod;
        private static FieldInfo fSupported;
        private static FieldInfo fDescByVer, fDepsByVer, fBeforeByVer, fAfterByVer, fIncompatByVer;
        private static FieldInfo fDescription, fModDeps, fLoadBefore, fLoadAfter, fIncompat;
        private static MethodInfo miGetString, miGetDeps, miGetListString;
        private static bool resolved;
        private static long hits;
        private static long guardedFallbacks;

        private static FieldInfo Field(Type t, string name)
        {
            return t == null ? null : t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private static MethodInfo GetItem(FieldInfo byVerField)
        {
            return byVerField == null ? null
                : byVerField.FieldType.GetMethod("GetItemForVersion", new[] { typeof(string), typeof(string) });
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type inner = AccessTools.Inner(typeof(ModMetaData), "ModMetaDataInternal");
                if (inner == null)
                    inner = typeof(ModMetaData).GetNestedType("ModMetaDataInternal",
                        BindingFlags.NonPublic | BindingFlags.Public);
                if (inner == null) return;
                targetMethod = AccessTools.Method(inner, "InitVersionedData", Type.EmptyTypes);
                fSupported = Field(inner, "<SupportedVersions>k__BackingField");
                fDescByVer = Field(inner, "descriptionsByVersion");
                fDepsByVer = Field(inner, "modDependenciesByVersion");
                fBeforeByVer = Field(inner, "loadBeforeByVersion");
                fAfterByVer = Field(inner, "loadAfterByVersion");
                fIncompatByVer = Field(inner, "incompatibleWithByVersion");
                fDescription = Field(inner, "description");
                fModDeps = Field(inner, "modDependencies");
                fLoadBefore = Field(inner, "loadBefore");
                fLoadAfter = Field(inner, "loadAfter");
                fIncompat = Field(inner, "incompatibleWith");
                miGetString = GetItem(fDescByVer);
                miGetDeps = GetItem(fDepsByVer);
                miGetListString = GetItem(fBeforeByVer);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9229", e); targetMethod = null; }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (targetMethod == null) return;
            MethodInfo pre = typeof(G9229).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (pre != null) harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre));
        }

        private static int CountToken(byte[] il, int token, byte opcode)
        {
            if (il == null) return -1;
            byte b0 = (byte)(token & 0xFF), b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF), b3 = (byte)((token >> 24) & 0xFF);
            int n = 0;
            for (int i = 1; i + 4 <= il.Length; i++)
            {
                if (il[i - 1] != opcode) continue;
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        private static int FindToken(byte[] il, int token, byte opcode)
        {
            if (il == null) return -1;
            byte b0 = (byte)(token & 0xFF), b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF), b3 = (byte)((token >> 24) & 0xFF);
            for (int i = 1; i + 4 <= il.Length; i++)
            {
                if (il[i - 1] != opcode) continue;
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) return i - 1;
            }
            return -1;
        }

        // 构造泛型声明类型同一性：比较泛型定义 + 全部实参（解码操作数的 DeclaringType
        // 与按字段类型反射解析的 DeclaringType 不保证同一 Type 对象，故按定义/实参比对）。
        private static bool SameVersionedDeclType(Type a, Type b)
        {
            if (a == null || b == null) return false;
            if (a == b) return true;
            if (!a.IsGenericType || !b.IsGenericType) return false;
            if (a.GetGenericTypeDefinition() != b.GetGenericTypeDefinition()) return false;
            Type[] aa = a.GetGenericArguments(), bb = b.GetGenericArguments();
            if (aa.Length != bb.Length) return false;
            for (int i = 0; i < aa.Length; i++) if (aa[i] != bb[i]) return false;
            return true;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9229 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9229 目标方法缺失或内部类型不可达";
            if (targetMethod.IsStatic) return "G9229 目标方法须为实例方法 (mdStatic=False)";
            MethodInfo tm = targetMethod as MethodInfo;
            if (tm == null || tm.ReturnType != typeof(void) || tm.GetParameters().Length != 0)
                return "G9229 靶签名须为无参 void";
            FieldInfo[] fields = { fSupported, fDescByVer, fDepsByVer, fBeforeByVer, fAfterByVer,
                fIncompatByVer, fDescription, fModDeps, fLoadBefore, fLoadAfter, fIncompat };
            for (int i = 0; i < fields.Length; i++)
                if (fields[i] == null || fields[i].IsStatic) return "G9229 反射字段缺失或为静态, 索引=" + i;
            if (miGetString == null || miGetDeps == null || miGetListString == null)
                return "G9229 GetItemForVersion 方法解析失败";
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9229 靶方法体不可得";
            if (body.LocalVariables.Count != 9) return "G9229 局部数=" + body.LocalVariables.Count + ", 要求9";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length < 5) return "G9229 IL 字节不可得";
            byte callOp = (byte)OpCodes.Call.Value;
            byte ldfldOp = (byte)OpCodes.Ldfld.Value;
            byte stfldOp = (byte)OpCodes.Stfld.Value;
            byte ldftnOp = (byte)OpCodes.Ldftn.Value;
            MethodInfo curStr = AccessTools.PropertyGetter(typeof(VersionControl), "CurrentVersionStringWithoutBuild");
            if (curStr == null) return "G9229 无法解析 CurrentVersionStringWithoutBuild";
            int curTok = curStr.MetadataToken;
            if (il[0] != callOp || il[1] != (byte)(curTok & 0xFF) || il[2] != (byte)((curTok >> 8) & 0xFF)
                || il[3] != (byte)((curTok >> 16) & 0xFF) || il[4] != (byte)((curTok >> 24) & 0xFF))
                return "G9229 首指令须为 call get_CurrentVersionStringWithoutBuild";
            if (CountToken(il, curTok, callOp) != 1) return "G9229 CurrentVersionStringWithoutBuild 调用数异常";
            Type inner = targetMethod.DeclaringType;
            MethodInfo supGet = AccessTools.PropertyGetter(inner, "SupportedVersions");
            if (supGet == null || CountToken(il, supGet.MetadataToken, callOp) != 2)
                return "G9229 get_SupportedVersions 调用数须为2";
            MethodInfo isCompat = AccessTools.Method(typeof(VersionControl), "IsCompatible", new[] { typeof(Version) });
            if (isCompat == null || CountToken(il, isCompat.MetadataToken, ldftnOp) != 1)
                return "G9229 ldftn IsCompatible 锚点数异常";
            
            
            // 改用解码后操作数成员匹配（声明类型+方法名+泛型实参+形参数，分布与相邻关系不变，计数仍恰等）；
            // 方法体身份另由归一化 SHA + codeSize + 指令数锁定，任一不符 fail-closed。
            string baselineErr = Gate.VerifyTargetBaseline("G9229", targetMethod, 300, "528d2260f2b332d0");
            if (baselineErr != null) return baselineErr;
            if (S062IlScan.OpcodeTableEntries < 200) return "G9229 IL 解码器未就绪";
            List<S062IlScan.Ins> ins; string derr;
            if (!S062IlScan.TryDecode(targetMethod, out ins, out derr)) return "G9229 IL 解码失败 " + derr;
            if (ins.Count != 123) return "G9229 指令数漂移 instr=" + ins.Count + "（实测 123）";
            int cntAny = 0, cntWhere = 0, cntMax = 0, idxWhere = -1, idxMax = -1;
            int giString = 0, giDeps = 0, giList = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                short ov = ins[i].Op.Value;
                if (ov != OpCodes.Call.Value && ov != OpCodes.Callvirt.Value) continue;
                MethodInfo gm = ins[i].Operand as MethodInfo;
                if (gm == null || gm.DeclaringType == null) continue;
                if (gm.IsGenericMethod)
                {
                    Type[] ga = gm.GetGenericArguments();
                    if (ga.Length == 1 && ga[0] == typeof(Version))
                    {
                        if (gm.DeclaringType.FullName == "System.Linq.Enumerable")
                        {
                            if (gm.Name == "Where" && gm.GetParameters().Length == 2) { cntWhere++; idxWhere = i; }
                            else if (gm.Name == "Max" && gm.GetParameters().Length == 1) { cntMax++; idxMax = i; }
                            else if (gm.Name == "Any" && gm.GetParameters().Length == 2) cntAny++;
                        }
                        else if (gm.Name == "Any" && gm.GetParameters().Length == 2 && gm.DeclaringType.FullName == "Verse.GenCollection") cntAny++;
                    }
                }
                else if (gm.Name == "GetItemForVersion" && gm.GetParameters().Length == 2)
                {
                    if (SameVersionedDeclType(gm.DeclaringType, miGetString.DeclaringType)) giString++;
                    else if (SameVersionedDeclType(gm.DeclaringType, miGetDeps.DeclaringType)) giDeps++;
                    else if (SameVersionedDeclType(gm.DeclaringType, miGetListString.DeclaringType)) giList++;
                }
            }
            if (cntAny != 1) return "G9229 Any MethodSpec 锚点数异常 count=" + cntAny;
            if (cntWhere != 1 || cntMax != 1) return "G9229 Where/Max MethodSpec 锚点数异常 Where=" + cntWhere + " Max=" + cntMax;
            if (idxWhere < 0 || idxMax != idxWhere + 1) return "G9229 Where-Max 须为相邻两条 call";
            if (giString != 1 || giDeps != 1 || giList != 3) return "G9229 GetItemForVersion 调用分布异常";
            FieldInfo[] byVerFields = { fDescByVer, fDepsByVer, fBeforeByVer, fAfterByVer, fIncompatByVer };
            FieldInfo[] targetFields = { fDescription, fModDeps, fLoadBefore, fLoadAfter, fIncompat };
            int stfldTotal = 0;
            for (int i = 0; i < byVerFields.Length; i++)
            {
                if (CountToken(il, byVerFields[i].MetadataToken, ldfldOp) != 1)
                    return "G9229 ByVersion ldfld 锚点异常, 索引=" + i;
                int c = CountToken(il, targetFields[i].MetadataToken, stfldOp);
                if (c != 1) return "G9229 目标字段 stfld 锚点异常, 索引=" + i;
                stfldTotal += c;
            }
            if (stfldTotal != giString + giDeps + giList)
                return "G9229 GetItem 调用总数与目标赋值数须自校准相等";
            MethodInfo mPre = typeof(G9229).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mPre == null) return "G9229 Prefix 方法签名异常";
            return null;
        }

        private static void ApplyVersioned(object inst, FieldInfo byVerField, MethodInfo getItem,
            string cur, string fallback, FieldInfo targetField)
        {
            object byVer = byVerField.GetValue(inst);
            if (byVer == null) return;
            object result = getItem.Invoke(byVer, new object[] { cur, fallback });
            if (result != null) targetField.SetValue(inst, result);
        }

        private static bool Prefix(object __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                string cur = VersionControl.CurrentVersionStringWithoutBuild;
                List<Version> versions = (List<Version>)fSupported.GetValue(__instance);
                bool anyCompatible = false;
                for (int i = 0; i < versions.Count; i++)
                {
                    if (VersionControl.IsCompatible(versions[i])) { anyCompatible = true; break; }
                }
                string fallback = null;
                if (!anyCompatible)
                {
                    Version best = null;
                    bool have = false;
                    for (int i = 0; i < versions.Count; i++)
                    {
                        Version v = versions[i];
                        if (!(v < VersionControl.CurrentVersion)) continue;
                        if (!have) { best = v; have = true; }
                        else if (Comparer<Version>.Default.Compare(v, best) > 0) best = v;
                    }
                    if (best != null)
                        fallback = string.Concat(best.Major.ToString(), ".", best.Minor.ToString());
                }
                ApplyVersioned(__instance, fDescByVer, miGetString, cur, fallback, fDescription);
                ApplyVersioned(__instance, fDepsByVer, miGetDeps, cur, fallback, fModDeps);
                ApplyVersioned(__instance, fBeforeByVer, miGetListString, cur, fallback, fLoadBefore);
                ApplyVersioned(__instance, fAfterByVer, miGetListString, cur, fallback, fLoadAfter);
                ApplyVersioned(__instance, fIncompatByVer, miGetListString, cur, fallback, fIncompat);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9229", e);
                guardedFallbacks++;
                return true;
            }
        }

        public static string Report()
        {
            return "G9229 hits=" + hits + " fallbacks=" + guardedFallbacks;
        }
    }
}
