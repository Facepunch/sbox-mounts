using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace UnrealEngine2.ChaosTheory;

public sealed class GameMount : BaseGameMount
{
	public override string Title => "Tom Clancy's Splinter Cell Chaos Theory";
	public override string Ident => "scct";
	public override long? SteamAppId => 13570;

	internal BaseFileSystem Files { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		Files = context.GetFileSystem( SteamAppId.Value );
		IsInstalled = Files?.FileExists( UmdArchive.Filename ) == true;
	}

	internal Stream Open() => Files.OpenRead( UmdArchive.Filename );

	protected override Task Mount( MountContext context )
	{
		using var stream = Open();
		var catalog = new FurnitureCatalog( stream );
		var textures = new HashSet<string>();
		var materials = new HashSet<string>();
		foreach ( var item in catalog.Meshes )
		{
			foreach ( var section in item.Sections )
			{
				if ( !materials.Add( section.Surface ) ) continue;
				var image = catalog.Surfaces[section.Surface];
				if ( textures.Add( image.Name ) )
					context.Add( ResourceType.Texture, $"textures/{image.Name}", new TextureLoader( image ) );

				context.Add( ResourceType.Material, $"materials/{section.Surface}", new MaterialLoader( image.Name ) );
			}

			context.Add( ResourceType.Model, $"models/{item.Name}", new ModelLoader( item ) );
		}

		IsMounted = catalog.Meshes.Count > 0;
		return Task.CompletedTask;
	}
}
