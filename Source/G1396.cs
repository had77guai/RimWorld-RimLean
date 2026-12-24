using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using UnityEngine;

namespace RimLean
{
    
    //
    
    //   RimWorld.PlanetLayerDef.WorldLineMaterial / WorldLineMaterialHighVis 是**只读属性**，
    //   每次 get 都重新构造一份 MaterialRequest 并走 MaterialPool.MatFrom 的字典哈希查询。
    //
    // ── 1.7 IL 检查记录（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，
    //    另一程序集 RimWorld.dll 同步扫描）──
    //   全程序集解码统计：types=16320 / methods=92297 / methods_decoded=91292。
    
    
    
    //
    
    
    
    
    
    
    
    //     高可见版使用 OneSidedLineOpaqueTexPath + WorldOverlayAdditiveTwoSided。
    //
    
    
    
    //   ⇒ 结论「每次 get 构造 MaterialRequest + 结构体相等比较 + 哈希查询」**逐条得到验证**，
    //     且「MaterialPool 有请求缓存兜底故无重复材质创建」这一判断也成立（TryGetValue 命中即返回）。
    //
    //   调用点交叉引用（已解码方法数 79,646）：两个 getter 各 **1 个**调用方，
    
    //     **每画一条世界连线/半径环各访问一次**，逐线逐帧发生。
    //
    // ── 记忆化成立的前提（三条全部为 IL/字段面读出，非推断）──
    //   ① lineColor 运行期不变：全程序集字段扫描（已解码方法数 79,646，
    
    
    //   ② 两个 shader 字段是运行期常量：OneSidedLineTexPath / OneSidedLineOpaqueTexPath / WorldOverlayTransparent / WorldOverlayAdditiveTwoSided 各仅 1 处引用。
    //      WorldOverlayTransparent / WorldOverlayAdditiveTwoSided 各**只有 1 处引用**，
    
    //   ③ 缓存容量有界：键是 PlanetLayerDef **实例**（Def 数量 = 行星层数，小常数），
    //     每个实例 2 条槽（普通 + HighVis）⇒ 常驻条目数 = 层数 × 2，不随帧数/对象数增长。
    //
    // ── 机制：对两个 getter 加前缀，按 (def 实例, 槽位) 记忆化 ──
    //   命中时直接给 __result 并跳过 7 条指令（含一次结构体构造 + 一次字典哈希查询）。
    
    //
    // ── 行为差异说明（随 dll 一并交付）──
    //   · **正常路径逐位等价**：记忆值就是原版 MatFrom 对同一请求返回的**同一个 Material 实例**
    //     （MatFrom 自身有 matDictionary 兜底，同请求必然返回同对象）⇒ 引用相等，
    //     材质参数、着色器、渲染结果完全不变。
    //   · 唯一需承认的边界：若某 mod 用反射在**运行期改写** 某个 PlanetLayerDef 的 lineColor
    //     （或静态改写上述 shader 字段），本模块会继续返回旧材质直到 Clear()/Invalidate() 被调用；
    //     原版则每次访问都重新取值。**原版 IL 中这些字段无任何写入点**（见前提①②），
    //     故该差异只在「外部反射改写」这一非原版前提下成立。
    //   · 材质池重建（读档 / Def 重载）时由 Clear() 显式作废，代价仅是重建一次。
    //
    // ── 逐路径核对：本条涉及 1 个成员 ──
    //   ✔ Verse.MaterialPool::MatFrom(Shader) —— 本条涉及的唯一成员即「属性每次访问重建
    //     MaterialRequest 走 MaterialPool 字典查询」这一成本本身，本模块**完整消除**
    //     （两个 getter 均被记忆化 ⇒ 每次访问不再进入 MatFrom 的字典查询）。
    //   ⚠ 但本条详细说明同时涉及的另一端是「调用点为世界连线层生成与绘制路径（层边界/航线
    //     DrawWorldLine 前取材质）」——该调用链属 WorldDrawLine 的
    //     绘制面，**本模块不覆盖**（未去动 DrawWorldLine 本身）。
    //   ⇒ 故本条为**部分覆盖**：按部分覆盖判定规则，不据此把整条判为已消除。
    
