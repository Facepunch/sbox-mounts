namespace BlakeStone;

// Floor numbers 1..10 are selectable even though button 10 loads Secret 2.
internal static class Elevator
{
	internal static byte[] Radar( Level map )
	{
		var pixels = new byte[256 * 256 * 4];
		for ( int cell = 0; cell < 4096; cell++ )
		{
			int i = cell ^ 63;
			int color = map.Entities[i] switch
			{
				55 => 0xe13737,
				56 => 0xe6d23c,
				57 => 0x50c85f,
				58 => 0x4682e6,
				59 => 0xe1b93c,
				_ => map.Geometry[i] switch
				{
					>= 88 and <= 105 => 0x785f2d,
					>= 1 and < 88 => 0x55555a,
					_ => 0x283728
				}
			};
			for ( int y = 0; y < 4; y++ )
				for ( int x = 0; x < 4; x++ )
				{
					int at = ((cell / 64 * 4 + y) * 256 + cell % 64 * 4 + x) * 4;
					pixels[at] = (byte)(color >> 16);
					pixels[at + 1] = (byte)(color >> 8);
					pixels[at + 2] = (byte)color;
					pixels[at + 3] = 255;
				}
		}
		return pixels;
	}

	internal static bool CanOpen( int slot, float yaw, bool pending )
	{
		if ( pending || slot % 15 is < 1 or > 10 ) return false;
		yaw = (yaw % 360 + 360) % 360;
		return yaw < 45 || yaw >= 315 || yaw is >= 135 and < 225;
	}

	internal readonly record struct Selection( int Slot, string Message, bool SpendRed = false )
	{
		internal int Delay => SpendRed ? 3 : 0;
	}

	internal static int Next( int unlocked )
	{
		int last = 10;
		while ( last > 0 && (unlocked & (1 << (last - 1))) == 0 ) last--;
		return last + 1;
	}

	// Bit zero represents floor one. A direct transport can leave gaps.
	internal static Selection Resolve( int slot, int unlocked, int target, bool red )
	{
		if ( target is < 1 or > 10 || target == slot % 15 ) return new( -1, "" );
		int destination = slot / 15 * 15 + target;
		if ( (unlocked & (1 << (target - 1))) != 0 ) return new( destination, "" );
		if ( target != Next( unlocked ) ) return new( -1, "Floor is locked. Try another floor." );
		if ( !red ) return new( -1, "You must first get the red access keycard!" );
		return new( destination, "RED access card used to unlock floor!", true );
	}
}
