using System.IO;
using Sandbox.Mounting;

namespace Source1.Vtmb;

/// <summary>
/// A loose <c>.tga</c>, the format particle sprites ship in rather than VTF: <c>sprite</c> resolves to
/// <c>particles/&lt;name&gt;.tga</c>, one atlas of 318 sprites (<c>docs/vtmb/effects.md</c> &#167;2.4).
/// </summary>
internal sealed class TgaTextureLoader( string filename ) : ResourceLoader<SourceGameMount>
{
	protected override object Load()
	{
		var bytes = Host.GetFileBytes( filename );
		using var bitmap = Bitmap.CreateFromTgaBytes( bytes );
		if ( bitmap is null )
			throw new InvalidDataException( $"'{filename}' is not a valid TGA." );

		var texture = bitmap.ToTexture();
		if ( texture is null || !texture.IsValid || texture.IsError )
			throw new InvalidDataException( $"TGA '{filename}' could not be loaded." );

		return texture;
	}
}