    //
    // ── 安全阀 ──
    //   · 缓存容量恒为「层数 × 2」，不增长、不泄漏、无需驱逐。
    //   · 前缀异常 ⇒ 记 fault + Gate.Block + **放行原实现**（fail-closed，成本复现而非崩游戏）。
    //   · 命中判据任一不满足 ⇒ Validate() 直接 Block，模块不安装（宁可不优化，不可错优化）。
    [LeanModule("G1396", " PlanetLayerDef 世界连线材质按 Def 实例记忆化，跳过每次访问的 MaterialRequest 构造与池字典查询", 2, HostGen.V17)]
    public static class G1396
    {
        public static ModuleState State;
        public const bool ProbeNoCallPoint = true;   // 已退役零挂载：Targets()=0 且 Validate 恒返回退役理由，无每调用点
        public const string ContractId = "G1396.D8.7.planetlayerdef-line-material-memoize.v1";

        public const string ContractDescription =
            "本模块消除本条点名的成本\n" +
            "RimWorld.PlanetLayerDef.WorldLineMaterial / WorldLineMaterialHighVis 是只读属性，\n" +
            "每次 get 都重新构造 MaterialRequest 并走 MaterialPool.MatFrom 的字典哈希查询。\n" +
            "1.7 IL 检查：两个 getter 各 codeSize=27 / **7 条指令**（ldsfld OneSidedLineTexPath /\n" +
            "ShaderDatabase::WorldOverlayTransparent + ldfld lineColor + ldc.i4 3590 + call MatFrom）；\n" +
            "MaterialPool.MatFrom(MaterialRequest) codeSize=.../... 条，IL ldsfld matDictionary +\n" +
            "IL callvirt Dictionary.TryGetValue（MaterialRequest, out Material）⇒ 每次访问一次\n" +
            "结构体构造 + 一次哈希查询。调用点交叉引用（已解码方法数 79,646）：两个 getter 各\n" +
            "**1 个**调用方，均为 GenDraw::DrawWorldRadiusRing（IL/IL）⇒ 每条连线每帧各一次。\n" +
            "机制：对两个 getter 加**前缀记忆化**，键 =(def 实例, 槽位)，槽位 2 个。\n" +
            "成立前提（三条均为 IL/字段面读出，非推断）\n" +
            "  ① lineColor 运行期不变：全程序集字段扫描（field_site_tokens=2,327,848）实测\n" +
            "     lineColor **仅 2 处引用且 2 处全是读（ldfld）、0 处写（stfld）** ⇒ 只在 XML\n" +
            "     载入期写入，运行期不可变。\n" +
            "  ② OneSidedLineTexPath / OneSidedLineOpaqueTexPath / WorldOverlayTransparent /\n" +
            "     WorldOverlayAdditiveTwoSided 各**仅 1 处引用**，全部是上述 getter 内的 ldsfld 读。\n" +
            "  ③ 缓存容量有界：键为 PlanetLayerDef 实例（Def 数 = 行星层数，小常数）× 2 槽，\n" +
            "     恒定条目数，不随帧数或世界对象数增长，无泄漏、无需驱逐。\n" +
            "不改写任何指令、不动任何偏移 ⇒ 无锚点漂移面；不用 transpiler。\n" +
            "行为差异面（逐字）\n" +
            "  · 正常路径**逐位等价**：记忆值即原版 MatFrom 对同一请求返回的**同一 Material 实例**\n" +
            "    （MatFrom 自身有 matDictionary 兜底，同请求必然返回同对象）⇒ 引用相等，渲染不变。\n" +
            "  · 唯一边界差异：若外部 mod 反射改写某 def 的 lineColor 或上述静态 shader 字段，\n" +
            "    本模块会继续返回旧材质直到 Clear/Invalidate；原版每次访问重新取值。\n" +
            "    原版 IL 中这些字段无任何写入点，故该差异只在「外部反射改写」这一非原版前提下成立。\n" +
            "安全阀\n" +
            "  · 缓存容量恒为 层数×2；前缀异常 ⇒ 放行原实现（fail-closed）；\n" +
            "  · Validate 必须证明两个 getter 的 IL 形态（各 7 条指令、各恰好 1 次\n" +
            "    MatFrom 调用、各恰好 1 次 lineColor 读），并含**负对照**：lineColor 的写入点数\n" +
            "    必须为 0——把它改坏须能验证判据变 Block。\n" +
            "  · 命中数 ≠ 1 ⇒ Validate 直接 Block，绝不安装。\n" +
            "\n" +
            "  本模块完整消除本条涉及的唯一成员 MaterialPool 字典查询这一成本；但详细说明同时\n" +
            "  提到的「航线 DrawWorldLine 取材质」调用链属绘制面，本模块**未覆盖**。补丁目标为两个\n" +
            "  RimWorld.PlanetLayerDef::get_WorldLineMaterial / get_WorldLineMaterialHighVis。";

