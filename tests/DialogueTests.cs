using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Game;
using Skill = Game.CharacterStats.SkillType;
using Difficulty = ScaledDifficultyTable.Difficulty;
using Operator = Conditionals.Operator;

// Runs in a disposable .NET Framework process. The game and the plugin are loaded from disk.
public static class DialogueTests
{
    private static readonly Guid Target = Guid.NewGuid();
    private static CharacterStats stats;
    private static CharacterStats difficultyTarget;
    private static ScaledDifficultyTable table;
    private static TestUtilities utilities;
    private static int assertions;
    private static int awardedXP;

    private sealed class TestUtilities : GameUtilities
    {
        public override string TextHelper_GetStatString(object skill) { return skill.ToString(); }
    }

    // Unity's managed null check needs a nonzero marker. No native calls are made.
    private static T Component<T>() where T : UnityEngine.Object
    {
        var obj = (T)FormatterServices.GetUninitializedObject(typeof(T));
        AccessTools.Field(typeof(UnityEngine.Object), "m_CachedPtr").SetValue(obj, new IntPtr(1));
        return obj;
    }

    public static CharacterStats GetStats(UnityEngine.Object obj)
    {
        return obj is UnityEngine.GameObject ? difficultyTarget : stats;
    }
    public static GameUtilities GetUtilities() { return utilities; }
    public static UnityEngine.GameObject GetTarget(UnityEngine.Component obj) { return InstanceID.GetObjectByID(Target); }
    public static CharacterStats BestPartyMember(Func<CharacterStats, int> score) { return stats; }

    // Record the amount the game hands off for distribution without modifying a save.
    public static int PlayerXP(CharacterStats actor, Skill skill, int amount, AttackBase attack, int a, int b)
    {
        awardedXP += amount;
        return amount;
    }

    public static int PartyXP(Skill skill, int amount, int minimum)
    {
        awardedXP += amount;
        return amount;
    }

    // The original script directly calls a native Unity property. Copy its IL here so the
    // test can substitute that property before the desktop runtime compiles the method.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static void AttemptSkillCheck(Guid target, Skill skill, Difficulty tier)
    {
        throw new InvalidOperationException("Script test was not initialized.");
    }

    private static NodeQualifierScaledValueTarget Node(Guid target, object stat, Difficulty tier)
    {
        // Skip the singleton constructor, which allocates a native Unity navigation path.
        var node = (NodeQualifierScaledValueTarget)FormatterServices.GetUninitializedObject(
            typeof(NodeQualifierScaledValueTarget));
        AccessTools.Field(typeof(NodeQualifierBase), "m_gameUtils").SetValue(node, utilities);
        AccessTools.Field(typeof(NodeQualifierXPBase), "SkillAttributeType").SetValue(node, stat);
        node.m_scaledDifficultyTargetGUID = target;
        node.DifficultyLevel = tier;
        return node;
    }

