using System;
using Sandbox.Rendering;

namespace Respawn.R5;

/// <summary>
/// Map-placed <c>trigger_updraft</c> (Olympus / Broken Moon air shafts) and <c>trigger_skydive</c>
/// (World's Edge lava fissures &amp; geysers, Olympus, Broken Moon, E-District) brush volumes.
/// </summary>
[Title( "Apex Updraft Volume" ), Category( "Respawn" ), Hide]
public sealed class ApexUpdraftVolume : Component
{
	[Property] public Vector3 BoxMins { get; set; }
	[Property] public Vector3 BoxMaxs { get; set; }
	[Property] public List<BBox> LocalHulls { get; set; } = [];
	[Property] public bool EnterSkydive { get; set; }
	[Property] public float UpSpeed { get; set; } = 680f;
	[Property] public float ForwardSpeed { get; set; } = 240f;

	private BBox _worldAabb;
	private bool _boundsInit;
	private sealed class RideAudioState
	{
		public bool Active = true;
		public TimeSince LastSeen = 0;
		public List<SoundHandle> EnterHandles;
		public List<SoundHandle> RideHandles;
		public GameObject PlayerObj;
	}

	private readonly Dictionary<Guid, TimeSince> _cooldowns = [];
	private readonly Dictionary<Guid, RideAudioState> _activeRiders = [];
	private readonly Dictionary<Guid, TimeSince> _exitSoundCd = [];

	private void StopRiderAudio( Guid id, RideAudioState state, bool playExit )
	{
		state.Active = false;
		if ( state.EnterHandles is not null )
			foreach ( var h in state.EnterHandles )
				if ( h.IsValid() ) h.Stop( 0.15f );
		if ( state.RideHandles is not null )
			foreach ( var h in state.RideHandles )
				if ( h.IsValid() ) h.Stop( 0.15f );
		if ( playExit && state.PlayerObj.IsValid() && (!_exitSoundCd.TryGetValue( id, out var ecd ) || ecd > 0.8f) )
		{
			_exitSoundCd[id] = 0;
			ApexMilesPlayer.Play( "Nova_tac_Exit_1p", state.PlayerObj, world: false, volume: 0.60f );
		}
	}

	private void StopAllRiderAudio()
	{
		foreach ( var kv in _activeRiders )
			StopRiderAudio( kv.Key, kv.Value, playExit: false );
		_activeRiders.Clear();
	}

	protected override void OnDisabled() => StopAllRiderAudio();
	protected override void OnDestroy() => StopAllRiderAudio();

	private void EnsureBounds()
	{
		if ( _boundsInit ) return;
		_boundsInit = true;
		var wt = WorldTransform;
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		var hulls = LocalHulls is { Count: > 0 } ? LocalHulls : [new BBox( BoxMins, BoxMaxs )];
		for ( var h = 0; h < hulls.Count; h++ )
		{
			var b = hulls[h];
			for ( var i = 0; i < 8; i++ )
			{
				var c = new Vector3(
					(i & 1) != 0 ? b.Maxs.x : b.Mins.x,
					(i & 2) != 0 ? b.Maxs.y : b.Mins.y,
					(i & 4) != 0 ? b.Maxs.z : b.Mins.z );
				var wp = wt.PointToWorld( c );
				min = Vector3.Min( min, wp );
				max = Vector3.Max( max, wp );
			}
		}
		_worldAabb = new BBox( min - new Vector3( 24f ), max + new Vector3( 24f ) );
	}

	private bool ContainsPoint( Vector3 worldPos, out float heightFrac )
	{
		EnsureBounds();
		heightFrac = 0f;
		if ( worldPos.x < _worldAabb.Mins.x || worldPos.x > _worldAabb.Maxs.x
			|| worldPos.y < _worldAabb.Mins.y || worldPos.y > _worldAabb.Maxs.y
			|| worldPos.z < _worldAabb.Mins.z || worldPos.z > _worldAabb.Maxs.z )
			return false;

		var local = WorldTransform.PointToLocal( worldPos );
		if ( LocalHulls is { Count: > 0 } )
		{
			for ( var i = 0; i < LocalHulls.Count; i++ )
			{
				var b = LocalHulls[i];
				if ( local.x >= b.Mins.x - 12f && local.x <= b.Maxs.x + 12f
					&& local.y >= b.Mins.y - 12f && local.y <= b.Maxs.y + 12f
					&& local.z >= b.Mins.z - 12f && local.z <= b.Maxs.z + 12f )
				{
					var h = MathF.Max( b.Maxs.z - b.Mins.z, 1f );
					heightFrac = Math.Clamp( (local.z - b.Mins.z) / h, 0f, 1f );
					return true;
				}
			}
			return false;
		}

		if ( local.x < BoxMins.x - 12f || local.x > BoxMaxs.x + 12f
			|| local.y < BoxMins.y - 12f || local.y > BoxMaxs.y + 12f
			|| local.z < BoxMins.z - 12f || local.z > BoxMaxs.z + 12f )
			return false;

		var bh = MathF.Max( BoxMaxs.z - BoxMins.z, 1f );
		heightFrac = Math.Clamp( (local.z - BoxMins.z) / bh, 0f, 1f );
		return true;
	}

