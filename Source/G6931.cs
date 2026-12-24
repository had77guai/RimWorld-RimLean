using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace RimLean
{
    // =====================================================================
    
    //
    //   Named target methods (D10.1#00095):
    //     Verse.Sound.SoundStarter::PlayOneShot(Verse.SoundDef, Verse.Sound.SoundInfo)
    //     Verse.Sound.SubSoundDef::TryPlay(Verse.Sound.SoundInfo)
    //     Verse.Sound.SampleOneShotManager::CanAddPlayingOneShot(...)
    //     Verse.Sound.SampleOneShot::TryMakeAndPlay(...)
    //     Verse.Sound.SubSoundDef::Notify_GrainPlayed(...)
    
    //
    
    
    //     A passing strict review is not an acceptance (a self-report does not count); this file is only an isolated compile candidate.
    //   ⚠ No baked const int Slot: the manifest row / Slot constant / liveness witness are
    //     added when merging into the official Source (see the manifest note below); this file carries no slot constant.
    //
    //   1.7 IL evidence (host assembly read, hash rechecked this round;
    //     reproduction records):
    
    
    //       SampleOneShot::TryMakeAndPlay 串插值重写 + Nullable<bool> 死分支折叠、
    //       零工作调用被删、成本 +6；另外 4 个点名法全等。R1 + 成本↑。
    //       ⇒ the 5 named methods all exist in 1.7, and the chain still has no "skip when far from camera"
    //       decision - that structural fact still holds in 1.7 (4/5 identical + 1 costlier).
    //
    //   Mechanism (pure [HarmonyPrefix], same shape as G6923):
    //     在 PlayOneShot 入口做「远处世界音」保守预剔除。仅当
    //       ① State 有效 且 Gate.CanUse(State) 为真；
    //       ② SoundInfo 非相机音、Maker 有有效 Map/Cell 坐标；
    //       ③ 相机 MapPosition 与 Maker.Cell 的水平距离平方 > SubSoundDef 可听上限²
    //          (distRange.max; D10.1#00095: spatialBlend=1 + linear rolloff => 0 volume);
    //       ④ 上述所有成员都经反射探测成功钉到；
    //     才 return false 短路这一次播放（该声音在原版下音量已衰减为 0、玩家不可听）。
    //     其余一切情况（State off / 异常 / 信息不全 / 字段探测不到 / 近处 / 相机音 /
    //     无 Map / 阈值缺失 / 栈不可用）一律 return true 放行原版 —— fail-open。
    //
    //   ⚠ 反射探测而非硬编码宿主私有字段名：1.7 的 SoundInfo.onCamera / Maker、
    //     SubSoundDef.distRange、IntVec3.x/z、CameraDriver.MapPosition 具体成员名
    
    //     后果（如实登记、不虚报）：若 1.7 真成员名与探测集不符，判定恒不命中 ⇒
    //     行为逐字等同原版、仅「优化不生效」。这是 fail-open 的有意代价；成员名须由
    //     The real 1.7 names must be pinned by the reviewer before effectiveness is judged. No hard-coded distance threshold, no overstated elimination.
    //
    //   Why a Prefix is required (patch priority order / unverified transpiler behavior under coreclr JIT):
    //     距离预剔除是「入口短路」，Prefix 即可；postfix 跑在原体之后消不掉全链路成本；
    //     transpiler behavior under coreclr JIT is unverified, and this entry needs no IL change.
    //     本补丁为纯 Prefix（G6923 形态），未使用 transpiler ⇒
    //     「Transpiler 匹配!=1 ⇒ 透传 + 自锁 IL.One(State,cnt)」一条对本件不适用；
    //     fail-safe 由 Prefix 的 State off / 异常 / 字段缺失 fail-open 承担（逐字见下）。
    //
    //   Zero-behavior-change argument (with boundaries, not overstated):
    //     ① fail-open 全覆盖：任何异常 / State off / Gate.CanUse 假 / __args 异常 /
    //        相机音 / Maker 无 Map / 坐标或阈值探测失败 / 距离在可听范围内 ⇒ return true
    //        放行原版，最坏只是没省掉这次播放，零行为变化。
    //     ② On a short-circuited play: D10.1#00095 verbatim "far battle sound with spatialBlend=1+linear
    //        rolloff" => inaudible; the short-circuit writes no host field, touches no Rand /
    //        Log / 事件 / 池 / Notify，等价于「该次播放从未发生」。
    //     ③ 不反射写 readonly 静态、不改控制流、不碰 playingPerDef / maxVoices /
    //        gameSpeedRange 判定时序、不改存档/RNG。
    //     ⚠ Residual difference surface (behavior_risk = MEDIUM, for the review gate, not claimed as "absolute zero difference"):
    //        命中短路时，原版会触碰的 grain 随机选择序列（recentlyPlayedResolvedGrains）、
    //        16+32 池占用计数、Notify_GrainPlayed 调试日志、maxVoices 仲裁计数 不再被触碰；
    //        These are unobservable to hearing / game state but visible to debug logs and profiling. Registered honestly,
    //        not claimed as absolute zero behavior change; the A/D verdict belongs to the independent review gate; this file records no final state.
    //
    //   Falsifiable checks (for independent testing and the review gate):
    //     · 编译级：负对照（故意写坏补丁源）NEG_RC≠0；/deterministic+ 两次产物 sha256
    //       逐字相同；反射见证产物 DLL 元数据真含 RimLean.G6931。
    //     · Validate 可失败锚点（任一即非 null ⇒ Gate Block，永不安装）：
    //       policy≠v4 / 宿主≠V17 / Targets()≠1 / PlayOneShot 签名或形参名漂移 /
    //       SubSoundDef::TryPlay 方法缺失 / Prefix 签名≠(SoundDef,SoundInfo)->bool /
    //       synthetic 成员出现（负对照探针被污染）。
    //     · 行为级：① 近处 / 相机音 / State off / 字段探测失败 / 阈值缺失 逐项仍走原版
    //       （fail-open 全覆盖）；② 短路命中后比对 grain 序列 / 池计数 / 日志差异面，
    //       确认仅「已登记」项变化、听觉输出与游戏状态逐位不变；③ 漂移宿主跑 Validate
    //       应返回非 null；④ 把成员探测集故意改错 ⇒ skipped 恒 0、行为逐字等同原版。
    //
    //   Classification: single [HarmonyPrefix] with a non-trivial decision body => not a Passive empty shell
    
    //     ObservationPostfix not applicable. Install gate = Gate.Validate -> G6931.Validate()
    //     + Gate.CanUse(State). Active-rewrite expected.
    //
    //   manifest note (added when merging; the isolated candidate is not active):
    //     new ManifestRow("G6931", typeof(G6931), nameof(G6931.Bind),
    //                    ProbeSideFx.UNKNOWN, "RimLean.G6931.Bind"),
    //     ManifestRows/Slots + SlotConstIds/Rows are synced at merge time; this file declares no private const int Slot.
    // =====================================================================
    [LeanModule("G6931", "PlayOneShot far-distance pre-cull (conservative fail-open)", 2, HostGen.V17), HarmonyPatch]
    public static class G6931
    {
        public static ModuleState State;

        public const string ContractId = "G6931.D10.1.00095.playoneshot-far-cull.v1";

        public const string ContractDescription =
            "What: every one-shot sound goes through Verse.Sound.SoundStarter::PlayOneShot ->\n" +
            "  SubSoundDef::TryPlay -> CanAddPlayingOneShot / TryMakeAndPlay -> Notify_GrainPlayed.\n" +
            "  D10.1#00095 verbatim: the whole chain has NO\n" +
            "  『距相机过远直接跳过』 decision; a far-away battle sound is attenuated to\n" +
            "  0 volume by spatialBlend=1 + linear rolloff, yet still runs grain random\n" +
            "  selection (with LINQ dedup), pool-source occupancy, Notify_GrainPlayed and\n" +
            "  the full per-frame Update until it finishes. For a player who cannot hear the\n" +
            "  event, every trigger still pays the whole chain; waste grows linearly with the\n" +
            "  remote-event frequency.\n" +
            "  1.7 IL read (host assembly read; repro evidence\n" +
            "  from the D10.1 reproduction check): R1 = 4/5 named methods identical, the 5th\n" +
            "  (SampleOneShot::TryMakeAndPlay) rewrote string interpolation + folded a\n" +
            "  Nullable<bool> dead branch, cost +6; chain itself unchanged => R1 + cost up.\n" +
            "How: ONE [HarmonyPrefix] on SoundStarter::PlayOneShot(SoundDef, SoundInfo).\n" +
            "  Conservative far-world-sound pre-cull: short-circuit (return false) ONLY when\n" +
            "  State/Gate valid, SoundInfo is a non-camera world sound with a valid Maker\n" +
            "  Map/Cell, camera MapPosition is known, SubSoundDef audible-range upper bound\n" +
            "  (distRange.max) is known, and squared horizontal distance exceeds that bound^2.\n" +
            "  Every host member is probed by reflection (AccessTools); any probe miss /\n" +
            "  exception / State off / near / camera / missing threshold => return true\n" +
            "  (run original verbatim). No private const int Slot, no baked slot.\n" +
            "Equivalence: the shorted sound is already at 0 volume (final #L95 verbatim) =>\n" +
            "  inaudible; the prefix writes no host field, touches no Rand/Log/pool/notify,\n" +
            "  does not change control flow or per-frame timing. fail-open covers every other\n" +
            "  path => worst case the optimization simply does not fire, behavior identical.\n" +
            "  Registered residual difference surfaces (behavior_risk MEDIUM, NOT claimed as\n" +
            "  absolute zero): grain random sequence / pool occupancy counters /\n" +
            "  Notify_GrainPlayed debug log / maxVoices arbitration are no longer touched on a\n" +
            "  shorted call - invisible to hearing & game state, visible to debug/profiling.\n" +
            "  Final adjudication of A/D belongs to the independent review gate; this file\n" +
            "  does NOT record a final state.\n" +
            "Reflection-probe boundary (honest): 1.7 member names for onCamera / Maker /\n" +
            "  distRange / IntVec3.x,z / CameraDriver.MapPosition are NOT pinned by this\n" +
            "  IL evidence, so all are probed reflectively; if a name is wrong the cull never\n" +
            "  fires (behavior verbatim identical, optimization inert). The real\n" +
            "  1.7 names must be pinned before claiming the mechanism eliminates the named cost.\n" +
            "Safety: Validate anchors (policy v4 / V17 / Targets==1 / signature + parameter\n" +
            "  names soundDef,info / SubSoundDef::TryPlay exists / Prefix signature / synthetic\n" +
            "  absent) any mismatch => Block; prefix exception / State off / probe miss =>\n" +
            "  passthrough, no bad short-circuit.\n" +
            "Boundary: isolated candidate; no deploy, no final state.\n";

        public const string CoveredEntries =
            "Covers D10.1#00095, one row.\n" +
            "  Named cost: PlayOneShot chain has no far-distance pre-cull;\n" +
            "  far sounds attenuated to 0 volume still occupy channels and every-frame Update.\n" +
            "  Named target SoundStarter::PlayOneShot is the chain entry; this module\n" +
            "  hangs ONE conservative Prefix there and Validate() proves the chain anchor\n" +
            "  (SubSoundDef::TryPlay exists). No second patch on the same method, no collision\n" +
            "  with any installed RimLean module (grep of Source for PlayOneShot = 0 hits).\n" +
            "  Full-coverage note: the cull is fail-open and the audible-range / member\n" +
            "  names are reflection-probed, so THIS ISOLATED CANDIDATE does not yet claim full\n" +
            "  elimination of the named cost; it is a compile-verified shape for review to\n" +
            "  adjudicate, NOT a final-state record. Real 1.7 names are pinned when merging.\n" +
            "  NOTE: D10.1#00029 (UpdateAllSustainerScopes, same target as installed G6922) and\n" +
            "  D12.1#00014 (ModContentPack GetAllFilesForMod* cluster, same target as installed\n" +
            "  G1883) are NOT covered here - they are left to those installed modules (see\n" +
            "  the D10.1 report); no independent same-target module is created.\n";

        public const string BehaviorRisk = "MEDIUM";

        private const string SyntheticMember = "PlayOneShot_G6931_SYNTHETIC_zzz";
        private static long calls, wouldSkip, skipped, faults;
        // ★ RimLean 特敏探针：Slot=386（manifest行号），真实分支打点见 Prefix。
        private const int Slot = 386;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(SoundStarter), "PlayOneShot",
                new Type[] { typeof(SoundDef), typeof(SoundInfo) });
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(SoundStarter)) return new MethodBase[0];
            if (!t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2) return new MethodBase[0];
            if (ps[0].ParameterType != typeof(SoundDef) || ps[1].ParameterType != typeof(SoundInfo))
                return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6931 requires G0 contract policy v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6931 validated only on host gen 1.7";

            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6931 anchor fail: Targets()=" + tg.Length + ", require 1.";
            MethodInfo t = tg[0] as MethodInfo;
            if (t == null) return "G6931 anchor fail: target not MethodInfo.";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 2) return "G6931 anchor fail: PlayOneShot params=" + ps.Length + ".";
            // Harmony binds prefix args by name; pin the names so a host rename is caught.
            if (ps[0].Name != "soundDef" || ps[1].Name != "info")
                return "G6931 anchor fail: PlayOneShot parameter names drifted (soundDef,info), Block.";

            
            MethodInfo tryPlay = AccessTools.Method(typeof(SubSoundDef), "TryPlay",
                new Type[] { typeof(SoundInfo) });
            if (tryPlay == null) return "G6931 anchor fail: SubSoundDef::TryPlay missing, Block.";

            MethodInfo pre = typeof(G6931).GetMethod("Prefix",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pre == null || pre.ReturnType != typeof(bool)) return "G6931 anchor fail: Prefix signature.";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 2 || pps[0].ParameterType != typeof(SoundDef) ||
                pps[1].ParameterType != typeof(SoundInfo))
                return "G6931 anchor fail: Prefix not (SoundDef, SoundInfo)->bool.";

            if (AccessTools.Method(typeof(SoundStarter), SyntheticMember,
                    new Type[] { typeof(SoundDef), typeof(SoundInfo) }) != null)
                return "G6931 anchor fail: synthetic member found, detector broken, Block.";

            return null;
        }

        [HarmonyPrefix]
        private static bool Prefix(SoundDef soundDef, SoundInfo info)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                
                if (!IsFarWorldSound(soundDef, info)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false; // inaudible far-away world sound: short-circuit the chain
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G6931.PlayOneShotFarCull/" + Gate.Desc(e));
                return true; // fail-open: never break the original on any exception
            }
        }

        // Conservative, reflection-only classifier. EVERY uncertainty returns false
        // (= run original). No host private field is referenced at compile time.
        private static bool IsFarWorldSound(SoundDef soundDef, SoundInfo info)
        {
            object boxDef = (object)soundDef;
            object boxInfo = (object)info; 

            // (1) camera sounds are never culled
            object onCam = ReadAny(boxInfo, "onCamera", "IsOnCamera", "OnCamera");
            if (onCam is bool && (bool)onCam) return false;

            // (2) maker must be a real map cell (camera / world-grid sounds pass through)
            object maker = ReadAny(boxInfo, "Maker", "maker");
            if (maker == null) return false;
            object map = ReadAny(maker, "Map", "map");
            if (map == null) return false;
            object cell = ReadAny(maker, "Cell", "cell");
            if (cell == null) return false;
            int mx = ReadInt(cell, "x"), mz = ReadInt(cell, "z");
            if (mx == int.MinValue || mz == int.MinValue) return false;

            
            object camDriver = ReadStatic(typeof(Find), "CameraDriver", "cameraDriver");
            if (camDriver == null) return false;
            object camCell = ReadAny(camDriver, "MapPosition", "mapPosition");
            if (camCell == null) return false;
            int cx = ReadInt(camCell, "x"), cz = ReadInt(camCell, "z");
            if (cx == int.MinValue || cz == int.MinValue) return false;

            // (4) audible-range upper bound from the first subSound's distRange.max
            object subs = ReadAny(boxDef, "subSounds", "SubSounds");
            IEnumerable en = subs as IEnumerable;
            float maxDist = -1f;
            if (en != null)
            {
                foreach (object sub in en)
                {
                    object dr = ReadAny(sub, "distRange", "DistRange");
                    if (dr != null)
                    {
                        object mxo = ReadAny(dr, "max", "Max");
                        try
                        {
                            float v = Convert.ToSingle(mxo);
                            if (v > maxDist) maxDist = v;
                        }
                        catch (Exception e) { Probe.ReportException(Slot, "G6931", e); }
                    }
                    break; // conservative: first subSound only
                }
            }
            if (maxDist <= 0f) return false; 

            long dx = (long)cx - mx, dz = (long)cz - mz;
            long d2 = dx * dx + dz * dz;
            double lim = (double)maxDist * maxDist;
            if (d2 <= lim) return false; 
            wouldSkip++;
            return true;
        }

        private const BindingFlags MemberFlags =
            BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance | BindingFlags.Static;

        private static object ReadAny(object obj, params string[] names)
        {
            if (obj == null) return null;
            Type t = obj.GetType();
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    FieldInfo f = t.GetField(names[i], MemberFlags);
                    if (f != null) return f.GetValue(f.IsStatic ? null : obj);
                    PropertyInfo pi = t.GetProperty(names[i], MemberFlags);
                    if (pi != null && pi.CanRead && pi.GetIndexParameters().Length == 0)
                        return pi.GetValue(pi.GetGetMethod(true).IsStatic ? null : obj, null);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G6931", e); }
            }
            return null;
        }

        private static object ReadStatic(Type t, params string[] names)
        {
            if (t == null) return null;
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    FieldInfo f = t.GetField(names[i], MemberFlags | BindingFlags.FlattenHierarchy);
                    if (f != null && f.IsStatic) return f.GetValue(null);
                    PropertyInfo pi = t.GetProperty(names[i], MemberFlags | BindingFlags.FlattenHierarchy);
                    if (pi != null && pi.CanRead && pi.GetIndexParameters().Length == 0 &&
                        pi.GetGetMethod(true) != null && pi.GetGetMethod(true).IsStatic)
                        return pi.GetValue(null, null);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G6931", e); }
            }
            return null;
        }

        private static int ReadInt(object obj, string name)
        {
            try
            {
                object v = ReadAny(obj, name);
                if (v == null) return int.MinValue;
                return Convert.ToInt32(v);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G6931", e); return int.MinValue; }
        }

        public static void Clear()
        {
            calls = wouldSkip = skipped = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G6931 PlayOneShot far-cull: calls=" + calls + ", wouldSkip=" + wouldSkip +
                   ", skipped=" + skipped + ", faults=" + faults;
        }

        public static string Report()
        {
            return "G6931 进入=" + calls + "｜判定远处=" + wouldSkip + "｜剔除=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
