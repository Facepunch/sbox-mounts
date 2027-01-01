using System;

namespace BlakeStone;

internal sealed class FloorStats
{
	internal int TotalPoints, Points, TotalInf, Alive, TotalEnemy, Kills;
	internal int Locator => TotalPoints == 0 ? 100 : Points * 100 / TotalPoints;
	internal static int Ratio( int total, int value ) => total == 0 ? 100 : (int)(100 * (value * 1024L / total) / 1024);
	internal int Raw => Ratio( TotalPoints, Points ) + Ratio( TotalInf, Alive ) + Ratio( TotalEnemy, Kills );
	internal int Overall => Ratio( TotalPoints == 0 && TotalInf == 0 && TotalEnemy == 0 ? 0 : 300, Raw );

	internal void Count( string kind, bool informant, int parameter, int contents )
	{
		var def = ActorData.All[kind];
		if ( informant ) { TotalInf++; Alive++; return; }
		if ( def.Crate ) { TotalPoints += Supplies.Points( contents ); return; }
		if ( kind == "podegg" && parameter == 255 ) return;
		TotalEnemy++;
		TotalPoints += kind == "podegg" ? 5075 : def.Child != null ? ActorData.All[def.Child].Points : def.Points;
	}

	internal void Killed( string kind, bool informant, bool player )
	{
		if ( informant ) { Alive = Math.Max( 0, Alive - 1 ); return; }
		if ( kind is "goldstern" or "electroalien" ) return;
		var def = ActorData.All[kind];
		if ( def.Child != null || def.Prop && kind != "generator" ) return;
		Kills++;
		if ( player || kind == "generator" ) Points += def.Points;
	}
}
