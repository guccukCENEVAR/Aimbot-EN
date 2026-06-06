using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Text.Json;
using RayTrace;

namespace AimbotPlugin;

public class AimbotConfig
{
    [JsonPropertyName("SmoothFactor")]
    public float SmoothFactor { get; set; } = 0.5f;

    [JsonPropertyName("FOV")]
    public float FOV { get; set; } = 360.0f;

    [JsonPropertyName("MaxDistance")]
    public float MaxDistance { get; set; } = 5000.0f;

    [JsonPropertyName("AdminFlag")]
    public string AdminFlag { get; set; } = "@css/generic";
}

[MinimumApiVersion(80)]
public class AimbotPlugin : BasePlugin
{
    public override string ModuleName => "Admin Aimbot Snap Pro";
    public override string ModuleVersion => "3.1.0";
    public override string ModuleAuthor => "guccukCENEVAR";

    private HashSet<ulong> _authorizedPlayers = new HashSet<ulong>();
    private Dictionary<ulong, QAngle> _lastAimAngles = new Dictionary<ulong, QAngle>();
    
    // CCSBot::SnapViewAngles - Engine's bot view angle function
    private MemoryFunctionVoid<CCSPlayerPawn, QAngle>? _snapViewAngles;
    private bool _snapViewAnglesLoaded = false;
    
    // Debug mode
    private HashSet<ulong> _debugPlayers = new HashSet<ulong>();
    private int _debugTickCounter = 0;

    private float GetFOV() => _config?.FOV ?? 360.0f;
    private float GetMaxDistance() => _config?.MaxDistance ?? 5000.0f;
    
    private const float PredictionFactor = 0f;
    
    private AimbotConfig? _config;
    private const string ConfigFileName = "aimbot_config.json";

    public override void Load(bool hotReload)
    {
        LoadConfig();

        string platform = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Windows" : "Linux";
        Console.WriteLine($"[Aimbot] Platform: {platform}");

        // Load SnapViewAngles
        try
        {
            _snapViewAngles = new MemoryFunctionVoid<CCSPlayerPawn, QAngle>(GameData.GetSignature("CCSBot_SnapViewAngles"));
            _snapViewAnglesLoaded = true;
            Console.WriteLine($"[Aimbot] SnapViewAngles: LOADED");
        }
        catch (Exception ex)
        {
            _snapViewAnglesLoaded = false;
            Console.WriteLine($"[Aimbot] SnapViewAngles: FAILED - {ex.Message}");
            Console.WriteLine($"[Aimbot] Teleport fallback will be used");
        }

        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect);
        
