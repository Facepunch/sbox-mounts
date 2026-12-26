using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Mgs2Tanker.Formats;
using Sandbox;
using Sandbox.Mounting;

namespace Mgs2Tanker;

/// <summary>
/// Exposes the Tanker chapter of the user's own MGS2 Master Collection install.
/// Reads files at runtime only, through the engine filesystem; nothing is copied out of the install.
/// </summary>
public sealed class Mgs2TankerMount : BaseGameMount
{
	public const long AppId = 2131640;

	public override string Ident => "mgs2tanker";
	public override string Title => "METAL GEAR SOLID 2 – Tanker";

	internal static System.Collections.Generic.Dictionary<GuardCall, short[]> Voices { get; private set; } = new();

	internal IFileSource? Files { get; private set; }
	internal TextureCatalog? Catalog { get; private set; }
	internal readonly ConcurrentDictionary<string, Material> Materials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>How each texture's alpha is drawn, recorded as materials are made.</summary>
	internal readonly ConcurrentDictionary<string, AlphaMode> TextureAlpha = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Prop models built for maps, by .cmdl path; null when one can't be read.</summary>
	internal readonly ConcurrentDictionary<string, Model?> PropModels = new( StringComparer.OrdinalIgnoreCase );

	protected override void Initialize( InitializeContext context )
	{
		IFileSource? fs = null;
		if ( context.IsAppInstalled( AppId ) )
		{
			var sys = context.GetFileSystem( AppId );
			if ( sys is not null ) fs = new SboxFileSource( sys );
		}
		IsInstalled = MeshFixups.DetectAt( fs );
		if ( IsInstalled ) Files = fs;
		else Log.Warning( MeshFixups.NotDetected );
	}

	protected override Task Mount( MountContext context )
	{
		if ( Files is null ) { context.AddError( MeshFixups.NotDetected ); return Task.CompletedTask; }

		try
		{
			Voices = new();
			try
			{
				if ( Files.FileExists( GuardAudio.Bank ) ) Voices = GuardAudio.Read( Files.ReadAllBytes( GuardAudio.Bank ) );
				Log.Info( $"Tanker: {Voices.Count} guard calls loaded" );
			}
			catch ( Exception e ) { Log.Warning( $"Tanker: guard audio unavailable ({e.Message})" ); }
			Catalog = TextureCatalog.Load( Files, m => Log.Warning( m ) );
			foreach ( var asset in FileIndex.Scan( Files, Catalog, m => Log.Warning( m ) ) )
			{
				switch ( asset.Kind )
				{
					case AssetKind.Texture: context.Add( ResourceType.Texture, asset.VirtualPath, new CtxrTextureLoader( this, asset ) ); break;
					case AssetKind.Model: context.Add( ResourceType.Model, asset.VirtualPath, new CmdlModelLoader( this, asset ) ); break;
					case AssetKind.Level:
						context.Add( ResourceType.Model, asset.VirtualPath, new LevelLoader( this, asset ) );
						// The map picker excludes DeveloperOnly scenes. Passage loads
						// still resolve their original mount paths.
						var scene = new MapLoader( this, asset.StageId );
						if ( !TankerStages.InMapSelect( asset.StageId ) ) scene.Flags |= ResourceFlags.DeveloperOnly;
						context.Add( ResourceType.Scene, $"maps/{asset.StageId}.scene", scene );
						break;
				}
			}
			IsMounted = true;
		}
		catch ( Exception e )
		{
			context.AddError( $"MGS2 Tanker indexing failed: {e.Message}" );
		}
		return Task.CompletedTask;
	}
}
