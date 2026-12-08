using System;
using System.IO;

namespace UnrealEngine2.Formats;

internal readonly record struct UnrealTextureTransform( int Material, Vector2 Scale, Vector2 OffsetTexels, Vector2 Velocity )
{
	public static UnrealTextureTransform Read( Stream stream, UnrealPackage package, UnrealPackage.Export export, bool panning )
	{
		using var reader = new ExportReader( stream, package, export );
		int material = 0, pitch = 0, yaw = 0;
		float rate = panning ? 0.1f : 0;
		Vector2 scale = Vector2.One, offset = Vector2.Zero;
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Material": material = reader.ReadIndex(); break;
				case "SourceChannel":
					if ( reader.ReadInt32() != 0 ) throw new NotSupportedException( "Texture modifier requires a secondary UV channel." );
					break;
				case "UScale": scale.x = reader.ReadSingle(); break;
				case "VScale": scale.y = reader.ReadSingle(); break;
				case "UOffset": offset.x = reader.ReadSingle(); break;
				case "VOffset": offset.y = reader.ReadSingle(); break;
				case "PanRate": rate = reader.ReadSingle(); break;
				case "PanDirection":
					if ( tag.End - stream.Position != 12 ) throw new InvalidDataException( "Invalid panner direction." );
					pitch = reader.ReadInt32();
					yaw = reader.ReadInt32();
					break;
			}
			stream.Position = tag.End;
		}

		// Unreal indexes a 16,384-entry sine table with the upper 14 bits of each turn.
		static float Radians( int angle ) => (angle & 0xfffc) * (MathF.Tau / 65536);
		var (sin, cos) = MathF.SinCos( Radians( yaw ) );
		if ( scale.x == 0 || scale.y == 0 ) throw new InvalidDataException( "Invalid zero UV scale." );
		return new( material, new Vector2( 1 / scale.x, 1 / scale.y ), offset, new Vector2( cos, sin ) * (rate * MathF.Cos( Radians( pitch ) )) );
	}
}