	protected override void OnFixedUpdate()
	{
		HashSet<Guid> insideNow = null;
		foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !player.IsValid() || player.IsProxy || !player.Body.IsValid() )
				continue;
			if ( ApexZiplineNetwork.IsPlayerRiding( player ) )
				continue;

			var probePos = player.WorldPosition + Vector3.Up * 36f;
			if ( !ContainsPoint( probePos, out var hFrac ) )
				continue;

			if ( EnterSkydive )
			{
				if ( _cooldowns.TryGetValue( player.GameObject.Id, out var cd ) && cd < 1.1f )
					continue;
				_cooldowns[player.GameObject.Id] = 0;

				var lookFlat = player.EyeTransform.Forward.WithZ( 0f );
				lookFlat = lookFlat.LengthSquared > 1e-4f ? lookFlat.Normal : Vector3.Forward;
				var launchVel = lookFlat * MathF.Max( ForwardSpeed, 320f ) + Vector3.Up * MathF.Max( UpSpeed, 760f );
				ApexGravityCannon.LaunchPlayer( player, launchVel, liftOffset: 24f );
				player.Components.GetOrCreate<ApexSkydiveState>().Begin( launchVel );
				ApexMilesPlayer.Play( "District_GravityMini_LaunchPad_Vertical_1p", player.GameObject, world: false, volume: 0.75f );
			}
			else
			{
				var pid = player.GameObject.Id;
				(insideNow ??= []).Add( pid );
				if ( !_activeRiders.TryGetValue( pid, out var rideAudio ) )
				{
					rideAudio = new RideAudioState { Active = true, LastSeen = 0, PlayerObj = player.GameObject };
					rideAudio.EnterHandles = ApexMilesPlayer.Play( "Nova_tac_Enter_1p", player.GameObject, world: false, volume: 0.60f, stillActive: () => rideAudio.Active );
					rideAudio.RideHandles = ApexMilesPlayer.Play( "Nova_tac_Ride_1p", player.GameObject, world: false, volume: 0.50f, loop: true, stillActive: () => rideAudio.Active );
					_activeRiders[pid] = rideAudio;
				}
				else
				{
					rideAudio.LastSeen = 0;
				}

				player.PreventGrounding( 0.18f );
				player.GroundObject = null;

				var vel = player.Body.Velocity;
				var fwd = player.EyeTransform.Forward.WithZ( 0f ).Normal;
				var right = player.EyeTransform.Right.WithZ( 0f ).Normal;
				var wish = Vector3.Zero;
				if ( Input.Down( "forward" ) ) wish += fwd;
				if ( Input.Down( "backward" ) ) wish -= fwd;
				if ( Input.Down( "right" ) ) wish += right;
				if ( Input.Down( "left" ) ) wish -= right;

				var horiz = vel.WithZ( 0f );
				if ( wish.LengthSquared > 0.01f )
					horiz = Vector3.Lerp( horiz, wish.Normal * 360f, Math.Clamp( Time.Delta * 5f, 0f, 1f ) );

				var targetUp = hFrac > 0.88f
					? MathF.Max( UpSpeed * 0.65f, 360f )
					: MathX.Lerp( vel.z, UpSpeed, Math.Clamp( Time.Delta * 8f, 0f, 1f ) );
				player.Body.Velocity = new Vector3( horiz.x, horiz.y, MathF.Max( targetUp, 380f ) );
			}
		}

		// Stop looping gravlift ride audio immediately once the player exits the updraft volume.
		if ( _activeRiders.Count > 0 )
		{
			List<Guid> exited = null;
			foreach ( var kv in _activeRiders )
			{
				if ( (insideNow is null || !insideNow.Contains( kv.Key )) && kv.Value.LastSeen > 0.10f )
					(exited ??= []).Add( kv.Key );
			}
			if ( exited is not null )
			{
				foreach ( var id in exited )
				{
					if ( _activeRiders.Remove( id, out var st ) )
						StopRiderAudio( id, st, playExit: true );
				}
			}
		}
	}
}

