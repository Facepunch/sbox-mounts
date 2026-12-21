using System;
using System.IO;

namespace UnrealEngine2.Formats;

internal sealed partial class UnrealBsp
{
	internal sealed record AmbientGrid( BBox Bounds, Vector3Int Size, byte[] Pixels );

	public AmbientGrid ReadAmbientGrid( Stream stream, UnrealPackage package, Color fallback, byte skyZone )
	{
		var colors = new Color32[256];
		var ambient = fallback.ToColor32();
		Array.Fill( colors, ambient );
		bool changed = false;
		for ( int zone = 1; zone < zoneActors.Length; zone++ )
		{
			int actor = zoneActors[zone];
			if ( zone == skyZone || actor <= 0 ) continue;
			colors[zone] = new UnrealZone( stream, package, package.Exports[actor - 1] ).Ambient.ToColor32();
			changed |= colors[zone] != ambient;
		}
		if ( !changed ) return null;

		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		foreach ( ref readonly var node in Nodes.AsSpan() )
		{
			if ( colors[node.FrontZone] == ambient && colors[node.BackZone] == ambient ) continue;
			for ( int i = 0; i < node.VertexCount; i++ )
			{
				var point = Points[Vertices[node.FirstVertex + i]];
				min = Vector3.Min( min, point );
				max = Vector3.Max( max, point );
			}
		}
		if ( min.x > max.x ) return null;

		var bounds = new BBox( min - 32, max + 32 );
		// Keep sampling and upload bounded even when a map has widely separated zones.
		var size = new Vector3Int( Cells( bounds.Size.x, 64 ), Cells( bounds.Size.y, 64 ), Cells( bounds.Size.z, 24 ) );
		static int Cells( float length, int limit ) => Math.Clamp( (int)MathF.Ceiling( length / 64 ), 1, limit );
		var step = bounds.Size / new Vector3( size.x, size.y, size.z );
		var floorOffset = Vector3.Up * MathF.Min( step.z * 0.5f, 64 );
		int faceBytes = size.x * size.y * size.z * 4;
		var pixels = new byte[faceBytes * 6];
		int offset = 0;
		for ( int z = 0; z < size.z; z++ )
		for ( int y = size.y - 1; y >= 0; y-- ) // Unreal Y points opposite engine Y.
		for ( int x = 0; x < size.x; x++ )
		{
			var point = bounds.Mins + new Vector3( x + 0.5f, y + 0.5f, z + 0.5f ) * step;
			byte zone = ZoneAt( point );
			// A grid cell can straddle a floor. Sample the adjoining air before assigning world ambient to solid.
			if ( zone == 0 ) zone = ZoneAt( point + floorOffset );
			if ( zone == 0 ) zone = ZoneAt( point - floorOffset );
			var color = colors[zone];
			pixels[offset++] = color.r;
			pixels[offset++] = color.g;
			pixels[offset++] = color.b;
			pixels[offset++] = 255;
		}
		// Zone ambient has the same irradiance on all six faces.
		for ( int face = 1; face < 6; face++ )
			pixels.AsSpan( 0, faceBytes ).CopyTo( pixels.AsSpan( face * faceBytes ) );

		return new( bounds, size, pixels );
	}
}
