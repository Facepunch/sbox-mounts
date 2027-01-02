using Sandbox;
using Sandbox.Mounting;
using System;

namespace BlueCastle;

internal sealed class TextureLoader( string name, Surface surface ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		using var stream = Host.Open();
		var (package, image) = surface.Resolve( stream, name );
		// Keep the streaming callback independent of the loader and its parent folder.
		var files = Host.Files;
		return Texture.Create( image.Width, image.Height, image.Dxt5 ? ImageFormat.DXT5 : ImageFormat.DXT1 )
			.WithName( Path )
			.WithMipSource( image.Levels.Length, request =>
			{
				using var input = files.OpenRead( BigArchive.Filename );
				var bytes = package.Read( input );
				foreach ( var mip in request )
				{
					var level = image.Levels[mip.Level];
					bytes.AsSpan( level.Offset, level.Length ).CopyTo( mip.Data );
				}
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
		var material = Material.Create( Path, "shaders/standard.shader" );
		material.Set( "g_tNormal", Host.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		material.Set( "g_tColor", texture );
		return material;
	}
}
