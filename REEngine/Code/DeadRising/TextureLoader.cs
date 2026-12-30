using Sandbox;
using Sandbox.Mounting;

namespace REEngine.DeadRising;

internal sealed class TextureLoader( ItemCatalog.ColorMap surface ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var image = surface.Image;
		var entry = surface.Entry;
		var format = image.Bc7 ? ImageFormat.BC7 : ImageFormat.DXT1;
		// Keep the streaming callback independent of the loader and its parent folder.
		var files = Host.Files;
		return Texture.Create( image.Width, image.Height, format )
			.WithName( Path )
			.WithMipSource( image.Levels.Length, request =>
			{
				var data = entry.Read( path => files.OpenRead( path ) );
				foreach ( var mip in request )
					image.Copy( data, mip.Level, mip.Data );
			} )
			.WithStaticUsage()
			.Finish();
	}
}

internal sealed class MaterialLoader( string image ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var texture = Texture.Load( $"mount://{Host.Ident}/textures/{image}.vtex" );
		return Create( Path, Host.FlatNormal, texture );
	}

	internal static Material Create( string path, Texture normal, Texture texture )
	{
		var material = Material.Create( path, "shaders/standard.shader" );
		material.Set( "g_tNormal", normal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		material.Set( "g_tColor", texture );
		return material;
	}
}
