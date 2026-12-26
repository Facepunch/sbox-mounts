using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BlackOps2.Formats;

/// <summary>A sound the game plays by name, with the variants it picks from.</summary>
public sealed class ZoneSound
{
	public string Name;
	public ZoneSoundVariant[] Variants = [];
}

/// <param name="File">Where the recording was on the makers' disk. Only its hash is in the banks.</param>
public readonly record struct ZoneSoundVariant( uint Id, string File, float MinVolume, float MaxVolume, float MinPitch, float MaxPitch, int MinDistance, int MaxDistance, bool Looping, int Group, int Curve )
{
	/// <summary>Another sound to play along with it, such as the deep part of a gunshot.</summary>
	public string Layer { get; init; }
}

/// <summary>A part of the mix, such as footsteps, with its own volume on top of each sound's.</summary>
public readonly record struct ZoneSoundGroup( string Name, string Parent, float Volume );

/// <summary>How a sound fades from its smallest (0) to its largest distance (1).</summary>
public readonly record struct ZoneSoundCurve( string Name, (float X, float Y)[] Points );

/// <summary>A file with recordings: .sabl for short ones as plain samples, .sabs for long ones as FLAC.</summary>
public sealed class SoundBank
{
	const int EntrySize = 20;
	static readonly int[] Rates = [8000, 12000, 16000, 24000, 32000, 44100, 48000, 96000, 192000];

	readonly record struct Entry( uint Offset, int Size, byte Rate, byte Channels, byte Format );

	readonly Func<Stream> _open;
	readonly Dictionary<uint, Entry> _entries = [];

	public IEnumerable<uint> Ids => _entries.Keys;
	public bool Contains( uint id ) => _entries.ContainsKey( id );

	public SoundBank( Func<Stream> open )
	{
		_open = open;
		using var file = new BinaryReader( open() );
		if ( file.ReadUInt32() != 0x23585532 || file.ReadUInt32() != 14 || file.ReadInt32() != EntrySize ) throw new InvalidDataException( "Not a sound bank" );
		file.BaseStream.Position = 20;
		int count = file.ReadInt32();
		file.BaseStream.Position = 40;
		file.BaseStream.Position = file.ReadInt64();
		var table = file.ReadBytes( count * EntrySize );
		for ( int i = 0; i + EntrySize <= table.Length; i += EntrySize )
			_entries[BitConverter.ToUInt32( table, i )] = new( BitConverter.ToUInt32( table, i + 8 ), BitConverter.ToInt32( table, i + 4 ), table[i + 16], table[i + 17], table[i + 19] );
	}

	/// <summary>The recording as it's stored, and whether that is FLAC.</summary>
	public (byte[] Data, bool Flac) ReadRaw( uint id )
	{
		var entry = _entries[id];
		using var file = _open();
		file.Position = entry.Offset;
		var data = new byte[entry.Size];
		file.ReadExactly( data );
		return (data, entry.Format == 8);
	}

	public PcmSound Read( uint id )
	{
		var entry = _entries[id];
		if ( entry.Format is not (0 or 8) || entry.Channels == 0 || entry.Rate >= Rates.Length ) throw new InvalidDataException( $"Unknown sound format {entry.Format}" );
		var (data, flac) = ReadRaw( id );
		return flac ? FlacDecoder.Decode( data ) : new( Rates[entry.Rate], entry.Channels, data );
	}

	const int AliasSize = 96, ListSize = 20, GroupSize = 80, CurveSize = 100;

	/// <summary>Read the mix that all sounds share.</summary>
	internal static (ZoneSoundGroup[], ZoneSoundCurve[]) ReadMix( Zone zone, ZonePtr at )
	{
		var groups = zone.Pointer( at.At( 8 ) ) is { } g ? Enumerable.Range( 0, (int)zone.U32( at.At( 4 ) ) ).Select( i => g.At( i * GroupSize ) )
			.Select( x => new ZoneSoundGroup( Text( zone, x ), Text( zone, x.At( 32 ) ), zone.U16( x.At( 76 ) ) / 65535f ) ).ToArray() : [];
		var curves = zone.Pointer( at.At( 16 ) ) is { } c ? Enumerable.Range( 0, (int)zone.U32( at.At( 12 ) ) ).Select( i => c.At( i * CurveSize ) )
			.Select( x => new ZoneSoundCurve( Text( zone, x ), ReadPoints( zone, x.At( 36 ) ) ) ).ToArray() : [];
		return (groups, curves);
	}

	static string Text( Zone zone, ZonePtr at )
	{
		var data = zone.Bytes( at, 32 );
		int end = data.IndexOf( (byte)0 );
		return System.Text.Encoding.Latin1.GetString( end < 0 ? data : data[..end] );
	}

	static (float, float)[] ReadPoints( Zone zone, ZonePtr at )
	{
		var points = new List<(float X, float Y)>();
		for ( int i = 0; i < 8; i++ )
		{
			float x = zone.F32( at.At( i * 8 ) ), y = zone.F32( at.At( i * 8 + 4 ) );
			// Unused points at the end start over
			if ( points.Count > 0 && x < points[^1].X ) break;
			points.Add( (x, y) );
		}
		return points.ToArray();
	}

	/// <summary>Read a zone's list of sound names.</summary>
	internal static IEnumerable<ZoneSound> ReadNames( Zone zone, ZonePtr at )
	{
		if ( zone.Pointer( at.At( 8 ) ) is not { } lists ) yield break;
		int count = (int)zone.U32( at.At( 4 ) );
		for ( int i = 0; i < count; i++ )
		{
			var list = lists.At( i * ListSize );
			if ( zone.Pointer( list.At( 8 ) ) is not { } variants ) continue;
			yield return new()
			{
				Name = zone.String( list ),
				Variants = Enumerable.Range( 0, (int)zone.U32( list.At( 12 ) ) ).Select( v => ReadVariant( zone, variants.At( v * AliasSize ) ) ).ToArray()
			};
		}
	}

	static ZoneSoundVariant ReadVariant( Zone zone, ZonePtr at ) => new( zone.U32( at.At( 16 ) ), zone.String( at.At( 20 ) ),
		zone.U16( at.At( 60 ) ) / 65535f, zone.U16( at.At( 62 ) ) / 65535f, zone.U16( at.At( 64 ) ) / 32767f, zone.U16( at.At( 66 ) ) / 32767f,
		zone.U16( at.At( 68 ) ), zone.U16( at.At( 70 ) ), (zone.U32( at.At( 24 ) ) & 1) != 0,
		(int)(zone.U32( at.At( 24 ) ) >> 17 & 31), (int)(zone.U32( at.At( 28 ) ) >> 2 & 63) )
	{ Layer = zone.String( at.At( 12 ) ) };
}
