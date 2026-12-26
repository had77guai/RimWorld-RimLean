// ============================================================================

// 预配 ID G9176 | 宿主 Assembly-CSharp.dll

//

//   ListProjects(Rect rightInRect, ref bool elementClicked): private 实例 void, 非 virtual.
//   方法体内 PosX(ResearchProjectDef) / PosY(ResearchProjectDef) 各被调用 3 处:



//   ResearchViewX/ResearchViewY 在当前宿主中为 public 只读属性 (private float x/y 后备字段).

//


//   Transpiler 只重定向 ListProjects 体内 PosX/PosY 两类调用点到托管缓存 helper,
//   并把重定向指令的 opcode 归一为 call; 其余全部指令 (两遍 DrawLine 循环、
//   矩形/标签绘制、ref elementClicked 步进) 原样不动.
//   理由: Prefix 若不整段重放 635 条指令就无法影响体内坐标计算; 整段重放在像素

//   (仅替换每帧重复计算部分、控件树/像素/curY 步进不动) 一致. 本工程已有同形态
//   先例 (G9190: Install + Transpiler 操作数重定向).
//

//   键 = (def.shortHash, ResearchViewX 位型, ResearchProjectDef.ResearchViewY 位型),

//   同帧内 editMode 拖拽改坐标后位型键随之隔离, 不会读到旧坐标.
//   未命中时经原 PosX/PosY 方法反射求值 (公式跟随宿主当前版本, 不在本模块复刻 190/100
//   常数; 反射不可用才回落到当前宿主的公式直算). 缓存只存值类型键与 Vector2,
//   不持有 ResearchProjectDef 或窗口实例引用.
// 安全阀: 调用点计数不满足「PosX 数 == PosY 数 且 >= 1」/ 成员解析失败 / 任何异常,

