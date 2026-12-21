using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Rendering;

namespace Source1.R5;

/// <summary>
/// Authentic Apex Legends Warp Gate / Phase Tunnel portal (Olympus Phase Runner &amp; Kings Canyon Singh Labs Portal),
/// driven directly by the map's real <c>trigger_warp_gate</c> and <c>info_warp_gate_path_node</c> entity graph:
/// - Handles instant flash-teleports into Olympus's real underground 3D Phase Runner tunnel (<c>Z = -27,747</c>) and
///   <c>screen_flash_on_node</c> tunnel warp jumps instead of interpolating across open sky/void.
/// - Drives full Phase Tunnel screen FX (cyan-white entry/exit/node screen flashes, native Source 2 ChromaticAberration +
///   desaturated Phase ColorAdjustments + indigo Vignette, radial Phase warp speedlines via <c>Camera.Hud</c>,
///   real <c>P_phase_shift_screen</c> 1P VFX, dynamic +22° FOV warp stretch, and curve banking).
/// - Guarantees zero re-entry infinite loops via outward safe-exit offset + mandatory leave-zone hysteresis lock.
/// </summary>
[Title( "Apex Warp Portal" ), Category( "Source 1" )]
public sealed class ApexWarpPortal : Component
{
	[Property] public string GateName { get; set; } = "";
	[Property] public List<Vector3> PathNodes { get; set; } = [];
	[Property] public List<bool> FlashNodes { get; set; } = [];
	[Property] public Vector3 ExitPosition { get; set; }
	[Property] public Angles ExitAngles { get; set; }
	[Property] public float TravelSpeed { get; set; } = 3500f;
	[Property] public float TriggerRadius { get; set; } = 112f;
	[Property] public bool TeleportToFirstNode { get; set; }
	[Property] public bool IsSkyExit { get; set; }

	private static readonly List<ApexWarpPortal> AllPortals = [];
	private static readonly Dictionary<Guid, TimeSince> GlobalCooldowns = [];
	// Portals the player exited near — cannot re-trigger until the player physically leaves their clear radius!
	private static readonly Dictionary<Guid, HashSet<ApexWarpPortal>> ExitLockedPortals = [];

	// Shared local-player screen FX state (persists seamlessly through exit flash fade-out after transit completes)
	private static float _flashAlpha;
	private static float _tunnelAlpha;
	private static float _fovBoost;
	private static float _savedCameraFov = -1f;
	private static float _lastFxFrameTime = -1f;
	private static bool _anyLocalTransitActive;
	private static ChromaticAberration _phaseCA;
	private static ColorAdjustments _phaseColor;
	private static Vignette _phaseVignette;
	private static GameObject _phase1pVfxGo;

	private struct ActiveTransit
	{
		public PlayerController Player;
		public ApexTridentVehicle Trident;
		public Vector3[] Points;
		public bool[] IsTeleportJump; // true if segment i -> i+1 is an instant Phase Flash teleport (e.g. Z=-708 -> Z=-24435)!
		public float[] CumDist;
		public float TotalDist;
		public float Distance;
		public bool SavedInputControls;
		public bool SavedCollider;
		public int LastSegment;
		public float BankRoll;
		public Vector3 PrevDir;
	}

	private readonly List<ActiveTransit> _transits = [];

	protected override void OnStart()
	{
		if ( PathNodes.Count == 0 && ExitPosition == Vector3.Zero )
		{
			Enabled = false;
			return;
		}
		if ( !AllPortals.Contains( this ) )
			AllPortals.Add( this );

		// Subtle phase-portal glow light at entrance (authored portal VFX are spawned by map info_particle_system entities)
		var light = AddComponent<PointLight>();
		light.LightColor = new Color( 0.25f, 0.78f, 1.0f ) * 4.5f;
		light.Radius = 380f;
		light.Shadows = false;
	}

	protected override void OnDestroy()
	{
		AllPortals.Remove( this );
		if ( _transits.Count > 0 )
		{
			_transits.Clear();
			_anyLocalTransitActive = false;
			CleanupPhaseCameraFx( Scene );
		}
	}

	protected override void OnUpdate()
	{
		var dt = MathF.Min( Time.Delta, 0.05f );

		// 1. Check for players & Tridents entering this portal trigger!
		foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !player.IsValid() || player.IsProxy ) continue;
			if ( IsPlayerInAnyTransit( player ) ) continue;