/// <summary>
/// Continuous waypoint mover for BSP <c>script_mover</c>/<c>script_mover_lightweight</c> entities linked to
/// <c>script_mover_path</c> node chains (e.g. World's Edge conveyor/gondola movers, E-District moving platforms).
/// Smoothly interpolates position &amp; rotation and carries players standing on top.
/// </summary>
[Title( "Apex Path Mover" ), Category( "Respawn" ), Hide]
public sealed class ApexPathMover : Component
{
	[Property] public Vector3[] Waypoints { get; set; } = [];
	[Property] public Angles[] WaypointAngles { get; set; } = [];
	[Property] public float[] Waits { get; set; } = [];
	[Property] public bool Loop { get; set; } = true;
	[Property] public float Speed { get; set; } = 100f;
	[Property] public float StartDelay { get; set; }
	[Property] public Vector3 CarryExtent { get; set; } = new Vector3( 220f, 220f, 180f );

	private int _segIndex;
	private int _dir = 1;
	private float _segDist;
	private float _waitLeft;
	private float _delayLeft;
	private bool _initialized;

	protected override void OnStart()
	{
		_delayLeft = MathF.Max( 0f, StartDelay );
		_initialized = Waypoints is { Length: >= 2 };
		if ( _initialized )
		{
			WorldPosition = Waypoints[0];
			if ( WaypointAngles is { Length: > 0 } )
				WorldRotation = WaypointAngles[0].ToRotation();
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !_initialized || Waypoints is not { Length: >= 2 } pts )
			return;

		var dt = Time.Delta;
		if ( dt <= 0f ) return;

		if ( _delayLeft > 0f )
		{
			_delayLeft -= dt;
			return;
		}

		if ( _waitLeft > 0f )
		{
			_waitLeft -= dt;
			return;
		}

		var prevPos = WorldPosition;
		var nextIdx = _segIndex + _dir;
		if ( nextIdx >= pts.Length )
		{
			if ( Loop ) nextIdx = 0;
			else { _dir = -1; nextIdx = Math.Max( 0, pts.Length - 2 ); }
		}
		else if ( nextIdx < 0 )
		{
			if ( Loop ) nextIdx = pts.Length - 1;
			else { _dir = 1; nextIdx = Math.Min( pts.Length - 1, 1 ); }
		}

		var a = pts[_segIndex];
		var b = pts[nextIdx];
		var segLen = MathF.Max( a.Distance( b ), 1f );
		var spd = MathF.Max( Speed, 10f );
		_segDist += spd * dt;

		if ( _segDist >= segLen )
		{
			_segDist = 0f;
			_segIndex = nextIdx;
			WorldPosition = b;
			if ( WaypointAngles is { Length: > 0 } angs && _segIndex < angs.Length )
				WorldRotation = angs[_segIndex].ToRotation();
			if ( Waits is { Length: > 0 } ws && _segIndex < ws.Length && ws[_segIndex] > 0.01f )
				_waitLeft = ws[_segIndex];
		}
		else
		{
			var t = Math.Clamp( _segDist / segLen, 0f, 1f );
			// Smoothstep slightly near endpoints when waiting or reversing
			var smoothT = (Waits is { Length: > 0 } && ((_segIndex < Waits.Length && Waits[_segIndex] > 0f) || (nextIdx < Waits.Length && Waits[nextIdx] > 0f)))
				? t * t * (3f - 2f * t)
				: t;
			WorldPosition = Vector3.Lerp( a, b, smoothT );
			if ( WaypointAngles is { Length: > 0 } angs && _segIndex < angs.Length && nextIdx < angs.Length )
				WorldRotation = Rotation.Slerp( angs[_segIndex].ToRotation(), angs[nextIdx].ToRotation(), smoothT );
		}

		var delta = WorldPosition - prevPos;
		if ( delta.LengthSquared < 1e-6f )
			return;

		// Carry any player standing directly on this moving platform.
		foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !player.IsValid() || player.IsProxy || !player.IsOnGround )
				continue;
			var ground = player.GroundObject;
			if ( ground.IsValid() && (ground == GameObject || ground.IsDescendant( GameObject )) )
			{
				player.WorldPosition += delta;
				continue;
			}
			var d = player.WorldPosition - prevPos;
			if ( MathF.Abs( d.x ) <= CarryExtent.x && MathF.Abs( d.y ) <= CarryExtent.y
				&& d.z >= -48f && d.z <= CarryExtent.z )
			{
				var tr = Scene.Trace.Ray( player.WorldPosition + Vector3.Up * 12f, player.WorldPosition - Vector3.Up * 24f )
					.WithoutTags( "player", "trigger" )
					.Run();
				if ( tr.Hit && tr.GameObject.IsValid() && (tr.GameObject == GameObject || tr.GameObject.IsDescendant( GameObject )) )
					player.WorldPosition += delta;
			}
		}
	}
}

