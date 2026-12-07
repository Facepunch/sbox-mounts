using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Taurus .357 MAG" ), Category( "Cry of Fear" )]
[WeaponPickup( "revolver", "revolver", 50, WeaponBucket.Sidearm, 3, SelectionBucket = 4, Weight = 5, ModelDirectory = "models/weapons/revolver", Mount = "cof" )]
public sealed class Revolver : IronSightWeapon
{
	const float OpenTime = 1.5f;
	const float EjectTime = 0.2f;
	const float InsertContact = 0.5f;
	const float InsertInterval = 0.83f;
	const float CloseTime = 1;

	TimeUntil? _ejectAt, _insertAt, _closeAt;
	bool _requestedClose;
	int _occupiedChambers;

	internal override bool HasGunMelee => true;
	internal override int PlayerMuzzleFlash => 1;
	internal override Vector2 PelletSpread => Vector2.One * 0.02618f;
	internal override string WorldModelPath => "police/models/weapons/revolver/p_revolver.mdl";
	internal override string ShotSound => "weapons_new/revolver/revolver_fire.wav";
	internal override string ShotSequence => Zoomed ? "iron_shoot" : "shoot1";
	internal override float? IdleAfterShot => 1;
	internal override string ReloadSequence => "reload_start";
	internal override float IdleAfterReloadStart => OpenTime;
	internal override (string Name, float? Delay) IdleAnimation => (Zoomed ? "iron_idle" : "idle1", null);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		ClipMaxSize = 5;
		PrimaryAutomatic = false;
		PrimaryDelay = 0.65f;
		SecondaryDelay = 0.65f;
		DeployTime = 1;
		IncrementalReloading = true;
		ReloadStartTime = OpenTime + InsertContact;
		ReloadTime = InsertInterval;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 40, Range = 8192, Radius = 0 };
	}

	internal void ApplyMapAmmo( int rounds )
	{
		if ( rounds == -2 ) StartingAmmo = ClipMaxSize;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		var reserve = StartingAmmo;
		StartingAmmo = 0;
		// The runtime cylinder count is not serialized on the map's pickup.
		if ( reserve > 0 ) Clip1 = 0;
		base.OnAdded( inventory );
		if ( reserve > 0 ) inventory.GiveAmmo( PrimaryAmmoType, reserve );
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( StartingAmmo <= 0 || !inventory.Items.Any( item => item is Revolver &&
			item.GameObject.PrefabInstanceSource == GameObject.PrefabInstanceSource ) ) return base.OnAdding( inventory );

		if ( inventory.GiveAmmo( PrimaryAmmoType, StartingAmmo ) > 0 ) GameObject.Destroy();
		return false;
	}

	public override void PrimaryAttack()
	{
		if ( !HasPrimaryAmmo() ) return;
		base.PrimaryAttack();
		SetNextSecondaryFire( SecondaryDelay );
		if ( Clip1 == 0 ) SetNextPrimaryFire( 1 );
	}

	public override void DryFire()
	{
		if ( AutoReload && CanReload() )
		{
			Reload();
			return;
		}
		PlaySample( "weapons_new/glock/weapon_fire_empty.wav" );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( Zoomed ? "iron_shoot_empty" : "shoot_noshot" );
		SetNextFire( 0.25f );
	}

	protected override bool WantsPrimaryAttack() => !IsReloading && base.WantsPrimaryAttack();
	protected override bool WantsSecondaryAttack() => !IsReloading && base.WantsSecondaryAttack();

	protected override void Think()
	{
		base.Think();
		if ( IsReloading && Input.Pressed( "attack1" ) ) RequestEarlyClose();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void RequestEarlyClose()
	{
		if ( IsActive && IsReloading ) _requestedClose = true;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		SetChambers( Clip1 );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		_ejectAt = EjectTime;
		_insertAt = OpenTime;
		_requestedClose = false;
		if ( Networking.IsHost ) Clip1 = 0;
	}

	protected override void OnReloadInserted()
	{
		base.OnReloadInserted();
		SetChambers( Clip1 );
		_insertAt = InsertInterval - InsertContact;
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		_ejectAt = _insertAt = null;
		if ( !IsActive ) return;
		var delay = _requestedClose ? 0 : InsertInterval - InsertContact;
		_closeAt = delay;
		SetNextFire( delay + CloseTime );
		_requestedClose = false;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _ejectAt is { } eject && eject <= 0 )
		{
			_ejectAt = null;
			if ( IsReloading )
			{
				EjectShells( _occupiedChambers, false, "models/shell.mdl" );
				SetChambers( 0 );
			}
		}

		if ( _insertAt is { } insert && insert <= 0 )
		{
			_insertAt = null;
			if ( IsReloading )
			{
				if ( Networking.IsHost && _requestedClose && Clip1 > 0 ) CancelReload();
				else ViewModel?.GetComponent<StudioWeaponView>()?.Play( $"reload_insert{Clip1 + 1}" );
			}
		}

		if ( _closeAt is { } close && close <= 0 )
		{
			_closeAt = null;
			if ( IsActive ) ViewModel?.GetComponent<StudioWeaponView>()?.Play( "reload_end", idleAfter: CloseTime );
		}
	}

	void SetChambers( int count )
	{
		_occupiedChambers = System.Math.Clamp( count, 0, ClipMaxSize );
		ViewModel?.GetComponent<SkinnedModelRenderer>()?.SetBodyGroup( "shells", _occupiedChambers );
	}

	protected override void OnHolstered()
	{
		_ejectAt = _insertAt = _closeAt = null;
		_requestedClose = false;
		base.OnHolstered();
	}
}