        RayTrace.RayTrace.Initialize();
    }

    // ============================================================
    // OnTick - Aim logic
    // ============================================================
    private void OnTick()
    {
        // RayTrace lazy init
        if (!RayTrace.RayTrace.IsInitialized)
            RayTrace.RayTrace.Initialize();

        _debugTickCounter++;

        foreach (var player in Utilities.GetPlayers())
        {
            if (player == null || !player.IsValid || player.PawnIsAlive != true || !_authorizedPlayers.Contains(player.SteamID))
                continue;

            var playerPawn = player.PlayerPawn.Value;
            if (playerPawn == null || playerPawn.AbsOrigin == null) continue;

            bool showDebug = _debugPlayers.Contains(player.SteamID) && (_debugTickCounter % 64 == 0);

            // Weapon check
            var activeWeapon = playerPawn.WeaponServices?.ActiveWeapon.Value;
            if (activeWeapon != null && IsIgnoredWeapon(activeWeapon.DesignerName ?? ""))
            {
                if (showDebug) player.PrintToChat($" \x02[D] Weapon ignored: {activeWeapon.DesignerName}");
                continue;
            }

            // Find target
            var target = GetBestTarget(player, out float chosenAimZ);
            if (target == null || target.PlayerPawn.Value == null)
            {
                if (showDebug)
                {
                    // Show why no target was found
                    int enemyCount = 0, wallBlocked = 0, fovBlocked = 0, distBlocked = 0;
                    int myTeam = player.TeamNum;
                    float myEyeZDbg = (playerPawn.Flags & (uint)PlayerFlags.FL_DUCKING) != 0 ? 46.0f : 64.0f;
                    Vector eyePosDbg = new Vector(playerPawn.AbsOrigin.X, playerPawn.AbsOrigin.Y, playerPawn.AbsOrigin.Z + myEyeZDbg);
                    QAngle curDbg = playerPawn.V_angle ?? playerPawn.EyeAngles ?? new QAngle(0, 0, 0);
                    Vector fwdDbg = AngleToForward(curDbg);
                    
                    foreach (var e in Utilities.GetPlayers().Where(p => p.IsValid && p.PawnIsAlive && p.TeamNum != myTeam))
                    {
                        var ep = e.PlayerPawn.Value;
                        if (ep?.AbsOrigin == null) continue;
                        enemyCount++;
                        float eez = ep.ViewOffset.Z; if (eez < 30f) eez = 64f;
                        Vector eh = new Vector(ep.AbsOrigin.X, ep.AbsOrigin.Y, ep.AbsOrigin.Z + eez);
                        float dist = GetDistance(eyePosDbg, eh);
                        if (dist > GetMaxDistance()) { distBlocked++; continue; }
                        if (IsWallBetween(player, e)) { wallBlocked++; continue; }
                        Vector dir = Normalize(eh - eyePosDbg);
                        float dot = Dot(fwdDbg, dir);
                        float ang = MathF.Acos(Math.Clamp(dot, -1f, 1f)) * (180f / MathF.PI);
                        if (ang > GetFOV() / 2f) { fovBlocked++; }
                    }
                    player.PrintToChat($" \x02[D] No target! Enemies:{enemyCount} Wall:{wallBlocked} FOV:{fovBlocked} Dist:{distBlocked}");
                }
                continue;
            }

            if (showDebug) player.PrintToChat($" \x04[D] Target: {target.PlayerName}");

            // Reset Recoil + Spread (AimPunch features removed in latest CS2 updates)
            var aimPunchServices = playerPawn.AimPunchServices;
            if (aimPunchServices != null)
            {
                aimPunchServices.PredictableBaseAngle.X = 0;
                aimPunchServices.PredictableBaseAngle.Y = 0;
                aimPunchServices.PredictableBaseAngle.Z = 0;

                aimPunchServices.PredictableBaseAngleVel.X = 0;
                aimPunchServices.PredictableBaseAngleVel.Y = 0;
                aimPunchServices.PredictableBaseAngleVel.Z = 0;

                aimPunchServices.PredictableBaseTick = -1;
                aimPunchServices.PredictableBaseTickInterpAmount = 0;

                aimPunchServices.UnpredictableBaseAngle.X = 0;
                aimPunchServices.UnpredictableBaseAngle.Y = 0;
                aimPunchServices.UnpredictableBaseAngle.Z = 0;
                aimPunchServices.UnpredictableBaseTick = -1;
            }
            // Reset weapon spread (accuracy penalty)
            var weapon = playerPawn.WeaponServices?.ActiveWeapon?.Value;
            if (weapon != null)
            {
                var csWeapon = weapon.As<CCSWeaponBase>();
                if (csWeapon != null)
                    csWeapon.AccuracyPenalty = 0;
            }

            // Current angles
            QAngle currentAngles;
            if (_lastAimAngles.TryGetValue(player.SteamID, out var lastAngle))
                currentAngles = lastAngle;
            else
                currentAngles = playerPawn.V_angle ?? playerPawn.EyeAngles ?? new QAngle(0, 0, 0);

            // Eye position
            float myEyeZ = (playerPawn.Flags & (uint)PlayerFlags.FL_DUCKING) != 0 ? 46.0f : 64.0f;
            Vector eyePos = new Vector(playerPawn.AbsOrigin.X, playerPawn.AbsOrigin.Y, playerPawn.AbsOrigin.Z + myEyeZ);

            var targetPawn = target.PlayerPawn.Value;

            Vector velocity = targetPawn.AbsVelocity ?? new Vector(0, 0, 0);
            Vector targetPos = targetPawn.AbsOrigin!;
            Vector predictedPos = new Vector(
                targetPos.X + velocity.X * PredictionFactor,
                targetPos.Y + velocity.Y * PredictionFactor,
                targetPos.Z + velocity.Z * PredictionFactor
            );

            // Z returned by GetBestTarget: head Z if head is clear, chest Z if head is blocked but chest is clear
            Vector targetHead = new Vector(predictedPos.X, predictedPos.Y, predictedPos.Z + chosenAimZ);
            QAngle targetAngle = CalculateAngle(eyePos, targetHead);

            // Smooth
            float smoothFactor = _config?.SmoothFactor ?? 0.5f;
            float pitchDiff = MathF.Abs(targetAngle.X - currentAngles.X);
            if (pitchDiff > 30f)
                smoothFactor = MathF.Min(1.0f, smoothFactor + (pitchDiff - 30f) / 60f * 0.5f);

            QAngle finalAngle = LerpAngle(currentAngles, targetAngle, smoothFactor);

            // Apply angles
            if (_snapViewAnglesLoaded && _snapViewAngles != null)
            {
                try
                {
                    _snapViewAngles.Invoke(playerPawn, finalAngle);
                    if (showDebug) player.PrintToChat($" \x04[D] SnapViewAngles OK p:{finalAngle.X:F1} y:{finalAngle.Y:F1}");
                }
                catch (Exception ex)
                {
                    // Fallback to Teleport if SnapViewAngles fails
                    if (showDebug) player.PrintToChat($" \x02[D] SnapViewAngles ERROR: {ex.Message}");
                    playerPawn.Teleport(playerPawn.AbsOrigin!, finalAngle, playerPawn.AbsVelocity!);
                    if (playerPawn.AbsRotation != null)
                        playerPawn.AbsRotation.X = 0;
                }
            }
            else
            {
                playerPawn.Teleport(playerPawn.AbsOrigin!, finalAngle, playerPawn.AbsVelocity!);
                if (playerPawn.AbsRotation != null)
                    playerPawn.AbsRotation.X = 0;
                if (showDebug) player.PrintToChat($" \x04[D] Teleport p:{finalAngle.X:F1} y:{finalAngle.Y:F1}");
            }

            _lastAimAngles[player.SteamID] = new QAngle(finalAngle.X, finalAngle.Y, 0);
        }
    }

    // ============================================================
    // Wall Check
    // InteractsExclude=0 is used (official FUNPLAY API compliant)
    // Trace hits everything, filtering is done on C# side
    // ============================================================
    
    
    // Known wall entities (only these count as walls)
    private static bool IsWallEntity(string name)
    {
        // World geometry
        if (name.StartsWith("worldent", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("world", StringComparison.OrdinalIgnoreCase)) return true;
        // Brush entities
        if (name.StartsWith("func_wall", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("func_brush", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("func_breakable", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("func_door", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("func_rotating", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.StartsWith("func_lod", StringComparison.OrdinalIgnoreCase)) return true;
        // Static props (act like walls)
        if (name.StartsWith("prop_static", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    
    
    /// <summary>
    /// Performs a single ray trace and returns whether the result is a wall.
    /// true = wall exists, false = no wall (path clear)
    /// 
    /// Strategy: Only KNOWN wall entities are considered "walls".
    /// Unknown entities are treated as "not a wall" (safe side).
    /// </summary>
    private bool SingleTrace(Vector from, Vector to, IntPtr skipHandle)
    {
        if (!RayTrace.RayTrace.TraceWall(from, to, skipHandle, out var result))
            return false; // Trace failed = assume no wall

        // AllSolid: start point is inside a solid
        if (result.IsAllSolid) return false;
        
        // Fraction >= 0.97 = almost reached target, no obstacle
        if (result.Fraction >= 0.97f) return false;
        
        // Fraction < 0.97 = hit something
        
        // HitEntity is zero → world geometry (brush/worldspawn) → WALL
        if (result.HitEntity == nint.Zero)
            return true;
        
        // HitEntity exists → check entity type
        try
        {
            var hitEnt = new CEntityInstance(result.HitEntity);
            if (hitEnt == null || !hitEnt.IsValid)
                return false; // Invalid entity → assume not a wall
            
            string name = hitEnt.DesignerName ?? "";
            
            // Empty name → probably world geometry → WALL
            if (string.IsNullOrEmpty(name))
                return true;
            
            // Only known wall entities → WALL
            if (IsWallEntity(name))
                return true;
            
            // EVERYTHING else → NOT A WALL (player, trigger, prop, weapon, etc)
            return false;
        }
        catch 
        { 
            return false; // Exception → assume not a wall
        }
    }

    // Chest height: 60% of head Z (shoulder/chest level relative to Z axis)
    private const float ChestFactor = 0.6f;

    /// <summary>
    /// Returns the visible aim point Z offset of the target.
    /// Trace to head first, if visible return head Z; if blocked trace to chest, if visible return chest Z.
    /// If both are blocked return null = target cannot be aimed.
    /// If RayTrace is not loaded, be permissive: return head Z (old behavior).
    /// </summary>
    private float? GetVisibleAimZ(CCSPlayerController player, CCSPlayerController target)
    {
        var playerPawn = player.PlayerPawn.Value;
        var targetPawn = target.PlayerPawn.Value;

        if (playerPawn?.AbsOrigin == null || targetPawn?.AbsOrigin == null) return null;

        float targetEyeZ = targetPawn.ViewOffset.Z;
        if (targetEyeZ < 30.0f) targetEyeZ = 64.0f;

        // If RayTrace is not present, old behavior: aim at head, no wall check
        if (!RayTrace.RayTrace.IsInitialized)
            return targetEyeZ;

        float eyeZ = (playerPawn.Flags & (uint)PlayerFlags.FL_DUCKING) != 0 ? 46.0f : 64.0f;

        Vector startPos = new Vector(
            playerPawn.AbsOrigin.X,
            playerPawn.AbsOrigin.Y,
            playerPawn.AbsOrigin.Z + eyeZ
        );

        float tx = targetPawn.AbsOrigin.X;
        float ty = targetPawn.AbsOrigin.Y;
        float tz = targetPawn.AbsOrigin.Z;
        IntPtr skipHandle = playerPawn.Handle;

        try
        {
            // 1) Head: if visible, aim directly at head (1 trace)
            Vector headPos = new Vector(tx, ty, tz + targetEyeZ);
            if (!SingleTrace(startPos, headPos, skipHandle))
                return targetEyeZ;

            // 2) Head blocked, try chest (2nd trace)
            float chestZ = targetEyeZ * ChestFactor;
            Vector chestPos = new Vector(tx, ty, tz + chestZ);
            if (!SingleTrace(startPos, chestPos, skipHandle))
                return chestZ;

            // Both blocked → target not visible
            return null;
        }
        catch { return null; }
    }

    // Old API: only for debug stats (OnTick debug branch)
    private bool IsWallBetween(CCSPlayerController player, CCSPlayerController target)
        => GetVisibleAimZ(player, target) == null;

    // ============================================================
    // Target Selection
    // ============================================================
    private CCSPlayerController? GetBestTarget(CCSPlayerController player, out float aimZ)
    {
        CCSPlayerController? bestTarget = null;
        float bestScore = float.MaxValue;
        float bestAimZ = 64.0f;
        aimZ = 64.0f;

        var playerPawn = player.PlayerPawn.Value;
        if (playerPawn?.AbsOrigin == null) return null;

        QAngle currentAngles = playerPawn.V_angle ?? playerPawn.EyeAngles ?? new QAngle(0, 0, 0);
        float myEyeZ = (playerPawn.Flags & (uint)PlayerFlags.FL_DUCKING) != 0 ? 46.0f : 64.0f;
        Vector eyePos = new Vector(playerPawn.AbsOrigin.X, playerPawn.AbsOrigin.Y, playerPawn.AbsOrigin.Z + myEyeZ);

        Vector forward = AngleToForward(currentAngles);
        int playerTeam = player.TeamNum;

        foreach (var enemy in Utilities.GetPlayers()
            .Where(p => p.IsValid && p.PawnIsAlive && p.TeamNum != playerTeam))
        {
            var enemyPawn = enemy.PlayerPawn.Value;
            if (enemyPawn?.AbsOrigin == null) continue;

            float enemyEyeZ = enemyPawn.ViewOffset.Z;
            if (enemyEyeZ < 30.0f) enemyEyeZ = 64.0f;
            Vector enemyHead = new Vector(enemyPawn.AbsOrigin.X, enemyPawn.AbsOrigin.Y, enemyPawn.AbsOrigin.Z + enemyEyeZ);

            float dist = GetDistance(eyePos, enemyHead);
            if (dist > GetMaxDistance()) continue;

            // FOV check (cheaper than raytrace, do this first)
            Vector dir = Normalize(enemyHead - eyePos);
            float dotProduct = Dot(forward, dir);
            float angle = MathF.Acos(Math.Clamp(dotProduct, -1.0f, 1.0f)) * (180.0f / MathF.PI);
            if (angle > GetFOV() / 2.0f) continue;

            // Visibility: is head or chest clear?
            float? visibleZ = GetVisibleAimZ(player, enemy);
            if (visibleZ == null) continue;

            float score = angle + (dist / GetMaxDistance());
            if (score < bestScore)
            {
                bestScore = score;
                bestTarget = enemy;
                bestAimZ = visibleZ.Value;
            }
        }
        aimZ = bestAimZ;
        return bestTarget;
    }

    // ============================================================
    // Commands
    // ============================================================
    [ConsoleCommand("css_tracetest", "RayTrace diagnostic command")]
    public void OnTraceTestCommand(CCSPlayerController? player, CommandInfo commandInfo)
    {
        if (player == null || !player.IsValid) return;
        var pawn = player.PlayerPawn.Value;
        if (pawn?.AbsOrigin == null) return;

        player.PrintToChat($" \x01[\x04Trace\x01] FUNPLAY Ray-Trace: {(RayTrace.RayTrace.IsInitialized ? "\x04ACTIVE" : "\x02DISABLED")}");

        if (!RayTrace.RayTrace.IsInitialized)
        {
            player.PrintToChat($" \x02[Error]\x01 {RayTrace.RayTrace.InitError ?? "Unknown"}");
            return;
        }

        Vector eyePos = new Vector(pawn.AbsOrigin.X, pawn.AbsOrigin.Y, pawn.AbsOrigin.Z + pawn.ViewOffset.Z);
        Vector forward = new Vector();
        var viewAngle = pawn.V_angle ?? pawn.EyeAngles;
        NativeAPI.AngleVectors(viewAngle!.Handle, forward.Handle, nint.Zero, nint.Zero);
        Vector endPos = new Vector(eyePos.X + forward.X * 3000, eyePos.Y + forward.Y * 3000, eyePos.Z + forward.Z * 3000);

        bool ok = RayTrace.RayTrace.TraceWallDebug(eyePos, endPos, pawn.Handle, out var r);

        string hitEntity = "-";
        if (ok && r.DidHit && r.HitEntity != nint.Zero)
        {
            try
            {
                var ent = new CEntityInstance(r.HitEntity);
                if (ent != null && ent.IsValid) hitEntity = ent.DesignerName ?? "?";
            }
            catch { hitEntity = "err"; }
        }

        string platform = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "WIN" : "LNX";
        player.PrintToChat($" \x04--- TRACE RESULTS [{platform}] ---");
        player.PrintToChat($" \x01Fraction: \x04{(ok ? r.Fraction.ToString("F4") : "ERROR")}");
        player.PrintToChat($" \x01Hit Entity: \x04{hitEntity}");
        player.PrintToChat($" \x01AllSolid: \x04{(ok ? r.IsAllSolid.ToString() : "-")}");
        if (ok) player.PrintToChat($" \x01EndPos: \x04{r.EndPosX:F0},{r.EndPosY:F0},{r.EndPosZ:F0}");
        player.PrintToChat($" \x01Frac < 1.0 = \x02wall \x01| >= 1.0 = \x04clear");
    }

    [ConsoleCommand("css_traceenemy", "Trace to nearest enemy - debug")]
    public void OnTraceEnemyCommand(CCSPlayerController? player, CommandInfo commandInfo)
    {
        if (player == null || !player.IsValid) return;
        var pawn = player.PlayerPawn.Value;
        if (pawn?.AbsOrigin == null) return;

        if (!RayTrace.RayTrace.IsInitialized)
        {
            player.PrintToChat($" \x02[Error]\x01 RayTrace not loaded");
            return;
        }

        float myEyeZ = (pawn.Flags & (uint)PlayerFlags.FL_DUCKING) != 0 ? 46.0f : 64.0f;
        Vector eyePos = new Vector(pawn.AbsOrigin.X, pawn.AbsOrigin.Y, pawn.AbsOrigin.Z + myEyeZ);
        int myTeam = player.TeamNum;

        // Find nearest enemy
        CCSPlayerController? nearest = null;
        float nearestDist = float.MaxValue;
        foreach (var enemy in Utilities.GetPlayers().Where(p => p.IsValid && p.PawnIsAlive && p.TeamNum != myTeam))
        {
            var ep = enemy.PlayerPawn.Value;
            if (ep?.AbsOrigin == null) continue;
            float d = GetDistance(eyePos, ep.AbsOrigin);
            if (d < nearestDist) { nearestDist = d; nearest = enemy; }
        }

        if (nearest == null)
        {
            player.PrintToChat($" \x02Enemy not found");
            return;
        }

        var targetPawn = nearest.PlayerPawn.Value!;
        float targetEyeZ = targetPawn.ViewOffset.Z;
        if (targetEyeZ < 30.0f) targetEyeZ = 64.0f;
        float tx = targetPawn.AbsOrigin!.X, ty = targetPawn.AbsOrigin.Y, tz = targetPawn.AbsOrigin.Z;

        player.PrintToChat($" \x04=== TRACE TO ENEMY ({nearest.PlayerName}) ===");
        player.PrintToChat($" \x01Distance: \x04{nearestDist:F0}\x01 units");

        // 3 traces: head, chest, pelvis
        string[] labels = { "HEAD", "CHEST", "PELVIS" };
        float[] multipliers = { 1.0f, 0.6f, 0.35f };

        for (int i = 0; i < 3; i++)
        {
            Vector target = new Vector(tx, ty, tz + targetEyeZ * multipliers[i]);
            
            bool ok = RayTrace.RayTrace.TraceWall(eyePos, target, pawn.Handle, out var r);

            string entName = "-";
            if (ok && r.HitEntity != nint.Zero)
            {
                try
                {
                    var ent = new CEntityInstance(r.HitEntity);
                    if (ent != null && ent.IsValid) entName = ent.DesignerName ?? "(empty)";
                    else entName = "(invalid)";
                }
                catch { entName = "(err)"; }
            }
            else if (ok && r.HitEntity == nint.Zero && r.Fraction < 0.97f)
            {
                entName = "(worldspawn)";
            }

            string fracStr = ok ? r.Fraction.ToString("F3") : "FAIL";
            bool isWall = ok && r.Fraction < 0.97f && (r.HitEntity == nint.Zero || IsWallEntity(entName));
            string wallStr = isWall ? "\x02WALL" : "\x04CLEAR";
            
            player.PrintToChat($" \x01{labels[i]}: frac=\x04{fracStr}\x01 ent=\x04{entName}\x01 → {wallStr}");
        }

        bool wallBetween = IsWallBetween(player, nearest);
        player.PrintToChat($" \x01Result: {(wallBetween ? "\x02WALL PRESENT - no lock" : "\x04PATH CLEAR - locks")}");
    }

    [ConsoleCommand("css_tracediag", "RayTrace diagnostic - tests different masks")]
    public void OnTraceDiagCommand(CCSPlayerController? player, CommandInfo commandInfo)
    {
        if (player == null || !player.IsValid) return;
        var pawn = player.PlayerPawn.Value;
        if (pawn?.AbsOrigin == null) return;

        string platform = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "WIN" : "LNX";
        player.PrintToChat($" \x04=== TRACE DIAGNOSTIC [{platform}] ===");

        if (!RayTrace.RayTrace.IsInitialized)
        {
            player.PrintToChat($" \x02[Error]\x01 RayTrace not loaded: {RayTrace.RayTrace.InitError ?? "?"}");
            return;
        }

        Vector eyePos = new Vector(pawn.AbsOrigin.X, pawn.AbsOrigin.Y, pawn.AbsOrigin.Z + pawn.ViewOffset.Z);
        Vector forward = new Vector();
        var viewAngle = pawn.V_angle ?? pawn.EyeAngles;
        NativeAPI.AngleVectors(viewAngle!.Handle, forward.Handle, nint.Zero, nint.Zero);
        Vector endPos = new Vector(eyePos.X + forward.X * 3000, eyePos.Y + forward.Y * 3000, eyePos.Z + forward.Z * 3000);

        // Test 1: MASK_SHOT_PHYSICS (official example)
        TestMask(player, "SHOT_PHYS", (ulong)InteractionLayers.MASK_SHOT_PHYSICS, 0, eyePos, endPos, pawn.Handle);
        
        // Test 2: MASK_SHOT_FULL (includes hitboxes)
        TestMask(player, "SHOT_FULL", (ulong)InteractionLayers.MASK_SHOT_FULL, 0, eyePos, endPos, pawn.Handle);
        
        // Test 3: Solid only
        TestMask(player, "SOLID", (ulong)InteractionLayers.Solid, 0, eyePos, endPos, pawn.Handle);
        
        // Test 4: Solid + WorldGeometry
        TestMask(player, "SOLID+WG", (ulong)(InteractionLayers.Solid | InteractionLayers.WorldGeometry), 0, eyePos, endPos, pawn.Handle);
        
        // Test 5: All layers
        TestMask(player, "ALL", 0xFFFFFFFFFFFFFFFF, 0, eyePos, endPos, pawn.Handle);
    }

    private unsafe void TestMask(CCSPlayerController player, string label, ulong interactsWith, ulong interactsExclude, Vector start, Vector end, IntPtr skipHandle)
    {
        var options = new TraceOptions
        {
            InteractsWith = interactsWith,
            InteractsExclude = interactsExclude,
            DrawBeam = 0
        };

        CBaseEntity? skipEntity = null;
        if (skipHandle != IntPtr.Zero)
        {
            try { skipEntity = new CBaseEntity(skipHandle); }
            catch { }
        }

        bool ok = RayTrace.RayTrace.TraceEndShape(start, end, skipEntity, options, out var r);

        string entityName = "-";
        if (ok && r.DidHit && r.HitEntity != nint.Zero)
        {
            try
            {
                var ent = new CEntityInstance(r.HitEntity);
                if (ent != null && ent.IsValid) entityName = ent.DesignerName ?? "?";
            }
            catch { entityName = "err"; }
        }

        string fracStr = ok ? r.Fraction.ToString("F3") : "FAIL";
        string color = (ok && r.Fraction < 1.0f) ? "\x04" : "\x02";
        player.PrintToChat($" \x01{label}: {color}{fracStr}\x01 ent:\x04{entityName}");
    }

    [ConsoleCommand("css_aim", "Toggle aimbot")]
    public void OnAimCommand(CCSPlayerController? player, CommandInfo commandInfo)
    {
        if (player == null || !player.IsValid || player.IsBot) return;

        if (!AdminManager.PlayerHasPermissions(player, _config?.AdminFlag ?? "@css/generic"))
        {
            player.PrintToChat(" \x02[Error] \x01No permission.");
            return;
        }

        if (_authorizedPlayers.Contains(player.SteamID))
        {
            _authorizedPlayers.Remove(player.SteamID);
            _lastAimAngles.Remove(player.SteamID);
            player.PrintToChat(" \x01[\x02Admin\x01] Aim Assist: \x02OFF");
        }
        else
        {
            _authorizedPlayers.Add(player.SteamID);
            player.PrintToChat(" \x01[\x02Admin\x01] Aim Assist: \x04ON");
            player.PrintToChat($" \x01Method: \x04{(_snapViewAnglesLoaded ? "SnapViewAngles" : "Teleport (fallback)")}");


            if (!RayTrace.RayTrace.IsInitialized)
                RayTrace.RayTrace.Initialize();

            if (RayTrace.RayTrace.IsInitialized)
                player.PrintToChat(" \x01[\x04RayTrace\x01] Wall check: \x04ACTIVE (FUNPLAY)");
            else
                player.PrintToChat(" \x01[\x02RayTrace\x01] Wall check: \x02DISABLED");
        }
    }

    [ConsoleCommand("css_aimdebug", "Toggle aim debug mode")]
    public void OnAimDebugCommand(CCSPlayerController? player, CommandInfo commandInfo)
    {
        if (player == null || !player.IsValid || player.IsBot) return;
        if (!AdminManager.PlayerHasPermissions(player, _config?.AdminFlag ?? "@css/generic"))
        {
            player.PrintToChat(" \x02[Error] \x01No permission.");
            return;
        }

        if (_debugPlayers.Contains(player.SteamID))
        {
            _debugPlayers.Remove(player.SteamID);
            player.PrintToChat(" \x01[\x04Debug\x01] Aim debug: \x02OFF");
        }
        else
        {
            _debugPlayers.Add(player.SteamID);
            string platform = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "WIN" : "LNX";
            player.PrintToChat(" \x01[\x04Debug\x01] Aim debug: \x04ON");
            player.PrintToChat($" \x01Platform: \x04{platform}");
            player.PrintToChat($" \x01Method: \x04{(_snapViewAnglesLoaded ? "SnapViewAngles" : "Teleport")}");
            player.PrintToChat($" \x01RayTrace: \x04{(RayTrace.RayTrace.IsInitialized ? "ACTIVE" : "DISABLED")}");
            player.PrintToChat($" \x01FOV: \x04{GetFOV()} \x01MaxDist: \x04{GetMaxDistance()}");
        }
    }

    // ============================================================
    // Math
    // ============================================================
    private float GetDistance(Vector a, Vector b) =>
        MathF.Sqrt(MathF.Pow(a.X - b.X, 2) + MathF.Pow(a.Y - b.Y, 2) + MathF.Pow(a.Z - b.Z, 2));

    private QAngle CalculateAngle(Vector from, Vector to)
    {
        Vector delta = to - from;
        float hyp = MathF.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
        return new QAngle(
            Math.Clamp(MathF.Atan2(-delta.Z, hyp) * (180.0f / MathF.PI), -89f, 89f),
            MathF.Atan2(delta.Y, delta.X) * (180.0f / MathF.PI),
            0
        );
    }

    private Vector AngleToForward(QAngle angle)
    {
        float p = angle.X * (MathF.PI / 180.0f);
        float y = angle.Y * (MathF.PI / 180.0f);
        return new Vector(MathF.Cos(p) * MathF.Cos(y), MathF.Cos(p) * MathF.Sin(y), -MathF.Sin(p));
    }

    private Vector Normalize(Vector v)
    {
        float l = MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return l > 0 ? new Vector(v.X / l, v.Y / l, v.Z / l) : new Vector(0, 0, 1);
    }

    private float Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private QAngle LerpAngle(QAngle from, QAngle to, float t) => new QAngle(
        LerpFloat(from.X, to.X, t),
        LerpAngleFloat(from.Y, to.Y, t),
        0
    );

    private float LerpFloat(float from, float to, float t) => from + (to - from) * t;

    private float LerpAngleFloat(float from, float to, float t)
    {
        float diff = to - from;
        while (diff > 180f) diff -= 360f;
        while (diff < -180f) diff += 360f;
        return from + diff * t;
    }

    private bool IsIgnoredWeapon(string weaponName)
    {
        if (string.IsNullOrEmpty(weaponName)) return false;
        string name = weaponName.ToLower();
        if (name.Contains("knife") || name.Contains("bayonet")) return true;
        if (name.Contains("grenade") || name.Contains("flash") || name.Contains("smoke") ||
            name.Contains("molotov") || name.Contains("incgrenade") || name.Contains("decoy")) return true;
        if (name.Contains("taser") || name.Contains("c4")) return true;
        return false;
    }

    // ============================================================
    // Config
    // ============================================================
    private void LoadConfig()
    {
        var configPath = GetConfigPath();
        if (File.Exists(configPath))
        {
            try
            {
                string raw = File.ReadAllText(configPath);
                var lines = raw.Split('\n').Where(l => !l.TrimStart().StartsWith("//"));
                _config = JsonSerializer.Deserialize<AimbotConfig>(string.Join("\n", lines));
                if (_config == null) _config = new AimbotConfig();
            }
            catch { _config = new AimbotConfig(); }
        }
        else
        {
            _config = new AimbotConfig();
            SaveConfig();
        }

        _config.SmoothFactor = Math.Clamp(_config.SmoothFactor, 0f, 1f);
        _config.FOV = Math.Clamp(_config.FOV, 0f, 360f);
        if (_config.MaxDistance < 100f) _config.MaxDistance = 100f;
    }

    private string GetConfigPath()
    {
        var dir = Path.Combine(Server.GameDirectory, "csgo", "addons", "counterstrikesharp", "configs", "plugins", "Aimbot");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, ConfigFileName);
    }

    private void SaveConfig()
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"SmoothFactor\": {_config!.SmoothFactor.ToString(System.Globalization.CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"FOV\": {_config.FOV.ToString(System.Globalization.CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"MaxDistance\": {_config.MaxDistance.ToString(System.Globalization.CultureInfo.InvariantCulture)},");
            sb.AppendLine($"  \"AdminFlag\": \"{_config.AdminFlag}\"");
            sb.AppendLine("}");
            File.WriteAllText(GetConfigPath(), sb.ToString());
        }
        catch { }
    }

    // ============================================================
    // Cleanup
    // ============================================================
    private HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
    {
        if (@event.Userid != null)
        {
            _authorizedPlayers.Remove(@event.Userid.SteamID);
            _lastAimAngles.Remove(@event.Userid.SteamID);
        }
        return HookResult.Continue;
    }

    public override void Unload(bool hotReload)
    {
        _authorizedPlayers.Clear();
        _lastAimAngles.Clear();
        base.Unload(hotReload);
    }
}

