using Sandbox.Animation;

namespace Quake.Mods.Rogue;

internal sealed class PhantomSwordsmanPrefab( string game ) : MonsterPrefab( game, "progs/sword.mdl", "Phantom Swordsman", 140, 0, walkSequence: "stand" )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		var sword = go.AddComponent<PhantomSwordsman>();
		sword.EyeHeight = 49;
		ConfigureMonster( sword, renderer, 150, Graph.Load( $"{path}/stand.loop.ag" ), Graph.Load( $"{path}/runb.loop.ag" ) );
		sword.Slash = Graph.Load( $"{path}/attackb.ag" );
		sword.Death = Graph.Load( $"{path}/death.ag" );
		sword.DeathC = Graph.Load( $"{path}/deathb.ag" );
		sword.SwingSound = Host.AssetPath( game, "sound/knight/sword1.wav", "vsnd" );
		sword.FallSound = Host.AssetPath( game, "sound/player/axhit2.wav", "vsnd" );

		sword.Weapon = AddAttack<PhantomSlash>( go, "Slash", range: 80, delay: 1 );
	}
}
