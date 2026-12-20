using System;
using Mgs2Tanker.Formats;
using Sandbox;
using Sandbox.Mounting;

namespace Mgs2Tanker;

/// <summary>One walkable model per Tanker stage: its core architecture pieces combined, with mesh collision.</summary>
internal sealed class LevelLoader : ResourceLoader<Mgs2TankerMount>
{
	readonly Mgs2TankerMount _mount;
	readonly TankerAsset _asset;

	public LevelLoader( Mgs2TankerMount mount, TankerAsset asset ) { _mount = mount; _asset = asset; }

	protected override object Load() => BuildLevel( _mount, _asset.StageId ).Model!;

	/// <summary>The stage's combined mesh and its model; both null (and logged) when nothing can be read.</summary>
	internal static (Model? Model, CmdlMesh? Mesh) BuildLevel( Mgs2TankerMount mount, string stageId )
	{
		try
		{
			var mesh = LevelPieces.Load( mount.Files!, stageId, mount.Catalog!, m => Log.Warning( m ) );
			if ( mesh.Positions.Length == 0 ) { Log.Warning( $"Level {stageId}: no readable pieces" ); return (null, null); }
			return (ModelFactory.Build( mount, mesh, $"level_{stageId}", meshCollision: true ), mesh);
		}
		catch ( Exception e )
		{
			Log.Warning( $"Skipping level {stageId}: {e.Message}" );
			return (null, null);
		}
	}
}
