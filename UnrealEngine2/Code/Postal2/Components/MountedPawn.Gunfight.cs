using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : BaseCombatWeapon.IEvents
{
	[Property] public string FarFirearm { get; set; }
	[Property] public string CloseFirearm { get; set; }
	[Property] public float WeaponChangeDistance { get; set; }
	[Property] public float FleeBelowHealth { get; set; }
	[Property] public bool Authority { get; set; }
	[Property] public bool FriendOfAuthority { get; set; }
	[Property] public bool Animal { get; set; }
	[Property] public bool Police { get; set; }
	GameObject opponent;
	BaseNpcInventory inventory;

	internal bool HasViolentWeapon => FarFirearm is not null || GetComponent<BaseNpcInventory>()?.Items.Any(
		item => item is BaseCombatWeapon && item is not Weapons.Weapon { Violent: false } ) == true;

	bool HasUsableFirearm => FarFirearm is not null || CarriedFirearm().IsValid();

	BaseCombatWeapon CarriedFirearm()
	{
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		if ( !inventory.IsValid() ) return null;
		if ( inventory.ActiveItem is Weapons.Firearm { UsableByNpcs: true } active ) return active;
		return inventory.Items.OfType<Weapons.Firearm>().FirstOrDefault( weapon => weapon.UsableByNpcs );
	}

	BaseSchedule SelectGunfight()
	{
		if ( opponent is null ) return null;
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		if ( !IsLiveTarget( opponent ) )
		{
			inventory?.Switch( null, allowHolster: true );
			opponent = null;
			return null;
		}

		var active = inventory?.ActiveItem as BaseCombatWeapon;
		float threshold = WeaponChangeDistance;
		if ( active.IsValid() ) threshold *= active.GameObject.PrefabInstanceSource == CloseFirearm ? 1.2f : 0.8f;
		var path = WorldPosition.Distance( opponent.WorldPosition ) < threshold ? CloseFirearm : FarFirearm;
		if ( path is null )
		{
			active = CarriedFirearm();
			if ( !active.IsValid() )
			{
				danger = opponent;
				opponent = null;
				return null;
			}
			if ( active != inventory.ActiveItem ) inventory.Switch( active );
		}
		else if ( !active.IsValid() || active.GameObject.PrefabInstanceSource != path )
		{
			active = EquipFirearm( path );
			if ( !active.IsValid() ) return null;
		}
		var engage = GetSchedule<CombatEngageSchedule>();
		engage.Target = opponent;
		engage.Weapon = active;
		engage.EngageSpeed = Movement.RunSpeed;
		return engage;
	}

	BaseCombatWeapon EquipFirearm( string path )
	{
		if ( path is null ) return null;
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		var item = inventory.Items.FirstOrDefault( i => i.GameObject.PrefabInstanceSource == path ) ?? inventory.Pickup( path );
		if ( item is not BaseCombatWeapon weapon ) return null;
		if ( inventory.ActiveItem != weapon ) inventory.Switch( weapon );
		return weapon;
	}

	public override Relationship GetRelationship( GameObject other )
	{
		if ( other.IsValid() && other == opponent ) return new( Disposition.Hostile );
		if ( PlayerIsEnemy && SafeDistance > 0 && !Stationary && other.IsValid() && other.GetComponent<PlayerController>().IsValid() )
		{
			if ( !HasViolentWeapon ) return new( Disposition.Fearful );
			if ( WorldPosition.DistanceSquared( other.WorldPosition ) < RecognitionRange * RecognitionRange ) return new( Disposition.Hostile );
		}
		const float searchRadius = 512 * Units.InchesPerUnit;
		if ( other.IsValid() && HatesGang( other ) && WorldPosition.DistanceSquared( other.WorldPosition ) < searchRadius * searchRadius )
			return new( Disposition.Hostile );
		if ( Cat.IsValid() && other.IsValid() && CatchableCat.IsRunner( other ) ) return new( Disposition.Fearful );
		return base.GetRelationship( other );
	}

	void UpdateWeaponPose( BaseInventoryItem previous, BaseInventoryItem current )
	{
		if ( !Renderer.IsValid() ) return;
		var parameters = Renderer.Animation.Parameters;
		var weapon = current as BaseCombatWeapon;
		bool armed = weapon.IsValid() && (FarFirearm is not null || weapon is Weapons.Firearm);
		if ( armed ) parameters.TrySet( "gun_style", weapon.HoldType == WeaponHolds.Pistol ? 0f : 1f );
		parameters.TrySet( "gun_weight", armed ? 1f : 0f );
	}

	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( !Renderer.IsValid() || (FarFirearm is null && weapon is not Weapons.Firearm) ) return;
		var parameters = Renderer.Animation.Parameters;
		if ( name == WeaponEvents.Deploy ) parameters.TryTrigger( "gun_draw" );
		if ( name == WeaponEvents.Attack && Animation.IsValid() && Animation.IsGrounded && Animation.MoveVelocity.WithZ( 0 ).LengthSquared < 1 )
			parameters.TryTrigger( "gun_fire" );
		if ( name == WeaponEvents.Reload ) parameters.TryTrigger( "gun_reload" );
	}
}
