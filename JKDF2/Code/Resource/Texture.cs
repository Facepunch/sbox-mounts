using System;
using SithEngine.Sith;

namespace SithEngine;

public sealed class MatTextureLoader( GobEntry entry, CmpPalette overridePalette = null ) : ResourceLoader<SithMount>
{
	protected override object Load()
	{
		var palette = overridePalette ?? Host.DefaultPalette;
		var mat = MatFile.Parse( entry.ReadBytes(), palette, entry.InternalPath );

		return Texture.CreateArray( mat.Width, mat.Height, mat.CelCount, ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithData( mat.RgbaData )
			.WithStaticUsage()
			.Finish();
	}
}
