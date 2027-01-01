using System;

namespace Source1;

internal sealed partial class TextureLoader( string filename ) : ResourceLoader<SourceGameMount>
{
	protected override object Load()
	{
		var source = Host.GetSourceTexture( filename );
		var texture = Host.CreateSpecialTexture( source, filename, Path ) ?? source.CreateTexture( Path, 0 );
		if ( texture is null || !texture.IsValid || texture.IsError )
			throw new InvalidDataException( $"Texture '{filename}' could not be loaded." );
		return texture;
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Texture;
		return name.Equals( "refraction.vtex", StringComparison.OrdinalIgnoreCase ) ? new RefractionNormal( filename ) : null;
	}

	// Source modulates distortion by the normal map's alpha. The sprite renderer
	// reads just RG, so fold the mask into the signed offsets once on load.
	sealed class RefractionNormal( string path ) : ResourceLoader<SourceGameMount>
	{
		protected override object Load()
		{
			var source = Host.GetSourceTexture( path );
			var pixels = source.ReadFrame( 0 ).ReadRgbaPixels( 0, (0, 0, source.Header.Width, source.Header.Height) );
			var rgba = new byte[pixels.Length * 4];
			for ( int i = 0; i < pixels.Length; i++ )
			{
				var p = pixels[i];
				rgba[i * 4] = Encode( (p.x - 0.5f) * p.w );
				rgba[i * 4 + 1] = Encode( (0.5f - p.y) * p.w );
				rgba[i * 4 + 2] = rgba[i * 4 + 3] = 255;
			}
			return Texture.Create( source.Header.Width, source.Header.Height, ImageFormat.RGBA8888 )
				.WithName( Path ).WithData( rgba ).WithMips().Finish();
		}

		static byte Encode( float offset ) => (byte)Math.Clamp( MathF.Round( (0.5f + offset) * 255 ), 0, 255 );
	}

	internal static Texture CreateTexture( VtfFile vtf, string filename, int? frame, VtfSheet sheet = null, bool linear = false )
	{
		var width = vtf.Header.Width;
		var height = vtf.Header.Height;
		var srcFormat = vtf.Header.HiResFormat;
		if ( width > short.MaxValue || height > short.MaxValue )
			throw new InvalidDataException( $"VTF dimensions exceed the texture builder limits: {filename}" );
		if ( vtf.ZSliceCount != 1 )
		{
			Log.Trace( $"Volume VTF textures are not supported: {filename}" );
			return default;
		}
		var isCube = vtf.FaceCount > 1;
		var frameCount = frame.HasValue ? 1 : vtf.FrameCount;
		if ( !frame.HasValue && isCube )
			throw new NotSupportedException( $"Animated cubemap VTF textures are not supported: {filename}" );
		if ( frameCount > short.MaxValue )
			throw new InvalidDataException( $"VTF frame count exceeds the texture builder limits: {filename}" );
		if ( isCube && width != height )
			throw new InvalidDataException( $"VTF cubemap faces must be square: {filename}" );

		using var pixels = ReadTextureData( vtf, frame, linear );
		if ( pixels.Format == ImageFormat.None )
		{
			Log.Trace( $"Unsupported texture format {srcFormat} for {filename}" );
			return default;
		}

		if ( frameCount > 1 )
		{
			return new TextureArrayBuilder()
				.WithName( filename )
				.WithFormat( pixels.Format )
				.WithSize( width, height )
				.WithCount( frameCount )
				.WithData( pixels.Data, pixels.Length )
				.WithMips( pixels.MipCount )
				.WithStaticUsage()
				.Finish();
		}

		if ( isCube )
		{
			return new TextureCubeBuilder()
				.WithName( filename )
				.WithFormat( pixels.Format )
				.WithSize( width, height )
				.WithData( pixels.Data, pixels.Length )
				.WithMips( pixels.MipCount )
				.WithStaticUsage()
				.Finish();
		}

		var builder = new Texture2DBuilder().WithName( filename );
		foreach ( var sequence in sheet?.Sequences ?? [] )
		{
			builder = builder.AddSequence( sequence.Frames.Select( frame => new Rect( frame.Min, frame.Max - frame.Min ) ).ToArray(), sequence.FrameRate, sequence.Loop );
		}

		return builder
			.WithFormat( pixels.Format )
			.WithSize( width, height )
			.WithData( pixels.Data, pixels.Length )
			.WithMips( pixels.MipCount )
			.WithStaticUsage()
			.Finish();
	}
}

internal sealed class PngTextureLoader( string fullPath ) : ResourceLoader<SourceGameMount>
{
	protected override object Load()
	{
		using var bitmap = Bitmap.CreateFromBytes( Host.GetFileBytes( fullPath ) );
		return Texture.Create( bitmap.Width, bitmap.Height ).WithName( Path ).WithData<Color32>( bitmap.GetPixels32() ).WithMips().Finish();
	}
}
