using Sandbox.Animation;

namespace Quake;

internal sealed class KnightPrefab( string game ) : MonsterPrefab( game, ModelFile, "Knight", 140, 43 / 1.4f )
{
	internal const string ModelFile = "progs/knight.mdl";
	internal const string Prefab = "npcs/knight.prefab";

	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		var knight = go.AddComponent<Knight>();
		knight.EyeHeight = 49;
		ConfigureMonster( knight, renderer, 75, Graph.Load( $"{path}/stand.loop.ag" ), Graph.Load( $"{path}/runb.loop.ag" ) );
		knight.Attack = Graph.Load( $"{path}/attackb.ag" );
		knight.Charge = Graph.Load( $"{path}/runattack.ag" );
		knight.Pain = Graph.Load( $"{path}/pain.ag" );
		knight.LongPain = Graph.Load( $"{path}/painb.ag" );
		knight.Death = Graph.Load( $"{path}/death.ag" );
		knight.DeathC = Graph.Load( $"{path}/deathb.ag" );
		knight.Gibs = new[] { "h_knight", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		knight.SwordSound = Sound( "knight/sword1" );
		knight.SwordSound2 = Sound( "knight/sword2" );
		knight.DeathSound = Sound( "knight/kdeath" );
		knight.PainSound = Sound( "knight/khurt" );
		knight.GibSound = Sound( "player/udeath" );
		knight.Weapon = AddAttack<KnightSword>( go, "Sword", range: 110, delay: 1 );
	}
}
