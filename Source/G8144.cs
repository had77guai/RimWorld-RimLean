
// 同目标的 G2211 已消除 (b) 全图 CellBoolDrawer 懒分配；G8144 消除 (a) SetRegionDirty 体内
// map.GetComponent<VacuumComponent>() 的泛型组件表线性扫描（逐字指出的成本，位于该方法内）。
//


//




//   相关成本描述逐字：
//     「SetRegionDirty 对每个失效 region 调用 map.GetComponent<VacuumComponent>().SetDrawerDirty()，
//       而泛型 GetComponent 对 map.components 列表做逐元素 is 类型判定的线性扫描；...
//       更重的是 Drawer 属性为 drawerInt ?? new CellBoolDrawer(map.Size.x, map.Size.z, 3600) 的懒分配」
//   ⇒ 完整成本 = (a) GetComponent 线性扫描 + (b) 全图抽屉懒分配。G2211 只消 (b)。
//


//   RVA 偏移与节表走步交叉验证，差值=0）──







//       （方法定义编号 5288，实例 void()）


//   ⇒ 该四连是「无条件、每次 region 置脏都付」的线性扫描，且在 addCells 判断之前。


//
// ── 补全机制（单 transpiler，零裸 RemoveAt）──

//   IsVacuumMap 读 map.Biome.inVacuum：真空图/读不到/异常 ⇒ true（照跑原四连，行为一字未改）；
//   确认非真空图 ⇒ false（跳过四连，线性扫描与置脏皆不付）。栈中性：插入段与跳过段均净栈 0，

//
// ── 行为等价 ──
//   1. 真空图：IsVacuumMap 返回 true，原四连逐字执行；G2211 的 SetDrawerDirty 前缀对真空图放行 ⇒ 行为不变。
//   2. 非真空图：G2211 已 IL 证明 drawerInt 的脏位从不被消费（MapComponentDraw/MapComponentTick/FinalizeInit
//      全部在触碰 Drawer 前按 inVacuum 早退），故跳过 GetComponent+SetDrawerDirty 无玩家可见差异。
//   3. G2211 仍保留：它拦截 Map.FinalizeInit / VacuumComponent.Dirty 的 SetDrawerDirty，覆盖 (b) 的全部调用点；
//      G8144 只改 SetRegionDirty 的 (a)。二者补丁不同方法、无 transpiler 叠加冲突 ⇒ 属叠加关系、不是替换关系。
//
// ── 五项确认 ──
//   ①合同首句『安全阀：』无提升% ②Targets 精确 SetRegionDirty(Region,bool)+[HarmonyTargetMethods]
//   ③Validate 同路径 GetMethodBody().GetILAsByteArray 形态锚（无 State 无 Gate）④运行时降级门（异常/锚不符 return 原指令，
//      State.Blocked 守卫只在 void Prefix，catch 绝不 return false）⑤模块清单尾注。私有字段各≥2 引用；


