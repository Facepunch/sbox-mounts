using System;
using System.Buffers.Binary;
using System.Text;

namespace Source1;

/// <summary>
/// A Miles Sound System 10 bank as Titanfall 2 ships it: r2/sound/general.mbnk ("CBNK" version 13) and the .mstr streams
/// beside it. The bank names its events and sources. An event's sound records point into a node graph whose containers
/// list children and whose leaves name sources; a source is a Bink Audio stream whose first part is preloaded at an
/// offset in its .mstr and whose rest follows that stream file's data start. Only English and unlocalised sources are kept.
/// An event is a run of steps, each headed by a u32 whose low byte is its type (0, or 0x10 with a flag, starts a sound) and
/// whose second byte is its size in dwords. A start-sound step is one voice, read as the game's Miles runtime
/// plays it (3D voices too):
/// <list type="table">
/// <item><term>0x08</term><description>volume randomisation, +/- dB</description></item>
/// <item><term>0x0c</term><description>pitch randomisation, +/- semitones</description></item>
/// <item><term>0x10</term><description>delay randomisation, +/- ms</description></item>
/// <item><term>0x18 / 0x1c</term><description>gain and pitch multipliers (linear)</description></item>
/// <item><term>0x20</term><description>distance scale, times 0x68</description></item>
/// <item><term>0x28 / 0x2c / 0x30</term><description>graphs over distance: volume dB, low-pass Hz, a 0..1 level (-1 none)</description></item>
/// <item><term>0x38 / 0x3c</term><description>loop count (0 until stopped) and the source node</description></item>
/// <item><term>0x50</term><description>a second dB level the runner routes apart from the volume (not applied here)</description></item>
/// <item><term>0x54 / 0x58 / 0x5c / 0x6c</term><description>delay ms, pitch semitones, volume dB, fade-in ms</description></item>
/// <item><term>0x88</term><description>which of 0x5c (1), 0x50 (2), 0x58 (4), 0x6c (8), 0x54 (0x20), 0x68 (0x200) are graphs</description></item>
/// </list>
/// So a voice plays at 0x18 x dB(0x5c +/- 0x08) x dB(falloff(distance x 0x20 x 0x68)), pitch 0x1c x 2^((0x58 +/- 0x0c) / 12),
/// after 0x54 +/- 0x10 ms. Graphs are records in the region at header 0x78 (see <see cref="Graph"/>).
/// </summary>
internal sealed class MilesBank
{
	/// <summary>A step field that is either a constant or a graph of a controller.</summary>
	public readonly record struct Param( float Value, Graph Graph )
	{
		public float At( Func<string, float> controller, float min, float max ) =>
			Graph is null ? Value : Graph.Evaluate( controller( Graph.Controller ), min, max );
	}

	/// <summary>One voice of an event, as its start-sound step describes it (see the class summary for the fields).</summary>
	public sealed record Layer( int Loops, float Gain, Param Volume, float VolumeRandom, Param Pitch, float PitchRandom, float PitchRatio,
		Param Delay, float DelayRandom, Param FadeIn, float DistanceScale, Graph Falloff, string[] Sources )
	{
		public bool Loop => Loops != 1;

		public static float Db( float db ) => db > -94 ? MathF.Pow( 10, db / 20 ) : 0;

		/// <summary>The volume step (0x5c) in dB with its controllers, clamped as the runner clamps it.</summary>
		public float VolumeDb( Func<string, float> controller ) => Math.Clamp( Volume.At( controller, -96, 24 ), -96, 24 );

		/// <summary>The gain at a distance with controllers at rest and no randomisation, for mixing it into one sound.</summary>
		public float GainAt( float distance ) => Gain * Db( VolumeDb( _ => 0 ) ) * FalloffAt( distance );

		/// <summary>The distance falloff as a linear gain: 1 without a graph.</summary>
		public float FalloffAt( float distance ) =>
			Falloff is null ? 1 : Db( Math.Clamp( Falloff.Evaluate( distance * DistanceScale, -96, 24 ), -96, 24 ) );

		public float PitchAt( Func<string, float> controller ) =>
			PitchRatio * MathF.Pow( 2, Math.Clamp( Pitch.At( controller, -30, 30 ), -40, 40 ) / 12 );
	}

	/// <summary>
	/// A Miles graph: a u8 point count n, a cache byte and u16, the name of its controller (AutoDistance is the voice's
	/// distance to the listener; others are game variables such as ManualDistance, AmmoClipPct or InitialAngle), n x
	/// positions, then n 20-byte segments: start and end values, two shape floats, the shape, and what to return below the
	/// first point and past the last (0 the segment's own value, 1 the caller's minimum, 2 its maximum). Segment i runs from
	/// x[i] to x[i + 1]; the last holds past x[n - 1].
	/// </summary>
	public sealed class Graph
	{
		public string Controller { get; init; }
		public float[] X { get; init; }
		public (float Start, float End, float A, float B, byte Shape, byte Before, byte After)[] Segments { get; init; }