/// <summary>
/// Interactive map switch / terminal (<c>script_generic_map_interactable</c> — e.g. Olympus University touchscreens
/// &amp; Horizon hologram console): swaps skins, triggers linked 3D Miles dialogue/SFX, and plays linked prop animations.
/// </summary>
[Title( "Apex Map Interactable" ), Category( "Respawn" ), Hide]
public sealed class ApexMapInteractable : Component, Component.IPressable
{
	[Property] public string PromptTitle { get; set; } = "Activate Console";
	[Property] public int DefaultSkin { get; set; }
	[Property] public int PressedSkin { get; set; } = 1;
	[Property] public float MultiUseDelay { get; set; } = 15f;
	[Property] public string AudioKey { get; set; }
	[Property] public Vector3 AudioPos { get; set; }
	[Property] public GameObject LinkedAnimObject { get; set; }
	[Property] public string DefaultAnimation { get; set; }
	[Property] public string ActiveAnimation { get; set; }

	private bool _active;
	private TimeSince _sincePressed = 999f;
	private ModelRenderer _renderer;
	private AnimationPlayer _linkedAnim;
	private string _idleClip;
	private string _activeClip;

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<ModelRenderer>();
		if ( _renderer.IsValid() && DefaultSkin > 0 )
			_renderer.MaterialGroup = $"Skin {DefaultSkin}";
	}

	private void EnsureLinkedAnim()
	{
		if ( _linkedAnim is not null || !LinkedAnimObject.IsValid() )
			return;
		var smr = LinkedAnimObject.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !smr.IsValid() || smr.Model is not { IsValid: true, IsError: false } mdl )
			return;
		var seqs = ModelSequences.Of( mdl );
		if ( seqs.All.Count == 0 )
			return;
		_idleClip = FindClip( seqs, DefaultAnimation, "idle" ) ?? seqs.All[0].Name;
		_activeClip = FindClip( seqs, ActiveAnimation, "active", "activate", "open", "play" ) ?? _idleClip;
		var list = new List<(string, bool)> { (_idleClip, true) };
		if ( _activeClip != _idleClip )
			list.Add( (_activeClip, false) );
		_linkedAnim = new AnimationPlayer();
		if ( _linkedAnim.Ensure( smr, list.ToArray(), _idleClip ) )
			_linkedAnim.Play( _idleClip );
	}

	private static string FindClip( ModelSequences seqs, params string[] keys )
	{
		foreach ( var k in keys )
		{
			if ( string.IsNullOrWhiteSpace( k ) ) continue;
			var stripped = k.Replace( "ACT_PROP_", "", StringComparison.OrdinalIgnoreCase );
			var exact = seqs.Get( k )?.Name ?? seqs.Get( stripped )?.Name;
			if ( !string.IsNullOrEmpty( exact ) ) return exact;
			var sub = seqs.All.FirstOrDefault( s => s.Name.Contains( stripped, StringComparison.OrdinalIgnoreCase ) )?.Name;
			if ( !string.IsNullOrEmpty( sub ) ) return sub;
		}
		return null;
	}

	protected override void OnUpdate()
	{
		EnsureLinkedAnim();
		_linkedAnim?.Tick();

		if ( _active && _sincePressed >= MathF.Max( MultiUseDelay, 2f ) )
		{
			_active = false;
			if ( _renderer.IsValid() )
				_renderer.MaterialGroup = DefaultSkin > 0 ? $"Skin {DefaultSkin}" : "default";
			if ( _linkedAnim is not null && !string.IsNullOrEmpty( _idleClip ) )
				_linkedAnim.Play( _idleClip, restart: true );
		}
	}

	bool IPressable.CanPress( IPressable.Event e ) => !_active;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		_active ? null : new( PromptTitle, "touch_app", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _active ) return false;
		_active = true;
		_sincePressed = 0;

		if ( _renderer.IsValid() && PressedSkin != DefaultSkin )
			_renderer.MaterialGroup = PressedSkin > 0 ? $"Skin {PressedSkin}" : "default";

		EnsureLinkedAnim();
		if ( _linkedAnim is not null && !string.IsNullOrEmpty( _activeClip ) )
			_linkedAnim.Play( _activeClip, restart: true );

		var pos = AudioPos.LengthSquared > 1f ? AudioPos : WorldPosition + Vector3.Up * 48f;
		if ( !string.IsNullOrWhiteSpace( AudioKey ) )
			ApexMilesPlayer.PlayAt( AudioKey, pos, 0.95f );
		else
			ApexMilesPlayer.PlayAt( "Door_Lootbin_Open", pos, 0.65f );

		ApexEffects.SpawnExplosion( Scene, pos, new Color( 0.25f, 0.85f, 1.0f ), 90f, 0.3f );
		return true;
	}
}

