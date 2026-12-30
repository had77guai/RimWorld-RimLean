// ============================================================================
// G9210 · 对象跨引用注册的值类型校验记忆化
//   原批 Batch_08 [082/185] · 簇 VC-W13R-XML_CROSSREF_REFLECTION_STRING · 频率 COLD_BOOT
//   ExactKey: Assembly-CSharp::Verse.DirectXmlCrossRefLoader::

//   Tier: S2（中等耦合型） · 预配 ID: G9210
//







//       参数名实算：wanter, fi, targetDefName, mayRequireMod, mayRequireAnyMod, assumeFieldType










//     Type::GetField x0（负锚点：本重载已收 FieldInfo，体内零处反射查字段）
//
// ---- 二、成本本体与改法 ----------------------------------------------------------
//   有效支（wanter 为引用类型，占绝大多数）：每条注册都要付一次 GetType 虚调用 + IsValueType 属性求值，
//   同一 wanter 类型在整场加载中被成百上千条注册反复求值，结果恒定（已加载 Type 的 IsValueType 是纯函数）。
//   本模块以 (Type 实例引用, FieldInfo 引用) 为键记忆化该校验结果：
//   · 命中且结果为引用类型 => 本 Prefix 按原版同序重放 DeepProfiler 段与 wantedRefs 注册后返回 false；

//   · wanter/fi 为 null、成员未解析、缓存未命中首算为值类型 => 同样交还原版。
//   注册写入面不可跳过：有效支仍逐字构造 WantedRefForObject 并 Add 到 wantedRefs 末尾，顺序与原版一致。
//
// ---- 三、行为等价性论证 ----------------------------------------------------------
//   · 六维零差异：void 返回不变；DeepProfiler 标签与 Start/End 配对不变；校验在注册之前（序不变）；
//   · 无 Rand；主线程同步（另加 lock 守卫缓存，多线程下不读坏表）；对象身份与注册顺序不变；不涉及存档。
//   · 失效正确性：键含 Type 实例引用（程序集重载得到新 Type 实例必然未命中）与 FieldInfo 引用身份；
//     已加载 Type 的字段集与 IsValueType 在装载后恒定，缓存不可能过期。
//   · 异常语义：任一步抛异常 => catch 一律 return true 交还原版（此时本模块尚未完成 Add，
//     原版恰好补全部注册一次，不重、不漏；DeepProfiler 由本模块 finally 配平后再进原版，栈不失衡）。
//