			var trident = ApexSceneCache.GetTridents( Scene ).FirstOrDefault( v => v.IsValid() && v.IsOccupant( player ) );
			var checkPos = trident.IsValid() ? trident.WorldPosition : player.WorldPosition + Vector3.Up * 36f;
			var dist = Vector3.DistanceBetween( checkPos, WorldPosition );
			var radius = trident.IsValid() ? TriggerRadius + 70f : TriggerRadius;

			// Enforce mandatory leave-zone hysteresis: if the player exited near this portal, unlock it ONLY after
			// they physically move clearly outside its trigger zone (prevents infinite re-entry loops!).
			var pid = player.GameObject.Id;
			if ( ExitLockedPortals.TryGetValue( pid, out var locked ) && locked.Contains( this ) )
			{
				if ( dist >= radius + 135f )
					locked.Remove( this );
				continue;
			}

			if ( GlobalCooldowns.TryGetValue( pid, out var cd ) && cd < 2.2f )
				continue;

			if ( dist <= radius )
				BeginTransit( player, trident );
		}

		// 2. Advance active phase transits along the exact underground tunnel spline (with instant flash-teleports across huge jumps)!
		for ( var i = _transits.Count - 1; i >= 0; i-- )
		{
			var t = _transits[i];
			if ( !t.Player.IsValid() )
			{
				_transits.RemoveAt( i );
				continue;
			}

			var speed = MathF.Max( 1200f, TravelSpeed );
			t.Distance += speed * dt;

			if ( t.Distance >= t.TotalDist )
			{
				FinishTransit( t );
				_transits.RemoveAt( i );
				continue;
			}

			var (pos, dir, seg) = SampleSpline( t.Points, t.IsTeleportJump, t.CumDist, t.Distance );
			if ( seg != t.LastSegment )
			{
				var prevSeg = t.LastSegment;
				t.LastSegment = seg;
				var hitFlashNode = (seg < FlashNodes.Count && FlashNodes[seg])
					|| (prevSeg >= 0 && prevSeg < t.IsTeleportJump.Length && t.IsTeleportJump[prevSeg]);
				if ( hitFlashNode )
				{
					_flashAlpha = 1.0f;
					ApexMilesPlayer.Play( "PhaseGate_Enter_1p", t.Player.GameObject, world: false, volume: 0.85f );
					ApexEffects.SpawnExplosion( Scene, pos, new Color( 0.45f, 0.85f, 1f ), 220f, 0.25f );
				}
			}

			// Subtle lateral banking roll into Phase Runner tunnel curves
			var targetRoll = 0f;
			if ( t.PrevDir.LengthSquared > 0.01f && dir.LengthSquared > 0.01f )
			{
				var crossZ = t.PrevDir.x * dir.y - t.PrevDir.y * dir.x;
				targetRoll = Math.Clamp( crossZ * 95f, -14f, 14f );
			}
			t.BankRoll = MathX.Lerp( t.BankRoll, targetRoll, MathF.Min( 1f, dt * 6f ) );
			t.PrevDir = dir;

			if ( t.Trident.IsValid() )
			{
				t.Trident.WorldPosition = pos;
				if ( dir.LengthSquared > 1e-4f )
					t.Trident.WorldRotation = Rotation.LookAt( dir.WithZ( 0 ).LengthSquared > 1e-4f ? dir.WithZ( 0 ).Normal : Vector3.Forward, Vector3.Up );
			}
			else
			{
				t.Player.WorldPosition = pos - Vector3.Up * 36f;
				if ( t.Player.Body.IsValid() ) t.Player.Body.Velocity = Vector3.Zero;
				if ( dir.LengthSquared > 1e-4f )
				{
					var targetAng = Rotation.LookAt( dir, Vector3.Up ).Angles();
					t.Player.EyeAngles = Angles.Lerp(
						t.Player.EyeAngles,
						new Angles( Math.Clamp( targetAng.pitch, -50f, 50f ), targetAng.yaw, t.BankRoll ),
						MathF.Min( 1f, dt * 10f ) );
				}
			}

			_transits[i] = t;
		}

		// 3. Drive shared Phase Tunnel Screen FX + Post-Process + FOV stretch once per frame!
		UpdateSharedScreenFx( dt );
	}

	private static bool IsPlayerInAnyTransit( PlayerController player )
	{
		for ( var i = 0; i < AllPortals.Count; i++ )
		{
			var p = AllPortals[i];
			if ( !p.IsValid() ) continue;
			for ( var j = 0; j < p._transits.Count; j++ )
				if ( p._transits[j].Player == player )
					return true;
		}
		return false;
	}

	private void BeginTransit( PlayerController player, ApexTridentVehicle trident )
	{
		var pts = new List<Vector3>();
		if ( !TeleportToFirstNode )
			pts.Add( trident.IsValid() ? trident.WorldPosition : player.WorldPosition + Vector3.Up * 36f );
		foreach ( var n in PathNodes )
			pts.Add( n );

		// Only append ExitPosition to the spline if we do NOT teleport out of an underground tunnel
		// (Olympus tunnel sits at Z=-27,747 while exits are at Z=-3,920 -> instant flash-teleport on exit!).
		var finalExit = ExitPosition != Vector3.Zero ? ExitPosition : (pts.Count > 0 ? pts[^1] : WorldPosition);
		var tunnelTeleportExit = TeleportToFirstNode || (pts.Count > 0 && Vector3.DistanceBetween( pts[^1], finalExit ) > 3500f);
		if ( !tunnelTeleportExit && (pts.Count == 0 || Vector3.DistanceBetween( pts[^1], finalExit ) > 24f) )
			pts.Add( finalExit );

		if ( pts.Count == 0 )
			pts.Add( WorldPosition );
		if ( pts.Count == 1 )
			pts.Add( pts[0] + ExitAngles.Forward * 128f );

		// Detect teleport-jump segments (e.g. Olympus outside_00 node[2] Z=-708 [FLASH] -> node[3] Z=-24,435):
		// give teleport jumps 0 spline travel distance so the player instantly flashes into the real underground tunnel!
		var jumps = new bool[pts.Count - 1];
		var cum = new float[pts.Count];
		for ( var i = 1; i < pts.Count; i++ )
		{
			var segDist = Vector3.DistanceBetween( pts[i - 1], pts[i] );
			var zJump = MathF.Abs( pts[i].z - pts[i - 1].z );
			var prevIdx = TeleportToFirstNode ? (i - 1) : (i - 2);
			var isFlash = prevIdx >= 0 && prevIdx < FlashNodes.Count && FlashNodes[prevIdx];
			if ( zJump > 6000f || (isFlash && segDist > 4000f) )
			{
				jumps[i - 1] = true;
				cum[i] = cum[i - 1] + 1f; // instant flash-step across the warp seam!
			}
			else
			{
				cum[i] = cum[i - 1] + MathF.Max( 1f, segDist );
			}
		}

		var initDir = pts.Count >= 2 ? (pts[1] - pts[0]).Normal : Vector3.Forward;
		var transit = new ActiveTransit
		{
			Player = player,
			Trident = trident,
			Points = pts.ToArray(),
			IsTeleportJump = jumps,
			CumDist = cum,
			TotalDist = MathF.Max( 10f, cum[^1] ),
			Distance = 0f,
			LastSegment = -1,
			PrevDir = initDir,
		};

		if ( !trident.IsValid() )
		{
			transit.SavedInputControls = player.UseInputControls;
			player.UseInputControls = false;
			if ( player.Components.Get<Collider>() is { IsValid: true } col )
			{
				transit.SavedCollider = col.Enabled;
				col.Enabled = false;
			}
			if ( player.Body.IsValid() )
			{
				player.Body.Velocity = Vector3.Zero;
				player.Body.MotionEnabled = false;
			}
			player.WorldPosition = pts[0] - Vector3.Up * 36f;
			if ( initDir.LengthSquared > 1e-4f )
			{
				var a = Rotation.LookAt( initDir, Vector3.Up ).Angles();
				player.EyeAngles = new Angles( Math.Clamp( a.pitch, -45f, 45f ), a.yaw, 0f );
			}
		}
		else
		{
			trident.WorldPosition = pts[0];
		}

		GlobalCooldowns[player.GameObject.Id] = 0;
		_transits.Add( transit );

		// Trigger blinding Phase Entry Flash + Tunnel Screen FX + 1P Phase Shift VFX!
		_flashAlpha = 1.0f;
		_anyLocalTransitActive = true;
		EnsurePhaseCameraFx( Scene );

		ApexMilesPlayer.Play( "PhaseGate_Enter_1p", player.GameObject, world: false, volume: 0.95f );
		ApexEffects.SpawnExplosion( Scene, WorldPosition, new Color( 0.35f, 0.78f, 1.0f ), 240f, 0.35f );
	}

	private void FinishTransit( ActiveTransit t )
	{
		var exitPos = ExitPosition != Vector3.Zero ? ExitPosition : t.Points[^1];
		var exitFwd = ExitAngles.Forward.WithZ( 0 );
		if ( exitFwd.LengthSquared < 0.01f && t.Points.Length >= 2 )
			exitFwd = (t.Points[^1] - t.Points[^2]).WithZ( 0 );
		exitFwd = exitFwd.LengthSquared > 0.01f ? exitFwd.Normal : Vector3.Forward;

		// Push the player clearly OUTWARD in front of the destination portal mouth so they never overlap its trigger!
		var safeExit = IsSkyExit ? exitPos : (exitPos + exitFwd * 105f + Vector3.Up * 16f);
		for ( var p = 0; p < AllPortals.Count; p++ )
		{
			var gate = AllPortals[p];
			if ( !gate.IsValid() ) continue;
			var delta = safeExit - gate.WorldPosition;
			var minClear = gate.TriggerRadius + 95f;
			if ( delta.Length < minClear )
			{
				var pushDir = delta.WithZ( 0 ).LengthSquared > 1f ? delta.WithZ( 0 ).Normal : exitFwd;
				safeExit = gate.WorldPosition + pushDir * minClear + Vector3.Up * 16f;
			}
		}

		// Lock ALL nearby portals until the player physically walks away from them (100% eliminates infinite loops!).
		var pid = t.Player.GameObject.Id;
		GlobalCooldowns[pid] = 0;
		if ( !ExitLockedPortals.TryGetValue( pid, out var locked ) )
			ExitLockedPortals[pid] = locked = [];
		for ( var p = 0; p < AllPortals.Count; p++ )
		{
			var gate = AllPortals[p];
			if ( gate.IsValid() && Vector3.DistanceBetween( safeExit, gate.WorldPosition ) <= gate.TriggerRadius + 300f )
				locked.Add( gate );
		}

		if ( t.Trident.IsValid() )
		{
			t.Trident.WorldPosition = safeExit + exitFwd * 48f + Vector3.Up * 12f;
			t.Trident.WorldRotation = Rotation.LookAt( exitFwd, Vector3.Up );
			t.Trident.Launch( exitFwd * 900f + Vector3.Up * 210f );
		}
		else
		{
			t.Player.WorldPosition = safeExit;
			var outYaw = ExitAngles != default ? ExitAngles.yaw : Rotation.LookAt( exitFwd, Vector3.Up ).Angles().yaw;
			t.Player.EyeAngles = new Angles( 0f, outYaw, 0f );
			t.Player.UseInputControls = t.SavedInputControls || true;
			if ( t.Player.Components.Get<Collider>() is { IsValid: true } col ) col.Enabled = t.SavedCollider || true;
			if ( t.Player.Body.IsValid() )
			{
				t.Player.Body.MotionEnabled = true;
				var launch = IsSkyExit
					? exitFwd * 650f + Vector3.Up * 380f
					: exitFwd * 520f + Vector3.Up * 165f;
				t.Player.Body.Velocity = launch;
			}
		}

		// Trigger Phase Exit Flash (smoothly fades out while tunnel post-FX decays)
		_flashAlpha = 1.0f;
		ApexMilesPlayer.Play( "PhaseGate_Exit_1p", t.Player.GameObject, world: false, volume: 0.95f );
		ApexEffects.SpawnExplosion( Scene, exitPos, new Color( 0.4f, 0.85f, 1.0f ), 260f, 0.35f );
	}

	private void UpdateSharedScreenFx( float dt )
	{
		// Only run once per frame even with 5+ portals active in the map
		if ( _lastFxFrameTime == Time.Now )
			return;
		_lastFxFrameTime = Time.Now;

		var active = false;
		for ( var i = 0; i < AllPortals.Count; i++ )
		{
			if ( AllPortals[i].IsValid() && AllPortals[i]._transits.Count > 0 )
			{
				active = true;
				break;
			}
		}
		_anyLocalTransitActive = active;

		var targetTunnel = active ? 1f : 0f;
		_tunnelAlpha = MathX.Lerp( _tunnelAlpha, targetTunnel, MathF.Min( 1f, dt * (active ? 10f : 5.5f) ) );
		_flashAlpha = MathF.Max( 0f, _flashAlpha - dt * 2.4f );
		_fovBoost = MathX.Lerp( _fovBoost, active ? 22f : 0f, MathF.Min( 1f, dt * (active ? 7f : 6f) ) );

		if ( _tunnelAlpha <= 0.005f && _flashAlpha <= 0.005f && _fovBoost <= 0.05f && !active )
		{
			_tunnelAlpha = 0f;
			_flashAlpha = 0f;
			_fovBoost = 0f;
			CleanupPhaseCameraFx( Scene );
			return;
		}

		var cam = Scene?.Camera;
		if ( !cam.IsValid() ) return;

		// 1. Dynamic Phase Tunnel FOV Warp Stretch
		if ( _savedCameraFov < 0f )
			_savedCameraFov = cam.FieldOfView;
		cam.FieldOfView = _savedCameraFov + _fovBoost;

		// 2. Native Source 2 Post-Processing (Phase Desaturation + RGB Split + Deep Indigo Void Vignette)
		EnsurePhaseCameraFx( Scene );
		if ( _phaseCA.IsValid() )
		{
			_phaseCA.Enabled = true;
			_phaseCA.Scale = 1.65f * _tunnelAlpha + 1.2f * _flashAlpha;
			_phaseCA.Offset = new Vector3( 1.6f, 0f, -1.6f );
		}
		if ( _phaseColor.IsValid() )
		{
			_phaseColor.Enabled = true;
			_phaseColor.Blend = Math.Clamp( _tunnelAlpha * 0.92f + _flashAlpha * 0.5f, 0f, 1f );
			_phaseColor.Saturation = MathX.Lerp( 1f, 0.22f, _tunnelAlpha );
			_phaseColor.Contrast = MathX.Lerp( 1f, 1.24f, _tunnelAlpha );
			_phaseColor.Brightness = 1f + _flashAlpha * 1.15f;
		}
		if ( _phaseVignette.IsValid() )
		{
			_phaseVignette.Enabled = true;
			_phaseVignette.Color = new Color( 0.08f, 0.32f, 0.92f, 1f );
			_phaseVignette.Intensity = 0.72f * _tunnelAlpha;
			_phaseVignette.Smoothness = 0.52f;
			_phaseVignette.Roundness = 0.85f;
		}

		// 3. Full-Screen Radial Phase Tunnel Warp Streaks & Blinding Cyan-White Flash via modern Camera.BeginHud()!
		using var painter = cam.BeginHud();
		DrawPhaseTunnelHudOverlay( painter, Screen.Width, Screen.Height, _tunnelAlpha, _flashAlpha );
	}

	private static void EnsurePhaseCameraFx( Scene scene )
	{
		var cam = scene?.Camera;
		if ( !cam.IsValid() ) return;
		var camGo = cam.GameObject;

		if ( !_phaseCA.IsValid() )
		{
			_phaseCA = camGo.AddComponent<ChromaticAberration>();
			_phaseCA.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		}
		if ( !_phaseColor.IsValid() )
		{
			_phaseColor = camGo.AddComponent<ColorAdjustments>();
			_phaseColor.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		}
		if ( !_phaseVignette.IsValid() )
		{
			_phaseVignette = camGo.AddComponent<Vignette>();
			_phaseVignette.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		}
		if ( !_phase1pVfxGo.IsValid() && _anyLocalTransitActive )
		{
			_phase1pVfxGo = new GameObject( camGo, true, "apex_phase_tunnel_1p_vfx" );
			_phase1pVfxGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_phase1pVfxGo.LocalPosition = Vector3.Forward * 18f;
			var vfx = _phase1pVfxGo.AddComponent<ApexVfxPlayer>();
			vfx.EffectName = "P_phase_shift_screen";
			vfx.FirstPerson = true;
			vfx.Anchor = _phase1pVfxGo;
			vfx.Loop = true;
		}
	}

	private static void CleanupPhaseCameraFx( Scene scene )
	{
		if ( _savedCameraFov > 0f && scene?.Camera is { IsValid: true } cam )
			cam.FieldOfView = _savedCameraFov;
		_savedCameraFov = -1f;

		if ( _phaseCA.IsValid() ) _phaseCA.Destroy();
		if ( _phaseColor.IsValid() ) _phaseColor.Destroy();
		if ( _phaseVignette.IsValid() ) _phaseVignette.Destroy();
		if ( _phase1pVfxGo.IsValid() ) _phase1pVfxGo.Destroy();
		_phaseCA = null;
		_phaseColor = null;
		_phaseVignette = null;
		_phase1pVfxGo = null;
	}

	private static void DrawPhaseTunnelHudOverlay( Painter painter, float w, float h, float tunnelAlpha, float flashAlpha )
	{
		if ( w < 2f || h < 2f ) return;
		var center = new Vector2( w * 0.5f, h * 0.5f );
		var diag = MathF.Sqrt( w * w + h * h ) * 0.55f;
		var now = Time.Now;

		using var scope = painter.Scope();
		if ( tunnelAlpha > 0.01f )
		{
			// Subtle cool Phase Void veil
			painter.Stroke = Stroke.None;
			painter.Fill = Fill.Solid( new Color( 0.14f, 0.36f, 0.88f, 0.16f * tunnelAlpha ) );
			painter.Rect( new Rect( 0f, 0f, w, h ) );

			// 40 radial cyan/white/violet warp streaks rushing outward from tunnel vanishing point!
			const int StreakCount = 40;
			painter.Fill = Fill.None;
			for ( var i = 0; i < StreakCount; i++ )
			{
				var seed = i * 1.6180339f;
				var angle = (i / (float)StreakCount) * MathF.Tau + MathF.Sin( now * 1.4f + seed ) * 0.06f;
				var speed = 1.65f + (i % 5) * 0.38f;
				var phase = (now * speed + seed * 3.17f) % 1.0f;
				var r0 = diag * (0.20f + phase * phase * 0.85f);
				var len = diag * (0.12f + phase * 0.28f);
				var r1 = r0 + len;
				var dir = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) );
				var a = center + dir * r0;
				var b = center + dir * r1;
				var fade = MathF.Sin( phase * MathF.PI ) * tunnelAlpha;
				var col = (i % 3) switch
				{
					0 => new Color( 0.58f, 0.92f, 1.00f, 0.52f * fade ),
					1 => new Color( 0.86f, 0.96f, 1.00f, 0.44f * fade ),
					_ => new Color( 0.42f, 0.56f, 1.00f, 0.48f * fade ),
				};
				var width = (1.6f + phase * 4.2f) * (h / 1080f);
				painter.Stroke = Stroke.Solid( col, width );
				painter.Line( a, b );
			}
		}

		// Blinding cyan-white entry / tunnel-jump / exit Phase Flash!
		if ( flashAlpha > 0.01f )
		{
			var f = flashAlpha * flashAlpha;
			painter.Stroke = Stroke.None;
			painter.Fill = Fill.Solid( new Color( 0.72f, 0.94f, 1.0f, Math.Clamp( f * 0.92f, 0f, 0.95f ) ) );
			painter.Rect( new Rect( 0f, 0f, w, h ) );
		}
	}

	private static (Vector3 Pos, Vector3 Dir, int Seg) SampleSpline( Vector3[] pts, bool[] isJump, float[] cum, float dist )
	{
		var seg = 0;
		while ( seg + 1 < cum.Length - 1 && cum[seg + 1] <= dist ) seg++;

		// On instant teleport-jump segments (e.g. Z=-708 -> Z=-24,435 tunnel entry), snap straight to destination node!
		if ( seg < isJump.Length && isJump[seg] )
		{
			var nextDir = seg + 2 < pts.Length ? (pts[seg + 2] - pts[seg + 1]).Normal : Vector3.Forward;
			return (pts[seg + 1], nextDir, seg + 1);
		}

		var segLen = MathF.Max( 1f, cum[seg + 1] - cum[seg] );
		var u = Math.Clamp( (dist - cum[seg]) / segLen, 0f, 1f );

		// Clamp Catmull-Rom tangent handles across teleport-jump boundaries so curves never overshoot by 24,000u!
		var p1 = pts[seg];
		var p2 = pts[Math.Min( pts.Length - 1, seg + 1 )];
		var p0 = (seg > 0 && !isJump[seg - 1]) ? pts[seg - 1] : p1;
		var p3 = (seg + 2 < pts.Length && !isJump[seg + 1]) ? pts[seg + 2] : p2;

		var u2 = u * u;
		var u3 = u2 * u;
		var pos = 0.5f * (
			(2f * p1) +
			(-p0 + p2) * u +
			(2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 +
			(-p0 + 3f * p1 - 3f * p2 + p3) * u3
		);
		var tan = 0.5f * (
			(-p0 + p2) +
			2f * (2f * p0 - 5f * p1 + 4f * p2 - p3) * u +
			3f * (-p0 + 3f * p1 - 3f * p2 + p3) * u2
		);
		return (pos, tan.LengthSquared > 1e-4f ? tan.Normal : (p2 - p1).Normal, seg);
	}
}
