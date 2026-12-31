using System;
using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;
using Sandbox.Mounting;

namespace Mgs2Tanker;

internal sealed class CmdlModelLoader : ResourceLoader<Mgs2TankerMount>
{
	readonly Mgs2TankerMount _mount;
	readonly TankerAsset _asset;

	public CmdlModelLoader( Mgs2TankerMount mount, TankerAsset asset ) { _mount = mount; _asset = asset; }

	protected override object Load()
	{
		try
		{
			var mesh = ModelLoader.Load( _mount.Files!, _asset.RelativePath, _mount.Catalog!, m => Log.Warning( m ) );
			var stem = _asset.RelativePath[(_asset.RelativePath.LastIndexOf( '/' ) + 1)..^5];
			return ModelFactory.Build( _mount, mesh, stem, MeshFixups.UseMeshCollision( stem, mesh.Positions.Length ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Skipping model {_asset.RelativePath}: {e.Message}" );
			return null!;
		}
	}

}
