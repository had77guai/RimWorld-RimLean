using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse.ProfilerUI;
using Waylith.Profiling;

namespace RimLean
{
    // G9048：Verse.ProfilerUI.ProfilerHistogramWidget::Paint(float,float,int)
    
    
    //
    // 1.7 取证（三份独立解码结果互证同一 codeSize）：
    
    
    //   ProfilerSession::get_Ordinal、EnsureSelectionVisible、AdvanceAnimation、ClampRightOffset、get_SlotCapacity。
    
    //   与权威 ExactKey 完全一致 ⇒ 同一方法体。
    //
    // -- 本模块做什么 --
    //   Prefix 接管整个 Paint，按原 IL 的次序逐句重放，并把单次绘制内真正不变的值提升为局部量：
    //     SlotCapacity（原体读 2 次，且 Pitch 内部再读 1 次）、SelectedOffset（原体读 2 次）、
    //     Pitch(w)（原体读 2 次）、以及每 slot 的 SlotCenterX 纯算式内联。
    //   数组/环对象（bars、gcMarks、pauseMarks、bucketColors、spikeLabels）每次绘制只反射取一次，
    
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 次序：与原体逐句同序（num -> num2/gcRowTop -> num3/lastSeenSelectedOrdinal ->
    //      EnsureSelectionVisible -> AdvanceAnimation -> ClampRightOffset -> num4 -> viewLeft ->
    //      pitch -> num6/num7/num8 -> Fill -> PaintGuides -> 选区 -> hover -> 预算 -> 循环 ->
    //      Outline -> PaintTooltip）。所有写面（gcRowTop/lastSeenSelectedOrdinal/viewLeft/rightOffset/zoom）
    //      仍由同一批原方法写入，本模块不新增任何写点。
    //   2. 数值：SlotCenterX 按原式 92f + ((float)(barCount-1) - newestOffset - viewLeft + 0.5f) * pitch
    //      逐字重写（不重排、不改精度）；其余算术（0.7f/2f/1f/0.5f/1.5f/66.666664f/92f/9f/2f）逐个照抄。
    //   3. 缓存失效（关键）：AdvanceAnimation 在 viewAnimation.Active 时会**改写 zoom**
    //      （zoom = num / Max(1f, span)），而 Pitch(w) 依赖 zoom。⇒ Pitch 的结果**不可**跨该调用缓存；
    //      本模块只在「AdvanceAnimation 之后 zoom 与缓存时逐位相同」时才复用，否则重算。
    //      其余依赖：SlotCapacity 只由 session.IsSpikes 与 FrameProfiler.HistoryCapacity 决定，
    //      而 Paint 内被调的 EnsureSelectionVisible / AdvanceAnimation / ClampRightOffset 对 SlotCapacity
    //      只有读、写面仅 rightOffset 与 zoom（已逐个读体确认）⇒ 绘制内 SlotCapacity 恒定。
    //      SelectedOffset 只由 session.IsSpikes / FollowingNewest / DisplayOffset 决定，上述三方法均不写
    //      这三个成员（EnsureSelectionVisible 取消动画并写 rightOffset）⇒ 绘制内恒定。
    //   4. 随机数/存档：不调用任何随机数、不写 Scribe 字段、不改枚举顺序。
    //   5. 线程：GUI 绘制只在 Unity 主线程；计数器为普通静态长整型，缓存全部是栈局部量，无跨帧/跨线程状态。
    //   6. 早退：原体无绘制早退，本模块也不引入任何早退；num8<w、flag、hoverOffset>=0 等分支逐条照抄。
    //
    
    
    //      ⇒ 无条件缓存会改变数值。本模块改为「zoom 未变才复用」，其余情况重算（行为与原体一致）。
    
    //      本模块照原样调用 Rect.MinMaxRect，不宣称该收益。
    
    //      内部的重复读取，本模块按包内手法 2/4 的本意整体接管绘制并以局部量重放，未使用 Transpiler。
    //
    // -- 已知残差（如实声明）--
    //   反射绑定失败、宿主改版、副作用发生前的任何异常 => catch 内 fallbacks++ 并 return true，交还原生执行；
    //   一旦写入面已开始（gcRowTop/lastSeenSelectedOrdinal/viewLeft 或任一原方法调用已执行），
    //   catch 改为 Gate.Block 自禁本模块并 return false，不交还原体（避免原体同帧重放
    //   二次执行 EnsureSelectionVisible/AdvanceAnimation 造成动画双倍推进）。
    //   本模块不做跨帧缓存，不持有任何引用，不随存档保留。
    [LeanModule("G9048", "直方图主绘制帧内不变量复用", 1, HostGen.V17)]
    public static class G9048
    {
        public static ModuleState State;
        private const int Slot = 821;

