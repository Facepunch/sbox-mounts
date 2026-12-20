using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>
/// A light from a stage's .lt2 (MGS2 space, mm; colour 0–255). A point light fades from full at <see cref="Inner"/>
/// to nothing at <see cref="Outer"/>; a spot light shines along <see cref="Direction"/> up to <see cref="Outer"/>,
/// full inside the cone whose half-angle cosine is <see cref="ConeInnerCos"/>, fading out to <see cref="ConeOuterCos"/>.
/// </summary>
public readonly record struct Lt2Light( Vector3 Position, (int R, int G, int B) Color, float Inner, float Outer, int Flags,
	bool IsSpot = false, Vector3 Direction = default, float ConeInnerCos = 0, float ConeOuterCos = 0 );

/// <summary>A stage's lighting: one directional light, an ambient colour and its local lights.</summary>
public sealed record Lt2Lighting( Vector3 SunDirection, (int R, int G, int B) Sun, (int R, int G, int B) Ambient, IReadOnlyList<Lt2Light> Lights );

/// <summary>
/// Reads a stage light file (assets/lt2/&lt;locale&gt;/&lt;stage&gt;.lt2). Layout: docs/formats/lt2.md. Lights are listed
/// per zone, so most appear several times; each is returned once. Null on data too short for the header.
/// </summary>
public static class Lt2Reader
{
	const int ZonesAt = 0x20, ZoneSize = 0x30, PointSize = 32, SpotSize = 80;

	public static Lt2Lighting? Read( ReadOnlySpan<byte> d )
	{
		if ( d.Length < ZonesAt ) return null;
		var lights = new List<Lt2Light>();
		var seen = new HashSet<Lt2Light>();
		uint zones = BinaryPrimitives.ReadUInt32LittleEndian( d[0x18..] );
		for ( long z = 0; z < zones; z++ )
		{
			long at = ZonesAt + z * ZoneSize;
			if ( at + ZoneSize > d.Length ) break;
			var zone = d.Slice( (int)at, ZoneSize );
			uint count = BinaryPrimitives.ReadUInt32LittleEndian( zone[32..] );
			uint type = BinaryPrimitives.ReadUInt32LittleEndian( zone[36..] );
			uint off = BinaryPrimitives.ReadUInt32LittleEndian( zone[40..] );
			int size = type switch { 1 => PointSize, 2 => SpotSize, _ => 0 };   // 16: boxes with no colour; 4: rare, unknown
			if ( size == 0 || (long)off + (long)count * size > d.Length ) continue;
			for ( int i = 0; i < count; i++ )
			{
				var e = d.Slice( (int)off + i * size, size );
				Lt2Light l = type == 1
					? new( V( e, 0 ), Rgb( e, 16 ), F( e, 20 ), F( e, 24 ), (int)BinaryPrimitives.ReadUInt32LittleEndian( e[28..] ) )
					: new( V( e, 32 ), Rgb( e, 64 ), 0, F( e, 60 ), (int)BinaryPrimitives.ReadUInt32LittleEndian( e[76..] ), true, V( e, 48 ), F( e, 68 ), F( e, 72 ) );
				if ( Sane( l ) && seen.Add( l ) ) lights.Add( l );
			}
		}
		return new Lt2Lighting( V( d, 0 ), Rgb( d, 0x10 ), Rgb( d, 0x14 ), lights );
	}

	static bool Sane( Lt2Light l ) =>
		float.IsFinite( l.Position.X ) && float.IsFinite( l.Position.Y ) && float.IsFinite( l.Position.Z )
		&& l.Outer is > 0 and <= 100000 && l.Inner >= 0 && l.Inner <= l.Outer && ( l.Flags & 0xFF ) == 0
		&& ( !l.IsSpot || l.ConeOuterCos is >= -1 and <= 1 && l.ConeInnerCos >= l.ConeOuterCos && l.ConeInnerCos <= 1 );

	static float F( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadSingleLittleEndian( s[at..] );
	static Vector3 V( ReadOnlySpan<byte> s, int at ) => new( F( s, at ), F( s, at + 4 ), F( s, at + 8 ) );
	static (int, int, int) Rgb( ReadOnlySpan<byte> s, int at ) => (s[at], s[at + 1], s[at + 2]);
}

/// <summary>Finds a stage's light file through its manifest.</summary>
public static class StageLights
{
	static readonly string[] Locales = { "us", "eu" };

	/// <summary>The stage's lighting, or null when it has no light file or it can't be read.</summary>
	public static Lt2Lighting? For( IFileSource fs, string stageId, Action<string>? warn = null )
	{
		try
		{
			foreach ( var loc in Locales )
			{
				var manifest = $"{loc}/stage/{stageId}/manifest.txt";
				if ( !fs.FileExists( manifest ) ) continue;
				foreach ( var line in Encoding.UTF8.GetString( fs.ReadAllBytes( manifest ) ).Split( '\n' ) )
				{
					var path = line.Split( ',' )[0].Trim();
					if ( path.EndsWith( ".lt2", StringComparison.OrdinalIgnoreCase ) && fs.FileExists( path ) ) return Lt2Reader.Read( fs.ReadAllBytes( path ) );
				}
			}
		}
		catch ( Exception e ) { warn?.Invoke( $"Stage {stageId}: no lights: {e.Message}" ); }
		return null;
	}
}
