using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace RimLean
{
    
    
    //
    // 本模块消除的成本：**Native/Unsafe 容器 → 托管 List 的容量预分配用错了长度源。**
    //   LudeonTK.NativeArrayUtility 的三个「拷贝到 List」重载里，容量预赋值写成
    //   Mathf.Max(destination.Count, destination.Capacity)，而 destination 刚被 Clear() 过
    //   ⇒ Count 恒为 0 ⇒ Max(0, Capacity) == Capacity ⇒ set_Capacity 原样回写、
    
    //   反复重分配 + 搬移，每次拷贝都多付 log₂(n) 次数组分配与拷贝。
    //
    // ── 1.7 IL 实读（当前宿主 sha256=2cb3c7a43d312f988…c0d9cd9 / 15648256 B / v1.7，已逐指令复核；旧取证快照 3d4f1ddf…/15468032 B 非当前版本）──
    
    
    
    
    
    
    //     循环：UnsafeList::get_Item → List::Add ×1                ← 逐元素，只能靠倍增扩容
    
    
    //     「实际 bug 面比原描述更宽」：原描述只点了 CopyUnsafeListToList，
    //     实读证实 CopyArrayToList 同样误用 destination.Count。
    
    
    //     同一文件、同一形状的第三个重载是对的 ⇒ 两处 get_Count 是**同族内的偏离**，
    //     不是这一族的固有写法。Validate() 锚点④ 把这条对照钉成硬门。
    //
    // ── 覆盖面（泛型安全的调用点普查，分母 = 107479 方法 / 106007 有方法体）──
    //   ⚠ 首次用「按拼串比对」的普查对这两个方法报出 **0 命中**，那是**结构性假 0**：
    //     未绑定泛型参数的 ParameterType.FullName 是 null，目标拼成 "CopyUnsafeListToList(,)"，
    //     而任何调用点的操作数是闭合实例 "CopyUnsafeListToList(List`1[[Verse.CellRect,…]],…)"，
    //     两者永不相等。改用「解析后身份」普查（声明类型全名 + 方法名 + 参数个数）后得到真值：
    
    
    //   ⇒ 缺陷面真实可达，两个消费方（地图生成矩形集 / 星球瓦片查询回迁）都走逐元素倍增扩容。
    //   （正对照：同一次普查里 PawnPath::Initialize 与 PathFinder::EmitPath 均正常命中 ⇒ 模式本身是活的。）
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    //   在两个拷贝重载体运行**之前**把 destination 的 Capacity 抬到 source.Length。
    //   之后原体自己的 Mathf.Max(destination.Count, destination.Capacity) 变成 no-op，
    //   Add 循环全程不再触发倍增扩容。
    //   ⚠ 为什么不用 Unity.Collections 的类型直接写前缀参数：
    //     build-17.rsp 只引用 Assembly-CSharp / RimWorld / **UnityStubs** / Waylith，
    //     而 NativeList<T>/UnsafeList<T>/NativeArray<T> 声明在 **UnityStubs**（编译引用集的重写子集）——
    //     那是**桩类型**，运行期真实参数类型来自真正的 Unity.Collections 程序集，两者 Type 对象不同。
    //     把桩类型写进前缀参数名 ⇒ Harmony 按类型匹配失败 ⇒ **模块永不安装且静态看不出来**
    //     （本工程既有踩坑形态）。故前缀参数一律用 object + 缓存 PropertyInfo。
    //   ⚠ 缓存用单槽「上次命中的类型」记忆：全库只有 3 个闭合实例（CellRect / PlanetTile），
    //     命中失败也只是重新解析一次（良性竞争），不引入锁。
    //
    // ⚠ 本模块**不含**任何时间窗口 / 节奏门 / 计数门 ⇒ R4 天然满足（与任何 tick 节奏常量解耦）。
    //
    // R3（安全阀）：见 ContractDescription。
    [LeanModule("G542", "Native→Managed 拷贝容量按源长度预置", 2, HostGen.V17)]
    public static class G542
    {
        public static ModuleState State;
        public const string ContractId = "G542.D13.4.native2managed-capacity.v1";

        public const string ContractDescription =
            "⚠ 覆盖说明（双向绑定复核订正 · 2026-10-20 补充登记）：本条属观察类（T3）。\n" +
            "  该条断言的是双轨不对称：List→NativeArray 有 UnsafeUtility.MemCpy 快路径，\n" +
            "  而 Native/List→List 只有逐元素 Add 慢路径；本模块消掉的只是慢路径里\n" +
            "  「容量预分配接错长度源」这一个子项（慢路径的 Add 循环自此不再靠 List 内部数组倍增扩容），\n" +
            "  逐元素 Add 这个不对称本体依旧在 ⇒ 该条列出的 13 条路径里绝大多数仍缺\n" +
            "  ⇒ 按「缺一条即部分覆盖」的原则，该条（观察类）仍记为部分覆盖、尚未全部完成，模块号仍填本模块；\n" +
            "     本模块承载的部分另经两轮三人独立复核一致判为【已修复】，⑦ PawnPath::Initialize 经 IL 实读对本条为空集、属独立条目，其主体另行覆盖，不属本条成本。\n" +
            "本模块消除该条列出的成本\n" +
            "Native/Unsafe 容器 → 托管 List 的拷贝把容量预分配接到了 destination.Count 上，\n" +
            "而 destination 刚被 Clear 过 ⇒ Count 恒 0 ⇒ 预分配空转 ⇒ 逐元素 Add 只能靠倍增扩容。\n" +
            "1.7 IL 实读（当前宿主 sha256=2cb3c7a4…c0d9cd9 / 15648256 B，已逐指令复核）\n" +
            "  CopyUnsafeListToList codeSize=62 / 26 条指令：Clear → get_Count(★缺陷) → get_Capacity\n" +
            "    → Mathf::Max → set_Capacity，随后 get_Item + Add 循环；\n" +
            "  CopyArrayToList      codeSize=62 / 26 条指令：逐条同构，同样误用 get_Count；\n" +
            "  CopyNativeListToList codeSize=63 / 26 条指令：正确对照组，取的是 source 的 get_Length。\n" +
            "  ⇒ 同族三个重载里两个偏离 ⇒ 属同族内 bug，不是这一族的固有写法。\n" +
            "覆盖面（泛型安全的「解析后身份」普查，分母 107479 方法 / 106007 有方法体）\n" +
            "  CopyUnsafeListToList 1 处（MapGenUtility::GetClearRects 调用点，T=CellRect）；\n" +
            "  CopyArrayToList 2 处（FastTileFinder::Query 两处调用点，T=PlanetTile）。\n" +
            "改什么：在两个拷贝重载运行前把 destination.Capacity 抬到 source.Length，\n" +
            "  使原体自带的 set_Capacity(Max(0, 容量)) 变成 no-op、Add 循环全程不再倍增。\n" +
            "R2 面（本条涉及 7 条路径）\n" +
            "  ① CopyUnsafeListToList ✔ ② CopyArrayToList ✔（复核中发现的更宽 bug 面）\n" +
            "  ③ CopyNativeListToList —— 断言成本不成立（本就用 source.Length，无长度源误用）\n" +
            "  ④⑤ GetNativeArrayCopy(List<T>) ×2 —— 断言成本不成立（已是 UnsafeUtility::MemCpy 快路径，\n" +
            "     且它是拿来当**正面对照**的那一侧）\n" +
            "  ⑥ CopyUnsafeListToArray —— 断言成本不成立（MemCpy；泛型普查 0 个调用点）\n" +
            "  ⑦ PawnPath::Initialize —— 属独立条目的主体（每条完成路径一次；\n" +
            "     改它要付每路径一次反射，且只在路径长度超过 nodes 初容 128 时才回本），该成本由另一模块另行全覆盖；\n" +
            "     IL 实证：其体内 get_Count 仅用于 curNodeIndex=nodes.Count-1 索引回写、无 set_Capacity，\n" +
            "     对「容量预分配长度源误用」这一成本结构为空集 ⇒ ⑦ 不属本条成本。\n" +
            "  ⇒ 本条经两轮三人独立复核一致判【已修复】（非部分覆盖、非部分承载）。\n" +
            "安全阀\n" +
            "  1. 锚点①：两个目标各恰好 1 个，且必须是**开放泛型方法定义**（IsGenericMethodDefinition）、\n" +
            "     恰收 2 参；第 1 参的泛型定义必须是 List`1，第 2 参按泛型定义**短名**判定\n" +
            "     （UnsafeList`1 / NativeArray`1）——⚠ 绝不引用 UnityStubs 里的桩类型做判据；\n" +
            "  2. 锚点②：两者指令数各恰 26、codeSize 各恰 62（末偏移精确落位）；\n" +
            "  3. 锚点③（★缺陷本体）：两者体内 List::get_Count 各恰 1、set_Capacity 各恰 1、\n" +
            "     get_Capacity 各恰 1、List::Add 各恰 1、Mathf::Max 各恰 1\n" +
            "     —— get_Count 归零即上游已自行修好、本模块前提消失 ⇒ Block 自己；\n" +
            "  4. 锚点④（★同族对照组）：CopyNativeListToList 必须 get_Count 恰 0、get_Length 恰 2、\n" +
            "     指令数 26 —— 它若也开始用 get_Count，说明「同族正确写法」这个前提变了 ⇒ Block；\n" +
            "  5. 锚点⑤：Targets.Length 必须恰为 2；\n" +
            "  6. 运行期：任一异常 ⇒ faults++ + Gate.Block 并**原样放行**（返回 true 让原体照跑）；\n" +
            "     任何解析不到 Length / Capacity 的形态 ⇒ 计 skips 并放行，绝不猜测长度。";

        // ── 目标解析：按「参数形状 + 泛型定义短名」定位，不引用桩类型、不按裸名取重载 ──
        private const string UtilityTypeName = "LudeonTK.NativeArrayUtility";

        private static bool IsListGenericDef(Type t)
        {
            return t != null && t.IsGenericType &&
                   t.GetGenericTypeDefinition() == typeof(List<>);
        }

        private static string GenericDefShortName(Type t)
        {
            try
            {
                if (t == null || !t.IsGenericType) return null;
                return t.GetGenericTypeDefinition().Name;   // 例："UnsafeList`1" / "NativeArray`1"
            }
            catch (Exception e) { Probe.ReportException(Slot, "G542", e); return null; }
        }

        private static MethodBase FindGenericCopy(Type owner, string methodName, string sourceGenericShortName)
        {
            MethodBase found = null;
            int sameName = 0;
            MethodBase[] ms = owner.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                               BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != methodName) continue;
                sameName++;
                if (!ms[i].IsGenericMethodDefinition) continue;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length != 2) continue;
                if (!IsListGenericDef(ps[0].ParameterType)) continue;
                if (GenericDefShortName(ps[1].ParameterType) != sourceGenericShortName) continue;
                found = ms[i];
            }
            if (sameName != 1) return null;          // 名字撞车 ⇒ 宁可返回空数组不安装
            return found;
        }

        public static MethodBase[] Targets()
        {
            Type nau = AccessTools.TypeByName(UtilityTypeName);
            if (nau == null) return new MethodBase[0];
            MethodBase a = FindGenericCopy(nau, "CopyUnsafeListToList", "UnsafeList`1");
            MethodBase b = FindGenericCopy(nau, "CopyArrayToList", "NativeArray`1");
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        
        // 症状：挂载抛 `NotSupportedException: Specified method is not supported.`
        //   栈顶 `MonoMod.Utils.MMReflectionImporter.ImportGenericParameter(Type, IGenericParameterProvider)`。
        // 根因（本机 Harmony 3.0.0.0 实测钉死，三种前缀形态全否决 ⇒ 与补丁写法无关）：
        //   靶 CopyUnsafeListToList<T> / CopyArrayToList<T> 是**开放泛型方法定义**
        //   （IsGenericMethodDefinition=True、ContainsGenericParameters=True）⇒ MonoMod 在导入
        //   靶签名时遇到未绑定泛型参数即抛 NotSupportedException。
        //   实测：同一开放靶分别配 PrefixNoArgs / PrefixOrig(__originalMethod) /
        //   object[] __args，**三者全部 REJECTED NotSupportedException** ⇒ 换参数救不了。
        // 正解（实测 accepted）：挂**闭合实例化**。普查（分母
        
        //     CopyUnsafeListToList<Verse.CellRect>          ×1   ← 与 ContractDescription 普查逐字吻合
        //     CopyArrayToList<RimWorld.Planet.PlanetTile>   ×2   ← 同上
        //   ⇒ 这两个闭合方法的**并集**恰好覆盖 1+2=3 个真实调用点，即原 Targets() 想盖的全部范围，
        //   没有多挂也没有漏挂（本模块原 Targets().Length==2 是「2 个开定义」，不是「2 个调用点」）。
        // ⚠ 泛型实参**写死**这两个值是对的：它们来自 TypeByName 解析（运行期解析，不引入桩类型），
        //   且解析不到就返回空数组 ⇒ 不安装，而不是静默半安装。若将来宿主新增闭合实参，
        //   本模块只覆盖已登记的两个 —— 这是「宁缺毋滥」，不是「全覆盖」。
        private static readonly string[] CopyUnsafeListArgTypes = { "Verse.CellRect" };
        private static readonly string[] CopyArrayToListArgTypes = { "RimWorld.Planet.PlanetTile" };

        private static void AddClosedInstances(List<MethodBase> into, Type owner,
                                               string methodName, string sourceGenericShortName,
                                               string[] argTypeNames)
        {
            MethodBase open = FindGenericCopy(owner, methodName, sourceGenericShortName);
            if (open == null) return;
            MethodInfo om = open as MethodInfo;
            if (om == null || !om.IsGenericMethodDefinition) return;
            for (int i = 0; i < argTypeNames.Length; i++)
            {
                Type arg = AccessTools.TypeByName(argTypeNames[i]);
                if (arg == null) continue;
                try
                {
                    MethodInfo closed = om.MakeGenericMethod(new Type[] { arg });
                    into.Add(closed);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G542", e); /* 闭合失败只跳过这一个，Validate() 会另行计数 */ }
            }
        }

        /// <summary>实际挂载用的靶集合：闭合实例化（见上）。Validate() 另用 Targets() 审核开定义形态。</summary>
        public static MethodBase[] MountTargets()
        {
            Type nau = AccessTools.TypeByName(UtilityTypeName);
            if (nau == null) return new MethodBase[0];
            List<MethodBase> acc = new List<MethodBase>();
            AddClosedInstances(acc, nau, "CopyUnsafeListToList", "UnsafeList`1", CopyUnsafeListArgTypes);
            AddClosedInstances(acc, nau, "CopyArrayToList", "NativeArray`1", CopyArrayToListArgTypes);
            return acc.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return MountTargets(); }

        // ── 长度 / 容量访问器的单槽缓存 ──────────────────────────────────────
        private static Type capSrcType; private static PropertyInfo capSrcLength;
        private static Type capDstType; private static PropertyInfo capDstGet; private static PropertyInfo capDstSet;

        private static bool TryGetLength(object source, out int length)
        {
            length = 0;
            if (source == null) return false;
            Type t = source.GetType();
            if (!ReferenceEquals(t, capSrcType) || capSrcLength == null)
            {
                PropertyInfo pi = t.GetProperty("Length", BindingFlags.Public | BindingFlags.Instance);
                if (pi == null || pi.PropertyType != typeof(int)) { capSrcLength = null; capSrcType = null; return false; }
                capSrcType = t; capSrcLength = pi;
            }
            object v = capSrcLength.GetValue(source, null);
            if (!(v is int)) return false;
            length = (int)v;
            return true;
        }

        private static bool TryGetCapacity(object destination, out int capacity)
        {
            capacity = 0;
            if (destination == null) return false;
            Type t = destination.GetType();
            if (!ReferenceEquals(t, capDstType) || capDstGet == null)
            {
                PropertyInfo p = t.GetProperty("Capacity", BindingFlags.Public | BindingFlags.Instance);
                if (p == null || p.PropertyType != typeof(int) || !p.CanRead || !p.CanWrite)
                { capDstGet = null; capDstType = null; return false; }
                capDstType = t; capDstGet = p; capDstSet = p;
            }
            object v = capDstGet.GetValue(destination, null);
            if (!(v is int)) return false;
            capacity = (int)v;
            return true;
        }

        private static bool TrySetCapacity(object destination, int capacity)
        {
            if (capDstSet == null || destination == null) return false;
            capDstSet.SetValue(destination, capacity, null);
            return true;
        }

        // ── 前缀 ──────────────────────────────────────────────────────────────
        
        //   `__arg0` / `__arg1` **不是 Harmony 约定**。实测：
        //     靶闭合后仍抛 `ArgumentException: No parameter at requested index __arg0 ...
        //     requested System.Object` ⇒ 名字不被识别，Harmony 找不到该注入位。
        //   Harmony 只认 `__instance` / `__original` / `__originalMethod` / `__result` /
        //   `__state` / `__0` / `__1` …。故改为位置绑定 `__0` / `__1`。
        //   实测（R2a）：闭合泛型方法上 `object __0, object __1` **ACCEPTED count=1**。
        //   ⚠ 这里保持 `object` 而**不**写成 List<T>/UnsafeList<T>：桩类型与运行期真实类型不同，
        //     写成具体类型会静默不匹配（本模块注释段已论证）。
        private static void Prefix(object __0, object __1)
        {
            
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                int need;
                if (!TryGetLength(__1, out need)) { if (meter) ModuleProbe.Miss(Slot); skips++; return; }   // 安全阀 6：猜不到就放行
                if (need <= 0) { if (meter) ModuleProbe.Miss(Slot); return; }
                int have;
                if (!TryGetCapacity(__0, out have)) { if (meter) ModuleProbe.Miss(Slot); skips++; return; }
                if (have >= need) { if (meter) ModuleProbe.Miss(Slot); alreadySized++; return; }               // 常见路径：原容量已够，零动作
                if (!TrySetCapacity(__0, need)) { if (meter) ModuleProbe.Miss(Slot); skips++; return; }
                if (meter) ModuleProbe.Hit(Slot);
                resized++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G542.容量预置/" + Gate.Desc(e));
            }
        }

        private static int resized, alreadySized, skips, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(128)，打点见 Prefix（void 容量预置）（Probe.S2SlotsReady 门控）。
        private const int Slot = 127;

        public static void Bind(ModuleState state) { State = state; }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G542要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G542宿主代际=" + Gate.HostGenerationName + "，要求 V17（本模块锚点全部实测自 1.7）";

            Type nau = AccessTools.TypeByName(UtilityTypeName);
            if (nau == null) return "G542锚点①失败：找不到类型 " + UtilityTypeName;

            MethodBase[] t = Targets();
            if (t.Length != 2)
                return "G542锚点①⑤失败：Targets() 解析出 " + t.Length + " 个方法，要求恰好 2" +
                       "（CopyUnsafeListToList/UnsafeList`1 或 CopyArrayToList/NativeArray`1 形态变了）";

            
            //   本模块的靶已从「开放泛型定义」改为「闭合实例化」（见 MountTargets 上方注释：
            //   开放定义在 Harmony 3.0.0.0 上必抛 NotSupportedException）。闭合实参是靠
            //   TypeByName("Verse.CellRect") / ("RimWorld.Planet.PlanetTile") **按名解析**的，
            //   若将来宿主改名/删类型，MountTargets() 会静默返回空数组 ⇒ 模块「装了个零」而不报错。
            //   ⇒ 这条锚点把「静默零挂载」变成显式 Block。
            MethodBase[] mt = MountTargets();
            if (mt.Length == 0)
                return "G542锚点⑥失败：MountTargets() 解析出 0 个闭合实例（泛型实参 Verse.CellRect / " +
                       "RimWorld.Planet.PlanetTile 至少有一个已不可按名解析）⇒ 拒绝安装，避免静默零挂载";
            for (int i = 0; i < mt.Length; i++)
            {
                if (mt[i] == null || mt[i].ContainsGenericParameters)
                    return "G542锚点⑥失败：挂载靶 " + (mt[i] == null ? "<null>" : mt[i].ToString()) +
                           " 仍含未绑定泛型参数（未闭合）⇒ Harmony 必抛 NotSupportedException";
            }

            // 锚点②：指令数 / codeSize
            for (int i = 0; i < t.Length; i++)
            {
                int nIns = S062IlScan.CountInstructions(t[i]);
                if (nIns < 0) return "G542锚点②失败：" + t[i].Name + " 方法体不可读（IL 解码失败）";
                if (nIns != 26)
                    return "G542锚点②失败：" + t[i].Name + " 指令数=" + nIns + "，要求26（★ 成本形态变了）";
                int cs = S062IlScan.CodeSize(t[i]);
                if (cs != 62)
                    return "G542锚点②失败：" + t[i].Name + " codeSize=" + cs + "，要求62";
            }

            // 锚点③：★缺陷本体 —— get_Count 恰 1 / set_Capacity 恰 1 / get_Capacity 恰 1 / Add 恰 1 / Mathf::Max 恰 1
            for (int i = 0; i < t.Length; i++)
            {
                MethodBase m = t[i];
                int nCount = S062IlScan.CountCall(m, "get_Count", "List");
                int nSetCap = S062IlScan.CountCall(m, "set_Capacity", "List");
                int nGetCap = S062IlScan.CountCall(m, "get_Capacity", "List");
                int nAdd = S062IlScan.CountCall(m, "Add", "List");
                int nMax = S062IlScan.CountCall(m, "Max", "Mathf");
                if (nCount < 0 || nSetCap < 0 || nGetCap < 0 || nAdd < 0 || nMax < 0)
                    return "G542锚点③失败：" + m.Name + " 方法体不可读（IL 解码失败）";
                if (nCount != 1)
                    return "G542锚点③失败：" + m.Name + " 体内 List::get_Count 命中数=" + nCount +
                           "，要求1（★ 上游若已改用 source.Length，本模块前提消失 ⇒ 拒绝安装）";
                if (nSetCap != 1 || nGetCap != 1 || nAdd != 1 || nMax != 1)
                    return "G542锚点③失败：" + m.Name + " 体内 set_Capacity=" + nSetCap + " get_Capacity=" +
                           nGetCap + " Add=" + nAdd + " Mathf::Max=" + nMax + "，各要求恰 1（★ 形态变了）";
            }

            // 锚点④：★同族对照组 —— 正确的那个重载必须仍然正确
            MethodBase good = FindGenericCopy(nau, "CopyNativeListToList", "NativeList`1");
            if (good == null)
                return "G542锚点④失败：找不到同族对照组 CopyNativeListToList<T>(List<T>,NativeList<T>)";
            int gCount = S062IlScan.CountCall(good, "get_Count", "List");
            int gLen = S062IlScan.CountCall(good, "get_Length", null);
            int gIns = S062IlScan.CountInstructions(good);
            if (gCount < 0 || gLen < 0 || gIns < 0)
                return "G542锚点④失败：对照组方法体不可读（IL 解码失败）";
            if (gCount != 0 || gLen != 2 || gIns != 26)
                return "G542锚点④失败：对照组 CopyNativeListToList 现状 get_Count=" + gCount +
                       " get_Length=" + gLen + " 指令数=" + gIns +
                       "，要求 0 / 2 / 26（★ 「同族正确写法」这个前提变了 ⇒ 拒绝安装）";

            return null;
        }

        public static void Clear()
        {
            resized = alreadySized = skips = faults = 0;
        }

        public static string Report()
        {
            return "G542 已抬容量=" + resized + "｜原容量已够=" + alreadySized + "｜解析不到长度/容量而放行=" + skips + "｜判据故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G542 已抬容量=" + resized + "｜原容量已够=" + alreadySized +
                   "｜解析不到长度/容量而放行=" + skips + "｜判据故障=" + faults;
        }
    }
}