/// <summary>
/// Serializable local <c>fog_volume</c> zone preset evaluated at runtime by <see cref="ApexFogVolumeController"/>.
/// </summary>
public sealed class ApexFogZoneData
{
	public string Name { get; set; }
	public Vector3 Origin { get; set; }
	public BBox LocalBounds { get; set; }
	public int Priority { get; set; }
	public float FadeTime { get; set; } = 1.5f;
	public float StartDistance { get; set; }
	public float AttenuationDistance { get; set; } = 15000f;
	public float MaximumOpacity { get; set; } = 0.25f;
	public bool DirectionalColorEnabled { get; set; }
	public Color Color { get; set; } = Color.White;
	public Color SecondaryColor { get; set; } = Color.White;
	public Vector3 ColorDirection { get; set; } = Vector3.Forward;
	public bool HeightEnabled { get; set; }
	public float HeightOffset { get; set; }
	public float HeightGradientLength { get; set; } = 2000f;
	public Color HeightColor { get; set; } = Color.White;
}

/// <summary>
/// Smoothly blends the scene's <see cref="Fog"/> component across priority-sorted <c>fog_volume</c> brush zones
/// (caves, forests, interiors, tunnels) while always keeping <see cref="FogColorSource.Constant"/> so the skybox
/// never projects onto map geometry.
/// </summary>
[Title( "Apex Fog Volume Controller" ), Category( "Respawn" ), Hide]
public sealed class ApexFogVolumeController : Component
{
	[Property] public ApexFogZoneData DefaultFog { get; set; }
	[Property] public List<ApexFogZoneData> Zones { get; set; } = [];

	private Fog _fog;
	private ApexFogZoneData _target;
	private TimeSince _sinceEval = 10f;

	protected override void OnStart()
	{
		_fog = Components.Get<Fog>();
		_target = DefaultFog;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;
		_fog ??= Components.Get<Fog>();
		if ( !_fog.IsValid() || DefaultFog is null )
			return;

		var dt = Time.Delta;
		if ( _sinceEval >= 0.12f )
		{
			_sinceEval = 0;
			var camPos = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
			ApexFogZoneData best = null;
			var bestPrio = int.MinValue;
			var bestVol = float.MaxValue;
			if ( Zones is not null )
			{
				for ( var i = 0; i < Zones.Count; i++ )
				{
					var z = Zones[i];
					var local = camPos - z.Origin;
					if ( local.x < z.LocalBounds.Mins.x || local.x > z.LocalBounds.Maxs.x
						|| local.y < z.LocalBounds.Mins.y || local.y > z.LocalBounds.Maxs.y
						|| local.z < z.LocalBounds.Mins.z || local.z > z.LocalBounds.Maxs.z )
						continue;
					var vol = z.LocalBounds.Volume;
					if ( z.Priority > bestPrio || (z.Priority == bestPrio && vol < bestVol) )
					{
						best = z;
						bestPrio = z.Priority;
						bestVol = vol;
					}
				}
			}
			_target = best ?? DefaultFog;
		}

		if ( _target is null || dt <= 0f )
			return;

		var rate = Math.Clamp( dt / MathF.Max( _target.FadeTime, 0.25f ) * 2.5f, 0f, 1f );
		_fog.ColorSource = FogColorSource.Constant;
		_fog.HeightColorSource = FogColorSource.Constant;
		_fog.StartDistance = MathX.Lerp( _fog.StartDistance, _target.StartDistance, rate );
		_fog.AttenuationDistance = MathX.Lerp( _fog.AttenuationDistance, _target.AttenuationDistance, rate );
		_fog.MaximumOpacity = MathX.Lerp( _fog.MaximumOpacity, _target.MaximumOpacity, rate );
		_fog.Color = Color.Lerp( _fog.Color, _target.Color, rate );
		_fog.SecondaryColor = Color.Lerp( _fog.SecondaryColor, _target.SecondaryColor, rate );
		_fog.DirectionalColorEnabled = _target.DirectionalColorEnabled;
		if ( _target.DirectionalColorEnabled )
		{
			var d = Vector3.Lerp( _fog.ColorDirection, _target.ColorDirection, rate );
			if ( d.LengthSquared > 1e-4f ) _fog.ColorDirection = d.Normal;
		}
		_fog.HeightEnabled = _target.HeightEnabled;
		if ( _target.HeightEnabled )
		{
			_fog.HeightOffset = MathX.Lerp( _fog.HeightOffset, _target.HeightOffset, rate );
			_fog.HeightGradientLength = MathX.Lerp( _fog.HeightGradientLength, _target.HeightGradientLength, rate );
			_fog.HeightColor = Color.Lerp( _fog.HeightColor, _target.HeightColor, rate );
		}
	}
}

