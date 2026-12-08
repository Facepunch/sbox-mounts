using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SuperGrenadeLauncher : Weapon
{
	[Property] public GameObject ArmedRound { get; set; }
	[Property] public GameObject UnarmedRound { get; set; }
	[Property] public SoundEvent SwitchSound { get; set; }
	[Property] public SoundPointComponent LoadSound { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float ReleaseDelay { get; set; }
	[Property] public float SpeedVariation { get; set; }
	[Property] public float TraceDistance { get; set; }
	[Property] public float DistancePerSecond { get; set; }
	[Property] public Vector2 ChargeRange { get; set; }
	[Property] public float LoadRate { get; set; }
	[Property] public float MaxLoadTime { get; set; }
	[Sync( SyncFlags.FromHost )] bool unarmed { get; set; }
	[Sync( SyncFlags.FromHost )] bool feeding { get; set; }
	bool holding;
	TimeSince? loading;
	LauncherShot right, left;
	bool Powered => Inventory?.GetComponent<CaffeinergyEffect>() is { Active: true };
	int loaded;

	public override bool CanPrimaryAttack() => !holding && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !holding && HasPrimaryAmmo() && base.CanSecondaryAttack();
	public override bool CanReload() => IsActive && !holding && NextPrimaryFire <= 0;
	public override void Reload() => Toggle();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Toggle()
	{
		if ( !IsActive || loading.HasValue || !right.Ready ) return;
		unarmed = !unarmed;
		PlaySwitch();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySwitch()
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( SwitchSound );
	}

	protected override bool WantsSecondaryAttack() => Powered ? Input.Down( "attack2" ) : base.WantsSecondaryAttack();
	public override void PrimaryAttack() => FireSingle( Powered );
	void FireSingle( bool offhand ) => Fire( StartTimedShot( SpeedVariation, Powered ? offhand : null ), false, offhand );

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		base.PlaceViewModel( camera, view );
		UpdateLeftView( Powered );
	}

	public override void SecondaryAttack()
	{
		if ( Powered ) { FireSingle( false ); return; }
		holding = true;
		var animation = WeaponModel?.Renderer?.Animation.Parameters;
		animation?.TrySet( "charge_playback", Ammo1 > 1 ? 1f : 0f );
		animation?.TryTrigger( "b_attack2" );
		BeginLoading();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginLoading()
	{
		if ( !IsActive || Powered || loading.HasValue || !right.Ready || !TakePrimaryAmmo() ) return;
		loaded = 1;
		loading = 0;
		feeding = Ammo1 > 0;
	}

	void LoadRounds()
	{
		if ( !feeding || loading is not { } elapsed ) return;
		int wanted = (int)Math.Ceiling( Math.Min( elapsed, MaxLoadTime ) * LoadRate );
		int count = Math.Min( Ammo1, wanted - loaded );
		if ( count > 0 && TakePrimaryAmmo( count ) ) loaded += count;
		feeding = Ammo1 > 0 && elapsed < MaxLoadTime;
	}

	void Refund()
	{
		if ( loaded > 0 ) Holder?.GameObject.GetComponent<BaseInventoryComponent>()?.GiveAmmo( PrimaryAmmoType, loaded );
		loaded = 0;
	}

	protected override void Think()
	{
		if ( !holding || (Holder is PlayerController && Input.Down( "attack2" )) ) return;
		holding = false;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "release_charge" );
		Fire( StartTimedShot( SpeedVariation ), true, false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Fire( float extra, bool burst, bool offhand )
	{
		if ( !IsActive || loading.HasValue != burst || (offhand && (!Powered || burst)) ) return;
		ref var shot = ref (offhand ? ref left : ref right);
		if ( !shot.Start( extra, SpeedVariation, ReleaseDelay, PrimaryDelay ) || !burst ) return;
		LoadRounds();
		feeding = false;
		loading = null;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		LoadSound.Enabled = IsActive && feeding && !Application.IsDedicatedServer;
		if ( holding && Ammo1 == 0 ) WeaponModel?.Renderer?.Animation.Parameters.TrySet( "charge_playback", 0f );
		if ( !Networking.IsHost || !IsActive ) return;
		LoadRounds();
		if ( left.Take() ) Launch( true );
		if ( right.Take() ) Launch( false );
	}

	void Launch( bool offhand )
	{
		var aim = AimRay;
		var eye = aim.Position;
		var direction = aim.Forward;
		var rotation = Rotation.LookAt( direction );
		var muzzle = eye + rotation * (offhand ? Offset.WithY( -Offset.y ) : Offset);
		var player = Holder as PlayerController;
		if ( !HasProjectileClearance( muzzle ) )
		{
			if ( !offhand ) Refund();
			return;
		}
		int count = offhand ? 0 : loaded;
		if ( count == 0 && !TakePrimaryAmmo() ) return;
		count = Math.Max( 1, count );
		if ( !offhand ) loaded = 0;
		var hit = BulletTrace( new Ray( eye, direction ), TraceDistance, 0 ).Run();
		// The original range trace returns a zero hit position on a miss.
		var target = hit.Hit ? hit.EndPosition : Vector3.Zero;
		float charge = ((target - HolderCenter).Length / DistancePerSecond).Clamp( ChargeRange.x, ChargeRange.y );
		float radius = player?.BodyRadius ?? 0;
		var velocity = player?.Velocity ?? Vector3.Zero;
		for ( int i = 0; i < count; ++i )
		{
			var offset = count == 1 ? (direction + Vector3.Up * 0.5f) * radius : Vector3.Random.Normal * (45 * Units.InchesPerUnit);
			var round = (!offhand && unarmed ? UnarmedRound : ArmedRound).Clone( muzzle + offset, rotation );
			round.GetComponent<Grenade>().Launch( direction, velocity, charge, Attacker, 0 );
			round.GetComponent<Rigidbody>().Velocity += direction * Vector3.Dot( velocity, direction );
			round.NetworkSpawn();
		}
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost )
		{
			feeding = false;
			Refund();
		}
		LoadSound.Enabled = false;
		holding = false;
		loading = null;
		right.Cancel();
		left.Cancel();
		base.OnHolstered();
	}
}