//   helper 内任何异常回落到原方法求值. (异常路径安全修复)
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9176", "研究项目连线坐标单帧复用", 1, HostGen.V17)]
    public static class G9176
    {
        public static ModuleState State;

        private const int Slot = 749;
        public const string ContractId = "G9176.MainTabWindow_Research.list-projects-pos-cache.v1";
        public const string ContractDescription =
            "覆盖 Assembly-CSharp::RimWorld.MainTabWindow_Research::ListProjects(UnityEngine.Rect,ref bool)@0x0600C52E 每帧两遍连线与项目矩形绘制中的 PosX/PosY 重复求值：" +
            "Install + Transpiler 只把体内 PosX/PosY 调用点重定向到单帧缓存 helper（opcode 归一为 call），其余指令原样；" +
            "键为 (def.shortHash, ResearchViewX 位型, ResearchViewY 位型)，值 Vector2，Time.frameCount 跨帧整体清空、位型键隔离同帧拖拽改坐标；" +
            "未命中经原 PosX/PosY 求值，不在本模块复刻坐标公式。两遍 DrawLine、控件序、ref 步进与像素位置不变；" +
            "调用点计数不满足 PosX 数等于 PosY 数且至少 1、或任何异常，一律交回 IL.Copy 未改副本，不改写入参指令对象。";

        private const int CacheLimit = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo posXMethod;
        private static MethodInfo posYMethod;
        private static MethodInfo cachedPosXMethod;
        private static MethodInfo cachedPosYMethod;
        private static bool resolved;

        private struct PosKey : IEquatable<PosKey>
        {
            public int DefHash;
            public long XBits;
            public long YBits;

            public bool Equals(PosKey other)
            {
                return DefHash == other.DefHash && XBits == other.XBits && YBits == other.YBits;
            }

            public override bool Equals(object obj)
            {
                return obj is PosKey && Equals((PosKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    long h = DefHash;
                    h = h * 31 + XBits;
                    h = h * 31 + YBits;
                    return (int)(h ^ (h >> 32));
                }
            }
        }

        private static readonly object cacheLock = new object();
        private static Dictionary<PosKey, Vector2> frameCache;
        private static int frameCacheFrame = int.MinValue;

        private static long hits;
        private static long anchoredSites;
        private static long passthroughs;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(MainTabWindow_Research), "ListProjects",
                new Type[] { typeof(Rect), typeof(bool).MakeByRefType() });
            posXMethod = AccessTools.Method(typeof(MainTabWindow_Research), "PosX",
                new Type[] { typeof(ResearchProjectDef) });
            posYMethod = AccessTools.Method(typeof(MainTabWindow_Research), "PosY",
                new Type[] { typeof(ResearchProjectDef) });
            cachedPosXMethod = typeof(G9176).GetMethod("CachedPosX",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            cachedPosYMethod = typeof(G9176).GetMethod("CachedPosY",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        }

        private static MethodInfo TranspilerMethod()
        {
            return typeof(G9176).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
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
            if (harmony == null || targetMethod == null) return;
            MethodInfo tr = TranspilerMethod();
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9176 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9176 目标方法缺失";
            if (targetMethod.IsStatic) return "G9176 目标应为实例方法（当前宿主为 private 实例 void）";
            if (targetMethod.ReturnType != typeof(void)) return "G9176 目标返回类型应为 void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2
                || ps[0].ParameterType != typeof(Rect) || ps[0].Name != "rightInRect"
                || ps[1].ParameterType != typeof(bool).MakeByRefType() || ps[1].Name != "elementClicked")
                return "G9176 形参签名不符（应为 Rect rightInRect, ref bool elementClicked）";
            if (posXMethod == null || posXMethod.IsStatic || posXMethod.ReturnType != typeof(float)
                || posXMethod.GetParameters().Length != 1
                || posXMethod.GetParameters()[0].ParameterType != typeof(ResearchProjectDef))
                return "G9176 PosX 形态不符（应为实例 float PosX(ResearchProjectDef)）";
            if (posYMethod == null || posYMethod.IsStatic || posYMethod.ReturnType != typeof(float)
                || posYMethod.GetParameters().Length != 1
                || posYMethod.GetParameters()[0].ParameterType != typeof(ResearchProjectDef))
                return "G9176 PosY 形态不符（应为实例 float PosY(ResearchProjectDef)）";
            if (cachedPosXMethod == null || cachedPosYMethod == null)
                return "G9176 托管缓存 helper 解析失败";
            MethodInfo tr = TranspilerMethod();
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9176 Transpiler 方法缺失或签名异常";

            MethodBody mb = targetMethod.GetMethodBody();
            byte[] il = mb == null ? null : mb.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9176 目标方法体不可读";
            // 自校准结构断言 (不写死历史计数): PosX 与 PosY 调用点在方法体内逐对出现,
            // 故两类调用 token 数必须相等且至少 1; 任一漂移即不挂载.
            int posXCalls = FindTokenOffsets(posXMethod).Count;
            int posYCalls = FindTokenOffsets(posYMethod).Count;
            if (posXCalls < 1 || posXCalls != posYCalls)
                return "G9176 结构漂移：PosX 调用=" + posXCalls + "，PosY 调用=" + posYCalls + "（应相等且至少 1）";
            return null;
        }

        
        // 同程序集成员解析后按名+声明类型+形参比对 (Module.ResolveMethod 后比对).
        private static List<int> FindTokenOffsets(MethodBase want)
    {
        List<int> hitsFound = new List<int>();
        if (want == null || targetMethod == null) return hitsFound;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(targetMethod, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return hitsFound;
            Type[] typeArgs = null;
            if (targetMethod.DeclaringType != null && targetMethod.DeclaringType.IsGenericType) typeArgs = targetMethod.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = targetMethod as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            int table = (ins.Token >> 24) & 0xFF;
            if (table != 0x06 && table != 0x0A && table != 0x2B) continue;
            MemberInfo resolved; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out resolved, out resolveError)) continue;
            MethodBase found = resolved as MethodBase;
            if (SameMethodBase(found, want)) hitsFound.Add(ins.Offset);
        }
        return hitsFound;
    }

        private static bool SameMethodBase(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType != b.DeclaringType) return false;
            if (a.IsStatic != b.IsStatic) return false;
            ParameterInfo[] pa = a.GetParameters(), pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int k = 0; k < pa.Length; k++)
                if (pa[k].ParameterType != pb[k].ParameterType) return false;
            return true;
        }

        private static bool IsCallTo(CodeInstruction ci, MethodBase expected)
        {
            if (ci == null || expected == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            return SameMethodBase(ci.operand as MethodBase, expected);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 异常安全修复：先 IL.Copy 出 pristine 快照（逐条 new CodeInstruction，Core.cs IL.Copy 同款），
            // 只在另一份副本 list 上改写；计数不符/未就绪/任何异常一律交回未改副本。原实现以浅拷贝
            // 列表就地改写与入参共享的指令对象，catch 交回的是已被部分改写的对象。
            List<CodeInstruction> pristine = IL.Copy(instructions);
            try
            {
                Resolve();
                List<CodeInstruction> list = IL.Copy(pristine);
                if (State == null || !State.Active) { passthroughs++; return pristine; }
                if (targetMethod == null || posXMethod == null || posYMethod == null
                    || cachedPosXMethod == null || cachedPosYMethod == null)
                {
                    passthroughs++;
                    return pristine;
                }
                // 先只读扫描调用点 (不改任何指令): 两类调用点须各至少 1 且相等 (逐对出现).
                int countX = 0, countY = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (IsCallTo(list[i], posXMethod)) countX++;
                    else if (IsCallTo(list[i], posYMethod)) countY++;
                }
                if (countX < 1 || countX != countY) { passthroughs++; return pristine; }
                // 扫描通过后才改写: 只换操作数并把 opcode 归一为 call (helper 为静态方法,
                // 栈形态 [this, def] -> float 与原实例调用完全相同).
                for (int i = 0; i < list.Count; i++)
                {
                    if (IsCallTo(list[i], posXMethod))
                    {
                        list[i].operand = cachedPosXMethod;
                        list[i].opcode = OpCodes.Call;
                        anchoredSites++;
                    }
                    else if (IsCallTo(list[i], posYMethod))
                    {
                        list[i].operand = cachedPosYMethod;
                        list[i].opcode = OpCodes.Call;
                        anchoredSites++;
                    }
                }
                return list;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9176", e);
                guardedFallbacks++;
                return IL.Copy(instructions);   // 新鲜未改副本，绝不交回已部分改写的 list
            }
        }

        private static long FloatBits(float v)
        {
            // float->double 转换精确, 用 double 位型 (各运行时都有 DoubleToInt64Bits).
            return BitConverter.DoubleToInt64Bits((double)v);
        }

        private static bool TryGetFramePos(ResearchProjectDef def, out Vector2 pos)
        {
            pos = default(Vector2);
            lock (cacheLock)
            {
                int frame = Time.frameCount;
                if (frameCache == null || frameCacheFrame != frame)
                {
                    if (frameCache == null) frameCache = new Dictionary<PosKey, Vector2>();
                    else frameCache.Clear();
                    frameCacheFrame = frame;
                }
                PosKey key = new PosKey();
                key.DefHash = def.shortHash;
                key.XBits = FloatBits(def.ResearchViewX);
                key.YBits = FloatBits(def.ResearchViewY);
                return frameCache.TryGetValue(key, out pos);
            }
        }

        private static void StoreFramePos(ResearchProjectDef def, Vector2 pos)
        {
            lock (cacheLock)
            {
                if (frameCache == null) frameCache = new Dictionary<PosKey, Vector2>();
                if (frameCache.Count >= CacheLimit) frameCache.Clear();
                PosKey key = new PosKey();
                key.DefHash = def.shortHash;
                key.XBits = FloatBits(def.ResearchViewX);
                key.YBits = FloatBits(def.ResearchViewY);
                frameCache[key] = pos;
            }
        }

        private static float ComputePosX(MainTabWindow_Research instance, ResearchProjectDef def)
        {
            try
            {
                if (posXMethod != null)
                    return (float)posXMethod.Invoke(instance, new object[] { def });
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9176", e); guardedFallbacks++; }
            return def.ResearchViewX * 190f;
        }

        private static float ComputePosY(MainTabWindow_Research instance, ResearchProjectDef def)
        {
            try
            {
                if (posYMethod != null)
                    return (float)posYMethod.Invoke(instance, new object[] { def });
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9176", e); guardedFallbacks++; }
            return def.ResearchViewY * 100f;
        }

        private static Vector2 GetFramePos(MainTabWindow_Research instance, ResearchProjectDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Vector2 pos;
            if (TryGetFramePos(def, out pos))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return pos;
            }
            if (meter) ModuleProbe.Miss(Slot);
            pos = new Vector2(ComputePosX(instance, def), ComputePosY(instance, def));
            StoreFramePos(def, pos);
            return pos;
        }

        private static float CachedPosX(MainTabWindow_Research instance, ResearchProjectDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                return GetFramePos(instance, def).x;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9176", e);
                guardedFallbacks++;
                return ComputePosX(instance, def);
            }
        }

        private static float CachedPosY(MainTabWindow_Research instance, ResearchProjectDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                return GetFramePos(instance, def).y;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9176", e);
                guardedFallbacks++;
                return ComputePosY(instance, def);
            }
        }

        public static string Report()
        {
            int entries = 0;
            lock (cacheLock) { if (frameCache != null) entries = frameCache.Count; }
            return "G9176 hits=" + hits + " fallbacks=" + guardedFallbacks
                   + " anchoredSites=" + anchoredSites + " passthroughs=" + passthroughs
                   + " cacheEntries=" + entries;
        }
    }
}