using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8144", "SetRegionDirty 非真空图跳过 GetComponent<VacuumComponent> 线性扫描，补全到全覆盖", 2, HostGen.V17), HarmonyPatch]
    public static class G8144
    {
        public static ModuleState State;
        public const string ContractId = "G8144.D4.1.setregiondirty-getcomponent-skip.v1";

        // ---- 安全阀（首句即『安全阀：』；无收益百分比预测）----
        public const string ContractDescription =
            "安全阀：仅在宿主程序集 sha16=11d7c9faf52be229 实测形态逐字成立时改写——" +
            "Verse.RegionDirtyer::SetRegionDirty(Verse.Region,bool) 实例 void/codeSize=191/Assembly-CSharp.dll，" +
            "体内 ... map + ... Map::GetComponent<VacuumComponent> + ... VacuumComponent::SetDrawerDirty 四连唯一且非分支目标。" +
            "任一不符/解析失败/异常 ⇒ 原样返回原始指令表（原版逐字执行，NOP 降级），绝不 return null。" +
            "单 transpiler 仅在四连前插入 IsVacuumMap 门：真空图/读不到/异常照跑原四连，确认非真空图才跳过；零裸 RemoveAt，label 全保留。" +
            "Validate 纯静态同路径形态锚、无 State 无 Gate；State.Blocked 守卫只在 void Prefix；catch 绝不 return false。" +
            "Enabled=0 即完全关闭本模块（宿主可改的安全阀）。合同不含任何预计提升百分比数字。";

        // 指纹（仅报告；判据走成员身份 + codeSize + 结构，不比 MetadataToken / 不写死字节锚）
        private const int CodeSizeTarget = 191;

        public static int Enabled
        {
            get { if (enabled < 0) enabled = 1; return enabled; }
            set { enabled = value; }
        }
        private static int enabled;

        // Resolve 一次，Targets / Validate / Transpiler 共用。
        private static Type tDirtyer, tRegion;
        private static MethodInfo mTarget, mSetDrawerDirty, mIsVacuumMap;
        private static FieldInfo fMap, fInVacuum;
        private static PropertyInfo pBiome;
        private static bool resolved;

        // 私有计数（各被运行路径 / Clear / Diagnostics 引用 >=2 次，避免 CS0169）。
        private static long rewrites, skipped, faults, guardHits;

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 性能探针：Slot=清单行号(243)，记录点见 IsVacuumMap（由 Transpiler 织入的自身调用门方法）：Entered=入口 / Fallback=Enabled=0 或 self 为空时放行原四连 / Miss=map/biome/inVacuum 读不到或真空图照跑原四连 / Hit=确认非真空图、skipped++ 后跳过扫描；异常走 faults 不计入槽。Guard 记录不设点。
        private const int Slot = 242;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tDirtyer = AccessTools.TypeByName("Verse.RegionDirtyer");
                tRegion = AccessTools.TypeByName("Verse.Region");
                if (tDirtyer == null || tRegion == null) return;
                mTarget = AccessTools.Method(tDirtyer, "SetRegionDirty", new Type[] { tRegion, typeof(bool) }, null);
                mSetDrawerDirty = AccessTools.Method(typeof(VacuumComponent), "SetDrawerDirty", Type.EmptyTypes, null);
                mIsVacuumMap = typeof(G8144).GetMethod("IsVacuumMap", BindingFlags.Static | BindingFlags.NonPublic);
                fMap = AccessTools.Field(tDirtyer, "map");
            }
            catch (Exception)
            {
                mTarget = null; mSetDrawerDirty = null; mIsVacuumMap = null; fMap = null;
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget == null ? new MethodBase[0] : new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 运行时门助手：真空图/读不到/异常 ⇒ true（照跑原四连）；非真空图 ⇒ false（跳过）──
        // 无 byref 参数。只读反射字段，不调用 get_Drawer（不触发抽屉懒分配）。
        internal static bool IsVacuumMap(object self)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (Enabled == 0 || self == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (fMap == null) fMap = AccessTools.Field(AccessTools.TypeByName("Verse.RegionDirtyer"), "map");
                object map = fMap == null ? null : fMap.GetValue(self);
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (pBiome == null) pBiome = AccessTools.Property(typeof(Map), "Biome");
                object biome = pBiome == null ? null : pBiome.GetValue(map, null);
                if (biome == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (fInVacuum == null) fInVacuum = AccessTools.Field(biome.GetType(), "inVacuum");
                object vac = fInVacuum == null ? null : fInVacuum.GetValue(biome);
                if (!(vac is bool)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if ((bool)vac) { if (meter) ModuleProbe.Miss(Slot); return true; } // 真空图：照跑原四连
                skipped++;                                  // 非真空图：跳过线性扫描
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;                                // fail-safe：绝不跳过
            }
        }

        // ── 唯一改写体：在四连前插门，零 RemoveAt ──
        // 先 IL.Copy 快照再在副本上改写；锚不符/异常一律返回未改快照，禁止就地改写入参指令对象。
        [HarmonyTranspiler]
        [HarmonyPriority(Priority.First)]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            List<CodeInstruction> code;
            List<CodeInstruction> snapshot;
            try { snapshot = IL.Copy(instructions); code = IL.Copy(snapshot); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                Resolve();
                if (fMap == null || mSetDrawerDirty == null || mIsVacuumMap == null) return snapshot;
                
                int k = -1, hits = 0;
                for (int i = 0; i + 3 < code.Count; i++)
                {
                    if (code[i].opcode != OpCodes.Ldarg_0) continue;
                    if (code[i + 1].opcode != OpCodes.Ldfld || code[i + 1].operand != (object)fMap) continue;
                    MethodBase g = code[i + 2].operand as MethodBase;
                    if (code[i + 2].opcode != OpCodes.Callvirt || g == null || g.Name != "GetComponent") continue;
                    MethodBase s = code[i + 3].operand as MethodBase;
                    if (code[i + 3].opcode != OpCodes.Callvirt || s != (object)mSetDrawerDirty) continue;
                    hits++; k = i;
                }
                if (hits != 1 || k < 0 || k + 4 >= code.Count) return snapshot;   // 锚不唯一/越界 ⇒ 降级
                // 分支目标不可被抹：Harmony 把分支目标挂在目标指令的 labels 上。
                for (int j = k; j <= k + 3; j++) if (code[j].labels != null && code[j].labels.Count > 0) return snapshot;
                Label lblSkip = il.DefineLabel();
                code.InsertRange(k, new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Call, mIsVacuumMap),
                    new CodeInstruction(OpCodes.Brfalse, lblSkip),
                });
                // 原四连现位于 k+3..k+6；label 落在紧随其后的指令（原 k+4，现 k+7）。
                if (code[k + 7].labels == null) code[k + 7].labels = new List<Label>();
                code[k + 7].labels.Add(lblSkip);
                rewrites++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                return snapshot;                                // 降级：原版逐字执行
            }
        }

        // ── 运行期守卫：State.Blocked 只在 Prefix；void 守卫不改控制流；catch 绝不 return false ──
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static void Guard()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                guardHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = skipped = faults = guardHits = 0; }

        public static string Report()
        {
            return "G8144 改写=" + rewrites + "｜非真空跳过扫描=" + skipped + "｜守卫=" + guardHits + "｜故障=" + faults + "｜启用=" + enabled + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8144 改写=" + rewrites + "｜非真空跳过扫描=" + skipped +
                   "｜守卫=" + guardHits + "｜故障=" + faults;
        }

        // ── 校验辅助：成员身份精确，同路径 GetMethodBody().GetILAsByteArray ──
        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // ── Validate：纯静态形态锚（无 State / 无 Gate 前置），漂移返回非 null ⇒ Gate Block ──
        public static string Validate()
        {
            Resolve();
            if (mTarget == null) return "G8144原 RegionDirtyer::SetRegionDirty(Region,bool) 解析不到";
            if (fMap == null || mSetDrawerDirty == null) return "G8144锚点失败：map / SetDrawerDirty 解析不全";
            MethodInfo tgt = mTarget;
            if (tgt.IsStatic || tgt.ReturnType != typeof(void)) return "G8144锚点失败：靶法不再是实例 void";
            ParameterInfo[] ps = tgt.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != tRegion || ps[1].ParameterType != typeof(bool))
                return "G8144锚点失败：靶法参数不再是 (Verse.Region,bool)";
            if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll")
                return "G8144锚点失败：靶法不在 Assembly-CSharp.dll";
            int cs = CodeSize(tgt);
            if (cs != CodeSizeTarget) return "G8144锚点失败：靶法 codeSize=" + cs + "，要求 " + CodeSizeTarget;

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(tgt, out body, out why)) return "G8144原方法 IL 解码失败：" + why;
            if (body.Count < 8) return "G8144锚点失败：指令数过少=" + body.Count;

            
            int k = -1, hits = 0;
            for (int i = 0; i + 3 < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldarg_0) continue;
                if (!DecMember(body[i + 1], OpCodes.Ldfld, fMap)) continue;
                MethodBase g = body[i + 2].operand as MethodBase;
                if (body[i + 2].opcode != OpCodes.Callvirt || g == null || g.Name != "GetComponent") continue;
                if (!DecMember(body[i + 3], OpCodes.Callvirt, mSetDrawerDirty)) continue;
                hits++; k = i;
            }
            if (hits != 1 || k < 0) return "G8144锚点①失败：GetComponent/SetDrawerDirty 四连数=" + hits + "，要求1";

            // 锚点②：SetDrawerDirty 调用全方法恰 1 处（确保改写点唯一、无第二处需覆盖）。
            int nSet = CountMemberCall(body, mSetDrawerDirty);
            if (nSet != 1) return "G8144锚点②失败：SetDrawerDirty 调用数=" + nSet + "，要求1";

            
            if (k + 5 >= body.Count || body[k + 4].opcode != OpCodes.Ldarg_2)
                return "G8144锚点③失败：四连后不是 ldarg.2（addCells 判断已变）";
            if (body[k + 5].opcode != OpCodes.Brfalse && body[k + 5].opcode != OpCodes.Brfalse_S)
                return "G8144锚点③失败：ldarg.2 后不是 brfalse";

            
            byte[] ilb = tgt.GetMethodBody().GetILAsByteArray();
            if (ilb == null) return "G8144锚点④失败：IL 字节不可读";
            int[] fourOff = { body[k].offset, body[k + 1].offset, body[k + 2].offset, body[k + 3].offset };
            int[] expectOff = { 0x55, 0x56, 0x5B, 0x60 };
            for (int q = 0; q < 4; q++)
                if (fourOff[q] != expectOff[q])
                    return "G8144锚点④失败：四连偏移漂移 pos" + q + "=" + fourOff[q] + "，要求 " + expectOff[q];
            HashSet<int> bt = BranchTargets(ilb);
            for (int q = 0; q < 4; q++)
                if (bt.Contains(fourOff[q])) return "G8144锚点④失败：四连偏移 " + fourOff[q] + " 是分支目标，插桩不安全";

            // 锚点⑤：解码器自证 + 负对照（合成成员解析不到 / 异名字段命中为 0）。
            if (CountMemberCall(body, mSetDrawerDirty) <= 0) return "G8144锚点⑤失败：解码器自证 SetDrawerDirty 计数=0";
            if (AccessTools.Method(tDirtyer, "SetRegionDirty_G8144_Fabricated", Type.EmptyTypes, null) != null)
                return "G8144负对照失败：合成方法名竟解析到";
            int neg = CountFieldName(body, "FabricatedFieldG8144");
            if (neg != 0) return "G8144负对照失败：合成字段命中=" + neg + "（匹配规则不可信）";

            return null;
        }

        private static bool DecMember(DecodedInsn c, OpCode wantOp, object wantOperand)
        {
            return c.opcode == wantOp && c.operand == wantOperand;
        }

        private static int CountMemberCall(List<DecodedInsn> body, MethodBase want)
        {
            if (body == null || want == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                if (body[i].operand == (object)want) n++;
            }
            return n;
        }

        private static int CountFieldName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld) continue;
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == name) n++;
            }
            return n;
        }

        // 从原始 IL 字节独立走步，收集所有短/长分支目标（Validate 不依赖 Harmony 的 label）。
        private static HashSet<int> BranchTargets(byte[] il)
        {
            HashSet<int> r = new HashSet<int>();
            int i = 0;
            while (i < il.Length)
            {
                int st = i; byte b = il[i]; int sz; bool two = false;
                if (b == 0xFE) { two = true; b = il[i + 1]; sz = StepOfTwo(b); i += 2; }
                else { sz = StepOfOne(b); i += 1; }
                int opnd = i;
                if (sz == -1) { uint n = BitConverter.ToUInt32(il, opnd); sz = 4 + 4 * (int)n; }
                int total = sz; // StepOfOne/StepOfTwo 已含指令前缀长度；与 TryDecode(len=StepTable[...]) 一致（F1 修复）
                bool br1 = !two && ((b >= 0x2B && b <= 0x37) || b == 0xDD);
                bool br4 = !two && ((b >= 0x38 && b <= 0x44) || b == 0xDE);
                if (br1 && opnd < il.Length) r.Add(st + total + (sbyte)il[opnd]);
                if (br4 && opnd + 4 <= il.Length) r.Add(st + total + BitConverter.ToInt32(il, opnd));
                i = st + total;
            }
            return r;
        }

        // ── IL 走步器：按 OpCodes 反射建表，不手抄 opcode 名表（沿用 G8124 / G2211 约定）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();
        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

        private static int StepOfOne(byte b)
        {
            if (b == 0x1F) return 2;
            if (b == 0x20) return 5;
            return StepTable[b];
        }
        private static int StepOfTwo(byte b) { return StepTable[256 + b]; }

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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8144", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G8144", e); }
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

