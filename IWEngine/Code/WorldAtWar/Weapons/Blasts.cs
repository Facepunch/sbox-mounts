namespace IWEngine.WorldAtWar;

/// <summary>What explosions do to zombies besides hurting them, and to the secrets of a map.</summary>
static class Blasts
{
	/// <param name="extra">What zombies get on top, however far they are.</param>
	/// <param name="burns">Whether it sets zombies on fire.</param>
	public static void Hurt( float radius, float most, float edge, Vector3 at, GameObject source, GameObject attacker, GameObject weapon, float mostSelfDamage, float extra = 0, bool burns = false )
	{
		if ( Networking.IsHost ) Secret.Blast( source.Scene, attacker.IsValid() ? attacker.GetComponentInParent<PlayerController>() : null, at, radius );
		IWEngine.Blasts.Hurt( radius, most, edge, at, source, attacker, weapon, mostSelfDamage, true, null, x => x is WarZombie ? extra : 0,
			x => { if ( burns && x is WarZombie { IsValid: true } zombie ) zombie.Burn( attacker, weapon ); } );
	}
}
