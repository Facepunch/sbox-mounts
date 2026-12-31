using System;
using System.Buffers.Binary;
using System.Text;

namespace Respawn;

/// <summary>
/// Reads Apex Legends' Miles Sound System 10 bank (audio/ship/general.mbnk, versions 28–50) and its companion .mstr
/// stream archives. Decompresses LZB-compressed event playlists, resolves source selector trees and graphs, and decodes
/// both Bink Audio (1FCB) and Season 24+ RAD Audio (RADA) streams in pure managed C#.
/// </summary>
internal sealed class ApexMilesBank
{
	/// <summary>
	/// Evaluates a Miles Sound System 10 curve graph (identical 20-byte segment format to Titanfall 2)
	/// over distance (<c>AutoDistance</c>) or gameplay controllers (such as <c>AmmoClipPct</c>).
	/// </summary>
	public sealed class MilesGraph
	{
		public string Controller { get; init; }
		public float[] X { get; init; }
		public (float Start, float End, float A, float B, byte Shape, byte Before, byte After)[] Segments { get; init; }

		private const float Tiny = 2.3841858e-06f;

		public float Evaluate( float x, float min, float max )
		{
			var n = X.Length;
			if ( n == 0 ) return 0f;
			if ( x > X[n - 1] ) return Outside( Segments[n - 1].After, Segments[n - 1].End );
			if ( x == X[n - 1] ) return Segments[n - 1].End;
			if ( x < X[0] ) return Outside( Segments[0].Before, Segments[0].Start );
			if ( x == X[0] ) return Segments[0].Start;
			var i = n - 2;
			while ( i > 0 && !(X[i] < x) ) i--;
			return Sample( Segments[i], x, X[i], X[i + 1] );

			float Outside( byte mode, float own ) => mode switch { 1 => min, 2 => max, _ => own };
		}

		private static float Sample( (float Start, float End, float A, float B, byte Shape, byte Before, byte After) s, float x, float x0, float x1 )
		{
			var span = x1 - x0;
			if ( s.Shape == 2 || span < Tiny ) return s.Start;
			var t = (x - x0) / span;
			if ( t < Tiny ) return s.Start;
			if ( t >= 1f ) return s.End;
			var rise = s.End - s.Start;

			switch ( s.Shape )
			{
				case 0:
					return s.Start + rise * t;
				case 1:
				{
					var startSlope = MathF.Tan( s.A ) * span;
					var endSlope = MathF.Tan( s.B ) * span;
					var cubic = (startSlope + endSlope - 2f * rise) * t * t * t;
					var quadratic = (3f * rise - 2f * startSlope - endSlope) * t * t;
					return s.Start + cubic + quadratic + startSlope * t;
				}
			}

			if ( (s.Shape & 0x10) == 0 && s.Shape is not (3 or 4 or 5 or 6) )
				return s.Start;

			var mirrored = (s.Shape & 0x10) != 0;
			var kind = s.Shape & 0x0F;
			if ( s.A == 0f && s.B == 0f )
				return s.Start + rise * Ease( mirrored, kind, t );
			var from = Ease( mirrored, kind, s.A );
			var to = Ease( mirrored, kind, s.B );
			var denom = from - to;
			if ( MathF.Abs( denom ) < Tiny )
				return s.Start + rise * Ease( mirrored, kind, t );
			var at = Ease( mirrored, kind, s.A + (s.B - s.A) * t );
			return s.Start + rise * (from - at) / denom;
		}

		private static float Ease( bool mirrored, int kind, float t )
		{
			if ( mirrored ) t = 1f - t;
			var v = kind switch
			{
				3 => t * t,
				6 => t * t * t,
				4 => Decibels( t > 0.0001f ? MathF.Log( t ) * 14.476482f : -96f ),
				5 => Decibels( MathF.Sqrt( t ) is var level && level > 1e-05f ? 20f * MathF.Log10( level ) : -96f ),
				_ => t,
			};
			v = v < Tiny ? 0f : MathF.Min( v, 1f );
			return mirrored ? 1f - v : v;

			static float Decibels( float db ) => (db + 96f) * (1f / 96f);
		}
	}

	/// <summary>
	/// A Miles v50 play-step parameter: either a literal constant, a 16-byte uniform random range <c>[RangeMin, RangeMax]</c>,
	/// or a <see cref="MilesGraph"/> evaluated against a runtime controller (such as <c>AmmoClipPct</c>).
	/// </summary>
	public readonly record struct MilesParam( float Value, float RangeMin, float RangeMax, bool IsRange, MilesGraph Graph )
	{
		public static MilesParam Literal( float value ) => new( value, value, value, false, null );
		public static MilesParam Range( float min, float max ) => new( (min + max) * 0.5f, MathF.Min( min, max ), MathF.Max( min, max ), true, null );
		public static MilesParam FromGraph( MilesGraph graph ) => new( 0f, 0f, 0f, false, graph );

		public bool UsesController( string name ) =>
			Graph is not null && string.Equals( Graph.Controller, name, StringComparison.OrdinalIgnoreCase );

		public float Evaluate( Func<string, float> controller, float min, float max, bool randomize )
		{
			if ( Graph is not null )
			{
				var x = controller is not null ? controller( Graph.Controller ) : 0f;
				return Math.Clamp( Graph.Evaluate( x, min, max ), min, max );
			}
			if ( IsRange )
			{
				var v = randomize
					? RangeMin + (float)Random.Shared.NextDouble() * (RangeMax - RangeMin)
					: Value;
				return Math.Clamp( v, min, max );
			}
			return Math.Clamp( Value, min, max );
		}
	}

