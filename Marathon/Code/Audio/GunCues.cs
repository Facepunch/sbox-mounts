namespace Marathon.Audio;

/// <summary>
/// The sounds a gun's animations make. A clip carries cues (a frame and a cue id); the gun's cue
/// table gives each id a sound for the player holding it and one for everyone else.
/// </summary>
internal static class GunCues
{
	const uint CueClass = 0x8080AE32;
	const int FirstPerson = 2;

	static readonly Dictionary<uint, Dictionary<uint, uint>> _tables = new();

	/// <summary>Cue id to first-person sound tag.</summary>
	public static Dictionary<uint, uint> Table( uint tag )
	{
		if ( _tables.TryGetValue( tag, out var cached ) ) return cached;
		var table = new Dictionary<uint, uint>();
		var mount = MarathonMount.Current;
		var d = tag != 0 ? mount?.ReadTag( tag ) : null;
		if ( d is null || d.Length < 0x20 ) return _tables[tag] = table;
		int count = BitConverter.ToInt32( d, 8 ), list = 0x20 + BitConverter.ToInt32( d, 0x10 );
		for ( int i = 0; i < count && list + 24 * i + 24 <= d.Length; i++ )
		{
			int e = list + 24 * i;
			int sounds = BitConverter.ToInt32( d, e + 8 ), at = e + 32 + BitConverter.ToInt32( d, e + 16 );
			for ( int k = 0; k < sounds && at + 0x38 * k + 0x28 <= d.Length; k++ )
			{
				int s = at + 0x38 * k;
				if ( BitConverter.ToInt32( d, s + 4 ) == FirstPerson && mount.Hash64.TryGetValue( BitConverter.ToUInt64( d, s + 0x20 ), out uint sound ) )
					table[BitConverter.ToUInt32( d, e )] = sound;
			}
		}
		return _tables[tag] = table;
	}

	/// <summary>The cues in a clip, in order of frame.</summary>
	public static (int Frame, uint Cue)[] InClip( byte[] clip )
	{
		var cues = new List<(int, uint)>();
		for ( int o = 0; clip is not null && o + 16 <= clip.Length; o += 4 )
			if ( BitConverter.ToUInt32( clip, o ) == CueClass )
				cues.Add( (BitConverter.ToUInt16( clip, o + 4 ), BitConverter.ToUInt32( clip, o + 12 )) );
		return cues.OrderBy( c => c.Item1 ).ToArray();
	}
}
