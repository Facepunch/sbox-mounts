using System;

namespace ShadowsOfTheEmpire;

// Normal on-foot Humn update. The caller supplies the PC fire event, not the raw button.
// Runtime offsets include the object tag. Keep the six floats private to one player.
internal sealed class FootAmmo
{
	// The host can receive PrimaryAttack either side of OnUpdate. Save the
	// energy at frame start so a shot always precedes that frame's recharge.
	internal struct EnergyFrame
	{
		ulong frame;
		bool initialized;
		float last, before;
		internal float Begin( ulong id, float now, float delta, ref float charge )
		{
			if ( initialized && frame == id ) return before;
			float gap = initialized ? Math.Max( 0, now - last - delta ) : 0;
			before = Recharge( charge, gap );
			charge = Recharge( before, delta );
			last = now;
			frame = id;
			initialized = true;
			return before;
		}
	}
	// Fire immediately on press. Carry only the time already paid for by
	// the last emission so idle frames cannot bank shots (447644, 496A09).
	internal struct FlameClock
	{
		double next;
		internal double Step( double now, float delta )
		{
			if ( delta <= 0 || now + 1e-7 < next ) return 0;
			double duration = Math.Clamp( (double)delta, .02, .125 );
			// Preserve fractional frame time across held input, including
			// remote requests that arrive on nonconsecutive host frames.
			if ( next <= 0 || now - next >= duration || delta >= .02f ) next = now;
			next += duration;
			return duration;
		}
	}

	readonly float[] ammo = new float[6];
	// The fire latch belongs to the player, across mode changes (443F98).
	bool held;
	int available;
	float elapsed;
	internal int Mode { get; private set; }
	internal float this[int slot] => ammo[slot];

	internal FootAmmo( ReadOnlySpan<float> carried )
	{
		if ( carried.Length != 5 ) throw new ArgumentException( nameof( carried ) );
		ammo[0] = 100;
		for ( int slot = 1; slot <= 5; slot++ )
		{
			float amount = carried[slot - 1];
			if ( !float.IsFinite( amount ) || amount < 0 ) throw new ArgumentOutOfRangeException( nameof( carried ) );
			ammo[slot] = amount;
			if ( amount > 0 ) available |= 0x1000 << slot;
		}
	}

	internal int Input( double delta, bool down, bool flag0400, out float damage )
	{
		bool fire = down && (!held || Mode is 1 or 2);
		held = down;
		return Update( delta, fire, flag0400, out damage );
	}

	// 44425F: order differs from both slot and availability bit order.
	internal void Cycle()
	{
		do
		{
			Mode = Mode switch { 0 => 2, 2 => 1, 1 => 3, 3 => 5, 5 => 4, _ => 0 };
		}
		while ( Mode != 0 && ((available & (0x1000 << Mode)) == 0 || ammo[Mode] <= 0) );
	}

	// 44C661 precedes 446DB0. 44C8DE recharges even on the firing update.
	// Returns the emitted slot before depletion changes the selected one.
	internal int Update( double delta, bool fireEvent, bool flag0400, out float boltDamage )
	{
		if ( !double.IsFinite( delta ) || delta < 0 ) throw new ArgumentOutOfRangeException( nameof( delta ) );
		elapsed = (float)(elapsed + delta);
		boltDamage = 0;
		int emitted = -1;
		if ( fireEvent && Fire( Mode, ref ammo[Mode], ref elapsed, delta, flag0400, out boltDamage ) )
		{
			emitted = Mode;
			if ( ammo[Mode] <= 0 ) Mode = 0;
		}
		if ( emitted != 0 ) ammo[0] = Recharge( ammo[0], delta );
		return emitted;
	}

	internal static float Recharge( float energy, double delta ) => (float)Math.Min( 100, energy + delta * 20 );

	internal static bool Fire( int mode, ref float amount, ref float clock, double delta, bool blocked, out float damage )
	{
		damage = 0;
		if ( mode is not (1 or 3) ) clock = 0;
		if ( mode == 0 )
		{
			damage = (float)((amount * 0.01 * 0.5 + 0.5) * 7);
			amount = Recharge( Math.Max( 10, amount - 20 ), delta );
			return true;
		}
		if ( mode is < 1 or > 5 || (mode == 2 ? amount <= 0 : amount < 1) ||
			(blocked && mode is 2 or 5) || (mode == 1 && clock <= 0.1f) || (mode == 3 && clock <= 0.2f) ) return false;
		if ( mode == 1 ) clock = clock < 0.5f ? clock - 0.1f : 0;
		if ( mode == 3 ) clock = 0;
		amount = (float)(amount - (mode == 2 ? 4 * delta : 1));
		return true;
	}
}