/// <summary>
/// Firing Range reactive flip-down target (<c>shooting_range_rotating_target</c>):
/// rings on bullet impact, tips flat after taking damage, and springs back upright automatically.
/// </summary>
[Title( "Apex Reactive Target" ), Category( "Respawn" )]
public sealed class ApexReactiveTarget : Component, Component.IDamageable
{
	[Property] public float ResetDelay { get; set; } = 3.2f;
	[Property] public float TipThreshold { get; set; } = 25f;

	private Rotation _uprightRot;
	private bool _tipped;
	private float _accumDmg;
	private float _angle;
	private float _targetAngle;
	private TimeSince _sinceTipped;
	private TimeSince _sinceHit = 10f;

	protected override void OnStart()
	{
		_uprightRot = LocalRotation;
	}

	public void OnDamage( in DamageInfo damage )
	{
		var hitPos = damage.Position.LengthSquared > 1f ? damage.Position : WorldPosition + Vector3.Up * 36f;
		ApexEffects.SpawnExplosion( Scene, hitPos, new Color( 1.0f, 0.78f, 0.28f ), 36f, 0.14f );
		ApexMilesPlayer.PlayAt( "UI_Menu_Accept", WorldPosition + Vector3.Up * 36f, 0.55f, pitch: _tipped ? 0.78f : 1.15f );

		if ( _tipped ) return;
		_sinceHit = 0;
		_accumDmg += MathF.Max( damage.Damage, 10f );
		if ( _accumDmg >= TipThreshold )
		{
			_tipped = true;
			_accumDmg = 0f;
			_targetAngle = 86f;
			_sinceTipped = 0;
		}
		else
		{
			// Subtle recoil wobble on light taps
			_angle = MathF.Min( _angle + 12f, 24f );
		}
	}

	protected override void OnUpdate()
	{
		if ( _tipped && _sinceTipped >= ResetDelay )
		{
			_tipped = false;
			_targetAngle = 0f;
			ApexMilesPlayer.PlayAt( "Door_Lootbin_Open", WorldPosition + Vector3.Up * 32f, 0.35f, pitch: 1.35f );
		}
		else if ( !_tipped && _sinceHit > 2.0f )
		{
			_accumDmg = 0f;
		}

		var speed = _tipped ? 16f : 10f;
		_angle = MathX.Lerp( _angle, _targetAngle, Math.Clamp( Time.Delta * speed, 0f, 1f ) );
		if ( MathF.Abs( _angle ) > 0.05f || _tipped )
			LocalRotation = _uprightRot * new Angles( -_angle, 0f, 0f ).ToRotation();
		else
			LocalRotation = _uprightRot;
	}
}

/// <summary>
/// Loops a BSP <c>prop_dynamic</c>'s authored <c>DefaultAnim</c> sequence (e.g. waving jump-tower and Firing Range
/// flags <c>left</c>/<c>left2</c>/<c>left3</c>) on its <see cref="SkinnedModelRenderer"/> with distance culling.
/// </summary>
[Title( "Apex Animated Prop" ), Category( "Respawn" ), Hide]
public sealed class ApexAnimatedProp : Component
{
	[Property] public string DefaultAnim { get; set; }
	[Property] public float StartCycle { get; set; }
	[Property] public bool HoldAnimation { get; set; }

	private SkinnedModelRenderer _smr;
	private AnimationPlayer _anim;
	private string _clipName;
	private bool _noClips;

