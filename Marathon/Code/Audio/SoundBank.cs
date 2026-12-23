namespace Marathon.Audio;

/// <summary>
/// One sound event's Wwise soundbank: the tree that says what an event plays. A gunshot is a
/// blend of layers (body, punch, mechanism, tail), each a random pick with its own volume, pitch
/// and delay. Read for bank version 154. See docs/audio-format.md.
/// </summary>
internal sealed class SoundBank
{
	/// <summary>Live values the banks react to, by parameter id.</summary>
	public const uint Distance = 0x2ACC9909;     // metres from the listener
	public const uint AmmoPercent = 0x32CC5402;  // rounds left in the magazine, by how its curves read

	/// <summary>One sound to start: decibels, cents, seconds.</summary>
	public readonly record struct Voice( uint Source, float Volume, float Pitch, float Delay, bool Loop );

	const int Volume = 0, Pitch = 1, MakeUpGain = 5, InitialDelay = 34, LoopCount = 74;
	const byte Action = 3, Sound = 2, Random = 5, Switch = 6, Mixer = 7, Blend = 9;

	sealed class Node
	{
		public byte Type;
		public uint Parent, Source, Default;
		public readonly Dictionary<int, float> Values = new();
		public readonly Dictionary<int, (float Min, float Max)> Ranges = new();
		public readonly List<(uint Parameter, int Property, bool Decibels, Vector2[] Curve)> Curves = new();
		public uint[] Children = [];
		public (uint Id, uint Weight)[] Playlist = [];
		public readonly Dictionary<uint, uint[]> States = new();
		public readonly List<(uint Parameter, Dictionary<uint, Vector2[]> Children)> Fades = new();
		public bool Endless;
	}

	readonly Dictionary<uint, Node> nodes = new();
	readonly List<uint> targets = new();

	ref struct Reader( ReadOnlySpan<byte> data )
	{
		readonly ReadOnlySpan<byte> data = data;
		public int At;
		public byte U8() => data[At++];
		public ushort U16() { At += 2; return BitConverter.ToUInt16( data[(At - 2)..] ); }
		public uint U32() { At += 4; return BitConverter.ToUInt32( data[(At - 4)..] ); }
		public float F() { At += 4; return BitConverter.ToSingle( data[(At - 4)..] ); }
		public int Var() { int x = 0; while ( true ) { byte c = U8(); x = (x << 7) | (c & 127); if ( (c & 128) == 0 ) return x; } }
		public Vector2[] Curve( int count )
		{
			var points = new Vector2[count];
			for ( int i = 0; i < count; i++ ) { points[i] = new Vector2( F(), F() ); U32(); }
			return points;
		}
		// At += X() would lose what X() itself read.
		public void Skip( int bytes ) => At += bytes;
		public uint[] Ids( int count ) { var ids = new uint[count]; for ( int i = 0; i < count; i++ ) ids[i] = U32(); return ids; }
	}

	public static SoundBank Read( byte[] d )
	{
		if ( d is null || d.Length < 16 || BitConverter.ToUInt32( d, 0 ) != 0x44484B42 ) return null; // BKHD
		var bank = new SoundBank();
		for ( int o = 0; o + 8 <= d.Length; )
		{
			uint id = BitConverter.ToUInt32( d, o );
			int size = BitConverter.ToInt32( d, o + 4 );
			if ( size < 0 || o + 8 + size > d.Length ) break;
			if ( id == 0x43524948 ) // HIRC
			{
				int count = BitConverter.ToInt32( d, o + 8 ), at = o + 12;
				for ( int i = 0; i < count; i++ )
				{
					byte type = d[at];
					int length = BitConverter.ToInt32( d, at + 1 );
					bank.ReadObject( type, d.AsSpan( at + 5, length ) );
					at += 5 + length;
				}
			}
			o += 8 + size;
		}
		return bank;
	}