        public const string ContractId = "G9048.VC-RH-HISTOGRAM_FRAME_PAINT.invariant-hoist.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.ProfilerUI.ProfilerHistogramWidget::Paint(float,float,int)@0x06003DA5" +
            "（1.7 实测 1046 字节 / 395 指令 / 59 calls / 1 back-branch / 1 newobj）。\n" +
            "消除的成本：单次绘制内对 SlotCapacity、SelectedOffset、Pitch(w) 的重复属性链读取，以及逐 slot 的 SlotCenterX 调用。\n" +
            "做法：Prefix 接管 Paint，按原序列重放，把上述不变量提升为局部量；数组/环对象每次绘制只反射取一次，循环内直接下标。\n" +
            "行为严格等价依据：逐句同序同算式；Pitch 只在 AdvanceAnimation 之后 zoom 未变时复用（zoom 会被改写）；\n" +
            "  写面仍全部由原方法完成（gcRowTop/lastSeenSelectedOrdinal/viewLeft/rightOffset/zoom），本模块不新增写点。\n" +
            "安全阀：Gate 关闭、参数为空、任一反射绑定缺失、副作用前异常 => fallbacks++ 并 return true 交还原生执行；" +
            "副作用后异常 => Gate.Block 自禁并 return false（不重放原体）。\n" +
            "触发条件：Profiler 窗口打开、ProfilerGui.Painting 为真时每帧一次。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 1046;
        private const int TargetInsns = 395;
        private const int TargetPitchCalls = 2;
        private const int TargetSlotCapacityCalls = 2;
        private const int TargetSelectedOffsetCalls = 2;
        private const int TargetAdvanceCalls = 1;

        private static Type WidgetType;
        private static Type GuiType;
        private static MethodInfo MPaint;
        private static MethodInfo MPitch;
        private static MethodInfo MSelectedOffset;
        private static MethodInfo MSlotCapacity;
        private static MethodInfo MSelectedOldestOffset;
        private static MethodInfo MEnsureSelectionVisible;
        private static MethodInfo MAdvanceAnimation;
        private static MethodInfo MClampRightOffset;
        private static MethodInfo MLeftAgeOf;
        private static MethodInfo MPaintGuides;
        private static MethodInfo MPaintTooltip;
        private static MethodInfo MBucketOf;
        private static MethodInfo MGcBucketOf;
        private static MethodInfo MAllocMode;
        private static FieldInfo FSpikeLabels;
        private static FieldInfo FBars;
        private static FieldInfo FGcMarks;
        private static FieldInfo FPauseMarks;
        private static FieldInfo FGcRowTop;
        private static FieldInfo FLastSeenSelectedOrdinal;
        private static FieldInfo FViewLeft;
        private static FieldInfo FRightOffset;
        private static FieldInfo FZoom;
        private static FieldInfo FHoverOffset;
        private static FieldInfo FSelecting;
        private static FieldInfo FSession;
        private static FieldInfo FBucketColors;
        private static FieldInfo FOutsideCapacityColor;
        private static FieldInfo FSelectionColor;
        private static FieldInfo FHoverColor;
        private static FieldInfo FPausedGapColor;
        private static FieldInfo FFadedSelectionStrokeColor;
        private static FieldInfo FSelectionStrokeColor;
        private static FieldInfo FTextFaint;

        // 每 slot 必付的调用做成强类型委托，避免 MethodInfo.Invoke 的装箱与 object[] 分配
        private static Func<float, float, int> BucketOfFn;
        private static Func<float, float, int> GcBucketOfFn;
        private static Action<float, float, float, float, Color> FillFn;
        private static Action<Rect, Color> FillRectFn;
        private static Action<Rect, string, Color, TextAnchor, Verse.GameFont> LabelFn;
        private static Action<Rect, Color> OutlineFn;
        private static Func<ProfilerHistogramWidget, float, float> PitchFn;

        private static bool resolved;

        private static long hits;
        private static long fallbacks;
        private static long pitchReused;
        private static long pitchRecomputed;

