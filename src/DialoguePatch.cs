using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Difficulty = ScaledDifficultyTable.Difficulty;
using Skill = Game.CharacterStats.SkillType;

namespace FixedDialogueChecks
{
    [HarmonyPatch]
    internal static class DialoguePatch
    {
        private static int referenceLevel;

        internal static void Apply(Harmony harmony, int level)
        {
            referenceLevel = level;
            harmony.PatchAll(typeof(DialoguePatch));
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            // The NoXP variants delegate to these same comparisons.
            yield return typeof(Conditionals).GetMethod(nameof(Conditionals.IsPlayerScaledSkillValue));
            yield return typeof(Conditionals).GetMethod(nameof(Conditionals.IsPartyScaledSkillValue));

            // Only redirect the label. AwardSkillXP and AttemptSkillCheck share the original helper.
            yield return typeof(NodeQualifierScaledValueTarget).GetMethod(
                nameof(NodeQualifierScaledValueTarget.ComputeQualifierString));
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo lookup;
            MethodInfo replacement;
            if (original.DeclaringType == typeof(NodeQualifierScaledValueTarget))
            {
                lookup = typeof(SDK.GameUtilities).GetMethod(
                    nameof(SDK.GameUtilities.CharacterHelper_GetScaledSkillOrAttributeValueForCharacter));
                replacement = AccessTools.DeclaredMethod(typeof(DialoguePatch), nameof(GetLabelDifficulty));
            }
            else
            {
                lookup = typeof(ScaledDifficultyLookup).GetMethod(nameof(ScaledDifficultyLookup.GetDifficultyForSkillAtLevel));
                replacement = AccessTools.DeclaredMethod(typeof(DialoguePatch), nameof(GetDialogueDifficulty));
            }

            int matches = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (instruction.Calls(lookup))
                {
                    // The static label wrapper takes the original virtual call's receiver first.
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = replacement;
                    matches++;
                }
                yield return instruction;
            }

            if (matches != 1)
                throw new InvalidOperationException("Expected one skill lookup in " + original +
                    ", found " + matches + ".");
        }

        private static bool UsesLevel(Difficulty difficulty)
        {
            return difficulty == Difficulty.EASY || difficulty == Difficulty.AVERAGE ||
                   difficulty == Difficulty.HARD || difficulty == Difficulty.VERY_HARD;
        }

        private static int GetLabelDifficulty(SDK.GameUtilities utilities, GameObject target,
            object stat, object difficulty)
        {
            // Let Tyranny resolve missing targets, attributes and special checks as usual.
            int original = utilities.CharacterHelper_GetScaledSkillOrAttributeValueForCharacter(target, stat, difficulty);
            if (original < 0 || !(stat is Skill skill))
                return original;

            var tier = difficulty is Difficulty value ? value : Game.GameUtilities.ParseEnum<Difficulty>(difficulty);
            return UsesLevel(tier)
                ? ScaledDifficultyLookup.GetDifficultyForSkillAtLevel(skill, tier, referenceLevel)
                : original;
        }

        private static int GetDialogueDifficulty(Skill skill, Difficulty difficulty, int level)
        {
            if (level > 0 && level <= 99 && UsesLevel(difficulty))
                level = referenceLevel;
            return ScaledDifficultyLookup.GetDifficultyForSkillAtLevel(skill, difficulty, level);
        }
    }
}
