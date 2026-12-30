// G2302 · GenUI.BackgroundDarkAlphaForText 帧级记忆：同一渲染帧内不再重复跑「太阳辉光 × 雪深 × 生物群系」

// 合同：G2302.D9.6.genui-backgrounddarkalpha-framememo.v1
//

// 「同时每帧无条件绘制冬季阴影+地面光标签（DrawTextWinterShadow→BackgroundDarkAlphaForText 太阳光照计算
//   +雪深字段直读），非 Repaint 早退但 Repaint 内无节流，且同一帧 MouseoverReadout/全局控制区等三处重复调用
//   该阴影计算、无帧级缓存。」

//   证据锚点：727876、746752（同帧三处调用）、153301、153467（TotalDepth 字段直读）。
//
// ══ 1.7 IL 实读（宿主程序集 sha256=eb0826b8…c761c9f23，实测核算）══


//     [ 4- 5] Find.CurrentMap → GenCelestial.CurCelestialSunGlow()
//     [ 6- 9] if (Find.CurrentMap.Biome == BiomeDefOf.IceSheet) goto 用系数1
//     [10-15] 否则：Find.CurrentMap.snowGrid.TotalDepth / 1000f → Mathf.Clamp01(·)
//     [17-18] mulFactor = 1 或 Clamp01 结果

//   ⇒ 每次调用的成本：2~3 次 Find.CurrentMap 静态查找 + 一次 CurCelestialSunGlow() +
//     一次 Map.Biome + 一次 SnowGrid.TotalDepth（条目点名的「雪深字段直读」）+ 一次 Clamp01。

//     [0-1] 调用 BackgroundDarkAlphaForText()；[2-4] 若 > 0.001 则进绘制分支；
//     [5-15] 置 GUI.color 后 DrawTexture(UnderShadowTex) 再恢复 Color.white。
//   ⇒ DrawTextWinterShadow 本体很薄，**它唯一的实质成本就是那次 BackgroundDarkAlphaForText()**。

//
// ══ 三、机制（prefix 命中写 __result + return false；未命中 return true；postfix 记账）══
// · 记忆键 = `Verse.RealTime.frameCount`（原版每渲染帧 +1 的帧时钟；G1432/G1906 已用同一帧时钟做法）。
// · 同一帧内第 2、3 次调用直接回放上一次的浮点结果，**原体一次都不跑**。
// · ⚠ 为什么帧内恒定：游戏世界状态（天体辉光、雪深、生物群系）只在 Update 的 tick 里变，
//   而 OnGUI 的 Layout/Repaint 多趟都发生在同一渲染帧内、同一个 tick 之后 ⇒ 同一 frameCount 内
//   输入恒定。这与「地形行缓存」（cachedTerrain/cachedTerrainString）是同一种帧级缓存思路。
// · 帧号取不到（字段缺失/异常）⇒ 一律 return true 放行原体，永不用旧值。
//
// ══ 四、⚠ 本条目是**部分承载**，缺哪条路径（缺一条即不得记已修复）══

//   ① thingList 逐 thing 取 LabelMouseover 走 GenLabel.ThingLabel 并逐行绘制 —— **本模块未消**
//      （属 MouseoverReadoutOnGUI 本体 606 条指令的绘制链，需要逐 thing 的记忆化）。

//   ② 雪/沙行每帧拼接与 Translate 格式化（IL 实读 [172-182] / [205-219] 确有逐帧
//      String.Concat + TranslateSimple + String.Format）—— **本模块未消**；
//   ③ 四类 gas 查询与鱼群 LINQ 逐帧执行 —— **本模块未消**；
//   ④ 阴影计算无帧级缓存、同帧三处重复调用 —— **本模块已消**（本模块的全部作用面）。
// ⇒ 4 条路径只覆盖 1 条 ⇒ 该条目仍记 **尚未完全覆盖**，模块列填 G2302（承载即填，与状态正交）。
//
// ══ 五、行为差异面（逐字；差异必须点名到具体项，不能只写「可接受」）══
//   · 被回放的浮点值与原版当帧重算结果**逐位相同**（缓存的就是上一次原体算出来的那个值，
//     本模块自己从不参与运算）⇒ 不存在「近似值」风险。
//   · 唯一可能有差别的情形：某个 mod 在**同一渲染帧内、且在两次 OnGUI 之间**改了
//     CurrentMap / snowGrid.TotalDepth / CurCelestialSunGlow。正常游戏流程里世界状态不在帧中改变，
//     但这种 mod 存在时本模块会晚一帧才反映 —— 差异仅限一帧，且只影响文字底板透明度这一个视觉量。
//   · 不影响任何存档字段、不影响任何 Def/翻译表、不影响绘制顺序与输入。
//
// ══ 六、安全阀（全部 fail-safe）══
//   · 任何一步抛异常 ⇒ catch ⇒ return true ⇒ 原体照跑；
//   · Verse.RealTime.frameCount 解析不到或非 int ⇒ Validate 直接 Block，模块不装；

