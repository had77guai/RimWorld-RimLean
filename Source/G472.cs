using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**池水位无上界** —— 历史峰值用过的对象（含 List/HashSet 内部数组容量）
    // 全部永久常驻托管堆，巨型事件峰值过后池内存不回落。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddf…4e2da9 / 15468032 B）──
    // Verse.SimplePool`1 全部声明成员只有 3 个：
    //   get_FreeItemsCount() / Get() / Return(T)，三者均 Public, Static。
    //   类内**只有一个字段**：Queue`1 freeItems = Private, Static, **InitOnly**。
    //
    
    
    
    
    
    
    //   Return 直接 Enqueue、无任何裁剪或校验——1.7 逐指令核对。
    //
    
    
    //
    
    
    //     SimplePool 无此步（此点与既有审查记录一致）。本模块**只**补上界，不碰复位语义。
    //
    // ── 机制 ────────────────────────────────────────────────────────────────
    // Harmony **prefix** 于 Verse.SimplePool`1::Return（T 为开泛型 ⇒ 该补丁覆盖 SimplePool<T>
    //   的**全部**闭合实例化，即全部 40+ 处消费点，无需逐点改）：
    //   读取该闭合类型 freeItems 队列的当前 Count；Count >= Cap 时 return false 跳过 Enqueue，
    //   让该对象交由 GC 回收；否则原样放行。
    //   跳过入队的**唯一**可观察差異是「该对象不被池持有」——这正是本条要消除的成本本身；
    //   Enqueue 无其它副作用（4 条指令已逐条列出，除入队外无可观察行为）。
    //
    //   Cap 取 **5000**：与原版调用方自身的最大上限（ToilMaker 的 FreeItemsCount<5000）同值，
    //   对 JobMaker(1000)/ToilMaker(5000) 两条**已存在**的上限路径**零行为差異**（本闸更松，
    //   永不先于原版触发）；只对其余原本**无任何上限**的池首次给出上界。
    //   ⚠ 取值不可调低：Cap 若小于某个池的稳态工作集，会让 Get() 更频繁地走
    //     Activator.CreateInstance 分支，反而**增加**分配 —— 故选不小于任何既有原版上限的值。
    //
    // ── freeItems 引用缓存为什么安全（可证，非假定）──
    //   freeItems 的 FieldInfo.IsInitOnly == true（实测 InitOnly）⇒ 它只在 .cctor 里
    //   赋值一次，此后**永不换引用**。故按闭合泛型类型缓存 Queue 实例是恒等安全的。
    //   且缓存前**显式复查 IsInitOnly**：若将来某版本把它改成非 readonly，缓存即被拒绝
    //   （返回 null ⇒ 放行原版），fail-closed，而不是拿着可能已换掉的引用去数 Count。
    //
    // R1（看路径不看方法名）：成本**完全长在 Return 的方法体内**（无界 Enqueue），
    //   且全部消费点都经由这一个设施入口 ⇒ 改设施即逐条覆盖，无需动任何调用点。
    //
    // R2（逐路径点名）：本模块覆盖 SimplePool 族的无上限面，
    //   **不覆盖** Stack 族的 PawnPathPool/WorldPathPool 与复位责任面 ⇒ 剩余部分不在本模块覆盖范围。
    //
    // R3（安全阀）：见 ContractDescription「安全阀」段。
    //
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**——判据是「freeItems.Count
    //   与 Cap 的比较」，Cap=5000 是常量，与任何 tick/帧节奏常量无关。
    [LeanModule("G472", "SimplePool 池水位上界（弃还转 GC）", 2, HostGen.V17), HarmonyPatch]
    public static class G472
    {
        public static ModuleState State;
        public const string ContractId = "G472.D13.1.simplepool-watermark-cap.v1";

        public const string ContractDescription =
            "本模块消除 SimplePool 无界驻留的成本\n" +
            "SimplePool 无上限无逐出、无界水位致峰值对象永久驻留。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  Verse.SimplePool`1 声明成员仅 3 个（get_FreeItemsCount / Get / Return，均 Public Static），\n" +
            "  类内仅 1 字段：Queue`1 freeItems = Private, Static, **InitOnly**。\n" +
            "  Return(T)  codeSize=12 / **4 条指令**\n" +
            "    IL ldsfld freeItems / IL ldarg.0 / IL callvirt Queue`1::Enqueue(T) / IL ret\n" +
            "  ⇒ 无条件入队、零裁剪、零统计，逐指令坐实的「Return 仅入队不做清理或校验」。\n" +
            "  Get  codeSize=22 / 8 条：TryDequeue，否则 Activator::CreateInstance<T>。\n" +
            "改什么：Harmony prefix 于 Verse.SimplePool`1::Return（开泛型 ⇒ 覆盖全部闭合实例化、\n" +
            "  即全部 40+ 处消费点，无需逐点改）。读该闭合类型 freeItems 的 Count；\n" +
            "  Count >= 5000 时跳过 Enqueue、让该对象交 GC；否则原样放行。\n" +
            "  Enqueue 的 4 条指令里除入队外无任何可观察行为 ⇒ 跳过入队的唯一差異是\n" +
            "  「该对象不再被池持有」，而这正是本条要消除的成本本身。\n" +
            "  Cap=5000 与原版 ToilMaker 的 FreeItemsCount<5000 同值 ⇒ 对已存在的 Job(1000)/Toil(5000)\n" +
            "  两条上限路径零行为差異（本闸更松、永不先于原版触发）；只对其余原本无上限的池首次给出上界。\n" +
            "  ⚠ Cap 不可调低：小于某池稳态工作集会让 Get 更频繁走 CreateInstance，反而增加分配。\n" +
            "freeItems 引用缓存为何安全（可证）：该字段 FieldInfo.IsInitOnly == true ⇒ 只在 .cctor\n" +
            "  赋值一次、此后永不换引用，故按闭合类型缓存 Queue 实例恒等安全；且缓存前**显式复查\n" +
            "  IsInitOnly**，若将来改成非 readonly 即拒绝缓存并放行原版（fail-closed）。\n" +
            "安全阀\n" +
            "  1. 锚点①：Verse.SimplePool`1::Return 解析成功，且 DeclaringType 恰为 Verse.SimplePool`1、\n" +
            "     指令条数恰为 **4**、其中 Queue`1::Enqueue 恰 1 —— 不符即 Block 自己\n" +
            "     （这 4 条无界入队指令正是本模块要盖住的东西，条数一变即语义前提已变）；\n" +
            "  2. 锚点②（**负对照**）：SimplePool`1::Get 内 Queue`1::Enqueue 命中数必须为 **0**\n" +
            "     （Get 只有 TryDequeue/CreateInstance）——证明判据能失败，不是「怎么数都对」；\n" +
            "  3. 锚点③：freeItems 字段必须存在、是 **Queue<单泛型参数>**、且**恰好只有一个**字段\n" +
            "     （若将来池里加了第二个状态位，本模块的「唯一状态」前提失效 ⇒ Block）。\n" +
            "     ⚠ 此处判据必须是「GetGenericTypeDefinition==typeof(Queue<>) 且泛型参数数==1」，\n" +
            "     **不可**写 typeof(Queue<>).IsAssignableFrom(FieldType)：后者在 1.7 真程序集上实测为\n" +
            "     False（含泛型参数的构造类型对开定义不可赋值），且该类型 FullName 实测为 null。\n" +
            "     真程序集验证实测到此错（首版未通过），修正后复跑通过。\n" +
            "  4. __originalMethod 为 null / 非闭合泛型 / 字段读不出 ⇒ 一律 return true 原样放行；\n" +
            "  5. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版行为；\n" +
            "  6. freeItems 非 InitOnly ⇒ 拒绝缓存、返回 null ⇒ 原样放行（fail-closed）；\n" +
            "  7. s_queues 全部读写在锁内（R1 池归还面并发），杜绝并发写坏字典；\n" +
            "  8. ⚠ Validate 里**禁止**对开泛型定义调 freeItems.GetValue(null)——实测抛\n" +
            "     InvalidOperationException(Late bound operations ... ContainsGenericParameters is true)。\n" +
            "     队列实例只在**闭合实例化**上存在；机制自检改为三项开定义上可判定的静态事实。";

        private const int Cap = 5000;

        private static int kept, dropped, faults;
        private const int Slot = 105;
        private static readonly Dictionary<Type, ICollection> s_queues = new Dictionary<Type, ICollection>();
        private static readonly object s_lock = new object();

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // ⚠ 不写 typeof(SimplePool<>)：宿主该类型可见性未实测，用 TypeByName 解析更稳，
            //   且解析不到就返回空数组 ⇒ 本模块不安装（而不是 CS0246 或静默半安装）。
            Type t = AccessTools.TypeByName("Verse.SimplePool`1");
            if (t == null) return new MethodBase[0];
            if (!t.IsGenericType || t.GetGenericArguments().Length != 1) return new MethodBase[0];
            // 按参数类型逐位解析（不得只按名字取重载）
            MethodBase m = AccessTools.Method(t, "Return", new Type[] { t.GetGenericArguments()[0] });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return MountTargets(); }

        
        // 症状：挂载抛 `NotSupportedException: Specified method is not supported.`
        //   栈顶 `MonoMod.Utils.MMReflectionImporter.ImportGenericParameter(Type, IGenericParameterProvider)`。
        // 根因（本机 Harmony 3.0.0.0 实测钉死）：Verse.SimplePool`1::Return(T) 是在**开放泛型类型**
        //   上、且形参就是该类型参数 T ⇒ ContainsGenericParameters=True。MonoMod 导入靶签名时
        //   遇到未绑定泛型参数即抛 NotSupportedException。
        //   实测：同一开放靶分别配 PrefixNoArgs / PrefixOrig(__originalMethod) /
        //   object[] __args，**三者全部 REJECTED NotSupportedException** ⇒ 换补丁签名救不了，
        //   必须换靶。这条覆盖了「是不是 __originalMethod 绑定坏了」的疑问：不是。
        // 正解（实测 accepted）：挂**闭合实例化** SimplePool<T>::Return。
        //   实测：按本宿主真实闭合实参逐个 MakeGenericType + Patch，
        //   **built=13 patched=13 failed=0**；且 Q3b 真调用一次 Return 后
        //   `__originalMethod.DeclaringType` 实测为**闭合**类型
        //   （isGenericTypeDefinition=False、ContainsGenericParameters=False），
        //   freeItems 可直接读到（IsInitOnly=True、Queue`1[闭合T]、count=0）⇒ Prefix 原逻辑无需改。
        // 闭合实参来源：不是猜的，是 IL 操作数普查出来的（分母＝原版全部 SimplePool 消费点；
        
        //   SimplePool`1::Return 读出 4 条指令 = 工程基线）。13 个实参各自都有 Get/Return 引用点，
        //   合计覆盖原版全部 SimplePool 消费面（Job / Toil / RegionProcessorClosestThingReachable
        //   与 10 个容器类型）。
        // ⚠ 实参按**类型名字符串**在运行期解析（TypeByName），不写 typeof —— 宿主类型可见性未实测，
        //   且这样解析不到就跳过该实例、不引入编译期依赖。
        // ⚠ 这一层是「宁缺毋滥」：若将来宿主新增闭合实参，本模块只盖已登记的这些，不会自动扩展；
        //   Validate() 的锚点②（Get 内 Enqueue 命中 0）与锚点① 仍在开放定义上判定，语义未变。
        private static readonly string[] ClosedArgTypeNames =
        {
            "System.Collections.Generic.HashSet`1[Verse.Building]",
            "System.Collections.Generic.HashSet`1[Verse.IntVec3]",
            "System.Collections.Generic.HashSet`1[Verse.Pawn]",
            "System.Collections.Generic.List`1[System.Single]",
            "System.Collections.Generic.List`1[Verse.Gizmo]",
            "System.Collections.Generic.List`1[Verse.Hediff]",
            "System.Collections.Generic.List`1[Verse.IntVec3]",
            "System.Collections.Generic.List`1[Verse.Pawn]",
            "System.Collections.Generic.List`1[Verse.Sound.Sustainer]",
            "System.Collections.Generic.List`1[Verse.Thing]",
            "Verse.AI.Job",
            "Verse.AI.Toil",
            "Verse.RegionProcessorClosestThingReachable",
        };

        /// <summary>挂载用的靶：SimplePool&lt;T&gt;::Return 的闭合实例化集合（见上方注释）。</summary>
        public static MethodBase[] MountTargets()
        {
            Type open = AccessTools.TypeByName("Verse.SimplePool`1");
            if (open == null || !open.IsGenericTypeDefinition) return new MethodBase[0];
            List<MethodBase> acc = new List<MethodBase>();
            for (int i = 0; i < ClosedArgTypeNames.Length; i++)
            {
                string spec = ClosedArgTypeNames[i];
                Type arg = ResolveClosedArg(spec);
                if (arg == null) continue;                       // 解析不到只跳过这一个（Validate 另行报）
                Type closed;
                try { closed = open.MakeGenericType(new Type[] { arg }); }
                catch (Exception e) { Probe.ReportException(Slot, "G472", e); continue; }
                MethodInfo mi = null;
                try
                {
                    mi = closed.GetMethod("Return", BindingFlags.Public | BindingFlags.NonPublic |
                                                    BindingFlags.Static | BindingFlags.Instance |
                                                    BindingFlags.DeclaredOnly);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G472", e); continue; }
                if (mi != null) acc.Add(mi);
            }
            return acc.ToArray();
        }

        /// <summary>解析闭合实参类型名：先整体按名解析（含构造类型），失败则拆成「外层`n[内层]」自行闭合。</summary>
        private static Type ResolveClosedArg(string spec)
        {
            Type t = null;
            try { t = AccessTools.TypeByName(spec); } catch (Exception e) { Probe.ReportException(Slot, "G472", e); }
            if (t != null) return t;
            int lb = spec.IndexOf('[');
            if (lb <= 0 || !spec.EndsWith("]")) return null;
            string outerName = spec.Substring(0, lb);
            string innerName = spec.Substring(lb + 1, spec.Length - lb - 2);
            Type outer = null, inner = null;
            try { outer = AccessTools.TypeByName(outerName); } catch (Exception e) { Probe.ReportException(Slot, "G472", e); }
            try { inner = AccessTools.TypeByName(innerName); } catch (Exception e) { Probe.ReportException(Slot, "G472", e); }
            if (outer == null || inner == null) return null;
            try { return outer.MakeGenericType(new Type[] { inner }); }
            catch (Exception e) { Probe.ReportException(Slot, "G472", e); return null; }
        }

        // ── 补丁点：prefix（主动跳过入队 ⇒ 非 Passive，预期如此）──────────────
        private static bool Prefix(MethodBase __originalMethod)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }      // 降级门：原样放行
            try
            {
                if (__originalMethod == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Type closed = __originalMethod.DeclaringType;   // = SimplePool<闭合T>
                if (closed == null || !closed.IsGenericType) { faults++; if (meter) ModuleProbe.Miss(Slot); return true; }
                ICollection q = QueueOf(closed);
                if (q == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return true; }        // 安全阀 4/6
                if (q.Count >= Cap) { dropped++; if (meter) ModuleProbe.Hit(Slot); return false; } // 闸：水位封顶，弃还交 GC
                kept++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G472.SimplePool水位闸/" + Gate.Desc(e));
                return true;                                     // 安全阀 5：原样放行
            }
        }

        /// <summary>取该闭合泛型 SimplePool&lt;T&gt; 的 freeItems 队列（只读 Count 用）。
        /// 仅在字段为 InitOnly 时缓存引用 —— readonly 静态字段只在 .cctor 赋值一次，
        /// 身份恒定，缓存安全；若将来改为非 readonly 则拒绝缓存（安全阀 6）。</summary>
        private static ICollection QueueOf(Type closed)
        {
            lock (s_lock)
            {
                ICollection q;
                if (s_queues.TryGetValue(closed, out q)) return q;
                FieldInfo f = closed.GetField("freeItems", BindingFlags.NonPublic | BindingFlags.Static);
                if (f == null || !f.IsInitOnly) return null;
                if (!IsQueueOfOne(f.FieldType)) return null;
                object v = f.GetValue(null);
                q = v as ICollection;
                if (q == null) return null;
                s_queues[closed] = q;
                return q;
            }
        }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ──────────────────
        private const int ExpectedInstr = 4;

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G472要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G472宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            Type sp = AccessTools.TypeByName("Verse.SimplePool`1");
            if (sp == null) return "G472原 Verse.SimplePool`1 缺失（补丁靶类型不存在）";

            // 锚点③：池内**恰好只有一个**字段，且它就是 freeItems。
            FieldInfo[] fs = sp.GetFields(BindingFlags.NonPublic | BindingFlags.Public |
                                          BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (fs.Length != 1)
                return "G472锚点③失败：SimplePool`1 声明字段数=" + fs.Length +
                       "，要求恰好 1（池内状态位数量变了，本模块的「唯一状态」前提失效）";
            FieldInfo freeItems = fs[0];
            if (freeItems.Name != "freeItems")
                return "G472锚点③失败：唯一字段名为 " + freeItems.Name + "，要求 freeItems";
            if (!freeItems.IsInitOnly)
                return "G472锚点③失败：freeItems 非 InitOnly（不再是 readonly）⇒ 引用缓存不安全，拒绝安装";
            if (!IsQueueOfOne(freeItems.FieldType))
                return "G472锚点③失败：freeItems 字段类型为 " + TypeLabel(freeItems.FieldType) +
                       "，要求 Queue<单泛型参数>";

            
            //   本模块挂的是 SimplePool<T>::Return 的闭合实例化（见 MountTargets 上方注释：
            //   开放定义在 Harmony 3.0.0.0 上必抛 NotSupportedException）。
            //   闭合实参按**类型名字符串**运行期解析，若宿主改名 ⇒ MakeGenericType 跳过 ⇒
            //   MountTargets() 静默变小甚至为 0 ⇒ 模块「装了个零」却不报错。
            //   ⇒ 这条锚点把静默零挂载变成显式 Block。
            MethodBase[] mt = MountTargets();
            if (mt.Length == 0)
                return "G472锚点④失败：MountTargets() 解析出 0 个闭合实例（" + ClosedArgTypeNames.Length +
                       " 个已登记泛型实参全部不可按名解析）⇒ 拒绝安装，避免静默零挂载";
            for (int i = 0; i < mt.Length; i++)
            {
                if (mt[i] == null || mt[i].ContainsGenericParameters)
                    return "G472锚点④失败：挂载靶 " + (mt[i] == null ? "<null>" : mt[i].ToString()) +
                           " 仍含未绑定泛型参数（未闭合）⇒ Harmony 必抛 NotSupportedException";
            }

            
            MethodBase ret = AccessTools.Method(sp, "Return", new Type[] { sp.GetGenericArguments()[0] });
            if (ret == null) return "G472原 Verse.SimplePool`1::Return(T) 缺失（补丁靶不存在）";
            if (ret.DeclaringType == null || ret.DeclaringType.FullName != sp.FullName)
                return "G472负对照：Return 解析到了非预期的宿主类型 " +
                       (ret.DeclaringType == null ? "<null>" : ret.DeclaringType.FullName);
            List<G240.Ins> body; string why;
            if (!TryDecode(ret, out body, out why)) return "G472原Return IL 解码失败：" + why;
            if (body.Count != ExpectedInstr)
                return "G472锚点①：SimplePool`1::Return 指令条数=" + body.Count + "，要求" + ExpectedInstr +
                       "（1.7 实测 4；不符说明方法体已变——要么原版已加上界、要么换了实现，须重新取证）";
            int nEnq = CountGenericCall(body, "Enqueue", typeof(Queue<>), OpCodes.Callvirt) +
                       CountGenericCall(body, "Enqueue", typeof(Queue<>), OpCodes.Call);
            if (nEnq != 1)
                return "G472锚点①：Return 内 Queue`1::Enqueue 命中数=" + nEnq +
                       "，要求1（被替换的那次无界入队必须唯一存在）";

            // 锚点②（负对照）：Get 里必须**没有** Enqueue —— 证明判据能失败。
            MethodBase get = AccessTools.Method(sp, "Get", Type.EmptyTypes);
            if (get == null) return "G472锚点②失败：SimplePool`1::Get 缺失（无法取负对照）";
            List<G240.Ins> gb; string why2;
            if (!TryDecode(get, out gb, out why2)) return "G472锚点② Get IL 解码失败：" + why2;
            int nEnqGet = CountGenericCall(gb, "Enqueue", typeof(Queue<>), OpCodes.Callvirt) +
                          CountGenericCall(gb, "Enqueue", typeof(Queue<>), OpCodes.Call);
            if (nEnqGet != 0)
                return "G472负对照失败：SimplePool`1::Get 内 Queue`1::Enqueue 命中数=" + nEnqGet +
                       "，要求0（判据若对 Get 也命中，说明它在瞎数）";

            // ★机制可生效性：⚠ 这里**不能**对开泛型定义调 freeItems.GetValue(null) ——
            //   第⑤道真程序集验证实测抛 InvalidOperationException:
            //   "Late bound operations cannot be performed on fields with types for which
            //    Type.ContainsGenericParameters is true."
            //   （freeItems 的类型 Queue<T> 含泛型参数 ⇒ 在 Verse.SimplePool`1 这个**开定义**上不可取值；
            //     队列实例只在**闭合实例化** SimplePool<Job> 等上、其 .cctor 跑过之后才存在。）
            //   ⇒ 改为在开定义上可判定的三项静态事实自检：
            if (!freeItems.IsStatic)
                return "G472机制自检：freeItems 非 static 字段，Prefix 取不到全局队列";
            // Prefix 侧 QueueOf() 走 "v as ICollection" 分支，Count 是 O(1) 属性读、不反射。
            // 这里在**开定义**上验证该假设（typeof(Queue<>) 本身可实例化，故此判断合法）。
            if (!typeof(ICollection).IsAssignableFrom(typeof(Queue<>)))
                return "G472机制自检：Queue<T> 未实现非泛型 System.Collections.ICollection，"
                     + "Prefix 的 \"v as ICollection\" 恒为 null ⇒ 闸门会静默永不生效";
            if (!IsQueueOfOne(freeItems.FieldType))
                return "G472机制自检：freeItems 字段类型不是 Queue<单泛型参数>（应为 "
                     + TypeLabel(freeItems.FieldType) + "）";
            return null;
        }

        public static void Clear()
        {
            kept = dropped = faults = 0;
            lock (s_lock) { s_queues.Clear(); }
        }

        public static string Diagnostics()
        {
            return "G472 入池放行=" + kept + "｜水位封顶弃还=" + dropped +
                "｜判据故障=" + faults + "｜Cap=" + Cap +
                "｜已解析闭合池类型数=" + s_queues.Count + "｜Return 指令条数指纹=" + ExpectedInstr;
        }

        public static string Report()
        {
            return "G472 入池放行=" + kept + "｜水位封顶弃还=" + dropped + "｜判据故障=" + faults + "｜已解析闭合池类型数=" + s_queues.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        /// <summary>★真程序集验证抓出的判据修正（2026-10-15 实测）。
        /// freeItems 的 FieldType 是「构造过的 Queue&lt;T&gt;」，T 是 SimplePool`1 的泛型参数。
        /// 对这种含泛型参数的构造类型：typeof(Queue&lt;&gt;).IsAssignableFrom(FieldType) 实测为 **False**，
        /// 且 FieldType.FullName 实测为 **null**（故旧报错里类型名印出来是空的）。
        /// 若沿用旧判据：Validate 恒 blocked，而 QueueOf 里同一判断会让 Prefix 恒 return true
        /// ⇒ 模块**静默永不生效**。正确判据只能是「泛型类型定义相等 + 泛型参数数 == 1」。</summary>
        private static bool IsQueueOfOne(Type t)
        {
            if (t == null || !t.IsGenericType || t.IsGenericTypeDefinition) return false;
            if (t.GetGenericTypeDefinition() != typeof(Queue<>)) return false;
            return t.GetGenericArguments().Length == 1;
        }

        /// <summary>类型标签：含泛型参数的构造类型 FullName 为 null，故退回「泛型类型定义名[实参个数]」。</summary>
        private static string TypeLabel(Type t)
        {
            if (t == null) return "<null>";
            if (!string.IsNullOrEmpty(t.FullName)) return t.FullName;
            if (t.IsGenericType)
                return t.GetGenericTypeDefinition().FullName + "[" + t.GetGenericArguments().Length + " 个类型参数, FullName=null]";
            return t.Name + "(FullName=null)";
        }

        
        /// <summary>按名字与泛型类型定义比对被调者，不用程序集限定名**（跨程序集 MemberRef/MethodDef 恒不等；泛型实参的
        /// assembly-qualified 串在构造类型上也极易不等）。</summary>
        private static int CountGenericCall(List<G240.Ins> body, string name, Type genericDef, OpCode kind)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != kind) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != name || got.DeclaringType == null) continue;
                if (!got.DeclaringType.IsGenericType) continue;
                if (got.DeclaringType.GetGenericTypeDefinition() != genericDef) continue;
                n++;
            }
            return n;
        }

        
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
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5; t[0x1F] = 2; t[0x22] = 5; t[0x23] = 9;
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<G240.Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G472", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G472", e); }
            List<G240.Ins> list = new List<G240.Ins>();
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
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                G240.Ins ci = new G240.Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                OperandType ot = standaloneLdc
                    ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G472", e); err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G472", e); err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { Probe.ReportException(Slot, "G472", e); err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }
    }
}
