using Sandbox;
using Sandbox.Mounting;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

internal sealed class TextureLoader( FurnitureTexture texture ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var data = texture.Image;
		var offset = texture.PackageOffset;
		var format = data.Format switch
		{
			TextureFormat.Dxt1 => ImageFormat.DXT1,
			TextureFormat.Dxt3 => ImageFormat.DXT3,
			TextureFormat.Dxt5 => ImageFormat.DXT5,
			_ => throw new InvalidDataException( "Unsupported furniture texture." )
		};

		// Keep the streaming callback independent of the loader and its parent folder.
		var files = Host.Files;
		return Texture.Create( data.Width, data.Height, format )
			.WithName( Path )
			.WithMipSource( data.Levels, request =>
			{
				using var stream = files.OpenRead( UmdArchive.Filename );
				data.ReadMips( stream, request, offset );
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
		var material = Material.Create( Path, "simple_color" );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		material.Set( "g_tColor", texture );
		return material;
	}
}
