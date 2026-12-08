using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class CatLauncher : Weapon
{
	public enum FireMode : byte { Cat, BouncyCat, CatNado, Grenade, BouncyGrenade }

	[Sync( SyncFlags.FromHost )] public FireMode Mode { get; private set; }
	[Property] public SoundFile SwitchSound { get; set; }

	[Property] public GameObject Projectile { get; set; }
	[Property] public GameObject CatNado { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float SpeedVariation { get; set; }
	[Property] public float LaunchDelay { get; set; }
	LauncherShot right, left;
	bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };

	public override void PrimaryAttack() => Fire( Powered );
	void Fire( bool offhand ) => BeginShot( StartTimedShot( SpeedVariation, Powered ? offhand : null ), offhand );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginShot( float extra, bool offhand )
	{
		if ( !IsActive || (offhand && !Powered) ) return;
		ref var shot = ref (offhand ? ref left : ref right);
		shot.Start( extra, SpeedVariation, LaunchDelay, PrimaryDelay );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !IsActive ) return;
		if ( left.Take() ) Launch( FireMode.Cat, true );
		if ( right.Take() ) Launch( Mode, false );
	}

	void Launch( FireMode mode, bool offhand )
	{
		var aim = AimRay;
		var rotation = Rotation.LookAt( aim.Forward );
		var origin = aim.Position + rotation * (offhand ? Offset.WithY( -Offset.y ) : Offset);
		var player = Holder as PlayerController;
		if ( !HasProjectileClearance( origin ) ) return;
		float radius = player?.BodyRadius ?? 0;
		var cat = (mode == FireMode.CatNado ? CatNado : Projectile).Clone( origin + aim.Forward * radius + Vector3.Up * (radius * 0.5f), rotation );
		if ( mode == FireMode.CatNado ) cat.GetComponent<DervishCat>().Launch();
		else cat.GetComponent<CatProjectile>().Launch( Attacker, player?.Velocity ?? Vector3.Zero, mode );
		cat.NetworkSpawn();
	}

	protected override void OnHolstered()
	{
		right.Cancel();
		left.Cancel();
		base.OnHolstered();
	}

	protected override bool WantsSecondaryAttack() => Powered ? Input.Down( "attack2" ) : base.WantsSecondaryAttack();
	public override void SecondaryAttack()
	{
		if ( Powered ) Fire( false );
		else CycleMode();
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		UpdateLeftView( Powered );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void CycleMode()
	{
		if ( !IsActive || Powered || !right.Ready ) return;
		Mode = Mode == FireMode.BouncyGrenade ? FireMode.Cat : Mode + 1;
		PlaySwitchSound();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwitchSound()
	{
		if ( Application.IsDedicatedServer || SwitchSound is null ) return;
		var sound = Sound.PlayFile( SwitchSound );
		if ( sound.IsValid() ) sound.Position = WorldPosition;
	}
}
