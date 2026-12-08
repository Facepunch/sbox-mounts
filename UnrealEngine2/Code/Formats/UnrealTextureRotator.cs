using System.IO;

namespace UnrealEngine2.Formats;

internal readonly record struct UnrealTextureRotator( int Material, byte Mode, int Pitch, int Yaw, int Roll, Vector2 PivotTexels )
{
	public static UnrealTextureRotator Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		int material = 0, pitch = 0, yaw = 0, roll = 0;
		byte mode = 0;
		Vector2 pivot = default;
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Material": material = reader.ReadIndex(); break;
				case "TexRotationType": mode = reader.ReadByte(); break;
				case "Rotation":
					if ( tag.End - stream.Position != 12 ) throw new InvalidDataException( "Invalid texture rotation." );
					pitch = reader.ReadInt32();
					yaw = reader.ReadInt32();
					roll = reader.ReadInt32();
					break;
				case "UOffset": pivot.x = reader.ReadSingle(); break;
				case "VOffset": pivot.y = reader.ReadSingle(); break;
			}
			stream.Position = tag.End;
		}
		return new( material, mode, pitch, yaw, roll, pivot );
	}
}
