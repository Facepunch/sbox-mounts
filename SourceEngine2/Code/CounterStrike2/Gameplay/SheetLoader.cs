using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Base;
using SourceEngine2.Formats;
using System;
using System.Linq;

namespace SourceEngine2.CounterStrike2;

sealed class SheetLoader( Content content, string file, int sequence, int frame, (float At, Color Color)[] gradient, float blend ) : ResourceLoader
{
	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes )
			return null;

		var texture = CompiledTexture.Read( bytes );
		if ( texture.Format is not { } format || BlockSize( format ) is not { } size )
			return null;

		var uv = TextureSheet.Read( CompiledResource.Read( bytes ).GetBlock( "DATA" ) )[sequence].Frames[frame];
		var atlas = texture.Mip( 0 );
		var (columns, rows) = (texture.Width / 4, texture.Height / 4);
		var (left, top) = ((int)MathF.Round( uv[4] * columns ), (int)MathF.Round( uv[5] * rows ));
		var (width, height) = ((int)MathF.Round( (uv[6] - uv[4]) * columns ), (int)MathF.Round( (uv[7] - uv[5]) * rows ));

		var blocks = new byte[width * height * size];
		for ( var y = (int)MathF.Floor( uv[1] * rows ); y < Math.Min( rows, (int)MathF.Ceiling( uv[3] * rows ) ); y++ )
		{
			for ( var x = (int)MathF.Floor( uv[0] * columns ); x < Math.Min( columns, (int)MathF.Ceiling( uv[2] * columns ) ); x++ )
			{
				if ( x >= left && x < left + width && y >= top && y < top + height )
					atlas.Slice( (y * columns + x) * size, size ).CopyTo( blocks.AsSpan( ((y - top) * width + x - left) * size ) );
			}
		}

		var cut = Texture.Create( width * 4, height * 4, format )
			.WithName( gradient is null ? Path : $"{Path}.source" )
			.WithData( blocks, blocks.Length )
			.WithStaticUsage()
			.Finish();
		if ( gradient is not { Length: > 0 } )
			return cut;

		using ( cut )
		{
			var pixels = cut.GetPixels();
			var masked = pixels.Any( x => x.a < 250 );
			for ( var i = 0; i < pixels.Length; i++ )
			{
				var light = (pixels[i].r * 0.299f + pixels[i].g * 0.587f + pixels[i].b * 0.114f) / 255;
				var source = pixels[i].ToColor();
				pixels[i] = Color.Lerp( source, Lookup( light ), blend ).WithAlpha( masked ? source.a : light );
			}

			return Texture.Create( width * 4, height * 4 ).WithName( Path ).WithData<Color32>( pixels ).WithMips().Finish();
		}
	}

	internal static int? BlockSize( ImageFormat format ) => format switch
	{
		ImageFormat.DXT1 => 8,
		ImageFormat.DXT5 or ImageFormat.BC6H or ImageFormat.BC7 => 16,
		_ => null
	};

	private Color Lookup( float at )
	{
		var next = Array.FindIndex( gradient, x => x.At >= at );
		if ( next <= 0 )
			return next == 0 ? gradient[0].Color : gradient[^1].Color;

		var (from, to) = (gradient[next - 1], gradient[next]);
		return Color.Lerp( from.Color, to.Color, (at - from.At) / MathF.Max( to.At - from.At, 0.001f ) );
	}
}
