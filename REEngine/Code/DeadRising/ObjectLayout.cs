using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace REEngine.DeadRising;

internal readonly record struct ObjectLayout( string Label, string Resource, int Number, MapPlacement Placement )
{
	static int Align( int n, int size = 4 ) => (n + size - 1) & -size;

	static string Text( AssetData data, ref int at )
	{
		int count = data.I32( at );
		at += 4;
		if ( count == 0 ) return "";
		if ( count is < 1 or > 512 || data.U16( at + 2 * count - 2 ) != 0 )
			throw new InvalidDataException( "Invalid object layout string." );
		var value = Encoding.Unicode.GetString( data.Bytes, at, 2 * (count - 1) );
		at = Align( at + count * 2 );
		return value.ToLowerInvariant().Replace( '\\', '/' );
	}

	static MapPlacement Pose( Vector3 p, Vector3 angles, Vector3 scale )
	{
		// The layout angles are ordered Y, X, Z before changing basis.
		var rotation = Rotation.FromAxis( Vector3.Up, angles.z ) *
			Rotation.FromAxis( Vector3.Left, angles.y ) * Rotation.FromAxis( Vector3.Forward, angles.x );
		if ( !float.IsFinite( p.LengthSquared + scale.LengthSquared + angles.LengthSquared ) )
			throw new InvalidDataException( "Invalid prop transform." );
		return new( p * MapPlacement.Inches, rotation.Forward * scale.x, rotation.Left * scale.y, rotation.Up * scale.z );
	}

	internal static IEnumerable<ObjectLayout> Read( byte[] bytes )
	{
		var data = new AssetData( bytes );
		int rsz = data.Address( 32, 48 );
		if ( data.I32( 0 ) != 0x00525355 || data.I32( rsz ) != 0x005a5352 || data.I32( rsz + 4 ) != 16 )
			throw new InvalidDataException( "Invalid layout header." );

		int count = data.I32( rsz + 12 );
		int types = rsz + data.Address( rsz + 24, 0 );
		int start = rsz + data.Address( rsz + 32, 0 );
		if ( count is < 3 or > 100000 || start > data.Length || start < types + 8L * count )
			throw new InvalidDataException( "Invalid layout directory." );

		if ( data.I32( types + (count - 2) * 8 ) == 0x361f5181 )
		{
			// Item records contain two variable-length strings. The first
			// vector after them is aligned to 16 bytes before the fixed tail.
			int at = start;
			for ( int i = 1; i < count - 2; ++i )
			{
				if ( data.I32( types + 8 * i ) != 0x797ced56 ) throw new InvalidDataException( "Expected an item record." );
				int origin = Align( Align( at + 1 ) + 12, 16 );
				data.Range( origin, 240 );
				var angles = MapPlacement.Vector( bytes, origin + 32 );
				var point = MapPlacement.Vector( bytes, origin + 48 ) + MapPlacement.Vector( bytes, origin + 64 );
				int number = data.I32( origin + 116 );
				at = origin + 240;
				string label = Text( data, ref at );
				string resource = Text( data, ref at );
				at = data.Range( Align( at + 32, 16 ), 105 ) + 105;
				yield return new( label, resource, number, Pose( point, angles, Vector3.One ) );
			}
		}
		else if ( data.I32( types + (count - 2) * 8 ) == unchecked((int)0xba124517) )
		{
			// Model schedules interleave character properties with the
			// vehicles and scenery. Only consume static prop records.
			for ( int at = start; at <= data.Length - 64; at += 4 )
			{
				int length = data.I32( at );
				if ( length is < 5 or > 32 || data.U16( at + 4 ) is not ('u' or 'U') ||
					at + length * 2 + 4 > data.Length || data.U16( at + 2 + length * 2 ) != 0 ) continue;
				int next = at;
				var label = Text( data, ref next );
				if ( !label.StartsWith( "uom" ) && !label.StartsWith( "uvehicleom" ) ) continue;
				int origin = data.Range( Align( next + 4, 16 ), 48 );
				var point = MapPlacement.Vector( bytes, origin );
				var scale = MapPlacement.Vector( bytes, origin + 16 );
				var angles = MapPlacement.Vector( bytes, origin + 32 ) * (180 / MathF.PI);
				yield return new( label, "", 65535, Pose( point, angles, scale ) );
			}
		}
	}
}
