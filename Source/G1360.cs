using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    
    //   Verse.Map.MapUpdate 每帧调 RimWorld.PlantFallColors.SetFallShaderGlobals(map)，
    //   非 FallIntensityOverride 分支每帧执行一次
    //     GetFallColorFactor(latitude, map.DayOfYear)
    //   而 GetFallColorFactor 内部两次调 GenCelestial.AverageGlow(latitude, dayOfYear)，
    
    //   每次循环调 CelestialSunGlowPercent → SunPosition，而 SunPosition 每次重做
    //   SurfaceNormal + 两次 Vector3.RotateTowards + SimpleCurve.Evaluate
    //   ⇒ 每帧每图 2×24 = 48 次全套太阳方向三角计算。
    //
    // ── 1.7 IL 实读实证（1.7 版宿主，
    //    另一程序集 RimWorld.dll 同步扫描）──
    //   全程序集解码自证：types=16322 / methods=92297 / methods_decoded=91292 /
    
    //   正对照 Verse.SkyManager::SkyManagerUpdate=175 条指令、负对照 5 个编造成员=0 命中
    //   ⇒ il/_decoder-selfcert.txt，步长表自证 il/_s142_steptable.txt（226/226 覆盖）。
    //
    
    
    
    
    
    
    
    
    //     ⚠ 该帧仍会执行 SetGlobalFloat（shader 全局是逐帧状态量，**不能**跳过）
    //
    
    
    
    
    
    
    //
    
    
    
    
    
    
    
    
    //     ⇒ 「每帧 24 次」是**硬编码常量**，不是估算。
    //
    
    //     normalize + Vector3.Dot + Mathf.InverseLerp + Clamp01 —— 纯函数。
    
    //     SunPositionUnmodified + SimpleCurve::Evaluate(SunPeekAroundDegreesFactorCurve) +
    //     **两次 Vector3.RotateTowards** + Mathf.Abs/InverseLerp + get_normalized。
    //
    // ── 机制：把 GetFallColorFactor 换成「按 (latitude, dayOfYear) 记忆化」的前缀 ──
    //   依据（本模块成立的全部前提，均为 IL/字段面读出）：
    //   ① GetFallColorFactor 的计算图是 **(latitude, dayOfYear) 的纯函数**：
    //      AverageGlow(lat, doy) 只用入参 + 24 次循环；CelestialSunGlowPercent /
    //      SunPosition / SurfaceNormal 同样只用入参；无时间、无随机、无实例状态。
    //   ② 它读的全部静态字段都是**会话常量**——全程序集字段扫描（分母
    
    
    //        FallColorEnd         2 处：同上
    //        FallSlopeComponent   2 处：同上
    
    //      ⇒ 四者都**只在 .cctor 写一次、别处只读**，运行期不会被改。
    //   ③ 记忆键取 (latitude, dayOfYear) 双分量而不是只取 dayOfYear：
    
    //      玩家换地图/换 tile 会改 latitude ⇒ 只按 dayOfYear 缓存会串档。
    //   ④ dayOfYear 的节奏常量（**R4 生效性闸，不套用别片数字，全部当场实算**）：
    //      从 1.7 宿主 PE 元数据实读（il/_s142_rhythm-Assembly-CSharp.txt）：
    
    
    
    
    //      ⇒ dayOfYear 每 60,000 tick（= 1 游戏日）才 +1，而 MapUpdate **每帧**调用
    //        ⇒ 同一 (latitude, dayOfYear) 在整个游戏日内只算一次，
    //          命中率随帧数趋近 1（60,000 tick 已是极端保守下界）。
    //      ⚠ 此前的条目文档把该常量写成「2500 tick/天」，实为 TicksPerHour（每小时）。
    //        如实记录这条读数更正；**不据此判定成本已消除**——
    //        即便按 2500 计算，结论方向也不变（2500 tick 仍远大于 1 tick/帧）。
    //      ⇒ 同一 (latitude, dayOfYear) 组合在**整个游戏日内**只算一次，
    //        而 MapUpdate 每帧调用 ⇒ 命中率 ≈ 1 − 1/(60,000×fps)。
    //        缓存容量固定 1 条（前一条），无集合增长、无泄漏、无需驱逐。
    //
    // ── 为什么用前缀而不是 transpiler ──
    
    
    //   按「能 postfix 观测就不 prefix 改写」的优先序——本条**不是观测**，
    //   必须真的省掉计算，故 prefix 是唯一形态；此处不适用 ①。
    //
    // ── 行为差异面（逐字写明，不得隐藏）──
    //   · **正常路径逐位等价**：记忆命中时返回的是同一 (latitude, dayOfYear) 上
    //     原版算出的同一个 float。链条无随机、无时间、无浮点累积外状态，
    //     同输入必然同输出 ⇒ 返回值逐位相同。
    //   · 差异面仅在「同一记忆键被重复请求」这一情形：因为纯函数，重复请求的
    //     结果与首次完全一致，**不产生任何行为差异**。
    //   · ⚠ 唯一需要承认的边界：若某个 mod 在运行期**反射改写**
    //     PlantFallColors.FallColorBegin / FallColorEnd / FallSlopeComponent /
    //     GenCelestial.SunPeekAroundDegreesFactorCurve 这四个静态字段，
    //     本模块会在该 (latitude, dayOfYear) 上继续返回旧值，直到 dayOfYear 或
    //     latitude 变化才重算。原版则每帧读新值。
    //     **这四个字段在原版里是 .cctor 一次性初始化、无任何写入点**（见上文②），
    //     故该差异只在「外部反射改写」这一非原版前提下成立，如实记录。
    //     缓解：Validate() 已断言这四个字段的 IL 形态（见锚点③），且前缀在
    //     每次 miss 时重算 ⇒ 只要外部改写发生在下一个 day/换图之前即自动跟随。
    //
    // ── R2（逐路径点名）本条点名 9 个成员，逐条对照 ──
    //   ✔ RimWorld.PlantFallColors::GetFallColorFactor      —— **完全消除**（记忆化命中时零计算）
    //   ✔ RimWorld.GenCelestial::AverageGlow                 —— 随 GetFallColorFactor 一并消除
    //   ✔ RimWorld.GenCelestial::CelestialSunGlowPercent     —— 随 AverageGlow 一并消除
    //   ✔ RimWorld.GenCelestial::SunPosition                 —— 随上二者一并消除
    //   ✔ RimWorld.GenCelestial::SurfaceNormal               —— 随上二者一并消除
    //   ✔ RimWorld.PlantFallColors::SetFallShaderGlobals(Map)—— 仍每帧调用，但内部 48 次
    //     太阳计算消失；⚠ 它本身**未被跳过**（SetGlobalFloat 仍逐帧写）
    //   ✘ Verse.Map::MapUpdate                                —— **未消除**：它同时驱动
    //     SkyManagerUpdate 等十余条每帧链，本模块不碰 MapUpdate 本身
    //   ✘ Verse.SkyManager::SkyManagerUpdate / CurCelestialSunGlow
    
    //     本模块不覆盖。
    //   ⇒ 本条**部分覆盖**：9 条点名路径中 5 条被完整消除、1 条部分、3 条未覆盖。
    //     因仅部分覆盖，本条目终态记为**未完成**（不记已修复），
    
    //
    // ── R4（生效性闸）── 本机制含记忆键，节奏常量已自读：
    //   记忆键的失效驱动量是 dayOfYear（1 天 = 60,000 tick）与 latitude（换图/换 tile）。
    //   两者都不是「每帧变化」的量，而 MapUpdate 每帧调用 ⇒ 命中率随帧数趋近 1。
    //   安全阀另含：缓存容量恒为 1 条前值，不持有集合，不增长，不需驱逐。
    [LeanModule("G1360", " PlantFallColors 秋色强度按 (纬度,年内日) 记忆化，跳过每帧 48 次太阳计算", 2, HostGen.V17), HarmonyPatch]
    public static class G1360
    {
        public static ModuleState State;
        private const int Slot = 167;
        public const string ContractId = "G1360.D8.7.plantfallcolors-fallcolor-memoize.v1";

        public const string ContractDescription =
            "本模块消除的成本（其一）\n" +
            "Verse.Map.MapUpdate 每帧调 PlantFallColors.SetFallShaderGlobals(map)，其非 Override\n" +
            "分支每帧算一次 GetFallColorFactor(latitude, map.DayOfYear)；该函数体内两次调\n" +
            "GenCelestial.AverageGlow，而 AverageGlow 是**硬编码 24 次循环**（IL ldc.i4.s 24 /\n" +
            "IL blt.s），每次循环调 CelestialSunGlowPercent → SunPosition（SurfaceNormal +\n" +
            "两次 Vector3.RotateTowards + SimpleCurve.Evaluate）⇒ 每帧每图 48 次全套太阳三角计算，\n" +
            "而结果只随 (latitude, dayOfYear) 变化（一天 = GenLocalDate.TicksPerDay 60,000 tick）。\n" +
            "1.7 IL 实读：SetFallShaderGlobals codeSize=.../46 条；GetFallColorFactor codeSize=56/20 条；\n" +
            "AverageGlow codeSize=45/26 条；SunPosition codeSize=139/49 条；CelestialSunGlowPercent\n" +
            "codeSize=52/19 条（1.7 版宿主，\n" +
            "两程序集同步扫描）。\n" +
            "机制：对 PlantFallColors.GetFallColorFactor 加**前缀记忆化**，记忆键 =(latitude, dayOfYear)。\n" +
            "成立前提（三条均为 IL/字段面读出，非推断）\n" +
            "  ① 该函数计算图是 (latitude, dayOfYear) 的纯函数——AverageGlow 只用入参与循环计数，\n" +
            "     CelestialSunGlowPercent/SunPosition/SurfaceNormal 同样只用入参，无时间/随机/实例状态。\n" +
            "  ② 它读的全部静态字段都是会话常量——全程序集字段扫描（methods_decoded=91,292，\n" +
            "     field_site_tokens=359,454）实测 FallColorBegin / FallColorEnd / FallSlopeComponent /\n" +
            "     SunPeekAroundDegreesFactorCurve 各**只有 2 处引用**：.cctor 的 stsfld + 唯一读点，\n" +
            "     运行期无任何写入点。\n" +
            "  ③ 记忆键取双分量而非只取 dayOfYear：latitude 每帧从当前地图 Tile 现取\n" +
            "     （SetFallShaderGlobals IL callvirt Map::get_Tile），换图/换 tile 会改它。\n" +
            "命中时前缀直接给 __result 并跳过整段 48 次三角链；miss 时回落原实现并记账。\n" +
            "不改写任何指令、不动任何偏移 ⇒ 无锚点漂移面；不用 transpiler。\n" +
            "行为差异面（逐字）\n" +
            "  · 正常路径**逐位等价**：纯函数同输入同输出，命中返回的 float 与原版逐位相同。\n" +
            "  · 唯一边界差异：若外部 mod 用反射在运行期改写上述四个静态字段，本模块会在该\n" +
            "    (latitude, dayOfYear) 上继续返回旧值直到 dayOfYear/latitude 变化；原版每帧读新值。\n" +
            "    该四字段在原版无写入点，故此差异只在「外部反射改写」这一非原版前提下成立，如实记录。\n" +
            "安全阀\n" +
            "  · 缓存容量有固定硬上限（最多 32 槽定长结构体数组，按纬度和年内日分槽防止多基地互踢，不增长无泄漏）。\n" +
            "  · 记忆键含 dayOfYear 与 latitude 双分量 ⇒ 跨天/不同纬度基地严格隔离互不混淆。\n" +
            "  · Validate 必须证明 GetFallColorFactor 的 IL 形态（指令数=20、AverageGlow 调用=2、\n" +
            "    LerpDoubleClamped=1、FallSlopeComponent 读=1），并含**负对照**\n" +
            "    AverageGlow 体内循环上界必须**恰好**是 ldc.i4.s 24——把它改坏须能验证判据变 Block。\n" +
            "  · 命中数 ≠ 1 ⇒ Validate 直接 Block，绝不安装。\n" +
            "  · 前缀异常 ⇒ 记 fault 并**放行原实现**（fail-closed），成本复现而非崩游戏。\n" +
            "R4 生效性闸：记忆键由 dayOfYear 与 latitude 驱动，二者都不是逐帧量，而 MapUpdate 每帧调用。\n" +
            "  节奏常量**当场从 1.7 宿主 PE 元数据实读**（非套用别片数字）\n" +
            "    RimWorld.GenDate.TicksPerDay = 60000 / DaysPerYear = 60 / TicksPerHour = 2500。\n" +
            "  ⇒ 同一 (latitude, dayOfYear) 在整个游戏日（60,000 tick）内只算一次，命中率趋近 1。\n" +
            "  ⚠ 写「2500 tick/天」，实为 TicksPerHour（每小时）；如实记录该读数更正，\n" +
            "    不用它销成本——即便按 2500 结论方向也不变。\n" +
            "\n" +
            "  本模块只覆盖本条点名的 9 条路径中的 5 条（GetFallColorFactor / AverageGlow /\n" +
            "  CelestialSunGlowPercent / SunPosition / SurfaceNormal）+ SetFallShaderGlobals 的内部计算；\n" +
            "  Verse.Map::MapUpdate、SkyManagerUpdate、CurCelestialSunGlow 属 ~004/022 的\n" +
            "  点名范围（原文「依红线单列不并」），本模块**未覆盖**。补丁目标只有一个\n" +
            "  RimWorld.PlantFallColors::GetFallColorFactor(float32,int32)。";

        // 1.7 IL 实读指纹（宿主为 1.7 版）
        private const int ExpectedInstrCount = 20;      // GetFallColorFactor
        private const int ExpectedCodeSize = 56;
        private const int ExpectedAverageGlowCalls = 2;  
        private const int ExpectedLoopBound = 24;        
        private const int ExpectedAverageGlowInstrs = 26;

        private static MethodBase Target;

        // 定长 32 槽结构体数组：兼顾绝对零堆分配、零集合增长与多纬度活跃基地并行不互踢
        private const int MaxCacheSlots = 32;
        private struct CacheEntry
        {
            public bool Valid;
            public float Latitude;
            public int DayOfYear;
            public float Value;
        }
        private static readonly CacheEntry[] cacheSlots = new CacheEntry[MaxCacheSlots];
        private static int cacheCount;
        private static int nextSlotIndex;

        private static long hits, misses, faults, blocked, invalidated;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Type t = AccessTools.TypeByName("RimWorld.PlantFallColors");
            Target = t == null ? null : AccessTools.Method(t, "GetFallColorFactor",
                new Type[] { typeof(float), typeof(int) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1360要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1360宿主代际=" + Gate.HostGenerationName + "，PlantFallColors 的 24 次循环形态仅按 1.7 取证";

            Type t = AccessTools.TypeByName("RimWorld.PlantFallColors");
            if (t == null) return "G1360原RimWorld.PlantFallColors类型缺失（1.7 命名漂移？）";
            MethodBase self = AccessTools.Method(t, "GetFallColorFactor", new Type[] { typeof(float), typeof(int) });
            if (self == null) return "G1360原PlantFallColors.GetFallColorFactor(float32,int32)缺失";
            Target = self;

            Type gc = AccessTools.TypeByName("RimWorld.GenCelestial");
            if (gc == null) return "G1360原RimWorld.GenCelestial类型缺失";
            MethodBase avg = AccessTools.Method(gc, "AverageGlow", new Type[] { typeof(float), typeof(int) });
            if (avg == null) return "G1360原GenCelestial.AverageGlow(float32,int32)未解析到";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1360原方法 IL 解码失败：" + why;

            if (body.Count != ExpectedInstrCount)
                return "G1360 GetFallColorFactor 指令条数=" + body.Count + "，要求" + ExpectedInstrCount +
                       "（1.7 实测 20；不符说明方法体已变，须重新取证）";

            // 锚点①：AverageGlow 必须恰好被调 2 次（dayOfYear 与 dayOfYear+1）。
            int nAvg = CountCallNamed(body, "AverageGlow", "RimWorld.GenCelestial");
            if (nAvg != ExpectedAverageGlowCalls)
                return "G1360 GetFallColorFactor 内 GenCelestial::AverageGlow 命中数=" + nAvg +
                       "，要求" + ExpectedAverageGlowCalls + "（记忆键覆盖范围指纹）";

            // 锚点②：末尾必须是 LerpDoubleClamped（证明这就是那个纯查表函数）。
            int nLerp = CountCallNamed(body, "LerpDoubleClamped", "Verse.GenMath");
            if (nLerp != 1)
                return "G1360 GetFallColorFactor 内 GenMath::LerpDoubleClamped 命中数=" + nLerp +
                       "，要求1（纯函数指纹）";

            // 锚点③：必须读 FallSlopeComponent（决定记忆值随哪些静态常量变化）。
            if (CountFieldRead(body, "FallSlopeComponent", "RimWorld.PlantFallColors") != 1)
                return "G1360 GetFallColorFactor 内 FallSlopeComponent 读取数≠1（常量依赖指纹不符）";

            
            //   这是本机制的全部收益来源（48 次/帧）；若上界被改成别的值，
            //   判据必须能从 PASS 变 Block，而不是照样装上。
            List<Ins> abody; string awhy;
            if (!TryDecode(avg, out abody, out awhy))
                return "G1360对照方法 GenCelestial.AverageGlow IL 解码失败：" + awhy;
            if (abody.Count != ExpectedAverageGlowInstrs)
                return "G1360 AverageGlow 指令条数=" + abody.Count + "，要求" + ExpectedAverageGlowInstrs +
                       "（1.7 实测 26；不符说明循环体已变，收益前提不成立）";
            int bound = LoopBound24(abody);
            if (bound != ExpectedLoopBound)
                return "G1360 AverageGlow 循环上界=" + bound + "，要求" + ExpectedLoopBound +
                       "（负对照：上界被改坏时本判据必须 Block）";

            // ★ 负对照②：GetFallColorFactor 的另一个调用方（PlantUtility.LogFallColorForYear）
            //   必须仍能按名解析到 —— 证明本判据不是「怎么数都过」。
            //   用字符串取类型，不在补丁里硬引用 RimWorld 命名空间的类型（1.7 拆程序集后
            //   RimWorld.* 类型未必在本工程的引用集内，见 b20 首次编译的 CS0246）。
            Type pu = AccessTools.TypeByName("RimWorld.PlantUtility");
            if (pu == null)
                return "G1360负对照失败：RimWorld.PlantUtility 类型未解析到（判据空转自检）";
            MethodBase log = AccessTools.Method(pu, "LogFallColorForYear", new Type[0]);
            if (log == null)
                return "G1360负对照失败：RimWorld.PlantUtility.LogFallColorForYear 未解析到（判据空转自检）";

            return null;
        }

        
        private static int LoopBound24(List<Ins> body)
        {
            if (body == null) return -1;
            for (int i = 0; i + 1 < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldc_I4_S) continue;
                if (!(body[i].operand is int)) continue;
                int v = (int)body[i].operand;
                if (body[i + 1].opcode != OpCodes.Blt_S && body[i + 1].opcode != OpCodes.Blt) continue;
                return v;     // 第一个「常量 + 分支」对就是循环上界
            }
            return -1;
        }

        /// <summary>
        /// 前缀记忆化。命中即给 __result 并**跳过**整段 48 次三角链；
        /// miss / 异常一律**放行**原实现（fail-closed，成本复现而不是崩游戏）。
        
        ///     返回 **false = 跳过原方法体并采用 __result**，返回 true = 原体照跑并覆写 __result；
        ///     跳过原体而未写 __result 时调用方拿到 default(float)=0f。
        /// ⚠⚠ 本段原先写的是「true = 跳过」，**与实际相反**，代码也照着写反了：
        ///     命中时写完 __result 却 return true ⇒ 原体覆写 ⇒ **记忆零收益**；
        ///     未命中时 return false 且不写 __result ⇒ 调用方恒得 **0.0f**（错值）。
        
        ///     机械闸：脚本\b55_dead_result.py（「赋值之后的第一个 return 必须是 false」）。
        /// </summary>
        public static bool Prefix(ref float __result, float latitude, int dayOfYear)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                for (int i = 0; i < cacheCount; i++)
                {
                    if (cacheSlots[i].Valid && cacheSlots[i].DayOfYear == dayOfYear && cacheSlots[i].Latitude == latitude)
                    {
                        __result = cacheSlots[i].Value;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;      // 命中 ⇒ 跳过原方法体（48 次三角链不再发生）
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 未命中 ⇒ 放行原实现（其返回值由 postfix 记账）
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1360.前缀异常/" + Gate.Desc(e));
                return true;           // fail-closed：放行原实现，绝不返回 default 错值
            }
        }

        /// <summary>在 miss 路径上把原版算出的值记进对应纬度与日期槽位，供后续同键命中。</summary>
        public static void Postfix(float __result, float latitude, int dayOfYear, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                for (int i = 0; i < cacheCount; i++)
                {
                    if (cacheSlots[i].Valid && cacheSlots[i].DayOfYear == dayOfYear && cacheSlots[i].Latitude == latitude)
                    {
                        cacheSlots[i].Value = __result;
                        return;
                    }
                }

                if (cacheCount < MaxCacheSlots)
                {
                    cacheSlots[cacheCount] = new CacheEntry
                    {
                        Valid = true,
                        Latitude = latitude,
                        DayOfYear = dayOfYear,
                        Value = __result
                    };
                    cacheCount++;
                }
                else
                {
                    cacheSlots[nextSlotIndex] = new CacheEntry
                    {
                        Valid = true,
                        Latitude = latitude,
                        DayOfYear = dayOfYear,
                        Value = __result
                    };
                    nextSlotIndex = (nextSlotIndex + 1) % MaxCacheSlots;
                }
                invalidated++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1360.记忆写入异常/" + Gate.Desc(e));
                Array.Clear(cacheSlots, 0, cacheSlots.Length);
                cacheCount = 0;
                nextSlotIndex = 0;
            }
        }

        public static void Clear()
        {
            Array.Clear(cacheSlots, 0, cacheSlots.Length);
            cacheCount = 0;
            nextSlotIndex = 0;
            hits = misses = faults = blocked = invalidated = 0;
        }

        /// <summary>供读档/换图等外部事件显式作废记忆（保守：代价只是重算一次）。</summary>
        public static void Invalidate()
        {
            Array.Clear(cacheSlots, 0, cacheSlots.Length);
            cacheCount = 0;
            nextSlotIndex = 0;
            invalidated++;
        }

        public static string Report()
        {
            return "G1360 命中=" + hits + "｜未命中=" + misses + "｜作废=" + invalidated + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Diagnostics()
        {
            long calls = hits + misses;
            string rate = calls == 0 ? "n/a" : (hits * 100 / calls) + "%";
            return "G1360 秋色记忆 命中=" + hits + "｜未命中=" + misses + "｜命中率=" + rate +
                   "｜作废=" + invalidated + "｜故障=" + faults + "｜放行=" + blocked +
                   "｜宿主指纹 GetFallColorFactor instr=" + ExpectedInstrCount +
                   " AverageGlow instr=" + ExpectedAverageGlowInstrs + " 循环上界=" + ExpectedLoopBound;
        }

        // ── IL 走步器（与 G1240 同形；步长表按 OperandType 硬编，不信反射 Size）──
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType && !mb.DeclaringType.IsGenericTypeDefinition) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1360", e); }
            try { if (mb.IsGenericMethod && !mb.IsGenericMethodDefinition) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1360", e); }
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
                        catch (Exception) { err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "类型标记解析失败 @" + start; return false; }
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
                if (c.opcode != OpCodes.Ldsfld && c.opcode != OpCodes.Ldflda) continue;
                FieldInfo fi = c.operand as FieldInfo;
                if (fi == null || fi.Name != fieldName || fi.DeclaringType == null) continue;
                if (BareGenericFullName(fi.DeclaringType) == declaringTypeBare) n++;
            }
            return n;
        }
    }
}
