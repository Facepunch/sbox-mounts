using Sandbox.Animation;

namespace Quake;

internal sealed class DeathKnightPrefab( string game ) : MonsterPrefab( game, "progs/hknight.mdl", "Death Knight", 190, 33 )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var knight = go.AddComponent<DeathKnight>();
		ConfigureMonster( knight, renderer, 250, Clip( "stand.loop" ), Clip( "run.loop" ) );
		knight.Slice = Clip( "slice" );
		knight.Smash = Clip( "smash" );
		knight.Sweeps = Clip( "w_attack" );
		knight.Charge = Clip( "char_a" );
		knight.Volley = Clip( "magicc" );
		knight.Pain = Clip( "pain" );
		knight.Death = Clip( "death" );
		knight.DeathC = Clip( "deathb" );
		knight.Gibs = new[] { "h_hellkn", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		knight.GibSound = Sound( "player/udeath" );
		knight.DeathSound = Sound( "hknight/death1" );
		knight.SlashSound = Sound( "hknight/slash1" );
		knight.PainSound = Sound( "hknight/pain1" );
		knight.ShotSound = Sound( "hknight/attack1" );
		knight.ImpactSound = Sound( "hknight/hit" );
		if ( Host.AssetPath( game, "progs/k_spike.mdl", "vmdl" ) is { } spike ) knight.Spike = Model.Load( spike );

		knight.Weapon = AddAttack<DeathKnightSword>( go, "Sword", range: 1000, delay: 0.1f );
	}
}
