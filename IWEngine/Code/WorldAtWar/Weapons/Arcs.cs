namespace IWEngine.WorldAtWar;

/// <summary>What the Wunderwaffe does, on the host: whoever it hits dies, and the lightning jumps on to others from there.</summary>
static class Arcs
{
	// The game's own numbers
	const int MostArcs = 5, MostKilled = 20, HappyAt = 4;
	const float Radius = 300, Decay = 20, TravelTime = 0.5f, NearestBolt = 128, OverKill = 666;

	sealed class Strike
	{
		public GameObject Attacker, Weapon;
		public readonly HashSet<WarZombie> Hit = [];
	}

	/// <returns>How many it will kill.</returns>
	public static int Begin( WarZombie first, GameObject attacker, GameObject weapon )
	{
		var strike = new Strike { Attacker = attacker, Weapon = weapon };
		strike.Hit.Add( first );
		Jump( strike, first, first, 1 );
		return strike.Hit.Count;
	}

	public static bool IsHappy( int killed ) => killed >= HappyAt;

	static void Jump( Strike strike, WarZombie from, WarZombie zombie, int arc )
	{
		var head = zombie.HeadPosition;
		float radius = Radius - Decay * arc;
		var near = zombie.Scene.GetAllComponents<WarZombie>().Where( x => x.CanSuffer && !strike.Hit.Contains( x ) && x.HeadPosition.Distance( head ) <= radius && IsOpen( zombie.Scene, head, x.HeadPosition ) )
			.OrderBy( x => x.HeadPosition.Distance( head ) ).ToArray();
		// The first one is gone right after this
		_ = Kill( strike, from, zombie, arc );
		foreach ( var next in near )
		{
			if ( arc + 1 >= MostArcs || strike.Hit.Count >= MostKilled ) return;
			// Others may have got to it by now
			if ( strike.Hit.Add( next ) ) Jump( strike, zombie, next, arc + 1 );
		}
	}

	static bool IsOpen( Scene scene, Vector3 from, Vector3 to ) => !scene.Trace.Ray( from, to ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip" ).Run().Hit;

	/// <summary>How often a head pops from it.</summary>
	const float HeadChance = 0.5f;

	static async Task Kill( Strike strike, WarZombie from, WarZombie zombie, int arc )
	{
		// It may be gone already by the time its neighbours get their turn
		if ( !from.IsValid() ) from = zombie;
		var start = from.Middle;
		if ( arc > 1 ) await GameTask.DelaySeconds( Game.Random.Float( 0.2f, 0.6f ) * arc );
		if ( !zombie.IsValid() || !zombie.CanSuffer ) return;
		if ( from.IsValid() ) start = from.Middle;
		if ( zombie != from && start.Distance( zombie.Middle ) >= NearestBolt )
		{
			zombie.ShowBolt( start, TravelTime );
			await GameTask.DelaySeconds( TravelTime );
			if ( !zombie.IsValid() || !zombie.CanSuffer ) return;
		}
		zombie.ShowShock( arc > 1 );
		if ( Game.Random.Float() < HeadChance ) zombie.Lose( Gibs.Head, Vector3.Up, Alive( strike.Attacker ) );
		var damage = new DamageInfo { Damage = zombie.Health + OverKill, Attacker = Alive( strike.Attacker ), Weapon = Alive( strike.Weapon ), Origin = start, Position = zombie.Middle };
		damage.Tags.Add( "shock" );
		((Component.IDamageable)zombie).OnDamage( damage );
	}

	static GameObject Alive( GameObject thing ) => thing.IsValid() ? thing : null;
}
