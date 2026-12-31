using Sandbox;
using System;
using System.Buffers.Binary;
using System.IO;

namespace ShadowsOfTheEmpire;

public sealed partial class GameMount
{
	// PC 40E35B selects the title. 40EC76 uses sprite 40 + the same mission index.
	// SceneLoader caches the returned texture per scene. Share it across sections too.
	readonly Texture[] missionArt = new Texture[10];

	internal static int MissionIndex( int bank ) => bank switch
	{
		3 => 0,
		4 or 5 => 1,
		8 or 10 => 3,
		14 or 15 => 4,
		17 => 5,
		20 or 21 or 22 => 6,
		25 => 7,
		26 or 27 => 8,
		29 or 30 => 9,
		_ => -1
	};

	internal Texture MissionArt( int bank )
	{
		int index = MissionIndex( bank );
		if ( index < 0 ) return null;
		if ( missionArt[index].IsValid() ) return missionArt[index];
		if ( !files.FileExists( "Sdata/DATA02.DLL" ) ) return null;
		try
		{
			using var file = OpenData( "DATA02.DLL" );
			var pixels = ReadMissionArt( file, index );
			return missionArt[index] = Texture.Create( 160, 120, ImageFormat.RGBA8888 )
				.WithName( $"sote/selector/{index}" ).WithData( pixels ).Finish();
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or UnauthorizedAccessException )
		{
			Log.Warning( $"DATA02 selector image {index}: {e.Message}" );
			return null;
		}
	}

	internal static Color32[] ReadMissionArt( Stream file, int index )
	{
		const int bias = 0x10001c00;
		Span<byte> header = stackalloc byte[40];
		if ( (uint)index >= 10 || file.Length != 0x67000 ) throw new InvalidDataException();
		file.Position = 0x1a980; // Steam DATA02 btSL, +52 points to the sprite table.
		file.ReadExactly( header[..4] );
		if ( !header[..4].SequenceEqual( "btSL"u8 ) ) throw new InvalidDataException();
		file.Position += 48;
		file.ReadExactly( header[..4] );
		if ( BinaryPrimitives.ReadInt32LittleEndian( header ) != bias + 0x63970 ) throw new InvalidDataException();
		file.Position = 0x63970 + (40 + index) * 4;
		file.ReadExactly( header[..4] );
		int descriptor = 0x37ea8 + index * 0x4da0;
		if ( BinaryPrimitives.ReadInt32LittleEndian( header ) != bias + descriptor ) throw new InvalidDataException();
		file.Position = descriptor;
		file.ReadExactly( header );
		if ( BinaryPrimitives.ReadUInt16LittleEndian( header[4..] ) != 160 ||
			BinaryPrimitives.ReadUInt16LittleEndian( header[6..] ) != 120 ||
			BinaryPrimitives.ReadInt32LittleEndian( header[24..] ) != bias + descriptor - 0x4d60 ||
			BinaryPrimitives.ReadUInt16LittleEndian( header[28..] ) != 12 ||
			header[32] != 2 || header[33] != 1 ||
			BinaryPrimitives.ReadInt32LittleEndian( header[36..] ) != bias + descriptor - 96 )
			throw new InvalidDataException( "Invalid selector sprite" );
		return VehicleHud.ReadSprite( file, header, bias, new byte[2048], selector: true );
	}
}
