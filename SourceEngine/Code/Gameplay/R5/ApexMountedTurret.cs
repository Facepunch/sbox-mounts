using System;

namespace Source1.R5;

/// <summary>
/// Authentic Apex Legends Placeable &amp; Mountable Rampart Sheila Emplacement (<c>mdl/props/rampart_turret/rampart_turret.rmdl</c>):
/// - Placeable onto any floor, roof, ledge, prop, moving platform, World's Edge train car, or Olympus Trident hovercraft!
/// - Parents automatically to dynamic props, trains, and Trident hovercrafts so Sheila rides &amp; fires while moving!
/// - Native Sandbox <see cref="BaseChair"/> standing gunner mount with authentic 180° yaw swivel (<c>[-90°, +90°]</c>)
///   and <c>[-45°, +45°]</c> pitch limits, E to mount/dismount, Crouch+E to pack up.
/// - Drives the authentic mounted viewmodel (<c>ptpov_rampart_turret.rmdl</c>) with all 3 real 3D RUI screens,
///   flip-up zoom sight, continuous barrel spin, infinite reloadable 150-round mags, and live 3P tripod yaw/pitch/barrel tracking!
/// </summary>
[Title( "Apex Mounted Sheila Turret" )]
[Category( "Source 1" )]
public sealed class ApexMountedTurret : Component, Component.IPressable, Component.IDamageable
{
	public const string TurretPropModel = "mdl/props/rampart_turret/rampart_turret.rmdl";
	public const string MountedViewModel = "mdl/weapons/rampart_turret/ptpov_rampart_turret.rmdl";
	public const string MobileViewModel = "mdl/weapons/rampart_turret/ptpov_rampart_turret_mobile.rmdl";
	public const int MountedClipSize = 150;

	public readonly record struct PlacementResult( bool Valid, Vector3 Position, Rotation Rotation, GameObject AttachParent, string SurfaceLabel );

	private BaseChair _gunnerSeat;
	private SkinnedModelRenderer _renderer;
	private BoxCollider _collider;
	private AnimationPlayer _animPlayer;
	private string _currentAnim;

	private PlayerController _gunner;
	private BaseInventoryItem _savedWeapon;
	private ApexFirearm _mountedGun;
	private bool _mountedGunTemporary;
	private int _savedMobileClip = 173;
	private int _storedClip = MountedClipSize;
	private float _health = 350f;
	private bool _collapsing;
	private bool _deploySettled;
	private TimeSince _sinceStart;
	private TimeSince _sinceCollapse;
	private TimeSince _sinceToggle = 1f;

	private float _barrelSpinAngle;
	private float _lastYawDelta;
	private float _lastPitch;
	private TimeSince _sinceSwivelSnd = 1f;
	private bool _aimBonesResolved;
	private int _yawBone = -1;
	private int _pitchBone = -1;
	private int _barrelBone = -1;

	public bool IsOccupied => _gunnerSeat.IsValid() && _gunnerSeat.IsOccupied;

