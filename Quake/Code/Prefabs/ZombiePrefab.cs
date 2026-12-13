using Sandbox.Animation;

namespace Quake;

internal class ZombiePrefab( string game, string model = "progs/zombie.mdl", string title = "Zombie",
	float run = 48 / 1.8f, float walk = 13 / 1.9f, float health = 60 ) : MonsterPrefab( game, model, title, run, walk )
{
	protected virtual Zombie CreateMonster( GameObject go ) => go.AddComponent<Zombie>();

	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/zombie/{name}.wav", "vsnd" );
		var zombie = CreateMonster( go );
		ConfigureMonster( zombie, renderer, health, Clip( "stand.loop" ), Clip( "run.loop" ) );
		zombie.Throws = [Clip( "atta" ), Clip( "attb" ), Clip( "attc" )];
		zombie.Flinches = [Clip( "paina" ), Clip( "painb" ), Clip( "painc" ), Clip( "paind" )];
		zombie.Fall = Clip( "paine.frames" );
		zombie.PainSound = Sound( "z_pain" );
		zombie.PainSound2 = Sound( "z_pain1" );
		zombie.FallSound = Sound( "z_fall" );
		zombie.RiseSound = Sound( "z_idle" );
		zombie.GibSound = Sound( "z_gib" );
		zombie.Gibs = new[] { "h_zombie", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		var hand = AddAttack<FleshThrow>( go, "Flesh", range: 1000, delay: 0.1f );
		if ( Host.AssetPath( game, "progs/zom_gib.mdl", "vmdl" ) is { } flesh ) hand.Chunk = Model.Load( flesh );
		hand.ThrowSound = Sound( "z_shot1" );
		hand.HitSound = Sound( "z_hit" );
		hand.MissSound = Sound( "z_miss" );
		zombie.Weapon = hand;
	}
}
