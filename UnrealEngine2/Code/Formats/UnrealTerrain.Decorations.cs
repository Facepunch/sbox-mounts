using System;
using System.Collections.Generic;

namespace UnrealEngine2.Formats;

internal sealed partial class UnrealTerrain
{
	readonly record struct Sector( int Width, int Height, int X, int Y );
	readonly Sector[] sectorsForDecor;
	internal readonly record struct Plant( Vector3 Position, Vector3 Normal, Vector3 Scale, int X, int Y, int Sector );

	// UE2 restarts its seeded random stream for each decoration layer and terrain sector.
	struct TerrainRandom( int seed )
	{
		uint state = (uint)seed;
		public float Next()
		{
			state = unchecked( state * 196314165u + 907633515u );
			return (state & 0x7fffff) / 8388608f;
		}
		public float Sample( Vector2 range ) => range.y + Next() * (range.x - range.y);
	}

	internal Color32 DecorationColor( Decoration layer, int x, int y, UnrealTexture colorMap )
	{
		int grid = y * Width + x;
		var color = layer.DisregardTerrainLighting || grid >= Colors.Length ? new Color32( 127, 127, 127 ) : Colors[grid];
		if ( colorMap is null || colorMap.Format is not (TextureFormat.P8 or TextureFormat.Rgba8) ) return color;
		int pixel = (y * colorMap.Height / Height * colorMap.Width + x * colorMap.Width / Width) * 4;
		var rgba = colorMap.Pixels;
		return new Color32( (byte)(color.r * rgba[pixel] / 255), (byte)(color.g * rgba[pixel + 1] / 255),
			(byte)(color.b * rgba[pixel + 2] / 255), color.a );
	}

	internal IEnumerable<Plant> Place( Decoration layer, UnrealTexture density )
	{
		if ( sectorsForDecor is null || density.Format is not (TextureFormat.P8 or TextureFormat.Rgba8) ) yield break;
		int channel = density.Format == TextureFormat.P8 ? 0 : 3;
		for ( int i = 0; i < sectorsForDecor.Length; i++ )
		{
			var sector = sectorsForDecor[i];
			var random = new TerrainRandom( layer.Seed + i );
			for ( int y = sector.Y; y < sector.Y + sector.Height; y++ )
			for ( int x = sector.X; x < sector.X + sector.Width; x++ )
			{
				int grid = y * Width + x;
				if ( !layer.ShowOnInvisibleTerrain && !Bit( visible, grid, true ) ) continue;
				int pixel = y * density.Height / Height * density.Width + x * density.Width / Width;
				float alpha = density.Pixels[pixel * 4 + channel] / 255f;
				for ( int attempt = 0; attempt < layer.MaxPerQuad; attempt++ )
				{
					if ( random.Next() >= alpha * random.Sample( layer.Density ) ) continue;
					float u = random.Next(), v = random.Next();
					var a = Points[grid];
					var side = Points[u > v ? grid + 1 : grid + Width] - a;
					var diagonal = Points[grid + Width + 1] - a;
					var position = a + side * MathF.Abs( u - v ) + diagonal * (u > v ? v : 1 - v);
					var normal = Vector3.Cross( side, diagonal ).Normal;
					if ( normal.z < 0 ) normal = -normal;
					float sz = random.Sample( layer.ScaleZ ), sy = random.Sample( layer.ScaleY ), sx = random.Sample( layer.ScaleX );
					yield return new( position, normal, new( sx, sy, sz ), x, y, i );
				}
			}
		}
	}
}