		/// <summary>Spans and fractions below this count as zero.</summary>
		const float Tiny = 2.3841858e-06f;

		public float Evaluate( float x, float min, float max )
		{
			var n = X.Length;
			if ( n == 0 ) return 0;
			if ( x > X[n - 1] ) return Outside( Segments[n - 1].After, Segments[n - 1].End );
			if ( x == X[n - 1] ) return Segments[n - 1].End;
			if ( x < X[0] ) return Outside( Segments[0].Before, Segments[0].Start );
			if ( x == X[0] ) return Segments[0].Start;
			var i = n - 2;
			while ( i > 0 && !(X[i] < x) ) i--;
			return Sample( Segments[i], x, X[i], X[i + 1] );

			float Outside( byte mode, float own ) => mode switch { 1 => min, 2 => max, _ => own };
		}

		/// <summary>
		/// A segment's value at x. Shape 0 is linear and 2 holds the start. Shape 1 is a cubic Hermite curve whose end
		/// slopes are the tangents of the two shape floats (angles). Shapes 3 to 6, or any with the 0x10 bit, are eased: the
		/// fraction goes through <see cref="Ease"/>, and when either shape float is set it picks the part of the easing
		/// curve between them, normalised to run from 0 to 1.
		/// </summary>
		static float Sample( (float Start, float End, float A, float B, byte Shape, byte Before, byte After) s, float x, float x0, float x1 )
		{
			var span = x1 - x0;
			if ( s.Shape == 2 || span < Tiny ) return s.Start;
			var along = x - x0;
			var t = along / span;
			if ( t < Tiny ) return s.Start;
			if ( t >= 1 ) return s.End;
			var rise = s.End - s.Start;

			switch ( s.Shape )
			{
				case 0:
					return s.Start + rise * t;
				case 1:
				{
					var startSlope = MathF.Tan( s.A ) * span;
					var endSlope = MathF.Tan( s.B ) * span;
					var cubic = (startSlope + endSlope - 2 * rise) * t * t * t;
					var quadratic = (3 * rise - 2 * startSlope - endSlope) * t * t;
					return s.Start + cubic + quadratic + startSlope * t;
				}
			}
			if ( (s.Shape & 0x10) == 0 && s.Shape is not (3 or 4 or 5 or 6) )
				return s.Start;

			var mirrored = (s.Shape & 0x10) != 0;
			var kind = s.Shape & 0xf;
			if ( s.A == 0 && s.B == 0 )
				return s.Start + rise * Ease( mirrored, kind, t );
			var from = Ease( mirrored, kind, s.A );
			var to = Ease( mirrored, kind, s.B );
			var at = Ease( mirrored, kind, s.A + (s.B - s.A) * t );
			return s.Start + rise * (from - at) / (from - to);
		}

		/// <summary>
		/// An easing curve on 0..1: 3 squares, 6 cubes, and 4 and 5 map a level in decibels (natural log times 14.476482, or
		/// 20 log10 of the square root) from -96..0 dB onto 0..1. The 0x10 bit mirrors it, as 1 - f(1 - t).
		/// </summary>
		static float Ease( bool mirrored, int kind, float t )
		{
			if ( mirrored ) t = 1 - t;
			var v = kind switch
			{
				3 => t * t,
				6 => t * t * t,
				4 => Decibels( t > 0.0001f ? MathF.Log( t ) * 14.476482f : -96 ),
				5 => Decibels( MathF.Sqrt( t ) is var level && level > 1e-05f ? 20 * MathF.Log10( level ) : -96 ),
				_ => t,
			};
			v = v < Tiny ? 0 : Math.Min( v, 1 );
			return mirrored ? 1 - v : v;

			static float Decibels( float db ) => (db + 96) * (1 / 96f);
		}
	}

	readonly byte[] _bank;
	readonly long _names, _eventData, _nodes, _nodesEnd;
	readonly Dictionary<string, (int Offset, int Length)> _events = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, int> _sources = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(int Language, int Patch), (string Path, long Data)> _streams = [];
	readonly BaseFileSystem _fileSystem;

	const int English = 0, Unlocalised = 0xffff, SourceSize = 0x58, StartSoundSize = 0x98;

	public IEnumerable<string> Events => _events.Keys;