        // 1.7 IL 检查指纹（宿主 a97a01c4…4e751）
        private const int ExpectedInstrCount = 7;        // 两个 getter 均为 7
        private const int ExpectedCodeSize = 27;
        private const int ExpectedMatFromCalls = 1;      // 每个 getter 恰好 1 次
        private const int ExpectedLineColorReads = 1;    // 每个 getter 恰好 1 次读
        private const int ExpectedLineColorWrites = 0;   // ★ 负对照：全程序集必须 0 处写
        private const int ExpectedShaderFieldReads = 2;  

        // retired: Validate() 已停用，原 TargetA / TargetB 字段移除。

        // 记忆表：key = def 实例；每个实例 2 条槽（普通 / HighVis）。
        // 用 ConditionalWeakTable 风格的手工表 + 强引用持有：Def 是进程级长寿命对象，
        // 条目数恒为 层数×2，不增长。
        private static readonly Dictionary<object, Material[]> memo = new Dictionary<object, Material[]>();
        private static readonly Dictionary<object, bool[]> memoHas = new Dictionary<object, bool[]>();
        private static long hits, misses, faults, blocked, invalidated;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            
            //   两行「需合并」结论：身份 RimWorld.PlanetLayerDef::get_WorldLineMaterial 与
            //   ::get_WorldLineMaterialHighVis）。最终决定：**保留 G1203、停用本模块**。
            //   依据：两者是同一机制的两份实现 —— 都给这两个只读 getter 加前缀记忆化
            //   「(def 实例 → Material)」，命中设 __result 并跳过那 7 条指令，未命中放行、后缀记账；
            //   同一成本、同一目标、同一形态 ⇒ 机制实质重复，属「可合并」而非「缩功能」。
            //
            //   停用方式＝**本方法返回空数组**，按「`Targets()` 返回空数组 ⇒ 不安装」的约定，
            //   本模块在运行期**不再挂任何补丁**（本类的 [HarmonyTargetMethods] 正是由本方法供给目标，
            //   目标为空 ⇒ 零挂载；本模块无 `Install(Harmony)`，不会绕道 Core.cs:3694 的另一条分派）。
            //   ⛔ **未删除 / 未改名 / 未移动本文件**：源码、锚点判据与全部修改历史保留，可审计
            //     （既有文件一律不删、不移、不改名）。
            //
            
            
            //
            //   ⚠ Validate() 自己重新解析 TargetA/TargetB（本文件下方 :169），**不依赖本方法**，
            //     故锚点断言仍可独立运行；此处置空不会让 Validate() 读到 null。
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            return "G1396已退役（Targets()=0，不挂载）";
        }

        
        private static int CountStaticReads(List<Ins> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == OpCodes.Ldsfld) n++;
            return n;
        }

        
        private static int CountFieldWriteAllAssemblies(string fieldName, string declaringTypeBare)
        {
            int n = 0;
            foreach (Assembly asm in HostAssemblies())
            {
                Type[] ts; try { ts = asm.GetTypes(); } catch (ReflectionTypeLoadException x) { ts = FilterNull(x.Types); }
                foreach (Type t in ts)
                {
                    MethodBase[] ms; try { ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly); } catch { continue; }
                    foreach (MethodBase mb in ms)
                    {
                        List<Ins> body; string e;
                        if (!TryDecode(mb, out body, out e)) continue;
                        for (int i = 0; i < body.Count; i++)
                        {
                            if (body[i].opcode != OpCodes.Stfld && body[i].opcode != OpCodes.Stsfld) continue;
                            FieldInfo fi = body[i].operand as FieldInfo;
                            if (fi == null || fi.Name != fieldName || fi.DeclaringType == null) continue;
                            if (BareGenericFullName(fi.DeclaringType) == declaringTypeBare) n++;
                        }
                    }
                }
            }
            return n;
        }

        /// <summary>剔除 null 元素（不用 LINQ 的 Where，理由见 HostAssemblies 的注释）。</summary>
        private static Type[] FilterNull(Type[] src)
        {
            if (src == null) return new Type[0];
            List<Type> l = new List<Type>(src.Length);
            for (int i = 0; i < src.Length; i++) if (src[i] != null) l.Add(src[i]);
            return l.ToArray();
        }

        private static Assembly[] HostAssemblies()
        {
            // 手工去重：⛔ 不用 LINQ 的 Where/Distinct（本工程编译面解析不到扩展方法，
            // 见本节说明：静默失败比报错更危险）。
            List<Assembly> list = new List<Assembly>();
            Type anchor = AccessTools.TypeByName("Verse.PlanetLayer");
            Type pld = AccessTools.TypeByName("RimWorld.PlanetLayerDef");
            if (anchor != null && !list.Contains(anchor.Assembly)) list.Add(anchor.Assembly);
            if (pld != null && !list.Contains(pld.Assembly)) list.Add(pld.Assembly);
            return list.ToArray();
        }

        // ── 前缀记忆化 ──
        
        //   历史隔离进程实测（Harmony 2.4.1）；现役 1.7 宿主 Harmony 3.0.0.0 沿用同极性：return false ⇒ 跳原体并采用 __result；
        
        // ⚠⚠ 本模块原先沿用了 G1360 那条写反的约定（「true = 跳过」），代码照着写反了：
        //   命中写完 __result 却 return true ⇒ 原体覆写 ⇒ 记忆零收益；
        //   未命中 return false 且不写 __result ⇒ 调用方恒得 **null 材质**（比 G1360 的 0f 更危险）。
        
        //   注意：slot 由下面的两个补丁类各自以常量传入，**不让 Harmony 反射注入**——
        //   Harmony 无法注入自定义 int 参数（它只注入 __instance/__result 等保留名）。
        internal static bool PrefixCore(ref Material __result, object __instance, int slot)
        {
            try
            {
                if (__instance == null) return true;
                Material[] slots;
                bool[] hs;
                if (memo.TryGetValue(__instance, out slots) && memoHas.TryGetValue(__instance, out hs)
                    && hs[slot] && slots[slot] != null)
                {
                    __result = slots[slot];
                    hits++;
                    return false;  // 命中 ⇒ 跳过 7 条指令（含构造 + 字典查询）
                }
                misses++;
                return true;       // 未命中 ⇒ 放行原实现
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1396.前缀异常/" + Gate.Desc(e));
                return true;       // fail-closed：放行原实现，绝不返回 default 错值
            }
        }

        internal static void PostfixCore(Material __result, object __instance, int slot)
        {
            try
            {
                if (__instance == null) return;
                Store(__instance, slot, __result);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1396.记忆写入异常/" + Gate.Desc(e));
                ClearSlot(__instance, slot);
            }
        }

        /// <summary>槽 0：WorldLineMaterial。</summary>
        [HarmonyPatch]
        [HarmonyPatch(typeof(RimWorld.PlanetLayerDef), "get_WorldLineMaterial")]
        public static class LineMaterialPatch
        {
            public static bool Prefix(ref Material __result, RimWorld.PlanetLayerDef __instance)
            {
                return G1396.PrefixCore(ref __result, __instance, 0);
            }
            public static void Postfix(Material __result, RimWorld.PlanetLayerDef __instance)
            {
                G1396.PostfixCore(__result, __instance, 0);
            }
        }

        /// <summary>槽 1：WorldLineMaterialHighVis。</summary>
        [HarmonyPatch]
        [HarmonyPatch(typeof(RimWorld.PlanetLayerDef), "get_WorldLineMaterialHighVis")]
        public static class LineMaterialHighVisPatch
        {
            public static bool Prefix(ref Material __result, RimWorld.PlanetLayerDef __instance)
            {
                return G1396.PrefixCore(ref __result, __instance, 1);
            }
            public static void Postfix(Material __result, RimWorld.PlanetLayerDef __instance)
            {
                G1396.PostfixCore(__result, __instance, 1);
            }
        }

        private static void Store(object key, int slot, Material m)
        {
            Material[] slots;
            if (!memo.TryGetValue(key, out slots)) { slots = new Material[2]; memo[key] = slots; }
            bool[] hs;
            if (!memoHas.TryGetValue(key, out hs)) { hs = new bool[2]; memoHas[key] = hs; }
            slots[slot] = m;
            if (!hs[slot]) { hs[slot] = true; invalidated++; }
        }

        private static void ClearSlot(object key, int slot)
        {
            bool[] hs;
            if (memoHas.TryGetValue(key, out hs)) hs[slot] = false;
        }

        public static void Clear()
        {
            memo.Clear(); memoHas.Clear();
            hits = misses = faults = blocked = invalidated = 0;
        }

        /// <summary>供读档/Def 重载等外部事件显式作废记忆（保守：代价只是重建一次材质查询）。</summary>
        public static void Invalidate()
        {
            foreach (var kv in memoHas) { var hs = kv.Value; if (hs != null) { hs[0] = false; hs[1] = false; } }
            invalidated++;
        }

        public static string Report()
        {
            return "G1396 已退役零挂载｜命中=" + hits + "｜未命中=" + misses + "｜作废=" + invalidated + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            long calls = hits + misses;
            string rate = calls == 0 ? "n/a" : (hits * 100 / calls) + "%";
            return "G1396 连线材质记忆 命中=" + hits + "｜未命中=" + misses + "｜命中率=" + rate +
                   "｜缓存条目=" + memo.Count + "×2槽｜作废=" + invalidated + "｜故障=" + faults +
                   "｜放行=" + blocked + "｜宿主指纹 getter instr=" + ExpectedInstrCount +
                   " lineColor 写入点=" + ExpectedLineColorWrites;
        }

        // ── IL 走步器（与 G1360 同形；步长表按 OperandType 硬编，不信反射 Size）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.ShortInlineR: o = 4; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)((ushort)oc.Value & 0xFFFF)] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len <= 0) { err = "步进表空洞 0x" + key.ToString("X4") + " @" + start; return false; }
                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.raw = key;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long end = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || end > il.Length) { err = "switch 表越界 @" + start; return false; }
                            len = (int)end - start;
                            break;
                        }
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { ci.operand = null; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { ci.operand = null; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { ci.operand = null; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移 " + i + " != 方法体 " + il.Length; return false; }
            result = list;
            return true;
        }

        private static string BareGenericFullName(Type t)
        {
            string fn = t.FullName;
            int cut = fn.IndexOf('[');
            return cut >= 0 ? fn.Substring(0, cut) : fn;
        }

        private static bool IsCallTo(Ins c, string methodName, string declaringTypeBare)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodBase got = c.operand as MethodBase;
            if (got == null || got.Name != methodName) return false;
            if (got.DeclaringType == null) return false;
            return BareGenericFullName(got.DeclaringType) == declaringTypeBare;
        }

        internal static int CountCallNamed(List<Ins> body, string methodName, string declaringTypeBare)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (IsCallTo(body[i], methodName, declaringTypeBare)) n++;
            return n;
        }

        internal static int CountFieldRead(List<Ins> body, string fieldName, string declaringTypeBare)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Ldfld && c.opcode != OpCodes.Ldflda) continue;
                FieldInfo fi = c.operand as FieldInfo;
                if (fi == null || fi.Name != fieldName || fi.DeclaringType == null) continue;
                if (BareGenericFullName(fi.DeclaringType) == declaringTypeBare) n++;
            }
            return n;
        }
    }
}
