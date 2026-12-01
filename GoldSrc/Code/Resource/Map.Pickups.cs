using GoldSrc.Bsp;
using GoldSrc.HalfLife;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private bool TrySpawnPickup( Entity entity )
	{
		var name = entity.ClassName.ToLowerInvariant();
		var halfLifeItems = HasHalfLifeItems;
		var weapon = name.StartsWith( "weapon_", System.StringComparison.Ordinal );
		var customAmmo = GetCustomAmmo( name );
		if ( !weapon && !halfLifeItems && customAmmo.Model is null ) return false;
		GameObject go;
		var transform = new Transform( entity.Origin, entity.Rotation );
		if ( name == "world_items" && entity.GetInt( "type" ) == 45 ) name = "item_suit";
		var itemPath = $"mount://{Host.Ident}/entities/items/{name}.prefab";
		if ( name == "weaponbox" || Host.GetByPath( itemPath ) is SuitItemLoader )
		{
			if ( name == "weaponbox" )
			{
				go = SuitItemLoader.Create( EntityName( entity ), name, LoadMountedModel( "models/w_weaponbox.mdl" ) );
				go.WorldTransform = transform;
			}
			else
			{
				if ( PrefabFile.Load( itemPath ) is not { } prefab ) return false;
				go = GameObject.Clone( prefab, transform, startEnabled: false );
				go.Name = EntityName( entity );
			}
			var item = go.GetComponent<SuitItem>();
			item.ShortLogon = (entity.SpawnFlags & 1) != 0;
			if ( name == "weaponbox" )
			{
				foreach ( var (key, value) in entity.KeyValues )
				{
					if ( !int.TryParse( value, out var count ) || count <= 0 || EntityFields.Contains( key ) ) continue;
					var pool = key.ToLowerInvariant() switch { "trip mine" => "tripmines", "satchel charge" => "satchels", _ => key.ToLowerInvariant() };
					var ammoPath = $"mount://{Host.Ident}/ammo/{pool}.ammo";
					if ( Host.GetByPath( ammoPath ) is not null ) item.Ammo[ammoPath] = count;
				}
			}
			item.TargetName = entity.TargetName;
			RegisterTarget( entity, item, null, null, null, nameof( MapEntity.Kill ) );
			WireTrigger( entity, item );
			go.Enabled = true;
			return true;
		}
		if ( weapon )
		{
			var path = GetWeaponPickupPath( name );
			if ( path is null ) return false;
			go = GameObject.Clone( PrefabFile.Load( path ), transform, startEnabled: false );
		}
		else
		{
			var (model, pool, amount) = GetAmmoPickup( name, customAmmo );
			if ( model is null ) return false;
			var ammoPath = $"mount://{Host.Ident}/ammo/{pool}.ammo";
			var requiresAmmoResource = Host is HalfLifeModMount or HalfLifeMModMount;
			if ( requiresAmmoResource && Host.GetByPath( ammoPath ) is null ) return false;
			var resource = LoadMountedModel( $"models/{model}.mdl" );
			if ( resource is not { IsError: false } ) return false;
			var ammo = GameResource.Load<BaseAmmoResource>( ammoPath );
			if ( requiresAmmoResource && ammo is null ) return false;
			go = HalfLife.AmmoPickup.Create( transform, resource, ammo, amount, pool );
			var pickup = go.GetComponent<HalfLife.AmmoPickup>();
			if ( Host is HalfLifeModMount )
				pickup.SoundMount = Host.Ident;
			if ( Host is HalfLifeMModMount && name is ("ammo_gaussclip" or "ammo_egonclip") )
			{
				go.GetComponent<ModelRenderer>().SetBodyGroup( "studio", name == "ammo_gaussclip" ? 13 : 14 );
				pickup.SoundMount = Host.Ident;
				pickup.PickupSound = "weapons/weapon_pickupammo_uranium.wav";
			}
		}

		go.Name = EntityName( entity );
		{
			var marker = go.AddComponent<Relay>();
			marker.TargetName = entity.TargetName;
			RegisterTarget( entity, marker, null, null, null, nameof( MapEntity.Kill ) );
			WireTrigger( entity, marker );
		}
		go.Enabled = true;
		return true;
	}

	private bool HasHalfLifeItems => Host is HalfLifeMount or HalfLifeModMount or HalfLifeMModMount;

	private string GetWeaponPickupPath( string name )
	{
		var canonical = !HasHalfLifeItems ? name : name switch
		{
			"weapon_glock" => "weapon_9mmhandgun", "weapon_mp5" => "weapon_9mmar", "weapon_python" => "weapon_357", _ => name
		};
		var path = $"mount://{Host.Ident}/entities/items/{canonical}.prefab";
		return Host.GetByPath( path ) is WeaponPickupLoader ? path : null;
	}

	private (string Model, string Pool, int Amount) GetCustomAmmo( string name ) =>
		(Host, name) switch
		{
			(HalfLifeMModMount, "ammo_gaussclip") => ("w_ammo_stack", "uranium", 20),
			(HalfLifeMModMount, "ammo_egonclip") => ("w_ammo_stack", "uranium", 60),
			_ => default
		};

	private static (string Model, string Pool, int Amount) GetAmmoPickup( string name, (string Model, string Pool, int Amount) customAmmo ) =>
		customAmmo.Model is not null ? customAmmo : name switch
		{
			"ammo_glockclip" or "ammo_9mmclip" => ("w_9mmclip", "9mm", 17),
			"ammo_mp5clip" or "ammo_9mmar" => ("w_9mmARclip", "9mm", 50),
			"ammo_9mmbox" => ("w_chainammo", "9mm", 200),
			"ammo_mp5grenades" or "ammo_argrenades" => ("w_ARgrenade", "argrenades", 2),
			"ammo_buckshot" => ("w_shotbox", "buckshot", 12),
			"ammo_357" => ("w_357ammobox", "357", 6),
			"ammo_gaussclip" => ("w_gaussammo", "uranium", 20),
			"ammo_crossbow" => ("w_crossbow_clip", "bolts", 5),
			"ammo_rpgclip" => ("w_rpgammo", "rockets", 1),
			_ => (null, null, 0)
		};
}