        private static void Resolve()
        {
            // resolved 先置 true 防重入；三条失败路径（WidgetType 为 null 提前返回、末尾关键成员判定失败、解析抛异常）均复位 false，允许后续调用再试
            if (resolved) return;
            resolved = true;
            try
            {
                WidgetType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerHistogramWidget");
                GuiType = AccessTools.TypeByName("Verse.ProfilerUI.ProfilerGui");
                if (WidgetType == null) { resolved = false; return; }

                MPaint = AccessTools.Method(WidgetType, "Paint", new Type[] { typeof(float), typeof(float), typeof(int) });
                MPitch = AccessTools.Method(WidgetType, "Pitch", new Type[] { typeof(float) });
                MSelectedOffset = AccessTools.Property(WidgetType, "SelectedOffset") == null
                    ? AccessTools.Method(WidgetType, "get_SelectedOffset", Type.EmptyTypes)
                    : AccessTools.Property(WidgetType, "SelectedOffset").GetGetMethod(true);
                MSlotCapacity = AccessTools.Property(WidgetType, "SlotCapacity") == null
                    ? AccessTools.Method(WidgetType, "get_SlotCapacity", Type.EmptyTypes)
                    : AccessTools.Property(WidgetType, "SlotCapacity").GetGetMethod(true);
                MSelectedOldestOffset = AccessTools.Property(WidgetType, "SelectedOldestOffset") == null
                    ? AccessTools.Method(WidgetType, "get_SelectedOldestOffset", Type.EmptyTypes)
                    : AccessTools.Property(WidgetType, "SelectedOldestOffset").GetGetMethod(true);
                MAllocMode = AccessTools.Property(WidgetType, "AllocMode") == null
                    ? AccessTools.Method(WidgetType, "get_AllocMode", Type.EmptyTypes)
                    : AccessTools.Property(WidgetType, "AllocMode").GetGetMethod(true);
                MEnsureSelectionVisible = AccessTools.Method(WidgetType, "EnsureSelectionVisible", new Type[] { typeof(int) });
                MAdvanceAnimation = AccessTools.Method(WidgetType, "AdvanceAnimation", Type.EmptyTypes);
                MClampRightOffset = AccessTools.Method(WidgetType, "ClampRightOffset", new Type[] { typeof(int) });
                MLeftAgeOf = AccessTools.Method(WidgetType, "LeftAgeOf", new Type[] { typeof(int), typeof(float), typeof(float) });
                MPaintGuides = AccessTools.Method(WidgetType, "PaintGuides", new Type[] { typeof(float), typeof(float) });
                MPaintTooltip = AccessTools.Method(WidgetType, "PaintTooltip", Type.EmptyTypes);
                MBucketOf = AccessTools.Method(WidgetType, "BucketOf", new Type[] { typeof(float), typeof(float) });
                MGcBucketOf = AccessTools.Method(WidgetType, "GcBucketOf", new Type[] { typeof(float), typeof(float) });

                FSpikeLabels = AccessTools.Field(WidgetType, "spikeLabels");
                FBars = AccessTools.Field(WidgetType, "bars");
                FGcMarks = AccessTools.Field(WidgetType, "gcMarks");
                FPauseMarks = AccessTools.Field(WidgetType, "pauseMarks");
                FGcRowTop = AccessTools.Field(WidgetType, "gcRowTop");
                FLastSeenSelectedOrdinal = AccessTools.Field(WidgetType, "lastSeenSelectedOrdinal");
                FViewLeft = AccessTools.Field(WidgetType, "viewLeft");
                FRightOffset = AccessTools.Field(WidgetType, "rightOffset");
                FZoom = AccessTools.Field(WidgetType, "zoom");
                FHoverOffset = AccessTools.Field(WidgetType, "hoverOffset");
                FSelecting = AccessTools.Field(WidgetType, "selecting");
                FSession = AccessTools.Field(WidgetType, "session");
                FBucketColors = AccessTools.Field(WidgetType, "BucketColors");
                FOutsideCapacityColor = AccessTools.Field(WidgetType, "OutsideCapacityColor");
                FSelectionColor = AccessTools.Field(WidgetType, "SelectionColor");
                FHoverColor = AccessTools.Field(WidgetType, "HoverColor");
                FPausedGapColor = AccessTools.Field(WidgetType, "PausedGapColor");
                FFadedSelectionStrokeColor = AccessTools.Field(WidgetType, "FadedSelectionStrokeColor");
                FSelectionStrokeColor = AccessTools.Field(WidgetType, "SelectionStrokeColor");

                if (GuiType != null)
                {
                    MFillXYWH = AccessTools.Method(GuiType, "Fill", new Type[] { typeof(float), typeof(float), typeof(float), typeof(float), typeof(Color) });
                    MFillRect = AccessTools.Method(GuiType, "Fill", new Type[] { typeof(Rect), typeof(Color) });
                    MLabel = AccessTools.Method(GuiType, "Label", new Type[] { typeof(Rect), typeof(string), typeof(Color), typeof(TextAnchor), typeof(Verse.GameFont) });
                    MOutline = AccessTools.Method(GuiType, "Outline", new Type[] { typeof(Rect), typeof(Color) });
                    FTextFaint = AccessTools.Field(GuiType, "TextFaint");
                }

                if (MBucketOf != null) BucketOfFn = AccessTools.MethodDelegate<Func<float, float, int>>(MBucketOf);
                if (MGcBucketOf != null) GcBucketOfFn = AccessTools.MethodDelegate<Func<float, float, int>>(MGcBucketOf);
                if (MFillXYWH != null) FillFn = AccessTools.MethodDelegate<Action<float, float, float, float, Color>>(MFillXYWH);
                if (MFillRect != null) FillRectFn = AccessTools.MethodDelegate<Action<Rect, Color>>(MFillRect);
                if (MLabel != null) LabelFn = AccessTools.MethodDelegate<Action<Rect, string, Color, TextAnchor, Verse.GameFont>>(MLabel);
                if (MOutline != null) OutlineFn = AccessTools.MethodDelegate<Action<Rect, Color>>(MOutline);
                if (MPitch != null) PitchFn = AccessTools.MethodDelegate<Func<ProfilerHistogramWidget, float, float>>(MPitch);

                resolved = MPaint != null && MPitch != null && FSpikeLabels != null && FBars != null;
            }
            catch (Exception ex)
            {
                resolved = false;
                if (State != null) State.Reason = "G9048 解析失败/" + Gate.Desc(ex);
            }
        }

