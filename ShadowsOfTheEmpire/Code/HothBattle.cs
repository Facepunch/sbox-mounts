namespace ShadowsOfTheEmpire;

// Host state for one battle. Every wake (including briefing end) has a distinct
// identity so a retiring occupant cannot consume the replacement's slot.
internal sealed class HothBattle
{
	internal enum Change { None, BeginOutro, GeneratorView, NextWave, Complete }
	readonly LevelData.HothWave[] waves;
	internal LevelData.HothWave Current { get; private set; }
	internal int Generation { get; private set; }
	internal bool Complete { get; private set; }
	internal int SpeederCount { get; private set; } = 4;
	internal float Briefing { get; private set; } = 10;
	int enemies, wings;
	float cleared, outro;
	internal bool InOutro => outro > 0;
	internal double Elapsed { get; private set; }
	internal int Points { get; private set; }
	internal int Reserves { get; private set; } = 2;
	internal float Fade { get; private set; }
	internal bool Results => Complete && Fade >= 2;
	internal static int Bonus( int points ) => points >= 3 ? 2 : points == 2 ? 1 : 0;
	internal static int Total( int reserves, int points ) => 1 + System.Math.Clamp( reserves + Bonus( points ), 2, 99 );

	internal void LostPilot()
	{
		if ( !Complete && Reserves > 0 ) Reserves--;
	}

	int tripped;
	internal void CableTrip( int generation, int slot )
	{
		if ( generation != Generation || Briefing > 0 || !Active( HothUnit.Walker, slot ) ||
			(tripped & (1 << slot)) != 0 ) return;
		tripped |= 1 << slot;
		Points++;
	}

	internal bool AdvanceFade( float delta )
	{
		if ( !Complete || Results ) return false;
		Fade += delta;
		return Results;
	}

	internal HothBattle( LevelData.HothWave[] source )
	{
		waves = source;
		Wake( 0 );
	}

	// Restoring a synchronized wave must not call Wake, which would
	// repopulate retired slots and reset the clear and finale timers.
	internal readonly record struct Snapshot( int Index, int Generation, int Enemies, int Wings,
		int Tripped, int Count, int Points, int Reserves, double Elapsed, float Briefing,
		float Cleared, float Outro, bool Complete, float Fade );

	internal Snapshot Capture() => new( Current.Index, Generation, enemies, wings, tripped,
		SpeederCount, Points, Reserves, Elapsed, Briefing, cleared, outro, Complete, Fade );

	internal HothBattle( LevelData.HothWave[] source, Snapshot state )
	{
		waves = source;
		Current = source[state.Index];
		Generation = state.Generation;
		enemies = state.Enemies;
		wings = state.Wings;
		tripped = state.Tripped;
		SpeederCount = state.Count;
		Points = state.Points;
		Reserves = state.Reserves;
		Elapsed = state.Elapsed;
		Briefing = state.Briefing;
		cleared = state.Cleared;
		outro = state.Outro;
		Complete = state.Complete;
		Fade = state.Fade;
	}

	void Wake( int index )
	{
		Current = waves[index];
		Generation++;
		cleared = outro = 0;
		enemies = wings = tripped = 0;
		foreach ( var entry in Current.Entries )
		{
			if ( entry.Unit == HothUnit.Speeder )
			{
				if ( entry.Slot > 0 && entry.Slot < SpeederCount ) wings |= 1 << entry.Slot;
			}
			else enemies |= Bit( entry.Unit, entry.Slot );
		}
	}

	// 47516D–4751FD repeats the same wave setup when the briefing expires.
	// 472EB9 restores only the pilot on a normal respawn.
	internal bool AdvanceBriefing( double delta )
	{
		if ( Briefing <= 0 || outro > 0 || Complete ) return false;
		double left = Briefing - delta;
		Briefing = (float)left;
		if ( left > 0 ) return false;
		Briefing = 0;
		Wake( Current.Index );
		return true;
	}

	static int Bit( HothUnit unit, int slot ) => unit switch
	{
		HothUnit.Probe when (uint)slot < 4 => 1 << slot,
		HothUnit.Scout when (uint)slot < 4 => 16 << slot,
		HothUnit.Walker when (uint)slot < 2 => 256 << slot,
		_ => 0
	};

	internal bool Active( HothUnit unit, int slot ) => !Complete && (unit == HothUnit.Speeder
		? slot == 0 || ((uint)slot < 4 && (wings & (1 << slot)) != 0)
		: (enemies & Bit( unit, slot )) != 0);

	internal void Retire( int generation, HothUnit unit, int slot )
	{
		if ( generation != Generation || !Active( unit, slot ) ) return;
		if ( unit != HothUnit.Speeder ) enemies &= ~Bit( unit, slot );
		else if ( slot != 0 )
		{
			wings &= ~(1 << slot);
			SpeederCount--;
		}
	}

	// Separate PC update (47253A) and presentation (475475) callbacks.
	internal Change CheckClear( double delta, int pilotState, bool briefing, bool leaving )
	{
		if ( !Complete && !briefing && !leaving && Briefing <= 0 ) Elapsed += delta;
		if ( Complete || enemies != 0 || pilotState is 4 or 5 or 6 || outro > 0 ) return Change.None;
		cleared = (float)(cleared + delta);
		if ( cleared < 2 || leaving || briefing ) return Change.None;
		outro = .1f;
		return Change.BeginOutro;
	}

	internal Change Present( double delta, bool briefing, bool leaving )
	{
		if ( Complete || outro <= 0 || leaving ) return Change.None;
		bool final = Current.Index == 3;
		float before = outro;
		outro = (float)(outro + delta);
		if ( !briefing && outro > (final ? 12 : 6) )
		{
			if ( final )
			{
				Complete = true;
				return Change.Complete;
			}
			Briefing = 10;
			Wake( Current.Index + 1 );
			return Change.NextWave;
		}
		return final && before <= 4 && outro > 4 ? Change.GeneratorView : Change.None;
	}
}
