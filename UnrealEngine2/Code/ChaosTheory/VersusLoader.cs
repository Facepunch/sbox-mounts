using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine2.ChaosTheory;

internal sealed class VersusLoader
{
	readonly Dictionary<string, Material> materials = new();
	readonly GameMount host;
	internal VersusAssets Assets { get; }
	internal Level Level { get; }

	internal VersusLoader( GameMount host, Stream source, string file, bool editor )
	{
		this.host = host;
		var bytes = VersusPackage.Read( source, compressed: true );
		var package = new VersusPackage( file, bytes );
		Assets = new VersusAssets( host.Versus, package, path => host.Files.OpenRead( path ) );
		Level = VersusLevel.Read( package, bytes, Assets, editor );
	}

	internal Material Surface( string name )
	{
		if ( materials.TryGetValue( name, out var material ) ) return material;
		material = Material.Create( $"{host.Ident}_vs_{name}", "shaders/standard.shader" );
		material.Set( "g_tNormal", host.FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.SetFeature( "F_RENDER_BACKFACES", 1 );
		if ( Assets.Images.TryGetValue( name, out var image ) )
		{
			var format = image.Format switch
			{
				3 => ImageFormat.DXT1,
				7 => ImageFormat.DXT3,
				8 => ImageFormat.DXT5,
				5 => ImageFormat.BGRA8888,
				_ => throw new InvalidDataException( "Unsupported Versus image." )
			};
			var pixels = image.Data.AsSpan( image.Offset, image.Size ).ToArray();
			var color = Texture.Create( image.Width, image.Height, format ).WithData( pixels ).WithStaticUsage().Finish();
			material.Set( "g_tColor", color );
			if ( image.Masked ) material.SetFeature( "F_ALPHA_TEST", 1 );
		}
		else
		{
			material.Set( "g_tColor", Texture.White );
			material.Set( "g_vColorTint", new Vector3( 0.4f ) );
		}
		return materials[name] = material;
	}
}