	public sealed record EventLayer(
		string[] Sources,
		bool IsTail,
		bool IsInteriorTail,
		bool IsLowAmmo,
		float Gain,
		float PitchRatio,
		float DistanceScale,
		MilesParam VolumeDb,
		MilesParam PitchSemitones,
		MilesGraph Falloff,
		float InnerRadius,
		float StartOffsetMs = 0f,
		float DelayMs = 0f,
		float FadeInMs = 0f,
		float FadeOutMs = 0f,
		bool IsOneShotSubLayer = false,
		bool IsLooping = false,
		bool IsRepeating = false,
		bool RandomStartOffset = false,
		MilesParam RepeatDelayMs = default,
		MilesParam RepeatJitterMs = default )
	{
		public static float DbToLinear( float db ) => db > -94f ? MathF.Pow( 10f, db / 20f ) : 0f;

		public float FalloffAt( float distance ) =>
			Falloff is null ? 1f : DbToLinear( Math.Clamp( Falloff.Evaluate( distance * DistanceScale, -96f, 24f ), -96f, 24f ) );

		/// <summary>Evaluates authored linear gain (<c>Gain * dB(VolumeDb)</c>) for the given magazine percentage (0..100).</summary>
		public float EvaluateLinearGain( float ammoClipPct, bool randomize )
		{
			// Controller-gated low-ammo layer (e.g. wpn_lowammo_* without an inline AmmoClipPct volume graph)
			if ( IsLowAmmo && !VolumeDb.UsesController( "AmmoClipPct" ) )
			{
				if ( ammoClipPct > 38f )
					return 0f;
				var ramp = Math.Clamp( (38f - ammoClipPct) / 38f, 0.15f, 1f );
				var baseDb = VolumeDb.Evaluate( _ => ammoClipPct, -96f, 24f, randomize );
				return MathF.Min( Gain * DbToLinear( baseDb ) * ramp, 2.5f );
			}

			// If VolumeDb is driven by a controller we don't simulate (e.g. 1PTailVolume/Reverb/CodeValue),
			// default unknown controllers to 50% mid-scale rather than 0 (-96 dB).
			float ControllerValue( string ctrl )
			{
				if ( string.Equals( ctrl, "AmmoClipPct", StringComparison.OrdinalIgnoreCase ) )
					return ammoClipPct;
				if ( string.Equals( ctrl, "1PTailVolume", StringComparison.OrdinalIgnoreCase ) )
					return 75f;
				return 0f;
			}

			var db = VolumeDb.Evaluate( ControllerValue, -96f, 24f, randomize );
			// Preserve authored relative gain while preventing extreme +13 dB raw mix bus boosts from clipping s&box's 1.0 mixer.
			var lin = Gain * DbToLinear( db );
			return float.IsFinite( lin ) && lin > 0.0005f ? lin : 0f;
		}

		/// <summary>Evaluates authored linear pitch multiplier (<c>PitchRatio * 2^(semitones/12)</c>).</summary>
		public float EvaluatePitch( float ammoClipPct, bool randomize )
		{
			float ControllerValue( string ctrl ) =>
				string.Equals( ctrl, "AmmoClipPct", StringComparison.OrdinalIgnoreCase ) ? ammoClipPct : 0f;

			var st = PitchSemitones.Evaluate( ControllerValue, -30f, 30f, randomize );
			var pitch = PitchRatio * MathF.Pow( 2f, st / 12f );
			return float.IsFinite( pitch ) ? Math.Clamp( pitch, 0.25f, 3.0f ) : 1f;
		}

		/// <summary>Computes authored max audible distance from the Miles falloff graph (where gain drops below -40 dB).</summary>
		public float ComputeReachDistance()
		{
			if ( Falloff is null || Falloff.X.Length == 0 )
				return 0f;
			var scale = DistanceScale > 0.01f ? DistanceScale : 1f;
			var maxX = Falloff.X[^1] / scale;
			var cap = Math.Clamp( maxX, 400f, 20000f );
			for ( var d = 100f; d <= cap; d += 100f )
			{
				if ( FalloffAt( d ) < 0.01f )
					return d;
			}
			return cap;
		}
	}
	private static readonly string[] Languages =
	[
		"english", "french", "german", "spanish", "italian",
		"japanese", "polish", "russian", "mandarin", "korean"
	];

	public readonly record struct SourceEntry(
		string Name, ulong StreamHeaderOffset, ulong StreamDataOffset,
		uint StreamHeaderSize, ulong SampleCount, ushort SampleRate, ushort LanguageIndex, ushort PatchIndex );

	public readonly record struct EventEntry( int DataOffset );

	private readonly BaseFileSystem _fileSystem;
	private readonly byte[] _bank;
	private readonly int _version;
	private readonly long _stringsOffset;
	private readonly long _eventDataOffset;
	private readonly long _graphDataOffset;
	private readonly long _graphDataEnd;
	private readonly string[] _sourceNames;
	private readonly Dictionary<string, SourceEntry> _sources = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, EventEntry> _events = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<(int Language, int Patch), (string Path, long DataOffset)> _streams = [];
	private readonly Dictionary<string, EventLayer[]> _layerCache = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<uint, MilesGraph> _graphCache = [];

