namespace ShadowsOfTheEmpire;

// Keep one balance in tenths of PC health. A lower-shield hit costs
// exactly one tenth, including paired shots and long mixed volleys.
internal sealed class HothScoutCombat
{
	double balance;
	int capacity;
	float pending;
	internal double Balance => balance;
	internal float Pending => pending;
	internal void Restore( double saved, float loss )
	{
		balance = saved;
		pending = loss;
	}
	internal float Health => capacity == 0 ? 0 : (float)(balance * MaxHealth / capacity);
	internal float MaxHealth => VehicleCombat.ScoutHealth;
	internal float BoltDamage { get; private set; }

	// 40CF4C, 40C1DA and 40C287. Jedi maps to internal difficulty 3.
	internal void Wake( int difficulty )
	{
		capacity = difficulty switch { 1 => 2000, 3 => 7500, _ => 5000 };
		balance = capacity;
		pending = 0;
		BoltDamage = difficulty switch { 1 => 1.5f, 3 => 10f, _ => 3f };
	}

	// 40CD1E..40CD8E, after shot eligibility. Upper EShd receives full
	// damage. Each hit is applied separately, even within a single volley.
	internal void Shot( int state, float damage, bool upper )
	{
		if ( state is 0 or 5 or 7 || Health <= 0 || !float.IsFinite( damage ) || damage <= 0 ) return;
		balance = System.Math.Max( 0, balance - damage * (upper ? 10d : 1d) );
	}

	internal void Queue( int zone, float raw )
	{
		pending = System.Math.Max( pending, raw * VehicleCombat.ScoutZone( zone ) );
	}

	internal void Tick()
	{
		if ( pending > 0 ) FootLoss( VehicleCombat.ScoutTick( ref pending ) );
	}

	internal void FootLoss( float damage )
	{
		if ( damage <= 0 || !float.IsFinite( damage ) ) return;
		balance -= damage * (double)capacity / MaxHealth;
		if ( Health < 1 ) balance = 0;
	}

	// 40CC91, Spdr plow uses a fraction of the difficulty-specific HP.
	internal void Plow( float fraction )
	{
		if ( Health > 0 && float.IsFinite( fraction ) && fraction > 0 )
			balance = System.Math.Max( 0, balance - 2 * fraction * capacity );
	}
}
