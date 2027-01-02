using System;
using System.IO;

namespace REEngine.DeadRising;

// Retain the complete linear transform. Combining quaternions and scale
// separately would move props under rotated, non-uniformly scaled parents.
internal readonly record struct MapPlacement( Vector3 Position, Vector3 X, Vector3 Y, Vector3 Z )
{
	internal const float Inches = 39.37007874f;
	internal static MapPlacement Identity => new( Vector3.Zero, Vector3.Forward, Vector3.Left, Vector3.Up );

	internal static Vector3 Vector( byte[] data, int offset ) => new(
		BitConverter.ToSingle( data, offset + 8 ), BitConverter.ToSingle( data, offset ), BitConverter.ToSingle( data, offset + 4 ) );

	internal static MapPlacement Read( byte[] data, int offset )
	{
		var position = Vector( data, offset ) * Inches;
		var q = Vector( data, offset + 16 );
		var rotation = new Rotation( q.x, q.y, q.z, BitConverter.ToSingle( data, offset + 28 ) );
		var scale = Vector( data, offset + 32 );
		if ( !float.IsFinite( position.LengthSquared + scale.LengthSquared + rotation.Up.LengthSquared ) )
			throw new InvalidDataException( "Invalid scene transform." );
		return new( position, rotation.Forward * scale.x, rotation.Left * scale.y, rotation.Up * scale.z );
	}

	internal Transform Local( Vector3 center ) => new( Position - center, Rotation.LookAt( X.Normal, Z.Normal ),
		new Vector3( X.Length, Y.Length, Z.Length ) );

	internal Vector3 Direction( Vector3 d ) => X * d.x + Y * d.y + Z * d.z;
	internal Vector3 Point( Vector3 point ) => Position + Direction( point );

	internal static BBox MeshBounds( AssetData file )
	{
		int main = file.Address( 32, 64 );
		var low = Vector( file.Bytes, main + 24 ) * Inches;
		var high = Vector( file.Bytes, main + 40 ) * Inches;
		if ( !float.IsFinite( low.LengthSquared + high.LengthSquared ) ) throw new InvalidDataException( "Invalid scene bounds." );
		return new BBox( low, high );
	}

	internal BBox Bounds( BBox model, Vector3 center )
	{
		static Vector3 Abs( Vector3 v ) => new( Math.Abs( v.x ), Math.Abs( v.y ), Math.Abs( v.z ) );
		var origin = Point( model.Center ) - center;
		var radius = model.Size * 0.5f;
		var half = Abs( X * radius.x ) + Abs( Y * radius.y ) + Abs( Z * radius.z );
		return new BBox( origin - half, origin + half );
	}

	internal MapPlacement Combine( MapPlacement local ) =>
		new( Point( local.Position ), Direction( local.X ), Direction( local.Y ), Direction( local.Z ) );
}
