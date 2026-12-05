using GoldSrc.Bsp;
using GoldSrc.HalfLife;

namespace GoldSrc.Maps;

partial class MapBuilder
{
	private bool TrySpawnPickup( Entity entity )
	{
		var name = entity.ClassName.ToLowerInvariant();
		var halfLifeItems = HasHalfLifeItems;
		var phoneBattery = Host is CryOfFearMount && name == "item_phonebattery";
		var valve = Host is CryOfFearMount && name == "item_key" && entity.GetString( "message" ) == CryOfFear.ValvePickup.ItemFile;
		var storyItem = !valve && Host is CryOfFearMount campaign && name == "item_key"
			? CryOfFear.StoryItem.Definition.Read( campaign, entity.GetString( "message" ) ) : null;
		var weapon = name.StartsWith( "weapon_", System.StringComparison.Ordinal ) ||
			name.StartsWith( "tf_weapon_", System.StringComparison.Ordinal );
		var customAmmo = GetCustomAmmo( name );
		if ( !weapon && !phoneBattery && !valve && storyItem is null && !halfLifeItems && customAmmo.Model is null ) return false;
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
		if ( phoneBattery )
		{
			var model = LoadMountedModel( "models/items/phone_battery.mdl" );
			if ( model is not { IsError: false } ) return false;
			go = CryOfFear.PhoneBattery.Create( transform, model );
		}
		else if ( valve )
		{
			var model = LoadMountedModel( entity.GetString( "model" ) ?? CryOfFear.ValvePickup.ItemModel );
			if ( model is not { IsError: false } ) return false;
			go = CryOfFear.ValvePickup.Create( transform, model );
		}
		else if ( storyItem is not null )
		{
			var model = LoadMountedModel( entity.GetString( "model" ) ?? storyItem.Model );
			if ( model is not { IsError: false } ) return false;
			go = CryOfFear.StoryItem.Create( transform, storyItem, model, entity.GetString( "customsound" ) ).GameObject;
		}
		else if ( weapon )
		{
			var path = GetWeaponPickupPath( name );
			if ( path is null ) return false;
			go = GameObject.Clone( PrefabFile.Load( path ), transform, startEnabled: false );
			if ( go.GetComponent<CryOfFear.Syringe>( true ) is { } syringe )
				syringe.StartingAmmo = System.Math.Max( 1, entity.GetInt( "frags" ) );
			else if ( go.GetComponent<CryOfFear.EmergencyFlare>( true ) is { } flare )
				flare.StartingAmmo = System.Math.Max( 1, entity.GetInt( "frags" ) );
			else if ( go.GetComponent<CryOfFear.Famas>( true ) is { } famas )
				famas.ApplyMapAmmo( entity.GetInt( "frags" ) );
			else if ( go.GetComponent<CryOfFear.WheelchairBrowning>( true ) is { } browning )
				browning.ApplyMapAmmo( entity.GetInt( "frags" ) );
			else if ( go.GetComponent<CryOfFear.PhotoCamera>( true ) is { } camera )
				camera.WideFlash = (entity.SpawnFlags & 1) != 0;
			else if ( go.GetComponent<CryOfFear.Mp5>( true ) is { } mp5 )
				mp5.ApplyMapAmmo( entity.GetInt( "frags" ) );
			else if ( go.GetComponent<CryOfFear.Revolver>( true ) is { } revolver )
				revolver.ApplyMapAmmo( entity.GetInt( "frags" ) );
		}
		else
		{
			var (model, pool, amount) = GetAmmoPickup( name, customAmmo );
			if ( model is null ) return false;
			var ammoPath = $"mount://{Host.Ident}/ammo/{pool}.ammo";
			var requiresAmmoResource = Host is CryOfFearMount;
			if ( requiresAmmoResource && Host.GetByPath( ammoPath ) is null ) return false;
			var resource = LoadMountedModel( $"models/{model}.mdl" );
			if ( resource is not { IsError: false } ) return false;
			var ammo = GameResource.Load<BaseAmmoResource>( ammoPath );
			if ( requiresAmmoResource && ammo is null ) return false;
			go = HalfLife.AmmoPickup.Create( transform, resource, ammo, amount, pool );
			var pickup = go.GetComponent<HalfLife.AmmoPickup>();
			if ( Host is CryOfFearMount )
				pickup.SoundMount = Host.Ident;
			if ( Host is CryOfFearMount )
				pickup.PickupSound = "weapons/item_get.wav";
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

	private bool HasHalfLifeItems => Host is HalfLifeMount;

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
			(CryOfFearMount, "ammo_glock") => ("ammo/clip", "glock", 15),
			(CryOfFearMount, "ammo_shells") => ("ammo/ammo_shotshells", "buckshot", 9),
			(CryOfFearMount, "ammo_p345") => ("ammo/p345_clip", "p345", 8),
			(CryOfFearMount, "ammo_vp70") => ("ammo/vp70_clip", "vp70", 18),
			(CryOfFearMount, "ammo_m16") => ("ammo/ammo_m16", "m16", 20),
			(CryOfFearMount, "ammo_tmp") => ("ammo/ammo_tmp", "tmp", 30),
			(CryOfFearMount, "ammo_revolver") => ("ammo/ammo_revolver", "revolver", 5),
			(CryOfFearMount, "ammo_g43") => ("ammo/ammo_g43", "g43", 10),
			(CryOfFearMount, "ammo_rifle") => ("ammo/ammo_rifle", "rifle", 5),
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
