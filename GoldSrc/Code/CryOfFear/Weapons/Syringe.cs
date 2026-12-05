using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "Morphine Syringe" ), Category( "Cry of Fear" )]
[WeaponPickup( "syringe", "syringe", 10, WeaponBucket.Equipment, 4, SelectionBucket = 3, Weight = 1, SkipAutoSelect = true,
	ModelDirectory = "models/weapons/syringe", Mount = "cof" )]
public sealed class Syringe : CrowbarWeapon
{
	const float SelfInjectionDelay = 2;
	const float PartnerInjectionDelay = 1.5f;
	const float FinishInjectionDelay = 1.5f;
	const int Healing = 80;

	PlayerController _patient;
	TimeUntil _injectAt, _retireAt, _nextUse;
	bool _finishing;

	internal override string WorldModelPath => "police/models/weapons/syringe/p_syringe.mdl";
	internal override string DeploySequence => "deploy";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);

	internal override void Configure()
	{
		UsesClips = false;
		StartingAmmo = 1;
		HoldType = WeaponHolds.Throwable;
		PrimaryAutomatic = false;
		DeployTime = 1;
		PrimaryDelay = 5;
		SecondaryDelay = 1;
		Ballistics = new() { Range = 48 };
	}

	public override void DryFire() { }

	public override bool CanSecondaryAttack() =>
		!MapState.SoloCampaign && HasPrimaryAmmo() && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		BeginInjection( false );
	}

	public override void SecondaryAttack() => BeginInjection( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginInjection( bool partner )
	{
		if ( !IsActive || !Owner.IsValid() || !HasPrimaryAmmo() || _nextUse > 0 ||
			MapState.PlayerVitals( Owner ) is not { Health: > 0 } ) return;

		if ( partner )
		{
			if ( MapState.SoloCampaign ) return;
			var hit = BulletTrace( AimRay, Ballistics.Range, 0 ).Run();
			var patient = hit.GameObject?.GetComponentInParent<PlayerController>();
			if ( !patient.IsValid() || patient == Owner ||
				MapState.PlayerVitals( patient ) is not { Health: > 0 } vitals || vitals.Health >= vitals.MaxHealth )
			{
				_nextUse = SecondaryDelay;
				PlayInjection( "stab_miss", SecondaryDelay, 1.5f );
				return;
			}
			_patient = patient;
			_injectAt = PartnerInjectionDelay;
			_nextUse = 8;
			PlayInjection( "stab", 8, 2.8f );
			return;
		}

		_patient = Owner;
		_injectAt = SelfInjectionDelay;
		_nextUse = PrimaryDelay;
		PlayInjection( "use", PrimaryDelay, SelfInjectionDelay + FinishInjectionDelay );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayInjection( string sequence, float cooldown, float idleAfter )
	{
		if ( IsProxy ) return;
		SetNextFire( cooldown );
		PostWeaponEvent( WeaponEvents.Attack );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, idleAfter: idleAfter );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !Inventory.IsValid() ) return;

		if ( _patient is not null && _injectAt <= 0 )
		{
			var patient = _patient;
			_patient = null;
			if ( IsActive && patient.IsValid() && MapState.PlayerVitals( patient ) is { Health: > 0 } &&
				Inventory.TakeAmmo( PrimaryAmmoType, 1 ) == 1 )
			{
				patient.GameObject.GetOrAddComponent<MorphineHealing>().Begin( Healing );
				if ( patient != Owner )
					ContentMount?.NpcAudio.Emit( "weapons/syringe/syringe_insert.wav", patient.WorldPosition, attenuation: 0.8f );
				_retireAt = FinishInjectionDelay;
				_finishing = true;
			}
		}

		if ( !_finishing || _retireAt > 0 ) return;
		_finishing = false;
		if ( HasPrimaryAmmo() ) PlayInjection( "deploy", System.MathF.Max( 1, _nextUse ), 1 );
		else Inventory.Remove( this );
	}

	protected override bool OnHolstering( BaseInventoryItem next ) =>
		_nextUse <= 0 && NextPrimaryFire <= 0 && base.OnHolstering( next );

	protected override void OnHolstered()
	{
		_patient = null;
		_finishing = false;
		base.OnHolstered();
	}
}