        private static MethodInfo MFillXYWH;
        private static MethodInfo MFillRect;
        private static MethodInfo MLabel;
        private static MethodInfo MOutline;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = MPaint;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9048), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        private static object FGet(FieldInfo f, object inst)
        {
            if (f == null) return null;
            return f.GetValue(f.IsStatic ? null : inst);
        }

        private static void FSet(FieldInfo f, object inst, object v)
        {
            if (f == null) return;
            f.SetValue(f.IsStatic ? null : inst, v);
        }

        private static Color FGetColor(FieldInfo f, object inst)
        {
            object v = FGet(f, inst);
            return v is Color ? (Color)v : default(Color);
        }

        private static float SlotCenterX(float newestOffset, float pitch, int barCount, float viewLeft)
        {
            return 92f + ((float)(barCount - 1) - newestOffset - viewLeft + 0.5f) * pitch;
        }

        // =================================================================
        // Prefix：整体接管 Paint，按原序列重放并复用绘制内不变量
        // =================================================================
        private static bool Prefix(ProfilerHistogramWidget __instance, float w, float h, int n)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            bool mutating = false;   // 首次写入面（FSet gcRowTop）之前不得为真，见尾部 catch
            try
            {
                if (!resolved) Resolve();
                if (MPaint == null || MPitch == null || PitchFn == null || BucketOfFn == null || GcBucketOfFn == null ||
                    FillFn == null || FillRectFn == null || LabelFn == null || OutlineFn == null ||
                    MSelectedOffset == null || MSlotCapacity == null || MSelectedOldestOffset == null || MAllocMode == null ||
                    MEnsureSelectionVisible == null || MAdvanceAnimation == null || MClampRightOffset == null ||
                    MLeftAgeOf == null || MPaintGuides == null || MPaintTooltip == null ||
                    FSpikeLabels == null || FBars == null || FGcMarks == null || FPauseMarks == null ||
                    FBucketColors == null || FGcRowTop == null || FLastSeenSelectedOrdinal == null ||
                    FViewLeft == null || FRightOffset == null || FZoom == null || FHoverOffset == null ||
                    FSelecting == null || FSession == null ||
                    FOutsideCapacityColor == null || FSelectionColor == null || FHoverColor == null ||
                    FPausedGapColor == null || FFadedSelectionStrokeColor == null || FSelectionStrokeColor == null ||
                    FTextFaint == null)
                    { if (meter) ModuleProbe.Miss(Slot); return true; }

                ProfilerSession session = FGet(FSession, __instance) as ProfilerSession;
                List<string> spikeLabels = FGet(FSpikeLabels, __instance) as List<string>;
                ProfilerBarRing bars = FGet(FBars, __instance) as ProfilerBarRing;
                ProfilerBarRing gcMarks = FGet(FGcMarks, __instance) as ProfilerBarRing;
                ProfilerBarRing pauseMarks = FGet(FPauseMarks, __instance) as ProfilerBarRing;
                Color[] bucketColors = FGet(FBucketColors, __instance) as Color[];
                if (session == null || spikeLabels == null || bars == null || gcMarks == null || pauseMarks == null || bucketColors == null)
                    { if (meter) ModuleProbe.Miss(Slot); return true; }

                // -- 绘制内不变量：一次取值 --
                int slotCapacity = (int)MSlotCapacity.Invoke(__instance, null);
                int selectedOffset = (int)MSelectedOffset.Invoke(__instance, null);
                float zoomAtPitch = (float)FGet(FZoom, __instance);
                // 保留原体的短路语义：spikeLabels.Count != n 时不调用 Pitch
                float pitch0 = 0f;
                bool pitch0Valid = false;
                float num = 0f;
                if (spikeLabels.Count == n)
                {
                    pitch0 = PitchFn(__instance, w);
                    pitch0Valid = true;
                    if (pitch0 >= 24f) num = 14f;
                }
                float num2 = h - num - 9f;
                mutating = true;   // 自此回落原体将二次执行 Ensure/Advance，catch 必须自禁而非放行
                FSet(FGcRowTop, __instance, num2);

                int num3 = ((selectedOffset >= 0) ? session.Ordinal : (-1));
                if (num3 != (int)FGet(FLastSeenSelectedOrdinal, __instance))
                {
                    FSet(FLastSeenSelectedOrdinal, __instance, num3);
                    if (!(bool)FGet(FSelecting, __instance))
                        MEnsureSelectionVisible.Invoke(__instance, new object[] { n });
                }
                MAdvanceAnimation.Invoke(__instance, null);
                MClampRightOffset.Invoke(__instance, new object[] { n });

                // AdvanceAnimation 可能改写 zoom（viewAnimation.Active 分支），而 Pitch 依赖 zoom：
                // 只有 zoom 与缓存时逐位相同才允许复用，否则按原式重算。
                float zoom = (float)FGet(FZoom, __instance);
                float pitch;
                if (pitch0Valid && zoom == zoomAtPitch)
                {
                    pitch = pitch0;
                    pitchReused++;
                }
                else
                {
                    pitch = PitchFn(__instance, w);
                    pitchRecomputed++;
                }

                float num4 = (float)Mathf.Max(1, slotCapacity) / zoom;
                float viewLeft = (float)MLeftAgeOf.Invoke(__instance, new object[] { n, num4, (float)FGet(FRightOffset, __instance) });
                FSet(FViewLeft, __instance, viewLeft);

                float num6 = Mathf.Clamp(pitch * 0.7f, 2f, Mathf.Max(2f, pitch - 1f));
                float num7 = num6 * 0.5f;
                float num8 = 92f + ((float)slotCapacity - viewLeft) * pitch;
                if (num8 < w)
                {
                    FillFn(Mathf.Max(92f, num8), 0f, w, h, FGetColor(FOutsideCapacityColor, __instance));
                }
                MPaintGuides.Invoke(__instance, new object[] { w, num2 });

                int num9 = Mathf.Min(Mathf.Max((int)MSelectedOldestOffset.Invoke(__instance, null), selectedOffset), n);
                float num10 = Mathf.Max(92f, SlotCenterX(num9, pitch, n, viewLeft) - num7);
                float num11 = Mathf.Min(w, SlotCenterX(selectedOffset, pitch, n, viewLeft) + num7);
                bool flag = selectedOffset >= 0 && selectedOffset < n && num11 > num10;
                Rect rect = Rect.MinMaxRect(num10, 0f, num11, num2);
                if (flag)
                {
                    FillRectFn(rect, FGetColor(FSelectionColor, __instance));
                }

                int hoverOffset = (int)FGet(FHoverOffset, __instance);
                if (hoverOffset >= 0)
                {
                    float num12 = SlotCenterX(hoverOffset, pitch, n, viewLeft);
                    FillFn(Mathf.Max(92f, num12 - pitch * 0.5f), 0f, Mathf.Min(w, num12 + pitch * 0.5f), num2,
                        FGetColor(FHoverColor, __instance));
                }

                float budgetMs = session.BudgetMs;
                float budgetNorm = budgetMs / 66.666664f;
                int num13 = Mathf.Max(0, n - 2 - Mathf.CeilToInt(viewLeft + num4));
                int num14 = Mathf.Min(n - 1, n - Mathf.FloorToInt(viewLeft));
                bool allocMode = (bool)MAllocMode.Invoke(__instance, null);
                Color textFaint = FGetColor(FTextFaint, __instance);
                Color pausedGap = FGetColor(FPausedGapColor, __instance);

                for (int i = num13; i <= num14; i++)
                {
                    float num15 = SlotCenterX(i, pitch, n, viewLeft);
                    float num16 = Mathf.Max(92f, num15 - num7);
                    float num17 = Mathf.Min(w, num15 + num7);
                    if (!(num17 <= 92f) && !(num16 >= w))
                    {
                        float gcMark = gcMarks[i];
                        if (gcMark > 0f)
                        {
                            FillFn(num16, num2 + 2f, num17, num2 + 9f - 1f, bucketColors[GcBucketOfFn(gcMark, budgetMs)]);
                        }
                        float pauseMark = pauseMarks[i];
                        if (pauseMark > 0f)
                        {
                            float num18 = num15 - pitch * 0.5f;
                            float num19 = Mathf.Max(1.5f, (pitch - num6) * 0.5f);
                            FillFn(Mathf.Max(92f, num18 - num19), 0f, Mathf.Min(w, num18 + num19), num2 + 9f, pausedGap);
                        }
                        float bar = bars[i];
                        if (!allocMode || bar > 0f)
                        {
                            float num21 = Mathf.Max(1f, bar * num2);
                            FillFn(num16, num2 - num21, num17, num2, bucketColors[allocMode ? 4 : BucketOfFn(bar, budgetNorm)]);
                        }
                        if (num > 0f)
                        {
                            LabelFn(new Rect(num15 - pitch * 0.5f, num2 + 9f, pitch, num), spikeLabels[i], textFaint,
                                TextAnchor.MiddleCenter, Verse.GameFont.Tiny);
                        }
                    }
                }

                if (flag)
                {
                    OutlineFn(rect, (rect.width < 8f)
                        ? FGetColor(FFadedSelectionStrokeColor, __instance)
                        : FGetColor(FSelectionStrokeColor, __instance));
                }
                if (hoverOffset >= 0)
                {
                    MPaintTooltip.Invoke(__instance, null);
                }
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception ex)
            {
                fallbacks++;
                if (mutating)
                {
                    // 写入面已开始：原体在同帧重放会二次执行 EnsureSelectionVisible/AdvanceAnimation
                    // （动画双倍推进）且逐帧重复部分执行 => 自禁本模块并吞掉原体，次帧起由原生正常绘制。
                    if (State != null) Gate.Block(State, "G9048 Prefix 副作用后异常自禁：" + Gate.Desc(ex));
                    return false;
                }
                return true; // Fail-safe：副作用前任何异常必回落原生（原体从未被部分执行）
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9048 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            if (WidgetType == null)
                return "G9048 目标类型缺失：Verse.ProfilerUI.ProfilerHistogramWidget";
            MethodInfo t = MPaint;
            if (t == null)
                return "G9048 目标方法缺失：Paint(float,float,int)";
            if (t.DeclaringType != WidgetType)
                return "G9048 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic)
                return "G9048 目标极性错误：Paint 1.7 实测为实例方法，不得按静态目标绑定";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(float) || ps[1].ParameterType != typeof(float) ||
                ps[2].ParameterType != typeof(int))
                return "G9048 目标签名异常：要求 (System.Single,System.Single,System.Int32)";
            if (t.ReturnType != typeof(void))
                return "G9048 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            if (FSpikeLabels == null) return "G9048 反射成员缺失：spikeLabels";
            if (FBars == null) return "G9048 反射成员缺失：bars";
            if (FGcMarks == null) return "G9048 反射成员缺失：gcMarks";
            if (FPauseMarks == null) return "G9048 反射成员缺失：pauseMarks";
            if (FSession == null) return "G9048 反射成员缺失：session";
            if (FSession.IsStatic) return "G9048 session 极性错误：应为实例字段";
            if (FZoom == null) return "G9048 反射成员缺失：zoom";
            if (FZoom.IsStatic) return "G9048 zoom 极性错误：应为实例字段";
            if (FViewLeft == null) return "G9048 反射成员缺失：viewLeft";
            if (FRightOffset == null) return "G9048 反射成员缺失：rightOffset";
            if (FGcRowTop == null) return "G9048 反射成员缺失：gcRowTop";
            if (FLastSeenSelectedOrdinal == null) return "G9048 反射成员缺失：lastSeenSelectedOrdinal";
            if (FHoverOffset == null) return "G9048 反射成员缺失：hoverOffset";
            if (FSelecting == null) return "G9048 反射成员缺失：selecting";
            if (FBucketColors == null) return "G9048 反射成员缺失：BucketColors";
            if (MSelectedOffset == null) return "G9048 反射成员缺失：SelectedOffset";
            if (MSlotCapacity == null) return "G9048 反射成员缺失：SlotCapacity";
            if (MPitch == null) return "G9048 反射成员缺失：Pitch(float)";

