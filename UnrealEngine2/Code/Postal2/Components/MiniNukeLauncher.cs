using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MiniNukeLauncher : RocketLauncher
{
	[Property] public GameObject Projectile { get; set; }
	[Property] public GameObject Seeker { get; set; }

	[Property] public float SpeedVariation { get; set; }
	[Property] public float ReleaseDelay { get; set; }
	[Property] public int SeekerFuelMultiplier { get; set; }

	LauncherShot right, left;
	bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };
	bool seeking;

	public override bool CanSecondaryAttack() => HasPrimaryAmmo() && base.CanSecondaryAttack();
	protected override bool WantsSecondaryAttack() => Powered ? Input.Down( "attack2" ) : base.WantsSecondaryAttack();
	public override void PrimaryAttack() => Fire( false, Powered );
	public override void SecondaryAttack() => Fire( !Powered, false );

	void Fire( bool alternate, bool offhand ) => StartShot( alternate, offhand, StartTimedShot( SpeedVariation, Powered ? offhand : null ) );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void StartShot( bool alternate, bool offhand, float extra )
	{
		if ( !IsActive || !HasPrimaryAmmo() || (offhand && !Powered) || (alternate && Powered) ) return;
		ref var shot = ref (offhand ? ref left : ref right);
		if ( !shot.Start( extra, SpeedVariation, ReleaseDelay, PrimaryDelay ) || offhand ) return;
		seeking = alternate;
		if ( alternate ) PlaySeekerSound();
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		UpdateLeftView( Powered );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsActive ) return;
		if ( Powered && ShowLock ) ClearTarget();
		if ( left.Take() ) Launch( false, true );
		if ( right.Take() ) Launch( seeking, false );
		else if ( !Powered && right.Ready ) Track( AimRay.Forward );
	}

	void Launch( bool homing, bool offhand )
	{
		if ( !HasPrimaryAmmo() ) return;
		var aim = AimRay;
		if ( homing ) Track( aim.Forward );
		if ( LaunchRocket( homing ? Seeker : Projectile, aim.Forward, homing ? 30 * SeekerFuelMultiplier : 30, offhand ) )
			TakePrimaryAmmo();
		ClearTarget();
	}

	protected override void OnHolstered()
	{
		right.Cancel();
		left.Cancel();
		base.OnHolstered();
	}
}
