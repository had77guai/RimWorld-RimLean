using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9186 · Dialog_InfoCard+Hyperlink::get_Label 的分支标签缓存
    //
    
    
    
    //
    
    
    
    //   方法体依次调用 get_IsHidden、DefaultInterpolatedStringHandler..ctor、
    
    //   Entity::get_Label、RoyalTitleDef::GetLabelCapForBothGenders、
    //   Faction::get_Name、get_HasGeneOwnerThing、TaggedString::op_Implicit。
    //   分支次序（IL 逐条实读）：IsHidden 时返回插值串（首字符为左括号，
    //   中间为 NotYetDiscovered 的译文，末字符为右括号）；否则 worldObject 非空
    
    //   其余走 def.label，两者同为 Def.label 字段）返回 def.label；否则 thing
    //   非空且非基因拥有者返回 thing.Label；否则依次 titleDef / quest / ideo /
    //   researchProject / faction 各自的标签；否则 HasGeneOwnerThing 时返回
    //   InspectGenes 的译文；全空返回 null。
    //   get_IsHidden（65B）：thing 非空时问 HiddenItemsManager.Hidden(thing.def)，
    //   否则 def 为 ThingDef 时问 Hidden(def)，否则 false。可见性管理器状态不
    //   属于 Hyperlink 字段，故快照必须每次现算 IsHidden（走宿主自己的 getter）。
    
    //   defaultLanguage，DevMode 时返回 PseudoTranslated 形式，故译文分支的
    //   快照必须含 activeLanguage、defaultLanguage 两引用与 DevMode 值。
    
    //   titleDef / faction / quest / ideo / researchProject / selectedStatIndex /
    //   thingIsGeneOwner，均为 public 实例字段；Label 不读 selectedStatIndex。
    //
    // 机制（Prefix 查快照 + Postfix 存原生结果）：
    
    //   Prefix 现算的快照一起存入 ConditionalWeakTable<object, CachedLabel>。
    
    //   （CS0452），装箱后每次调用又是新对象、身份键永不命中，故不能绑实例。
    //   弱表键改取快照内的引用字段作锚点（thing / worldObject / quest /
    
    //   瞬态对象优先，锚点先回收可一并释放条目里持有的其余引用，不长期钉住）。
    //   锚点只是分桶键：命中后必须 SameSnapshot 逐字段全等才复用，任一字段
    //   不同即未命中并由 Postfix 覆盖该锚点条目，故多条超链接共用同一锚点
    //   （如同一 def）只会互相覆盖、绝不返回陈旧串。条目数不超过存活锚点对象
    //   数，弱键随锚点回收消散，不无界增长、不延长宿主对象寿命；后续调用快照
    //   全同才直接返回缓存串并跳过原体。快照 = IsHidden 现值 + 全部候选引用 + thingIsGeneOwner
    //   + activeLanguage / defaultLanguage 引用 + DevMode + 所选分支实际读取的
    //   标签文本字段（def.label、quest.name、ideo.name、researchProject.label、
    //   titleDef 的 label 与 labelFemale、faction 的 name 与其 def.label），
    //   任一变化即未命中、交原生重算。
    //
    
    
    //   IL 显示 worldObject 与 thing 两分支是虚调用：WorldObject::get_Label
    //   基实现读 def.label，但 Caravan / Settlement 各有 override，读各自可变
    //   内部状态；Entity::get_Label 为抽象，Thing 的 override 读 stackCount 与
    //   LabelNoCount（Pawn 等再 override，后者随 pawn 状态变化）。这两分支的
    //   输出无法用 Hyperlink 快照完整刻画，按引用缓存会陈旧，故本模块对这两
    //   分支旁路（Prefix 现算分支后直接交原生，Postfix 不存），只省掉其原有
    //   一次虚调用中可省的部分——实际上不省，但保证严格等价。被缓存的正是
    
    //   Translate，以及 InspectGenes 分支的 Translate；其余可缓存分支为字段
    //   直读或 LabelCap 纯函数（LabelCap 只读 label 与其确定性缓存字段
    //   cachedLabelCap，后者是 label 的确定函数，含 label 字段即完整）。
    //   Faction::get_Name 读 name 字段，HasName 为假时读 def 的 LabelCap，
    //   故 faction 分支快照含 name 文本、def 引用与其 label 文本。
    //
    
    // 旁路分支、模块未开、任何异常一律交原生（return true）。不写任何宿主
    
    //   持有风险。Validate 以现算 token 出现次数自校准（IsHidden 至少 1 处、
    
    //   codeSize 常量。
    // =====================================================================
    [LeanModule("G9186", "信息卡链接标签按引用与语言缓存", 2, HostGen.V17), HarmonyPatch]
    public static class G9186
    {
        public static ModuleState State;
        // ★ RimLean 性能探针：Slot=模块清单行号（674）；计数点见本模块补丁决策方法（Entered=守卫前入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 671;

        public const string ContractId = "G9186.VC-RH-UI_TRANSLATE_DIALOG_STRING_BUILD.hyperlink-label.v1";

        public const string ContractDescription =
            "消除 Dialog_InfoCard+Hyperlink::get_Label（ExactKey Assembly-CSharp::Verse.Dialog_InfoCard+Hyperlink::get_Label@0x06010518）"
            + "在超链接绘制与选项构造时的重复求值：IsHidden 分支每次构造插值处理器并调用 Translate，其余多个分支重复直读引用与标签字段。\n"
            + "改什么：Prefix 按（IsHidden 现值、全部候选引用、thingIsGeneOwner、当前语言与默认语言引用、DevMode、所选分支标签文本）现算快照查 ConditionalWeakTable<object, CachedLabel>（Hyperlink 为值类型不能作弱表键，弱表键取快照内首个非空引用字段作锚点分桶），"
            + "命中且快照逐字段全等才返回原生先前产出的同一不可变字符串并跳过原体；未命中时交原生执行，Postfix 把原生结果与快照存入弱表锚点条目（不一致由下次 Postfix 覆盖）。\n"
            + "为什么等价：被缓存分支的输出是快照各字段的纯函数（IsHidden 走宿主 getter 现算，覆盖可见性管理器的状态变化；"
            + "译文分支的快照含 activeLanguage、defaultLanguage 与 DevMode，与 Translator 实现一致；字段分支的快照含实际标签文本，字段被改即失效）。\n"
            + "分叉：worldObject 与 thing 两分支为虚 getter（Caravan/Settlement 与 Thing.LabelNoCount 的输出随内部状态变化），"
            + "无法用 Hyperlink 快照完整刻画，故旁路交原生、不缓存，保证不陈旧；核心成本（IsHidden 插值 + 两处 Translate）全在被缓存面内。\n"
            + "安全阀：Prefix/Postfix 全程 try/catch，异常、模块未开、成员缺失一律回落原生；弱表弱键随锚点对象回收、条目数不超过存活锚点数；不写宿主字段、不入存档。";

        private static MethodInfo targetMethod;
        private static MethodInfo isHiddenGetter;
        private static MethodInfo hasGeneGetter;
        private static MethodInfo translateMethod;
        private static MethodInfo worldLabelGetter;
        private static MethodInfo entityLabelGetter;
        private static MethodInfo titleCapMethod;
        private static MethodInfo factionNameGetter;
        private static FieldInfo factionNameField;
        private static FieldInfo factionDefField;
        private static ConditionalWeakTable<object, CachedLabel> cache;
        private static bool resolved;
        private static string resolveError;

        private static long entries;
        private static long hits;
        private static long misses;
        private static long bypassVirtual;
        private static long stores;
        private static long guardedFallbacks;

        private sealed class CachedLabel
        {
            public Snapshot Key;
            public string Value;
        }

        private sealed class Snapshot
        {
            public bool Valid;
            public bool Cacheable;
            public int Branch;
            public bool IsHiddenVal;
            public bool DevModeVal;
            public bool GeneOwnerVal;
            public object ActiveLang;
            public object DefaultLang;
            public object ThingRef;
            public object StuffRef;
            public object DefRef;
            public object WorldRef;
            public object TitleRef;
            public object FactionRef;
            public object FactionDefRef;
            public object QuestRef;
            public object IdeoRef;
            public object ResearchRef;
            public object Anchor;
            public string Text1;
            public string Text2;
        }

        // 分支编号：1 Hidden / 2 WorldObject(旁路) / 3 DefLabel / 4 ThingLabel(旁路)
        
        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                cache = new ConditionalWeakTable<object, CachedLabel>();
                Type host = typeof(Dialog_InfoCard.Hyperlink);
                targetMethod = AccessTools.PropertyGetter(host, "Label");
                isHiddenGetter = AccessTools.PropertyGetter(host, "IsHidden");
                hasGeneGetter = AccessTools.PropertyGetter(host, "HasGeneOwnerThing");
                translateMethod = AccessTools.Method(typeof(Translator), "Translate", new Type[] { typeof(string) });
                worldLabelGetter = AccessTools.PropertyGetter(typeof(WorldObject), "Label");
                entityLabelGetter = AccessTools.PropertyGetter(typeof(Entity), "Label");
                titleCapMethod = AccessTools.Method(typeof(RoyalTitleDef), "GetLabelCapForBothGenders", Type.EmptyTypes);
                factionNameGetter = AccessTools.PropertyGetter(typeof(Faction), "Name");
                factionNameField = AccessTools.Field(typeof(Faction), "name");
                factionDefField = AccessTools.Field(typeof(Faction), "def");
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：同时给出 Install 手动挂载与方法级 HarmonyPatch 目标特性，
        // 两条安装路（Install 优先 / 类处理器回退）挂同一靶同一方法对。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9186).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9186).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9186 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9186 目标方法缺失：Dialog_InfoCard+Hyperlink::get_Label" + (resolveError != null ? "（" + resolveError + "）" : "");
            if (targetMethod.IsStatic) return "G9186 目标方法极性异常：应为实例 getter";
            if (targetMethod.Name != "get_Label") return "G9186 目标方法名异常：" + targetMethod.Name;
            if (targetMethod.GetParameters().Length != 0) return "G9186 目标方法参数异常：应为零参";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(string)) return "G9186 目标方法返回类型异常：应为 string";
            if (mi.DeclaringType != typeof(Dialog_InfoCard.Hyperlink)) return "G9186 目标方法 declaring type 异常";

            if (!GetterShape(isHiddenGetter, typeof(bool))) return "G9186 IsHidden getter 缺失或形态异常";
            if (!GetterShape(hasGeneGetter, typeof(bool))) return "G9186 HasGeneOwnerThing getter 缺失或形态异常";
            if (!GetterShape(worldLabelGetter, typeof(string))) return "G9186 WorldObject.Label getter 缺失或形态异常";
            if (!GetterShape(entityLabelGetter, typeof(string))) return "G9186 Entity.Label getter 缺失或形态异常";
            if (!GetterShape(factionNameGetter, typeof(string))) return "G9186 Faction.Name getter 缺失或形态异常";
            if (translateMethod == null || !translateMethod.IsStatic || translateMethod.ReturnType != typeof(TaggedString)
                || translateMethod.GetParameters().Length != 1 || translateMethod.GetParameters()[0].ParameterType != typeof(string))
                return "G9186 Translator.Translate(string) 缺失或形态异常";
            if (titleCapMethod == null || titleCapMethod.IsStatic || titleCapMethod.ReturnType != typeof(string)
                || titleCapMethod.GetParameters().Length != 0)
                return "G9186 RoyalTitleDef.GetLabelCapForBothGenders 缺失或形态异常";
            if (factionNameField == null || factionNameField.IsStatic || factionNameField.FieldType != typeof(string))
                return "G9186 Faction.name 字段缺失或形态异常（应为实例 string）";
            if (factionDefField == null || factionDefField.IsStatic || factionDefField.FieldType != typeof(FactionDef))
                return "G9186 Faction.def 字段缺失或形态异常（应为实例 FactionDef）";

            Type host = typeof(Dialog_InfoCard.Hyperlink);
            if (!FieldShape(host, "thing", typeof(Thing))) return "G9186 字段 thing 缺失或形态异常";
            if (!FieldShape(host, "stuff", typeof(ThingDef))) return "G9186 字段 stuff 缺失或形态异常";
            if (!FieldShape(host, "def", typeof(Def))) return "G9186 字段 def 缺失或形态异常";
            if (!FieldShape(host, "worldObject", typeof(WorldObject))) return "G9186 字段 worldObject 缺失或形态异常";
            if (!FieldShape(host, "titleDef", typeof(RoyalTitleDef))) return "G9186 字段 titleDef 缺失或形态异常";
            if (!FieldShape(host, "faction", typeof(Faction))) return "G9186 字段 faction 缺失或形态异常";
            if (!FieldShape(host, "quest", typeof(Quest))) return "G9186 字段 quest 缺失或形态异常";
            if (!FieldShape(host, "ideo", typeof(Ideo))) return "G9186 字段 ideo 缺失或形态异常";
            if (!FieldShape(host, "researchProject", typeof(ResearchProjectDef))) return "G9186 字段 researchProject 缺失或形态异常";
            if (!FieldShape(host, "thingIsGeneOwner", typeof(bool))) return "G9186 字段 thingIsGeneOwner 缺失或形态异常";
            if (!FieldShape(typeof(Def), "label", typeof(string))) return "G9186 Def.label 字段缺失或形态异常";
            if (!FieldShape(typeof(RoyalTitleDef), "labelFemale", typeof(string))) return "G9186 RoyalTitleDef.labelFemale 字段缺失或形态异常";
            if (!FieldShape(typeof(Quest), "name", typeof(string))) return "G9186 Quest.name 字段缺失或形态异常";
            if (!FieldShape(typeof(Ideo), "name", typeof(string))) return "G9186 Ideo.name 字段缺失或形态异常";

            FieldInfo langField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (langField == null || !langField.IsStatic || langField.FieldType != typeof(LoadedLanguage))
                return "G9186 LanguageDatabase.activeLanguage 缺失或极性异常（应为 static LoadedLanguage）";
            FieldInfo defLangField = AccessTools.Field(typeof(LanguageDatabase), "defaultLanguage");
            if (defLangField == null || !defLangField.IsStatic || defLangField.FieldType != typeof(LoadedLanguage))
                return "G9186 LanguageDatabase.defaultLanguage 缺失或极性异常（应为 static LoadedLanguage）";
            MethodInfo devGetter = AccessTools.PropertyGetter(typeof(Prefs), "DevMode");
            if (devGetter == null || !devGetter.IsStatic || devGetter.ReturnType != typeof(bool))
                return "G9186 Prefs.DevMode 缺失或极性异常（应为 static bool getter）";

            MethodInfo pre = typeof(G9186).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9186 Prefix 方法缺失";
            if (!SignatureShape(pre, true)) return "G9186 Prefix 签名异常（应为 __instance/__result/__state）";
            MethodInfo post = typeof(G9186).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9186 Postfix 方法缺失";
            if (!SignatureShape(post, false)) return "G9186 Postfix 签名异常（应为 __instance/__result/__state）";

            return CheckIlShape(mi);
        }

        private static bool GetterShape(MethodInfo g, Type ret)
        {
            return g != null && !g.IsStatic && g.ReturnType == ret && g.GetParameters().Length == 0;
        }

        private static bool FieldShape(Type t, string name, Type ft)
        {
            FieldInfo f = AccessTools.Field(t, name);
            return f != null && !f.IsStatic && f.FieldType == ft;
        }

        private static bool SignatureShape(MethodInfo m, bool isPrefix)
        {
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length != 3 && ps.Length != 4) return false;
            bool hasInst = false, hasResult = false, hasState = false, hasRunOriginal = false;
            for (int i = 0; i < ps.Length; i++)
            {
                string n = ps[i].Name;
                if (n == "__instance")
                {
                    if (ps[i].ParameterType != typeof(Dialog_InfoCard.Hyperlink)) return false;
                    hasInst = true;
                }
                else if (n == "__result")
                {
                    if (isPrefix)
                    {
                        if (!ps[i].ParameterType.IsByRef || ps[i].ParameterType.GetElementType() != typeof(string)) return false;
                    }
                    else
                    {
                        if (ps[i].ParameterType != typeof(string)) return false;
                    }
                    hasResult = true;
                }
                else if (n == "__state")
                {
                    if (isPrefix)
                    {
                        if (!ps[i].ParameterType.IsByRef || ps[i].ParameterType.GetElementType() != typeof(Snapshot)) return false;
                    }
                    else
                    {
                        if (ps[i].ParameterType != typeof(Snapshot)) return false;
                    }
                    hasState = true;
                }
                else if (n == "__runOriginal")
                {
                    if (isPrefix || ps[i].ParameterType != typeof(bool)) return false;
                    hasRunOriginal = true;
                }
                else return false;
            }
            return hasInst && hasResult && hasState && (isPrefix ? ps.Length == 3 : hasRunOriginal);
        }

        // IL 锚点自校准：按当前方法体实际 token 出现次数判定结构等价，不写死字节数。
        
        // 至少 2 处（NotYetDiscovered 与 InspectGenes 两个译文分支）、其余虚 getter
        
        private static string CheckIlShape(MethodInfo mi)
        {
            try
            {
                MethodBody body = mi.GetMethodBody();
                if (body == null) return "G9186 目标方法没有方法体";
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0) return "G9186 目标方法 IL 为空";
                if (il[il.Length - 1] != 0x2A) return "G9186 目标方法 IL 末字节不是 ret，结构已漂移";
                if (TokenCount(il, isHiddenGetter) < 1) return "G9186 锚点失败：体内未见 get_IsHidden 调用";
                if (TokenCount(il, translateMethod) < 2) return "G9186 锚点失败：体内 Translate(string) 调用不足 2 处";
                if (TokenCount(il, hasGeneGetter) < 1) return "G9186 锚点失败：体内未见 get_HasGeneOwnerThing 调用";
                if (TokenCount(il, worldLabelGetter) < 1) return "G9186 锚点失败：体内未见 WorldObject.get_Label 调用";
                if (TokenCount(il, entityLabelGetter) < 1) return "G9186 锚点失败：体内未见 Entity.get_Label 调用";
                if (TokenCount(il, titleCapMethod) < 1) return "G9186 锚点失败：体内未见 GetLabelCapForBothGenders 调用";
                if (TokenCount(il, factionNameGetter) < 1) return "G9186 锚点失败：体内未见 Faction.get_Name 调用";
                return null;
            }
            catch (Exception e)
            {
                return "G9186 IL 自检异常（锚点不可验证）：" + e.GetType().Name + " " + e.Message;
            }
        }

        private static int TokenCount(byte[] il, MethodInfo callee)
        {
            if (il == null || callee == null) return 0;
            int tok = callee.MetadataToken;
            byte b0 = (byte)(tok & 0xFF), b1 = (byte)((tok >> 8) & 0xFF);
            byte b2 = (byte)((tok >> 16) & 0xFF), b3 = (byte)((tok >> 24) & 0xFF);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        // 锚点 = 快照内首个非空引用字段：瞬态对象（thing/worldObject/quest）优先，
        // 长寿命 def 类殿后。锚点只决定弱表分桶、不决定复用与否（SameSnapshot 全等
        // 才复用），故共用锚点至多互相覆盖、不会串话；瞬态锚点优先亦使条目随最
        // 早回收的瞬态引用一并消散，避免长寿命 def 键钉住已失效的瞬态对象。
        private static object PickAnchor(Snapshot s)
        {
            if (s.ThingRef != null) return s.ThingRef;
            if (s.WorldRef != null) return s.WorldRef;
            if (s.QuestRef != null) return s.QuestRef;
            if (s.FactionRef != null) return s.FactionRef;
            if (s.IdeoRef != null) return s.IdeoRef;
            if (s.TitleRef != null) return s.TitleRef;
            if (s.ResearchRef != null) return s.ResearchRef;
            if (s.DefRef != null) return s.DefRef;
            return s.StuffRef;
        }

        private static Snapshot MakeSnapshot(Dialog_InfoCard.Hyperlink inst)
        {
            Snapshot s = new Snapshot();
            s.Valid = true;
            s.ActiveLang = LanguageDatabase.activeLanguage;
            s.DefaultLang = LanguageDatabase.defaultLanguage;
            s.DevModeVal = Prefs.DevMode;
            s.ThingRef = inst.thing;
            s.StuffRef = inst.stuff;
            s.DefRef = inst.def;
            s.WorldRef = inst.worldObject;
            s.TitleRef = inst.titleDef;
            s.FactionRef = inst.faction;
            s.QuestRef = inst.quest;
            s.IdeoRef = inst.ideo;
            s.ResearchRef = inst.researchProject;
            s.GeneOwnerVal = inst.thingIsGeneOwner;
            // IsHidden 必须现算：其结果随 HiddenItemsManager 状态变化，不属于本实例字段。
            s.IsHiddenVal = inst.IsHidden;

            if (s.IsHiddenVal)
            {
                s.Branch = 1; s.Cacheable = true;
            }
            else if (inst.worldObject != null)
            {
                s.Branch = 2; s.Cacheable = false;
            }
            else if (inst.def != null)
            {
                s.Branch = 3; s.Cacheable = true; s.Text1 = inst.def.label;
            }
            else if (inst.thing != null && !inst.thingIsGeneOwner)
            {
                s.Branch = 4; s.Cacheable = false;
            }
            else if (inst.titleDef != null)
            {
                s.Branch = 5; s.Cacheable = true;
                s.Text1 = inst.titleDef.label; s.Text2 = inst.titleDef.labelFemale;
            }
            else if (inst.quest != null)
            {
                s.Branch = 6; s.Cacheable = true; s.Text1 = inst.quest.name;
            }
            else if (inst.ideo != null)
            {
                s.Branch = 7; s.Cacheable = true; s.Text1 = inst.ideo.name;
            }
            else if (inst.researchProject != null)
            {
                s.Branch = 8; s.Cacheable = true; s.Text1 = inst.researchProject.label;
            }
            else if (inst.faction != null)
            {
                s.Branch = 9; s.Cacheable = true;
                s.Text1 = factionNameField.GetValue(inst.faction) as string;
                object fd = factionDefField.GetValue(inst.faction);
                s.FactionDefRef = fd;
                FactionDef fdef = fd as FactionDef;
                s.Text2 = fdef != null ? fdef.label : null;
            }
            else if (inst.thingIsGeneOwner && inst.thing != null)
            {
                s.Branch = 10; s.Cacheable = true;
            }
            else
            {
                s.Branch = 11; s.Cacheable = true;
            }
            s.Anchor = PickAnchor(s);
            return s;
        }

        private static bool SameSnapshot(Snapshot a, Snapshot b)
        {
            if (a == null || b == null) return false;
            if (!a.Valid || !b.Valid || !a.Cacheable) return false;
            if (a.Branch != b.Branch) return false;
            if (a.IsHiddenVal != b.IsHiddenVal) return false;
            if (a.DevModeVal != b.DevModeVal) return false;
            if (a.GeneOwnerVal != b.GeneOwnerVal) return false;
            if (!object.ReferenceEquals(a.ActiveLang, b.ActiveLang)) return false;
            if (!object.ReferenceEquals(a.DefaultLang, b.DefaultLang)) return false;
            if (!object.ReferenceEquals(a.ThingRef, b.ThingRef)) return false;
            if (!object.ReferenceEquals(a.StuffRef, b.StuffRef)) return false;
            if (!object.ReferenceEquals(a.DefRef, b.DefRef)) return false;
            if (!object.ReferenceEquals(a.WorldRef, b.WorldRef)) return false;
            if (!object.ReferenceEquals(a.TitleRef, b.TitleRef)) return false;
            if (!object.ReferenceEquals(a.FactionRef, b.FactionRef)) return false;
            if (!object.ReferenceEquals(a.FactionDefRef, b.FactionDefRef)) return false;
            if (!object.ReferenceEquals(a.QuestRef, b.QuestRef)) return false;
            if (!object.ReferenceEquals(a.IdeoRef, b.IdeoRef)) return false;
            if (!object.ReferenceEquals(a.ResearchRef, b.ResearchRef)) return false;
            if (!string.Equals(a.Text1, b.Text1, StringComparison.Ordinal)) return false;
            if (!string.Equals(a.Text2, b.Text2, StringComparison.Ordinal)) return false;
            return true;
        }

        [HarmonyPatch(typeof(Dialog_InfoCard.Hyperlink), "get_Label")]
        [HarmonyPrefix]
        private static bool Prefix(Dialog_InfoCard.Hyperlink __instance, ref string __result, ref Snapshot __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            entries++;
            try
            {
                Resolve();
                if (cache == null || factionNameField == null || factionDefField == null)
                {
                    guardedFallbacks++;
                    if (meter) ModuleProbe.Fallback(Slot); return true;
                }
                Snapshot snap = MakeSnapshot(__instance);
                __state = snap;
                if (!snap.Cacheable)
                {
                    bypassVirtual++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }
                if (snap.Anchor == null)
                {
                    misses++;
                    if (State != null) State.Misses++;
                    if (meter) ModuleProbe.Miss(Slot); return true;
                }
                CachedLabel entry;
                if (cache.TryGetValue(snap.Anchor, out entry) && entry != null && SameSnapshot(entry.Key, snap))
                {
                    __result = entry.Value;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot); 
                    if (State != null) State.Hits++;
                    return false;
                }
                misses++;
                if (State != null) State.Misses++;
                if (meter) ModuleProbe.Miss(Slot); return true;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9186", e);
                guardedFallbacks++;
                __state = null;
                return true;
            }
        }

        [HarmonyPatch(typeof(Dialog_InfoCard.Hyperlink), "get_Label")]
        [HarmonyPostfix]
        private static void Postfix(Dialog_InfoCard.Hyperlink __instance, string __result, Snapshot __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state == null || !__state.Valid || !__state.Cacheable || __state.Anchor == null) return;
            try
            {
                Resolve();
                if (cache == null) return;
                CachedLabel entry = cache.GetValue(__state.Anchor, delegate(object k) { return new CachedLabel(); });
                entry.Key = __state;
                entry.Value = __result;
                stores++;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9186", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9186 entries=" + entries + " hits=" + hits + " misses=" + misses
                + " bypassVirtual=" + bypassVirtual + " stores=" + stores
                + " fallbacks=" + guardedFallbacks
                + " target=" + (targetMethod != null ? "resolved" : "missing") + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
