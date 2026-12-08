using System;

namespace Doom.Wad;

partial class MapData
{
	private static Thing ParseHexenThing( ReadOnlySpan<byte> record )
	{
		var options = U16( record, 12 );
		var flags = (ThingFlags)(options & 15);
		if ( (options & 0x100) == 0 ) flags |= ThingFlags.MultiplayerOnly;
		return new( I16( record, 2 ), I16( record, 4 ), I16( record, 8 ), U16( record, 10 ), flags, I16( record, 6 ) );
	}

	private static Linedef ParseHexenLine( ReadOnlySpan<byte> record )
	{
		var flags = U16( record, 4 );
		int activation = (flags >> 10) & 7;
		// Translate supported actions before the classic special dispatcher sees them.
		return new( U16( record, 0 ), U16( record, 2 ), (LinedefFlags)(flags & 0x1ff), ExtendedLineSpecial( record[6], activation ), 0, U16( record, 12 ), U16( record, 14 ) );
	}

	internal static ushort ExtendedLineSpecial( int special, int activation ) => (special, activation) switch
	{
		(243, 0) => 52, (243, 1) => 11,
		(244, 0) => 124, (244, 1) => 51,
		_ => 0
	};

	private static Sector ParseHexenSector( ReadOnlySpan<byte> record ) => ExtendedSector( ParseSector( record ) );

	internal static Sector ExtendedSector( Sector sector )
	{
		int type = sector.Special & 255;
		// The Doom light, damage and timed-door types use classic numbers plus 64.
		int classic = type is >= 65 and <= 69 or 71 or 72 or >= 74 and <= 78 or 80 or 81 ? type - 64 : 0;
		// An explicit damage field takes precedence over damage implied by the type.
		int damage = (sector.Special & 0x300) >> 3;
		if ( damage != 0 )
			classic = damage | (classic == (int)SectorSpecial.ExitDamage20 ? 0 : classic);
		return sector with { Special = (ushort)classic, IsSecret = (sector.Special & 0x400) != 0 };
	}
}
