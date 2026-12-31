using Sandbox;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Immutable bindings only. The mission owns the mutable combat instance
	// and reinitializes it on each wake. Do not spawn these as Echo bosses.
	internal readonly record struct HothScoutBinding( int Upper, int Lower )
	{
		internal void Shot( HothScoutCombat actor, int state, int shieldIndex, float pcDamage )
		{
			if ( shieldIndex == Upper || shieldIndex == Lower )
				actor.Shot( state, pcDamage, shieldIndex == Upper );
		}

		// 40C24C and 40C2F4 use the same aim after spread, one second of
		// flight and class-zero bolts from the two transformed muzzles.
		internal void FirePair( HothScoutCombat actor, HothBlasters pool, GameObject owner,
			Vector3 first, Vector3 second, Rotation aim )
		{
			if ( !Networking.IsHost || actor.Health <= 0 ) return;
			pool.Fire( owner, first, aim, 1, actor.BoltDamage, 15 );
			NpcFx.Muzzle( pool, first, 1, .2f, true );
			pool.Fire( owner, second, aim, 1, actor.BoltDamage, 15 );
			NpcFx.Muzzle( pool, second, 1, .2f, true );
		}
	}

	internal HothScoutBinding[] ReadHothScouts()
	{
		var groups = ReadGroups();
		var scouts = groups.Find( group => group.Type == 0x41545354 );
		Require( scouts.Count == 4 && scouts.Stride == 552 );
		var bindings = new HothScoutBinding[scouts.Count];
		for ( int i = 0; i < bindings.Length; ++i )
		{
			int offset = scouts.Offset + i * scouts.Stride;
			int Shield( int field )
			{
				int link = Big( objectOrigin + offset + field );
				var id = Resolve( groups, link );
				Require( id.Type == 0x45536864 && Big( Payload( link, 128 ) + 124 ) == offset );
				return id.Index;
			}
			// Runtime +1E0 includes the four-byte ATST tag.
			bindings[i] = new( Shield( 0x1dc ), Shield( 0x1e0 ) );
			Require( bindings[i].Upper != bindings[i].Lower );
		}
		return bindings;
	}
}
