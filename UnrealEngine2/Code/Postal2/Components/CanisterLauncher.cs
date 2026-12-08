using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class CanisterLauncher : Weapon
{
	[Property] public GameObject Canister { get; set; }
	[Property] public GameObject AlternateCanister { get; set; }
	[Property] public SoundEvent AlternateSound { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public Vector2 ReleaseTimes { get; set; }
	[Property] public float SpeedVariation { get; set; }
	[Property] public Vector2 ShotTimes { get; set; }
	[Property] public Vector2 ReloadTimes { get; set; }
	struct Barrel
	{
		public TimeUntil? Release;
		public TimeUntil NextShot;
		public bool Alternate;
		public Vector3 Direction;
	}
	Barrel right, left;
	protected virtual bool Dual => false;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	protected override bool WantsSecondaryAttack() => Dual ? Input.Down( "attack2" ) : base.WantsSecondaryAttack();
	public override void PrimaryAttack() => FireCanister( false, Dual );
	public override void SecondaryAttack() => FireCanister( !Dual, false );

	void FireCanister( bool secondary, bool offhand )
	{
		float extra = secondary ? 0 : Game.Random.Float( 0, SpeedVariation );
		float cycle = Cycle( secondary, extra );
		if ( !Dual ) SetNextFire( cycle );
		else if ( offhand ) SetNextPrimaryFire( cycle );
		else SetNextSecondaryFire( cycle );
		var parameters = (offhand ? LeftView : WeaponModel)?.Renderer?.Animation.Parameters;
		parameters?.TrySet( "fire_speed_extra", extra );
		parameters?.TrySet( "last_round", Dual || Ammo1 == 1 );
		parameters?.TryTrigger( secondary ? "b_attack2" : "b_attack" );
		QueueShot( AimRay.Forward, secondary, extra, offhand );
	}

	float Cycle( bool secondary, float extra ) => FireTweenDuration + (secondary ? ShotTimes.y : ShotTimes.x / (1 + extra)) + (!Dual && Ammo1 > 1 ? ReloadTimes[secondary ? 1 : 0] : 0);

	[Rpc.Host( NetFlags.OwnerOnly )]
	void QueueShot( Vector3 aim, bool secondary, float extra, bool offhand )
	{
		if ( !IsActive || (offhand && !Dual) || (secondary && Dual) || !HasPrimaryAmmo() || !(aim.LengthSquared is > 0.99f and < 1.01f) ) return;
		ref var barrel = ref (offhand ? ref left : ref right);
		if ( barrel.Release.HasValue || barrel.NextShot > 0 ) return;
		if ( !float.IsFinite( extra ) || extra < 0 || extra > (secondary ? 0 : SpeedVariation) ) return;
		barrel.Alternate = secondary;
		barrel.Direction = aim;
		barrel.NextShot = Cycle( secondary, extra );
		barrel.Release = FireTweenDuration + (secondary ? ReleaseTimes.y : ReleaseTimes.x / (1 + extra));
		PlayShot( secondary );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayShot( bool secondary )
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( secondary ? AlternateSound ?? AttackSound : AttackSound );
	}

	protected override void OnHolstered()
	{
		right.Release = left.Release = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsActive ) return;
		Release( ref right, Offset );
		Release( ref left, Offset.WithY( -Offset.y ) );
	}

	void Release( ref Barrel barrel, Vector3 offset )
	{
		if ( barrel.Release is not { } time || time > 0 ) return;
		barrel.Release = null;
		var rotation = Rotation.LookAt( barrel.Direction );
		var muzzle = AimRay.Position + rotation * offset;
		var player = Holder as PlayerController;
		if ( !HasProjectileClearance( muzzle ) ) return;
		if ( !TakePrimaryAmmo() ) return;
		var round = (barrel.Alternate ? AlternateCanister ?? Canister : Canister).Clone( muzzle, rotation );
		Launch( round, barrel.Direction, player?.Velocity ?? Vector3.Zero, barrel.Alternate );
		round.NetworkSpawn();
	}

	protected abstract void Launch( GameObject round, Vector3 direction, Vector3 ownerVelocity, bool secondary );
}
