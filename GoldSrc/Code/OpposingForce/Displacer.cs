using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Displacer" ), Category( "Opposing Force" )]
[WeaponPickup( "displacer", "uranium", 100, WeaponBucket.Explosive, 7, Mount = "opfor", AmmoMount = "hl1", SelectionBucket = 5, Weight = 10 )]
public sealed class Displacer : StudioWeapon
{
	private const int ShotCost = 20, WarpCost = 60;
	private const float ChargeTime = 1;
	private enum Charge { None, Shot, Warp }

	private Charge _charge;
	private TimeUntil _charged, _ready;
	private SoundHandle _spin;

	internal override bool CanIdle => _charge == Charge.None;
	internal override (string Name, float? Delay) IdleAnimation => Game.Random.Int( 0, 1 ) == 0 ? ("idle1", 3) : ("idle2", 3);
	internal override string ShotSequence => "fire";

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		UsesClips = false;
		StartingAmmo = 40;
		PrimaryDelay = 2.5f;
		SecondaryDelay = 1.5f;
	}

	public override bool HasPrimaryAmmo() => !IsHeld || Ammo1 >= ShotCost;
	public override bool HasSecondaryAmmo() => !IsHeld || Ammo1 >= WarpCost;
	public override bool CanPrimaryAttack() => _charge == Charge.None && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => _charge == Charge.None && base.CanSecondaryAttack();
	public override void PrimaryAttack() => BeginCharge( false );
	public override void SecondaryAttack() => BeginCharge( true );
	public override void DryFire() => PlaySample( "buttons/button11.wav", 0.85f );

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void BeginCharge( bool warp )
	{
		if ( !IsActive || !Owner.IsValid() || _charge != Charge.None || _ready > 0 ) return;
		if ( Ammo1 < (warp ? WarpCost : ShotCost) )
		{
			_ready = 0.5f;
			ShowCompletion( false, false );
			return;
		}

		_charge = warp ? Charge.Warp : Charge.Shot;
		_ready = warp ? SecondaryDelay : PrimaryDelay;
		_charged = ChargeTime;
		ShowCharge( warp );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _spin.IsValid() ) _spin.Position = WorldPosition;
		if ( !Networking.IsHost || _charge == Charge.None || _charged > 0 ) return;

		var warp = _charge == Charge.Warp;
		_charge = Charge.None;
		if ( !IsActive || !Owner.IsValid() )
		{
			StopSpin();
			return;
		}

		if ( warp )
		{
			var destination = WeaponDamage.Deathmatch ? DisplacerTravel.SelectMultiplayerSpawn( Owner ) : null;
			if ( destination is null || !TakePrimaryAmmo( WarpCost ) )
			{
				ShowCompletion( false, true );
				return;
			}

			var departure = Owner.WorldPosition;
			DisplacerTravel.Depart( Owner, destination.Value );
			DisplacerBall.Departure( Owner.GameObject, departure + Vector3.Up * 36 );
			_ready = 2;
			ShowCompletion( true, true );
		}
		else if ( TakePrimaryAmmo( ShotCost ) )
		{
			var muzzle = OffsetLaunchRay( new Vector3( 8, 0, -8 ) );
			DisplacerBall.Fire( Owner.GameObject, muzzle );
			ShowCompletion( true, false );
		}
		else ShowCompletion( false, false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowCharge( bool warp )
	{
		SetNextFire( warp ? SecondaryDelay : PrimaryDelay );
		StopSpin();
		_spin = PlaySample( warp ? "weapons/displacer_spin2.wav" : "weapons/displacer_spin.wav", Game.Random.Float( 0.8f, 0.9f ) );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "spinup", holdLastFrame: true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowCompletion( bool fired, bool warp )
	{
		StopSpin();
		if ( !fired )
		{
			PlaySample( "buttons/button11.wav", 0.85f );
			ViewModel?.GetComponent<StudioWeaponView>()?.Play( "idle1" );
			return;
		}

		if ( warp ) SetNextFire( 2 );
		PlaySample( warp ? "weapons/displacer_self.wav" : "weapons/displacer_fire.wav", Game.Random.Float( 0.8f, 0.9f ) );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( ShotSequence, idleAfter: 1 );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnHolstered()
	{
		_charge = Charge.None;
		StopSpin();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		_charge = Charge.None;
		StopSpin();
		base.OnDisabled();
	}

	private void StopSpin()
	{
		_spin?.Stop();
		_spin = null;
	}
}