            // 补齐：Prefix 运行期清单内全部成员的非空与极性硬断言，与运行时清单逐项对齐。
            // 极性判定为 1.7 版实查（Assembly-CSharp.dll 成员清单原文见各行标注），漂移即 blocked，
            // 不再出现 Validate=PASS 而运行态因缺成员逐帧空转放行。
            if (MSelectedOffset.IsStatic) return "G9048 SelectedOffset 极性错误：应为实例属性（1.7 实测 NONSTATIC private int SelectedOffset）";
            if (MSlotCapacity.IsStatic) return "G9048 SlotCapacity 极性错误：应为实例属性（1.7 实测 NONSTATIC private int SlotCapacity）";
            if (MPitch.IsStatic) return "G9048 Pitch 极性错误：应为实例方法（1.7 实测 NONSTATIC private float Pitch(float)）";
            if (MSelectedOldestOffset == null) return "G9048 反射成员缺失：SelectedOldestOffset";
            if (MSelectedOldestOffset.IsStatic) return "G9048 SelectedOldestOffset 极性错误：应为实例属性（1.7 实测 NONSTATIC private int SelectedOldestOffset）";
            if (MAllocMode == null) return "G9048 反射成员缺失：AllocMode";
            if (MAllocMode.IsStatic) return "G9048 AllocMode 极性错误：应为实例属性（1.7 实测 NONSTATIC public bool AllocMode）";
            if (MEnsureSelectionVisible == null) return "G9048 反射成员缺失：EnsureSelectionVisible(int)";
            if (MEnsureSelectionVisible.IsStatic) return "G9048 EnsureSelectionVisible 极性错误：应为实例方法（1.7 实测 NONSTATIC private void EnsureSelectionVisible(int barCount)）";
            if (MAdvanceAnimation == null) return "G9048 反射成员缺失：AdvanceAnimation()";
            if (MAdvanceAnimation.IsStatic) return "G9048 AdvanceAnimation 极性错误：应为实例方法（1.7 实测 NONSTATIC private void AdvanceAnimation()）";
            if (MClampRightOffset == null) return "G9048 反射成员缺失：ClampRightOffset(int)";
            if (MClampRightOffset.IsStatic) return "G9048 ClampRightOffset 极性错误：应为实例方法（1.7 实测 NONSTATIC private void ClampRightOffset(int barCount)）";
            if (MLeftAgeOf == null) return "G9048 反射成员缺失：LeftAgeOf(int,float,float)";
            if (!MLeftAgeOf.IsStatic) return "G9048 LeftAgeOf 极性错误：应为静态方法（1.7 实测 STATIC private static float LeftAgeOf(int count, float span, float offset)）";
            if (MPaintGuides == null) return "G9048 反射成员缺失：PaintGuides(float,float)";
            if (MPaintGuides.IsStatic) return "G9048 PaintGuides 极性错误：应为实例方法（1.7 实测 NONSTATIC private void PaintGuides(float w, float plotH)）";
            if (MPaintTooltip == null) return "G9048 反射成员缺失：PaintTooltip()";
            if (MPaintTooltip.IsStatic) return "G9048 PaintTooltip 极性错误：应为实例方法（1.7 实测 NONSTATIC private void PaintTooltip()）";
            if (MBucketOf == null) return "G9048 反射成员缺失：BucketOf(float,float)";
            if (!MBucketOf.IsStatic) return "G9048 BucketOf 极性错误：应为静态方法（1.7 实测 STATIC private static int BucketOf(float normalized, float budgetNorm)）";
            if (MGcBucketOf == null) return "G9048 反射成员缺失：GcBucketOf(float,float)";
            if (!MGcBucketOf.IsStatic) return "G9048 GcBucketOf 极性错误：应为静态方法（1.7 实测 STATIC private static int GcBucketOf(float pauseMs, float budgetMs)）";
            if (MFillXYWH == null) return "G9048 反射成员缺失：ProfilerGui.Fill(float,float,float,float,Color)";
            if (!MFillXYWH.IsStatic) return "G9048 Fill(float,float,float,float,Color) 极性错误：应为静态方法（1.7 实测 STATIC public static void Fill(float x0, float y0, float x1, float y1, Color color)）";
            if (MFillRect == null) return "G9048 反射成员缺失：ProfilerGui.Fill(Rect,Color)";
            if (!MFillRect.IsStatic) return "G9048 Fill(Rect,Color) 极性错误：应为静态方法（1.7 实测 STATIC public static void Fill(Rect rect, Color color)）";
            if (MLabel == null) return "G9048 反射成员缺失：ProfilerGui.Label(Rect,string,Color,TextAnchor,GameFont)";
            if (!MLabel.IsStatic) return "G9048 Label 极性错误：应为静态方法（1.7 实测 STATIC public static void Label(Rect rect, string text, Color color, TextAnchor anchor = TextAnchor.MiddleLeft, GameFont font = GameFont.Tiny)）";
            if (MOutline == null) return "G9048 反射成员缺失：ProfilerGui.Outline(Rect,Color)";
            if (!MOutline.IsStatic) return "G9048 Outline 极性错误：应为静态方法（1.7 实测 STATIC public static void Outline(Rect rect, Color color)）";
            if (BucketOfFn == null || GcBucketOfFn == null || FillFn == null || FillRectFn == null
                || LabelFn == null || OutlineFn == null || PitchFn == null)
                return "G9048 强类型委托绑定缺失（BucketOfFn/GcBucketOfFn/FillFn/FillRectFn/LabelFn/OutlineFn/PitchFn 任一为空）";
            if (FSpikeLabels.IsStatic) return "G9048 spikeLabels 极性错误：应为实例字段（1.7 实测 NONSTATIC private readonly List<string> spikeLabels）";
            if (FBars.IsStatic) return "G9048 bars 极性错误：应为实例字段（1.7 实测 NONSTATIC private readonly ProfilerBarRing bars）";
            if (FGcMarks.IsStatic) return "G9048 gcMarks 极性错误：应为实例字段（1.7 实测 NONSTATIC private readonly ProfilerBarRing gcMarks）";
            if (FPauseMarks.IsStatic) return "G9048 pauseMarks 极性错误：应为实例字段（1.7 实测 NONSTATIC private readonly ProfilerBarRing pauseMarks）";
            if (FViewLeft.IsStatic) return "G9048 viewLeft 极性错误：应为实例字段（1.7 实测 NONSTATIC private float viewLeft）";
            if (FRightOffset.IsStatic) return "G9048 rightOffset 极性错误：应为实例字段（1.7 实测 NONSTATIC private float rightOffset）";
            if (FGcRowTop.IsStatic) return "G9048 gcRowTop 极性错误：应为实例字段（1.7 实测 NONSTATIC private float gcRowTop）";
            if (FLastSeenSelectedOrdinal.IsStatic) return "G9048 lastSeenSelectedOrdinal 极性错误：应为实例字段（1.7 实测 NONSTATIC private int lastSeenSelectedOrdinal）";
            if (FHoverOffset.IsStatic) return "G9048 hoverOffset 极性错误：应为实例字段（1.7 实测 NONSTATIC private int hoverOffset）";
            if (FSelecting.IsStatic) return "G9048 selecting 极性错误：应为实例字段（1.7 实测 NONSTATIC private bool selecting）";
            if (!FBucketColors.IsStatic) return "G9048 BucketColors 极性错误：应为静态字段（1.7 实测 STATIC private static readonly Color[] BucketColors）";
            if (FOutsideCapacityColor == null) return "G9048 反射成员缺失：OutsideCapacityColor";
            if (!FOutsideCapacityColor.IsStatic) return "G9048 OutsideCapacityColor 极性错误：应为静态字段（1.7 实测 STATIC private static readonly Color OutsideCapacityColor）";
            if (FSelectionColor == null) return "G9048 反射成员缺失：SelectionColor";
            if (!FSelectionColor.IsStatic) return "G9048 SelectionColor 极性错误：应为静态字段（1.7 实测 STATIC private static readonly Color SelectionColor）";
            if (FHoverColor == null) return "G9048 反射成员缺失：HoverColor";
            if (!FHoverColor.IsStatic) return "G9048 HoverColor 极性错误：应为静态字段（1.7 实测 STATIC private static readonly Color HoverColor）";
            if (FPausedGapColor == null) return "G9048 反射成员缺失：PausedGapColor";
            if (!FPausedGapColor.IsStatic) return "G9048 PausedGapColor 极性错误：应为静态字段（1.7 实测 STATIC private static readonly Color PausedGapColor）";
            if (FFadedSelectionStrokeColor == null) return "G9048 反射成员缺失：FadedSelectionStrokeColor";
            if (!FFadedSelectionStrokeColor.IsStatic) return "G9048 FadedSelectionStrokeColor 极性错误：应为静态字段（1.7 实测 STATIC private static readonly Color FadedSelectionStrokeColor）";
            if (FSelectionStrokeColor == null) return "G9048 反射成员缺失：SelectionStrokeColor";
            if (!FSelectionStrokeColor.IsStatic) return "G9048 SelectionStrokeColor 极性错误：应为静态字段（1.7 实测 STATIC private static readonly Color SelectionStrokeColor）";
            if (FTextFaint == null) return "G9048 反射成员缺失：ProfilerGui.TextFaint";
            if (!FTextFaint.IsStatic) return "G9048 TextFaint 极性错误：应为静态字段（1.7 实测 STATIC public static readonly Color TextFaint）";