    // Provide the scene component and use raw skill ranks as the effective scores.
    // Leave comparison, table selection, label formatting and XP calculation to Tyranny.
    public static IEnumerable<CodeInstruction> SimulateScene(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var instruction in instructions)
        {
            var method = instruction.operand as MethodInfo;
            string substitute = null;
            if (method != null)
            {
                switch (method.Name)
                {
                    case "GetComponent":
                        if (method.ReturnType == typeof(CharacterStats)) substitute = "GetStats";
                        break;
                    case "CalculateSkill":
                        instruction.operand = typeof(CharacterStats).GetMethod("GetSkillRank");
                        break;
                    case "get_Instance":
                        if (method.DeclaringType == typeof(GameUtilities)) substitute = "GetUtilities";
                        break;
                    case "get_gameObject": substitute = "GetTarget"; break;
                    case "GetBestCharacterInPartyForCheck": substitute = "BestPartyMember"; break;
                    case "CalculateAndApplySkillXP": substitute = "PlayerXP"; break;
                    case "AssignSkillXPToParty": substitute = "PartyXP"; break;
                }
            }
            if (substitute != null)
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = typeof(DialogueTests).GetMethod(substitute);
            }
            yield return instruction;
        }
    }

    private static void SetUp(Harmony scene, string[] rows)
    {
        table = new ScaledDifficultyTable();
        table.m_lvlData = new ScaledDifficultyTable.ScaledDifficultyLevel[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            int[] cells = Array.ConvertAll(rows[i].Split(','), int.Parse);
            if (cells[0] != i + 1) throw new Exception("Unexpected level in skill table.");
            table.m_lvlData[i] = new ScaledDifficultyTable.ScaledDifficultyLevel(
                cells[0], cells[1], cells[2], cells[3], cells[4]);
        }

        var lookup = Component<ScaledDifficultyLookup>();
        lookup.SkillTables = new Dictionary<Skill, ScaledDifficultyTable>();
        lookup.AttributeTables = new Dictionary<CharacterStats.AttributeScoreType, ScaledDifficultyTable>();
        lookup.SkillDefault = lookup.AttributeDefault = table;
        AccessTools.Field(typeof(ScaledDifficultyLookup), "s_instance").SetValue(null, lookup);
        utilities = Component<TestUtilities>();
        var data = Component<StatsData>();
        data.FieldInteractionSkillCheckOffset = 10;
        // Use distinct fixture rewards and a non-unit multiplier to exercise both XP paths.
        data.SkillStats = Component<SkillStatData>();
        data.SkillStats.Data = new SkillStatData.SkillData[(int)Skill.Count];
        foreach (var skill in new[] { Skill.Lore, Skill.Athletics, Skill.Stealth })
            data.SkillStats.Data[(int)skill] = new SkillStatData.SkillData { BaseXP = 100 + (int)skill };
        data.StatCheckSkillXPScale = 0.1f;
        data.StatCheckMaxLevelDifferenceForXPReward = 4;
        data.PlayerConversationSkillCheckXpMultiplier = 1.5f;
        data.MinimumConversationSkillCheckXpMultiplier = 0.5f;
        AccessTools.Field(typeof(StatsData), "s_instance").SetValue(null, data);

        stats = difficultyTarget = Component<CharacterStats>();
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(GameState).TypeHandle);
        SDK.GameState.s_playerCharacter = Component<Player>();
        AccessTools.Field(typeof(Player), "m_stats").SetValue(SDK.GameState.s_playerCharacter, stats);
        SDK.PartyMemberAI.PartyMembers[0] = Component<PartyMemberAI>();
        var objects = (Dictionary<Guid, UnityEngine.GameObject>)
            AccessTools.Field(typeof(InstanceID), "s_extantObjects").GetValue(null);
        objects.Add(Target, Component<UnityEngine.GameObject>());

        foreach (var method in new[] {
            typeof(Conditionals).GetMethod("GetCharacterStats"),
            typeof(Conditionals).GetMethod("IsPlayerScaledSkillValue"),
            typeof(Conditionals).GetMethod("IsPartyScaledSkillValue"),
            typeof(GameUtilities).GetMethod("CharacterHelper_GetScaledSkillOrAttributeValueForCharacter"),
            typeof(CharacterStats).GetMethod("GetSkillCheckXP"),
            AccessTools.Method(typeof(NodeQualifierScaledValueTarget), "GetDifficultyLevel"),
            AccessTools.Method(typeof(NodeQualifierXPBase), "AwardSkillXP"),
            AccessTools.Method(typeof(ScaledDifficultyLookup), "GetScaledSkillDifficulty")
        })
            scene.Patch(method, transpiler: new HarmonyMethod(typeof(DialogueTests).GetMethod("SimulateScene")));
        Harmony.ReversePatch(typeof(Scripts).GetMethod("AttemptSkillCheck"),
            new HarmonyMethod(typeof(DialogueTests).GetMethod("AttemptSkillCheck")),
            typeof(DialogueTests).GetMethod("SimulateScene"), null);
    }

    private static void VerifyXP(NodeQualifierScaledValueTarget node, Skill skill, Difficulty tier, int requirement)
    {
        int scaled = table.GetDifficultyValue(tier, stats.Level);
        string context = skill + " " + tier + " (display " + requirement + ", XP difficulty " + scaled + ")";
        node.Call = new OEIFormats.FlowCharts.ConditionalCall();
        const string signature = "(Guid, SkillType, Difficulty, Operator)";
        foreach (int rank in new[] { requirement, Math.Max(scaled, requirement) + 5 })
        {
            stats.LoreSkill = stats.AthleticsSkill = stats.StealthSkill = rank;
            int baseXP = stats.GetSkillCheckXP(skill, stats.Level, scaled);
            int playerXP = UnityEngine.Mathf.FloorToInt(baseXP * StatsData.Instance.PlayerConversationSkillCheckXpMultiplier);
            Check(baseXP > 0, "nonzero XP fixture " + context);

            awardedXP = 0;
            node.Call.Data.FullName = "Boolean IsPlayerScaledSkillValue" + signature;
            node.AwardXPForQualifier(null, null);
            Check(awardedXP == playerXP, "player XP " + context + ", expected " + playerXP + ", got " + awardedXP);

            awardedXP = 0;
            node.Call.Data.FullName = "Boolean IsPartyScaledSkillValue" + signature;
            node.AwardXPForQualifier(null, null);
            Check(awardedXP == baseXP, "party XP " + context);

            awardedXP = 0;
            AttemptSkillCheck(Target, skill, tier);
            Check(awardedXP == playerXP, "script XP " + context);
        }

        awardedXP = 0;
        node.Call.Data.FullName = "Boolean IsPlayerScaledSkillValueNoXP" + signature;
        node.AwardXPForQualifier(null, null);
        node.Call.Data.FullName = "Boolean IsPartyScaledSkillValueNoXP" + signature;
        node.AwardXPForQualifier(null, null);
        Check(awardedXP == 0, "NoXP " + context);
    }

    private static void Check(bool ok, string context)
    {
        if (!ok) throw new Exception("Failed at level " + stats.Level + " for " + context);
        assertions++;
    }

    private static void VerifyTargetLevel(int reference)
    {
        // Some dialogues derive difficulty from a different character. Preserve both the
        // target's scaled value and the game's level-gap limit for earning XP.
        stats.Level = 20;
        difficultyTarget = Component<CharacterStats>();
        difficultyTarget.Level = 16;
        int scaled = table.GetDifficultyValue(Difficulty.AVERAGE, difficultyTarget.Level);
        int shown = reference == 0 ? scaled : table.GetDifficultyValue(Difficulty.AVERAGE, reference);
        stats.LoreSkill = Math.Max(scaled, shown);
        var node = Node(Target, Skill.Lore, Difficulty.AVERAGE);
        node.Call = new OEIFormats.FlowCharts.ConditionalCall();
        node.Call.Data.FullName = "Boolean IsPlayerScaledSkillValue(Guid, SkillType, Difficulty, Operator)";
        Check(node.ComputeQualifierString() == "[Lore " + shown + "] ", "separate target label");
        int xp = stats.GetSkillCheckXP(Skill.Lore, difficultyTarget.Level, scaled);
        awardedXP = 0;
        node.AwardXPForQualifier(null, null);
        Check(xp > 0 && awardedXP == UnityEngine.Mathf.FloorToInt(
            xp * StatsData.Instance.PlayerConversationSkillCheckXpMultiplier), "separate target reward");
        difficultyTarget.Level = 15;
        awardedXP = 0;
        node.AwardXPForQualifier(null, null);
        Check(awardedXP == 0, "XP level gap");
        difficultyTarget = stats;
    }

    private static void Verify(int reference)
    {
        var tiers = new[] { Difficulty.EASY, Difficulty.AVERAGE, Difficulty.HARD, Difficulty.VERY_HARD };
        for (int level = 1; level <= table.m_lvlData.Length; level++)
        {
            stats.Level = level;
            foreach (var tier in tiers)
            foreach (var skill in new[] { Skill.Lore, Skill.Athletics, Skill.Stealth })
            {
                int expected = table.GetDifficultyValue(tier, reference == 0 ? level : reference);
                string label = "[" + skill + " " + expected + "] ";
                var node = Node(Target, skill, tier);
                Check(node.ComputeQualifierString() == label, label);
                Check(ScaledDifficultyLookup.GetDifficultyForSkillAtLevel(skill, tier, level)
                    == table.GetDifficultyValue(tier, level), "shared lookup");
                VerifyXP(node, skill, tier, expected);
                foreach (int rank in new[] { expected - 1, expected })
                {
                    stats.LoreSkill = stats.AthleticsSkill = stats.StealthSkill = rank;
                    const Operator op = Operator.GreaterThanOrEqualTo;
                    bool pass = rank >= expected;
                    Check(Conditionals.IsPlayerScaledSkillValue(Target, skill, tier, op) == pass, "player " + label);
                    Check(Conditionals.IsPlayerScaledSkillValueNoXP(Target, skill, tier, op) == pass, "NoXP " + label);
                    Check(Conditionals.IsPartyScaledSkillValue(Target, skill, tier, op) == pass, "party " + label);
                    Check(Conditionals.IsPartyScaledSkillValueNoXP(Target, skill, tier, op) == pass, "party NoXP " + label);
                    Check(Conditionals.IsPlayerScaledSkillValue(Target, skill, tier, Operator.LessThan) != pass, "less than");
                }
            }
            var attr = Node(Target, CharacterStats.AttributeScoreType.Might, Difficulty.HARD);
            Check(attr.ComputeQualifierString() == "[Might " + table.GetDifficultyValue(Difficulty.HARD, level) + "] ",
                "attribute");
            var special = Node(Target, Skill.Lore, Difficulty.PLAYER_ALWAYS);
            Check(special.ComputeQualifierString() == "[Lore " + (stats.LoreSkill + 10) + "] ", "PLAYER_ALWAYS");
            var missing = Node(Guid.Empty, Skill.Lore, Difficulty.HARD);
            Check(missing.ComputeQualifierString() == "[Lore]", "missing difficulty target");
        }
        VerifyTargetLevel(reference);
        System.Console.WriteLine(reference == 0 ? "Original scaling passed." : "Reference level " + reference + " passed.");
    }

    private static void VerifyConfig(Type pluginType, string settings, int reference)
    {
        var metadata = MetadataHelper.GetMetadata(pluginType);
        var plugin = FormatterServices.GetUninitializedObject(pluginType);
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "[General]\n" + settings);
            var config = new ConfigFile(path, false, metadata);
            AccessTools.Field(typeof(BaseUnityPlugin), "<Config>k__BackingField").SetValue(plugin, config);
            AccessTools.Field(typeof(BaseUnityPlugin), "<Logger>k__BackingField")
                .SetValue(plugin, new ManualLogSource(metadata.Name));
            AccessTools.Method(pluginType, "Awake").Invoke(plugin, null);
            Check(Harmony.HasAnyPatches(metadata.GUID) == (reference != 0), "plugin activation");
            Verify(reference);
        }
        finally
        {
            AccessTools.Method(pluginType, "OnDestroy").Invoke(plugin, null);
            File.Delete(path);
        }
        Check(!Harmony.HasAnyPatches(metadata.GUID), "patch cleanup");
    }

    public static void Run(Assembly plugin, string[] rows)
    {
        var scene = new Harmony("test.scene");
        try
        {
            SetUp(scene, rows);
            var pluginType = plugin.GetType("FixedDialogueChecks.Plugin", true);
            Verify(0);
            VerifyConfig(pluginType, "", 1);
            VerifyConfig(pluginType, "ReferenceLevel = 10", 10);
            VerifyConfig(pluginType, "ReferenceLevel = 99", 99);
            VerifyConfig(pluginType, "Enabled = false", 0);
            Verify(0);
            System.Console.WriteLine(assertions + " assertions passed.");
        }
        finally
        {
            scene.UnpatchSelf();
        }
    }
}