	/// <summary>
	/// Evaluates a live placement location for Sheila from the player's camera ray — supports world geometry,
	/// roofs, props, moving platforms, trains, and Olympus Trident hovercrafts!
	/// </summary>
	public static PlacementResult TryFindPlacement( Scene scene, PlayerController player, float maxRange = 160f )
	{
		if ( scene is null || !player.IsValid() )
			return default;

		var eyePos = player.EyePosition;
		var eyeFwd = player.EyeTransform.Forward;
		var flatFwd = eyeFwd.WithZ( 0 ).LengthSquared > 0.001f
			? eyeFwd.WithZ( 0 ).Normal
			: player.WorldRotation.Forward.WithZ( 0 ).Normal;

		var tr = scene.Trace.Ray( eyePos, eyePos + eyeFwd * maxRange )
			.IgnoreGameObjectHierarchy( player.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();

		if ( tr.Hit )
		{
			// 1) Special authentic Apex Legends case: mounting Sheila onto a Trident Hovercraft!
			var trident = tr.GameObject?.Components.GetInAncestorsOrSelf<ApexTridentVehicle>();
			if ( trident.IsValid() )
			{
				var pos = trident.WorldTransform.PointToWorld( new Vector3( -58f, 0f, 52f ) );
				return new PlacementResult( true, pos, trident.WorldRotation, trident.GameObject, "TRIDENT HOVERCRAFT" );
			}

			// 2) Flat/sloped surface hit directly (up to ~56° slope, generous for props, rocks, ramps, platforms!)
			if ( Vector3.Dot( tr.Normal, Vector3.Up ) >= 0.55f )
			{
				var rot = AlignForwardToNormal( flatFwd, tr.Normal );
				var parent = ResolveAttachParent( tr.GameObject );
				var label = parent.IsValid() ? "MOVING PROP / VEHICLE" : "SURFACE";
				return new PlacementResult( true, tr.EndPosition, rot, parent, label );
			}

			// 3) Hit a vertical wall/side: drop straight down 72u in front of the wall (Apex object_placement_drop_to_ground_offset_max)
			var dropStart = tr.EndPosition + tr.Normal * 26f + Vector3.Up * 12f;
			var dropTr = scene.Trace.Ray( dropStart, dropStart - Vector3.Up * 84f )
				.IgnoreGameObjectHierarchy( player.GameObject.Root )
				.WithoutTags( "trigger" )
				.Run();
			if ( dropTr.Hit && Vector3.Dot( dropTr.Normal, Vector3.Up ) >= 0.55f )
			{
				var rot = AlignForwardToNormal( flatFwd, dropTr.Normal );
				var parent = ResolveAttachParent( dropTr.GameObject );
				return new PlacementResult( true, dropTr.EndPosition, rot, parent, parent.IsValid() ? "PROP" : "SURFACE" );
			}
		}

		// 4) Looking slightly above horizon or into open space: drop straight down from ~96u ahead onto ground/roof/deck!
		var ahead = eyePos + flatFwd * 88f + Vector3.Up * 24f;
		var floorTr = scene.Trace.Ray( ahead, ahead - Vector3.Up * 150f )
			.IgnoreGameObjectHierarchy( player.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();
		if ( floorTr.Hit && Vector3.Dot( floorTr.Normal, Vector3.Up ) >= 0.55f )
		{
			var trident = floorTr.GameObject?.Components.GetInAncestorsOrSelf<ApexTridentVehicle>();
			if ( trident.IsValid() )
			{
				var pos = trident.WorldTransform.PointToWorld( new Vector3( -58f, 0f, 52f ) );
				return new PlacementResult( true, pos, trident.WorldRotation, trident.GameObject, "TRIDENT HOVERCRAFT" );
			}
			var rot = AlignForwardToNormal( flatFwd, floorTr.Normal );
			var parent = ResolveAttachParent( floorTr.GameObject );
			return new PlacementResult( true, floorTr.EndPosition, rot, parent, parent.IsValid() ? "PROP" : "SURFACE" );
		}

		var invalidPos = tr.Hit ? tr.EndPosition : eyePos + eyeFwd * 96f;
		return new PlacementResult( false, invalidPos, Rotation.LookAt( flatFwd, Vector3.Up ), null, "INVALID" );
	}

	/// <summary>Spawns a live mounted Sheila emplacement at the resolved placement transform, parented to any dynamic prop/vehicle.</summary>
	public static ApexMountedTurret SpawnAt( Scene scene, PlacementResult placement, int initialClip = MountedClipSize )
	{
		if ( scene is null || !placement.Valid )
			return null;

		var go = new GameObject( scene, true, "r5_mounted_sheila" );
		go.WorldPosition = placement.Position;
		go.WorldRotation = placement.Rotation;
		if ( placement.AttachParent.IsValid() )
			go.SetParent( placement.AttachParent, keepWorldPosition: true );

		var rend = go.AddComponent<SkinnedModelRenderer>();
		rend.Model = Model.Load( $"mount://r5/{TurretPropModel}.vmdl" );

		var col = go.AddComponent<BoxCollider>();
		col.Center = new Vector3( 0f, 0f, 28f );
		col.Scale = new Vector3( 44f, 38f, 56f );

		var turret = go.AddComponent<ApexMountedTurret>();
		turret._storedClip = Math.Clamp( initialClip, 1, MountedClipSize );
		return turret;
	}

	private static Rotation AlignForwardToNormal( Vector3 flatForward, Vector3 normal )
	{
		var up = normal.Normal;
		var right = Vector3.Cross( up, flatForward );
		if ( right.LengthSquared < 0.0001f )
			right = Vector3.Cross( up, Vector3.Forward );
		right = right.Normal;
		var fwd = Vector3.Cross( right, up ).Normal;
		return Rotation.LookAt( fwd, up );
	}

	/// <summary>
	/// Returns the hit GameObject if it is a movable prop, train car, vehicle, or physics object so the placed
	/// Sheila rides cleanly on top of it; returns null for static world/map geometry.
	/// </summary>
	private static GameObject ResolveAttachParent( GameObject hit )
	{
		if ( !hit.IsValid() ) return null;
		if ( hit.Components.GetInAncestorsOrSelf<ApexTridentVehicle>() is { IsValid: true } trident )
			return trident.GameObject;
		if ( hit.Components.GetInAncestorsOrSelf<ApexTrainController>() is { IsValid: true } )
			return hit;
		if ( hit.Components.GetInAncestorsOrSelf<Rigidbody>() is { IsValid: true } rb )
			return rb.GameObject;
		if ( hit.Components.GetInAncestorsOrSelf<Prop>() is { IsValid: true } prop )
			return prop.GameObject;
		return null;
	}

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( _renderer.IsValid() && (_renderer.Model is null || !_renderer.Model.IsValid || _renderer.Model.IsError) )
		{
			var mdl = Model.Load( $"mount://r5/{TurretPropModel}.vmdl" );
			if ( mdl is { IsValid: true, IsError: false } )
			{
				_renderer.Model = mdl;
				_renderer.Enabled = true;
			}
		}

		_collider = GetComponent<BoxCollider>();
		if ( _collider is null )
		{
			_collider = AddComponent<BoxCollider>();
			_collider.Center = new Vector3( 0f, 0f, 28f );
			_collider.Scale = new Vector3( 44f, 38f, 56f );
		}

		BuildGunnerSeat();

		// Preload core turret mount/dismount/deploy sounds
		ApexMilesPlayer.Preload( [
			"Weapon_SheilaTurret_Deploy_3p", "Weapon_SheilaTurret_Collapse_3p",
			"weapon_sheilaturret_mount_1p", "weapon_sheilaturret_mount_3p",
			"weapon_sheilaturret_dismount_1p", "weapon_sheilaturret_dismount_3p",
			"SheilaTurret_Swivel_1p"
		] );

		_sinceStart = 0;
		_deploySettled = false;
		PlayTurretAnim( "prop_rampart_turret_active", "prop_rampart_turret_deploy" );
		ApexMilesPlayer.PlayAt( "Weapon_SheilaTurret_Deploy_3p", WorldPosition, 0.90f );
	}

	private void BuildGunnerSeat()
	{
		var exitBack = new GameObject( GameObject, true, "sheila_exit_back" ) { LocalPosition = new Vector3( -48f, 0f, 6f ) };
		var exitLeft = new GameObject( GameObject, true, "sheila_exit_left" ) { LocalPosition = new Vector3( -16f, 48f, 6f ) };
		var exitRight = new GameObject( GameObject, true, "sheila_exit_right" ) { LocalPosition = new Vector3( -16f, -48f, 6f ) };
		exitBack.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		exitLeft.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		exitRight.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var seatGo = new GameObject( GameObject, true, "sheila_gunner_seat" )
		{
			LocalPosition = new Vector3( -30f, 0f, 0f ),
			LocalRotation = Rotation.Identity
		};
		seatGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var eyeGo = new GameObject( seatGo, true, "sheila_gunner_eye" )
		{
			LocalPosition = new Vector3( 4f, 0f, 52f )
		};
		eyeGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var chair = seatGo.AddComponent<BaseChair>();
		chair.SeatPosition = seatGo;
		chair.EyePosition = eyeGo;
		chair.AllowWeapons = true;
		chair.SitPose = BaseChair.AnimatorSitPose.Standing;
		chair.SitHeight = 0f;
		chair.PitchRange = new Vector2( -45f, 45f );
		chair.YawRange = new Vector2( -90f, 90f );
		chair.ExitPoints = [exitBack, exitLeft, exitRight];
		chair.TooltipTitle = "Mount Sheila Turret";
		chair.TooltipIcon = "gps_fixed";
		_gunnerSeat = chair;
	}

	bool IPressable.CanPress( IPressable.Event e )
	{
		if ( _collapsing ) return false;
		var player = e.Source.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		if ( !player.IsValid() ) return false;
		if ( _gunnerSeat.IsValid() && _gunnerSeat.GetOccupant() == player ) return false;
		return _sinceToggle > 0.35f && !IsOccupied;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		new( "Mount Sheila Turret [E]  (Crouch+E Pack Up)", "gps_fixed", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _collapsing || _sinceToggle <= 0.35f || IsOccupied ) return false;
		var player = e.Source.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		if ( !player.IsValid() ) return false;

		if ( player.IsDucking || Input.Down( "duck" ) )
		{
			PackUp();
			return true;
		}

		_sinceToggle = 0;
		_gunnerSeat?.Sit( player );
		return true;
	}

	private void PackUp()
	{
		if ( _collapsing ) return;
		_collapsing = true;
		_sinceCollapse = 0;
		PlayTurretAnim( "prop_rampart_turret_collapse" );
		ApexMilesPlayer.PlayAt( "Weapon_SheilaTurret_Collapse_3p", WorldPosition, 0.90f );
		ApexMenuComponent.ShowGlobalToast( "SHEILA EMPLACEMENT PACKED UP" );
	}

	private void OnGunnerEntered( PlayerController gunner )
	{
		_gunner = gunner;
		_sinceToggle = 0;
		_savedWeapon = null;
		_mountedGun = null;
		_mountedGunTemporary = false;

		// Disable turret collider while occupied so bullets never hit our own stand and the Mount [E] tooltip hides immediately!
		if ( _collider.IsValid() )
			_collider.Enabled = false;

		// Align player's view forward with the turret barrel on mount
		gunner.EyeAngles = WorldRotation.Angles().WithRoll( 0f );

		var inv = gunner.Components.GetInAncestorsOrSelf<BaseInventoryComponent>();
		if ( inv.IsValid() )
		{
			_savedWeapon = inv.ActiveItem;

			// Reuse player's existing Mobile Sheila if carried (avoiding duplicate weapon consumption),
			// or spawn a temporary mounted Sheila for players who hopped onto an emplacement!
			var existing = inv.Items.OfType<ApexFirearm>()
				.FirstOrDefault( w => w.IsValid() && string.Equals( w.ScriptName, "mp_weapon_sheila", StringComparison.OrdinalIgnoreCase ) );
			if ( existing.IsValid() )
			{
				_mountedGun = existing;
				_mountedGunTemporary = false;
				_savedMobileClip = existing.Clip1;
				existing.BindMountedTurret( this, _storedClip );
				inv.Switch( existing, allowHolster: false );
			}
			else
			{
				var prefab = GameObject.GetPrefab( "mount://r5/entities/weapons/mp_weapon_sheila.prefab" );
				if ( prefab.IsValid() && inv.Pickup( prefab ) is ApexFirearm spawned )
				{
					_mountedGun = spawned;
					_mountedGunTemporary = true;
					spawned.BindMountedTurret( this, _storedClip );
					inv.Switch( spawned, allowHolster: false );
				}
			}
		}

		PlayTurretAnim( "prop_rampart_turret_active", "prop_rampart_turret_mount_180" );
		ApexMilesPlayer.Play( "weapon_sheilaturret_mount_1p", GameObject, world: false, volume: 0.85f );
		ApexMilesPlayer.PlayAt( "weapon_sheilaturret_mount_3p", WorldPosition, 0.70f );
		ApexMenuComponent.ShowGlobalToast( "MOUNTED SHEILA  //  [RMB] SPIN UP  •  [SHIFT] ZOOM  •  [E] DISMOUNT" );
	}

	private void OnGunnerExited( PlayerController previousGunner )
	{
		_gunner = null;
		_sinceToggle = 0;

		if ( _collider.IsValid() )
			_collider.Enabled = true;

		if ( _renderer.IsValid() )
		{
			_renderer.RenderType = ModelRenderer.ShadowRenderType.On;
			_renderer.SceneModel?.ClearBoneOverrides();
		}

		if ( _mountedGun.IsValid() )
		{
			_storedClip = Math.Clamp( _mountedGun.Clip1, 0, MountedClipSize );
			_mountedGun.UnbindMountedTurret( _savedMobileClip );

			if ( _mountedGunTemporary )
			{
				if ( previousGunner.IsValid() && previousGunner.Components.GetInAncestorsOrSelf<BaseInventoryComponent>() is { IsValid: true } inv )
				{
					if ( _savedWeapon.IsValid() && _savedWeapon != _mountedGun )
						inv.Switch( _savedWeapon, allowHolster: false );
				}
				_mountedGun.GameObject.Destroy();
			}
			else if ( previousGunner.IsValid() && previousGunner.Components.GetInAncestorsOrSelf<BaseInventoryComponent>() is { IsValid: true } inv )
			{
				if ( _savedWeapon.IsValid() && inv.ActiveItem != _savedWeapon )
					inv.Switch( _savedWeapon, allowHolster: false );
			}
		}

		_mountedGun = null;
		_mountedGunTemporary = false;
		_savedWeapon = null;

		PlayTurretAnim( "prop_rampart_turret_active", "prop_rampart_turret_dismount" );
		ApexMilesPlayer.Play( "weapon_sheilaturret_dismount_1p", GameObject, world: false, volume: 0.85f );
		ApexMilesPlayer.PlayAt( "weapon_sheilaturret_dismount_3p", WorldPosition, 0.70f );
	}

	protected override void OnUpdate()
	{
		if ( _collapsing )
		{
			if ( !_deploySettled && _sinceStart >= 0.85f && !_gunner.IsValid() )
		{
			_deploySettled = true;
			PlayTurretAnim( "prop_rampart_turret_active" );
		}

		_animPlayer?.Tick();
			if ( _sinceCollapse >= 0.65f )
				GameObject.Destroy();
			return;
		}

		var occupant = _gunnerSeat.IsValid() ? _gunnerSeat.GetOccupant() : null;
		if ( occupant != _gunner )
		{
			if ( _gunner.IsValid() ) OnGunnerExited( _gunner );
			if ( occupant.IsValid() ) OnGunnerEntered( occupant );
		}

		if ( !_deploySettled && _sinceStart >= 0.85f && !_gunner.IsValid() )
		{
			_deploySettled = true;
			PlayTurretAnim( "prop_rampart_turret_active" );
		}

		_animPlayer?.Tick();

		if ( _gunner.IsValid() )
		{
			// Hide overlapping world gun in 1P (ptpov_rampart_turret.rmdl renders full crisp 1P gun+sight);
			// show full live-swiveling 3P tripod in ThirdPerson or for other players!
			if ( _renderer.IsValid() )
			{
				var hideForLocal1P = !_gunner.IsProxy && !_gunner.ThirdPerson;
				var desiredRender = hideForLocal1P
					? ModelRenderer.ShadowRenderType.ShadowsOnly
					: ModelRenderer.ShadowRenderType.On;
				if ( _renderer.RenderType != desiredRender )
					_renderer.RenderType = desiredRender;
			}

			// Keep mounted Sheila active — if the player tried to switch away, dismount cleanly!
			if ( _mountedGun.IsValid() && _gunner.Components.GetInAncestorsOrSelf<BaseInventoryComponent>() is { IsValid: true } inv )
			{
				if ( _sinceToggle > 0.25f && inv.ActiveItem != _mountedGun )
				{
					_savedWeapon = inv.ActiveItem;
					_gunnerSeat?.Eject( _gunner );
					return;
				}
			}

			// Allow Jump (Space) to dismount quickly just like Apex Legends
			if ( !_gunner.IsProxy && _sinceToggle > 0.35f && Input.Pressed( "Jump" ) )
			{
				_gunnerSeat?.Eject( _gunner );
				return;
			}

			UpdateTurretAimBones( _gunner );
		}
	}

	private void UpdateTurretAimBones( PlayerController gunner )
	{
		if ( !_renderer.IsValid() || _renderer.Model is not { IsError: false } mdl )
			return;

		if ( !_aimBonesResolved )
		{
			_aimBonesResolved = true;
			_yawBone = mdl.Bones.GetBone( "def_c_turret_yaw" )?.Index ?? -1;
			_pitchBone = mdl.Bones.GetBone( "def_c_turret_pitch" )?.Index ?? -1;
			_barrelBone = mdl.Bones.GetBone( "def_c_barrel_base" )?.Index ?? -1;
		}

		var localAim = (WorldRotation.Inverse * gunner.EyeAngles.ToRotation()).Angles();
		var yaw = Math.Clamp( localAim.yaw, -90f, 90f );
		var pitch = Math.Clamp( localAim.pitch, -45f, 45f );

		var yawDelta = MathF.Abs( yaw - _lastYawDelta ) + MathF.Abs( pitch - _lastPitch );
		_lastYawDelta = yaw;
		_lastPitch = pitch;
		if ( yawDelta > 1.8f && _sinceSwivelSnd > 0.35f && !gunner.IsProxy )
		{
			_sinceSwivelSnd = 0;
			ApexMilesPlayer.Play( "SheilaTurret_Swivel_1p", GameObject, world: false, volume: 0.25f );
		}

		// Spin 3P barrels while ADS spin-up is active
		var spin = _mountedGun.IsValid() ? _mountedGun.ChargeFraction : 0f;
		if ( spin > 0.05f )
			_barrelSpinAngle = (_barrelSpinAngle + Time.Delta * 720f * spin) % 360f;

		if ( _renderer.SceneModel is not { } sm )
			return;

		if ( _yawBone >= 0 && mdl.Bones.AllBones.FirstOrDefault( b => b.Index == _yawBone ) is { } yb )
		{
			var tx = yb.LocalTransform;
			sm.SetBoneOverride( _yawBone, new Transform( tx.Position, Rotation.From( new Angles( 0f, yaw, 0f ) ) * tx.Rotation, tx.Scale ) );
		}
		if ( _pitchBone >= 0 && mdl.Bones.AllBones.FirstOrDefault( b => b.Index == _pitchBone ) is { } pb )
		{
			var tx = pb.LocalTransform;
			sm.SetBoneOverride( _pitchBone, new Transform( tx.Position, Rotation.From( new Angles( pitch, yaw, 0f ) ) * tx.Rotation, tx.Scale ) );
		}
		if ( _barrelBone >= 0 && spin > 0.05f && mdl.Bones.AllBones.FirstOrDefault( b => b.Index == _barrelBone ) is { } bb )
		{
			var tx = bb.LocalTransform;
			sm.SetBoneOverride( _barrelBone, new Transform( tx.Position, Rotation.From( new Angles( pitch, yaw, _barrelSpinAngle ) ) * tx.Rotation, tx.Scale ) );
		}
	}

	private void PlayTurretAnim( string loopName, string oneShot = null )
	{
		if ( !_renderer.IsValid() || _renderer.Model is not { IsValid: true, IsError: false } mdl )
			return;
		if ( mdl.GetData<SourceModelSequenceData[]>() is not { Length: > 0 } )
			return;
		var seqs = ModelSequences.Of( mdl );
		if ( seqs is null ) return;

		var loopClip = seqs.Get( loopName )?.Name ?? seqs.All.FirstOrDefault()?.Name;
		if ( string.IsNullOrEmpty( loopClip ) ) return;

		_animPlayer ??= new AnimationPlayer();
		var clips = new List<(string Name, bool Looping)> { (loopClip, true) };
		string playTarget = loopClip;
		if ( !string.IsNullOrEmpty( oneShot ) && seqs.Get( oneShot ) is { } os )
		{
			clips.Add( (os.Name, false) );
			playTarget = os.Name;
		}
		if ( _currentAnim == playTarget )
			return;

		_currentAnim = playTarget;
		_animPlayer.Ensure( _renderer, clips, loopClip );
		_animPlayer.Play( playTarget );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _collapsing ) return;
		_health -= damage.Damage;
		if ( _health <= 0f )
		{
			if ( _gunnerSeat.IsValid() && _gunnerSeat.GetOccupant() is { IsValid: true } occ )
				_gunnerSeat.Eject( occ );
			if ( _gunner.IsValid() )
				OnGunnerExited( _gunner );
			ApexMilesPlayer.PlayAt( "Weapon_SheilaTurret_Collapse_3p", WorldPosition, 1.0f );
			GameObject.Destroy();
		}
	}

	protected override void OnDestroy()
	{
		if ( _gunnerSeat.IsValid() && _gunnerSeat.GetOccupant() is { IsValid: true } occ )
			_gunnerSeat.Eject( occ );
		if ( _gunner.IsValid() )
			OnGunnerExited( _gunner );
	}
}