	MilesBank( BaseFileSystem fileSystem, string folder, byte[] bank )
	{
		_fileSystem = fileSystem;
		_bank = bank;
		if ( bank.Length < 0xb0 || BinaryPrimitives.ReadUInt32LittleEndian( bank ) != 0x43424e4b || BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 4 ) ) != 13 )
			throw new InvalidDataException( "Not a Titanfall 2 Miles bank." );
		var sources = U64( 0x48 );
		var events = U64( 0x60 );
		_eventData = U64( 0x68 );
		_names = U64( 0x70 );
		_nodes = U64( 0x80 );
		_nodesEnd = U64( 0x88 );
		var sourceCount = (int)U32( 0xa0 );
		var eventCount = (int)U32( 0xa8 );

		// The first sources are English and unlocalised; each other language's copies follow.
		for ( var i = 0; i < sourceCount; i++ )
		{
			var entry = (int)(sources + i * SourceSize);
			var language = BinaryPrimitives.ReadUInt16LittleEndian( bank.AsSpan( entry + 0x50 ) );
			if ( language is English or Unlocalised )
				_sources.TryAdd( Name( U32( entry + 0x10 ) ), entry );
		}

		var table = new (uint Name, uint Data)[eventCount];
		for ( var i = 0; i < eventCount; i++ )
			table[i] = (U32( events + i * 8 ), U32( events + i * 8 + 4 ));
		var starts = table.Select( x => x.Data ).Append( (uint)(_names - _eventData) ).Distinct().Order().ToArray();
		foreach ( var (name, data) in table )
		{
			var next = starts[Array.BinarySearch( starts, data ) + 1];
			_events.TryAdd( Name( name ), ((int)data, (int)(next - data)) );
		}

		foreach ( var file in fileSystem.FindFile( folder, "*.mstr" ) )
		{
			var path = $"{folder}/{file}";
			using var stream = fileSystem.OpenRead( path );
			Span<byte> header = stackalloc byte[16];
			if ( stream.Read( header ) < 16 || BinaryPrimitives.ReadUInt32LittleEndian( header ) != 0x43535452 ) continue;
			var language = BinaryPrimitives.ReadUInt16LittleEndian( header[6..] );
			var start = BinaryPrimitives.ReadUInt32LittleEndian( header[8..] );
			var patch = BinaryPrimitives.ReadUInt16LittleEndian( header[12..] );
			_streams[(language, patch)] = (path, start);
		}
	}

	public static MilesBank Open( BaseFileSystem fileSystem, string folder )
	{
		var path = $"{folder}/general.mbnk";
		if ( !fileSystem.FileExists( path ) ) return null;
		using var stream = fileSystem.OpenRead( path );
		var bytes = new byte[stream.Length];
		stream.ReadExactly( bytes );
		return new MilesBank( fileSystem, folder, bytes );
	}

	public bool HasEvent( string name ) => _events.ContainsKey( name );

	/// <summary>The event's voices, one per start-sound step that names a source this bank has.</summary>
	public IReadOnlyList<Layer> Layers( string name )
	{
		if ( name is null || !_events.TryGetValue( name, out var e ) ) return [];
		var blob = _bank.AsSpan( (int)(_eventData + e.Offset), e.Length );
		var layers = new List<Layer>();
		for ( var at = 0; at + 4 <= blob.Length; )
		{
			var size = blob[at + 1] * 4;
			if ( size == 0 || at + size > blob.Length ) break;
			var step = blob.Slice( at, size );
			at += size;
			if ( (step[0] & ~0x10) != 0 || size < StartSoundSize ) continue;
			var node = BinaryPrimitives.ReadUInt32LittleEndian( step[0x3c..] );
			if ( node >= _nodesEnd - _nodes || !IsNode( node ) ) continue;
			var leaves = new List<string>();
			Leaves( node, leaves, 0 );
			if ( leaves.Count == 0 ) continue;
			var st = step;
			var flags = BinaryPrimitives.ReadUInt32LittleEndian( st[0x88..] );
			float F( ReadOnlySpan<byte> s, int o ) => BinaryPrimitives.ReadSingleLittleEndian( s[o..] ) is var f && float.IsFinite( f ) ? f : 0;
			uint U( ReadOnlySpan<byte> s, int o ) => BinaryPrimitives.ReadUInt32LittleEndian( s[o..] );
			Param P( ReadOnlySpan<byte> s, int o, uint bit ) => (flags & bit) != 0 ? new Param( 0, ReadGraph( U( s, o ) ) ) : new Param( F( s, o ), null );
			var scale = (flags & 0x200) != 0 || F( st, 0x68 ) <= 0 ? 1 : F( st, 0x68 );
			layers.Add( new Layer( st[0x38], F( st, 0x18 ), P( st, 0x5c, 1 ), F( st, 0x08 ), P( st, 0x58, 4 ), F( st, 0x0c ),
				F( st, 0x1c ) is > 0 and var ratio ? ratio : 1, P( st, 0x54, 0x20 ), F( st, 0x10 ), P( st, 0x6c, 8 ),
				(F( st, 0x20 ) is > 0 and var distance ? distance : 1) * scale, ReadGraph( U( st, 0x28 ) ), leaves.ToArray() ) );
		}
		return layers;
	}

	// Created on first use: a bank read before this field existed (hotload) has none.
	Dictionary<uint, Graph> _graphs;

	Graph ReadGraph( uint id )
	{
		if ( id == uint.MaxValue ) return null;
		lock ( _bank )
		{
			_graphs ??= [];
			if ( _graphs.TryGetValue( id, out var graph ) ) return graph;
			var at = U64( 0x78 ) + id;
			if ( at + 8 > _bank.Length ) return null;
			var n = _bank[at];
			if ( at + 8 + n * 24 > _bank.Length ) return null;
			float F( long o ) => BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( (int)o ) );
			var segments = at + 8 + n * 4;
			return _graphs[id] = new Graph
			{
				Controller = Name( U32( at + 4 ) ) ?? "",
				X = Enumerable.Range( 0, n ).Select( i => F( at + 8 + i * 4 ) ).ToArray(),
				Segments = Enumerable.Range( 0, n ).Select( i => segments + i * 20 )
					.Select( o => (F( o ), F( o + 4 ), F( o + 8 ), F( o + 12 ), _bank[o + 16], _bank[o + 17], _bank[o + 18]) ).ToArray(),
			};
		}
	}

	bool IsNode( long node ) => _bank[_nodes + node + 1] == 0x64 && _bank[_nodes + node] is 0 or 1;

	/// <summary>A container (0x6400) lists its children's offsets from itself after 8 bytes; a leaf (0x6401) names a source at 0x20.</summary>
	void Leaves( long node, List<string> leaves, int depth )
	{
		if ( depth > 16 || node >= _nodesEnd - _nodes || !IsNode( node ) ) return;
		var at = (int)(_nodes + node);
		if ( _bank[at] == 1 )
		{
			if ( Name( U32( at + 0x20 ) ) is { Length: > 0 } source && _sources.ContainsKey( source ) ) leaves.Add( source );
			return;
		}
		for ( var i = 0; i < _bank[at + 3]; i++ )
			Leaves( node + U32( at + 8 + i * 4 ), leaves, depth + 1 );
	}

	/// <summary>The source's whole Bink Audio stream: its preload, then the rest from its stream file.</summary>
	public byte[] ReadSource( string name )
	{
		if ( !_sources.TryGetValue( name, out var entry ) ) return null;
		var language = BinaryPrimitives.ReadUInt16LittleEndian( _bank.AsSpan( entry + 0x50 ) );
		var patch = BinaryPrimitives.ReadUInt16LittleEndian( _bank.AsSpan( entry + 0x52 ) );
		if ( !_streams.TryGetValue( (language, patch), out var file ) ) return null;
		var preload = (int)U32( entry + 0x30 );
		var preloadOffset = U64( entry + 0x38 );
		var dataOffset = U64( entry + 0x40 );
		using var stream = _fileSystem.OpenRead( file.Path );
		var head = new byte[preload];
		stream.Seek( preloadOffset, SeekOrigin.Begin );
		stream.ReadExactly( head );
		if ( head.Length < 24 ) return null;
		var total = (int)BinaryPrimitives.ReadUInt32LittleEndian( head.AsSpan( 16 ) );
		var bytes = new byte[Math.Max( total, preload )];
		head.CopyTo( bytes, 0 );
		if ( total > preload )
		{
			stream.Seek( file.Data + dataOffset, SeekOrigin.Begin );
			stream.ReadExactly( bytes.AsSpan( preload ) );
		}
		return bytes;
	}

	string Name( uint offset )
	{
		var start = (int)(_names + offset);
		if ( start < 0 || start >= _bank.Length ) return null;
		var end = Array.IndexOf( _bank, (byte)0, start );
		return Encoding.UTF8.GetString( _bank, start, (end < 0 ? _bank.Length : end) - start );
	}

	uint U32( long offset ) => BinaryPrimitives.ReadUInt32LittleEndian( _bank.AsSpan( (int)offset ) );
	long U64( long offset ) => (long)BinaryPrimitives.ReadUInt64LittleEndian( _bank.AsSpan( (int)offset ) );
}