	private void EnsureInitialized()
	{
		if ( _anim is not null || _noClips ) return;
		_smr ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !_smr.IsValid() || _smr.Model is not { IsValid: true, IsError: false } mdl )
			return;

		if ( _clipName is null )
		{
			var seqs = ModelSequences.Of( mdl );
			if ( seqs.All.Count == 0 )
			{
				_noClips = true;
				return;
			}
			if ( !string.IsNullOrWhiteSpace( DefaultAnim ) )
			{
				_clipName = seqs.Get( DefaultAnim )?.Name
					?? seqs.All.FirstOrDefault( s => s.Name.Equals( DefaultAnim, StringComparison.OrdinalIgnoreCase ) )?.Name
					?? seqs.All.FirstOrDefault( s => s.Name.Contains( DefaultAnim, StringComparison.OrdinalIgnoreCase ) )?.Name;
			}
			_clipName ??= seqs.All[0].Name;
		}

		// AnimationPlayer.Ensure() may return false on the first tick while async-prefetching clips;
		// retry each frame until ready!
		var player = new AnimationPlayer();
		if ( player.Ensure( _smr, [(_clipName, !HoldAnimation)], _clipName ) )
		{
			_anim = player;
			var rate = StartCycle > 0.01f ? 0.94f + (StartCycle % 1f) * 0.14f : 1f;
			_anim.Play( _clipName, rate: rate );
		}
	}

	protected override void OnStart()
	{
		EnsureInitialized();
	}

	protected override void OnUpdate()
	{
		if ( _anim is null )
		{
			EnsureInitialized();
			if ( _anim is null )
				return;
		}
		if ( Scene?.Camera is { } cam && (cam.WorldPosition - WorldPosition).LengthSquared > 16000f * 16000f )
			return;
		_anim.Tick();
	}
}

/// <summary>
/// Interactive Apex Legends Survey Beacon (<c>script_survival_survey_beacon</c> / <c>script_survival_next_zone_survey_beacon</c>):
/// plays its real radar animation and emits a glowing scan pulse on press.
/// </summary>
[Title( "Apex Survey Beacon" ), Category( "Respawn" )]
public sealed class ApexSurveyBeacon : Component, Component.IPressable
{
	private SkinnedModelRenderer _renderer;
	private AnimationPlayer _anim;
	private PointLight _light;
	private string _idleClip;
	private string _scanClip;
	private bool _scanning;
	private TimeSince _sinceScan = 99f;

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
	}

	private void EnsureAnim()
	{
		if ( _anim is not null || !_renderer.IsValid() || _renderer.Model is not { IsValid: true, IsError: false } mdl )
			return;
		var seqs = ModelSequences.Of( mdl );
		if ( seqs.All.Count == 0 ) return;
		_idleClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase ) )?.Name ?? seqs.All[0].Name;
		_scanClip = seqs.All.FirstOrDefault( s => s.Name.Contains( "scan", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "active", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "use", StringComparison.OrdinalIgnoreCase )
			|| s.Name.Contains( "deploy", StringComparison.OrdinalIgnoreCase ) )?.Name ?? _idleClip;
		var list = new List<(string, bool)> { (_idleClip, true) };
		if ( _scanClip != _idleClip ) list.Add( (_scanClip, false) );
		_anim = new AnimationPlayer();
		if ( _anim.Ensure( _renderer, list.ToArray(), _idleClip ) )
			_anim.Play( _idleClip );
	}

	protected override void OnUpdate()
	{
		EnsureAnim();
		_anim?.Tick();

		if ( _scanning && _sinceScan >= 6.5f )
		{
			_scanning = false;
			if ( _light.IsValid() ) _light.Enabled = false;
			if ( _anim is not null && !string.IsNullOrEmpty( _idleClip ) )
				_anim.Play( _idleClip, restart: true );
		}
		else if ( _scanning && _light.IsValid() )
		{
			var pulse = 0.65f + 0.35f * MathF.Sin( Time.Now * 8f );
			_light.LightColor = new Color( 0.22f, 0.95f, 0.55f ) * (5.5f * pulse);
		}
	}

	bool IPressable.CanPress( IPressable.Event e ) => !_scanning;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		_scanning ? null : new( "Scan Survey Beacon", "radar", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _scanning ) return false;
		_scanning = true;
		_sinceScan = 0;

		EnsureAnim();
		if ( _anim is not null && !string.IsNullOrEmpty( _scanClip ) )
			_anim.Play( _scanClip, restart: true );

		if ( !_light.IsValid() )
		{
			var lo = new GameObject( GameObject, true, "beacon_scan_light" );
			lo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			lo.LocalPosition = Vector3.Up * 96f;
			_light = lo.AddComponent<PointLight>();
			_light.Radius = 320f;
			_light.Shadows = false;
		}
		_light.Enabled = true;

		ApexEffects.SpawnExplosion( Scene, WorldPosition + Vector3.Up * 86f, new Color( 0.25f, 0.95f, 0.60f ), 240f, 0.55f );
		ApexMilesPlayer.PlayAt( "GravityCannon_Charge", WorldPosition + Vector3.Up * 80f, 0.85f, pitch: 1.15f );
		return true;
	}
}

