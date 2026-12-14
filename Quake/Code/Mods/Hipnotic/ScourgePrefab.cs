using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

internal sealed class ScourgePrefab( string game ) : MonsterPrefab( game, "progs/scor.mdl", "Scourge", 88 / 0.6f, 80, 32, 88 )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string sequence ) => Graph.Load( $"{path}/{sequence}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var npc = go.AddComponent<Scourge>();
		npc.EyeHeight = 49;
		ConfigureMonster( npc, renderer, 300, Clip( "stand.loop" ), Clip( "walk.loop" ) );
		npc.Shoot = Clip( "shoot.loop" );
		npc.Sting = Clip( "sting" );
		npc.Pain = Clip( "pain" );
		npc.Death = Clip( "death" );
		npc.Gibs = new[] { "h_scourg", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		npc.GibSound = Sound( "player/udeath" );
		npc.DeathSound = Sound( "scourge/pain2" );
		npc.PainSound = Sound( "scourge/pain" );
		npc.SwingSound = Sound( "scourge/tailswng" );
		npc.HitSound = Sound( "shambler/smack" );
		npc.FireSound = Sound( "weapons/rocket1i" );
		if ( Host.AssetPath( game, "progs/spike.mdl", "vmdl" ) is { } spike ) npc.Spike = Model.Load( spike );
		var attack = AddAttack<ScourgeAttack>( go, "Claws and tail", range: 2048, delay: 0.8f, restMax: 4 );
		npc.Weapon = attack;
	}
}