	public int Version => _version;
	public bool HasDecodableAudio { get; }
	public IReadOnlyCollection<string> Events => _events.Keys;
	public IReadOnlyCollection<string> Sources => _sources.Keys;

	private ApexMilesBank( BaseFileSystem fileSystem, string directory, byte[] bank )
	{
		_fileSystem = fileSystem;
		_bank = bank;

		var bankMagic = bank.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian( bank ) : 0;
		if ( bank.Length < 0xA0 || (bankMagic != 0x43424E4B && bankMagic != 0x4B4E4243) ) // 'KNBC' / 'CBNK'
			throw new InvalidDataException( "Not a valid Miles CBNK audio bank." );

		_version = BinaryPrimitives.ReadInt32LittleEndian( bank.AsSpan( 4 ) );
		var buildTag = BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0x10 ) );

		long sourcesOffset, eventNamesOffset;
		int sourceCount, eventCount;

		if ( _version >= 49 )
		{
			// MilesBankHeader_v49_t (0xA0 bytes)
			eventCount = (int)BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0x1C ) );
			_eventDataOffset = BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0x2C ) );
			sourcesOffset = BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0x34 ) );
			sourceCount = (int)(BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0x38 ) )
				+ BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0x3C ) ));
			eventNamesOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x68 ) );
			_stringsOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x70 ) );
			_graphDataOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x78 ) );
			var graphSize = (long)BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0x24 ) );
			var graphEndHdr = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x80 ) );
			_graphDataEnd = graphEndHdr > _graphDataOffset && graphEndHdr <= bank.Length
				? graphEndHdr
				: Math.Min( bank.Length, _graphDataOffset + Math.Max( 0, graphSize ) );
		}
		else if ( _version >= 39 )
		{
			// MilesBankHeader_v45_t
			sourcesOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x50 ) );
			eventNamesOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x68 ) );
			_eventDataOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x70 ) );
			_stringsOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x80 ) );
			_graphDataOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian( bank.AsSpan( 0x88 ) );
			_graphDataEnd = bank.Length;
			sourceCount = (int)(BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0xA4 ) )
				+ BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0xA8 ) ));
			eventCount = (int)BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( 0xB0 ) );
		}
		else
		{
			throw new NotSupportedException( $"Unsupported Apex Miles bank version {_version}." );
		}

		// Discover companion .mstr stream files matching buildTag.
		Span<byte> hdr = stackalloc byte[20];
		foreach ( var file in fileSystem.FindFile( directory, "*.mstr" ) )
		{
			var full = $"{directory}/{file}";
			try
			{
				using var stream = fileSystem.OpenRead( full );
				if ( stream.Read( hdr ) < 20 ) continue;
				var streamMagic = BinaryPrimitives.ReadUInt32LittleEndian( hdr );
				if ( streamMagic != 0x43535452 && streamMagic != 0x52545343 ) continue; // 'RTSC' / 'CSTR'
				if ( BinaryPrimitives.ReadUInt16LittleEndian( hdr[4..] ) != 2 ) continue;
				var langIdx = BinaryPrimitives.ReadUInt16LittleEndian( hdr[6..] );
				var dataOfs = BinaryPrimitives.ReadUInt32LittleEndian( hdr[8..] );
				var patchIdx = BinaryPrimitives.ReadInt32LittleEndian( hdr[12..] );
				var streamTag = BinaryPrimitives.ReadUInt32LittleEndian( hdr[16..] );
				if ( streamTag != buildTag ) continue;
				_streams[(langIdx == 0xFFFF ? -1 : langIdx, patchIdx)] = (full, dataOfs);
			}
			catch ( IOException ) { }
		}

		// Parse source entries (English + unlocalized only).
		var stride = _version >= 48 ? 80 : 72;
		_sourceNames = new string[Math.Max( 0, sourceCount )];
		for ( var i = 0; i < sourceCount; i++ )
		{
			var ofs = (int)sourcesOffset + i * stride;
			if ( ofs < 0 || ofs + stride > bank.Length ) break;
			var s = bank.AsSpan( ofs, stride );

			ulong nameOfs, sampleCount, hdrOfs, dataOfs;
			ushort langIdx, patchIdx, sampleRate;
			uint hdrSize;

			if ( _version >= 48 )
			{
				nameOfs = BinaryPrimitives.ReadUInt64LittleEndian( s );
				langIdx = BinaryPrimitives.ReadUInt16LittleEndian( s[8..] );
				patchIdx = BinaryPrimitives.ReadUInt16LittleEndian( s[10..] );
				sampleRate = BinaryPrimitives.ReadUInt16LittleEndian( s[16..] );
				hdrSize = BinaryPrimitives.ReadUInt32LittleEndian( s[36..] );
				sampleCount = BinaryPrimitives.ReadUInt64LittleEndian( s[40..] );
				hdrOfs = BinaryPrimitives.ReadUInt64LittleEndian( s[48..] );
				dataOfs = BinaryPrimitives.ReadUInt64LittleEndian( s[56..] );
			}
			else
			{
				nameOfs = BinaryPrimitives.ReadUInt32LittleEndian( s );
				langIdx = BinaryPrimitives.ReadUInt16LittleEndian( s[4..] );
				patchIdx = BinaryPrimitives.ReadUInt16LittleEndian( s[6..] );
				sampleRate = BinaryPrimitives.ReadUInt16LittleEndian( s[12..] );
				hdrSize = BinaryPrimitives.ReadUInt32LittleEndian( s[32..] );
				sampleCount = BinaryPrimitives.ReadUInt32LittleEndian( s[36..] );
				hdrOfs = BinaryPrimitives.ReadUInt64LittleEndian( s[40..] );
				dataOfs = BinaryPrimitives.ReadUInt64LittleEndian( s[48..] );
			}

			var name = ReadString( (long)nameOfs );
			_sourceNames[i] = name;

			// Keep unlocalized (0xFFFF) and English (0) sources that exist in our discovered streams.
			if ( langIdx != 0xFFFF && langIdx != 0 ) continue;
			var streamKey = (langIdx == 0xFFFF ? -1 : (int)langIdx, (int)patchIdx);
			if ( !_streams.ContainsKey( streamKey ) ) continue;

			if ( !string.IsNullOrEmpty( name ) )
				_sources.TryAdd( name, new SourceEntry( name, hdrOfs, dataOfs, hdrSize, sampleCount, sampleRate, langIdx, patchIdx ) );
		}

		// Parse event index table (EventName_s = { u32 nameOffset, u32 dataOffset }).
		if ( eventNamesOffset > 0 && _eventDataOffset > 0 )
		{
			for ( var i = 0; i < eventCount; i++ )
			{
				var ofs = (int)eventNamesOffset + i * 8;
				if ( ofs < 0 || ofs + 8 > bank.Length ) break;
				var nameOfs = BinaryPrimitives.ReadUInt32LittleEndian( bank.AsSpan( ofs ) );
				var dataOfs = BinaryPrimitives.ReadInt32LittleEndian( bank.AsSpan( ofs + 4 ) );
				var name = ReadString( nameOfs );
				if ( !string.IsNullOrEmpty( name ) )
					_events.TryAdd( name, new EventEntry( dataOfs ) );
			}
		}
		HasDecodableAudio = DetectDecodableAudio();
	}

	private bool DetectDecodableAudio()
	{
		var checkedCount = 0;
		Span<byte> magicBuf = stackalloc byte[4];
		foreach ( var src in _sources.Values )
		{
			if ( src.StreamHeaderSize < 4 ) continue;
			var key = (src.LanguageIndex == 0xFFFF ? -1 : (int)src.LanguageIndex, (int)src.PatchIndex);
			if ( !_streams.TryGetValue( key, out var mstr ) ) continue;
			try
			{
				using var s = _fileSystem.OpenRead( mstr.Path );
				if ( (long)src.StreamHeaderOffset + 4 > s.Length ) continue;
				s.Position = (long)src.StreamHeaderOffset;
				s.ReadExactly( magicBuf );
				var magic = BinaryPrimitives.ReadUInt32LittleEndian( magicBuf );
				if ( magic == 0x42434631 || magic == 0x31464342 || magic == 0x52414441 || magic == 0x41444152 )
					return true;
				if ( ++checkedCount >= 8 )
					return false;
			}
			catch ( IOException ) { }
		}
		return false;
	}

	public static ApexMilesBank Open( BaseFileSystem fileSystem, string directory = "audio/ship" )
	{
		var bankPath = $"{directory}/general.mbnk";
		if ( !fileSystem.FileExists( bankPath ) )
			return null;

		try
		{
			using var stream = fileSystem.OpenRead( bankPath );
			var bytes = new byte[stream.Length];
			stream.ReadExactly( bytes );
			var bank = new ApexMilesBank( fileSystem, directory, bytes );
			if ( !bank.HasDecodableAudio )
			{
				Log.Warning( $"Apex Legends: Miles bank v{bank.Version} ({bank.Sources.Count} sources, {bank.Events.Count} events) has no decodable audio streams." );
				return null;
			}
			Log.Info( $"Apex Legends: loaded Miles bank v{bank.Version} ({bank.Sources.Count} sources, {bank.Events.Count} events)" );
			return bank;
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"Apex Legends: Miles bank was not loaded: {e.Message}" );
			return null;
		}
	}

	private string ReadString( long offset )
	{
		var pos = _stringsOffset + offset;
		if ( pos < 0 || pos >= _bank.Length )
			return "";
		var span = _bank.AsSpan( (int)pos );
		var end = span.IndexOf( (byte)0 );
		return Encoding.UTF8.GetString( end < 0 ? span : span[..end] );
	}

	/// <summary>Returns true if the bank contains a Miles event with the given name.</summary>
	public bool HasEvent( string eventName ) => !string.IsNullOrEmpty( eventName ) && _events.ContainsKey( NormalizeEventName( eventName ) );

	/// <summary>Strips leading Miles bank prefixes such as <c>/general/</c> from sub-event names.</summary>
	private static string NormalizeEventName( string name )
	{
		if ( string.IsNullOrEmpty( name ) )
			return name;
		if ( name[0] == '/' )
		{
			var slash = name.IndexOf( '/', 1 );
			if ( slash > 0 && slash + 1 < name.Length )
				return name[(slash + 1)..];
		}
		return name;
	}

	private MilesGraph ReadGraph( uint gid )
	{
		var graphLen = _graphDataEnd - _graphDataOffset;
		if ( gid == uint.MaxValue || gid >= (ulong)graphLen )
			return null;

		lock ( _graphCache )
		{
			if ( _graphCache.TryGetValue( gid, out var cached ) )
				return cached;

			var at = _graphDataOffset + gid;
			if ( at < _graphDataOffset || at + 8 > _graphDataEnd )
				return _graphCache[gid] = null;

			var n = _bank[at];
			if ( n == 0 || n > 64 || at + 8 + n * 24 > _graphDataEnd )
				return _graphCache[gid] = null;

			var ctrlOfs = BinaryPrimitives.ReadUInt32LittleEndian( _bank.AsSpan( (int)at + 4 ) );
			var ctrlName = ctrlOfs == 0 || ctrlOfs == uint.MaxValue ? "" : ReadString( ctrlOfs );

			var xs = new float[n];
			for ( var i = 0; i < n; i++ )
			{
				var x = BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( (int)(at + 8 + i * 4) ) );
				xs[i] = float.IsFinite( x ) ? x : 0f;
			}

			var segBase = at + 8 + n * 4;
			var segs = new (float Start, float End, float A, float B, byte Shape, byte Before, byte After)[n];
			for ( var i = 0; i < n; i++ )
			{
				var so = (int)(segBase + i * 20);
				var st = BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( so ) );
				var en = BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( so + 4 ) );
				var a = BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( so + 8 ) );
				var b = BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( so + 12 ) );
				segs[i] = (
					float.IsFinite( st ) ? st : 0f,
					float.IsFinite( en ) ? en : 0f,
					float.IsFinite( a ) ? a : 0f,
					float.IsFinite( b ) ? b : 0f,
					_bank[so + 16], _bank[so + 17], _bank[so + 18] );
			}

			return _graphCache[gid] = new MilesGraph { Controller = ctrlName, X = xs, Segments = segs };
		}
	}

	/// <summary>
	/// Decodes a Miles v50 play-step scalar/range/graph field (<c>+0x3C</c> pitch semitones or <c>+0x40</c> volume dB):
	/// IEEE-754 normal floats are literals, whereas small positive aligned offsets into <c>_graphDataOffset</c>
	/// reference either a 16-byte uniform random range (<c>b[0]==0 &amp;&amp; u16(2)==1</c>) or a full <see cref="MilesGraph"/>.
	/// </summary>
	private MilesParam ReadParam( uint rawBits )
	{
		if ( rawBits == 0 || rawBits == uint.MaxValue )
			return MilesParam.Literal( 0f );

		var graphLen = _graphDataEnd - _graphDataOffset;
		if ( (rawBits & 0x7F800000u) == 0 && (rawBits & 3u) == 0 && rawBits < (ulong)graphLen )
		{
			var at = _graphDataOffset + rawBits;
			if ( at + 16 <= _graphDataEnd )
			{
				var n = _bank[at];
				var kind = BinaryPrimitives.ReadUInt16LittleEndian( _bank.AsSpan( (int)at + 2 ) );
				if ( n == 0 && kind == 1 )
				{
					var rMin = BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( (int)at + 8 ) );
					var rMax = BinaryPrimitives.ReadSingleLittleEndian( _bank.AsSpan( (int)at + 12 ) );
					if ( float.IsFinite( rMin ) && float.IsFinite( rMax ) )
						return MilesParam.Range( rMin, rMax );
				}
				else if ( n > 0 && ReadGraph( rawBits ) is { } graph )
				{
					return MilesParam.FromGraph( graph );
				}
			}
		}

		var f = BitConverter.Int32BitsToSingle( unchecked((int)rawBits) );
		return MilesParam.Literal( float.IsFinite( f ) ? f : 0f );
	}

	/// <summary>Resolves an event into its simultaneous audio layers (each with authored Miles v50 gain, pitch, distance, and variants).</summary>
	public EventLayer[] GetEventLayers( string eventName )
	{
		if ( string.IsNullOrEmpty( eventName ) )
			return [];
		var norm = NormalizeEventName( eventName );
		lock ( _layerCache )
		{
			if ( _layerCache.TryGetValue( norm, out var cached ) )
				return cached;
		}

		var layers = new List<EventLayer>();
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		CollectEventLayers( norm, layers, visited, isEnvSubEvent: false, depth: 0 );
		var result = layers.ToArray();
		lock ( _layerCache )
		{
			_layerCache[norm] = result;
		}
		return result;
	}

	private void CollectEventLayers( string eventName, List<EventLayer> layers, HashSet<string> visited, bool isEnvSubEvent, int depth )
	{
		var norm = NormalizeEventName( eventName );
		if ( depth > 6 || string.IsNullOrEmpty( norm ) || !visited.Add( norm ) || !_events.TryGetValue( norm, out var evt ) )
			return;

		var pos = (int)_eventDataOffset + evt.DataOffset;
		if ( pos < 0 || pos + 4 > _bank.Length )
			return;

		var dcmpSize = BinaryPrimitives.ReadUInt16LittleEndian( _bank.AsSpan( pos ) );
		var cmpSize = BinaryPrimitives.ReadUInt16LittleEndian( _bank.AsSpan( pos + 2 ) );
		if ( dcmpSize == 0 || pos + 4 + cmpSize > _bank.Length )
			return;

		var actions = cmpSize == dcmpSize
			? _bank.AsSpan( pos + 4, dcmpSize ).ToArray()
			: LzbSimpleDecode( _bank.AsSpan( pos + 4, cmpSize ), dcmpSize );

		var seenCoreSignatures = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var cursor = 0;
		while ( cursor + 4 <= actions.Length )
		{
			var headerByte = actions[cursor];
			var actionType = headerByte & 0x0F;
			var isLast = (headerByte & 0x10) != 0;
			var sizeDwords = BinaryPrimitives.ReadUInt16LittleEndian( actions.AsSpan( cursor + 2 ) );
			var sizeBytes = sizeDwords * 4;
			if ( sizeBytes < 4 || cursor + sizeBytes > actions.Length )
				break;

			if ( actionType == 0 && sizeBytes >= 0x80 )
			{
				var selectorDwordOfs = BinaryPrimitives.ReadUInt16LittleEndian( actions.AsSpan( cursor + 0x7A ) );
				if ( selectorDwordOfs > 0 )
				{
					// Parse Miles v50 extended playback block (tag 0x1BF5 or 0x1E59 at dword offset +0x76):
					// +0x04 simultaneous/playlist track count, +0x08 flags (bit 0x2 = loop/repeat, bit 0x20000 = start offset,
					// bit 0x40000 = random start offset), +0x18 start offset ms, +0x34 fade-in ms, +0x38 repeat interval ms,
					// +0x3C delay / repeat jitter ms, +0x40 repeat-delay mode, +0x70 fade-out ms.
					var playlistCount = 1;
					var startOffsetMs = 0f;
					var fadeInMs = 0f;
					var delayMs = 0f;
					var fadeOutMs = 0f;
					var isLooping = false;
					var isRepeating = false;
					var randomStartOffset = false;
					var repeatDelayParam = default( MilesParam );
					var repeatJitterParam = default( MilesParam );
					var extDwordOfs = BinaryPrimitives.ReadUInt16LittleEndian( actions.AsSpan( cursor + 0x76 ) );
					var extPos = cursor + extDwordOfs * 4;
					if ( extDwordOfs > 0 && extPos + 0x48 <= cursor + sizeBytes
						&& BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos ) ) is (0x1BF5u or 0x1E59u) )
					{
						var rawCount = BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos + 0x04 ) );
						if ( rawCount >= 1 && rawCount <= 16 )
							playlistCount = (int)rawCount;
						var extFlags = BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos + 0x08 ) );
						var loopBit = (extFlags & 0x2u) != 0;
						randomStartOffset = (extFlags & 0x40000u) != 0;
						if ( (extFlags & 0x20000u) != 0 )
						{
							var rawOff = BinaryPrimitives.ReadSingleLittleEndian( actions.AsSpan( extPos + 0x18 ) );
							if ( float.IsFinite( rawOff ) && rawOff > 0.5f && rawOff < 60000f )
								startOffsetMs = rawOff;
						}
						var fadeInParam = ReadParam( BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos + 0x34 ) ) );
						if ( fadeInParam.Value > 0.5f && fadeInParam.Value < 15000f )
							fadeInMs = fadeInParam.Value;
						repeatDelayParam = ReadParam( BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos + 0x38 ) ) );
						repeatJitterParam = ReadParam( BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos + 0x3C ) ) );
						var repeatMode = BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos + 0x40 ) );
						isRepeating = loopBit && repeatMode != 0;
						isLooping = loopBit && !isRepeating;
						if ( !loopBit && repeatJitterParam.Value > 0.5f && repeatJitterParam.Value < 10000f )
							delayMs = repeatJitterParam.Value;
						if ( extPos + 0x74 <= cursor + sizeBytes )
						{
							var fadeOutParam = ReadParam( BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( extPos + 0x70 ) ) );
							if ( fadeOutParam.Value > 0.5f && fadeOutParam.Value < 15000f )
								fadeOutMs = fadeOutParam.Value;
						}
					}

					// Read authored Miles v50 StartSound parameters:
					// +0x10 gain (linear), +0x14 pitch ratio, +0x18 distance scale, +0x20 distance falloff graph,
					// +0x3C pitch semitones (float/range/graph), +0x40 volume dB (float/range/graph), +0x48 inner radius.
					var gain = BinaryPrimitives.ReadSingleLittleEndian( actions.AsSpan( cursor + 0x10 ) );
					if ( !float.IsFinite( gain ) || gain <= 0f ) gain = 1f;
					var pitchRatio = BinaryPrimitives.ReadSingleLittleEndian( actions.AsSpan( cursor + 0x14 ) );
					if ( !float.IsFinite( pitchRatio ) || pitchRatio <= 0f ) pitchRatio = 1f;
					var distScale = BinaryPrimitives.ReadSingleLittleEndian( actions.AsSpan( cursor + 0x18 ) );
					if ( !float.IsFinite( distScale ) || distScale <= 0f ) distScale = 1f;
					var falloffId = BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( cursor + 0x20 ) );
					var falloff = ReadGraph( falloffId );
					var pitchParam = ReadParam( BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( cursor + 0x3C ) ) );
					var volParam = ReadParam( BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( cursor + 0x40 ) ) );
					var innerRadius = BinaryPrimitives.ReadSingleLittleEndian( actions.AsSpan( cursor + 0x48 ) );
					if ( !float.IsFinite( innerRadius ) || innerRadius < 0f ) innerRadius = 0f;

					var selPos = cursor + selectorDwordOfs * 4;
					for ( var seg = 0; seg < playlistCount && selPos + 8 <= cursor + sizeBytes; seg++ )
					{
						var layerSources = new List<string>();
						var nextPos = CollectSelectorTree( actions, selPos, cursor + sizeBytes, layerSources, 0 );
						if ( layerSources.Count > 0 )
						{
							var distinct = layerSources.Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();

							var isTail = isEnvSubEvent || distinct.All( s =>
								s.Contains( "tail", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "GenericTail", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "IntSm", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "IntMed", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "IntLg", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "_interior", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "_exterior", StringComparison.OrdinalIgnoreCase ) );

							var isInteriorTail = isTail && (
								norm.Contains( "AllInts", StringComparison.OrdinalIgnoreCase ) ||
								norm.Contains( "_int", StringComparison.OrdinalIgnoreCase ) ||
								distinct.All( s =>
									s.Contains( "IntSm", StringComparison.OrdinalIgnoreCase ) ||
									s.Contains( "IntMed", StringComparison.OrdinalIgnoreCase ) ||
									s.Contains( "IntLg", StringComparison.OrdinalIgnoreCase ) ||
									s.Contains( "interior", StringComparison.OrdinalIgnoreCase ) ) );

							var isLowAmmo = volParam.UsesController( "AmmoClipPct" )
								|| distinct.All( s => s.Contains( "lowammo", StringComparison.OrdinalIgnoreCase ) );

							var isOneShotSubLayer = playlistCount > 1 && distinct.All( s =>
								s.Contains( "_Trigger", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "_Startup", StringComparison.OrdinalIgnoreCase ) ||
								s.Contains( "FirstShot", StringComparison.OrdinalIgnoreCase ) );

							// Deduplicate identical environment/distance-band clones of the exact same source set inside one event
							// (e.g. weapon_3030_fire_1p contains multiple reverb-zone gated copies of Shot_Boom_Heavy/Big).
							var sig = $"{isTail}|{isInteriorTail}|{isLowAmmo}|{(int)startOffsetMs}|{distinct[0]}|{distinct.Length}";
							if ( isTail || seenCoreSignatures.Add( sig ) )
							{
								layers.Add( new EventLayer(
									distinct, isTail, isInteriorTail, isLowAmmo,
									gain, pitchRatio, distScale, volParam, pitchParam, falloff, innerRadius,
									startOffsetMs, delayMs, fadeInMs, fadeOutMs, isOneShotSubLayer,
									isLooping, isRepeating, randomStartOffset, repeatDelayParam, repeatJitterParam ) );
							}
						}
						if ( nextPos <= selPos )
							break;
						selPos = nextPos;
					}
				}
			}
			else if ( actionType == 8 && sizeBytes >= 16 )
			{
				var count = BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( cursor + 4 ) );
				for ( var i = 0; i < count && cursor + 12 + (i + 1) * 4 <= cursor + sizeBytes; i++ )
				{
					var rawSub = ReadString( BinaryPrimitives.ReadUInt32LittleEndian( actions.AsSpan( cursor + 12 + i * 4 ) ) );
					var subName = NormalizeEventName( rawSub );
					if ( !string.IsNullOrEmpty( subName ) && !subName.Equals( norm, StringComparison.OrdinalIgnoreCase ) )
					{
						var subIsEnv = isEnvSubEvent
							|| subName.EndsWith( "_AllExts", StringComparison.OrdinalIgnoreCase )
							|| subName.EndsWith( "_AllInts", StringComparison.OrdinalIgnoreCase )
							|| subName.EndsWith( "_env", StringComparison.OrdinalIgnoreCase );
						CollectEventLayers( subName, layers, visited, subIsEnv, depth + 1 );
					}
				}
			}

			cursor += sizeBytes;
			if ( isLast )
				break;
		}
	}

	/// <summary>Resolves all audio source names referenced by a Miles event (decompressing LZB event actions).</summary>
	public string[] GetEventSources( string eventName ) =>
		GetEventLayers( eventName ).SelectMany( l => l.Sources ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();

	private int CollectSelectorTree( byte[] data, int pos, int actionEnd, List<string> output, int depth )
	{
		if ( depth > 12 || pos < 0 || pos + 8 > actionEnd || actionEnd > data.Length )
			return pos;

		var type = data[pos] & 0x07;
		var childCount = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( pos + 2 ) );
		var sourceIdx = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( pos + 4 ) );

		if ( type == 0 )
		{
			if ( sourceIdx >= 0 && sourceIdx < _sourceNames.Length && !string.IsNullOrEmpty( _sourceNames[sourceIdx] ) )
				output.Add( _sourceNames[sourceIdx] );
			return pos + 8;
		}

		// Miles v50 selector child offsets are in dwords relative to the current selector node (strictly forward).
		var maxEnd = pos + 0x0C + ((childCount * 2 + 3) & ~3);
		var maxChildren = Math.Min( (int)childCount, Math.Max( 0, (actionEnd - (pos + 0x0C)) / 2 ) );
		for ( var i = 0; i < maxChildren; i++ )
		{
			var childDwordOfs = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( pos + 0x0C + i * 2 ) );
			var childPos = pos + childDwordOfs * 4;
			if ( childPos > pos && childPos + 8 <= actionEnd )
			{
				var childEnd = CollectSelectorTree( data, childPos, actionEnd, output, depth + 1 );
				if ( childEnd > maxEnd )
					maxEnd = childEnd;
			}
		}
		return maxEnd;
	}

	/// <summary>
	/// Decodes a source's audio stream into 16-bit PCM. Supports Bink Audio (1FCB) natively;
	/// Season 24+ RAD Audio (RADA) streams return null because RADA has no pure-managed open specification.
	/// </summary>
	public BinkAudio.Pcm? DecodeSource( string sourceName )
	{
		if ( !_sources.TryGetValue( sourceName, out var src ) )
			return null;
		var streamKey = (src.LanguageIndex == 0xFFFF ? -1 : (int)src.LanguageIndex, (int)src.PatchIndex);
		if ( !_streams.TryGetValue( streamKey, out var mstr ) )
			return null;

		try
		{
			using var s = _fileSystem.OpenRead( mstr.Path );
			if ( (long)src.StreamHeaderOffset + src.StreamHeaderSize > s.Length )
				return null;

			s.Position = (long)src.StreamHeaderOffset;
			var header = new byte[src.StreamHeaderSize];
			s.ReadExactly( header );
			if ( header.Length < 4 )
				return null;

			var magic = BinaryPrimitives.ReadUInt32LittleEndian( header );
			if ( magic == 0x42434631 || magic == 0x31464342 ) // '1FCB' / 'BCF1' (Bink Audio)
			{
				// Combine preloaded header + remaining streamed bytes if needed.
				var totalSize = header.Length >= 0x1C
					? BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 0x18 ) )
					: header.Length;
				if ( totalSize <= header.Length )
					return BinkAudio.Decode( header );

				var full = new byte[totalSize];
				header.CopyTo( full, 0 );
				var rem = totalSize - header.Length;
				s.Position = mstr.DataOffset + (long)src.StreamDataOffset;
				if ( s.Position + rem <= s.Length )
					s.ReadExactly( full.AsSpan( header.Length, rem ) );
				return BinkAudio.Decode( full );
			}

			if ( magic == 0x41444152 || magic == 0x52414441 ) // 'RADA' / 'ADAR' (RAD Audio)
			{
				var totalSize = RadAudio.GetFileSize( header );
				if ( totalSize <= 0 || totalSize > 64 * 1024 * 1024 )
					return null;
				if ( totalSize <= header.Length )
					return RadAudio.Decode( header );

				var full = new byte[totalSize];
				header.CopyTo( full, 0 );
				var rem = (int)(totalSize - header.Length);
				s.Position = mstr.DataOffset + (long)src.StreamDataOffset;
				if ( s.Position + rem > s.Length )
					return null;
				s.ReadExactly( full.AsSpan( header.Length, rem ) );
				return RadAudio.Decode( full );
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException )
		{
			Log.Trace( $"Apex Legends: failed decoding audio source '{sourceName}': {e.Message}" );
		}

		return null;
	}

	/// <summary>Pure-C# decoder for RAD LZB-Simple compressed Miles event action playlists.</summary>
	internal static byte[] LzbSimpleDecode( ReadOnlySpan<byte> comp, int rawLen )
	{
		var raw = new byte[rawLen];
		if ( comp.Length >= rawLen )
		{
			comp[..rawLen].CopyTo( raw );
			return raw;
		}

		var cp = 0;
		var rp = 0;

		static int AddExcess( ReadOnlySpan<byte> src, ref int pos, int val )
		{
			var b = (int)src[pos++];
			if ( b < 192 ) return val + b;
			val += 192 + (b - 192);
			b = src[pos++];
			val += b << 6;
			if ( b >= 128 )
			{
				b = src[pos++];
				val += b << 13;
				if ( b >= 128 )
				{
					b = src[pos++];
					val += b << 20;
					if ( b >= 128 )
					{
						b = src[pos++];
						val += b << 27;
					}
				}
			}
			return val;
		}

		while ( rp < rawLen && cp < comp.Length )
		{
			var control = comp[cp++];
			var lrl = control & 0x0F;
			var mlControl = control >> 4;

			if ( lrl == 15 )
			{
				lrl = AddExcess( comp, ref cp, lrl );
			}
			else if ( lrl == 9 && rp + lrl >= rawLen )
			{
				lrl = rawLen - rp;
			}

			if ( lrl > 0 )
			{
				var toCopy = Math.Min( lrl, Math.Min( rawLen - rp, comp.Length - cp ) );
				comp.Slice( cp, toCopy ).CopyTo( raw.AsSpan( rp, toCopy ) );
				cp += toCopy;
				rp += toCopy;
			}

			if ( rp >= rawLen || cp >= comp.Length )
				break;

			int ml = mlControl + 4;
			int off;

			if ( mlControl < 15 )
			{
				if ( cp + 2 > comp.Length ) break;
				off = BinaryPrimitives.ReadUInt16LittleEndian( comp[cp..] );
				cp += 2;
			}
			else
			{
				var excessByte = comp[cp++];
				var excessLow = excessByte & 127;
				if ( (excessByte & 128) != 0 )
				{
					mlControl = excessLow >> 3;
					ml = mlControl + 4;
					if ( mlControl == 15 )
						ml = AddExcess( comp, ref cp, ml );
					off = excessByte & 7;
				}
				else
				{
					if ( cp + 2 > comp.Length ) break;
					off = BinaryPrimitives.ReadUInt16LittleEndian( comp[cp..] );
					cp += 2;
					ml += excessLow;
					if ( excessLow == 127 )
						ml = AddExcess( comp, ref cp, ml );
				}
			}

			if ( off <= 0 || off > rp )
				break;

			var copyLen = Math.Min( ml, rawLen - rp );
			for ( var i = 0; i < copyLen; i++ )
				raw[rp + i] = raw[rp + i - off];
			rp += copyLen;
		}

		return raw;
	}
}
