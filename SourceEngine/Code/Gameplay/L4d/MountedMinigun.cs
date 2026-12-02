using System;

namespace Source1.L4d;

[Title( "Mounted Minigun" ), Category( "Left 4 Dead" )]
public sealed class MountedMinigun : BaseChair
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public bool StartDisabled { get; set; }
	readonly AnimationPlayer _animation = new();
	static readonly (string, bool)[] Sequences = [("idle", true)];
	static readonly TagSet BulletTags = new( [DamageTags.Bullet] );
	public enum MotorState { Idle, Winding, Firing, Overheated }
	[Sync( SyncFlags.FromHost )] MotorState Motor { get; set; }
	MotorState _audible;
	SoundHandle _sound;
	GameObject _smoke;
	float _barrelAngle;
	PlayerController _triggerOwner;
	bool _sentTrigger;
	float _speed, _heat;
	bool _overheated;
	TimeUntil _nextShot;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions()
	{
		yield return new( "l4d", EntityKind.Building, "minigun", "Mounted Minigun", "models/w_models/weapons/w_minigun.mdl", "idle" )
		{
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.AddModel( p.Root );
				p.Model.Collider = p.Root.AddComponent<ModelCollider>();
				var gun = p.Root.AddComponent<MountedMinigun>();
				gun.Renderer = p.Renderer;
				gun.SeatPosition = new GameObject( p.Root, true, "Operator" ) { LocalPosition = Vector3.Backward * 36 };
				gun.SitPose = AnimatorSitPose.Standing;
				gun.TooltipTitle = "Use Minigun";
				gun.PitchRange = new Vector2( -30, 30 );
				gun.YawRange = new Vector2( -90, 90 );
			}
		};
	}

	public override bool CanEnter( PlayerController player ) => !StartDisabled && base.CanEnter( player );

	public override Transform CalculateEyeTransform( PlayerController player )
	{
		var eye = base.CalculateEyeTransform( player );
		return eye.WithPosition( eye.Position + WorldRotation.Up * (player.BodyHeight - player.EyeDistanceFromTop) );
	}

	protected override void OnUpdate()
	{
		var operatorPlayer = GetOccupant();
		var pressed = operatorPlayer.IsValid() && !operatorPlayer.IsProxy && !Application.IsDedicatedServer && Input.Down( "attack1" );
		if ( pressed != _sentTrigger )
		{
			_sentTrigger = pressed;
			if ( operatorPlayer.IsValid() && !operatorPlayer.IsProxy ) SetTrigger( operatorPlayer, pressed );
		}
		if ( !Application.IsDedicatedServer && Motor != _audible )
		{
			_sound?.Stop();
			var cue = Motor switch { MotorState.Winding => "SpinUp", MotorState.Firing => "Fire", _ => "SpinDown" };
			if ( (_audible != MotorState.Overheated || Motor != MotorState.Idle) && Sounds.Sound( "Minigun." + cue, "l4d" ) is { } sound )
				_sound = GameObject.PlaySound( sound );
			_smoke?.Destroy();
			if ( Motor == MotorState.Overheated )
				_smoke = MuzzleEffect( "minigun_overheat_smoke" );
			_audible = Motor;
		}
		if ( !_animation.Ensure( Renderer, Sequences, "idle" ) ) return;
		if ( operatorPlayer.IsValid() )
		{
			var aim = operatorPlayer.EyeAngles.Normal;
			_animation.SetPoseParameter( "MiniGun_Horizontal", aim.yaw.Clamp( YawRange.x, YawRange.y ) );
			_animation.SetPoseParameter( "MiniGun_Vertical", aim.pitch.Clamp( PitchRange.x, PitchRange.y ) );
		}
		_animation.Tick();
		if ( !Networking.IsHost ) _speed = SpinSpeed( Motor is MotorState.Winding or MotorState.Firing, Time.Delta );
		if ( _smoke.IsValid() && Renderer.GetAttachment( "muzzle_flash" ) is { } muzzle ) _smoke.WorldTransform = muzzle;
		if ( Renderer.Model.Bones.GetBone( "ValveBiped.Barrels" ) is { } barrel && Renderer.TryGetBoneTransformAnimation( barrel, out var animated ) )
		{
			_barrelAngle = (_barrelAngle + _speed.RadianToDegree() * Time.Delta) % 360;
			var pose = Renderer.WorldTransform.ToLocal( animated );
			Renderer.SetBoneTransform( barrel, pose.WithRotation( pose.Rotation * Rotation.FromYaw( _barrelAngle ) ) );
		}
	}

	float SpinSpeed( bool powered, float dt ) => _speed.Approach( powered ? 15 : 0, (powered ? 15 : 4) * dt );

	[Rpc.Host]
	void SetTrigger( PlayerController player, bool down )
	{
		if ( !player.IsValid() || player != GetOccupant() || Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		_triggerOwner = down ? player : null;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !_triggerOwner.IsValid() || _triggerOwner != GetOccupant() ) _triggerOwner = null;
		var powered = _triggerOwner.IsValid() && !_overheated;
		_speed = SpinSpeed( powered, Time.Delta );
		var firing = powered && _speed >= 15;
		Motor = _overheated ? MotorState.Overheated : firing ? MotorState.Firing : powered ? MotorState.Winding : MotorState.Idle;
		_heat = _heat.Approach( firing ? 1 : 0, Time.Delta / (firing ? 20 : 3) );
		if ( _heat >= 1 ) _overheated = true;
		if ( _heat <= 0 ) _overheated = false;
		if ( !firing )
		{
			_nextShot = 0;
			return;
		}
		if ( _nextShot > 0 || Renderer.GetAttachment( "muzzle_flash" ) is not { } muzzle ) return;
		// Carry the fractional tick forward to keep the authored 1,500 rounds per minute.
		_nextShot = Math.Max( (float)_nextShot, -Time.Delta ) + 60f / 1500;
		var spread = Vector3.Random * MathF.Tan( 7f.DegreeToRadian() );
		var direction = muzzle.Rotation * (Vector3.Forward + spread.WithX( 0 )).Normal;
		var hit = Scene.Trace.Ray( muzzle.Position, muzzle.Position + direction * 8192 )
			.IgnoreGameObjectHierarchy( GameObject ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller" ).UseHitboxes().Run();
		BaseCombatWeapon.ShootBullet( hit, 32, DamageForce.FromDamage( 32 ), _triggerOwner.GameObject, GameObject, BulletTags );
		ShowImpact( new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, muzzle.Position ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Unreliable )]
	void ShowImpact( BaseCombatWeapon.ShotEffect shot )
	{
		if ( Application.IsDedicatedServer ) return;
		BaseCombatWeapon.ImpactEffect( shot, (shot.HitPosition - shot.Origin.Value).Normal );
		MuzzleEffect( "weapon_muzzle_flash_minigun" );
	}

	GameObject MuzzleEffect( string name ) => Renderer.GetAttachment( "muzzle_flash" ) is { } muzzle
		? MountedEffects.Attach( name, GameObject, "l4d", WorldTransform.ToLocal( muzzle ) ) : null;

	protected override void OnDestroy()
	{
		_sound?.Stop();
		_smoke?.Destroy();
		_animation.Dispose();
	}
}
