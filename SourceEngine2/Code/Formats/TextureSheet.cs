using System;
using System.Buffers.Binary;

namespace SourceEngine2.Formats;

static class TextureSheet
{
	public static (bool Loops, float[][] Frames)[] Read( ReadOnlySpan<byte> data )
	{
		var entry = 32 + BinaryPrimitives.ReadInt32LittleEndian( data[32..] );
		var count = BinaryPrimitives.ReadInt32LittleEndian( data[36..] );
		for ( var i = 0; i < count; i++, entry += 12 )
		{
			if ( BinaryPrimitives.ReadInt32LittleEndian( data[entry..] ) != 2 )
				continue;

			var sheet = data[(entry + 4 + BinaryPrimitives.ReadInt32LittleEndian( data[(entry + 4)..] ))..];
			var offset = BinaryPrimitives.ReadInt32LittleEndian( sheet );
			var sequences = new (bool, float[][])[BinaryPrimitives.ReadInt32LittleEndian( sheet[4..] )];
			for ( var s = 0; s < sequences.Length; s++, offset += 32 )
			{
				var frames = new float[BinaryPrimitives.ReadInt32LittleEndian( sheet[(offset + 12)..] )][];
				var frame = offset + 8 + BinaryPrimitives.ReadInt32LittleEndian( sheet[(offset + 8)..] );
				for ( var f = 0; f < frames.Length; f++, frame += 12 )
				{
					var image = frame + 4 + BinaryPrimitives.ReadInt32LittleEndian( sheet[(frame + 4)..] );
					var uv = new float[8];
					for ( var v = 0; v < uv.Length; v++ )
						uv[v] = BinaryPrimitives.ReadSingleLittleEndian( sheet[(image + v * 4)..] );
					frames[f] = uv;
				}
				sequences[s] = (sheet[offset + 4] == 0, frames);
			}
			return sequences;
		}
		return [];
	}
}