//   · Validate 断言指令数 24 / codeSize 83，且其中 CurCelestialSunGlow 调用=1、SnowGrid.get_TotalDepth 调用=1；

//
// ══ 七、R4 生效性核对 ══
// 门槛是「同帧第 2 次及以后的调用」，不是时间窗口、不是节奏常量：
//   · 条目说明明写同帧三处调用（证据 727876 / 746752）⇒ 每帧至少 2 次、常态 3 次；
//     本模块把 3 次收敛为 1 次 ⇒ 每次省掉 Find.CurrentMap×2~3 + CurCelestialSunGlow +
//     Map.Biome + SnowGrid.TotalDepth + Clamp01 一整条链。
//   · 与 1.7 任何节奏常量无关；即便某 mod 只调 1 次/帧，模块也只是什么都不做，无副作用。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G2302", "GenUI.BackgroundDarkAlphaForText 同帧记忆：太阳辉光×雪深×生物群系这条链每帧只算一次（原版同帧三处重复调用）", 2, HostGen.V17)]
    public static class G2302
    {
        public static ModuleState State;
        public const string ContractId = "G2302.D9.6.genui-backgrounddarkalpha-framememo.v1";

        // ── 1.7 IL 实读指纹（IL 探针实测，不手数）──
        private const int BgInstrs = 24;      // BackgroundDarkAlphaForText 实测 24 条
        private const int BgCodeSize = 83;    
        private const int ShadowInstrs = 17;  // DrawTextWinterShadow 实测 17 条

        public const string ContractDescription =
            "本模块**部分承载**条目：只消「每帧无条件绘制冬季阴影时，\n" +
            "DrawTextWinterShadow→BackgroundDarkAlphaForText 这条阴影计算在同一帧被重复调用」这一条路径。\n" +
            "1.7 IL 实读（宿主程序集 sha256=eb0826b8…c761c9f23，实测核算）\n" +
            "  ▓ BackgroundDarkAlphaForText codeSize=83 / 24 条\n" +
            "    [0-3] Find.CurrentMap==null ⇒ return 0；[4-5] GenCelestial.CurCelestialSunGlow；\n" +
            "    [6-9] Biome==IceSheet ⇒ 系数 1；[10-15] 否则 SnowGrid.TotalDepth/1000 → Mathf.Clamp01；\n" +
            "    [19-23] return 0.41f * glow * 系数。\n" +
            "  ▓ DrawTextWinterShadow(Rect) codeSize=62 / 17 条：调一次上面那个方法，>0.001 才绘制\n" +
            "    UnderShadowTex ⇒ **它唯一的实质成本就是那一次调用**。\n" +
            "机制：记忆键 = (Verse.RealTime.frameCount, Verse.Find.CurrentMap)（按渲染帧号 + 当前地图对象引用分槽，\n" +
            "  同帧最多缓存 8 张地图槽位，使用预分配弱引用避免阻止已卸载地图回收且超限回退原体）。\n" +
            "  同帧同图第 2/3 次调用直接回放上一次原体算出的浮点值（prefix 写 __result + return false），\n" +
            "  原体一次都不跑；postfix 负责记账。帧号取不到 ⇒ 一律 return true 放行原体；\n" +
            "  即使多基地/分屏小地图 Mod 在同一渲染帧内连续切换 Find.CurrentMap 也严格按图隔离、绝不串用。\n" +
            "行为差异面：回放值与原版当帧同图重算结果逐位相同（本模块自己从不参与运算）；唯一差别是\n" +
            "  某 mod 若在**同一渲染帧内两次 OnGUI 之间**于同一地图内篡改 TotalDepth / 太阳辉光，\n" +
            "  本模块会晚一帧反映 ⇒ 差异仅一帧且只影响文字底板透明度这一个视觉量。\n" +
            "⚠ \n" +
            "  条目【详述】点名 4 条每帧重算路径，本模块只消第 ④ 条（阴影计算无帧级缓存）\n" +
            "   ① thingList 逐 thing 取 LabelMouseover 走 GenLabel.ThingLabel 并逐行绘制 —— **未消**；\n" +
            "   ② 雪/沙行每帧拼接与 Translate 格式化（IL [...-...]/[...-...] 实读确有 Concat+Format）—— **未消**；\n" +
            "   ③ 四类 gas 查询与鱼群 LINQ 逐帧执行 —— **未消**；\n" +
            "   ④ 阴影计算无帧级缓存、同帧三处重复调用 —— **已消**（本模块全部作用面）。\n" +
            "  多条路径须逐条覆盖，缺一条即属部分覆盖 ⇒ 不得记已修复。\n" +
            "安全阀：异常 ⇒ catch ⇒ return true；RealTime.frameCount 取不到 ⇒ Validate Block；\n" +
            "  Validate 断言 24 条 / codeSize 83 / CurCelestialSunGlow=1 / get_TotalDepth=1；\n" +
            "  负对照 3 条编造成员名必须解析为 0；解码器操作码表过小（<200 条）时不作 IL 判负。\n" +
            "R4 生效性核对：门槛是「同帧第 2 次及以后」，与节奏常量无关；证据 727876/746752 明写\n" +
            "  同帧三处调用 ⇒ 每帧收敛 3 次为 1 次。只调 1 次/帧时模块什么都不做，无副作用。\n" +
            "补丁目标：Verse.GenUI::BackgroundDarkAlphaForText（prefix + postfix）。";

        private static Type genUIType;
        private static Type realTimeType;
        private static MethodInfo mBg;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        // 同帧内按 (frameCount, CurrentMap) 隔离缓存，彻底消除同一帧跨地图切换导致的透明度串值隐患
        private const int MaxFrameSlots = 8;
        private static int s_frame = int.MinValue;
        private static int s_count;
        private static readonly WeakReference[] s_mapRefs = CreateWeakSlots();
        private static readonly bool[] s_isNullMap = new bool[MaxFrameSlots];
        private static readonly float[] s_values = new float[MaxFrameSlots];
        private static long hits, misses, guarded;
        // ★ RimLean 特敏探针：Slot=manifest行号(283)，打点见 Prefix（Probe.S2SlotsReady 门控；Postfix 仅帧槽维护不计槽）。
        private const int Slot = 280;

        private static WeakReference[] CreateWeakSlots()
        {
            var arr = new WeakReference[MaxFrameSlots];
            for (int i = 0; i < MaxFrameSlots; i++) arr[i] = new WeakReference(null);
            return arr;
        }

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            genUIType = AccessTools.TypeByName("Verse.GenUI");
            realTimeType = AccessTools.TypeByName("Verse.RealTime");
            if (genUIType == null || realTimeType == null) return;
            mBg = AccessTools.Method(genUIType, "BackgroundDarkAlphaForText", Type.EmptyTypes);
            fFrameCount = AccessTools.Field(realTimeType, "frameCount");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mBg != null) list.Add(mBg);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mBg == null) return;
            harmony.Patch(mBg, prefix: P(nameof(Prefix)), postfix: P(nameof(Postfix)));
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G2302).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        private static int CurrentFrame()
        {
            // ⚠ 取不到帧号 ⇒ 返回 -1 ⇒ 一律放行原体，绝不用旧值。
            if (fFrameCount == null) return -1;
            object v = fFrameCount.GetValue(null);
            if (v is int) return (int)v;
            return -1;
        }

        /// <summary>命中 = 写 __result + return false（跳原体）；未命中/守卫失败 = return true（原体照跑）。</summary>
        private static bool Prefix(ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            
            //   注意：若前缀写成 void 且只写 __result 不返回 false，原方法体随后执行并覆盖 __result ⇒ 记忆化从未生效、hits 是假计数（与合同「写 __result + return false」直接矛盾）。
            //   改为 bool 前缀：命中 return false 跳原体；其余一律 return true 放行原体（行为与原版一致）。
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                int frame = CurrentFrame();
                if (frame < 0) { guarded++; if (meter) ModuleProbe.Fallback(Slot); return true; }                  // 无帧号 ⇒ 放行
                if (frame != s_frame) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }            // 新帧首次调用 ⇒ 走原体并由 Postfix 重建槽

                object curMap = Verse.Find.CurrentMap;
                bool isNull = (curMap == null);
                for (int i = 0; i < s_count; i++)
                {
                    bool match = isNull
                        ? s_isNullMap[i]
                        : (!s_isNullMap[i] && object.ReferenceEquals(s_mapRefs[i].Target, curMap));
                    if (match)
                    {
                        __result = s_values[i];
                        hits++; if (meter) ModuleProbe.Hit(Slot);
                        return false;                                       // 命中 ⇒ 跳原体（赋值后首个 return 为 false）
                    }
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                return true;                                                // 同帧新地图未命中 ⇒ 原体照跑
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2302", e); guarded++; return true; }                                // fail-safe：异常一律放行
        }

        /// <summary>原体算完后记账：把当帧当前地图的结果存下来，供本帧同图后续调用回放。</summary>
        private static void Postfix(ref float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                int frame = CurrentFrame();
                if (frame < 0) return;

                if (frame != s_frame)
                {
                    for (int k = 0; k < s_count; k++)
                    {
                        s_mapRefs[k].Target = null;
                        s_isNullMap[k] = false;
                    }
                    s_frame = frame;
                    s_count = 0;
                }

                object curMap = Verse.Find.CurrentMap;
                bool isNull = (curMap == null);
                for (int i = 0; i < s_count; i++)
                {
                    bool match = isNull
                        ? s_isNullMap[i]
                        : (!s_isNullMap[i] && object.ReferenceEquals(s_mapRefs[i].Target, curMap));
                    if (match)
                    {
                        s_values[i] = __result;
                        return;
                    }
                }

                if (s_count < MaxFrameSlots)
                {
                    s_isNullMap[s_count] = isNull;
                    s_mapRefs[s_count].Target = curMap;
                    s_values[s_count] = __result;
                    s_count++;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2302", e); guarded++; }
        }

        // ══ 锚点判据 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2302要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2302宿主代际=" + Gate.HostGenerationName
                     + "，阴影计算形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (genUIType == null) return "G2302原 Verse.GenUI 类型缺失";
            if (realTimeType == null) return "G2302原 Verse.RealTime 类型缺失";
            if (mBg == null) return "G2302原 GenUI.BackgroundDarkAlphaForText() 缺失";
            if (!mBg.IsStatic) return "G2302原 BackgroundDarkAlphaForText 非静态（1.7 实测为 static）";
            if (mBg.ReturnType != typeof(float)) return "G2302原 BackgroundDarkAlphaForText 返回型=" + mBg.ReturnType.Name + "，要求 float";
            if (fFrameCount == null) return "G2302原 Verse.RealTime.frameCount 字段缺失 ⇒ 帧级记忆键不成立";
            if (fFrameCount.FieldType != typeof(int) || !fFrameCount.IsStatic)
                return "G2302原 Verse.RealTime.frameCount 类型=" + fFrameCount.FieldType.Name
                     + " static=" + fFrameCount.IsStatic + "，要求 static int";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2302解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body; string why;
            if (!TryDecode(mBg, out body, out why))
                return "G2302原 BackgroundDarkAlphaForText IL 解码失败：" + why;
            if (body.Count != BgInstrs)
                return "G2302原 BackgroundDarkAlphaForText 指令数=" + body.Count + "，要求" + BgInstrs + "（1.7 指纹漂移）";
            if (mBg.GetMethodBody() == null
                || mBg.GetMethodBody().GetILAsByteArray().Length != BgCodeSize)
                return "G2302原 BackgroundDarkAlphaForText codeSize 漂移（1.7 实测 " + BgCodeSize + "）";

            int nGlow = 0, nDepth = 0, nCallTotal = 0, nNullOp = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) { nNullOp++; continue; }
                nCallTotal++;
                if (mi.Name == "CurCelestialSunGlow") nGlow++;
                else if (mi.Name == "get_TotalDepth") nDepth++;
            }
            if (nCallTotal == 0)
                return "G2302解码器自证失败：方法内 call 目标解析数为 0（null 操作数 " + nNullOp + "）—— 不作 IL 判负";
            if (nGlow != 1)
                return "G2302原 CurCelestialSunGlow 调用次数=" + nGlow + "，要求 1（形态漂移）";
            if (nDepth != 1)
                return "G2302原 SnowGrid.get_TotalDepth 调用次数=" + nDepth + "，要求 1（形态漂移）";

            // DrawTextWinterShadow 形态（只断言指令数，不断言它自身成本）
            var mShadow = AccessTools.Method(genUIType, "DrawTextWinterShadow", new Type[] { typeof(UnityEngine.Rect) });
            if (mShadow != null)
            {
                List<CodeInstruction> sb2; string w2;
                if (TryDecode(mShadow, out sb2, out w2) && sb2.Count != ShadowInstrs)
                    return "G2302原 DrawTextWinterShadow 指令数=" + sb2.Count + "，要求" + ShadowInstrs + "（1.7 指纹漂移）";
            }

            // —— 负对照：3 条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(genUIType, "BackgroundDarkAlphaForTextZZZ_S216_1", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Method(genUIType, "DrawTextWinterShadowZZZ_S216_1", new Type[] { typeof(UnityEngine.Rect) }) == null ? 0 : 1;
            fake += AccessTools.Field(realTimeType, "frameCountZZZ_S216_1") == null ? 0 : 1;
            if (fake != 0) return "G2302负对照失败：编造成员解析数=" + fake + "，要求0";

            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody mbody = null;
            try { mbody = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (mbody == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = mbody.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2302", e); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2302", e); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }
                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G2302", e); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G2302 阴影透明度帧级记忆 hits=" + hits + " misses=" + misses
                 + " guarded=" + guarded + " lastFrame=" + s_frame;
        }
    }
}
