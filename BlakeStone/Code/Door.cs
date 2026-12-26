using System.Collections.Generic;

namespace BlakeStone;

// Logical (mirrored) coordinates. The session owns the current lock separately.
internal readonly record struct Door( int X, int Y, int Code, string InitialLock, int? LinkX, int? LinkY, int Retreat )
{
	internal const double SlideSeconds = 64d / 70;
	internal bool Vertical => Code % 2 == 0;
	internal string Style => DoorStyle( Code );
	static string DoorStyle( int code ) => code switch
	{
		88 or 89 => "bio",
		90 or 91 => "normal",
		92 or 93 => "prison",
		94 or 95 => "elevator",
		96 or 97 => "high_security",
		102 or 103 => "office",
		104 or 105 => "space",
		_ => "oneway"
	};
	internal bool HighTech => Style is "bio" or "normal" or "office" or "space";
	internal int JambOffset => Jamb( Code );
	internal static int Jamb( int code ) => DoorStyle( code ) switch
	{
		"bio" => 40,
		"space" => 36,
		"office" => 38,
		"normal" or "elevator" => 42,
		_ => 34
	};

	internal bool WrongSide( int x, int y ) => Code switch
	{
		98 => x > X,
		99 => y < Y,
		100 => x < X,
		101 => y > Y,
		_ => false
	};

	internal int Texture( int spriteStart, int x, int y, bool locked )
	{
		int offset = Style switch
		{
			"normal" => 0,
			"bio" => 2,
			"elevator" => 4,
			"space" => 6,
			"prison" => 8,
			"high_security" => 10,
			"office" => 14,
			_ => 12
		};
		if ( offset == 12 )
		{
			bool forward = Vertical ? x < X : y > Y;
			if ( forward != (Code is 98 or 99) ) offset = 32;
		}
		if ( !locked && offset != 32 ) offset += 16;
		return spriteStart - 44 + offset + (Vertical ? 1 : 0);
	}

	// OperateDoor before the open/close switch. A denied use never consumes a card.
	internal (bool Allowed, string Text) Access( int x, int y, bool closed, string currentLock, bool hasCard )
	{
		if ( WrongSide( x, y ) )
			return (false, closed ? "\r\r   DOOR LOCKED FROM\r      THIS SIDE.\r^XX" : null);
		if ( currentLock == null ) return (true, "\r\r    OPERATING DOOR.\r^XX");
		if ( hasCard ) return (true, "\r\r    ACCESS GRANTED\r    DOOR UNLOCKED.\r^XX");
		var spaces = currentLock is "yellow" or "green" ? "     " : "      ";
		return (false, $"\r\r{spaces}{currentLock.ToUpperInvariant()} LEVEL\r    ACCESS DENIED!\r^XX");
	}

	internal static IEnumerable<Door> Enumerate( Level map )
	{
		bool Frame( int x, int y ) => Level.GetCell( map.Geometry, x, y ) is >= 1 and < 88;
		for ( int y = 0; y < 64; y++ )
			for ( int x = 0; x < 64; x++ )
			{
				int code = Level.GetCell( map.Geometry, x, y ).Value;
				if ( code is < 88 or > 105 ) continue;
				int value = Level.GetCell( map.Entities, x, y ).Value;
				string key = value switch
				{
					55 => "red",
					56 => "yellow",
					57 => "green",
					58 => "blue",
					59 => "gold",
					_ => null
				};
				int lx = value >> 8, ly = value & 255;
				bool link = lx > 0 && ly > 0;
				bool vertical = code % 2 == 0;
				bool neg = vertical ? Frame( x, y - 1 ) : Frame( x - 1, y );
				bool pos = vertical ? Frame( x, y + 1 ) : Frame( x + 1, y );
				int retreat = neg == pos ? (vertical ? 1 : -1) : (neg ? -1 : 1);
				yield return new Door( x, y, code, key, link ? 63 - lx : null, link ? ly : null, retreat );
			}
	}
}
