using GoldSrc.Bsp;
using GoldSrc.HalfLife;
using GoldSrc.Maps;
using GoldSrc.SvenCoop;

namespace GoldSrc;

public class SvenCoopMount : GameMount
{
	public override string Ident => "svencoop";
	public override string Title => "Sven Co-op";
	public override long AppId => 225840;
	public override IReadOnlyList<string> GameDirs => ["svencoop"];

	internal static void MountAmmoPickups( MountContext context, Dictionary<string, string> models )
	{
		context.Add( ResourceType.GameResource, Rifle.GrenadeAmmoPath, new AmmoLoader( "M203 Grenades", 10 ) );
		(string ClassName, string Title, string Model, string Pool, int Amount)[] pickups =
		[
			("ammo_556", "5.56mm Ammo Box", "w_saw_clip", "556", 100),
			("ammo_556clip", "5.56mm Magazine", "w_9mmarclip", "556", 30),
			("ammo_argrenades", "M203 Grenades", "w_argrenade", "argrenades", 2),
			("ammo_uziclip", "Uzi Magazine", "w_uzi_clip", "9mm", 32),
		];
		foreach ( var (className, title, model, pool, amount) in pickups )
		{
			if ( !models.TryGetValue( $"models/{model}.mdl", out var modelPath ) ) continue;
			var loader = new AmmoPickupLoader( title, modelPath, pool, amount, 0 );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{className}.prefab", loader );
		}
	}

	internal override UseType ConfigureRelay( Relay relay, Entity entity )
	{
		if ( relay.FireOnSpawn ) return base.ConfigureRelay( relay, entity );
		relay.SelfActivator = (entity.SpawnFlags & 64) == 0;
		relay.KeepDelayedActivator = true;
		relay.Value = entity.GetFloat( "triggervalue" );
		relay.ResetDelay = entity.GetFloat( "m_flDelayBeforeReset" );
		return entity.GetInt( "triggerstate" ) switch
		{
			0 => UseType.Off,
			1 => UseType.On,
			3 => UseType.Set,
			4 => UseType.Kill,
			_ => UseType.Toggle
		};
	}

	internal override MapEntity CreatePointEntity( Entity entity )
	{
		if ( entity.ClassName == "monster_tripmine" && GetByPath( $"mount://{Ident}/entities/items/weapon_tripmine.prefab" ) is WeaponPickupLoader )
			return PlacedCharge.CreateMapMine( entity, this );

		if ( entity.ClassName is not ("trigger_random" or "trigger_random_time" or "trigger_random_unique") ) return null;
		var random = MapBuilder.CreatePoint( entity ).AddComponent<RandomTrigger>();
		var flags = entity.SpawnFlags;
		random.Timed = entity.ClassName == "trigger_random_time" || (flags & 8) != 0;
		random.Unique = entity.ClassName == "trigger_random_unique" || (flags & 16) != 0;
		random.Reusable = (flags & (entity.ClassName == "trigger_random_unique" ? 1 : 4)) != 0;
		random.StartOn = (flags & 1) != 0;
		random.Once = (flags & 2) != 0;
		random.MinDelay = entity.GetFloat( "min_delay" );
		random.MaxDelay = entity.GetFloat( "max_delay" );
		var count = System.Math.Clamp( entity.GetInt( "target_count", 4 ), 0, 16 );
		for ( int i = 1; i <= count; i++ ) random.Targets.Add( entity.GetString( $"target{i}" ) );
		return random;
	}

	internal override void MountGameEntities( MountContext context, Dictionary<string, string> models ) =>
		MountAmmoPickups( context, models );

	internal override bool TrySpawnPickup( MapBuilder map, Entity entity )
	{
		var path = $"mount://{Ident}/entities/items/{entity.ClassName.ToLowerInvariant()}.prefab";
		if ( GetByPath( path ) is not (HalfLife.WeaponPickupLoader or HalfLife.AmmoPickupLoader)
			|| PrefabFile.Load( path ) is not { } prefab ) return false;

		var go = GameObject.Clone( prefab, new Transform( entity.Origin, entity.Rotation ), startEnabled: false );
		go.Name = MapBuilder.EntityName( entity );
		var marker = go.AddComponent<Relay>();
		marker.TargetName = entity.TargetName;
		map.RegisterTarget( entity, marker, null, null, null, nameof( MapEntity.Kill ) );
		map.WireTrigger( entity, marker );
		go.Enabled = true;
		return true;
	}
}
