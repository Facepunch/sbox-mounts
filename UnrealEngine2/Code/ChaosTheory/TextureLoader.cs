using Sandbox;
using Sandbox.Mounting;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

internal sealed class TextureLoader( MapTexture texture ) : ResourceLoader<GameMount>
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
			TextureFormat.Rgba8 => ImageFormat.BGRA8888,
			TextureFormat.P8 => ImageFormat.RGBA8888,
			_ => throw new InvalidDataException( "Unsupported Chaos Theory texture." )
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

internal sealed class MaterialLoader( MapMaterial surface ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var texture = surface.Texture is { } image ? Texture.Load( $"mount://{Host.Ident}/textures/{image.Name}.vtex" ) : Texture.White;
		var material = Material.Create( Path, "shaders/standard.shader" );
		if ( surface.Transparent )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			float opacity = surface.Alpha < 255 ? surface.Alpha / 255f : 0.35f;
			material.Set( "g_flOpacityScale", opacity );
		}
		else if ( surface.Cutout ) material.SetFeature( "F_ALPHA_TEST", 1 );
		// Standard samples a packed tangent normal and occlusion even
		// when the source material only supplied a color and opacity.
		material.Set( "g_tNormal", Host.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		if ( surface.Unlit || Path.Contains( "/skybox/" ) ) material.SetFeature( "F_UNLIT", 1 );
		if ( surface.Texture is null ) material.Set( "g_vColorTint", new Vector3( 0.36f, 0.42f, 0.46f ) );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		material.Set( "g_tColor", texture );
		return material;
	}
}
