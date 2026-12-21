using Sandbox.Animation;

namespace Quake.Mods.Rogue;

internal sealed class GuardianPrefab( string game, string variant, string title )
	: MonsterPrefab( game, $"progs/morph_{variant}.mdl", title, 140, 55, height: 56, walkSequence: "mfwlk" )
{
	internal static readonly (int Flag, string Variant, string Title)[] Types =
		[(2, "az", "Aztec Guardian"), (4, "eg", "Egyptian Guardian"), (8, "gr", "Greek Guardian")];

	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var npc = go.AddComponent<Guardian>();
		npc.EyeHeight = 49;
		ConfigureMonster( npc, renderer, 2000, Clip( "mfstand.loop" ), Clip( "mfrun.loop" ) );
		npc.Rise = Clip( "start" );
		npc.Volley = Clip( "mfata" );
		npc.Stab = Clip( "mfatb" );
		npc.HeavyStab = Clip( "mfatc" );
		npc.Shove = Clip( "mfknck" );
		npc.Pains = [Clip( "mfpain" ), Clip( "mfpbin" )];
		npc.Death = Clip( "mfdth" );
		npc.DeathSound = Sound( "guard/death" );
		npc.PainSound = Sound( "guard/pain1" );
		npc.WakeSound = Sound( "guard/see1" );
		npc.FireSound = Sound( "enforcer/enfire" );
		npc.ImpactSound = Sound( "enforcer/enfstop" );
		if ( Host.AssetPath( game, "progs/laser.mdl", "vmdl" ) is { } bolt ) npc.Bolt = Model.Load( bolt );
		npc.Weapon = AddAttack<GuardianAttack>( go, "Guardian attacks", range: 2048, delay: 0.1f );
	}
}
