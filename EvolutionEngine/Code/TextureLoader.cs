using System;
using System.Threading;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

public sealed class TextureLoader( string assetPath ) : ResourceLoader<WarframeMount>
{
	protected override object Load()
	{
		// Loading usually asks for pixels right away, so the first read reuses these.
		var body = Host.TextureBodies.Read( assetPath );
		var full = Host.TextureDetails.Read( assetPath );
		var data = new TextureData( Host.TextureHeaders.Read( assetPath ), body.Length, full.Length );
		var format = data.Format switch
		{
			TextureFormat.Bc1 => ImageFormat.DXT1,
			TextureFormat.Bc1Alpha => ImageFormat.DXT1_ONEBITALPHA,
			TextureFormat.Bc2 => ImageFormat.DXT3,
			TextureFormat.Bc3 => ImageFormat.DXT5,
			TextureFormat.Bc4 => ImageFormat.ATI1N,
			TextureFormat.Bc5 => ImageFormat.ATI2N,
			TextureFormat.Bc6h => ImageFormat.BC6H,
			TextureFormat.Bc7 => ImageFormat.BC7,
			TextureFormat.Bgra8 => ImageFormat.BGRA8888,
			TextureFormat.A8 => ImageFormat.A8,
			_ => throw new NotSupportedException( $"Texture format {data.Format} is not supported" )
		};
		return Texture.Create( data.Width, data.Height, format ).WithMipSource( data.Levels, ReadMips ).Finish();

		void ReadMips( TextureMipRequest request )
		{
			var bodyData = Interlocked.Exchange( ref body, null );
			var fullData = Interlocked.Exchange( ref full, null );
			foreach ( var mip in request.Mips )
			{
				if ( mip.Level < data.FullLevels ) fullData ??= Host.TextureDetails.Read( assetPath );
				else bodyData ??= Host.TextureBodies.Read( assetPath );
				data.Level( mip.Level, bodyData, fullData ).CopyTo( mip.Data );
			}
		}
	}
}