	void ReadObject( byte type, ReadOnlySpan<byte> body )
	{
		if ( type == Action )
		{
			if ( body[5] == 4 ) targets.Add( BitConverter.ToUInt32( body[6..] ) ); // play
			return;
		}
		if ( type is not (Sound or Random or Switch or Mixer or Blend) ) return;

		var r = new Reader( body );
		uint id = r.U32();
		var n = new Node { Type = type };
		try
		{
			if ( type == Sound ) { r.At += 5; n.Source = r.U32(); r.At += 9; }
			ReadBase( ref r, n );
			if ( type == Random ) { n.Endless = r.U16() == 0; r.At += 4 + 12 + 2 + 4; }
			if ( type == Switch ) { r.At += 5; n.Default = r.U32(); r.At++; }
			if ( type != Sound ) n.Children = r.Ids( (int)r.U32() );
			if ( type == Random )
			{
				n.Playlist = new (uint, uint)[r.U16()];
				for ( int i = 0; i < n.Playlist.Length; i++ ) n.Playlist[i] = (r.U32(), r.U32());
			}
			if ( type == Switch )
			{
				for ( uint k = r.U32(); k > 0; k-- ) { uint state = r.U32(); n.States[state] = r.Ids( (int)r.U32() ); }
			}
			if ( type == Blend )
			{
				for ( uint k = r.U32(); k > 0; k-- )
				{
					r.At += 6;
					uint parameter = r.U32(); r.At++;
					var children = new Dictionary<uint, Vector2[]>();
					for ( uint c = r.U32(); c > 0; c-- ) { uint child = r.U32(); children[child] = r.Curve( (int)r.U32() ); }
					n.Fades.Add( (parameter, children) );
				}
			}
		}
		catch ( Exception ) { return; } // an unreadable node is left out
		nodes[id] = n;
	}

	static void ReadBase( ref Reader r, Node n )
	{
		r.U8();
		int effects = r.U8();
		if ( effects > 0 ) r.At += 1 + 6 * effects;
		r.U8();
		r.Skip( 6 * r.U8() );
		r.U32(); // bus
		n.Parent = r.U32();
		r.U8();

		var ids = new int[r.U8()];
		for ( int i = 0; i < ids.Length; i++ ) ids[i] = r.U8();
		foreach ( int id in ids ) n.Values[id] = r.F();
		ids = new int[r.U8()];
		for ( int i = 0; i < ids.Length; i++ ) ids[i] = r.U8();
		foreach ( int id in ids ) n.Ranges[id] = (r.F(), r.F());

		int positioning = r.U8();
		if ( (positioning & 3) == 3 )
		{
			r.U8();
			if ( ((positioning >> 5) & 3) != 0 )
			{
				r.At += 5;
				r.Skip( 16 * (int)r.U32() );
				int paths = (int)r.U32();
				r.At += 20 * paths;
			}
		}
		if ( (r.U8() & 8) != 0 ) r.At += 16;
		r.At += 4 + 6;

		for ( int k = r.Var(); k > 0; k-- ) { r.Var(); r.At += 2; }
		for ( int k = r.Var(); k > 0; k-- )
		{
			r.At += 5;
			for ( int m = r.Var(); m > 0; m-- ) { r.At += 4; int c = r.U16(); r.At += 6 * c; }
		}
		for ( int k = r.U16(); k > 0; k-- )
		{
			uint parameter = r.U32();
			int kind = r.U8(); r.U8();
			int property = r.Var(); r.U32();
			int scaling = r.U8();
			var curve = r.Curve( r.U16() );
			// Other kinds are envelopes and LFOs, not game values.
			if ( kind == 0 ) n.Curves.Add( (parameter, property, scaling == 2, curve) );
		}
	}

	static float Sample( Vector2[] c, float x )
	{
		if ( c.Length == 0 ) return 0;
		if ( x <= c[0].x ) return c[0].y;
		for ( int i = 1; i < c.Length; i++ )
			if ( x <= c[i].x ) return c[i].x == c[i - 1].x ? c[i - 1].y : MathX.Lerp( c[i - 1].y, c[i].y, (x - c[i - 1].x) / (c[i].x - c[i - 1].x) );
		return c[^1].y;
	}

