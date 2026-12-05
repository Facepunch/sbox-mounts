using GoldSrc.Bsp;
using GoldSrc.HalfLife;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private bool TrySpawnPickup( Entity entity )
	{
		var name = entity.ClassName.ToLowerInvariant();
		var weapon = name.StartsWith( "weapon_", System.StringComparison.Ordinal );
		var svenAmmo = Host is SvenCoopMount && name.StartsWith( "ammo_", System.StringComparison.Ordinal );
		if ( Host is not HalfLifeMount && !(Host is SvenCoopMount && (weapon || svenAmmo)) ) return false;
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
			var canonical = name switch { "weapon_glock" => "weapon_9mmhandgun", "weapon_mp5" => "weapon_9mmar", "weapon_python" => "weapon_357", _ => name };
			var path = $"mount://{Host.Ident}/entities/items/{canonical}.prefab";
			if ( Host.GetByPath( path ) is not WeaponPickupLoader ) return false;
			go = GameObject.Clone( PrefabFile.Load( path ), transform, startEnabled: false );
		}
		else if ( svenAmmo )
		{
			if ( Host.GetByPath( itemPath ) is not AmmoPickupLoader || PrefabFile.Load( itemPath ) is not { } prefab ) return false;
			go = GameObject.Clone( prefab, transform, startEnabled: false );
		}
		else
		{
			var canonical = name switch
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
			var path = $"mount://{Host.Ident}/entities/items/{canonical}.prefab";
			if ( Host.GetByPath( path ) is not AmmoPickupLoader || PrefabFile.Load( path ) is not { } prefab ) return false;
			go = GameObject.Clone( prefab, transform, startEnabled: false );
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
}
