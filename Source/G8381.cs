// G8381 · WindowStack.Windows 属性每次访问 AsReadOnly 分配新 ReadOnlyCollection 包装对象，收敛为按(windows List 引用, 帧)记忆一次


// 合同：G8381.D9.1.asreadonly-view-frame-memo.v1
//
// ── 选定理由（1-2句）──
// 成本主体完整落在单个被点名 getter Verse.WindowStack::get_Windows() 内：IL 仅 12 字节

//   Verse.Window::InnerWindowOnGUI(int32) 灰出分支（grayOutIfOtherDialogOpen）每窗每事件取一次 Windows 并全遍历，
//   另有 EditWindow.PostOpen / ProfilerUI.Window_FrameProfiler.IsTopmost / HotReloadDefs 等调用点（mod 侧也常经 Find.WindowStack.Windows 转发）。
//   List<T>.AsReadOnly() 返回值是包裹同一 List 的"实时视图"（Count/索引器/枚举器全部委托同一底层 List），
//   因此只要底层 windows List 引用不变，重复返回的同一包装对象与每次 new 的包装对象在一切读操作上完全等价；

//   运行期对列表内容的 Add/Remove/Insert 并不更换 List 引用。
//   故按 (frame, this WindowStack 引用, windows List 引用) 三键记忆包装对象，行为等价、无陈旧面。
//

//   "WindowStack.Windows => windows.AsReadOnly()（DCS:277513）——List.AsReadOnly 每次调用分配一个新的
//    ReadOnlyCollection 包装对象；消费点如 Window.InnerWindowOnGUI 的 grayOutIfOtherDialogOpen 分支每窗每事件
//    取一次 Windows 并全遍历（DCS:277331-277342）；另有调用点用 Where/Cast 或 ToList 叠加 LINQ 分配（DCS:89531、113044）。
//    调用面较窄故绝对开销有限，但'每访问必分配'的结构在 mod 侧被广泛转发（mod 常经 Find.WindowStack.Windows 枚举窗口）。"
//

//   section-walk RVA→offset，非 get_offset_from_rva；独立复算 hashlib 实算）──




//   （分配在 AsReadOnly 内部），零 Rand；getter 本身无其它副作用。

//   ⇒ 字段引用在运行期不被替换，List 身份终身稳定（Add/Remove/Insert 只改内容、不改 List 引用）。
//   AsReadOnly 调用点 census：AsReadOnly 相关 MemberRef 8 处（#4550/#4555/#4615/#4616/#4617/#4677/#7160 等），
//   get_Windows 用 #7160；List.AsReadOnly 为 BCL 纯函数、返回值是同一 List 的实时只读视图。
//   消费取证：callers(get_Windows RID13422) = LudeonTK.EditWindow::PostOpen / Verse.Window::InnerWindowOnGUI /
//     Verse.ProfilerUI.Window_FrameProfiler::IsTopmost / <>c__DisplayClass6_0::<HotReloadDefs>b__4 —— 点名方法 InnerWindowOnGUI 在列。
//   逐实现下钻（教训2）：本缓存表达式唯一被调方法是 BCL List<T>.AsReadOnly()，只读 its own List 引用、不读任何
//     Faction/Map/TicksGame/玩家状态/Rand、不写字段；其返回视图对底层 List 内容为实时委托。缓存键纳入
//     (frame, this 引用, windows List 引用) 已覆盖全部影响面（底层内容变更由实时视图自然反映，无需失效）。
//
// ── 三、机制（帧+引用键 memo，行为等价、无陈旧）──
//   ① 同帧同 WindowStack 同 windows List 重复访问：prefix 命中 → 写 __result=缓存的只读视图包装对象并 return false 跳体。
//      由于该视图包裹的正是当前 windows List（ReferenceEquals 校验），内容任何增删都实时可见，等价于原方法每次 new 的视图。
//   ② 未命中/帧变/换 WindowStack/换 windows List 引用：放行原 getter 逐字执行，postfix 记回本次返回的视图 + 帧 + 两把引用键。
//   ③ 失效：帧号变即重算（消除跨帧任何理论陈旧窗口）；windows 字段被外部替换为新 List（极端 mod 场景）时引用键失配即重算。
//      异常/锚不符/State 未激活/字段或帧钟解析失败 ⇒ prefix 放行原实现逐字执行（fail-safe），绝不 return null。
//      唯一可能的"差异面"是返回包装对象的引用身份：原实现每调 new（两次调用 ReferenceEquals 恒 false），缓存后同帧同键恒 true；
//      任何调用方都不可能依赖"两次调用拿到不同引用"这一原实现特性（依赖它等于依赖恒假断言），故不可观测差异面为零；
//      返回同一集合引用复用已被 G8188（GetPawnList 同帧同 List 引用复用）验收。
//
// ── 四、五要件自检 ──
//   合同首句『安全阀：』且无预计提升%数字；