/// <summary>
/// Sandbox-friendly <c>trigger_hurt</c> handler: applies burn ticks + gentle upward pop in World's Edge lava pools,
/// and rescues players who fall into bottomless void pits (e.g. Olympus abyss) by launching them back into skydive.
/// </summary>
[Title( "Apex Hazard Volume" ), Category( "Respawn" ), Hide]
public sealed class ApexHazardVolume : Component
{
	[Property] public Vector3 BoxMins { get; set; }
	[Property] public Vector3 BoxMaxs { get; set; }
	[Property] public List<BBox> LocalHulls { get; set; } = [];
	[Property] public float DamagePerTick { get; set; } = 15f;
	[Property] public bool IsBurn { get; set; }
	[Property] public bool IsVoidRescue { get; set; }

	private readonly Dictionary<Guid, TimeSince> _tickCd = [];

	private bool ContainsLocal( Vector3 local )
	{
		if ( LocalHulls is { Count: > 0 } )
		{
			for ( var i = 0; i < LocalHulls.Count; i++ )
			{
				var b = LocalHulls[i];
				if ( local.x >= b.Mins.x && local.x <= b.Maxs.x
					&& local.y >= b.Mins.y && local.y <= b.Maxs.y
					&& local.z >= b.Mins.z && local.z <= b.Maxs.z )
					return true;
			}
			return false;
		}
		return local.x >= BoxMins.x && local.x <= BoxMaxs.x
			&& local.y >= BoxMins.y && local.y <= BoxMaxs.y
			&& local.z >= BoxMins.z && local.z <= BoxMaxs.z;
	}

	protected override void OnFixedUpdate()
	{
		foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !player.IsValid() || player.IsProxy || !player.Body.IsValid() || !player.Body.MotionEnabled )
				continue;
			if ( ApexZiplineNetwork.IsPlayerRiding( player ) )
				continue;

			var local = WorldTransform.PointToLocal( player.WorldPosition + Vector3.Up * 32f );
			if ( !ContainsLocal( local ) )
				continue;

			var interval = IsVoidRescue ? 1.25f : 0.75f;
			if ( _tickCd.TryGetValue( player.GameObject.Id, out var cd ) && cd < interval )
				continue;
			_tickCd[player.GameObject.Id] = 0;

			if ( IsVoidRescue )
			{
				// Rescue players from bottomless abyss falls smoothly into skydive glide!
				var lookFlat = player.EyeTransform.Forward.WithZ( 0f );
				lookFlat = lookFlat.LengthSquared > 1e-4f ? lookFlat.Normal : Vector3.Forward;
				var launchVel = lookFlat * 380f + Vector3.Up * 1150f;
				ApexGravityCannon.LaunchPlayer( player, launchVel, liftOffset: 32f );
				player.Components.GetOrCreate<ApexSkydiveState>().Begin( launchVel );
				ApexMilesPlayer.Play( "GravityCannon_Launch", player.GameObject, world: false, volume: 0.85f );
			}
			else
			{
				if ( DamagePerTick > 0f && player.GameObject.Components.GetInAncestorsOrSelf<Component.IDamageable>() is { } dmg )
					dmg.OnDamage( new DamageInfo( DamagePerTick, GameObject, GameObject ) );
				if ( IsBurn )
				{
					// Classic Apex lava heat bounce so you can escape lava streams cleanly
					var horiz = player.Body.Velocity.WithZ( 0f );
					ApexGravityCannon.LaunchPlayer( player, horiz * 0.85f + Vector3.Up * 420f, liftOffset: 10f );
					ApexEffects.SpawnExplosion( Scene, player.WorldPosition + Vector3.Up * 8f, new Color( 1.0f, 0.42f, 0.08f ), 95f, 0.25f );
				}
			}
		}
	}
}
