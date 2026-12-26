using System;
using Mgs2Tanker.Formats;
using Sandbox;
using Sandbox.Mounting;

namespace Mgs2Tanker;

internal sealed class CtxrTextureLoader : ResourceLoader<Mgs2TankerMount>
{
	readonly Mgs2TankerMount _mount;
	readonly TankerAsset _asset;

	public CtxrTextureLoader( Mgs2TankerMount mount, TankerAsset asset ) { _mount = mount; _asset = asset; }

	protected override object Load() => LoadFile( _mount.Files!, _asset.RelativePath, out _ );

	/// <summary>Null (and logged) on a bad file so one asset never breaks the mount.</summary>
	/// <param name="alpha">How the texture's alpha should be drawn (opaque, cut out, translucent or glazed).</param>
	/// <param name="convert">Optional change to the decoded RGBA8888 pixels (e.g. <see cref="MeshFixups.SubtractToMultiply"/>).</param>
	internal static Texture? LoadFile( IFileSource fs, string relPath, out AlphaMode alpha, Func<byte[], byte[]>? convert = null )
	{
		alpha = AlphaMode.Opaque;
		try
		{
			var img = CtxrReader.Read( fs.ReadAllBytes( relPath ) );
			var rgba = MeshFixups.BgraToRgba( img.Mips[0] );
			alpha = MeshFixups.ClassifyAlpha( rgba, relPath[(relPath.LastIndexOf( '/' ) + 1)..] );
			if ( convert is not null ) rgba = convert( rgba );
			return Texture.Create( img.Width, img.Height, ImageFormat.RGBA8888 )
				.WithName( relPath )
				.WithData( rgba )
				.WithMips()
				.Finish();
		}
		catch ( Exception e )
		{
			Log.Warning( $"Skipping texture {relPath}: {e.Message}" );
			return null;
		}
	}
}
