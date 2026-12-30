using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BlueCastle;

// The arena contains degenerate strips. Each group of four coincident
// vertices locates one chair. The V span selects a chair or an audience row.
internal static class Stadium
{
	internal readonly record struct Seat( Vector3 Point, Rotation Facing, int Guest );

	internal static IEnumerable<Seat> Seats( MapGeometry scene )
	{
		var rows = new Dictionary<int, List<(Vector3 Position, int Guest)>>();
		foreach ( var draw in scene.Draws )
		{
			var seen = new HashSet<int>();
			foreach ( var (a, b, c) in draw.Triangles( scene.Data ) )
			{
				int first = Math.Min( a, Math.Min( b, c ) );
				if ( !seen.Add( first ) || seen.Contains( first - 1 ) ) continue;
				var (x, y, z) = draw.Point( scene.Data, first );
				float low = 1, high = 0;
				for ( int i = 0; i < 4; ++i )
				{
					var (_, v) = draw.TexCoord( scene.Data, first + i );
					low = Math.Min( low, v );
					high = Math.Max( high, v );
				}
				var position = Placement.Convert( x, y, z );
				if ( scene.Nodes is not null && scene.Nodes.TryGetValue( draw.Shape, out var section ) )
					position = section.Transform( position );
				int row = (int)MathF.Round( position.z );
				if ( !rows.TryGetValue( row, out var points ) ) rows[row] = points = new();
				int guest = high - low > 0.5f ? -1 : Math.Clamp( (int)MathF.Round( low * 4 ), 0, 3 );
				points.Add( (position, guest) );
			}
		}

		// Orient each chair across the row toward the center of the rink.
		var center = new Vector3( 18.4f * Placement.Inches, 0, 0 );
		foreach ( var row in rows.Values )
		{
			foreach ( var (point, guest) in row )
			{
				var forward = (center - point).WithZ( 0 );
				var nearest = float.MaxValue;
				foreach ( var (other, _) in row )
				{
					var delta = other - point;
					float distance = delta.LengthSquared;
					if ( distance < 1 || distance >= nearest ) continue;
					nearest = distance;
					var normal = new Vector3( -delta.y, delta.x, 0 );
					forward = Vector3.Dot( normal, center - point ) < 0 ? -normal : normal;
				}
				float side = MathF.Round( MathF.Atan2( forward.y, forward.x ) * 4 / MathF.PI );
				yield return new( point - Vector3.Up * 46.6f, Rotation.FromYaw( side * 45 ), guest );
			}
		}
	}

	static Transform[] Skeleton( byte[] data )
	{
		var bones = BigArchive.Open( data ).Where( x => x.Key.StartsWith( "dummy01" ) && x.Value.Length == 52 );
		var world = new Transform[24];
		int count = 0;
		foreach ( var record in bones.Select( x => x.Value ).OrderBy( b => BitConverter.ToInt32( data, b.Offset ) ) )
		{
			var bytes = record.View( data );
			int index = BitConverter.ToInt32( bytes ), parent = BitConverter.ToInt32( bytes[4..] );
			if ( index != count++ || parent < -1 || parent >= index || index >= world.Length )
				throw new InvalidDataException( "Invalid stand skeleton." );
			var pose = Placement.Read( bytes[12..], node: true );
			var local = new Transform( pose.Position, pose.Rotation );
			world[index] = parent < 0 ? local : world[parent].ToWorld( local );
		}
		if ( count != world.Length ) throw new InvalidDataException( "Incomplete stand skeleton." );
		return world;
	}

	// Pose once per model and reuse the result for the entire section.
	internal static Func<Draw, int, Vector3, Vector3> Pose( byte[] mesh, byte[] clip )
	{
		var bind = Skeleton( mesh );
		var pose = Skeleton( clip );
		var scene = BigArchive.Open( mesh );
		var headers = BigArchive.Open( mesh, scene["persistent.big"] );
		return ( draw, index, position ) =>
		{
			var strip = headers[draw.Shape + " RenderStrip"].View( mesh );
			int first = BitConverter.ToInt32( strip[12..] );
			int at = draw.Position.Address( index, 28 );
			var result = Vector3.Zero;
			int total = 0;
			for ( int j = 0; j < 4; ++j )
			{
				byte weight = mesh[at + 20 + j];
				if ( weight == 0 ) continue;
				int bone = first + mesh[at + 24 + j] / 3;
				result += pose[bone].PointToWorld( bind[bone].PointToLocal( position ) ) * weight;
				total += weight;
			}
			return total == 0 ? position : result / total;
		};
	}
}
