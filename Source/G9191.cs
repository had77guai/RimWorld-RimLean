using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // ============================================================================
    // S1_P092 · G9191 · Tier 1
    // 目标：Assembly-CSharp::Verse.DirectXmlLoader::DefFromNode(XmlNode, LoadableXmlAsset)
    
    //
    // ⚠️ 更正留痕（就地标注，不删旧结论）：本模块第一版用 Prefix 绑定 XmlNode 形参直接读节点，
    
    //   本工程禁止引用 System.Xml（静态门禁违禁引用清单 + 纪律文件），故正确修法不是加引用，
    //   而是彻底不出现 XML 类型：改为 Transpiler，只在该方法体内把一次被调方法换成等价包装。
    
    //
    
    //   自带 codeSize 自校准：consumed 324 == codeSize 324 MATCH）：
    //   · 静态方法、2 个形参（node / loadingAsset）、fat 方法头、324 字节 / 117 条指令 / max_stack=5。
    //   · 方法体结构（逐段实读）：
    //       node.NodeType != Element                       ⇒ return null     （入口早退，原样保留）
    //       node.Attributes["Abstract"] 值为 "true"         ⇒ return null     （原样保留）
    //       XmlInheritance.GetResolvedNodeFor(node)                           （原样保留）
    
    
    //       type == null || !GenTypes.IsDef(type)           ⇒ Log.ErrorOnce ⇒ return null
    
    
    
    
    //   · 被调三方在当前程序集里均为「有界正面缓存」：GenTypes::GetTypeInAnyAssembly 走 typeCache.TryGetValue、
    //     GenTypes::IsDef 走 isDefCache.TryGetValue、DirectXmlToObject::GetObjectFromXmlMethod 走
    //     objectFromXmlMethods.TryGetValue ⇒ 首次解析昂贵、之后每次都是查表。
    //   ⇒ 包装按名字记住解析结果：同一 Def 名在整次加载里出现远多于一次，命中即省掉一次
    //     结构体键构造 + 宿主字典查表；未命中仍调原方法，结果与原来逐位相同。
    // ============================================================================
    [LeanModule("G9191", "XML Def 节点类型解析结果复用", 1, HostGen.V17)]
    public static class G9191
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(757)，四槽打点见FastLookup（Transpiler 注入的运行时被调体，无 Fallback 分支）（Probe.S2SlotsReady 门控）。
        private const int Slot = 756;

        public const string ContractId = "G9191.VC-RH-XML_DESERIALIZE_ASSET_LOAD.def-from-node-memo.v1";

        public const string ContractDescription =
            "改什么：XML Def 加载期，每读一个 Def 节点都要按节点名做一次类型解析（GenTypes.GetTypeInAnyAssembly），宿主内部虽有缓存，每次仍要构造结构体键并查表。本模块在该方法体内把这一次调用换成带记忆的等价包装，按名字复用解析结果。" + "\n" +
            "好处：同一 Def 名在一次加载里反复出现，命中时省掉结构体键构造与字典查表；首次出现仍走原方法全额成本。" + "\n" +
            "代价与边界：只替换一次调用，其余指令、分支、异常块、错误文本一字不动；包装对空名字或带命名空间实参一律退回原方法；只记忆非空结果，解析失败不缓存，后续仍会重新解析。" + "\n" +
            "安全网：锚点按当前程序集的方法体自校准（被调点计数 + 被调方法签名反射校验 + 包装方法签名栈兼容性校验），任一不符则整个模块不挂载；转译器任何异常都返回原指令列表。";

        private const int MemoCapacity = 8192;

        private static MethodInfo targetMethod;
        private static MethodInfo typeLookup;
        private static MethodInfo fastLookup;
        private static bool resolved;
        private static string targetsFault;
        private static long hits;
        private static long passthroughs;

        [ThreadStatic] private static Dictionary<string, Type> memo;

        private static Dictionary<string, Type> Memo
        {
            get
            {
                Dictionary<string, Type> m = memo;
                if (m == null)
                {
                    m = new Dictionary<string, Type>(StringComparer.Ordinal);
                    memo = m;
                }
                return m;
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            typeLookup = AccessTools.Method(typeof(GenTypes), "GetTypeInAnyAssembly");
            fastLookup = typeof(G9191).GetMethod("FastLookup", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo[] ms = typeof(DirectXmlLoader).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int sameName = 0;
            int exact = 0;
            MethodInfo hit = null;
            for (int i = 0; i < ms.Length; i++)
            {
                MethodInfo m = ms[i];
                if (m.Name != "DefFromNode") continue;
                sameName++;
                // 不按方法名假定单一重载：逐个核形参（XML 类型只按全名比，不引用该程序集）。
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 2) continue;
                if (ps[0].ParameterType.FullName != "System.Xml.XmlNode") continue;
                if (ps[1].ParameterType != typeof(LoadableXmlAsset)) continue;
                hit = m;
                exact++;
            }
            if (exact == 1) targetMethod = hit;
            else targetsFault = "按精确形参签名匹配到 " + exact + " 个 DefFromNode（同名重载共 " + sameName + " 个），要求恰好 1 个";
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        
        // 本类不挂 [HarmonyPatch] 目标特性，避免「有 Patch 方法无目标」的 HarmonyException。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || fastLookup == null) return;
            MethodInfo trans = typeof(G9191).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public);
            if (trans == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(trans));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9191 宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 上验证过";
            if (targetMethod == null)
                return "G9191 目标方法缺失：" + (targetsFault == null ? "Verse.DirectXmlLoader::DefFromNode(XmlNode,LoadableXmlAsset) 解析失败" : targetsFault);
            if (!targetMethod.IsStatic)
                return "G9191 锚点失败：目标方法不是静态的（当前程序集实读 mdStatic=True）";
            if (targetMethod.ReturnType != typeof(Def))
                return "G9191 锚点失败：返回类型非 Verse.Def，实为 " + targetMethod.ReturnType.Name;

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType.FullName != "System.Xml.XmlNode" || ps[1].ParameterType != typeof(LoadableXmlAsset))
                return "G9191 锚点失败：形参签名不符（要求 XmlNode, LoadableXmlAsset）";

            // 被替换的方法：签名决定栈兼容性（参数个数/顺序、返回类型必须一致）。
            if (typeLookup == null)
                return "G9191 锚点失败：GenTypes::GetTypeInAnyAssembly 未解析到";
            ParameterInfo[] look = typeLookup.GetParameters();
            if (look.Length != 2 || look[0].ParameterType != typeof(string))
                return "G9191 锚点失败：GenTypes::GetTypeInAnyAssembly 形参形态不符";
            if (typeLookup.ReturnType != typeof(Type))
                return "G9191 锚点失败：GenTypes::GetTypeInAnyAssembly 返回类型非 System.Type";
            // 栈兼容性：第二个实参必须是引用类型，才能被包装的 object 形参接住（值类型不会自动装箱）。
            if (look[1].ParameterType.IsValueType)
                return "G9191 锚点失败：GetTypeInAnyAssembly 第二个形参是值类型（" + look[1].ParameterType.Name + "），换成 object 形参不是合法 IL";

            if (fastLookup == null)
                return "G9191 锚点失败：包装方法 FastLookup 未解析到";
            ParameterInfo[] mine = fastLookup.GetParameters();
            if (!fastLookup.IsStatic || fastLookup.ReturnType != typeof(Type) || mine.Length != 2
                || mine[0].ParameterType != typeof(string) || mine[1].ParameterType != typeof(object))
                return "G9191 锚点失败：FastLookup 签名须为 static Type FastLookup(string, object)";

            MethodInfo trans = typeof(G9191).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.Public);
            if (trans == null || trans.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9191 Transpiler 方法签名异常";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9191 锚点失败：无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9191 锚点失败：IL 为空";

            Dictionary<string, int> counts;
            string err;
            if (!TryCountCalls(il, targetMethod.Module, out counts, out err))
                return "G9191 IL 解码失败：" + err;

            
            // GetTypeInAnyAssembly 必须恰好 1 处：转译器只换这一处，多于 1 处会漏换或重复换。
            string bad = Expect(counts, "GenTypes::GetTypeInAnyAssembly", 1);
            if (bad == null) bad = Expect(counts, "GenTypes::IsDef", 1);
            if (bad == null) bad = Expect(counts, "XmlInheritance::GetResolvedNodeFor", 1);
            if (bad == null) bad = Expect(counts, "DirectXmlToObject::GetObjectFromXmlMethod", 1);
            if (bad == null) bad = Expect(counts, "Def::ResolveDefNameHash", 1);
            if (bad == null) bad = Expect(counts, "Log::ErrorOnce", 1);
            if (bad == null) bad = Expect(counts, "Log::Error", 1);
            if (bad != null) return bad;

            // 自校准不变式（从方法体本身推导，不是硬编码常量）：
            //   node 与 resolvedNode 各取一次 Attributes ⇒ get_Attributes 为 2；
            //   node.Name 取两次（存 text、传给类型解析）⇒ get_Name 为 2。
            int attrs = Get(counts, "XmlNode::get_Attributes");
            int names = Get(counts, "XmlNode::get_Name");
            if (attrs != 2)
                return "G9191 IL 锚点失败：XmlNode::get_Attributes 调用数=" + attrs + "，要求 2（node 与 resolvedNode 各一次）";
            if (names != 2)
                return "G9191 IL 锚点失败：XmlNode::get_Name 调用数=" + names + "，要求 2（text 与类型解析各一次）";

            return null;
        }

        // 只换操作数、不增删指令：标签、分支目标、异常块、栈深全部原样不动。
        // 被换的调用点两形参出栈、一返回值入栈；包装方法同为两形参一返回值，栈效果逐一相同。
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list = null;
            try
            {
                MethodInfo look = typeLookup;
                MethodInfo fast = fastLookup;
                if (look == null || fast == null) return IL.Copy(instructions);
                // 先在浅副本上数匹配点，定位唯一替换位；任何失败都交还未改深副本，绝不半改写入参。
                var probe = new List<CodeInstruction>(instructions);
                int swapped = 0;
                int swapAt = -1;
                for (int i = 0; i < probe.Count; i++)
                {
                    MethodInfo mi = probe[i].operand as MethodInfo;
                    if (mi == null) continue;
                    // 按元数据记号+模块比对，不依赖反射实例同一性。
                    if (mi.MetadataToken != look.MetadataToken || mi.Module != look.Module) continue;
                    swapped++;
                    swapAt = i;
                }
                if (swapped != 1) return IL.Copy(instructions);
                list = IL.Copy(instructions);
                list[swapAt].operand = fast;
                return list;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9191", e);
                return IL.Copy(instructions);
            }
        }

        // 等价包装：结果只由 typeName 决定（宿主自身也把解析结果永久缓存在 typeCache，本模块是同一假设的复用）。
        // 空名字或带命名空间实参一律退回原方法，不改变任何原有语义；只记忆非空结果。
        private static Type FastLookup(string typeName, object namespaceIfAmbiguous)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (typeName == null || namespaceIfAmbiguous != null)
            {
                if (meter) ModuleProbe.Miss(Slot);
                return SlowLookup(typeName, namespaceIfAmbiguous);
            }
            Dictionary<string, Type> m = Memo;
            Type cached;
            if (m.TryGetValue(typeName, out cached))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cached;
            }
            passthroughs++;
            if (meter) ModuleProbe.Miss(Slot);
            Type t = GenTypes.GetTypeInAnyAssembly(typeName);
            if (t != null)
            {
                if (m.Count >= MemoCapacity) m.Clear();
                m[typeName] = t;
            }
            return t;
        }

        // 只在「带命名空间实参」或「名字为空」时使用：本方法体内唯一的调用点传的是 null，正常永不进入。
        // 反射调用会把异常包成 TargetInvocationException，这里拆回内层异常以保持与原版一致的异常语义。
        private static Type SlowLookup(string typeName, object namespaceIfAmbiguous)
        {
            MethodInfo look = typeLookup;
            if (look == null) return null;
            try
            {
                return look.Invoke(null, new object[] { typeName, namespaceIfAmbiguous }) as Type;
            }
            catch (TargetInvocationException tie)
            {
                if (tie.InnerException != null) throw tie.InnerException;
                throw;
            }
        }

        // ------------------------------------------------------------------
        // IL 结构核验：用运行时权威 OpCodes 表（反射 System.Reflection.Emit.OpCodes）定操作数宽度，
        
        
        // ------------------------------------------------------------------
        private static Dictionary<int, OpCode> opcodeTable;

        private static Dictionary<int, OpCode> OpcodeTable()
        {
            if (opcodeTable != null) return opcodeTable;
            Dictionary<int, OpCode> t = new Dictionary<int, OpCode>(256);
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode op = (OpCode)fs[i].GetValue(null);
                
                t[op.Value & 0xFFFF] = op;
            }
            OpCode probe;
            if (!t.TryGetValue(0x00, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0x28, out probe) || probe.OperandType != OperandType.InlineMethod) return null;
            if (!t.TryGetValue(0x2A, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            if (!t.TryGetValue(0xFE01, out probe) || probe.OperandType != OperandType.InlineNone) return null;
            opcodeTable = t;
            return t;
        }

        private static int OperandSize(int key, OperandType ot)
        {
            // 浮点/长整型常量的操作数宽度按 CIL 约定（ECMA-335 III.4.8）定死，不依赖枚举命名。
            if (key == 0x22) return 4;
            if (key == 0x23) return 8;
            if (key == 0x45) return 8;
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return -2;
            }
        }

        private static bool TryCountCalls(byte[] il, Module module, out Dictionary<string, int> counts, out string err)
        {
            counts = new Dictionary<string, int>(StringComparer.Ordinal);
            err = null;
            Dictionary<int, OpCode> table = OpcodeTable();
            if (table == null) { err = "权威操作码表不可用或未通过自证"; return false; }
            int i = 0;
            while (i < il.Length)
            {
                int key;
                byte b = il[i];
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "指令流在 0xFE 前缀处截断"; return false; }
                    key = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else
                {
                    key = b;
                    i += 1;
                }
                OpCode op;
                if (!table.TryGetValue(key, out op)) { err = "未知操作码 0x" + key.ToString("X"); return false; }
                int nb = OperandSize(key, op.OperandType);
                if (nb == -2) { err = "未知操作数类型 " + op.OperandType; return false; }
                if (nb == -1)
                {
                    if (i + 4 > il.Length) { err = "switch 操作数截断"; return false; }
                    int n = BitConverter.ToInt32(il, i);
                    if (n < 0 || n > 65536) { err = "switch 分支数异常 " + n; return false; }
                    nb = 4 + 4 * n;
                }
                if (i + nb > il.Length) { err = "操作数越界（偏移 " + i + "）"; return false; }
                if (key == 0x28 || key == 0x6F || key == 0x73)
                {
                    int token = BitConverter.ToInt32(il, i);
                    string k;
                    try
                    {
                        MethodBase mb = module.ResolveMethod(token);
                        k = (mb == null || mb.DeclaringType == null) ? "UNRESOLVED" : mb.DeclaringType.Name + "::" + mb.Name;
                    }
                    catch (Exception e) {
                        Probe.ReportException(Slot, "G9191", e);
                        k = "UNRESOLVED";
                    }
                    counts[k] = Get(counts, k) + 1;
                }
                i += nb;
            }
            if (i != il.Length) { err = "解码消耗 " + i + " 字节 != 方法体 " + il.Length + " 字节"; return false; }
            return true;
        }

        private static int Get(Dictionary<string, int> counts, string key)
        {
            int v;
            return counts.TryGetValue(key, out v) ? v : 0;
        }

        private static string Expect(Dictionary<string, int> counts, string key, int want)
        {
            int got = Get(counts, key);
            if (got != want) return "G9191 IL 锚点失败：" + key + " 调用数=" + got + "，要求 " + want;
            return null;
        }

        public static void Clear()
        {
            hits = 0;
            passthroughs = 0;
            if (memo != null) memo.Clear();
        }

        public static string Report()
        {
            return "G9191 memoHits=" + hits + " passthroughs=" + passthroughs;
        }
    }
}