//   #0 体内 GetField 为 0 处（负锚点）。Validate 另行解析 #1 变体并断言与目标方法不是同一方法，
//   双重隔离，杜绝按方法名假定单一重载的错绑。
// ============================================================================
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9210", "对象跨引用注册的值类型校验记忆化", 2, HostGen.V17)]
    public static class G9210
    {
        public static ModuleState State;

        public const string ContractId = "G9210.VC-W13R-XML_CROSSREF_REFLECTION_STRING.register-object-wants-cross-ref.v1";

        public const string ContractDescription =
            "改什么：对象跨引用注册（FieldInfo 变体）每条都要对 wanter 类型求值一次是否为值类型，同一类型整场加载反复求值。"
            + "本模块按（类型实例引用 + 字段引用）记忆化该校验：引用类型时按原版同序重放性能分析器段并完成注册后跳过原体；"
            + "值类型误用、空参、成员未解析时一律交还原版（含错误插值串的构造）。"
            + "行为严格等价：注册构造与列表写入逐字重放、顺序不变；值类型结果在装载后恒定，缓存不会过期。"
            + "安全阀：宿主代际、目标签名/参数名/静态极性、嵌套构造与注册表字段、Prefix 签名、方法体长度与语义调用计数三方核验，任一不过即不装；运行期任何异常一律回落原版。";

        // ── 缓存键：(Type 实例引用, FieldInfo 引用身份) ────────────────────────
        private struct CacheKey : IEquatable<CacheKey>
        {
            public readonly Type WanterType;
            public readonly FieldInfo Field;

            public CacheKey(Type wanterType, FieldInfo field)
            {
                WanterType = wanterType;
                Field = field;
            }

            public bool Equals(CacheKey other)
            {
                return ReferenceEquals(WanterType, other.WanterType) && ReferenceEquals(Field, other.Field);
            }

            public override bool Equals(object obj)
            {
                return obj is CacheKey && Equals((CacheKey)obj);
            }

            public override int GetHashCode()
            {
                int h = WanterType != null ? RuntimeHelpers.GetHashCode(WanterType) : 0;
                h = (h * 397) ^ (Field != null ? RuntimeHelpers.GetHashCode(Field) : 0);
                return h;
            }
        }

        // ── 1.7 运行时实测锚点（宿主二进制决定；codeSize 于 2026-12-16 实测） ──
        private const int ExpectedCodeSize = 188;
        private const string ProfilerLabel = "RegisterObjectWantsCrossRef (object, FieldInfo, string)";

        
        private const byte OpCall = 0x28;
        private const byte OpCallvirt = 0x6F;
        private const byte OpNewobj = 0x73;

        // ── 反射成员 ────────────────────────────────────────────────────────
        private static MethodInfo targetMethod;
        private static MethodInfo stringVariantMethod;
        private static ConstructorInfo wantedRefCtor;
        private static FieldInfo wantedRefsField;
        private static MethodInfo getIsValueTypeMethod;
        private static MethodInfo objectGetTypeMethod;
        private static MethodInfo logErrorMethod;
        private static MethodInfo typeGetFieldFlagsMethod;
        private static MethodInfo typeGetFieldPlainMethod;
        private static bool resolved;

        // ── 真实运行时读数（Report）────────────────────────────────────────
        private static long hits;
        private static long fallbacks;
        private static long passthroughs;
        // ★ RimLean 特敏探针：Slot=模块清单行号(852)，四槽真实分支见 Prefix。（T21 2B 订正：常量 852 为真值，旧注 855 陈旧）
        private const int Slot = 852;

        private static readonly object cacheLock = new object();
        private static Dictionary<CacheKey, bool> cache = new Dictionary<CacheKey, bool>(64);

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type dxl = AccessTools.TypeByName("Verse.DirectXmlCrossRefLoader");
                if (dxl == null) return;
                targetMethod = AccessTools.Method(dxl, "RegisterObjectWantsCrossRef",
                    new Type[] { typeof(object), typeof(FieldInfo), typeof(string), typeof(string), typeof(string), typeof(Type) });
                stringVariantMethod = AccessTools.Method(dxl, "RegisterObjectWantsCrossRef",
                    new Type[] { typeof(object), typeof(string), typeof(string), typeof(string), typeof(string), typeof(Type) });
                Type nested = AccessTools.Inner(dxl, "WantedRefForObject");
                if (nested != null)
                {
                    wantedRefCtor = nested.GetConstructor(BindingFlags.Public | BindingFlags.Instance, null,
                        new Type[] { typeof(object), typeof(FieldInfo), typeof(string), typeof(string), typeof(string), typeof(Type) }, null);
                }
                wantedRefsField = AccessTools.Field(dxl, "wantedRefs");
                PropertyInfo isValueTypeProp = typeof(Type).GetProperty("IsValueType");
                getIsValueTypeMethod = isValueTypeProp != null ? isValueTypeProp.GetMethod : null;
                objectGetTypeMethod = typeof(object).GetMethod("GetType", Type.EmptyTypes);
                logErrorMethod = AccessTools.Method(typeof(Log), "Error", new Type[] { typeof(string) });
                typeGetFieldFlagsMethod = AccessTools.Method(typeof(Type), "GetField",
                    new Type[] { typeof(string), typeof(BindingFlags) });
                typeGetFieldPlainMethod = AccessTools.Method(typeof(Type), "GetField", new Type[] { typeof(string) });
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9210", e);
                targetMethod = null;
                stringVariantMethod = null;
                wantedRefCtor = null;
                wantedRefsField = null;
                getIsValueTypeMethod = null;
                objectGetTypeMethod = null;
                logErrorMethod = null;
                typeGetFieldFlagsMethod = null;
                typeGetFieldPlainMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：目标方法是运行期解析出的 MethodInfo，故显式挂补丁，
        // 不依赖 Harmony 类处理器（后者要求补丁类自带 HarmonyPatch 目标）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9210).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9210 仅支持 RimWorld 1.7";

            if (targetMethod == null)
                return "G9210 目标方法 DirectXmlCrossRefLoader::RegisterObjectWantsCrossRef(object,FieldInfo,...) 未解析到";
            if (targetMethod.DeclaringType == null || targetMethod.DeclaringType.FullName != "Verse.DirectXmlCrossRefLoader")
                return "G9210 锚点声明类型异常：" + (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (!targetMethod.IsStatic)
                return "G9210 目标方法应为静态方法（STATIC 极性不符）";
            if (targetMethod.IsGenericMethodDefinition)
                return "G9210 目标方法是泛型方法定义，不能按单一形态绑定";
            if (targetMethod.ReturnType != typeof(void))
                return "G9210 目标方法返回类型不是 void（实测 " + targetMethod.ReturnType.Name + ")";

            ParameterInfo[] ps = targetMethod.GetParameters();
            Type[] expectTypes = new Type[] { typeof(object), typeof(FieldInfo), typeof(string), typeof(string), typeof(string), typeof(Type) };
            string[] expectNames = new string[] { "wanter", "fi", "targetDefName", "mayRequireMod", "mayRequireAnyMod", "assumeFieldType" };
            if (ps.Length != expectTypes.Length)
                return "G9210 目标方法参数个数=" + ps.Length + "，要求 6（重载形态漂移）";
            for (int i = 0; i < ps.Length; i++)
            {
                if (ps[i].ParameterType != expectTypes[i])
                    return "G9210 目标方法第 " + i + " 参类型=" + ps[i].ParameterType.Name + "，要求 " + expectTypes[i].Name + "（重载形态漂移）";
                if (ps[i].Name != expectNames[i])
                    return "G9210 目标方法第 " + i + " 参名=" + (ps[i].Name ?? "(null)") + "，要求 " + expectNames[i] + "（Harmony 按名注入将失效）";
            }

            if (stringVariantMethod == null)
                return "G9210 string 变体未解析到（正交对照失效，宿主形态漂移）";
            if (ReferenceEquals(stringVariantMethod, targetMethod))
                return "G9210 解析到的 string 变体与目标方法同一方法（重载隔离失守）";

            if (wantedRefCtor == null)
                return "G9210 嵌套构造 WantedRefForObject(object,FieldInfo,string,string,string,Type) 未解析到";
            if (wantedRefsField == null)
                return "G9210 注册表字段 wantedRefs 未解析到";
            if (!wantedRefsField.IsStatic)
                return "G9210 wantedRefs 应为静态字段（STATIC 极性不符）";
            if (!typeof(IList).IsAssignableFrom(wantedRefsField.FieldType))
                return "G9210 wantedRefs 字段类型不是非泛型 IList（实测 " + wantedRefsField.FieldType + ")";

            if (getIsValueTypeMethod == null) return "G9210 成员 Type.get_IsValueType 未解析到";
            if (objectGetTypeMethod == null) return "G9210 成员 Object.GetType 未解析到";
            if (logErrorMethod == null) return "G9210 成员 Log.Error(string) 未解析到";
            if (typeGetFieldFlagsMethod == null) return "G9210 负锚点成员 Type.GetField(string,BindingFlags) 未解析到";
            if (typeGetFieldPlainMethod == null) return "G9210 负锚点成员 Type.GetField(string) 未解析到";

            MethodInfo prefix = typeof(G9210).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || !prefix.IsStatic)
                return "G9210 Prefix 方法缺失或非静态";
            if (prefix.ReturnType != typeof(bool))
                return "G9210 Prefix 返回类型不是 bool";

            byte[] il = GetIl(targetMethod);
            if (il == null) return "G9210 目标方法没有 IL 方法体";
            if (il.Length != ExpectedCodeSize)
                return "G9210 目标方法 codeSize=" + il.Length + "，要求 " + ExpectedCodeSize + "（当前宿主实算值，宿主 IL 已漂移）";

            if (targetMethod.Module == null) return "G9210 目标方法所属模块未解析到（锚点无法跨模块解析记号）";
            // 结构指纹：每条都是「该成员在方法体里的语义调用点数」，从方法体本身复算（自校准）。
            int n;
            n = CountToken(il, targetMethod.Module, getIsValueTypeMethod);
            if (n != 1) return "G9210 锚点失败：Type.get_IsValueType 调用数=" + n + "，要求 1";
            n = CountToken(il, targetMethod.Module, objectGetTypeMethod);
            if (n != 2) return "G9210 锚点失败：Object.GetType 调用数=" + n + "，要求 2（条件 1 + 错误串 1）";
            n = CountToken(il, targetMethod.Module, logErrorMethod);
            if (n != 1) return "G9210 锚点失败：Log.Error(string) 调用数=" + n + "，要求 1";
            n = CountToken(il, targetMethod.Module, typeGetFieldFlagsMethod);
            if (n != 0) return "G9210 负锚点失败：#0(FieldInfo) 体内 Type.GetField(string,BindingFlags)=" + n + "，要求 0（与 G1846 分工失守）";
            n = CountToken(il, targetMethod.Module, typeGetFieldPlainMethod);
            if (n != 0) return "G9210 负锚点失败：#0(FieldInfo) 体内 Type.GetField(string)=" + n + "，要求 0（与 G1846 分工失守）";

            return null;
        }

        private static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                MethodBody b = m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9210", e); return null; }
        }

        
        
        
        
        // MemberRef 与 MethodDef 分属不同编号空间，token 数值不可直接比较 —— 裸比 token 恒为 0，正是早期探针
        // 「Type.get_IsValueType 调用数=0」的根因。同批 G9104 已有同法前例：ResolveMember 解析后比签名。
        private static int CountToken(byte[] il, System.Reflection.Module module, MethodInfo member)
        {
            if (il == null || module == null || member == null) return -1;
            int n = 0;
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = targetMethod.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (targetMethod.IsGenericMethod) _methodArgs = targetMethod.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(targetMethod, null, out _body) || _body == null || _body.Instructions == null) return -1;
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != OpCall && _ins.OpCode != OpCallvirt && _ins.OpCode != OpNewobj) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                if (SameMethod(_member as MethodInfo, member)) n++;
            }
            return n;
        }

        // 成员等价：先走反射相等，再走签名比对（声明类型 + 名字 + 返回类型 + 参数类型），
        // 兼容外部程序集成员经 MemberRef 解析后的实例与本模块反射实例不恒为同一对象的情况；
        
        private static bool SameMethod(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            if (a.Equals(b)) return true;
            if (a.Name != b.Name) return false;
            Type at = a.DeclaringType;
            Type bt = b.DeclaringType;
            if (at == null || bt == null) return false;
            if (at != bt && (at.FullName == null || at.FullName != bt.FullName)) return false;
            if (a.ReturnType != b.ReturnType) return false;
            ParameterInfo[] ap = a.GetParameters();
            ParameterInfo[] bp = b.GetParameters();
            if (ap.Length != bp.Length) return false;
            for (int i = 0; i < ap.Length; i++)
            {
                if (ap[i].ParameterType != bp[i].ParameterType) return false;
            }
            return true;
        }

        // 返回 false = 有效支已按原版同序完成注册、原体不再执行；其余任何情形一律 return true 交还原版。
        [HarmonyPrefix]
        private static bool Prefix(object wanter, FieldInfo fi, string targetDefName, string mayRequireMod, string mayRequireAnyMod, Type assumeFieldType)
        {
            ModuleState state = State;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (state == null || !state.Active || state.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (wanter == null || fi == null)
            {
                passthroughs++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            try
            {
                Type wanterType = wanter.GetType();
                CacheKey key = new CacheKey(wanterType, fi);
                bool isValueType;
                bool found;
                lock (cacheLock)
                {
                    found = cache.TryGetValue(key, out isValueType);
                    if (!found)
                    {
                        isValueType = wanterType.IsValueType;
                        cache[key] = isValueType;
                    }
                }
                if (isValueType)
                {
                    // 值类型误用支：错误日志串（含二次 GetType 与 fi 解引用）逐字交还原版。
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                if (wantedRefCtor == null || wantedRefsField == null)
                {
                    passthroughs++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                DeepProfiler.Start(ProfilerLabel);
                try
                {
                    object item = wantedRefCtor.Invoke(new object[] { wanter, fi, targetDefName, mayRequireMod, mayRequireAnyMod, assumeFieldType });
                    IList list = wantedRefsField.GetValue(null) as IList;
                    if (list == null)
                    {
                        passthroughs++;
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;
                    }
                    list.Add(item);
                }
                finally
                {
                    DeepProfiler.End();
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9210", e);
                fallbacks++;
                return true;
            }
        }

        public static string Report()
        {
            int keys;
            lock (cacheLock) { keys = cache != null ? cache.Count : 0; }
            MethodInfo target = targetMethod;
            string shape = target == null
                ? "target=unresolved"
                : "target=" + target.DeclaringType.Name + "::" + target.Name + " static=" + target.IsStatic + " params=" + target.GetParameters().Length;
            return "G9210 hits=" + hits
                 + " fallbacks=" + fallbacks
                 + " passthroughs=" + passthroughs
                 + " cache-keys=" + keys
                 + " " + shape;
        }

        // T21 2B：细行与 Report 同口径——Report 本体串 + 槽四计数（补 EmitDetail 反射 Diagnostics 恒无细行疤；不改 Prefix 打点）。
        public static string Diagnostics()
        {
            return Report() + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
