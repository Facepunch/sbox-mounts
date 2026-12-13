using System;

namespace Doom;

internal readonly record struct MonsterDefinition( Func<GameObject, Monster> Create, float Speed, bool Flying )
{
	internal static MonsterDefinition For<T>( float speed, bool flying = false ) where T : Monster, new()
		=> new( static go => go.AddComponent<T>(), speed, flying );

	internal static MonsterDefinition? Find( int id ) => id switch
	{
		3004 => For<Soldier>( 8 / 4f ),
		9 or 65 => For<Soldier>( 8 / 3f ),
		84 => For<WolfensteinSoldier>( 8 / 3f ),
		3001 => For<Imp>( 8 / 3f ),
		3002 => For<Demon>( 10 / 2f ),
		58 => For<Spectre>( 10 / 2f ),
		3003 or 69 => For<Baron>( 8 / 3f ),
		3005 => For<Cacodemon>( 8 / 3f, flying: true ),
		3006 => For<LostSoul>( 8 / 6f, flying: true ),
		7 => For<SpiderMastermind>( 12 / 3f ),
		16 => For<Cyberdemon>( 16 / 3f ),
		64 => For<ArchVile>( 15 / 2f ),
		66 => For<Revenant>( 10 / 2f ),
		67 => For<Mancubus>( 8 / 4f ),
		68 => For<Arachnotron>( 12 / 3f ),
		71 => For<PainElemental>( 8 / 3f, flying: true ),
		_ => LegacyOfRust.Actors.Monster( id )
	};
}