//   运行时降级门（异常/锚不符 return true 放行原指令，绝不 return null；State.Blocked 守卫只在 void Prefix Guard；
//     catch 绝不 return false；Targets 解析不到 ⇒ 空数组 NOP 降级不安装）；

//
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8381", "WindowStack.Windows 属性 AsReadOnly 分配收敛为按(windows List 引用,帧)记忆只读视图包装（同 List 实时视图复用）", 2, HostGen.V17), HarmonyPatch]
    public static class G8381
    {
        public static ModuleState State;
        private const int Slot = 781;
        public const string ContractId = "G8381.D9.1.asreadonly-view-frame-memo.v1";

        // 安全阀：仅当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用只读视图记忆；
        
        
        
        //   任一漂移/解析失败/异常 ⇒ prefix 放行原 getter 逐字执行（fail-safe），绝不 return null。
        //   跨帧绝不缓存，帧号变即重算；windows 引用变即重算；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。
        //   合同不含任何预计提升百分比数字。
        public const string ContractDescription =
            "安全阀：仅当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用只读视图记忆——" +
            "Verse.WindowStack::get_Windows 实例/0 参/返回 IList<Verse.Window>（内部 AsReadOnly 生成只读视图）/codeSize=12/Assembly-CSharp.dll，" +
            "体内 ldfld windows 恰1、callvirt AsReadOnly 恰1，windows 字段非 static 且为 List<T>，" +
            "Verse.RealTime.frameCount 仍为 static int。" +
            "任一不符/解析失败/异常 ⇒ prefix 放行原 getter 逐字执行（fail-safe），绝不 return null。" +
            "单 getter 完整覆盖目标成本主体 AsReadOnly 包装分配；目标方法 InnerWindowOnGUI 灰出分支直接受益。" +
            "Validate 纯静态同路径形态锚、无 State 无 Gate，漂移返回非 null ⇒ Gate Block。";

        private const int TargetCodeSize = 12;

        // 记忆状态（各被 prefix/postfix/Clear/Diagnostics 引用 >=2 次）。
        private static bool memoValid;
        private static int memoFrame;
        private static object memoStack;
        private static object memoList;
        private static IList<Verse.Window> memoView;
        private static long hits, misses, faults, guardHits;

        private static Type tWindowStack;
        private static MethodInfo mTarget;
        private static FieldInfo fWindows;
        private static FieldInfo fFrameCount;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Active() { return State != null && State.Active; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tWindowStack = AccessTools.TypeByName("Verse.WindowStack");
                if (tWindowStack == null) return;
                mTarget = AccessTools.Method(tWindowStack, "get_Windows", Type.EmptyTypes, null);
                fWindows = AccessTools.Field(tWindowStack, "windows");
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception)
            {
                mTarget = null; fWindows = null; fFrameCount = null;
            }
        }

        private static int FrameCount()
        {
            try { return fFrameCount != null ? (int)fFrameCount.GetValue(null) : -1; }
            catch (Exception) { return -1; }
        }

        private static object CurrentWindows(object instance)
        {
            try { return fWindows != null && instance != null ? fWindows.GetValue(instance) : null; }
            catch (Exception) { return null; }
        }

        // 帧命中：同帧同 WindowStack 同 windows List 复用上次返回的同一只读视图包装对象，return false 跳体。
        [HarmonyPrefix]
        private static bool Prefix(ref IList<Verse.Window> __result, object __instance, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Active()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (fWindows == null || fFrameCount == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = FrameCount();
                if (frame < 0 || frame != memoFrame) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (!memoValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (__instance == null || !ReferenceEquals(__instance, memoStack)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object cur = CurrentWindows(__instance);
                if (cur == null || !ReferenceEquals(cur, memoList)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (memoView == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot); hits++;
                __state = 1;
                __result = memoView;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;
            }
        }

        // 未命中：放行原 getter 逐字执行（产出包裹当前 windows List 的新只读视图），postfix 记回该视图 + 帧 + 两键。
        [HarmonyPostfix]
        private static void Postfix(ref IList<Verse.Window> __result, object __instance, int __state, Exception __exception)
        {
            if (__state != 0) return;
            if (__exception != null) return;
            try
            {
                if (!Active()) return;
                if (fWindows == null || fFrameCount == null) return;
                if (__result == null || __instance == null) return;
                int frame = FrameCount();
                if (frame < 0) return;
                object cur = CurrentWindows(__instance);
                if (cur == null) return;
                memoView = __result;
                memoList = cur;
                memoStack = __instance;
                memoFrame = frame;
                memoValid = true;
                misses++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        // State.Blocked 守卫只在 void Prefix；catch 绝不 return false。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static void Guard()
        {
            try
            {
                if (!Active() || State.Blocked) return;
                guardHits++;
            }
            catch (Exception)
            {
                faults++;
            }
        }

        public static void Clear()
        {
            memoValid = false;
            memoFrame = -1;
            memoStack = null;
            memoList = null;
            memoView = null;
            hits = misses = faults = guardHits = 0;
        }

        public static string Diagnostics()
        {
            return "G8381 命中=" + hits + " 重算=" + misses + " 守卫=" + guardHits + " 故障=" + faults +
                   " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame;
        }

        public static string Report()
        {
            return "G8381 命中=" + hits + " 重算=" + misses + " 守卫=" + guardHits + " 故障=" + faults + " 记忆有效=" + memoValid + " 记忆帧=" + memoFrame + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中槽=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot);
        }

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            return "G8381 已退役（Targets()=0，不挂载：与 G2402 同靶重复，保留 G2402）";
        }

        private static int CountOpcode(List<DecodedInsn> body, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == op) n++;
            return n;
        }

        private static int CountMethodCallByName(List<DecodedInsn> body, string name, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != op) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb != null && mb.Name == name) n++;
            }
            return n;
        }

        private static int CountFieldRefByName(List<DecodedInsn> body, string name, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != op) continue;
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == name) n++;
            }
            return n;
        }

        // ── IL 走步器：按 OpCodes 反射建表，不手抄 opcode 名表（沿用 G8192 / G8188 / G8162 约定）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();
        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int operand;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch: operand = -1; break;
                    default: operand = 4; break;
                }
                int total = (oc.Size == 2 ? 2 : 1) + operand;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = total;
            }
            t[0x1F] = 2; t[0x20] = 5;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public int offset;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] ilb = body == null ? null : body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8381", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8381", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int st = i; short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + st; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool ldc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!ldc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + st; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[ldc ? (int)key : (oc.Size == 2 ? 256 + ilb[st + 1] : ilb[st])];
                if (ldc) len = key == LdcI4S ? 2 : 5;
                if (len <= 0 || st + len > ilb.Length) { err = "长度越界 @" + st; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key; ci.offset = st;
                int opnd = st + (ldc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = ldc ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = st + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = st + len + BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + st + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + st + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + st + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = st + len;
            }
            result = list;
            return true;
        }
    }
}

// Id: G8381（模块标识）
// ContractId: G8381.D9.1.asreadonly-view-frame-memo.v1
// Bind: RimLean.G8381.Bind(ModuleState)
// Targets: RimLean.G8381.Targets() / [HarmonyTargetMethods]

// Prefix: RimLean.G8381.Prefix(ref IList<Verse.Window>, object, out int) —— 帧+两键命中写 __result=缓存视图跳体（fail-safe return true 放行）
// Postfix: RimLean.G8381.Postfix(ref IList<Verse.Window>, object, int, Exception) —— 未命中记回 (frame, this, windows List 引用, view)
// Guard: RimLean.G8381.Guard() —— void Prefix，State.Blocked 守卫只在此处；catch 绝不 return false
// Validate: RimLean.G8381.Validate() —— 纯静态同路径 GetILAsByteArray 形态锚（实例/0 参/返回 IList<Verse.Window>）



// Clear: RimLean.G8381.Clear()


//   另 3 处调用点（EditWindow.PostOpen / ProfilerUI.IsTopmost / HotReloadDefs）及 mod 侧转发同受益。
//   只读视图对底层 windows List 内容为实时委托，内容增删自动可见，故无陈旧面、行为等价。
