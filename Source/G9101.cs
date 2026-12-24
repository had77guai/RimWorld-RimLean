using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Windowing;

namespace RimLean
{
    // =====================================================================
    // G9101 · SteamOverlayInput::BeginFrame() 帧开始同帧尺寸/焦点快照
    //
    
    // 补丁目标 : SteamOverlayInput::BeginFrame（HarmonyPrefix 取本帧快照 + HarmonyTranspiler 改写原体内部四处 getter 读取）
    
    
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    
    // 原体内 getter 调用「get_SurfaceSize/get_Width/get_Height」：实测 IL 中 get_SurfaceSize 仅 1 次、
    // get_IsFocused 仅 1 次，真正重复的是 get_Width/get_Height 各第 2 次（尺寸变化的帧更明显）。
    
    
    //
    // 本模块做法：Prefix 在帧入口把 _window 的 SurfaceSize/IsFocused 取一次存入静态
    // 快照（同帧唯一写入点）；Transpiler 把原体内 SurfaceSize/IsFocused 虚调用与
    // Width/Height 四处 getter 调用改写为对本模块 Fast* 的调用 —— 命中快照时直接返回已取的
    // 值，未命中（窗口引用不同/快照失效/模块未启用）时立刻回落真实 getter 原样取值。
    // ⇒ 真实 getter 调用面与原体逐点对应，快照只是同帧内供数点前移，绝不跨帧复用：
    //   下一帧 Prefix 必然重取，窗口尺寸/焦点变化自下一次 BeginFrame 起生效，与原体行为一致。
    
    // 明确不做：不接管 BeginFrame（Prefix 恒 return true 放行原体）；不跳过/不重排任何
    //   原生调用（_setWindow/_claimSurface/_pushConfigure/Drain/_cursor/ApplyCursor 次序
    //   与参数原样）；不触碰 CreateWindow（仅在 Validate 里作锚点核验）；不写任何存档
    //   字段、不改 Rand/枚举序；无跨线程面（调用方在主线程轮询前，快照无锁写法与宿主
    //   静态 _size/_window 的既有单线程模型一致）。
    // =====================================================================
    [LeanModule("G9101", "Steam叠加层输入帧快照", 1, HostGen.V17)]
    public static class G9101
    {
        public static ModuleState State;
        // ★ RimLean 探针：Slot=模块清单行号（871）；四类计数在补丁决策方法中打点（Entered=守卫前入口 / Fallback=守卫失败放行原版 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 870;

        public const string ContractId = "G9101.SteamOverlayInput.BeginFrame.frame-snapshot.v1";
        public const string ContractDescription =
            @"改什么：每帧输入轮询开始时，Steam 叠加层桥要读窗口尺寸（宽和高各读两次，尺寸变化那帧更明显）
            和焦点状态。本模块在帧入口先把本帧的尺寸与焦点取一份快照存好，原体内部再读宽高/尺寸/焦点时
            改取这份同帧快照；下一帧入口必然重取，绝不跨帧用旧值。
            ";

        private static MethodInfo beginFrameMethod;
        private static MethodInfo enabledGetter;
        private static MethodInfo createWindowMethod;
        private static MethodInfo drainMethod;
        private static MethodInfo applyCursorMethod;
        private static FieldInfo windowField;
        private static FieldInfo sizeField;
        private static MethodInfo surfaceSizeGetter;
        private static MethodInfo isFocusedGetter;
        private static MethodInfo widthGetter;
        private static MethodInfo heightGetter;
        private static bool resolved;

        // 同帧快照：只在 PrefixBeginFrame 入口写入，Fast* 只读；下一帧入口重取（不跨帧复用）。
        private static bool cacheValid;
        private static IWindow cachedWindow;
        private static PhysicalSize cachedSize;
        private static bool cachedFocused;
        private static bool transpilerApplied;

