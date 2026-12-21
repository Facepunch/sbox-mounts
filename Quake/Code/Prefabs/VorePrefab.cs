using Sandbox.Animation;

namespace Quake;

internal sealed class VorePrefab( string game ) : MonsterPrefab( game, "progs/shalrath.mdl", "Vore", 35 / 1.2f, 35 / 1.2f, 32, 88 )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var vore = go.AddComponent<Vore>();
		ConfigureMonster( vore, renderer, 400, Clip( "walk.frames" ), Clip( "walk.loop" ) );
		vore.Cast = Clip( "attack" );
		vore.Pain = Clip( "pain" );
		vore.Death = Clip( "death" );
		vore.Gibs = new[] { "h_shal", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		vore.GibSound = Sound( "player/udeath" );
		vore.DeathSound = Sound( "shalrath/death" );
		vore.PainSound = Sound( "shalrath/pain" );
		vore.CastSound = Sound( "shalrath/attack" );
		vore.ReleaseSound = Sound( "shalrath/attack2" );
		var spike = AddAttack<VoreSpike>( go, "Spike", range: 1000, delay: 1.1f, restMax: 1 );
		if ( Host.AssetPath( game, "progs/v_spike.mdl", "vmdl" ) is { } model ) spike.Model = Model.Load( model );
		spike.ExplosionSound = Sound( "weapons/r_exp3" );
		spike.ExplosionSprite = Host.AssetPath( game, "progs/s_explod.spr", "sprite" );
		vore.Weapon = spike;
	}
}
