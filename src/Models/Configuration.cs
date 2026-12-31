namespace Fixes.Models;

public class Configuration
{
    public bool EnableSteamBanFix { get; set; } = true;
    public List<ulong> SteamBanWhitelist { get; set; } = [];
    public bool EnableInputActivatorCrashFix { get; set; } = true;
    public bool EnableTeamLimitFix { get; set; } = true;
    public bool EnableBlankMapFix { get; set; } = true;
    public bool EnableSvCheatsFix { get; set; } = true;
    public bool EnableVoiceFix { get; set; } = true;
    public bool EnableFakeMessagesFix { get; set; } = true;
    public bool EnableJumpSpamFix { get; set; } = true;
    public bool EnableRampFix { get; set; } = false;
    public bool EnablePlayerGhostFix { get; set; } = true;
    public bool EnableCompetitiveCooldownFix { get; set; } = false;
    public bool EnableCstvBotQuotaFix { get; set; } = false;
    public bool EnableDemoRecordFix { get; set; } = false;
    public bool EnableCrasherFixes { get; set; } = true;
    public bool EnableLoadMotdFix { get; set; } = true;
    public bool EnableAbstractEntityFix { get; set; } = true;
    public bool EnableBeamCrashFix { get; set; } = true;
    public bool EnableWaterJumpFix { get; set; } = false;
    public bool EnableSlowAnimationFix { get; set; } = false;
    public float SlowAnimationMinTickRatio { get; set; } = 0.95f;
    public bool EnablePusherSolidToggleFix { get; set; } = false;
    public bool EnableVoiceFloodFix { get; set; } = false;
}