        private static long queries, hits, fallbacks, snapshots, transpilerRewrites;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null) return null;
            MethodInfo[] all = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || all[i].Name != name) continue;
                if (parameterCount >= 0 && all[i].GetParameters().Length != parameterCount) continue;
                if (found != null) return null; // 同名同参数量重载 => 宁可 Block 也不猜
                found = all[i];
            }
            return found;
        }

        private static Type FindSteamOverlayInputType()
        {
            
            // 逐个已加载程序集试探全名，命中第一个非空即返回（实测该类型位于 RimWorld.dll）。
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    try
                    {
                        Type t = assemblies[i].GetType("RimWorldWaylith.SteamOverlayInput", false);
                        if (t != null) return t;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return null;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                Type steam = FindSteamOverlayInputType();
                beginFrameMethod = FindMethod(steam, "BeginFrame", 0);
                createWindowMethod = FindMethod(steam, "CreateWindow", 0);
                drainMethod = FindMethod(steam, "Drain", 1);
                applyCursorMethod = FindMethod(steam, "ApplyCursor", 1);
                PropertyInfo enabledProperty = steam != null
                    ? steam.GetProperty("Enabled", BindingFlags.Public | BindingFlags.Static)
                    : null;
                enabledGetter = enabledProperty != null ? enabledProperty.GetGetMethod(true) : null;
                windowField = steam != null
                    ? steam.GetField("_window", BindingFlags.NonPublic | BindingFlags.Static)
                    : null;
                sizeField = steam != null
                    ? steam.GetField("_size", BindingFlags.NonPublic | BindingFlags.Static)
                    : null;
                PropertyInfo surfaceSizeProperty = typeof(IWindow).GetProperty("SurfaceSize");
                surfaceSizeGetter = surfaceSizeProperty != null ? surfaceSizeProperty.GetGetMethod(true) : null;
                PropertyInfo isFocusedProperty = typeof(IWindow).GetProperty("IsFocused");
                isFocusedGetter = isFocusedProperty != null ? isFocusedProperty.GetGetMethod(true) : null;
                PropertyInfo widthProperty = typeof(PhysicalSize).GetProperty("Width");
                widthGetter = widthProperty != null ? widthProperty.GetGetMethod(true) : null;
                PropertyInfo heightProperty = typeof(PhysicalSize).GetProperty("Height");
                heightGetter = heightProperty != null ? heightProperty.GetGetMethod(true) : null;
            }
            catch (Exception)
            {
                beginFrameMethod = null;
                enabledGetter = null;
                createWindowMethod = null;
                drainMethod = null;
                applyCursorMethod = null;
                windowField = null;
                sizeField = null;
                surfaceSizeGetter = null;
                isFocusedGetter = null;
                widthGetter = null;
                heightGetter = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return beginFrameMethod != null ? new MethodBase[] { beginFrameMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || beginFrameMethod == null) return;
            MethodInfo prefix = typeof(G9101).GetMethod("PrefixBeginFrame", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo transpiler = typeof(G9101).GetMethod("TranspilerBeginFrame", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix != null) harmony.Patch(beginFrameMethod, prefix: new HarmonyMethod(prefix));
            if (transpiler != null) harmony.Patch(beginFrameMethod, transpiler: new HarmonyMethod(transpiler));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9101 仅支持 RimWorld 1.7（宿主代际非 V17）";
            if (beginFrameMethod == null) return "G9101 目标 SteamOverlayInput::BeginFrame() 缺失";
            if (!beginFrameMethod.IsStatic) return "G9101 SteamOverlayInput::BeginFrame 应为静态方法，实测为实例";
            if (beginFrameMethod.ReturnType != typeof(void))
                return "G9101 SteamOverlayInput::BeginFrame 返回类型应为 void，实测为 " + beginFrameMethod.ReturnType.Name;
            if (beginFrameMethod.GetParameters().Length != 0)
                return "G9101 SteamOverlayInput::BeginFrame 参数应为 0 个，实测为 " + beginFrameMethod.GetParameters().Length;
            if (enabledGetter == null) return "G9101 SteamOverlayInput::Enabled 属性缺失";
            if (!enabledGetter.IsStatic) return "G9101 SteamOverlayInput::Enabled 应为静态属性，实测为实例";
            if (createWindowMethod == null || !createWindowMethod.IsStatic)
                return "G9101 SteamOverlayInput::CreateWindow 缺失或为实例（应为静态，锚点依据）";
            if (drainMethod == null || !drainMethod.IsStatic)
                return "G9101 SteamOverlayInput::Drain 缺失或为实例（应为静态，锚点依据）";
            if (applyCursorMethod == null || !applyCursorMethod.IsStatic)
                return "G9101 SteamOverlayInput::ApplyCursor 缺失或为实例（应为静态，锚点依据）";
            if (windowField == null) return "G9101 SteamOverlayInput::_window 字段缺失";
            if (!windowField.IsStatic) return "G9101 SteamOverlayInput::_window 应为静态字段，实测为实例";
            if (windowField.FieldType != typeof(IWindow))
                return "G9101 SteamOverlayInput::_window 类型应为IWindow，实测为 " + windowField.FieldType.FullName;
            if (sizeField == null || !sizeField.IsStatic || sizeField.FieldType != typeof(PhysicalSize))
                return "G9101 SteamOverlayInput::_size 缺失或极性/类型不符（应为静态 PhysicalSize，锚点依据）";
            if (surfaceSizeGetter == null || surfaceSizeGetter.IsStatic)
                return "G9101 IWindow::SurfaceSize getter 缺失或为静态（应为实例属性）";
            if (surfaceSizeGetter.ReturnType != typeof(PhysicalSize))
                return "G9101 IWindow::SurfaceSize getter 返回类型应为 PhysicalSize，实测为 " + surfaceSizeGetter.ReturnType.Name;
            if (isFocusedGetter == null || isFocusedGetter.IsStatic)
                return "G9101 IWindow::IsFocused getter 缺失或为静态（应为实例属性）";
            if (isFocusedGetter.ReturnType != typeof(bool))
                return "G9101 IWindow::IsFocused getter 返回类型应为 bool，实测为 " + isFocusedGetter.ReturnType.Name;
            if (widthGetter == null || widthGetter.IsStatic)
                return "G9101 PhysicalSize::Width getter 缺失或为静态（应为实例属性）";
            if (widthGetter.ReturnType != typeof(int))
                return "G9101 PhysicalSize::Width getter 返回类型应为 int，实测为 " + widthGetter.ReturnType.Name;
            if (heightGetter == null || heightGetter.IsStatic)
                return "G9101 PhysicalSize::Height getter 缺失或为静态（应为实例属性）";
            if (heightGetter.ReturnType != typeof(int))
                return "G9101 PhysicalSize::Height getter 返回类型应为 int，实测为 " + heightGetter.ReturnType.Name;
            if (typeof(G9101).GetMethod("PrefixBeginFrame", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9101 Prefix 方法签名异常";
            if (typeof(G9101).GetMethod("TranspilerBeginFrame", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9101 Transpiler 方法签名异常";
            if (typeof(G9101).GetMethod("FastSurfaceSize", BindingFlags.Static | BindingFlags.Public) == null)
                return "G9101 FastSurfaceSize 方法签名异常";
            if (typeof(G9101).GetMethod("FastIsFocused", BindingFlags.Static | BindingFlags.Public) == null)
                return "G9101 FastIsFocused 方法签名异常";
            if (typeof(G9101).GetMethod("FastWidth", BindingFlags.Static | BindingFlags.Public) == null)
                return "G9101 FastWidth 方法签名异常";
            if (typeof(G9101).GetMethod("FastHeight", BindingFlags.Static | BindingFlags.Public) == null)
                return "G9101 FastHeight 方法签名异常";
            int codeSize;
            string normSha16, err;
            if (!Gate.TryComputeNormalizedIlSha16(beginFrameMethod, out codeSize, out normSha16, out err))
                return "G9101 BeginFrame IL 锚点检测异常：" + err;
            if (codeSize != 167)
                return "G9101 BeginFrame IL 代码长度=" + codeSize + "（sha16=" + normSha16 + "），要求 ...（宿主 IL 已漂移）";
            // 锚点核验：get_Enabled/CreateWindow/Drain/ApplyCursor/_size 与 BeginFrame 同属
            // RimWorld.dll，IL 内是 MethodDef/FieldDef token，可直接比数值（跨程序集的
            // IWindow getter 是 MemberRef token，与其 MethodDef token 不可比，故另由
            // Transpiler 在改线时按指令操作数精确计数双守）。
            int enabledRefs = TokenCount(beginFrameMethod, enabledGetter.MetadataToken);
            if (enabledRefs != 1)
                return "G9101 BeginFrame 内 call get_Enabled 锚点数=" + enabledRefs + "，要求 1（宿主 IL 已漂移）";
            int createWindowRefs = TokenCount(beginFrameMethod, createWindowMethod.MetadataToken);
            if (createWindowRefs != 1)
                return "G9101 BeginFrame 内 call CreateWindow 锚点数=" + createWindowRefs + "，要求 1（宿主 IL 已漂移）";
            int drainRefs = TokenCount(beginFrameMethod, drainMethod.MetadataToken);
            if (drainRefs != 2)
                return "G9101 BeginFrame 内 call Drain 锚点数=" + drainRefs + "，要求 2（宿主 IL 已漂移）";
            int applyCursorRefs = TokenCount(beginFrameMethod, applyCursorMethod.MetadataToken);
            if (applyCursorRefs != 1)
                return "G9101 BeginFrame 内 call ApplyCursor 锚点数=" + applyCursorRefs + "，要求 1（宿主 IL 已漂移）";
            int sizeRefs = TokenCount(beginFrameMethod, sizeField.MetadataToken);
            if (sizeRefs != 2)
                return "G9101 BeginFrame 内 _size 字段锚点数=" + sizeRefs + "，要求 2（读 1 写 1，宿主 IL 已漂移）";
            return null;
        }

        private static int TokenCount(MethodBase host, int token)
        {
            if (host == null) return -1;
            MethodBody body;
            try { body = host.GetMethodBody(); }
            catch (Exception) { return -1; }
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            byte b0 = (byte)token, b1 = (byte)(token >> 8), b2 = (byte)(token >> 16), b3 = (byte)(token >> 24);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            return n;
        }

        private static bool CacheLive()
        {
            return cacheValid && State != null && State.Active;
        }

        // 前缀：只在帧入口刷新本帧快照，然后恒放行原体（return true）。
        // 转译未生效（改写被计数守卫拒绝）时不取快照，避免每帧白读两次 getter。
        private static bool PrefixBeginFrame()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            queries++;
            try
            {
                if (!transpilerApplied) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return true; }
                
                IWindow window = windowField != null ? windowField.GetValue(null) as IWindow : null;
                if (window == null)
                {
                    cacheValid = false;
                    cachedWindow = null;
                    if (meter) ModuleProbe.Miss(Slot);
                    fallbacks++;
                    return true;
                }
                cachedSize = window.SurfaceSize;
                cachedFocused = window.IsFocused;
                cachedWindow = window;
                cacheValid = true;
                snapshots++;
                if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception)
            {
                cacheValid = false;
                fallbacks++;
                return true;
            }
        }

        // 转译路径的落点（必须 public：它会被 BeginFrame 的方法体直接 call）。
        // 栈形与被替换的虚调用逐一相同：IWindow 入、PhysicalSize/bool 出。
        public static PhysicalSize FastSurfaceSize(IWindow window)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (CacheLive() && ReferenceEquals(window, cachedWindow))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cachedSize;
            }
            if (meter) ModuleProbe.Miss(Slot);
            fallbacks++;
            return window.SurfaceSize; 
        }

        public static bool FastIsFocused(IWindow window)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (CacheLive() && ReferenceEquals(window, cachedWindow))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cachedFocused;
            }
            if (meter) ModuleProbe.Miss(Slot);
            fallbacks++;
            return window.IsFocused;
        }

        
        public static int FastWidth(in PhysicalSize size)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (CacheLive() && size.Width == cachedSize.Width && size.Height == cachedSize.Height)
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cachedSize.Width;
            }
            if (meter) ModuleProbe.Miss(Slot);
            fallbacks++;
            return size.Width;
        }

        public static int FastHeight(in PhysicalSize size)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (CacheLive() && size.Width == cachedSize.Width && size.Height == cachedSize.Height)
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cachedSize.Height;
            }
            if (meter) ModuleProbe.Miss(Slot);
            fallbacks++;
            return size.Height;
        }

        // 只把 BeginFrame 里那四类 getter 调用改写为对 Fast* 的调用；四类计数任一不符合
        // 当前版本的预期（1/1/2/2）即整段放行原始指令，Prefix 侧也不会取快照。
        private static IEnumerable<CodeInstruction> TranspilerBeginFrame(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> original = null;
            bool mutated = false;
            try
            {
                original = IL.Copy(instructions);
                MethodInfo fastSurfaceSize = typeof(G9101).GetMethod("FastSurfaceSize", BindingFlags.Static | BindingFlags.Public);
                MethodInfo fastIsFocused = typeof(G9101).GetMethod("FastIsFocused", BindingFlags.Static | BindingFlags.Public);
                MethodInfo fastWidth = typeof(G9101).GetMethod("FastWidth", BindingFlags.Static | BindingFlags.Public);
                MethodInfo fastHeight = typeof(G9101).GetMethod("FastHeight", BindingFlags.Static | BindingFlags.Public);
                if (fastSurfaceSize == null || fastIsFocused == null || fastWidth == null || fastHeight == null
                    || surfaceSizeGetter == null || isFocusedGetter == null || widthGetter == null || heightGetter == null)
                { fallbacks++; return original; }
                List<int> sizeAt = new List<int>(1);
                List<int> focusedAt = new List<int>(1);
                List<int> widthAt = new List<int>(2);
                List<int> heightAt = new List<int>(2);
                for (int i = 0; i < original.Count; i++)
                {
                    if (IsSurfaceSizeCall(original[i])) sizeAt.Add(i);
                    else if (IsIsFocusedCall(original[i])) focusedAt.Add(i);
                    else if (IsWidthCall(original[i])) widthAt.Add(i);
                    else if (IsHeightCall(original[i])) heightAt.Add(i);
                }
                if (sizeAt.Count != 1 || focusedAt.Count != 1 || widthAt.Count != 2 || heightAt.Count != 2)
                { fallbacks++; return original; }
                mutated = true;
                Rewrite(original, sizeAt, fastSurfaceSize);
                Rewrite(original, focusedAt, fastIsFocused);
                Rewrite(original, widthAt, fastWidth);
                Rewrite(original, heightAt, fastHeight);
                transpilerApplied = true;
                transpilerRewrites++;
                return original;
            }
            catch (Exception)
            {
                fallbacks++;
                if (!mutated && original != null) return original;
                try { return IL.Copy(instructions); }
                catch (Exception) { return instructions; }
            }
        }

        private static void Rewrite(List<CodeInstruction> list, List<int> indices, MethodInfo fast)
        {
            for (int i = 0; i < indices.Count; i++)
            {
                list[indices[i]].opcode = OpCodes.Call;
                list[indices[i]].operand = fast;
            }
        }

        private static bool IsGetterCall(CodeInstruction c, string name, Type declaringType)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null) return false;
            return mi.Name == name && mi.DeclaringType == declaringType;
        }

        private static bool IsSurfaceSizeCall(CodeInstruction c)
        {
            return IsGetterCall(c, "get_SurfaceSize", typeof(IWindow));
        }

        private static bool IsIsFocusedCall(CodeInstruction c)
        {
            return IsGetterCall(c, "get_IsFocused", typeof(IWindow));
        }

        private static bool IsWidthCall(CodeInstruction c)
        {
            return IsGetterCall(c, "get_Width", typeof(PhysicalSize));
        }

        private static bool IsHeightCall(CodeInstruction c)
        {
            return IsGetterCall(c, "get_Height", typeof(PhysicalSize));
        }

        public static void Clear()
        {
            cacheValid = false;
            cachedWindow = null;
        }

        public static string Report()
        {
            return "G9101 hits=" + hits + " fallbacks=" + fallbacks + " queries=" + queries
                + " snapshots=" + snapshots + " transpiler-rewrites=" + transpilerRewrites;
        }
    }
}
