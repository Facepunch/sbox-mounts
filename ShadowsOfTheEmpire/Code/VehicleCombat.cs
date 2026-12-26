namespace ShadowsOfTheEmpire;

// Keep Hoth bolts in PC units until the receiver is known.
internal static class VehicleCombat
{
	internal const float ScoutHealth = 1000;
	internal const float SpeederHealth = 500;
	internal const float AtAtHealth = 2000;
	internal const float OutriderHealth = 2500;
	internal const float SwoopHealth = 500;
	internal const float SpeederRatio = SpeederHealth / 100;
	internal const float OutriderRatio = OutriderHealth / 500;
	internal const float SpeederBolt = 10;
	internal const float AtAtBolt = 12;
	internal const float OutriderBolt = 20;
	internal const float OutriderTurret = 30;
	internal const float OutriderMissile = 150;

	// Keep the approved 100-unit direct missile against another Outrider.
	// SkyMission resolves station records separately before world contact.
	internal static float OutriderHit( int type, bool ship ) => ship
		? OutriderRatio * (type == 2 ? 100 : type == 1 ? 10 : 2)
		: type == 2 ? OutriderMissile : type == 1 ? OutriderTurret : OutriderBolt;
	// Stft flight and turret launch type zero. PC 440486 and 44088C.
	internal const float MissileLife = 5;
	internal static bool MissileSteering( float remaining ) => MissileLife - (double)remaining >= 0.2;

	// Echo Boss shields. DATA03 has only exposed and leg equivalents.
	internal static float ScoutZone( int zone ) => zone switch
	{
		0 => .25f, 1 => .75f, 5 or 6 => .025f, _ => 0
	};

	internal static float ScoutRocket( int zone ) => 125 * (ScoutZone( zone ) / .75f);
	internal static float ScoutTick( ref float pending )
	{
		float damage = System.Math.Min( 30, pending );
		pending = 0;
		return damage;
	}

	// 451A25, 451CF7. Retain the fifth shield and 1:5 armor ratio.
	internal static double HeavyLoss( float raw, bool head, bool flight ) =>
		raw * (flight ? AtAtHealth / 1250d : .01d) / (head ? 1 : 5);
}

// RadiusDamage synchronously visits separate zones. Apply only increases
// in the strongest result for this projectile on this actor.
internal struct BlastCredit
{
	System.Guid last, contact;
	float best, direct;

	// The engine can send a separate impact before OnHit spawns the blast.
	// Record contact but only award damage through the actual blast.
	internal void Contact( System.Guid id, float full )
	{
		if ( contact != id ) { contact = id; direct = 0; }
		direct = System.Math.Max( direct, full );
	}

	internal bool Direct( System.Guid id, float full ) => contact == id && direct == full;
	internal bool Counted( System.Guid id ) => id != System.Guid.Empty && last == id;

	internal float Add( System.Guid projectile, float amount )
	{
		if ( projectile == System.Guid.Empty ) return amount;
		if ( last != projectile ) { last = projectile; best = 0; }
		if ( amount <= best ) return 0;
		float delta = amount - best;
		best = amount;
		return delta;
	}
}