            MethodInfo pre = typeof(G9048).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9048 Prefix 方法签名异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pre.ReturnType != typeof(bool) || pp.Length != 4 ||
                pp[0].ParameterType != WidgetType || pp[1].ParameterType != typeof(float) ||
                pp[2].ParameterType != typeof(float) || pp[3].ParameterType != typeof(int))
                return "G9048 Prefix 签名异常：要求 bool Prefix(__instance, float w, float h, int n)";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9048 锚点：Paint codeSize=" + cs + "，1.7 实测 " + TargetCodeSize + "（宿主换代或改版则本模块不自证）";
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9048 锚点：Paint 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int cPitch = S062IlScan.CountCall(t, "Pitch", "ProfilerHistogramWidget");
            if (cPitch != TargetPitchCalls)
                return "G9048 锚点：Paint 内 Pitch 调用=" + cPitch + "，1.7 实测 " + TargetPitchCalls;
            int cSlot = S062IlScan.CountCall(t, "get_SlotCapacity", "ProfilerHistogramWidget");
            if (cSlot != TargetSlotCapacityCalls)
                return "G9048 锚点：Paint 内 get_SlotCapacity=" + cSlot + "，1.7 实测 " + TargetSlotCapacityCalls;
            int cSel = S062IlScan.CountCall(t, "get_SelectedOffset", "ProfilerHistogramWidget");
            if (cSel != TargetSelectedOffsetCalls)
                return "G9048 锚点：Paint 内 get_SelectedOffset=" + cSel + "，1.7 实测 " + TargetSelectedOffsetCalls;
            int cAdv = S062IlScan.CountCall(t, "AdvanceAnimation", "ProfilerHistogramWidget");
            if (cAdv != TargetAdvanceCalls)
                return "G9048 锚点：Paint 内 AdvanceAnimation=" + cAdv + "，1.7 实测 " + TargetAdvanceCalls;

            // 负对照：判据必须能 fail，否则是恒真判据
            if (AccessTools.Method(WidgetType, "PaintX", new Type[] { typeof(float), typeof(float), typeof(int) }) != null)
                return "G9048 负对照失守：编造方法 PaintX 竟然存在（判据空转）";
            if (AccessTools.Field(WidgetType, "spikeLabelsX") != null)
                return "G9048 负对照失守：编造字段 spikeLabelsX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
            pitchReused = 0;
            pitchRecomputed = 0;
        }

        public static string Report()
        {
            return "G9048 命中=" + hits + "｜故障回落=" + fallbacks +
                   "｜Pitch复用=" + pitchReused + "｜Pitch重算=" + pitchRecomputed;
        }
    }
}
