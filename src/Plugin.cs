using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

namespace FixedDialogueChecks
{
    [BepInPlugin(Id, "Fixed Dialogue Checks", "1.1.0")]
    [BepInProcess("Tyranny.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string Id = "tyranny.fixeddialoguechecks";
        private Harmony harmony;

        private void Awake()
        {
            bool enabled = Config.Bind("General", "Enabled", true,
                "Enable fixed skill requirements in dialogue. Restart the game after changes.").Value;
            int level = Config.Bind("General", "ReferenceLevel", 1, new ConfigDescription(
                "Use this level for dialogue requirements. XP still uses the original scaled difficulty. " +
                "Level 1 uses 20/30/35/45. Level 10 uses 29/48/53/63. Restart after changes.",
                new AcceptableValueRange<int>(1, 99))).Value;

            if (!enabled)
            {
                Logger.LogInfo("Disabled in configuration.");
                return;
            }

            harmony = new Harmony(Id);
            try
            {
                DialoguePatch.Apply(harmony, level);
                Logger.LogInfo("Dialogue skill checks use reference level " + level +
                    ". XP uses the original scaled difficulty.");
            }
            catch (Exception error)
            {
                // Never leave the displayed value and the actual comparison out of sync.
                Logger.LogError("Failed to patch dialogue checks. Removing patches. " + error);
                RemovePatches();
            }
        }

        private void OnDestroy()
        {
            RemovePatches();
        }

        private void RemovePatches()
        {
            if (harmony == null)
                return;

            harmony.UnpatchSelf();
            harmony = null;
        }
    }
}
