using Sandbox.Animation;

namespace Quake;

internal sealed class GruntPrefab( string game ) : MonsterPrefab( game, ModelFile, "Grunt", 108.75f, 44 / 2.4f, walkSequence: "prowl" )
{
	internal const string ModelFile = "progs/soldier.mdl";
	internal const string BackpackModel = "progs/backpack.mdl";
	internal const string Backpack = "items/grunt_backpack.prefab";
	internal const string Prefab = "npcs/grunt.prefab";

	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		var grunt = go.AddComponent<Grunt>();
		grunt.EyeHeight = 49;
		ConfigureMonster( grunt, renderer, 30, Graph.Load( $"{path}/stand.loop.ag" ), Graph.Load( $"{path}/run.loop.ag" ) );
		grunt.Pain = Graph.Load( $"{path}/pain.ag" );
		grunt.PainB = Graph.Load( $"{path}/painb.ag" );
		grunt.PainC = Graph.Load( $"{path}/painc.ag" );
		grunt.DeathC = Graph.Load( $"{path}/deathc.ag" );
		grunt.Backpack = Host.PrefabPath( game, BackpackModel, Backpack );
		grunt.Gibs = new[] { "h_guard", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		grunt.PainSound = Host.AssetPath( game, "sound/soldier/pain1.wav", "vsnd" );
		grunt.PainSound2 = Host.AssetPath( game, "sound/soldier/pain2.wav", "vsnd" );
		grunt.DeathSound = Host.AssetPath( game, "sound/soldier/death1.wav", "vsnd" );
		grunt.GibSound = Host.AssetPath( game, "sound/player/udeath.wav", "vsnd" );
		grunt.Attack = Graph.Load( $"{path}/shoot.ag" );
		grunt.Death = Graph.Load( $"{path}/death.ag" );
		var gun = AddAttack<GruntGun>( go, "Shotgun", range: 2048, delay: 0.9f, restMax: 1 );
		grunt.FireSound = Host.AssetPath( game, "sound/soldier/sattck1.wav", "vsnd" );
		grunt.Weapon = gun;
	}
}
