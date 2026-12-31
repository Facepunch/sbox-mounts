using System;
namespace Wolf3D;

// ServiceDOSFrame and AdvanceState. The cursor belongs to the player:
// GiveWeaponReal transfers an in-progress attack on promotion.
internal sealed class Equipment
{
	internal int Ammo = 8, Rank = 1, Chosen = 1, Lives = 3, Score, Treasure, Kills = 0;
	internal int Frame, Remaining, Face, FaceCount;
	internal bool Grinning;
	internal int Expression, IdleTics;
	float gateUntil;
	internal void Gatling( float now, float duration )
	{
		Expression = 0;
		Grinning = true;
		FaceCount = 0;
		gateUntil = now + duration;
	}
	int sourceScore, nextExtra = 40000;
	// Life score can reset on death while the source extra-life bank continues.
	internal sealed record Progress( int Ammo, int Chosen, int Score, int Lives, int Bank, int NextExtra );
	internal Progress Capture( bool pistolStart ) =>
		new( pistolStart ? 8 : Ammo, pistolStart ? 1 : Chosen, Score, Lives, sourceScore, nextExtra );

	internal void Restore( Progress saved )
	{
		Ammo = saved.Ammo;
		Chosen = saved.Chosen;
		Score = saved.Score;
		Lives = saved.Lives;
		sourceScore = saved.Bank;
		nextExtra = saved.NextExtra;
	}
	internal int Rewards;
	bool held;
	// ResetLifeScoreOnDeath leaves the per-game score bank and next bonus intact.
	internal void Respawn( bool multiplayer )
	{
		Cancel();
		if ( !multiplayer ) Score = 0;
		Ammo = 8;
		Chosen = Rank = 1;
		Face = FaceCount = Expression = IdleTics = 0;
		Grinning = false;
		gateUntil = 0;
	}
	internal void Points( int n )
	{
		Score += n;
		sourceScore += n;
		while ( sourceScore >= nextExtra ) { Lives = Math.Min( 9, Lives + 1 ); nextExtra += 40000; Rewards++; }
	}
	internal void FaceTick( DosWorld world, int tics, float now )
	{
		if ( now < gateUntil || tics <= 0 ) return;
		FaceCount += tics;
		if ( FaceCount <= world.Next() ) return;
		Grinning = false;
		Expression = 0;
		Face = world.Next() >> 6;
		if ( Face == 3 ) Face = 1;
		FaceCount = 0;
	}
	internal void Damaged( bool ouch )
	{
		Grinning = false;
		Expression = ouch ? -2 : 0;
		if ( ouch ) FaceCount = 0;
	}
	internal void Waiting( DosWorld world, int tics, bool moving )
	{
		if ( moving ) IdleTics = 0;
		IdleTics += tics;
		if ( IdleTics <= 30 * 70 ) return;
		FaceCount = IdleTics = 0;
		Grinning = false;
		Expression = -3 - world.Next() % 2;
	}
	internal static bool IsBonus( int id ) => id is 6 or 20 or 21 or >= 24 and <= 34 or 38 or 52;
	internal bool Take( int id, ref int hp )
	{
		if ( id is 6 or 24 or 25 )
		{
			if ( hp >= 100 ) return false;
			hp = Math.Min( 100, hp + (id == 6 ? 4 : id == 24 ? 10 : 25) );
		}
		else if ( id is 34 or 38 )
		{
			if ( hp > 10 ) return false;
			hp++;
		}
		else if ( id is 26 or 49 or 52 )
		{
			if ( Ammo >= 99 ) return false;
			Ammo = Math.Min( 99, Ammo + (id == 26 ? 8 : id == 49 ? 25 : 4) );
		}
		else if ( id is 27 or 28 )
		{
			Ammo = Math.Min( 99, Ammo + 6 );
			if ( Rank < id - 25 ) Chosen = Rank = id - 25;
		}
		else if ( id is >= 29 and <= 32 )
		{
			Points( id switch { 29 => 100, 30 => 500, 31 => 1000, _ => 5000 } );
			Treasure++;
		}
		else if ( id == 33 )
		{
			hp = Math.Min( 100, hp + 99 );
			Ammo = Math.Min( 99, Ammo + 25 );
			Lives = Math.Min( 9, Lives + 1 );
			Treasure++;
		}
		else return id is 20 or 21;
		return true;
	}

	internal void Cancel() { held = false; Frame = Remaining = 0; }
	internal void Step( int gun, int tics, bool attack, Action<int> fire )
	{
		bool pressed = attack && !held;
		held = attack;
		if ( Frame == 0 )
		{
			if ( pressed && (gun == 0 || Ammo > 0) ) { Frame = 1; Remaining = 6; }
			return;
		}
		Remaining -= tics;
		while ( Remaining <= 0 )
		{
			if ( Frame == 4 ) { Frame = Remaining = 0; return; }
			if ( Frame == 2 )
			{
				if ( gun == 0 ) fire( 0 );
				else if ( Ammo > 0 ) { Ammo--; fire( gun ); }
				else Frame++;
			}
			else if ( Frame == 3 && gun >= 2 && Ammo > 0 )
			{
				if ( attack && !pressed ) Frame -= 2;
				if ( gun == 3 ) { Ammo--; fire( gun ); }
			}
			Frame++;
			Remaining += 6;
		}
	}

	// foreign_damage.lua floors light hits after source distance and skill adjustments.
	internal static int VehicleDamage( int roll, bool light ) => roll <= 0 ? 0 : light ? roll >> 1 : roll;

	internal static int Damage( DosWorld w, int gun, int distance, bool unaware )
	{
		int random = w.Next();
		int damage = gun == 0 ? random / 16 : distance < 2 ? random / 4 : distance < 4 ? random / 6 :
			random / 12 >= distance ? w.Next() / 6 : -1;
		return unaware && damage >= 0 ? damage * 2 : damage;
	}
}
