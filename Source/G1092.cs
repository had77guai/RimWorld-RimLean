using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1092 · 远景剪影的材质缓存满了直接清空，不销毁旧材质
    
    //
    // 校准：按 1.7 宿主二进制逐方法实读核对（方法体长度 / 阈值常量次数 / 成员解析）。
    //
    // 1.7 IL 实读证据（对 Assembly-CSharp 逐方法实读指令流，读法先以正对照自证有效：
    //   正对照 DrawDynamicThings = 165 条指令，全程序集无未知操作码。
    
    //   实读对象：Verse.SilhouetteUtility 等宿主类型；
    //   以下指令级结论均来自该次实读）：
    //
    //   对象：Verse.SilhouetteUtility::GetCachedSilhouetteData(Thing)
    
    
    
    
    
    
    
    //     缓存越过 512 整体 Clear 之后，50 余条指令里**没有任何一处**调用 SilhouetteCacheValue.Dispose
    //
    
    //     ⇒「清空后整批重建峰值」在 1.7 上**成立**：
    //     被清掉的 512 个 SilhouetteCacheValue 各自持有两张 Unity 材质，
    //     原版只把托管引用扔掉，从不调 Dispose ⇒ Unity 侧材质资源不释放。
    //     这些对象只能等 GC 回收托管壳，Unity 的材质/GPU 资源不随托管 GC 走。
    //
    // 本模块做什么：
    //   在原体执行**之前**补一步——当 Count>512（也就是原体马上要 Clear 的
    //   那一刻）先把每个缓存值 Dispose 掉，再让原体照常 Clear。
    //   ⇒ 行为面：被丢的那批材质本来就再也不会被取用（Clear 之后键已不存在），
    //     Dispose 只是把它们该做的清理补上，不改变任何一张**仍留在缓存里**的材质。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 成本结构经 IL 实读成立（Clear 无 Dispose 是二进制里的事实）。
    //   B 不成立 —— 这是待优化的性能问题（材质泄漏+重建尖峰），不是「自述非性能」。
    //   C 不成立 —— 清理点有托管入口点（就是 GetCachedSilhouetteData 方法体本身），
    //              不存在机制性不可行，无需联网先例即可判。
    //   D 不成立 —— 本模块只补 Destroy，不删任何一次判定，也不改任何数值。
    //
    // 代价与边界（不夸大）：
    //   Dispose 用反射 Invoke 调用，只在「缓存真的越过 512 那一刻」发生，
    //   不是每帧路径；一次越过是 512 次 Invoke，属事件性成本。
    //   本模块**不**减少重建尖峰本身（那要改缓存策略，属另一条优化主张），
    //   只把无界材质泄漏收住。
    // =====================================================================
    [LeanModule("G1092", "远景剪影材质缓存清空前补 Dispose", 2, HostGen.V17)]
    public static class G1092
    {
        public static ModuleState State;
        public const string ContractId = "G1092.A0.silhouette-cache-dispose.v1";
        public const string ContractDescription =
            "改什么：游戏给远景的 pawn 画剪影轮廓时，会把画轮廓用的材质按物缓存起来。\n"
            + "缓存攒到 512 份以上时，游戏直接把这 512 份扔掉、重新开始攒。\n"
            + "可它只扔了「游戏里的那张纸」，没有通知引擎去释放材质本身。\n"
            + "于是一局玩久了，引擎里越积越多没人管也不会释放的材质（占显存）。\n"
            + "本模块在游戏清空缓存的**前一刻**，先按游戏自己写好的清理方法逐个通知释放。\n"
            + "\n"
            + "「materialCache 超 512 整体 Clear 而 SilhouetteCacheValue.Dispose 从未被调用」。\n"
            + "好处：材质泄漏有界——缓存每攒满一次就把那批真正释放掉，\n"
            + "不再随游戏时长单调增长。这里没有实测显存数字。\n"
            + "代价：每次攒满要额外做 512 次清理通知，属事件性开销，不在每帧路径上。\n"
            + "不改变什么：留在缓存里的材质一个字节都没动；剪影的画法、明暗、开关时机\n"
            + "全部照旧；清空这件事本身仍由原版在同样的时刻发生。\n"
            + "安全网：锚点在真程序集上按方法体 217 字节、512 这个阈值数恰好出现 1 次\n"
            + "逐项核对，并自带负对照（同类的 ShouldHighlight 方法体内不得出现该阈值数，\n"
            + "且 SilhouetteUtility.MaximumMaterialCache 必须恰好等于 512）。\n"
            + "任一条对不上即整模块不挂载。清理通知本身逐条包了 try，任何一条抛异常\n"
            + "都不影响其余条目，也不影响游戏原本的清空行为。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorIlBytes = 217;          // GetCachedSilhouetteData 方法体长度
        private const int AnchorMaxCacheHits = 1;       // 阈值常量 512 在方法体里出现次数
        private const int NegShouldHighlightMaxHits = 0; // 负对照：ShouldHighlight 不含该阈值
        private const int ExpectedMaxMaterialCache = 512;

        private static FieldInfo cacheField;      // materialCache
        private static MethodInfo disposeMethod;  // SilhouetteCacheValue.Dispose

        private static long scans, disposed, faults;
        private const int Slot = 146;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(SilhouetteUtility), "GetCachedSilhouetteData",
                                     new Type[] { typeof(Thing) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1092), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1092要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1092仅在宿主代际 1.7 上验证过";
            MethodBase t = Target();
            if (t == null) return "G1092原Verse.SilhouetteUtility.GetCachedSilhouetteData未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.SilhouetteUtility")
                return "G1092锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType.IsValueType == false)
                return "G1092锚点签名异常（应为返回 ValueTuple<Mesh,Material> 的值类型）";
            if (mi.IsStatic == false || mi.GetParameters().Length != 1)
                return "G1092锚点签名异常（应为单参静态方法）";

            // 反射成员：拿不到就不装，绝不装一个每次都反射失败的补丁
            FieldInfo cf = AccessTools.Field(typeof(SilhouetteUtility), "materialCache");
            if (cf == null) return "G1092原私有静态字段 materialCache 未找到";
            if (!cf.IsStatic) return "G1092 materialCache 不是静态字段";
            object probe = cf.GetValue(null);
            if (!(probe is IDictionary)) return "G1092 materialCache 不是 IDictionary 实现";

            // MaximumMaterialCache 必须是 512 —— 这是阈值判据的**正对照**
            FieldInfo maxF = AccessTools.Field(typeof(SilhouetteUtility), "MaximumMaterialCache");
            if (maxF == null) return "G1092原字段 MaximumMaterialCache 未找到";
            object maxV = null;
            try { maxV = maxF.GetValue(null); } catch (Exception e) { Probe.ReportException(Slot, "G1092", e); }
            if (maxV is int)
            {
                int mv = (int)maxV;
                if (mv != ExpectedMaxMaterialCache)
                    return "G1092原MaximumMaterialCache=" + mv + "，要求" + ExpectedMaxMaterialCache;
            }
            else if (maxV != null)
            {
                // const 字段 GetValue 返回 null 属正常（常量无存储），此时以字节判据为准
            }

            Type scv = AccessTools.TypeByName("Verse.SilhouetteUtility+SilhouetteCacheValue");
            if (scv == null) return "G1092嵌套类型 SilhouetteCacheValue 未找到";
            MethodInfo dm = AccessTools.Method(scv, "Dispose");
            if (dm == null) return "G1092SilhouetteCacheValue.Dispose 未找到";
            if (dm.GetParameters().Length != 0) return "G1092SilhouetteCacheValue.Dispose 不是无参方法";

            // ── 锚点字节判据（同一程序集内 MemberRef/MethodDef 均成立）────────
            int len = IlLength(t);
            if (len != AnchorIlBytes)
                return "G1092原方法体长度=" + len + "，要求" + AnchorIlBytes;

            int nMax = CountInt32Bytes(t, ExpectedMaxMaterialCache);
            if (nMax != AnchorMaxCacheHits)
                return "G1092原阈值 512 在方法体里出现次数=" + nMax + "，要求" + AnchorMaxCacheHits;

            // ── 判据自带负对照（否则「数 512」可能恒真空转）────────────────────
            MethodBase sh = AccessTools.Method(typeof(SilhouetteUtility), "ShouldHighlight",
                                              new Type[] { typeof(Thing) });
            if (sh == null) return "G1092负对照ShouldHighlight未解析到";
            int nMaxInSh = CountInt32Bytes(sh, ExpectedMaxMaterialCache);
            if (nMaxInSh != NegShouldHighlightMaxHits)
                return "G1092负对照ShouldHighlight方法体内512出现次数=" + nMaxInSh +
                       "，要求" + NegShouldHighlightMaxHits + "（阈值计数判据空转自检）";

            cacheField = cf;
            disposeMethod = dm;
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
            catch (Exception e) { Probe.ReportException(Slot, "G1092", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>统计某个 int32 常量的**字节形态**在方法体里出现多少次。</summary>
        private static int CountInt32Bytes(MethodBase host, int value)
        {
            byte[] il = IlBytes(host);
            if (il == null) return -1;
            byte[] pat = BitConverter.GetBytes(value);   // 小端 4 字节
            int n = 0;
            for (int i = 0; i + 4 <= il.Length; i++)
                if (il[i] == pat[0] && il[i + 1] == pat[1] && il[i + 2] == pat[2] && il[i + 3] == pat[3]) n++;
            return n;
        }

        /// <summary>原体即将 Clear 之前，先把每个缓存值按游戏自带的 Dispose 释放掉。
        /// 任何异常都吞掉：清理是补动作，绝不能因此挡住游戏原本的清空。</summary>
        private static void Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                FieldInfo cf = cacheField;
                MethodInfo dm = disposeMethod;
                if (cf == null || dm == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                IDictionary cache = cf.GetValue(null) as IDictionary;
                if (cache == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                // 只在原体**马上要**越过阈值清空的那一刻才动手，平时零开销。
                if (cache.Count <= ExpectedMaxMaterialCache) { if (meter) ModuleProbe.Miss(Slot); return; }
                scans++;
                if (meter) ModuleProbe.Hit(Slot);
                foreach (DictionaryEntry e in cache)
                {
                    object v = e.Value;
                    if (v == null) continue;
                    try { dm.Invoke(v, null); disposed++; }
                    catch (Exception ex) { Probe.ReportException(Slot, "G1092", ex); /* 单条清理失败不影响其余，也不影响原版清空 */ }
                }
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G1092.剪影材质清理/" + Gate.Desc(ex));
            }
        }

        public static void Clear()
        {
            scans = disposed = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1092 越过阈值次数=" + scans + "｜已释放材质值=" + disposed + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1092 越过阈值次数=" + scans + "｜已释放材质值=" + disposed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