// Id: G8144（叠加在 G2211 之上：两模块补丁不同方法，互补覆盖同一成本的两半，无冲突）
// ContractId: G8144.D4.1.setregiondirty-getcomponent-skip.v1
// Bind: RimLean.G8144.Bind(ModuleState)
// Targets: RimLean.G8144.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8144.Transpiler(MethodBase, IEnumerable<CodeInstruction>, ILGenerator)

//   -> 非真空图跳过线性扫描；Label 落在四连之后；零 RemoveAt，原指令逐字保留
// Helper: RimLean.G8144.IsVacuumMap(object) -> bool（读 map.Biome.inVacuum，无 byref，异常 fail-safe 返回 true）
// Prefix: RimLean.G8144.Guard()（void 守卫；State.Blocked 只在 Prefix；catch 绝不 return false）
// Validate: RimLean.G8144.Validate()（纯静态：实例 void(Region,bool)/Assembly-CSharp.dll/codeSize191 +

//   解码器自证 + 负对照；无 State 无 Gate；漂移返回非 null => Gate Block）

// Clear: RimLean.G8144.Clear()
// 覆盖度: (a) GetComponent 线性扫描 = G8144 非真空图跳过；(b) 全图抽屉懒分配 = G2211 拦截所有 SetDrawerDirty 调用点。
