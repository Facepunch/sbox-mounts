using GoldSrc.Bsp;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc;

public partial class GameMount
{
	static void MountWeapons( MountContext context, GameplayModels models, (TypeDescription Type, WeaponPickupAttribute Pickup)[] weapons )
	{
		foreach ( var ammo in weapons.Select( weapon => weapon.Pickup ).Where( pickup => pickup.Ammo is not null ).GroupBy( pickup => pickup.Ammo ) )
			context.Add( ResourceType.GameResource, $"ammo/{ammo.Key}.ammo", new AmmoLoader( ammo.Key, ammo.Max( pickup => pickup.Limit ) ) );

		foreach ( var (type, pickup) in weapons )
		{
			if ( models.Find( pickup.WorldPickupPath ) is null ) continue;
			var className = Path.GetFileNameWithoutExtension( pickup.PrefabPath );
			var icon = new WeaponIconLoader( className, pickup.HudIcon );
			context.Add( ResourceType.Texture, $"icons/{className}", icon );
			foreach ( var variant in models.Variants( pickup.WorldPickupPath ) )
			{
				var name = variant.Name( className );
				var preview = pickup.PreviewModel is null ? variant.Path : models.Find( pickup.ModelPath( pickup.PreviewModel ), variant.Original ) ?? variant.Path;
				if ( pickup.PreviewPitch != 0 )
				{
					var upright = $"previews/{name}";
					context.Add( ResourceType.Model, upright, new ModelLoader( preview, previewRotation: Rotation.FromPitch( pickup.PreviewPitch ) ) );
					preview = upright;
				}
				var loader = new WeaponPickupLoader( type, variant, preview, icon.Path );
				loader.Tags.Add( "weapon" );
				context.Add( ResourceType.PrefabFile, $"entities/items/{name}.prefab", loader );
			}
		}
	}

	internal bool TrySpawnWeapon( MapBuilder map, Entity entity, string name )
	{
		var path = $"mount://{Ident}/entities/items/{name}.prefab";
		if ( GetByPath( path ) is not (WeaponPickupLoader or AmmoPickupLoader) || PrefabFile.Load( path ) is not { } pickup ) return false;
		var go = GameObject.Clone( pickup, new Transform( entity.Origin, entity.Rotation ), startEnabled: false );
		go.Name = MapBuilder.EntityName( entity );
		return RegisterPickup( map, entity, go );
	}

	internal static bool RegisterPickup( MapBuilder map, Entity entity, GameObject go )
	{
		if ( go.GetComponent<AmmoPickup>( true ) is { } ammoPickup )
			ammoPickup.RespawnInMultiplayer = (entity.SpawnFlags & (1 << 30)) == 0;
		var marker = go.AddComponent<Relay>();
		marker.TargetName = entity.TargetName;
		map.RegisterTarget( entity, marker, null, null, null, nameof( MapEntity.Kill ) );
		map.WireTrigger( entity, marker );
		go.Enabled = true;
		return true;
	}
}
