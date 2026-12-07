using System.IO;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed class BitmapFile( string file ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			using var stream = Host.files.OpenRead( file );
			var data = new byte[checked((int)stream.Length)];
			stream.ReadExactly( data );
			using var bitmap = Bitmap.CreateFromBytes( data );
			return bitmap?.ToTexture();
		}
	}

	static ImageFormat PixelFormat( TextureFormat format ) => format switch
	{
		TextureFormat.Dxt1 => ImageFormat.DXT1,
		TextureFormat.Dxt3 => ImageFormat.DXT3,
		TextureFormat.Dxt5 => ImageFormat.DXT5,
		TextureFormat.P8 => ImageFormat.RGBA8888,
		TextureFormat.Rgba8 => ImageFormat.BGRA8888,
		TextureFormat.G16 => ImageFormat.R16,
		_ => throw new InvalidDataException( $"Unsupported texture format {format}." )
	};

	void ReadImportedPalette( UnrealPackage package, int index, System.Span<byte> colors )
	{
		string name = package.ObjectPath( index, null );
		if ( !TryResolve( palettes, package, name, out var palette ) ) throw new InvalidDataException( $"Missing imported palette {name}." );
		using var stream = files.OpenRead( palette.File );
		using var reader = new BinaryReader( stream );
		UnrealTexture.ReadPalette( reader, palette.Package, palette.Export, colors );
	}

	sealed class BitmapTexture( string file, UnrealPackage package, UnrealPackage.Export export, bool cube = false ) : ResourceLoader<GameMount>
	{
		protected override ResourceLoader ResolveChild( string name, out ResourceType type )
		{
			type = ResourceType.Material;
			return !cube && name.Equals( "vertexlit.vmat", System.StringComparison.OrdinalIgnoreCase ) ? new PlacedMaterial() : null;
		}

		public UnrealTexture Read( bool topLevelOnly = false )
		{
			using var stream = Host.files.OpenRead( file );
			return cube ? UnrealTexture.ReadCube( stream, package, export, ReadImportedFace, Host.ReadImportedPalette ) : UnrealTexture.Read( stream, package, export, topLevelOnly, Host.ReadImportedPalette );
		}

		UnrealTexture ReadImportedFace( int index )
		{
			var uri = Host.BitmapUri( package, index, System.IO.Path.GetFileNameWithoutExtension( file ) );
			return (Host.GetByPath( uri ) as BitmapTexture)?.Read();
		}

		protected override object Load() => Build( Path );

		public Texture Build( string path )
		{
			var texture = Read();
			var format = PixelFormat( texture.Format );
			if ( cube )
				return Texture.CreateCube( texture.Width, texture.Height, format ).WithName( path )
					.WithMips( texture.Levels ).WithData( texture.Pixels ).WithStaticUsage().Finish();
			return new Texture2DBuilder().WithName( path ).WithSize( texture.Width, texture.Height )
				.WithFormat( format ).WithMips( texture.Levels ).WithData( texture.Pixels ).WithStaticUsage().Finish();
		}
	}

	/// <summary>
	/// <paramref name="color"/>'s RGB with <paramref name="opacity"/>'s alpha, for a UE2 <c>Shader</c> whose
	/// <c>Opacity</c> is a separate texture (the Christmas Siren's torn dress: <c>caroler_alpha</c> over a diffuse whose
	/// own alpha is a reflection mask). Materials that read alpha from the colour texture, like s&amp;box's
	/// standard shader, can then cut it out. Both must be this mount's textures; null otherwise. The opacity is
	/// resampled to the colour's size, and a box-filtered mip chain is built.
	/// </summary>
	internal Texture MergeOpacity( Texture color, Texture opacity )
	{
		if ( color?.ResourcePath is not { } colorPath || opacity?.ResourcePath is not { } opacityPath ) return null;
		if ( GetByPath( colorPath ) is not BitmapTexture colorSource || GetByPath( opacityPath ) is not BitmapTexture opacitySource ) return null;
		var c = colorSource.Read( topLevelOnly: true );
		var o = opacitySource.Read( topLevelOnly: true );
		if ( TextureDecoder.ToRgba( c.Format, c.Width, c.Height, c.Pixels ) is not { } rgba
			|| TextureDecoder.ToRgba( o.Format, o.Width, o.Height, o.Pixels ) is not { } alpha ) return null;
		for ( int y = 0; y < c.Height; y++ )
		for ( int x = 0; x < c.Width; x++ )
			rgba[(y * c.Width + x) * 4 + 3] = alpha[((y * o.Height / c.Height) * o.Width + x * o.Width / c.Width) * 4 + 3];

		var levels = new System.Collections.Generic.List<byte[]> { rgba };
		int w = c.Width, h = c.Height;
		while ( w > 1 || h > 1 )
		{
			int nw = System.Math.Max( w / 2, 1 ), nh = System.Math.Max( h / 2, 1 );
			var src = levels[^1];
			var dst = new byte[nw * nh * 4];
			for ( int y = 0; y < nh; y++ )
			for ( int x = 0; x < nw; x++ )
			for ( int ch = 0; ch < 4; ch++ )
			{
				int x0 = System.Math.Min( x * 2, w - 1 ), x1 = System.Math.Min( x * 2 + 1, w - 1 );
				int y0 = System.Math.Min( y * 2, h - 1 ), y1 = System.Math.Min( y * 2 + 1, h - 1 );
				dst[(y * nw + x) * 4 + ch] = (byte)((src[(y0 * w + x0) * 4 + ch] + src[(y0 * w + x1) * 4 + ch] + src[(y1 * w + x0) * 4 + ch] + src[(y1 * w + x1) * 4 + ch] + 2) / 4);
			}
			levels.Add( dst );
			(w, h) = (nw, nh);
		}
		// The texture builder takes the smallest mip first and the full size last (see UnrealTexture.Read).
		var data = new byte[levels.Sum( l => l.Length )];
		int offset = data.Length;
		foreach ( var level in levels ) { offset -= level.Length; level.CopyTo( data, offset ); }
		return new Texture2DBuilder().WithName( $"{colorPath}+{System.IO.Path.GetFileNameWithoutExtension( opacityPath )}" ).WithSize( c.Width, c.Height )
			.WithFormat( ImageFormat.RGBA8888 ).WithMips( levels.Count ).WithData( data ).WithStaticUsage().Finish();
	}

	/// <summary>
	/// A particle sheet: the texture with one sprite sequence frame per sub-image. <paramref name="modulated"/> converts
	/// a <c>PTDS_Modulated</c> texture, which multiplies what is behind it (white leaves it unchanged), for alpha
	/// blending, which is all s&amp;box sprites have: see <see cref="Modulated"/>.
	/// </summary>
	internal sealed class SheetTexture( string bitmap, int columns, int rows, bool modulated = false ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( Host.GetByPath( $"mount://{Host.Ident}/{bitmap}" ) is not BitmapTexture source ) return null;
			var frames = new Rect[checked(columns * rows)];
			for ( int i = 0; i < frames.Length; i++ )
				frames[i] = new( (i % columns) / (float)columns, (i / columns) / (float)rows, 1f / columns, 1f / rows );
			if ( modulated && Modulated( source.Read( topLevelOnly: true ) ) is { } converted )
				return new Texture2DBuilder().WithName( Path ).WithSize( converted.Width, converted.Height ).WithFormat( ImageFormat.RGBA8888 )
					.WithMips( 1 ).WithData( converted.Pixels ).WithStaticUsage().AddSequence( frames, frames.Length, false ).Finish();
			var image = source.Read();
			return new Texture2DBuilder().WithName( Path ).WithSize( image.Width, image.Height ).WithFormat( PixelFormat( image.Format ) )
				.WithMips( image.Levels ).WithData( image.Pixels ).WithStaticUsage().AddSequence( frames, frames.Length, false ).Finish();
		}

		/// <summary>
		/// Alpha-blended pixels that look like the texture modulated over the scene. UE2 modulates at 2× (its
		/// <c>PF_Modulated</c> blend is <c>DestColor × SrcColor</c> added to <c>SrcColor × DestColor</c>), so mid-grey
		/// (128), the background of KF's blood sprays, leaves the scene unchanged. Each channel's factor is first doubled
		/// (brightening above 1 can't be shown and is clamped). Then, with m the darkest factor, alpha is 1 - m and colour
		/// is (factor - m) / alpha. Over white this is exact; over other colours it keeps the darkening and the hue.
		/// Null if the format can't be decoded.
		/// </summary>
		static (int Width, int Height, byte[] Pixels)? Modulated( UnrealTexture image )
		{
			if ( TextureDecoder.ToRgba( image.Format, image.Width, image.Height, image.Pixels ) is not { } rgba ) return null;
			for ( int i = 0; i < rgba.Length; i += 4 )
			{
				// 2v + 1 maps DXT's 127 grey to 255, so the background is fully clear.
				for ( int c = 0; c < 3; c++ ) rgba[i + c] = (byte)System.Math.Min( rgba[i + c] * 2 + 1, 255 );
				int m = System.Math.Min( rgba[i], System.Math.Min( rgba[i + 1], rgba[i + 2] ) );
				int a = 255 - m;
				for ( int c = 0; c < 3; c++ ) rgba[i + c] = (byte)(a == 0 ? 0 : (rgba[i + c] - m) * 255 / a);
				rgba[i + 3] = (byte)a;
			}
			return (image.Width, image.Height, rgba);
		}
	}
}
