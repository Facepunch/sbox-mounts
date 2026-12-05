using GoldSrc.Bsp;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.BrutalHalfLife;

public sealed class BrutalHalfLifeMount : HalfLifeModMount
{
	internal const string HumanGibModel = "mount://bhl/bhl_v3/models/hgibs1.mdl.vmdl";

	public override string Ident => "bhl";
	public override string Title => "Brutal Half-Life";
	protected override string ModDirectory => "bhl_v3";

	static readonly IReadOnlyList<int> ZombieLimbs = [5, 6];
	static readonly IReadOnlyList<int> ScientistLimbs = [21, 22];
	static readonly IReadOnlyList<int> GuardLimbs = [8, 9];

	internal override GibPresentation? GetGibPresentation( string modelPath )
	{
		return System.IO.Path.GetFileName( modelPath ).ToLowerInvariant() switch
		{
			"hgrunt.mdl.vmdl" => new( HumanGibModel, Head: 12 ),
			"scientist.mdl.vmdl" => new( HumanGibModel, Head: 20, Limbs: ScientistLimbs ),
			"barney.mdl.vmdl" => new( HumanGibModel, Head: 7, Limbs: GuardLimbs ),
			"zombie.mdl.vmdl" => new( $"mount://{Ident}/{ModDirectory}/models/agibs1.mdl.vmdl", Head: 4, Limbs: ZombieLimbs ),
			_ => null
		};
	}

	internal override bool IsLoopingSound( string path ) =>
		path is "sound/weapons/tntloop.wav" or "sound/ambience/steamjet1.wav";

	internal override void ConfigureNpcPrefab( Npc npc )
	{
		if ( npc is BrutalScientist or BrutalSittingScientist ) npc.GameObject.AddComponent<ScientistAppearance>();
	}

	internal override void ConfigureMapNpc( Npc npc, Entity entity, string mapPath )
	{
		if ( npc is BrutalHeadcrab crab ) crab.ApplyMapSpawn( entity, System.IO.Path.GetFileNameWithoutExtension( mapPath ) );
	}

	internal override void ConfigureMapMonster( Monster monster )
	{
		if ( monster.Npc is null or BrutalHeadcrab or BrutalGuard or BrutalScientist )
			monster.GameObject.AddComponent<ScriptedActor>();
	}

	internal override string GetMapMonsterModel( Entity entity ) =>
		entity.ClassName == "monster_furniture" ? entity.GetString( "model" ) : null;

	internal override bool ConfigureMapCorpse( MapBuilder map, GameObject go, Entity entity )
	{
		if ( go.GetComponent<BrutalScientistCorpse>( true ) is { } scientist )
		{
			scientist.ApplyMapProperties( entity );
			if ( !string.IsNullOrEmpty( entity.TargetName ) )
			{
				var relay = go.AddComponent<Relay>();
				relay.TargetName = entity.TargetName;
				relay.OnTrigger = new Doo { Body = [MapState.InvokeBlock( scientist, nameof( scientist.BreakApart ), false )] };
				map.RegisterTarget( entity, relay, nameof( Relay.Trigger ), nameof( Relay.Trigger ), nameof( Relay.Trigger ), nameof( Relay.Kill ) );
			}
			return true;
		}
		else if ( go.GetComponent<BrutalHevCorpse>( true ) is { } hev )
		{
			hev.ApplyMapProperties( entity );
			if ( !string.IsNullOrEmpty( entity.Target ) || !string.IsNullOrEmpty( entity.TargetName ) )
			{
				var output = go.AddComponent<Relay>();
				output.TargetName = entity.TargetName;
				output.FireOnce = true;
				map.RegisterTarget( entity, output, null, null, null, nameof( MapEntity.Kill ) );
				map.WireTrigger( entity, output, delayed: false );
				hev.GibOutput = output;
			}
			return true;
		}
		if ( go.GetComponent<BrutalGuardCorpse>( true ) is { } guard ) guard.ApplyMapProperties( entity );
		return false;
	}

	internal override void ConfigureWeaponPickup( GameObject pickup, Entity entity )
	{
		switch ( pickup.GetComponent<StudioWeapon>( true ) )
		{
			case Glock glock:
				glock.ApplyMapBody( entity.GetInt( "body" ) );
				break;
			case Dynamite dynamite:
				dynamite.ApplyMapBody( entity.GetInt( "body" ) );
				break;
			case Magnum magnum:
				magnum.FirstDraw = (entity.SpawnFlags & 32) != 0;
				break;
			case Crowbar crowbar:
				crowbar.FirstDraw = (entity.SpawnFlags & 32) != 0;
				break;
		}
	}

	internal override MapAmmoPickup? GetMapAmmoPickup( string name, Entity entity )
	{
		(string Pool, int Amount, int Body) ammo = name switch
		{
			"ammo_mp5clip" or "ammo_9mmar" or "ammo_9mmarclip" => ("9mm", 30, 0),
			"ammo_mp5grenades" or "ammo_argrenades" => ("argrenades", 2, 3),
			"ammo_buckshot" => ("buckshot", 12, entity.GetInt( "body" ) == 25 ? 25 : 9),
			"ammo_mp40clip" => ("9mm", 32, 30),
			"ammo_m4a1clip" => ("saw", 30, 16),
			"ammo_556" => ("saw", 50, 8),
			"ammo_762" => ("m40a1", 5, 18),
			"ammo_crossbow" => ("bolts", 5, 4),
			"ammo_357" => ("357", 6, entity.GetInt( "body" ) == 21 ? 21 : 2),
			"ammo_rpgclip" => ("rockets", WeaponDamage.Deathmatch ? 2 : 1, 7),
			_ => default
		};
		return ammo.Pool is null ? null : new( "w_ammo", ammo.Pool, ammo.Amount, "ammo", ammo.Body, "items/ammo.wav" );
	}

	protected override Task Mount( MountContext context )
	{
		context.Add( ResourceType.GameResource, ClassicRifle.GrenadeAmmoPath, new AmmoLoader( "AR grenades", 30 ) );
		return base.Mount( context );
	}
}
