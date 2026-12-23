namespace Marathon.Formats;

/// <summary>
/// Which clip slot drives which bone of a gun.
///
/// Most guns' clips number bones the way the gun's skeleton does. The others were made on a rig
/// with its bones in another order; such a clip names its rig (<see cref="TigerClip.Rig"/>), and
/// a rig tag beside the gun's skeleton lists the slot of every bone. One gun can use both kinds.
/// </summary>
internal static class GunRigOrder
{
	/// <summary>Rig name hash (at 0x290 in the rig tag) to rig tag.</summary>
	static readonly Dictionary<uint, uint> Rigs = new()
	{
		[0x254D3E59] = 0x80AA183D, // Impact, Bully, BR33
		[0xFE7C044E] = 0x80AA1BAF, // V75, V22
		[0x677F9FCB] = 0x80AA2062, // Retaliator, Conquest, Demolition
		[0x0E732D67] = 0x80AA2B58, // Magnum
		[0xF0EB04C0] = 0x80AA3BBD, // KKV
		[0x43F90C61] = 0x80AA3DF9, // CE
		[0x618BC4F8] = 0x80AA3F99, // V66
		[0x007B7706] = 0x80AA4A94, // D54
		[0xD0F0BD7E] = 0x80A6D5C8, // Longshot
		[0x8C0E077B] = 0x80AA4719, // M77, Overrun, Copperhead
		[0x5E3548B6] = 0x80AA4536, // Hardline, Twin Tap
		[0x23B08170] = 0x80AA5DF6, // Outland
		[0x9F3A0711] = 0x80AA63E4, // Repeater
		[0x8F36A6BD] = 0x80AA67FC, // Stryder
		[0xF0EB04C2] = 0x80AA481A, // BRRT
		[0xC8024B13] = 0x80AA3F32, // Misriah
		[0x11CDF430] = 0x80A6DDEF, // WSTR
		[0xD89B0FD0] = 0x80AA5316, // V11
		[0xFE18DA36] = 0x80AA627D, // V85
		[0x210CC8B0] = 0x80AA4C90, // V99
		[0xF5CBB53A] = 0x80AA4009, // Zeus
		[0xA79D4745] = 0x80AA5D3C, // Ares
		[0x5929987A] = 0x80AA5E01, // Biotoxic
	};

	static readonly Dictionary<(uint Rig, int Bones), int[]> known = new();

	/// <summary>The clip slot of each bone.</summary>
	public static int[] Slots( TigerClip clip, int bones )
	{
		uint rig = clip?.Rig ?? 0;
		if ( !Rigs.ContainsKey( rig ) ) rig = 0;
		lock ( known )
		{
			if ( known.TryGetValue( (rig, bones), out var slots ) ) return slots;
			slots = Read( rig, bones ) ?? Enumerable.Range( 0, bones ).ToArray();
			return known[(rig, bones)] = slots;
		}
	}

	static int[] Read( uint rig, int bones )
	{
		if ( rig == 0 || MarathonMount.Current?.ReadTag( Rigs[rig] ) is not { Length: > 0x2A0 } d ) return null;
		if ( BitConverter.ToUInt32( d, 0x290 ) != rig || BitConverter.ToInt64( d, 0x218 ) != bones ) return null;
		long at = 0x220 + BitConverter.ToInt64( d, 0x220 ) + 16;
		if ( at < 0 || at + bones * 2 > d.Length ) return null;
		var slots = new int[bones];
		for ( int i = 0; i < bones; i++ ) slots[i] = BitConverter.ToUInt16( d, (int)at + i * 2 );
		return slots.All( s => s < bones ) ? slots : null;
	}
}
