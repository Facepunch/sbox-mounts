using Sandbox.Animation;

namespace Quake;

internal sealed class EnforcerPrefab( string game ) : MonsterPrefab( game, "progs/enforcer.mdl", "Enforcer", 121.25f, 25.625f )
{
	internal const string Backpack = "items/enforcer_backpack.prefab";

	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string sequence ) => Graph.Load( $"{path}/{sequence}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var npc = go.AddComponent<Enforcer>();
		npc.EyeHeight = 49;
		ConfigureMonster( npc, renderer, 80, Clip( "stand.loop" ), Clip( "run.loop" ) );
		npc.Attack = Clip( "attack.frames" );
		npc.Pain = [Clip( "paina" ), Clip( "painb" ), Clip( "painc" ), Clip( "paind" )];
		npc.Death = Clip( "death" );
		npc.DeathC = Clip( "fdeath" );
		npc.Gibs = new[] { "h_mega", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		npc.Backpack = Host.PrefabPath( game, GruntPrefab.BackpackModel, Backpack );
		npc.DeathSound = Sound( "enforcer/death1" );
		npc.GibSound = Sound( "player/udeath" );
		npc.PainSound = Sound( "enforcer/pain1" );
		npc.PainSound2 = Sound( "enforcer/pain2" );
		npc.FireSound = Sound( "enforcer/enfire" );
		npc.ImpactSound = Sound( "enforcer/enfstop" );
		if ( Host.AssetPath( game, "progs/laser.mdl", "vmdl" ) is { } bolt ) npc.Bolt = Model.Load( bolt );
		var gun = AddAttack<LaserRifle>( go, "Laser rifle", range: 2048, delay: 1.4f, restMax: 1 );
		npc.Weapon = gun;
	}
}
