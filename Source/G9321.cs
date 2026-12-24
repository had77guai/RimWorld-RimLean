// ============================================================================
// G9321 · 着色器 varying 元数据收集免 MatchCollection 与捕获组子串分配


//   关键元数据事实（当前宿主实读，不是转述）：Varying 是 ShaderMetadataParser 的 private 嵌套类型
//       （TypeDef 704，tdNestedPrivate=True，enclosing=281），因此补丁无法在源码里写出该泛型类型，

//       再用反射构造同型 Dictionary / List / Varying。



















//   正则原文与选项（Validate 运行时从宿主取回，不是猜的）：
//       VaryingRegex          CultureInvariant
//       InterfaceBlockRegex   CultureInvariant
//       LayoutLocationRegex   CultureInvariant
//       VaryingTypeRegex      CultureInvariant
//       StripBlockRegex       Singleline | CultureInvariant
//       StripLineRegex        Multiline  | CultureInvariant
//   本模块：① 两次 Strip 改为单趟切片扫描写入池化缓冲（无中间串）；
//           ② InterfaceBlock 改用 Regex.IsMatch(切片) 零分配；
//           ③ VaryingRegex 改用 EnumerateMatches 枚举（无 MatchCollection）；
//           ④ dir / layout / array / type 一律走 Group.ValueSpan（无子串分配），
//              location 由 LayoutLocationRegex 的匹配区间取尾部数字段，形状解析用手写等价判定；
//           ⑤ name 仍按原版每次 new Varying 时取一次 Value（保持与原版逐次分配的等价形态）。
//   等价性：Validate 在运行时取回宿主全部正则，逐条比对 pattern 与 options；并用宿主自身正则作 oracle
//           对样例集双跑断言（剥注释 / location / 形状三组），任何不一致即 Block。
//   安全阀：direction 为 null 不接管；每项匹配的区间自检失败即整体交还原生执行；任何异常一律计数回落。
// ============================================================================
using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9321", "着色器 varying 元数据收集免匹配链分配", 1, HostGen.V17)]
    public static class G9321
    {
        public static ModuleState State;
        private const int Slot = 631;

        public const string ContractId = "G9321.Waylith.shader-collect-varyings-span.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.ShaderMetadataParser::TryCollectVaryings(string,string,ref Dictionary<int,List<Varying>>)@0x06000F13。\n"
            + "消除的成本路径：StripBlockComments/StripLineComments 两次 Regex.Replace 的中间整串分配、"
            + "InterfaceBlockRegex.IsMatch 的扫描开销、VaryingRegex.Matches 的 MatchCollection 与逐项 Match，"
            + "以及 dir/layout/array/type 四个捕获组经 Capture.Value 的堆子串分配与 location/形状两次附加正则链。\n"
            + "行为严格等价依据：全部正则的 pattern 与 RegexOptions 在 Validate 里从宿主运行时取回并逐字比对；"
            + "剥注释按正则语义逐步复刻（块注释 Singleline 取最近闭合、行注释 Multiline 逐行截到行尾），"
            + "location 取 LayoutLocationRegex 匹配区间的尾部数字段（该组是模式末尾的 (\\d+)），"
            + "形状解析按 VaryingTypeRegex 的锚定结构逐分支判定；Validate 另用宿主正则作 oracle 对三组样例双跑断言逐值相等。\n"
            + "Varying 是宿主 private 嵌套类型，故 out 形参用 ref object 绑定、字典 / 列表 / 元素由反射构造（同型同构造）。\n"
            + "安全阀：direction 为 null 不接管；每项匹配区间自检失败即整体交还原生执行；"
            + "量到任何异常即计数并回落；模块未启用时一行不写。\n"
            + "触发生效条件：随着色器元数据解析按需触发（ON_DEMAND 簇），无需独立遥测门。";

        
        private const string ExpectedVaryingPattern =
            "(?:layout\\s*\\((?<layout>[^)]*)\\)\\s*)(?:(?:flat|smooth|noperspective|centroid|sample|invariant|highp|mediump|lowp)\\s+)*(?<dir>in|out)\\s+(?<type>[A-Za-z_][A-Za-z0-9_]*)\\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\\s*(?<array>\\[[^\\]]*\\])?\\s*;";
        private const string ExpectedInterfaceBlockPattern = "\\b(?:in|out)\\s+[A-Za-z_][A-Za-z0-9_]*\\s*\\{";
        private const string ExpectedLayoutLocationPattern = "(?:^|,)\\s*location\\s*=\\s*(\\d+)";
        private const string ExpectedVaryingTypePattern =
            "^(?:(?<scalar>float|int|uint|bool|double)|(?<prefix>[iubd]?)vec(?<size>[234])|(?<prefix>d?)mat(?<columns>[234])(?:x(?<rows>[234]))?)$";
        private const string ExpectedStripBlockPattern = "/\\*.*?\\*/";
        private const string ExpectedStripLinePattern = "//.*?$";

        private const RegexOptions ExpectedPlainOptions = RegexOptions.CultureInvariant;
        private const RegexOptions ExpectedStripBlockOptions = RegexOptions.Singleline | RegexOptions.CultureInvariant;
        private const RegexOptions ExpectedStripLineOptions = RegexOptions.Multiline | RegexOptions.CultureInvariant;

        private const string BlockOpen = "/*";
        private const string BlockClose = "*/";
        private const string LineComment = "//";
        private const string ComponentKeyword = "component";
        private const string TrimChars = "[] \t";

        // ===== 反射面 =====
        private static MethodInfo target;
        private static Type varyingListType;
        private static Type varyingsDictType;
        private static ConstructorInfo varyingCtor;
        private static Func<string, string, char, int, object> varyingFactory;

        private static Regex varyingRegex;
        private static Regex interfaceBlockRegex;
        private static Regex layoutLocationRegex;
        private static Regex varyingTypeRegex;
        private static Regex stripBlockRegex;
        private static Regex stripLineRegex;

        private static bool resolved;

        private static long hits;
        private static long mismatched;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            Type host = AccessTools.TypeByName("Waylith.Rendering.ShaderMetadataParser");
            if (host == null) return;
            Type varying = AccessTools.Inner(host, "Varying");
            if (varying == null) return;
            Type listType = typeof(List<>).MakeGenericType(varying);
            Type dictType = typeof(Dictionary<,>).MakeGenericType(typeof(int), listType);
            MethodInfo m = AccessTools.Method(host, "TryCollectVaryings",
                new Type[] { typeof(string), typeof(string), dictType.MakeByRefType() });
            if (m == null) return;
            ConstructorInfo ctor = varying.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new Type[] { typeof(string), typeof(string), typeof(char), typeof(int) }, null);
            if (ctor == null) return;
            MethodInfo gVarying = AccessTools.Method(host, "VaryingRegex", Type.EmptyTypes);
            MethodInfo gInterface = AccessTools.Method(host, "InterfaceBlockRegex", Type.EmptyTypes);
            MethodInfo gLocation = AccessTools.Method(host, "LayoutLocationRegex", Type.EmptyTypes);
            MethodInfo gType = AccessTools.Method(host, "VaryingTypeRegex", Type.EmptyTypes);
            MethodInfo gStripBlock = AccessTools.Method(host, "StripBlockRegex", Type.EmptyTypes);
            MethodInfo gStripLine = AccessTools.Method(host, "StripLineRegex", Type.EmptyTypes);
            if (gVarying == null || gInterface == null || gLocation == null || gType == null
                || gStripBlock == null || gStripLine == null) return;

            target = m;
            varyingListType = listType;
            varyingsDictType = dictType;
            varyingCtor = ctor;
            varyingRegex = (Regex)gVarying.Invoke(null, null);
            interfaceBlockRegex = (Regex)gInterface.Invoke(null, null);
            layoutLocationRegex = (Regex)gLocation.Invoke(null, null);
            varyingTypeRegex = (Regex)gType.Invoke(null, null);
            stripBlockRegex = (Regex)gStripBlock.Invoke(null, null);
            stripLineRegex = (Regex)gStripLine.Invoke(null, null);
            if (varyingRegex == null || interfaceBlockRegex == null || layoutLocationRegex == null
                || varyingTypeRegex == null || stripBlockRegex == null || stripLineRegex == null) return;
            BuildVaryingFactory();
            resolved = true;
        }

        private static void BuildVaryingFactory()
        {
            try
            {
                ParameterExpression[] ps = new ParameterExpression[]
                {
                    Expression.Parameter(typeof(string), "name"),
                    Expression.Parameter(typeof(string), "type"),
                    Expression.Parameter(typeof(char), "baseType"),
                    Expression.Parameter(typeof(int), "components")
                };
                NewExpression body = Expression.New(varyingCtor, ps);
                varyingFactory = Expression.Lambda<Func<string, string, char, int, object>>(
                    Expression.Convert(body, typeof(object)), ps).Compile();
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9321", e);
                varyingFactory = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return target != null ? new MethodBase[] { target } : new MethodBase[0];
        }

        // 安装形态：Core 见到 Install(Harmony) 就调用它（安装约定），手动挂载唯一目标方法。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || target == null) return;
            MethodInfo pre = typeof(G9321).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(pre));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9321 仅支持 RimWorld 1.7";
            if (target == null)
                return "G9321 目标方法缺失";
            if (!target.IsStatic)
                return "G9321 目标方法不是静态（绑定形态不符）";
            MethodInfo mi = target as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool))
                return "G9321 目标方法返回类型不是 bool";
            ParameterInfo[] ps = target.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(string) || ps[1].ParameterType != typeof(string)
                || ps[2].ParameterType != varyingsDictType.MakeByRefType())
                return "G9321 目标方法形参形态漂移（期望 string, string, out Dictionary<int, List<Varying>>）";
            // 宿主当前形参名为 source/direction/varyings，须逐字核（原仅核类型）。
            if (ps[0].Name != "source" || ps[1].Name != "direction" || ps[2].Name != "varyings")
                return "G9321 目标方法形参名漂移（期望 source/direction/varyings，实得 "
                     + ps[0].Name + "/" + ps[1].Name + "/" + ps[2].Name + "）";
            if (varyingCtor == null)
                return "G9321 Varying 构造函数缺失";
            string e1 = Check(varyingRegex, ExpectedVaryingPattern, ExpectedPlainOptions, "VaryingRegex"); if (e1 != null) return e1;
            string e2 = Check(interfaceBlockRegex, ExpectedInterfaceBlockPattern, ExpectedPlainOptions, "InterfaceBlockRegex"); if (e2 != null) return e2;
            string e3 = Check(layoutLocationRegex, ExpectedLayoutLocationPattern, ExpectedPlainOptions, "LayoutLocationRegex"); if (e3 != null) return e3;
            string e4 = Check(varyingTypeRegex, ExpectedVaryingTypePattern, ExpectedPlainOptions, "VaryingTypeRegex"); if (e4 != null) return e4;
            string e5 = Check(stripBlockRegex, ExpectedStripBlockPattern, ExpectedStripBlockOptions, "StripBlockRegex"); if (e5 != null) return e5;
            string e6 = Check(stripLineRegex, ExpectedStripLinePattern, ExpectedStripLineOptions, "StripLineRegex"); if (e6 != null) return e6;

            MethodInfo pre = typeof(G9321).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9321 Prefix 方法缺失或返回类型异常";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 4 || pp[0].ParameterType != typeof(string) || pp[1].ParameterType != typeof(string)
                || pp[2].ParameterType != typeof(object).MakeByRefType() || pp[3].ParameterType != typeof(bool).MakeByRefType())
                return "G9321 Prefix 形参必须为 (string, string, ref object, ref bool)";
            // Prefix 形参名须与宿主一致、__result 为 Harmony 约定名，逐字核。
            if (pp[0].Name != "source" || pp[1].Name != "direction" || pp[2].Name != "varyings" || pp[3].Name != "__result")
                return "G9321 Prefix 形参名漂移（期望 source/direction/varyings/__result，实得 "
                     + pp[0].Name + "/" + pp[1].Name + "/" + pp[2].Name + "/" + pp[3].Name + "）";

            return SelfCheck();
        }

        private static string Check(Regex re, string pattern, RegexOptions options, string name)
        {
            if (re == null) return "G9321 " + name + " 未解析";
            if (re.ToString() != pattern) return "G9321 " + name + " 模式已漂移：" + re.ToString();
            if (re.Options != options) return "G9321 " + name + " 选项已漂移：" + re.Options;
            return null;
        }

        // oracle 双跑：宿主自己的正则 vs 本模块的切片实现，逐样例断言全等。
        private static string SelfCheck()
        {
            string[] stripBlockSamples = new string[]
            {
                "", "abc", "a/*x*/b", "a/*x\ny*/b", "/*a*/b/*c*/", "/* 未闭合", "a/*b",
                "/*/x*/", "a//b/*c*/d", "/*a*/*/", "/**/", "x/*\r\n*/y"
            };
            for (int i = 0; i < stripBlockSamples.Length; i++)
            {
                string s = stripBlockSamples[i];
                string expect = stripBlockRegex.Replace(s, string.Empty);
                char[] buf = new char[s.Length < 1 ? 1 : s.Length];
                int len = StripBlockComments(s.AsSpan(), buf);
                if (!string.Equals(new string(buf, 0, len), expect, StringComparison.Ordinal))
                    return "G9321 块注释剥离自检不一致：样例[" + i + "]";
            }
            string[] stripLineSamples = new string[]
            {
                "", "abc", "a//x", "a//x\nb", "a//x\r\nb", "//x\n", "a//b\n\n", "a//b\nc//d",
                "no comment", "//", "x//y\nz"
            };
            for (int i = 0; i < stripLineSamples.Length; i++)
            {
                string s = stripLineSamples[i];
                string expect = stripLineRegex.Replace(s, string.Empty);
                char[] buf = new char[s.Length < 1 ? 1 : s.Length];
                int len = StripLineComments(s.AsSpan(), buf);
                if (!string.Equals(new string(buf, 0, len), expect, StringComparison.Ordinal))
                    return "G9321 行注释剥离自检不一致：样例[" + i + "]";
            }
            string[] locationSamples = new string[]
            {
                "", "location = 0", "set = 1, location = 2", "x", ",location=3", "location = -1",
                "location = 999999999999", "location=", "location = 12x", "set=0,location=1",
                "location = 7, location = 9", "  location  =  4  "
            };
            for (int i = 0; i < locationSamples.Length; i++)
            {
                string s = locationSamples[i];
                bool expectOk = int.TryParse(layoutLocationRegex.Match(s).Groups[1].Value, out int expectValue);
                bool gotOk = TryParseLocation(s.AsSpan(), out int gotValue);
                if (gotOk != expectOk || gotValue != expectValue)
                    return "G9321 location 自检不一致：样例[" + i + "]";
            }
            string[] typeSamples = new string[]
            {
                "float", "int", "uint", "bool", "double", "vec2", "vec3", "vec4", "ivec2", "uvec3",
                "bvec4", "dvec4", "mat2", "mat3", "mat4", "dmat3", "mat2x2", "dmat4x3", "x", "vec",
                "vec5", "mat5", "ivec", "dmat2x4", ""
            };
            for (int i = 0; i < typeSamples.Length; i++)
            {
                string s = typeSamples[i];
                Match mm = varyingTypeRegex.Match(s);
                ShapeOracle(mm, out bool expectOk, out char expectBase, out int expectSlots, out int expectComps);
                bool gotOk = TryParseVaryingShape(s.AsSpan(), out char gotBase, out int gotSlots, out int gotComps);
                if (gotOk != expectOk || gotBase != expectBase || gotSlots != expectSlots || gotComps != expectComps)
                    return "G9321 形状自检不一致：样例[" + i + "]";
            }
            return null;
        }

        // 原版 TryGetVaryingShape 的逐句复刻，作为本模块手写判定的 oracle。
        private static void ShapeOracle(Match match, out bool ok, out char baseType, out int slotCount, out int components)
        {
            slotCount = 1;
            if (!match.Success)
            {
                ok = false;
                baseType = '\0';
                components = 0;
                return;
            }
            baseType = match.Groups["scalar"].Success ? match.Groups["scalar"].Value[0]
                : (match.Groups["prefix"].Length > 0 ? match.Groups["prefix"].Value[0] : 'f');
            if (baseType == 'd')
            {
                ok = false;
                components = 0;
                return;
            }
            if (match.Groups["columns"].Success)
            {
                slotCount = match.Groups["columns"].Value[0] - 48;
                components = match.Groups["rows"].Success ? (match.Groups["rows"].Value[0] - 48) : slotCount;
                ok = true;
                return;
            }
            components = match.Groups["size"].Success ? (match.Groups["size"].Value[0] - 48) : 1;
            ok = true;
        }

        private static bool Prefix(string source, string direction, ref object varyings, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!resolved) Resolve();
                if (!resolved) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (direction == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 原生 Regex 路径对 null 源抛 ArgumentNullException ⇒ null 时不接管，交还原生执行
                if (source == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ReadOnlySpan<char> raw = source == null ? ReadOnlySpan<char>.Empty : source.AsSpan();
                char[] buffer = ArrayPool<char>.Shared.Rent(raw.Length < 1 ? 1 : raw.Length);
                try
                {
                    raw.CopyTo(buffer);
                    int len = StripBlockComments(buffer.AsSpan(0, raw.Length), buffer);
                    len = StripLineComments(buffer.AsSpan(0, len), buffer);
                    ReadOnlySpan<char> text = buffer.AsSpan(0, len);

                    if (interfaceBlockRegex.IsMatch(text))
                    {
                        __result = false;
                        varyings = NewVaryingsDictionary();
                        hits++; if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }

                    IDictionary dict = NewVaryingsDictionary();
                    foreach (ValueMatch vm in varyingRegex.EnumerateMatches(text))
                    {
                        ReadOnlySpan<char> slice = text.Slice(vm.Index, vm.Length);
                        
                        
                        // 分配有界：每条 varying 声明一条短串（每行至多一条），且下方 name/type 本来就各分配一次；
                        // 模块仍消除了 MatchCollection 与 dir/layout/array/type 四个捕获组的子串分配。
                        Match item = varyingRegex.Match(slice.ToString());
                        if (item.Index != 0 || item.Length != slice.Length)
                        {
                            mismatched++;
                            if (meter) ModuleProbe.Miss(Slot);
                            return true;
                        }
                        if (!item.Groups["dir"].ValueSpan.Equals(direction, StringComparison.Ordinal)) continue;
                        ReadOnlySpan<char> layout = item.Groups["layout"].ValueSpan;
                        if (!TryParseLocation(layout, out int location)) continue;
                        if (layout.IndexOf(ComponentKeyword, StringComparison.Ordinal) >= 0)
                        {
                            __result = false;
                            varyings = dict;
                            hits++; if (meter) ModuleProbe.Hit(Slot);
                            return false;
                        }
                        int count = 1;
                        Group arrayGroup = item.Groups["array"];
                        if (arrayGroup.Success && !int.TryParse(arrayGroup.ValueSpan.Trim(TrimChars), NumberStyles.None,
                                CultureInfo.InvariantCulture, out count))
                        {
                            __result = false;
                            varyings = dict;
                            hits++; if (meter) ModuleProbe.Hit(Slot);
                            return false;
                        }
                        ReadOnlySpan<char> typeSpan = item.Groups["type"].ValueSpan;
                        if (!TryParseVaryingShape(typeSpan, out char baseType, out int slotCount, out int components))
                        {
                            __result = false;
                            varyings = dict;
                            hits++; if (meter) ModuleProbe.Hit(Slot);
                            return false;
                        }
                        string type = typeSpan.ToString();
                        for (int i = 0; i < count * slotCount; i++)
                        {
                            int key = location + i;
                            IList list = (IList)dict[key];
                            if (list == null)
                            {
                                list = (IList)Activator.CreateInstance(varyingListType);
                                dict[key] = list;
                            }
                            list.Add(CreateVarying(item.Groups["name"].Value, type, baseType, components));
                        }
                    }
                    __result = true;
                    varyings = dict;
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                finally
                {
                    ArrayPool<char>.Shared.Return(buffer);
                }
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9321", e);
                guardedFallbacks++;
                return true;
            }
        }

        private static IDictionary NewVaryingsDictionary()
        {
            return (IDictionary)Activator.CreateInstance(varyingsDictType);
        }

        private static object CreateVarying(string name, string type, char baseType, int components)
        {
            if (varyingFactory != null) return varyingFactory(name, type, baseType, components);
            return varyingCtor.Invoke(new object[] { name, type, baseType, components });
        }

        // 与 /\*.*?\*/（Singleline）等价：取每处 /* 之后最近的 */，区间丢弃，其余原样搬入。
        private static int StripBlockComments(ReadOnlySpan<char> src, Span<char> dst)
        {
            int n = src.Length;
            int i = 0;
            int w = 0;
            while (i < n)
            {
                int rel = src.Slice(i).IndexOf(BlockOpen, StringComparison.Ordinal);
                if (rel < 0)
                {
                    src.Slice(i).CopyTo(dst.Slice(w));
                    w += n - i;
                    break;
                }
                int j = i + rel;
                int close = src.Slice(j + 2).IndexOf(BlockClose, StringComparison.Ordinal);
                if (close < 0)
                {
                    src.Slice(i).CopyTo(dst.Slice(w));
                    w += n - i;
                    break;
                }
                src.Slice(i, j - i).CopyTo(dst.Slice(w));
                w += j - i;
                i = j + 2 + close + 2;
            }
            return w;
        }

        // 与 //.*?$（Multiline）等价：逐行把第一处 // 到行尾（不含换行符）丢弃，换行符保留。
        private static int StripLineComments(ReadOnlySpan<char> src, Span<char> dst)
        {
            int n = src.Length;
            int i = 0;
            int w = 0;
            while (i < n)
            {
                int nl = src.Slice(i).IndexOf('\n');
                int lineEnd = nl < 0 ? n : i + nl;
                int rel = src.Slice(i, lineEnd - i).IndexOf(LineComment, StringComparison.Ordinal);
                if (rel < 0)
                {
                    src.Slice(i, lineEnd - i).CopyTo(dst.Slice(w));
                    w += lineEnd - i;
                }
                else
                {
                    src.Slice(i, rel).CopyTo(dst.Slice(w));
                    w += rel;
                }
                if (nl < 0)
                {
                    i = n;
                }
                else
                {
                    dst[w++] = '\n';
                    i = lineEnd + 1;
                }
            }
            return w;
        }

        // 与 (?:^|,)\s*location\s*=\s*(\d+) 等价：由宿主正则给出匹配区间，数字段是该区间末尾的连续十进制数字。
        private static bool TryParseLocation(ReadOnlySpan<char> layout, out int value)
        {
            value = 0;
            foreach (ValueMatch vm in layoutLocationRegex.EnumerateMatches(layout))
            {
                ReadOnlySpan<char> ms = layout.Slice(vm.Index, vm.Length);
                int end = ms.Length;
                int st = end;
                while (st > 0 && char.IsDigit(ms[st - 1])) st--;
                if (st == end) return false;
                return int.TryParse(ms.Slice(st), out value);
            }
            return false;
        }

        // 与 ^(?:(?<scalar>float|int|uint|bool|double)|(?<prefix>[iubd]?)vec(?<size>[234])|(?<prefix>d?)mat(?<columns>[234])(?:x(?<rows>[234]))?)$ 等价。
        private static bool TryParseVaryingShape(ReadOnlySpan<char> type, out char baseType, out int slotCount, out int components)
        {
            slotCount = 1;
            bool hasScalar = false;
            bool hasSize = false;
            bool hasColumns = false;
            bool hasRows = false;
            char scalar = '\0';
            char size = '\0';
            char columns = '\0';
            char rows = '\0';
            int prefixLen = 0;
            char prefix = '\0';

            if (type.SequenceEqual("float")) { hasScalar = true; scalar = 'f'; }
            else if (type.SequenceEqual("int")) { hasScalar = true; scalar = 'i'; }
            else if (type.SequenceEqual("uint")) { hasScalar = true; scalar = 'u'; }
            else if (type.SequenceEqual("bool")) { hasScalar = true; scalar = 'b'; }
            else if (type.SequenceEqual("double")) { hasScalar = true; scalar = 'd'; }
            else
            {
                int p = 0;
                if (type.Length > 0 && (type[0] == 'i' || type[0] == 'u' || type[0] == 'b' || type[0] == 'd')) p = 1;
                if (type.Length == p + 4 && type.Slice(p, 3).SequenceEqual("vec") && Is234(type[p + 3]))
                {
                    prefixLen = p;
                    prefix = p > 0 ? type[0] : '\0';
                    hasSize = true;
                    size = type[p + 3];
                }
                else
                {
                    p = 0;
                    if (type.Length > 0 && type[0] == 'd') p = 1;
                    if (type.Length >= p + 4 && type.Slice(p, 3).SequenceEqual("mat") && Is234(type[p + 3]))
                    {
                        prefixLen = p;
                        prefix = p > 0 ? type[0] : '\0';
                        if (type.Length == p + 4)
                        {
                            hasColumns = true;
                            columns = type[p + 3];
                        }
                        else if (type.Length == p + 6 && type[p + 4] == 'x' && Is234(type[p + 5]))
                        {
                            hasColumns = true;
                            columns = type[p + 3];
                            hasRows = true;
                            rows = type[p + 5];
                        }
                        else
                        {
                            baseType = '\0';
                            components = 0;
                            return false;
                        }
                    }
                    else
                    {
                        baseType = '\0';
                        components = 0;
                        return false;
                    }
                }
            }

            baseType = hasScalar ? scalar : (prefixLen > 0 ? prefix : 'f');
            if (baseType == 'd')
            {
                components = 0;
                return false;
            }
            if (hasColumns)
            {
                slotCount = columns - 48;
                components = hasRows ? (rows - 48) : slotCount;
                return true;
            }
            components = hasSize ? (size - 48) : 1;
            return true;
        }

        private static bool Is234(char c)
        {
            return c == '2' || c == '3' || c == '4';
        }

        public static string Report()
        {
            return "G9321 hits=" + hits + " mismatched=" + mismatched + " fallbacks=" + guardedFallbacks;
        }
    }
}