	/// <summary>A curve's -1..1 scale in decibels: -1 is silence.</summary>
	static float Decibels( float y ) => MathF.Sign( y ) * -20f * MathF.Log10( MathF.Max( 1e-4f, 1f - MathF.Abs( y ) ) );

	static void Apply( Node n, ref float volume, ref float pitch, ref float delay, IReadOnlyDictionary<uint, float> values )
	{
		volume += n.Values.GetValueOrDefault( Volume ) + n.Values.GetValueOrDefault( MakeUpGain ) + Roll( n, Volume );
		pitch += n.Values.GetValueOrDefault( Pitch ) + Roll( n, Pitch );
		delay += n.Values.GetValueOrDefault( InitialDelay ) + Roll( n, InitialDelay );
		foreach ( var (parameter, property, decibels, curve) in n.Curves )
		{
			if ( !values.TryGetValue( parameter, out float x ) ) continue;
			float y = Sample( curve, x );
			if ( property == Volume ) volume += decibels ? Decibels( y ) : y;
			else if ( property == Pitch ) pitch += y;
			else if ( property == InitialDelay ) delay += y;
		}
	}

	static float Roll( Node n, int property ) => n.Ranges.TryGetValue( property, out var r ) ? Sandbox.Game.Random.Float( r.Min, r.Max ) : 0;

	/// <summary>Rolls the event once: the sounds that make it up this time.</summary>
	public List<Voice> Pick( IReadOnlyDictionary<uint, float> values )
	{
		var voices = new List<Voice>();
		foreach ( uint target in targets )
		{
			if ( !nodes.TryGetValue( target, out var n ) ) continue;
			float volume = 0, pitch = 0, delay = 0;
			uint parent = n.Parent;
			for ( int depth = 0; depth < 24 && nodes.TryGetValue( parent, out var p ); depth++ )
			{
				Apply( p, ref volume, ref pitch, ref delay, values );
				parent = p.Parent;
			}
			Walk( target, volume, pitch, delay, false, values, voices, 0 );
		}
		return voices;
	}

	void Walk( uint id, float volume, float pitch, float delay, bool loop, IReadOnlyDictionary<uint, float> values, List<Voice> voices, int depth )
	{
		if ( depth > 24 || !nodes.TryGetValue( id, out var n ) ) return;
		Apply( n, ref volume, ref pitch, ref delay, values );
		if ( volume < -60 ) return;
		loop |= n.Endless || n.Values.ContainsKey( LoopCount );
		void Next( uint child, float gain = 0 ) => Walk( child, volume + gain, pitch, delay, loop, values, voices, depth + 1 );
		switch ( n.Type )
		{
			case Sound:
				voices.Add( new Voice( n.Source, volume, pitch, delay, loop ) );
				break;
			case Random:
				if ( n.Playlist.Length == 0 ) { if ( n.Children.Length > 0 ) Next( n.Children[Sandbox.Game.Random.Int( 0, n.Children.Length - 1 )] ); break; }
				double roll = Sandbox.Game.Random.Float() * n.Playlist.Sum( x => (double)x.Weight );
				foreach ( var (child, weight) in n.Playlist )
				{
					roll -= weight;
					if ( roll > 0 && child != n.Playlist[^1].Id ) continue;
					Next( child );
					break;
				}
				break;
			case Switch:
				// The surroundings and variants the game picks from aren't known here: use the bank's default.
				foreach ( uint child in n.States.GetValueOrDefault( n.Default ) ?? [] ) Next( child );
				break;
			case Blend:
				foreach ( uint child in n.Children )
				{
					float gain = 1;
					foreach ( var (parameter, children) in n.Fades )
						if ( children.TryGetValue( child, out var curve ) && values.TryGetValue( parameter, out float x ) ) gain = Sample( curve, x );
					if ( gain > 0.001f ) Next( child, 20f * MathF.Log10( gain ) );
				}
				break;
			default:
				foreach ( uint child in n.Children ) Next( child );
				break;
		}
	}
}
