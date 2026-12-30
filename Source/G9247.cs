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
    // ── G9247 · 培养槽检视串记忆化 ──────────────────────────────────────────────
    
    
    
    //
    // 方法体逐条读出的**全部输入面**（指纹必须覆盖它们，否则会读到过期串）：
    
    
    
    
    
    
    
    
    //   加上各处 Translator::Translate 的翻译器状态与开发者模式。
    // ⇒ 本模块指纹 = base 文本 + Working + 容器件数 + (selectedPawn 引用, 是否在容器, 名字, 年龄)
    //   + (selectedEmbryo 引用, 是否在容器, 标签) + 时间显示串 + 生物饥饿两项 + 营养两项
    //   + 语言探针 + DevMode，是上述输入面的**超集**。
    //
    // ★ 时间维度为什么用「实际显示串」而不是粗分桶：显示值 = ToStringTicksToDays(ticks, "F1")，
    //   一个 0.1 天的桶内部仍含取整边界，按 tick 数硬除（如 ticks/6000）会在桶内跨界 ⇒ 返回过期显示。
    //   这里直接把显示串本身入键：显示档一跨必然失效、结构上不可能漏刷；代价是每次多一次格式化。
    
    //
    // ★ base 文本为什么必须走**非虚调用**：ThingWithComps::GetInspectString 当前为 mdVirtual=True，
    //   MethodInfo.Invoke / 委托都会虚分派回 Building_GrowthVat 自己的 override（即本补丁的目标方法）⇒ 无限递归。
    //   原版体内发的是非虚 `call`，这里用 DynamicMethod 发同形的调用。
    
    //
    // ★ 等价性：目标方法体只读不写（IL 里没有对宿主状态的写入、无随机数、无时间读取），
    //   命中期返回的就是同一输入面下原版方法返回过的串；任一维不符即放行原版。
    // ★ 安全阀：异常 ⇒ 记 fallback 并 return true；调用期间指纹变化 ⇒ 丢弃不缓存。
    [LeanModule("G9247", "培养槽检视串记忆化", 1, HostGen.V17), HarmonyPatch]
    public static class G9247
    {
        public static ModuleState State;
        private const int Slot = 673;
        public const string ContractId = "G9247.VC-RH-BUILDING_ZONE_INSPECT_STRING.growthvat-memo.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.Building_GrowthVat::GetInspectString@0x0600ADC2。" +
            "改什么：对该检视串做逐实例记忆化（ConditionalWeakTable 实例绑定、随对象 GC 回收），指纹覆盖方法体" +
            "实读的全部输入面（base 文本 / Working / 容器件数 / 选中 pawn 的引用·在容·名字·年龄 / 选中胚胎的" +
            "引用·在容·标签 / 时间显示串 / 生物饥饿两项 / 营养两项 / 语言 / DevMode）；指纹全等即返回上次原版" +
            "算出的串并跳过原方法体，否则放行原版并在后缀按同一指纹回写。" +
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

        // 全部用 ordinal / 引用相等比较，不用哈希，避免「碰撞 ⇒ 过期串」这种不可见错误。
        private struct Key
        {
            public string BaseText;
            public object Lang;
            public string PawnName;
            public string EmbryoLabel;
            public string TimeText;
            public object Pawn;
            public object Embryo;
            public int ContainerCount;
            public int PawnAge;
            public float BioSeverity;
            public float BioOffset;
            public float Nutrition;
            public float NutritionPerDay;
            public bool Working;
            public bool PawnInside;
            public bool EmbryoInside;
            public bool Dev;

            public bool SameAs(ref Key o)
            {
                return Working == o.Working
                    && PawnInside == o.PawnInside
                    && EmbryoInside == o.EmbryoInside
                    && Dev == o.Dev
                    && ReferenceEquals(Pawn, o.Pawn)
                    && ReferenceEquals(Embryo, o.Embryo)
                    && ContainerCount == o.ContainerCount
                    && PawnAge == o.PawnAge
                    && BioSeverity == o.BioSeverity
                    && BioOffset == o.BioOffset
                    && Nutrition == o.Nutrition
                    && NutritionPerDay == o.NutritionPerDay
                    && string.Equals(PawnName, o.PawnName, StringComparison.Ordinal)
                    && string.Equals(EmbryoLabel, o.EmbryoLabel, StringComparison.Ordinal)
                    && string.Equals(TimeText, o.TimeText, StringComparison.Ordinal)
                    && ReferenceEquals(Lang, o.Lang)
                    && string.Equals(BaseText, o.BaseText, StringComparison.Ordinal);
            }
        }

        private static readonly ConditionalWeakTable<Building_GrowthVat, Cached> Cache =
            new ConditionalWeakTable<Building_GrowthVat, Cached>();

        private static MethodBase targetMethod;
        private static MethodInfo baseInspect;
        private static Func<ThingWithComps, string> baseInspectCall;
        private static FieldInfo fSelectedPawn;
        // 当前实读：get_BiostarvationSeverityPercent 是 **private** 访问器（同类型的
        // get_BiostarvationDailyOffset / get_Nutrition* / get_EmbryoGestationTicksRemaining 才是 public），
        // 属性语法在外部类里取不到 ⇒ 走反射，并在 Validate 里核非空与实例极性。
        private static MethodInfo mBioSeverity;
        private static readonly FieldInfo activeLangField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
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
                Type t = typeof(Building_GrowthVat);
                MethodInfo hit = null;
                int sameName = 0;
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                     | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (m.Name != "GetInspectString") continue;
                    sameName++;
                    if (m.GetParameters().Length == 0 && m.ReturnType == typeof(string)) hit = m;
                }
                if (sameName == 1) targetMethod = hit;
                fSelectedPawn = AccessTools.Field(t, "selectedPawn");
                mBioSeverity = t.GetMethod("get_BiostarvationSeverityPercent",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                baseInspect = AccessTools.Method(typeof(ThingWithComps), "GetInspectString", Type.EmptyTypes);
                if (baseInspect != null && baseInspect.IsVirtual)
                {
                    DynamicMethod dm = new DynamicMethod("G9247_BaseInspect", typeof(string),
                        new Type[] { typeof(ThingWithComps) }, typeof(G9247).Module, true);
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
                fSelectedPawn = null;
            }
        }

        // 指纹读取：先廉价、后昂贵。
        private static Key Read(Building_GrowthVat inst)
        {
            Key k = new Key();
            k.Working = inst.Working;
            ThingOwner owner = inst.innerContainer;
            k.ContainerCount = owner != null ? owner.Count : 0;
            Pawn p = fSelectedPawn.GetValue(inst) as Pawn;
            k.Pawn = p;
            if (p != null)
            {
                k.PawnInside = owner != null && owner.Contains(p);
                k.PawnName = p.NameShortColored;
                k.PawnAge = p.ageTracker != null ? p.ageTracker.AgeBiologicalYears : -1;
            }
            HumanEmbryo e = inst.selectedEmbryo;
            k.Embryo = e;
            if (e != null)
            {
                k.EmbryoInside = owner != null && owner.Contains(e);
                k.EmbryoLabel = e.Label;
            }
            k.TimeText = GenDate.ToStringTicksToDays(inst.EmbryoGestationTicksRemaining, "F1");
            k.BioSeverity = ReadBioSeverity(inst);
            k.BioOffset = inst.BiostarvationDailyOffset;
            k.Nutrition = inst.NutritionStored;
            k.NutritionPerDay = inst.NutritionConsumedPerDay;
            k.Lang = ActiveLanguage();
            k.Dev = Prefs.DevMode;
            k.BaseText = baseInspectCall(inst);
            return k;
        }

        // 取不到成员时返回 NaN：NaN != NaN ⇒ 指纹恒不命中、永不返回过期串（fail-safe，不是 fail-open）。
        private static float ReadBioSeverity(Building_GrowthVat inst)
        {
            if (mBioSeverity == null) return float.NaN;
            return (float)mBioSeverity.Invoke(inst, null);
        }

        // 当前语言对象引用：切语言后引用必变，按引用相等判失效（避免两语言译名相同却不失效）。
        private static object ActiveLanguage()
        {
            try { return activeLangField == null ? null : activeLangField.GetValue(null); }
            catch (Exception e) { Probe.ReportException(Slot, "G9247", e); return null; }
        }

        
        // 证明「时间按 F1 显示」这个量化前提仍成立（前提变了即判失败，不静默返回过期显示）。
        private static bool BodyStillFormatsDaysWithF1(MethodBase m)
        {
            MethodBody body = m.GetMethodBody();
            if (body == null) return false;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return false;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x72) continue;   
                int tok = BitConverter.ToInt32(il, i + 1);
                if (((tok >> 24) & 0xFF) != 0x70) continue;   
                string s;
                try { s = m.Module.ResolveString(tok); }
                catch (Exception) { continue; }
                if (s == "F1") return true;
            }
            return false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9247 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9247 目标方法缺失：Building_GrowthVat::GetInspectString()";
            if (targetMethod.IsStatic)
                return "G9247 目标方法不再是实例方法，拒绝安装";
            if (fSelectedPawn == null)
                return "G9247 反射成员缺失：Building_Enterable.selectedPawn";
            if (fSelectedPawn.IsStatic)
                return "G9247 selectedPawn 不再是实例字段（极性不符），拒绝安装";
            if (mBioSeverity == null)
                return "G9247 反射成员缺失：Building_GrowthVat::get_BiostarvationSeverityPercent";
            if (mBioSeverity.IsStatic)
                return "G9247 get_BiostarvationSeverityPercent 不再是实例方法（极性不符），拒绝安装";
            if (baseInspect == null)
                return "G9247 基类方法缺失：ThingWithComps::GetInspectString()";
            if (!baseInspect.IsVirtual)
                return "G9247 ThingWithComps::GetInspectString 不再是虚方法，非虚复刻的前提已变";
            if (baseInspectCall == null)
                return "G9247 非虚基类调用委托创建失败";
            if (activeLangField == null || !activeLangField.IsStatic)
                return "G9247 语言身份字段缺失或非静态，拒绝安装";
            MethodInfo pre = typeof(G9247).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9247 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool))
                return "G9247 Prefix 必须返回 bool 才能短路原方法";
            int codeSize;
            string norm;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out norm, out err))
                return "G9247 目标方法 IL 读取失败：" + err;
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null)
                return "G9247 目标方法没有方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length != codeSize)
                return "G9247 IL 长度两路不一致：" + (il == null ? -1 : il.Length) + " vs " + codeSize;
            if (body.LocalVariables.Count < 1)
                return "G9247 目标方法局部变量表为空，方法体形态已变";
            if (!BodyStillFormatsDaysWithF1(targetMethod))
                return "G9247 方法体里已找不到 ldstr \"F1\"，时间显示量化前提失效，拒绝安装";
            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Building_GrowthVat __instance, ref string __result, out Pending __state)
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
        private static void Postfix(Building_GrowthVat __instance, string __result, Pending __state, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__instance == null) return;
            try
            {
                // 命中短路时 Harmony 仍会调本后缀 ⇒ 先看交接标志，命中路径绝不重算指纹。
                if (!__state.Armed) return;
                Key now = Read(__instance);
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
            return "G9247 hits=" + hits + " misses=" + misses + " stores=" + stores
                 + " discards=" + discards + " fallbacks=" + fallbacks;
        }
    }
}