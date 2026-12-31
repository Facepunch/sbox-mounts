using System;
using System.Buffers.Binary;
using System.Collections.Generic;
namespace Mgs2Tanker.Formats;

using System.Numerics;

/// <summary>
/// One point of a patrol route (MGS2 space, mm). <see cref="Wait"/> is how long a guard stays (frames at 60 Hz;
/// 65535 = until something happens), <see cref="Facing"/> the way he faces meanwhile (4096 = one turn),
/// <see cref="LookAt"/> a point to look at (zero when none), <see cref="Action"/> what he does there (not decoded).
/// </summary>
public readonly record struct HzxRoutePoint( Vector3 Position, Vector3 LookAt, int Action, int Wait, int Facing );

public sealed record HzxRoute( IReadOnlyList<HzxRoutePoint> Points );

/// <summary>
/// Reads the patrol routes from a stage's navigation file (assets/hzx/&lt;locale&gt;/&lt;stage&gt;.hzx). A soldier's
/// -r option picks one by index. Layout: docs/formats/hzx.md. Never throws on short or odd data: it gives no routes.
/// </summary>
public static class HzxReader
{
	const int TableAt = 0x60, PointSize = 48;

	public static IReadOnlyList<HzxRoute> ReadRoutes( ReadOnlySpan<byte> d )
	{
		var routes = new List<HzxRoute>();
		if ( d.Length < TableAt ) return routes;
		int count = BinaryPrimitives.ReadUInt16LittleEndian( d[4..] );
		if ( TableAt + 16L * count > d.Length ) return new List<HzxRoute>();
		for ( int r = 0; r < count; r++ )
		{
			long n = BinaryPrimitives.ReadInt64LittleEndian( d[( TableAt + 16 * r )..] );
			long off = BinaryPrimitives.ReadInt64LittleEndian( d[( TableAt + 16 * r + 8 )..] );
			if ( n < 0 || off < 0 || off + n * PointSize > d.Length ) return new List<HzxRoute>();
			var pts = new List<HzxRoutePoint>( (int)n );
			for ( int p = 0; p < n; p++ )
			{
				var s = d.Slice( (int)off + p * PointSize, PointSize );
				// Stored x, z, y.
				pts.Add( new HzxRoutePoint( new Vector3( F( s, 0 ), F( s, 8 ), F( s, 4 ) ), new Vector3( F( s, 12 ), F( s, 20 ), F( s, 16 ) ), U( s, 24 ), U( s, 26 ), U( s, 28 ) ) );
			}
			routes.Add( new HzxRoute( pts ) );
		}
		return routes;
	}

	static float F( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadSingleLittleEndian( s[at..] );
	static int U( ReadOnlySpan<byte> s, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( s[at..] );
}
