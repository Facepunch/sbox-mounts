using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CrackLifeAnniversary;

[Title( "Money" ), Category( "Crack-Life: Anniversary" )]
[WeaponPickup( "money", "cash", 250, WeaponBucket.Equipment, 0, SelectionBucket = 0, Weight = 0, SkipAutoSelect = true, Mount = "clanniversary" )]
public sealed class Money : StudioWeapon
{
	// The weapon contributes one bill up to its ItemInfo limit. Loose cash pickups can go higher.
	const int BillLimit = 200;
	internal const string CashSound = "weapons/cash.wav";

	internal override string WorldModelPath => "models/p_crowbar.mdl";
	internal override (string Name, float? Delay) IdleAnimation => Game.Random.Float() <= 0.5f
		? ("idle", null) : ("fidget", null);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Melee;
		UsesClips = false;
		StartingAmmo = 1;
	}

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( !inventory.Items.Any( item => item is Money && item != this ) ) return base.OnAdding( inventory );
		if ( CollectBill( inventory, StartingAmmo ) )
		{
			GetComponent<Relay>()?.Trigger( inventory.GameObject );
			GameObject.Destroy();
		}
		return false;
	}

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		var bills = StartingAmmo;
		StartingAmmo = 0;
		CollectBill( inventory, bills );
		base.OnAdded( inventory );
	}

	bool CollectBill( BaseInventoryComponent inventory, int bills )
	{
		var amount = System.Math.Min( bills, BillLimit - inventory.GetAmmo( PrimaryAmmoType ) );
		if ( inventory.GiveAmmo( PrimaryAmmoType, amount ) == 0 ) return false;
		ContentMount?.NpcAudio.Emit( CashSound, WorldPosition );
		return true;
	}
}
