using System;
using Doom.Wad;

namespace Doom;

/// <summary>A flat or wall texture drawn with the Doom shader. Animated surfaces cycle through the texture's slices.</summary>
public sealed class SurfaceMaterialLoader( string texture, int tics ) : ResourceLoader<GameMount>
{
	private readonly PictureTextureLoader indexed;
	private readonly Lazy<Texture> lightTable;

	internal SurfaceMaterialLoader( PictureTextureLoader source, int tics, Lazy<Texture> table ) : this( source.Path, tics )
		=> (indexed, lightTable) = (source, table);

	internal static Texture CreateLightTable( Palette palette, Lump colormap )
	{
		var rows = colormap.ReadAllBytes();
		var pixels = new Color32[32 * 256];
		for ( int i = 0; i < pixels.Length; i++ ) pixels[i] = palette.Colors[rows[i]];
		return Texture.Create( 256, 32, ImageFormat.RGBA8888 ).WithData( pixels ).WithStaticUsage().Finish();
	}

	protected override object Load()
	{
		var material = Material.Create( Path, "shaders/doom.shader" );
		if ( material is null ) return null;

		if ( lightTable is null ) material.Set( "Color", Texture.Load( texture ) );
		else
		{
			material.SetFeature( "F_INDEXED", 1 );
			material.Set( "PaletteIndices", indexed.Build( indexed: true ) );
			material.Set( "LightTable", lightTable.Value );
		}
		if ( tics > 0 )
			material.Set( "FramesPerSecond", 35f / tics );

		return material;
	}
}

/// <summary>A sky texture, drawn around the viewer the way Doom wraps it around the screen.</summary>
public sealed class SkyMaterialLoader( string texture, Vector3? alignment = null ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var material = Material.Create( Path, "shaders/doom_sky.shader" );
		material?.Set( "Color", Texture.Load( texture ) );
		if ( alignment is { } value ) material?.Set( "SkyAlignment", value );
		return material;
	}
}
