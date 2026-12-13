using Sandbox.Animation;

namespace Quake;

internal sealed class FiendPrefab( string game ) : MonsterPrefab( game, "progs/demon.mdl", "Fiend", 142 / 0.6f, 71.25f, 32, 88 )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var fiend = go.AddComponent<Fiend>();
		ConfigureMonster( fiend, renderer, 300, Clip( "stand.loop" ), Clip( "run.loop" ) );
		fiend.Claws = Clip( "attacka" );
		fiend.Leap = Clip( "leap.frames" );
		fiend.Pain = Clip( "pain" );
		fiend.Death = Clip( "death" );
		fiend.Gibs = new[] { "h_demon", "gib1", "gib1", "gib1" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		fiend.ClawSound = Sound( "demon/dhit2" );
		fiend.LeapSound = Sound( "demon/djump" );
		fiend.PainSound = Sound( "demon/dpain1" );
		fiend.DeathSound = Sound( "demon/ddeath" );
		fiend.GibSound = Sound( "player/udeath" );
		fiend.Contact = go.AddComponent<LeapContact>();
		fiend.Contact.Monster = fiend;
		fiend.Contact.Speed = 400;
		fiend.Contact.Damage = 40;
		fiend.Weapon = AddAttack<FiendClaws>( go, "Claws", range: 1000, delay: 0.1f );
	}
}
