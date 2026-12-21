using Sandbox.Animation;

namespace Quake;

internal sealed class SpawnPrefab( string game, bool slime = false ) : MonsterPrefab( game, "progs/tarbaby.mdl", slime ? "Slime" : "Spawn", 12, 20 )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/blob/{name}.wav", "vsnd" );
		var spawn = slime ? go.AddComponent<Mods.Mg3.Slime>() : go.AddComponent<Spawn>();
		if ( spawn is Mods.Mg3.Slime variant && Host.AssetPath( game, "progs/v_spike.mdl", "vmdl" ) is { } spike )
		{
			variant.Spike = Model.Load( spike );
			variant.ChildPrefab = Path;
		}
		ConfigureMonster( spawn, renderer, 80, Clip( "walk.frames" ), Clip( "run.loop" ) );
		spawn.Jump = Clip( "jump" );
		spawn.Fly = Clip( "fly.loop" );
		spawn.Death = Clip( "exp" );
		spawn.HitSound = Sound( "hit1" );
		spawn.LandSound = Sound( "land1" );
		spawn.ExplosionSound = Sound( "death1" );
		spawn.ExplosionSprite = Host.AssetPath( game, "progs/s_explod.spr", "sprite" );
		go.GetComponent<BoxCollider>( includeDisabled: true ).Elasticity = 0.5f;
		go.AddComponent<BounceContact>().Monster = spawn;
		spawn.Weapon = AddAttack<BounceAttack>( go, "Bounce", range: 1000, delay: 0.1f );
	}
}
