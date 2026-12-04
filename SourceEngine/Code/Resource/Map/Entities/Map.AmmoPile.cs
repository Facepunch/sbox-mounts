namespace Source1;

partial class MapLoader
{
	private abstract class UsablePickupLoader( string fallbackModel ) : PropEntityLoader
	{
		protected override MapProp Read( MapEntity entity )
		{
			var prop = base.Read( entity );
			return string.IsNullOrWhiteSpace( prop.Model ) ? prop with { Model = fallbackModel } : prop;
		}

		protected override Component Configure( MapEntity entity, GameObject instance )
		{
			MakeNetworkRoot( instance );
			if ( entity.Integer( "solid", 6 ) == 0 )
			{
				var trigger = instance.AddComponent<ModelCollider>();
				trigger.IsTrigger = true;
				trigger.Static = true;
				trigger.Model = instance.GetComponent<ModelRenderer>().Model;
			}
			return AddPickup( instance );
		}

		protected abstract Component AddPickup( GameObject instance );
	}

	private sealed class AmmoPileLoader() : UsablePickupLoader( "models/props/terror/ammo_stack.mdl" )
	{
		protected override Component AddPickup( GameObject instance ) => instance.AddComponent<L4d2.AmmoPile>();
	}

	private sealed class SmgRackLoader( SourceGameMount mount, string weaponClass )
		: UsablePickupLoader( mount.FindWeaponScript( null, null, null, weaponClass )?.WorldModel )
	{
		protected override Component AddPickup( GameObject instance )
		{
			var rack = instance.AddComponent<L4d2.WeaponRack>();
			rack.WeaponPath = $"mount://{mount.Ident}/entities/weapons/{weaponClass["weapon_".Length..]}.prefab";
			return rack;
		}
	}
}
